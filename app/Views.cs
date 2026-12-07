using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.RegularExpressions;
using Windows.Storage;
using Windows.Storage.Streams;

namespace NurFurDich;

public partial class MainWindow
{
    private StackPanel Stack(double margin = 0) => new() { Margin = new Thickness(margin) };
    private ScrollViewer Scroll(UIElement content) => new() { Content = content };
    private StackPanel Column(string title, string detail)
    {
        var column = new StackPanel { Margin = new Thickness(30, 26, 29, 30), MaxWidth = 760 };
        column.Children.Add(Text(title, 23, strong: true));
        if (!string.IsNullOrEmpty(detail))
        {
            var subtitle = Text(detail, 13, "Secondary");
            subtitle.Margin = Space(5, 19);
            column.Children.Add(subtitle);
        }
        return column;
    }

    private UIElement Welcome()
    {
        var content = Column("Bibliothek", "Öffne ein Lehrmittel oder lege einen Arbeitsbereich für dein Modul an.");
        if (SamplePath is { } sample)
        {
            AddRow(content, "Modul 117 · Netzwerkgrundlagen", "Musterlehrmittel aus dem Repository", "Modul 117 öffnen", () =>
            {
                if (Busy) return;
                var existing = store.Data.Workspaces.FirstOrDefault(w => w.Name == "INF_Modul 117");
                if (existing is not null) { SelectWorkspace(existing); return; }
                var item = new Workspace { Name = "INF_Modul 117" };
                store.Data.Workspaces.Add(item);
                SelectWorkspace(item);
                Import(item, [sample]);
            });
        }
        AddRow(content, "Eigene Lehrmittel", "Ein Arbeitsbereich bündelt PDFs, Lernziele und Gespräche.", "Arbeitsbereich erstellen", CreateWorkspace);
        AddRow(content, "Lokale Sicherung", "Einen exportierten Arbeitsbereich als Kopie öffnen.", "ZIP öffnen", RestoreWorkspace);
        return Scroll(content);
    }

    private UIElement Chat(Workspace item)
    {
        var shell = new Grid();
        shell.RowDefinitions.Add(new RowDefinition());
        shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var reading = new StackPanel { Margin = new Thickness(22, 24, 22, 12), MaxWidth = 860 };
        var timeline = Scroll(reading);
        chatTimeline = reading;
        chatScroll = timeline;
        shell.Children.Add(timeline);
        if (chat is null || chat.Messages.Count == 0)
        {
            reading.Children.Add(Text("Womit möchtest du beginnen?", 20, strong: true));
            var hint = Text(item.Goals.Count == 0 ? "Stelle eine Frage oder importiere ein Lehrmittel." : "Lernziele aus deinen Lehrmitteln", 13, "Muted");
            hint.Margin = Space(8, 16);
            reading.Children.Add(hint);
            foreach (var target in item.Goals.Take(3))
            {
                var file = item.Materials.FirstOrDefault(m => m.Id == target.MaterialId);
                if (file is null) continue;
                AddRow(reading, target.Text.ReplaceLineEndings(" "), $"Seite {target.Page}  ·  {file.Name}", "Üben", () =>
                {
                    goal = target;
                    Render();
                    PutInComposer("Stelle mir eine Kontrollfrage zu diesem Lernziel.");
                });
            }
            if (item.Goals.Count == 0)
                AddRow(reading, "Materialien", "PDFs lokal lesen und Lernziele übernehmen.", "PDF importieren", () => Import(item));
        }
        else
        {
            foreach (var message in chat.Messages)
                AppendMessage(reading, item, message);
            timeline.Loaded += (_, _) => timeline.ScrollToEnd();
        }

        var composerArea = new StackPanel { MaxWidth = 860, Margin = new Thickness(24, 8, 24, 15) };
        Grid.SetRow(composerArea, 1);
        shell.Children.Add(composerArea);
        if (goal is not null)
        {
            var focus = new DockPanel { Margin = Space(0, 7) };
            var remove = Button("×", () => { goal = null; Render(); }, "NavButton");
            AutomationProperties.SetName(remove, "Lernziel abwählen");
            DockPanel.SetDock(remove, Dock.Right);
            focus.Children.Add(remove);
            var source = Button("◎  " + Limit(goal.Text, 72), () =>
            {
                if (goal is { } current) OpenSource(new SourceRef(current.MaterialId, current.Page));
            }, "NavButton");
            focus.Children.Add(source);
            composerArea.Children.Add(focus);
        }
        var bar = new DockPanel();
        composerArea.Children.Add(bar);
        var attach = Button("＋", () => Import(item));
        attach.Width = 36;
        attach.Height = 36;
        attach.Padding = new Thickness(0);
        attach.Margin = new Thickness(0, 0, 8, 0);
        attach.VerticalAlignment = VerticalAlignment.Bottom;
        AutomationProperties.SetName(attach, "PDF anhängen");
        attach.ToolTip = "PDF anhängen";
        DockPanel.SetDock(attach, Dock.Left);
        bar.Children.Add(attach);
        var frame = new Border { Background = Colour("Surface"), BorderBrush = Colour("Border"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(7, 3, 4, 3) };
        bar.Children.Add(frame);
        var controls = new DockPanel();
        frame.Child = controls;
        var send = Button("↑", () => Send(), "PrimaryButton");
        send.Width = 31;
        send.MinHeight = 29;
        send.Height = 29;
        send.Padding = new Thickness(0);
        send.ToolTip = "Senden · Ctrl+Enter";
        AutomationProperties.SetName(send, "Nachricht senden");
        DockPanel.SetDock(send, Dock.Right);
        controls.Children.Add(send);
        if (goal is not null)
        {
            var assess = Button("Bewerten", () => Send(assess: true));
            DockPanel.SetDock(assess, Dock.Right);
            controls.Children.Add(assess);
        }
        var editor = Field("Nachricht an den Lerntutor", draft, 10_000);
        composer = editor;
        editor.AcceptsReturn = true;
        editor.TextWrapping = TextWrapping.Wrap;
        editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        editor.MinHeight = 30;
        editor.MaxHeight = 125;
        editor.Padding = new Thickness(6,4,5,4);
        editor.Background = Brushes.Transparent;
        editor.BorderThickness = new Thickness(0);
        var inputArea = new Grid();
        controls.Children.Add(inputArea);
        inputArea.Children.Add(editor);
        var placeholder = Text("Frage zum Lernstoff …", 13, "Muted");
        placeholder.IsHitTestVisible = false;
        placeholder.VerticalAlignment = VerticalAlignment.Center;
        placeholder.Margin = new Thickness(6,0,0,0);
        placeholder.Visibility = draft.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        inputArea.Children.Add(placeholder);
        editor.TextChanged += (_, _) =>
        {
            draft = editor.Text;
            placeholder.Visibility = draft.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        editor.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; Send(); }
        };
        return shell;
    }

