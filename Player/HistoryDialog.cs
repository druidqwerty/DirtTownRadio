using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DirtRadio;

internal sealed class HistoryDialog : Form
{
    private static readonly Color Coal = Color.FromArgb(25, 29, 32);
    private static readonly Color PanelInk = Color.FromArgb(39, 45, 49);
    private static readonly Color SurfaceAlt = Color.FromArgb(31, 36, 40);
    private static readonly Color Accent = Color.FromArgb(255, 192, 63);
    private static readonly Color Dim = Color.FromArgb(188, 199, 205);
    private static readonly Color Paper = Color.FromArgb(244, 246, 245);
    private static readonly Color RowSelect = Color.FromArgb(56, 65, 72);

    private readonly Radio radio;
    private readonly ListBox listBox;
    private readonly Label countLabel, statusLabel;
    private readonly Button copyBtn, copyLinkBtn, playBtn;
    private readonly Font timeFont = new("Consolas", 8.75f, FontStyle.Regular);
    private readonly Font titleFont = new("Segoe UI", 9.25f, FontStyle.Regular);
    private readonly List<HistoryEntry> entries = new();

    public HistoryDialog(Radio radio)
    {
        this.radio = radio;

        Text = "История треков — Dirt Town Radio";
        SuspendLayout();
        ClientSize = new Size(560, 420);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Coal;
        ForeColor = Paper;
        Font = new Font("Segoe UI", 9.5f);

        AddLabel(this, "ИСТОРИЯ ТРЕКОВ СЕССИИ", 18, 14, 330, 26, 12f, Accent, true);
        countLabel = AddLabel(this, "Треков: 0", 354, 14, 188, 26, 9f, Dim, true, ContentAlignment.MiddleRight);

        listBox = new ListBox {
            Bounds = new Rectangle(18, 48, 524, 286),
            BackColor = SurfaceAlt,
            ForeColor = Paper,
            BorderStyle = BorderStyle.FixedSingle,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 26,
            IntegralHeight = false,
            AccessibleName = "История воспроизведённых треков"
        };
        listBox.DrawItem += DrawEntry;
        listBox.SelectedIndexChanged += (_, _) => UpdateButtons();
        Controls.Add(listBox);

        statusLabel = AddLabel(this, "", 18, 340, 524, 22, 8.5f, Dim);

        copyBtn = MakeButton(this, "Копировать", 18, 370, 114, 36, CopySelectedTitle, accent: false);
        copyLinkBtn = MakeButton(this, "Копировать ссылку", 138, 370, 148, 36, CopySelectedLink, accent: false);
        playBtn = MakeButton(this, "Включить (хост)", 292, 370, 148, 36, PlaySelected, accent: true);
        var closeBtn = MakeButton(this, "Закрыть", 446, 370, 96, 36, Close, accent: false);

        listBox.DoubleClick += (_, _) => {
            if (playBtn.Enabled) PlaySelected();
            else CopySelectedTitle();
        };

        CancelButton = closeBtn;
        Reload();

        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(true);
        UpdateListScale();
    }

    private void UpdateListScale()
    {
        double scale = Math.Max(1.0, DeviceDpi / 96.0);
        listBox.ItemHeight = Math.Max(26, (int)Math.Round(26 * scale));
        listBox.Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateListScale();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        UpdateListScale();
    }

    public void Reload()
    {
        entries.Clear();
        listBox.Items.Clear();
        var source = radio.History;
        for (int i = source.Count - 1; i >= 0; --i) {
            entries.Add(source[i]);
            listBox.Items.Add(source[i]);
        }
        countLabel.Text = $"Треков: {entries.Count}";
        if (entries.Count > 0) {
            listBox.SelectedIndex = 0;
            statusLabel.ForeColor = Dim;
            statusLabel.Text = "Выберите трек для копирования или повторного включения (только хост).";
        } else {
            statusLabel.ForeColor = Dim;
            statusLabel.Text = "История пуста — треки появятся после начала эфира.";
        }
        UpdateButtons();
    }

    private HistoryEntry? SelectedEntry => listBox.SelectedIndex >= 0 && listBox.SelectedIndex < entries.Count
        ? entries[listBox.SelectedIndex]
        : null;

