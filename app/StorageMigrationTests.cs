using System.IO;
using System.IO.Compression;

namespace NurFurDich;

internal static partial class StoragePaths
{
    internal static void VerifyMigration(string testRoot)
    {
        var documents = Path.Combine(testRoot, "fresh-documents");
        var firstLocal = Path.Combine(testRoot, "first-local");
        var fresh = PrepareUserData(documents, firstLocal);
        if (fresh != Path.Combine(documents, DataFolder, Version) || !Directory.Exists(Path.Combine(fresh, "PDF")))
            throw new IOException("First launch did not prepare a separate library under Documents.");

        Seed(fresh, "Fresh device");
        try { PrepareUserData("", firstLocal); throw new Exception("A Documents outage opened an empty library."); }
        catch (Unavailable) { }
        if (Directory.Exists(Path.Combine(firstLocal, DataFolder, Version)) || PrepareUserData(documents, firstLocal) != fresh)
            throw new Exception("The original library was not retained after the outage.");
        var emptyLocal = Path.Combine(testRoot, "empty-local");
        Directory.CreateDirectory(Path.Combine(emptyLocal, DataFolder, Version));
        if (PrepareUserData(documents, emptyLocal) != fresh)
            throw new IOException("An empty fallback hid existing work in Documents.");
        var missing = Path.Combine(testRoot, "writable profile", "Schule mit Umlauten äöü");
        var missingStore = new StudyStore(Path.Combine(missing, DataFolder, Version));
        Directory.Delete(Path.GetDirectoryName(missingStore.PdfPath(Guid.Empty))!);
        Directory.Delete(Path.GetDirectoryName(missingStore.StatePath)!);
        missingStore.Save();
        if (!File.Exists(missingStore.StatePath) || !Directory.Exists(Path.GetDirectoryName(missingStore.PdfPath(Guid.Empty))))
            throw new IOException("Saving did not recreate missing data folders.");

        var blocked = Path.Combine(testRoot, "blocked-documents");
        File.WriteAllText(blocked, "");
        var local = Path.Combine(testRoot, "fallback-local");
        var fallback = PrepareUserData(blocked, local);
        if (fallback != Path.Combine(local, DataFolder, Version) || !Directory.Exists(Path.Combine(fallback, "PDF")) ||
            PrepareUserData(Path.Combine(testRoot, "recovered-documents"), local) != fallback ||
            PrepareUserData("", local) != fallback)
            throw new IOException("The local fallback was not created or kept.");

        VerifyChoice(documents, local, fresh, fallback);
        VerifyUpgrade(testRoot);
        foreach (var earlier in new[] { DataFolder, "JustForYou-Data", "NurFurDich-Daten", "NurFurDich" })
        {
            var root = Path.Combine(testRoot, "legacy-" + earlier);
            var old = Seed(Path.Combine(root, earlier), earlier);
            File.Move(old.StatePath, Path.Combine(root, earlier, LegacyStateFile));
            var upgraded = earlier == "NurFurDich" ? PrepareUserData("", root) : PrepareUserData(root, "");
            if (upgraded != Path.Combine(root, DataFolder, Version) || new StudyStore(upgraded).Data.Workspaces.Single().Name != earlier)
                throw new IOException("An earlier storage layout was not upgraded.");
        }
    }

    private static StudyStore Seed(string root, string name)
    {
        var store = new StudyStore(root);
        store.Data.Workspaces.Add(new Workspace { Name = name });
        store.Save();
        return store;
    }