    private void PutInComposer(string text)
    {
        if (composer is null) return;
        composer.Text = text;
        composer.CaretIndex = text.Length;
        composer.Focus();
    }

    private void AppendMessage(Panel reading, Workspace item, ChatMessage message, bool compact = false)
    {
        var bubble = new StackPanel { Margin = Space(0, compact ? 14 : 22) };
        if (message.Role == "Du")
        {
            var question = new Border
            {
                Padding = new Thickness(13,8,13,8), Background = Colour("Surface"),
                CornerRadius = new CornerRadius(10,10,3,10), HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(compact ? 0 : 38,0,0,20), MaxWidth = compact ? 230 : 460, Child = Text(message.Text, compact ? 13 : 14)
            };
            reading.Children.Add(question);
            return;
        }
        var name = Text(message.Role, 12, "Secondary", true);
        name.Margin = Space(0, 6);
        bubble.Children.Add(name);

        if (message.Sources.Count != 0)
        {
            var sources = Stack();
            var heading = Text(message.Sources.Count == 1 ? "Quelle aus dem Lehrmittel" : "Quellen aus den Lehrmitteln", 12, "Muted");
            heading.Margin = Space(0,5);
            sources.Children.Add(heading);
            foreach (var link in message.Sources)
            {
                var source = item.Materials.FirstOrDefault(m => m.Id == link.MaterialId);
                if (source is null) continue;
                var button = Button(source.Name, () => OpenSource(link));
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.HorizontalAlignment = HorizontalAlignment.Left;
                button.MaxWidth = compact ? 200 : 355;
                button.Margin = Space(1,3);
                var label = new StackPanel();
                label.Children.Add(Text($"PDF    /    Seite {link.Page}", 11, "Muted"));
                var fileName = Text(source.Name, 13);
                fileName.TextTrimming = TextTrimming.CharacterEllipsis;
                fileName.TextWrapping = TextWrapping.NoWrap;
                label.Children.Add(fileName);
                button.Content = label;
                AutomationProperties.SetName(button, $"{source.Name}, Seite {link.Page}");
                sources.Children.Add(button);
            }
            bubble.Children.Add(new Border { BorderBrush = Colour("Border"), BorderThickness = new Thickness(2,0,0,0),
                Padding = new Thickness(11,0,0,0), Margin = Space(0,12), Child = sources });
        }
        bubble.Children.Add(MessageBody(message, compact));
        reading.Children.Add(bubble);
    }