    internal static string FormatTitle(HistoryEntry entry)
    {
        string title = string.IsNullOrWhiteSpace(entry.Title) ? "Без названия" : entry.Title.Trim();
        return string.IsNullOrWhiteSpace(entry.Artist) ? title : $"{entry.Artist.Trim()} — {title}";
    }

    private void UpdateButtons()
    {
        var item = SelectedEntry;
        bool validLink = item != null && Track.Ids(item.Id, item.Album);
        copyBtn.Enabled = item != null;
        copyLinkBtn.Enabled = validLink;
        playBtn.Enabled = validLink && radio.IsHost && radio.Enabled;
    }

    private void CopySelectedTitle()
    {
        if (SelectedEntry is not { } item) return;
        string text = FormatTitle(item);
        if (TrySetClipboard(text)) {
            statusLabel.ForeColor = Accent;
            statusLabel.Text = "Скопировано: " + text;
        }
    }

    private void CopySelectedLink()
    {
        if (SelectedEntry is not { } item || !Track.Ids(item.Id, item.Album)) return;
        string url = Yandex.Page(item.Id, item.Album);
        if (TrySetClipboard(url)) {
            statusLabel.ForeColor = Accent;
            statusLabel.Text = "Ссылка скопирована в буфер обмена";
        }
    }

    private void PlaySelected()
    {
        if (SelectedEntry is not { } item || !radio.IsHost || !radio.Enabled) return;
        radio.PlayHistoryEntry(item);
        statusLabel.ForeColor = Accent;
        statusLabel.Text = "Отправлено в плеер: " + FormatTitle(item);
    }

    private bool TrySetClipboard(string text)
    {
        try {
            Clipboard.SetText(text);
            return true;
        } catch (ExternalException) {
            statusLabel.ForeColor = Dim;
            statusLabel.Text = "Буфер обмена занят другим приложением";
            return false;
        }
    }

    private void DrawEntry(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= entries.Count) return;
        var item = entries[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using var bg = new SolidBrush(selected ? RowSelect : (e.Index % 2 == 0 ? SurfaceAlt : PanelInk));
        e.Graphics.FillRectangle(bg, e.Bounds);

        double scale = Math.Max(1.0, DeviceDpi / 96.0);
        int pad = (int)Math.Round(8 * scale);
        int timeW = (int)Math.Round(72 * scale);
        int gap = (int)Math.Round(8 * scale);
        Rectangle timeRect = new(e.Bounds.X + pad, e.Bounds.Y, timeW, e.Bounds.Height);
        Rectangle textRect = new(timeRect.Right + gap, e.Bounds.Y, Math.Max(40, e.Bounds.Width - pad * 2 - timeW - gap), e.Bounds.Height);

        TextRenderer.DrawText(e.Graphics, item.At.ToLocalTime().ToString("HH:mm:ss"), timeFont, timeRect, Dim,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(e.Graphics, FormatTitle(item), titleFont, textRect, Paper,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private static Label AddLabel(Control parent, string text, int x, int y, int w, int h, float size, Color color,
        bool bold = false, ContentAlignment align = ContentAlignment.MiddleLeft)
    {
        var label = new Label {
            Text = text,
            Bounds = new Rectangle(x, y, w, h),
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
            ForeColor = color,
            TextAlign = align,
            UseMnemonic = false,
            AutoEllipsis = true
        };
        parent.Controls.Add(label);
        return label;
    }

    private static Button MakeButton(Control parent, string text, int x, int y, int w, int h, Action onClick, bool accent)
    {
        var b = new Button {
            Text = text,
            Bounds = new Rectangle(x, y, w, h),
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            BackColor = accent ? Accent : Color.FromArgb(52, 60, 66),
            ForeColor = accent ? Coal : Paper,
            Cursor = Cursors.Hand,
            UseMnemonic = false
        };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (_, _) => onClick();
        b.Paint += (_, e) => {
            if (b.Enabled) return;
            e.Graphics.Clear(accent ? Color.FromArgb(80, 70, 44) : PanelInk);
            TextRenderer.DrawText(e.Graphics, b.Text, b.Font, b.ClientRectangle, accent ? Accent : Dim,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        };
        parent.Controls.Add(b);
        return b;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) {
            timeFont.Dispose();
            titleFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
