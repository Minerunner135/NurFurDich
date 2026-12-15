using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace NurFurDich;

internal sealed record GoalPart(int Id, Material Document, int Page, int Offset, string Text, string? Jpeg)
{
    internal GoalInput Input() => GoalInput.From(new
    {
        part = Id, pdf = Path.GetFileName(Document.Name), page = Page, offset = Offset, text = Text, imageFollows = Jpeg is not null
    }, Jpeg);
}

internal static class GoalPages
{
    internal static bool NeedsImage(UglyToad.PdfPig.Content.Page page, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (page.NumberOfImages == 0) return false;
        // A page number or a text header alone does not mean that the worksheet can be read as text.
        if (text.Length < 240) return true;
        try
        {
            var area = page.GetImages().Sum(image => Math.Abs(image.BoundingBox.Width * image.BoundingBox.Height));
            return area > page.Width * page.Height * .08;
        }
        catch (Exception error) when (error is NotSupportedException or InvalidOperationException or IOException)
        {
            return true;
        }
    }

    // Batches are bounded independently by image count, text size and page count.
    internal static async IAsyncEnumerable<List<GoalPart>> Batches(StudyStore store, Workspace workspace,
        [EnumeratorCancellation] CancellationToken cancel)
    {
        int id = 0, characters = 0, images = 0;
        var batch = new List<GoalPart>();
        foreach (var material in workspace.Materials)
        {
            cancel.ThrowIfCancellationRequested();
            if (material.Pages.Count == 0) throw Missing(material);
            var path = store.OriginalPath(material);
            var visuals = material.IsPdf ? material.VisualPages?.ToHashSet() : [];
            if (visuals is null && File.Exists(path))
                visuals = await Task.Run(() => Inspect(path, material, cancel), cancel);
            visuals ??= [];
            // Hold the verified source open without permitting edits while Windows renders its pages.
            using var original = material.IsPdf && (visuals.Count > 0 || material.Pages.Any(string.IsNullOrWhiteSpace))
                ? await VerifiedSource(path, material, cancel) : null;
            PdfDocument? pdf = null;
            for (int p = 0; p < material.Pages.Count; p++)
            {
                string text = material.Pages[p];
                bool render = material.IsPdf && (visuals.Contains(p + 1) || string.IsNullOrWhiteSpace(text));
                int start = 0;
                do
                {
                    cancel.ThrowIfCancellationRequested();
                    int end = Math.Min(text.Length, start + 16_000);
                    if (end < text.Length)
                    {
                        int line = text.LastIndexOf('\n', end - 1, 3000);
                        if (line > start) end = line + 1;
                        if (char.IsHighSurrogate(text[end - 1])) end--;
                    }
                    if (batch.Count == 18 || characters + end - start > 36_000 || render && images == 6)
                    {
                        yield return batch;
                        batch = [];
                        images = characters = 0;
                    }
                    string? jpeg = null;
                    if (render)
                    {
                        if (pdf is null)
                        {
                            var file = await StorageFile.GetFileFromPathAsync(path).AsTask(cancel);
                            pdf = await PdfDocument.LoadFromFileAsync(file).AsTask(cancel);
                        }
                        if (pdf.PageCount != material.Pages.Count) throw Missing(material);
                        jpeg = await PageImage(pdf, p, cancel);
                        images++;
                    }
                    batch.Add(new(++id, material, p + 1, start, text[start..end], jpeg));
                    characters += end - start;
                    render = false;
                    start = end;
                } while (start < text.Length);
            }
        }
        if (batch.Count > 0) yield return batch;
    }

    private static HashSet<int> Inspect(string path, Material material, CancellationToken cancel)
    {
        // Backups from before image detection have only page text and the original PDF.
        var pages = new HashSet<int>();
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(path);
        if (pdf.NumberOfPages != material.Pages.Count) throw Missing(material);
        foreach (var page in pdf.GetPages())
        {
            cancel.ThrowIfCancellationRequested();
            if (NeedsImage(page, material.Pages[page.Number - 1])) pages.Add(page.Number);
        }
        return pages;
    }

    private static InvalidDataException Missing(Material material) =>
        new($"«{material.Name}» kann nicht vollständig gelesen werden. Importiere die Originaldatei erneut.");

    internal static async Task<FileStream> VerifiedSource(string path, Material material, CancellationToken cancel)
    {
        if (!File.Exists(path)) throw Missing(material);
        var file = File.OpenRead(path);
        try
        {
            if (file.Length > Documents.MaxFileSize ||
                !Convert.ToHexString(await SHA256.HashDataAsync(file, cancel)).Equals(material.Hash, StringComparison.OrdinalIgnoreCase))
                throw Missing(material);
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    private static async Task<string> PageImage(PdfDocument pdf, int index, CancellationToken cancel)
    {
        using var page = pdf.GetPage((uint)index);
        double scale = 1600 / Math.Max(page.Size.Width, page.Size.Height);
        if (!double.IsFinite(scale) || scale <= 0) throw new InvalidDataException("Ungültige PDF-Seitengrösse.");
        using var stream = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(stream, new PdfPageRenderOptions
        {
            DestinationWidth = (uint)Math.Max(1, Math.Round(page.Size.Width * scale)),
            DestinationHeight = (uint)Math.Max(1, Math.Round(page.Size.Height * scale)),
            BitmapEncoderId = BitmapEncoder.JpegEncoderId
        }).AsTask(cancel);
        stream.Seek(0);
        using var reader = stream.AsStreamForRead();
        var bytes = new byte[checked((int)stream.Size)];
        await reader.ReadExactlyAsync(bytes, cancel);
        return Convert.ToBase64String(bytes);
    }
}
