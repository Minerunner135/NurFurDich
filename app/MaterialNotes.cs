using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace NurFurDich;

public partial class MainWindow
{
    private void MoveDocument(Workspace item, Material file)
    {
        if (Busy || workspace != item) return;
        var panel = Stack(18);
        var folder = Field(T("Folder name"), file.Folder, 80);
        AddSetting(panel, T("Folder name"), folder);
        StudyText(panel, T("Enter a new name or leave blank to move out of a folder."), size: 13);
        var existing = item.Materials.Select(m => m.Folder).Where(f => f.Length > 0).Distinct().Order().ToList();
        if (existing.Count > 0)
        {
            var choose = new ComboBox { ItemsSource = existing, MinHeight = 34 };
            choose.SelectionChanged += (_, _) => folder.Text = choose.SelectedItem as string ?? "";
            AutomationProperties.SetName(choose, T("Existing folders"));
            AddSetting(panel, T("Existing folders"), choose);
        }
        var dialog = Dialog(T("Move to folder"), panel);
        var move = Button(T("Move"), () => dialog.DialogResult = true, "PrimaryButton");
        void Validate() => move.IsEnabled = file.Folder != folder.Text.Trim();
        Validate();
        folder.TextChanged += (_, _) => Validate();
        AddDialogActions(dialog, panel, T("Cancel"), move);
        dialog.Loaded += (_, _) => { folder.Focus(); folder.SelectAll(); };
        if (dialog.ShowDialog() != true) return;
        var before = file.Folder;
        file.Folder = existing.FirstOrDefault(name => name.Equals(folder.Text.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? folder.Text.Trim();
        if (!Save()) { file.Folder = before; return; }
        Session(item).MaterialFolder = file.Folder.Length == 0 ? null : file.Folder;
        Render();
    }

    private static PageMark SelectionMark(Material file, int pageNumber, TextBox? box)
    {
        string original = file.Pages[pageNumber - 1];
        string quote = "";
        int offset = 0;
        if (box is { SelectionLength: > 0 })
        {
            // WPF expands line breaks to CRLF. Save offsets in the original, unmodified text.
            int SourcePosition(int index)
            {
                int count = box.Text[..index].ReplaceLineEndings("\n").Length;
                int position = 0;
                while (count-- > 0 && position < original.Length)
                {
                    if (original[position++] == '\r' && position < original.Length && original[position] == '\n')
                        position++;
                }
                return position;
            }
            offset = SourcePosition(box.SelectionStart);
            int end = SourcePosition(box.SelectionStart + box.SelectionLength);
            quote = original[offset..end];
        }
        return new(Guid.NewGuid(), pageNumber, quote, "", offset);
    }

    private bool EditMark(Material file, int pageNumber, TextBox? box = null, PageMark? previous = null,
        Window? owner = null)
    {
        if (Busy || workspace?.Materials.Contains(file) != true) return false;
        var mark = previous ?? SelectionMark(file, pageNumber, box);
        if (mark.Quote.Length > 900)
        {
            Say(T("Choose a passage of up to 900 characters."), true);
            return false;
        }
        var panel = Stack(19);
        StudyText(panel, $"{file.Name}  ·  {T(file.Unit)} {mark.Page}", true, 14);
        if (mark.Quote.Length > 0) StudyText(panel, "“" + mark.Quote + "”");
        var note = StudyField(T("Comment"), mark.Comment, 1500, 97);
        AddSetting(panel, T("Comment (optional)"), note);
        var dialog = Dialog(previous != null ? T("Edit highlight") : T("Add highlight"), Scroll(panel), 475, owner);
        AddDialogActions(dialog, panel, T("Cancel"), Button(T("Save"), () => dialog.DialogResult = true, "PrimaryButton"));
        dialog.Loaded += (_, _) => note.Focus();
        if (dialog.ShowDialog() != true) return false;
        var next = mark with { Comment = note.Text.Trim() };
        var index = previous == null ? file.Marks.Count : file.Marks.IndexOf(previous);
        if (previous == null) file.Marks.Add(next); else file.Marks[index] = next;
        if (Save()) return true;
        if (previous == null) file.Marks.Remove(next); else file.Marks[index] = previous;
        return false;
    }

    private void ManageMarks(Workspace item, Material file)
    {
        if (Busy || workspace != item) return;
        var panel = Stack(18);
        var dialog = Dialog(T("Highlights and notes"), Scroll(panel), 555);
        PageMark? open = null;
        void Fill()
        {
            panel.Children.Clear();
            StudyText(panel, file.Name, true, 16);
            if (file.Marks.Count == 0)
                StudyText(panel, T("Open a document and select text in the preview to highlight it. You can also mark a whole page."));
            foreach (var mark in file.Marks.OrderBy(m => m.Page).ThenBy(m => m.Offset))
            {
                var info = Stack();
                var link = Button($"{T(file.Unit)} {mark.Page}", () => { open = mark; dialog.Close(); }, "PanelAction");
                link.HorizontalAlignment = HorizontalAlignment.Left;
                info.Children.Add(link);
                if (mark.Quote.Length > 0) StudyText(info, "“" + mark.Quote + "”");
                if (mark.Comment.Length > 0) StudyText(info, mark.Comment, true);
                StudyRow(panel, info, IconAction(SymbolKind.Edit, T("Edit highlight"), () =>
                {
                    if (EditMark(file, mark.Page, previous: mark, owner: dialog)) Fill();
                }), IconAction(SymbolKind.Trash, T("Delete highlight"), () =>
                {
                    var confirm = Stack(18);
                    StudyText(confirm, T("Delete this highlight and its comment?"));
                    var decision = Dialog(T("Delete highlight"), confirm, owner: dialog);
                    AddDialogActions(decision, confirm, T("Cancel"), Button(T("Delete"), () => decision.DialogResult = true));
                    if (decision.ShowDialog() != true) return;
                    int index = file.Marks.IndexOf(mark);
                    file.Marks.RemoveAt(index);
                    if (!Save()) file.Marks.Insert(index, mark);
                    Fill();
                }));
            }
        }
        Fill();
        dialog.ShowDialog();
        Render();
        if (open != null) OpenSource(new(file.Id, open.Page), open.Quote);
    }

    private Window TextReader(Material file, int page, string query)
    {
        var panel = new DockPanel { Margin = new Thickness(20, 12, 20, 18) };
        var dialog = Dialog(file.Name, panel, 775, resizable: true);
        dialog.SizeToContent = SizeToContent.Manual;
        dialog.Height = Math.Min(780, SystemParameters.WorkArea.Height - 48);
        dialog.MinHeight = 380;
        dialog.MinWidth = 530;
        var toolbar = new DockPanel { Margin = Space(0, 14) };
        DockPanel.SetDock(toolbar, Dock.Top);
        panel.Children.Add(toolbar);
        var field = Field(T("Find text"), query, 160);
        var text = StudyField(T("Document text"), "", 0);
        text.Height = double.NaN;
        text.FontSize = 16;
        text.Padding = new Thickness(21);
        text.IsReadOnly = true;
        text.IsInactiveSelectionHighlightEnabled = true;
        var pager = new ContentControl { Width = 185, Margin = new Thickness(0, 0, 12, 0) };
        var description = Text("", 13, "Secondary");
        var next = IconAction(SymbolKind.Right, T("Next match"), () => Find(true));
        var mark = IconAction(SymbolKind.Note, T("Highlight or comment"), () => EditMark(file, page, text, owner: dialog));
        DockPanel.SetDock(mark, Dock.Right);
        toolbar.Children.Add(mark);
        DockPanel.SetDock(next, Dock.Right);
        toolbar.Children.Add(next);
        toolbar.Children.Add(pager);
        toolbar.Children.Add(field);
        DockPanel.SetDock(description, Dock.Top);
        panel.Children.Add(description);
        panel.Children.Add(text);

        void Show(int number)
        {
            page = number;
            dialog.Tag = page;
            pager.Content = PagePicker(page, file.Pages.Count, Show, file.Unit);
            description.Text = $"{file.Format}  ·  {T(file.Unit)} {number}  ·  {T("Text view")}";
            text.Text = file.Pages[page - 1];
            text.Select(0, 0);
            text.ScrollToHome();
        }
        void Find(bool advance)
        {
            var term = field.Text.Trim();
            if (term == "") { field.Focus(); return; }
            for (int i = 0; i <= file.Pages.Count; i++)
            {
                int number = (page + i - 1) % file.Pages.Count + 1;
                var display = file.Pages[number - 1].ReplaceLineEndings("\r\n");
                int from = advance && i == 0 ? Math.Min(display.Length, text.SelectionStart + text.SelectionLength) : 0;
                int index = display.IndexOf(term, from, StringComparison.OrdinalIgnoreCase);
                if (index < 0) continue;
                Show(number);
                text.Select(index, term.Length);
                text.UpdateLayout();
                int line = text.GetLineIndexFromCharacterIndex(index);
                if (line >= 0) text.ScrollToLine(line);
                return;
            }
            description.Text = T("No matches");
        }
        field.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Find(true); e.Handled = true; } };
        field.TextChanged += (_, _) => { text.Select(0, 0); Find(false); };
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                field.Focus();
                field.SelectAll();
                e.Handled = true;
            }
        };
        Show(page);
        dialog.Loaded += (_, _) => { if (query.Length != 0) Find(false); };
        return dialog;
    }
}
