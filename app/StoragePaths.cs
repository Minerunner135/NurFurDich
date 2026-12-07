using System.IO;

namespace JustForYou;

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
            return Path.Combine(documents, "JustForYou-Data");
        }
    }

    internal static string PrepareUserData()
    {
        var destination = DocumentsDirectory;
        var previousDocumentsFolder = Path.Combine(Path.GetDirectoryName(destination)!, "NurFurDich-Daten");
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var previousLocalFolder = string.IsNullOrWhiteSpace(local) ? null : Path.Combine(local, "NurFurDich");
        return Prepare(destination, previousDocumentsFolder, previousLocalFolder);
    }

    private static string Prepare(string destination, params string?[] previousFolders)
    {
        var legacy = previousFolders.OfType<string>()
            .FirstOrDefault(folder => File.Exists(Path.Combine(folder, LegacyStateFile)));
        if (Directory.Exists(destination) || legacy is null)
        {
            return Directory.CreateDirectory(destination).FullName;
        }

        // Publish the migrated directory only once all files have been copied.
        var staging = destination + ".migration-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(staging);
        try
        {
            File.Copy(Path.Combine(legacy, LegacyStateFile), Path.Combine(staging, StateFile));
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
        var english = new Material { Pages = ["Learning objectives\n- Describe the network topology."] };
        if (Documents.ExtractGoals(english).Single().Text != "Describe the network topology.")
            throw new IOException("English learning objective extraction failed.");
        if (!Directory.Exists(Path.Combine(fresh, "PDF")))
            throw new IOException("Fresh PDF folder is missing.");

        var legacy = Path.Combine(testRoot, "legacy");
        var oldStore = new StudyStore(legacy);
        oldStore.Data.Workspaces.Add(new Workspace { Name = "Migration test" });
        oldStore.Save();
        File.Move(Path.Combine(legacy, StateFile), Path.Combine(legacy, LegacyStateFile));
        var id = Guid.NewGuid();
        File.WriteAllBytes(oldStore.PdfPath(id), [1, 2, 3]);
        var destination = Path.Combine(testRoot, "documents", "JustForYou-Data");
        var newStore = new StudyStore(Prepare(destination, legacy));
        if (newStore.Data.Workspaces.Single().Name != "Migration test" ||
            !File.ReadAllBytes(newStore.PdfPath(id)).SequenceEqual(new byte[] { 1, 2, 3 }) ||
            !File.Exists(oldStore.PdfPath(id)))
            throw new IOException("Legacy data did not migrate correctly.");

        newStore.Data.Workspaces.Single().Name = "Updated";
        newStore.Save();
        if (new StudyStore(Prepare(destination, legacy)).Data.Workspaces.Single().Name != "Updated")
            throw new IOException("Repeated startup overwrote migrated data.");
    }
}
