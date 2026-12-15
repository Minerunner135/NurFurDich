using System.IO;
using System.Security.Cryptography;

namespace NurFurDich;

internal sealed class LibraryConflictException() : IOException(
    "The library changed elsewhere. Your changes are saved separately. Reopen the app and go to Settings → Backups.") { }

internal sealed partial class StudyStore
{
    private byte[]? loadedDigest;
    private string? localCopy;
    // One stable, empty file per library. Ownership is the exclusive handle, never
    // the file's existence. Recreating a delete-pending file can fail on Windows.
    private FileStream WriterLock()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return new FileStream(StatePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1);
            }
            catch (Exception ex) when (attempt < 3 && (ex is IOException or UnauthorizedAccessException) &&
                (ex.HResult & 0xffff) is 5 or 32 or 33 or 303)
            {
                // Only retry brief sharing, access and pending-deletion failures.
                // Never enter the critical section while a second writer owns it.
                System.Threading.Thread.Sleep(1 << (2 * attempt));
            }
        }
    }

    internal string ConflictFolder => Path.Combine(Path.GetDirectoryName(StatePath)!, "Conflicts");
    internal bool HasConflict => localCopy is not null;

    internal void EnsureCurrent(string? reason = null)
    {
        // A second device may have withdrawn consent or removed a source.
        // The plan connection does not write a budget entry before sending.
        var saved = Digest(StatePath);
        if (loadedDigest is null ? saved is not null : !loadedDigest.AsSpan().SequenceEqual(saved))
            throw new IOException(reason ?? "The library changed elsewhere. Reopen the app and check your sharing settings before sending.");
    }

    private static byte[]? Digest(string path)
    {
        try
        {
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return SHA256.HashData(file);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private string NewConflictPath() => Path.Combine(Directory.CreateDirectory(ConflictFolder).FullName,
        $"Workspaces-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");

    private LibraryConflictException KeepLocalCopy(string candidate, byte[] next)
    {
        // Do not duplicate a large library on every failed close or retry.
        if (localCopy is null || !next.AsSpan().SequenceEqual(Digest(localCopy)))
        {
            var path = NewConflictPath();
            File.Move(candidate, path);
            localCopy = path;
        }
        return new LibraryConflictException();
    }

    private void PublishState(string candidate, byte[] next)
    {
        // Cloud clients need not honour our writer lock. Also check the exact
        // bytes displaced by the atomic replace before discarding them.
        if (loadedDigest is null)
        {
            try { File.Move(candidate, StatePath); }
            catch (IOException) when (File.Exists(StatePath)) { throw KeepLocalCopy(candidate, next); }
        }
        else
        {
            if (!loadedDigest.AsSpan().SequenceEqual(Digest(StatePath)))
                throw KeepLocalCopy(candidate, next);
            var displaced = StatePath + "." + Guid.NewGuid().ToString("N") + ".previous";
            try { File.Replace(candidate, StatePath, displaced); }
            catch (FileNotFoundException) when (File.Exists(candidate)) { throw KeepLocalCopy(candidate, next); }
            try
            {
                if (loadedDigest.AsSpan().SequenceEqual(Digest(displaced)))
                    File.Delete(displaced);
                else
                {
                    // Sync replaced the file between the comparison and File.Replace.
                    var copy = NewConflictPath();
                    File.Replace(displaced, StatePath, copy);
                    localCopy = copy;
                    throw new LibraryConflictException();
                }
            }
            catch (Exception error) when (error is not LibraryConflictException &&
                error is IOException or UnauthorizedAccessException)
            {
                // The new state is already committed. A cleanup failure must never cause
                // the caller to delete an imported document referenced by that state.
                // Keep the displaced file if it could not be checked.
            }
        }
        loadedDigest = next;
        localCopy = null;
    }

    internal StudyData ReadConflict(string path)
    {
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), ConflictFolder, StringComparison.OrdinalIgnoreCase)
            || !Path.GetFileName(path).StartsWith("Workspaces-", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase)
            || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Choose a saved copy from the Conflicts folder.");
        return ReadState(path, out _);
    }

    internal Workspace RecoverWorkspace(Workspace snapshot, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if (Data.Workspaces.Contains(snapshot)) throw new InvalidOperationException("Select a separate library copy.");
        // Use the detached snapshot, never import settings or re-enable sharing.
        var source = new StudyStore(Path.GetDirectoryName(StatePath)!, recovery: true);
        source.Data.Workspaces.Add(snapshot);
        var profile = StudyMemory.Empty;
        try { profile = new StudyMemory(false, false, source.MemoryFor(snapshot).Entries); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            // A missing or outdated profile must not block recovery of notes and chats.
        }
        return InstallCopy(snapshot, profile, null, cancel, preserveDamaged: false);
    }

    private Stream? OpenConflictDocument(Material doc)
    {
        try
        {
            var file = File.Open(OriginalPath(doc), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length is > 0 and <= Documents.MaxFileSize) return file;
            file.Dispose();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return null;
    }
}
