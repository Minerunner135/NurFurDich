using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace JustForYou;

public partial class MainWindow : Window
{
    private readonly StudyStore store;
    private readonly OpenAi api;
    private Workspace? workspace;
    private Conversation? chat;
    private StudyGoal? goal;
    private string page = "Study chat";
    private string draft = "";
    private CancellationTokenSource? pending;
    private bool importing;
    private bool showMeta;
    private SourceRef? shownSource;
    private TextBox? composer;
    private StackPanel? chatTimeline;
    private ScrollViewer? chatScroll;
    private StackPanel? metaTimeline;
    private bool Busy => pending is not null || importing;
    internal MainWindow(StudyStore store)
    {
        InitializeComponent();
        this.store = store;
        api = new OpenAi(store);
        workspace = store.Data.Workspaces.FirstOrDefault(w => w.Id == store.Data.ActiveWorkspace)
            ?? store.Data.Workspaces.FirstOrDefault();
        chat = workspace?.Chats.LastOrDefault();
        SourceInitialized += (_, _) => SetDarkCaption(this);
        SizeChanged += (_, _) => ResizeInspector();
        Closing += (_, args) =>
        {
            if (!Busy) return;
            pending?.Cancel();
            args.Cancel = true;
            Say("Wait for the current operation to finish.");
        };
        PreviewKeyDown += OnShortcut;
        Render();
    }

