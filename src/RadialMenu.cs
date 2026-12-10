using System;
using System.Collections.Generic;
using System.Drawing;
using Rage;

namespace DELIB_Interactions
{
    /// <summary>
    /// DLMT-39: radial (pie) world menu drawn around the focused hand, navy/gold DELIB style, plus
    /// "More" paging, sub-menus (trunk) and a cursor overlay drawn last so it sits above the menu.
    /// </summary>
    internal static partial class InteractionEngine
    {
        // Same footprint as the old option panel (about 200 px across), centred on the hand where Hanson clicks.
        private const float RadialInner = 26f;
        private const float RadialOuter = 100f;
        private const int MaxSlices = 8;

        private static readonly Color RadialNavy = Color.FromArgb(228, 11, 24, 43);
        private static readonly Color RadialNavyDark = Color.FromArgb(240, 6, 14, 26);
        private static readonly Color RadialGold = Color.FromArgb(245, 212, 168, 48);
        private static readonly Color RadialGoldLine = Color.FromArgb(230, 212, 168, 48);
        private static readonly Color RadialGoldDim = Color.FromArgb(150, 212, 168, 48);
        private static readonly Color RadialText = Color.FromArgb(255, 226, 232, 240);
        private static readonly Color RadialDisabled = Color.FromArgb(222, 26, 30, 36);
        private static readonly Color RadialTextOff = Color.FromArgb(255, 118, 124, 132);
        private static readonly Color RadialTextOnGold = Color.FromArgb(255, 10, 20, 36);

        private sealed class SubMenu
        {
            internal Entity Entity;
            internal string Title;
            internal Func<List<InteractionOption>> Build;
        }

        private static volatile SubMenu _sub;
        private static int _page;
        private static Entity _pageEntity;
        private static volatile bool _forceRescan;

        /// <summary>Swap the radial on this entity for a sub-menu (rebuilt on every scan so labels stay current).</summary>
        internal static void OpenSubMenu(Entity entity, string title, Func<List<InteractionOption>> build)
        {
            if (entity == null || build == null) return;
            _page = 0;
            _pageEntity = null;
            _sub = new SubMenu { Entity = entity, Title = title, Build = build };
            _focusedEntity = entity;
            _forceRescan = true;
        }

        internal static void CloseSubMenu()
        {
            _sub = null;
            _page = 0;
            _pageEntity = null;
            _forceRescan = true;
        }

        private static void ResetRadialNav()
        {
            _sub = null;
            _page = 0;
            _pageEntity = null;
        }

        /// <summary>Sub-menu options (plus Back) when this entity has the open sub-menu, else null.</summary>
        private static List<InteractionOption> SubMenuOptionsFor(Entity entity)
        {
            SubMenu sub = _sub;
            if (sub == null || entity == null || sub.Entity != entity) return null;
            if (!entity.Exists()) { _sub = null; return null; }
            var list = new List<InteractionOption>();
            try
            {
                List<InteractionOption> built = sub.Build();
                if (built != null) list.AddRange(built);
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] sub-menu '" + sub.Title + "' build failed: " + ex); }
            list.Add(new InteractionOption("Back", null, OptionKind.Back));
            return list;
        }

        private static string SubTitleFor(Entity entity)
        {
            SubMenu sub = _sub;
            return sub != null && sub.Entity == entity ? sub.Title : null;
        }

        /// <summary>The slices shown for a candidate: all options, or pages of 7 plus a "More" slice.</summary>
        private static List<InteractionOption> VisibleOptions(Entity entity, List<InteractionOption> all, out string pageInfo)
        {
            pageInfo = null;
            if (all == null) return new List<InteractionOption>();
            if (all.Count <= MaxSlices) return all;
            int per = MaxSlices - 1;
            int pages = (all.Count + per - 1) / per;
            int page = _pageEntity == entity ? ((_page % pages) + pages) % pages : 0;
            var list = all.GetRange(page * per, Math.Min(per, all.Count - page * per));
            list.Add(new InteractionOption("More", null, OptionKind.More));
            pageInfo = (page + 1) + "/" + pages;
            return list;
        }