    private static void VerifyChoice(string documents, string local, string primary, string fallback)
    {
        var second = Seed(fallback, "Offline");
        try
        {
            PrepareUserData(documents, local);
            throw new Exception("Different libraries were silently selected.");
        }
        catch (IOException) { }
        var prompts = 0;
        Library Select(IReadOnlyList<Library> options, bool missing)
        {
            prompts++;
            if (missing || options.Count != 2 || options.Any(o => !o.Details.Contains("1 workspace")))
                throw new Exception("The library chooser did not identify both stores.");
            return options.Single(l => l.Root == primary);
        }
        if (Resolve(documents, local, Select) != primary || PrepareUserData(documents, local) != primary || prompts != 1)
            throw new Exception("The library choice was not remembered.");
        second.Data.Workspaces.Single().Notes = "A change on a different device";
        second.Save();
        if (Resolve(documents, local, Select) != primary || prompts != 2)
            throw new Exception("A changed alternative was hidden.");
        using (File.Open(Path.Combine(primary, StateFile), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            try
            {
                Resolve(documents, local, (_, missing) => missing ? throw new OperationCanceledException() :
                    throw new Exception("A locked preferred library was not reported."));
                throw new Exception("A locked preference skipped the chooser.");
            }
            catch (OperationCanceledException) { }
        }
        if (PrepareUserData(documents, local) != primary)
            throw new Exception("Cancelling a switch discarded the original choice.");
        if (Resolve("", local, (options, missing) => missing ? options.Single() :
                throw new Exception("A missing preferred library was not reported.")) != fallback ||
            Resolve(documents, local, Select) != primary || prompts != 3)
            throw new Exception("Reconnecting Documents hid an existing library.");
        using (File.Open(Path.Combine(primary, StateFile), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            if (Resolve(documents, local, (options, _) => options.Single(l => l.Root == fallback)) != fallback ||
                PrepareUserData(documents, local) != fallback)
                throw new Exception("A locked alternative prevented opening the selected library.");
        }
        if (Resolve(documents, local, Select) != primary || prompts != 4)
            throw new Exception("Unlocking the original library did not offer it again.");
        var savedTime = File.GetLastWriteTimeUtc(second.StatePath);
        var originalBytes = new FileInfo(second.StatePath).Length;
        File.SetLastWriteTimeUtc(second.StatePath, savedTime.AddSeconds(15));
        if (PrepareUserData(documents, local) != primary)
            throw new Exception("Touching an unchanged library reset the user's selection.");
        second.Data.Workspaces.Single().Name = "Revised";
        second.Save();
        File.SetLastWriteTimeUtc(second.StatePath, savedTime);
        if (new FileInfo(second.StatePath).Length != originalBytes ||
            Resolve(documents, local, Select) != primary || prompts != 5)
            throw new Exception("A same-size replacement with a preserved timestamp was hidden.");
        if (Resolve(documents, local, (options, _) => options.Single(o => o.Root == fallback), true) != fallback ||
            new StudyStore(primary).Data.Workspaces.Single().Name != "Fresh device")
            throw new Exception("Choosing again changed the other library.");
    }

    private static void VerifyUpgrade(string testRoot)
    {
        var profile = Path.Combine(testRoot, "version-change");
        var earlier = Path.Combine(profile, DataFolder);
        var old = Seed(earlier, "Original notes");
        var id = old.Data.Workspaces.Single().Id;
        var original = File.ReadAllBytes(old.StatePath);
        string[] related = [$"PDF/{id:N}.pdf", $"Documents/{id:N}.docx", $"Documents/{id:N}.pptx",
            $"Memory/{id:N}.json", $"Backups/{id:N}/Daily-1.zip"];
        foreach (var name in related)
        {
            var path = Path.Combine(earlier, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, name);
        }
        File.WriteAllText(Path.Combine(earlier, "unrelated.txt"), "Exclude this file");
        var expected = Path.Combine(earlier, Version);
        try
        {
            Resolve(profile, "", upgrade: source => Upgrade(source, new CancellationToken(true)));
            throw new Exception("A cancelled upgrade continued.");
        }
        catch (OperationCanceledException) { }
        using (File.Open(Path.Combine(earlier, related[2]), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            try { PrepareUserData(profile, ""); throw new Exception("A locked file was skipped during the upgrade."); }
            catch (Unavailable) { }
        }
        if (Directory.Exists(expected) || Directory.EnumerateDirectories(earlier, ".upgrade-*").Any())
            throw new Exception("An interrupted upgrade left a partial copy.");
        var root = PrepareUserData(profile, "");
        var current = new StudyStore(root);
        var item = current.Data.Workspaces.Single();
        if (root != expected || !File.ReadAllBytes(old.StatePath).SequenceEqual(original) || item.Id != id ||
            related.Any(name => File.ReadAllText(Path.Combine(root, name)) != name))
            throw new Exception("The upgrade lost previous data.");
        using (var backup = ZipFile.OpenRead(Directory.GetFiles(root, "Before-upgrade-*.zip").Single()))
        {
            if (backup.Entries.Count != related.Length + 1 || related.Any(name => backup.GetEntry(name) == null))
                throw new Exception("The pre-upgrade archive included unrelated files or skipped documents.");
            using var data = backup.GetEntry(StateFile)!.Open();
            var bytes = new byte[original.Length];
            data.ReadExactly(bytes);
            if (!bytes.SequenceEqual(original)) throw new Exception("The old library is not recoverable.");
        }

        var snapshot = Directory.GetFiles(root, "Before-upgrade-*.zip").Single();
        try { current.Restore(snapshot); throw new Exception("A full upgrade backup was accepted as one workspace."); }
        catch (InvalidDataException error) when (error.Message.Contains(Receipt, StringComparison.Ordinal)) { }
        if (!File.ReadAllBytes(current.StatePath).SequenceEqual(original))
            throw new Exception("Opening the full backup changed the current library.");
        File.Move(snapshot, Path.Combine(testRoot, "saved-upgrade.zip"));
        item.Study.Cards.Add(new Flashcard(Guid.NewGuid(), "Front", "Back", DateTimeOffset.UtcNow));
        current.Save();
        old.Data.Workspaces.Single().Name = "Edited with the previous version";
        old.Save();
        File.Delete(Path.Combine(earlier, related[0]));
        var reopened = new StudyStore(PrepareUserData(profile, ""));
        if (reopened.Data.Workspaces.Single().Study.Cards.Count != 1 || !File.Exists(Path.Combine(root, related[0])))
            throw new Exception("A legacy save or delete overwrote the new library.");

        var offline = Path.Combine(testRoot, "offline-library");
        var separate = Path.Combine(offline, DataFolder, Version);
        Seed(separate, "Offline library");
        File.Move(current.StatePath, current.StatePath + ".offline");
        try
        {
            try { PrepareUserData(profile, ""); throw new Exception("An old copy replaced a missing v2 library."); }
            catch (Unavailable) { }
            if (Resolve(profile, offline, (options, missing) => missing ? options.Single() :
                    throw new Exception("A missing versioned file was ignored.")) != separate)
                throw new Exception("A missing v2 file blocked the other library.");
        }
        finally { File.Move(current.StatePath + ".offline", current.StatePath); }

        // An older layout that reappears later can also be opened without merging it into v2.
        Seed(Path.Combine(profile, "JustForYou-Data"), "Reconnected");
        var other = Resolve(profile, "", (options, _) => options.Single(l => l.Origin != null));
        if (other == root || PrepareUserData(profile, "") != other ||
            new StudyStore(other).Data.Workspaces.Single().Name != "Reconnected" ||
            new StudyStore(root).Data.Workspaces.Single().Study.Cards.Count != 1)
            throw new Exception("A competing legacy library replaced the current version.");
    }
}
