using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace Widgal
{
    static class Theme
    {
        public static readonly Color Back = Color.FromArgb(32, 32, 32), Field = Color.FromArgb(44, 44, 44), Fore = Color.White,
            Sub = Color.FromArgb(170, 170, 170), Accent = Color.FromArgb(92, 194, 143), Line = Color.FromArgb(62, 62, 62),
            Ok = Color.FromArgb(92, 194, 143), Warn = Color.FromArgb(240, 190, 90), Bad = Color.FromArgb(239, 125, 107);

        public static Color Of(string level)
        {
            return level == "ok" ? Ok : level == "warn" ? Warn : level == "bad" ? Bad : Fore;
        }
    }

    // One painter for the desktop cards and the preview, so what is previewed is what appears.
    static class Painter
    {
        public static GraphicsPath Round(RectangleF r, float d)
        {
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // Returns the area left for the calculator, empty when the template has none.
        public static RectangleF Paint(Graphics g, Rectangle r, Template t, float s)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            using (var bg = new SolidBrush(Color.FromArgb(38, 38, 38)))
            using (var path = Round(new RectangleF(r.X, r.Y, r.Width - 1, r.Height - 1), 16 * s))
            using (var pen = new Pen(Theme.Line))
            { g.FillPath(bg, path); g.DrawPath(pen, path); }

            var right = new StringFormat() { Trimming = StringTrimming.EllipsisCharacter };
            var far = new StringFormat() { Alignment = StringAlignment.Far, Trimming = StringTrimming.EllipsisCharacter };
            float pad = 14 * s, y = r.Y + 10 * s, w = r.Width - 2 * pad, x = r.X + pad;
            bool calc = t.fields.Contains(Calc.Ref);
            var rows = Store.Rows(t).Where(f => f.Ref != Calc.Ref).ToList();
            using (var fTitle = new Font("Segoe UI Semibold", 11f, FontStyle.Regular, GraphicsUnit.Point))
            using (var fSmall = new Font("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point))
            using (var sub = new SolidBrush(Theme.Sub))
            using (var fore = new SolidBrush(Theme.Fore))
            {
                // «Strip» is one low line with no title; its app shows as the mark at its edge.
                if (t.style == "strip" && rows.Count > 0)
                {
                    Strip(g, rows, r, s, calc ? Calc.Height + 8 : 0);
                    y = r.Y + StripTall * s;
                    if (!calc) return RectangleF.Empty;
                    rows = new List<Field>();
                }
                // A free card made very low gives its title's room to the data.
                else if (t.style != "free" || r.Height >= 104 * s)
                {
                    g.DrawString(t.name, fTitle, fore, new RectangleF(x, y, w, 24 * s), right);
                    y += 28 * s;
                }
                if (rows.Count == 0 && !calc) { g.DrawString("No data chosen yet", fTitle, sub, new RectangleF(x, y, w, 24 * s), right); return RectangleF.Empty; }
                if (t.style == "strip") { }
                else if (t.style == "free") y = Tiles(g, rows, 0, x, y, w, r.Bottom - 8 * s, s, calc, right);
                else if (t.style == "tiles") y = Grid(g, rows, x, y, w, s);
                else
                {
                    if (t.style == "big" && rows.Count > 0)
                    {
                        var f = rows[0];
                        using (var fBig = new Font("Segoe UI Semibold", 22f, FontStyle.Regular, GraphicsUnit.Point))
                        using (var c = new SolidBrush(Theme.Of(f.Level)))
                        {
                            g.DrawString(f.Value.Split('\n')[0], fBig, c, new RectangleF(x, y, w, 46 * s), right);
                            y += 46 * s;
                            g.DrawString(f.Label, fSmall, sub, new RectangleF(x, y, w, 20 * s), right);
                            y += 24 * s;
                        }
                        rows = rows.Skip(1).ToList();
                    }
                    bool mixed = rows.Select(f => f.App).Distinct().Count() > 1;
                    string lastApp = null;
                    float bottom = r.Bottom - 6 * s - (calc ? Calc.Height * s : 0);
                    using (var fRow = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point))
                    using (var fVal = new Font("Segoe UI Semibold", 10f, FontStyle.Regular, GraphicsUnit.Point))
                    using (var accent = new SolidBrush(Theme.Accent))
                    {
                        float line = (t.style == "compact" ? 22 : 30) * s, half = w * 0.46f;
                        foreach (var f in rows)
                        {
                            if (mixed && f.App != lastApp)
                            {
                                if (y + 22 * s + line > bottom) break;
                                g.DrawString(f.AppName, fSmall, accent, new RectangleF(x, y, w, 20 * s), right);
                                y += 22 * s;
                                lastApp = f.App;
                            }
                            if (y + line > bottom) break;
                            using (var c = new SolidBrush(Theme.Of(f.Level)))
                            {
                                g.DrawString(f.Label, fRow, sub, new RectangleF(x, y, half, line), right);
                                g.DrawString(f.Value.Split('\n')[0], fVal, c, new RectangleF(x + half + 6 * s, y, w - half - 6 * s, line), far);
                            }
                            y += line;
                        }
                    }
                }
            }
            if (!calc) return RectangleF.Empty;
            var area = new RectangleF(x, Math.Max(y + 4 * s, r.Bottom - (Calc.Height + 8) * s), w, Calc.Height * s);
            Calc.For(t.id).Paint(g, area, s);
            return area;
        }

        // «Tiles» and «Strip» take their size from their fields:
        // a tile is always TileW×TileH, three to a line; a strip column is StripCol wide and StripTall high.
        public const int TileW = 96, TileH = 72, Gap = 8, StripCol = 100, StripTall = 64, StripMark = 22;

        public static bool IsFixed(Template t) { return t.style == "tiles" || t.style == "strip"; }

        // The card's size in 96-dpi pixels, or Size.Empty for the shapes the user sizes by hand.
        public static Size Fixed(Template t)
        {
            if (!IsFixed(t)) return Size.Empty;
            bool calc = t.fields.Contains(Calc.Ref);
            int n = Store.Rows(t).Count(f => f.Ref != Calc.Ref), w, h;
            int extra = calc ? (int)Calc.Height + 8 : 0;
            if (t.style == "strip" && n > 0) { w = 28 + StripMark + n * StripCol; h = StripTall + extra; }
            else
            {
                int cols = Math.Max(1, Math.Min(3, n)), lines = Math.Max(1, (n + cols - 1) / cols);
                w = 28 + cols * TileW + (cols - 1) * Gap;
                h = n == 0 ? 38 + (calc ? 0 : 34) + 10 : 38 + lines * TileH + (lines - 1) * Gap + 10;
                h += extra;
            }
            if (calc) w = Math.Max(w, 260);
            return new Size(w, h);
        }

        // «Tiles»: tiles of one fixed size, three to a line, filled from the left.
        static float Grid(Graphics g, List<Field> rows, float x, float y, float w, float s)
        {
            int cols = Math.Max(1, Math.Min(3, rows.Count));
            float gap = Gap * s, th = TileH * s, tw = (w - gap * (cols - 1)) / cols, inner = 8 * s;
            using (var tile = new SolidBrush(Color.FromArgb(50, 50, 50)))
            using (var sub = new SolidBrush(Theme.Sub))
            using (var fVal = new Font("Segoe UI Semibold", 15f, FontStyle.Regular, GraphicsUnit.Point))
            using (var fLab = new Font("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point))
            using (var one = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter })
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    var box = new RectangleF(x + (i % cols) * (tw + gap), y + (i / cols) * (th + gap), tw, th);
                    using (var p = Round(box, 10 * s)) g.FillPath(tile, p);
                    var f = rows[i];
                    g.DrawString(f.Label, fLab, sub, new RectangleF(box.X + inner, box.Y + 8 * s, tw - 2 * inner, 18 * s), one);
                    using (var c = new SolidBrush(Theme.Of(f.Level)))
                        g.DrawString(f.Value.Split('\n')[0], fVal, c, new RectangleF(box.X + inner, box.Y + 30 * s, tw - 2 * inner, 32 * s), one);
                }
                int lines = (rows.Count + cols - 1) / cols;
                return y + lines * (th + gap);
            }
        }

        // «Strip»: one low line, the mark at the left edge, then each field as a column with a thin line between.
        static void Strip(Graphics g, List<Field> rows, Rectangle r, float s, float below)
        {
            float top = r.Y, tall = StripTall * s, pad = 14 * s, mark = StripMark * s;
            float right = r.Right - pad, left = r.X + pad;
            using (var acc = new SolidBrush(Theme.Accent))
            using (var p = Round(new RectangleF(left, top + (tall - 12 * s) / 2, 12 * s, 12 * s), 4 * s)) g.FillPath(acc, p);
            float colW = (right - mark - left) / rows.Count, inner = 10 * s;
            using (var sub = new SolidBrush(Theme.Sub))
            using (var line = new Pen(Theme.Line, Math.Max(1f, s)))
            using (var fVal = new Font("Segoe UI Semibold", 15f, FontStyle.Regular, GraphicsUnit.Point))
            using (var fLab = new Font("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point))
            using (var one = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter })
            {
                float textTop = top + (tall - 44 * s) / 2;
                for (int i = 0; i < rows.Count; i++)
                {
                    float cl = left + mark + i * colW, cr = cl + colW;
                    if (i < rows.Count - 1) g.DrawLine(line, cr, top + 14 * s, cr, top + tall - 14 * s);
                    var f = rows[i];
                    g.DrawString(f.Label, fLab, sub, new RectangleF(cl + inner, textTop, colW - 2 * inner, 18 * s), one);
                    using (var c = new SolidBrush(Theme.Of(f.Level)))
                        g.DrawString(f.Value.Split('\n')[0], fVal, c, new RectangleF(cl + inner, textTop + 16 * s, colW - 2 * inner, 30 * s), one);
                }
            }
        }

        // The number of columns whose tiles come closest to a comfortable shape in the room there is.
        static int BestColumns(int n, float w, float room, float gap, float s)
        {
            int best = 1;
            double top = double.MaxValue;
            for (int c = 1; c <= n; c++)
            {
                int lines = (n + c - 1) / c;
                float tw = (w - gap * (c - 1)) / c, th = (room - gap * (lines - 1)) / lines;
                if (tw <= 0 || th <= 0) continue;
                double score = Math.Abs(Math.Log(tw / th / 1.6)) + (lines * c - n) * 0.15;
                if (th < 44 * s) score += 3;
                if (tw < 60 * s) score += 6; // too narrow is worse than too low: the words stop fitting
                if (score < top) { top = score; best = c; }
            }
            return best;
        }

        // «Free shape»'s tiles (cols 0): as many side by side as the card's shape suits, growing with it.
        static float Tiles(Graphics g, List<Field> rows, int cols, float x, float y, float w, float bottom, float s, bool calc, StringFormat right)
        {
            float gap = 8 * s, room = bottom - y - (calc ? Calc.Height * s : 0);
            bool free = cols == 0;
            if (free) cols = BestColumns(Math.Max(1, rows.Count), w, room, gap, s);
            float tw = (w - gap * (cols - 1)) / cols;
            int lines = Math.Max(1, (rows.Count + cols - 1) / cols);
            float th = (room - gap * (lines - 1)) / lines;
            if (free) th = Math.Max(24 * s, th);
            else th = Math.Max(54 * s, Math.Min(104 * s, th));
            if (free) right.FormatFlags |= StringFormatFlags.NoWrap;
            float valuePt = free ? Math.Max(10f, Math.Min(34f, Math.Min(th / s * 0.26f, tw / s * 0.17f))) : 15f;
            using (var tile = new SolidBrush(Color.FromArgb(50, 50, 50)))
            using (var sub = new SolidBrush(Theme.Sub))
            using (var fVal = new Font("Segoe UI Semibold", valuePt, FontStyle.Regular, GraphicsUnit.Point))
            using (var fLab = new Font("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point))
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    float top = y + (i / cols) * (th + gap);
                    if (top + th > bottom + 1) break;
                    var box = new RectangleF(x + (i % cols) * (tw + gap), top, tw, th);
                    using (var p = Round(box, 10 * s)) g.FillPath(tile, p);
                    var f = rows[i];
                    float inner = 8 * s;
                    if (free && th < 46 * s)
                    {
                        // Too low for two lines: the name and its value share one.
                        float mid = box.Y + (th - 18 * s) / 2, room2 = tw - 2 * inner, half = room2 * 0.6f;
                        g.DrawString(f.Label, fLab, sub, new RectangleF(box.X + inner, mid, room2 - half, 18 * s), right);
                        using (var c = new SolidBrush(Theme.Of(f.Level)))
                            g.DrawString(f.Value.Split('\n')[0], fVal, c, new RectangleF(box.X + inner + room2 - half, mid - 2 * s, half, 22 * s), right);
                        continue;
                    }
                    bool detail = !string.IsNullOrEmpty(f.Detail) && th > 74 * s;
                    float tall = free ? Math.Max(18 * s, th - (detail ? 48 : 26) * s) : 32 * s;
                    g.DrawString(f.Label, fLab, sub, new RectangleF(box.X + inner, box.Y + 6 * s, tw - 2 * inner, 18 * s), right);
                    using (var c = new SolidBrush(Theme.Of(f.Level)))
                        g.DrawString(f.Value.Split('\n')[0], fVal, c, new RectangleF(box.X + inner, box.Y + 24 * s, tw - 2 * inner, tall), right);
                    if (detail)
                        g.DrawString(f.Detail.Split('\n')[0], fLab, sub, new RectangleF(box.X + inner, box.Y + th - 24 * s, tw - 2 * inner, 18 * s), right);
                }
                return y + lines * (th + gap);
            }
        }
    }

    // A calculator the user can press, inside any template.
}
