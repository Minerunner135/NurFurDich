using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace NurFurDich;

internal enum DocumentFormat { Pdf, Word, PowerPoint }

internal sealed record PageMark(Guid Id, int Page, string Quote, string Comment, int Offset);

internal sealed partial class Material
{
    public DocumentFormat Format { get; set; }
    public string Folder { get; set; } = "";
    public List<PageMark> Marks { get; set; } = [];
    internal bool IsPdf => Format == DocumentFormat.Pdf;
    internal string Extension => Format switch
    {
        DocumentFormat.Word => ".docx", DocumentFormat.PowerPoint => ".pptx", _ => ".pdf"
    };
    internal string ArchivePath => (IsPdf ? "PDF/" : "Documents/") + Id.ToString("N") + Extension;
    internal string Unit => Format switch
    {
        DocumentFormat.Word => "section", DocumentFormat.PowerPoint => "slide", _ => "page"
    };

    internal bool ValidExtras() => Enum.IsDefined(Format) && Folder is { Length: <= 80 } &&
        Marks != null && Marks.All(mark => mark is { Page: > 0, Quote.Length: <= 900, Comment.Length: <= 1500 } &&
            mark.Id != Guid.Empty && mark.Page <= Pages.Count && mark.Offset >= 0 &&
            mark.Offset <= Pages[mark.Page - 1].Length - mark.Quote.Length &&
            Pages[mark.Page - 1].AsSpan(mark.Offset, mark.Quote.Length).SequenceEqual(mark.Quote)) &&
        Marks.Select(m => m.Id).Distinct().Count() == Marks.Count;
}

internal sealed partial class StudyStore
{
    internal string OriginalPath(Material doc, Guid? copy = null) =>
        doc.IsPdf ? PdfPath(copy ?? doc.Id) :
        Path.Combine(Path.GetDirectoryName(StatePath)!, "Documents", (copy ?? doc.Id).ToString("N") + doc.Extension);
}

internal static partial class Documents
{
    // Open XML is read as bounded text streams. Never automate Office, follow external
    // links, expand embedded files or interpret document text as commands.
    internal static bool Supported(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".pdf" or ".docx" or ".pptx";

    private static Material ReadOffice(string path, byte[] bytes, CancellationToken cancel)
    {
        var material = new Material
        {
            Name = Path.GetFileName(path), Hash = Convert.ToHexString(SHA256.HashData(bytes)), VisualPages = [],
            Format = Path.GetExtension(path).Equals(".docx", StringComparison.OrdinalIgnoreCase)
                ? DocumentFormat.Word : DocumentFormat.PowerPoint
        };
        using var data = new MemoryStream(bytes, writable: false);
        using var package = new ZipArchive(data, ZipArchiveMode.Read);
        if (package.Entries.Count > 10_000 || package.Entries.Any(e =>
                e.FullName.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase)) ||
            package.Entries.Select(e => e.FullName).Distinct(StringComparer.Ordinal).Count() != package.Entries.Count)
            throw new InvalidDataException("This document contains macros, duplicate parts or too many entries.");
        long remaining = 32L * 1024 * 1024;
        void Parse(string part, Action<XmlReader> visit)
        {
            cancel.ThrowIfCancellationRequested();
            var entry = package.GetEntry(part);
            if (entry == null || entry.Length <= 0 || entry.Length > remaining)
                throw new InvalidDataException("This Office document is incomplete or too large to read.");
            remaining -= entry.Length;
            using var stream = entry.Open();
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 32 * 1024 * 1024,
                IgnoreComments = true, IgnoreProcessingInstructions = true
            });
            while (reader.Read())
            {
                cancel.ThrowIfCancellationRequested();
                if (reader.Depth > 80) throw new InvalidDataException("Office content is nested too deeply.");
                visit(reader);
            }
        }
        var section = new StringBuilder();
        void Finish(bool keepEmpty = false)
        {
            var text = section.ToString().Trim();
            section.Clear();
            if (text.Length == 0 && !keepEmpty) return;
            if (material.Pages.Count >= MaxPages || text.Length > 80_000)
                throw new InvalidDataException("This file has too many slides or too much text in one section.");
            material.Pages.Add(text);
        }
        bool insideText = false;
        void ReadText(XmlReader reader)
        {
            if (reader.NodeType == XmlNodeType.Element)
            {
                switch (reader.LocalName)
                {
                    case "t": insideText = !reader.IsEmptyElement; break;
                    case "tab": section.Append(' '); break;
                    case "pageBreakBefore" when material.Format == DocumentFormat.Word: Finish(); break;
                    case "br":
                        if (material.Format == DocumentFormat.Word &&
                            reader.GetAttribute("type", reader.NamespaceURI) == "page") Finish();
                        else section.AppendLine();
                        break;
                }
            }
            else if (reader.NodeType == XmlNodeType.EndElement)
            {
                if (reader.LocalName == "t") insideText = false;
                if (reader.LocalName == "p")
                {
                    section.AppendLine();
                    if (material.Format == DocumentFormat.Word && section.Length >= 5000) Finish();
                }
            }
            else if (insideText && reader.NodeType is XmlNodeType.Text or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                section.Append(reader.Value);
            if (section.Length > 80_000) throw new InvalidDataException("A section exceeds 80,000 characters.");
        }

        if (material.Format == DocumentFormat.Word)
        {
            Parse("word/document.xml", ReadText);
            Finish();
        }
        else
        {
            // Presentation order need not be the order of slide filenames.
            var slides = new Dictionary<string, string>();
            Parse("ppt/_rels/presentation.xml.rels", reader =>
            {
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "Relationship" ||
                    reader.GetAttribute("TargetMode") == "External" || reader.GetAttribute("Id") is not { } id ||
                    reader.GetAttribute("Target") is not { } target) return;
                var name = target.StartsWith("/ppt/", StringComparison.Ordinal) ? target[5..] : target;
                if (Regex.IsMatch(name, @"\Aslides/slide[0-9]+\.xml\z")) slides.Add(id, "ppt/" + name);
            });
            var order = new List<string>();
            Parse("ppt/presentation.xml", reader =>
            {
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "sldId") return;
                string? key = null;
                while (reader.MoveToNextAttribute())
                    if (reader.LocalName == "id" && reader.NamespaceURI.EndsWith("/relationships", StringComparison.Ordinal))
                        key = reader.Value;
                reader.MoveToElement();
                if (order.Count >= MaxPages || key is null || !slides.TryGetValue(key, out var name))
                    throw new InvalidDataException("A slide is missing or the presentation exceeds 750 slides.");
                order.Add(name);
            });
            foreach (var part in order)
            {
                Parse(part, ReadText);
                Finish(keepEmpty: true);
            }
        }
        if (!material.Pages.Any(p => p.Length > 0))
            throw new InvalidDataException("No readable text found. Export image-based documents to PDF first.");
        return material;
    }
}
