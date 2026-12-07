using System.IO;

namespace NurFurDich;

internal static class StoragePaths
{
    internal const string StateFile = "Workspaces.json";
    private const string LegacyStateFile = "Arbeitsbereiche.json";

    internal static string DocumentsDirectory
    {
        get
        {
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments,
                Environment.SpecialFolderOption.DoNotVerify);
            if (string.IsNullOrWhiteSpace(documents))
                throw new IOException("Could not find the Windows Documents folder.");
            return Path.Combine(documents, "NurFurDich-Data");
        }
    }

    internal static string PrepareUserData()
    {
        var destination = DocumentsDirectory;
        var documents = Path.GetDirectoryName(destination)!;
        // Recognise the folder created by the previous build.
        var previousEnglishFolder = Path.Combine(documents, "JustForYou-Data");
        var previousDocumentsFolder = Path.Combine(documents, "NurFurDich-Daten");
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var previousLocalFolder = string.IsNullOrWhiteSpace(local) ? null : Path.Combine(local, "NurFurDich");
        return Prepare(destination, previousEnglishFolder, previousDocumentsFolder, previousLocalFolder);
    }

    private static string Prepare(string destination, params string?[] previousFolders)
    {
        if (Directory.Exists(destination))
            return destination;

        var legacyState = previousFolders.OfType<string>()
            .SelectMany(folder => new[] { Path.Combine(folder, StateFile), Path.Combine(folder, LegacyStateFile) })
            .FirstOrDefault(File.Exists);
        if (legacyState is null)
            return Directory.CreateDirectory(destination).FullName;
        var legacy = Path.GetDirectoryName(legacyState)!;

        // Publish the migrated directory only once all files have been copied.
        var staging = destination + ".migration-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(staging);
        try
        {
            File.Copy(legacyState, Path.Combine(staging, StateFile));
            var oldPdfs = Path.Combine(legacy, "PDF");
            var newPdfs = Directory.CreateDirectory(Path.Combine(staging, "PDF")).FullName;
            if (Directory.Exists(oldPdfs))
                foreach (var pdf in Directory.EnumerateFiles(oldPdfs, "*.pdf"))
                    File.Copy(pdf, Path.Combine(newPdfs, Path.GetFileName(pdf)));
            Directory.Move(staging, destination);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }

        return destination;
    }

    internal static void VerifyMigration(string testRoot)
    {
        var fresh = Path.Combine(testRoot, "fresh");
        _ = new StudyStore(Prepare(fresh));
        if (!Directory.Exists(Path.Combine(fresh, "PDF")))
            throw new IOException("Fresh PDF folder is missing.");

        var legacy = Path.Combine(testRoot, "legacy");
        var oldStore = new StudyStore(legacy);
        oldStore.Data.Workspaces.Add(new Workspace { Name = "Migration test" });
        oldStore.Save();
        File.Move(Path.Combine(legacy, StateFile), Path.Combine(legacy, LegacyStateFile));
        var id = Guid.NewGuid();
        File.WriteAllBytes(oldStore.PdfPath(id), [1, 2, 3]);
        var destination = Path.Combine(testRoot, "documents", "NurFurDich-Data");
        var newStore = new StudyStore(Prepare(destination, legacy));
        if (newStore.Data.Workspaces.Single().Name != "Migration test" ||
            !File.ReadAllBytes(newStore.PdfPath(id)).SequenceEqual(new byte[] { 1, 2, 3 }) ||
            !File.Exists(oldStore.PdfPath(id)))
            throw new IOException("Legacy data did not migrate correctly.");

        var recent = Path.Combine(testRoot, "recent");
        var recentStore = new StudyStore(recent);
        recentStore.Data.Workspaces.Add(new Workspace { Name = "Most recent workspace" });
        recentStore.Save();
        var secondDestination = Path.Combine(testRoot, "second-destination");
        if (new StudyStore(Prepare(secondDestination, recent, legacy)).Data.Workspaces.Single().Name != "Most recent workspace")
            throw new IOException("The most recent storage layout did not migrate.");

        newStore.Data.Workspaces.Single().Name = "Updated";
        newStore.Save();
        if (new StudyStore(Prepare(destination, legacy)).Data.Workspaces.Single().Name != "Updated")
            throw new IOException("Repeated startup overwrote migrated data.");
    }
}
