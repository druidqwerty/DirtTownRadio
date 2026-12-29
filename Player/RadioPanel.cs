using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DirtRadio;

internal sealed partial class ConsoleWindow
{
    private static readonly Color Coal = Color.FromArgb(21, 24, 29);
    private static readonly Color PanelInk = Color.FromArgb(11, 14, 18);
    private static readonly Color KeyInk = Color.FromArgb(37, 42, 49);
    private static readonly Color Edge = Color.FromArgb(55, 62, 71);
    private static readonly Color Accent = Color.FromArgb(255, 181, 65);
    private static readonly Color Paper = Color.FromArgb(246, 246, 242);
    private static readonly Color Dim = Color.FromArgb(178, 188, 200);
    private static readonly Color OkGreen = Color.FromArgb(111, 218, 172);
    private static readonly Color ErrRed = Color.FromArgb(255, 134, 116);
    private static readonly Color HeartRed = Color.FromArgb(255, 127, 144);
    private const TextFormatFlags Line = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine |
        TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
    private enum Symbol { None, Previous, Play, Pause, Next, Sync }

    private Label Caption(string text, float size, Color color, bool bold = false,
        ContentAlignment align = ContentAlignment.MiddleLeft, Control? parent = null)
    {
        var label = new Label {
            Text = text, TextAlign = align, AutoSize = false, AutoEllipsis = true, UseMnemonic = false,
            ForeColor = color, Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular)
        };
        (parent ?? this).Controls.Add(label);
        return label;
    }

    private (CheckBox, Label) Choice(string text, bool initial)
    {
        var check = new AmberCheck { AccessibleName = text, Checked = initial, AutoSize = false };
        Controls.Add(check);
        var label = Caption(text, 9.5f, Paper);
        label.Click += (_, _) => { if (check.Enabled) check.Checked = !check.Checked; };
        void UpdateCursor() => label.Cursor = check.Enabled ? Cursors.Hand : Cursors.Default;
        check.EnabledChanged += (_, _) => UpdateCursor();
        UpdateCursor();
        return (check, label);
    }

    private RadioButtonKey AddDeckKey(string text, Action action, bool utility = false, Symbol symbol = Symbol.None)
    {
        var key = new RadioButtonKey {
            Text = text, Utility = utility, IconShape = symbol, FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI Semibold", utility ? 9f : 9.75f), ForeColor = utility ? Dim : Paper,
            UseMnemonic = false, Cursor = Cursors.Hand, AutoSize = false
        };
        key.FlatAppearance.BorderSize = 0;
        key.Click += (_, _) => action();
        Controls.Add(key);
        return key;
    }

    private (int Dpi, bool On, Role Role, bool Notice, bool Confirm)? arranged;

    private void ArrangePanel(bool force = false)
    {
        if (closing || IsDisposed || WindowState == FormWindowState.Minimized) return;
        bool on = radio.Enabled, notice = quality.Text.Length != 0;
        var key = (DeviceDpi, on, radio.CurrentRole, notice, radio.NeedsGuestConfirmation);
        if (!force && arranged == key) return;
        arranged = key;
        // Scale edges (not sizes) from 96 DPI every time. Never scale a previously rounded layout.
        int Px(int value) => (value * DeviceDpi + 48) / 96;
        void Put(Control control, int x, int y, int w, int h)
        {
            control.Bounds = Rectangle.FromLTRB(Px(x), Px(y), Px(x + w), Px(y + h));
            control.Visible = true;
        }
        // Keep controls in the same collection for accessibility; even their hidden bounds are disjoint.
        static void HideRow(params Control[] controls)
        {
            foreach (Control control in controls) {
                control.Visible = false;
                control.Bounds = Rectangle.Empty;
            }
        }

        SuspendLayout();
        face.SuspendLayout();
        try {
            Put(brand, 18, 10, 206, 36);
            Put(historyBtn, 234, 12, 78, 32);
            Put(diagBtn, 314, 12, 102, 32);
            Put(settingsBtn, 418, 12, 92, 32);

            int displayHeight = on ? 164 : 136;
            Put(face, 18, 56, 492, displayHeight);
            Put(mode, 16, 9, 264, 20);
            Put(syncBadge, 284, 9, 192, 20);
            Put(track, 16, 31, 334, 34);
            Put(artist, 16, 66, 334, 22);
            if (on) Put(timeline, 16, 91, 460, 24);
            else HideRow(timeline);
            Put(state, 16, displayHeight - 46, 460, 38);

            int y = 56 + displayHeight + 12;
            if (on && radio.IsGuest) {
                Put(guestSubscription, 18, y, 22, 22);
                Put(guestLabel, 44, y, 466, 22);
                if (radio.NeedsGuestConfirmation) {
                    Put(guestNote, 44, y + 23, 466, 18);
                    y += 50;
                } else {
                    HideRow(guestNote);
                    y += 30;
                }
            } else HideRow(guestSubscription, guestLabel, guestNote);

            if (on && radio.IsHost) {
                HideRow(resync);
                Put(prev, 18, y, 56, 40);
                Put(pause, 82, y, 164, 40);
                Put(next, 254, y, 56, 40);
            } else {
                HideRow(prev, pause, next);
                if (on && radio.IsGuest) Put(resync, 18, y, 292, 40);
                else HideRow(resync);
            }
            if (on && (radio.IsGuest || radio.IsHost)) {
                Put(bookmark, 318, y, 48, 40);
                Put(like, 374, y, 136, 40);
                y += 50;
            } else HideRow(bookmark, like);

            if (!on) {
                Put(library, 18, y, 276, 40);
                Put(apply, 302, y, 208, 40);
                y += 50;
            }
            Put(slider, 18, y, 192, 34);
            Put(level, 212, y, 56, 34);
            Put(mute, 278, y, 112, 34);
            Put(duck, 398, y, 112, 34);
            y += 46;
            if (on) {
                HideRow(consent, terms, autoLaunch, autoLabel, autoConnect, autoConnectLabel);
                Put(library, 18, y, 155, 34);
                Put(apply, 181, y, 159, 34);
                Put(arm, 348, y, 162, 34);
                y += 34;
            } else {
                Put(consent, 18, y, 22, 22);
                Put(terms, 44, y, 466, 56);
                y += 62;
                Put(autoLaunch, 18, y, 22, 22);
                Put(autoLabel, 44, y, 466, 22);
                y += 28;
                Put(autoConnect, 18, y, 22, 22);
                Put(autoConnectLabel, 44, y, 466, 22);
                y += 34;
                Put(arm, 18, y, 492, 40);
                y += 40;
            }
            if (notice) {
                Put(quality, 18, y + 6, 492, 22);
                y += 28;
            } else HideRow(quality);

            ClientSize = new Size(Px(528), Px(y + 16));
            if (shownOnce) FitToScreen();
        } finally {
            face.ResumeLayout(false);
            ResumeLayout(false);
        }
    }

    private void FitToScreen()
    {
        var work = Screen.FromRectangle(Bounds).WorkingArea;
        Location = new Point(Math.Clamp(Left, work.Left, Math.Max(work.Left, work.Right - Width)),
            Math.Clamp(Top, work.Top, Math.Max(work.Top, work.Bottom - Height)));
    }

    private static GraphicsPath RoundBox(float x, float y, float w, float h, float r)
    {
        var path = new GraphicsPath();
        float d = Math.Min(2 * r, Math.Min(w, h));
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + w - d, y, d, d, 270, 90);
        path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        path.AddArc(x, y + h - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    // The mast opens into a two-lane road. This is also the window and notification-area mark.
    private static void DrawMark(Graphics g)
    {
        using var gold = new SolidBrush(Accent);
        using var ink = new SolidBrush(PanelInk);
        using var waves = new Pen(PanelInk, 2.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.FillEllipse(gold, 0, 0, 32, 32);
        foreach (int r in new[] { 6, 10 }) {
            g.DrawArc(waves, 16 - r, 13 - r, 2 * r, 2 * r, -44, 88);
            g.DrawArc(waves, 16 - r, 13 - r, 2 * r, 2 * r, 136, 88);
        }
        g.FillEllipse(ink, 13.5f, 10.5f, 5, 5);
        g.FillPolygon(ink, new PointF[] { new(15, 16), new(17, 16), new(24, 31), new(8, 31) });
        g.FillPolygon(gold, new PointF[] { new(16, 18), new(17, 26), new(15, 26) });
    }

    private sealed class StationBrand : Control
    {
        public StationBrand()
        {
            TabStop = false;
            AccessibleName = "Dirt Town Radio";
            AccessibleRole = AccessibleRole.Graphic;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(Width / 206f, Height / 36f);
            g.TranslateTransform(0, 2);
            DrawMark(g);
            using var name = new Font("Segoe UI Black", 17, FontStyle.Italic, GraphicsUnit.Pixel);
            using var radioFont = new Font("Segoe UI", 15, FontStyle.Bold | FontStyle.Italic, GraphicsUnit.Pixel);
            using var white = new SolidBrush(Paper);
            using var gold = new SolidBrush(Accent);
            using var format = StringFormat.GenericTypographic;
            float split = 42 + g.MeasureString("DIRT TOWN", name, PointF.Empty, format).Width;
            g.DrawString("DIRT TOWN", name, white, 42, 4, format);
            g.DrawString("RADIO", radioFont, gold, split + 5, 6, format);
        }
    }

    private sealed class ReceiverFace : Panel
    {
        public ReceiverFace()
        {
            BackColor = PanelInk;
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 4 || Height < 4) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Coal);
            float unit = Width / 492f;
            using var shell = RoundBox(.5f, .5f, Width - 1, Height - 1, 11 * unit);
            using var fill = new SolidBrush(PanelInk);
            using var rim = new Pen(Edge);
            g.FillPath(fill, shell);
            g.DrawPath(rim, shell);

            // A backlit skyline, distant ridge and a winding road in the unused end of the dial.
            g.ScaleTransform(unit, unit);
            g.TranslateTransform(356, 29);
            using var sun = new SolidBrush(Accent);
            using var far = new SolidBrush(Color.FromArgb(93, 69, 44));
            using var near = new SolidBrush(Color.FromArgb(48, 46, 44));
            using var line = new Pen(PanelInk, 1.25f);
            g.FillEllipse(sun, 62, 5, 42, 42);
            for (int y = 23; y < 43; y += 4) g.DrawLine(line, 60, y, 106, y);
            g.FillPolygon(far, new Point[] { new(9, 39), new(36, 21), new(65, 36), new(77, 28), new(96, 35), new(111, 24), new(125, 37), new(125, 44), new(9, 44) });
            g.FillPolygon(near, new Point[] { new(1, 41), new(23, 30), new(57, 40), new(84, 37), new(110, 32), new(125, 40), new(125, 44), new(1, 44) });
            using var road = new GraphicsPath();
            road.AddBezier(77, 40, 39, 45, 111, 47, 43, 58);
            road.AddBezier(65, 58, 122, 46, 53, 45, 80, 40);
            road.CloseFigure();
            g.FillPath(sun, road);
            using var dash = new Pen(Color.FromArgb(134, 97, 51), 1);
            g.DrawLine(dash, 4, 46, 49, 46);
            g.DrawLine(dash, 22, 50, 56, 50);
            g.DrawLine(dash, 95, 46, 121, 46);
            g.DrawLine(dash, 98, 50, 111, 50);
        }
    }

    internal sealed class TrackTimeScale : Control
    {
        private int position, duration;
        private int? preview;
        private DialTarget? source, dragging;
        private int Inset => (int)Math.Round((duration >= 3600000 ? 78 : 49) * Height / 24d);
        public event Action<DialTarget, int>? SeekRequested;

        public TrackTimeScale()
        {
            DoubleBuffered = ResizeRedraw = true;
            TabStop = false;
            AccessibleRole = AccessibleRole.ProgressBar;
            Font = new Font("Consolas", 10, FontStyle.Bold);
        }

        private string Elapsed => duration > 0 ? DriveDial.Clock(preview ?? position) : "–:––";
        private string Total => duration > 0 ? DriveDial.Clock(duration) : "–:––";

        public void SetTime(int ms, int length, DialTarget? target)
        {
            length = Math.Max(0, length);
            ms = Math.Clamp(ms, 0, length);
            if (target is not { IsLeader: true } t || t.Duration != length || length < 1000) target = null;
            bool changed = source != target;
            if (changed) {
                CancelDrag();
                source = target;
                TabStop = target.HasValue;
                AccessibleRole = TabStop ? AccessibleRole.Slider : AccessibleRole.ProgressBar;
                AccessibleDescription = TabStop ? "Перемотка эфира: ← и → по 10 секунд, Home — в начало" : "Позиция воспроизведения";
                Cursor = Cursors.Default;
            }
            if (!changed && duration == length && position == ms) return;
            bool tick = changed || duration != length || position / 1000 != ms / 1000;
            bool moved = length > 0 && (long)position * Width / length != (long)ms * Width / length;
            position = ms;
            duration = length;
            if (tick) AccessibleName = $"Позиция трека: {DriveDial.Clock(position)} из {Total}";
            if (tick || moved) Invalidate();
        }

        private int? Hit(Point point) => source.HasValue && ClientRectangle.Contains(point)
            ? DriveDial.PositionAt(point.X, Width, Inset, duration) : null;

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || Hit(e.Location) is not { } value) return;
            dragging = source;
            preview = value;
            Capture = true;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var value = Hit(e.Location);
            Cursor = value.HasValue ? Cursors.Hand : Cursors.Default;
            if (dragging.HasValue && value != preview) { preview = value; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && dragging is { } drawn) {
                var at = Hit(e.Location);
                CancelDrag();
                if (at is int ms && drawn == source) SeekRequested?.Invoke(drawn, ms);
            }
            base.OnMouseUp(e);
        }

        private void CancelDrag()
        {
            if (dragging == null) return;
            dragging = null;
            preview = null;
            Capture = false;
            Invalidate();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture) CancelDrag();
            base.OnMouseCaptureChanged(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (dragging.HasValue && keyData == Keys.Escape) { CancelDrag(); return true; }
            if (source is not { } drawn || keyData is not (Keys.Left or Keys.Right or Keys.Home))
                return base.ProcessCmdKey(ref msg, keyData);
            if (!dragging.HasValue && (msg.LParam.ToInt64() & (1L << 30)) == 0) {
                int at = keyData == Keys.Home ? 0 : position + (keyData == Keys.Left ? -10000 : 10000);
                SeekRequested?.Invoke(drawn, Math.Clamp(at, 0, DriveDial.LastPosition(duration)));
            }
            return true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float u = Height / 24f;
            int pad = Inset;
            int span = Width - 2 * pad;
            if (span < 1) return;
            if (Focused && ShowFocusCues && TabStop) ControlPaint.DrawFocusRectangle(g, ClientRectangle, Paper, PanelInk);
            TextRenderer.DrawText(g, Elapsed, Font, ClientRectangle, preview.HasValue ? Paper : duration > 0 ? Accent : Dim, Line);
            TextRenderer.DrawText(g, Total, Font, ClientRectangle, Dim, Line | TextFormatFlags.Right);
            float progress = duration == 0 ? 0 : (preview ?? position) / (float)duration;
            int cursor = pad + (int)Math.Round(span * progress);
            using var gold = new SolidBrush(Accent);
            using var steel = new SolidBrush(Color.FromArgb(81, 90, 102));
            int baseY = (int)(18 * u), stroke = Math.Max(1, (int)Math.Round(u));
            for (int i = 0; i <= 60; ++i) {
                int x = pad + (int)Math.Round(i * span / 60d);
                int h = (int)((i % 10 == 0 ? 10 : i % 5 == 0 ? 7 : 4) * u);
                g.FillRectangle(x < cursor ? gold : steel, x, baseY - h - stroke * 2, stroke, h);
            }
            g.FillRectangle(steel, pad, baseY, span, stroke);
            if (duration <= 0) return;
            g.FillRectangle(gold, pad, baseY, cursor - pad, stroke);
            g.FillRectangle(gold, cursor - stroke, 3 * u, 2 * stroke, 18 * u);
            if (source.HasValue) {
                using var knob = new SolidBrush(preview.HasValue ? Paper : Accent);
                g.FillEllipse(knob, cursor - 4 * u, baseY - 4 * u, 8 * u, 8 * u);
            }
        }
    }

    private sealed class AmberCheck : CheckBox
    {
        public AmberCheck()
        {
            FlatStyle = FlatStyle.Flat;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 4) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Coal);
            float u = Width / 22f;
            using var box = RoundBox(3 * u, 3 * u, 16 * u, 16 * u, 3 * u);
            using var fill = new SolidBrush(Checked ? Accent : PanelInk);
            using var border = new Pen(Checked ? Accent : Enabled ? Dim : Color.FromArgb(98, 108, 120), u);
            g.FillPath(fill, box);
            g.DrawPath(border, box);
            if (Checked) {
                using var pen = new Pen(Coal, 2 * u) { LineJoin = LineJoin.Round };
                g.DrawLines(pen, new PointF[] { new(6 * u, 11 * u), new(10 * u, 15 * u), new(16 * u, 7 * u) });
            }
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle, Paper, Coal);
        }
    }

    private sealed class RadioButtonKey : Button
    {
        public bool Utility { get; init; }
        public Symbol IconShape { get; set; }
        private bool primary;
        public bool Primary {
            get => primary;
            set { if (primary != value) { primary = value; Invalidate(); } }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 4 || Height < 4) return;
            var g = e.Graphics;
            g.Clear(Coal);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float u = DeviceDpi / 96f;
            bool hover = Enabled && ClientRectangle.Contains(PointToClient(Cursor.Position));
            bool down = hover && Capture;
            Color background = Primary
                ? !Enabled ? Color.FromArgb(65, 53, 36) : down ? Color.FromArgb(227, 146, 26) : hover ? Color.FromArgb(255, 201, 100) : Accent
                : down ? PanelInk : hover ? Edge : Utility ? Coal : KeyInk;
            Color ink = !Enabled ? Primary ? Color.FromArgb(235, 192, 127) : Dim : Primary ? PanelInk : ForeColor;
            using var shape = RoundBox(.5f, .5f, Width - 1, Height - 1, 7 * u);
            using var fill = new SolidBrush(background);
            g.FillPath(fill, shape);
            if (!Primary && !Utility) {
                using var edge = new Pen(Edge);
                g.DrawPath(edge, shape);
            }
            if (Focused && ShowFocusCues) {
                using var focus = new Pen(Paper, 2 * u);
                g.DrawPath(focus, shape);
            }

            var area = ClientRectangle;
            if (IconShape != Symbol.None) {
                bool skip = IconShape is Symbol.Previous or Symbol.Next;
                int space = (int)Math.Round(24 * u);
                int labelWidth = skip ? 0 : TextRenderer.MeasureText(g, Text, Font, ClientSize,
                    Line & ~TextFormatFlags.EndEllipsis).Width;
                float center = skip ? Width / 2f : (Width - labelWidth - space) / 2f + 8 * u;
                var saved = g.Save();
                g.TranslateTransform(center, Height / 2f);
                g.ScaleTransform(IconShape == Symbol.Previous ? -u : u, u);
                using var icon = new SolidBrush(ink);
                if (IconShape == Symbol.Pause) {
                    g.FillRectangle(icon, -6, -7, 4, 14);
                    g.FillRectangle(icon, 2, -7, 4, 14);
                } else if (IconShape == Symbol.Sync) {
                    using var arc = new Pen(ink, 2);
                    g.DrawArc(arc, -6, -6, 12, 12, -170, 283);
                    g.FillPolygon(icon, new Point[] { new(-8, -4), new(-3, -1), new(-8, 2) });
                } else {
                    g.FillPolygon(icon, new Point[] { new(-6, -7), new(5, 0), new(-6, 7) });
                    if (skip) g.FillRectangle(icon, 5, -7, 2, 14);
                }
                g.Restore(saved);
                if (skip) return;
                area.X += space;
                area.Width -= space;
            }
            TextRenderer.DrawText(g, Text, Font, area, ink, Line | TextFormatFlags.HorizontalCenter);
        }
    }

    // Keep native TrackBar keyboard navigation, range and accessibility. The painted rail and
    // pointer share the same end stops, so clicking and dragging land on the displayed value.
    private sealed class VolumeDial : TrackBar
    {
        private int Inset => (int)Math.Round(9 * DeviceDpi / 96d);
        public VolumeDial()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            ValueChanged += (_, _) => Invalidate();
        }

        protected override void WndProc(ref Message m)
        {
            const int MovePointer = 0x200, Down = 0x201, Up = 0x202, DoubleClickDown = 0x203;
            if (m.Msg is Down or DoubleClickDown) {
                Focus();
                Capture = true;
            }
            if (Capture && m.Msg is MovePointer or Down or Up or DoubleClickDown) {
                int x = unchecked((short)m.LParam.ToInt64());
                double ratio = Math.Clamp((x - Inset) / (double)Math.Max(1, Width - 2 * Inset), 0, 1);
                Value = Minimum + (int)Math.Round((Maximum - Minimum) * ratio);
                if (m.Msg == Up) Capture = false;
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Coal);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int left = Inset, span = Width - left * 2;
            if (span <= 0 || Maximum == Minimum) return;
            int center = Height / 2;
            float u = DeviceDpi / 96f;
            float x = left + span * (Value - Minimum) / (float)(Maximum - Minimum);
            using var rail = new Pen(Edge, 4 * u) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var gold = new Pen(Accent, 4 * u) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var knob = new SolidBrush(Accent);
            g.DrawLine(rail, left, center, left + span, center);
            g.DrawLine(gold, left, center, x, center);
            g.FillEllipse(knob, x - 7 * u, center - 7 * u, 14 * u, 14 * u);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle, Paper, Coal);
        }
    }
}
