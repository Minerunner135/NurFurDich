using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace NurFurDich;

internal sealed class StudyData
{
    public List<Workspace> Workspaces { get; set; } = [];
    public Guid? ActiveWorkspace { get; set; }
    public ApiSettings Api { get; set; } = new();
    public List<ApiCharge> Charges { get; set; } = [];
}

internal sealed class Workspace
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public List<Material> Materials { get; set; } = [];
    // Keep legacy study records available for workspace and backup round trips.
    public List<StudyGoal> Goals { get; set; } = [];
    public List<Conversation> Chats { get; set; } = [];
    public List<Evidence> Evidence { get; set; } = [];
    public List<ChatMessage> Meta { get; set; } = [];
    public string Notes { get; set; } = "";
    public DateOnly? Exam { get; set; }
}

internal sealed class Material
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Hash { get; set; } = "";
    public List<string> Pages { get; set; } = [];
}

internal sealed record StudyGoal(Guid Id, Guid MaterialId, int Page, string Text);
internal sealed record SourceRef(Guid MaterialId, int Page);
internal sealed record Evidence(Guid GoalId, string Answer, int Score, string Feedback, DateTimeOffset Created, bool SelfRated = false);
internal sealed record ChatMessage(string Role, string Text, List<SourceRef> Sources);
internal sealed record ApiCharge(Guid Id, string Month, decimal Amount);

internal sealed class Conversation
{
    public const string DefaultTitle = "Neuer Chat";
    public string Title { get; set; } = DefaultTitle;
    public List<ChatMessage> Messages { get; set; } = [];
}

internal sealed class ApiSettings
{
    public string Model { get; set; } = "gpt-5.4-mini";
    public bool UseChatGptPlan { get; set; }
    public string ChatGptModel { get; set; } = "";
    public decimal Budget { get; set; }
    public decimal InputPrice { get; set; }
    public decimal OutputPrice { get; set; }
    public bool ShareSources { get; set; }
}

internal sealed class StudyStore
{
    private const int MaxBackupMetadataBytes = 60_000_000;
    private const int MaxPdfBytes = 40 * 1024 * 1024;
    // Keep the original worst-case PDF byte budget while allowing more small files.
    private const long MaxBackupPdfBytes = 60L * MaxPdfBytes;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    internal string StatePath { get; }
    private readonly string materialsPath;
    public StudyData Data { get; }

    public StudyStore(string root)
    {
        Directory.CreateDirectory(root);
        materialsPath = Directory.CreateDirectory(Path.Combine(root, "PDF")).FullName;
        StatePath = Path.Combine(root, StoragePaths.StateFile);
        Data = File.Exists(StatePath)
            ? JsonSerializer.Deserialize<StudyData>(File.ReadAllText(StatePath))
                ?? throw new InvalidDataException("The local data file is empty.")
            : new StudyData();
    }

    public void Save()
    {
        var temporary = StatePath + ".tmp";
        using (var stream = File.Create(temporary))
        {
            JsonSerializer.Serialize(stream, Data, Json);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, StatePath, overwrite: true);
    }

    public string PdfPath(Guid id) => Path.Combine(materialsPath, id.ToString("N") + ".pdf");

    public void CommitImport(Workspace workspace, IReadOnlyList<(Material Material, byte[] Pdf)> incoming)
    {
        var written = new List<Guid>();
        try
        {
            foreach (var item in incoming)
            {
                written.Add(item.Material.Id);
                File.WriteAllBytes(PdfPath(item.Material.Id), item.Pdf);
            }
            workspace.Materials.AddRange(incoming.Select(item => item.Material));
            Save();
        }
        catch
        {
            workspace.Materials.RemoveAll(material => written.Contains(material.Id));
            foreach (var id in written) File.Delete(PdfPath(id));
            throw;
        }
    }

