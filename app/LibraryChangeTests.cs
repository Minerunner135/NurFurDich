using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace NurFurDich;

internal static partial class SmokeTest
{
    private static void VerifyConflictImports(string testRoot)
    {
        var root = Path.Combine(testRoot, "Conflict imports");
        var original = new StudyStore(root);
        var course = new Workspace { Name = "Language", Notes = "Shared note" };
        original.Data.Workspaces.Add(course);
        original.Save();
        var newer = new StudyStore(root);
        newer.Data.Workspaces[0].Notes = "From another device";
        newer.Save();
        course.Notes = "Offline work";
        var material = new Material { Name = "Sample.pdf", Pages = ["Page"], Hash = Convert.ToHexString(SHA256.HashData("PDF"u8)) };
        try
        {
            original.CommitImport(course, [(material, "PDF"u8.ToArray())]);
            throw new InvalidDataException("An import overwrote external changes.");
        }
        catch (LibraryConflictException) { }
        var path = Directory.GetFiles(original.ConflictFolder).Single();
        Workspace Snapshot() => newer.ReadConflict(path).Workspaces.Single();
        var recovered = newer.RecoverWorkspace(Snapshot(), CancellationToken.None);
        var prior = new StudyStore(root);
        var copyId = recovered.Materials.Single().Id;
        Require(recovered.Notes == course.Notes && File.ReadAllBytes(newer.PdfPath(copyId)).SequenceEqual("PDF"u8.ToArray()),
            "Conflict recovery lost an imported document.");
        File.Delete(newer.PdfPath(material.Id));
        var without = newer.RecoverWorkspace(Snapshot(), CancellationToken.None);
        var missing = without.Materials.Single();
        Require(without.Notes == course.Notes && missing.Pages.Single() == "Page" && !File.Exists(newer.PdfPath(missing.Id)),
            "A missing source prevented recovery of cached text and local notes.");
        var repair = newer.CommitImport(without, [(new Material { Hash = material.Hash }, "PDF"u8.ToArray())]);
        Require(repair == (0, 1) && File.Exists(newer.PdfPath(missing.Id)), "A recovered document could not be relinked.");
        var archive = Path.Combine(root, "material.zip");
        newer.Export(recovered, archive);
        var third = new StudyStore(root);
        third.Data.Workspaces[0].Notes = "Final";
        third.Save();
        try
        {
            newer.Restore(archive);
            throw new InvalidDataException("A conflicting restore overwrote external changes.");
        }
        catch (LibraryConflictException) { }
        var conflict = Directory.GetFiles(original.ConflictFolder).Single(file => file != path);
        var latest = third.ReadConflict(conflict).Workspaces.Last();
        var restored = third.RecoverWorkspace(latest, CancellationToken.None);
        Require(File.Exists(third.PdfPath(restored.Materials.Single().Id)) && new StudyStore(root).Data.Workspaces[0].Notes == "Final",
            "The conflict restore lost the original file or changed the active copy.");
        var obsolete = prior.Data.Workspaces.Single(w => w.Id == recovered.Id);
        Require(third.DeleteWorkspace(third.Data.Workspaces.Single(w => w.Id == recovered.Id)),
            "Could not remove the synthetic workspace.");
        try
        {
            prior.CommitImport(obsolete, [(new Material { Hash = material.Hash }, "PDF"u8.ToArray())]);
            throw new InvalidOperationException("An old session re-created an externally deleted document.");
        }
        catch (IOException error) when (error.Message.Contains("relinking files")) { }
        Require(!File.Exists(prior.PdfPath(copyId)), "An obsolete document was written during a stale repair.");
    }

