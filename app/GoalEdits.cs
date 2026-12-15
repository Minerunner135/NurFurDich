using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace NurFurDich;

internal static class GoalEdits
{
    // Only transfer a learner's edits and progress when a source anchor still identifies
    // the same objective. Labels alone can repeat in several assessments.
    internal static LearningPlan Reconcile(LearningPlan? previous, LearningPlan fresh)
    {
        if (previous is null) return fresh;
        var existing = previous.Objectives.Where(g => !g.Personal).ToList();
        var assigned = new HashSet<Guid>();
        var merged = new List<LearningGoal>();
        foreach (var next in fresh.Objectives)
        {
            var candidates = existing.Where(g => !assigned.Contains(g.Id) && g.IsOfficial == next.IsOfficial &&
                (g.IsOfficial || LearningBlocks.Key(g.OriginalLabel ?? g.Label) == LearningBlocks.Key(next.Label)) &&
                g.Evidence.Any(link => (!g.IsOfficial || link.Kind == "official") && next.Evidence.Contains(link)))
                .Take(2).ToArray();
            if (candidates.Length != 1)
            {
                merged.Add(next);
                continue;
            }
            var old = candidates[0];
            assigned.Add(old.Id);
            bool renamed = old.OriginalLabel is not null;
            bool corrected = old.Origin == LbOrigin.Manual && fresh.Blocks?.Any(b => b.Code == old.Lb) == true;
            merged.Add(next with
            {
                Id = old.Id, OriginalLabel = renamed ? next.Label : null, Label = renamed ? old.Label : next.Label,
                Lb = corrected ? old.Lb : next.Lb, Origin = corrected ? LbOrigin.Manual : next.Origin
            });
        }
        foreach (var goal in previous.Objectives.Where(g => g.Personal))
            merged.Add(fresh.Blocks?.Any(b => b.Code == goal.Lb) == true ? goal : goal with { Lb = "" });
        return fresh with { Objectives = merged };
    }
}

public partial class MainWindow
{
    private void EditObjective(Workspace item, LearningGoal? goal)
    {
        if (Busy || workspace != item) return;
        var previous = item.LearningPlan;
        var plan = previous ?? new LearningPlan([], [], Blocks: []);
        var body = Stack(20);
        var field = Field(T("Lernziel"), goal?.Label ?? "", 90);
        AddSetting(body, T("Lernziel"), field);
        var blocks = (plan.Blocks ?? []).ToList();
        var codes = new[] { "" }.Concat(blocks.Select(b => b.Code)).ToArray();
        var lb = new ComboBox
        {
            ItemsSource = new[] { T("Noch nicht zugeordnet") }.Concat(blocks.Select(BlockTitle)).ToList(),
            SelectedIndex = Math.Max(0, Array.IndexOf(codes, goal?.Lb ?? "")), MinHeight = 36
        };
        AutomationProperties.SetName(lb, "LB");
        if (blocks.Count > 0) AddSetting(body, "LB", lb);
        if (goal is { Personal: false })
        {
            var hint = Text(T("Ursprünglicher Titel · ") + (goal.OriginalLabel ?? goal.Label), 13, "Secondary");
            hint.Margin = Space(12);
            body.Children.Add(hint);
        }
        var dialog = Dialog(goal == null ? T("Lernziel hinzufügen") : T("Lernziel bearbeiten"), body, 450, german: true);
        var save = Button(T("Speichern"), () => dialog.DialogResult = true, "PrimaryButton");
        save.IsDefault = true;
        var error = Text("", 12, "Error");
        body.Children.Add(error);
        void Validate()
        {
            string label = LearningBlocks.Key(field.Text);
            bool duplicate = plan.Objectives.Any(g => g.Id != goal?.Id && g.Lb == codes[lb.SelectedIndex] &&
                LearningBlocks.Key(g.Label) == label);
            error.Text = duplicate ? T("Dieses Lernziel ist bereits in dieser Gruppe.") : "";
            save.IsEnabled = label.Length != 0 && !duplicate;
        }
        field.TextChanged += (_, _) => Validate();
        lb.SelectionChanged += (_, _) => Validate();
        Validate();
        AddDialogActions(dialog, body, T("Abbrechen"), save);
        dialog.Loaded += (_, _) => { field.Focus(); field.SelectAll(); };
        if (dialog.ShowDialog() != true || item.LearningPlan != previous) return;
        string label = field.Text.Trim();
        string block = codes[lb.SelectedIndex];
        string? original = goal is { Personal: false } ? goal.OriginalLabel ?? goal.Label : null;
        var revised = goal is null ? new LearningGoal(block, label, [], LbOrigin.Manual) { Personal = true } :
            goal with { Label = label, Lb = block, OriginalLabel = label == original ? null : original,
                Origin = goal.Lb == block ? goal.Origin : LbOrigin.Manual };
        var goals = new List<LearningGoal>(plan.Objectives);
        if (goal is null) goals.Add(revised);
        else goals[goals.IndexOf(goal)] = revised;
        item.LearningPlan = plan with { Objectives = goals };
        if (!Save()) { item.LearningPlan = previous; return; }
        Session(item).CollapsedBlocks.Remove(block);
        Render();
        Say(T("Lernziel gespeichert."));
    }

    private void RemovePersonalObjective(Workspace item, LearningPlan plan, LearningGoal goal)
    {
        if (!goal.Personal || item.LearningPlan != plan ||
            !Confirm(T("Lernziel löschen"), goal.Label, T("Löschen"), T("Abbrechen"))) return;
        var remaining = plan.Objectives.Where(g => g.Id != goal.Id).ToList();
        item.LearningPlan = remaining.Count == 0 ? null : plan with { Objectives = remaining };
        if (!Save()) { item.LearningPlan = plan; return; }
        Render();
    }

    private static Material[] NewGoalDocuments(Workspace item) =>
        item.LearningPlan is { NeedsUpdate: false, Documents.Count: > 0 } previous
            ? item.Materials.Where(m => !previous.Documents.Contains(m.Id)).ToArray() : [];
}
