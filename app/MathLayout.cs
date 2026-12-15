using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace NurFurDich;

// A small, local TeX subset for study answers. Parse only known notation. Unknown
// commands and unfinished expressions remain readable as their original text.
internal sealed class MathLayout(string expression, Brush ink)
{
    private sealed record Box(double Width, double Rise, double Drop, Action<DrawingContext, double, double> Draw);
    private static readonly Typeface Face = new("Cambria Math, Segoe UI Symbol");
    private static readonly Dictionary<string, string> Symbols = new()
    {
        ["alpha"]="α", ["beta"]="β", ["gamma"]="γ", ["delta"]="δ", ["epsilon"]="ε", ["varepsilon"]="ε",
        ["theta"]="θ", ["lambda"]="λ", ["mu"]="μ", ["nu"]="ν", ["xi"]="ξ", ["pi"]="π", ["rho"]="ρ",
        ["sigma"]="σ", ["tau"]="τ", ["phi"]="φ", ["varphi"]="φ", ["chi"]="χ", ["psi"]="ψ", ["omega"]="ω",
        ["Gamma"]="Γ", ["Delta"]="Δ", ["Theta"]="Θ", ["Lambda"]="Λ", ["Sigma"]="Σ", ["Omega"]="Ω",
        ["times"]=" × ", ["cdot"]=" · ", ["div"]=" ÷ ", ["pm"]=" ± ", ["mp"]=" ∓ ", ["approx"]=" ≈ ",
        ["le"]=" ≤ ", ["leq"]=" ≤ ", ["ge"]=" ≥ ", ["geq"]=" ≥ ", ["neq"]=" ≠ ", ["ne"]=" ≠ ",
        ["infty"]="∞", ["propto"]=" ∝ ", ["equiv"]=" ≡ ", ["to"]=" → ", ["rightarrow"]=" → ",
        ["leftarrow"]=" ← ", ["Rightarrow"]=" ⇒ ", ["Leftrightarrow"]=" ⇔ ", ["iff"]=" ⇔ ",
        ["in"]=" ∈ ", ["notin"]=" ∉ ", ["cup"]=" ∪ ", ["cap"]=" ∩ ", ["subset"]=" ⊂ ", ["subseteq"]=" ⊆ ",
        ["emptyset"]="∅", ["forall"]="∀", ["exists"]="∃", ["land"]=" ∧ ", ["lor"]=" ∨ ", ["neg"]="¬",
        ["partial"]="∂", ["nabla"]="∇", ["sum"]="∑", ["prod"]="∏", ["int"]="∫", ["oint"]="∮",
        ["sin"]="sin ", ["cos"]="cos ", ["tan"]="tan ", ["ln"]="ln ", ["log"]="log ", ["lim"]="lim",
        ["min"]="min", ["max"]="max", ["exp"]="exp ", ["bmod"]=" mod ", ["mod"]=" mod ",
        ["degree"]="°", ["circ"]="∘", ["ldots"]="…", ["cdots"]="⋯", ["dots"]="…", ["vert"]="|",
        ["quad"]=" ", ["qquad"]="  ", [","]=" ", [";"]=" ", ["!"]="", [" "]=" ", ["%"]="%",
        ["$"]="$", ["_"]="_", ["{"]="{", ["}"]="}", ["#"]="#", ["&"]="&", ["|"]="‖",
        ["left"]="", ["right"]="", ["displaystyle"]="", ["limits"]=""
    };
    private int index, nodes;

