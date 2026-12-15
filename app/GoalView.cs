using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NurFurDich;

public partial class MainWindow
{
    private Button? goalAction;

    private string GoalCount(int count) => count == 1 ? T("1 Lernziel") : EnglishTutor ? $"{count} objectives" : $"{count} Lernziele";

    private static string BlockTitle(AssessmentBlock block) =>
        block.Kind.Length == 0 ? block.Code : $"{block.Code} · {block.Kind}";

    private UIElement LearningObjectives(Workspace item)
    {
        var plan = item.LearningPlan;
        var state = Session(item);
        var problem = state.GoalProblem;
        state.GoalProblem = null;
        bool empty = plan is null || plan.Objectives.Count == 0;
        var shell = new DockPanel { Margin = new Thickness(28, 0, 24, 0), MaxWidth = 770 };
        var heading = new DockPanel { Margin = new Thickness(0, 30, 0, 17) };
        var title = Text(T("Lernziele"), 25, strong: true);
        title.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        DockPanel.SetDock(heading, Dock.Top);
        shell.Children.Add(heading);

        var create = IconAction(SymbolKind.Add, T("Lernziel hinzufügen"), () => EditObjective(item, null));
        create.Margin = new Thickness(6, 0, 0, 0);
        create.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(create, Dock.Right);
        heading.Children.Add(create);
        if (!empty && item.Materials.Count != 0)
        {
            var refresh = LabelAction(SymbolKind.Rotate, T("Aktualisieren"), () => StartGoals(item));
            refresh.MinHeight = 36;
            refresh.VerticalAlignment = VerticalAlignment.Center;
            refresh.ToolTip = T("Alle Unterlagen erneut mit GPT-6.3 Astra auswerten");
            DockPanel.SetDock(refresh, Dock.Right);
            heading.Children.Add(refresh);
            goalAction = refresh;
        }
        else
        {
            goalAction = create;
        }
        heading.Children.Add(title);
        if (problem is not null)
        {
            var feedback = new DockPanel { Margin = Space(1, 16) };
            DockPanel.SetDock(feedback, Dock.Top);
            var settings = Button(T("Settings"), () => { settingsSection = 0; Navigate("Settings"); });
            settings.Margin = new Thickness(12, 0, 0, 0);
            settings.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(settings, Dock.Right);
            feedback.Children.Add(settings);
            var detail = Text(problem, 13, "Error");
            detail.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetLiveSetting(detail, AutomationLiveSetting.Assertive);
            feedback.Children.Add(detail);
            shell.Children.Add(feedback);
        }
        if (empty)
        {
            var welcome = Stack();
            welcome.MaxWidth = 440;
            welcome.VerticalAlignment = VerticalAlignment.Center;
            welcome.Margin = new Thickness(0, 10, 0, 65);
            var mark = WelcomeArt(SymbolKind.Target);
            welcome.Children.Add(mark);
            var caption = Text(T("Noch nicht generiert"), 22, strong: true);
            caption.TextAlignment = TextAlignment.Center;
            welcome.Children.Add(caption);
            bool hasPdfs = item.Materials.Count > 0;
            var description = Text(hasPdfs ? CourseSize(item) + " · GPT-6.3 Astra" :
                T("Füge zuerst Unterlagen für diesen Arbeitsbereich hinzu."), 14, "Muted");
            description.TextAlignment = TextAlignment.Center;
            description.Margin = Space(8, 21);
            welcome.Children.Add(description);
            var action = hasPdfs
                ? Button(T("Lernziele generieren"), () => StartGoals(item), "PrimaryButton")
                : LabelAction(SymbolKind.Add, T("Dateien hinzufügen"), () => Import(item), "PrimaryButton");
            if (hasPdfs) AutomationProperties.SetName(action, T("Lernziele generieren"));
            action.HorizontalAlignment = HorizontalAlignment.Center;
            welcome.Children.Add(action);
            goalAction = action;
            shell.Children.Add(Scroll(welcome));
            return shell;
        }

        var groups = plan!.Groups().ToArray();
        var blocks = plan.Blocks ?? [];
        bool current = plan.Current(item);
        if (!current)
        {
            var notice = Text(T("Die Unterlagen haben sich geändert. Aktualisiere deine Lernziele."), 14, "Warning");
            notice.Margin = Space(0, 14);
            var change = new DockPanel();
            DockPanel.SetDock(change, Dock.Top);
            if (NewGoalDocuments(item) is { Length: > 0 } additions)
            {
                var menu = new ContextMenu { Style = StyleFor("ChatMenu"), Placement = PlacementMode.Bottom };
                var choose = LabelAction(SymbolKind.Add, T("Einzeln auswerten"), () =>
                {
                    if (additions.Length == 1) StartGoals(item, additions[0]);
                    else menu.IsOpen = true;
                }, "PanelAction");
                menu.PlacementTarget = choose;
                foreach (var doc in additions) AddMenuAction(menu, doc.Name, () => StartGoals(item, doc));
                choose.Margin = new Thickness(12, 0, 0, 14);
                DockPanel.SetDock(choose, Dock.Right);
                change.Children.Add(choose);
            }
            notice.VerticalAlignment = VerticalAlignment.Center;
            change.Children.Add(notice);
            shell.Children.Add(change);
        }
        else if (blocks.Count > 0 && plan.Objectives.Any(g => g.Origin == LbOrigin.Suggested || g.Lb == ""))
        {
            int suggestions = plan.Objectives.Count(g => g.Origin == LbOrigin.Suggested);
            string hint = suggestions switch
            {
                0 => T("Offene Lernziele kannst du über ⋮ einer LB zuordnen."),
                _ when blocks.Count == 1 => T("Für diesen Kurs wurde nur eine LB gefunden. Die Zuordnung ist ein Vorschlag."),
                _ when suggestions == plan.Objectives.Count => T("Die LB-Zuordnung ist ein Vorschlag. Über ⋮ kannst du sie anpassen."),
                1 => T("Eine LB-Zuordnung ist vorgeschlagen. Über ⋮ kannst du sie anpassen."),
                _ => EnglishTutor ? $"{suggestions} LB assignments are suggestions. Use ⋮ to change them." :
                $"{suggestions} LB-Zuordnungen sind Vorschläge. Über ⋮ kannst du sie anpassen."
            };
            var info = Text(hint, 13, "Muted");
            info.Margin = Space(-5, 21);
            DockPanel.SetDock(info, Dock.Top);
            shell.Children.Add(info);
        }
        var list = new StackPanel { Margin = new Thickness(0, 1, 12, 30) };
        var scroll = Scroll(list);
        shell.Children.Add(scroll);
        rememberPosition = () => { if (scroll.IsLoaded) state.GoalOffset = scroll.VerticalOffset; };
        scroll.Loaded += (_, _) => scroll.ScrollToVerticalOffset(state.GoalOffset);
        if (groups.Length > 1)
        {
            HistoryRule.Visibility = BlockScroll.Visibility = Visibility.Visible;
            var overview = Text(T("LB-Übersicht"), 12, "Muted", strong: true);
            overview.Margin = new Thickness(9, 6, 0, 8);
            BlockNavigation.Children.Add(overview);
        }

        foreach (var group in groups)
        {
            string block = group.Key;
            string name = block.Length != 0 ? block : blocks.Count == 0 && groups.Length == 1 ?
                T("Alle Lernziele") : T("Noch nicht zugeordnet");
            string headingText = blocks.FirstOrDefault(b => b.Code == block) is { } descriptor ?
                BlockTitle(descriptor) : name;
            var section = new StackPanel { Margin = Space(0, 20) };
            var header = Button(name, style: "NavButton");
            header.Padding = new Thickness(6, 7, 11, 7);
            var label = new DockPanel();
            var count = Text(GoalCount(group.Count()), 13, "Muted");
            count.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(count, Dock.Right);
            label.Children.Add(count);
            var chevron = Glyph(SymbolKind.Right, "Primary", 17);
            chevron.Margin = new Thickness(0, 0, 9, 0);
            chevron.RenderTransformOrigin = new Point(.5, .5);
            var turn = new RotateTransform();
            chevron.RenderTransform = turn;
            label.Children.Add(chevron);
            var groupTitle = Text(headingText, 17, strong: true);
            AutomationProperties.SetHeadingLevel(groupTitle, AutomationHeadingLevel.Level2);
            label.Children.Add(groupTitle);
            header.Content = label;
            AutomationProperties.SetName(header, name);
            section.Children.Add(header);
            var entries = new StackPanel { Margin = new Thickness(14, 3, 10, 4) };
            int index = 0;
            foreach (var goal in group)
            {
                var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6), MinHeight = 35 };
                var number = Text((++index).ToString("00"), 13, "Muted");
                number.Width = 39;
                number.FontFamily = new FontFamily("Cascadia Mono, Consolas");
                number.FontSize = 12;
                number.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(number);
                {
                    var actions = new ContextMenu { Style = StyleFor("ChatMenu"), Placement = PlacementMode.Bottom };
                    var more = IconAction(SymbolKind.More, T("Lernzieloptionen für ") + goal.Label, () =>
                    {
                        if (!Busy) actions.IsOpen = true;
                    }, "ChatMenuButton");
                    more.Height = more.Width = 32;
                    more.Margin = new Thickness(10, 0, 0, 0);
                    more.ToolTip = T("Üben, bearbeiten und zuordnen");
                    actions.PlacementTarget = more;
                    more.ContextMenu = row.ContextMenu = actions;
                    if (current)
                        foreach (var destination in blocks.Where(b => b.Code != block))
                            AddMenuAction(actions, T("Zu ") + BlockTitle(destination), () =>
                                MoveObjective(item, plan, goal, destination.Code));
                    AddMenuAction(actions, T("Üben"), () => PracticeGoal(item, goal));
                    AddMenuAction(actions, T("Bearbeiten"), () => EditObjective(item, goal));
                    if (goal.Personal)
                        AddMenuAction(actions, T("Löschen"), () => RemovePersonalObjective(item, plan, goal), true);
                    DockPanel.SetDock(more, Dock.Right);
                    row.Children.Add(more);
                }
                var progress = SkillProgress.For(item, goal.Id);
                if (progress.Count > 0)
                {
                    var result = Text(T(progress.Caption), 12, "Secondary");
                    result.Margin = new Thickness(10, 0, 0, 0);
                    result.VerticalAlignment = VerticalAlignment.Center;
                    DockPanel.SetDock(result, Dock.Right);
                    row.Children.Add(result);
                }
                var text = Text(goal.Label, 15);
                text.VerticalAlignment = VerticalAlignment.Center;
                text.LineHeight = 23;
                var practice = Button(goal.Label, () => PracticeGoal(item, goal), "NavButton");
                practice.Content = text;
                practice.Padding = new Thickness(4, 3, 4, 3);
                practice.ToolTip = T("Dieses Lernziel üben");
                AutomationProperties.SetName(practice, T("Üben · ") + goal.Label);
                row.Children.Add(practice);
                entries.Children.Add(new Border
                {
                    Child = row, BorderThickness = new Thickness(0, index > 1 ? 1 : 0, 0, 0), BorderBrush = Colour("Line")
                });
            }
            var sheet = new Border
            {
                Child = entries, Background = Colour("Subtle"), CornerRadius = new CornerRadius(14),
                BorderBrush = Colour("Line"), BorderThickness = new Thickness(1), Margin = Space(6)
            };
            section.Children.Add(sheet);
            list.Children.Add(section);

