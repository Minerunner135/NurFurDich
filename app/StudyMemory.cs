using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace NurFurDich;

internal sealed record MemoryHint(string Kind, string Summary, string Quote);
internal sealed record MemoryProof(Guid Message, int Offset, int Length);
internal sealed record MemoryEntry(Guid Id, string Kind, string Summary, bool Approved,
    DateTimeOffset Updated, MemoryProof? Proof = null);

internal sealed record StudyMemory(bool Collect, bool Share, List<MemoryEntry> Entries)
{
    // A local edit (including a suggestion) retains the exact revision it was based on.
    // A ZIP import starts a new profile and must never inherit the original workspace's consent.
    [System.Text.Json.Serialization.JsonIgnore]
    internal Guid? Origin { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal byte[]? FileHash { get; init; }

    internal const int Limit = 200;
    internal static StudyMemory Empty => new(false, false, []);
    internal static readonly Dictionary<string, string> Categories = new()
    {
        ["strength"] = "Strength", ["gap"] = "Learning gap", ["mistake"] = "Recurring mistake",
        ["concept"] = "Understood concept", ["preference"] = "Study preference"
    };

    internal bool HasData => Collect || Share || Entries.Count != 0;

    internal string? TutorContext()
    {
        if (!Share) return null;
        var approved = Entries.Where(e => e.Approved).OrderByDescending(e => e.Updated).Take(12)
            .Select(e => new { kind = e.Kind, note = e.Summary }).ToArray();
        return approved.Length == 0 ? null : JsonSerializer.Serialize(approved);
    }

    internal StudyMemory? Suggest(MemoryHint? hint, ChatMessage answer)
    {
        if (!Collect || Entries.Count >= Limit || answer is not { Role: "Du", MemoryKey: { } message } ||
            hint is not { Kind: not null, Summary: not null, Quote: not null } || !Categories.ContainsKey(hint.Kind))
            return null;
        string quote = hint.Quote.Trim();
        string summary = hint.Summary.Trim();
        int offset = answer.Text.IndexOf(quote, StringComparison.Ordinal);
        if (quote.Length is < 3 or > 240 || offset < 0 || !ValidText(summary) ||
            Entries.Any(e => string.Equals(e.Summary, summary, StringComparison.OrdinalIgnoreCase) ||
                e.Proof?.Message == message)) return null;
        var entry = new MemoryEntry(Guid.NewGuid(), hint.Kind, summary, false, DateTimeOffset.UtcNow,
            new(message, offset, quote.Length));
        return this with { Entries = [entry, .. Entries] };
    }

    internal static bool ValidText(string? value) =>
        value is { Length: > 0 and <= 180 } && !string.IsNullOrWhiteSpace(value) && !value.Any(char.IsControl);

    internal StudyMemory Validate(Workspace workspace, bool discardMissingProof = false)
    {
        if (Entries is null || Entries.Count > Limit || Entries.Any(e => e is null || e.Id == Guid.Empty ||
            e.Kind is null || !Categories.ContainsKey(e.Kind) || !ValidText(e.Summary) || (!e.Approved && e.Proof is null)) ||
            Entries.Select(e => e.Id).Distinct().Count() != Entries.Count)
            throw new InvalidDataException("These memory entries are incomplete.");
        if (!Entries.Any(e => e.Proof != null)) return this;
        var messages = workspace.Chats.SelectMany(c => c.Messages)
            .Where(m => m is { Role: "Du", MemoryKey: not null }).ToLookup(m => m.MemoryKey!.Value);
        bool Valid(MemoryProof? proof)
        {
            if (proof is null) return true;
            var matches = messages[proof.Message];
            return proof is { Offset: >= 0, Length: > 0 and <= 240 } && matches.Count() == 1 &&
                proof.Offset <= matches.First().Text.Length - proof.Length;
        }
        var kept = Entries.Where(e => Valid(e.Proof)).ToList();
        if (kept.Count == Entries.Count) return this;
        if (!discardMissingProof) throw new InvalidDataException("A memory entry points to an unavailable answer.");
        return this with { Entries = kept };
    }
}

internal sealed partial class StudyStore
{
    // Keep this opt-in profile separate from chat history. Missing profiles never enable sharing.
    private string MemoryPath(Workspace item) =>
        Path.Combine(Path.GetDirectoryName(StatePath)!, "Memory", $"{item.Id:N}.json");

