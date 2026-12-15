using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NurFurDich;

public partial class MainWindow
{
    private Button? homeFocus;

    private UIElement WorkspaceHome(bool all = false)
    {
        var workspaces = store.Data.Workspaces;
        var create = LabelAction(SymbolKind.PlusCircle, T("Create workspace"), CreateWorkspace, "PrimaryButton");
        var restore = LabelAction(SymbolKind.Restore, T("Restore ZIP"), RestoreWorkspace);
        create.ToolTip = T("Create workspace · Ctrl+N");
        restore.ToolTip = T("Restore a workspace from a ZIP backup");
        restore.MinHeight = create.MinHeight = 36;
        homeFocus = create;

        var pageBody = new StackPanel { Margin = new Thickness(1, 7, 1, 6), MaxWidth = 1510 };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 19) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        restore.Margin = new Thickness(0, 0, 9, 0);
        actions.Children.Add(restore);
        actions.Children.Add(create);
        DockPanel.SetDock(actions, Dock.Right);
        top.Children.Add(actions);
        var intro = Stack();
        if (!all)
        {
            var greeting = DateTime.Now.Hour switch { < 5 or >= 18 => T("Good evening"), < 12 => T("Good morning"), _ => T("Good afternoon") };
            var line = Text(greeting, 12, "Secondary");
            line.Margin = Space(0,3);
            intro.Children.Add(line);
        }
        var heading = Text(all ? T("All workspaces") : T("Your workspaces"), 27, strong: true);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        intro.Children.Add(heading);
        intro.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(intro);
        pageBody.Children.Add(top);
        pageBody.SizeChanged += (_, args) =>
        {
            bool tight = args.NewSize.Width < 655;
            heading.FontSize = tight ? 23 : 27;
            if (restore.Content is StackPanel label)
            {
                label.Children[1].Visibility = tight ? Visibility.Collapsed : Visibility.Visible;
                ((FrameworkElement)label.Children[0]).Margin = new Thickness(0,0,tight ? 0 : 8,0);
                restore.Padding = new Thickness(tight ? 9 : 13,7,tight ? 9 : 13,7);
            }
        };
        if (workspaces.Count == 0)
        {
            // Offer the same actions once, directly where a first workspace will appear.
            actions.Children.Clear();
            var empty = Stack(40);
            empty.VerticalAlignment = VerticalAlignment.Center;
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(Plate(SymbolKind.Folder, 54));
            var title = Text(T("Your first workspace"), 21, strong: true);
            title.TextAlignment = TextAlignment.Center;
            title.Margin = Space(17,7);
            empty.Children.Add(title);
            var hint = Text(T("Keep your materials, notes and study chats together.\nStart with a subject or a course."), 14, "Muted");
            hint.TextAlignment = TextAlignment.Center;
            hint.LineHeight = 21;
            empty.Children.Add(hint);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = Space(22),
                HorizontalAlignment = HorizontalAlignment.Center };
            buttons.Children.Add(restore);
            buttons.Children.Add(create);
            empty.Children.Add(buttons);
            var tools = LanguageActions();
            tools.HorizontalAlignment = HorizontalAlignment.Center;
            tools.Margin = Space(17);
            empty.Children.Add(tools);
            pageBody.Children.Add(Sheet(empty, 333));
            return Scroll(pageBody);
        }

        for (int index = 0; index < workspaces.Count; index++)
        {
            var item = workspaces[index];
            if (item.Cover is not int cover || cover < 0 || cover >= CoverArt.Count)
                item.Cover = index % CoverArt.Count;
        }

        if (all)
        {
            var cards = new WrapPanel { ItemWidth = 225, ItemHeight = 225, Margin = new Thickness(0,2,-13,0) };
            KeyboardNavigation.SetDirectionalNavigation(cards, KeyboardNavigationMode.Contained);
            cards.SizeChanged += (_, args) =>
            {
                double width = args.NewSize.Width;
                if (width <= 0) return;
                int columns = Math.Clamp((int)Math.Round(width / 226), 1, 6);
                double edge = Math.Floor(width / columns);
                if (cards.ItemWidth != edge) cards.ItemWidth = cards.ItemHeight = edge;
            };
            foreach (var item in workspaces) cards.Children.Add(WorkspaceCard(item, compact: false));
            pageBody.Children.Add(cards);
        }
        else if (workspace is { } current)
        {
            var strip = new UniformGrid { Rows = 1, Margin = new Thickness(0,0,-12,0) };
            var visible = new[] { current }.Concat(workspaces.Where(item => item != current)).Take(4).ToArray();
            foreach (var item in visible) strip.Children.Add(WorkspaceCard(item, compact: true));
            pageBody.Children.Add(strip);
            var row = new DockPanel { Margin = Space(19,12) };
            var more = LabelAction(SymbolKind.Grid, T("All workspaces"), () => Navigate("Workspaces"), "NavButton");
            more.Padding = new Thickness(8,3,5,3);
            more.MinHeight = 29;
            DockPanel.SetDock(more, Dock.Right);
            row.Children.Add(more);
            var active = Text(current.Name, 18, strong: true);
            active.VerticalAlignment = VerticalAlignment.Center;
            active.TextTrimming = TextTrimming.CharacterEllipsis;
            active.TextWrapping = TextWrapping.NoWrap;
            active.ToolTip = current.Name;
            active.Margin = new Thickness(0,0,12,0);
            AutomationProperties.SetHeadingLevel(active, AutomationHeadingLevel.Level2);
            row.Children.Add(active);
            pageBody.Children.Add(row);

            var panels = new Grid();
            panels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.55, GridUnitType.Star) });
            panels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(13) });
            panels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 244 });
            panels.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panels.RowDefinitions.Add(new RowDefinition { Height = new GridLength(13) });
            panels.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            void Place(FrameworkElement panel, int column, int row)
            {
                Grid.SetColumn(panel,column);
                Grid.SetRow(panel,row);
                panels.Children.Add(panel);
            }
            Place(OverviewChats(current),0,0);
            Place(OverviewMaterials(current),2,0);
            Place(OverviewNotes(current),0,2);
            Place(OverviewGoals(current),2,2);
            pageBody.Children.Add(panels);
            strip.SizeChanged += (_, args) =>
            {
                int n = Math.Min(visible.Length, args.NewSize.Width < 645 ? 2 : args.NewSize.Width < 796 ? 3 : 4);
                strip.Columns = n;
                for (int i = 0; i < strip.Children.Count; i++)
                    strip.Children[i].Visibility = i < n ? Visibility.Visible : Visibility.Collapsed;
            };
        }
        return Scroll(pageBody);
    }

    private Grid Sheet(UIElement child, double minHeight = 0)
    {
        var stack = new Grid { MinHeight = minHeight };
        stack.Children.Add(new Border { Style = StyleFor("PaperShade") });
        stack.Children.Add(new Border { Style = StyleFor("Paper"), Child = child });
        return stack;
    }

    private Border Plate(SymbolKind icon, double edge = 32) => new()
    {
        Width = edge, Height = edge, CornerRadius = new CornerRadius(Math.Round(edge * .26)),
        Background = Colour("IconPlate"), Child = Glyph(icon, "Text", Math.Round(edge*.51)),
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };

    private Grid OverviewPanel(SymbolKind kind, string title, Button action, UIElement content, double height)
    {
        var panel = new DockPanel { Margin = new Thickness(16,12,16,12) };
        var header = new DockPanel { Margin = Space(0,9) };
        DockPanel.SetDock(header,Dock.Top);
        DockPanel.SetDock(action,Dock.Right);
        header.Children.Add(action);
        var icon = Glyph(kind,"Text",17);
        icon.Margin = new Thickness(0,0,8,0);
        header.Children.Add(icon);
        var label = Text(title,14,strong:true);
        label.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetHeadingLevel(label, AutomationHeadingLevel.Level3);
        header.Children.Add(label);
        panel.Children.Add(header);
        panel.Children.Add(content);
        return Sheet(panel,height);
    }

    private Button OverviewLinkButton(string label, Action open)
    {
        var link = IconAction(SymbolKind.Arrow,label,open);
        link.Width = link.Height = link.MinHeight = 28;
        return link;
    }

    private Button OverviewRow(SymbolKind icon, string title, string detail, Action open, string accessibleName)
    {
        var button = Button(title,open,"NavButton");
        button.Padding = new Thickness(6,6,3,6);
        button.Margin = new Thickness(-6,0,-4,0);
        var row = new DockPanel();
        var mark = Plate(icon, detail.Length == 0 ? 27 : 33);
        mark.Margin = new Thickness(0,0,10,0);
        row.Children.Add(mark);
        var arrow = Glyph(SymbolKind.Right, "Muted", 15);
        arrow.Margin = new Thickness(7,0,0,0);
        DockPanel.SetDock(arrow,Dock.Right);
        row.Children.Add(arrow);
        var lines = Stack();
        lines.VerticalAlignment = VerticalAlignment.Center;
        void Line(string value, bool main)
        {
            var line = Text(value,main ? 13 : 12,main ? "Text" : "Muted",main);
            line.TextWrapping = TextWrapping.NoWrap;
            line.TextTrimming = TextTrimming.CharacterEllipsis;
            if (!main) line.Margin = Space(2);
            lines.Children.Add(line);
        }
        Line(title,true);
        if (detail.Length > 0) Line(detail,false);
        row.Children.Add(lines);
        button.Content = row;
        button.ToolTip = title;
        AutomationProperties.SetName(button,accessibleName);
        return button;
    }

    private UIElement OverviewEmpty(SymbolKind kind, string text)
    {
        var empty = Stack();
        empty.VerticalAlignment = VerticalAlignment.Center;
        empty.Margin = Space(7,15);
        empty.Children.Add(Plate(kind,38));
        var label = Text(text,13,"Muted");
        label.TextAlignment = TextAlignment.Center;
        label.Margin = Space(9);
        empty.Children.Add(label);
        return empty;
    }

    private static string PreviewText(string value, bool markdown)
    {
        var text = Limit(value, 180).ReplaceLineEndings(" ").Trim();
        if (markdown)
            text = text.TrimStart('#', '>', ' ').Replace("**", "").Replace("__", "").Replace("\u0060", "");
        return string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private Grid OverviewChats(Workspace current)
    {
        var create = LabelAction(SymbolKind.Add, T("New chat"), () => NewChatClicked(this,new RoutedEventArgs()),"PanelAction");
        var list = Stack();
        if (current.Chats.Count == 0)
            return OverviewPanel(SymbolKind.Chat, T("Chats"), create, OverviewEmpty(SymbolKind.Chat,T("No chats yet")),196);
        foreach (var item in OrderedChats(current).Take(3))
        {
            string summary = item.Messages.LastOrDefault() is { } message
                ? PreviewText(message.Text, message.Role is "Tutor" or "Assistant" or "assistant") : T("New conversation");
            list.Children.Add(OverviewRow(item.Pinned ? SymbolKind.Pin : SymbolKind.Chat,item.Title,summary,() => SelectChat(item),T("Open chat ") + item.Title));
        }
        return OverviewPanel(SymbolKind.Chat, T("Chats"), create, list,196);
    }

    private Grid OverviewMaterials(Workspace current)
    {
        var open = OverviewLinkButton(T("All materials"), () => Navigate("Materials"));
        var list = Stack();
        if (current.Materials.Count == 0)
            return OverviewPanel(SymbolKind.Library, T("Materials"), open, OverviewEmpty(SymbolKind.Page,T("No files yet")),196);
        foreach (var document in current.Materials.AsEnumerable().Reverse().Take(3))
            list.Children.Add(OverviewRow(SymbolKind.Page,document.Name,"",() => OpenSource(new(document.Id,1)),(document.IsPdf ? T("Open PDF ") : T("Open document ")) + document.Name));
        return OverviewPanel(SymbolKind.Library, T("Materials"), open, list,196);
    }

    private Grid OverviewNotes(Workspace current)
    {
        void OpenNotes()
        {
            if (Busy) return;
            showMeta = true;
            shownSource = null;
            Navigate("Lernchat");
            if (notesEditor is { } editor)
                _ = Dispatcher.InvokeAsync(() => { if (editor.IsVisible) editor.Focus(); }, System.Windows.Threading.DispatcherPriority.Input);
        }
        var open = OverviewLinkButton(T("Open study notes"),OpenNotes);
        var notes = current.Notes.Trim();
        if (notes.Length == 0)
            return OverviewPanel(SymbolKind.Note,T("Study notes"),open,OverviewEmpty(SymbolKind.Note, T("No notes yet")),154);
        var preview = Text(Limit(notes,480),14,"Secondary");
        preview.LineHeight = 22;
        preview.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        preview.MaxHeight = 88;
        preview.TextTrimming = TextTrimming.CharacterEllipsis;
        preview.VerticalAlignment = VerticalAlignment.Top;
        preview.Margin = Space(4);
        return OverviewPanel(SymbolKind.Note,T("Study notes"),open,preview,154);
    }

    private Grid OverviewGoals(Workspace current)
    {
        var open = OverviewLinkButton(T("Alle Lernziele"),() => Navigate("Lernziele"));
        var plan = current.LearningPlan;
        if (plan is null || plan.Objectives.Count == 0)
            return OverviewPanel(SymbolKind.Target,T("Lernziele"),open,OverviewEmpty(SymbolKind.Target,T("Noch nicht generiert")),154);
        var list = Stack();
        foreach (var goal in plan.Groups().SelectMany(group => group).Take(3))
        {
            var line = new DockPanel { Margin = Space(5,5) };
            var key = Text(string.IsNullOrEmpty(goal.Lb) ? "•" : goal.Lb,12,"Muted",true);
            key.Margin = new Thickness(0,0,9,0);
            key.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(key);
            var label = Text(goal.Label);
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.TextWrapping = TextWrapping.NoWrap;
            line.Children.Add(label);
            list.Children.Add(line);
        }
        return OverviewPanel(SymbolKind.Target,T("Lernziele"),open,list,154);
    }

    private Grid WorkspaceCard(Workspace item, bool compact)
    {
        var tile = new Grid { Background = Brushes.Transparent, Margin = new Thickness(0,0,compact ? 12 : 13,compact ? 0 : 13) };
        bool single = compact && store.Data.Workspaces.Count == 1;
        if (compact) tile.Height = single ? 83 : 132;
        var shadow = new Border { Style = StyleFor("PaperShade") };
        tile.Children.Add(shadow);
        var button = Button(item.Name, () => SelectWorkspace(item), "WorkspaceCard");
        button.Tag = item;
        tile.Children.Add(button);
        if (item == workspace || homeFocus?.Tag is not Workspace) homeFocus = button;
        var pdfCount = item.Materials.Count;
        var chatCount = item.Chats.Count;
        var counts = $"{pdfCount} {T(pdfCount == 1 ? "file" : "files")}   ·   {chatCount} {T(chatCount == 1 ? "chat" : "chats")}";
        AutomationProperties.SetHelpText(button, counts);

        var body = new Grid { IsHitTestVisible = false, Margin = new Thickness(compact ? 15 : 18) };
        var art = new ContentControl { Focusable = false, Width = compact ? 30 : 52, Height = compact ? 30 : 52,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        void DrawCover() => art.Content = SystemParameters.HighContrast
            ? Glyph(SymbolKind.Library,"Text",25) : new CoverArt(item.Cover ?? 0);
        DrawCover();
        if (single)
        {
            art.Width = art.Height = 41;
            art.VerticalAlignment = VerticalAlignment.Center;
        }
        body.Children.Add(art);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        if (single)
        {
            labels.VerticalAlignment = VerticalAlignment.Center;
            labels.Margin = new Thickness(56,0,45,0);
        }
        var title = Text(item.Name, compact ? 15 : 17, strong:true);
        title.TextWrapping = single ? TextWrapping.NoWrap : TextWrapping.Wrap;
        title.LineHeight = compact ? 19 : 21;
        title.MaxHeight = title.LineHeight * 2 + 1;
        title.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        labels.Children.Add(title);
        var metadata = Text(counts, 12,"Muted");
        metadata.Margin = Space(5);
        metadata.TextTrimming = TextTrimming.CharacterEllipsis;
        metadata.TextWrapping = TextWrapping.NoWrap;
        labels.Children.Add(metadata);
        body.Children.Add(labels);
        button.Content = body;
        var menu = new ContextMenu { Style = StyleFor("ChatMenu") };
        var more = IconAction(SymbolKind.More, T("Workspace actions"), () =>
        {
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        });
        more.Margin = new Thickness(0, single ? 0 : 10, 10, 0);
        more.Width = 29;
        more.MinHeight = 29;
        more.VerticalAlignment = single ? VerticalAlignment.Center : VerticalAlignment.Top;
        more.HorizontalAlignment = HorizontalAlignment.Right;
        more.Content = Glyph(SymbolKind.More, "Secondary", 16);
        more.ContextMenu = button.ContextMenu = menu;
        tile.Children.Add(more);
        menu.PlacementTarget = more;

        void UpdateLabels()
        {
            title.Text = item.Name;
            button.ToolTip = item.Name.Length > 15 ? item.Name : null;
            AutomationProperties.SetName(button, item.Name);
            AutomationProperties.SetName(more, T("Actions for ") + item.Name);
        }
        UpdateLabels();
        AddMenuAction(menu, T("Rename"), () =>
        {
            var name = Prompt(T("Rename workspace"), T("Workspace name"), item.Name, T("Save"), 90);
            if (name is null || item.Name == name) return;
            var previous = item.Name;
            item.Name = name;
            if (!Save()) item.Name = previous;
            UpdateLabels();
            if (workspace == item) Render();
        });
        if (!SystemParameters.HighContrast)
            AddMenuAction(menu, T("Change cover"), () =>
            {
                var previous = item.Cover;
                if (ChooseCover(previous ?? 0) is not int choice || previous == choice) return;
                item.Cover = choice;
                if (!Save()) item.Cover = previous;
                DrawCover();
                if (workspace == item) WorkspaceThumbnail.Content = new CoverArt(item.Cover ?? 0);
                if (MotionEnabled)
                    art.BeginAnimation(OpacityProperty, new DoubleAnimation(.35, 1, TimeSpan.FromMilliseconds(220))
                        { FillBehavior = FillBehavior.Stop });
            });
        AddMenuAction(menu, T("Export ZIP"), () => ExportWorkspace(item));
        AddMenuAction(menu, T("Delete workspace"), () => DeleteWorkspace(item), destructive: true);

        var lift = new TranslateTransform();
        button.RenderTransform = more.RenderTransform = shadow.RenderTransform = lift;
        tile.MouseEnter += (_, _) => Lift(-2);
        tile.MouseLeave += (_, _) => Lift(0);
        void Lift(double offset)
        {
            if (!MotionEnabled) { lift.BeginAnimation(TranslateTransform.YProperty, null); lift.Y = 0; return; }
            var from = lift.Y;
            lift.Y = offset;
            lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, offset, TimeSpan.FromMilliseconds(165))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
            });
        }
        return tile;
    }

    private int? ChooseCover(int current)
    {
        var choices = new UniformGrid { Columns = 4, Margin = new Thickness(13, 10, 13, 17) };
        KeyboardNavigation.SetDirectionalNavigation(choices, KeyboardNavigationMode.Contained);
        var dialog = Dialog(T("Change cover"), choices, width: 510);
        string[] labels = [T("Summit"), T("Lake"), T("Observatory"), T("Lighthouse"), T("Bridge"), T("City"), T("Balloon"), T("Northern lights")];
        int? selected = null;
        for (int index = 0; index < CoverArt.Count; index++)
        {
            int id = index;
            var option = Button(labels[id], () =>
            {
                selected = id;
                dialog.DialogResult = true;
            }, "NavButton");
            option.ToolTip = labels[id];
            option.Padding = new Thickness(5);
            option.Margin = new Thickness(3);
            AutomationProperties.SetName(option, labels[id]);
            var stack = new StackPanel();
            var preview = new Grid { Width = 83, Height = 83, IsHitTestVisible = false };
            preview.Children.Add(new CoverArt(id));
            if (current == id)
            {
                option.Background = Colour("Selected");
                option.BorderBrush = Colour("AccentBorder");
                AutomationProperties.SetItemStatus(option, T("Current cover"));
                var check = Glyph(SymbolKind.Check, "Ink", 13);
                preview.Children.Add(new Border
                {
                    Child = check, Width = 21, Height = 21, HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top, Background = Colour("Action"), CornerRadius = new(11),
                    Margin = new Thickness(0,4,4,0), BorderBrush = Colour("Ink"), BorderThickness = new Thickness(1)
                });
                dialog.Loaded += (_, _) => option.Focus();
            }
            stack.Children.Add(preview);
            var label = Text(labels[id], 12, "Text", current == id);
            label.Margin = Space(6, 2);
            label.TextAlignment = TextAlignment.Center;
            stack.Children.Add(label);
            option.Content = stack;
            choices.Children.Add(option);
        }
        return dialog.ShowDialog() == true ? selected : null;
    }

    private void AddMenuAction(ContextMenu menu, string name, Action action, bool destructive = false)
    {
        var option = new MenuItem { Header = name, Style = StyleFor("ChatMenuItem") };
        if (destructive) option.Foreground = Colour("Error");
        option.Click += (_, _) => { if (!Busy) action(); };
        menu.Items.Add(option);
    }
}
