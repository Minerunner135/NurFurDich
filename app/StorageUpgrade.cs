using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace NurFurDich;

internal static partial class StoragePaths
{
    private static string Snapshot(string origin) => $"Before-upgrade-{origin}.zip";

    // Build both the snapshot and the live copy away from the final path. A cancellation,
    // concurrent installation or full drive must leave the previous data and every v2 store intact.
    internal static void Upgrade(Library library, CancellationToken cancel)
    {
        if (library.Origin == null) throw new InvalidOperationException("Only earlier libraries can be upgraded.");
        string source = Path.GetDirectoryName(library.StatePath)!;
        string parent = Path.GetDirectoryName(library.Root)!;
        var staging = Path.Combine(parent, ".upgrade-" + Guid.NewGuid().ToString("N"));
        try
        {
            cancel.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.Combine(staging, "PDF"));
            // Keep a shared read lock throughout the transfer, including the final rename.
            using var state = File.Open(library.StatePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            CopyLibrary(source, state, staging, Snapshot(library.Origin), cancel);
            File.WriteAllText(Path.Combine(staging, Receipt), $"""
                {Snapshot(library.Origin)}

                Nur Für Dich — complete library before upgrade

                This private ZIP contains the library and its local files at the time of the upgrade.
                Use the steps below for a complete restore. The in-app ZIP picker accepts single workspaces only.

                1. Close all versions of Nur Für Dich. Copy this entire folder to a separate, private location.
                2. Extract the ZIP above into a new, empty folder. Check that Workspaces.json is at the top level.
                3. Copy this Upgrade.txt into the extracted folder. Keep the ZIP and the private copy safe.
                4. Rename the current library folder to an unused name. Move the extracted folder into its place
                   using the original folder name. Keep both copies separate.
                5. Open Nur Für Dich and check your workspaces and documents. Keep the newer copy for any later changes.
                """);
            cancel.ThrowIfCancellationRequested();
            Directory.Move(staging, library.Root);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new Unavailable("Your earlier library was kept. Check that all files are available, close any app " +
                "using them and make room for a backup and a working copy. Then try again.", library.StatePath, error);
        }
        finally
        {
            // Only our unpublished random staging directory can be removed here.
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void CopyLibrary(string source, Stream state, string staging, string snapshot, CancellationToken cancel)
    {
        using var file = File.Open(Path.Combine(staging, snapshot), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        var checksums = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var buffer = new byte[128 * 1024];
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            Save(state, StateFile);
            foreach (var path in RelatedFiles(source))
            {
                cancel.ThrowIfCancellationRequested();
                var relative = Path.GetRelativePath(source, path).Replace('\\', '/');
                using var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                Save(input, relative);
            }

            void Save(Stream input, string name)
            {
                var compression = name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    ? CompressionLevel.Fastest : CompressionLevel.NoCompression;
                using var output = zip.CreateEntry(name, compression).Open();
                checksums.Add(name, Transfer(input, output));
            }
        }
        file.Flush(flushToDisk: true);
        file.Position = 0;
        // Restore from the snapshot as part of the upgrade. Use our own known relative paths
        // and require byte-for-byte matches before making the directory discoverable.
        using var backup = new ZipArchive(file, ZipArchiveMode.Read);
        foreach (var (name, expected) in checksums)
        {
            cancel.ThrowIfCancellationRequested();
            var path = Path.Combine(staging, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var input = (backup.GetEntry(name) ?? throw new InvalidDataException("Missing backup entry.")).Open();
            using var output = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            if (!Transfer(input, output).SequenceEqual(expected)) throw new InvalidDataException("Incomplete backup.");
            output.Flush(flushToDisk: true);
        }

        byte[] Transfer(Stream input, Stream output)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            int count;
            while ((count = input.Read(buffer)) > 0)
            {
                cancel.ThrowIfCancellationRequested();
                hash.AppendData(buffer, 0, count);
                output.Write(buffer, 0, count);
            }
            return hash.GetHashAndReset();
        }
    }

    // These are the only data locations owned by the application. In particular, never
    // copy sign-in files from an old LocalAppData folder or descend into another library.
    private static IEnumerable<string> RelatedFiles(string source)
    {
        foreach (var folder in new[] { "PDF", "Documents", "Memory", "Backups" })
        {
            var directory = new DirectoryInfo(Path.Combine(source, folder));
            var extensions = folder switch
            {
                "PDF" => new[] { ".pdf" },
                "Documents" => [".docx", ".pptx"],
                "Memory" => [".json"],
                _ => [".zip"]
            };
            FileSystemInfo[] children;
            try { CheckLink(directory); children = directory.GetFileSystemInfos(); }
            catch (DirectoryNotFoundException) { continue; }
            foreach (var child in children)
            {
                if (child is FileInfo && extensions.Contains(child.Extension, StringComparer.OrdinalIgnoreCase))
                {
                    CheckLink(child);
                    yield return child.FullName;
                }
                if (folder != "Backups" || child is not DirectoryInfo daily) continue;
                CheckLink(daily);
                foreach (var zip in daily.EnumerateFiles("*.zip"))
                {
                    CheckLink(zip);
                    yield return zip.FullName;
                }
            }
        }

        static void CheckLink(FileSystemInfo path)
        {
            if (path.LinkTarget != null) throw new IOException("An imported file or folder is a link.");
        }
    }
}
