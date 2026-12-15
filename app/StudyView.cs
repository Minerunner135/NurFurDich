using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace NurFurDich;

public partial class MainWindow
{
    private UIElement StudyPage(Workspace item)
    {
        var layout = new DockPanel { Margin = new Thickness(24, 21, 21, 8), MaxWidth = 880 };
        var title = Text(T("Study"), 25, strong: true);
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        title.Margin = Space(0, 16);
        DockPanel.SetDock(title, Dock.Top);
        layout.Children.Add(title);
        var tabs = new TabControl { Style = StyleFor("SettingsTabs") };
        layout.Children.Add(tabs);
        var session = Session(item);
        var sections = new List<(string Name, StackPanel Body, Action<StackPanel> Build)>();
        void Add(string name, SymbolKind kind, Action<StackPanel> build) =>
            sections.Add((name, SettingsTab(tabs, T(name), kind), build));
        Add("Practice", SymbolKind.Quiz, body => PracticePage(item, body));
        Add("Cards", SymbolKind.Cards, body => Flashcards(item, body));
        Add("Exams", SymbolKind.Calendar, body => ExamsPage(item, body));
        Add("Memory", SymbolKind.Book, body => MemoryPage(item, body));
        tabs.SelectedIndex = Math.Max(0, sections.FindIndex(section => section.Name == session.StudySection));
        void ShowSection()
        {
            if (tabs.SelectedIndex < 0) return;
            var section = sections[tabs.SelectedIndex];
            session.StudySection = section.Name;
            section.Body.Children.Clear();
            section.Build(section.Body);
        }
        tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source == tabs) ShowSection();
        };
        ShowSection();
        return layout;
    }

    private StudyMemory? ReadProfile(Workspace item)
    {
        try { return store.MemoryFor(item); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidDataException)
        {
            Say(T("Study memory unavailable. The existing file has been kept."), true);
            return null;
        }
    }

    private bool SaveProfile(Workspace item, StudyMemory memory)
    {
        try { store.WriteMemory(item, memory); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Say(T("Could not save study memory. ") + T(ex.Message), true);
            return false;
        }
    }

    private bool PruneMemory(Workspace item)
    {
        try { store.MemoryFor(item, prune: true); return true; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    private DockPanel StudyHeading(Panel body, string title, params Button[] buttons)
    {
        var row = new DockPanel { Margin = new Thickness(2, 0, 0, 11) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var button in buttons)
        {
            button.Margin = new Thickness(6, 0, 0, 0);
            actions.Children.Add(button);
        }
        DockPanel.SetDock(actions, Dock.Right);
        row.Children.Add(actions);
        var heading = Text(title, 16, strong: true);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        heading.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(heading);
        body.Children.Add(row);
        return row;
    }

    private void StudyRow(Panel body, StackPanel info, params Button[] buttons)
    {
        var row = new DockPanel();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var button in buttons)
        {
            button.Margin = new Thickness(4, 0, 0, 0);
            actions.Children.Add(button);
        }
        DockPanel.SetDock(actions, Dock.Right);
        row.Children.Add(actions);
        info.VerticalAlignment = VerticalAlignment.Center;
        info.Margin = new Thickness(2, 0, 8, 0);
        row.Children.Add(info);
        body.Children.Add(new Border { Child = row, Padding = Space(12, 12), BorderBrush = Colour("Line"),
            BorderThickness = Space(1) });
    }

    private void MemoryPage(Workspace item, StackPanel body)
    {
        var memory = ReadProfile(item);
        if (memory is null)
        {
            body.Children.Add(Text(T("Memory could not be read. Check the local file and try again. Sharing is paused."), 14));
            body.Children.Add(Button(T("Try again"), Render));
            return;
        }
        void Update(StudyMemory next)
        {
            SaveProfile(item, next);
            var offset = (body.Parent as ScrollViewer)?.VerticalOffset ?? 0;
            body.Children.Clear();
            MemoryPage(item, body);
            if (body.Parent is ScrollViewer scroll) scroll.ScrollToVerticalOffset(offset);
        }

        var privacy = SettingsGroup(body, T("For this workspace"));
        var collect = SettingSwitch(privacy, T("Suggest memories"),
            T("Let the tutor suggest a learning observation with a quote from each new chat answer. Review it here first."), memory.Collect);
        var share = SettingSwitch(privacy, T("Use approved memories in Lernchat"),
            T("Send up to 12 recent approved notes to OpenAI with each question in this workspace. Quotes stay local."), memory.Share);
        collect.Click += (_, _) => Update(memory with { Collect = collect.IsChecked == true });
        share.Click += (_, _) => Update(memory with { Share = share.IsChecked == true });
        var create = LabelAction(SymbolKind.Add, T("Add memory"), () =>
        {
            if (EditMemory(null) is { } fresh) Update(memory with { Entries = [fresh, .. memory.Entries] });
        }, "PanelAction");
        create.IsEnabled = memory.Entries.Count < StudyMemory.Limit;
        var clear = Button(T("Clear all"), () =>
        {
            if (Confirm(T("Clear memory"), T("Delete all suggestions and approved memories in this workspace and turn off both options? Chats are kept."), T("Clear all")))
                Update(memory with { Collect = false, Share = false, Entries = [] });
        }, "NavButton");
        clear.Visibility = memory.Entries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        StudyHeading(body, T("Memories"), clear, create);
        if (memory.Entries.Count == 0)
        {
            body.Children.Add(Text(T("Save a strength, a topic to practise or how you like to learn. Entries are stored separately on this device and included in workspace backups."), 13, "Secondary"));
            return;
        }
        foreach (var entry in memory.Entries.OrderBy(e => e.Approved).ThenByDescending(e => e.Updated))
        {
            var info = Stack();
            var label = (entry.Approved ? "" : T("Review  ·  ")) + T(StudyMemory.Categories[entry.Kind]);
            info.Children.Add(Text(label + "  ·  " + entry.Updated.ToLocalTime().ToString("dd.MM.yyyy"), 12, "Secondary"));
            var summary = Text(entry.Summary, 14, strong: true);
            summary.Margin = Space(4, 2);
            info.Children.Add(summary);
            if (entry.Proof is { } proof)
            {
                var source = item.Chats.First(c => c.Messages.Any(m => m.MemoryKey == proof.Message && m.Role == "Du"));
                var answer = source.Messages.First(m => m.MemoryKey == proof.Message && m.Role == "Du");
                var quote = answer.Text.Substring(proof.Offset, proof.Length);
                var link = Button(T("Open answer"), () => OpenMatch(source, answer), "NavButton");
                link.Content = Text("“" + quote + "”", 13, "Secondary");
                link.HorizontalAlignment = HorizontalAlignment.Left;
                link.ToolTip = T("Open answer in ") + source.Title;
                AutomationProperties.SetName(link, T("Open supporting answer in ") + source.Title);
                info.Children.Add(link);
            }
            void Replace(MemoryEntry update) =>
                Update(memory with { Entries = memory.Entries.Select(e => e.Id == entry.Id ? update : e).ToList() });
            var approve = IconAction(SymbolKind.Check, T("Approve memory"), () =>
                Replace(entry with { Approved = true, Updated = DateTimeOffset.UtcNow }));
            approve.Visibility = entry.Approved ? Visibility.Collapsed : Visibility.Visible;
            var edit = IconAction(SymbolKind.Edit, T("Edit memory"), () =>
            {
                if (EditMemory(entry) is { } edited) Replace(edited);
            });
            var remove = IconAction(SymbolKind.Trash, T("Delete memory"), () =>
            {
                if (!entry.Approved || Confirm(T("Delete memory"), entry.Summary, T("Delete")))
                    Update(memory with { Entries = memory.Entries.Where(e => e.Id != entry.Id).ToList() });
            });
            StudyRow(body, info, approve, edit, remove);
        }
    }

    private MemoryEntry? EditMemory(MemoryEntry? current)
    {
        var body = Stack(20);
        var kinds = StudyMemory.Categories.Keys.ToList();
        var kind = new ComboBox { ItemsSource = StudyMemory.Categories.Values.Select(T).ToArray(), MinHeight = 36,
            SelectedIndex = kinds.IndexOf(current?.Kind ?? "preference") };
        AutomationProperties.SetName(kind, T("Category"));
        AddSetting(body, T("Category"), kind);
        var summary = Field(T("Learning observation"), current?.Summary ?? "", 180);
        summary.TextWrapping = TextWrapping.Wrap;
        summary.MinHeight = 72;
        AddSetting(body, T("Learning observation"), summary);
        var dialog = Dialog(current is null ? T("Add memory") : T("Edit memory"), body, 460);
        var save = Button(current is { Approved: false } ? T("Save and approve") : T("Save"),
            () => dialog.DialogResult = true, "PrimaryButton");
        save.IsDefault = true;
        void Validate() => save.IsEnabled = StudyMemory.ValidText(summary.Text);
        summary.TextChanged += (_, _) => Validate();
        Validate();
        AddDialogActions(dialog, body, T("Cancel"), save);
        dialog.Loaded += (_, _) => summary.Focus();
        if (dialog.ShowDialog() != true) return null;
        return new(current?.Id ?? Guid.NewGuid(), kinds[kind.SelectedIndex], summary.Text.Trim(), true,
            DateTimeOffset.UtcNow, current?.Proof);
    }
}
