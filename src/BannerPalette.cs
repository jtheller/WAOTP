using System;
using System.Drawing;

namespace JTWorks.CodeStrip
{
    internal struct BannerPalette
    {
        internal readonly Color Background, Foreground;

        private BannerPalette(Color background, Color foreground)
        {
            // Snapshot RGB even for system colours: the same KnownColor can
            // resolve to different pixels after a contrast theme changes.
            Background = Color.FromArgb(background.R, background.G, background.B);
            Foreground = Color.FromArgb(foreground.R, foreground.G, foreground.B);
        }

        internal static BannerPalette SystemHighlight
        {
            get { return new BannerPalette(SystemColors.Highlight, SystemColors.HighlightText); }
        }

        internal static BannerPalette FromAccent(Color accent)
        {
            // Compare the contrast of black and white against the original
            // accent in linear sRGB; don't tint the user's selected colour.
            double l = 0.2126 * Linear(accent.R) + 0.7152 * Linear(accent.G) + 0.0722 * Linear(accent.B);
            return new BannerPalette(accent, (l + .05) / .05 >= 1.05 / (l + .05) ? Color.Black : Color.White);
        }

        private static double Linear(byte channel)
        {
            double x = channel / 255.0;
            return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
        }
    }
}
