using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace NurFurDich;

public partial class MainWindow
{
    private sealed record SearchHit(SymbolKind Icon, string Title, string Detail, Action Open);

    private void Search(bool materialsOnly = false, Conversation? within = null)
    {
        if (Busy) return;
        CreateSearch(materialsOnly, within).ShowDialog();
    }

    private Window CreateSearch(bool materialsOnly, Conversation? within = null)
    {
        bool inChat = within is not null;
        var title = inChat ? T("Diesen Chat durchsuchen") : materialsOnly ? T("Search document text") : T("Quick search");
        var content = new DockPanel { Margin = new Thickness(15, 14, 15, 12) };
        var row = new Grid { Margin = Space(0, 10) };
        var field = Field(title, maxLength: 180);
        field.MinHeight = 42;
        field.Padding = new Thickness(38, 8, 36, 8);
        field.FontSize = 15;
        row.Children.Add(field);
        var lens = Glyph(SymbolKind.Search, "Muted", 18);
        lens.HorizontalAlignment = HorizontalAlignment.Left;
        lens.Margin = new Thickness(12, 0, 0, 0);
        row.Children.Add(lens);
        var hint = Text(inChat ? T("Fragen und Antworten durchsuchen") : materialsOnly ? T("Find words in this workspace’s documents") :
            workspace is null ? T("Search workspaces and actions") : T("Find a workspace or search the current one"), 14, "Muted");
        hint.IsHitTestVisible = false;
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.Margin = new Thickness(39, 0, 0, 0);
        row.Children.Add(hint);
        var clear = IconAction(SymbolKind.Close, inChat ? T("Suche leeren") : T("Clear search"), () => { field.Clear(); field.Focus(); });
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        clear.Margin = new Thickness(0, 0, 5, 0);
        row.Children.Add(clear);
        DockPanel.SetDock(row, Dock.Top);
        content.Children.Add(row);
        var footer = new DockPanel { Margin = new Thickness(7, 11, 7, 0) };
        var keys = Text(inChat ? T("↑ ↓   Auswahl        Enter   Öffnen        Esc   Schliessen") :
            T("↑ ↓   Select        Enter   Open        Esc   Close"), 12, "Muted");
        AutomationProperties.SetHelpText(field, keys.Text);
        DockPanel.SetDock(keys, Dock.Right);
        footer.Children.Add(keys);
        var count = Text("", 12, "Muted");
        AutomationProperties.SetLiveSetting(count, AutomationLiveSetting.Polite);
        footer.Children.Add(count);
        DockPanel.SetDock(footer, Dock.Bottom);
        content.Children.Add(footer);
        var results = Stack();
        var scroll = Scroll(results);
        content.Children.Add(scroll);
        var window = Dialog(title, content, 630, german: inChat);
        window.SizeToContent = SizeToContent.Manual;
        window.Height = Math.Min(535, SystemParameters.WorkArea.Height - 60);

        var buttons = new List<Button>();
        int current = -1;
        bool waiting = false;
        bool openOnReady = false;
        Action? loadMore = null;
        scroll.ScrollChanged += (_, args) =>
        {
            if (!waiting && args.VerticalChange > 0 && scroll.ScrollableHeight - scroll.VerticalOffset < 130)
                loadMore?.Invoke();
        };
        CancellationTokenSource? request = null;
        void Select(int index)
        {
            if (buttons.Count == 0) return;
            if (index >= buttons.Count) loadMore?.Invoke();
            if (current >= 0) buttons[current].ClearValue(Control.BackgroundProperty);
            current = Math.Clamp(index, 0, buttons.Count - 1);
            buttons[current].Background = Colour("Selected");
            buttons[current].BringIntoView();
            var selected = AutomationProperties.GetName(buttons[current]);
            AutomationProperties.SetItemStatus(field, selected);
            AutomationProperties.SetName(count, count.Text + "  ·  " + selected);
        }
        void OpenSelected()
        {
            if (waiting) { openOnReady = true; return; }
            if (current >= 0) buttons[current].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        }
        void ShowResults(List<SearchHit> hits, string query)
        {
            var keyword = query.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            current = -1;
            buttons.Clear();
            results.Children.Clear();
            void AddPage()
            {
                int end = Math.Min(buttons.Count + 28, hits.Count);
                for (int i = buttons.Count; i < end; i++)
                {
                    var hit = hits[i];
                    var entry = Button(hit.Title, () =>
                    {
                        window.Close();
                        hit.Open();
                    }, "NavButton");
                    entry.MinHeight = 53;
                    entry.Padding = new Thickness(13, 7, 11, 7);
                    entry.IsTabStop = false;
                    var line = new DockPanel();
                    var icon = Glyph(hit.Icon, "Secondary", 18);
                    icon.Margin = new Thickness(0, 0, 13, 0);
                    line.Children.Add(icon);
                    var labels = Stack();
                    labels.Children.Add(SearchLabel(hit.Title, keyword, true));
                    if (hit.Detail.Length != 0) labels.Children.Add(SearchLabel(hit.Detail, keyword, false));
                    line.Children.Add(labels);
                    entry.Content = line;
                    AutomationProperties.SetName(entry, hit.Title);
                    AutomationProperties.SetHelpText(entry, hit.Detail);
                    int position = buttons.Count;
                    entry.MouseMove += (_, _) => { if (current != position) Select(position); };
                    buttons.Add(entry);
                    results.Children.Add(entry);
                }
                loadMore = buttons.Count < hits.Count ? AddPage : null;
            }
            AddPage();
            count.Text = (GermanUi || inChat && !EnglishTutor) ? $"{hits.Count} Treffer" : hits.Count == 1 ? "1 result" :
                $"{hits.Count} results";
            if (hits.Count == 0)
            {
                var prompt = inChat
                    ? query.Length < 2 ? T("Gib mindestens zwei Zeichen ein.") : T("In diesem Chat gibt es keine Treffer.")
                    : query.Length < 2 ? T("Enter at least two characters to search page text.") :
                        T("No matches. Try another word or a shorter phrase.");
                var empty = Text(prompt, 14, "Muted");
                empty.Margin = Space(50);
                empty.TextAlignment = TextAlignment.Center;
                results.Children.Add(empty);
                AutomationProperties.SetName(count, prompt);
                AutomationProperties.SetItemStatus(field, inChat ? T("Keine Treffer") : T("No results"));
            }
            else Select(0);
            scroll.ScrollToTop();
        }
        async void Refresh()
        {
            request?.Cancel();
            using var job = new CancellationTokenSource();
            request = job;
            var query = field.Text.Trim();
            hint.Visibility = field.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            clear.Visibility = field.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            waiting = true;
            openOnReady = false;
            results.IsHitTestVisible = false;
            count.Text = inChat ? T("Suche läuft…") : T("Searching…");
            try
            {
                if (query.Length > 0) await Task.Delay(85, job.Token);
                var hits = query.Length < 2
                    ? SearchLocal(query, materialsOnly, job.Token, within)
                    : await Task.Run(() => SearchLocal(query, materialsOnly, job.Token, within), job.Token);
                if (job.IsCancellationRequested) return;
                ShowResults(hits, query);
                results.IsHitTestVisible = true;
                waiting = false;
                if (openOnReady) OpenSelected();
            }
            catch (OperationCanceledException) when (job.IsCancellationRequested) { }
            catch (InvalidOperationException) when (job.IsCancellationRequested) { }
            finally { if (request == job) request = null; }
        }
        field.TextChanged += (_, _) => Refresh();
        window.Loaded += (_, _) => field.Focus();
        window.Closed += (_, _) => request?.Cancel();
        window.PreviewKeyDown += (_, args) =>
        {
            switch (args.Key)
            {
                case Key.Up: Select(current - 1); break;
                case Key.Down: Select(current + 1); break;
                case Key.Enter when field.IsFocused: OpenSelected(); break;
                default: return;
            }
            args.Handled = true;
        };
        Refresh();
        return window;
    }