    public void DeleteWorkspace(Workspace workspace)
    {
        var position = Data.Workspaces.IndexOf(workspace);
        var previous = Data.ActiveWorkspace;
        Data.Workspaces.RemoveAt(position);
        Data.ActiveWorkspace = Data.Workspaces.FirstOrDefault()?.Id;
        try { Save(); }
        catch
        {
            Data.Workspaces.Insert(position, workspace);
            Data.ActiveWorkspace = previous;
            throw;
        }
        foreach (var material in workspace.Materials) File.Delete(PdfPath(material.Id));
    }

    public void Export(Workspace workspace, string destination)
    {
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                using (var entry = archive.CreateEntry("Workspace.json").Open())
                    JsonSerializer.Serialize(entry, workspace, Json);
                foreach (var material in workspace.Materials)
                    archive.CreateEntryFromFile(PdfPath(material.Id), $"PDF/{material.Id:N}.pdf");
            }
            using (var backup = ZipFile.OpenRead(temporary))
            {
                BackupMetadata(backup);
                BackupPdfs(backup, workspace);
            }
            File.Move(temporary, destination, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    public Workspace Restore(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        using var json = BackupMetadata(archive).Open();
        var item = JsonSerializer.Deserialize<Workspace>(json) ?? throw new InvalidDataException("The backup is empty.");
        var pdfs = BackupPdfs(archive, item);

        var ids = new Dictionary<Guid, Guid>();
        var files = new List<Guid>();
        var previous = Data.ActiveWorkspace;
        item.Id = Guid.NewGuid();
        try
        {
            foreach (var (material, entry) in item.Materials.Zip(pdfs))
            {
                var newId = Guid.NewGuid();
                files.Add(newId);
                CopyBackupPdf(entry, PdfPath(newId));
                using (var restored = File.OpenRead(PdfPath(newId)))
                {
                    if (Convert.ToHexString(SHA256.HashData(restored)) != material.Hash)
                        throw new InvalidDataException("A PDF does not match its saved checksum.");
                }
                ids.Add(material.Id, newId);
                material.Id = newId;
            }
            item.Goals = item.Goals.Select(g => g with { MaterialId = ids[g.MaterialId] }).ToList();
            foreach (var message in item.Chats.SelectMany(chat => chat.Messages).Concat(item.Meta))
                for (var index = 0; index < message.Sources.Count; index++)
                {
                    var source = message.Sources[index];
                    message.Sources[index] = source with { MaterialId = ids[source.MaterialId] };
                }
            Data.Workspaces.Add(item);
            Data.ActiveWorkspace = item.Id;
            Save();
            return item;
        }
        catch
        {
            Data.Workspaces.Remove(item);
            Data.ActiveWorkspace = previous;
            foreach (var id in files) File.Delete(PdfPath(id));
            throw;
        }
    }

    private static ZipArchiveEntry BackupMetadata(ZipArchive archive)
    {
        var metadata = archive.GetEntry("Workspace.json") ?? archive.GetEntry("Arbeitsbereich.json");
        if (metadata is null || metadata.Length > MaxBackupMetadataBytes)
            throw new InvalidDataException("The backup contains no readable workspace data.");
        return metadata;
    }

    private static List<ZipArchiveEntry> BackupPdfs(ZipArchive archive, Workspace workspace)
    {
        if (string.IsNullOrWhiteSpace(workspace.Name) ||
            workspace.Materials.Select(material => material.Id).Distinct().Count() != workspace.Materials.Count)
            throw new InvalidDataException("The backup contains invalid materials.");

        var pdfs = new List<ZipArchiveEntry>(workspace.Materials.Count);
        var remaining = MaxBackupPdfBytes;
        foreach (var material in workspace.Materials)
        {
            var entry = archive.GetEntry($"PDF/{material.Id:N}.pdf");
            if (entry is null || entry.Length is <= 0 or > MaxPdfBytes)
                throw new InvalidDataException("The backup is missing a valid PDF.");
            if (entry.Length > remaining)
                throw new InvalidDataException("The backup contains too much PDF data.");
            remaining -= entry.Length;
            pdfs.Add(entry);
        }
        return pdfs;
    }

    private static void CopyBackupPdf(ZipArchiveEntry entry, string destination)
    {
        using var source = entry.Open();
        using var target = File.Create(destination);
        Span<byte> buffer = stackalloc byte[8192];
        for (var remaining = entry.Length; remaining > 0;)
        {
            var chunk = buffer[..(int)Math.Min(remaining, buffer.Length)];
            source.ReadExactly(chunk);
            target.Write(chunk);
            remaining -= chunk.Length;
        }
        if (source.ReadByte() != -1)
            throw new InvalidDataException("A PDF does not match its saved size.");
    }
}

internal static partial class Documents
{
    private const int MaxFileSize = 40 * 1024 * 1024;
    private const int MaxPages = 750;
    private static readonly HashSet<string> CommonTerms = new(StringComparer.OrdinalIgnoreCase)
    {
        "about", "answer", "could", "describe", "explain", "from", "learning", "objective",
        "question", "should", "these", "this", "those", "what", "with", "would",
        "anhand", "aufgabe", "beispiel", "beispielen", "beurteilen", "bewerte", "bitte",
        "diese", "diesem", "diesen", "dieses", "erkläre", "erklären", "frage", "hilfe",
        "kann", "kannst", "kontrollfrage", "lernziel", "meine", "nennen", "sowie", "stelle", "thema",
        "verwendung", "welche", "welchen", "wissen", "würde", "zeigen", "zwischen"
    };

