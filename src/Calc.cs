using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace Widgal
{
    class Calc
    {
        public const string Ref = "calc/pad";
        public const float Height = 262;
        static readonly Dictionary<string, Calc> all = new Dictionary<string, Calc>();
        static readonly string[][] Keys = {
            new[] { "C", "⌫", "%", "÷" }, new[] { "7", "8", "9", "×" }, new[] { "4", "5", "6", "−" },
            new[] { "1", "2", "3", "+" }, new[] { "0", ".", "=" } };
        string shown = "0", op = "";
        double held;
        bool fresh = true;

        public static Calc For(string id)
        {
            Calc c;
            if (!all.TryGetValue(id, out c)) all[id] = c = new Calc();
            return c;
        }

        static IEnumerable<KeyValuePair<string, RectangleF>> Buttons(RectangleF a, float s)
        {
            float top = a.Y + 48 * s, gap = 5 * s, h = (a.Bottom - top - gap * 4) / 5, w = (a.Width - gap * 3) / 4;
            for (int r = 0; r < Keys.Length; r++)
                for (int c = 0; c < Keys[r].Length; c++)
                {
                    float wide = r == 4 && c == 0 ? 2 * w + gap : w;
                    float left = a.X + c * (w + gap) + (r == 4 && c > 0 ? w + gap : 0);
                    yield return new KeyValuePair<string, RectangleF>(Keys[r][c], new RectangleF(left, top + r * (h + gap), wide, h));
                }
        }

        public void Paint(Graphics g, RectangleF a, float s)
        {
            using (var fShow = new Font("Segoe UI Semibold", 18f, FontStyle.Regular, GraphicsUnit.Point))
            using (var fKey = new Font("Segoe UI", 11f, FontStyle.Regular, GraphicsUnit.Point))
            using (var fore = new SolidBrush(Theme.Fore))
            using (var key = new SolidBrush(Color.FromArgb(58, 58, 58)))
            using (var opk = new SolidBrush(Color.FromArgb(40, 84, 70)))
            using (var far = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            using (var mid = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.DrawString(shown, fShow, fore, new RectangleF(a.X, a.Y, a.Width, 44 * s), far);
                foreach (var b in Buttons(a, s))
                {
                    bool isOp = "÷×−+=".Contains(b.Key);
                    using (var p = Painter.Round(b.Value, 8 * s)) g.FillPath(isOp ? opk : key, p);
                    g.DrawString(b.Key, fKey, fore, b.Value, mid);
                }
            }
        }

        public bool Click(RectangleF a, Point p, float s)
        {
            foreach (var b in Buttons(a, s))
                if (b.Value.Contains(p)) { Press(b.Key); return true; }
            return false;
        }

        double Now { get { double v; return double.TryParse(shown, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0; } }

        static string Text(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return "Error";
            return v.ToString("0.##########", System.Globalization.CultureInfo.InvariantCulture);
        }

        void Apply()
        {
            double v = Now;
            if (op == "+") held += v;
            else if (op == "−") held -= v;
            else if (op == "×") held *= v;
            else if (op == "÷") held /= v;
            else held = v;
            shown = Text(held);
        }

        public void Press(string k)
        {
            if (k.Length == 1 && char.IsDigit(k[0]))
            {
                if (fresh || shown == "0") shown = k; else if (shown.Length < 16) shown += k;
                fresh = false;
            }
            else if (k == ".") { if (fresh) { shown = "0."; fresh = false; } else if (!shown.Contains(".")) shown += "."; }
            else if (k == "C") { shown = "0"; held = 0; op = ""; fresh = true; }
            else if (k == "⌫") { if (!fresh) { shown = shown.Length > 1 ? shown.Substring(0, shown.Length - 1) : "0"; } }
            else if (k == "%") { shown = Text(Now / 100); fresh = true; }
            else if (k == "=") { Apply(); op = ""; fresh = true; }
            else { if (!fresh) Apply(); else if (op == "") held = Now; op = k; fresh = true; }
        }

        public void Typed(char ch)
        {
            string k = ch == '*' ? "×" : ch == '/' ? "÷" : ch == '-' ? "−" : ch == '\r' ? "=" : ch == '\b' ? "⌫" : ch == (char)27 ? "C" : ch.ToString();
            if ("0123456789.+−×÷=%⌫C".Contains(k)) Press(k);
        }
    }
}