        /// <summary>Which slice the cursor is over (slice 0 centred at the top, clockwise), or -1.</summary>
        private static int RadialHit(PointF centre, int count, PointF p)
        {
            if (count <= 0) return -1;
            float dx = p.X - centre.X, dy = p.Y - centre.Y;
            float d = (float)Math.Sqrt(dx * dx + dy * dy);
            if (d < RadialInner || d > RadialOuter + 6f) return -1;
            double a = Math.Atan2(dy, dx) * 180.0 / Math.PI;
            double step = 360.0 / count;
            double rel = a + 90.0 + step / 2.0;
            rel = ((rel % 360.0) + 360.0) % 360.0;
            int i = (int)(rel / step);
            return i >= count ? count - 1 : i;
        }

        private static bool InsideRadial(PointF centre, PointF p)
        {
            float dx = p.X - centre.X, dy = p.Y - centre.Y;
            return dx * dx + dy * dy <= (RadialOuter + 12f) * (RadialOuter + 12f);
        }

        private static void DrawRing(Rage.Graphics g, PointF c, float r, Color color, int segments)
        {
            double step = Math.PI * 2.0 / segments;
            for (int i = 0; i < segments; i++)
            {
                double a0 = i * step, a1 = (i + 1) * step;
                g.DrawLine(new Vector2(c.X + (float)Math.Cos(a0) * r, c.Y + (float)Math.Sin(a0) * r),
                    new Vector2(c.X + (float)Math.Cos(a1) * r, c.Y + (float)Math.Sin(a1) * r), color);
            }
        }

        /// <summary>Filled annular wedge from radial 1px lines (Rage.Graphics has no polygon fill).</summary>
        private static void FillWedge(Rage.Graphics g, PointF c, float r0, float r1, double start, double sweep, Color color)
        {
            int lines = (int)Math.Ceiling(sweep * r1 * 1.4) + 1;
            for (int k = 0; k <= lines; k++)
            {
                double a = start + sweep * k / lines;
                float cos = (float)Math.Cos(a), sin = (float)Math.Sin(a);
                g.DrawLine(new Vector2(c.X + cos * r0, c.Y + sin * r0), new Vector2(c.X + cos * r1, c.Y + sin * r1), color);
            }
        }

        private static float TextWidth(string s, float size)
        {
            return string.IsNullOrEmpty(s) ? 0f : s.Length * size * 0.54f;
        }

        /// <summary>Up to two lines of about 11 characters, split at spaces.</summary>
        private static string[] WrapLabel(string label)
        {
            if (string.IsNullOrEmpty(label)) return new[] { "" };
            if (label.Length <= 11) return new[] { label };
            int best = -1;
            for (int i = 0; i < label.Length; i++)
                if (label[i] == ' ' && (best < 0 || Math.Abs(i - label.Length / 2) < Math.Abs(best - label.Length / 2))) best = i;
            if (best <= 0) return new[] { label };
            return new[] { label.Substring(0, best).TrimEnd(':', ' '), label.Substring(best + 1).Trim() };
        }

        private static void DrawRadial(Rage.Graphics g, InteractionDot dot)
        {
            DrawRadial(g, dot.Screen, dot.Options, null, dot.HoveredOption, dot.Title);
        }

