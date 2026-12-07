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

namespace JustForYou;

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
        var content = Column("Library", "Open study material or create a workspace for your course.");
        AddRow(content, "Your course materials", "A workspace keeps your PDFs, objectives, and conversations together.", "Create workspace", CreateWorkspace);
        AddRow(content, "Local backup", "Restore an exported workspace as a separate copy.", "Open ZIP", RestoreWorkspace);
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
            reading.Children.Add(Text("What would you like to study?", 20, strong: true));
            var hint = Text(item.Goals.Count == 0 ? "Ask a question or import a PDF." : "Objectives from your material", 13, "Muted");
            hint.Margin = Space(8, 16);
            reading.Children.Add(hint);
            foreach (var target in item.Goals.Take(3))
            {
                var file = item.Materials.FirstOrDefault(m => m.Id == target.MaterialId);
                if (file is null) continue;
                AddRow(reading, target.Text.ReplaceLineEndings(" "), $"Page {target.Page}  ·  {file.Name}", "Practise", () =>
                {
                    goal = target;
                    Render();
                    PutInComposer("Ask me a question about this learning objective.");
                });
            }
            if (item.Goals.Count == 0)
                AddRow(reading, "Materials", "Read PDFs on your PC and add learning objectives.", "Import PDF", () => Import(item));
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
            AutomationProperties.SetName(remove, "Clear selected objective");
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
        AutomationProperties.SetName(attach, "Attach PDF");
        attach.ToolTip = "Attach PDF";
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
        send.ToolTip = "Send · Ctrl+Enter";
        AutomationProperties.SetName(send, "Send message");
        DockPanel.SetDock(send, Dock.Right);
        controls.Children.Add(send);
        if (goal is not null)
        {
            var assess = Button("Assess", () => Send(assess: true));
            DockPanel.SetDock(assess, Dock.Right);
            controls.Children.Add(assess);
        }
        var editor = Field("Message the tutor", draft, 10_000);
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
        var placeholder = Text("Ask about your material…", 13, "Muted");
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
        if (message.Role is "You" or "Du")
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
            var heading = Text(message.Sources.Count == 1 ? "Source from your material" : "Sources from your materials", 12, "Muted");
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
                label.Children.Add(Text($"PDF    /    Page {link.Page}", 11, "Muted"));
                var fileName = Text(source.Name, 13);
                fileName.TextTrimming = TextTrimming.CharacterEllipsis;
                fileName.TextWrapping = TextWrapping.NoWrap;
                label.Children.Add(fileName);
                button.Content = label;
                AutomationProperties.SetName(button, $"{source.Name}, Page {link.Page}");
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
        AutomationProperties.SetName(viewer, "Message from " + (message.Role == "Du" ? "You" : message.Role));
        return viewer;
    }

    private UIElement Materials(Workspace item)
    {
        var content = Column("Materials", "This workspace stores the original PDFs and extracted text.");
        var actions = new WrapPanel { Margin = Space(0, 20) };
        actions.Children.Add(Button("Import PDFs", () => Import(item), "PrimaryButton"));
        var search = Button("Search text", Search);
        search.Margin = new Thickness(8, 0, 0, 0);
        actions.Children.Add(search);
        content.Children.Add(actions);
        if (item.Materials.Count == 0)
            content.Children.Add(Text("No PDFs in this workspace yet.", 14, "Secondary"));
        foreach (var material in item.Materials)
        {
            AddRow(content, "▤  " + material.Name, $"{material.Pages.Count} pages · {material.Pages.Count(s => s.Length > 0)} with text",
                "Open", () => OpenSource(new SourceRef(material.Id, 1)));
        }
        return Scroll(content);
    }

    private UIElement Goals(Workspace item)
    {
        var content = Column("Learning objectives", "Each objective links to its original page. Choose one to practise with the tutor.");
        if (item.Goals.Count == 0)
            content.Children.Add(Text("No objectives yet. Import a PDF with learning objectives or select an objective in the source preview.", 14, "Secondary"));
        foreach (var current in item.Goals)
        {
            var material = item.Materials.FirstOrDefault(m => m.Id == current.MaterialId);
            if (material is null) continue;
            AddRow(content, current.Text, $"{material.Name} · Page {current.Page}", "Practise", () =>
            {
                goal = current;
                Navigate("Study chat");
                composer?.Focus();
            }, "Source", () => OpenSource(new SourceRef(current.MaterialId, current.Page)));
        }
        return Scroll(content);
    }

    private UIElement Progress(Workspace item)
    {
        var content = Column("Progress", "Progress is based on saved answers. You can correct AI assessments.");
        AddRow(content, "Exam date", item.Exam is { } exam ? exam.ToString("yyyy-MM-dd") : "No exam date set",
            "Edit date", () =>
            {
                var value = Prompt("Exam date", "Enter YYYY-MM-DD or type clear",
                    item.Exam?.ToString("yyyy-MM-dd") ?? "", "Save", 15);
                if (value is null) return;
                var previous = item.Exam;
                if (value.Equals("clear", StringComparison.OrdinalIgnoreCase)) item.Exam = null;
                else if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    item.Exam = date;
                else { Say("Enter the date in YYYY-MM-DD format.", true); return; }
                if (Save()) Render(); else item.Exam = previous;
            });
        if (item.Goals.Count == 0)
            content.Children.Add(Text("Learning objectives will appear here once you add them.", 14, "Secondary"));
        foreach (var current in item.Goals)
        {
            var entries = item.Evidence.Where(e => e.GoalId == current.Id).OrderByDescending(e => e.Created).ToArray();
            var mark = entries.Length < 3 ? "Not enough evidence yet" :
                entries.Take(5).Average(e => e.Score) switch
                {
                    < 1.3 => "Review the basics", < 2.3 => "Understanding is developing", _ => "Understanding demonstrated"
                };
            AddRow(content, current.Text, $"{mark} · {entries.Length} saved reviews", "Review history",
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
        var content = Column("Review", "Practise using your original learning objectives. Self-assessments work offline and are saved to your progress.");
        if (item.Goals.Count == 0)
        {
            content.Children.Add(Text("Import a PDF with learning objectives first.", 14, "Secondary"));
            return Scroll(content);
        }
        var ranked = item.Goals.Select(target => (Goal: target,
                Last: item.Evidence.Where(evidence => evidence.GoalId == target.Id)
                    .OrderByDescending(evidence => evidence.Created).FirstOrDefault()))
            .OrderBy(entry => entry.Last is not null)
            .ThenBy(entry => entry.Last?.Created.AddDays(entry.Last.Score switch { 0 => 1, 1 => 2, 2 => 4, _ => 7 }));
        foreach (var (target, last) in ranked)
        {
            AddRow(content, target.Text, last is null ? "Not practised yet" :
                $"Last reviewed {last.Created:yyyy-MM-dd} · {last.Score}/3", "Practise offline",
                () => LocalPractice(item, target));
        }
        return Scroll(content);
    }

    private void LocalPractice(Workspace item, StudyGoal target)
    {
        var panel = Column("Explain from memory", target.Text);
        var answer = Field("Your answer", maxLength: 10_000);
        answer.MinHeight = 92;
        answer.MaxHeight = 170;
        answer.AcceptsReturn = true;
        answer.TextWrapping = TextWrapping.Wrap;
        answer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        panel.Children.Add(answer);
        var dialog = Dialog("Offline review", Scroll(panel), 640);
        var reveal = Button("Compare with sources", () =>
        {
            if (string.IsNullOrWhiteSpace(answer.Text))
            {
                answer.Focus();
                return;
            }
            answer.IsReadOnly = true;
            if (panel.Children.Count > 4) return;
            var snippets = Documents.FindSources(item, target.Text, target);
            panel.Children.Add(Text("Sources and self-assessment", 15, strong: true));
            foreach (var snippet in snippets.Take(2))
            {
                var quote = Text($"{snippet.Name} · p. {snippet.Source.Page}\n\n{snippet.Excerpt}", 13, "Secondary");
                quote.Margin = Space(8, 7);
                panel.Children.Add(quote);
            }
            var options = new WrapPanel { Margin = Space(9) };
            foreach (var (score, label) in new[] { (0, "Needs work"), (1, "Partly understood"), (2, "Explained well"), (3, "Applied confidently") })
            {
                var option = Button(label, () =>
                {
                    var proof = new Evidence(target.Id, answer.Text.Trim(), score, "Self-assessment: " + label, DateTimeOffset.Now, true);
                    item.Evidence.Add(proof);
                    if (Save()) { dialog.Close(); Render(); Say("Self-assessment saved to your progress."); }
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
            content.Children.Add(Text("There are no reviewed answers for this objective yet.", 13, "Secondary"));
        var window = Dialog("Saved reviews", Scroll(content), 620);
        foreach (var entry in entries)
        {
            AddRow(content, entry.Feedback,
                $"{entry.Created:yyyy-MM-dd HH:mm} · {entry.Score}/3 · {(entry.SelfRated ? "Self-assessment" : "AI assessment")}\nAnswer: {entry.Answer}", "Edit score", () =>
                {
                    var value = Prompt("Edit assessment", "New score from 0 to 3", entry.Score.ToString(), "Save", 1, window);
                    if (value is null) return;
                    if (!int.TryParse(value, out var score) || score is < 0 or > 3)
                    {
                        MessageBox.Show(window, "Enter a whole number from 0 to 3.", "Assessment");
                        return;
                    }
                    var index = item.Evidence.IndexOf(entry);
                    item.Evidence[index] = entry with { Score = score, Feedback = "Adjusted manually. " + entry.Feedback };
                    if (Save()) { window.Close(); Render(); }
                    else item.Evidence[index] = entry;
                });
        }
        window.ShowDialog();
    }

    private UIElement Settings()
    {
        var settings = store.Data.Api;
        var content = Column("Connection and sharing", "");
        var connection = Text("OpenAI connection", 14, strong: true);
        connection.Margin = Space(18,7);
        content.Children.Add(connection);
        string keyStatus;
        try { keyStatus = CredentialVault.Read() is null ? "No API key saved" : "A key is saved in Windows Credential Manager"; }
        catch (Exception) { keyStatus = "Windows Credential Manager is currently unavailable"; }
        var key = new PasswordBox { MinHeight = 34, MaxLength = 480 };
        AutomationProperties.SetName(key, "OpenAI API key");
        SettingRow(content, "API key", key);
        content.Children.Add(Text(keyStatus, 12, "Muted"));
        var model = Field("OpenAI model ID", settings.Model, 100);
        var budget = Field("Monthly budget in USD", Number(settings.Budget), 14);
        var input = Field("Input price in USD per million tokens", Number(settings.InputPrice), 14);
        var output = Field("Output price in USD per million tokens", Number(settings.OutputPrice), 14);
        SettingRow(content, "Model ID", model);
        var limits = Text("Spending controls", 14, strong: true);
        limits.Margin = Space(18,7);
        content.Children.Add(limits);
        SettingRow(content, "Monthly budget in USD", budget);
        SettingRow(content, "Input in USD per million tokens", input);
        SettingRow(content, "Output in USD per million tokens", output);
        var usage = Text($"Estimated usage and pending reservations this month · {api.Used:0.0000} USD", 12, "Muted");
        usage.Margin = Space(10, 5);
        content.Children.Add(usage);
        content.Children.Add(Text("Use the current standard prices for your model. The local cap applies to requests from this installation.", 12, "Secondary"));
        var shareSources = new CheckBox
        {
            IsChecked = settings.ShareSources,
            Content = "Allow the tutor to search this workspace and send PDF excerpts to OpenAI"
        };
        var shareHistory = new CheckBox { IsChecked = settings.ShareHistory, Content = "Include recent messages for context" };
        var privacy = Text("Data sharing", 14, strong: true);
        privacy.Margin = Space(16,4);
        content.Children.Add(privacy);
        content.Children.Add(shareSources);
        content.Children.Add(shareHistory);
        var actions = new WrapPanel { Margin = Space(8, 18) };
        actions.Children.Add(Button("Save", () =>
        {
            if (Busy) return;
            if (string.IsNullOrWhiteSpace(model.Text) || !ParseNumber(budget.Text, out var limit) ||
                !ParseNumber(input.Text, out var inPrice) || !ParseNumber(output.Text, out var outPrice))
            {
                Say("Enter a model ID and valid non-negative amounts in USD.", true);
                return;
            }
            if (key.Password.Any(char.IsWhiteSpace))
            {
                Say("The API key cannot contain spaces or line breaks.", true);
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
                if (Save()) { Render(); Say("Settings saved."); }
                else store.Data.Api = settings;
            }
            catch (Exception error) { Say(error.Message, true); }
        }, "PrimaryButton"));
        var remove = Button("Remove API key", () =>
        {
            if (Busy) return;
            try { CredentialVault.Delete(); Render(); Say("API key removed."); }
            catch (Exception error) { Say(error.Message, true); }
        });
        remove.Margin = new Thickness(8, 0, 0, 0);
        actions.Children.Add(remove);
        content.Children.Add(actions);
        AddRow(content, "Local backups", "Restore a ZIP file as a separate workspace",
            "Restore ZIP", RestoreWorkspace);
        if (workspace is { } item)
        {
            AddRow(content, item.Name, "Data and original PDFs in this workspace", "Export ZIP",
                () => ExportWorkspace(item), "Delete workspace", () => DeleteWorkspace(item));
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
            InspectorTitle.Text = "Source preview";
            InspectorHost.Content = Source(item, reference);
        }
        else if (showMeta)
        {
            InspectorTitle.Text = "Study notes";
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
        content.Children.Add(Text($"Page {reference.Page} of {material.Pages.Count}", 12, "Muted"));
        var nav = new WrapPanel { Margin = Space(9, 8) };
        var previous = Button("‹ Previous", () => OpenSource(reference with { Page = reference.Page - 1 }));
        previous.IsEnabled = reference.Page > 1;
        nav.Children.Add(previous);
        var next = Button("Next ›", () => OpenSource(reference with { Page = reference.Page + 1 }));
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
        AutomationProperties.SetName(image, $"Original page {reference.Page}");
        content.Children.Add(image);
        var expand = Button("Open full page", () =>
        {
            var full = new Image { Stretch = Stretch.Uniform };
            var panel = Stack(12);
            panel.Children.Add(full);
            var dialog = Dialog($"Page {reference.Page} · {material.Name}", Scroll(panel), 780);
            dialog.MaxHeight = Math.Min(SystemParameters.WorkArea.Height - 60, 960);
            full.Loaded += async (_, _) =>
            {
                try { full.Source = await RenderPdfPage(store.PdfPath(material.Id), reference.Page); }
                catch { panel.Children.Add(Text("Could not render the original page.", 14, "Error")); }
            };
            dialog.ShowDialog();
        });
        expand.Margin = Space(8, 8);
        content.Children.Add(expand);
        var box = Field("Extracted text from the source page", material.Pages[reference.Page - 1], 0);
        box.TextWrapping = TextWrapping.Wrap;
        box.AcceptsReturn = true;
        box.IsReadOnly = true;
        box.ContextMenu = null;
        box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        box.MaxHeight = 310;
        if (box.Text.Length == 0) box.Text = "No text could be extracted from this page.";
        content.Children.Add(box);
        var capture = Button("Add selection as a learning objective", () =>
        {
            if (Busy) return;
            var selection = box.SelectedText.Trim();
            if (selection.Length is < 5 or > 900)
            {
                Say("Select the exact wording of an objective in the extracted text first.", true);
                return;
            }
            if (item.Goals.Any(g => g.MaterialId == material.Id && g.Page == reference.Page && g.Text == selection))
            {
                Say("This learning objective already exists.");
                return;
            }
            var added = new StudyGoal(Guid.NewGuid(), material.Id, reference.Page, selection);
            item.Goals.Add(added);
            if (Save()) { Render(); Say("Learning objective saved with its source page."); }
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
        content.Children.Add(Text($"{item.Materials.Count} PDFs · {item.Goals.Count} Learning objectives", 12, "Muted"));
        var notes = Field("Notes on your study material", item.Notes, 6_000);
        notes.AcceptsReturn = true;
        notes.TextWrapping = TextWrapping.Wrap;
        notes.MinHeight = 80;
        notes.MaxHeight = 180;
        notes.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        notes.Margin = Space(7, 5);
        content.Children.Add(notes);
        content.Children.Add(Button("Save notes", () =>
        {
            if (Busy) return;
            var before = item.Notes;
            item.Notes = notes.Text;
            if (Save()) Say("Study notes saved.");
            else item.Notes = before;
        }));
        var reset = Button("Scan PDFs again for objectives", () =>
        {
            if (Busy) return;
            var fresh = item.Materials.SelectMany(Documents.ExtractGoals)
                .Where(candidate => !item.Goals.Any(g => g.MaterialId == candidate.MaterialId &&
                    g.Page == candidate.Page && g.Text == candidate.Text)).ToList();
            item.Goals.AddRange(fresh);
            if (Save()) { Render(); Say($"{fresh.Count} additional source-linked objectives found."); }
            else item.Goals.RemoveAll(fresh.Contains);
        });
        reset.Margin = Space(7, 18);
        content.Children.Add(reset);
        content.Children.Add(Text("Notes chat", 14, strong: true));
        content.Children.Add(Text("Discuss your study material and save the changes you want to keep.", 12, "Secondary"));
        foreach (var message in item.Meta) AppendMessage(content, item, message, compact: true);
        metaTimeline = new StackPanel();
        content.Children.Add(metaTimeline);
        var composer = Field("Question about the study notes", maxLength: 5_000);
        composer.Margin = Space(9, 6);
        composer.AcceptsReturn = true;
        composer.TextWrapping = TextWrapping.Wrap;
        composer.MinHeight = 45;
        composer.MaxHeight = 140;
        content.Children.Add(composer);
        content.Children.Add(Button("Send to notes chat", () => Send(meta: true, entered: composer.Text), "PrimaryButton"));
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
        var cancel = Button("Cancel", () => window.DialogResult = false);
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
        var field = Field("Quick search");
        content.Children.Add(field);
        var results = Stack();
        content.Children.Add(new ScrollViewer { Content = results, MaxHeight = 430, Margin = Space(9) });
        var window = Dialog("Quick search", content, 620);
        void Add(string title, Action callback) => AddNav(results, title, () => { window.Close(); callback(); }, false);
        void Update()
        {
            results.Children.Clear();
            var query = field.Text.Trim();
            bool Match(string value) => value.Contains(query, StringComparison.OrdinalIgnoreCase);
            if (query.Length == 0 || Match("Create workspace")) Add("Create workspace", CreateWorkspace);
            if (query.Length == 0 || Match("Settings")) Add("Settings", () => Navigate("Settings"));
            foreach (var item in store.Data.Workspaces.Where(w => Match(w.Name)).Take(8))
                Add("Workspace · " + item.Name, () => SelectWorkspace(item));
            if (workspace is { } current && query.Length >= 2)
            {
                foreach (var found in current.Goals.Where(g => Match(g.Text)).Take(5))
                    Add("Objective · " + found.Text, () => { goal = found; Navigate("Learning objectives"); OpenSource(new(found.MaterialId, found.Page)); });
                foreach (var found in current.Chats.Where(c => Match(c.Title) || c.Messages.Any(m => Match(m.Text))).Take(5))
                    Add("Chat · " + found.Title, () => SelectChat(found));
                foreach (var material in current.Materials)
                {
                    foreach (var found in material.Pages.Select((text, index) => (text, index)).Where(p => Match(p.text)).Take(4))
                        Add($"PDF · {material.Name} · p. {found.index + 1}", () => OpenSource(new(material.Id, found.index + 1)));
                    if (results.Children.Count >= 24) break;
                }
            }
            if (results.Children.Count == 0) results.Children.Add(Text("No results.", 13, "Muted"));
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
