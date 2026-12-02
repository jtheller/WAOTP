using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace JTWorks.CodeStrip
{
    // A fixed HWND clips a single, full-size banner visual. DWM translates the
    // redirected child window (including its text) without UI-thread frame ticks.
    internal sealed class BannerMotion : IDisposable
    {
        internal const int EdgeMs = 367;
        private IDevice device;
        private ITarget target;
        private IVisual visual;
        private IntPtr surface;
        private readonly IntPtr child;
        private long start;
        private float from, to;
        private double seconds;

        internal BannerMotion(IntPtr host, IntPtr child, int width)
        {
            this.child = child;
            try
            {
                Guid iid = typeof(IDevice).GUID;
                Check(DCompositionCreateDevice(IntPtr.Zero, ref iid, out device));
                device.CreateTargetForHwnd(host, false, out target);
                device.CreateVisual(out visual);
                device.CreateSurfaceFromHwnd(child, out surface);
                visual.SetContent(surface);
                visual.SetOffsetValue(width);
                target.SetRoot(visual);
                device.Commit();
                Cloak(true);
                from = to = width;
            }
            catch { Dispose(); throw; }
        }

        internal void Cloak(bool value)
        {
            int flag = value ? 1 : 0;
            Check(DwmSetWindowAttribute(child, 13, ref flag, 4)); // DWMWA_CLOAK
        }

        // WinJS showEdgeUI/hideEdgeUI: 367 ms, cubic-bezier(.1,.9,.2,1).
        // In its parametric form the x coordinate is time, the y is distance.
        private static double X(double u) { return u * (.3 + .7*u*u); }
        private static double Y(double u) { return u * (2.7 + u*(-2.4 + .7*u)); }
        private static double Slope(double u) { return (2.7 + u*(-4.8 + 2.1*u)) / (.3 + 2.1*u*u); }

        internal float CurrentOffset
        {
            get
            {
                if (seconds == 0) return to;
                double p = (Stopwatch.GetTimestamp() - start) / (seconds * Stopwatch.Frequency);
                if (p <= 0) return from;
                if (p >= 1) return to;
                double lo = 0, hi = 1;
                for (int i = 0; i < 18; i++)
                {
                    double m = (lo + hi) / 2;
                    if (X(m) < p) lo = m; else hi = m;
                }
                return (float)(from + (to - from) * Y((lo + hi)/2));
            }
        }

        internal int Slide(float first, float last, int width)
        {
            from = first; to = last;
            seconds = Math.Max(.060, EdgeMs / 1000.0 * Math.Abs(last-first) / width);
            IAnimation curve;
            device.CreateAnimation(out curve);
            try
            {
                // DirectComposition accepts cubics in time, rather than CSS
                // control points. Match value and velocity at each segment end.
                const int spans = 8;
                double delta = last - first;
                for (int i = 0; i < spans; i++)
                {
                    double a = i / (double)spans, b = (i+1) / (double)spans;
                    double t = X(a) * seconds, dt = X(b) * seconds - t;
                    double value = first + delta * Y(a);
                    double speed = delta * Slope(a) / seconds, endSpeed = delta * Slope(b) / seconds;
                    double secant = delta * (Y(b) - Y(a)) / dt;
                    curve.AddCubic(t, (float)value, (float)speed,
                        (float)((3*secant - 2*speed - endSpeed) / dt),
                        (float)((speed + endSpeed - 2*secant) / (dt*dt)));
                }
                curve.End(seconds, last);
                start = Stopwatch.GetTimestamp();
                curve.SetAbsoluteBeginTime(start); // QPC, shared by DWM and hit testing
                visual.SetOffsetAnimation(curve);
                device.Commit();
            }
            finally { Marshal.ReleaseComObject(curve); }
            return (int)Math.Ceiling(seconds * 1000);
        }

        public void Dispose()
        {
            if (visual != null) { Marshal.ReleaseComObject(visual); visual = null; }
            if (target != null) { Marshal.ReleaseComObject(target); target = null; }
            if (surface != IntPtr.Zero) { Marshal.Release(surface); surface = IntPtr.Zero; }
            if (device != null) { Marshal.ReleaseComObject(device); device = null; }
        }

        // Use the Windows 8 ABI; the desktop target and HWND surface require no
        // separate Direct3D device. Unused slots retain their native vtable order.
        private static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
        [DllImport("dcomp.dll", ExactSpelling = true)]
        private static extern int DCompositionCreateDevice(IntPtr dxgi, ref Guid iid, out IDevice device);
        [DllImport("dwmapi.dll")]
        internal static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [ComImport, Guid("C37EA93A-E7AA-450D-B16F-9746CB0407F3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDevice
        {
            void Commit(); void WaitForCommitCompletion(); void GetFrameStatistics();
            void CreateTargetForHwnd(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool topmost, out ITarget target);
            void CreateVisual(out IVisual visual);
            void CreateSurface(); void CreateVirtualSurface(); void CreateSurfaceFromHandle();
            void CreateSurfaceFromHwnd(IntPtr hwnd, out IntPtr surface);
            void CreateTranslateTransform(); void CreateScaleTransform(); void CreateRotateTransform(); void CreateSkewTransform();
            void CreateMatrixTransform(); void CreateTransformGroup(); void CreateTranslateTransform3D(); void CreateScaleTransform3D();
            void CreateRotateTransform3D(); void CreateMatrixTransform3D(); void CreateTransform3DGroup(); void CreateEffectGroup(); void CreateRectangleClip();
            void CreateAnimation(out IAnimation animation);
        }
        [ComImport, Guid("eacdd04c-117e-4e17-88f4-d1b12b0e3d89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ITarget { void SetRoot(IVisual root); }
        [ComImport, Guid("4d93059d-097b-4651-9a60-f0f25116e2f3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVisual
        {
            void SetOffsetAnimation(IAnimation animation); void SetOffsetValue(float offset);
            void SetOffsetYAnimation(); void SetOffsetYValue(); void SetTransformObject(); void SetTransformMatrix();
            void SetTransformParent(); void SetEffect(); void SetBitmapInterpolationMode(); void SetBorderMode();
            void SetClipObject(); void SetClipRectangle(); void SetContent(IntPtr surface);
        }
        [ComImport, Guid("cbfd91d9-51b2-45e4-b3de-d19ccfb863c5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAnimation
        {
            void Reset(); void SetAbsoluteBeginTime(long begin);
            void AddCubic(double time, float value, float linear, float quadratic, float cubic);
            void AddSinusoidal(); void AddRepeat(); void End(double time, float value);
        }
    }

    internal sealed class BannerSurface : Panel
    {
        internal Rectangle CodeBounds { get; set; }
        internal Rectangle HintBounds { get; set; }
        internal Rectangle DismissBounds { get; set; }
        internal Font CodeFont, HintFont;
        internal string Value, Hint;
        internal bool HasShortcut;
        internal Action Copy, Dismiss;

        internal BannerSurface()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            TabStop = false;
            Cursor = Cursors.Hand;
        }

        // One GDI surface, with no child HWNDs. A non-redirected host cannot
        // supply backing bitmaps for individual WinForms labels or buttons.
        protected override void OnPaint(PaintEventArgs e)
        {
            const TextFormatFlags common = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            e.Graphics.Clear(BackColor);
            TextRenderer.DrawText(e.Graphics, Value, CodeFont, CodeBounds, ForeColor, BackColor, common);
            TextRenderer.DrawText(e.Graphics, Hint, HintFont, HintBounds, ForeColor, BackColor, common);
            TextRenderer.DrawText(e.Graphics, "×", CodeFont, DismissBounds, ForeColor, BackColor, common | TextFormatFlags.HorizontalCenter);
            base.OnPaint(e);
        }

        internal void SetHint(string hint)
        {
            Hint = hint;
            Invalidate();
            if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.NameChange, 1);
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new BannerAccess(this); }

        private sealed class BannerAccess : ControlAccessibleObject
        {
            private readonly AccessibleObject[] parts;
            internal BannerAccess(BannerSurface owner) : base(owner)
            {
                parts = new AccessibleObject[] { new Part(owner, this, 0), new Part(owner, this, 1), new Part(owner, this, 2) };
            }
            public override int GetChildCount() { return parts.Length; }
            public override AccessibleObject GetChild(int index) { return index >= 0 && index < parts.Length ? parts[index] : null; }
            public override AccessibleObject HitTest(int x, int y)
            {
                foreach (var item in parts) if (item.Bounds.Contains(x, y)) return item;
                return base.HitTest(x, y);
            }
        }

        private sealed class Part : AccessibleObject
        {
            private readonly BannerSurface view;
            private readonly AccessibleObject parent;
            private readonly int index;
            internal Part(BannerSurface view, AccessibleObject parent, int index) { this.view = view; this.parent = parent; this.index = index; }
            public override AccessibleObject Parent { get { return parent; } }
            public override AccessibleRole Role { get { return index == 2 ? AccessibleRole.PushButton : AccessibleRole.StaticText; } }
            public override string Name { get { return index == 0 ? view.Value : index == 1 ? view.Hint : Strings.Get(Caption.Dismiss); } }
            public override string Description { get { return index == 2 ? Strings.Get(Caption.DismissHelp) : null; } }
            public override string KeyboardShortcut { get { return index != 2 && view.HasShortcut ? "F11" : null; } }
            public override string DefaultAction { get { return Strings.Get(index == 2 ? Caption.Dismiss : Caption.Copy); } }
            public override Rectangle Bounds { get { return view.RectangleToScreen(index == 0 ? view.CodeBounds : index == 1 ? view.HintBounds : view.DismissBounds); } }
            public override void DoDefaultAction()
            {
                var action = index == 2 ? view.Dismiss : view.Copy;
                if (action != null && !view.IsDisposed) action();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { Value = Hint = null; Copy = Dismiss = null; }
            base.Dispose(disposing);
        }
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80000; return cp; } // WS_EX_LAYERED
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SetLayeredWindowAttributes(Handle, 0, 255, 2); // LWA_ALPHA: redirect the entire child tree
        }
    }
}
