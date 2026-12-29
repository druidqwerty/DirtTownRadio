using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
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
    private readonly Button copyBtn, copyLinkBtn, playBtn, bookmarkBtn;
    private readonly TextBox search;
    private readonly CheckBox bookmarksOnly;
    private readonly Timer refresh = new() { Interval = 500 };
    private int bookmarkRevision = -1;
    private readonly Font timeFont = new("Consolas", 8.75f, FontStyle.Regular);
    private readonly Font titleFont = new("Segoe UI", 9.25f, FontStyle.Regular);
    private readonly List<HistoryEntry> entries = new();

    public HistoryDialog(Radio radio)
    {
        this.radio = radio;

        Text = "История треков — Dirt Town Radio";
        SuspendLayout();
        ClientSize = new Size(576, 420);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Coal;
        ForeColor = Paper;
        Font = new Font("Segoe UI", 9.5f);

        AddLabel(this, "ИСТОРИЯ ТРЕКОВ СЕССИИ", 18, 10, 280, 26, 12f, Accent, true);
        countLabel = AddLabel(this, "", 304, 10, 254, 26, 9f, Dim, true, ContentAlignment.MiddleRight);

        AddLabel(this, "Поиск", 18, 44, 52, 26, 9f, Dim, true);
        search = new TextBox {
            Bounds = new Rectangle(74, 47, 214, 26), BackColor = PanelInk, ForeColor = Paper,
            MaxLength = 150, BorderStyle = BorderStyle.FixedSingle, PlaceholderText = "Артист или название (Ctrl+F)",
            AccessibleName = "Поиск по артисту или названию"
        };
        bookmarksOnly = new CheckBox {
            Bounds = new Rectangle(300, 42, 108, 32), Text = "Закладки", Cursor = Cursors.Hand
        };
        Controls.Add(search);
        Controls.Add(bookmarksOnly);
        bookmarkBtn = MakeButton(this, "В закладки", 414, 42, 144, 32, ToggleSelected, accent: false);

        listBox = new ListBox {
            Bounds = new Rectangle(18, 84, 540, 250),
            DisplayMember = nameof(HistoryEntry.Title),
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

        statusLabel = AddLabel(this, "", 18, 340, 540, 22, 8.5f, Dim);

        copyBtn = MakeButton(this, "Копировать", 18, 370, 114, 36, CopySelectedTitle, accent: false);
        copyLinkBtn = MakeButton(this, "Копировать ссылку", 138, 370, 164, 36, CopySelectedLink, accent: false);
        playBtn = MakeButton(this, "Включить (хост)", 308, 370, 148, 36, PlaySelected, accent: true);
        var closeBtn = MakeButton(this, "Закрыть", 462, 370, 96, 36, Close, accent: false);

        listBox.MouseDoubleClick += (_, e) => {
            if (e.Button == MouseButtons.Left && listBox.IndexFromPoint(e.Location) >= 0) ActivateSelected();
        };
        search.TextChanged += (_, _) => Reload();
        bookmarksOnly.CheckedChanged += (_, _) => Reload();
        refresh.Tick += (_, _) => RefreshEntries(false);
        VisibleChanged += (_, _) => refresh.Enabled = Visible;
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

    public void Reload() => RefreshEntries(true);

    internal static bool Matches(HistoryEntry entry, string query) =>
        entry.Artist.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        entry.Title.Contains(query, StringComparison.OrdinalIgnoreCase);

    private void RefreshEntries(bool resetStatus)
    {
        var source = bookmarksOnly.Checked ? radio.Bookmarks.Entries : radio.History;
        string query = search.Text.Trim();
        var next = new List<HistoryEntry>(source.Count);
        for (int i = source.Count - 1; i >= 0; --i) {
            if (Matches(source[i], query)) next.Add(source[i]);
        }
        bool changed = !entries.SequenceEqual(next);
        if (changed) {
            var previous = SelectedEntry;
            int oldIndex = listBox.SelectedIndex;
            int top = listBox.TopIndex;
            int selected = -1;
            if (previous != null) {
                selected = next.FindIndex(e => e.Id == previous.Id && e.Album == previous.Album && e.At == previous.At);
                if (selected < 0) selected = next.FindIndex(e => e.Id == previous.Id && e.Album == previous.Album);
            }
            listBox.BeginUpdate();
            try {
                listBox.Items.Clear();
                entries.Clear();
                entries.AddRange(next);
                listBox.Items.AddRange(next.ToArray());
                if (entries.Count > 0) {
                    listBox.SelectedIndex = selected >= 0 ? selected : Math.Clamp(oldIndex, 0, entries.Count - 1);
                    if (selected >= 0 && oldIndex >= 0) listBox.TopIndex = Math.Clamp(top + selected - oldIndex, 0, entries.Count - 1);
                }
            } finally {
                listBox.EndUpdate();
            }
        }
        if (bookmarkRevision != radio.Bookmarks.Revision) {
            bookmarkRevision = radio.Bookmarks.Revision;
            listBox.Invalidate();
            resetStatus = true;
        }
        string count = $"Треков: {entries.Count}/{source.Count}   ·   Закладок: {radio.Bookmarks.Count}/{SessionBookmarks.Capacity}";
        if (changed || resetStatus || countLabel.Text != count) {
            countLabel.Text = count;
            statusLabel.ForeColor = Dim;
            statusLabel.Text = entries.Count > 0 ? "Ctrl+B — закладка на этот запуск, без лайка   ·   Ctrl+C — копировать название"
                : source.Count > 0 ? "Ничего не найдено. Измените запрос или очистите поиск."
                : bookmarksOnly.Checked ? "Закладок нет. Снимите фильтр и выберите трек в истории."
                : "История пуста — треки появятся после начала эфира.";
        }
        UpdateButtons();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        bool repeated = (msg.LParam.ToInt64() & (1L << 30)) != 0;
        switch (keyData) {
            case Keys.Control | Keys.F:
                search.Focus();
                search.SelectAll();
                return true;
            case Keys.Control | Keys.B:
                if (!repeated) ToggleSelected();
                return true;
            case Keys.Control | Keys.C when listBox.Focused:
                CopySelectedTitle();
                return true;
            case Keys.Down or Keys.Enter when search.Focused:
                if (entries.Count > 0) listBox.Focus();
                return true;
            case Keys.Enter when listBox.Focused:
                if (!repeated) ActivateSelected();
                return true;
            case Keys.Escape when search.TextLength > 0:
                search.Clear();
                return true;
            default:
                return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    private void ActivateSelected()
    {
        if (radio.CanReplayHistory) PlaySelected();
        else {
            statusLabel.ForeColor = Dim;
            statusLabel.Text = "Для повтора нужен активный эфир ведущего. Для копирования нажмите Ctrl+C.";
        }
    }

    internal void ToggleSelected()
    {
        if (SelectedEntry is not { } item || !Track.Ids(item.Id, item.Album)) return;
        bool full = radio.Bookmarks.Count == SessionBookmarks.Capacity;
        bool added = radio.Bookmarks.Toggle(item);
        Reload();
        statusLabel.ForeColor = Accent;
        statusLabel.Text = !added ? "Закладка снята."
            : full ? "Трек добавлен. Самая старая закладка удалена."
            : "Добавлено в закладки до выхода из программы. Лайк не поставлен.";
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
        playBtn.Enabled = validLink && radio.CanReplayHistory;
        bookmarkBtn.Enabled = validLink;
        bookmarkBtn.Text = item != null && radio.Bookmarks.Contains(item.Id, item.Album) ? "Снять закладку" : "В закладки";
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
        if (SelectedEntry is not { } item) return;
        bool sent = radio.CanReplayHistory && Track.Ids(item.Id, item.Album) && radio.PlayHistoryEntry(item);
        statusLabel.ForeColor = sent ? Accent : Dim;
        statusLabel.Text = sent ? "Отправлено в плеер: " + FormatTitle(item) : "Не удалось отправить трек в плеер.";
        UpdateButtons();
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
        int gap = (int)Math.Round(20 * scale);
        Rectangle timeRect = new(e.Bounds.X + pad, e.Bounds.Y, timeW, e.Bounds.Height);
        Rectangle textRect = new(timeRect.Right + gap, e.Bounds.Y, Math.Max(40, e.Bounds.Width - pad * 2 - timeW - gap), e.Bounds.Height);

        TextRenderer.DrawText(e.Graphics, item.At.ToLocalTime().ToString("HH:mm:ss"), timeFont, timeRect, Dim,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        if (radio.Bookmarks.Contains(item.Id, item.Album)) {
            var marker = new Rectangle(timeRect.Right, e.Bounds.Y, gap, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, "★", titleFont, marker, Accent,
                TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
        if (listBox.Focused) e.DrawFocusRectangle();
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
            refresh.Dispose();
            timeFont.Dispose();
            titleFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
