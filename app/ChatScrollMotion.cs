using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NurFurDich;

internal sealed class ChatScrollMotion
{
    private const double WheelStep = 46;
    private const double MaxPendingTravel = 138;
    private readonly ScrollViewer viewer;
    private double position;
    private double target;
    private long lastFrame;
    private bool animating;

    public ChatScrollMotion(ScrollViewer viewer)
    {
        this.viewer = viewer;
        viewer.PreviewMouseWheel += OnWheel;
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

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta == 0 || viewer.ScrollableHeight == 0) return;
        e.Handled = true;

        if (!animating) position = target = viewer.VerticalOffset;
        var travel = -e.Delta / (double)Mouse.MouseWheelDeltaForOneLine * WheelStep;

        // Reverse immediately when the reader changes wheel direction.
        if ((target - position) * travel < 0) target = position;
        var pending = Math.Clamp(target + travel - position, -MaxPendingTravel, MaxPendingTravel);
        target = Math.Clamp(position + pending, 0, viewer.ScrollableHeight);

        if (!SystemParameters.ClientAreaAnimation || target == position)
        {
            Stop();
            viewer.ScrollToVerticalOffset(target);
            return;
        }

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
        position += (target - position) * (1 - Math.Exp(-elapsed / 50));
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