    private TextBlock SearchLabel(string value, string keyword, bool heading)
    {
        var text = Text("", heading ? 14 : 12, heading ? "Text" : "Muted", heading);
        text.TextWrapping = TextWrapping.NoWrap;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Margin = Space(heading ? 0 : 2);
        int index = keyword.Length == 0 ? -1 : value.IndexOf(keyword, StringComparison.OrdinalIgnoreCase);
        if (index < 0) text.Text = value;
        else
        {
            text.Inlines.Add(value[..index]);
            text.Inlines.Add(new Run(value.Substring(index, keyword.Length)) { Foreground = Colour("Primary"), FontWeight = FontWeights.SemiBold });
            text.Inlines.Add(value[(index + keyword.Length)..]);
        }
        return text;
    }

    private List<SearchHit> SearchLocal(string query, bool materialsOnly, CancellationToken cancel, Conversation? within = null)
    {
        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToArray();
        bool Matches(string value) => terms.All(term => value.Contains(term, StringComparison.OrdinalIgnoreCase));
        string Snippet(string value, bool markdown = false)
        {
            var index = terms.Length == 0 ? 0 : Math.Max(0, value.IndexOf(terms[0], StringComparison.OrdinalIgnoreCase));
            var start = Math.Max(0, index - 36);
            if (start > 0)
            {
                int next = value.IndexOf(' ', start, Math.Min(20, value.Length - start));
                if (next >= 0 && next < index) start = next + 1;
                if (start < value.Length && char.IsLowSurrogate(value[start])) start++;
            }
            var fragment = Limit(value[start..Math.Min(start + 152, value.Length)], 148).ReplaceLineEndings(" ").Trim();
            if (markdown) fragment = fragment.Replace("**", "").Replace("\u0060", "");
            return (start == 0 ? "" : "…") + fragment;
        }
        var hits = new List<SearchHit>();
        if (within is not null)
        {
            if (query.Length < 2) return hits;
            for (int index = within.Messages.Count - 1; index >= 0; index--)
            {
                cancel.ThrowIfCancellationRequested();
                var message = within.Messages[index];
                if (!Matches(message.Text)) continue;
                bool tutor = message.Role is "Tutor" or "Assistant" or "assistant";
                hits.Add(new(tutor ? SymbolKind.Book : SymbolKind.Chat,
                    EnglishTutor ? $"{(tutor ? "Tutor" : "You")}  ·  Message {index + 1}" :
                    $"{(tutor ? "Tutor" : "Du")}  ·  Nachricht {index + 1}", Snippet(message.Text, tutor),
                    () => OpenMatch(within, message)));
            }
            return hits;
        }
        if (!materialsOnly)
        {
            if (Matches(T("Create workspace"))) hits.Add(new(SymbolKind.Add, T("Create workspace"), T("New workspace"), CreateWorkspace));
            if (Matches(T("Settings"))) hits.Add(new(SymbolKind.Settings, T("Settings"), T("Tutor, privacy and backups"), () => Navigate("Settings")));
            foreach (var item in store.Data.Workspaces)
            {
                cancel.ThrowIfCancellationRequested();
                if (Matches(item.Name)) hits.Add(new(SymbolKind.Library, item.Name, T("Workspace"), () => SelectWorkspace(item)));
            }
        }
        if (workspace is not { } active || query.Length < 2) return hits;
        if (!materialsOnly)
        {
            foreach (var conversation in active.Chats.AsEnumerable().Reverse())
            {
                cancel.ThrowIfCancellationRequested();
                var message = conversation.Messages.LastOrDefault(m => Matches(m.Text));
                if (message is null && !Matches(conversation.Title)) continue;
                hits.Add(new(SymbolKind.Chat, conversation.Title, message is null ? T("Chat") : Snippet(message.Text, message.Role == "Tutor"),
                    () => OpenMatch(conversation, message)));
            }
            if (Matches(active.Notes))
                hits.Add(new(SymbolKind.Note, T("Workspace notes"), Snippet(active.Notes), () =>
                {
                    Navigate("Lernchat");
                    if (page != "Lernchat") return;
                    shownSource = null;
                    showMeta = true;
                    RenderInspector();
                    if (notesEditor is not { } notes) return;
                    _ = Dispatcher.InvokeAsync(() =>
                    {
                        if (!notes.IsVisible || notes != notesEditor) return;
                        var match = notes.Text.IndexOf(terms[0], StringComparison.OrdinalIgnoreCase);
                        if (match < 0) return;
                        notes.Focus();
                        notes.Select(match, terms[0].Length);
                        var line = notes.GetLineIndexFromCharacterIndex(match);
                        if (line >= 0) notes.ScrollToLine(line);
                    }, DispatcherPriority.Input);
                }));
        }
        foreach (var material in active.Materials)
        {
            cancel.ThrowIfCancellationRequested();
            if (Matches(material.Name))
                hits.Add(new(SymbolKind.Page, material.Name, material.Format.ToString(), () => OpenSource(new(material.Id, 1))));
            for (int index = 0; index < material.Pages.Count; index++)
            {
                cancel.ThrowIfCancellationRequested();
                var pageText = material.Pages[index];
                if (!Matches(pageText)) continue;
                var number = index + 1;
                hits.Add(new(SymbolKind.Page, $"{material.Name}  ·  {(material.IsPdf ? GermanUi ? "S." : "p." : T(material.Unit))} {number}", Snippet(pageText),
                    () => OpenSource(new(material.Id, number), query)));
            }
        }
        return hits;
    }

    private void OpenMatch(Conversation conversation, ChatMessage? message)
    {
        requestedMessage = message;
        try { SelectChat(conversation); }
        finally { requestedMessage = null; }
    }
}
