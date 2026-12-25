using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace DirtRadio;

internal sealed class DiagnosticsDialog : Form
{
    private static readonly Color Coal = Color.FromArgb(25, 29, 32);
    private static readonly Color PanelInk = Color.FromArgb(39, 45, 49);
    private static readonly Color SurfaceAlt = Color.FromArgb(31, 36, 40);
    private static readonly Color Accent = Color.FromArgb(255, 192, 63);
    private static readonly Color Dim = Color.FromArgb(188, 199, 205);
    private static readonly Color Paper = Color.FromArgb(244, 246, 245);
    private static readonly Color OkGreen = Color.FromArgb(88, 214, 141);
    private static readonly Color OkBg = Color.FromArgb(26, 62, 43);
    private static readonly Color WarnBg = Color.FromArgb(72, 57, 25);
    private static readonly Color ErrRed = Color.FromArgb(235, 96, 96);
    private static readonly Color ErrBg = Color.FromArgb(76, 33, 35);
    private static readonly Color InfoGray = Color.FromArgb(164, 176, 184);
    private static readonly Color InfoBg = Color.FromArgb(49, 56, 61);
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    private sealed record CheckRow(Label Badge, Label Name, Label Detail);

    private readonly Radio radio;
    private readonly string folder;
    private readonly string appVersion;
    private readonly Label summaryLabel, hintLabel, saveStatus;
    private readonly TextBox logBox;
    private readonly CheckRow[] rows = new CheckRow[6];
    private DiagSnapshot snapshot;

    public DiagnosticsDialog(Radio radio, string folder, string appVersion)
    {
        this.radio = radio;
        this.folder = folder;
        this.appVersion = appVersion;

        Text = "Диагностика — Dirt Town Radio";
        SuspendLayout();
        ClientSize = new Size(640, 560);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Coal;
        ForeColor = Paper;
        Font = new Font("Segoe UI", 9.5f);

        AddLabel(this, "ДИАГНОСТИКА РАДИО", 18, 14, 330, 26, 12f, Accent, true);
        summaryLabel = AddLabel(this, "", 354, 14, 268, 26, 9f, Dim, true, ContentAlignment.MiddleRight);

        var checksPanel = new Panel { BackColor = PanelInk, Bounds = new Rectangle(18, 46, 604, 198) };
        Controls.Add(checksPanel);
        for (int i = 0; i < rows.Length; ++i) {
            int y = 8 + i * 31;
            var badge = AddLabel(checksPanel, "INFO", 12, y, 56, 24, 8.25f, InfoGray, true, ContentAlignment.MiddleCenter);
            badge.BackColor = InfoBg;
            var name = AddLabel(checksPanel, "", 76, y, 168, 24, 9f, Paper, true);
            var detail = AddLabel(checksPanel, "", 250, y, 342, 24, 8.75f, Dim);
            rows[i] = new CheckRow(badge, name, detail);
        }

        var hintPanel = new Panel { BackColor = PanelInk, Bounds = new Rectangle(18, 252, 604, 58) };
        Controls.Add(hintPanel);
        AddLabel(hintPanel, "ПОДСКАЗКА", 12, 6, 120, 18, 8.25f, Accent, true);
        hintLabel = AddLabel(hintPanel, "", 12, 24, 580, 30, 9f, Paper);

        AddLabel(this, "ЖУРНАЛ СОБЫТИЙ", 18, 318, 210, 20, 8.5f, Accent, true);
        saveStatus = AddLabel(this, "Без токенов, cookies и автоотправки", 234, 318, 388, 20, 8.25f, Dim, false, ContentAlignment.MiddleRight);

        logBox = new TextBox {
            Bounds = new Rectangle(18, 342, 604, 162),
            Multiline = true,
            ReadOnly = true,
            WordWrap = false,
            ScrollBars = ScrollBars.Both,
            BackColor = SurfaceAlt,
            ForeColor = Paper,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Consolas", 8.5f),
            AccessibleName = "Журнал событий радио"
        };
        Controls.Add(logBox);

        MakeButton(this, "Обновить", 18, 514, 120, 34, RefreshData, accent: false);
        MakeButton(this, "Сохранить отчёт…", 146, 514, 174, 34, SaveReport, accent: true);
        AddLabel(this, "Без токенов, cookies и автоотправки", 328, 514, 194, 34, 8.25f, Dim);
        var closeBtn = MakeButton(this, "Закрыть", 528, 514, 94, 34, Close, accent: false);

        CancelButton = closeBtn;
        snapshot = radio.GetDiagnostics();
        RefreshData();

        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(true);
    }

    public void RefreshData()
    {
        snapshot = radio.GetDiagnostics();
        summaryLabel.Text = snapshot.Summary;
        for (int i = 0; i < rows.Length; ++i) {
            if (i < snapshot.Checks.Count) {
                var check = snapshot.Checks[i];
                var (tag, fg, bg) = check.Level switch {
                    DiagLevel.Ok => ("OK", OkGreen, OkBg),
                    DiagLevel.Warn => ("WARN", Accent, WarnBg),
                    DiagLevel.Error => ("ERR", ErrRed, ErrBg),
                    _ => ("INFO", InfoGray, InfoBg)
                };
                rows[i].Badge.Visible = rows[i].Name.Visible = rows[i].Detail.Visible = true;
                rows[i].Badge.Text = tag;
                rows[i].Badge.ForeColor = fg;
                rows[i].Badge.BackColor = bg;
                rows[i].Name.Text = check.Name;
                rows[i].Detail.Text = check.Detail;
            } else {
                rows[i].Badge.Visible = rows[i].Name.Visible = rows[i].Detail.Visible = false;
            }
        }
        hintLabel.Text = string.IsNullOrWhiteSpace(snapshot.Hint) ? "Диагностика завершена." : snapshot.Hint;
        var recent = radio.Log.Recent(150);
        logBox.Text = recent.Count == 0 ? "(Журнал пока пуст)" : string.Join(Environment.NewLine, recent);
        logBox.SelectionStart = logBox.TextLength;
        logBox.ScrollToCaret();
    }

    private void SaveReport()
    {
        RefreshData();
        using var dialog = new SaveFileDialog {
            Title = "Сохранить безопасный отчёт диагностики",
            Filter = "Текстовый отчёт (*.txt)|*.txt",
            FileName = $"dirttown-radio-report-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try {
            string report = radio.Log.BuildSafeReport(snapshot, appVersion, folder);
            File.WriteAllText(dialog.FileName, report, Utf8NoBom);
            saveStatus.ForeColor = OkGreen;
            saveStatus.Text = "Отчёт сохранён: " + Path.GetFileName(dialog.FileName);
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            saveStatus.ForeColor = ErrRed;
            saveStatus.Text = "Не удалось сохранить отчёт: " + e.Message;
        }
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
        parent.Controls.Add(b);
        return b;
    }
}
