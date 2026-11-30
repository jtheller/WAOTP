using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Windows.UI.ViewManagement;

namespace JTWorks.CodeStrip
{
    // One settings listener per tray. Its callback only signals a change;
    // reading the current palette and repainting happen on the forms thread.
    internal sealed class WindowsAccent : IDisposable
    {
        private readonly UISettings settings;
        private readonly Action changed;
        private bool subscribed;

        internal WindowsAccent(Action changed)
        {
            this.changed = changed;
            try
            {
                settings = new UISettings();
                if (changed != null)
                {
                    settings.ColorValuesChanged += ColorChanged;
                    subscribed = true;
                }
            }
            catch (Exception ex) { if (!Unavailable(ex)) throw; }
        }

        private void ColorChanged(UISettings sender, object args) { changed(); }

        internal BannerPalette Read()
        {
            if (SystemInformation.HighContrast) return BannerPalette.SystemHighlight;
            if (settings != null)
            {
                try
                {
                    var accent = settings.GetColorValue(UIColorType.Accent);
                    return BannerPalette.FromAccent(Color.FromArgb(accent.R, accent.G, accent.B));
                }
                catch (Exception ex) { if (!Unavailable(ex)) throw; }
            }
            // A desktop session without UISettings can still expose DWM's
            // colorization colour (AARRGGBB). Banners are always opaque.
            uint color; int opaque;
            if (DwmGetColorizationColor(out color, out opaque) == 0)
                return BannerPalette.FromAccent(Color.FromArgb(unchecked((int)color)));
            return BannerPalette.SystemHighlight;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetColorizationColor(out uint color, out int opaqueBlend);

        private static bool Unavailable(Exception ex)
        {
            return ex is ExternalException || ex is UnauthorizedAccessException || ex is NotSupportedException ||
                ex is NotImplementedException || ex is TypeLoadException || ex is InvalidOperationException;
        }

        public void Dispose()
        {
            if (!subscribed) return;
            subscribed = false;
            try { settings.ColorValuesChanged -= ColorChanged; }
            catch (Exception ex) { if (!Unavailable(ex)) throw; }
        }
    }
}
