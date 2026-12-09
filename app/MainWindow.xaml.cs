using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Microsoft.Win32;

namespace NurFurDich;

public partial class MainWindow : Window
{
    private readonly StudyStore store;
    private readonly OpenAi api;
    private readonly double captionHeight;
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
    private ChatScrollMotion? chatScroll;
    private StackPanel? metaTimeline;
    private ScrollViewer? metaScroll;
    private bool Busy => pending is not null || importing;
    internal MainWindow(StudyStore store, OpenAi? tutor = null)
    {
        InitializeComponent();
        captionHeight = WindowChrome.GetWindowChrome(this).CaptionHeight;
        this.store = store;
        api = tutor ?? new OpenAi(store, getPlanToken: chatGpt.Token);
        workspace = store.Data.Workspaces.FirstOrDefault(w => w.Id == store.Data.ActiveWorkspace)
            ?? store.Data.Workspaces.FirstOrDefault();
        chat = workspace?.Chats.LastOrDefault();
        StateChanged += (_, _) =>
        {
            UpdateWindowSizeButton();
            UpdateWindowFrame();
        };
        SizeChanged += (_, _) =>
        {
            UpdateWindowFrame();
            ResizeInspector();
        };
        LocationChanged += (_, _) => UpdateWindowFrame();
        DpiChanged += (_, _) => _ = Dispatcher.InvokeAsync(UpdateWindowFrame);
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

    private void MinimizeWindow(object sender, RoutedEventArgs args) => SystemCommands.MinimizeWindow(this);

    private void ToggleWindowSize(object sender, RoutedEventArgs args)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void CloseWindow(object sender, RoutedEventArgs args) => SystemCommands.CloseWindow(this);

    private void UpdateWindowSizeButton()
    {
        var maximized = WindowState == WindowState.Maximized;
        var label = maximized ? "Restore window" : "Maximize window";
        ResizeWindowButton.Content = maximized ? "\uE923" : "\uE922";
        ResizeWindowButton.ToolTip = label;
        AutomationProperties.SetName(ResizeWindowButton, label);
    }

    private void UpdateWindowFrame()
    {
        var margin = new Thickness();
        var origin = new NativePoint();
        if (WindowState == WindowState.Maximized &&
            PresentationSource.FromVisual(this) is HwndSource { CompositionTarget: { } target } source &&
            TryGetMonitorWorkArea(source.Handle, out var workArea) &&
            GetClientRect(source.Handle, out var client) &&
            ClientToScreen(source.Handle, ref origin))
        {
            var toDip = target.TransformFromDevice;
            margin = new Thickness(
                Math.Max(0, workArea.Left - origin.X) * toDip.M11,
                Math.Max(0, workArea.Top - origin.Y) * toDip.M22,
                Math.Max(0, origin.X + client.Right - workArea.Right) * toDip.M11,
                Math.Max(0, origin.Y + client.Bottom - workArea.Bottom) * toDip.M22);
        }
        if (WindowFrame.Margin == margin) return;
        WindowFrame.Margin = margin;
        WindowChrome.GetWindowChrome(this).CaptionHeight = captionHeight + margin.Top;
    }

    private static bool TryGetMonitorWorkArea(nint handle, out NativeRect workArea)
    {
        const uint nearestMonitor = 2;
        var monitor = MonitorFromWindow(handle, nearestMonitor);
        var info = new NativeMonitorInfo { Size = Marshal.SizeOf<NativeMonitorInfo>() };
        var found = GetMonitorInfo(monitor, ref info);
        workArea = info.WorkArea;
        return found;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMonitorInfo
    {
        public int Size;
        public NativeRect Bounds, WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref NativeMonitorInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(nint window, out NativeRect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClientToScreen(nint window, ref NativePoint point);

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
        StatusText.Foreground = Colour(error ? "Error" : "Muted");
        StatusText.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    private bool Save()
    {
        try { store.Save(); return true; }
        catch (Exception ex) { Say("Could not save. " + ex.Message, true); return false; }
    }

    private void Navigate(string view)
    {
        if (Busy) return;
        var changingView = page != view;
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
        if (changingView && SystemParameters.ClientAreaAnimation)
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
        if (workspace != item)
        {
            HistoryFilter.Clear();
            HistorySearch.Visibility = Visibility.Collapsed;
        }
        workspace = item;
        store.Data.ActiveWorkspace = item.Id;
        showMeta = false;
        shownSource = null;
        if (Save()) Navigate("Lernchat");
    }

    private void SelectChat(Conversation item)
    {
        if (Busy) return;
        chat = item;
        draft = "";
        Navigate("Lernchat");
    }

    private void HomeClicked(object sender, RoutedEventArgs args) => Navigate("Home");
    private void NewChatClicked(object sender, RoutedEventArgs args)
    {
        if (Busy || workspace is not { } item) return;
        var created = new Conversation();
        item.Chats.Add(created);
        if (!Save())
        {
            item.Chats.Remove(created);
            return;
        }
        HistoryFilter.Clear();
        HistorySearch.Visibility = Visibility.Collapsed;
        SelectChat(created);
        HistoryScroll.ScrollToTop();
    }

    private void RenameChat(Conversation item)
    {
        if (Busy) return;
        var title = Prompt("Chat umbenennen", "Chatname", item.Title, "Speichern", 90, cancelText: "Abbrechen");
        if (title is not null) SetChatTitle(item, title);
    }

    private void SetChatTitle(Conversation item, string title)
    {
        if (workspace?.Chats.Contains(item) != true || item.Title == title) return;
        var previous = item.Title;
        item.Title = title;
        if (!Save())
        {
            item.Title = previous;
            return;
        }
        if (item == chat && page == "Lernchat") Breadcrumb.Text = title;
        RenderChatHistory();
        Say("Chat umbenannt.");
    }

    private void ConfirmDeleteChat(Conversation item)
    {
        if (Busy || MessageBox.Show(this, $"Möchtest du den Chat «{item.Title}» mit allen Nachrichten löschen?",
                "Chat löschen", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        DeleteChat(item);
    }

    private void DeleteChat(Conversation item)
    {
        if (workspace is not { } current) return;
        int index = current.Chats.IndexOf(item);
        if (index < 0) return;
        current.Chats.RemoveAt(index);
        if (!Save())
        {
            current.Chats.Insert(index, item);
            return;
        }
        if (item == chat)
        {
            chat = current.Chats.Count == 0 ? null : current.Chats[Math.Min(index, current.Chats.Count - 1)];
            draft = "";
            if (page == "Lernchat")
            {
                shownSource = null;
                Navigate("Lernchat");
            }
            else RenderChatHistory();
        }
        else RenderChatHistory();
        Say("Chat gelöscht.");
    }
    private void SearchClicked(object sender, RoutedEventArgs args) => Search();
    private void SettingsClicked(object sender, RoutedEventArgs args) => Navigate("Settings");
    private void CloseInspectorClicked(object sender, RoutedEventArgs args)
    {
        if (Busy) return;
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
        Navigation.Children.Clear();
        HeaderActions.Children.Clear();
        WorkspaceLabel.Text = workspace?.Name ?? "";
        WorkspaceLabel.ToolTip = workspace?.Name;
        AddNav(Navigation, "Lernchat", () => Navigate("Lernchat"), page == "Lernchat", "\uE8F2");
        AddNav(Navigation, "Materials", () => Navigate("Materials"), page == "Materials", "\uE8A5");
        Navigation.Visibility = workspace is null ? Visibility.Collapsed : Visibility.Visible;
        ChatTools.Visibility = Navigation.Visibility;
        RenderChatHistory();
        Breadcrumb.Text = page switch
        {
            "Home" => "",
            "Lernchat" => chat?.Title ?? "Neues Gespräch",
            _ => page
        };
        HomeNav.Background = page == "Home" ? Colour("Selected") : Brushes.Transparent;
        HomeNav.BorderBrush = page == "Home" ? Colour("AccentBorder") : Brushes.Transparent;
        AutomationProperties.SetItemStatus(HomeNav, page == "Home" ? "Current page" : "");
        SettingsNav.Background = page == "Settings" ? Colour("Selected") : Brushes.Transparent;
        SettingsNav.BorderBrush = page == "Settings" ? Colour("AccentBorder") : Brushes.Transparent;
        SettingsNav.Visibility = page == "Settings" ? Visibility.Collapsed : Visibility.Visible;
        if (page == "Settings")
            HeaderActions.Children.Add(Button("Back", () => Navigate(returnFromSettings), "ToolbarButton"));
        if (page == "Lernchat" && workspace is not null)
        {
            var mcp = Button("Quellen · " + McpStatus, () => Navigate("MCP tools"), "NavButton");
            mcp.ToolTip = "MCP-Quellensuche verwalten";
            AutomationProperties.SetName(mcp, "MCP-Quellensuche verwalten");
            HeaderActions.Children.Add(mcp);
        }
        if (workspace is not null && page is ("Lernchat" or "Materials"))
        {
            var notes = Button(page == "Lernchat" ? "Notizen" : "Study notes", () =>
            {
                if (Busy) return;
                showMeta = !showMeta;
                shownSource = null;
                RenderInspector();
            }, "NavButton");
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

    private void RenderChatHistory()
    {
        ChatList.Children.Clear();
        var hasChats = workspace is { Chats.Count: > 0 };
        HistorySearchToggle.Visibility = hasChats ? Visibility.Visible : Visibility.Collapsed;
        if (!hasChats) HistorySearch.Visibility = Visibility.Collapsed;
        if (workspace is not null)
        {
            foreach (var item in workspace.Chats.AsEnumerable().Reverse())
                ChatList.Children.Add(ChatRow(item));
        }
        FilterHistory();
    }

    private Border ChatRow(Conversation item)
    {
        var active = item == chat && page == "Lernchat";
        var select = NavItem(item.Title, () => SelectChat(item), active);
        select.Style = StyleFor("ChatSelectButton");
        if (active) AutomationProperties.SetItemStatus(select, "Aktiver Chat");

        var menu = new ContextMenu { Style = StyleFor("ChatMenu"), Placement = PlacementMode.Bottom };
        var rename = new MenuItem { Header = "Umbenennen", Style = StyleFor("ChatMenuItem") };
        rename.Click += (_, _) => RenameChat(item);
        var delete = new MenuItem { Header = "Löschen", Style = StyleFor("ChatMenuItem") };
        delete.Click += (_, _) => ConfirmDeleteChat(item);
        menu.Items.Add(rename);
        menu.Items.Add(delete);

        var more = Button("Chat-Aktionen", () => { if (!Busy) menu.IsOpen = true; }, "ChatMenuButton");
        more.Content = Text("⋮", 17, "Muted");
        more.ToolTip = "Chat-Aktionen";
        AutomationProperties.SetName(more, "Aktionen für " + item.Title);
        more.ContextMenu = menu;
        menu.PlacementTarget = more;
        DockPanel.SetDock(more, Dock.Right);

        var row = new DockPanel();
        row.Children.Add(more);
        row.Children.Add(select);
        var frame = new Border { Tag = item, Child = row, Style = StyleFor("ChatHistoryRow") };
        Selector.SetIsSelected(frame, active);
        return frame;
    }

    private string McpStatus => !store.Data.Api.ShareSources ? "Aus" :
        workspace?.Materials.Count > 0 ? "An" : "PDFs fehlen";

    private void ToggleLibrary(object sender, RoutedEventArgs args)
    {
        var previousEdge = LibraryWidth.Width.Value + BookmarkSlide.X;
        libraryOpen = !libraryOpen;
        ApplyLibraryLayout();
        ResizeInspector();
        if (SystemParameters.ClientAreaAnimation)
        {
            BookmarkSlide.BeginAnimation(TranslateTransform.XProperty,
                new System.Windows.Media.Animation.DoubleAnimation(previousEdge - LibraryWidth.Width.Value, 0, TimeSpan.FromMilliseconds(150))
                {
                    EasingFunction = new System.Windows.Media.Animation.QuadraticEase
                    {
                        EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut
                    },
                    FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop
                });
        }
    }

    private void ApplyLibraryLayout()
    {
        var canShowLibrary = page is not ("Home" or "Settings");
        var visible = libraryOpen && canShowLibrary;
        LibraryBookmark.Visibility = canShowLibrary ? Visibility.Visible : Visibility.Collapsed;
        LibraryBookmark.IsChecked = visible;
        LibraryBookmark.ToolTip = visible ? "Hide sidebar" : "Show sidebar";
        PageHost.Margin = new Thickness(canShowLibrary ? LibraryBookmark.Width : 0, 0, 0, 0);
        Library.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        LibraryWidth.Width = new GridLength(visible ? 232 : 0);
        ContextLine.Text = !visible && canShowLibrary ? workspace?.Name ?? "" : "";
        ContextLine.Visibility = ContextLine.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void HistorySearchClicked(object sender, RoutedEventArgs args)
    {
        if (HistorySearch.Visibility == Visibility.Visible)
        {
            CloseHistorySearch();
            return;
        }
        HistorySearch.Visibility = Visibility.Visible;
        HistoryFilter.Focus();
    }

    private void HistoryFilterKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key != Key.Escape) return;
        args.Handled = true;
        CloseHistorySearch();
    }

    private void CloseHistorySearch()
    {
        HistoryFilter.Clear();
        HistorySearch.Visibility = Visibility.Collapsed;
        HistorySearchToggle.Focus();
    }

    private void FilterChanged(object sender, TextChangedEventArgs args) => FilterHistory();

    private void FilterHistory()
    {
        if (ChatList is null || FilterHint is null || EmptyHistory is null) return;
        var query = HistoryFilter.Text.Trim();
        FilterHint.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var row in ChatList.Children.OfType<Border>())
            row.Visibility = ((Conversation)row.Tag).Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                ? Visibility.Visible : Visibility.Collapsed;
        EmptyHistory.Visibility = workspace is not null &&
            !ChatList.Children.OfType<Border>().Any(row => row.Visibility == Visibility.Visible)
                ? Visibility.Visible : Visibility.Collapsed;
        EmptyHistory.Text = query.Length == 0 ? "Noch keine Chats" : "Keine passenden Chats";
    }

    private void AddNav(StackPanel container, string label, Action click, bool active, string? glyph = null)
    {
        var button = NavItem(label, click, active, glyph);
        if (active && (chat is null || page != "Lernchat"))
        {
            button.Background = Colour("Selected");
            button.BorderBrush = Colour("AccentBorder");
        }
        container.Children.Add(button);
    }

    private Button NavItem(string label, Action click, bool active, string? glyph = null)
    {
        var button = Button(label, click, "NavButton");
        var row = new DockPanel();
        if (glyph is not null)
        {
            var icon = Glyph(glyph, active ? "Primary" : "Muted");
            icon.Width = 25;
            row.Children.Add(icon);
        }
        row.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.NoWrap,
            FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
        button.Content = row;
        button.ToolTip = label;
        AutomationProperties.SetName(button, label);
        if (active) button.FontWeight = FontWeights.SemiBold;
        return button;
    }

    private void ResizeInspector()
    {
        var width = ActualWidth > 0 ? ActualWidth : Width;
        var open = page is not ("Home" or "Settings" or "MCP tools") && (showMeta || shownSource is not null);
        var overlay = open && width - LibraryWidth.Width.Value - PageHost.Margin.Left < 765;
        InspectorWidth.Width = new GridLength(open && !overlay ? 312 : 0);
        Grid.SetColumn(Inspector, overlay ? 1 : 2);
        Panel.SetZIndex(Inspector, overlay ? 5 : 0);
        Inspector.Width = overlay ? 278 : double.NaN;
        Inspector.HorizontalAlignment = overlay ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        Inspector.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenSource(SourceRef reference)
    {
        if (Busy) return;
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

    private async Task Send(TextBox editor, bool meta = false)
    {
        if (Busy || workspace is not { } item) return;
        var originalText = editor.Text;
        var value = originalText.Trim();
        if (value.Length == 0) return;
        var selectionStart = editor.SelectionStart;
        var selectionLength = editor.SelectionLength;
        Rect? launch = SystemParameters.ClientAreaAnimation && editor.IsVisible
            ? new Rect(editor.TranslatePoint(new Point(0, 0), MessageMotionLayer), editor.RenderSize)
            : null;
        var apiSettings = store.Data.Api;
        var activeChat = chat;
        var history = meta ? item.Meta : activeChat?.Messages;
        List<(SourceRef Source, string Name, string Excerpt)> sources = [];

        using var cancellation = new CancellationTokenSource();
        pending = cancellation;
        var cancelButton = Button("Stop", cancellation.Cancel);
        HeaderActions.Children.Add(cancelButton);
        editor.IsReadOnly = true;
        editor.Clear();
        var timeline = meta ? metaTimeline : chatTimeline;
        var scroll = meta ? metaScroll : null;
        var scrollMotion = meta ? null : chatScroll;
        var live = Text("OpenAI antwortet …", meta ? 13 : 15, "Muted");
        var answerPanel = AnswerPanel("Tutor", meta);
        var answer = CreateAnswer("Tutor", meta);
        answer.View.Visibility = Visibility.Collapsed;
        answerPanel.Children.Add(live);
        answerPanel.Children.Add(answer.View);
        var waiting = Stack();
        var question = QuestionBubble(value, meta);
        waiting.Children.Add(question);
        waiting.Children.Add(answerPanel);
        timeline?.Children.Add(waiting);
        Say("Anfrage wird an OpenAI gesendet …");
        if (meta) question.BringIntoView();
        else scrollMotion?.ScrollToEnd();
        var entrance = launch is { } origin ? AnimateQuestion(question, value, meta, origin, cancellation.Token) : Task.CompletedTask;
        var playback = new ChatAnswerPlayback(ShowAnswer, SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast,
            cancellation.Token);
        var answered = false;
        try
        {
            await using var tools = apiSettings.ShareSources && item.Materials.Count > 0
                ? StudyTools.Start(store, item, sources)
                : null;
            var response = await api.Send(value, cancellation.Token, playback.Push,
                tools, () => sources.Count, () =>
            {
                live.Text = "MCP durchsucht die PDFs im Arbeitsbereich …";
                Say("MCP-Quellensuche läuft.");
            }, history, notesChat: meta);
            var presented = playback.FinishAsync(response.Text);
            await entrance;
            await presented;
            cancellation.Token.ThrowIfCancellationRequested();
            bool followTail = AtTail();
            var cited = response.Sources.Select(index => sources[index - 1].Source).ToList();
            var userMessage = new ChatMessage("Du", value, []);
            var tutorMessage = new ChatMessage("Tutor", response.Text, cited);
            if (meta) item.Meta.AddRange([userMessage, tutorMessage]);
            else
            {
                var firstMessage = activeChat is null || activeChat.Messages.Count == 0;
                activeChat ??= new Conversation();
                if (firstMessage && activeChat.Title == Conversation.DefaultTitle)
                    activeChat.Title = Limit(value.Replace('\n', ' '), 34);
                if (!item.Chats.Contains(activeChat)) item.Chats.Add(activeChat);
                activeChat.Messages.AddRange([userMessage, tutorMessage]);
                chat = activeChat;
                if (firstMessage)
                {
                    Breadcrumb.Text = activeChat.Title;
                    RenderChatHistory();
                }
            }
            answered = true;
            AddAnswerActions(answerPanel, item, tutorMessage, meta);
            if (followTail) FollowTail();
            if (Save())
                Say(tools?.WasCalled == true ? "MCP-Quellensuche verwendet." : "");
        }
        catch (OperationCanceledException)
        {
            Say(cancellation.IsCancellationRequested ? "Anfrage gestoppt. Dein Entwurf bleibt erhalten." :
                "OpenAI hat zu lange gebraucht. Dein Entwurf bleibt erhalten.", !cancellation.IsCancellationRequested);
        }
        catch (Exception error) { Say(error.Message + " Dein Entwurf bleibt erhalten.", true); }
        finally
        {
            if (!answered) cancellation.Cancel();
            await entrance;
            await playback.WaitAsync();
            pending = null;
            HeaderActions.Children.Remove(cancelButton);
            editor.IsReadOnly = false;
            if (!answered)
            {
                timeline?.Children.Remove(waiting);
                editor.Text = originalText;
                editor.Select(selectionStart, selectionLength);
            }
        }

        bool AtTail() => scrollMotion?.IsAtEnd ??
            (scroll is not null && scroll.ScrollableHeight - scroll.VerticalOffset < 32);

        void FollowTail()
        {
            if (scrollMotion is not null) scrollMotion.ScrollToEnd();
            else scroll?.ScrollToEnd();
        }

        void ShowAnswer(string text, bool complete)
        {
            var followTail = AtTail();
            answer.Update(text, complete);
            if (!answer.HasText) return;
            live.Visibility = Visibility.Collapsed;
            answer.View.Visibility = Visibility.Visible;
            if (followTail) FollowTail();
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
        var dialog = new SaveFileDialog { Filter = "ZIP archive (*.zip)|*.zip", FileName = "Workspace.zip", InitialDirectory = Path.GetDirectoryName(store.StatePath) };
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
