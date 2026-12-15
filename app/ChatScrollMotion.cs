using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NurFurDich;

internal sealed class ChatScrollMotion
{
    private const double WheelStep = 46;
    private const double FineStep = 18;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScrollViewer, ChatScrollMotion> Motions = new();
    private int? lastInput;
    private bool fine;
    private bool pendingLayout;

    internal static ChatScrollMotion For(ScrollViewer view) =>
        Motions.GetValue(view, static v => new ChatScrollMotion(v));

    internal static void RegisterWheelHandling(Func<ModifierKeys> readModifiers) =>
        EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.PreviewMouseWheelEvent,
            new MouseWheelEventHandler((_, e) => RouteWheel(e, readModifiers())));

    private static void RouteWheel(MouseWheelEventArgs e, ModifierKeys modifiers)
    {
        if (e.Delta == 0 || modifiers != ModifierKeys.None) return;
        // Preview tunnels from the outside. Route once to the innermost
        // scrollable surface, skipping non-scrolling text presenters.
        for (var node = e.OriginalSource as DependencyObject; node != null; node = node switch
        {
            Visual or System.Windows.Media.Media3D.Visual3D => VisualTreeHelper.GetParent(node),
            FrameworkContentElement content => content.Parent,
            _ => LogicalTreeHelper.GetParent(node)
        })
        {
            if (node is not ScrollViewer view || view.ScrollableHeight <= 0 ||
                view.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled) continue;
            if (view.CanContentScroll && view.TemplatedParent is ItemsControl) return;
            For(view).OnWheel(e);
            return;
        }
    }

    private readonly ScrollViewer viewer;
    private double position;
    private double target;
    private long lastFrame;
    private bool animating;

    private ChatScrollMotion(ScrollViewer viewer)
    {
        this.viewer = viewer;
        viewer.PreviewMouseDown += (_, _) => Stop();
        viewer.PreviewKeyDown += (_, _) => Stop();
        viewer.Unloaded += (_, _) => Stop();
    }

    public bool IsAtEnd => viewer.ScrollableHeight - viewer.VerticalOffset < 1 &&
        (!animating || viewer.ScrollableHeight - target < 1);

    public void ScrollToEnd()
    {
        Stop();
        viewer.ScrollToEnd();
    }

    public void JumpToEnd()
    {
        if (!InterfaceMotion.Enabled ||
            viewer.ScrollableHeight - viewer.VerticalOffset > viewer.ViewportHeight * 3)
        {
            ScrollToEnd();
            return;
        }
        Stop();
        fine = false;
        position = viewer.VerticalOffset;
        target = viewer.ScrollableHeight;
        Start();
    }

    public void OffsetBy(double change)
    {
        position += change;
        target += change;
        viewer.ScrollToVerticalOffset(viewer.VerticalOffset + change);
    }

    private void OnWheel(MouseWheelEventArgs e)
    {
        e.Handled = true;
        // Windows also sends full detents for some touchpads. Slow dense
        // bursts as well as fractional deltas without delaying the first input.
        var gap = lastInput is int last ? unchecked((uint)(e.Timestamp - last)) : uint.MaxValue;
        lastInput = e.Timestamp;
        fine = e.Delta % Mouse.MouseWheelDeltaForOneLine != 0 || gap < 48 || (fine && gap < 110);
        if (!animating && !pendingLayout && (gap >= 110 || Math.Abs(position - viewer.VerticalOffset) > 1))
            position = target = viewer.VerticalOffset;
        var travel = -(double)e.Delta / Mouse.MouseWheelDeltaForOneLine * (fine ? FineStep : WheelStep);
        double limit = fine ? 48 : 92;

        // Reverse immediately when the reader changes wheel direction.
        if ((target - position) * travel < 0) target = position;
        var pending = Math.Clamp(target + travel - position, -limit, limit);
        target = Math.Clamp(position + pending, 0, viewer.ScrollableHeight);

        if (!InterfaceMotion.Enabled || target == position)
        {
            Stop();
            position = target;
            viewer.ScrollToVerticalOffset(target);
            // WPF applies offsets during layout. Accumulate same-frame
            // packets even with Windows animations disabled.
            if (!pendingLayout)
            {
                pendingLayout = true;
                _ = viewer.Dispatcher.InvokeAsync(() => pendingLayout = false,
                    System.Windows.Threading.DispatcherPriority.Loaded);
            }
            return;
        }

        Start();
    }

    private void Start()
    {
        if (animating) return;
        animating = true;
        lastFrame = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += Advance;
    }

    private void Advance(object? sender, EventArgs e)
    {
        var now = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(lastFrame, now).TotalMilliseconds;
        lastFrame = now;
        target = Math.Min(target, viewer.ScrollableHeight);
        position = Math.Min(position, viewer.ScrollableHeight);
        position += (target - position) * (1 - Math.Exp(-elapsed / (fine ? 29 : 50)));
        if (Math.Abs(target - position) < 0.5)
        {
            position = target;
            Stop();
        }
        viewer.ScrollToVerticalOffset(position);
    }

    private void Stop()
    {
        if (!animating) return;
        CompositionTarget.Rendering -= Advance;
        animating = false;
    }
}