    internal static void SetDarkCaption(Window window)
    {
        var value = 1;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, 20, ref value, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    private Brush Colour(string resource) => (Brush)FindResource(resource);
    private Style StyleFor(string resource) => (Style)FindResource(resource);
    private static Thickness Space(double top, double bottom = 0) => new(0, top, 0, bottom);

    private TextBlock Text(string value, double size = 13, string colour = "Text", bool strong = false)
        => new() { Text = value, FontSize = size, Foreground = Colour(colour), FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal };

    private Button Button(string title, Action action, string? style = null)
    {
        var button = new Button { Content = title };
        if (style is not null) button.Style = StyleFor(style);
        button.Click += (_, _) => action();
        return button;
    }

    private TextBox Field(string name, string value = "", int maxLength = 500)
    {
        var box = new TextBox { Text = value, MinHeight = 34, MaxLength = maxLength, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, name);
        return box;
    }

    private void Say(string message, bool error = false)
    {
        StatusText.Text = message;
        StatusText.Foreground = Colour(error ? "Error" : "Secondary");
        StatusBar.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    private bool Save()
    {
        try { store.Save(); return true; }
        catch (Exception ex) { Say("Could not save. " + ex.Message, true); return false; }
    }

    private void Navigate(string view)
    {
        if (Busy) return;
        page = view;
        Say("");
        Render();
        if (SystemParameters.ClientAreaAnimation)
            PageHost.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.8, 1,
                TimeSpan.FromMilliseconds(100)) { FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
    }

    private void SelectWorkspace(Workspace item)
    {
        if (Busy) return;
        workspace = item;
        store.Data.ActiveWorkspace = item.Id;
        goal = null;
        chat = item.Chats.LastOrDefault();
        draft = "";
        showMeta = false;
        shownSource = null;
        if (Save()) Navigate("Study chat");
    }

    private void SelectChat(Conversation? item)
    {
        if (Busy) return;
        chat = item;
        draft = "";
        Navigate("Study chat");
    }

    private void NewWorkspaceClicked(object sender, RoutedEventArgs args) => CreateWorkspace();
    private void SearchClicked(object sender, RoutedEventArgs args) => Search();
    private void SettingsClicked(object sender, RoutedEventArgs args) => Navigate("Settings");
    private void CloseInspectorClicked(object sender, RoutedEventArgs args)
    {
        showMeta = false;
        shownSource = null;
        RenderInspector();
    }

    private void OnShortcut(object sender, KeyEventArgs args)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (args.Key == Key.K) { args.Handled = true; Search(); }
        if (args.Key == Key.N) { args.Handled = true; if (workspace is null) CreateWorkspace(); else SelectChat(null); }
    }

    private void CreateWorkspace()
    {
        if (Busy) return;
        var name = Prompt("Create workspace", "Workspace name", "", "Create", 90);
        if (name is null) return;
        var item = new Workspace { Name = name };
        store.Data.Workspaces.Add(item);
        SelectWorkspace(item);
    }

    private void Render()
    {
        WorkspaceList.Children.Clear();
        Navigation.Children.Clear();
        ChatList.Children.Clear();
        HeaderActions.Children.Clear();
        foreach (var item in store.Data.Workspaces)
        {
            AddNav(WorkspaceList, "□  " + item.Name, () => SelectWorkspace(item), item == workspace);
        }
        foreach (var (title, icon) in new[]
        {
            ("Study chat", "◫"), ("Materials", "▤"), ("Learning objectives", "◎"), ("Review", "↻"), ("Progress", "◷")
        })
            AddNav(Navigation, icon + "  " + title, () => Navigate(title), page == title);
        ChatLabel.Visibility = workspace is null ? Visibility.Collapsed : Visibility.Visible;
        if (workspace is not null)
        {
            AddNav(ChatList, "+  New chat", () => SelectChat(null), false);
            foreach (var item in workspace.Chats.AsEnumerable().Reverse())
                AddNav(ChatList, item.Title, () => SelectChat(item), chat == item && page == "Study chat");
        }
        Breadcrumb.Text = page == "Study chat" ? chat?.Title ?? "New conversation" : page;
        ContextLine.Text = page == "Settings" ? "Local app" : workspace is null ? "Personal study library" :
            workspace.Name + (page == "Study chat" ? "   ·   " + store.Data.Api.Model : "");
        FilterHistory();
        if (workspace is not null && page != "Settings")
        {
            HeaderActions.Children.Add(Button("Study notes", () =>
            {
                showMeta = !showMeta;
                shownSource = null;
                RenderInspector();
            }));
        }
        composer = null;
        PageHost.Content = page switch
        {
            "Settings" => Settings(),
            _ when workspace is null => Welcome(),
            "Materials" => Materials(workspace),
            "Learning objectives" => Goals(workspace),
            "Review" => Review(workspace),
            "Progress" => Progress(workspace),
            _ => Chat(workspace)
        };
        RenderInspector();
    }

    private void ToggleLibrary(object sender, RoutedEventArgs args)
    {
        var visible = Library.Visibility != Visibility.Visible;
        Library.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        LibraryWidth.Width = new GridLength(visible ? 250 : 0);
    }

    private void FilterChanged(object sender, TextChangedEventArgs args) => FilterHistory();

    private void FilterHistory()
    {
        if (ChatList is null || FilterHint is null) return;
        var query = HistoryFilter.Text.Trim();
        FilterHint.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var button in ChatList.Children.OfType<Button>())
            button.Visibility = AutomationProperties.GetName(button).Contains(query, StringComparison.CurrentCultureIgnoreCase)
                ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddNav(StackPanel container, string label, Action click, bool active)
    {
        var button = Button(label, click, "NavButton");
        var split = label.IndexOf("  ", StringComparison.Ordinal);
        var glyph = split < 1 ? "" : label[..split] switch
        {
            "◫" => "\uE8F2", "▤" => "\uE8A5", "◎" => "\uE7C1", "↻" => "\uE72C",
            "◷" => "\uE9D9", "□" => "\uE8B7", "+" => "\uE710", _ => ""
        };
        var row = new DockPanel();
        if (glyph.Length > 0)
        {
            row.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 14, Width = 24, VerticalAlignment = VerticalAlignment.Center, Foreground = Colour(active ? "Text" : "Muted") });
        }
        row.Children.Add(new TextBlock { Text = glyph.Length > 0 ? label[(split + 2)..] : label, TextWrapping = TextWrapping.NoWrap,
            FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
        button.Content = row;
        AutomationProperties.SetName(button, label);
        if (active) button.Background = Colour("Selected");
        container.Children.Add(button);
    }

    private void ResizeInspector()
    {
        var width = ActualWidth > 0 ? ActualWidth : Width;
        var open = showMeta || shownSource is not null;
        var overlay = open && width < 970;
        InspectorWidth.Width = new GridLength(open && !overlay ? 318 : 0);
        Grid.SetColumn(Inspector, overlay ? 1 : 2);
        Panel.SetZIndex(Inspector, overlay ? 5 : 0);
        Inspector.Width = overlay ? 278 : double.NaN;
        Inspector.HorizontalAlignment = overlay ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        Inspector.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenSource(SourceRef reference)
    {
        shownSource = reference;
        showMeta = false;
        RenderInspector();
    }

    private async void Import(Workspace item, string[]? selected = null)
    {
        if (Busy) return;
        if (selected is null)
        {
            var picker = new OpenFileDialog { Filter = "PDF-Dokumente (*.pdf)|*.pdf", Multiselect = true };
            if (picker.ShowDialog(this) != true) return;
            selected = picker.FileNames;
        }
        if (selected.Length > 12)
        {
            Say("Import up to twelve PDFs at a time.", true);
            return;
        }
        importing = true;
        Say("Extracting PDF text and page references locally…");
        try
        {
            var known = item.Materials.Select(material => material.Hash).ToHashSet();
            var incoming = await Task.Run(() => selected.Select(Documents.Read)
                .Where(entry => known.Add(entry.Material.Hash)).ToArray());
            store.CommitImport(item, incoming);
            page = "Materials";
            Render();
            Say(incoming.Length == 0 ? "The selected PDFs are already in this workspace." :
                $"{incoming.Length} PDF(s) imported. {item.Goals.Count} Learning objectives in this workspace.");
        }
        catch (Exception error) { Say("Could not import the PDF. " + error.Message, true); }
        finally { importing = false; }
    }

    private async void Send(bool assess = false, bool meta = false, string? entered = null)
    {
        if (Busy || workspace is not { } item) return;
        var value = (entered ?? draft).Trim();
        if (value.Length == 0) return;
        if (assess && goal is null)
        {
            Say("Select a learning objective before requesting an assessment.", true);
            return;
        }
        var apiSettings = store.Data.Api;
        var activeChat = chat;
        var selectedGoal = goal;
        if (assess && !apiSettings.ShareSources)
        {
            Say("Enable PDF excerpt sharing in Settings to request an assessment.", true);
            return;
        }
        var sources = apiSettings.ShareSources ? Documents.FindSources(item, value, selectedGoal) : [];
        var instruction = new StringBuilder(meta
            ? "The learner is working on study notes. Suggest edits only and do not claim to have saved changes.\n"
            : assess ? "Assess the answer against the selected learning objective.\n" : "Continue the study conversation.\n");
        if (selectedGoal is not null && apiSettings.ShareSources)
            instruction.AppendLine("Selected learning objective: " + selectedGoal.Text);
        if (apiSettings.ShareHistory)
            foreach (var message in (meta ? item.Meta : activeChat?.Messages ?? []).TakeLast(8))
                instruction.AppendLine($"Previous message [{message.Role}]: {Limit(message.Text, 850)}");
        for (int n = 0; n < sources.Count; n++)
            instruction.AppendLine($"<excerpt number=\"{n + 1}\" page=\"{sources[n].Source.Page}\">\n{sources[n].Excerpt}\n</excerpt>");
        instruction.AppendLine("Current learner request:\n" + value);

        using var cancellation = new CancellationTokenSource();
        pending = cancellation;
        var cancelButton = Button("Stop", cancellation.Cancel);
        HeaderActions.Children.Add(cancelButton);
        var sendingEditor = composer;
        if (sendingEditor is not null) sendingEditor.IsReadOnly = true;
        var timeline = meta ? metaTimeline : chatTimeline;
        var live = Text("OpenAI is responding…", meta ? 13 : 15, "Secondary");
        live.Margin = Space(8, 15);
        var waiting = Stack();
        AppendMessage(waiting, item, new ChatMessage("You", value, []), meta);
        waiting.Children.Add(live);
        timeline?.Children.Add(waiting);
        if (!meta) chatScroll?.ScrollToEnd();
        Say("Sending the request to OpenAI…");
        try
        {
            var tools = !meta && apiSettings.ShareSources && item.Materials.Count > 0 ? new StudyTools(item, selectedGoal, sources) : null;
            var response = await api.Send(instruction.ToString(), sources.Count, assess, cancellation.Token, text =>
            {
                var followTail = !meta && chatScroll is { } scroll && scroll.ScrollableHeight - scroll.VerticalOffset < 32;
                live.Text = text;
                if (followTail) chatScroll?.ScrollToEnd();
            }, tools, () => sources.Count);
            var cited = response.Sources.Select(index => sources[index - 1].Source).ToList();
            var userMessage = new ChatMessage("You", value, []);
            var replyText = assess ? $"{response.Text}\n\nAssessment: {response.Score}/3. {response.Feedback}" : response.Text;
            var tutorMessage = new ChatMessage("Tutor", replyText, cited);
            if (meta) item.Meta.AddRange([userMessage, tutorMessage]);
            else
            {
                activeChat ??= new Conversation { Title = Limit(value.Replace('\n', ' '), 34) };
                if (!item.Chats.Contains(activeChat)) item.Chats.Add(activeChat);
                activeChat.Messages.AddRange([userMessage, tutorMessage]);
                chat = activeChat;
                if (assess && selectedGoal is not null)
                    item.Evidence.Add(new Evidence(selectedGoal.Id, value, response.Score, response.Feedback, DateTimeOffset.Now));
                draft = "";
            }
            if (Save()) Say(assess ? "Assessment saved to your progress." : "");
            pending = null;
            Render();
        }
        catch (OperationCanceledException)
        {
            Say(cancellation.IsCancellationRequested ? "Request stopped. Your draft is still available." :
                "OpenAI took too long to respond. Your draft is still available.", !cancellation.IsCancellationRequested);
        }
        catch (Exception error) { Say(error.Message, true); }
        finally
        {
            pending = null;
            if (sendingEditor is not null) sendingEditor.IsReadOnly = false;
            timeline?.Children.Remove(waiting);
            HeaderActions.Children.Remove(cancelButton);
        }
    }

    private static string Limit(string value, int size) => value.Length <= size ? value : value[..size] + "…";

    private void DeleteWorkspace(Workspace item)
    {
        if (Busy || MessageBox.Show(this, $"Delete the workspace {item.Name} and its local documents, chats, and study progress?",
                "Delete workspace", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            store.DeleteWorkspace(item);
            workspace = store.Data.Workspaces.FirstOrDefault();
            chat = workspace?.Chats.LastOrDefault();
            goal = null;
            shownSource = null;
            showMeta = false;
            Navigate("Study chat");
        }
        catch (Exception error) { Say(error.Message, true); }
    }

    private void ExportWorkspace(Workspace item)
    {
        var dialog = new SaveFileDialog { Filter = "ZIP archive (*.zip)|*.zip", FileName = "Workspace.zip", InitialDirectory = StoragePaths.DocumentsDirectory };
        if (dialog.ShowDialog(this) != true) return;
        try { store.Export(item, dialog.FileName); Say("Workspace exported as a ZIP file."); }
        catch (Exception error) { Say("Could not export. " + error.Message, true); }
    }

    private void RestoreWorkspace()
    {
        if (Busy) return;
        var dialog = new OpenFileDialog { Filter = "Workspace backup (*.zip)|*.zip" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var restored = store.Restore(dialog.FileName);
            SelectWorkspace(restored);
            Say("Workspace restored as a separate copy.");
        }
        catch (Exception error) { Say("Could not restore. " + error.Message, true); }
    }
}