    private UIElement MessageBody(ChatMessage message, bool compact)
    {
        var document = new FlowDocument
        {
            PagePadding = new Thickness(0), Foreground = Colour("Text"), FontFamily = FontFamily,
            FontSize = compact ? 13 : 15, LineHeight = compact ? 19 : 23
        };
        bool code = false;
        Paragraph? prose = null;
        foreach (var line in message.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var tutor = message.Role == "Tutor";
            if (tutor && line.StartsWith("```", StringComparison.Ordinal))
            {
                code = !code;
                prose = null;
                continue;
            }
            if (string.IsNullOrWhiteSpace(line) && !code)
            {
                prose = null;
                continue;
            }
            bool header = tutor && Regex.IsMatch(line, "^#{1,4} ");
            bool bullet = tutor && !code && (line.StartsWith("- ") || line.StartsWith("* "));
            if (prose is null || header)
            {
                prose = new Paragraph { Margin = new Thickness(0, document.Blocks.Count == 0 ? 0 : 6, 0, 0) };
                if (code)
                {
                    prose.FontFamily = new FontFamily("Cascadia Mono, Consolas");
                    prose.Background = Colour("Surface");
                    prose.Padding = new Thickness(8);
                }
                document.Blocks.Add(prose);
            }
            else prose.Inlines.Add(new LineBreak());
            if (header)
            {
                prose.Inlines.Add(new Bold(new Run(line[(line.IndexOf(' ') + 1)..])));
                prose = null;
                continue;
            }
            if (bullet) prose.Inlines.Add(new Run("•  "));
            var text = bullet ? line[2..] : line;
            if (code || !tutor) { prose.Inlines.Add(new Run(text)); continue; }
            foreach (var span in Regex.Split(text, @"(\*\*[^*]+\*\*|`[^`]+`)"))
            {
                if (span.StartsWith("**", StringComparison.Ordinal) && span.EndsWith("**", StringComparison.Ordinal) && span.Length > 4)
                    prose.Inlines.Add(new Bold(new Run(span[2..^2])));
                else if (span.StartsWith('`') && span.EndsWith('`') && span.Length > 2)
                    prose.Inlines.Add(new Run(span[1..^1]) { FontFamily = new FontFamily("Cascadia Mono, Consolas"), Background = Colour("Surface") });
                else prose.Inlines.Add(new Run(span));
            }
        }
        var viewer = new RichTextBox(document)
        {
            IsReadOnly = true, IsDocumentEnabled = false, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Padding = new Thickness(0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        AutomationProperties.SetName(viewer, "Nachricht von " + message.Role);
        return viewer;
    }

    private UIElement Materials(Workspace item)
    {
        var content = Column("Materialien", "Originale und extrahierter Text liegen in diesem Arbeitsbereich.");
        var actions = new WrapPanel { Margin = Space(0, 20) };
        actions.Children.Add(Button("PDFs importieren", () => Import(item), "PrimaryButton"));
        var search = Button("Im Text suchen", Search);
        search.Margin = new Thickness(8, 0, 0, 0);
        actions.Children.Add(search);
        content.Children.Add(actions);
        if (item.Materials.Count == 0)
            content.Children.Add(Text("Hier sind noch keine PDFs.", 14, "Secondary"));
        foreach (var material in item.Materials)
        {
            AddRow(content, "▤  " + material.Name, $"{material.Pages.Count} Seiten · {material.Pages.Count(s => s.Length > 0)} mit Text",
                "Öffnen", () => OpenSource(new SourceRef(material.Id, 1)));
        }
        return Scroll(content);
    }

    private UIElement Goals(Workspace item)
    {
        var content = Column("Lernziele", "Lernziele verweisen auf die Originalseite. Wähle ein Ziel, um es im Chat zu üben.");
        if (item.Goals.Count == 0)
            content.Children.Add(Text("Hier sind noch keine Lernziele. Importiere ein PDF mit einer Lernzielliste oder übernimm ein Ziel aus der Quellenvorschau.", 14, "Secondary"));
        foreach (var current in item.Goals)
        {
            var material = item.Materials.FirstOrDefault(m => m.Id == current.MaterialId);
            if (material is null) continue;
            AddRow(content, current.Text, $"{material.Name} · Seite {current.Page}", "Üben", () =>
            {
                goal = current;
                Navigate("Lernchat");
                composer?.Focus();
            }, "Quelle", () => OpenSource(new SourceRef(current.MaterialId, current.Page)));
        }
        return Scroll(content);
    }

    private UIElement Progress(Workspace item)
    {
        var content = Column("Lernstand", "Die Einschätzung stützt sich auf gespeicherte Antworten. Modellbewertungen können korrigiert werden.");
        AddRow(content, "Prüfungstermin", item.Exam is { } exam ? exam.ToString("dd.MM.yyyy") : "Kein Termin eingetragen",
            "Termin bearbeiten", () =>
            {
                var value = Prompt("Prüfungstermin", "Datum im Format TT.MM.JJJJ oder «löschen»",
                    item.Exam?.ToString("dd.MM.yyyy") ?? "", "Speichern", 15);
                if (value is null) return;
                var previous = item.Exam;
                if (value.Equals("löschen", StringComparison.OrdinalIgnoreCase)) item.Exam = null;
                else if (DateOnly.TryParseExact(value, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    item.Exam = date;
                else { Say("Gib den Termin im Format TT.MM.JJJJ ein.", true); return; }
                if (Save()) Render(); else item.Exam = previous;
            });
        if (item.Goals.Count == 0)
            content.Children.Add(Text("Sobald Lernziele vorliegen, erscheinen sie hier.", 14, "Secondary"));
        foreach (var current in item.Goals)
        {
            var entries = item.Evidence.Where(e => e.GoalId == current.Id).OrderByDescending(e => e.Created).ToArray();
            var mark = entries.Length < 3 ? "Noch nicht einschätzbar" :
                entries.Take(5).Average(e => e.Score) switch
                {
                    < 1.3 => "Grundlagen üben", < 2.3 => "Verständnis im Aufbau", _ => "Verständnis belegt"
                };
            AddRow(content, current.Text, $"{mark} · {entries.Length} Nachweise", "Nachweise",
                () => ShowEvidence(item, current, entries));
            if (entries.Length >= 3)
            {
                var average = entries.Take(5).Average(e => e.Score);
                var level = new ProgressBar
                {
                    Height = 3, Maximum = 3, Value = average, Background = Colour("Selected"),
                    Foreground = Colour(average < 1.3 ? "Warning" : average < 2.3 ? "Secondary" : "Success"),
                    BorderThickness = new Thickness(0), Margin = Space(0, 9), Focusable = false
                };
                AutomationProperties.SetName(level, mark);
                content.Children.Add(level);
            }
        }
        return Scroll(content);
    }

    private UIElement Review(Workspace item)
    {
        var content = Column("Wiederholen", "Übe mit deinen Original-Lernzielen. Die Selbstkontrolle funktioniert lokal und fliesst als eigener Nachweistyp in den Lernstand ein.");
        if (item.Goals.Count == 0)
        {
            content.Children.Add(Text("Importiere zuerst ein PDF mit Lernzielen.", 14, "Secondary"));
            return Scroll(content);
        }
        var ranked = item.Goals.Select(target => (Goal: target,
                Last: item.Evidence.Where(evidence => evidence.GoalId == target.Id)
                    .OrderByDescending(evidence => evidence.Created).FirstOrDefault()))
            .OrderBy(entry => entry.Last is not null)
            .ThenBy(entry => entry.Last?.Created.AddDays(entry.Last.Score switch { 0 => 1, 1 => 2, 2 => 4, _ => 7 }));
        foreach (var (target, last) in ranked)
        {
            AddRow(content, target.Text, last is null ? "Noch keine Übung" :
                $"Letzter Nachweis am {last.Created:dd.MM.yyyy} · {last.Score}/3", "Lokal üben",
                () => LocalPractice(item, target));
        }
        return Scroll(content);
    }

    private void LocalPractice(Workspace item, StudyGoal target)
    {
        var panel = Column("Aus dem Kopf erklären", target.Text);
        var answer = Field("Deine Antwort", maxLength: 10_000);
        answer.MinHeight = 92;
        answer.MaxHeight = 170;
        answer.AcceptsReturn = true;
        answer.TextWrapping = TextWrapping.Wrap;
        answer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        panel.Children.Add(answer);
        var dialog = Dialog("Lokale Übung", Scroll(panel), 640);
        var reveal = Button("Mit Quellen vergleichen", () =>
        {
            if (string.IsNullOrWhiteSpace(answer.Text))
            {
                answer.Focus();
                return;
            }
            answer.IsReadOnly = true;
            if (panel.Children.Count > 4) return;
            var snippets = Documents.FindSources(item, target.Text, target);
            panel.Children.Add(Text("Belege und Selbstbewertung", 15, strong: true));
            foreach (var snippet in snippets.Take(2))
            {
                var quote = Text($"{snippet.Name} · S. {snippet.Source.Page}\n\n{snippet.Excerpt}", 13, "Secondary");
                quote.Margin = Space(8, 7);
                panel.Children.Add(quote);
            }
            var options = new WrapPanel { Margin = Space(9) };
            foreach (var (score, label) in new[] { (0, "Offen"), (1, "Teilweise"), (2, "Gut erklärt"), (3, "Sicher angewendet") })
            {
                var option = Button(label, () =>
                {
                    var proof = new Evidence(target.Id, answer.Text.Trim(), score, "Selbstkontrolle: " + label, DateTimeOffset.Now, true);
                    item.Evidence.Add(proof);
                    if (Save()) { dialog.Close(); Render(); Say("Selbstkontrolle im Lernstand gespeichert."); }
                    else item.Evidence.Remove(proof);
                });
                option.Margin = new Thickness(0, 0, 7, 6);
                options.Children.Add(option);
            }
            panel.Children.Add(options);
        }, "PrimaryButton");
        reveal.HorizontalAlignment = HorizontalAlignment.Left;
        reveal.Margin = Space(9, 13);
        panel.Children.Add(reveal);
        dialog.ShowDialog();
    }

    private void AddRow(StackPanel panel, string title, string detail, string action, Action callback,
        string? secondary = null, Action? secondCallback = null)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8), LastChildFill = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        if (secondary is not null && secondCallback is not null)
        {
            var extra = Button(secondary, secondCallback, "NavButton");
            extra.Margin = new Thickness(0, 0, 5, 0);
            buttons.Children.Add(extra);
        }
        buttons.Children.Add(Button(action, callback));
        var words = Stack();
        words.Children.Add(Text(title, 14, strong: true));
        var caption = Text(detail, 12, "Muted");
        caption.Margin = Space(4);
        words.Children.Add(caption);
        row.Children.Add(words);
        panel.Children.Add(new Border
        {
            BorderBrush = Colour("Line"), BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 11, 0, 7), Child = row
        });
    }

    private void ShowEvidence(Workspace item, StudyGoal current, Evidence[] entries)
    {
        var content = Stack(18);
        content.Children.Add(Text(current.Text, 15, strong: true));
        if (entries.Length == 0)
            content.Children.Add(Text("Zu diesem Lernziel gibt es noch keine bewerteten Antworten.", 13, "Secondary"));
        var window = Dialog("Gespeicherte Nachweise", Scroll(content), 620);
        foreach (var entry in entries)
        {
            AddRow(content, entry.Feedback,
                $"{entry.Created:dd.MM.yyyy HH:mm} · {entry.Score}/3 · {(entry.SelfRated ? "Selbstkontrolle" : "KI-Bewertung")}\nAntwort: {entry.Answer}", "Korrigieren", () =>
                {
                    var value = Prompt("Bewertung korrigieren", "Neue Bewertung von 0 bis 3", entry.Score.ToString(), "Speichern", 1, window);
                    if (value is null) return;
                    if (!int.TryParse(value, out var score) || score is < 0 or > 3)
                    {
                        MessageBox.Show(window, "Gib eine ganze Zahl von 0 bis 3 ein.", "Bewertung");
                        return;
                    }
                    var index = item.Evidence.IndexOf(entry);
                    item.Evidence[index] = entry with { Score = score, Feedback = "Manuell angepasst. " + entry.Feedback };
                    if (Save()) { window.Close(); Render(); }
                    else item.Evidence[index] = entry;
                });
        }
        window.ShowDialog();
    }

    private UIElement Settings()
    {
        var settings = store.Data.Api;
        var content = Column("Verbindung und Freigaben", "");
        var connection = Text("OpenAI-Verbindung", 14, strong: true);
        connection.Margin = Space(18,7);
        content.Children.Add(connection);
        string keyStatus;
        try { keyStatus = CredentialVault.Read() is null ? "Kein Schlüssel hinterlegt" : "Ein Schlüssel ist im Windows-Anmeldedatenspeicher hinterlegt"; }
        catch (Exception) { keyStatus = "Windows-Anmeldedatenspeicher ist derzeit nicht verfügbar"; }
        var key = new PasswordBox { MinHeight = 34, MaxLength = 480 };
        AutomationProperties.SetName(key, "OpenAI-API-Schlüssel");
        SettingRow(content, "API-Schlüssel", key);
        content.Children.Add(Text(keyStatus, 12, "Muted"));
        var model = Field("OpenAI-Modell-ID", settings.Model, 100);
        var budget = Field("Monatsbudget in USD", Number(settings.Budget), 14);
        var input = Field("Preis für Eingabe in USD je Million Tokens", Number(settings.InputPrice), 14);
        var output = Field("Preis für Ausgabe in USD je Million Tokens", Number(settings.OutputPrice), 14);
        SettingRow(content, "Modell-ID", model);
        var limits = Text("Kostenkontrolle", 14, strong: true);
        limits.Margin = Space(18,7);
        content.Children.Add(limits);
        SettingRow(content, "Monatsbudget in USD", budget);
        SettingRow(content, "Eingabe in USD je Million Tokens", input);
        SettingRow(content, "Ausgabe in USD je Million Tokens", output);
        var usage = Text($"Lokale Schätzung und offene Reservierungen diesen Monat · {api.Used:0.0000} USD", 12, "Muted");
        usage.Margin = Space(10, 5);
        content.Children.Add(usage);
        content.Children.Add(Text("Verwende die aktuellen Standardpreise des gewählten Modells. Die lokale Grenze umfasst die Aufrufe dieser Installation.", 12, "Secondary"));
        var shareSources = new CheckBox
        {
            IsChecked = settings.ShareSources,
            Content = "Passende PDF-Textauszüge und das ausgewählte Lernziel an OpenAI senden"
        };
        var shareHistory = new CheckBox { IsChecked = settings.ShareHistory, Content = "Die letzten Nachrichten für den Gesprächskontext mitsenden" };
        var privacy = Text("Datenfreigabe", 14, strong: true);
        privacy.Margin = Space(16,4);
        content.Children.Add(privacy);
        content.Children.Add(shareSources);
        content.Children.Add(shareHistory);
        var actions = new WrapPanel { Margin = Space(8, 18) };
        actions.Children.Add(Button("Speichern", () =>
        {
            if (Busy) return;
            if (string.IsNullOrWhiteSpace(model.Text) || !ParseNumber(budget.Text, out var limit) ||
                !ParseNumber(input.Text, out var inPrice) || !ParseNumber(output.Text, out var outPrice))
            {
                Say("Trage eine Modell-ID und gültige, nicht negative Dollarbeträge ein.", true);
                return;
            }
            if (key.Password.Any(char.IsWhiteSpace))
            {
                Say("Der API-Schlüssel darf keine Leerzeichen oder Zeilenumbrüche enthalten.", true);
                return;
            }
            try
            {
                if (key.Password.Length > 0) CredentialVault.Save(key.Password);
                store.Data.Api = new ApiSettings
                {
                    Model = model.Text.Trim(), Budget = limit, InputPrice = inPrice, OutputPrice = outPrice,
                    ShareSources = shareSources.IsChecked == true, ShareHistory = shareHistory.IsChecked == true
                };
                if (Save()) { Render(); Say("Einstellungen gespeichert."); }
                else store.Data.Api = settings;
            }
            catch (Exception error) { Say(error.Message, true); }
        }, "PrimaryButton"));
        var remove = Button("Schlüssel entfernen", () =>
        {
            if (Busy) return;
            try { CredentialVault.Delete(); Render(); Say("API-Schlüssel entfernt."); }
            catch (Exception error) { Say(error.Message, true); }
        });
        remove.Margin = new Thickness(8, 0, 0, 0);
        actions.Children.Add(remove);
        content.Children.Add(actions);
        AddRow(content, "Lokale Sicherungen", "ZIP-Dateien als separaten Arbeitsbereich wiederherstellen",
            "ZIP wiederherstellen", RestoreWorkspace);
        if (workspace is { } item)
        {
            AddRow(content, item.Name, "Daten und PDF-Originale dieses Arbeitsbereichs", "ZIP exportieren",
                () => ExportWorkspace(item), "Arbeitsbereich löschen", () => DeleteWorkspace(item));
        }
        return Scroll(content);
    }

    private static string Number(decimal amount) => amount.ToString("0.####", CultureInfo.InvariantCulture);
    private static bool ParseNumber(string text, out decimal amount) =>
        decimal.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite |
            NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out amount) && amount is >= 0 and <= 100_000;

