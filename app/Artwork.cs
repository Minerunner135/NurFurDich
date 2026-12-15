using System.Windows;
using System.Windows.Media;

namespace NurFurDich;

public sealed class BookMark : FrameworkElement
{
    protected override void OnRender(DrawingContext context)
    {
        double scale = Math.Min(ActualWidth, ActualHeight) / 32;
        context.PushTransform(new MatrixTransform(scale, 0, 0, scale, (ActualWidth - 32 * scale) / 2, (ActualHeight - 32 * scale) / 2));
        Brush tile = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : new SolidColorBrush(Color.FromRgb(35,35,37));
        Brush paper = SystemParameters.HighContrast ? SystemColors.WindowBrush : Brushes.White;
        context.DrawRoundedRectangle(tile, null, new Rect(0,0,32,32),8,8);
        context.DrawGeometry(paper, null, Geometry.Parse("M5 9 Q10 9 15 13 V25 Q11 22 5 22Z M27 9 Q22 9 17 13 V25 Q21 22 27 22Z"));
        context.DrawGeometry(paper, null, Geometry.Parse("M9 5 Q14 6 15 11 L9 8Z M23 5 Q18 6 17 11 L23 8Z"));
        context.Pop();
    }
}

// A single frozen illustration per cover is shared by the switcher, the library and the picker.
internal sealed class CoverArt(int index) : FrameworkElement
{
    private static readonly Action<Illustration>[] Scenes =
    [
        i => i.Summit(), i => i.Inlet(), i => i.Observatory(), i => i.Coast(),
        i => i.Bridge(), i => i.City(), i => i.Dunes(), i => i.NorthernLights()
    ];
    private static readonly DrawingGroup?[] Drawings = new DrawingGroup?[Scenes.Length];
    internal static int Count => Scenes.Length;

