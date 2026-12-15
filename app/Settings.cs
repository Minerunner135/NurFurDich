using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace NurFurDich;

public partial class MainWindow
{
    private const string SourceSharingDescription =
        "Applies to all workspaces. Tutor questions and exercises send selected text from the active workspace’s PDFs to OpenAI. Use /general in chat to allow outside knowledge for one answer.";

    private Func<bool>? settingsDirty;

    private bool AllowLeaveSettings()
    {
        if (page != "Settings" || settingsDirty?.Invoke() != true) return true;
        if (!Confirm(T("Discard changes?"), T("Your changes to the tutor, privacy or backup settings have not been saved."), T("Discard"), T("Keep editing")))
            return false;
        // A subsequent transfer or navigation may still fail. Leave a clean, usable editor in that case.
        PageHost.Content = Settings();
        return true;
    }

    private UIElement Settings()
    {
        var settings = store.Data.Api;
        var layout = new DockPanel { Margin = new Thickness(25, 21, 22, 6), MaxWidth = 800 };
        var title = Text(T("Settings"), 25, strong:true);
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        var bar = new DockPanel { Margin = Space(0, 17) };
        var tools = LanguageActions();
        DockPanel.SetDock(tools, Dock.Right);
        bar.Children.Add(tools);
        title.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(title);
        DockPanel.SetDock(bar, Dock.Top);
        layout.Children.Add(bar);
        var content = new DockPanel();
        layout.Children.Add(content);
        var tabs = new TabControl { Style = StyleFor("SettingsTabs") };
        var tutor = SettingsTab(tabs, "Tutor", SymbolKind.Chat);
        var sharing = SettingsTab(tabs, T("Privacy"), SymbolKind.Lock);
        var backups = SettingsTab(tabs, T("Backups"), SymbolKind.Library);
        tabs.SelectedIndex = settingsSection;
        var connection = SettingsGroup(tutor, T("Tutor connection"));
        var mode = new ComboBox
        {
            ItemsSource = new[] { T("OpenAI API key"), T("ChatGPT plan (Work & Codex)") },
            SelectedIndex = settings.UseChatGptPlan ? 1 : 0,
            MinHeight = 34
        };
        AutomationProperties.SetName(mode, T("Tutor connection mode"));
        SettingRow(connection, T("Connection"), mode);
        var apiFields = Stack();
        connection.Children.Add(apiFields);
        var planFields = Stack();
        connection.Children.Add(planFields);
        bool storedKey = false;
        bool vaultAvailable = true;
        bool removeKey = false;
        try { storedKey = keys.HasKey(); }
        catch (Exception) { vaultAvailable = false; }
        var key = new PasswordBox { MinHeight = 35, MaxLength = 480, IsEnabled = vaultAvailable };
        AutomationProperties.SetName(key, T("OpenAI API key"));
        SettingRow(apiFields, T("API key"), key);
        var keyRow = new DockPanel { Margin = Space(5, 4) };
        var remove = Button(T("Remove API key"), style: "DangerButton");
        remove.Visibility = storedKey ? Visibility.Visible : Visibility.Collapsed;
        remove.Padding = new Thickness(9, 3, 9, 3);
        remove.MinHeight = 26;
        DockPanel.SetDock(remove, Dock.Right);
        keyRow.Children.Add(remove);
        var keyStatus = Text(!vaultAvailable ? T("Windows Credential Manager is unavailable.") :
            storedKey ? T("Saved in Windows Credential Manager. Leave blank to keep it.") : T("No API key saved."), 12, "Muted");
        keyStatus.VerticalAlignment = VerticalAlignment.Center;
        keyRow.Children.Add(keyStatus);
        apiFields.Children.Add(keyRow);
        var model = Field(T("OpenAI model ID"), settings.Model, 100);
        var budget = Field(T("Monthly budget in USD"), Number(settings.Budget), 14);
        var input = Field(T("Input price in USD per million tokens"), Number(settings.InputPrice), 14);
        var output = Field(T("Output price in USD per million tokens"), Number(settings.OutputPrice), 14);
        SettingRow(apiFields, T("Model ID"), model);
        var billing = Stack();
        tutor.Children.Add(billing);
        var limits = SettingsGroup(billing, T("Spending controls"));
        SettingRow(limits, T("Monthly budget in USD"), budget);
        SettingRow(limits, T("Input in USD per million tokens"), input);
        SettingRow(limits, T("Output in USD per million tokens"), output);
        BudgetSummary(limits);
        var limitNote = Text(T("Enter the prices for your model. This local limit applies to the current library and UTC month."), 12, "Secondary");
        limitNote.TextWrapping = TextWrapping.Wrap;
        limits.Children.Add(limitNote);
        var accountStatus = Text(T("Sign in to use your ChatGPT Work and Codex allowance."), 12, "Muted");
        accountStatus.Margin = Space(12, 8);
        planFields.Children.Add(accountStatus);
        var modelPicker = new ComboBox { MinHeight = 34, IsEnabled = false };
        void ShowSavedModel()
        {
            var slug = settings.ChatGptModel;
            modelPicker.ItemsSource = new[] { new ChatGptModel(slug, string.IsNullOrWhiteSpace(slug) ? T("Automatic") : slug) };
            modelPicker.SelectedIndex = 0;
            modelPicker.IsEnabled = false;
        }
        ShowSavedModel();
        AutomationProperties.SetName(modelPicker, T("ChatGPT model"));
        SettingRow(planFields, T("ChatGPT model"), modelPicker);
        var planActions = new WrapPanel { Margin = Space(8, 10) };
        var cancelLogin = Button(T("Cancel"), () => pending?.Cancel());
        cancelLogin.Visibility = Visibility.Collapsed;
        var signIn = Button(T("Continue with ChatGPT"), style: "PrimaryButton");
        var refresh = Button(T("Load available models"));
        var signOut = Button(T("Sign out"));
        foreach (var action in new[] { signIn, refresh, signOut, cancelLogin })
        {
            action.Margin = new Thickness(0, 0, 8, 4);
            planActions.Children.Add(action);
        }
        refresh.Visibility = signOut.Visibility = Visibility.Collapsed;
        planFields.Children.Add(planActions);
        var planNote = Text(T("Eligible requests use your shared allowance or credits authorised in ChatGPT. ") +
            T("Manage limits in ChatGPT Settings → Usage."), 12, "Secondary");
        planNote.TextWrapping = TextWrapping.Wrap;
        planFields.Children.Add(planNote);

        var privacy = SettingsGroup(sharing, T("Data sent to OpenAI"));
        var shareSources = SettingSwitch(privacy, T("Document source search"),
            T(SourceSharingDescription), settings.ShareSources);
        var contextLabel = Text(T("Chat history"), 13, strong: true);
        contextLabel.Margin = Space(12, 3);
        privacy.Children.Add(contextLabel);
        privacy.Children.Add(Text(GermanUi ?
            $"Mit jeder Anfrage werden bis zu {OpenAi.HistoryLimit} frühere Nachrichten aus diesem Chat an OpenAI gesendet. Der Notizchat hat einen eigenen Verlauf." :
            $"Every tutor request sends up to {OpenAi.HistoryLimit} earlier messages from the current chat " +
            T("to OpenAI. The notes chat uses its own history."), 13, "Secondary"));
        var local = SettingsGroup(sharing, T("On this device"));
        local.Children.Add(Text(T("Your workspaces, chats, notes and imported materials are stored locally. Unsent chat drafts stay in memory until you close the app."), 13, "Secondary"));
        var dataFolder = Path.GetDirectoryName(store.StatePath)!;
        var path = Field(T("Local data folder"), dataFolder, 0);
        path.IsReadOnly = true;
        path.Margin = Space(12, 5);
        path.ToolTip = dataFolder;
        local.Children.Add(path);
        local.Children.Add(Text(T("Select the path to copy it. ZIP backups include original files, memory and study results. Credentials stay out of backups."), 12, "Muted"));
        var actions = new DockPanel { Margin = new Thickness(0, 12, 8, 16) };
        var save = Button(T("Save settings"), style: "PrimaryButton");
        AutomationProperties.SetName(save, T("Save settings"));
        DockPanel.SetDock(save, Dock.Right);
        actions.Children.Add(save);
        var changeLabel = Text("", 13, "Muted");
        changeLabel.VerticalAlignment = VerticalAlignment.Center;
        changeLabel.Margin = new Thickness(8, 0, 16, 0);
        AutomationProperties.SetLiveSetting(changeLabel, AutomationLiveSetting.Polite);
        actions.Children.Add(changeLabel);
        DockPanel.SetDock(actions, Dock.Bottom);
        content.Children.Add(actions);
        content.Children.Add(tabs);
        CheckBox? automatic = null;
        var dailyBefore = store.Data.DailyBackups;
        var initiallyEnabled = workspace is not null && dailyBefore.Contains(workspace.Id);
        var backupsGroup = SettingsGroup(backups, T("Workspace backups"));
        AddRow(backupsGroup, T("Restore a workspace"), T("Open a ZIP backup as a separate workspace."),
            T("Restore ZIP"), RestoreWorkspace);
        AddConflictRecovery(backupsGroup);
        if (workspace is { } item)
        {
            AddRow(backupsGroup, item.Name, T("Save study records, chats, notes, memory and original files in one ZIP."), T("Export ZIP"),
                () => ExportWorkspace(item));
            automatic = DailyOptions(item, backups);
            automatic.Click += (_, _) => Changed();
            var deletion = SettingsGroup(backups, T("Remove workspace"));
            AddRow(deletion, item.Name, T("Permanently delete this workspace and its copies of imported files."), T("Delete…"),
                () => DeleteWorkspace(item), destructive: true);
        }
        bool KeyTyped()
        {
            using var password = key.SecurePassword;
            return password.Length > 0;
        }
        bool ApiFieldsChanged() => model.Text.Trim() != settings.Model || budget.Text != Number(settings.Budget) ||
            input.Text != Number(settings.InputPrice) || output.Text != Number(settings.OutputPrice);
        bool HasChanges() => (automatic?.IsChecked == true) != initiallyEnabled || mode.SelectedIndex != (settings.UseChatGptPlan ? 1 : 0) ||
            settings.ShareSources != (shareSources.IsChecked == true) || removeKey || KeyTyped() || ApiFieldsChanged() ||
            (modelPicker.SelectedItem is ChatGptModel choice && choice.Slug != settings.ChatGptModel);
        settingsDirty = HasChanges;
        void Changed()
        {
            var dirty = HasChanges();
            save.IsEnabled = dirty && !Busy;
            actions.Visibility = settingsSection == 2 && !dirty ? Visibility.Collapsed : Visibility.Visible;
            changeLabel.Foreground = Colour("Muted");
            changeLabel.Text = dirty ? T("Unsaved changes") : "";
        }
        void Problem(string detail, Control field)
        {
            tabs.SelectedIndex = 0;
            mode.SelectedIndex = 0;
            field.BringIntoView();
            field.Focus();
            changeLabel.Text = detail;
            changeLabel.Foreground = Colour("Error");
        }
        signIn.Click += (_, _) => RunPlanAction(T("Complete sign-in in your browser."), async cancel =>
        {
            await chatGpt.Connect(cancel);
            await LoadModels(cancel);
        });
        refresh.Click += (_, _) => RunPlanAction(T("Loading ChatGPT models."), LoadModels);
        signOut.Click += (_, _) => RunPlanAction(T("Signing out of ChatGPT."), async cancel =>
        {
            var revoked = await chatGpt.Disconnect(cancel);
            ShowSavedModel();
            await ShowAccount();
            Say(revoked ? T("Signed out of ChatGPT.") :
                T("Signed out locally. Open ChatGPT Settings → Security and login to disconnect the app remotely."), !revoked);
        });
        save.Click += (_, _) =>
        {
            if (Busy || !HasChanges()) return;
            var usePlan = mode.SelectedIndex == 1;
            var limit = settings.Budget;
            var inPrice = settings.InputPrice;
            var outPrice = settings.OutputPrice;
            if (ApiFieldsChanged() || KeyTyped() || (!usePlan && settings.UseChatGptPlan))
            {
                if (string.IsNullOrWhiteSpace(model.Text))
                { Problem(T("Enter the model ID."), model); return; }
                if (!ParseNumber(budget.Text, out limit) || limit <= 0)
                { Problem(T("Enter a monthly limit above zero in USD."), budget); return; }
                if (!ParseNumber(input.Text, out inPrice) || inPrice <= 0)
                { Problem(T("Enter the input price above zero in USD."), input); return; }
                if (!ParseNumber(output.Text, out outPrice) || outPrice <= 0)
                { Problem(T("Enter the output price above zero in USD."), output); return; }
                if (key.Password.Any(char.IsWhiteSpace))
                { Problem(T("The API key cannot contain spaces or line breaks."), key); return; }
                if (usePlan && KeyTyped())
                { Problem(T("Save or clear the entered key before switching to ChatGPT."), key); return; }
            }
            var changed = new ApiSettings
            {
                UseChatGptPlan = usePlan,
                ChatGptModel = (modelPicker.SelectedItem as ChatGptModel)?.Slug ?? settings.ChatGptModel,
                Model = model.Text.Trim(), Budget = limit, InputPrice = inPrice, OutputPrice = outPrice,
                ShareSources = shareSources.IsChecked == true
            };
            bool dailyChanged = (automatic?.IsChecked == true) != initiallyEnabled;
            if (dailyChanged && workspace is { } active)
            {
                var updated = new HashSet<Guid>(dailyBefore);
                if (initiallyEnabled) updated.Remove(active.Id);
                else updated.Add(active.Id);
                store.Data.DailyBackups = updated;
            }
            store.Data.Api = changed;
            if (!Save())
            {
                store.Data.Api = settings;
                store.Data.DailyBackups = dailyBefore;
                return;
            }
            try
            {
                if (removeKey) keys.Delete();
                else if (KeyTyped()) keys.Save(key.Password);
            }
            catch (Exception)
            {
                store.Data.Api = settings;
                store.Data.DailyBackups = dailyBefore;
                if (Save()) Problem(T("Windows Credential Manager could not update the key. Check access and try again."), key);
                return;
            }
            key.Clear();
            Render();
            Say(T("Settings saved."));
            if (dailyChanged) CheckDailyCopies(restart: true);
        };
        remove.Click += (_, _) =>
        {
            removeKey = !removeKey;
            key.IsEnabled = !removeKey;
            remove.Content = removeKey ? T("Keep API key") : T("Remove API key");
            keyStatus.Text = removeKey ? T("The saved key will be removed when you save.") : T("Saved in Windows Credential Manager.");
            Changed();
        };
        tabs.SelectionChanged += (_, args) =>
        {
            if (args.Source != tabs) return;
            settingsSection = tabs.SelectedIndex;
            if (tabs.SelectedContent is UIElement pane) Reveal(pane, 4);
            Changed();
        };
        mode.SelectionChanged += (_, _) => { UpdateMode(); Changed(); };
        foreach (var field in new[] { model, budget, input, output }) field.TextChanged += (_, _) => Changed();
        key.PasswordChanged += (_, _) => Changed();
        modelPicker.SelectionChanged += (_, _) => Changed();
        shareSources.Click += (_, _) => Changed();
        UpdateMode();
        Changed();
        return layout;

        void UpdateMode()
        {
            var usePlan = mode.SelectedIndex == 1;
            apiFields.Visibility = billing.Visibility = usePlan ? Visibility.Collapsed : Visibility.Visible;
            planFields.Visibility = usePlan ? Visibility.Visible : Visibility.Collapsed;
            if (usePlan) _ = ShowAccount();
        }

        async Task ShowAccount()
        {
            try
            {
                var account = await chatGpt.Account();
                refresh.Visibility = signOut.Visibility = account is null ? Visibility.Collapsed : Visibility.Visible;
                signIn.Visibility = account is null ? Visibility.Visible : Visibility.Collapsed;
                accountStatus.Text = account is null ? T("Sign in to use your ChatGPT Work and Codex allowance.")
                    : GermanUi ? $"Angemeldet als {account}" : $"Signed in as {account}";
            }
            catch (Exception) { accountStatus.Text = T("The saved ChatGPT session could not be read."); }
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
            Say(models.Length > 0 ? T("Select a model and save your settings.") : T("ChatGPT returned no available models."));
        }

        async void RunPlanAction(string status, Func<CancellationToken, Task> action)
        {
            if (Busy) return;
            using var operation = new CancellationTokenSource();
            pending = operation;
            cancelLogin.Visibility = Visibility.Visible;
            mode.IsEnabled = false;
            Changed();
            foreach (Button button in planActions.Children)
                button.IsEnabled = button == cancelLogin;
            Say(status, ongoing: true);
            try { await action(operation.Token); }
            catch (OperationCanceledException)
            {
                Say(operation.IsCancellationRequested ? T("ChatGPT operation cancelled.") : T("The ChatGPT operation timed out."), true);
            }
            catch (InvalidOperationException error) { Say(T(error.Message), true); }
            catch (Exception) { Say(T("The ChatGPT connection could not be completed. Please try again."), true); }
            finally
            {
                pending = null;
                CompleteDeferredClose();
                cancelLogin.Visibility = Visibility.Collapsed;
                mode.IsEnabled = true;
                Changed();
                foreach (Button button in planActions.Children) button.IsEnabled = true;
            }
        }
    }

}