    public static (Material Material, byte[] Pdf) Read(string path)
    {
        using var source = File.OpenRead(path);
        if (source.Length is <= 0 or > MaxFileSize)
            throw new InvalidDataException("PDFs must be between 1 byte and 40 MB.");
        var bytes = new byte[(int)source.Length];
        source.ReadExactly(bytes);
        using var pdf = PdfDocument.Open(bytes);
        if (pdf.NumberOfPages > MaxPages)
            throw new InvalidDataException($"A PDF may contain up to {MaxPages} pages.");

        var material = new Material
        {
            Name = Path.GetFileName(path),
            Hash = Convert.ToHexString(SHA256.HashData(bytes))
        };
        foreach (var page in pdf.GetPages())
        {
            var content = ContentOrderTextExtractor.GetText(page).Trim();
            if (content.Length > 80_000)
                throw new InvalidDataException("A PDF page contains more than 80,000 characters.");
            material.Pages.Add(content);
        }
        return (material, bytes);
    }

    public static List<(SourceRef Source, string Name, string Excerpt)> FindSources(
        Workspace workspace, string query)
    {
        var terms = Words().Matches(query)
            .Select(m => m.Value).Where(term => !CommonTerms.Contains(term))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(30).ToArray();
        return workspace.Materials
            .SelectMany(m => m.Pages.Select((text, p) => new
            {
                Material = m, Page = p + 1, Text = text,
                Score = terms.Count(term => text.Contains(term, StringComparison.OrdinalIgnoreCase))
            }))
            .Where(row => row.Score > 0 && row.Text.Length != 0)
            .OrderByDescending(row => row.Score).Take(4)
            .Select(row => (new SourceRef(row.Material.Id, row.Page), row.Material.Name,
                ExtractSnippet(row.Text, terms))).ToList();
    }

    private static string ExtractSnippet(string text, string[] terms)
    {
        if (text.Length <= 1800) return text;
        var match = terms.Select(word => text.IndexOf(word, StringComparison.OrdinalIgnoreCase))
            .Where(index => index >= 0).DefaultIfEmpty(0).Min();
        var start = Math.Clamp(match - 250, 0, text.Length - 1800);
        return text.Substring(start, 1800);
    }

    [GeneratedRegex(@"[\p{L}\d]{4,}")]
    private static partial Regex Words();
}
