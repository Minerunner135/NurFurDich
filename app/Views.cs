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
        var content = Column("Your study library", "Create a workspace to keep a course’s PDFs, notes and conversations together.");
        var actions = new WrapPanel();
        var create = Button("Create workspace", CreateWorkspace, "PrimaryButton");
        create.Margin = new Thickness(0, 0, 8, 8);
        actions.Children.Add(create);
        actions.Children.Add(Button("Restore from ZIP", RestoreWorkspace));
        content.Children.Add(actions);
        return Scroll(content);
    }

    private UIElement Chat(Workspace item)
    {
        var shell = new Grid();
        shell.RowDefinitions.Add(new RowDefinition());
        shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var reading = new StackPanel { Margin = new Thickness(22, 24, 22, 12), MaxWidth = 720 };
        var timeline = Scroll(reading);
        chatTimeline = reading;
        chatScroll = timeline;
        shell.Children.Add(timeline);
        if (chat is null || chat.Messages.Count == 0)
        {
            var welcome = Stack();
            welcome.VerticalAlignment = VerticalAlignment.Center;
            welcome.HorizontalAlignment = HorizontalAlignment.Center;
            var title = Text("Was möchtest du lernen?", 22, strong: true);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            welcome.Children.Add(title);
            var next = item.Materials.Count == 0
                ? Button("PDF anhängen", () => Import(item))
                : Button("Unterlagen öffnen", () => Navigate("Materials"));
            next.HorizontalAlignment = HorizontalAlignment.Center;
            next.Margin = Space(16);
            welcome.Children.Add(next);
            shell.Children.Add(welcome);
            reading.LayoutUpdated += (_, _) => welcome.Visibility =
                reading.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            foreach (var message in chat.Messages)
                AppendMessage(reading, item, message);
            timeline.Loaded += (_, _) => timeline.ScrollToEnd();
        }

        var composerArea = new StackPanel { MaxWidth = 720, Margin = new Thickness(24, 8, 24, 15) };
        Grid.SetRow(composerArea, 1);
        shell.Children.Add(composerArea);
        var panel = Stack();
        var frame = new Border { Background = Colour("Surface"), BorderBrush = Colour("Border"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 8, 10, 8), Child = panel };
        composerArea.Children.Add(frame);
        var inputArea = new Grid();
        panel.Children.Add(inputArea);
        var controls = new DockPanel { Margin = Space(6), LastChildFill = false };
        panel.Children.Add(controls);
        var attach = Button("\uE723", () => Import(item), "IconButton");
        attach.FontFamily = new FontFamily("Segoe MDL2 Assets");
        AutomationProperties.SetName(attach, "PDF anhängen");
        attach.ToolTip = "PDF anhängen";
        controls.Children.Add(attach);
        var apiSettings = store.Data.Api;
        var modelName = apiSettings.UseChatGptPlan ?
            (string.IsNullOrEmpty(apiSettings.ChatGptModel) ? "ChatGPT" : apiSettings.ChatGptModel) : apiSettings.Model;
        var model = Button(modelName + "  ›", () => Navigate("Settings"), "NavButton");
        model.ToolTip = "Modelleinstellungen öffnen";
        controls.Children.Add(model);
        var send = Button("↑", () => Send(), "PrimaryButton");
        send.Width = 32;
        send.Padding = new Thickness(0);
        send.IsEnabled = !string.IsNullOrWhiteSpace(draft);
        send.ToolTip = "Senden · Ctrl+Enter";
        AutomationProperties.SetName(send, "Nachricht senden");
        DockPanel.SetDock(send, Dock.Right);
        controls.Children.Add(send);
        var editor = Field("Nachricht an den Tutor", draft, 10_000);
        composer = editor;
        editor.AcceptsReturn = true;
        editor.TextWrapping = TextWrapping.Wrap;
        editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        editor.MinHeight = 30;
        editor.MaxHeight = 125;
        editor.Padding = new Thickness(6,4,5,4);
        editor.Background = Brushes.Transparent;
        editor.BorderThickness = new Thickness(0);

        inputArea.Children.Add(editor);
        var placeholder = Text("Frag etwas zu deinen Unterlagen …", 13, "Muted");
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
        var name = Text(message.Role, 13, "Text", true);
        name.Margin = Space(0, 6);
        bubble.Children.Add(name);

        bubble.Children.Add(MessageBody(message, compact));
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
                var label = new StackPanel();
                label.Children.Add(Text($"PDF    /    Seite {link.Page}", 11, "Muted"));
                var fileName = Text(source.Name, 13);
                fileName.TextTrimming = TextTrimming.CharacterEllipsis;
                fileName.TextWrapping = TextWrapping.NoWrap;
                label.Children.Add(fileName);
                button.Content = label;
                AutomationProperties.SetName(button, $"{source.Name}, Page {link.Page}");
                sources.Children.Add(button);
            }
            bubble.Children.Add(sources);
        }
        reading.Children.Add(bubble);
    }

    private UIElement MessageBody(ChatMessage message, bool compact)
    {
        var document = new FlowDocument
        {
            PagePadding = new Thickness(0), Foreground = Colour("Text"), FontFamily = FontFamily,
            FontSize = compact ? 13 : 15, LineHeight = compact ? 20 : 25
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
        AutomationProperties.SetName(viewer, "Nachricht von " + (message.Role == "You" ? "Du" : message.Role));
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
            AddRow(content, "▤  " + material.Name, $"{material.Pages.Count} {(material.Pages.Count == 1 ? "page" : "pages")} · {material.Pages.Count(s => s.Length > 0)} with text",
                "Open", () => OpenSource(new SourceRef(material.Id, 1)));
        }
        return Scroll(content);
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

    private UIElement McpSettings()
    {
        var content = Column("MCP tools", "Manage the tools available to the tutor in Lernchat.");
        var detail = Text("Search PDF sources", 16, strong: true);
        detail.Margin = Space(4, 6);
        content.Children.Add(detail);
        content.Children.Add(Text("The tool reads PDFs in the active workspace. Selected text excerpts are sent to OpenAI so the tutor can cite their original pages.", 13, "Secondary"));
        var status = Text("Status: " + McpStatus, 13, "Secondary");
        status.Margin = Space(10);
        content.Children.Add(status);
        var toggle = new CheckBox { Content = "Enable MCP source search", IsChecked = store.Data.Api.ShareSources };
        toggle.Click += (_, _) =>
        {
            if (Busy) return;
            var previous = store.Data.Api.ShareSources;
            store.Data.Api.ShareSources = toggle.IsChecked == true;
            if (Save())
            {
                status.Text = "Status: " + McpStatus;
                Say(store.Data.Api.ShareSources ? "MCP source sharing enabled." : "MCP source sharing disabled.");
            }
            else
            {
                store.Data.Api.ShareSources = previous;
                toggle.IsChecked = previous;
            }
        };
        content.Children.Add(toggle);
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
        content.Children.Add(connection);
        var back = Button("Zum Lernchat", () => Navigate("Lernchat"));
        back.HorizontalAlignment = HorizontalAlignment.Left;
        back.Margin = Space(10);
        content.Children.Add(back);
        return Scroll(content);
    }

    private UIElement Settings()
    {
        var settings = store.Data.Api;
        var content = Column("Connection and sharing", "");
        var connection = Text("OpenAI connection", 14, strong: true);
        connection.Margin = Space(18,7);
        content.Children.Add(connection);
        var mode = new ComboBox
        {
            ItemsSource = new[] { "OpenAI API key", "ChatGPT plan (Work & Codex)" },
            SelectedIndex = settings.UseChatGptPlan ? 1 : 0,
            MinHeight = 34
        };
        AutomationProperties.SetName(mode, "Tutor connection mode");
        SettingRow(content, "Tutor connection mode", mode);
        var apiFields = Stack();
        content.Children.Add(apiFields);
        var planFields = Stack();
        content.Children.Add(planFields);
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
        var limits = Text("Spending controls", 14, strong: true);
        limits.Margin = Space(18,7);
        apiFields.Children.Add(limits);
        SettingRow(apiFields, "Monthly budget in USD", budget);
        SettingRow(apiFields, "Input in USD per million tokens", input);
        SettingRow(apiFields, "Output in USD per million tokens", output);
        var usage = Text($"Estimated usage and pending reservations this month · {api.Used:0.0000} USD", 12, "Muted");
        usage.Margin = Space(10, 5);
        apiFields.Children.Add(usage);
        apiFields.Children.Add(Text("Use the current standard prices for your model. The local cap applies to requests from this installation.", 12, "Secondary"));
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

        var shareSources = new CheckBox
        {
            IsChecked = settings.ShareSources,
            Content = "Enable MCP source search and share relevant PDF excerpts with OpenAI"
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
        return Scroll(content);

        void UpdateMode()
        {
            apiFields.Visibility = remove.Visibility = settings.UseChatGptPlan ? Visibility.Collapsed : Visibility.Visible;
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
        content.Children.Add(Text(item.Materials.Count == 1 ? "1 PDF" : $"{item.Materials.Count} PDFs", 12, "Muted"));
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
        var noteHeading = Text("Notizchat", 14, strong: true);
        noteHeading.Margin = Space(20, 6);
        content.Children.Add(noteHeading);
        content.Children.Add(Text("Besprich deine Unterlagen und speichere die Änderungen, die du behalten möchtest.", 12, "Secondary"));
        foreach (var message in item.Meta) AppendMessage(content, item, message, compact: true);
        metaTimeline = new StackPanel();
        content.Children.Add(metaTimeline);
        var composer = Field("Frage zu den Lernnotizen", maxLength: 5_000);
        composer.Margin = Space(9, 6);
        composer.AcceptsReturn = true;
        composer.TextWrapping = TextWrapping.Wrap;
        composer.MinHeight = 45;
        composer.MaxHeight = 140;
        content.Children.Add(composer);
        content.Children.Add(Button("Im Notizchat senden", () => Send(meta: true, entered: composer.Text), "PrimaryButton"));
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
