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
    // Older libraries also include this array. An unrelated JSON object must never open as an empty library.
    [System.Text.Json.Serialization.JsonRequired]
    public List<Workspace> Workspaces { get; set; } = [];
    public AppLanguage Language { get; set; }
    public HashSet<Guid> DailyBackups { get; set; } = [];
    public Guid? ActiveWorkspace { get; set; }
    public ApiSettings Api { get; set; } = new();
    public List<ApiCharge> Charges { get; set; } = [];
}

internal sealed class Workspace
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public int? Cover { get; set; }
    public List<Material> Materials { get; set; } = [];
    public LearningPlan? LearningPlan { get; set; }
    public StudyRecord Study { get; set; } = new();
    // Keep legacy study records available for workspace and backup round trips.
    public List<StudyGoal> Goals { get; set; } = [];
    public List<Conversation> Chats { get; set; } = [];
    public List<Evidence> Evidence { get; set; } = [];
    public List<ChatMessage> Meta { get; set; } = [];
    public string Notes { get; set; } = "";
    public DateOnly? Exam { get; set; }
}

internal sealed partial class Material
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Hash { get; set; } = "";
    public List<int>? VisualPages { get; set; }
    public List<string> Pages { get; set; } = [];
}

internal sealed record StudyGoal(Guid Id, Guid MaterialId, int Page, string Text);
internal sealed record SourceRef(Guid MaterialId, int Page);
internal sealed record Evidence(Guid GoalId, string Answer, int Score, string Feedback, DateTimeOffset Created, bool SelfRated = false);
internal sealed record ChatMessage(string Role, string Text, List<SourceRef> Sources)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? MemoryKey { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool HadImage { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool UsedGeneralKnowledge { get; init; }
}
internal sealed record ApiCharge(Guid Id, string Month, decimal Amount)
{
    // Older entries did not distinguish estimates from settled usage. Preserve their amount.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? ReservedAt { get; init; }
}

internal sealed class Conversation
{
    public const string DefaultTitle = "Neuer Chat";
    public bool Pinned { get; set; }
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

internal sealed partial class StudyStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    internal string StatePath { get; }
    private readonly string materialsPath;
    public StudyData Data { get; }

    public StudyStore(string root) : this(root, recovery: false) { }

    private StudyStore(string root, bool recovery)
    {
        materialsPath = Directory.CreateDirectory(Path.Combine(root, "PDF")).FullName;
        StatePath = Path.GetFullPath(Path.Combine(root, StoragePaths.StateFile));
        if (recovery) { Data = new StudyData(); return; }
        try { Data = ReadState(StatePath, out loadedDigest); }
        catch (FileNotFoundException) { Data = new StudyData(); }
    }

    private static StudyData ReadState(string path, out byte[] digest)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        // Hash the same open file we parse, even if synchronisation replaces its directory entry.
        digest = SHA256.HashData(stream);
        stream.Position = 0;
        StudyData? data;
        try { data = JsonSerializer.Deserialize<StudyData>(stream); }
        catch (JsonException error)
        {
            throw new InvalidDataException("The saved library is not a complete JSON document.", error);
        }
        if (data is not { Workspaces: not null, Charges: not null, Api: { Model: not null, ChatGptModel: not null } } ||
            data.Charges.Any(c => c is null) || data.Workspaces.Any(w => !HasRequiredFields(w)) ||
            data.Workspaces.Select(w => w.Id).Distinct().Count() != data.Workspaces.Count)
            throw new InvalidDataException("Some required library data is missing or inconsistent.");
        data.DailyBackups ??= [];
        data.DailyBackups.IntersectWith(data.Workspaces.Select(w => w.Id));
        if (!Enum.IsDefined(data.Language)) data.Language = AppLanguage.Default;
        foreach (var item in data.Workspaces)
        {
            AssessmentMap.Upgrade(item);
            item.Study.UpgradeExam(item.Exam);
        }
        return data;
    }

    private static bool HasRequiredFields(Workspace? item) =>
        item is { Name: not null, Notes: not null, Materials: not null, Chats: not null, Meta: not null, Goals: not null, Evidence: not null } &&
        item.Materials.All(m => m is { Name: not null, Hash: not null, Pages: not null } && m.Pages.All(p => p is not null) && m.ValidExtras()) &&
        item.Materials.Select(m => m.Id).Distinct().Count() == item.Materials.Count &&
        (item.LearningPlan?.IsValid(item) ?? true) && item.Study is not null && item.Study.Valid() &&
        item.Goals.All(goal => goal is not null) && item.Evidence.All(entry => entry is not null) &&
        item.Chats.All(c => c is { Title: not null, Messages: not null }) &&
        item.Chats.SelectMany(c => c.Messages).Concat(item.Meta).All(m => m is
            { Text: not null, Role: not null, Sources: not null } && m.Sources.All(source => source is not null));

