using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace NurFurDich;

public partial class MainWindow
{
    private const string ChatKeyboardHint = "Enter: senden · Ctrl+Enter: Zeilenumbruch";
    private Button? homeFocus;

    private StackPanel Stack(double margin = 0) => new() { Margin = new Thickness(margin) };
    private ScrollViewer Scroll(UIElement content) => new() { Content = content };
    private StackPanel Column(string title, string detail)
    {
        var column = new StackPanel { Margin = new Thickness(32, 30, 32, 32), MaxWidth = 760 };
        var heading = Text(title, 25, strong: true);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        column.Children.Add(heading);
        if (!string.IsNullOrEmpty(detail))
        {
            var subtitle = Text(detail, 14, "Secondary");
            subtitle.Margin = Space(6, 20);
            column.Children.Add(subtitle);
        }
        return column;
    }

    private UIElement WorkspaceHome()
    {
        homeFocus = null;
        var content = new StackPanel { Margin = new Thickness(30, 27, 16, 22), MaxWidth = 1320 };
        var header = new DockPanel { Margin = new Thickness(0, 0, 14, 19) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var create = Button("Create workspace", CreateWorkspace, "PrimaryButton");
        var restore = Button("Restore from ZIP", RestoreWorkspace);
        restore.MinHeight = 36;
        restore.Margin = new Thickness(0, 0, 8, 0);
        actions.Children.Add(restore);
        actions.Children.Add(create);
        DockPanel.SetDock(actions, Dock.Right);
        header.Children.Add(actions);
        var title = Text("Workspaces", 30, strong: true);
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        title.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(title);
        content.Children.Add(header);

        if (store.Data.Workspaces.Count == 0)
        {
            homeFocus = create;
            var empty = Stack(20);
            empty.Children.Add(Text("No workspaces yet", 19, strong: true));
            var hint = Text("Create a workspace to keep a course’s PDFs, notes and conversations together.", 14, "Secondary");
            hint.Margin = Space(5);
            empty.Children.Add(hint);
            content.Children.Add(new Border
            {
                Background = Colour("Sidebar"), BorderBrush = Colour("Line"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 14, 0), Child = empty
            });
            return Scroll(content);
        }

        var cards = new WrapPanel { ItemWidth = 218, ItemHeight = 218 };
        KeyboardNavigation.SetDirectionalNavigation(cards, KeyboardNavigationMode.Contained);
        cards.SizeChanged += (_, args) =>
        {
            double width = args.NewSize.Width;
            if (width <= 0) return;
            int columns = Math.Clamp((int)(width / 235), 1, 5);
            double edge = Math.Min(270, Math.Floor(width / columns));
            if (cards.ItemWidth == edge) return;
            cards.ItemWidth = cards.ItemHeight = edge;
        };
        foreach (var item in store.Data.Workspaces)
        {
            var card = WorkspaceCard(item);
            cards.Children.Add(card);
            if (homeFocus is null || item == workspace) homeFocus = card;
        }
        content.Children.Add(cards);
        return Scroll(content);
    }

    private Button WorkspaceCard(Workspace item)
    {
        var button = Button(item.Name, () => SelectWorkspace(item), "WorkspaceCard");
        button.ToolTip = item.Name;
        AutomationProperties.SetName(button, item.Name);
        var pdfCount = item.Materials.Count;
        var chatCount = item.Chats.Count;
        var counts = $"{pdfCount} {(pdfCount == 1 ? "PDF" : "PDFs")} · {chatCount} {(chatCount == 1 ? "chat" : "chats")}";
        AutomationProperties.SetHelpText(button, counts);

        var tile = new DockPanel();
        var icon = Glyph("\uE8B7", "Muted", 20);
        icon.Margin = new Thickness(16, 16, 16, 0);
        DockPanel.SetDock(icon, Dock.Top);
        tile.Children.Add(icon);

        var labels = Stack(15);
        labels.VerticalAlignment = VerticalAlignment.Bottom;
        var title = Text(item.Name, 17, strong: true);
        title.LineHeight = 23;
        title.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        labels.Children.Add(title);
        var metadata = Text(counts, 12, "Secondary");
        metadata.Margin = Space(5);
        labels.Children.Add(metadata);
        tile.Children.Add(labels);
        button.Content = tile;
        return button;
    }

    private UIElement Chat(Workspace item)
    {
        var shell = new Grid();
        shell.RowDefinitions.Add(new RowDefinition());
        shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var reading = new StackPanel { Margin = new Thickness(28, 28, 28, 12), MaxWidth = 700 };
        var timeline = Scroll(reading);
        var scrollMotion = new ChatScrollMotion(timeline);
        chatTimeline = reading;
        chatScroll = scrollMotion;
        shell.Children.Add(timeline);
        if (chat is null || chat.Messages.Count == 0)
        {
            var welcome = new StackPanel { Margin = new Thickness(30), MaxWidth = 580 };
            welcome.VerticalAlignment = VerticalAlignment.Center;
            welcome.Children.Add(Text("Neuer Lernchat", 24, strong: true));
            var starters = new WrapPanel { Margin = Space(12) };
            if (item.Materials.Count == 0)
                starters.Children.Add(Button("PDF hinzufügen", () => Import(item), "PrimaryButton"));
            else
            {
                foreach (var (label, prompt) in new[]
                {
                    ("Unterlagen zusammenfassen", "Fasse die wichtigsten Punkte aus meinen Unterlagen zusammen."),
                    ("Mit Fragen üben", "Frag mich zu meinen Unterlagen ab. Stell jeweils eine Frage und warte auf meine Antwort.")
                })
                {
                    var starter = Button(label, () => PutInComposer(prompt));
                    starter.Margin = new Thickness(0, 0, 6, 6);
                    starters.Children.Add(starter);
                }
            }
            welcome.Children.Add(starters);
            shell.Children.Add(welcome);
            reading.LayoutUpdated += (_, _) => welcome.Visibility =
                reading.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            foreach (var message in chat.Messages)
                AppendMessage(reading, item, message);
            timeline.Loaded += (_, _) => scrollMotion.ScrollToEnd();
        }

        var composerArea = new StackPanel { MaxWidth = 700, Margin = new Thickness(24, 8, 24, 10) };
        Grid.SetRow(composerArea, 1);
        shell.Children.Add(composerArea);
        var inputRow = new DockPanel();
        var frame = new Border { Style = StyleFor("ComposerFrame"), Child = inputRow };
        composerArea.Children.Add(frame);
        var inputArea = new Grid();
        var editor = Field("Nachricht an den Tutor", draft, 10_000);
        var attach = IconAction("\uE723", "PDF anhängen", () => Import(item));
        attach.VerticalAlignment = VerticalAlignment.Bottom;
        inputRow.Children.Add(attach);
        var apiSettings = store.Data.Api;
        var modelName = apiSettings.UseChatGptPlan ?
            (string.IsNullOrEmpty(apiSettings.ChatGptModel) ? "ChatGPT" : apiSettings.ChatGptModel) : apiSettings.Model;
        var send = IconAction("\uE724", "Nachricht senden", async () => await Send(editor), "SendButton");
        send.VerticalAlignment = VerticalAlignment.Bottom;
        send.IsEnabled = !string.IsNullOrWhiteSpace(draft);
        send.ToolTip = ChatKeyboardHint + $"\nBis zu {OpenAi.HistoryLimit} frühere Nachrichten aus diesem Chat werden an OpenAI mitgesendet.";
        DockPanel.SetDock(send, Dock.Right);
        inputRow.Children.Add(send);
        inputRow.Children.Add(inputArea);
        var model = Button(modelName + "  ›", () =>
        {
            settingsSection = 0;
            Navigate("Settings");
        }, "NavButton");
        model.HorizontalAlignment = HorizontalAlignment.Left;
        model.Margin = new Thickness(3, 2, 0, 0);
        model.MinHeight = 26;
        model.Padding = new Thickness(5, 2, 5, 2);
        model.FontSize = 11;
        model.Content = Text(modelName + "  ›", 11, "Secondary");
        ((TextBlock)model.Content).TextWrapping = TextWrapping.NoWrap;
        ((TextBlock)model.Content).TextTrimming = TextTrimming.CharacterEllipsis;
        model.ToolTip = "Modelleinstellungen öffnen · " + modelName;
        AutomationProperties.SetName(model, "Modelleinstellungen öffnen");
        composerArea.Children.Add(model);
        composer = editor;
        editor.AcceptsReturn = true;
        editor.TextWrapping = TextWrapping.Wrap;
        editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        editor.MinHeight = 36;
        editor.MaxHeight = 125;
        editor.FontSize = 15;
        editor.Padding = new Thickness(7, 7, 7, 5);
        editor.Background = Brushes.Transparent;
        editor.BorderThickness = new Thickness(0);

        inputArea.Children.Add(editor);
        var placeholder = Text("Frag etwas zu deinen Unterlagen …", 15, "Muted");
        placeholder.IsHitTestVisible = false;
        placeholder.VerticalAlignment = VerticalAlignment.Center;
        placeholder.Margin = new Thickness(6,0,0,0);
        placeholder.Visibility = draft.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        inputArea.Children.Add(placeholder);
        editor.TextChanged += (_, _) =>
        {
            draft = editor.Text;
            send.IsEnabled = !string.IsNullOrWhiteSpace(draft);
            placeholder.Visibility = draft.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        BindChatKeys(editor, async () => await Send(editor));
        return shell;
    }

    private static void BindChatKeys(TextBox editor, Action send)
    {
        AutomationProperties.SetHelpText(editor, ChatKeyboardHint);
        editor.PreviewKeyDown += (_, e) => e.Handled = HandleChatEnter(editor, e.Key, Keyboard.Modifiers, send);
    }

    private static bool HandleChatEnter(TextBox editor, Key key, ModifierKeys modifiers, Action send)
    {
        if (key != Key.Enter) return false;
        if (modifiers == ModifierKeys.None)
        {
            if (!string.IsNullOrWhiteSpace(editor.Text)) send();
            return true;
        }
        if (modifiers != ModifierKeys.Control) return false;

        var lineBreak = Environment.NewLine;
        if (editor.MaxLength == 0 || editor.Text.Length - editor.SelectionLength + lineBreak.Length <= editor.MaxLength)
        {
            var insertion = editor.SelectionStart;
            editor.SelectedText = lineBreak;
            editor.CaretIndex = insertion + lineBreak.Length;
        }
        return true;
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
        if (message.Role is "You" or "Du")
        {
            reading.Children.Add(QuestionBubble(message.Text, compact));
            return;
        }
        var bubble = AnswerPanel(message.Role, compact);
        var answer = CreateAnswer(message.Role, compact);
        answer.Update(message.Text, complete: true, reveal: false);
        bubble.Children.Add(answer.View);
        AddAnswerActions(bubble, item, message, compact);
        reading.Children.Add(bubble);
    }

    private static readonly FontFamily ChatMessageFont = new(new Uri("pack://application:,,,/"),
        "./Fonts/Cantarell/#Cantarell, Segoe UI Variable, Segoe UI");

    private ChatAnswer CreateAnswer(string role, bool compact) =>
        new(role, compact, ChatMessageFont, Colour("Text"), Colour("Surface"), Colour("Muted"));

    private StackPanel AnswerPanel(string role, bool compact)
    {
        var bubble = new StackPanel { Margin = Space(0, compact ? 14 : 22) };
        var headingRow = new DockPanel { Margin = Space(0, 7) };
        var tutorIcon = Glyph("\uE8F1", "Primary");
        tutorIcon.Margin = new Thickness(0, 0, 7, 0);
        headingRow.Children.Add(tutorIcon);
        var name = Text(role, 13, "Secondary", true);
        name.VerticalAlignment = VerticalAlignment.Center;
        headingRow.Children.Add(name);
        bubble.Children.Add(headingRow);
        return bubble;
    }

    private void AddAnswerActions(Panel bubble, Workspace item, ChatMessage message, bool compact)
    {
        var copy = IconAction("\uE8C8", "Antwort kopieren", () =>
        {
            try { Clipboard.SetText(message.Text); Say("Antwort kopiert."); }
            catch (System.Runtime.InteropServices.ExternalException) { Say("Die Zwischenablage ist gerade nicht verfügbar.", true); }
        });
        copy.MinHeight = 28;
        if (message.Sources.Count != 0)
        {
            var sources = new WrapPanel();
            var heading = Text(message.Sources.Count == 1 ? "Quelle aus deinen Unterlagen" : "Quellen aus deinen Unterlagen", 12, "Muted");
            heading.Margin = Space(12,5);
            bubble.Children.Add(heading);
            foreach (var link in message.Sources)
            {
                var source = item.Materials.FirstOrDefault(m => m.Id == link.MaterialId);
                if (source is null) continue;
                var button = Button(source.Name, () => OpenSource(link));
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.HorizontalAlignment = HorizontalAlignment.Left;
                button.MaxWidth = compact ? 200 : 355;
                button.Margin = new Thickness(0, 0, 6, 4);
                var card = new DockPanel();
                var icon = Glyph("\uE8A5", "Primary");
                icon.Margin = new Thickness(0, 0, 10, 0);
                card.Children.Add(icon);
                var label = new StackPanel();
                var fileName = Text(source.Name, 13);
                fileName.TextTrimming = TextTrimming.CharacterEllipsis;
                fileName.TextWrapping = TextWrapping.NoWrap;
                label.Children.Add(fileName);
                label.Children.Add(Text($"Seite {link.Page}", 11, "Muted"));
                card.Children.Add(label);
                button.Content = card;
                button.ToolTip = $"{source.Name} · Seite {link.Page}";
                AutomationProperties.SetName(button, $"{source.Name}, Seite {link.Page}");
                sources.Children.Add(button);
            }
            bubble.Children.Add(sources);
        }
        copy.HorizontalAlignment = HorizontalAlignment.Left;
        copy.Margin = Space(5);
        bubble.Children.Add(copy);
    }

    private Border QuestionBubble(string text, bool compact)
    {
        var message = Text(text, compact ? 13 : 15);
        message.FontFamily = ChatMessageFont;
        return new Border
        {
            Padding = new Thickness(14, 10, 14, 10), Background = Colour("AccentSurface"),
            BorderBrush = Colour("AccentBorder"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12, 12, 4, 12), HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(compact ? 0 : 38, 0, 0, 20), MaxWidth = compact ? 230 : 460,
            Child = message
        };
    }

    private async Task AnimateQuestion(Border question, string text, bool compact, Rect launch, CancellationToken cancel)
    {
        UpdateLayout();
        if (!question.IsVisible || question.ActualWidth <= 0 || question.ActualHeight <= 0) return;
        var target = question.TranslatePoint(new Point(0, 0), MessageMotionLayer);
        var startX = launch.X - target.X;
        var startY = launch.Y - target.Y;
        var scale = new ScaleTransform(
            Math.Clamp(launch.Width / question.ActualWidth, 0.85, 1.24),
            Math.Clamp(launch.Height / question.ActualHeight, 0.70, 1.06));
        var travel = new TranslateTransform(startX, startY);
        var transforms = new TransformGroup();
        transforms.Children.Add(scale);
        transforms.Children.Add(travel);

        var moving = QuestionBubble(text, compact);
        moving.Margin = new Thickness(0);
        moving.Width = question.ActualWidth;
        moving.Height = question.ActualHeight;
        moving.RenderTransform = transforms;
        Canvas.SetLeft(moving, target.X);
        Canvas.SetTop(moving, target.Y);
        question.Opacity = 0;
        MessageMotionLayer.Children.Add(moving);

        try
        {
            var duration = TimeSpan.FromMilliseconds(420);
            var overshootX = -Math.Sign(startX) * Math.Min(Math.Abs(startX) * 0.08, 8);
            var overshootY = -Math.Sign(startY) * Math.Min(Math.Abs(startY) * 0.08, 11);
            Settle(travel, TranslateTransform.XProperty, startX, overshootX, -overshootX * 0.24, 0);
            Settle(travel, TranslateTransform.YProperty, startY, overshootY, -overshootY * 0.24, 0);
            Settle(scale, ScaleTransform.ScaleXProperty, scale.ScaleX, 1.045, 0.988, 1);
            Settle(scale, ScaleTransform.ScaleYProperty, scale.ScaleY, 0.953, 1.016, 1);
            if (Colour("Surface") is SolidColorBrush inputFill && moving.Background is SolidColorBrush bubbleFill)
            {
                var fill = new SolidColorBrush(bubbleFill.Color);
                moving.Background = fill;
                fill.BeginAnimation(SolidColorBrush.ColorProperty,
                    new ColorAnimation(inputFill.Color, bubbleFill.Color, TimeSpan.FromMilliseconds(280)));
            }
            await Task.Delay(duration, cancel);

            void Settle(Animatable target, DependencyProperty property, double initial, double peak, double rebound, double end)
            {
                var animation = new DoubleAnimationUsingKeyFrames { Duration = duration, FillBehavior = FillBehavior.HoldEnd };
                animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(initial, KeyTime.FromPercent(0)));
                animation.KeyFrames.Add(new EasingDoubleKeyFrame(peak, KeyTime.FromPercent(0.68),
                    new CubicEase { EasingMode = EasingMode.EaseOut }));
                animation.KeyFrames.Add(new EasingDoubleKeyFrame(rebound, KeyTime.FromPercent(0.85),
                    new QuadraticEase { EasingMode = EasingMode.EaseInOut }));
                animation.KeyFrames.Add(new EasingDoubleKeyFrame(end, KeyTime.FromPercent(1),
                    new QuadraticEase { EasingMode = EasingMode.EaseOut }));
                target.BeginAnimation(property, animation);
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        finally
        {
            MessageMotionLayer.Children.Remove(moving);
            question.Opacity = 1;
        }
    }

    private UIElement Materials(Workspace item)
    {
        var content = Column("Materials", $"{item.Materials.Count} {(item.Materials.Count == 1 ? "PDF" : "PDFs")} in {item.Name}");
        var actions = new DockPanel { Margin = Space(0, 14) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(buttons, Dock.Right);
        actions.Children.Add(buttons);
        var search = Button("Search text", () => Search(materialsOnly: true));
        search.MinHeight = 36;
        search.Margin = new Thickness(8, 0, 6, 0);
        buttons.Children.Add(search);
        buttons.Children.Add(Button("Import PDFs", () => Import(item), "PrimaryButton"));
        var filter = Field("Filter by file name");
        filter.IsEnabled = item.Materials.Count > 0;
        var filterBox = new Grid();
        filterBox.Children.Add(filter);
        var hint = Text("Filter by file name", 13, "Muted");
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.Margin = new Thickness(11, 0, 0, 0);
        hint.IsHitTestVisible = false;
        filterBox.Children.Add(hint);
        actions.Children.Add(filterBox);
        content.Children.Add(actions);
        var list = Stack();
        content.Children.Add(list);
        filter.TextChanged += (_, _) => ShowMaterials();
        ShowMaterials();
        return Scroll(content);

        void ShowMaterials()
        {
            var query = filter.Text.Trim();
            hint.Visibility = filter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            list.Children.Clear();
            foreach (var material in item.Materials
                .Where(material => material.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)))
            {
                var pages = material.Pages.Count;
                var searchable = material.Pages.Count(text => text.Length > 0);
                var entry = Button(material.Name, () => OpenSource(new SourceRef(material.Id, 1)), "NavButton");
                entry.MinHeight = 44;
                entry.ToolTip = material.Name;
                AutomationProperties.SetName(entry, $"Open {material.Name}");
                var details = $"{pages} {(pages == 1 ? "page" : "pages")} · {searchable} with text";
                AutomationProperties.SetHelpText(entry, details);
                var row = new DockPanel();
                var chevron = Glyph("\uE76C", "Muted", 12);
                DockPanel.SetDock(chevron, Dock.Right);
                row.Children.Add(chevron);
                var icon = Glyph("\uE8A5");
                icon.Margin = new Thickness(0, 0, 12, 0);
                row.Children.Add(icon);
                var labels = Stack();
                labels.Children.Add(Text(material.Name, 13, strong: true));
                labels.Children.Add(Text(details, 11, "Muted"));
                row.Children.Add(labels);
                entry.Content = row;
                list.Children.Add(entry);
            }
            if (list.Children.Count == 0)
                list.Children.Add(Text(item.Materials.Count == 0
                    ? "Import a PDF to start your material library."
                    : "No PDFs match this file name.", 14, "Secondary"));
        }
    }

    private void AddRow(StackPanel panel, string title, string detail, string action, Action callback,
        bool destructive = false)
    {
        var row = new DockPanel();
        var button = Button(action, callback, destructive ? "DangerButton" : null);
        button.Margin = new Thickness(12, 0, 0, 0);
        button.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        var words = Stack();
        words.VerticalAlignment = VerticalAlignment.Center;
        words.Children.Add(Text(title, 14, strong: true));
        var caption = Text(detail, 12, "Muted");
        caption.Margin = Space(4);
        words.Children.Add(caption);
        row.Children.Add(words);
        panel.Children.Add(new Border
        {
            BorderBrush = Colour("Line"), BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 12, 0, 12), Child = row
        });
    }

    private UIElement McpSettings()
    {
        var content = Column("PDF sources", "Manage what the tutor can search and cite from your workspace.");
        var sharing = SettingsGroup(content, "Source access");
        var toggle = SettingSwitch(sharing, "PDF source search",
            "Relevant excerpts from the active workspace are sent to OpenAI so the tutor can cite original pages.",
            store.Data.Api.ShareSources);
        var diagnostic = SettingsGroup(content, "Local connection");
        var status = Text(workspace is null ? "Open a workspace to test the connection." :
            "Test the connection to the local PDF search tool.", 13, "Secondary");
        status.Margin = Space(0, 9);
        diagnostic.Children.Add(status);
        toggle.Click += (_, _) =>
        {
            var previous = store.Data.Api.ShareSources;
            if (Busy) { toggle.IsChecked = previous; return; }
            store.Data.Api.ShareSources = toggle.IsChecked == true;
            if (Save())
            {
                Say(store.Data.Api.ShareSources ? "MCP source sharing enabled." : "MCP source sharing disabled.");
            }
            else
            {
                store.Data.Api.ShareSources = previous;
                toggle.IsChecked = previous;
            }
        };
        var connection = Button("Test MCP connection", () => { });
        connection.HorizontalAlignment = HorizontalAlignment.Left;
        connection.IsEnabled = workspace is not null;
        connection.Click += async (_, _) =>
        {
            if (Busy || workspace is not { } active) return;
            connection.IsEnabled = false;
            status.Text = "Connecting to the local MCP server…";
            try
            {
                await using var tool = StudyTools.Start(store, active, []);
                await tool.Discover(CancellationToken.None);
                status.Text = "Connected over stdio. The server advertised its PDF search tool.";
            }
            catch (Exception error) { status.Text = "MCP connection failed. " + error.Message; }
            finally { connection.IsEnabled = true; }
        };
        diagnostic.Children.Add(connection);
        var back = Button("Back to Lernchat", () => Navigate("Lernchat"), "NavButton");
        back.HorizontalAlignment = HorizontalAlignment.Left;
        back.Margin = Space(10);
        content.Children.Add(back);
        return Scroll(content);
    }

    private UIElement Settings()
    {
        var settings = store.Data.Api;
        var content = new DockPanel { Margin = new Thickness(27, 22, 27, 14), MaxWidth = 960 };
        var title = Text("Settings", 26, strong: true);
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        title.Margin = Space(0, 20);
        DockPanel.SetDock(title, Dock.Top);
        content.Children.Add(title);
        var tabs = new TabControl { Style = StyleFor("SettingsTabs") };
        var tutor = SettingsTab(tabs, "Tutor", "\uE8F2");
        var sharing = SettingsTab(tabs, "Privacy", "\uE72E");
        var backups = SettingsTab(tabs, "Backups", "\uE8B7");
        tabs.SelectedIndex = settingsSection;
        var connection = SettingsGroup(tutor, "Tutor connection");
        var mode = new ComboBox
        {
            ItemsSource = new[] { "OpenAI API key", "ChatGPT plan (Work & Codex)" },
            SelectedIndex = settings.UseChatGptPlan ? 1 : 0,
            MinHeight = 34
        };
        AutomationProperties.SetName(mode, "Tutor connection mode");
        SettingRow(connection, "Tutor connection mode", mode);
        var apiFields = Stack();
        connection.Children.Add(apiFields);
        var planFields = Stack();
        connection.Children.Add(planFields);
        string keyStatus;
        try { keyStatus = CredentialVault.Read() is null ? "No API key saved" : "A key is saved in Windows Credential Manager"; }
        catch (Exception) { keyStatus = "Windows Credential Manager is currently unavailable"; }
        var key = new PasswordBox { MinHeight = 34, MaxLength = 480 };
        AutomationProperties.SetName(key, "OpenAI API key");
        SettingRow(apiFields, "API key", key);
        apiFields.Children.Add(Text(keyStatus, 12, "Muted"));
        var model = Field("OpenAI model ID", settings.Model, 100);
        var budget = Field("Monthly budget in USD", Number(settings.Budget), 14);
        var input = Field("Input price in USD per million tokens", Number(settings.InputPrice), 14);
        var output = Field("Output price in USD per million tokens", Number(settings.OutputPrice), 14);
        SettingRow(apiFields, "Model ID", model);
        var limits = SettingsGroup(tutor, "Spending controls");
        SettingRow(limits, "Monthly budget in USD", budget);
        SettingRow(limits, "Input in USD per million tokens", input);
        SettingRow(limits, "Output in USD per million tokens", output);
        var usage = Text($"Estimated usage and pending reservations this month · {api.Used:0.0000} USD", 12, "Muted");
        usage.Margin = Space(10, 5);
        limits.Children.Add(usage);
        limits.Children.Add(Text("Use the current standard prices for your model. The local cap applies to requests from this installation.", 12, "Secondary"));
        var accountStatus = Text("Sign in to use your ChatGPT Work and Codex allowance.", 12, "Muted");
        planFields.Children.Add(accountStatus);
        var modelPicker = new ComboBox { MinHeight = 34, IsEnabled = false };
        AutomationProperties.SetName(modelPicker, "ChatGPT model");
        SettingRow(planFields, "ChatGPT model", modelPicker);
        var planActions = new WrapPanel { Margin = Space(8, 10) };
        var cancelLogin = Button("Cancel", () => pending?.Cancel());
        cancelLogin.Visibility = Visibility.Collapsed;
        var signIn = Button("Continue with ChatGPT", () => RunPlanAction("Complete sign-in in your browser.",
            async cancel =>
            {
                await chatGpt.Connect(cancel);
                await LoadModels(cancel);
            }), "PrimaryButton");
        var refresh = Button("Load available models", () => RunPlanAction("Loading ChatGPT models.", LoadModels));
        var signOut = Button("Sign out", () => RunPlanAction("Signing out of ChatGPT.", async cancel =>
        {
            var revoked = await chatGpt.Disconnect(cancel);
            modelPicker.ItemsSource = null;
            modelPicker.IsEnabled = false;
            await ShowAccount();
            Say(revoked ? "Signed out of ChatGPT." :
                "Signed out locally. Open ChatGPT Settings → Security and login to disconnect the app remotely.", !revoked);
        }));
        foreach (var action in new[] { signIn, refresh, signOut, cancelLogin })
        {
            action.Margin = new Thickness(0, 0, 8, 4);
            planActions.Children.Add(action);
        }
        planFields.Children.Add(planActions);
        var planNote = Text("Eligible requests use your shared allowance or credits authorised in ChatGPT. " +
            "Manage limits in ChatGPT Settings → Usage.", 12, "Secondary");
        planNote.TextWrapping = TextWrapping.Wrap;
        planFields.Children.Add(planNote);

        var privacy = SettingsGroup(sharing, "Data sent to OpenAI");
        var shareSources = SettingSwitch(privacy, "PDF source search",
            "Let the tutor search your active workspace and send relevant PDF excerpts to OpenAI.", settings.ShareSources);
        var contextLabel = Text("Chat history", 13, strong: true);
        contextLabel.Margin = Space(12, 3);
        privacy.Children.Add(contextLabel);
        privacy.Children.Add(Text($"Every tutor request sends up to {OpenAi.HistoryLimit} earlier messages from the current chat " +
            "to OpenAI. The notes chat uses its own history.", 12, "Secondary"));
        var actions = new DockPanel { Margin = Space(10), LastChildFill = false };
        var save = Button("Save settings", () =>
        {
            if (Busy) return;
            var usePlan = settings.UseChatGptPlan;
            var limit = settings.Budget;
            var inPrice = settings.InputPrice;
            var outPrice = settings.OutputPrice;
            if (!usePlan && (string.IsNullOrWhiteSpace(model.Text) || !ParseNumber(budget.Text, out limit) ||
                !ParseNumber(input.Text, out inPrice) || !ParseNumber(output.Text, out outPrice)))
            {
                Say("Enter a model ID and valid non-negative amounts in USD.", true);
                return;
            }
            if (!usePlan && key.Password.Any(char.IsWhiteSpace))
            {
                Say("The API key cannot contain spaces or line breaks.", true);
                return;
            }
            try
            {
                if (!usePlan && key.Password.Length > 0) CredentialVault.Save(key.Password);
                store.Data.Api = new ApiSettings
                {
                    UseChatGptPlan = usePlan,
                    ChatGptModel = (modelPicker.SelectedItem as ChatGptModel)?.Slug ?? settings.ChatGptModel,
                    Model = usePlan ? settings.Model : model.Text.Trim(), Budget = limit, InputPrice = inPrice, OutputPrice = outPrice,
                    ShareSources = shareSources.IsChecked == true
                };
                if (Save()) { Render(); Say("Settings saved."); }
                else store.Data.Api = settings;
            }
            catch (Exception error) { Say(error.Message, true); }
        }, "PrimaryButton");
        DockPanel.SetDock(save, Dock.Right);
        actions.Children.Add(save);
        var remove = Button("Remove API key", () =>
        {
            if (Busy) return;
            try { CredentialVault.Delete(); Render(); Say("API key removed."); }
            catch (Exception error) { Say(error.Message, true); }
        }, "DangerButton");
        remove.HorizontalAlignment = HorizontalAlignment.Left;
        remove.Margin = Space(6);
        apiFields.Children.Add(remove);
        DockPanel.SetDock(actions, Dock.Bottom);
        content.Children.Add(actions);
        content.Children.Add(tabs);
        AddRow(backups, "Restore a workspace", "Open a ZIP backup as a separate workspace",
            "Restore ZIP", RestoreWorkspace);
        if (workspace is { } item)
        {
            AddRow(backups, item.Name, "Save this workspace and its original PDFs", "Export ZIP",
                () => ExportWorkspace(item));
            AddRow(backups, "Delete workspace", "Remove this workspace and its local documents", "Delete…",
                () => DeleteWorkspace(item), destructive: true);
        }
        tabs.SelectionChanged += (_, args) =>
        {
            if (args.Source != tabs) return;
            settingsSection = tabs.SelectedIndex;
            actions.Visibility = settingsSection == 2 ? Visibility.Collapsed : Visibility.Visible;
        };
        actions.Visibility = settingsSection == 2 ? Visibility.Collapsed : Visibility.Visible;
        mode.SelectionChanged += (_, _) =>
        {
            if (mode.SelectedIndex < 0) return;
            var previous = settings.UseChatGptPlan;
            var requested = mode.SelectedIndex == 1;
            if (previous == requested) return;
            settings.UseChatGptPlan = requested;
            if (Busy || !Save())
            {
                settings.UseChatGptPlan = previous;
                mode.SelectedIndex = previous ? 1 : 0;
            }
            UpdateMode();
        };
        UpdateMode();
        return content;

        void UpdateMode()
        {
            apiFields.Visibility = limits.Visibility = settings.UseChatGptPlan ? Visibility.Collapsed : Visibility.Visible;
            planFields.Visibility = settings.UseChatGptPlan ? Visibility.Visible : Visibility.Collapsed;
            if (settings.UseChatGptPlan) _ = ShowAccount();
        }

        async Task ShowAccount()
        {
            try
            {
                var account = await chatGpt.Account();
                accountStatus.Text = account is null ? "Sign in to use your ChatGPT Work and Codex allowance."
                    : $"Signed in as {account}";
            }
            catch (Exception) { accountStatus.Text = "The saved ChatGPT session could not be read."; }
        }

        async Task LoadModels(CancellationToken cancel)
        {
            await ShowAccount();
            var token = await chatGpt.Token(cancel);
            var models = await ChatGptSignIn.Models(token, cancel);
            modelPicker.ItemsSource = models;
            modelPicker.SelectedItem = models.FirstOrDefault(choice => choice.Slug == settings.ChatGptModel)
                ?? models.FirstOrDefault();
            modelPicker.IsEnabled = models.Length > 0;
            Say(models.Length > 0 ? "Select a model and save your settings." : "ChatGPT returned no available models.");
        }

        async void RunPlanAction(string status, Func<CancellationToken, Task> action)
        {
            if (Busy) return;
            using var operation = new CancellationTokenSource();
            pending = operation;
            cancelLogin.Visibility = Visibility.Visible;
            mode.IsEnabled = false;
            foreach (Button button in planActions.Children)
                button.IsEnabled = button == cancelLogin;
            Say(status);
            try { await action(operation.Token); }
            catch (OperationCanceledException)
            {
                Say(operation.IsCancellationRequested ? "ChatGPT operation cancelled." : "The ChatGPT operation timed out.", true);
            }
            catch (InvalidOperationException error) { Say(error.Message, true); }
            catch (Exception) { Say("The ChatGPT connection could not be completed. Please try again.", true); }
            finally
            {
                pending = null;
                cancelLogin.Visibility = Visibility.Collapsed;
                mode.IsEnabled = true;
                foreach (Button button in planActions.Children) button.IsEnabled = true;
            }
        }
    }

    private StackPanel SettingsTab(TabControl tabs, string title, string glyph)
    {
        var section = new StackPanel { Margin = new Thickness(0, 0, 8, 4) };
        var label = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = Glyph(glyph, "Muted", 13);
        icon.Margin = new Thickness(0, 0, 9, 0);
        label.Children.Add(icon);
        label.Children.Add(Text(title, 13));
        var tab = new TabItem { Header = label, Content = Scroll(section), Style = StyleFor("SettingsTab") };
        AutomationProperties.SetName(tab, title);
        tabs.Items.Add(tab);
        return section;
    }

    private StackPanel SettingsGroup(Panel section, string title)
    {
        var group = Stack();
        var heading = Text(title, 15, strong: true);
        heading.Margin = Space(0, 5);
        group.Children.Add(heading);
        section.Children.Add(new Border
        {
            BorderBrush = Colour("Line"), BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 4, 0, 14), Margin = Space(0, 16), Child = group
        });
        return group;
    }

    private CheckBox SettingSwitch(Panel group, string title, string detail, bool enabled)
    {
        var label = Stack();
        label.Children.Add(Text(title, 13, strong: true));
        var description = Text(detail, 12, "Secondary");
        description.Margin = Space(3);
        label.Children.Add(description);
        var control = new CheckBox { Style = StyleFor("SettingSwitch"), Content = label, IsChecked = enabled };
        AutomationProperties.SetName(control, title);
        group.Children.Add(control);
        return control;
    }

    private static string Number(decimal amount) => amount.ToString("0.####", CultureInfo.InvariantCulture);
    private static bool ParseNumber(string text, out decimal amount) =>
        decimal.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite |
            NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out amount) && amount is >= 0 and <= 100_000;

