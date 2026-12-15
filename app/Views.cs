using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NurFurDich;

public partial class MainWindow
{
    private string ChatKeyboardHint => T("Enter: senden · Ctrl+Enter: Zeilenumbruch");

    private StackPanel Stack(double margin = 0) => new() { Margin = new Thickness(margin) };
    private ScrollViewer Scroll(UIElement content) => new() { Content = content };
    private StackPanel Column(string title, string detail)
    {
        var column = new StackPanel { Margin = new Thickness(32, 30, 32, 32), MaxWidth = 760 };
        var heading = Text(title, 27, strong: true);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        column.Children.Add(heading);
        if (!string.IsNullOrEmpty(detail))
        {
            var subtitle = Text(detail, 14, "Muted");
            subtitle.Margin = Space(6, 20);
            column.Children.Add(subtitle);
        }
        return column;
    }

    private UIElement Chat(Workspace item)
    {
        var state = Session(item).For(chat);
        var shell = new Grid();
        shell.RowDefinitions.Add(new RowDefinition());
        shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var reading = new StackPanel { Margin = new Thickness(34, 29, 34, 17), MaxWidth = 710 };
        var timeline = Scroll(reading);
        var scrollMotion = ChatScrollMotion.For(timeline);
        chatTimeline = reading;
        chatScroll = scrollMotion;
        shell.Children.Add(timeline);
        if (chat is null || chat.Messages.Count == 0)
        {
            var welcome = ChatWelcome(item, timeline);
            shell.Children.Add(welcome);
            chatWelcome = welcome;
            rememberPosition = () =>
            {
                if (timeline.IsLoaded && reading.Children.Count > 0)
                    state.Remember(scrollMotion.IsAtEnd, timeline.VerticalOffset, 0, null);
            };
        }
        else
        {
            AttachHistory(item, chat, state, reading, timeline, scrollMotion);
        }

        timeline.ScrollChanged += (_, args) =>
        {
            if (args.OriginalSource != timeline || chatScroll != scrollMotion) return;
            LatestButton.Visibility = revealLatest is not null || timeline.ScrollableHeight - timeline.VerticalOffset > 90
                ? Visibility.Visible : Visibility.Collapsed;
        };

        var inputRow = new DockPanel();
        var frame = new Border
        {
            Style = StyleFor("ComposerFrame"), Child = inputRow, MaxWidth = 754,
            Margin = new Thickness(24, 7, 24, 21)
        };
        Grid.SetRow(frame, 2);
        shell.Children.Add(frame);
        var inputArea = new Grid { Margin = new Thickness(5, 0, 3, 0) };
        var editor = Field(T("Nachricht an den Tutor"), maxLength: 10_000);
        state.Bind(editor);
        var attach = IconAction(SymbolKind.Attach, T("Datei oder Bild hinzufügen"), null);
        attach.ToolTip = T("Unterlagen importieren oder ein Bild mitsenden");
        ConfigureAttachment(item, state, attach, editor, shell);
        attach.VerticalAlignment = VerticalAlignment.Bottom;
        attach.Margin = new Thickness(0, 0, 0, 3);
        inputRow.Children.Add(attach);
        var apiSettings = store.Data.Api;
        var modelName = apiSettings.UseChatGptPlan ?
            (string.IsNullOrEmpty(apiSettings.ChatGptModel) ? "ChatGPT" : apiSettings.ChatGptModel) : apiSettings.Model;
        var send = IconAction(SymbolKind.Send, T("Nachricht senden"), async () =>
        {
            if (editor.IsReadOnly) pending?.Cancel();
            else await Send(editor);
        }, "SendButton");
        sendButton = send;
        send.VerticalAlignment = VerticalAlignment.Bottom;
        send.Margin = new Thickness(0, 0, 0, 2);
        send.IsEnabled = !string.IsNullOrWhiteSpace(state.Draft);
        send.ToolTip = ChatKeyboardHint + (EnglishTutor ?
            $"\nOpenAI receives up to {OpenAi.HistoryLimit} previous messages from this chat." :
            $"\nBis zu {OpenAi.HistoryLimit} frühere Nachrichten aus diesem Chat werden an OpenAI mitgesendet.");
        DockPanel.SetDock(send, Dock.Right);
        inputRow.Children.Add(send);

        var model = Button(modelName + "  ›", () =>
        {
            settingsSection = 0;
            Navigate("Settings");
        }, "NavButton");
        model.HorizontalAlignment = HorizontalAlignment.Left;
        model.VerticalAlignment = VerticalAlignment.Bottom;
        model.Margin = new Thickness(0, 0, 9, 3);
        model.MinHeight = 30;
        model.MaxWidth = 153;
        model.Padding = new Thickness(8, 3, 8, 3);
        var modelLabel = new DockPanel();
        var arrow = Glyph(SymbolKind.Down, "Muted", 13);
        arrow.Margin = new Thickness(7, 0, 0, 0);
        DockPanel.SetDock(arrow, Dock.Right);
        modelLabel.Children.Add(arrow);
        var modelText = Text(modelName, 12, "Secondary");
        modelText.TextWrapping = TextWrapping.NoWrap;
        modelText.TextTrimming = TextTrimming.CharacterEllipsis;
        modelLabel.Children.Add(modelText);
        model.Content = modelLabel;
        model.ToolTip = T("Modelleinstellungen öffnen · ") + modelName;
        AutomationProperties.SetName(model, T("Modelleinstellungen öffnen"));
        DockPanel.SetDock(model, Dock.Right);
        inputRow.Children.Add(model);
        inputRow.Children.Add(inputArea);
        inputRow.SizeChanged += (_, args) =>
        {
            // Protect the editor when notes are open or an account has a very long model name.
            bool narrow = args.NewSize.Width < 436;
            model.MaxWidth = narrow ? 38 : Math.Clamp(args.NewSize.Width * .24, 106, 175);
            modelText.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
            arrow.Kind = narrow ? SymbolKind.Settings : SymbolKind.Down;
            arrow.Width = arrow.Height = narrow ? 17 : 13;
            arrow.Margin = new Thickness(narrow ? 0 : 7, 0, 0, 0);
        };
        composer = editor;
        editor.AcceptsReturn = true;
        editor.TextWrapping = TextWrapping.Wrap;
        editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        editor.MinHeight = 38;
        editor.MaxLines = 5;
        editor.MaxHeight = 113;
        editor.FontSize = 15;
        editor.Padding = new Thickness(6, 7, 6, 6);
        editor.Background = Brushes.Transparent;
        editor.BorderThickness = new Thickness(0);

        inputArea.Children.Add(editor);
        var hint = EnglishTutor ? "Ask me anything…" : "Frag mich etwas …";
        var placeholder = Text(hint, 15, "Muted");
        placeholder.TextWrapping = TextWrapping.NoWrap;
        placeholder.TextTrimming = TextTrimming.CharacterEllipsis;
        placeholder.IsHitTestVisible = false;
        placeholder.VerticalAlignment = VerticalAlignment.Center;
        placeholder.Margin = new Thickness(6,0,0,0);
        placeholder.Visibility = editor.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        inputArea.Children.Add(placeholder);
        editor.TextChanged += (_, _) =>
        {
            UpdateSubmitButtons();
            placeholder.Visibility = editor.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        BindChatKeys(editor, async () => await Send(editor));
        return shell;
    }

    private FrameworkElement WelcomeArt(SymbolKind kind)
    {
        var icon = Plate(kind,50);
        icon.Margin = Space(0,17);
        return icon;
    }

    private UIElement ChatWelcome(Workspace item, ScrollViewer timeline)
    {
        var welcome = new StackPanel { Margin = new Thickness(25, 8, 25, 18), MaxWidth = 590,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var illustration = WelcomeArt(SymbolKind.Chat);
        welcome.Children.Add(illustration);
        timeline.SizeChanged += (_, args) =>
            illustration.Visibility = args.NewSize.Height < 255 ? Visibility.Collapsed : Visibility.Visible;
        var greeting = Text(T("Was möchtest du verstehen?"), 24, strong: true);
        greeting.TextAlignment = TextAlignment.Center;
        AutomationProperties.SetHeadingLevel(greeting, AutomationHeadingLevel.Level1);
        welcome.Children.Add(greeting);
        var settings = store.Data.Api;
        var hasPdfs = item.Materials.Any(m => m.IsPdf);
        var guidance = Text("", 14, "Muted");
        guidance.TextAlignment = TextAlignment.Center;
        guidance.Margin = Space(7, 21);
        welcome.Children.Add(guidance);
        var starters = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        void Offer(SymbolKind icon, string label, Action action)
        {
            var starter = LabelAction(icon, label, action, starters.Children.Count == 0 ? "PrimaryButton" : null);
            starter.Margin = new Thickness(4);
            starter.MinHeight = 38;
            starters.Children.Add(starter);
        }
        welcome.Children.Add(starters);
        var host = Scroll(welcome);
        if (settings.UseChatGptPlan)
            welcome.Loaded += CheckAccount;
        else
            ShowOptions(settings.Budget <= 0 || settings.InputPrice <= 0 || settings.OutputPrice <= 0 || !HasStoredKey());
        return host;

        async void CheckAccount(object sender, RoutedEventArgs args)
        {
            welcome.Loaded -= CheckAccount;
            bool signedIn;
            try { signedIn = await chatGpt.Account() is not null; }
            catch (Exception) { signedIn = false; }
            if (chatWelcome == host && workspace == item) ShowOptions(!signedIn);
        }

        void ShowOptions(bool needsSetup)
        {
            guidance.Text = needsSetup
                ? settings.UseChatGptPlan ? T("Melde dich bei ChatGPT an, um die erste Frage zu stellen.")
                    : T("Richte deinen Tutor ein, um die erste Frage zu stellen.")
                : !hasPdfs ? (EnglishTutor ? "You can chat without a PDF. For factual questions, add a PDF or start with /general."
                    : "Du kannst ohne PDF chatten. Für Fachfragen füge ein PDF hinzu oder beginne mit /wissen.")
                : settings.ShareSources ? (EnglishTutor ? "I use your PDFs for factual questions. Start with /general to allow general knowledge for one reply."
                    : "Fachfragen beantworte ich aus deinen PDFs. Mit /wissen erlaubst du für eine Antwort auch Allgemeinwissen.")
                : (EnglishTutor ? "You can chat with source search off. For factual questions, enable it or start with /general."
                    : "Du kannst ohne Quellensuche chatten. Für Fachfragen aktiviere sie oder beginne mit /wissen.");
            if (needsSetup)
                Offer(SymbolKind.Settings, settings.UseChatGptPlan ? T("Zur Anmeldung") : T("Tutor einrichten"),
                    () => { settingsSection = 0; Navigate("Settings"); });
            if (!hasPdfs)
                Offer(SymbolKind.Attach, T("Dateien hinzufügen"), () => Import(item));
            else if (!settings.ShareSources)
                Offer(SymbolKind.Library, T("Quellen verwalten"), () => Navigate("MCP tools"));
            else if (!needsSetup)
            {
                Offer(SymbolKind.Summary, T("Zusammenfassen"), () => Suggest(T("Fasse die wichtigsten Punkte aus meinen Unterlagen zusammen.")));
                Offer(SymbolKind.Quiz, T("Mit Fragen üben"), () => Suggest(T("Frag mich zu meinen Unterlagen ab. Stell jeweils eine Frage und warte auf meine Antwort.")));
            }
        }

        bool HasStoredKey()
        {
            try { return keys.HasKey(); }
            catch (Exception) { return false; }
        }

        void Suggest(string prompt)
        {
            if (composer is not { } input) return;
            var existing = input.Text.TrimEnd();
            if (existing.Length + prompt.Length + 2 <= input.MaxLength)
                PutInComposer(existing.Length == 0 ? prompt : existing + Environment.NewLine + prompt);
        }
    }

    private void BindChatKeys(TextBox editor, Action send)
    {
        AutomationProperties.SetHelpText(editor, ChatKeyboardHint);
        editor.PreviewKeyDown += (_, e) => e.Handled = HandleChatEnter(editor, e.Key, Keyboard.Modifiers, send);
    }

    private static bool HandleChatEnter(TextBox editor, Key key, ModifierKeys modifiers, Action send)
    {
        if (key != Key.Enter) return false;
        if (editor.IsReadOnly) return true;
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

    private FrameworkElement MessageView(Workspace item, ChatMessage message, bool compact = false)
    {
        if (message.Role is "You" or "Du" or "user")
        {
            var question = QuestionBubble(message.Text, compact);
            if (!compact) QuestionActions(question, message);
            else question.Tag = message;
            return question;
        }
        var bubble = AnswerPanel(message.Role, compact);
        bubble.Tag = message;
        var answer = CreateAnswer(message.Role, compact);
        answer.Update(message.Text, complete: true, reveal: false);
        bubble.Children.Add(answer.View);
        AddAnswerActions(bubble, item, message, compact);
        return bubble;
    }

    private static readonly FontFamily ChatMessageFont = new(new Uri("pack://application:,,,/"),
        "./Fonts/Cantarell/#Cantarell, Segoe UI Variable, Segoe UI");

    private ChatAnswer CreateAnswer(string role, bool compact) =>
        new(role, compact, ChatMessageFont, Colour("Text"), Colour("Sidebar"), Colour("Muted"));

    private StackPanel AnswerPanel(string role, bool compact)
    {
        var bubble = new StackPanel { Margin = Space(0, compact ? 14 : 30) };
        var headingRow = new DockPanel { Margin = new Thickness(compact ? 0 : 4, 0, 0, 8) };
        FrameworkElement tutorIcon = SystemParameters.HighContrast ? Glyph(SymbolKind.Book, "Text") :
            new BookMark { Width = compact ? 17 : 20, Height = compact ? 17 : 20 };
        tutorIcon.Margin = new Thickness(0, 0, 7, 0);
        headingRow.Children.Add(tutorIcon);
        var name = Text(role, compact ? 13 : 14, "Text", true);
        name.VerticalAlignment = VerticalAlignment.Center;
        headingRow.Children.Add(name);
        bubble.Children.Add(headingRow);
        return bubble;
    }

    private void AddAnswerActions(Panel bubble, Workspace item, ChatMessage message, bool compact)
    {
        if (message.UsedGeneralKnowledge)
        {
            var notice = Text(EnglishTutor
                ? "Includes unverified general knowledge. Some details may be incorrect."
                : "Enthält ungeprüftes Allgemeinwissen. Angaben können fehlerhaft sein.",
                12, "Muted");
            notice.Margin = new Thickness(compact ? 0 : 5, 8, 0, 0);
            notice.TextWrapping = TextWrapping.Wrap;
            bubble.Children.Add(notice);
        }
        if (message.Sources.Count != 0)
        {
            var sources = new WrapPanel();
            sources.Margin = new Thickness(compact ? 0 : 5, 13, 0, 0);
            foreach (var link in message.Sources)
            {
                var source = item.Materials.FirstOrDefault(m => m.Id == link.MaterialId);
                if (source is null) continue;
                var button = Button(source.Name, () => OpenSource(link));
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.HorizontalAlignment = HorizontalAlignment.Left;
                button.MaxWidth = compact ? 195 : 350;
                button.Padding = new Thickness(10, 4, 10, 4);
                button.MinHeight = 31;
                button.Background = Colour("Sidebar");
                button.BorderBrush = Colour("Line");
                button.Margin = new Thickness(0, 0, 6, 4);
                var card = new DockPanel();
                var icon = Glyph(SymbolKind.Page, "Primary", 15);
                icon.Margin = new Thickness(0, 0, 7, 0);
                card.Children.Add(icon);
                var unit = source.Format switch
                {
                    DocumentFormat.Word => EnglishTutor ? "Section" : "Abschnitt",
                    DocumentFormat.PowerPoint => EnglishTutor ? "Slide" : "Folie",
                    _ => EnglishTutor ? "Page" : "Seite"
                };
                var page = Text($"{unit} {link.Page}", 12, "Muted");
                page.Margin = new Thickness(11,0,0,0);
                DockPanel.SetDock(page, Dock.Right);
                card.Children.Add(page);
                var fileName = Text(source.Name, 12, "Secondary");
                fileName.TextTrimming = TextTrimming.CharacterEllipsis;
                fileName.TextWrapping = TextWrapping.NoWrap;
                card.Children.Add(fileName);
                button.Content = card;
                button.ToolTip = $"{source.Name} · {unit} {link.Page}";
                AutomationProperties.SetName(button, $"{source.Name}, {unit} {link.Page}");
                sources.Children.Add(button);
            }
            bubble.Children.Add(sources);
        }
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(compact ? -6 : -2, 6, 0, 0) };
        var copy = IconAction(SymbolKind.Copy, T("Antwort kopieren"), () => CopyMessage(message.Text));
        var note = IconAction(SymbolKind.Note, T("Zu Notizen hinzufügen"), () => AppendNote(item, message.Text));
        var cardAction = IconAction(SymbolKind.Cards, T("Lernkarte erstellen"), () => EditCard(item, back: message.Text));
        var retry = IconAction(SymbolKind.Rotate, T("Antwort neu generieren"), async () => await Regenerate(message));
        retry.ToolTip = T("Antwort in neuem Chat generieren · Original behalten");
        foreach (var tool in compact ? new[] { copy, note } : new[] { copy, note, cardAction, retry })
        {
            tool.MinHeight = 30;
            tool.Margin = new Thickness(0, 0, 2, 0);
            ((Symbol)tool.Content).Foreground = Colour("Muted");
            tools.Children.Add(tool);
        }
        bubble.Children.Add(tools);
    }

    private void CopyMessage(string text)
    {
        try { Clipboard.SetText(text); Say(T("Nachricht kopiert.")); }
        catch (System.Runtime.InteropServices.ExternalException) { Say(T("Die Zwischenablage ist gerade nicht verfügbar."), true); }
    }

    private Border QuestionBubble(string text, bool compact, bool interactive = true)
    {
        var message = Text(text, compact ? 13 : 16);
        message.FontFamily = ChatMessageFont;
        message.LineHeight = compact ? 20 : 24;
        var bubble = new Border
        {
            Padding = compact ? new Thickness(12,7,12,8) : new Thickness(17, 10, 17, 11),
            Background = Colour("Bubble"), BorderBrush = Colour("BubbleEdge"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(compact ? 13 : 16), HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(compact ? 0 : 38, 0, 0, compact ? 16 : 25), MaxWidth = compact ? 230 : 510,
            Child = message
        };
        if (interactive)
        {
            var menu = new ContextMenu { Style = StyleFor("ChatMenu") };
            AddMenuAction(menu, T("Nachricht kopieren"), () => CopyMessage(text));
            bubble.ContextMenu = menu;
            bubble.Focusable = true;
            bubble.FocusVisualStyle = StyleFor("KeyboardFocus");
            AutomationProperties.SetName(bubble, T("Deine Nachricht"));
        }
        return bubble;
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

        var moving = QuestionBubble(text, compact, interactive: false);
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
        var content = Column(T("Document sources"), T("Manage what the tutor can search and cite from your workspace."));
        var sharing = SettingsGroup(content, T("Source access"));
        var toggle = SettingSwitch(sharing, T("Document source search"), T(SourceSharingDescription), store.Data.Api.ShareSources);
        var diagnostic = SettingsGroup(content, T("Local connection"));
        var status = Text(workspace is null ? T("Open a workspace to test the connection.") :
            T("Test the connection to the local document search tool."), 13, "Secondary");
        status.Margin = Space(0, 9);
        diagnostic.Children.Add(status);
        toggle.Click += (_, _) =>
        {
            var previous = store.Data.Api.ShareSources;
            if (Busy) { toggle.IsChecked = previous; return; }
            store.Data.Api.ShareSources = toggle.IsChecked == true;
            if (Save())
            {
                Say(store.Data.Api.ShareSources ? T("MCP source sharing enabled.") : T("MCP source sharing disabled."));
            }
            else
            {
                store.Data.Api.ShareSources = previous;
                toggle.IsChecked = previous;
            }
        };
        var connection = Button(T("Test MCP connection"));
        connection.HorizontalAlignment = HorizontalAlignment.Left;
        connection.IsEnabled = workspace is not null;
        connection.Click += async (_, _) =>
        {
            if (Busy || workspace is not { } active) return;
            connection.IsEnabled = false;
            status.Text = T("Connecting to the local MCP server…");
            using var request = new CancellationTokenSource();
            void Stop(object sender, RoutedEventArgs args) => request.Cancel();
            connection.Unloaded += Stop;
            try
            {
                await using var tool = StudyTools.Start(store, active, []);
                await tool.Discover(request.Token);
                status.Text = T("Connected over stdio. The server advertised its document search tool.");
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception error) { status.Text = T("MCP connection failed. ") + error.Message; }
            finally
            {
                connection.Unloaded -= Stop;
                connection.IsEnabled = true;
            }
        };
        diagnostic.Children.Add(connection);
        var back = Button(T("Back to Lernchat"), () => Navigate("Lernchat"), "NavButton");
        back.HorizontalAlignment = HorizontalAlignment.Left;
        back.Margin = Space(10);
        content.Children.Add(back);
        return Scroll(content);
    }

    private StackPanel SettingsTab(TabControl tabs, string title, SymbolKind glyph)
    {
        var section = new StackPanel { Margin = new Thickness(0, 0, 8, 4) };
        var label = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = Glyph(glyph, glyph switch
        {
            SymbolKind.Chat => "Primary",
            SymbolKind.Lock => "Primary",
            _ => "Secondary"
        }, 17);
        icon.Margin = new Thickness(0, 0, 11, 0);
        label.Children.Add(icon);
        label.Children.Add(Text(title, 14));
        var tab = new TabItem { Header = label, Content = Scroll(section), Style = StyleFor("SettingsTab") };
        AutomationProperties.SetName(tab, title);
        tabs.Items.Add(tab);
        return section;
    }

    private StackPanel SettingsGroup(Panel section, string title, bool inline = false)
    {
        var group = Stack();
        var heading = Text(title, 15, strong: true);
        heading.Margin = new Thickness(inline ? 0 : 5, 0, 0, 9);
        section.Children.Add(heading);
        if (inline)
        {
            section.Children.Add(new Border
            {
                Child = group, Padding = Space(0, 21), Margin = Space(0, 19),
                BorderBrush = Colour("Line"), BorderThickness = Space(0, 1)
            });
        }
        else section.Children.Add(new Border
        {
            Background = Colour("Subtle"), CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1), BorderBrush = Colour("Line"),
            Padding = new Thickness(16, 7, 16, 13), Margin = Space(0, 16), Child = group
        });
        return group;
    }

    private CheckBox SettingSwitch(Panel group, string title, string detail, bool enabled)
    {
        var label = Stack();
        label.Children.Add(Text(title, 13, strong: true));
        var description = Text(detail, 13, "Secondary");
        description.Margin = Space(3);
        label.Children.Add(description);
        var control = new CheckBox { Style = StyleFor("SettingSwitch"), Content = label, IsChecked = enabled };
        AutomationProperties.SetName(control, title);
        control.Checked += AnimateSwitch;
        control.Unchecked += AnimateSwitch;
        group.Children.Add(control);
        return control;
    }

    private static string Number(decimal amount) => amount.ToString("0.############################", CultureInfo.InvariantCulture);
    private static bool ParseNumber(string text, out decimal amount) =>
        decimal.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite |
            NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out amount) && amount is >= 0 and <= 100_000;

    private void SettingRow(Panel panel, string label, Control field)
    {
        var row = new Grid { MinHeight = 36, Margin = new Thickness(1,7,1,7) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.13,GridUnitType.Star) });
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
        MarkOpenMaterial();
        ResizeInspector();
        if (notesToggle is not null)
        {
            notesToggle.Background = showMeta ? Colour("Selected") : Brushes.Transparent;
            AutomationProperties.SetItemStatus(notesToggle, showMeta ? T("Open") : T("Closed"));
        }
        notesStatus = null;
        metaTimeline = null;
        metaScroll = null;
        noteSendButton = null;
        notesEditor = null;
        noteComposer = null;
        if (Inspector.Visibility != Visibility.Visible || workspace is not { } item)
        {
            InspectorHost.Content = null;
            return;
        }
        if (shownSource is { } reference)
        {
            InspectorTitle.Text = T("Source preview");
            InspectorHost.Content = Source(item, reference);
        }
        else if (showMeta)
        {
            InspectorTitle.Text = T("Study notes");
            InspectorHost.Content = Meta(item);
        }
        else InspectorHost.Content = null;
    }

    private UIElement Meta(Workspace item)
    {
        var content = new StackPanel { Margin = new Thickness(17, 19, 17, 12) };
        var noteSection = SettingsGroup(content, T("Workspace notes"), inline: true);
        var notes = Field(T("Notes on your study material"), item.Notes, NoteLimit);
        notesEditor = notes;
        notes.AcceptsReturn = true;
        notes.TextWrapping = TextWrapping.Wrap;
        notes.MinHeight = 110;
        notes.MaxHeight = 180;
        notes.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        notes.Margin = Space(7, 5);
        noteSection.Children.Add(notes);
        var noteActions = new DockPanel();
        var saveNotes = Button(T("Save now"), () => { if (FlushNotes()) Say(T("Study notes saved.")); }, "ToolbarButton");
        DockPanel.SetDock(saveNotes, Dock.Right);
        noteActions.Children.Add(saveNotes);
        notesStatus = Text(notesChanged ? T("Saving…") : T("Saved locally"), 12, "Muted");
        notesStatus.VerticalAlignment = VerticalAlignment.Center;
        noteActions.Children.Add(notesStatus);
        noteSection.Children.Add(noteActions);
        notes.TextChanged += (_, _) => ScheduleNotesSave(item, notes.Text);
        var noteChat = SettingsGroup(content, T("Notizchat"), inline: true);
        noteChat.Children.Add(Text(T("Der Notizchat hat seinen eigenen Verlauf. Deine Notizen werden nicht automatisch mitgesendet."), 12, "Secondary"));
        foreach (var message in item.Meta) noteChat.Children.Add(MessageView(item, message, compact: true));
        metaTimeline = new StackPanel();
        noteChat.Children.Add(metaTimeline);
        var composer = Field(T("Frage zu den Lernnotizen"), maxLength: 5_000);
        noteComposer = composer;
        Session(item).NotesChat.Bind(composer);
        composer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        composer.Margin = Space(9, 6);
        composer.AcceptsReturn = true;
        composer.TextWrapping = TextWrapping.Wrap;
        composer.MinHeight = 45;
        composer.MaxHeight = 140;
        noteChat.Children.Add(composer);
        async void SendNote() => await Send(composer, meta: true);
        BindChatKeys(composer, SendNote);
        var send = Button(T("Im Notizchat senden"), () =>
        {
            if (composer.IsReadOnly) pending?.Cancel();
            else SendNote();
        }, "PrimaryButton");
        noteSendButton = send;
        send.IsEnabled = !string.IsNullOrWhiteSpace(composer.Text);
        composer.TextChanged += (_, _) => UpdateSubmitButtons();
        send.ToolTip = ChatKeyboardHint + (EnglishTutor ?
            $"\nOpenAI receives up to {OpenAi.HistoryLimit} previous messages from the notes chat." :
            $"\nBis zu {OpenAi.HistoryLimit} frühere Nachrichten aus dem Notizchat werden an OpenAI mitgesendet.");
        noteChat.Children.Add(send);
        metaScroll = Scroll(content);
        return metaScroll;
    }

}