    public void Save() => WriteState(preserveDamaged: false);

    private void WriteState(bool preserveDamaged)
    {
        Directory.CreateDirectory(materialsPath);
        var temporary = StatePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            byte[] next;
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                JsonSerializer.Serialize(stream, Data, Json);
                stream.Flush(flushToDisk: true);
                stream.Position = 0;
                next = SHA256.HashData(stream);
            }
            using var guard = WriterLock();
            if (preserveDamaged)
            {
                // A retry or sync might have repaired the original while the user was choosing a ZIP.
                // Only an invalid file can be replaced, and only while preserving its exact contents.
                try { ReadState(StatePath, out _); }
                catch (InvalidDataException)
                {
                    var preserved = Path.Combine(Path.GetDirectoryName(StatePath)!,
                        $"Workspaces-unreadable-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");
                    File.Replace(temporary, StatePath, preserved);
                    loadedDigest = next;
                    return;
                }
                throw new InvalidOperationException("The library can be read again. Choose Try again to reopen it.");
            }
            PublishState(temporary, next);
        }
        finally { File.Delete(temporary); }
    }

    public string PdfPath(Guid id) => Path.Combine(materialsPath, id.ToString("N") + ".pdf");

    // Enumerate lazily so choosing several large PDFs does not retain every file in memory.
    public (int Added, int Repaired) CommitImport(Workspace workspace,
        IEnumerable<(Material Material, byte[] Pdf)> incoming, CancellationToken cancel = default)
    {
        Directory.CreateDirectory(materialsPath);
        var added = new List<Material>();
        var written = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var occupied = Data.Workspaces.SelectMany(w => w.Materials).Select(m => m.Id).ToHashSet();
        try
        {
            foreach (var (material, bytes) in incoming)
            {
                cancel.ThrowIfCancellationRequested();
                if (!seen.Add(material.Hash)) continue;
                var matches = workspace.Materials.Where(m => material.Hash.Length > 0 &&
                    m.Hash.Equals(material.Hash, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matches.Length > 0)
                {
                    // Keep the original IDs and names. Existing citations now work without editing chat history.
                    var missing = matches.Where(match => !File.Exists(OriginalPath(match))).ToArray();
                    if (missing.Length == 0) continue;
                    // A repair-only import does not save the library again. Do not silently
                    // recreate a file that a newer copy of the library has removed.
                    EnsureCurrent("The library changed elsewhere. Reopen the app before relinking files.");
                    foreach (var match in missing) WriteOriginal(match, bytes);
                    continue;
                }
                if (!occupied.Add(material.Id)) throw new InvalidDataException("A PDF with this ID already exists.");
                WriteOriginal(material, bytes);
                added.Add(material);
            }
            cancel.ThrowIfCancellationRequested();
            if (added.Count > 0)
            {
                workspace.Materials.AddRange(added);
                Save();
            }
            return (added.Count, written.Count - added.Count);
        }
        catch (Exception error)
        {
            foreach (var material in added) workspace.Materials.Remove(material);
            // A conflict snapshot already references the new originals. Keep those files
            // available to its recovery path even though the live operation is rolled back.
            if (error is not LibraryConflictException)
                foreach (var file in written) File.Delete(file);
            throw;
        }

        void WriteOriginal(Material document, byte[] bytes)
        {
            var path = OriginalPath(document);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var pdf = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            written.Add(path);
            for (int index = 0; index < bytes.Length; index += 65536)
            {
                cancel.ThrowIfCancellationRequested();
                pdf.Write(bytes, index, Math.Min(65536, bytes.Length - index));
            }
            pdf.Flush(flushToDisk: true);
        }
    }

    public void SaveLearningPlan(Workspace workspace, LearningPlan completed, Guid? addition = null)
    {
        bool expected = addition is { } id && workspace.LearningPlan is { NeedsUpdate: false } prior
            ? !prior.Documents.Contains(id) && completed.Documents.ToHashSet().SetEquals(prior.Documents.Append(id))
            : completed.Current(workspace);
        if (!Data.Workspaces.Contains(workspace) || !expected || !completed.IsValid(workspace) ||
            completed.Objectives.Count == 0)
            throw new InvalidDataException("Die Lernziele passen nicht mehr zu den Dokumenten. Starte die Auswertung erneut.");
        var previous = workspace.LearningPlan;
        workspace.LearningPlan = completed;
        try { Save(); }
        catch { workspace.LearningPlan = previous; throw; }
    }

    public bool RemoveMaterial(Workspace workspace, Material material)
    {
        int index = workspace.Materials.IndexOf(material);
        if (!Data.Workspaces.Contains(workspace) || index < 0) throw new InvalidOperationException("The PDF is no longer in this workspace.");
        var previousPlan = workspace.LearningPlan;
        var previousGoals = workspace.Goals;
        var previousEvidence = workspace.Evidence;
        var goals = previousGoals.Where(g => g.MaterialId == material.Id).Select(g => g.Id).ToHashSet();
        var links = workspace.Chats.SelectMany(chat => chat.Messages).Concat(workspace.Meta)
            .Where(message => message.Sources.Any(source => source.MaterialId == material.Id))
            .Select(message => (List: message.Sources, Before: message.Sources.ToArray())).ToArray();
        workspace.LearningPlan = previousPlan?.Without(material.Id);
        workspace.Materials.RemoveAt(index);
        workspace.Goals = previousGoals.Where(goal => goal.MaterialId != material.Id).ToList();
        workspace.Evidence = previousEvidence.Where(answer => !goals.Contains(answer.GoalId)).ToList();
        foreach (var link in links) link.List.RemoveAll(source => source.MaterialId == material.Id);
        try { Save(); }
        catch
        {
            workspace.Materials.Insert(index, material);
            workspace.LearningPlan = previousPlan;
            workspace.Goals = previousGoals;
            workspace.Evidence = previousEvidence;
            foreach (var link in links)
            {
                link.List.Clear();
                link.List.AddRange(link.Before);
            }
            throw;
        }
        if (Data.Workspaces.Any(item => item.Materials.Any(m => m.Id == material.Id))) return true;
        try { File.Delete(OriginalPath(material)); return true; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    public bool DeleteWorkspace(Workspace workspace)
    {
        var position = Data.Workspaces.IndexOf(workspace);
        var previous = Data.ActiveWorkspace;
        var backedUp = Data.DailyBackups.Remove(workspace.Id);
        Data.Workspaces.RemoveAt(position);
        if (previous == workspace.Id) Data.ActiveWorkspace = Data.Workspaces.FirstOrDefault()?.Id;
        try { Save(); }
        catch
        {
            Data.Workspaces.Insert(position, workspace);
            if (backedUp) Data.DailyBackups.Add(workspace.Id);
            Data.ActiveWorkspace = previous;
            throw;
        }
        var complete = true;
        try { if (File.Exists(MemoryPath(workspace))) File.Delete(MemoryPath(workspace)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { complete = false; }
        var retained = Data.Workspaces.SelectMany(item => item.Materials).Select(material => material.Id).ToHashSet();
        foreach (var material in workspace.Materials)
        {
            if (retained.Contains(material.Id)) continue;
            try { File.Delete(OriginalPath(material)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { complete = false; }
        }
        return complete;
    }

    private const long MaxMetadata = 128L * 1024 * 1024;
    private const long MaxBackupPdfs = 60L * Documents.MaxFileSize;

    public void Export(Workspace workspace, string destination, CancellationToken cancel = default) =>
        ExportCopy(workspace, destination, cancel, null);

    private void ExportCopy(Workspace workspace, string destination, CancellationToken cancel, DailySlot? slot)
    {
        // An export after reopening the library must use the current workspace and its matching memory.
        workspace = Data.Workspaces.SingleOrDefault(w => w.Id == workspace.Id)
            ?? throw new InvalidOperationException("This workspace is no longer available.");
        var target = Path.GetFullPath(destination);
        if (!string.Equals(Path.GetExtension(target), ".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a file name ending in .zip.");
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            cancel.ThrowIfCancellationRequested();
            using (var stream = new FileStream(temporary, FileMode.CreateNew))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                using (var entry = archive.CreateEntry("Workspace.json").Open())
                    JsonSerializer.Serialize(entry, workspace, Json);
                ExportMemory(archive, workspace);
                if (slot is not null) WriteStamp(archive, slot);
                long remaining = MaxBackupPdfs;
                foreach (var material in workspace.Materials)
                {
                    using var source = File.Open(OriginalPath(material), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    CheckSize(source.Length, ref remaining);
                    using var targetPdf = archive.CreateEntry(material.ArchivePath, CompressionLevel.Fastest).Open();
                    CopyVerified(source, targetPdf, material, source.Length, cancel);
                }
            }
            // Apply the same validation on both sides before replacing a known-good backup.
            using (var archive = ZipFile.OpenRead(temporary)) ReadBackup(archive);
            cancel.ThrowIfCancellationRequested();
            if (slot is not null && ReadSlot(target, workspace.Id, cancel) != slot.Previous)
                throw new IOException("The daily backup changed during the export.");
            cancel.ThrowIfCancellationRequested();
            File.Move(temporary, target, overwrite: slot is null || slot.Previous is not null);
        }
        finally { File.Delete(temporary); }
    }

    private static Workspace ReadBackup(ZipArchive archive)
    {
        var metadata = archive.GetEntry("Workspace.json") ?? archive.GetEntry("Arbeitsbereich.json");
        if (metadata is null && archive.GetEntry(StoragePaths.StateFile) is not null)
            throw new InvalidDataException("This ZIP holds a complete library. Follow Upgrade.txt in the data folder to restore it. For one workspace, choose a workspace ZIP.");
        if (metadata is null || metadata.Length is <= 0 or > MaxMetadata)
            throw new InvalidDataException("The workspace metadata is missing or exceeds 128 MB.");
        using var json = metadata.Open();
        var item = JsonSerializer.Deserialize<Workspace>(json) ?? throw new InvalidDataException("The backup is empty.");
        if (!HasRequiredFields(item) || string.IsNullOrWhiteSpace(item.Name))
            throw new InvalidDataException("The backup contains invalid materials.");
        _ = BackupMemory(archive, item);
        var materials = item.Materials.ToDictionary(m => m.Id);
        if (item.Goals.Any(goal => goal is null || !materials.ContainsKey(goal.MaterialId)) ||
            item.Chats.SelectMany(chat => chat.Messages).Concat(item.Meta).SelectMany(message => message.Sources)
                .Any(source => !materials.TryGetValue(source.MaterialId, out var material) ||
                    source.Page < 1 || source.Page > material.Pages.Count))
            throw new InvalidDataException("The backup refers to an unavailable source.");
        long remaining = MaxBackupPdfs;
        foreach (var material in item.Materials)
        {
            var entry = archive.GetEntry(material.ArchivePath);
            CheckSize(entry?.Length ?? 0, ref remaining);
        }
        return item;
    }

    private static void CheckSize(long length, ref long remaining)
    {
        if (length is <= 0 or > Documents.MaxFileSize)
            throw new InvalidDataException("A document is missing, empty or larger than 40 MB.");
        if (length > remaining)
            throw new InvalidDataException("The original files in a backup may total up to 2,400 MB.");
        remaining -= length;
    }

    private static void CopyVerified(Stream source, Stream target, Material material, long size, CancellationToken cancel)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        long written = 0;
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            cancel.ThrowIfCancellationRequested();
            written += read;
            if (written > size) throw new InvalidDataException("A file is larger than expected.");
            hash.AppendData(buffer, 0, read);
            target.Write(buffer, 0, read);
        }
        if (written != size || !string.Equals(Convert.ToHexString(hash.GetHashAndReset()), material.Hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"“{material.Name}” does not match its saved checksum.");
    }

    public Workspace Restore(string path, CancellationToken cancel = default) =>
        Restore(path, cancel, preserveDamaged: false);

    internal static StudyStore RecoverLibrary(string root, string archive, CancellationToken cancel)
    {
        var fresh = new StudyStore(root, recovery: true);
        fresh.Restore(archive, cancel, preserveDamaged: true);
        return fresh;
    }

    private string RestoredName(string original)
    {
        var taken = Data.Workspaces.Select(w => w.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains(original.Trim())) return original;

        for (int copy = 1; ; copy++)
        {
            var suffix = copy == 1 ? " (restored)" : $" (restored {copy})";
            var length = Math.Min(90 - suffix.Length, original.Length);
            if (length > 0 && char.IsHighSurrogate(original[length - 1])) length--;
            var name = original[..length].TrimEnd() + suffix;
            if (!taken.Contains(name)) return name;
        }
    }

    private Workspace Restore(string path, CancellationToken cancel, bool preserveDamaged)
    {
        cancel.ThrowIfCancellationRequested();
        using var archive = ZipFile.OpenRead(path);
        var item = ReadBackup(archive);
        return InstallCopy(item, BackupMemory(archive, item), archive, cancel, preserveDamaged);
    }

    private Workspace InstallCopy(Workspace item, StudyMemory memory, ZipArchive? archive,
        CancellationToken cancel, bool preserveDamaged)
    {
        bool profileCreated = false;
        var ids = new Dictionary<Guid, Guid>();
        var files = new List<string>();
        var previous = Data.ActiveWorkspace;
        item.Id = Guid.NewGuid();
        item.Name = RestoredName(item.Name);
        Directory.CreateDirectory(materialsPath);
        try
        {
            foreach (var material in item.Materials)
            {
                cancel.ThrowIfCancellationRequested();
                var newId = Guid.NewGuid();
                // ZIPs must contain every original. Local conflicts may outlive a synced
                // deletion. In that case keep the text and allow relinking the file later.
                var entry = archive?.GetEntry(material.ArchivePath);
                if (archive is not null && entry is null) throw new InvalidDataException("A backup document is missing.");
                using var source = entry is null ? OpenConflictDocument(material) : entry.Open();
                if (source is not null)
                {
                    var file = OriginalPath(material, newId);
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    try
                    {
                        using var target = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                        files.Add(file);
                        CopyVerified(source, target, material, entry?.Length ?? source.Length, cancel);
                    }
                    catch (InvalidDataException) when (archive is null)
                    {
                        File.Delete(file);
                        files.Remove(file);
                    }
                }
                ids.Add(material.Id, newId);
                material.Id = newId;
            }
            item.LearningPlan = item.LearningPlan?.Remap(ids);
            AssessmentMap.Upgrade(item);
            item.Study.UpgradeExam(item.Exam);
            item.Goals = item.Goals.Select(g => g with { MaterialId = ids[g.MaterialId] }).ToList();
            foreach (var message in item.Chats.SelectMany(chat => chat.Messages).Concat(item.Meta))
                for (var index = 0; index < message.Sources.Count; index++)
                {
                    var source = message.Sources[index];
                    message.Sources[index] = source with { MaterialId = ids[source.MaterialId] };
                }
            cancel.ThrowIfCancellationRequested();
            Data.Workspaces.Add(item);
            if (memory.HasData)
            {
                WriteMemory(item, memory);
                profileCreated = true;
            }
            Data.ActiveWorkspace = item.Id;
            WriteState(preserveDamaged);
            return item;
        }
        catch (Exception error)
        {
            Data.Workspaces.Remove(item);
            Data.ActiveWorkspace = previous;
            if (error is not LibraryConflictException)
            {
                if (profileCreated) File.Delete(MemoryPath(item));
                foreach (var file in files) File.Delete(file);
            }
            throw;
        }
    }
}

internal static partial class Documents
{
    internal const int MaxFileSize = 40 * 1024 * 1024;
    private const int MaxPages = 750;
    private static readonly HashSet<string> CommonTerms = new(StringComparer.OrdinalIgnoreCase)
    {
        "about", "answer", "could", "describe", "explain", "from", "learning", "objective",
        "question", "should", "these", "this", "those", "what", "with", "would",
        "anhand", "aufgabe", "beispiel", "beispielen", "beurteilen", "bewerte", "bitte",
        "diese", "diesem", "diesen", "dieses", "erkläre", "erklären", "frage", "hilfe",
        "kann", "kannst", "kontrollfrage", "lernziel", "meine", "nennen", "sowie", "stelle", "thema",
        "verwendung", "welche", "welchen", "wissen", "würde", "zeigen", "zwischen",
        "an", "are", "and", "can", "do", "for", "how", "in", "is", "of", "on", "the", "to", "use", "why", "you",
        "als", "auch", "auf", "aus", "bei", "das", "dem", "den", "der", "des", "die", "du", "ein", "eine", "einen",
        "es", "für", "hat", "ich", "im", "ist", "man", "mir", "mit", "oder", "sind", "und", "von", "was", "wie",
        "wo", "zu", "zum", "zur", "meinen", "pdf", "pdfs", "unterlagen", "dokumente", "files", "sources", "course",
        "summarize", "summarise", "summary", "overview", "überblick", "zusammenfassung", "fasse", "zusammen"
    };

    public static (Material Material, byte[] Pdf) Read(string path, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        using var source = File.OpenRead(path);
        if (source.Length is <= 0 or > MaxFileSize)
            throw new InvalidDataException("Documents must be between 1 byte and 40 MB.");
        var bytes = new byte[(int)source.Length];
        source.ReadExactly(bytes);
        cancel.ThrowIfCancellationRequested();
        if (!Supported(path)) throw new InvalidDataException("Choose a PDF, DOCX or PPTX file.");
        if (!Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            return (ReadOffice(path, bytes, cancel), bytes);
        using var pdf = PdfDocument.Open(bytes);
        if (pdf.NumberOfPages == 0) throw new InvalidDataException("The document has no readable pages.");
        if (pdf.NumberOfPages > MaxPages)
            throw new InvalidDataException($"A PDF may contain up to {MaxPages} pages.");

        var material = new Material
        {
            Name = Path.GetFileName(path),
            Hash = Convert.ToHexString(SHA256.HashData(bytes)),
            VisualPages = []
        };
        foreach (var page in pdf.GetPages())
        {
            cancel.ThrowIfCancellationRequested();
            var content = ContentOrderTextExtractor.GetText(page).Trim();
            if (content.Length > 80_000)
                throw new InvalidDataException("A PDF page contains more than 80,000 characters.");
            material.Pages.Add(content);
            if (GoalPages.NeedsImage(page, content)) material.VisualPages.Add(page.Number);
        }
        return (material, bytes);
    }

    public static List<(SourceRef Source, string Name, string Excerpt)> FindSources(
        Workspace workspace, string query)
    {
        var words = Words().Matches(query).Select(m => m.Value).ToArray();
        var terms = words.Where(term => !CommonTerms.Contains(term))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(30).ToArray();
        if (terms.Length == 0)
        {
            if (!words.Any(word => OverviewTerms.Contains(word))) return [];
            // Sample across documents first. Only an explicit overview can return untargeted excerpts.
            return workspace.Materials.SelectMany(m =>
                    m.Pages.Select((text, index) => (m, text, index)).Where(p => !string.IsNullOrWhiteSpace(p.text))
                        .Take(4).Select((page, order) => (page, order)))
                .OrderBy(hit => hit.order).Take(4)
                .Select(hit => (new SourceRef(hit.page.m.Id, hit.page.index + 1), hit.page.m.Name,
                    ExtractSnippet(hit.page.text, []))).ToList();
        }
        return workspace.Materials
            .SelectMany(m => m.Pages.Select((text, p) => new
            {
                Material = m, Page = p + 1, Text = text,
                Score = terms.Sum(term => MatchScore(text, term))
            }))
            .Where(row => row.Score > 0)
            .OrderByDescending(row => row.Score).Take(4)
            .Select(row => (new SourceRef(row.Material.Id, row.Page), row.Material.Name,
                ExtractSnippet(row.Text, terms))).ToList();
    }

    private static readonly HashSet<string> OverviewTerms = new(StringComparer.OrdinalIgnoreCase)
    {
        "summary", "summarize", "summarise", "overview", "überblick", "zusammenfassung", "zusammen"
    };

    private static int MatchScore(string text, string term)
    {
        int index = FindTerm(text, term);
        if (index < 0) return 0;
        return index < 100 ? 5 : 4;
    }

    // Keep short technical terms (IP, DNS, LAN) without matching the middle of an unrelated word.
    private static int FindTerm(string text, string term)
    {
        for (int start = 0; start < text.Length;)
        {
            int index = text.IndexOf(term, start, StringComparison.OrdinalIgnoreCase);
            if (index < 0 || term.Length > 3) return index;
            int end = index + term.Length;
            if ((index == 0 || !char.IsLetterOrDigit(text[index - 1])) && (end == text.Length || !char.IsLetter(text[end])))
                return index;
            start = end;
        }
        return -1;
    }

    private static string ExtractSnippet(string text, string[] terms)
    {
        if (text.Length <= 1800) return text;
        var match = terms.Select(word => FindTerm(text, word))
            .Where(index => index >= 0).DefaultIfEmpty(0).Min();
        var start = Math.Clamp(match - 250, 0, text.Length - 1800);
        if (char.IsLowSurrogate(text[start])) start--;
        return text.Substring(start, char.IsHighSurrogate(text[start + 1799]) ? 1799 : 1800);
    }

    [GeneratedRegex(@"[\p{L}\d]{2,}")]
    private static partial Regex Words();
}
