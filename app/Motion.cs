using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Media.Animation;

namespace NurFurDich;

internal static class InterfaceMotion
{
    public static bool Enabled => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast &&
        !(AppContext.TryGetSwitch("NurFurDich.ReduceMotion", out bool reduced) && reduced);
}

public partial class MainWindow
{
    private static bool MotionEnabled => InterfaceMotion.Enabled;

    private static DoubleAnimation Ease(double from, double to, int duration) =>
        new(from, to, TimeSpan.FromMilliseconds(duration))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
        };

    private static void Reveal(UIElement element, double distance = 7)
    {
        if (!MotionEnabled) return;
        var move = new TranslateTransform();
        element.RenderTransform = move;
        move.BeginAnimation(TranslateTransform.YProperty, Ease(distance, 0, 185));
        element.BeginAnimation(OpacityProperty, Ease(.42, 1, 160));
    }

    private readonly DispatcherTimer statusExpiry = new();

    private void Say(string message, bool error = false, bool ongoing = false)
    {
        statusExpiry.Stop();
        StatusText.BeginAnimation(OpacityProperty, null);
        StatusText.Text = message;
        StatusText.Foreground = Colour(error ? "Error" : "Muted");
        StatusText.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
        if (StatusText.Visibility == Visibility.Collapsed) return;
        if (MotionEnabled) StatusText.BeginAnimation(OpacityProperty, Ease(.3, 1, 135));
        if (ongoing) return;
        statusExpiry.Interval = TimeSpan.FromSeconds(error ? 12 : 4);
        statusExpiry.Start();
    }

    private void DismissStatus(object? sender, EventArgs args)
    {
        statusExpiry.Stop();
        if (!MotionEnabled) { Say(""); return; }
        var fade = Ease(1, 0, 190);
        fade.Completed += (_, _) => Say("");
        StatusText.BeginAnimation(OpacityProperty, fade);
    }

    private StackPanel Thinking(TextBlock label)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, MinHeight = 26 };
        label.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(label);
        for (int i = 0; i < 3; i++)
        {
            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 4, Height = 4, Fill = Colour("Muted"), Margin = new Thickness(i == 0 ? 7 : 4, 4, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
            };
            row.Children.Add(dot);
            if (!MotionEnabled) continue;
            var delay = TimeSpan.FromMilliseconds(i * 115);
            var hop = new TranslateTransform();
            dot.RenderTransform = hop;
            dot.Loaded += (_, _) =>
            {
                var pulse = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(1080),
                    BeginTime = delay, RepeatBehavior = RepeatBehavior.Forever };
                pulse.KeyFrames.Add(new EasingDoubleKeyFrame(-3.5, KeyTime.FromPercent(.18), new SineEase { EasingMode = EasingMode.EaseOut }));
                pulse.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(.38), new SineEase { EasingMode = EasingMode.EaseInOut }));
                hop.BeginAnimation(TranslateTransform.YProperty, pulse);
            };
            dot.Unloaded += (_, _) => hop.BeginAnimation(TranslateTransform.YProperty, null);
        }
        return row;
    }

    private static void AnimateSwitch(object sender, RoutedEventArgs args)
    {
        if (!MotionEnabled || sender is not CheckBox { IsLoaded: true } control ||
            control.Template.FindName("Thumb", control) is not UIElement thumb) return;
        var offset = thumb.RenderTransform is TranslateTransform last ? last.X : 0;
        var slide = new TranslateTransform();
        thumb.RenderTransform = slide;
        slide.BeginAnimation(TranslateTransform.XProperty, Ease(offset + (control.IsChecked == true ? -16 : 16), 0, 145));
    }

    private bool InspectorOpen => page is ("Materials" or "Lernchat") && (showMeta || shownSource is not null);
    private double FrameWidth => WindowFrame.ActualWidth > 0 ? WindowFrame.ActualWidth : Width;
    private bool CompactInspector => InspectorOpen && FrameWidth < 1050;
    private int libraryTransition;

    private void ToggleLibrary(object sender, RoutedEventArgs args)
    {
        if (CompactInspector)
        {
            if (Busy) { LibraryBookmark.IsChecked = false; return; }
            libraryOpen = true;
            showMeta = false;
            shownSource = null;
            RenderInspector();
            return;
        }
        libraryOpen = !libraryOpen;
        ApplyLibraryLayout(animate: true);
        ResizeInspector();
    }

    private void ApplyLibraryLayout(bool animate = false)
    {
        var visible = libraryOpen && !CompactInspector;
        bool primary = page is "Home" or "Workspaces" or "Settings";
        if (primary) visible = true;
        var currentEdge = LibraryWidth.Width.Value + BookmarkSlide.X;
        var nextEdge = visible ? Library.Width : 0;
        var revision = ++libraryTransition;

        LibraryBookmark.Visibility = primary ? Visibility.Collapsed : Visibility.Visible;
        BrandSpace.Width = visible ? Library.Width : 52;
        BrandName.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        SettingsNav.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
        LibraryBookmark.IsChecked = visible;
        var hint = visible ? T("Hide sidebar") : T("Show sidebar");
        LibraryBookmark.ToolTip = hint + " · Ctrl+B";
        System.Windows.Automation.AutomationProperties.SetName(LibraryBookmark, hint);
        WorkspaceSurface.Margin = new Thickness(22, 4, InspectorOpen ? 13 : 19, 18);
        LibraryWidth.Width = new GridLength(nextEdge);
        Library.IsHitTestVisible = visible;
        Library.IsEnabled = visible;

        LibrarySlide.BeginAnimation(TranslateTransform.XProperty, null);
        BookmarkSlide.BeginAnimation(TranslateTransform.XProperty, null);
        PageSlide.BeginAnimation(TranslateTransform.XProperty, null);
        if (!animate || primary || !MotionEnabled || Math.Abs(currentEdge - nextEdge) < .1)
        {
            Library.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        // Slide the whole sheet and its attached bookmark together. Reflow the document only once.
        const int duration = 225;
        Library.Visibility = Visibility.Visible;
        var slide = Ease(currentEdge - Library.Width, nextEdge - Library.Width, duration);
        if (!visible)
            slide.Completed += (_, _) =>
            {
                if (revision == libraryTransition) Library.Visibility = Visibility.Collapsed;
            };
        LibrarySlide.BeginAnimation(TranslateTransform.XProperty, slide);
        BookmarkSlide.BeginAnimation(TranslateTransform.XProperty, Ease(currentEdge - nextEdge, 0, duration));
        PageSlide.BeginAnimation(TranslateTransform.XProperty, Ease((currentEdge - nextEdge) * .47, 0, duration));
    }

    private void ResizeInspector()
    {
        var open = InspectorOpen;
        var available = FrameWidth;
        var width = open ? Math.Clamp(available * .29, 280, 350) + Inspector.Margin.Right : 0;
        var opening = InspectorWidth.Width.Value == 0 && open;
        bool expectLibrary = page is "Home" or "Workspaces" or "Settings" || libraryOpen && !CompactInspector;
        if (expectLibrary != (LibraryWidth.Width.Value > 0)) ApplyLibraryLayout(animate: true);
        WorkspaceSurface.Margin = new Thickness(22, 4, open ? 13 : 19, 18);
        FitHeader();
        InspectorWidth.Width = new GridLength(Math.Round(width));
        Inspector.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (opening && MotionEnabled)
        {
            PanelSlide.BeginAnimation(TranslateTransform.XProperty, Ease(32, 0, 215));
            Inspector.BeginAnimation(OpacityProperty, Ease(.48, 1, 180));
        }
    }
}
