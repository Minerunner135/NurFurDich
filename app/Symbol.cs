using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NurFurDich;

// A common 20-unit grid keeps the toolbar, lists and reader aligned at every DPI.
public enum SymbolKind
{
    Book, Home, Search, Settings, Add, Close, Chat, Page, Library, Lock, Copy,
    Attach, Send, Stop, Left, Right, Down, Expand, Restore, More, Note, Check,
    Edit, Trash, Download, Import, Quiz, Summary, Minus, Fit, Rotate, Target, Filter,
    Grid, Panel, Swap, Arrow, Folder, PlusCircle, Cards, Calendar, Pin, Study
}

public sealed class Symbol : Control
{
    private static readonly IReadOnlyDictionary<SymbolKind, Geometry> Paths = new Dictionary<SymbolKind, Geometry>
    {
        [SymbolKind.Cards] = Path("M3 7 V5 Q3 3 5 3 H13 M6 8 Q6 6 8 6 H16 Q18 6 18 8 V15 Q18 17 16 17 H8 Q6 17 6 15 Z M9 10 H15 M9 13 H12"),
        [SymbolKind.Study] = Path("M1.5 7 L10 3 L18.5 7 L10 11 Z M5 9 V14 Q10 18 15 14 V9 M18.5 7 V13"),
        [SymbolKind.Calendar] = Path("M3 6 Q3 4 5 4 H15 Q17 4 17 6 V15 Q17 17 15 17 H5 Q3 17 3 15 Z M3 8 H17 M7 2 V5 M13 2 V5 M7 12 H9 M12 12 H13"),
        [SymbolKind.Pin] = Path("M11 2 L18 9 M12 3 L6 8 L3 8 L12 17 L12 14 L17 8 M7.5 12.5 L2.7 17.3"),
        [SymbolKind.Grid] = Path("M2.4 2.4 H8.2 V8.2 H2.4Z M11.8 2.4 H17.6 V8.2 H11.8Z M2.4 11.8 H8.2 V17.6 H2.4Z M11.8 11.8 H17.6 V17.6 H11.8Z"),
        [SymbolKind.Panel] = Path("M4 3 H16 Q18 3 18 5 V15 Q18 17 16 17 H4 Q2 17 2 15 V5 Q2 3 4 3Z M7 3 V17"),
        [SymbolKind.Swap] = Path("M6 7L10 3 14 7 M6 13 L10 17 14 13"),
        [SymbolKind.Arrow] = Path("M2.5 10 H17 M11 4 L17 10 L11 16"),
        [SymbolKind.Folder] = Path("M2 6 V4.5 Q2 3 3.5 3 H7 L9.7 6 H16.5 Q18 6 18 7.5 V15 Q18 16.5 16.5 16.5 H3.5 Q2 16.5 2 15Z M2 8 H18"),
        [SymbolKind.PlusCircle] = Path("M18 10 A8 8 0 1 1 2 10 A8 8 0 1 1 18 10 M6.5 10 H13.5 M10 6.5 V13.5"),
        [SymbolKind.Filter] = Path("M2 5 H18 M5 10 H15 M8 15 H12"),
        [SymbolKind.Target] = Path("M16.8 8.1 A7.3 7.3 0 1 1 11.9 3.2 M13.3 9.8 A3.7 3.7 0 1 1 10.2 6.7 M9.5 10.5 L15 5 M13.6 6.4 V3.9 L16 1.5 V4 H18.5 L16.1 6.4 Z"),
        [SymbolKind.Book] = Path("M10 5 Q6 2 1.7 3.4 L1.7 15.4 Q6 14 10 17 Q14 14 18.3 15.4 L18.3 3.4 Q14 2 10 5 V17"),
        [SymbolKind.Home] = Path("M1.8 9.1 L9 2.8 Q10 1.9 11 2.8 L18.2 9.1 M4 7.5 V16 Q4 17.5 5.5 17.5 H8 V12 H12 V17.5 H14.5 Q16 17.5 16 16 V7.5"),
        [SymbolKind.Search] = Path("M15 8.8 A6.3 6.3 0 1 1 2.4 8.8 A6.3 6.3 0 1 1 15 8.8 M13.4 13.4 L17.8 17.8"),
        [SymbolKind.Settings] = Path("M8.3 1.8 H11.7 L12.2 4 14 5 16.1 4.4 17.9 7.5 16.3 9 V11 L17.9 12.5 16.1 15.6 14 15 12.2 16 11.7 18.2 H8.3 L7.8 16 6 15 3.9 15.6 2.1 12.5 3.7 11 V9 L2.1 7.5 3.9 4.4 6 5 7.8 4 Z M13 10 A3 3 0 1 1 7 10 A3 3 0 1 1 13 10"),
        [SymbolKind.Add] = Path("M10 3 V17 M3 10 H17"),
        [SymbolKind.Close] = Path("M4 4 L16 16 M4 16 L16 4"),
        [SymbolKind.Chat] = Path("M6 3 H14 Q18 3 18 7 V11 Q18 15 14 15 H9 L4 18 V14.6 Q2 13.8 2 11 V7 Q2 3 6 3 Z M6 8 H14 M6 11 H11"),
        [SymbolKind.Page] = Path("M5.5 1.8 H11 L16.5 7.3 V16.2 Q16.5 18.2 14.5 18.2 H5.5 Q3.5 18.2 3.5 16.2 V3.8 Q3.5 1.8 5.5 1.8 Z M11 2 V6 Q11 7.3 12.3 7.3 H16 M7 11 H13 M7 14 H11"),
        [SymbolKind.Library] = Path("M2 3.4 H6 V17 H2 Z M6 3.4 H10 V17 H6 M11 4 L14.4 3 18 16 14.6 17 Z M2 7 H6 M6 13 H10"),
        [SymbolKind.Lock] = Path("M5 8 H15 Q17 8 17 10 V16 Q17 18 15 18 H5 Q3 18 3 16 V10 Q3 8 5 8 M6 8 V6 A4 4 0 1 1 14 6 V8 M10 12 V14"),
        [SymbolKind.Copy] = Path("M8 6.5 H15.5 Q17.5 6.5 17.5 8.5 V16 Q17.5 18 15.5 18 H8 Q6 18 6 16 V8.5 Q6 6.5 8 6.5 M13.5 4 V3.5 Q13.5 2 12 2 H4 Q2 2 2 4 V12 Q2 13.5 3.5 13.5"),
        [SymbolKind.Attach] = Path("M17.5 8 L9 16.5 C4.5 21 -1 15.5 3.5 11 L12 2.5 C15 -0.5 19 3.5 16 6.5 L8 14.5 C6.3 16.2 4.3 14.2 6 12.5 L13 5.5"),
        [SymbolKind.Send] = Path("M10 17 V3 M3.8 9.2 L10 3 L16.2 9.2"),
        [SymbolKind.Stop] = Path("M6 5 H14 Q15 5 15 6 V14 Q15 15 14 15 H6 Q5 15 5 14 V6 Q5 5 6 5 Z"),
        [SymbolKind.Left] = Path("M12.5 4.5 L7 10 L12.5 15.5"),
        [SymbolKind.Right] = Path("M7.5 4.5 L13 10 L7.5 15.5"),
        [SymbolKind.Down] = Path("M10 3 V17 M4.5 11.5 L10 17 L15.5 11.5"),
        [SymbolKind.Expand] = Path("M12 3 H17 V8 M17 3 L11.5 8.5 M8 17 H3 V12 M3 17 L8.5 11.5"),
        [SymbolKind.Restore] = Path("M2 3 V8 H7 M2 8 A8 8 0 1 1 3.3 14 M10 6 V10 L13 12"),
        [SymbolKind.More] = Path("M9.5 4.3 A.5 .5 0 1 1 10.5 4.3 A.5 .5 0 1 1 9.5 4.3 M9.5 10 A.5 .5 0 1 1 10.5 10 A.5 .5 0 1 1 9.5 10 M9.5 15.7 A.5 .5 0 1 1 10.5 15.7 A.5 .5 0 1 1 9.5 15.7"),
        [SymbolKind.Note] = Path("M5 2.5 H15 Q17.5 2.5 17.5 5 V12 L12 17.5 H5 Q2.5 17.5 2.5 15 V5 Q2.5 2.5 5 2.5 Z M12 17.5 V14 Q12 12 14 12 H17.5 M6 7 H14 M6 10 H10"),
        [SymbolKind.Check] = Path("M2.5 10 L7.7 15.2 L17.5 4.8"),
        [SymbolKind.Edit] = Path("M4 12 L13.5 2.5 Q14.5 1.5 15.5 2.5 L17.5 4.5 Q18.5 5.5 17.5 6.5 L8 16 L2.5 17.5 Z M12 4 L16 8"),
        [SymbolKind.Trash] = Path("M2.5 5 H17.5 M7 5 V2.5 H13 V5 M4.5 5 L5.3 16 Q5.4 18 7 18 H13 Q14.6 18 14.7 16 L15.5 5 M8.3 8.5 V14 M11.7 8.5 V14"),
        [SymbolKind.Download] = Path("M10 2 V12 M5.5 7.5 L10 12 L14.5 7.5 M2.5 12 V15 Q2.5 17.5 5 17.5 H15 Q17.5 17.5 17.5 15 V12"),
        [SymbolKind.Import] = Path("M10 12 V2 M5.5 6.5 L10 2 L14.5 6.5 M2.5 12 V15 Q2.5 17.5 5 17.5 H15 Q17.5 17.5 17.5 15 V12"),
        [SymbolKind.Quiz] = Path("M7 7 A3 3 0 1 1 11.2 9.7 Q10 10.3 10 12 M10 14.5 V14.7 M18 10 A8 8 0 1 1 2 10 A8 8 0 1 1 18 10"),
        [SymbolKind.Summary] = Path("M2.5 4 H3 M7 4 H17.5 M2.5 10 H3 M7 10 H17.5 M2.5 16 H3 M7 16 H14"),
        [SymbolKind.Minus] = Path("M3 10 H17"),
        [SymbolKind.Fit] = Path("M2 3 V17 M18 3 V17 M5 10 H15 M8 7 L5 10 L8 13 M12 7 L15 10 L12 13"),
        [SymbolKind.Rotate] = Path("M17 3 V8 H12 M17 8 A7.5 7.5 0 1 0 17 13")
    };

    private static Geometry Path(string steps)
    {
        var geometry = Geometry.Parse(steps);
        geometry.Freeze();
        return geometry;
    }

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(SymbolKind), typeof(Symbol), new FrameworkPropertyMetadata(SymbolKind.Book, FrameworkPropertyMetadataOptions.AffectsRender));
    public SymbolKind Kind { get => (SymbolKind)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    public Symbol()
    {
        Width = Height = 17;
        IsHitTestVisible = Focusable = false;
        SnapsToDevicePixels = false;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        drawing.PushTransform(new MatrixTransform(size / 20, 0, 0, size / 20, (ActualWidth - size) / 2, (ActualHeight - size) / 2));
        var pen = new Pen(Foreground, Kind is SymbolKind.Send or SymbolKind.Add or SymbolKind.Check ? 1.95 : 1.6)
        {
            StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
        };
        drawing.DrawGeometry(Kind == SymbolKind.Stop ? Foreground : null, pen, Paths[Kind]);
        drawing.Pop();
    }
}
