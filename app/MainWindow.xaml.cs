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
    private readonly ChatGptSignIn chatGpt;
    private readonly KeyStore keys;
    private Workspace? workspace;
    private Conversation? chat;
    private string page = "Home";
    private string returnFromSettings = "Home";
    private bool libraryOpen = true;
    private int settingsSection;
    private bool closeAfterOperation;
    private bool unsavedHistory;
    private CancellationTokenSource? pending;
    private CancellationTokenSource? fileOperation;
    private bool showMeta;
    private SourceRef? shownSource;
    private TextBox? composer;
    private Button? sendButton;
    private Button? noteSendButton;
    private Button? notesToggle;
    private UIElement? chatWelcome;
    private StackPanel? chatTimeline;
    private ChatScrollMotion? chatScroll;
    private StackPanel? metaTimeline;
    private ScrollViewer? metaScroll;
    private bool Busy => pending is not null || fileOperation is not null;
    internal MainWindow(StudyStore store, OpenAi? tutor = null, KeyStore? keyStore = null, ChatGptSignIn? account = null)
    {
        InitializeComponent();
        captionHeight = WindowChrome.GetWindowChrome(this).CaptionHeight;
        var area = SystemParameters.WorkArea;
        MinHeight = Math.Min(MinHeight, Math.Max(430, area.Height - 16));
        Width = Math.Min(Width, Math.Max(MinWidth, area.Width - 32));
        Height = Math.Min(Height, Math.Max(MinHeight, area.Height - 32));
        this.store = store;
        BindChromeLanguage();
        keys = keyStore ?? KeyStore.Windows;
        chatGpt = account ?? new ChatGptSignIn();
        api = tutor ?? new OpenAi(store, getKey: keys.Read, getPlanToken: chatGpt.Token);
        workspace = store.Data.Workspaces.FirstOrDefault(w => w.Id == store.Data.ActiveWorkspace)
            ?? store.Data.Workspaces.FirstOrDefault();
        chat = workspace?.Chats.LastOrDefault();
        noteTimer.Tick += (_, _) => FlushNotes();
        statusExpiry.Tick += DismissStatus;
        StateChanged += (_, _) =>
        {
            UpdateWindowSizeButton();
            UpdateWindowFrame();
        };
        SizeChanged += (_, _) =>
        {
            UpdateWindowFrame();
            ResizeInspector();
            FitHeader();
        };
        LocationChanged += (_, _) => UpdateWindowFrame();
        DpiChanged += (_, _) => _ = Dispatcher.InvokeAsync(UpdateWindowFrame);
        Closing += (_, args) =>
        {
            if (Busy || dailyOperation is not null)
            {
                closeAfterOperation = true;
                pending?.Cancel();
                fileOperation?.Cancel();
                dailyOperation?.Cancel();
                args.Cancel = true;
                Say(T("Finishing the current operation…"));
            }
            else if (!AllowLeaveSettings()) args.Cancel = true;
            else if (!FlushNotes() || unsavedHistory && !Save())
                args.Cancel = lastSaveConflict is { } conflict
                    ? !Confirm(T("Library conflict"), T(conflict.Message), T("Close and keep both copies"), T("Keep open"))
                    : !Confirm(T("Unsaved changes"), T("Your latest notes or messages could not be saved. Close without saving?"),
                        T("Close without saving"), T("Keep open"));
        };
        Closed += (_, _) => { noteTimer.Stop(); statusExpiry.Stop(); };
        StartDailyCopies();
        PreviewKeyDown += OnShortcut;
        AllowDrop = true;
        PreviewDragOver += PreviewFileDrop;
        PreviewDragLeave += (_, _) => DropOverlay.Visibility = Visibility.Collapsed;
        PreviewDrop += ReceiveFileDrop;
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
        var label = maximized ? T("Restore window") : T("Maximize window");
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

    internal static void SetLightCaption(Window window)
    {
        if (SystemParameters.HighContrast) return;
        var value = 0;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, 20, ref value, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    private Brush Colour(string resource) => (Brush)FindResource(resource);
    private Style StyleFor(string resource) => (Style)FindResource(resource);
    private static Thickness Space(double top, double bottom = 0) => new(0, top, 0, bottom);

    private TextBlock Text(string value, double size = 13, string colour = "Text", bool strong = false)
        => new() { Text = value, FontSize = size, Foreground = Colour(colour), FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal };

    private Button Button(string title, Action? action = null, string? style = null)
    {
        var button = new Button { Content = title };
        if (style is not null) button.Style = StyleFor(style);
        if (action is not null) button.Click += (_, _) => action();
        return button;
    }

    private Button IconAction(SymbolKind glyph, string label, Action? action = null, string style = "IconButton")
    {
        var button = Button(label, action, style);
        button.Content = Glyph(glyph, style == "SendButton" ? "Ink" : "Secondary", style == "SendButton" ? 19 : 17);
        button.ToolTip = label;
        AutomationProperties.SetName(button, label);
        return button;
    }

    private Symbol Glyph(SymbolKind kind, string colour = "Muted", double size = 17) =>
        new() { Kind = kind, Width = size, Height = size, Foreground = Colour(colour), VerticalAlignment = VerticalAlignment.Center };

    private Button LabelAction(SymbolKind kind, string label, Action? action, string? style = null)
    {
        var button = Button(label, action, style);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var primary = style == "PrimaryButton";
        var icon = Glyph(kind, primary ? "Ink" : "Secondary", 16);
        icon.Margin = new Thickness(0, 0, 8, 0);
        row.Children.Add(icon);
        var caption = Text(label, 13, primary ? "Ink" : "Text", primary);
        caption.VerticalAlignment = VerticalAlignment.Center;
        if (primary)
        {
            var foreground = new System.Windows.Data.Binding(nameof(Foreground)) { Source = button };
            icon.SetBinding(ForegroundProperty, foreground);
            caption.SetBinding(ForegroundProperty, foreground);
        }
        row.Children.Add(caption);
        button.ContentTemplate = null;
        button.Content = row;
        AutomationProperties.SetName(button, label);
        return button;
    }

    private TextBox Field(string name, string value = "", int maxLength = 500)
    {
        var box = new TextBox { Text = value, MinHeight = 34, MaxLength = maxLength, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, name);
        return box;
    }

    private LibraryConflictException? lastSaveConflict;

    private bool Save()
    {
        lastSaveConflict = null;
        try { store.Save(); unsavedHistory = false; NotesSaved(); return true; }
        catch (LibraryConflictException ex)
        {
            lastSaveConflict = ex;
            Say(T(ex.Message), true, ongoing: true);
            return false;
        }
        catch (Exception ex) { Say(T("Could not save. ") + T(ex.Message), true); return false; }
    }

    private void Navigate(string view)
    {
        if (Busy || !AllowLeaveSettings()) return;
        var changingView = page != view;
        if (view == "Settings" && page != "Settings") returnFromSettings = page;
        page = view;
        if (page is "Home" or "Workspaces")
        {
            showMeta = false;
            shownSource = null;
        }
        Say("");
        Render();
        var focus = page is "Home" or "Workspaces"
            ? (FrameworkElement?)homeFocus
            : page == "Lernchat" ? composer : page == "Lernziele" ? goalAction : null;
        if (focus is not null)
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (focus.IsLoaded && focus.IsVisible) focus.Focus();
            }, System.Windows.Threading.DispatcherPriority.Input);
        if (changingView && PageHost.Content is UIElement content) Reveal(content);
    }

    private bool SelectWorkspace(Workspace item)
    {
        if (Busy || !AllowLeaveSettings()) return false;
        var previous = store.Data.ActiveWorkspace;
        store.Data.ActiveWorkspace = item.Id;
        if (previous != item.Id && !Save())
        {
            store.Data.ActiveWorkspace = previous;
            return false;
        }
        if (workspace != item)
        {
            HistoryFilter.Clear();
            HistorySearch.Visibility = Visibility.Collapsed;
            workspace = item;
            var session = Session(item);
            chat = session.Selected is { } last && item.Chats.Contains(last) ? last : item.Chats.LastOrDefault();
        }
        showMeta = false;
        shownSource = null;
        Navigate("Lernchat");
        return true;
    }

    private void SelectChat(Conversation item)
    {
        if (Busy || workspace is not { } current || !current.Chats.Contains(item) || !AllowLeaveSettings()) return;
        if (item != chat) shownSource = null;
        chat = Session(current).Selected = item;
        Navigate("Lernchat");
    }

    private void BackClicked(object sender, RoutedEventArgs args) => Navigate(returnFromSettings);
    private void HomeClicked(object sender, RoutedEventArgs args) => Navigate("Home");
    private void ShowWorkspaces(object sender, RoutedEventArgs args) => Navigate("Workspaces");
    private void NewChatClicked(object sender, RoutedEventArgs args)
    {
        if (Busy || workspace is not { } item || !AllowLeaveSettings()) return;
        var created = new Conversation { Title = T(Conversation.DefaultTitle) };
        item.Chats.Add(created);
        if (!Save())
        {
            item.Chats.Remove(created);
            return;
        }
        HistoryFilter.Clear();
        HistorySearch.Visibility = Visibility.Collapsed;
        SelectChat(created);
        if (ChatList.Children.OfType<Border>().FirstOrDefault(b => b.Tag == created) is { } row)
            _ = Dispatcher.InvokeAsync(() => row.BringIntoView());
    }

    private void RenameChat(Conversation item)
    {
        if (Busy) return;
        var title = Prompt(T("Chat umbenennen"), T("Chatname"), item.Title, T("Speichern"), 90, cancelText: T("Abbrechen"));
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
        Say(T("Chat umbenannt."));
    }

    private void ConfirmDeleteChat(Conversation item)
    {
        if (Busy || !Confirm(T("Chat löschen"), EnglishTutor ?
            $"Permanently delete “{item.Title}” and all its messages?" :
            $"Den Chat «{item.Title}» und alle seine Nachrichten unwiderruflich löschen?", T("Löschen"), T("Abbrechen")))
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
        bool cleaned = PruneMemory(current);
        var session = Session(current);
        session.Chats.Remove(item);
        if (item == chat)
        {
            chat = session.Selected = current.Chats.Count == 0 ? null : current.Chats[Math.Min(index, current.Chats.Count - 1)];
            if (page == "Lernchat")
            {
                shownSource = null;
                Navigate("Lernchat");
            }
            else RenderChatHistory();
        }
        else RenderChatHistory();
        Say(cleaned ? T("Chat gelöscht.") : T("Chat gelöscht. Zugehörige Lernhinweise konnten nicht entfernt werden und bleiben ausgeblendet."), !cleaned);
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
        if (args.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (fileOperation is not null) fileOperation.Cancel();
            else if (pending is not null) pending.Cancel();
            else if (Inspector.Visibility == Visibility.Visible) CloseInspectorClicked(sender, args);
            else if (HistorySearch.IsVisible) CloseHistorySearch();
            else if (page == "Settings") Navigate(returnFromSettings);
            else if (page == "MCP tools") Navigate("Lernchat");
            else return;
            args.Handled = true;
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.Control || args.IsRepeat) return;
        if (args.Key == Key.B && LibraryBookmark.Visibility == Visibility.Visible)
        {
            args.Handled = true;
            ToggleLibrary(sender, args);
        }
        if (args.Key == Key.O && workspace is { } current && page is ("Materials" or "Lernchat" or "Lernziele"))
        {
            args.Handled = true;
            Import(current);
        }
        if (args.Key == Key.K) { args.Handled = true; Search(); }
        if (args.Key == Key.F && page is "Materials" or "Lernchat" or "Home" or "Workspaces")
        {
            args.Handled = true;
            if (page == "Lernchat" && chat is { Messages.Count: > 0 } currentChat) Search(within: currentChat);
            else Search(materialsOnly: page == "Materials");
        }
        if (args.Key == Key.N)
        {
            args.Handled = true;
            if (workspace is null || page is "Home" or "Workspaces") CreateWorkspace();
            else NewChatClicked(sender, args);
        }
    }

    private void CreateWorkspace()
    {
        if (Busy) return;
        var name = Prompt(T("Create workspace"), T("Workspace name"), "", T("Create"), 90);
        if (name is null) return;
        var item = new Workspace { Name = name, Cover = store.Data.Workspaces.Count % CoverArt.Count };
        store.Data.Workspaces.Add(item);
        if (!SelectWorkspace(item)) store.Data.Workspaces.Remove(item);
    }

    private void Render()
    {
        rememberPosition?.Invoke();
        rememberPosition = null;
        chatTimeline = null;
        chatScroll = null;
        revealLatest = null;
        LatestButton.Visibility = Visibility.Collapsed;
        if (workspace is null && page is ("Lernchat" or "Lernziele" or "Materials" or "Study")) page = "Home";
        homeFocus = null;
        ApplyLibraryLayout();
        Navigation.Children.Clear();
        HeaderActions.Children.Clear();
        WorkspaceLabel.Text = workspace?.Name ?? "";
        WorkspaceLabel.ToolTip = workspace?.Name;
        WorkspaceThumbnail.Content = SystemParameters.HighContrast ? Glyph(SymbolKind.Book, "Text", 24) :
            new CoverArt(workspace?.Cover ?? 0);
        WorkspaceSwitch.Visibility = SwitchRule.Visibility = workspace is null ? Visibility.Collapsed : Visibility.Visible;
        WorkspaceSwitch.ToolTip = workspace is null ? "" : workspace.Name + T(" · Switch workspace");
        AddNav(Navigation, T("Lernchat"), () => Navigate("Lernchat"), page == "Lernchat", SymbolKind.Chat);
        AddNav(Navigation, T("Lernziele"), () => Navigate("Lernziele"), page == "Lernziele", SymbolKind.Target);
        AddNav(Navigation, T("Materials"), () => Navigate("Materials"), page == "Materials", SymbolKind.Page);
        AddNav(Navigation, T("Study"), () => Navigate("Study"), page == "Study", SymbolKind.Study);
        Navigation.Visibility = workspace is null ? Visibility.Collapsed : Visibility.Visible;
        goalAction = null;
        BlockNavigation.Children.Clear();
        BlockScroll.Visibility = Visibility.Collapsed;
        bool withChats = workspace is not null && page is ("Lernchat" or "Materials" or "MCP tools");
        HistoryRule.Visibility = ChatTools.Visibility = HistorySearchHost.Visibility = HistoryScroll.Visibility =
            withChats ? Visibility.Visible : Visibility.Collapsed;
        if (withChats) RenderChatHistory();
        else ChatList.Children.Clear();
        Breadcrumb.Text = page == "Lernchat" ? chat?.Title ?? T("Neues Gespräch") : "";
        Breadcrumb.ToolTip = Breadcrumb.Text;
        ChatTop.Visibility = page == "Lernchat" ? Visibility.Visible : Visibility.Collapsed;
        UpdateSearchHint();

        bool overview = page == "Home";
        bool inLibrary = page is "Home" or "Workspaces";
        PathPage.Text = T(page == "Home" ? "Overview" : page);
        bool inWorkspace = workspace is not null && page is ("Lernchat" or "Lernziele" or "Materials" or "Study" or "MCP tools");
        ContextLine.Text = inWorkspace ? workspace!.Name : "";
        ContextLine.ToolTip = workspace?.Name;
        ContextLine.Visibility = PageDivider.Visibility = inWorkspace ? Visibility.Visible : Visibility.Collapsed;
        CrumbRoot.Visibility = CrumbDivider.Visibility = page is "Settings" or "Workspaces" ? Visibility.Collapsed : Visibility.Visible;
        BackNav.Visibility = page == "Settings" ? Visibility.Visible : Visibility.Collapsed;
        Selector.SetIsSelected(OverviewLink, overview);
        Selector.SetIsSelected(AllWorkspaces, page == "Workspaces");
        Selector.SetIsSelected(SettingsLink, page == "Settings");
        AutomationProperties.SetItemStatus(OverviewLink, overview ? T("Current page") : "");
        AutomationProperties.SetItemStatus(AllWorkspaces, page == "Workspaces" ? T("Current page") : "");
        AutomationProperties.SetItemStatus(SettingsLink, page == "Settings" ? T("Current page") : "");
        PageBorder.Background = inLibrary ? Brushes.Transparent : Colour("Main");
        PageBorder.BorderThickness = new Thickness(inLibrary ? 0 : 1);
        SurfaceShade.Visibility = inLibrary ? Visibility.Collapsed : Visibility.Visible;
        notesToggle = null;
        if (page == "Lernchat" && workspace is not null)
        {
            var mcp = LabelAction(SymbolKind.Library, T("Quellen · ") + McpStatus, () => Navigate("MCP tools"), "NavButton");
            mcp.ToolTip = T("MCP-Quellensuche verwalten");
            AutomationProperties.SetName(mcp, T("MCP-Quellensuche verwalten"));
            HeaderActions.Children.Add(mcp);
        }
        if (workspace is not null && page is ("Lernchat" or "Materials"))
        {
            var notes = LabelAction(SymbolKind.Note, page == "Lernchat" ? T("Notizen") : T("Study notes"), () =>
            {
                if (Busy) return;
                showMeta = !showMeta;
                shownSource = null;
                RenderInspector();
            }, "NavButton");
            notesToggle = notes;
            notes.ToolTip = page == "Lernchat" ? T("Notizen") : T("Study notes");
            notes.Margin = new Thickness(4, 0, 0, 0);
            if (page == "Lernchat") HeaderActions.Children.Add(notes);
        }
        FitHeader();
        composer = null;
        updateImagePreview = null;
        settingsDirty = null;
        showBackupState = null;
        chatWelcome = null;
        sendButton = null;
        materialRows = null;
        PageHost.Content = page switch
        {
            "Home" => WorkspaceHome(),
            "Workspaces" => WorkspaceHome(all: true),
            "Settings" => Settings(),
            "MCP tools" => McpSettings(),
            "Study" when workspace is { } item => StudyPage(item),
            "Materials" when workspace is { } item => Materials(item),
            "Lernziele" when workspace is { } item => LearningObjectives(item),
            "Lernchat" when workspace is { } item => Chat(item),
            _ => WorkspaceHome()
        };
        RenderInspector();
    }

    private void FitHeader()
    {
        GlobalSearchCaption.Text = FrameWidth >= 910 && page is ("Home" or "Workspaces") ? T("Search workspaces…") : T("Search…");
        QuickSearchNav.Width = FrameWidth < 910 ? 139 : 225;
        SearchCaption.Visibility = FrameWidth < 910 ? Visibility.Collapsed : Visibility.Visible;
        // Preserve the source-sharing indicator even in a narrow chat.
        if (notesToggle?.Content is not StackPanel content) return;
        bool compact = page == "Lernchat" && (FrameWidth < 945 || InspectorOpen);
        foreach (var child in content.Children.OfType<TextBlock>())
            child.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        foreach (var icon in content.Children.OfType<Symbol>())
            icon.Margin = new Thickness(0, 0, compact ? 0 : 8, 0);
    }

    private void UpdateSearchHint()
    {
        QuickSearchNav.ToolTip = page switch
        {
            "Lernchat" when chat is { Messages.Count: > 0 } => T("Schnellsuche · Ctrl+K\nDiesen Chat durchsuchen · Ctrl+F"),
            "Materials" => T("Quick search · Ctrl+K\nSearch document text · Ctrl+F"),
            _ => T("Quick search · Ctrl+K")
        };
    }

    private void RenderChatHistory()
    {
        ChatList.Children.Clear();
        var hasChats = workspace is { Chats.Count: > 0 };
        HistorySearchToggle.Visibility = hasChats ? Visibility.Visible : Visibility.Collapsed;
        if (!hasChats) HistorySearch.Visibility = Visibility.Collapsed;
        if (workspace is not null)
        {
            foreach (var item in OrderedChats(workspace))
                ChatList.Children.Add(ChatRow(item));
        }
        FilterHistory();
    }

    private Border ChatRow(Conversation item)
    {
        var active = item == chat && page == "Lernchat";
        var select = NavItem(item.Title, () => SelectChat(item), active, item.Pinned ? SymbolKind.Pin : null);
        select.Style = StyleFor("ChatSelectButton");
        if (active) AutomationProperties.SetItemStatus(select, T("Aktiver Chat"));

        var menu = new ContextMenu { Style = StyleFor("ChatMenu"), Placement = PlacementMode.Bottom };
        AddMenuAction(menu, item.Pinned ? T("Loslösen") : T("Anheften"), () => PinChat(item));
        AddMenuAction(menu, T("Umbenennen"), () => RenameChat(item));
        AddMenuAction(menu, T("Löschen"), () => ConfirmDeleteChat(item), destructive: true);

        var more = Button(T("Chat-Aktionen"), () => { if (!Busy) menu.IsOpen = true; }, "ChatMenuButton");
        more.Content = Glyph(SymbolKind.More, "Muted", 16);
        more.ToolTip = T("Chat-Aktionen");
        AutomationProperties.SetName(more, T("Aktionen für ") + item.Title);
        more.ContextMenu = menu;
        menu.PlacementTarget = more;
        DockPanel.SetDock(more, Dock.Right);

        var row = new DockPanel();
        row.Children.Add(more);
        row.Children.Add(select);
        var frame = new Border { Tag = item, Child = row, Style = StyleFor("ChatHistoryRow"), Margin = Space(1, 1) };
        Selector.SetIsSelected(frame, active);
        return frame;
    }

    private string McpStatus => !store.Data.Api.ShareSources ? T("Aus") :
        workspace?.Materials.Any(m => m.IsPdf) == true ? T("An") : (EnglishTutor ? "No PDF" : "Kein PDF");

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
        if (args.Key == Key.Enter)
        {
            if (ChatList.Children.OfType<Border>().FirstOrDefault(row => row.Visibility == Visibility.Visible)?.Tag is Conversation result)
            {
                args.Handled = true;
                CloseHistorySearch();
                SelectChat(result);
            }
            return;
        }
        if (args.Key == Key.Escape)
        {
            args.Handled = true;
            CloseHistorySearch();
        }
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
        EmptyHistory.Text = query.Length == 0 ? T("Noch keine Chats") : T("Keine passenden Chats");
    }

    private void AddNav(StackPanel container, string label, Action click, bool active, SymbolKind? glyph = null)
    {
        var button = NavItem(label, click, active, glyph);
        button.Style = StyleFor("NavigationItem");
        Selector.SetIsSelected(button, active);
        if (active) AutomationProperties.SetItemStatus(button, T("Current page"));
        container.Children.Add(button);
    }

    private Button NavItem(string label, Action click, bool active, SymbolKind? glyph = null)
    {
        var button = Button(label, click, "NavButton");
        var row = new DockPanel();
        if (glyph is not null)
        {
            var icon = Glyph(glyph.Value, active ? "Primary" : "Secondary", 18);
            icon.Margin = new Thickness(0, 0, 10, 0);
            row.Children.Add(icon);
        }
        row.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.NoWrap,
            FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Colour(active ? "Text" : "Secondary") });
        button.Content = row;
        button.ToolTip = label;
        AutomationProperties.SetName(button, label);
        if (active) button.FontWeight = FontWeights.SemiBold;
        return button;
    }

    private void OpenSource(SourceRef reference, string query = "")
    {
        if (Busy || !AllowLeaveSettings()) return;
        if (page is not ("Lernchat" or "Materials")) Navigate("Materials");
        shownSource = reference;
        sourceQuery = query;
        showMeta = false;
        RenderInspector();
    }

    private async Task Send(TextBox editor, bool meta = false)
    {
        if (Busy || workspace is not { } item) return;
        var originalText = editor.Text;
        var value = originalText.Trim();
        if (value.Length == 0) return;
        if (!meta) revealLatest?.Invoke();
        var selectionStart = editor.SelectionStart;
        var selectionLength = editor.SelectionLength;
        Rect? launch = MotionEnabled && editor.IsVisible
            ? new Rect(editor.TranslatePoint(new Point(0, 0), MessageMotionLayer), editor.RenderSize)
            : null;
        var activeChat = chat;
        var draftState = meta ? null : Session(item).For(activeChat);
        var picture = draftState?.Picture;
        if (draftState != null) draftState.Picture = null;
        if (picture != null) updateImagePreview?.Invoke();
        var history = meta ? item.Meta : activeChat?.Messages;

        using var cancellation = new CancellationTokenSource();
        pending = cancellation;
        var sendControl = meta ? noteSendButton : sendButton;
        var originalContent = sendControl?.Content;
        var originalHint = sendControl?.ToolTip;
        editor.IsReadOnly = true;
        editor.Clear();
        UpdateSubmitButtons();
        if (sendControl is not null)
        {
            sendControl.Content = meta ? T("Antwort stoppen") : Glyph(SymbolKind.Stop, "Ink", 19);
            sendControl.IsEnabled = true;
            sendControl.ToolTip = T("Antwort stoppen · Esc");
            AutomationProperties.SetName(sendControl, T("Antwort stoppen"));
        }
        if (!meta && chatWelcome is not null) chatWelcome.Visibility = Visibility.Collapsed;
        var timeline = meta ? metaTimeline : chatTimeline;
        var scroll = meta ? metaScroll : null;
        var scrollMotion = meta ? null : chatScroll;
        var live = Text(T("Antwort wird vorbereitet"), meta ? 13 : 14, "Muted");
        var indicator = Thinking(live);
        var answerPanel = AnswerPanel("Tutor", meta);
        var answer = CreateAnswer("Tutor", meta);
        answer.View.Visibility = Visibility.Collapsed;
        answerPanel.Children.Add(indicator);
        answerPanel.Children.Add(answer.View);
        var waiting = Stack();
        var question = QuestionBubble(value, meta);
        waiting.Children.Add(question);
        waiting.Children.Add(answerPanel);
        timeline?.Children.Add(waiting);
        Say("", ongoing: true);
        if (meta) question.BringIntoView();
        else scrollMotion?.ScrollToEnd();
        var entrance = launch is { } origin ? AnimateQuestion(question, value, meta, origin, cancellation.Token) : Task.CompletedTask;
        var playback = new ChatAnswerPlayback(ShowAnswer, MotionEnabled,
            cancellation.Token);
        var answered = false;
        try
        {
            var memory = meta ? null : ReadProfile(item);
            var response = await api.Send(item, value, cancellation.Token,
                onStudyTool: () => live.Text = T("Suche in deinen Unterlagen"),
                history: history, notesChat: meta, memory: memory, image: picture,
                onSending: () => live.Text = T("Antwort wird vorbereitet"));
            var presented = playback.FinishAsync(response.Text);
            await entrance;
            await presented;
            cancellation.Token.ThrowIfCancellationRequested();
            bool followTail = AtTail();
            var userMessage = new ChatMessage("Du", value, [])
            {
                MemoryKey = memory?.Collect == true ? Guid.NewGuid() : null, HadImage = picture != null
            };
            var tutorMessage = new ChatMessage("Tutor", response.Text, response.Sources)
            {
                UsedGeneralKnowledge = response.UsedGeneralKnowledge
            };
            if (meta) item.Meta.AddRange([userMessage, tutorMessage]);
            else
            {
                var firstMessage = activeChat is null || activeChat.Messages.Count == 0;
                var session = Session(item);
                if (activeChat is null)
                {
                    activeChat = new Conversation();
                    session.Chats[activeChat] = session.NewChat;
                    session.NewChat = new();
                }
                if (firstMessage && activeChat.Title is Conversation.DefaultTitle or "New chat")
                    activeChat.Title = Limit(value.ReplaceLineEndings(" "), 56);
                if (!item.Chats.Contains(activeChat)) item.Chats.Add(activeChat);
                activeChat.Messages.AddRange([userMessage, tutorMessage]);
                QuestionActions(question, userMessage);
                chat = session.Selected = activeChat;
                if (firstMessage)
                {
                    Breadcrumb.Text = activeChat.Title;
                    Breadcrumb.ToolTip = activeChat.Title;
                    UpdateSearchHint();
                    RenderChatHistory();
                }
            }
            answered = true;
            unsavedHistory = true;
            AddAnswerActions(answerPanel, item, tutorMessage, meta);
            if (followTail) FollowTail();
            if (Save())
            {
                Say("");
                if (memory?.Suggest(response.Memory, userMessage) is { } suggested && SaveProfile(item, suggested))
                    Say(GermanUi ? "Neuer Lernhinweis unter Lernen → Gedächtnis." : T("Neuer Lernhinweis unter Study → Memory."));
            }
        }
        catch (OperationCanceledException)
        {
            Say(cancellation.IsCancellationRequested ? T("Anfrage gestoppt. Dein Entwurf bleibt erhalten.") :
                T("OpenAI hat zu lange gebraucht. Dein Entwurf bleibt erhalten."), !cancellation.IsCancellationRequested);
        }
        catch (System.Net.Http.HttpRequestException)
        {
            Say(T("OpenAI ist nicht erreichbar. Prüfe deine Verbindung. Dein Entwurf bleibt erhalten."), true);
        }
        catch (Exception error) { Say(T(error.Message) + T(" Dein Entwurf bleibt erhalten."), true); }
        finally
        {
            if (!answered) cancellation.Cancel();
            await entrance;
            await playback.WaitAsync();
            pending = null;
            editor.IsReadOnly = false;
            if (sendControl is not null)
            {
                sendControl.Content = originalContent;
                sendControl.ToolTip = originalHint;
                sendControl.IsEnabled = false;
                AutomationProperties.SetName(sendControl, meta ? T("Im Notizchat senden") : T("Nachricht senden"));
            }
            if (!answered)
            {
                timeline?.Children.Remove(waiting);
                if (!meta && chatWelcome is not null) chatWelcome.Visibility = Visibility.Visible;
                if (draftState != null && picture != null)
                {
                    draftState.Picture = picture;
                    updateImagePreview?.Invoke();
                }
                editor.Text = originalText;
                editor.Select(selectionStart, selectionLength);
                editor.Focus();
            }
            UpdateSubmitButtons();
            CompleteDeferredClose();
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
            if (indicator.Parent is not null)
            {
                answerPanel.Children.Remove(indicator);
                Say("");
                answer.View.Visibility = Visibility.Visible;
            }
            if (followTail) FollowTail();
        }
    }

    private void CompleteDeferredClose()
    {
        if (!closeAfterOperation || Busy || dailyOperation != null) return;
        closeAfterOperation = false;
        _ = Dispatcher.InvokeAsync(Close);
    }

    private static string Limit(string value, int size)
    {
        if (value.Length <= size) return value;
        if (size > 0 && char.IsHighSurrogate(value[size - 1])) size--;
        return value[..size].TrimEnd() + "…";
    }

    private void DeleteWorkspace(Workspace item)
    {
        if (Busy || !Confirm(T("Delete workspace"),
                (GermanUi ? $"«{item.Name}» mit allen lokalen Unterlagen, Chats, Notizen und Ergebnissen endgültig löschen? Originaldateien ausserhalb der App bleiben erhalten." :
            $"Permanently delete “{item.Name}” and all its local materials, chats, notes and study records? Original documents outside this app are kept.") + " " + T("Saved ZIP backups are kept."),
                T("Delete workspace")) || !AllowLeaveSettings()) return;
        try
        {
            var removedAllFiles = store.DeleteWorkspace(item);
            dailyDates.Remove(item.Id);
            backupErrors.Remove(item.Id);
            skippedBackups.Remove(item.Id);
            CheckDailyCopies(restart: true);
            sessions.Remove(item);
            if (workspace == item)
            {
                workspace = store.Data.Workspaces.FirstOrDefault();
                chat = workspace is null ? null : Session(workspace).Selected;
            }
            shownSource = null;
            showMeta = false;
            Navigate("Home");
            if (!removedAllFiles) Say(T("Workspace removed. Some local files are still in use and could not be deleted."), true);
        }
        catch (Exception error) { Say(error.Message, true); }
    }

    private async void ExportWorkspace(Workspace item)
    {
        if (Busy) return;
        var title = string.Concat(item.Name.Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');
        var dialog = new SaveFileDialog
        {
            Filter = T("ZIP archive (*.zip)|*.zip"), DefaultExt = ".zip", AddExtension = true,
            FileName = (title.Length == 0 ? T("Workspace") : title) + ".zip", InitialDirectory = Path.GetDirectoryName(store.StatePath)
        };
        if (dialog.ShowDialog(this) != true) return;
        var path = dialog.FileName;
        if (await RunArchive(T("Exporting"), token => store.Export(item, path, token)))
            Say(T("Workspace exported as a ZIP file."));
    }

    private async void RestoreWorkspace()
    {
        if (Busy) return;
        var dialog = new OpenFileDialog { Filter = T("Workspace backup (*.zip)|*.zip") };
        if (workspace is not null && Directory.Exists(store.BackupFolder(workspace.Id)))
            dialog.InitialDirectory = store.BackupFolder(workspace.Id);
        else if (Directory.Exists(store.BackupDirectory)) dialog.InitialDirectory = store.BackupDirectory;
        if (dialog.ShowDialog(this) != true || !AllowLeaveSettings()) return;
        var path = dialog.FileName;
        Workspace? restored = null;
        if (await RunArchive(T("Restoring"), token => restored = store.Restore(path, token)) &&
            restored is not null && SelectWorkspace(restored))
            Say(T("Workspace restored as a separate copy."));
    }

    private async Task<bool> RunArchive(string description, Action<CancellationToken> transfer)
    {
        if (Busy || !FlushNotes()) return false;
        using var operation = new CancellationTokenSource();
        fileOperation = operation;
        PageHost.IsEnabled = Inspector.IsEnabled = false;
        Say(GermanUi ? $"{description} läuft…  ·  Esc zum Abbrechen" : $"{description} workspace…  ·  Esc to cancel", ongoing: true);
        try
        {
            await Task.Run(() => transfer(operation.Token), operation.Token);
            return true;
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { Say(T("Backup operation cancelled.")); }
        catch (Exception error) { Say(GermanUi ? $"{description} fehlgeschlagen. {T(error.Message)}" : $"{description} failed. {error.Message}", true); }
        finally
        {
            fileOperation = null;
            PageHost.IsEnabled = Inspector.IsEnabled = true;
            CompleteDeferredClose();
        }
        return false;
    }
}