    private void SettingRow(Panel panel, string label, Control field)
    {
        var row = new Grid { Margin = new Thickness(12,5,12,5) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.92,GridUnitType.Star) });
        var title = Text(label);
        title.VerticalAlignment = VerticalAlignment.Center;
        title.Margin = new Thickness(0,0,8,0);
        row.Children.Add(title);
        Grid.SetColumn(field,1);
        row.Children.Add(field);
        panel.Children.Add(new Border { Background = Colour("Sidebar"), BorderBrush=Colour("Line"),
            BorderThickness=new Thickness(0,0,0,1), Child=row });
    }

    private void AddSetting(Panel panel, string label, Control field)
    {
        var name = Text(label, 13, "Secondary");
        name.Margin = Space(12, 4);
        panel.Children.Add(name);
        panel.Children.Add(field);
    }

    private void RenderInspector()
    {
        ResizeInspector();
        if (workspace is not { } item) return;
        if (shownSource is { } reference)
        {
            InspectorTitle.Text = "Quellenvorschau";
            InspectorHost.Content = Source(item, reference);
        }
        else if (showMeta)
        {
            InspectorTitle.Text = "Arbeitsunterlage";
            InspectorHost.Content = Meta(item);
        }
        else InspectorHost.Content = null;
    }

    private UIElement Source(Workspace item, SourceRef reference)
    {
        var content = Stack(13);
        var material = item.Materials.FirstOrDefault(m => m.Id == reference.MaterialId);
        if (material is null || reference.Page < 1 || reference.Page > material.Pages.Count) return content;
        var fileTitle = Text(material.Name, 14, strong: true);
        fileTitle.TextWrapping = TextWrapping.NoWrap;
        fileTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        fileTitle.ToolTip = material.Name;
        content.Children.Add(fileTitle);
        content.Children.Add(Text($"Seite {reference.Page} von {material.Pages.Count}", 12, "Muted"));
        var nav = new WrapPanel { Margin = Space(9, 8) };
        var previous = Button("‹  Zurück", () => OpenSource(reference with { Page = reference.Page - 1 }));
        previous.IsEnabled = reference.Page > 1;
        nav.Children.Add(previous);
        var next = Button("Weiter  ›", () => OpenSource(reference with { Page = reference.Page + 1 }));
        next.IsEnabled = reference.Page < material.Pages.Count;
        next.Margin = new Thickness(6, 0, 0, 0);
        nav.Children.Add(next);
        content.Children.Add(nav);
        var image = new Image { Stretch = Stretch.Uniform, MaxHeight = 420, Name = "OriginalPageImage" };
        image.Loaded += async (_, _) =>
        {
            try { image.Source = await RenderPdfPage(store.PdfPath(material.Id), reference.Page); }
            catch { image.Visibility = Visibility.Collapsed; }
        };
        AutomationProperties.SetName(image, $"Originalseite {reference.Page}");
        content.Children.Add(image);
        var expand = Button("Seite gross öffnen", () =>
        {
            var full = new Image { Stretch = Stretch.Uniform };
            var panel = Stack(12);
            panel.Children.Add(full);
            var dialog = Dialog($"Seite {reference.Page} · {material.Name}", Scroll(panel), 780);
            dialog.MaxHeight = Math.Min(SystemParameters.WorkArea.Height - 60, 960);
            full.Loaded += async (_, _) =>
            {
                try { full.Source = await RenderPdfPage(store.PdfPath(material.Id), reference.Page); }
                catch { panel.Children.Add(Text("Die Originalseite konnte nicht gerendert werden.", 14, "Error")); }
            };
            dialog.ShowDialog();
        });
        expand.Margin = Space(8, 8);
        content.Children.Add(expand);
        var box = Field("Extrahierter Text der Quellenseite", material.Pages[reference.Page - 1], 0);
        box.TextWrapping = TextWrapping.Wrap;
        box.AcceptsReturn = true;
        box.IsReadOnly = true;
        box.ContextMenu = null;
        box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        box.MaxHeight = 310;
        if (box.Text.Length == 0) box.Text = "Für diese Seite konnte kein Text extrahiert werden.";
        content.Children.Add(box);
        var capture = Button("Markierung als Lernziel übernehmen", () =>
        {
            if (Busy) return;
            var selection = box.SelectedText.Trim();
            if (selection.Length is < 5 or > 900)
            {
                Say("Markiere zuerst den genauen Wortlaut eines Lernziels im extrahierten Text.", true);
                return;
            }
            if (item.Goals.Any(g => g.MaterialId == material.Id && g.Page == reference.Page && g.Text == selection))
            {
                Say("Dieses Lernziel ist bereits vorhanden.");
                return;
            }
            var added = new StudyGoal(Guid.NewGuid(), material.Id, reference.Page, selection);
            item.Goals.Add(added);
            if (Save()) { Render(); Say("Lernziel mit Quellenseite gespeichert."); }
            else item.Goals.Remove(added);
        });
        capture.Margin = Space(9);
        capture.IsEnabled = material.Pages[reference.Page - 1].Length != 0;
        content.Children.Add(capture);
        return Scroll(content);
    }

    internal static async Task<BitmapImage> RenderPdfPage(string path, int number)
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        var pdf = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
        using var page = pdf.GetPage((uint)(number - 1));
        using var stream = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(stream, new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = 960 });
        stream.Seek(0);
        using var source = stream.AsStreamForRead();
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = source;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private UIElement Meta(Workspace item)
    {
        var content = Stack(15);
        content.Children.Add(Text($"{item.Materials.Count} PDFs · {item.Goals.Count} Lernziele", 12, "Muted"));
        var notes = Field("Notizen zur Arbeitsunterlage", item.Notes, 6_000);
        notes.AcceptsReturn = true;
        notes.TextWrapping = TextWrapping.Wrap;
        notes.MinHeight = 80;
        notes.MaxHeight = 180;
        notes.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        notes.Margin = Space(7, 5);
        content.Children.Add(notes);
        content.Children.Add(Button("Notizen speichern", () =>
        {
            if (Busy) return;
            var before = item.Notes;
            item.Notes = notes.Text;
            if (Save()) Say("Notizen zur Arbeitsunterlage gespeichert.");
            else item.Notes = before;
        }));
        var reset = Button("Lernziele neu aus PDFs lesen", () =>
        {
            if (Busy) return;
            var fresh = item.Materials.SelectMany(Documents.ExtractGoals)
                .Where(candidate => !item.Goals.Any(g => g.MaterialId == candidate.MaterialId &&
                    g.Page == candidate.Page && g.Text == candidate.Text)).ToList();
            item.Goals.AddRange(fresh);
            if (Save()) { Render(); Say($"{fresh.Count} zusätzliche quellenbelegte Lernziele gefunden."); }
            else item.Goals.RemoveAll(fresh.Contains);
        });
        reset.Margin = Space(7, 18);
        content.Children.Add(reset);
        content.Children.Add(Text("Meta-Chat", 14, strong: true));
        content.Children.Add(Text("Besprich die Arbeitsunterlage. Übernimm Änderungen bewusst in deine Notizen.", 12, "Secondary"));
        foreach (var message in item.Meta) AppendMessage(content, item, message, compact: true);
        metaTimeline = new StackPanel();
        content.Children.Add(metaTimeline);
        var composer = Field("Frage zur Arbeitsunterlage", maxLength: 5_000);
        composer.Margin = Space(9, 6);
        composer.AcceptsReturn = true;
        composer.TextWrapping = TextWrapping.Wrap;
        composer.MinHeight = 45;
        composer.MaxHeight = 140;
        content.Children.Add(composer);
        content.Children.Add(Button("Meta-Chat senden", () => Send(meta: true, entered: composer.Text), "PrimaryButton"));
        return Scroll(content);
    }

    private Window Dialog(string title, UIElement content, double width = 425, Window? owner = null)
    {
        var window = new Window
        {
            Owner = owner ?? this, Title = title, Width = width, SizeToContent = SizeToContent.Height,
            MaxHeight = Math.Min(750, SystemParameters.WorkArea.Height - 40), Content = content,
            Background = Colour("Main"), Foreground = Colour("Text"), FontFamily = FontFamily, FontSize = 13,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false
        };
        window.SourceInitialized += (_, _) => SetDarkCaption(window);
        return window;
    }

    private string? Prompt(string title, string label, string initial, string action, int max, Window? owner = null)
    {
        var content = Stack(18);
        var field = Field(label, initial, max);
        AddSetting(content, label, field);
        var window = Dialog(title, content, owner: owner);
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = Space(13) };
        var cancel = Button("Abbrechen", () => window.DialogResult = false);
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(0, 0, 8, 0);
        toolbar.Children.Add(cancel);
        var confirm = Button(action, () => { if (!string.IsNullOrWhiteSpace(field.Text)) window.DialogResult = true; }, "PrimaryButton");
        confirm.IsDefault = true;
        toolbar.Children.Add(confirm);
        content.Children.Add(toolbar);
        window.Loaded += (_, _) => { field.Focus(); field.SelectAll(); };
        return window.ShowDialog() == true ? field.Text.Trim() : null;
    }

    private void Search()
    {
        if (Busy) return;
        var content = Stack(15);
        var field = Field("Schnellsuche");
        content.Children.Add(field);
        var results = Stack();
        content.Children.Add(new ScrollViewer { Content = results, MaxHeight = 430, Margin = Space(9) });
        var window = Dialog("Schnellsuche", content, 620);
        void Add(string title, Action callback) => AddNav(results, title, () => { window.Close(); callback(); }, false);
        void Update()
        {
            results.Children.Clear();
            var query = field.Text.Trim();
            bool Match(string value) => value.Contains(query, StringComparison.OrdinalIgnoreCase);
            if (query.Length == 0 || Match("Arbeitsbereich erstellen")) Add("Arbeitsbereich erstellen", CreateWorkspace);
            if (query.Length == 0 || Match("Einstellungen")) Add("Einstellungen", () => Navigate("Einstellungen"));
            foreach (var item in store.Data.Workspaces.Where(w => Match(w.Name)).Take(8))
                Add("Arbeitsbereich · " + item.Name, () => SelectWorkspace(item));
            if (workspace is { } current && query.Length >= 2)
            {
                foreach (var found in current.Goals.Where(g => Match(g.Text)).Take(5))
                    Add("Lernziel · " + found.Text, () => { goal = found; Navigate("Lernziele"); OpenSource(new(found.MaterialId, found.Page)); });
                foreach (var found in current.Chats.Where(c => Match(c.Title) || c.Messages.Any(m => Match(m.Text))).Take(5))
                    Add("Chat · " + found.Title, () => SelectChat(found));
                foreach (var material in current.Materials)
                {
                    foreach (var found in material.Pages.Select((text, index) => (text, index)).Where(p => Match(p.text)).Take(4))
                        Add($"PDF · {material.Name} · S. {found.index + 1}", () => OpenSource(new(material.Id, found.index + 1)));
                    if (results.Children.Count >= 24) break;
                }
            }
            if (results.Children.Count == 0) results.Children.Add(Text("Keine Treffer.", 13, "Muted"));
        }
        field.TextChanged += (_, _) => Update();
        window.Loaded += (_, _) => field.Focus();
        window.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape) window.Close();
            if (args.Key == Key.Down && field.IsFocused && results.Children.OfType<Button>().FirstOrDefault() is { } first)
            { first.Focus(); args.Handled = true; }
        };
        Update();
        window.ShowDialog();
    }
}