    private static StudyMemory ParseMemory(Stream stream, Workspace item, bool local)
    {
        if (stream.CanSeek && stream.Length > 1_048_576)
            throw new InvalidDataException("Study memory is too large.");
        var profile = JsonSerializer.Deserialize<StudyMemory>(stream) ?? throw new InvalidDataException("Empty study memory.");
        return profile.Validate(item, discardMissingProof: local);
    }

    internal StudyMemory MemoryFor(Workspace item, bool prune = false)
    {
        if (!Data.Workspaces.Contains(item)) throw new InvalidOperationException("Unknown workspace.");
        var file = MemoryPath(item);
        StudyMemory memory;
        try
        {
            using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            memory = ParseMemory(stream, item, true);
            stream.Position = 0;
            memory = memory with { Origin = item.Id, FileHash = SHA256.HashData(stream) };
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return StudyMemory.Empty with { Origin = item.Id };
        }
        if (!prune) return memory;
        WriteMemory(item, memory);
        return MemoryFor(item);
    }

    private static IOException MemoryChanged() =>
        new("Study memory changed elsewhere. Reopen Study → Memory and check your choices.");

    internal void EnsureMemoryCurrent(Workspace item, StudyMemory? snapshot)
    {
        if (snapshot is null || (!snapshot.Collect && (!snapshot.Share || !snapshot.Entries.Any(e => e.Approved)))) return;
        if (snapshot.Origin != item.Id || !Data.Workspaces.Contains(item)) throw MemoryChanged();
        // Consent and individual approvals can change independently of Workspaces.json.
        var current = MemoryFor(item);
        if (current.Share != snapshot.Share || current.Collect != snapshot.Collect ||
            !snapshot.Entries.SequenceEqual(current.Entries)) throw MemoryChanged();
    }

    internal void WriteMemory(Workspace item, StudyMemory memory)
    {
        if (!Data.Workspaces.Contains(item)) throw new InvalidOperationException("Unknown workspace.");
        if (memory.Origin is { } origin && origin != item.Id) throw MemoryChanged();
        memory.Validate(item);
        var file = MemoryPath(item);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var guard = WriterLock();
        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            if (memory.HasData)
            {
                using var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                JsonSerializer.Serialize(stream, memory, Json);
                stream.Flush(true);
            }
            if (memory.FileHash is not { } expected)
            {
                if (File.Exists(file)) throw MemoryChanged();
                if (memory.HasData) File.Move(temporary, file);
                return;
            }
            if (!expected.AsSpan().SequenceEqual(Digest(file))) throw MemoryChanged();
            // A sync client may replace the profile even while we hold our local writer lock.
            // Check the bytes actually replaced before discarding the old profile.
            var previous = temporary + ".previous";
            if (memory.HasData) File.Replace(temporary, file, previous);
            else File.Move(file, previous);
            if (!expected.AsSpan().SequenceEqual(Digest(previous)))
            {
                if (memory.HasData) File.Replace(previous, file, null);
                else File.Move(previous, file);
                throw MemoryChanged();
            }
            File.Delete(previous);
        }
        finally { File.Delete(temporary); }
    }

    private void ExportMemory(ZipArchive archive, Workspace item)
    {
        var profile = MemoryFor(item);
        if (profile.Entries.Count == 0) return;
        using var stream = archive.CreateEntry("Memory.json").Open();
        JsonSerializer.Serialize(stream, profile with { Share = false, Collect = false }, Json);
    }

    private static StudyMemory BackupMemory(ZipArchive archive, Workspace item)
    {
        if (archive.GetEntry("Memory.json") is not { } entry) return StudyMemory.Empty;
        if (entry.Length is <= 0 or > 1_048_576) throw new InvalidDataException("Invalid memory file.");
        using var stream = entry.Open();
        return ParseMemory(stream, item, false) with { Share = false, Collect = false };
    }
}
