using System.IO;
using System.Runtime.CompilerServices;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace NurFurDich;

internal sealed record PdfText(Material Document, int Page, string Text)
{
    // OCR is local and session-only. The next turn searches the text again, but
    // does not need to render the same scan or store its pixels on disk.
    private static readonly ConditionalWeakTable<Material, Dictionary<int, string>> Scans = new();

    internal static async Task<List<PdfText>> Read(StudyStore store, Workspace item, CancellationToken cancel)
    {
        var pages = new List<PdfText>();
        foreach (var doc in item.Materials.Where(m => m.IsPdf))
        {
            var scans = Scans.GetOrCreateValue(doc);
            var visuals = doc.VisualPages?.ToHashSet();
            FileStream? source = null;
            PdfDocument? original = null;
            OcrEngine? engine = null;
            bool unavailable = false;
            try
            {
                for (int i = 0; i < doc.Pages.Count; i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    string text = doc.Pages[i];
                    if (string.IsNullOrWhiteSpace(text) ||
                        (text.Length < 120 && visuals?.Contains(i + 1) == true))
                    {
                        if (!scans.TryGetValue(i, out var scan) && !unavailable)
                        {
                            try
                            {
                                engine ??= OcrEngine.TryCreateFromUserProfileLanguages();
                                if (engine == null) unavailable = true;
                                else
                                {
                                    if (original == null)
                                    {
                                        var path = store.OriginalPath(doc);
                                        source = await GoalPages.VerifiedSource(path, doc, cancel);
                                        var file = await StorageFile.GetFileFromPathAsync(path).AsTask(cancel);
                                        var pdf = await PdfDocument.LoadFromFileAsync(file).AsTask(cancel);
                                        if (pdf.PageCount != doc.Pages.Count) throw new InvalidDataException();
                                        original = pdf;
                                    }
                                    scans[i] = scan = await Recognise(original, i, engine, cancel);
                                }
                            }
                            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                                or System.Runtime.InteropServices.COMException or ArgumentException or NotSupportedException)
                            {
                                cancel.ThrowIfCancellationRequested();
                                unavailable = original == null;
                            }
                        }
                        if (!string.IsNullOrWhiteSpace(scan)) text = string.IsNullOrWhiteSpace(text) ? scan : text + "\n" + scan;
                    }
                    if (!string.IsNullOrWhiteSpace(text)) pages.Add(new(doc, i + 1, text));
                }
            }
            finally { source?.Dispose(); }
        }
        return pages;
    }

    private static async Task<string> Recognise(PdfDocument document, int index, OcrEngine engine, CancellationToken cancel)
    {
        using var page = document.GetPage((uint)index);
        double scale = Math.Min(1800u, OcrEngine.MaxImageDimension) / Math.Max(page.Size.Width, page.Size.Height);
        if (!double.IsFinite(scale) || scale <= 0) return "";
        using var stream = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(stream, new PdfPageRenderOptions
        {
            DestinationWidth = (uint)Math.Max(1, Math.Round(page.Size.Width * scale)),
            DestinationHeight = (uint)Math.Max(1, Math.Round(page.Size.Height * scale))
        }).AsTask(cancel);
        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancel);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied).AsTask(cancel);
        return (await engine.RecognizeAsync(bitmap).AsTask(cancel)).Text;
    }
}