    private void SettingRow(Panel panel, string label, Control field)
    {
        var row = new Grid { MinHeight = 36, Margin = new Thickness(2,6,2,6) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.92,GridUnitType.Star) });
        var title = Text(label);
        title.VerticalAlignment = VerticalAlignment.Center;
        title.Margin = new Thickness(0,0,8,0);
        row.Children.Add(title);
        Grid.SetColumn(field,1);
        row.Children.Add(field);
        panel.Children.Add(new Border { BorderBrush=Colour("Line"),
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
        var nav = new DockPanel { Margin = Space(9, 8) };
        var previous = IconAction("\uE76B", "Previous PDF page", () => OpenSource(reference with { Page = reference.Page - 1 }), "ToolbarIcon");
        previous.IsEnabled = reference.Page > 1;
        nav.Children.Add(previous);
        var next = IconAction("\uE76C", "Next PDF page", () => OpenSource(reference with { Page = reference.Page + 1 }), "ToolbarIcon");
        next.IsEnabled = reference.Page < material.Pages.Count;
        DockPanel.SetDock(next, Dock.Right);
        nav.Children.Add(next);
        var pageNumber = Text($"Page {reference.Page} of {material.Pages.Count}", 12, "Secondary");
        pageNumber.TextAlignment = TextAlignment.Center;
        pageNumber.VerticalAlignment = VerticalAlignment.Center;
        nav.Children.Add(pageNumber);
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
        var content = Stack(12);
        var noteSection = SettingsGroup(content, "Workspace notes");
        var notes = Field("Notes on your study material", item.Notes, 6_000);
        notes.AcceptsReturn = true;
        notes.TextWrapping = TextWrapping.Wrap;
        notes.MinHeight = 80;
        notes.MaxHeight = 180;
        notes.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        notes.Margin = Space(7, 5);
        noteSection.Children.Add(notes);
        var saveNotes = Button("Save notes", () =>
        {
            if (Busy) return;
            var before = item.Notes;
            item.Notes = notes.Text;
            if (Save()) Say("Study notes saved.");
            else item.Notes = before;
        });
        saveNotes.HorizontalAlignment = HorizontalAlignment.Right;
        noteSection.Children.Add(saveNotes);
        var noteChat = SettingsGroup(content, "Notizchat");
        noteChat.Children.Add(Text("Besprich deine Unterlagen und speichere die Änderungen, die du behalten möchtest.", 12, "Secondary"));
        foreach (var message in item.Meta) AppendMessage(noteChat, item, message, compact: true);
        metaTimeline = new StackPanel();
        noteChat.Children.Add(metaTimeline);
        var composer = Field("Frage zu den Lernnotizen", maxLength: 5_000);
        composer.Margin = Space(9, 6);
        composer.AcceptsReturn = true;
        composer.TextWrapping = TextWrapping.Wrap;
        composer.MinHeight = 45;
        composer.MaxHeight = 140;
        noteChat.Children.Add(composer);
        async void SendNote() => await Send(composer, meta: true);
        BindChatKeys(composer, SendNote);
        var send = Button("Im Notizchat senden", SendNote, "PrimaryButton");
        send.ToolTip = ChatKeyboardHint + $"\nBis zu {OpenAi.HistoryLimit} frühere Nachrichten aus dem Notizchat werden an OpenAI mitgesendet.";
        noteChat.Children.Add(send);
        metaScroll = Scroll(content);
        return metaScroll;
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

    private string? Prompt(string title, string label, string initial, string action, int max, Window? owner = null,
        string cancelText = "Cancel")
    {
        var content = Stack(18);
        var field = Field(label, initial, max);
        AddSetting(content, label, field);
        var window = Dialog(title, content, owner: owner);
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = Space(13) };
        var cancel = Button(cancelText, () => window.DialogResult = false);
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

    private void Search(bool materialsOnly = false)
    {
        if (Busy) return;
        var content = Stack(14);
        var title = materialsOnly ? "Search PDF text" : "Quick search";
        var field = Field(title);
        var queryBox = new DockPanel();
        var searchIcon = Glyph("\uE721");
        searchIcon.Margin = new Thickness(2, 0, 10, 0);
        queryBox.Children.Add(searchIcon);
        queryBox.Children.Add(field);
        content.Children.Add(queryBox);
        var results = Stack();
        content.Children.Add(new ScrollViewer { Content = results, MaxHeight = 430, Margin = Space(9) });
        var window = Dialog(title, content, 620);
        void Add(string label, string glyph, Action callback) =>
            AddNav(results, label, () => { window.Close(); callback(); }, false, glyph);
        void Update()
        {
            results.Children.Clear();
            var query = field.Text.Trim();
            bool Match(string value) => value.Contains(query, StringComparison.OrdinalIgnoreCase);
            if (!materialsOnly)
            {
                if (Match("Create workspace")) Add("Create workspace", "\uE710", CreateWorkspace);
                if (Match("Settings")) Add("Settings", "\uE713", () => Navigate("Settings"));
                foreach (var item in store.Data.Workspaces.Where(w => Match(w.Name)).Take(8))
                    Add("Workspace · " + item.Name, "\uE8B7", () => SelectWorkspace(item));
            }
            if (workspace is { } current && query.Length >= 2)
            {
                if (!materialsOnly)
                    foreach (var found in current.Chats.Where(c => Match(c.Title) || c.Messages.Any(m => Match(m.Text))).Take(5))
                        Add("Chat · " + found.Title, "\uE8F2", () => SelectChat(found));
                foreach (var material in current.Materials)
                {
                    if (!materialsOnly && Match(material.Name))
                        Add(material.Name, "\uE8A5", () => OpenSource(new(material.Id, 1)));
                    foreach (var found in material.Pages.Select((text, index) => (text, index)).Where(p => Match(p.text)).Take(4))
                        Add($"{material.Name} · p. {found.index + 1}", "\uE8A5", () => OpenSource(new(material.Id, found.index + 1)));
                    if (results.Children.Count >= 24) break;
                }
            }
            if (results.Children.Count == 0)
                results.Children.Add(Text(query.Length < 2 ? "Enter at least two characters to search." : "No results.", 13, "Muted"));
        }
        field.TextChanged += (_, _) => Update();
        window.Loaded += (_, _) => field.Focus();
        window.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape) window.Close();
            if (args.Key == Key.Down && field.IsFocused && results.Children.OfType<Button>().FirstOrDefault() is { } first)
            { first.Focus(); args.Handled = true; }
            if (args.Key == Key.Enter && field.IsFocused && results.Children.OfType<Button>().FirstOrDefault() is { } result)
            {
                args.Handled = true;
                result.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            }
        };
        Update();
        window.ShowDialog();
    }
}
