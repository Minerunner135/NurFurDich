using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Input;

namespace NurFurDich;

internal static partial class StoragePaths
{
    internal const string StateFile = "Workspaces.json";
    private const string LegacyStateFile = "Arbeitsbereiche.json";
    private const string DataFolder = "NurFurDich-Data";
    private const string Version = "v2";
    internal const string Receipt = "Upgrade.txt";

    // Counting entries for the chooser should not keep documents and chat history in memory.
    private readonly record struct WorkspaceHeader;
    private sealed record Preview(WorkspaceHeader[]? Workspaces);

    // The old portable app can still run. It must never open or delete the new library's files.
    internal sealed record Library(string StatePath, string Root, string? Origin = null, bool Local = false)
    {
        public string Kind => (Local ? "Local app data" : "Documents") +
            (Origin == null ? "  ·  Current library" : "  ·  Earlier library");
        public string Details
        {
            get
            {
                try
                {
                    var date = File.GetLastWriteTime(StatePath);
                    using var file = File.Open(StatePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    if (JsonSerializer.Deserialize<Preview>(file)?.Workspaces is { } list)
                    {
                        var count = list.Length;
                        return $"{count} {(count == 1 ? "workspace" : "workspaces")}  ·  {date:g}";
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
                return "Unable to read the library";
            }
        }

        internal string Key => Hash(Path.GetFullPath(StatePath).ToUpperInvariant());
        internal string Stamp()
        {
            try
            {
                // A sync client may preserve file size and modification time on a replacement.
                // Only alternatives need this check. Ignore a timestamp-only sync update.
                using var file = File.Open(StatePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                return Hash($"{Key}/{Convert.ToHexString(SHA256.HashData(file))}");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // If it comes back, its real stamp will prompt for a choice again.
                return Key;
            }
        }

        internal bool Readable()
        {
            try
            {
                using var stream = File.Open(StatePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    internal sealed class Unavailable(string message, string location, Exception? inner = null)
        : IOException(message, inner)
    {
        internal string Location => location;
    }

    // Remember only a selection among discovered files. Never open a path read from preferences.
    private sealed record Choice(string Selected, string[] Alternatives);
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    internal static string PrepareUserData() => Resolve(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        StorageRecovery.ChooseLibrary, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift), StorageRecovery.UpgradeLibrary);

    private static string PrepareUserData(string documents, string local) => Resolve(documents, local);

    internal static string Resolve(string documents, string local,
        Func<IReadOnlyList<Library>, bool, Library?>? choose = null, bool reselect = false, Action<Library>? upgrade = null)
    {
        var main = Under(documents, DataFolder);
        var fallback = Under(local, DataFolder);
        var choiceFile = (fallback ?? main) is { } userFolder ? Path.Combine(userFolder, "LibraryChoice.json") : null;
        while (true)
        {
            var previous = ReadChoice(choiceFile);
            var incomplete = new List<Unavailable>();
            var libraries = FindLibraries(main, ["JustForYou-Data", "NurFurDich-Daten"], incomplete)
                .Concat(FindLibraries(fallback, ["NurFurDich"], incomplete, local: true))
                .DistinctBy(l => l.StatePath, StringComparer.OrdinalIgnoreCase).ToArray();
            if (libraries.Length == 0)
            {
                if (incomplete.Count > 0) throw incomplete[0];
                if (previous != null)
                    throw new Unavailable("The last library is unavailable. Reconnect its drive or wait for sync, then try again.", "");
                var fresh = Current(FirstRun(main, fallback));
                // Persist a first state even when the user closes the app before editing.
                // A later outage must not look like a clean install on this device.
                var first = new StudyStore(fresh.Root);
                if (!File.Exists(first.StatePath)) first.Save();
                Remember(choiceFile, fresh, []);
                return fresh.Root;
            }

            var active = libraries.FirstOrDefault(l => l.Origin == null && l.Key == previous?.Selected);
            bool missing = previous == null ? incomplete.Count > 0 : active == null || !active.Readable();
            bool ask = missing || (libraries.Length > 1 && (reselect || previous == null ||
                libraries.Any(l => l != active && l.Readable() && !previous.Alternatives.Contains(l.Stamp()))));
            Library selected;
            if (ask)
            {
                if (choose == null) throw new IOException("Choose a library before continuing.");
                var selection = choose(libraries, missing);
                if (selection == null) continue; // Check again after reconnecting a drive.
                selected = libraries.Single(l => ReferenceEquals(l, selection));
            }
            else selected = active ?? libraries.Single();

            if (selected.Origin != null)
            {
                if (upgrade == null) Upgrade(selected, CancellationToken.None);
                else upgrade(selected);
            }
            var current = Current(selected.Root);
            if (!File.Exists(current.StatePath))
                throw new Unavailable("The selected file is no longer available. Check the folder and try again.", current.StatePath);
            if ((ask || previous == null) && current.Readable())
                Remember(choiceFile, current, libraries.Where(l => l != selected));
            return current.Root;
        }

        static string? Under(string path, string name) =>
            Path.IsPathFullyQualified(path) ? Path.Combine(Path.GetFullPath(path), name) : null;
    }

    private static Library Current(string root) => new(Path.Combine(root, StateFile), root);

    private static IEnumerable<Library> FindLibraries(string? folder, string[] predecessors, List<Unavailable> incomplete,
        bool local = false)
    {
        if (folder == null) yield break;
        var active = Current(Path.Combine(folder, Version));
        var hasCurrent = File.Exists(active.StatePath);
        if (hasCurrent) yield return active with { Local = local };
        // Moving a large backup elsewhere must not make its old source look new.
        var imported = ReadReceipt(Path.Combine(active.Root, Receipt));
        var parent = Path.GetDirectoryName(folder)!;
        foreach (var name in predecessors.Prepend(DataFolder))
        foreach (var file in new[] { StateFile, LegacyStateFile })
        {
            var origin = name + (file == LegacyStateFile ? "-de" : "");
            var source = Path.Combine(parent, name, file);
            // Another library can turn up after the first migration (e.g. when sync resumes).
            // Give it a separate home if the standard v2 folder is already in use.
            var alternate = Current(Path.Combine(folder, Version + "-" + origin));
            if (File.Exists(alternate.StatePath)) { yield return alternate with { Local = local }; continue; }
            if (imported == Snapshot(origin) || File.Exists(Path.Combine(active.Root, Snapshot(origin))))
            {
                if (!hasCurrent) incomplete.Add(Missing(active.Root));
                continue;
            }
            if (Directory.Exists(alternate.Root)) { incomplete.Add(Missing(alternate.Root)); continue; }
            if (!File.Exists(source)) continue;
            var destination = Directory.Exists(active.Root) ? alternate.Root : active.Root;
            yield return new Library(source, destination, origin, local);
        }

        static Unavailable Missing(string root) => new(
            "A previously upgraded library is incomplete. Wait for Workspaces.json to sync or follow the recovery steps in Upgrade.txt.", root);

        static string? ReadReceipt(string path)
        {
            if (!File.Exists(path)) return null;
            try { return new FileInfo(path).Length < 4096 ? File.ReadLines(path).FirstOrDefault() : null; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    private static string FirstRun(string? main, string? fallback)
    {
        // Preserve an empty first-run selection on a device where Documents was initially blocked.
        bool useLocal = fallback != null && Directory.Exists(Path.Combine(fallback, Version));
        var preferred = useLocal ? fallback : main;
        var other = useLocal ? main : fallback;
        if (preferred != null)
        {
            try { return Create(preferred); }
            catch (Exception error) when (other != null && error is IOException or UnauthorizedAccessException) { }
        }
        return other != null ? Create(other) : throw new IOException("Windows did not provide a data folder.");

        static string Create(string folder)
        {
            var root = Path.Combine(folder, Version);
            var pdf = Directory.CreateDirectory(Path.Combine(root, "PDF"));
            CheckWriteAccess(root);
            CheckWriteAccess(pdf.FullName);
            return root;
        }

        static void CheckWriteAccess(string folder)
        {
            var probe = Path.Combine(folder, ".write-" + Guid.NewGuid().ToString("N"));
            using var check = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            check.WriteByte(0);
        }
    }

    private static Choice? ReadChoice(string? path)
    {
        if (path == null || !File.Exists(path)) return null;
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length <= 8192 && JsonSerializer.Deserialize<Choice>(file) is
                { Selected.Length: 64, Alternatives: not null } choice) return choice;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return null;
    }

    private static void Remember(string? path, Library current, IEnumerable<Library> others)
    {
        if (path == null) return;
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            // A library that was locked when switching must be offered once it can be opened again.
            var choice = new Choice(current.Key, others.Where(l => l.Readable()).Select(l => l.Stamp()).ToArray());
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(choice));
            File.Move(temporary, path, true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A read-only preference folder must not prevent opening a working library.
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }
    }
}