            void Expand(bool show, bool animate)
            {
                if (show) state.CollapsedBlocks.Remove(block);
                else state.CollapsedBlocks.Add(block);
                sheet.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                var angle = turn.Angle;
                turn.Angle = show ? 90 : 0;
                if (animate && MotionEnabled)
                {
                    turn.BeginAnimation(RotateTransform.AngleProperty, Ease(angle, turn.Angle, 160));
                    if (show) Reveal(entries, 4);
                }
                AutomationProperties.SetItemStatus(header, show ? T("Aufgeklappt") : T("Zugeklappt"));
            }
            Expand(!state.CollapsedBlocks.Contains(block), false);
            header.Click += (_, _) => Expand(sheet.Visibility != Visibility.Visible, true);
            if (groups.Length > 1)
            {
                var jump = Button(name, () =>
                {
                    if (sheet.Visibility != Visibility.Visible) Expand(true, true);
                    list.UpdateLayout();
                    header.Focus();
                    scroll.ScrollToVerticalOffset(section.TranslatePoint(new Point(), list).Y);
                }, "NavButton");
                AutomationProperties.SetName(jump, T("Zu ") + name);
                var line = new DockPanel();
                var size = Text(group.Count().ToString(), 12, "Muted");
                size.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(size, Dock.Right);
                line.Children.Add(size);
                line.Children.Add(Text(headingText, 13, "Secondary"));
                jump.Content = line;
                BlockNavigation.Children.Add(jump);
            }
        }
        return shell;
    }

    private void MoveObjective(Workspace item, LearningPlan plan, LearningGoal goal, string code)
    {
        if (Busy || !ReferenceEquals(item.LearningPlan, plan) || !plan.Current(item) ||
            plan.Blocks?.Any(block => block.Code == code) != true) return;
        var revised = plan.Objectives.Select(g => ReferenceEquals(g, goal) ?
            g with { Lb = code, Origin = LbOrigin.Manual } : g).ToList();
        item.LearningPlan = plan with { Objectives = revised };
        if (!Save()) { item.LearningPlan = plan; return; }
        Session(item).CollapsedBlocks.Remove(code);
        Render();
        Say(T("Lernziel nach ") + code + T(" verschoben."));
    }

    private bool ConfirmGoals(Workspace item, Material? addition = null)
    {
        var content = new StackPanel { Margin = new Thickness(22, 17, 22, 21) };
        var name = Text(item.Name, 16, strong: true);
        name.MaxHeight = 48;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        content.Children.Add(name);
        var meta = Text(CourseSize(item) + " · GPT-6.3 Astra", 13, "Muted");
        meta.Margin = Space(4, 16);
        content.Children.Add(meta);
        void Paragraph(string value)
        {
            var explanation = Text(value, 14, "Secondary");
            explanation.LineHeight = 21;
            explanation.Margin = Space(0, 11);
            content.Children.Add(explanation);
        }
        if (addition is null)
            Paragraph(T("Für diese Auswertung erhält OpenAI die Dateinamen und Texte aller Dokumente dieses Arbeitsbereichs sowie bei Bedarf PDF-Seitenbilder. Chats und Notizen sind ausgenommen."));
        else
            Paragraph(EnglishTutor ?
                $"Only “{addition.Name}” will be read again. OpenAI receives its name, text and PDF page images when needed, along with saved excerpts and LB descriptions from earlier analyses." :
                $"Neu eingelesen wird nur «{addition.Name}». OpenAI erhält Dateinamen, Text und bei Bedarf PDF-Seitenbilder dieser Datei. Für die Zuordnung werden gespeicherte Textauszüge und LB-Beschreibungen der bereits ausgewerteten Unterlagen erneut verwendet.");
        Paragraph(T("Astra übernimmt die offiziellen Lernziele, ordnet Aufgaben und Texte zu und ergänzt fehlende Ziele. Bei separaten LB-Übersichten schlägt Astra eine Zuordnung vor."));
        if (store.Data.Api.UseChatGptPlan)
            Paragraph(T("Die Auswertung kann mehrere Anfragen über dein ChatGPT-Kontingent benötigen."));
        else
            Paragraph(EnglishTutor ?
                $"The analysis may use several paid API requests. Your monthly budget has USD {api.Available:0.00} left." :
                $"Die Auswertung kann mehrere kostenpflichtige API-Anfragen auslösen. Vom Monatsbudget sind noch {api.Available:0.00} USD verfügbar.");
        var sharing = Text(store.Data.Api.ShareSources ?
            T("Der Tutor kann passende Textstellen im Lernchat verwenden.") :
            T("Die Quellensuche im Lernchat bleibt ausgeschaltet. Du kannst sie dort unter «Quellen» aktivieren."), 13, "Muted");
        sharing.LineHeight = 19;
        content.Children.Add(sharing);
        var window = Dialog(T("Lernziele generieren"), Scroll(content), 478, german: true);
        var proceed = Button(T("Jetzt generieren"), () => window.DialogResult = true, "PrimaryButton");
        var back = AddDialogActions(window, content, T("Abbrechen"), proceed);
        window.Loaded += (_, _) => back.Focus();
        return window.ShowDialog() == true;
    }

    private async void StartGoals(Workspace item, Material? addition = null)
    {
        if (Busy || workspace != item || item.Materials.Count == 0 || !ConfirmGoals(item, addition)) return;
        await GenerateGoals(item, addition);
    }

    private async Task GenerateGoals(Workspace item, Material? addition = null)
    {
        if (Busy || page != "Lernziele" || workspace != item || !FlushNotes()) return;
        using var request = new CancellationTokenSource();
        pending = request;
        var state = Session(item);
        var panel = new StackPanel { MaxWidth = 370, Margin = new Thickness(28), VerticalAlignment = VerticalAlignment.Center };
        var icon = Glyph(SymbolKind.Target, "Primary", 42);
        icon.Margin = Space(0, 15);
        panel.Children.Add(icon);
        var stage = Text(T("Auswertung vorbereiten"), 21, strong: true);
        stage.TextAlignment = TextAlignment.Center;
        AutomationProperties.SetLiveSetting(stage, AutomationLiveSetting.Polite);
        panel.Children.Add(stage);
        var count = Text(CourseSize(item), 14, "Muted");
        count.TextAlignment = TextAlignment.Center;
        count.Margin = Space(7, 19);
        panel.Children.Add(count);
        var scale = new ScaleTransform(0, 1);
        var bar = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Colour("Primary"), RenderTransform = scale };
        var track = new Grid { ClipToBounds = true, Height = 4 };
        track.Children.Add(bar);
        if (MotionEnabled)
        {
            var movement = new TranslateTransform();
            var activity = new Border
            {
                Background = Colour("Primary"), Opacity = .55, Width = 62, HorizontalAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(2), RenderTransform = movement
            };
            track.Children.Add(activity);
            track.Loaded += (_, _) => movement.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(-activity.Width, track.ActualWidth, TimeSpan.FromSeconds(1.65))
                { RepeatBehavior = RepeatBehavior.Forever });
            track.Unloaded += (_, _) => movement.BeginAnimation(TranslateTransform.XProperty, null);
        }
        panel.Children.Add(new Border { Child = track, Background = Colour("Line"), CornerRadius = new CornerRadius(2) });
        var stop = Button(T("Abbrechen"), request.Cancel);
        stop.Margin = Space(24);
        stop.HorizontalAlignment = HorizontalAlignment.Center;
        stop.ToolTip = T("Abbrechen · Esc");
        panel.Children.Add(stop);
        BlockScroll.Visibility = HistoryRule.Visibility = Visibility.Collapsed;
        rememberPosition?.Invoke();
        rememberPosition = null;
        PageHost.Content = panel;
        Reveal(panel);
        stop.Focus();
        Say("");
        IProgress<GoalProgress> progress = new Progress<GoalProgress>(update =>
        {
            if (pending != request || request.IsCancellationRequested) return;
            bool newStage = stage.Text != T(update.Stage);
            stage.Text = T(update.Stage);
            count.Text = update.Total == 0 ? "GPT-6.3 Astra" :
                $"{update.Done} {(EnglishTutor ? "of" : "von")} {update.Total} " + (update.Stage switch
                {
                    "Unterlagen auswerten" => T("Seiten"),
                    "Lernziele nach LB ordnen" => T("Lernzielen"),
                    _ => T("Textstellen")
                });
            double previous = newStage ? 0 : scale.ScaleX;
            scale.ScaleX = update.Total == 0 ? 0 : (double)update.Done / update.Total;
            if (MotionEnabled) scale.BeginAnimation(ScaleTransform.ScaleXProperty, Ease(previous, scale.ScaleX, 200));
        });

        try
        {
            var plan = await GoalAnalysis.Generate(store, item, api, progress, request.Token, addition?.Id);
            request.Token.ThrowIfCancellationRequested();
            store.SaveLearningPlan(item, plan, addition?.Id);
            rememberPosition = null;
            state.GoalOffset = 0;
            state.CollapsedBlocks.Clear();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { Say(T("Auswertung abgebrochen.")); }
        catch (OperationCanceledException) { state.GoalProblem = T("Die Auswertung hat zu lange gedauert. Versuche es erneut."); }
        catch (HttpRequestException) { state.GoalProblem = T("OpenAI ist nicht erreichbar. Prüfe deine Verbindung."); }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or FormatException)
        {
            state.GoalProblem = T("Die Antwort von Astra war unvollständig. Starte die Auswertung erneut.");
        }
        catch (Exception error) when (error is InvalidDataException or InvalidOperationException)
        {
            state.GoalProblem = T(error.Message);
        }
        catch (Exception)
        {
            state.GoalProblem = T("Die Unterlagen konnten nicht vollständig gelesen oder die Lernziele nicht gespeichert werden. Prüfe den Datenordner.");
        }
        finally
        {
            pending = null;
            Render();
            if (PageHost.Content is UIElement next) Reveal(next);
            if (!closeAfterOperation) goalAction?.Focus();
            CompleteDeferredClose();
        }
    }
}
