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

namespace NurFurDich;

public partial class MainWindow : Window
{
    private readonly StudyStore store;
    private readonly OpenAi api;
    private readonly ChatGptSignIn chatGpt = new();
    private Workspace? workspace;
    private Conversation? chat;
    private string page = "Home";
    private string returnFromSettings = "Home";
    private bool libraryOpen = true;
    private int settingsSection;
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
        api = new OpenAi(store, getPlanToken: chatGpt.Token);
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
        if (SystemParameters.HighContrast) return;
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

    private Button IconAction(string glyph, string label, Action action, string style = "IconButton")
    {
        var button = Button(glyph, action, style);
        button.FontFamily = new FontFamily("Segoe MDL2 Assets");
        button.FontSize = 14;
        button.ToolTip = label;
        AutomationProperties.SetName(button, label);
        return button;
    }

    private TextBlock Glyph(string glyph, string colour = "Muted", double size = 14)
    {
        var icon = Text(glyph, size, colour);
        icon.FontFamily = new FontFamily("Segoe MDL2 Assets");
        icon.VerticalAlignment = VerticalAlignment.Center;
        return icon;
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
        if (view == "Settings" && page != "Settings") returnFromSettings = page;
        page = view;
        if (page == "Home")
        {
            showMeta = false;
            shownSource = null;
        }
        Say("");
        Render();
        var focus = page == "Home"
            ? (FrameworkElement?)homeFocus
            : page == "Lernchat" ? composer : null;
        if (focus is not null)
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (focus.IsLoaded && focus.IsVisible) focus.Focus();
            }, System.Windows.Threading.DispatcherPriority.Input);
        if (SystemParameters.ClientAreaAnimation)
            PageHost.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.8, 1,
                TimeSpan.FromMilliseconds(100)) { FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
    }

    private void SelectWorkspace(Workspace item)
    {
        if (Busy) return;
        if (page != "Home" || workspace != item)
        {
            chat = item.Chats.LastOrDefault();
            draft = "";
        }
        workspace = item;
        store.Data.ActiveWorkspace = item.Id;
        showMeta = false;
        shownSource = null;
        if (Save()) Navigate("Lernchat");
    }

    private void SelectChat(Conversation? item)
    {
        if (Busy) return;
        chat = item;
        draft = "";
        Navigate("Lernchat");
    }

    private void NewWorkspaceClicked(object sender, RoutedEventArgs args) => CreateWorkspace();
    private void HomeClicked(object sender, RoutedEventArgs args) => Navigate("Home");
    private void NewChatClicked(object sender, RoutedEventArgs args)
    {
        if (Busy || workspace is null) return;
        SelectChat(null);
        composer?.Focus();
    }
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
        if (args.Key == Key.N)
        {
            args.Handled = true;
            if (workspace is null || page == "Home") CreateWorkspace();
            else NewChatClicked(sender, args);
        }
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
        if (workspace is null && page is ("Lernchat" or "Materials")) page = "Home";
        ApplyLibraryLayout();
        WorkspaceList.Children.Clear();
        Navigation.Children.Clear();
        ChatList.Children.Clear();
        HeaderActions.Children.Clear();
        foreach (var item in store.Data.Workspaces)
            AddNav(WorkspaceList, item.Name, () => SelectWorkspace(item), item == workspace, "\uE8B7");
        AddNav(Navigation, "Lernchat", () => Navigate("Lernchat"), page == "Lernchat", "\uE8F2");
        AddNav(Navigation, "Materials", () => Navigate("Materials"), page == "Materials", "\uE8A5");
        Navigation.Visibility = workspace is null ? Visibility.Collapsed : Visibility.Visible;
        ChatTools.Visibility = Navigation.Visibility;
        ChatLabel.Visibility = workspace is null ? Visibility.Collapsed : Visibility.Visible;
        if (workspace is not null)
        {
            foreach (var item in workspace.Chats.AsEnumerable().Reverse())
                AddNav(ChatList, item.Title, () => SelectChat(item), chat == item && page == "Lernchat", "\uE134");
        }
        Breadcrumb.Text = page switch
        {
            "Home" => "",
            "Lernchat" => chat?.Title ?? "Neues Gespräch",
            _ => page
        };
        ContextLine.Text = page switch
        {
            "Home" => "",
            "Settings" => "Local app",
            _ => workspace?.Name ?? ""
        };
        ContextLine.Visibility = ContextLine.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        HomeNav.Background = page == "Home" ? Colour("Selected") : Brushes.Transparent;
        HomeNav.BorderBrush = page == "Home" ? Colour("AccentBorder") : Brushes.Transparent;
        AutomationProperties.SetItemStatus(HomeNav, page == "Home" ? "Current page" : "");
        SettingsNav.Background = page == "Settings" ? Colour("Selected") : Brushes.Transparent;
        SettingsNav.BorderBrush = page == "Settings" ? Colour("AccentBorder") : Brushes.Transparent;
        SettingsNav.Visibility = page == "Settings" ? Visibility.Collapsed : Visibility.Visible;
        FilterHistory();
        if (page == "Settings")
            HeaderActions.Children.Add(Button("Back", () => Navigate(returnFromSettings), "ToolbarButton"));
        if (page == "Lernchat" && workspace is not null)
        {
            var mcp = Button("Quellen · " + McpStatus, () => Navigate("MCP tools"), "ToolbarButton");
            mcp.ToolTip = "MCP-Quellensuche verwalten";
            AutomationProperties.SetName(mcp, "MCP-Quellensuche verwalten");
            HeaderActions.Children.Add(mcp);
        }
        if (workspace is not null && page is ("Lernchat" or "Materials"))
        {
            var notes = Button(page == "Lernchat" ? "Notizen" : "Study notes", () =>
            {
                showMeta = !showMeta;
                shownSource = null;
                RenderInspector();
            }, "ToolbarButton");
            notes.Margin = new Thickness(4, 0, 0, 0);
            HeaderActions.Children.Add(notes);
        }
        composer = null;
        PageHost.Content = page switch
        {
            "Home" => WorkspaceHome(),
            "Settings" => Settings(),
            "MCP tools" => McpSettings(),
            "Materials" when workspace is { } item => Materials(item),
            "Lernchat" when workspace is { } item => Chat(item),
            _ => WorkspaceHome()
        };
        RenderInspector();
    }

    private string McpStatus => !store.Data.Api.ShareSources ? "Aus" :
        workspace?.Materials.Count > 0 ? "An" : "PDFs fehlen";

    private void ToggleLibrary(object sender, RoutedEventArgs args)
    {
        libraryOpen = !libraryOpen;
        ApplyLibraryLayout();
        ResizeInspector();
    }

    private void ApplyLibraryLayout()
    {
        var canShowLibrary = page is not ("Home" or "Settings");
        LibraryToggle.Visibility = canShowLibrary ? Visibility.Visible : Visibility.Collapsed;
        var visible = libraryOpen && canShowLibrary;
        Library.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        LibraryWidth.Width = new GridLength(visible ? 232 : 0);
    }

    private void FilterChanged(object sender, TextChangedEventArgs args) => FilterHistory();

    private void FilterHistory()
    {
        if (ChatList is null || FilterHint is null || EmptyHistory is null) return;
        var query = HistoryFilter.Text.Trim();
        FilterHint.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var button in ChatList.Children.OfType<Button>())
            button.Visibility = AutomationProperties.GetName(button).Contains(query, StringComparison.CurrentCultureIgnoreCase)
                ? Visibility.Visible : Visibility.Collapsed;
        EmptyHistory.Visibility = workspace is not null &&
            !ChatList.Children.OfType<Button>().Any(button => button.Visibility == Visibility.Visible)
                ? Visibility.Visible : Visibility.Collapsed;
        EmptyHistory.Text = query.Length == 0 ? "Noch keine Chats" : "Keine passenden Chats";
    }

    private void AddNav(StackPanel container, string label, Action click, bool active, string glyph)
    {
        var button = Button(label, click, "NavButton");
        var row = new DockPanel();
        var icon = Glyph(glyph, active ? "Primary" : "Muted");
        icon.Width = 25;
        row.Children.Add(icon);
        row.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.NoWrap,
            FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
        button.Content = row;
        button.ToolTip = label;
        AutomationProperties.SetName(button, label);
        if (active)
        {
            button.FontWeight = FontWeights.SemiBold;
            if (container == ChatList || container == Navigation && (chat is null || page != "Lernchat"))
            {
                button.Background = Colour("Selected");
                button.BorderBrush = Colour("AccentBorder");
            }
            else if (container == WorkspaceList)
                button.BorderBrush = Colour("Border");
        }
        container.Children.Add(button);
    }

    private void ResizeInspector()
    {
        var width = ActualWidth > 0 ? ActualWidth : Width;
        var open = page is not ("Home" or "Settings" or "MCP tools") && (showMeta || shownSource is not null);
        var overlay = open && width - LibraryWidth.Width.Value < 765;
        InspectorWidth.Width = new GridLength(open && !overlay ? 312 : 0);
        Grid.SetColumn(Inspector, overlay ? 1 : 2);
        Panel.SetZIndex(Inspector, overlay ? 5 : 0);
        Inspector.Width = overlay ? 278 : double.NaN;
        Inspector.HorizontalAlignment = overlay ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        Inspector.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenSource(SourceRef reference)
    {
        if (page == "Home") Navigate("Materials");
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
                $"{incoming.Length} PDF(s) imported.");
        }
        catch (Exception error) { Say("Could not import the PDF. " + error.Message, true); }
        finally { importing = false; }
    }

    private async void Send(bool meta = false, string? entered = null)
    {
        if (Busy || workspace is not { } item) return;
        var value = (entered ?? draft).Trim();
        if (value.Length == 0) return;
        var apiSettings = store.Data.Api;
        var activeChat = chat;
        List<(SourceRef Source, string Name, string Excerpt)> sources = [];
        var instruction = new StringBuilder(meta
            ? "The learner is working on study notes. Suggest edits only and do not claim to have saved changes.\n"
            : "Continue the study conversation.\n");
        if (apiSettings.ShareHistory)
            foreach (var message in (meta ? item.Meta : activeChat?.Messages ?? []).TakeLast(8))
                instruction.AppendLine($"Previous message [{message.Role}]: {Limit(message.Text, 850)}");
        instruction.AppendLine("Current learner request:\n" + value);

        using var cancellation = new CancellationTokenSource();
        pending = cancellation;
        var cancelButton = Button("Stop", cancellation.Cancel);
        HeaderActions.Children.Add(cancelButton);
        var sendingEditor = composer;
        if (sendingEditor is not null) sendingEditor.IsReadOnly = true;
        var timeline = meta ? metaTimeline : chatTimeline;
        var live = Text("OpenAI antwortet …", meta ? 13 : 15, "Secondary");
        live.Margin = Space(8, 15);
        var waiting = Stack();
        AppendMessage(waiting, item, new ChatMessage("Du", value, []), meta);
        waiting.Children.Add(live);
        timeline?.Children.Add(waiting);
        if (!meta) chatScroll?.ScrollToEnd();
        Say("Anfrage wird an OpenAI gesendet …");
        try
        {
            await using var tools = apiSettings.ShareSources && item.Materials.Count > 0
                ? StudyTools.Start(store, item, sources)
                : null;
            var response = await api.Send(instruction.ToString(), cancellation.Token, text =>
            {
                var followTail = !meta && chatScroll is { } scroll && scroll.ScrollableHeight - scroll.VerticalOffset < 32;
                live.Text = text;
                if (followTail) chatScroll?.ScrollToEnd();
            }, tools, () => sources.Count, () =>
            {
                live.Text = "MCP durchsucht die PDFs im Arbeitsbereich …";
                Say("MCP-Quellensuche läuft.");
            });
            var cited = response.Sources.Select(index => sources[index - 1].Source).ToList();
            var userMessage = new ChatMessage("Du", value, []);
            var tutorMessage = new ChatMessage("Tutor", response.Text, cited);
            if (meta) item.Meta.AddRange([userMessage, tutorMessage]);
            else
            {
                activeChat ??= new Conversation { Title = Limit(value.Replace('\n', ' '), 34) };
                if (!item.Chats.Contains(activeChat)) item.Chats.Add(activeChat);
                activeChat.Messages.AddRange([userMessage, tutorMessage]);
                chat = activeChat;
                draft = "";
            }
            if (Save())
                Say(tools?.WasCalled == true ? "MCP-Quellensuche verwendet." : "");
            pending = null;
            Render();
        }
        catch (OperationCanceledException)
        {
            Say(cancellation.IsCancellationRequested ? "Anfrage gestoppt. Dein Entwurf bleibt erhalten." :
                "OpenAI hat zu lange gebraucht. Dein Entwurf bleibt erhalten.", !cancellation.IsCancellationRequested);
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
            shownSource = null;
            showMeta = false;
            Navigate("Home");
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
