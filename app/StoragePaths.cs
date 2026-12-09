using System.IO;

namespace NurFurDich;

internal static class StoragePaths
{
    internal const string StateFile = "Workspaces.json";
    private const string LegacyStateFile = "Arbeitsbereiche.json";
    private const string DataFolder = "NurFurDich-Data";

    internal static string PrepareUserData() => PrepareUserData(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify));

    private static string PrepareUserData(string documents, string local)
    {
        var destination = Under(documents, DataFolder);
        var fallback = Under(local, DataFolder);
        string?[] legacyFolders = [Under(documents, "JustForYou-Data"), Under(documents, "NurFurDich-Daten"),
            Under(local, "NurFurDich")];

        // Keep using the fallback once it has been created, even if Documents becomes available again.
        if (fallback is not null && Directory.Exists(fallback))
            return Prepare(fallback);

        if (destination is not null)
        {
            try { return Prepare(destination, legacyFolders); }
            catch (Exception error) when (fallback is not null && (error is IOException or UnauthorizedAccessException) &&
                !File.Exists(Path.Combine(destination, StateFile)))
            {
                return Prepare(fallback, legacyFolders);
            }
        }

        return fallback is not null ? Prepare(fallback, legacyFolders) :
            throw new IOException("Windows did not provide a Documents or Local AppData folder.");

        static string? Under(string root, string name) => Path.IsPathFullyQualified(root) ? Path.Combine(root, name) : null;
    }

    private static string Prepare(string destination, params string?[] previousFolders)
    {
        if (Directory.Exists(destination))
            return EnsureFolders(destination);

        var legacyState = previousFolders.OfType<string>()
            .SelectMany(folder => new[] { Path.Combine(folder, StateFile), Path.Combine(folder, LegacyStateFile) })
            .FirstOrDefault(File.Exists);
        if (legacyState is null)
            return EnsureFolders(destination);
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

    private static string EnsureFolders(string root)
    {
        Directory.CreateDirectory(Path.Combine(root, "PDF"));
        return root;
    }

    internal static void VerifyMigration(string testRoot)
    {
        var freshDocuments = Path.Combine(testRoot, "fresh-documents");
        var fresh = PrepareUserData(freshDocuments, Path.Combine(testRoot, "unused-local"));
        if (fresh != Path.Combine(freshDocuments, DataFolder))
            throw new IOException("First launch did not use the Windows Documents path.");
        if (!Directory.Exists(Path.Combine(fresh, "PDF")))
            throw new IOException("Fresh PDF folder is missing.");

        var blockedDocuments = Path.Combine(testRoot, "blocked-documents");
        File.WriteAllText(blockedDocuments, "");
        var fallbackLocal = Path.Combine(testRoot, "fallback-local");
        var fallback = PrepareUserData(blockedDocuments, fallbackLocal);
        if (fallback != Path.Combine(fallbackLocal, DataFolder) || !Directory.Exists(Path.Combine(fallback, "PDF")))
            throw new IOException("The fallback data folder was not created.");
        var recoveredDocuments = Path.Combine(testRoot, "recovered-documents");
        if (PrepareUserData(recoveredDocuments, fallbackLocal) != fallback)
            throw new IOException("Startup switched away from the fallback folder.");
        var noDocuments = PrepareUserData("", Path.Combine(testRoot, "no-documents-local"));
        if (!Directory.Exists(Path.Combine(noDocuments, "PDF")))
            throw new IOException("Startup without a Documents path did not create the fallback folder.");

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
