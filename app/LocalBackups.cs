using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NurFurDich;

internal sealed partial class StudyStore
{
    private sealed record DailyStamp(Guid Workspace, DateOnly Day, Guid Revision);
    private sealed record DailySlot(DailyStamp? Previous, DailyStamp Next);
    internal string BackupDirectory => Path.Combine(Path.GetDirectoryName(StatePath)!, "Backups");
    internal string BackupFolder(Guid id) => Path.Combine(BackupDirectory, id.ToString("N"));

    private static void WriteStamp(ZipArchive archive, DailySlot slot)
    {
        using var stream = archive.CreateEntry("Daily.json").Open();
        JsonSerializer.Serialize(stream, slot.Next);
    }

    // A manual ZIP, a corrupt ZIP and a file from a different workspace never qualify for rotation.
    private static DailyStamp? ReadSlot(string file, Guid id, CancellationToken cancel)
    {
        try
        {
            using var archive = ZipFile.OpenRead(file);
            if (archive.GetEntry("Daily.json") is not { Length: > 0 and <= 512 } entry ||
                archive.GetEntry("Workspace.json") is null) throw new InvalidDataException("Unrecognised daily backup.");
            DailyStamp? stamp;
            using (var stream = entry.Open()) stamp = JsonSerializer.Deserialize<DailyStamp>(stream);
            var workspace = ReadBackup(archive);
            if (stamp is null || stamp.Workspace != id || stamp.Revision == Guid.Empty ||
                stamp.Day == default || workspace.Id != id)
                throw new InvalidDataException("Unrecognised daily backup.");
            // A valid directory and timestamp do not guarantee the documents are readable.
            // Do not let damaged bytes hide today's missing backup or enter the rotation.
            foreach (var material in workspace.Materials)
            {
                cancel.ThrowIfCancellationRequested();
                var original = archive.GetEntry(material.ArchivePath)!;
                using var source = original.Open();
                CopyVerified(source, Stream.Null, material, original.Length, cancel);
            }
            return stamp;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    internal DateOnly? SaveDailyCopy(Workspace item, DateOnly today, CancellationToken cancel) =>
        RotateDailyCopies(item, today, cancel, []);

    internal DateOnly? RotateDailyCopies(Workspace item, DateOnly today, CancellationToken cancel, List<string> skipped)
    {
        if (!Data.DailyBackups.Contains(item.Id)) return null;
        cancel.ThrowIfCancellationRequested();
        var folder = BackupFolder(item.Id);
        Directory.CreateDirectory(folder);
        var slots = new List<(string Path, DailyStamp? Stamp)>();
        for (int i = 1; i <= 3; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var path = Path.Combine(folder, $"Daily-{i}.zip");
            try
            {
                var current = ReadSlot(path, item.Id, cancel);
                if (current is null || current.Day <= today)
                {
                    slots.Add((path, current));
                    continue;
                }
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
            {
                // This slot is protected. Other slots can still be used safely.
            }
            skipped.Add(Path.GetFileName(path));
        }
        if (slots.Count == 0)
            throw new InvalidDataException($"No usable daily backup slot ({string.Join(", ", skipped)}).");
        if (slots.Any(slot => slot.Stamp?.Day == today)) return today;
        var oldest = slots.OrderBy(slot => slot.Stamp?.Day).First();
        var stamp = new DailyStamp(item.Id, today, Guid.NewGuid());
        ExportCopy(item, oldest.Path, cancel, new(oldest.Stamp, stamp));
        return today;
    }
}

public partial class MainWindow
{
    private readonly DispatcherTimer dailyTimer = new() { Interval = TimeSpan.FromHours(1) };
    private readonly Dictionary<Guid, DateOnly> dailyDates = [];
    private readonly HashSet<Guid> backupErrors = [];
    private readonly Dictionary<Guid, string> skippedBackups = [];
    private CancellationTokenSource? dailyOperation;
    private Action? showBackupState;
    private bool checkAgain;

    private void StartDailyCopies()
    {
        dailyTimer.Tick += (_, _) => CheckDailyCopies();
        Loaded += (_, _) => CheckDailyCopies();
        Closed += (_, _) => dailyTimer.Stop();
    }

    private void CheckDailyCopies(bool restart = false)
    {
        if (restart && dailyOperation != null)
        {
            checkAgain = true;
            dailyOperation.Cancel();
        }
        dailyTimer.IsEnabled = store.Data.DailyBackups.Count > 0;
        if (!dailyTimer.IsEnabled || dailyOperation != null || closeAfterOperation) return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var due = store.Data.DailyBackups.Where(id => !dailyDates.TryGetValue(id, out var day) || day < today).ToHashSet();
        if (due.Count > 0) _ = SaveDailyCopies(due, today);
    }

    private async Task SaveDailyCopies(HashSet<Guid> due, DateOnly today)
    {
        using var operation = new CancellationTokenSource();
        dailyOperation = operation;
        showBackupState?.Invoke();
        try
        {
            // Read a committed snapshot on the worker. Never enumerate the live collections as a user types.
            var root = Path.GetDirectoryName(store.StatePath)!;
            var copies = await Task.Run(() =>
            {
                var snapshot = new StudyStore(root);
                var result = new Dictionary<Guid, (DateOnly? Day, string Skipped)>();
                foreach (var item in snapshot.Data.Workspaces.Where(w => due.Contains(w.Id)))
                {
                    operation.Token.ThrowIfCancellationRequested();
                    var skipped = new List<string>();
                    DateOnly? saved = null;
                    try
                    {
                        saved = snapshot.RotateDailyCopies(item, today, operation.Token, skipped);
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                        InvalidDataException or JsonException) { /* Report each missing copy below. */ }
                    result.Add(item.Id, (saved, string.Join(", ", skipped)));
                }
                return result;
            }, operation.Token);
            if (operation.IsCancellationRequested) return;
            foreach (var id in due)
            {
                var copy = copies.GetValueOrDefault(id);
                if (string.IsNullOrEmpty(copy.Skipped)) skippedBackups.Remove(id);
                else skippedBackups[id] = copy.Skipped;
                if (copy.Day is not { } date) backupErrors.Add(id);
                else
                {
                    dailyDates[id] = date;
                    backupErrors.Remove(id);
                }
            }
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        catch (Exception) { backupErrors.UnionWith(due); }
        finally
        {
            dailyOperation = null;
            showBackupState?.Invoke();
            if (!operation.IsCancellationRequested && !Busy)
            {
                var affected = due.FirstOrDefault(backupErrors.Contains);
                var partial = due.FirstOrDefault(skippedBackups.ContainsKey);
                if (backupErrors.Overlaps(due))
                    Say(T("An automatic backup failed. Check the original documents, disk space and backup folder.") +
                        SkippedBackupNotice(affected), true);
                else if (skippedBackups.ContainsKey(partial))
                    Say(T("Backup saved.") + SkippedBackupNotice(partial), true);
            }
            if (checkAgain)
            {
                checkAgain = false;
                CheckDailyCopies();
            }
            CompleteDeferredClose();
        }
    }

    private string SkippedBackupNotice(Guid id) => skippedBackups.TryGetValue(id, out var names)
        ? " " + T("Files left untouched") + " · " + names + ". " +
            T("Check these files in your backup folder. Move them aside to free the slots.")
        : "";

    private CheckBox DailyOptions(Workspace item, Panel panel)
    {
        var group = SettingsGroup(panel, T("This workspace") + "  ·  " + item.Name);
        var toggle = SettingSwitch(group, T("Back up daily"),
            T("While the app is open, keep the last three daily ZIPs for this workspace. Copies are readable and stay in the data folder even after you disable this option or delete the workspace."),
            store.Data.DailyBackups.Contains(item.Id));
        var status = Text("", 12, "Secondary");
        status.TextWrapping = System.Windows.TextWrapping.Wrap;
        status.Margin = Space(8, 3);
        group.Children.Add(status);
        var location = Field(T("Local backup folder"), store.BackupFolder(item.Id), 0);
        location.IsReadOnly = true;
        location.ToolTip = location.Text;
        location.Margin = Space(8, 4);
        group.Children.Add(location);
        var help = Text(T("The backup folder is created with the first copy. Use Restore ZIP to open a copy."), 12, "Muted");
        group.Children.Add(help);
        void Show()
        {
            bool visible = toggle.IsChecked == true;
            status.Visibility = location.Visibility = help.Visibility = visible ?
                System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            var failed = backupErrors.Contains(item.Id);
            status.Foreground = Colour(failed ? "Error" : skippedBackups.ContainsKey(item.Id) ? "Warning" : "Secondary");
            status.Text = failed ? T("An automatic backup failed. Check the original documents, disk space and backup folder.") :
                dailyDates.TryGetValue(item.Id, out var date) ? T("Last daily backup") + $"  ·  {date:dd.MM.yyyy}" :
                dailyOperation != null ? T("Creating a local backup…") : T("No daily backup yet.");
            status.Text += SkippedBackupNotice(item.Id);
        }
        showBackupState = Show;
        toggle.Click += (_, _) => Show();
        Show();
        return toggle;
    }
}
