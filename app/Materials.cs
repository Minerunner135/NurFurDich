using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace NurFurDich;

public partial class MainWindow
{
    private const int MaxImportFiles = 12;
    private StackPanel? materialRows;

    private void MarkOpenMaterial()
    {
        if (materialRows is null) return;
        foreach (var row in materialRows.Children.OfType<Border>())
            if (row.Tag is Material current) Selector.SetIsSelected(row, shownSource?.MaterialId == current.Id);
    }

    private FrameworkElement PdfSheet()
    {
        var panel = Plate(SymbolKind.Page, 37);
        panel.Background = Colour("Sidebar");
        return panel;
    }

    private string CourseSize(Workspace item, bool inObjectives = true)
    {
        var culture = inObjectives && !EnglishTutor ? AppLanguage.German : store.Data.Language;
        string Count(int total, string unit) =>
            $"{total:N0} {UiText.In(culture, total == 1 ? unit : unit + "s")}";
        var parts = item.Materials.GroupBy(m => m.Unit).Select(group => Count(group.Sum(m => m.Pages.Count), group.Key));
        return string.Join("  ·  ", parts.Prepend(Count(item.Materials.Count, "file")));
    }

    private UIElement Materials(Workspace item)
    {
        var session = Session(item);
        var count = item.Materials.Count;
        var content = new StackPanel { Margin = new Thickness(25, 24, 24, 28), MaxWidth = 770 };
        var heading = new DockPanel { Margin = Space(0, 22) };
        var import = LabelAction(SymbolKind.Add, T("Import files"), () => Import(item), "PrimaryButton");
        import.ToolTip = T("Choose PDF, DOCX or PPTX files · Ctrl+O");
        import.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(import, Dock.Right);
        if (count > 0) heading.Children.Add(import);
        if (notesToggle is not null)
        {
            notesToggle.Margin = new Thickness(0,0,9,0);
            notesToggle.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(notesToggle,Dock.Right);
            heading.Children.Add(notesToggle);
        }
        var title = Text(T("Materials"), 25, strong: true);
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        var titleBlock = Stack();
        titleBlock.Children.Add(title);
        var totals = Text(count == 0 ? T("Keep your course documents in this workspace.") :
            CourseSize(item, inObjectives: false), 13, "Muted");
        totals.Margin = Space(4);
        titleBlock.Children.Add(totals);
        heading.Children.Add(titleBlock);
        content.Children.Add(heading);
        var actions = new DockPanel { Margin = Space(0, 15) };
        var search = LabelAction(SymbolKind.Search, T("Search text"), () => Search(materialsOnly: true));
        search.MinHeight = 38;
        search.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(search, Dock.Right);
        actions.Children.Add(search);
        var folders = item.Materials.Select(m => m.Folder).Where(f => f.Length > 0).Distinct().Order().ToList();
        if (!folders.Contains(session.MaterialFolder ?? "")) session.MaterialFolder = null;
        var folder = new ComboBox { ItemsSource = new[] { T("All folders") }.Concat(folders).ToArray(),
            Width = 127, Margin = new Thickness(0, 0, 10, 0), MinHeight = 38,
            SelectedIndex = folders.IndexOf(session.MaterialFolder ?? "") + 1 };
        AutomationProperties.SetName(folder, T("Filter folder"));
        if (folders.Count != 0)
        {
            DockPanel.SetDock(folder, Dock.Left);
            actions.Children.Add(folder);
        }
        var filter = Field(T("Filter by file name"), session.MaterialFilter);
        filter.MinHeight = 38;
        filter.Padding = new Thickness(36, 5, 31, 5);
        filter.Background = Colour("Surface");
        var filterBox = new Grid();
        filterBox.Children.Add(filter);
        var funnel = Glyph(SymbolKind.Filter, "Muted", 16);
        funnel.Margin = new Thickness(12, 0, 0, 0);
        funnel.HorizontalAlignment = HorizontalAlignment.Left;
        funnel.IsHitTestVisible = false;
        filterBox.Children.Add(funnel);
        var hint = Text(T("Filter by file name"), 13, "Muted");
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.Margin = new Thickness(37, 0, 4, 0);
        hint.TextTrimming = TextTrimming.CharacterEllipsis;
        hint.TextWrapping = TextWrapping.NoWrap;
        hint.IsHitTestVisible = false;
        filterBox.Children.Add(hint);
        var clear = IconAction(SymbolKind.Close, T("Clear filter"), () => { filter.Clear(); filter.Focus(); });
        clear.Margin = new Thickness(0, 0, 3, 0);
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        filterBox.Children.Add(clear);
        actions.Children.Add(filterBox);
        content.Children.Add(actions);
        var list = materialRows = Stack();
        content.Children.Add(list);

        if (count == 0)
        {
            actions.Visibility = Visibility.Collapsed;
            var drop = Stack(32);
            drop.Children.Add(PdfSheet());
            var welcome = Text(T("Drop course files here"), 19, strong: true);
            welcome.TextAlignment = TextAlignment.Center;
            welcome.Margin = Space(14, 6);
            drop.Children.Add(welcome);
            var detail = Text(T("PDF, DOCX or PPTX · Up to 12 files, 40 MB each."), 13, "Muted");
            detail.TextAlignment = TextAlignment.Center;
            drop.Children.Add(detail);
            import.Margin = Space(19);
            import.HorizontalAlignment = HorizontalAlignment.Center;
            drop.Children.Add(import);
            list.Children.Add(new Border { Child = drop, Background = Colour("Sidebar"), CornerRadius = new CornerRadius(16),
                BorderBrush = Colour("Line"), BorderThickness = new Thickness(1) });
            return Scroll(content);
        }

        var viewer = Scroll(content);
        rememberPosition = () => session.MaterialOffset = viewer.VerticalOffset;
        viewer.Loaded += (_, _) => viewer.ScrollToVerticalOffset(session.MaterialOffset);
        folder.SelectionChanged += (_, _) =>
        {
            session.MaterialFolder = folder.SelectedIndex > 0 ? folders[folder.SelectedIndex - 1] : null;
            ShowMaterials();
            viewer.ScrollToTop();
        };
        filter.TextChanged += (_, _) =>
        {
            session.MaterialFilter = filter.Text;
            ShowMaterials();
            viewer.ScrollToTop();
        };
        filter.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter && list.Children.OfType<Border>().FirstOrDefault()?.Tag is Material first)
            {
                args.Handled = true;
                OpenSource(new(first.Id, 1));
            }
        };
        ShowMaterials();
        return viewer;

        void ShowMaterials()
        {
            var query = filter.Text.Trim();
            hint.Visibility = filter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            clear.Visibility = filter.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            list.Children.Clear();
            foreach (var material in item.Materials.Where(m => (session.MaterialFolder == null || session.MaterialFolder == m.Folder) &&
                m.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)))
            {
                var pages = material.Pages.Count;
                var searchable = material.Pages.Count(text => !string.IsNullOrWhiteSpace(text));
                var entry = Button(material.Name, () => OpenSource(new SourceRef(material.Id, 1)), "ChatSelectButton");
                entry.MinHeight = 69;
                entry.ToolTip = material.Name;
                AutomationProperties.SetName(entry, GermanUi ? $"{material.Name} öffnen" : $"Open {material.Name}");
                var summary = searchable == 0 ? T("No searchable text") : searchable == pages
                    ? T("Searchable") : GermanUi ? $"{searchable} mit Text" : $"{searchable} with text";
                var details = $"{pages} {T(material.Unit + (pages == 1 ? "" : "s"))}   ·   {summary}";
                if (material.Folder != "") details += "   ·   " + material.Folder;
                if (material.Marks.Count > 0) details += "   ·   " + material.Marks.Count + T(" marked");
                AutomationProperties.SetHelpText(entry, details);
                var row = new DockPanel { Margin = new Thickness(3, 0, 3, 0) };
                var sheet = PdfSheet();
                sheet.Margin = new Thickness(0, 0, 15, 0);
                row.Children.Add(sheet);
                var labels = Stack();
                labels.VerticalAlignment = VerticalAlignment.Center;
                var name = Text(material.Name, 14, strong: true);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                name.TextWrapping = TextWrapping.NoWrap;
                labels.Children.Add(name);
                var caption = Text(details, 12, "Muted");
                caption.TextWrapping = TextWrapping.NoWrap;
                caption.TextTrimming = TextTrimming.CharacterEllipsis;
                caption.Margin = Space(3);
                labels.Children.Add(caption);
                row.Children.Add(labels);
                entry.Content = row;
                var actions = new ContextMenu { Style = StyleFor("ChatMenu"), Placement = PlacementMode.Bottom };
                var more = IconAction(SymbolKind.More, T("Actions for ") + material.Name, () =>
                {
                    if (!Busy) actions.IsOpen = true;
                }, "ChatMenuButton");
                more.Width = 34;
                more.Margin = new Thickness(0, 0, 9, 0);
                more.ToolTip = T("Document actions");
                actions.PlacementTarget = more;
                more.ContextMenu = entry.ContextMenu = actions;
                AddMenuAction(actions, T("Open reader"), () => OpenDocument(material));
                AddMenuAction(actions, T("Rename"), () => RenameMaterial(item, material));
                AddMenuAction(actions, T("Move to folder"), () => MoveDocument(item, material));
                AddMenuAction(actions, T("Highlights and notes"), () => ManageMarks(item, material));
                AddMenuAction(actions, T("Remove from workspace"), () => RemoveMaterial(item, material), destructive: true);
                var tile = new DockPanel();
                DockPanel.SetDock(more, Dock.Right);
                tile.Children.Add(more);
                tile.Children.Add(entry);
                var frame = new Border { Child = tile, Tag = material, Style = StyleFor("MaterialRow"), Margin = Space(0, 6) };
                Selector.SetIsSelected(frame, shownSource?.MaterialId == material.Id);
                list.Children.Add(frame);
            }
            if (list.Children.Count == 0)
                list.Children.Add(Text(T("No files match this filter."), 14, "Muted"));
        }
    }

    private void OpenDocument(Material material)
    {
        if (Busy || workspace?.Materials.Contains(material) != true || material.Pages.Count == 0) return;
        int pageNumber = shownSource is { } current && current.MaterialId == material.Id ? current.Page : 1;
        var reader = CreateReader(material, pageNumber);
        reader.ShowDialog();
        if (reader.Tag is int last) OpenSource(new(material.Id, last));
    }

    private void RenameMaterial(Workspace item, Material material)
    {
        if (Busy || workspace != item || !item.Materials.Contains(material)) return;
        var original = material.Name;
        var extension = material.Extension;
        var stem = original.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? original[..^extension.Length] : original;
        var name = Prompt(material.IsPdf ? T("Rename PDF") : T("Rename document"), T("Name in this workspace"), stem, T("Save"), 200);
        if (name is null) return;
        if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) name = name[..^extension.Length].TrimEnd();
        if (name.Length == 0) { Say(T("Enter a name before the file extension."), true); return; }
        if (name == stem) return;
        var previousPlan = item.LearningPlan;
        material.Name = name + extension;
        if (previousPlan is not null && !LearningBlocks.In(stem).SequenceEqual(LearningBlocks.In(name)))
            item.LearningPlan = previousPlan with { NeedsUpdate = true };
        if (!Save())
        {
            material.Name = original;
            item.LearningPlan = previousPlan;
            return;
        }
        var state = Session(item);
        if (!material.Name.Contains(state.MaterialFilter.Trim(), StringComparison.CurrentCultureIgnoreCase))
            state.MaterialFilter = "";
        Render();
        Say(T("Renamed in this workspace."));
    }

    private void RemoveMaterial(Workspace item, Material material)
    {
        if (Busy || workspace != item || !item.Materials.Contains(material)) return;
        int citations = item.Chats.SelectMany(c => c.Messages).Concat(item.Meta)
            .Sum(message => message.Sources.Count(link => link.MaterialId == material.Id));
        var detail = GermanUi ? $"«{material.Name}» und die lokale Kopie aus diesem Arbeitsbereich entfernen?" :
            $"Remove “{material.Name}” and its local copy from this workspace?";
        if (citations > 0) detail += GermanUi ? $" Betroffene Seitenverweise · {citations}." :
            $" This also removes {citations} {(citations == 1 ? "page link" : "page links")}.";
        if (item.LearningPlan?.Documents.Contains(material.Id) == true)
            detail += T(" Learning objectives will lose links to this document. Objectives based solely on it will be removed.");
        if (item.Goals.Any(goal => goal.MaterialId == material.Id))
            detail += T(" Older learning objectives and review results linked to this PDF will also be removed.");
        detail += T(" Your chat text, notes and original file outside the app stay intact.");
        if (material.Marks.Count > 0) detail += T(" Local highlights and comments for this file are also removed.");
        string action = material.IsPdf ? T("Remove PDF") : T("Remove document");
        if (!Confirm(action, detail, action)) return;
        try
        {
            bool removed = store.RemoveMaterial(item, material);
            if (shownSource?.MaterialId == material.Id) shownSource = null;
            if (item.Materials.Count == 0) Session(item).MaterialFilter = "";
            Render();
            Say(removed ? T("File removed from this workspace.") :
                T("File removed. Its local copy is still in use and could not be deleted."), !removed);
        }
        catch (Exception error) { Say(T("Could not remove this file. ") + error.Message, true); }
    }

    private static bool ValidImport(string[] files) => files.Length is > 0 and <= MaxImportFiles &&
        files.All(Documents.Supported);

    private void PreviewFileDrop(object sender, DragEventArgs args)
    {
        if (!args.Data.GetDataPresent(DataFormats.FileDrop)) return;
        args.Handled = true;
        var valid = !Busy && workspace is not null && page is ("Lernchat" or "Materials" or "Lernziele") &&
            (args.AllowedEffects & DragDropEffects.Copy) != 0 &&
            args.Data.GetData(DataFormats.FileDrop) is string[] files && ValidImport(files);
        args.Effects = valid ? DragDropEffects.Copy : DragDropEffects.None;
        DropTitle.Text = page is "Lernchat" or "Lernziele" ? T("Unterlagen hier ablegen") : T("Drop files to import");
        DropOverlay.Visibility = valid ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void ReceiveFileDrop(object sender, DragEventArgs args)
    {
        if (!args.Data.GetDataPresent(DataFormats.FileDrop)) return;
        args.Handled = true;
        DropOverlay.Visibility = Visibility.Collapsed;
        if (Busy || workspace is not { } item || page is not ("Lernchat" or "Materials" or "Lernziele") ||
            (args.AllowedEffects & DragDropEffects.Copy) == 0 || args.Data.GetData(DataFormats.FileDrop) is not string[] files)
        {
            args.Effects = DragDropEffects.None;
            return;
        }
        args.Effects = ValidImport(files) ? DragDropEffects.Copy : DragDropEffects.None;
        await ImportFiles(item, files);
    }

    private async void Import(Workspace item)
    {
        if (Busy) return;
        var picker = new OpenFileDialog { Filter = T("Course files (*.pdf, *.docx, *.pptx)|*.pdf;*.docx;*.pptx|PDF (*.pdf)|*.pdf|Word (*.docx)|*.docx|PowerPoint (*.pptx)|*.pptx"), Multiselect = true };
        if (picker.ShowDialog(this) == true) await ImportFiles(item, picker.FileNames);
    }

    private async Task ImportFiles(Workspace item, string[] selected)
    {
        if (Busy || workspace != item) return;
        var inChat = page == "Lernchat";
        var german = GermanUi || !EnglishTutor && (inChat || page == "Lernziele");
        if (!ValidImport(selected))
        {
            Say(german ? T("Wähle bis zu zwölf Dateien aus (PDF, DOCX, PPTX).") : T("Choose up to twelve files (PDF, DOCX, PPTX)."), true);
            return;
        }
        if (!FlushNotes()) return;
        using var cancellation = new CancellationTokenSource();
        fileOperation = cancellation;
        var token = cancellation.Token;
        var currentFile = "";
        var focus = Keyboard.FocusedElement;
        PageHost.IsEnabled = Inspector.IsEnabled = false;
        UpdateSubmitButtons();
        try
        {
            var label = german ? T("Datei wird gelesen") : T("Reading file");
            var stop = german ? T("Esc zum Abbrechen") : T("Esc to cancel");
            IProgress<int> progress = new Progress<int>(index =>
            {
                if (fileOperation == cancellation) Say($"{label}  {index}/{selected.Length}  ·  {stop}", ongoing: true);
            });
            IEnumerable<(Material Material, byte[] Pdf)> ReadFiles()
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int index = 0; index < selected.Length; index++)
                {
                    var file = selected[index];
                    token.ThrowIfCancellationRequested();
                    if (!seen.Add(file)) continue;
                    currentFile = Path.GetFileName(file);
                    progress.Report(index + 1);
                    yield return Documents.Read(file, token);
                }
            }
            var result = await Task.Run(() => store.CommitImport(item, ReadFiles(), token), token);
            if (result.Added + result.Repaired == 0)
            {
                Say(german ? T("Diese Dateien sind bereits im Arbeitsbereich.") : T("These files are already in this workspace."));
                return;
            }
            var session = Session(item);
            session.MaterialFilter = "";
            session.MaterialFolder = null;
            session.MaterialOffset = 0;
            if (!inChat)
            {
                if (result.Added > 0) shownSource = null;
                rememberPosition = null;
            }
            Render();
            var parts = new List<string>();
            if (result.Added > 0)
            {
                var count = $"{result.Added} {(german ? result.Added == 1 ? "Datei" : "Dateien" : result.Added == 1 ? "file" : "files")}";
                parts.Add(german ? $"{count} importiert." : $"{count} imported.");
            }
            if (result.Repaired > 0)
            {
                var count = $"{result.Repaired} {(german ? result.Repaired == 1 ? "Datei" : "Dateien" : result.Repaired == 1 ? "file" : "files")}";
                parts.Add(german ? $"{count} wiederhergestellt." : $"{count} restored.");
            }
            var duplicates = selected.Length - result.Added - result.Repaired;
            if (duplicates > 0) parts.Add(german ? $"{duplicates} übersprungen." : $"{duplicates} skipped.");
            if (inChat && !store.Data.Api.ShareSources) parts.Add(T("Die Quellensuche ist aus."));
            Say(string.Join(" ", parts));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Say(german ? T("Import abgebrochen.") : T("Import cancelled."));
        }
        catch (Exception error)
        {
            var label = german ? T("Import fehlgeschlagen") : T("Could not import");
            Say($"{label} · {currentFile} · {T(error.Message)}", true);
        }
        finally
        {
            fileOperation = null;
            PageHost.IsEnabled = Inspector.IsEnabled = true;
            UpdateSubmitButtons();
            if (!closeAfterOperation)
            {
                if (focus is UIElement { IsVisible: true, IsEnabled: true } element) element.Focus();
                else if (inChat) composer?.Focus();
                else if (page == "Lernziele") goalAction?.Focus();
            }
            CompleteDeferredClose();
        }
    }
}