    private static void VerifyDamagedDailyDocument(string testRoot)
    {
        var store = new StudyStore(Path.Combine(testRoot, "Daily checksums"));
        var course = new Workspace { Name = "Daily example" };
        store.Data.Workspaces.Add(course);
        var doc = new Material { Name = "A.pdf", Pages = ["Example"], Hash = Convert.ToHexString(SHA256.HashData("abc"u8)) };
        store.CommitImport(course, [(doc, "abc"u8.ToArray())]);
        store.Data.DailyBackups.Add(course.Id);
        var date = new DateOnly(2026, 1, 3);
        store.SaveDailyCopy(course, date, CancellationToken.None);
        var folder = store.BackupFolder(course.Id);
        var zip = Directory.GetFiles(folder).Single();
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Update))
        {
            archive.GetEntry(doc.ArchivePath)!.Delete();
            using var entry = archive.CreateEntry(doc.ArchivePath).Open();
            entry.Write("xyz"u8);
        }
        var corrupt = File.ReadAllBytes(zip);
        var skipped = new List<string>();
        store.RotateDailyCopies(course, date, CancellationToken.None, skipped);
        Require(skipped.SequenceEqual([Path.GetFileName(zip)]) && corrupt.SequenceEqual(File.ReadAllBytes(zip)) &&
            Directory.GetFiles(folder).Length == 2, "A corrupt document masked today's missing backup.");
        var recovered = store.Restore(Directory.GetFiles(folder).Single(file => file != zip));
        Require(File.ReadAllBytes(store.PdfPath(recovered.Materials.Single().Id)).SequenceEqual("abc"u8.ToArray()),
            "The replacement daily backup cannot be restored.");
    }

    private static void VerifyWriterLock(string testRoot)
    {
        var folder = Path.Combine(testRoot, "Writer lock");
        var store = new StudyStore(folder);
        var course = new Workspace { Name = "Writing" };
        store.Data.Workspaces.Add(course);
        store.Save();
        var path = store.StatePath + ".lock";
        var before = File.ReadAllBytes(store.StatePath);
        course.Notes = "Pending";
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            MustBlock(store.Save);
            MustBlock(() => store.WriteMemory(course, new StudyMemory(true, false, [])));
        }
        Require(before.SequenceEqual(File.ReadAllBytes(store.StatePath)) && !store.MemoryFor(course).HasData &&
            !Directory.EnumerateFiles(folder, "*.tmp", SearchOption.AllDirectories).Any(),
            "A locked save changed data or leaked its temporary file.");

        // A persistent lock file without an open handle is available immediately.
        for (int i = 0; i < 24; i++)
        {
            course.Notes = $"Revision {i}";
            store.Save();
            var memory = store.MemoryFor(course);
            store.WriteMemory(course, memory with { Collect = i % 2 != 0 });
        }
        var check = new StudyStore(folder);
        var current = check.Data.Workspaces.Single();
        Require(new FileInfo(path).Length == 0 && current.Notes == "Revision 23" && check.MemoryFor(current).Collect,
            "Rapid library and memory saves did not survive a restart.");

        static void MustBlock(Action write)
        {
            try { write(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
            throw new InvalidOperationException("A second writer bypassed the library lock.");
        }
    }

    private static void VerifySaveConflicts(string testRoot)
    {
        VerifyWriterLock(testRoot);
        VerifyConflictImports(testRoot);
        VerifyDamagedDailyDocument(testRoot);
        var root = Path.Combine(testRoot, "Concurrent changes");
        var first = new StudyStore(root);
        var stale = new StudyStore(root);
        var workspace = new Workspace { Name = "Offline", Notes = "Local note" };
        var bytes = "Synthetic document"u8.ToArray();
        var page = new Material { Name = "Lesson.pdf", Pages = ["Lesson"], Hash = Convert.ToHexString(SHA256.HashData(bytes)) };
        first.Data.Workspaces.Add(workspace);
        first.CommitImport(workspace, [(page, bytes)]);
        stale.Data.Workspaces.Add(new Workspace { Name = "Another device" });
        ExpectConflict(stale);
        Require(new StudyStore(root).Data.Workspaces.Single().Name == "Offline", "A concurrent first save replaced the library.");

        var updated = new StudyStore(root);
        updated.Data.Workspaces.Single().Name = "Updated";
        updated.Data.Workspaces.Add(new Workspace { Name = "External course" });
        updated.Save();
        var external = File.ReadAllBytes(first.StatePath);
        workspace.Notes = "Changed locally";
        var localFile = ExpectConflict(first);
        var count = Directory.GetFiles(first.ConflictFolder).Length;
        ExpectConflict(first);
        Require(File.ReadAllBytes(first.StatePath).SequenceEqual(external) &&
            Directory.GetFiles(first.ConflictFolder).Length == count, "A retry replaced or duplicated a conflict.");
        var fresh = new StudyStore(root);
        var saved = fresh.ReadConflict(localFile).Workspaces.Single();
        Require(saved.Notes == workspace.Notes, "The pending note was not preserved.");
        var recovered = fresh.RecoverWorkspace(saved, CancellationToken.None);
        Require(recovered.Id != workspace.Id && recovered.Notes == workspace.Notes &&
            recovered.Materials.Single().Id != page.Id && File.ReadAllBytes(fresh.PdfPath(recovered.Materials[0].Id)).SequenceEqual(bytes),
            "Conflict recovery lost the note or shared a source ID.");
        Require(new StudyStore(root).Data.Workspaces.Select(w => w.Name).SequenceEqual(["Updated", "External course", "Offline"]),
            "Conflict recovery overwrote another workspace.");

        var concurrent = new StudyStore(root);
        var time = File.GetLastWriteTimeUtc(first.StatePath);
        fresh.Data.Workspaces[0].Name = "Revised"; // Same length as Updated.
        fresh.Save();
        File.SetLastWriteTimeUtc(first.StatePath, time);
        ExpectConflict(concurrent);
        Require(new StudyStore(root).Data.Workspaces[0].Name == "Revised", "A matching timestamp bypassed the change check.");
        var removed = new StudyStore(root);
        File.Move(removed.StatePath, removed.StatePath + ".away");
        ExpectConflict(removed);
        Require(!File.Exists(removed.StatePath), "An external deletion was silently undone.");

        static string ExpectConflict(StudyStore store)
        {
            var previous = Directory.Exists(store.ConflictFolder) ? Directory.GetFiles(store.ConflictFolder) : [];
            try { store.Save(); }
            catch (LibraryConflictException)
            {
                var files = Directory.GetFiles(store.ConflictFolder);
                Require(store.HasConflict && files.Length > 0, "No separate conflict file was written.");
                return files.Except(previous).SingleOrDefault() ?? files.First();
            }
            throw new InvalidOperationException("Saving a stale library did not report a conflict.");
        }
    }
}