    protected override void OnRender(DrawingContext context)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        int theme = Math.Clamp(index, 0, Count - 1);
        var picture = Drawings[theme] ??= Draw(theme);
        var bounds = new Rect(RenderSize);
        context.PushClip(new RectangleGeometry(bounds, 8, 8));
        double scale = Math.Max(ActualWidth, ActualHeight) / 215;
        context.PushTransform(new MatrixTransform(scale, 0, 0, scale,
            (ActualWidth - 320 * scale) / 2, -5 * scale));
        context.DrawDrawing(picture);
        context.Pop();
        context.Pop();
    }

    private static DrawingGroup Draw(int theme)
    {
        var result = new DrawingGroup();
        using (var pen = result.Open()) Scenes[theme](new Illustration(pen, new Random(927 + theme)));
        result.Freeze();
        return result;
    }

    private sealed class Illustration(DrawingContext dc, Random random)
    {
        private static Color Colour(uint value, byte a = 255) =>
            Color.FromArgb(a, (byte)(value >> 16), (byte)(value >> 8), (byte)value);
        private static Brush Paint(uint colour, byte a = 255) => new SolidColorBrush(Colour(colour, a));
        private void Shape(uint colour, string path, byte a = 255) =>
            dc.DrawGeometry(Paint(colour, a), null, Geometry.Parse(path));
        private void Dot(uint colour, double x, double y, double r, byte a = 255) =>
            dc.DrawEllipse(Paint(colour, a), null, new(x,y), r, r);
        private void Line(uint colour, double width, double x, double y, double u, double v, byte a = 255) =>
            dc.DrawLine(new Pen(Paint(colour, a), width), new(x,y), new(u,v));
        private double Rand(double lo, double hi) => lo + random.NextDouble() * (hi - lo);

        private void Sky(uint top, uint horizon, double y = 160)
        {
            var sky = new LinearGradientBrush(Colour(top), Colour(horizon), 90)
            { MappingMode = BrushMappingMode.Absolute, StartPoint = new(0,0), EndPoint = new(0,y) };
            dc.DrawRectangle(sky, null, new(0,0,320,320));
        }

        private void Sun(double x, double y, double radius, uint colour)
        {
            var glow = new RadialGradientBrush(Colour(colour, 115), Colour(colour, 0));
            dc.DrawEllipse(glow, null, new(x,y), radius*3, radius*3);
            Dot(colour, x, y, radius);
        }

        private void Stars(int n, int height)
        {
            for (int i = 0; i < n; i++)
                Dot(0xFFF4E5, Rand(0,320), Rand(0,height), Rand(.25,1.05), (byte)random.Next(70,248));
        }

        private void Birds(double x, double y, double scale)
        {
            for (int i = 0; i < 5; i++)
            {
                var s = Rand(.42,1.15) * scale;
                dc.PushTransform(new MatrixTransform(s, 0, 0, s, x + i*13*scale, y + Rand(-8,8)*scale));
                Shape(0x23212B, "M-7 -2 Q-3 -2 0 0 Q2 -3 7 -4 Q2 -1 0 2 Q-2 0 -7 -2Z", 220);
                dc.Pop();
            }
        }

        private void Clouds(uint colour, int amount, int top, int bottom)
        {
            for (int i = 0; i < amount; i++)
            {
                double x = Rand(-50, 298), y = Rand(top, bottom);
                double width = Rand(16, 108), thickness = Rand(.4, 3);
                var path = new StreamGeometry();
                using (var drawing = path.Open())
                {
                    drawing.BeginFigure(new(x, y), true, true);
                    drawing.LineTo(new(x + Rand(.2,.8)*width, y - thickness), true, false);
                    drawing.LineTo(new(x+width, y + Rand(-2,1)), true, false);
                }
                dc.DrawGeometry(Paint(colour, (byte)random.Next(20,102)), null, path);
            }
        }

        private void Trees(uint colour, double from, double to, double baseY, double rise, double height, int count)
        {
            var trees = new StreamGeometry();
            using (var p = trees.Open())
            {
                for (int i = 0; i < count; i++)
                {
                    var t = random.NextDouble();
                    double x = from + t*(to-from), y = baseY + t*rise;
                    double h = height * Rand(.35,1.2), w = h * Rand(.11,.22);
                    p.BeginFigure(new(x,y-h),true,true);
                    for (int b = 1; b <= 6; b++)
                    {
                        p.LineTo(new(x+b*w/6, y-h+b*h/6),true,false);
                        p.LineTo(new(x+b*w/14, y-h+(b-.6)*h/6),true,false);
                    }
                    p.LineTo(new(x,y+h*.17),true,false);
                    for (int b = 6; b >= 1; b--)
                    {
                        p.LineTo(new(x-b*w/6, y-h+b*h/6),true,false);
                        p.LineTo(new(x-b*w/14, y-h+(b-.6)*h/6),true,false);
                    }
                }
            }
            trees.FillRule = FillRule.Nonzero;
            dc.DrawGeometry(Paint(colour), null, trees);
        }

        private void Water(uint near, uint far, double y)
        {
            dc.DrawRectangle(new LinearGradientBrush(Colour(near), Colour(far), 90), null, new(0,y,320,320-y));
            for (int i = 0; i < 190; i++)
            {
                var x = Rand(0,320);
                var h = Rand(y,258);
                Line(0xFFEBD2, Rand(.35,1.2), x,h,x+Rand(1,35),h, (byte)random.Next(14,85));
            }
        }

        internal void Summit()
        {
            Sky(0xBD5653, 0xFFD595, 133);
            Sun(88,93,38,0xFFF0BD);
            Clouds(0xFFF3C4, 27, 20, 120);
            Shape(0xCB7F65, "M0 97 L31 118 45 111 74 129 112 106 129 112 190 84 244 108 278 78 319 92 320 250 0 250Z");
            Shape(0x8D5051, "M0 114 L62 146 104 118 131 125 166 88 195 83 209 63 254 112 284 99 320 124 V245H0Z");
            Shape(0x533A47, "M23 198 L79 153 114 121 132 116 147 98 154 94 169 67 185 56 194 41 211 34 221 71 227 76 236 98 268 133 320 164 V290 H0Z");
            Shape(0xF7B276, "M63 171 L114 121 132 116 147 98 154 94 169 67 185 56 194 41 211 34 195 66 193 80 176 95 179 101 143 127 122 152 126 138 99 158 111 139Z");
            Shape(0xFFE3AE, "M194 41 L211 34 196 47 184 69 171 81 162 90 174 70 153 101 148 100 169 67 185 56Z M126 121 L153 100 139 119 100 142Z");
            Shape(0x9A6157, "M211 34 L214 82 207 66 199 86 206 54 194 71Z M212 88 L230 116 209 99 196 107Z M192 84 L182 108 143 147 156 124Z M175 138 L203 102 194 129 186 126Z");
            Shape(0x34303F, "M0 130 L26 143 42 155 83 177 146 163 189 138 203 131 222 135 252 112 268 114 305 91 320 86 V320H0Z");
            Shape(0x603F49, "M92 176 L147 154 197 140 195 151 221 144 181 170 130 197 Z");
            Shape(0x33242C, "M0 146 L91 180 134 209 240 160 320 147 V320H0Z");
            Trees(0x33242C,0,112,154,46,22,100);
            Trees(0x211D28,185,320,212,-63,35,110);
            Shape(0x211D28,"M0 188 L120 238 185 207 320 148 V320H0Z");
            Trees(0x1D1C24,0,80,214,26,59,44);
            Birds(21,65,.66);
        }

        internal void Inlet()
        {
            Sky(0x327B82,0xEAE7BF,129);
            Clouds(0xFFFAEB,16,20,110);
            Shape(0x7DADA2, "M0 57 Q28 32 64 72 T125 92 L157 111 184 98 227 64 276 74 320 52 V176 H0Z");
            Shape(0x4D8D87, "M0 103 Q63 66 113 110 Q138 125 166 124 Q198 122 227 93 Q253 69 320 49 V177 H0Z");
            Shape(0x2C6667, "M0 86 L50 102 89 127 156 144 225 145 320 93 V176H0Z");
            Trees(0x245459,205,320,153,-45,19,110);
            Trees(0x18454B,0,86,112,42,28,73);
            Shape(0x18454B,"M0 108 L99 149 152 154 H200 L320 106 V179 H0Z");
            Water(0x83B5A1,0x0B303F,151);
            Shape(0xD8E1B8, "M91 151 H235 L190 157 217 160 164 164 118 159 147 156Z",160);
            Shape(0x173F47,"M0 153 L46 157 86 167 71 170 0 172Z M240 161 L320 132 V170Z");
            Line(0x22383D,1.5,176,102,176,182);
            Shape(0xFFEDD1,"M173 107 Q151 134 142 169 L173 171Z");
            Shape(0xF5B275,"M179 117 Q197 149 198 168 L179 171Z");
            Shape(0x193E42,"M139 176 L202 175 192 182 H151Z");
            Shape(0xFFF1C9,"M148 186 L172 190 166 217Z M176 188 L196 187 180 210Z",92);
            Shape(0x112F35,"M0 176 Q40 201 116 222 Q183 249 320 182 V320 H0Z");
            Trees(0x112F35, 0,55,185,30,57,42);
            Trees(0x112F35,256,320,224,-35,35,32);
            Birds(184,46,.7);
        }

        internal void Observatory()
        {
            Sky(0x252340,0xA178AD,186);
            Stars(135,161);
            dc.PushTransform(new RotateTransform(-23,117,95));
            var ring = new Pen(Paint(0xE3B7DA,164), 2);
            dc.DrawEllipse(null,ring,new(117,95),121,19);
            var planet = new LinearGradientBrush(Colour(0xFFDBBC), Colour(0x965A95), 91);
            dc.DrawEllipse(planet,null,new(117,95),51,51);
            dc.PushClip(new EllipseGeometry(new Point(117,95),51,51));
            Shape(0xE698B8,"M54 49 C94 88 154 39 194 80 V100 C146 63 109 111 54 74Z",151);
            Shape(0x4D346F,"M67 114 Q116 106 148 127 Q176 134 201 118 V165H64Z",91);
            dc.Pop();
            dc.PushClip(new RectangleGeometry(new(0,95,280,44)));
            dc.DrawEllipse(null,new Pen(Paint(0xFFDED2,196),6),new(117,95),111,17);
            dc.DrawEllipse(null,new Pen(Paint(0xE4B4BA,145),1.4),new(117,95),133,23);
            dc.Pop();
            dc.Pop();
            Shape(0x634B80, "M0 162 L60 134 100 154 123 148 172 176 214 148 249 166 320 131 V270 H0Z");
            Shape(0x45335B, "M0 166 Q33 147 119 191 Q172 207 260 152 L320 144 V320H0Z");
            const uint dark = 0x211E36;
            Shape(dark,"M0 195 Q80 230 173 179 L205 166 260 161 320 168 V320H0Z");
            Dot(dark,234,144,27);
            Shape(dark,"M204 143H264V172H204Z M224 126L197 99 191 104 217 133Z");
            Shape(0xC694BB,"M207 143 Q208 120 230 118 Q217 124 217 143 Z",175);
            Shape(0xFFC394,"M213 152H219V157H213Z M225 152H231V157H225Z");
            Line(0x211E36,1,281,123,281,175);
            Dot(0xFFBEA4,281,122,2);
            Line(0xFFE6EC,.8,235,39,205,61,118);
            Dot(0xFFE6EC,205,61,1.5);
        }

        internal void Coast()
        {
            Sky(0x3C6AAA,0xF9DAC7,142);
            Clouds(0xFFFBE4,31,26,122);
            Shape(0x7C98B0, "M0 117 L43 109 92 124 145 133 203 138 243 129 265 121 299 118 320 113 V158 H0Z");
            Water(0x4C84A8,0x162D53,143);
            Shape(0xADC9C5,"M132 175 Q227 177 275 165 L320 160 Q261 172 177 182 Q295 188 320 171 L320 184 Q263 204 93 182Z",172);
            Shape(0x1F3550, "M0 115 L43 127 76 113 140 126 154 144 186 151 195 170 152 175 166 195 103 212 0 223Z");
            Shape(0x385575, "M77 127 L140 126 154 144 186 151 195 170 169 150 149 146 146 157 118 147 133 153 140 175 117 156Z");
            Shape(0xF2CCA1,"M91 122 L100 56 H116 L124 127 Z");
            Shape(0xFFF6D4,"M111 56 H116 L124 127 105 124 Z");
            Shape(0xD05843,"M97 76 H118 L120 90 H95 Z M93 108 H122 L124 127 91 122Z");
            Shape(0x243149,"M95 55 H121 V60 H95Z M99 54 V42 H117 V54H114 V46H102V54Z M96 42 L108 33 120 42Z M105 95H109V102H105Z");
            Line(0x263049,1,108,26,108,36);
            Dot(0xFFF3B7,108,50,5);
            Shape(0xFFEFB1,"M110 50 L320 36 V76Z",60);
            Shape(0x16273B,"M0 153 Q82 176 120 226 Q163 231 210 207 L254 213 320 186 V320 H0Z");
            Birds(183,82,1);
        }

        internal void Bridge()
        {
            Sky(0x748669,0xFFDEA0,147);
            Sun(209,84,41,0xFFF1BE);
            Shape(0xAD995D,"M0 126 Q52 73 112 112 T227 114 L320 63 V196H0Z");
            Shape(0x69784E,"M0 78 Q71 94 116 138 Q180 175 271 102 L320 64 V181 H0Z");
            Water(0xAAA56B,0x324337,157);
            Trees(0x424F38,0,94,135,33,47,95);
            Trees(0x424F38,234,320,164,-48,57,96);
            Shape(0x253931,"M0 105 Q56 125 101 162 L68 186 0 198Z M218 173 Q240 137 320 108 V199Z");
            Shape(0x283630,"M57 143 Q148 48 266 143 L257 179 224 177 Q165 47 99 179 L65 188Z");
            Shape(0xECC07C,"M47 146 Q153 28 271 136 L269 140 Q153 33 49 151Z");
            for (int i=0;i<18;i++)
            {
                var t=i/17d;
                var x=47+212*t+12*t*t;
                var y=146-236*t+226*t*t;
                Line(0x4E3B29,2,x,y+2,x,y+18);
            }
            Shape(0x26362E, "M0 160 Q61 206 149 222 Q199 228 320 161 V320H0Z");
            Trees(0x1F3029,280,320,193,-8,122,15);
            Trees(0x1F3029,0,48,182,10,104,19);
            Birds(124,40,.63);
        }

        internal void City()
        {
            Sky(0x904A77,0xFFB381,145);
            Sun(177,100,55,0xFFDC99);
            Clouds(0xFFDAC1,17,23,118);
            for (int layer=0;layer<3;layer++)
            {
                uint colour = layer == 0 ? 0xBF6872u : layer == 1 ? 0x794261u : 0x442B4Cu;
                for (double x=-6; x<320;)
                {
                    double width = Rand(12,32);
                    int height = (int)Rand(86+layer*25,169+layer*18);
                    dc.DrawRectangle(Paint(colour),null,new(x,height,width,238-height));
                    if (random.Next(3)==0) Line(colour,1.25,x+7,height-13,x+7,height);
                    for (int row=height+6; row<190; row+=6)
                        for (double at=x+4; at<x+width-2; at+=5)
                            if (random.NextDouble()<.26) Line(0xFFD590,1.72,at,row,at+2,row,148);
                    x+=width-.6;
                }
            }
            Shape(0x422742, "M70 180 V92 H78 V81 H83 V64 H98 V81 H103 V92 H112 V181Z M247 169 V85 L266 67 V166Z");
            Line(0x422742,1.6,91,33,91,71);
            Line(0xFFCE91,1.4,88,71,88,123);
            Line(0xFFCE91,1.4,93,71,93,123);
            Shape(0x2E223B, "M0 181 H320 V196 H0Z M0 219 H320V320H0Z");
            for (int i=0;i<6;i++) Line(0x2E223B,9,i*66,189,i*66,242);
            Shape(0x312139,"M-5 181V163H194 Q207 163 224 181Z");
            for (int i=0;i<17;i++) Line(0xFFD792,5,i*12,171,i*12+8,171,218);
            Line(0xF3996F,1,0,178,219,178);
        }

        internal void Dunes()
        {
            Sky(0x904438,0xFAD48F,140);
            Sun(81,94,38,0xFFF3BC);
            Clouds(0xFFDFB6,12,30,90);
            Shape(0xCF824E,"M0 118 Q96 168 144 126 T320 99 V320 H0Z");
            Shape(0xFFBA69,"M0 136 Q53 88 153 149 T320 113 V320 H0Z");
            Shape(0xB25434,"M0 136 Q53 88 153 149 L220 199 Q100 121 0 183Z");
            Shape(0x74342E,"M0 206 Q70 184 173 164 T320 126 V320H0Z");
            Shape(0xF59650,"M43 204 Q105 173 195 159 Q72 197 167 244Z");
            Shape(0x382326,"M0 165 Q82 174 143 216 Q213 217 320 187 V320H0Z");
            Shape(0x4F2A28,"M204 98 C199 90 183 76 183 60 C183 24 238 24 238 60 Q238 77 217 98Z M205 104 H216 V111 H205Z");
            Shape(0xFFDE97,"M206 98 C179 56 197 35 211 33 Q194 49 210 98Z M215 98 C233 46 222 38 211 33 C249 42 235 75 215 98Z");
            Line(0x613531,1,205,97,207,104);
            Line(0x613531,1,217,97,214,104);
        }

        internal void NorthernLights()
        {
            Sky(0x102239,0x49778B,154);
            Stars(155,157);
            for(int i=0;i<320;i++)
            {
                double y = 72 + 26*Math.Sin(i*.023) + 13*Math.Cos(i*.045);
                double wave = 26*Math.Sin(i*.011);
                var glow = new LinearGradientBrush(Colour(0x74F5B7,0), Colour(0x9AF8CA,(byte)Rand(100,176)),90);
                dc.DrawRectangle(glow,null,new(i,y-67-wave,1.15,67+wave));
            }
            Shape(0x345774, "M0 113 L51 136 92 119 132 130 178 107 196 110 238 87 273 118 308 101 320 109 V198H0Z");
            Shape(0x193853, "M0 118 L42 129 81 104 116 125 137 122 165 148 188 118 210 85 221 79 234 62 246 91 263 119 279 111 320 137 V214H0Z");
            Shape(0xA5D7DE, "M31 136 L81 104 104 118 80 112 70 123 71 116Z M179 129 L210 85 221 79 234 62 239 79 233 74 231 91 223 90 210 110 211 100 201 112 202 104Z");
            Shape(0x577C98, "M234 63 L246 91 263 119 244 100 244 108 232 87 234 76Z M113 131 L137 122 156 143 138 133 137 129Z");
            Shape(0x0F2839, "M0 135 Q145 186 320 150 V320 H0Z");
            Trees(0x0F2839,0,117,145,22,32,95);
            Trees(0x0F2839,230,320,166,-12,42,100);
            Shape(0x7397A5,"M0 169 Q120 153 197 179 L320 178 V269 H0Z");
            Shape(0x102839,"M0 181 Q159 218 320 155 V320 H0Z");
            Shape(0x132332, "M75 175 H137 V151 L122 136 H93 L75 151Z");
            Shape(0xC4DDE1, "M72 152 L92 135 H124 L141 151 123 140 106 152Z");
            Shape(0xFFBA67, "M83 159H94V168H83Z M117 155H127V166H117Z");
            Line(0x4D332A,1,122,155,122,166);
            Trees(0x102839,0,31,188,16,80,14);
            Trees(0x102839,241,320,200,-23,90,39);
        }
    }
}
