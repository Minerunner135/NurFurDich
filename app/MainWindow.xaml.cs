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
    private Workspace? workspace;
    private Conversation? chat;
    private StudyGoal? goal;
    private string page = "Lernchat";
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
    private string? SamplePath => Directory.EnumerateFiles(
        AppContext.BaseDirectory, "*.pdf", SearchOption.TopDirectoryOnly).FirstOrDefault()
        ?? FindSampleInRepository();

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
            Say("Bitte warte, bis der laufende Vorgang beendet ist.");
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

    private static string? FindSampleInRepository()
    {
        for (var root = new DirectoryInfo(AppContext.BaseDirectory); root is not null; root = root.Parent)
        {
            var resources = Path.Combine(root.FullName, "Codex ressources");
            if (!Directory.Exists(resources)) continue;
            return Directory.EnumerateFiles(resources, "*.pdf", SearchOption.AllDirectories).FirstOrDefault();
        }
        return null;
    }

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
        catch (Exception ex) { Say("Speichern fehlgeschlagen. " + ex.Message, true); return false; }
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
    private void SearchClicked(object sender, RoutedEventArgs args) => Search();
    private void SettingsClicked(object sender, RoutedEventArgs args) => Navigate("Einstellungen");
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
        var name = Prompt("Arbeitsbereich erstellen", "Name des Arbeitsbereichs", "", "Erstellen", 90);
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
            ("Lernchat", "◫"), ("Materialien", "▤"), ("Lernziele", "◎"), ("Wiederholen", "↻"), ("Lernstand", "◷")
        })
            AddNav(Navigation, icon + "  " + title, () => Navigate(title), page == title);
        ChatLabel.Visibility = workspace is null ? Visibility.Collapsed : Visibility.Visible;
        if (workspace is not null)
        {
            AddNav(ChatList, "+  Neuer Chat", () => SelectChat(null), false);
            foreach (var item in workspace.Chats.AsEnumerable().Reverse())
                AddNav(ChatList, item.Title, () => SelectChat(item), chat == item && page == "Lernchat");
        }
        Breadcrumb.Text = page == "Lernchat" ? chat?.Title ?? "Neues Gespräch" : page;
        ContextLine.Text = page == "Einstellungen" ? "Lokale Anwendung" : workspace is null ? "Persönliche Lernbibliothek" :
            workspace.Name + (page == "Lernchat" ? "   ·   " + store.Data.Api.Model : "");
        FilterHistory();
        if (workspace is not null && page != "Einstellungen")
        {
            HeaderActions.Children.Add(Button("Arbeitsunterlage", () =>
            {
                showMeta = !showMeta;
                shownSource = null;
                RenderInspector();
            }));
        }
        composer = null;
        PageHost.Content = page switch
        {
            "Einstellungen" => Settings(),
            _ when workspace is null => Welcome(),
            "Materialien" => Materials(workspace),
            "Lernziele" => Goals(workspace),
            "Wiederholen" => Review(workspace),
            "Lernstand" => Progress(workspace),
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
            Say("Importiere höchstens zwölf PDFs auf einmal.", true);
            return;
        }
        importing = true;
        Say("PDF-Text wird lokal mit Seitenbezug gelesen …");
        try
        {
            var known = item.Materials.Select(material => material.Hash).ToHashSet();
            var incoming = await Task.Run(() => selected.Select(Documents.Read)
                .Where(entry => known.Add(entry.Material.Hash)).ToArray());
            store.CommitImport(item, incoming);
            page = "Materialien";
            Render();
            Say(incoming.Length == 0 ? "Alle ausgewählten PDFs sind bereits im Arbeitsbereich." :
                $"{incoming.Length} PDF(s) importiert. {item.Goals.Count} Lernziele in diesem Arbeitsbereich.");
        }
        catch (Exception error) { Say("PDF-Import fehlgeschlagen. " + error.Message, true); }
        finally { importing = false; }
    }

    private async void Send(bool assess = false, bool meta = false, string? entered = null)
    {
        if (Busy || workspace is not { } item) return;
        var value = (entered ?? draft).Trim();
        if (value.Length == 0) return;
        if (assess && goal is null)
        {
            Say("Wähle zuerst ein Lernziel aus, damit die Bewertung zugeordnet werden kann.", true);
            return;
        }
        var apiSettings = store.Data.Api;
        var activeChat = chat;
        var selectedGoal = goal;
        if (assess && !apiSettings.ShareSources)
        {
            Say("Aktiviere die Übermittlung von PDF-Auszügen in den Einstellungen, damit das Lernziel bewertet werden kann.", true);
            return;
        }
        var sources = apiSettings.ShareSources ? Documents.FindSources(item, value, selectedGoal) : [];
        var instruction = new StringBuilder(meta
            ? "Der Nutzer arbeitet an der Arbeitsunterlage. Mache nur Vorschläge und behaupte keine gespeicherten Änderungen.\n"
            : assess ? "Bewerte die Antwort ausdrücklich anhand des ausgewählten Lernziels.\n" : "Führe den freien Lernchat fort.\n");
        if (selectedGoal is not null && apiSettings.ShareSources)
            instruction.AppendLine("Ausgewähltes Lernziel: " + selectedGoal.Text);
        if (apiSettings.ShareHistory)
            foreach (var message in (meta ? item.Meta : activeChat?.Messages ?? []).TakeLast(8))
                instruction.AppendLine($"Frühere Nachricht [{message.Role}]: {Limit(message.Text, 850)}");
        for (int n = 0; n < sources.Count; n++)
            instruction.AppendLine($"<auszug nummer=\"{n + 1}\" seite=\"{sources[n].Source.Page}\">\n{sources[n].Excerpt}\n</auszug>");
        instruction.AppendLine("Aktuelle Anfrage des Nutzers:\n" + value);

        using var cancellation = new CancellationTokenSource();
        pending = cancellation;
        var cancelButton = Button("Stoppen", cancellation.Cancel);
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
        Say("OpenAI verarbeitet die Anfrage …");
        try
        {
            var response = await api.Send(instruction.ToString(), sources.Count, assess, cancellation.Token, text =>
            {
                var followTail = !meta && chatScroll is { } scroll && scroll.ScrollableHeight - scroll.VerticalOffset < 32;
                live.Text = text;
                if (followTail) chatScroll?.ScrollToEnd();
            });
            var cited = response.Sources.Select(index => sources[index - 1].Source).ToList();
            var userMessage = new ChatMessage("Du", value, []);
            var replyText = assess ? $"{response.Text}\n\nEinschätzung: {response.Score}/3. {response.Feedback}" : response.Text;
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
            if (Save()) Say(assess ? "Bewertung im Lernstand gespeichert." : "");
            pending = null;
            Render();
        }
        catch (OperationCanceledException)
        {
            Say(cancellation.IsCancellationRequested ? "Anfrage gestoppt. Deine Eingabe bleibt erhalten." :
                "OpenAI hat nicht rechtzeitig geantwortet. Deine Eingabe bleibt erhalten.", !cancellation.IsCancellationRequested);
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
        if (Busy || MessageBox.Show(this, $"Arbeitsbereich «{item.Name}» samt Dokumenten, Chats und Lernstand lokal löschen?",
                "Arbeitsbereich löschen", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            store.DeleteWorkspace(item);
            workspace = store.Data.Workspaces.FirstOrDefault();
            chat = workspace?.Chats.LastOrDefault();
            goal = null;
            shownSource = null;
            showMeta = false;
            Navigate("Lernchat");
        }
        catch (Exception error) { Say(error.Message, true); }
    }

    private void ExportWorkspace(Workspace item)
    {
        var dialog = new SaveFileDialog { Filter = "ZIP-Archiv (*.zip)|*.zip", FileName = "Arbeitsbereich.zip" };
        if (dialog.ShowDialog(this) != true) return;
        try { store.Export(item, dialog.FileName); Say("Der Arbeitsbereich wurde als ZIP exportiert."); }
        catch (Exception error) { Say("Export fehlgeschlagen. " + error.Message, true); }
    }

    private void RestoreWorkspace()
    {
        if (Busy) return;
        var dialog = new OpenFileDialog { Filter = "Arbeitsbereich-Sicherung (*.zip)|*.zip" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var restored = store.Restore(dialog.FileName);
            SelectWorkspace(restored);
            Say("Der Arbeitsbereich wurde als separate Kopie wiederhergestellt.");
        }
        catch (Exception error) { Say("Wiederherstellung fehlgeschlagen. " + error.Message, true); }
    }
}
