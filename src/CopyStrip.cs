using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace JTWorks.CodeStrip
{
    internal sealed class StripStack
    {
        private sealed class Slot
        {
            internal Screen Screen;
            internal int Index;
            internal CopyStrip Current;
            internal string NextCode;
        }

        // In arrival order. A slot stays occupied until its outgoing strip has closed.
        private readonly List<Slot> slots = new List<Slot>();
        private readonly Action<DataObject> writeClipboard;

        internal StripStack() : this(data => Clipboard.SetDataObject(data, true, 4, 50)) { }
        internal StripStack(Action<DataObject> writeClipboard) { this.writeClipboard = writeClipboard; }

        internal void Show(string code)
        {
            Screen screen = Screen.FromPoint(Cursor.Position);
            var here = slots.Where(s => s.Screen.DeviceName == screen.DeviceName).ToList();
            if (here.Count == 3)
            {
                var outgoing = here.FirstOrDefault(s => s.Current.IsLeaving && s.NextCode == null) ?? here[0];
                outgoing.NextCode = code;
                slots.Remove(outgoing);
                slots.Add(outgoing);
                outgoing.Current.Dismiss();
                return;
            }
            var slot = new Slot { Screen = screen, Index = Enumerable.Range(0, 3).First(i => here.All(s => s.Index != i)) };
            slots.Add(slot);
            Present(slot, code);
        }

        private void Present(Slot slot, string code)
        {
            var strip = new CopyStrip(code, slot.Screen, slot.Index, writeClipboard);
            slot.Current = strip;
            strip.FormClosed += delegate {
                string next = slot.NextCode;
                slot.NextCode = null;
                if (next == null) slots.Remove(slot);
                else Present(slot, next);
            };
            strip.Present();
        }

        internal void Clear()
        {
            foreach (var slot in slots.ToArray())
            {
                slot.NextCode = null;
                slot.Current.Close(); // Pause, revoked access and exit clear codes immediately.
            }
        }

        internal void RefreshLanguage()
        {
            foreach (var slot in slots) slot.Current.RefreshLanguage();
        }
    }

    internal sealed class CopyStrip : Form
    {
        private enum Phase { Entering, Waiting, Leaving }
        private const int EnterMs = 250, LeaveMs = 167, VisibleMs = 15000, CopiedMs = 850;
        private readonly Rectangle restingBounds;
        private readonly int rightEdge;
        private readonly Stopwatch elapsed = new Stopwatch();
        private Phase phase;
        private double progress, startProgress;
        internal bool IsLeaving { get { return phase == Phase.Leaving; } }
        internal bool IsAtRest { get { return phase == Phase.Waiting; } }
        private string code;
        private readonly Timer timer = new Timer();
        private readonly Label hint = new Label();
        private readonly Button dismiss;
        private Caption hintCaption = Caption.Copy;
        private readonly Font codeFont, hintFont;
        private readonly Action<DataObject> writeClipboard;
        private bool copied;

        internal CopyStrip(string code, Screen screen, int slot, Action<DataObject> writeClipboard)
        {
            this.code = code;
            this.writeClipboard = writeClipboard;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Text = "WAOTP";
            BackColor = SystemInformation.HighContrast ? SystemColors.Highlight : Color.FromArgb(0x1B, 0x58, 0xA5);
            ForeColor = SystemInformation.HighContrast ? SystemColors.HighlightText : Color.White;
            hintFont = new Font("Segoe UI", 9F, FontStyle.Regular);
            codeFont = new Font("Segoe UI", code.Length > 12 ? 12F : 15F, FontStyle.Regular);
            Font = hintFont;

            float scale;
            using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
            Func<int, int> px = n => (int)Math.Round(n * scale);
            var work = screen.WorkingArea;
            rightEdge = work.Right;
            var size = new Size(px(328), px(76));
            restingBounds = new Rectangle(work.Right - size.Width - px(14), work.Top + px(14) + slot * (size.Height + px(6)),
                size.Width, size.Height);
            Bounds = restingBounds;

            var value = new Label { Text = code, Font = codeFont, UseMnemonic = false, AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft };
            value.SetBounds(px(17), px(8), px(272), px(32));
            hint.TextAlign = ContentAlignment.MiddleLeft;
            hint.SetBounds(px(17), px(40), px(272), px(24));

            // Use a glyph with a full hit target, but no button face or focus border.
            dismiss = new Button { Text = "×",
                Font = codeFont, TabStop = false, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
                BackColor = BackColor, ForeColor = ForeColor, Cursor = Cursors.Hand };
            dismiss.FlatAppearance.BorderSize = 0;
            dismiss.FlatAppearance.MouseOverBackColor = BackColor;
            dismiss.FlatAppearance.MouseDownBackColor = BackColor;
            dismiss.SetBounds(px(291), px(1), px(36), px(35));
            dismiss.Click += delegate { Dismiss(); };
            foreach (Control control in new Control[] { this, value, hint })
            {
                control.Cursor = Cursors.Hand;
                control.MouseClick += delegate(object sender, MouseEventArgs e) {
                    if (e.Button == MouseButtons.Left) CopyCode();
                };
            }
            Controls.AddRange(new Control[] { value, hint, dismiss });
            RefreshLanguage();
            timer.Tick += Tick;
        }

        internal void RefreshLanguage()
        {
            hint.Text = Strings.Get(hintCaption);
            dismiss.AccessibleName = Strings.Get(Caption.Dismiss);
            dismiss.AccessibleDescription = Strings.Get(Caption.DismissHelp);
        }

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
        private static extern bool SystemParametersInfo(uint action, uint param, out int value, uint flags);

        internal static bool MotionEnabled
        {
            get { int value; return SystemParametersInfo(0x1042, 0, out value, 0) && value != 0; } // SPI_GETCLIENTAREAANIMATION
        }

        internal void Present()
        {
            bool animate = MotionEnabled;
            Position(animate ? 0 : 1); // Set the first frame before Show so the full strip never flashes.
            Show();
            if (animate) Slide(Phase.Entering);
            else Hold();
        }

        internal void Dismiss()
        {
            if (IsLeaving || IsDisposed || Disposing) return;
            if (progress == 0 || !MotionEnabled) { Close(); return; }
            Slide(Phase.Leaving);
        }

        private void Slide(Phase direction)
        {
            phase = direction;
            startProgress = progress; // A click during entry reverses from the frame already on screen.
            elapsed.Restart();
            Schedule(15);
        }

        private void Hold()
        {
            phase = Phase.Waiting;
            elapsed.Reset();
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
            if (phase == Phase.Waiting) { Dismiss(); return; }
            bool entering = phase == Phase.Entering;
            double step = elapsed.Elapsed.TotalMilliseconds / (entering ? EnterMs : LeaveMs);
            Position(entering ? Math.Min(1, startProgress + step) : Math.Max(0, startProgress - step));
            if (entering && progress >= 1) Hold();
            else if (!entering && progress <= 0) { timer.Stop(); Close(); }
        }

        private void Position(double p)
        {
            progress = p;
            // Windows entrance curve cubic-bezier(0,0,0,1): x=u^3, y=3u^2-2u^3.
            // Running it backwards gives the accelerating exit. Child controls keep their
            // full-size coordinates; clip the window at this monitor's edge as it slides.
            double visible = 3 * Math.Pow(p, 2.0 / 3.0) - 2 * p;
            // WinForms enforces a minimum top-level window width of two physical pixels.
            int x = restingBounds.Left + (int)Math.Round((rightEdge - 2 - restingBounds.Left) * (1 - visible));
            SetBounds(x, restingBounds.Top, Math.Min(restingBounds.Width, rightEdge - x), restingBounds.Height);
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (Environment.OSVersion.Version.Build >= 22000)
            {
                // Keep the square, frameless toast silhouette on Windows 11 too.
                int square = 1, noBorder = -2;
                DwmSetWindowAttribute(Handle, 33, ref square, sizeof(int)); // DWMWA_WINDOW_CORNER_PREFERENCE
                DwmSetWindowAttribute(Handle, 34, ref noBorder, sizeof(int)); // DWMWA_BORDER_COLOR
            }
        }

        // Both showing the strip and clicking its text leave the input field focused.
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x00000080; return p; } // NOACTIVATE | TOOLWINDOW
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0021) { m.Result = new IntPtr(3); return; } // WM_MOUSEACTIVATE: MA_NOACTIVATE
            base.WndProc(ref m);
        }

        private void CopyCode()
        {
            if (IsLeaving || copied || code == null) return;
            try
            {
                var data = new DataObject();
                data.SetText(code, TextDataFormat.UnicodeText);
                using (var marker = new MemoryStream(new byte[4]))
                {
                    data.SetData("ExcludeClipboardContentFromMonitorProcessing", false, marker);
                    writeClipboard(data);
                }
                copied = true;
                hintCaption = Caption.Copied;
                RefreshLanguage();
                if (IsAtRest) Hold();
            }
            catch (ExternalException) { hintCaption = Caption.ClipboardBusy; RefreshLanguage(); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); code = null; codeFont.Dispose(); hintFont.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
