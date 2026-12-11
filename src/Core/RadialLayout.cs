using System;

namespace DELIB_Interactions.Core
{
    /// <summary>
    /// Pure radial / hint-bar layout for the Left Alt world menu and the self menu (no game calls, unit-tested
    /// by tests/CoreTests). Angles: slice 0 is centred at the top and slices go clockwise (screen y down).
    /// </summary>
    public static class RadialLayout
    {
        /// <summary>Which slice the point (dx, dy from the centre) is over, or -1 outside the ring.</summary>
        public static int HitSlice(float dx, float dy, int count, float inner, float outer)
        {
            if (count <= 0) return -1;
            float d = (float)Math.Sqrt(dx * dx + dy * dy);
            if (d < inner || d > outer) return -1;
            double a = Math.Atan2(dy, dx) * 180.0 / Math.PI;
            double step = 360.0 / count;
            double rel = a + 90.0 + step / 2.0;
            rel = ((rel % 360.0) + 360.0) % 360.0;
            int i = (int)(rel / step);
            return i >= count ? count - 1 : i;
        }

        /// <summary>Up to two lines of about 11 characters, split at the space nearest the middle.</summary>
        public static string[] WrapLabel(string label)
        {
            if (string.IsNullOrEmpty(label)) return new[] { "" };
            if (label.Length <= 11) return new[] { label };
            int best = -1;
            for (int i = 0; i < label.Length; i++)
                if (label[i] == ' ' && (best < 0 || Math.Abs(i - label.Length / 2) < Math.Abs(best - label.Length / 2))) best = i;
            if (best <= 0) return new[] { label };
            return new[] { label.Substring(0, best).TrimEnd(':', ' '), label.Substring(best + 1).Trim() };
        }

        /// <summary>Label font size for n slices (smaller when crowded so two-line labels stay inside the slice).</summary>
        public static float LabelSize(int sliceCount)
        {
            return sliceCount <= 4 ? 13f : sliceCount <= 6 ? 12.5f : 11.5f;
        }

        /// <summary>Top of a text line of height textH centred in a box.</summary>
        public static float CenterTextY(float boxY, float boxH, float textH)
        {
            return (float)Math.Round(boxY + (boxH - textH) / 2f);
        }

        /// <summary>Top y of a block of 'lines' lines (lineH apart) centred on cy.</summary>
        public static float BlockTop(float cy, int lines, float lineH, float textH)
        {
            if (lines < 1) lines = 1;
            float total = (lines - 1) * lineH + textH;
            return (float)Math.Round(cy - total / 2f);
        }

        /// <summary>Bottom-centre hint bar sized to its text: {x, y, w, h, textX, textY} (same as the K9 picker hint).</summary>
        public static float[] HintBar(float resW, float resH, float textW, float textH, float scale)
        {
            if (scale <= 0f) scale = 1f;
            float padX = 18f * scale, padY = 7f * scale, accent = 3f * scale, margin = 24f * scale;
            float w = textW + padX * 2f + accent;
            float maxW = Math.Max(40f, resW - margin * 2f);
            if (w > maxW) w = maxW;
            float h = textH + padY * 2f;
            float x = (float)Math.Round((resW - w) / 2f);
            float y = (float)Math.Round(resH - h - 44f * scale);
            return new[] { x, y, w, h, x + accent + padX, CenterTextY(y, h, textH) };
        }

        public static float Scale(float resHeight)
        {
            float s = resHeight / 1080f;
            return s < 0.6f ? 0.6f : s;
        }

        /// <summary>Ease-out alpha (0..255) for a fade-in over inMs.</summary>
        public static int FadeIn(int baseAlpha, float elapsedMs, float inMs)
        {
            if (baseAlpha <= 0) return 0;
            if (baseAlpha > 255) baseAlpha = 255;
            if (inMs <= 0f || elapsedMs >= inMs) return baseAlpha;
            if (elapsedMs <= 0f) return 0;
            float t = elapsedMs / inMs, k = 1f - t;
            return (int)Math.Round(baseAlpha * (1f - k * k * k));
        }
    }
}