    internal static InlineUIContainer? TryRender(string value, bool display, double em, Brush brush, RichTextBox host)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 1200) return null;
        try
        {
            var parser = new MathLayout(value, brush);
            var formula = parser.Sequence(display ? em * 1.13 : em, 0);
            if (parser.index != value.Length || formula.Width is <= 0 or > 1400 || formula.Rise + formula.Drop > 240)
                return null;
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open())
            {
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, formula.Width + 4, formula.Rise + formula.Drop + 4));
                formula.Draw(dc, 2, formula.Rise + 2);
            }
            var image = new Image { Source = new DrawingImage(drawing), Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly, ToolTip = value, Margin = new Thickness(0, display ? 5 : 0, 0, display ? 5 : 0) };
            image.SetBinding(FrameworkElement.MaxWidthProperty, new System.Windows.Data.Binding(nameof(host.ActualWidth)) { Source = host });
            AutomationProperties.SetName(image, value);
            return new InlineUIContainer(image) { BaselineAlignment = BaselineAlignment.Center };
        }
        catch (FormatException) { return null; }
    }

    private Box Sequence(double size, int depth)
    {
        var pieces = new List<Box>();
        while (index < expression.Length && expression[index] != '}')
        {
            if (char.IsWhiteSpace(expression[index])) { index++; continue; }
            if (expression[index] is '^' or '_') throw new FormatException();
            var atom = Atom(size, depth);
            Box? power = null, sub = null;
            while (index < expression.Length && expression[index] is '^' or '_')
            {
                bool upper = expression[index++] == '^';
                if (upper && power != null || !upper && sub != null) throw new FormatException();
                var script = Atom(Math.Max(9, size * .70), depth + 1);
                if (upper) power = script; else sub = script;
            }
            if (power != null || sub != null) atom = Scripts(atom, power, sub, size);
            pieces.Add(atom);
        }
        if (pieces.Count == 0) throw new FormatException();
        return new(pieces.Sum(p => p.Width), pieces.Max(p => p.Rise), pieces.Max(p => p.Drop), (dc, x, y) =>
        {
            foreach (var part in pieces) { part.Draw(dc, x, y); x += part.Width; }
        });
    }

    private Box Atom(double size, int depth)
    {
        if (++nodes > 240 || depth > 16) throw new FormatException();
        while (index < expression.Length && char.IsWhiteSpace(expression[index])) index++;
        if (index == expression.Length) throw new FormatException();
        char c = expression[index++];
        if (c == '{')
        {
            var content = Sequence(size, depth + 1);
            if (index >= expression.Length || expression[index++] != '}') throw new FormatException();
            return content;
        }
        if (c is '}' or '^' or '_' || char.IsSurrogate(c)) throw new FormatException();
        if (c != '\\')
            return Glyph(c switch { '=' => " = ", '+' => " + ", '-' => " − ", '<' => " < ", '>' => " > ", _ => c.ToString() }, size);
        int start = index;
        while (index < expression.Length && char.IsAsciiLetter(expression[index])) index++;
        if (start == index && index < expression.Length) index++;
        string cmd = expression[start..index];
        if (cmd is "frac" or "dfrac" or "tfrac")
        {
            double child = Math.Max(10, size * (cmd == "dfrac" ? 1 : .88));
            var top = Atom(child, depth + 1);
            var bottom = Atom(child, depth + 1);
            double width = Math.Max(top.Width, bottom.Width) + 8;
            double mid = size * .25;
            return new(width, mid + top.Rise + top.Drop + 2, bottom.Rise + bottom.Drop + 2 - mid, (dc, x, y) =>
            {
                double bar = y - mid;
                top.Draw(dc, x + (width - top.Width) / 2, bar - top.Drop - 1.5);
                bottom.Draw(dc, x + (width - bottom.Width) / 2, bar + bottom.Rise + 1.5);
                dc.DrawLine(new Pen(ink, 1), new Point(x + 1, bar), new Point(x + width - 1, bar));
            });
        }
        if (cmd == "sqrt")
        {
            if (index < expression.Length && expression[index] == '[') throw new FormatException();
            var inner = Atom(size, depth + 1);
            double gutter = size * .84;
            return new(inner.Width + gutter + 2, inner.Rise + 2, inner.Drop, (dc, x, y) =>
            {
                var pen = new Pen(ink, 1.2);
                var a = new Point(x, y - size * .30);
                var b = new Point(x + gutter * .25, y - size * .45);
                var c = new Point(x + gutter * .48, y + inner.Drop * .55);
                var d = new Point(x + gutter * .88, y - inner.Rise - 1);
                dc.DrawLine(pen, a, b); dc.DrawLine(pen, b, c); dc.DrawLine(pen, c, d);
                dc.DrawLine(pen, d, new Point(x + gutter + inner.Width + 1, d.Y));
                inner.Draw(dc, x + gutter, y);
            });
        }
        if (cmd is "text" or "operatorname" or "mathrm" or "mathbf" or "mathit" or "mathbb")
        {
            if (index >= expression.Length || expression[index++] != '{') throw new FormatException();
            int close = expression.IndexOf('}', index);
            if (close < index) throw new FormatException();
            var literal = expression[index..close];
            if (literal.Contains('{') || literal.Contains('\\')) throw new FormatException();
            index = close + 1;
            if (cmd == "mathbb") literal = literal switch { "R" => "ℝ", "N" => "ℕ", "C" => "ℂ", "Z" => "ℤ", "Q" => "ℚ", _ => literal };
            return Glyph(literal, size);
        }
        if (!Symbols.TryGetValue(cmd, out var symbol)) throw new FormatException();
        return Glyph(symbol, cmd is "int" or "sum" or "prod" ? size * 1.23 : size);
    }

    private Box Glyph(string text, double size)
    {
        if (text.Length == 0) return new(0, 0, 0, (_, _, _) => { });
        var glyph = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, ink, 1);
        return new(glyph.WidthIncludingTrailingWhitespace, glyph.Baseline, glyph.Height - glyph.Baseline,
            (dc, x, y) => dc.DrawText(glyph, new Point(x, y - glyph.Baseline)));
    }

    private static Box Scripts(Box basis, Box? upper, Box? lower, double size)
    {
        double above = Math.Max(size * .43, basis.Rise * .56);
        double below = Math.Max(size * .28, basis.Drop * .95);
        return new(basis.Width + Math.Max(upper?.Width ?? 0, lower?.Width ?? 0) + 1,
            Math.Max(basis.Rise, above + (upper?.Rise ?? 0)), Math.Max(basis.Drop, below + (lower?.Drop ?? 0)), (dc, x, y) =>
            {
                basis.Draw(dc, x, y);
                upper?.Draw(dc, x + basis.Width, y - above);
                lower?.Draw(dc, x + basis.Width, y + below);
            });
    }
}
