using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace NurFurDich;

public partial class MainWindow
{
    private string T(string label) => UiText.In(store.Data.Language, label);
    private bool EnglishTutor => store.Data.Language == AppLanguage.English;
    private bool GermanUi => store.Data.Language == AppLanguage.German;
    private readonly List<Action> chromeLabels = [];

    private void BindChromeLanguage()
    {
        // Capture the static window chrome once, before any user data is bound.
        // Changing language must never reinterpret a user title as a resource key.
        void Collect(DependencyObject node)
        {
            void Capture(DependencyProperty property)
            {
                if (node.ReadLocalValue(property) is not string { Length: > 0 } original) return;
                if (original == "Back")
                    chromeLabels.Add(() => node.SetCurrentValue(property, GermanUi ? "Zurück" : original));
                else
                    chromeLabels.Add(() => node.SetCurrentValue(property, T(original)));
            }
            if (node is TextBlock) Capture(TextBlock.TextProperty);
            if (node is FrameworkElement) Capture(ToolTipProperty);
            Capture(AutomationProperties.NameProperty);
            foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>()) Collect(child);
        }
        Collect(this);
        foreach (var apply in chromeLabels) apply();
    }

    private Panel LanguageActions()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var guide = LabelAction(SymbolKind.Book, T("Quick guide"), ShowGuide, "NavButton");
        guide.Margin = new Thickness(0, 0, 8, 0);
        row.Children.Add(guide);
        var picker = new ComboBox
        {
            ItemsSource = new[] { T("Default · EN / DE"), "Deutsch", "English" },
            MinHeight = 33, Width = 165, ToolTip = T("Language"),
            SelectedIndex = Enum.IsDefined(store.Data.Language) ? (int)store.Data.Language : 0
        };
        AutomationProperties.SetName(picker, T("Language"));
        void Change(object sender, SelectionChangedEventArgs args)
        {
            if (picker.SelectedIndex < 0) return;
            var before = store.Data.Language;
            var next = (AppLanguage)picker.SelectedIndex;
            if (before == next) return;
            if (!Busy && AllowLeaveSettings())
            {
                store.Data.Language = next;
                if (Save())
                {
                    foreach (var apply in chromeLabels) apply();
                    UpdateWindowSizeButton();
                    Say("");
                    Render();
                    return;
                }
                store.Data.Language = before;
            }
            picker.SelectionChanged -= Change;
            picker.SelectedIndex = (int)before;
            picker.SelectionChanged += Change;
        }
        picker.SelectionChanged += Change;
        row.Children.Add(picker);
        return row;
    }

    private void ShowGuide()
    {
        if (Busy) return;
        var body = Stack(20);
        void Section(string name, string detail)
        {
            var group = SettingsGroup(body, T(name));
            StudyText(group, T(detail), size: 14);
        }
        Section("Start with a subject",
            "Create one workspace per course. Add PDF, Word or PowerPoint files in Materials, or drop them into the study chat.");
        Section("Learn at your own pace",
            "Add objectives by hand and practise offline. You can also review flashcards, plan an exam and take a timed mock exam in Study.");
        Section("Choose what you share",
            "Connect a tutor in Settings to ask questions or generate objectives. Review source access under Privacy. Memory is optional for each workspace.");
        Section("Keep a copy",
            "Export a ZIP from the workspace menu or Settings. Restoring it creates a separate copy. Keep the ZIP private.");
        Section("Keyboard shortcuts",
            "Ctrl+K to search, Ctrl+B for the sidebar, Enter to send, Ctrl+Enter for a new line and Esc to cancel.");
        var window = Dialog(T("Quick guide"), Scroll(body), 510);
        var done = Button(T("Done"), window.Close, "PrimaryButton");
        done.IsDefault = true;
        done.HorizontalAlignment = HorizontalAlignment.Right;
        done.Margin = Space(10);
        body.Children.Add(done);
        window.ShowDialog();
    }
}
