using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DirtRadio;

// Click-through, non-activating HUD notification card shown over the game window.
internal sealed class OverlayHud : Form
{
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int WM_NCHITTEST = 0x0084;
    private const int MA_NOACTIVATE = 3;
    private const int HTTRANSPARENT = -1;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;

    private static readonly Color CardBg = Color.FromArgb(24, 28, 31);
    private static readonly Color CardBorder = Color.FromArgb(62, 71, 77);
    private static readonly Color Accent = Color.FromArgb(255, 192, 63);
    private static readonly Color WarnRed = Color.FromArgb(235, 96, 96);
    private static readonly Color Paper = Color.FromArgb(244, 246, 245);
    private static readonly Color Dim = Color.FromArgb(182, 193, 200);
    private static readonly Color BarTrack = Color.FromArgb(48, 55, 60);

    private readonly System.Windows.Forms.Timer hideTimer = new();
    private readonly Font titleFont = new("Segoe UI", 10.5f, FontStyle.Bold);
    private readonly Font subFont = new("Segoe UI", 8.75f, FontStyle.Regular);
    private readonly Font pctFont = new("Segoe UI", 8.5f, FontStyle.Bold);
    private OsdEvent current = new("Dirt Town Radio", "");

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
            return cp;
        }
    }

    public OverlayHud()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = CardBg;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Size = new Size(352, 72);
        hideTimer.Tick += (_, _) => {
            hideTimer.Stop();
            if (!IsDisposed) Hide();
        };
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_NCHITTEST) {
            m.Result = new IntPtr(HTTRANSPARENT);
            return;
        }
        if (m.Msg == WM_MOUSEACTIVATE) {
            m.Result = new IntPtr(MA_NOACTIVATE);
            return;
        }
        base.WndProc(ref m);
    }

    internal static Point ComputePosition(Rectangle anchor, Rectangle workArea, Size overlaySize, OsdCorner corner, int margin = 20)
    {
        if (workArea.Width <= 0 || workArea.Height <= 0) {
            workArea = new Rectangle(0, 0, Math.Max(overlaySize.Width, 1280), Math.Max(overlaySize.Height, 720));
        }
        if (anchor.Width <= 0 || anchor.Height <= 0) {
            anchor = workArea;
        }
        int safeMargin = Math.Max(0, margin);
        int x = corner is OsdCorner.TopRight or OsdCorner.BottomRight
            ? anchor.Right - overlaySize.Width - safeMargin
            : anchor.Left + safeMargin;
        int y = corner is OsdCorner.BottomLeft or OsdCorner.BottomRight
            ? anchor.Bottom - overlaySize.Height - safeMargin
            : anchor.Top + safeMargin;

        int minX = workArea.Left;
        int maxX = Math.Max(minX, workArea.Right - overlaySize.Width);
        int minY = workArea.Top;
        int maxY = Math.Max(minY, workArea.Bottom - overlaySize.Height);

        if (workArea.Width >= overlaySize.Width + safeMargin * 2) {
            minX = workArea.Left + safeMargin;
            maxX = workArea.Right - overlaySize.Width - safeMargin;
        }
        if (workArea.Height >= overlaySize.Height + safeMargin * 2) {
            minY = workArea.Top + safeMargin;
            maxY = workArea.Bottom - overlaySize.Height - safeMargin;
        }

        return new Point(Math.Clamp(x, minX, maxX), Math.Clamp(y, minY, maxY));
    }

    internal static double ComputeOpacity(int opacityPercent) =>
        Math.Min(0.996, Math.Clamp(opacityPercent, 30, 100) / 100.0);

    public void Dismiss()
    {
        if (IsDisposed) return;
        hideTimer.Stop();
        if (Visible) Hide();
    }

    internal void SetCard(OsdEvent ev, bool hideTitles)
    {
        current = ev.ForDisplay(hideTitles);
        double scale = Math.Max(1.0, DeviceDpi / 96.0);
        int logicalHeight = current.Progress.HasValue ? 112 : current.VolumePercent.HasValue ? 86 : 68;
        Size = new Size((int)Math.Round(356 * scale), (int)Math.Round(logicalHeight * scale));
        Invalidate();
    }

    public void ShowNotification(OsdEvent ev, RadioSettings settings, IntPtr gameWindowHandle, bool forceShow = false)
    {
        if (IsDisposed) return;
        if (!forceShow && !settings.OsdEnabled) return;
        if (!forceShow && gameWindowHandle != IntPtr.Zero && IsIconic(gameWindowHandle)) return;

        SetCard(ev, settings.OsdHideTitles);
        double scale = Math.Max(1.0, DeviceDpi / 96.0);
        var overlaySize = Size;

        Rectangle primaryWork = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        Rectangle anchor = primaryWork;
        Rectangle workArea = primaryWork;

        if (!forceShow && gameWindowHandle != IntPtr.Zero && GetWindowRect(gameWindowHandle, out RECT rect)) {
            var gameRect = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
            if (gameRect.Width > 100 && gameRect.Height > 100) {
                anchor = gameRect;
                workArea = Screen.FromRectangle(gameRect).WorkingArea;
            }
        }

        Point pos = ComputePosition(anchor, workArea, overlaySize, settings.OsdCorner, (int)Math.Round(20 * scale));
        Size = overlaySize;
        Location = pos;
        Opacity = ComputeOpacity(settings.OsdOpacityPercent);

        if (!Visible) Show();
        if (IsHandleCreated) {
            SetWindowPos(Handle, HWND_TOPMOST, pos.X, pos.Y, overlaySize.Width, overlaySize.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }
        Invalidate();

        int durationMs = (int)Math.Round(Math.Clamp(settings.OsdDurationSec, 1.5, 8.0) * 1000.0);
        hideTimer.Stop();
        hideTimer.Interval = durationMs;
        hideTimer.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle bounds = ClientRectangle;
        if (bounds.Width <= 4 || bounds.Height <= 4) return;

        double scale = Math.Max(1.0, DeviceDpi / 96.0);
        int stripeW = Math.Max(4, (int)Math.Round(5 * scale));
        int padX = stripeW + (int)Math.Round(12 * scale);
        int padRight = (int)Math.Round(12 * scale);
        int padTop = (int)Math.Round(10 * scale);
        int textW = Math.Max(40, bounds.Width - padX - padRight);

        Color stripeColor = current.Warning ? WarnRed : Accent;

        using (var bgBrush = new SolidBrush(CardBg)) g.FillRectangle(bgBrush, bounds);
        using (var stripeBrush = new SolidBrush(stripeColor)) g.FillRectangle(stripeBrush, new Rectangle(0, 0, stripeW, bounds.Height));
        using (var borderPen = new Pen(CardBorder, 1f)) g.DrawRectangle(borderPen, new Rectangle(0, 0, bounds.Width - 1, bounds.Height - 1));

        if (current.Progress is { } air) {
            int headHeight = (int)Math.Round(20 * scale);
            TextRenderer.DrawText(g, air.Station, pctFont, new Rectangle(padX, padTop, textW, headHeight), Accent,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            padTop += headHeight + (int)Math.Round(2 * scale);
        }
        int titleH = (int)Math.Round(22 * scale);
        int subH = (int)Math.Round(19 * scale);
        var titleRect = new Rectangle(padX, padTop, textW, titleH);
        var subRect = new Rectangle(padX, padTop + titleH + (int)Math.Round(2 * scale), textW, subH);

        const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        string titleText = string.IsNullOrWhiteSpace(current.Title) ? "Dirt Town Radio" : current.Title;
        string subText = current.Subtitle ?? "";

        TextRenderer.DrawText(g, titleText, titleFont, titleRect, current.Warning ? WarnRed : Paper, flags);
        TextRenderer.DrawText(g, subText, subFont, subRect, Dim, flags);

        if (current.Progress is { Duration: > 0 } progress) {
            int elapsed = Math.Clamp(progress.Position, 0, progress.Duration);
            string clock = $"{DriveDial.Clock(elapsed)} / {DriveDial.Clock(progress.Duration)}";
            int clockWidth = TextRenderer.MeasureText(g, clock, pctFont, bounds.Size, flags).Width;
            int y = subRect.Bottom + (int)Math.Round(7 * scale);
            int h = (int)Math.Round(18 * scale);
            int barWidth = Math.Max(1, textW - clockWidth - (int)Math.Round(10 * scale));
            var rail = new Rectangle(padX, y + h / 2 - (int)(2 * scale), barWidth, (int)(4 * scale));
            using var steel = new SolidBrush(BarTrack);
            using var gold = new SolidBrush(Accent);
            g.FillRectangle(steel, rail);
            g.FillRectangle(gold, rail.X, rail.Y, (int)((long)barWidth * elapsed / progress.Duration), rail.Height);
            TextRenderer.DrawText(g, clock, pctFont, new Rectangle(padX, y, textW, h), Accent, flags | TextFormatFlags.Right);
        } else if (current.VolumePercent.HasValue) {
            int pct = Math.Clamp(current.VolumePercent.Value, 0, 100);
            int barTop = subRect.Bottom + (int)Math.Round(8 * scale);
            int pctW = (int)Math.Round(66 * scale);
            int barH = Math.Max(6, (int)Math.Round(7 * scale));
            int barW = Math.Max(40, textW - pctW - (int)Math.Round(8 * scale));
            var trackRect = new Rectangle(padX, barTop + (int)Math.Round(4 * scale), barW, barH);
            using (var trackBrush = new SolidBrush(BarTrack)) g.FillRectangle(trackBrush, trackRect);

            int fillW = current.Muted ? 0 : (int)Math.Round(barW * (pct / 100.0));
            if (fillW > 0) {
                using var fillBrush = new SolidBrush(stripeColor);
                g.FillRectangle(fillBrush, new Rectangle(trackRect.X, trackRect.Y, fillW, barH));
            }

            string pctLabel = current.Muted || pct == 0 ? "ТИХО" : pct + " %";
            var pctRect = new Rectangle(trackRect.Right + (int)Math.Round(8 * scale), barTop, pctW, (int)Math.Round(16 * scale));
            TextRenderer.DrawText(g, pctLabel, pctFont, pctRect, current.Muted ? WarnRed : Accent,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) {
            hideTimer.Stop();
            hideTimer.Dispose();
            titleFont.Dispose();
            subFont.Dispose();
            pctFont.Dispose();
        }
        base.Dispose(disposing);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
}
