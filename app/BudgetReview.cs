using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace NurFurDich;

public partial class MainWindow
{
    private void BudgetSummary(Panel panel)
    {
        var usage = Text("", 12, "Secondary");
        usage.TextWrapping = TextWrapping.Wrap;
        usage.Margin = Space(10, 5);
        panel.Children.Add(usage);
        var review = Button(T("Review reservations…"));
        AutomationProperties.SetName(review, T("Review reservations…"));
        review.HorizontalAlignment = HorizontalAlignment.Left;
        review.Margin = Space(2, 8);
        panel.Children.Add(review);
        review.Click += (_, _) =>
        {
            if (!Busy && ReviewReservations()) Show();
        };
        Show();

        void Show()
        {
            usage.Text = T("Estimated usage this month") + $"  ·  USD {Number(api.Used)}";
            if (api.Reserved > 0)
                usage.Text += "\n" + T("Reserved while usage is unknown") + $"  ·  USD {Number(api.Reserved)}";
            review.Visibility = api.Reserved > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private bool ReviewReservations()
    {
        var pending = api.Reservations.OrderByDescending(x => x.ReservedAt).ToArray();
        if (pending.Length == 0) return true;
        var content = Stack(20);
        var detail = Text(T("An interrupted request may still cost money. Check the provider’s usage first. Enter the cost for this request only. Use 0 if you confirmed there was no charge."), 13, "Secondary");
        detail.TextWrapping = TextWrapping.Wrap;
        content.Children.Add(detail);
        var selector = new ComboBox
        {
            ItemsSource = pending.Select(p => $"{p.ReservedAt!.Value.ToLocalTime():dd.MM.yyyy  HH:mm:ss}   ·   USD {Number(p.Amount)}").ToArray(),
            SelectedIndex = 0, MinHeight = 36
        };
        AutomationProperties.SetName(selector, T("Reserved amount"));
        AddSetting(content, T("Reserved amount"), selector);
        var amount = Field(T("Verified cost in USD"), maxLength: 22);
        AddSetting(content, T("Verified cost in USD"), amount);
        var note = Text(T("This only updates the local budget. It has no effect on billing."), 12, "Muted");
        note.TextWrapping = TextWrapping.Wrap;
        content.Children.Add(note);
        note.Margin = Space(8);
        var dialog = Dialog(T("Review reservations"), content, 465);
        var submit = Button(T("Update local budget"), style: "PrimaryButton");
        AutomationProperties.SetName(submit, T("Update local budget"));
        submit.IsEnabled = false;
        selector.SelectionChanged += (_, _) => amount.Clear();
        amount.TextChanged += (_, _) => submit.IsEnabled = ParseNumber(amount.Text, out _);
        submit.Click += (_, _) =>
        {
            if (selector.SelectedIndex < 0 || !ParseNumber(amount.Text, out var cost)) return;
            try
            {
                api.Reconcile(pending[selector.SelectedIndex], cost);
                dialog.DialogResult = true;
            }
            catch (Exception error)
            {
                note.Text = T(error.Message);
                note.Foreground = Colour("Error");
            }
        };
        AddDialogActions(dialog, content, T("Cancel"), submit);
        dialog.Loaded += (_, _) => amount.Focus();
        return dialog.ShowDialog() == true;
    }
}
