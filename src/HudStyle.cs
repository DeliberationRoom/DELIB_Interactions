using System;
using System.Collections.Generic;
using System.Drawing;
using DELIB_Interactions.Core;
using Rage;

namespace DELIB_Interactions
{
    /// <summary>
    /// Shared DELIB look (same MDT navy + blue accent as the F18 tablet and the Police Computer): palette, fonts,
    /// cached text measuring and the bottom hint bar. Render thread helpers; no natives.
    /// </summary>
    internal static class HudStyle
    {
        internal static readonly Color Background = Color.FromArgb(255, 11, 18, 30);
        internal static readonly Color Panel = Color.FromArgb(240, 11, 18, 30);
        internal static readonly Color Card = Color.FromArgb(232, 19, 30, 47);
        internal static readonly Color CardHover = Color.FromArgb(240, 29, 44, 67);
        internal static readonly Color Border = Color.FromArgb(255, 42, 59, 85);
        internal static readonly Color Accent = Color.FromArgb(255, 84, 164, 255);
        internal static readonly Color AccentSoft = Color.FromArgb(150, 84, 164, 255);
        internal static readonly Color White = Color.FromArgb(255, 236, 242, 250);
        internal static readonly Color Muted = Color.FromArgb(255, 150, 167, 192);
        internal static readonly Color Disabled = Color.FromArgb(225, 22, 28, 38);
        internal static readonly Color TextOff = Color.FromArgb(255, 96, 108, 126);
        internal static readonly Color Red = Color.FromArgb(255, 236, 94, 94);
        internal const string Font = "Segoe UI";
        internal const string FontStrong = "Segoe UI Semibold";

        private static readonly object Sync = new object();
        private static readonly Dictionary<string, SizeF> Measures = new Dictionary<string, SizeF>(StringComparer.Ordinal);

        internal static SizeF Measure(string s, bool strong, float size)
        {
            if (string.IsNullOrEmpty(s)) return SizeF.Empty;
            string key = (strong ? "1|" : "0|") + size.ToString("0.0") + "|" + s;
            lock (Sync)
            {
                SizeF m;
                if (Measures.TryGetValue(key, out m)) return m;
                try { m = Rage.Graphics.MeasureText(s, strong ? FontStrong : Font, size); }
                catch { m = new SizeF(s.Length * size * 0.55f, size * 1.3f); }
                if (Measures.Count > 1200) Measures.Clear();
                Measures[key] = m;
                return m;
            }
        }

        internal static float Width(string s, bool strong, float size) { return Measure(s, strong, size).Width; }
        internal static float LineHeight(bool strong, float size) { return Measure("Ag", strong, size).Height; }

        internal static void Text(Rage.Graphics g, string s, bool strong, float size, float x, float y, Color c)
        {
            if (string.IsNullOrEmpty(s)) return;
            g.DrawText(s, strong ? FontStrong : Font, size, new PointF((float)Math.Round(x), (float)Math.Round(y)), c);
        }

        internal static void TextCentered(Rage.Graphics g, string s, bool strong, float size, float cx, float y, Color c)
        {
            Text(g, s, strong, size, cx - Width(s, strong, size) / 2f, y, c);
        }

        internal static Color Fade(Color c, int alpha)
        {
            if (alpha >= 255) return c;
            if (alpha <= 0) return Color.FromArgb(0, c);
            return Color.FromArgb(c.A * alpha / 255, c);
        }

        /// <summary>Bottom-centre hint: navy panel, 1px border, accent stripe, text centred from its measured height.</summary>
        internal static void DrawHint(Rage.Graphics g, Size res, string text, int alpha = 255)
        {
            if (string.IsNullOrEmpty(text)) return;
            float s = RadialLayout.Scale(res.Height);
            float size = 13f * s;
            SizeF m = Measure(text, false, size);
            float[] r = RadialLayout.HintBar(res.Width, res.Height, m.Width, m.Height, s);
            g.DrawRectangle(new RectangleF(r[0] - 1f, r[1] - 1f, r[2] + 2f, r[3] + 2f), Fade(Border, alpha));
            g.DrawRectangle(new RectangleF(r[0], r[1], r[2], r[3]), Fade(Panel, alpha));
            g.DrawRectangle(new RectangleF(r[0], r[1], 3f * s, r[3]), Fade(Accent, alpha));
            Text(g, text, false, size, r[4], r[5], Fade(White, alpha));
        }
    }
}
