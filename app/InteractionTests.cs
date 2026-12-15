using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NurFurDich;

public partial class MainWindow
{
    private static IEnumerable<T> FindControls<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var found in FindControls<T>(child)) yield return found;
    }

    private static void Press(DependencyObject root, string name)
    {
        var button = FindControls<Button>(root).Single(b => AutomationProperties.GetName(b) == name);
        if (!button.IsEnabled) throw new InvalidOperationException($"{name} is unexpectedly disabled.");
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static async Task WaitFor(Func<bool> ready, string failure)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while (!ready())
        {
            if (limit.IsCancellationRequested) throw new InvalidOperationException(failure);
            await Task.Delay(25);
        }
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static void CaptureWindow(Window window, string output)
    {
        window.UpdateLayout();
        // Exercise the same names exposed by WPF to assistive technology on each captured screen.
        foreach (var control in FindControls<Control>(window).Where(c => c.IsVisible && c.IsEnabled &&
            c is ButtonBase or TextBoxBase or ComboBox or PasswordBox or TabItem))
        {
            var name = UIElementAutomationPeer.CreatePeerForElement(control)?.GetName();
            if (string.IsNullOrWhiteSpace(name) || name.StartsWith("System.Windows.", StringComparison.Ordinal))
                throw new InvalidOperationException($"Missing accessible name for {control.GetType().Name} in {Path.GetFileName(output)}.");
        }
        var surface = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(surface.ActualWidth), (int)Math.Ceiling(surface.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(surface);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(output);
        encoder.Save(stream);
    }

    internal static async Task VerifyRecovery(string root, string captures)
    {
        var library = Path.Combine(root, "Recovery test");
        var store = new StudyStore(library);
        var item = new Workspace { Name = "Restored course", Notes = "Saved note" };
        var pdf = new byte[] { 12, 27, 15, 91 };
        var material = new Material { Name = "Sample.pdf", Pages = ["Notes"],
            Hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pdf)) };
        store.Data.Workspaces.Add(item);
        store.CommitImport(item, [(material, pdf)]);
        var archive = Path.Combine(library, "Test course.zip");
        store.Export(item, archive);
        var before = File.ReadAllBytes(store.StatePath);
        try
        {
            StudyStore.RecoverLibrary(library, archive, CancellationToken.None);
            throw new Exception("A healthy library was replaced during recovery.");
        }
        catch (InvalidOperationException) { }
        if (!File.ReadAllBytes(store.StatePath).SequenceEqual(before)) throw new Exception("The healthy state changed.");
        using (var locked = File.Open(store.StatePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            try { _ = new StudyStore(library); throw new Exception("A locked library was treated as empty."); }
            catch (IOException error)
            {
                var dialog = new StorageRecovery(library, error);
                dialog.Show();
                if (dialog.Choose.Visibility != Visibility.Collapsed) throw new Exception("A locked file triggered replacement options.");
                dialog.Retry.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                if (dialog.IsVisible || !dialog.RetryRequested) throw new Exception("Retry did not return to startup.");
            }
        }
        foreach (var badState in new[] { "{}", "{\"Workspaces\":null}", "{\"Workspaces\":[null]}",
            "{\"Workspaces\":[{\"Name\":\"Broken\",\"Chats\":[{\"Messages\":null}]}]}" })
        {
            File.WriteAllText(store.StatePath, badState);
            try { _ = new StudyStore(library); throw new Exception("Invalid library data opened as a new library."); }
            catch (InvalidDataException) { }
            if (File.ReadAllText(store.StatePath) != badState) throw new Exception("The invalid library was changed.");
        }
        var damaged = before[..(before.Length / 2)];
        File.WriteAllBytes(store.StatePath, damaged);
        InvalidDataException failure;
        try { _ = new StudyStore(library); throw new Exception("A damaged file was silently reset."); }
        catch (InvalidDataException error) { failure = error; }
        var recovery = new StorageRecovery(library, failure);
        recovery.Show();
        recovery.SelectBackup(archive);
        recovery.Location.Text = "Documents  \\  NurFurDich-Data";
        CaptureWindow(recovery, Path.Combine(captures, "recovery.png"));
        recovery.Choose.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        if (recovery.BackupPanel.IsVisible || !File.ReadAllBytes(store.StatePath).SequenceEqual(damaged))
            throw new Exception("Cancelling a recovery changed the library.");
        var invalid = Path.Combine(library, "Empty.zip");
        File.WriteAllText(invalid, "damaged");
        recovery.SelectBackup(invalid);
        recovery.Restore.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await WaitFor(() => recovery.Status.IsVisible, "The bad backup did not produce an error.");
        if (!File.ReadAllBytes(store.StatePath).SequenceEqual(damaged))
            throw new Exception("Using an invalid backup changed the original file.");
        recovery.SelectBackup(archive);
        recovery.Restore.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await WaitFor(() => !recovery.IsVisible || recovery.Status.IsVisible, "Recovery never finished.");
        if (recovery.Recovered is null) throw new Exception("Could not recover the test library. " + recovery.Status.Text);
        var result = new StudyStore(library).Data.Workspaces.Single();
        var kept = Directory.GetFiles(library, "Workspaces-unreadable-*.json").Single();
        if (!File.ReadAllBytes(kept).SequenceEqual(damaged) || result.Id == item.Id ||
            result.Notes != item.Notes || result.Name != item.Name || !File.ReadAllBytes(store.PdfPath(material.Id)).SequenceEqual(pdf) ||
            !File.ReadAllBytes(store.PdfPath(result.Materials.Single().Id)).SequenceEqual(pdf) ||
            Directory.GetFiles(Path.Combine(library, "PDF")).Length != 2)
            throw new Exception("Recovery lost the original data or left a partial workspace behind.");
    }

    private void CheckDialog(string root, Action open, string title, string confirm, string? name = null, string? capture = null,
        bool allowBlank = false)
    {
        bool handled = false;
        Exception? failure = null;
        _ = Dispatcher.InvokeAsync(async () =>
        {
            Window? dialog = null;
            try
            {
                dialog = OwnedWindows.Cast<Window>().Single();
                if (dialog.WindowStyle != WindowStyle.None || dialog.Title != title)
                    throw new InvalidOperationException("The wrong dialog opened.");
                if (name is not null)
                {
                    var field = FindControls<TextBox>(dialog).Single();
                    field.Text = "   ";
                    if (FindControls<Button>(dialog).Single(b => Equals(b.Content, confirm)).IsEnabled != allowBlank)
                        throw new InvalidOperationException("Unexpected validation for an empty field in " + title);
                    field.Text = name;
                }
                if (capture is not null)
                {
                    await Task.Delay(230);
                    CaptureWindow(dialog, Path.Combine(root, capture));
                }
                var button = FindControls<Button>(dialog).Single(b => Equals(b.Content, confirm) ||
                    AutomationProperties.GetName(b) == confirm);
                if (!button.IsEnabled) throw new InvalidOperationException("The requested dialog action is disabled.");
                handled = true;
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
            catch (Exception error) { failure = error; }
            finally { if (dialog?.IsVisible == true) dialog.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        open();
        if (!handled || failure is not null) throw new InvalidOperationException("Dialog failed: " + title, failure);
    }

    internal void VerifyFirstRunActions(string root)
    {
        if (workspace is not null || store.Data.Workspaces.Count != 0 || page != "Home")
            throw new InvalidOperationException("A fresh installation must be empty.");
        void Modal(Action open, string title, string confirm, string? name = null, string? capture = null) =>
            CheckDialog(root, open, title, confirm, name, capture);

        Modal(() => Press(PageHost, "Create workspace"), "Create workspace", "Create", "  Systemtechnik  ", "create-workspace.png");
        if (page != "Lernchat" || workspace?.Name != "Systemtechnik" || store.Data.ActiveWorkspace != workspace.Id)
            throw new InvalidOperationException("The first workspace did not open.");
        var created = workspace;
        NewChatButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var createdChat = chat ?? throw new InvalidOperationException("The plus button did not create a conversation.");
        Modal(() => RenameChat(createdChat), "Chat umbenennen", "Speichern", "  Adressierung  ");
        if (createdChat.Title != "Adressierung") throw new InvalidOperationException("Rename chat failed.");
        Modal(() => ConfirmDeleteChat(createdChat), "Chat löschen", "Abbrechen");
        if (!created.Chats.Contains(createdChat)) throw new InvalidOperationException("Cancelling chat deletion was ignored.");
        Modal(() => ConfirmDeleteChat(createdChat), "Chat löschen", "Löschen", capture: "delete-chat.png");
        if (created.Chats.Count != 0 || chat is not null) throw new InvalidOperationException("The last chat was not removed.");
        Navigate("Home");
        var workspaceCard = FindControls<Button>(PageHost).Single(button => button.Tag == created);
        var rename = workspaceCard.ContextMenu.Items.OfType<MenuItem>().Single(entry => Equals(entry.Header, "Rename"));
        Modal(() => rename.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)), "Rename workspace", "Save", "Netzwerktechnik");
        if (new StudyStore(Path.GetDirectoryName(store.StatePath)!).Data.Workspaces.Single().Name != "Netzwerktechnik")
            throw new InvalidOperationException("Rename workspace was not saved.");
        CaptureForReview("Home", Path.Combine(root, "single-workspace.png"));
        Navigate("Settings");
        FindControls<ComboBox>(PageHost).Single(c => AutomationProperties.GetName(c) == "Tutor connection mode").SelectedIndex = 1;
        Modal(() => DeleteWorkspace(created), "Delete workspace", "Cancel");
        if (!store.Data.Workspaces.Contains(created) || settingsDirty?.Invoke() != true)
            throw new InvalidOperationException("Cancelling workspace deletion removed the workspace or unsaved settings.");
        Modal(() => Navigate("Home"), "Discard changes?", "Keep editing");
        if (page != "Settings" || settingsDirty?.Invoke() != true)
            throw new InvalidOperationException("The settings editor lost pending changes.");
        Modal(() => Navigate("Home"), "Discard changes?", "Discard");
        Modal(() => DeleteWorkspace(created), "Delete workspace", "Delete workspace");
        if (store.Data.Workspaces.Count != 0 || workspace is not null || page != "Home")
            throw new InvalidOperationException("Deleting the only workspace did not restore the initial home.");
    }

    internal void VerifyOverview(string root)
    {
        // All samples live in the disposable self-test profile. Never touch a real library.
        var item = store.Data.Workspaces.First();
        var routing = item.Chats.Single();
        item.Chats.Add(new Conversation { Title = "Subnetze berechnen",
            Messages = { new ChatMessage("Tutor", "Ein **/24-Netz** hat 256 Adressen.\n\nWir beginnen mit der Netzadresse.", []) } });
        item.Chats.Add(new Conversation { Title = "DNS einfach erklärt",
            Messages = { new ChatMessage("Tutor", "DNS übersetzt einen Namen in eine IP-Adresse.", []) } });
        var original = item.Materials[0];
        var extra = new Material { Name = "Subnetting.pdf", Pages = ["Subnetze berechnen"] };
        var dns = new Material { Name = "DNS-Grundlagen.pdf", Pages = ["Namensauflösung beschreiben"] };
        item.Materials.AddRange([extra, dns]);
        item.Notes = "Ein Switch verbindet Geräte im selben Netz. Ein Router verbindet verschiedene Netze.\n\nFür die nächste Übung die Subnetzmaske bestimmen.";
        item.LearningPlan = new([original.Id, extra.Id, dns.Id],
        [
            new("LB 1", "Router und Switch unterscheiden", [new(new(original.Id,1),"text",original.Pages[0],0)]),
            new("LB 1", extra.Pages[0], [new(new(extra.Id,1),"text",extra.Pages[0],0)]),
            new("LB 2", dns.Pages[0], [new(new(dns.Id,1),"text",dns.Pages[0],0)])
        ]);
        var other = store.Data.Workspaces[1];
        other.Notes = "Different workspace notes";
        SelectWorkspace(item);
        CaptureForReview("Home",Path.Combine(root,"overview-full.png"),width:1200,height:790);
        var previews = FindControls<TextBlock>(PageHost).Select(label => label.Text).ToList();
        if (previews.Any(t => t.Contains("**") || t.Contains(other.Notes)) ||
            !previews.Contains(dns.Pages[0]) || !previews.Any(t => t.StartsWith("Ein /24-Netz hat 256 Adressen.")))
            throw new InvalidOperationException("Overview leaked another workspace or displayed unformatted Markdown.");
        Press(PageHost, "Open chat " + routing.Title);
        if (page != "Lernchat" || chat != routing) throw new InvalidOperationException("Overview opened the wrong chat.");
        Navigate("Home");
        Press(PageHost, "Open study notes");
        if (!showMeta || notesEditor?.Text != item.Notes) throw new InvalidOperationException("Overview opened the wrong notes.");
        Navigate("Home");
        Press(PageHost, "Alle Lernziele");
        if (page != "Lernziele" || composer is not null) throw new InvalidOperationException("Overview goal navigation failed.");
        Navigate("Home");
        Press(PageHost, "All materials");
        if (page != "Materials" || materialRows is null) throw new InvalidOperationException("Overview materials did not open.");
        Navigate("Home");
        Press(PageHost, "Open PDF " + original.Name);
        if (page != "Materials" || shownSource?.MaterialId != original.Id)
            throw new InvalidOperationException("Overview opened the wrong PDF.");
        Navigate("Home");
        Press(PageHost, "New chat");
        if (page != "Lernchat" || item.Chats.Count != 4 || chat != item.Chats.Last() || chat.Messages.Count != 0)
            throw new InvalidOperationException("Overview did not create and select one empty chat.");
        other.Notes = "";
        item.Notes = "";
        item.LearningPlan = null;
        item.Materials.RemoveRange(1,2);
        item.Chats.RemoveRange(1,3);
        SelectChat(routing);
        if (!Save()) throw new InvalidOperationException("The test library could not be saved.");
    }

    internal async Task VerifyLayout(string root)
    {
        var label = new string('W', 90);
        var target = new Workspace { Name = label, Cover = 1 };
        var conversation = new Conversation { Title = label };
        conversation.Messages.Add(new ChatMessage("Du", "Gib mir eine kurze Zusammenfassung.", []));
        conversation.Messages.Add(new ChatMessage("Tutor", "## Überblick\n\nBitte prüfe deine Unterlagen.", []));
        target.Chats.Add(conversation);
        store.Data.Workspaces.Add(target);
        target.Materials.Add(new Material { Name = label + ".pdf", Pages = ["One page of text."] });
        SelectWorkspace(target);
        showMeta = true;
        CaptureForReview("Lernchat", Path.Combine(root, "minimum-chat.png"), width: 790, height: 575);
        if (Library.IsVisible || Inspector.ActualWidth < 275 || PageHost.ActualWidth < 430 || composer!.ActualWidth < 200 ||
            composer.TranslatePoint(new Point(composer.ActualWidth, 0), WindowFrame).X >= Inspector.TranslatePoint(new Point(), WindowFrame).X)
            throw new InvalidOperationException("The notes panel covered the editor in the minimum window.");
        CaptureForReview("Materials", Path.Combine(root, "minimum-materials.png"), width: 790, height: 575);
        if (FindControls<TextBox>(PageHost).Single().ActualWidth < 95)
            throw new InvalidOperationException("There is no room for the filter at minimum size.");
        showMeta = false;
        RenderInspector();
        if (LibraryWidth.Width.Value <= 0)
            throw new InvalidOperationException("Closing a compact inspector failed to restore the library.");
        for (int index = 0; index < 6; index++)
            LibraryBookmark.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Task.Delay(320);
        UpdateLayout();
        if (LibraryBookmark.ActualWidth < 24 || LibraryBookmark.ActualHeight < 32 ||
            LibraryBookmark.InputHitTest(new Point(23, 18)) is null)
            throw new InvalidOperationException("The bookmark lost its extended pointer target.");
        if (!Library.IsVisible || !Library.IsEnabled || Library.Width != LibraryWidth.Width.Value ||
            Math.Abs(LibraryBookmark.TranslatePoint(new Point(), WindowFrame).X - Library.ActualWidth) > 1)
            throw new InvalidOperationException("Rapid toggles detached the bookmark from the library.");
        CaptureForReview("Home", Path.Combine(root, "minimum-home.png"), width: 790, height: 575);
        CaptureForReview("Settings", Path.Combine(root, "minimum-settings.png"), width: 790, height: 575);
        CaptureForReview("Home", Path.Combine(root, "wide-home.png"), width: 1560, height: 870);
        var draftCourse = new Workspace { Name = "Study skills", Cover = 7 };
        store.Data.Workspaces.Add(draftCourse);
        SelectWorkspace(draftCourse);
        CaptureForReview("Lernchat", Path.Combine(root, "small-empty-chat.png"), width: 790, height: 575);
        string draft = string.Join(Environment.NewLine, Enumerable.Range(1, 12).Select(i => $"Teil {i} meiner Frage"));
        PutInComposer(draft);
        showMeta = true;
        RenderInspector();
        await Task.Delay(240);
        UpdateLayout();
        if (composer?.Text != draft || composer.ActualWidth < 200 || composer.ActualHeight > 119 ||
            sendButton?.IsVisible != true || !sendButton.IsEnabled || chatWelcome is not FrameworkElement prompt ||
            prompt.TranslatePoint(new Point(0, prompt.ActualHeight), WindowFrame).Y >
            composer.TranslatePoint(new Point(), WindowFrame).Y)
            throw new InvalidOperationException("An expanded draft overlaps the empty chat or hides a control.");
        CaptureWindow(this, Path.Combine(root, "small-draft.png"));
        showMeta = false;
        RenderInspector();
        Width = 1160;
        Height = 725;
        store.Data.Workspaces.Remove(draftCourse);
        store.Data.Workspaces.Remove(target);
        SelectWorkspace(store.Data.Workspaces.First());
    }

    internal async Task VerifyStudyAnswer(string root)
    {
        const string lesson = "## Welches Gerät passt?\n\nEin **Switch** verbindet Geräte *innerhalb* eines Netzes. Ein **Router** verbindet unterschiedliche Netze.\n\n" +
            "| Gerät | Aufgabe | Beispiel |\n| :--- | --- | ---: |\n| **Switch** | Lokal verbinden | PC und Drucker |\n| **Router** | Netze verbinden | Heimnetz und Internet |\n\n" +
            "> Merke dir die Grenze zwischen zwei Netzen.\n\n" +
            "- Betrachte zuerst das Ziel.\n  - Liegt es im gleichen Netz?\n- Prüfe dann den Weg.";
        var streamed = CreateAnswer("Tutor", compact: false);
        var restored = CreateAnswer("Tutor", compact: false);
        for (int i = 1; i <= lesson.Length; i++) streamed.Update(lesson[..i], reveal: false);
        streamed.Update(lesson, complete: true, reveal: false);
        restored.Update(lesson, complete: true, reveal: false);
        var document = streamed.View.Document;
        string Plain(ChatAnswer answer) => new System.Windows.Documents.TextRange(answer.View.Document.ContentStart, answer.View.Document.ContentEnd).Text;
        var table = document.Blocks.OfType<System.Windows.Documents.Table>().Single();
        var paragraphs = document.Blocks.OfType<System.Windows.Documents.Paragraph>().ToArray();
        if (table.Columns.Count != 3 || table.RowGroups[0].Rows.Count != 3 ||
            Plain(streamed) != Plain(restored) || Plain(streamed).Contains("**") || Plain(streamed).Contains("|") ||
            !paragraphs.Any(p => p.BorderThickness.Left == 2) || paragraphs[^2].Margin.Left <= paragraphs[^1].Margin.Left ||
            !paragraphs.SelectMany(p => p.Inlines.OfType<System.Windows.Documents.Run>()).Any(r => r.FontStyle == FontStyles.Italic))
            throw new InvalidOperationException("A streamed comparison, quote, emphasis or nested list changed on reload.");
        var target = new Workspace { Name = "Netzwerktechnik", Notes = "Meine ersten Notizen" };
        var demo = new Conversation { Title = "Router oder Switch?" };
        demo.Messages.Add(new ChatMessage("Du", "Wann brauche ich einen Router?", []));
        demo.Messages.Add(new ChatMessage("Tutor", lesson, []));
        target.Chats.Add(demo);
        store.Data.Workspaces.Add(target);
        SelectWorkspace(target);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        CaptureForReview("Lernchat", Path.Combine(root, "formatted-answer.png"), width: 1160);
        Press(PageHost, "Zu Notizen hinzufügen");
        Press(PageHost, "Zu Notizen hinzufügen");
        if (target.Notes != "Meine ersten Notizen" + Environment.NewLine + Environment.NewLine + lesson.ReplaceLineEndings())
            throw new InvalidOperationException("Adding a reply to notes overwrote existing notes or duplicated the latest answer.");
        var saved = target.Notes;
        AppendNote(target, new string('a', NoteLimit));
        if (target.Notes != saved) throw new InvalidOperationException("A long answer truncated existing notes.");
        Say("");
    }

    internal async Task VerifyLongChat(string root)
    {
        var target = new Workspace { Name = "Reading test" };
        var longChat = new Conversation { Title = "Viele Lernfragen" };
        for (int i = 0; i < 120; i++)
        {
            longChat.Messages.Add(new ChatMessage("Du", $"Was bedeutet der Begriff {i + 1}?", []));
            longChat.Messages.Add(new ChatMessage("Tutor",
                $"## Beispiel {i + 1}\n\nEin **Netzwerk** verbindet Geräte und ermöglicht den Datenaustausch.\n\n- Ein Switch verbindet Geräte.\n- Ein Router verbindet Netzwerke.\n\nWas möchtest du als Nächstes üben?", []));
        }
        target.Chats.Add(longChat);
        store.Data.Workspaces.Add(target);
        var start = System.Diagnostics.Stopwatch.StartNew();
        SelectWorkspace(target);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        start.Stop();
        if (chatTimeline?.Parent is not ScrollViewer view || chatScroll?.IsAtEnd != true)
            throw new InvalidOperationException("A long conversation did not open at the most recent question.");
        var visible = chatTimeline.Children.Count;
        if (visible > HistoryBatch + 1) throw new InvalidOperationException("Opening a chat rendered its complete history.");
        var anchor = (FrameworkElement)chatTimeline.Children[1];
        var top = anchor.TranslatePoint(new Point(), chatTimeline).Y;
        view.ScrollToTop();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (chatTimeline.Children.Count != HistoryBatch * 2 + 1 || Math.Abs(anchor.TranslatePoint(new Point(), view).Y - (top + chatTimeline.Margin.Top)) > 2)
            throw new InvalidOperationException("Loading prior messages moved the reading position.");
        view.ScrollToVerticalOffset(view.ScrollableHeight * .35);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var position = view.VerticalOffset;
        Navigate("Materials");
        SelectChat(longChat);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (chatTimeline?.Parent is not ScrollViewer returned || Math.Abs(returned.VerticalOffset - position) > 2)
            throw new InvalidOperationException("Returning to a long conversation lost the reading position.");
        File.WriteAllText(Path.Combine(root, "reading.txt"), $"Opening {longChat.Messages.Count} messages: {start.ElapsedMilliseconds} ms, {visible} rendered elements.");
        CaptureWindow(this, Path.Combine(root, "long-conversation.png"));

        var find = CreateSearch(false, longChat);
        find.Show();
        var field = FindControls<TextBox>(find).Single();
        field.Text = "Beispiel";
        await WaitFor(() => FindControls<TextBlock>(find).Any(t => t.Text == "120 Treffer"),
            "Not all repeated terms were found inside a chat.");
        var list = FindControls<ScrollViewer>(find).Single();
        if (FindControls<Button>(list).Count() > 28) throw new Exception("Search rendered all results at once.");
        list.ScrollToBottom();
        await WaitFor(() => FindControls<Button>(list).Count() > 28, "Additional search hits did not open.");
        find.Close();

        PutInComposer("Ungesendete Frage");
        var early = longChat.Messages[9];
        var jump = System.Diagnostics.Stopwatch.StartNew();
        SearchLocal("Beispiel", false, CancellationToken.None, longChat)
            .Single(hit => hit.Title.EndsWith("Nachricht 10", StringComparison.Ordinal)).Open();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        jump.Stop();
        if (chatTimeline?.Parent is not ScrollViewer near || revealLatest is null ||
            chatTimeline.Children.Count > HistoryBatch + 2 || !LatestButton.IsVisible)
            throw new Exception("Opening an old search hit rebuilt all newer messages.");
        var match = chatTimeline.Children.OfType<FrameworkElement>().Single(view => ReferenceEquals(view.Tag, early));
        var y = match.TranslatePoint(new Point(), near).Y;
        if (y < -2 || y > 60) throw new Exception($"The selected message is not in view ({y:0}).");
        File.AppendAllText(Path.Combine(root, "reading.txt"),
            $"\nJumping to message 10: {jump.ElapsedMilliseconds} ms, {chatTimeline.Children.Count} rendered elements.");
        CaptureWindow(this, Path.Combine(root, "chat-match.png"));
        Press(chatTimeline, "Neuere Nachrichten anzeigen");
        if (chatTimeline.Children.Count != HistoryBatch * 2 + 2)
            throw new Exception("Could not continue reading after an earlier search match.");
        Navigate("Materials");
        SelectChat(longChat);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (revealLatest is null || chatTimeline?.Children.Count != HistoryBatch * 2 + 2)
            throw new Exception("Returning to a search match lost the reading window.");
        LatestButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (revealLatest is not null || chatScroll?.IsAtEnd != true || composer?.Text != "Ungesendete Frage" ||
            chatTimeline.Children.Count > HistoryBatch + 1 || !ReferenceEquals(((FrameworkElement)chatTimeline.Children[^1]).Tag, longChat.Messages[^1]))
            throw new Exception("Jumping to the newest message lost the draft or rendered excess history.");
    }

    internal async Task VerifyQuickSearch(string root)
    {
        var active = workspace ?? throw new InvalidOperationException("Missing search workspace.");
        var conversation = active.Chats.First();
        var found = SearchLocal("Router Switch", false, CancellationToken.None);
        if (!found.Any(hit => hit.Icon == SymbolKind.Chat && hit.Title == conversation.Title))
            throw new InvalidOperationException("The search did not match separate words in a message.");
        var book = new Material { Name = "Exercises.pdf", Pages = Enumerable.Repeat("Example exercise", 39).ToList() };
        var appendix = new Material { Name = "Appendix.pdf", Pages = ["Exercise answers"] };
        active.Materials.AddRange([book, appendix]);
        var pages = SearchLocal("exercise", true, CancellationToken.None);
        active.Materials.Remove(book);
        active.Materials.Remove(appendix);
        if (pages.Count != 41 || !pages[^1].Title.Contains("Appendix.pdf"))
            throw new Exception("Searching PDFs hid later pages or documents after the first batch.");
        var previous = active.Notes;
        active.Notes = "Meine Notizen über Paketlaufzeiten und Latenz.";
        SearchLocal("Paketlaufzeiten", false, CancellationToken.None).Single().Open();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (notesEditor?.SelectedText != "Paketlaufzeiten") throw new Exception("The matching note was not selected.");
        active.Notes = previous;
        showMeta = false;
        RenderInspector();
        var search = CreateSearch(false);
        search.Show();
        var field = FindControls<TextBox>(search).Single();
        field.Text = "not-a-current-result";
        field.Text = "Router";
        await WaitFor(() => FindControls<Button>(search).Any(b => AutomationProperties.GetName(b) == conversation.Title),
            "New search results were missing after a cancelled query.");
        await Task.Delay(200);
        CaptureWindow(search, Path.Combine(root, "quick-search.png"));
        void KeyPress(Key key)
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(search), Environment.TickCount, key)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            field.RaiseEvent(args);
            if (!args.Handled) throw new InvalidOperationException($"Search did not handle {key}.");
        }
        field.Focus();
        KeyPress(Key.Down);
        if (!AutomationProperties.GetItemStatus(field).Contains("p. 1"))
            throw new InvalidOperationException("The keyboard did not move between results.");
        KeyPress(Key.Enter);
        if (search.IsVisible || shownSource?.Page != 1 || shownSource.MaterialId != active.Materials.First().Id)
            throw new InvalidOperationException("Enter did not open the matching PDF page.");
        Navigate("Home");
        found.First(hit => hit.Icon == SymbolKind.Chat).Open();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (chat != conversation || page != "Lernchat")
            throw new InvalidOperationException("Opening a chat result lost the original conversation.");
    }

    internal async Task VerifySettingsEdits(string root)
    {
        // This method only runs with the in-memory key store and the isolated test profile.
        Navigate("Settings");
        T FieldNamed<T>(string name) where T : Control => FindControls<T>(PageHost).Single(c => AutomationProperties.GetName(c) == name);
        var mode = FieldNamed<ComboBox>("Tutor connection mode");
        mode.SelectedIndex = 1;
        if (store.Data.Api.UseChatGptPlan || settingsDirty?.Invoke() != true)
            throw new InvalidOperationException("Changing mode saved the connection before confirmation.");
        mode.SelectedIndex = 0;
        var budget = FieldNamed<TextBox>("Monthly budget in USD");
        budget.Text = "-2";
        Press(PageHost, "Save settings");
        if (store.Data.Api.Budget != 0 || settingsDirty?.Invoke() != true)
            throw new InvalidOperationException("A negative budget was accepted or discarded without feedback.");
        budget.Text = "4,50";
        FieldNamed<TextBox>("Input price in USD per million tokens").Text = "0.000025";
        FieldNamed<TextBox>("Output price in USD per million tokens").Text = "3";
        var key = FieldNamed<PasswordBox>("OpenAI API key");
        key.Password = "invalid example";
        Press(PageHost, "Save settings");
        if (keys.HasKey()) throw new InvalidOperationException("A key containing whitespace was accepted.");
        const string marker = "simulated-private-test-value";
        key.Password = marker;
        Press(PageHost, "Save settings");
        if (settingsDirty?.Invoke() != false || !keys.HasKey() || store.Data.Api.Budget != 4.5m ||
            store.Data.Api.InputPrice != .000025m || File.ReadAllText(store.StatePath).Contains(marker) ||
            FieldNamed<TextBox>("Input price in USD per million tokens").Text != "0.000025")
            throw new InvalidOperationException("Settings lost precision, exposed the mock key or did not save.");
        var remove = FindControls<Button>(PageHost).Single(b => Equals(b.Content, "Remove API key"));
        remove.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        if (!keys.HasKey()) throw new InvalidOperationException("The key was removed before saving.");
        Press(PageHost, "Save settings");
        if (keys.HasKey()) throw new InvalidOperationException("Saving the removal did not clear the in-memory key.");
        var reservation = new ApiCharge(Guid.NewGuid(), OpenAi.Month, .032m) { ReservedAt = DateTimeOffset.UtcNow };
        store.Data.Charges.Add(reservation);
        store.Save();
        Render();
        FieldNamed<TextBox>("Monthly budget in USD").Text = "4.75";
        CheckDialog(root, () => Press(PageHost, "Review reservations…"), "Review reservations",
            "Update local budget", "0,001", "budget-review.png");
        if (api.Reserved != 0 || api.Used != .001m || settingsDirty?.Invoke() != true ||
            FieldNamed<TextBox>("Monthly budget in USD").Text != "4.75" || store.Data.Api.Budget != 4.5m)
            throw new InvalidOperationException("Reconciling a request lost other edits or silently applied them.");
        FieldNamed<TextBox>("Monthly budget in USD").Text = "4.5";
        var lastEdited = new Workspace { Name = "Offline notes" };
        var snapshot = new StudyData { Workspaces = [new Workspace { Name = "Other course" }, lastEdited], ActiveWorkspace = lastEdited.Id };
        Workspace? choice = null;
        void PickCourse() => choice = SelectRecoveryWorkspace(snapshot);
        CheckDialog(root, PickCourse, "Recover workspace", "Restore as copy", capture: "conflict-recovery.png");
        if (choice != lastEdited) throw new InvalidOperationException("The recovery dialog selected the wrong workspace.");
        CheckDialog(root, PickCourse, "Recover workspace", "Cancel");
        if (choice is not null) throw new InvalidOperationException("Cancelling a recovery selected a workspace.");
        mode = FieldNamed<ComboBox>("Tutor connection mode");
        mode.SelectedIndex = 1;
        Press(PageHost, "Save settings");
        if (!new StudyStore(Path.GetDirectoryName(store.StatePath)!).Data.Api.UseChatGptPlan)
            throw new InvalidOperationException("The selected tutor mode did not persist.");
        CaptureForReview("Settings", Path.Combine(root, "settings-plan.png"), width: 820);
        if (FindControls<TextBlock>(PageHost).Any(label => label.IsVisible && label.Text == "Spending controls") ||
            FieldNamed<TextBox>("Monthly budget in USD").IsVisible)
            throw new InvalidOperationException("API spending controls leaked into ChatGPT plan settings.");
        Navigate("Lernchat");
        await WaitFor(() => FindControls<Button>(PageHost).Any(b => AutomationProperties.GetName(b) == "Zur Anmeldung"),
            "A signed-out ChatGPT plan did not offer a way to sign in.");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        CaptureWindow(this, Path.Combine(root, "plan-welcome.png"));
        PutInComposer("Eine Frage vor der Anmeldung");
        Press(PageHost, "Zur Anmeldung");
        if (page != "Settings" || FieldNamed<ComboBox>("Tutor connection mode").SelectedIndex != 1 || settingsSection != 0)
            throw new Exception("The sign-in shortcut opened the wrong connection settings.");
        Navigate("Lernchat");
        if (composer?.Text != "Eine Frage vor der Anmeldung") throw new Exception("Settings lost the pending question.");
        PutInComposer("");
        store.Data.Api = new ApiSettings();
        Save();
        Render();
    }

    internal async Task VerifyOfflineDraft()
    {
        const string question = "  Noch einmal versuchen  ";
        var before = api.Used;
        var count = chat!.Messages.Count;
        PutInComposer(question);
        var editor = composer!;
        editor.Select(3, 5);
        await Send(editor);
        if (editor.Text != question || editor.SelectionStart != 3 || editor.SelectionLength != 5 ||
            editor.IsReadOnly || Busy || MessageMotionLayer.Children.Count != 0 || sendButton?.IsEnabled != true ||
            chat.Messages.Count != count || api.Used != before || !StatusText.Text.Contains("nicht erreichbar"))
            throw new InvalidOperationException("An offline send changed the draft, budget or history.");
    }

    internal async Task VerifySaveRetry()
    {
        var before = chat!.Messages.Count;
        PutInComposer("Retry after a locked file");
        await Send(composer!);
        if (!unsavedHistory || chat.Messages.Count != before + 2 || !StatusText.Text.Contains("Could not save"))
            throw new InvalidOperationException("The app lost a completed answer when the file was locked.");
    }

    internal async Task VerifyReader(string sample, string root)
    {
        var target = new Workspace { Name = "PDF import checks" };
        store.Data.Workspaces.Add(target);
        SelectWorkspace(target);
        PutInComposer("Keep this question while importing.");
        if (ValidImport(["notes.txt"]) || ValidImport(Enumerable.Repeat(sample, MaxImportFiles + 1).ToArray()))
            throw new InvalidOperationException("The drop target accepted an unsupported selection.");
        var stopped = ImportFiles(target, [sample]);
        fileOperation?.Cancel();
        await stopped;
        if (target.Materials.Count != 0 || Busy) throw new InvalidOperationException("A cancelled import wrote materials.");
        var brokenPdf = Path.Combine(root, "Unreadable.pdf");
        File.WriteAllText(brokenPdf, "Synthetic import failure");
        var folder = Path.GetDirectoryName(store.PdfPath(Guid.Empty))!;
        var existing = Directory.GetFiles(folder).Length;
        await ImportFiles(target, [sample, brokenPdf]);
        if (Busy || target.Materials.Count != 0 || Directory.GetFiles(folder).Length != existing)
            throw new Exception("A partially invalid import left files or metadata behind.");
        await ImportFiles(target, [sample, sample]);
        await ImportFiles(target, [sample]);
        if (target.Materials.Count != 1 || page != "Lernchat" || composer?.Text != "Keep this question while importing.")
            throw new InvalidOperationException("Importing duplicate PDFs changed the page, discarded the draft or created duplicates.");
        var material = target.Materials.Single();
        await VerifyImageAnalysis(target, material);
        var question = new Conversation { Title = "Reference" };
        question.Messages.Add(new ChatMessage("Tutor", "Keep this answer.", [new(material.Id, 2)]));
        target.Chats.Add(question);
        target.Meta.Add(new ChatMessage("Tutor", "Keep this notes answer.", [new(material.Id, 3)]));
        target.Notes = "Keep this note.";
        Save();
        File.Delete(store.PdfPath(material.Id));
        await ImportFiles(target, [sample]);
        if (!File.ReadAllBytes(store.PdfPath(material.Id)).SequenceEqual(File.ReadAllBytes(sample)) ||
            target.Materials.Single() != material || question.Messages[0].Sources.Single().MaterialId != material.Id)
            throw new Exception("A missing original was not repaired in place.");
        Navigate("Settings");
        OpenSource(new SourceRef(material.Id, 1));
        await WaitFor(() => FindPdfImage(InspectorHost)?.Source is not null, "The PDF preview did not load after leaving settings.");
        if (page != "Materials" || InspectorWidth.Width.Value <= 0 || PageHost.ActualWidth < 430)
            throw new InvalidOperationException("The inspector covered the active material library.");
        Press(InspectorHost, "Next PDF page");
        if (shownSource?.Page != 2) throw new InvalidOperationException("Source navigation failed.");
        Press(InspectorHost, "Previous PDF page");
        var reader = CreateReader(material, 1);
        reader.Show();
        try
        {
            var image = FindControls<Image>(reader).Single(i => i.Name == "ReaderPage");
            await WaitFor(() => image.Source is not null, "The reader failed to display a real PDF.");
            var startingWidth = image.Width;
            Press(reader, "Zoom in");
            if (image.Width <= startingWidth) throw new InvalidOperationException("Zoom in did not enlarge the page.");
            Press(reader, "Zoom out");
            Press(reader, "Zoom out");
            if (image.Width >= startingWidth) throw new InvalidOperationException("Zoom out did not reduce the page.");
            Press(reader, "Fit to width");
            if (Math.Abs(image.Width - startingWidth) > 1) throw new InvalidOperationException("Fit to width did not restore the page.");
            for (int index = 0; index < 5; index++) Press(reader, "Next PDF page");
            Press(reader, "Previous PDF page");
            await WaitFor(() => image.Source is not null, "The most recent reader request did not finish.");
            if (reader.Tag is not 5 || AutomationProperties.GetName(image) != "Original PDF page 5")
                throw new InvalidOperationException("Rapid page navigation lost the final selection.");
            await Task.Delay(250);
            CaptureWindow(reader, Path.Combine(root, "pdf-reader.png"));
            Press(reader, "Find in PDF");
            var query = FindControls<TextBox>(reader).Single(box => AutomationProperties.GetName(box) == "Find on PDF pages");
            var marks = FindControls<PageHighlights>(reader).Single();
            query.Text = "never-appears-in-test-pdf";
            if (material.Pages.Count >= 13 && material.Pages[12].Contains("Chapter 13", StringComparison.OrdinalIgnoreCase) &&
                material.Pages.All(text => text.Contains("DNS", StringComparison.OrdinalIgnoreCase)))
            {
                query.Text = "DNS";
                await WaitFor(() => marks.Count > 0, "No words were highlighted on the PDF.");
                Press(reader, "Next matching page");
                await WaitFor(() => reader.Tag is 6 && marks.Count > 0, "Find next did not jump to the next matching page.");
                Press(reader, "Previous matching page");
                await WaitFor(() => reader.Tag is 5 && marks.Count > 0, "Find previous did not return to the previous match.");
                Press(reader, "Zoom in");
                await Task.Delay(200);
                if (Math.Abs(marks.ActualWidth - image.ActualWidth) > 2 || Math.Abs(marks.ActualHeight - image.ActualHeight) > 2)
                    throw new Exception("Highlights lost alignment after zooming.");
                CaptureWindow(reader, Path.Combine(root, "pdf-find.png"));
                query.Text = "Chapter 13";
                await WaitFor(() => reader.Tag is 13 && marks.Count > 0, "Multi-word search did not reach page 13.");
                query.Text = "NoSuchTermInFixture";
                await WaitFor(() => FindControls<TextBlock>(reader).Any(t => t.Text == "No matches"),
                    "The reader did not clear the previous results on a failed search.");
                if (marks.Count > 0) throw new Exception("Stale highlights remained after changing a query.");
            }
            Press(reader, "Close PDF search");
            if (query.IsVisible || !reader.IsVisible || marks.Count != 0) throw new Exception("Closing find closed the reader.");
        }
        finally { reader.Close(); }

        var broken = new Material { Name = "Unavailable.pdf", Pages = ["This local text is still readable."] };
        target.Materials.Add(broken);
        OpenSource(new SourceRef(broken.Id, 1));
        await WaitFor(() => FindControls<TextBlock>(InspectorHost).Any(t => t.Text.StartsWith("Preview unavailable")),
            "The source panel hid the preview error.");
        if (!FindControls<TextBox>(InspectorHost).Any(t => t.Text == broken.Pages[0]))
            throw new InvalidOperationException("The stored text was lost when the original was unavailable.");
        CaptureWindow(this, Path.Combine(root, "missing-source.png"));
        target.Materials.Remove(broken);
        OpenSource(new SourceRef(material.Id, 2));
        var selected = materialRows?.Children.OfType<Border>().Single(b => b.Tag == material);
        if (selected is null || !Selector.GetIsSelected(selected)) throw new Exception("The open PDF is not selected.");
        Press(PageHost, "Actions for " + material.Name);
        var actions = FindControls<Button>(selected).First(b => b.ContextMenu is not null).ContextMenu;
        if (!actions.IsOpen || actions.Items.Count != 5) throw new Exception("The PDF menu is incomplete.");
        actions.IsOpen = false;
        var rename = actions.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "Rename"));
        CheckDialog(root, () => rename.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)), "Rename PDF", "Save", "Local label.pdf");
        if (material.Name != "Local label.pdf" || !File.Exists(sample) || shownSource?.Page != 2 ||
            new StudyStore(Path.GetDirectoryName(store.StatePath)!).Data.Workspaces.Single(w => w.Id == target.Id)
                .Materials.Single().Name != material.Name) throw new Exception("Local PDF rename was not persistent.");
        CheckDialog(root, () => RemoveMaterial(target, material), "Remove PDF", "Cancel");
        if (target.Materials.Count != 1) throw new Exception("Cancelling removal lost a document.");
        using (File.OpenRead(store.StatePath))
        {
            CheckDialog(root, () => RemoveMaterial(target, material), "Remove PDF", "Remove PDF");
            if (target.Materials.Count != 1 || target.Meta.Single().Sources.Count != 1 ||
                question.Messages.Single().Sources.Count != 1 || !File.Exists(store.PdfPath(material.Id)))
                throw new Exception("A failed save removed the PDF or citations.");
        }
        CheckDialog(root, () => RemoveMaterial(target, material), "Remove PDF", "Remove PDF", capture: "remove-pdf.png");
        if (target.Materials.Count != 0 || target.Meta.Single().Sources.Count != 0 ||
            question.Messages.Single().Sources.Count != 0 || question.Messages.Single().Text != "Keep this answer." ||
            target.Notes != "Keep this note." || !File.Exists(sample) || File.Exists(store.PdfPath(material.Id)) ||
            shownSource is not null)
            throw new Exception("Removing a PDF corrupted source links, notes, answers or the original.");
        var afterRemoval = Path.Combine(root, "after-removal.zip");
        store.Export(target, afterRemoval);
        if (store.Restore(afterRemoval).Chats.Single().Messages.Single().Sources.Count != 0)
            throw new Exception("Restoring a backup after removal created dangling links.");
    }
}
