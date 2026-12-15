using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;

namespace NurFurDich;

public partial class StorageRecovery : Window
{
    private readonly string? root;
    private string? backup;
    private CancellationTokenSource? pending;
    internal StudyStore? Recovered { get; private set; }
    internal bool RetryRequested { get; private set; }

    private StorageRecovery()
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height - 28;
        MaxWidth = SystemParameters.WorkArea.Width - 28;
        SourceInitialized += (_, _) => MainWindow.SetLightCaption(this);
        Closing += (_, args) =>
        {
            if (pending is null) return;
            args.Cancel = true;
            pending.Cancel();
        };
        PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape) return;
            args.Handled = true;
            CancelOrClose();
        };
    }

    internal StorageRecovery(string? root, Exception failure) : this()
    {
        this.root = root;
        bool damaged = root is not null && failure is InvalidDataException;
        Heading.Text = damaged ? "The library file is unreadable" : "The library is unavailable";
        Detail.Text = damaged
            ? "Workspaces.json has not been changed. Try again after the file finishes syncing, or restore a workspace from a ZIP backup."
            : "Check that the data folder is available and that Windows allows access. Close any app locking the file, then try again.";
        if (failure is StoragePaths.Unavailable unavailable)
        {
            Detail.Text = unavailable.Message;
            if (unavailable.Location.Length == 0) Location.Visibility = Visibility.Collapsed;
            else Location.Text = unavailable.Location;
        }
        else if (root is null) Location.Visibility = Visibility.Collapsed;
        else Location.Text = root;
        if (damaged)
        {
            Choose.Visibility = Visibility.Visible;
            if (File.Exists(Path.Combine(root!, StoragePaths.Receipt)))
                Detail.Text += " To restore the complete pre-upgrade library, follow Upgrade.txt in this folder.";
        }
        Loaded += (_, _) => Retry.Focus();
    }

    internal StorageRecovery(IReadOnlyList<StoragePaths.Library> options, bool missing) : this()
    {
        Heading.Text = missing ? "Your last library is unavailable" : "Choose your library";
        Detail.Text = (missing ? "Reconnect the drive and check again, or choose another library. "
                               : "These libraries are separate. Opening one leaves the others untouched. ") +
            "We’ll remember your choice on this device. Hold Shift at launch to choose again.";
        Location.Visibility = Visibility.Collapsed;
        Retry.Content = "Check again";
        Retry.IsDefault = false;
        Retry.Style = (Style)FindResource("NavButton");
        OpenLibrary.IsDefault = true;
        Libraries.ItemsSource = options;
        Libraries.Visibility = CancelAction.Visibility = OpenLibrary.Visibility = Visibility.Visible;
    }

    internal static StoragePaths.Library? ChooseLibrary(IReadOnlyList<StoragePaths.Library> options, bool missing)
    {
        var dialog = new StorageRecovery(options, missing);
        if (dialog.ShowDialog() == true) return (StoragePaths.Library)dialog.OpenLibrary.Tag;
        if (dialog.RetryRequested) return null;
        throw new OperationCanceledException();
    }

    private void LibrarySelected(object sender, RoutedEventArgs args)
    {
        var option = (StoragePaths.Library)((FrameworkElement)sender).DataContext;
        OpenLibrary.Tag = option;
        OpenLibrary.Content = option.Origin == null ? "Open library" : "Copy and open";
        OpenLibrary.IsEnabled = true;
    }

    private void OpenClicked(object sender, RoutedEventArgs args) => DialogResult = true;

    internal static void UpgradeLibrary(StoragePaths.Library library)
    {
        var dialog = new StorageRecovery();
        dialog.Heading.Text = "Preparing your library";
        dialog.Detail.Text = "Your earlier files will stay in place. We’re creating a backup and checking the new copy. " +
            "You can cancel safely.";
        dialog.Location.Text = library.StatePath;
        dialog.Retry.Visibility = Visibility.Collapsed;
        dialog.Progress.Visibility = dialog.CancelAction.Visibility = Visibility.Visible;
        ExceptionDispatchInfo? failure = null;
        using var operation = new CancellationTokenSource();
        dialog.pending = operation;
        dialog.Loaded += async (_, _) =>
        {
            try { await Task.Run(() => StoragePaths.Upgrade(library, operation.Token), operation.Token); }
            catch (Exception error) { failure = ExceptionDispatchInfo.Capture(error); }
            finally
            {
                dialog.pending = null;
                dialog.Close();
            }
        };
        dialog.ShowDialog();
        failure?.Throw();
    }

    private void CloseClicked(object sender, RoutedEventArgs args) => Close();

    private void CancelOrClose()
    {
        if (pending is not null) { pending.Cancel(); return; }
        if (backup is null) { Close(); return; }
        backup = null;
        BackupPanel.Visibility = Restore.Visibility = Status.Visibility = Visibility.Collapsed;
        Retry.Visibility = Visibility.Visible;
        Choose.Content = "Choose ZIP backup…";
        Retry.Focus();
    }

    private void RetryClicked(object sender, RoutedEventArgs args)
    {
        RetryRequested = true;
        Close();
    }

    private void ChooseClicked(object sender, RoutedEventArgs args)
    {
        if (backup is not null) { CancelOrClose(); return; }
        var picker = new OpenFileDialog { Filter = "Workspace backup (*.zip)|*.zip", InitialDirectory = root };
        if (picker.ShowDialog(this) == true) SelectBackup(picker.FileName);
    }

    internal void SelectBackup(string path)
    {
        backup = path;
        BackupName.Text = Path.GetFileName(path);
        BackupPanel.Visibility = Restore.Visibility = Visibility.Visible;
        Retry.Visibility = Status.Visibility = Visibility.Collapsed;
        Choose.Content = "Cancel";
        Choose.Focus();
    }

    private async void RestoreClicked(object sender, RoutedEventArgs args)
    {
        if (root is null || backup is not { } path || pending is not null) return;
        using var operation = new CancellationTokenSource();
        pending = operation;
        Restore.IsEnabled = false;
        Restore.Content = "Restoring…";
        Status.Visibility = Visibility.Collapsed;
        try
        {
            Recovered = await Task.Run(() => StudyStore.RecoverLibrary(root, path, operation.Token), operation.Token);
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        catch (Exception error)
        {
            Status.Text = error switch
            {
                InvalidOperationException or InvalidDataException => error.Message,
                System.Text.Json.JsonException => "This ZIP does not contain a readable workspace.",
                _ => "Check the backup, free space and folder permissions before trying again."
            };
            Status.Visibility = Visibility.Visible;
        }
        finally
        {
            pending = null;
            Restore.IsEnabled = true;
            Restore.Content = "Restore workspace";
        }
        if (Recovered is not null) Close();
        else if (operation.IsCancellationRequested) CancelOrClose();
    }
}