        /// <summary>enabled may be null (everything selectable). Disabled slices are greyed.</summary>
        private static void DrawRadial(Rage.Graphics g, PointF c, string[] options, bool[] enabled, int hoveredOption, string title)
        {
            int n = options.Length;
            if (n <= 0) return;
            double step = Math.PI * 2.0 / n;
            double first = -Math.PI / 2.0 - step / 2.0;

            // Slices: navy, hovered one gold.
            for (int i = 0; i < n; i++)
            {
                bool offSlice = enabled != null && i < enabled.Length && !enabled[i];
                FillWedge(g, c, RadialInner, RadialOuter, first + i * step, step, offSlice ? RadialDisabled : (i == hoveredOption ? RadialGold : RadialNavy));
            }
            // Hub behind the hand.
            FillWedge(g, c, 0f, RadialInner - 1f, 0, Math.PI * 2.0, RadialNavyDark);

            // Separators and rims.
            if (n > 1)
                for (int i = 0; i < n; i++)
                {
                    double a = first + i * step;
                    float cos = (float)Math.Cos(a), sin = (float)Math.Sin(a);
                    g.DrawLine(new Vector2(c.X + cos * RadialInner, c.Y + sin * RadialInner),
                        new Vector2(c.X + cos * RadialOuter, c.Y + sin * RadialOuter), RadialGoldDim);
                }
            DrawRing(g, c, RadialOuter, RadialGoldLine, 96);
            DrawRing(g, c, RadialOuter + 1f, RadialGoldLine, 96);
            DrawRing(g, c, RadialInner, RadialGoldLine, 40);

            Texture icon = _handIconActive != null ? _handIconActive : _handIcon;
            if (icon != null)
                g.DrawTexture(icon, new RectangleF(c.X - 19f, c.Y - 19f, 38f, 38f));
            else
                g.DrawRectangle(new RectangleF(c.X - 7f, c.Y - 7f, 14f, 14f), RadialGold);

            // Labels in the middle of each slice.
            float size = n <= 6 ? 12.5f : 11.5f;
            float labelR = (RadialInner + RadialOuter) / 2f + 4f;
            for (int i = 0; i < n; i++)
            {
                double mid = -Math.PI / 2.0 + i * step;
                float lx = c.X + (float)Math.Cos(mid) * labelR;
                float ly = c.Y + (float)Math.Sin(mid) * labelR;
                string[] lines = WrapLabel(options[i]);
                bool off = enabled != null && i < enabled.Length && !enabled[i];
                float lineH = size + 3f;
                float y = ly - lines.Length * lineH / 2f;
                Color col = off ? RadialTextOff : (i == hoveredOption ? RadialTextOnGold : RadialText);
                foreach (string line in lines)
                {
                    g.DrawText(line, "Arial", size, new PointF(lx - TextWidth(line, size) / 2f, y), col);
                    y += lineH;
                }
            }

            // Title (sub-menu name / page) above, full hovered label below.
                        if (!string.IsNullOrEmpty(title))
                g.DrawText(title, "Arial", 15f, new PointF(c.X - TextWidth(title, 15f) / 2f, c.Y - RadialOuter - 26f), RadialGold);
            if (hoveredOption >= 0 && hoveredOption < n)
            {
                string full = options[hoveredOption];
                float w = TextWidth(full, 13f) + 20f;
                var pill = new RectangleF(c.X - w / 2f, c.Y + RadialOuter + 8f, w, 22f);
                g.DrawRectangle(pill, RadialNavyDark);
                g.DrawRectangle(new RectangleF(pill.X, pill.Bottom - 2f, pill.Width, 2f), RadialGold);
                g.DrawText(full, "Arial", 13f, new PointF(pill.X + 10f, pill.Y + 3f), RadialGold);
            }
        }

        /// <summary>
        /// DLMT-39 bug fix: the game's own cursor is drawn before RawFrameRender, so our menu covered it.
        /// Draw an arrow at the same spot as the very last thing each frame.
        /// </summary>
        private static void DrawCursorOverlay(Rage.Graphics g, PointF p)
        {
            Color fill = Color.White;
            Color edge = Color.FromArgb(255, 10, 20, 36);
            for (int y = 0; y <= 16; y++)
            {
                float w = y <= 11 ? y : 11f - (y - 11) * 2.2f;
                if (w < 0f) w = 0f;
                g.DrawLine(new Vector2(p.X, p.Y + y), new Vector2(p.X + w, p.Y + y), fill);
            }
            for (int t = 0; t <= 6; t++)
                g.DrawLine(new Vector2(p.X + 4f + t * 0.45f, p.Y + 12f + t), new Vector2(p.X + 6.5f + t * 0.45f, p.Y + 12f + t), fill);
            g.DrawLine(new Vector2(p.X, p.Y), new Vector2(p.X, p.Y + 17f), edge);
            g.DrawLine(new Vector2(p.X, p.Y), new Vector2(p.X + 12f, p.Y + 12f), edge);
            g.DrawLine(new Vector2(p.X, p.Y + 17f), new Vector2(p.X + 4f, p.Y + 12.5f), edge);
            g.DrawLine(new Vector2(p.X + 12f, p.Y + 12f), new Vector2(p.X + 7f, p.Y + 12f), edge);
            g.DrawLine(new Vector2(p.X + 4f, p.Y + 12.5f), new Vector2(p.X + 6.7f, p.Y + 18.8f), edge);
            g.DrawLine(new Vector2(p.X + 7f, p.Y + 12f), new Vector2(p.X + 9.4f, p.Y + 18.2f), edge);
        }
    }
}
