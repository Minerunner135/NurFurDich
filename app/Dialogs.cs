using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;

namespace NurFurDich;

public partial class MainWindow
{
    private Window Dialog(string title, UIElement content, double width = 425, Window? owner = null,
        bool resizable = false, bool german = false, Func<bool>? dismissOverlay = null)
    {
        var window = new Window
        {
            Owner = owner ?? this, Title = title, Width = Math.Min(width, SystemParameters.WorkArea.Width - 32),
            SizeToContent = SizeToContent.Height, WindowStyle = WindowStyle.None,
            ResizeMode = resizable ? ResizeMode.CanResize : ResizeMode.NoResize,
            MaxHeight = SystemParameters.WorkArea.Height - 32,
            Background = Colour("Main"), Foreground = Colour("Text"), FontFamily = FontFamily, FontSize = 13,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            UseLayoutRounding = true, SnapsToDevicePixels = true
        };
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = resizable ? 41 : 47, CornerRadius = new CornerRadius(10), GlassFrameThickness = new Thickness(0),
            ResizeBorderThickness = new Thickness(resizable ? 6 : 0), UseAeroCaptionButtons = false
        });
        var layout = new DockPanel();
        var header = new DockPanel { Height = 47, Margin = new Thickness(18, 0, 9, 0) };
        var close = IconAction(SymbolKind.Close, german ? T("Schliessen") : T("Close"), window.Close);
        close.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(close, Dock.Right);
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        header.Children.Add(close);
        var caption = Text(title, 15, strong: true);
        caption.VerticalAlignment = VerticalAlignment.Center;
        caption.TextTrimming = TextTrimming.CharacterEllipsis;
        caption.TextWrapping = TextWrapping.NoWrap;
        caption.Margin = new Thickness(0, 0, 10, 0);
        AutomationProperties.SetHeadingLevel(caption, AutomationHeadingLevel.Level1);
        header.Children.Add(caption);
        var captionBar = new Border { Child = header, BorderBrush = Colour("Line"), BorderThickness = new Thickness(0, 0, 0, 1) };
        DockPanel.SetDock(captionBar, Dock.Top);
        layout.Children.Add(captionBar);
        layout.Children.Add(content);
        window.Content = new Border { Child = layout, Background = Colour("Main"), BorderThickness = new Thickness(1), BorderBrush = Colour("Border") };
        window.SourceInitialized += (_, _) => SetLightCaption(window);
        window.PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape || args.Handled) return;
            args.Handled = true;
            if (dismissOverlay?.Invoke() != true) window.Close();
        };
        window.Loaded += (_, _) => Reveal(content, 5);
        return window;
    }

    private string? Prompt(string title, string label, string initial, string action, int max, Window? owner = null,
        string cancelText = "Cancel")
    {
        var content = new StackPanel { Margin = new Thickness(20, 8, 20, 20) };
        var field = Field(label, initial, max);
        field.MinHeight = 39;
        AddSetting(content, label, field);
        var window = Dialog(title, content, owner: owner, german: cancelText == "Abbrechen");
        var confirm = Button(action, () => window.DialogResult = true, "PrimaryButton");
        confirm.IsDefault = true;
        confirm.IsEnabled = !string.IsNullOrWhiteSpace(initial);
        field.TextChanged += (_, _) => confirm.IsEnabled = !string.IsNullOrWhiteSpace(field.Text);
        AddDialogActions(window, content, cancelText, confirm);
        window.Loaded += (_, _) => { field.Focus(); field.SelectAll(); };
        return window.ShowDialog() == true ? field.Text.Trim() : null;
    }

    private bool Confirm(string title, string message, string action, string cancelText = "Cancel")
    {
        var content = Stack(20);
        var detail = Text(message, 14, "Secondary");
        detail.LineHeight = 22;
        content.Children.Add(detail);
        var dialog = Dialog(title, content, german: cancelText == "Abbrechen");
        var confirm = Button(action, () => dialog.DialogResult = true);
        confirm.Foreground = Colour("Error");
        confirm.BorderBrush = Colour("Error");
        confirm.MinHeight = 36;
        var cancel = AddDialogActions(dialog, content, cancelText, confirm);
        dialog.Loaded += (_, _) => cancel.Focus();
        return dialog.ShowDialog() == true;
    }

    private Button AddDialogActions(Window window, StackPanel content, string cancelText, Button confirm)
    {
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = Space(20) };
        var cancel = Button(T(cancelText), () => window.DialogResult = false, "NavButton");
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(0, 0, 8, 0);
        cancel.MinHeight = 36;
        toolbar.Children.Add(cancel);
        toolbar.Children.Add(confirm);
        content.Children.Add(toolbar);
        return cancel;
    }
}
