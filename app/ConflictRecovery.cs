using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace NurFurDich;

public partial class MainWindow
{
    private void AddConflictRecovery(StackPanel group)
    {
        if (!Directory.Exists(store.ConflictFolder)) return;
        AddRow(group, T("Saved conflicts"), store.HasConflict
            ? T("Reopen the app before you recover changes from this session.")
            : T("Choose a local snapshot and recover one workspace as a separate copy."),
            T("Review copies…"), ChooseConflict);
    }

    private async void ChooseConflict()
    {
        if (Busy || !AllowLeaveSettings()) return;
        if (store.HasConflict)
        {
            Say(T("Reopen the app before you recover changes from this session."), true);
            return;
        }
        var picker = new OpenFileDialog
        {
            InitialDirectory = store.ConflictFolder,
            Filter = T("Saved conflicts") + "|Workspaces-*.json",
            Title = T("Review copies…")
        };
        if (picker.ShowDialog(this) != true) return;
        var path = picker.FileName;
        StudyData? snapshot = null;
        if (!await RunArchive(T("Reading"), token =>
            {
                snapshot = store.ReadConflict(path);
                token.ThrowIfCancellationRequested();
            }) || snapshot is null || closeAfterOperation || !IsVisible) return;
        if (snapshot.Workspaces.Count == 0)
        {
            Say(T("There are no workspaces in this copy."), true);
            return;
        }

        var selected = SelectRecoveryWorkspace(snapshot);
        if (selected is null) return;
        Workspace? recovered = null;
        if (await RunArchive(T("Restoring"), token => recovered = store.RecoverWorkspace(selected, token)) &&
            recovered is not null && SelectWorkspace(recovered))
            Say(recovered.Materials.Any(item => !File.Exists(store.OriginalPath(item)))
                ? T("Workspace recovered. Relink missing originals in Materials.")
                : T("Workspace restored as a separate copy."));
    }

    private Workspace? SelectRecoveryWorkspace(StudyData snapshot)
    {
        var body = Stack(20);
        var description = Text(T("Only the selected workspace will be added. Your current workspaces and settings stay intact."), 13, "Secondary");
        description.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(description);
        var list = new ComboBox
        {
            ItemsSource = snapshot.Workspaces, DisplayMemberPath = nameof(Workspace.Name), MinHeight = 36,
            SelectedItem = snapshot.Workspaces.FirstOrDefault(w => w.Id == snapshot.ActiveWorkspace) ?? snapshot.Workspaces[0]
        };
        AutomationProperties.SetName(list, T("Workspace"));
        AddSetting(body, T("Workspace"), list);
        var dialog = Dialog(T("Recover workspace"), body, 465);
        var restore = Button(T("Restore as copy"), () => dialog.DialogResult = true, "PrimaryButton");
        AddDialogActions(dialog, body, T("Cancel"), restore);
        return dialog.ShowDialog() == true ? list.SelectedItem as Workspace : null;
    }
}
