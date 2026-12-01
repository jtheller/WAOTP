using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace JTWorks.CodeStrip
{
    internal interface IFillTarget : IDisposable { bool IsReady { get; } Task<bool> Insert(string value); }

    internal sealed class StripStack
    {
        private sealed class Slot
        {
            internal Screen Screen;
            internal int Index;
            internal CopyStrip Current;
            internal string NextCode;
            internal bool NextCopyOnly;
        }

        // In arrival order. A slot stays occupied until its outgoing strip has closed.
        private readonly List<Slot> slots = new List<Slot>();
        private readonly Func<BannerPalette> readPalette;
        private readonly Action<DataObject> writeClipboard;
        private readonly Func<IFillTarget> bookmarkFocus;
        internal bool HasActive { get { return slots.Count != 0; } }

        internal StripStack(Func<BannerPalette> readPalette, Func<IFillTarget> bookmarkFocus)
            : this(readPalette, data => Clipboard.SetDataObject(data, true, 4, 50), bookmarkFocus) { }
        internal StripStack(Func<BannerPalette> readPalette, Action<DataObject> writeClipboard, Func<IFillTarget> bookmarkFocus = null)
        { this.readPalette = readPalette; this.writeClipboard = writeClipboard; this.bookmarkFocus = bookmarkFocus; }

        internal void Show(string code, bool copyOnly = false)
        {
            Screen screen = Screen.FromPoint(Cursor.Position);
            var here = slots.Where(s => s.Screen.DeviceName == screen.DeviceName).ToList();
            if (here.Count == 3)
            {
                var outgoing = here.FirstOrDefault(s => s.Current.IsLeaving && s.NextCode == null) ?? here[0];
                outgoing.NextCode = code;
                outgoing.NextCopyOnly = copyOnly;
                slots.Remove(outgoing);
                slots.Add(outgoing);
                outgoing.Current.Dismiss();
                return;
            }
            var slot = new Slot { Screen = screen, Index = Enumerable.Range(0, 3).First(i => here.All(s => s.Index != i)) };
            slots.Add(slot);
            Present(slot, code, copyOnly);
        }

        private void Present(Slot slot, string code, bool copyOnly)
        {
            var strip = new CopyStrip(code, slot.Screen, slot.Index, readPalette(), writeClipboard, bookmarkFocus, copyOnly);
            slot.Current = strip;
            strip.FormClosed += delegate {
                string next = slot.NextCode;
                slot.NextCode = null;
                if (next == null) slots.Remove(slot);
                else Present(slot, next, slot.NextCopyOnly);
            };
            strip.Present();
        }

        internal void Clear()
        {
            foreach (var slot in slots.ToArray())
            {
                slot.NextCode = null;
                slot.Current.Close(); // Revoked access and exit clear codes immediately.
            }
        }

        internal void RefreshLanguage()
        {
            foreach (var slot in slots) slot.Current.RefreshLanguage();
        }

        internal void RefreshColors()
        {
            if (!HasActive) return;
            var palette = readPalette();
            foreach (var slot in slots) slot.Current.ApplyPalette(palette);
        }
    }

    internal sealed class CopyStrip : Form
    {
        private enum Phase { Entering, Waiting, Leaving }
        private const int VisibleMs = 15000, CopiedMs = 850;
        private readonly BannerSurface panel = new BannerSurface();
        private BannerMotion motion;
        private Phase phase;
        private int pressed;
        internal bool IsLeaving { get { return phase == Phase.Leaving; } }
        internal bool IsAtRest { get { return phase == Phase.Waiting; } }
        private string code;
        private readonly Timer timer = new Timer();
        private Caption hintCaption = Caption.Copy;
        private readonly Font codeFont, hintFont;
        private readonly Action<DataObject> writeClipboard;
        private readonly Func<IFillTarget> bookmarkFocus;
        private static CopyStrip pendingFill;
        private IFillTarget prepared, target;
        private int preparedAt;
        private bool copied, copying;

        internal CopyStrip(string code, Screen screen, int slot, BannerPalette palette, Action<DataObject> writeClipboard, Func<IFillTarget> bookmarkFocus = null, bool copyOnly = false)
        {
            this.code = code;
            this.writeClipboard = writeClipboard;
            this.bookmarkFocus = copyOnly ? null : bookmarkFocus;
            if (copyOnly) hintCaption = Caption.CopyOnly;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Text = "WAOTP";
            ApplyPalette(palette);
            hintFont = new Font("Segoe UI", 9F, FontStyle.Regular);
            codeFont = new Font("Segoe UI", code.Length > 12 ? 12F : 15F, FontStyle.Regular);
            Font = hintFont;

            float scale;
            using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
            Func<int, int> px = n => (int)Math.Round(n * scale);
            var work = screen.WorkingArea;
            var size = new Size(px(328), px(76));
            Bounds = new Rectangle(work.Right - size.Width, work.Top + px(20) + slot * (size.Height + px(6)), size.Width, size.Height);
            panel.SetBounds(0, 0, size.Width, size.Height);
            Controls.Add(panel);

            panel.Value = code;
            panel.CodeFont = codeFont; panel.HintFont = hintFont;
            panel.CodeBounds = new Rectangle(px(17), px(8), px(272), px(32));
            panel.HintBounds = new Rectangle(px(17), px(40), px(272), px(24));
            panel.DismissBounds = new Rectangle(px(291), px(1), px(36), px(35));
            panel.Copy = CopyCode; panel.Dismiss = Dismiss;
            panel.MouseEnter += delegate { PrepareFocus(); };
            panel.MouseDown += delegate(object sender, MouseEventArgs e) { BeginClick(e); };
            panel.MouseUp += delegate(object sender, MouseEventArgs e) { EndClick(e); };
            Cursor = Cursors.Hand;
            RefreshLanguage();
            timer.Tick += Tick;
        }

        internal void ApplyPalette(BannerPalette palette)
        {
            BackColor = panel.BackColor = palette.Background;
            ForeColor = panel.ForeColor = palette.Foreground;
        }

        internal void RefreshLanguage()
        {
            panel.SetHint(Strings.Get(hintCaption));
        }

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
        private static extern bool SystemParametersInfo(uint action, uint param, out int value, uint flags);

        internal static bool MotionEnabled
        {
            get { int value; return SystemParametersInfo(0x1042, 0, out value, 0) && value != 0; } // SPI_GETCLIENTAREAANIMATION
        }

        internal void Present(bool allowMotion = true)
        {
            if (allowMotion && MotionEnabled)
            {
                try { motion = new BannerMotion(Handle, panel.Handle, Width); }
                catch (Exception ex) { if (!CompositionFailure(ex)) throw; }
            }
            Show();
            PrepareFocus();
            if (motion == null) { Hold(); return; }
            panel.Update();
            Slide(Phase.Entering, Width, 0);
        }

        internal void Dismiss()
        {
            if (IsLeaving || IsDisposed || Disposing) return;
            CancelFill();
            Release(ref prepared);
            if (motion == null || !MotionEnabled) { Close(); return; }
            float current = IsAtRest ? 0 : motion.CurrentOffset;
            if (current >= Width - .5f) { Close(); return; }
            Slide(Phase.Leaving, current, Width);
        }

        private static bool CompositionFailure(Exception ex)
        {
            return ex is ExternalException || ex is ArgumentException || ex is InvalidCastException ||
                ex is NotSupportedException || ex is NotImplementedException || ex is UnauthorizedAccessException ||
                ex is DllNotFoundException || ex is EntryPointNotFoundException;
        }

        private void Slide(Phase direction, float first, float last)
        {
            bool wasAtRest = IsAtRest;
            phase = direction;
            try
            {
                if (wasAtRest) motion.Cloak(true);
                Schedule(motion.Slide(first, last, Width)); // completion only; DWM owns every frame
            }
            catch (Exception ex)
            {
                if (!CompositionFailure(ex)) throw;
                DropMotion();
                if (direction == Phase.Leaving) Close(); else Hold();
            }
        }

        private void DropMotion()
        {
            if (motion == null) return;
            int off = 0;
            BannerMotion.DwmSetWindowAttribute(panel.Handle, 13, ref off, 4);
            motion.Dispose();
            motion = null;
        }

        private void Hold()
        {
            phase = Phase.Waiting;
            if (motion != null)
            {
                try { motion.Cloak(false); } // native hit testing and accessibility at rest
                catch (Exception ex) { if (!CompositionFailure(ex)) throw; DropMotion(); }
            }
            Schedule(copied ? CopiedMs : VisibleMs);
        }

        private void Schedule(int ms)
        {
            timer.Stop();
            timer.Interval = ms;
            timer.Start();
        }

        private void Tick(object sender, EventArgs e)
        {
            timer.Stop();
            if (phase == Phase.Waiting && copying) Schedule(100);
            else if (phase == Phase.Waiting) Dismiss();
            else if (phase == Phase.Entering) Hold();
            else Close();
        }

        private int Hit(Point p)
        {
            if (!ClientRectangle.Contains(p)) return 0;
            if (motion != null && !IsAtRest) p.X -= (int)Math.Round(motion.CurrentOffset);
            if (p.X < 0) return 0;
            return panel.DismissBounds.Contains(p) ? 2 : 1;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); BeginClick(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e); EndClick(e);
        }

        private void BeginClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && !IsLeaving)
            {
                pressed = Hit(e.Location);
                if (pressed == 1) PrepareFocus();
            }
        }

        private void EndClick(MouseEventArgs e)
        {
            int hit = pressed; pressed = 0;
            if (e.Button != MouseButtons.Left || IsLeaving || hit == 0 || hit != Hit(e.Location)) return;
            if (hit == 2) Dismiss(); else CopyCode();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (Environment.OSVersion.Version.Build >= 22000)
            {
                // Keep the square, frameless toast silhouette on Windows 11 too.
                int square = 1, noBorder = -2;
                BannerMotion.DwmSetWindowAttribute(Handle, 33, ref square, sizeof(int)); // DWMWA_WINDOW_CORNER_PREFERENCE
                BannerMotion.DwmSetWindowAttribute(Handle, 34, ref noBorder, sizeof(int)); // DWMWA_BORDER_COLOR
            }
        }

        // Both showing the strip and clicking its text leave the input field focused.
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x00000080 | 0x00200000; return p; } // NOACTIVATE | TOOLWINDOW | NOREDIRECTIONBITMAP
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0021) { m.Result = new IntPtr(3); return; } // WM_MOUSEACTIVATE: MA_NOACTIVATE
            if (m.Msg == 0x0084 && motion != null && !IsAtRest) // WM_NCHITTEST
            {
                long lp = m.LParam.ToInt64();
                if (Hit(PointToClient(new Point((short)lp, (short)(lp >> 16)))) == 0)
                { m.Result = new IntPtr(-1); return; }
            }
            base.WndProc(ref m);
        }

        private void PrepareFocus()
        {
            if (bookmarkFocus == null || copied || copying || IsDisposed || IsLeaving || (ModifierKeys & Keys.Shift) != 0) return;
            int now = Environment.TickCount;
            if (prepared != null && unchecked((uint)(now - preparedAt)) < 1000) return;
            Release(ref prepared);
            preparedAt = now;
            try { prepared = bookmarkFocus(); } catch (Exception) { /* Copy is still available. */ }
        }

        private void CopyCode()
        {
            if (IsLeaving || copied || copying || code == null) return;
            PrepareFocus();
            copying = true;
            try
            {
                if (pendingFill != null) pendingFill.CancelFill();
                if (prepared != null && (ModifierKeys & Keys.Shift) == 0)
                {
                    try { if (prepared.IsReady) { target = prepared; prepared = null; pendingFill = this; } }
                    catch (Exception) { /* Never wait for or guess a missing field. */ }
                }
                Release(ref prepared);
                var data = new DataObject();
                data.SetText(code, TextDataFormat.UnicodeText);
                using (var marker = new MemoryStream(new byte[4]))
                {
                    data.SetData("ExcludeClipboardContentFromMonitorProcessing", false, marker);
                    writeClipboard(data);
                }
                copied = true;
                if (IsDisposed || IsLeaving) { CancelFill(); return; }
                hintCaption = Caption.Copied;
                RefreshLanguage();
                if (IsAtRest) Hold();
            }
            catch (ExternalException) { CancelFill(); if (!copied && !IsDisposed) { hintCaption = Caption.ClipboardBusy; RefreshLanguage(); } }
            finally { copying = false; }
            if (copied && target != null) TryAutofill(target, code);
        }

        private async void TryAutofill(IFillTarget request, string value)
        {
            try
            {
                await Task.Yield();
                if (target == request) await request.Insert(value);
            }
            catch (Exception) { /* Optional input cannot change the outcome of a successful copy. */ }
            finally { if (target == request) CancelFill(); }
        }

        private void CancelFill()
        {
            if (pendingFill == this) pendingFill = null;
            Release(ref target);
        }

        private static void Release(ref IFillTarget slot)
        {
            var old = slot; slot = null;
            if (old != null)
                try { old.Dispose(); } catch (Exception) { /* A failed cleanup must not interrupt the next copy. */ }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                CancelFill();
                Release(ref prepared);
                timer.Dispose();
                if (motion != null) { motion.Dispose(); motion = null; }
                code = null; codeFont.Dispose(); hintFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
