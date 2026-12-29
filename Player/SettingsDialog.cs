using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace DirtRadio;

internal sealed class SettingsDialog : Form
{
    private static readonly Color Coal = Color.FromArgb(25, 29, 32);
    private static readonly Color PanelInk = Color.FromArgb(39, 45, 49);
    private static readonly Color SurfaceAlt = Color.FromArgb(31, 36, 40);
    private static readonly Color Accent = Color.FromArgb(255, 192, 63);
    private static readonly Color Dim = Color.FromArgb(188, 199, 205);
    private static readonly Color Paper = Color.FromArgb(244, 246, 245);
    private static readonly Color ErrRed = Color.FromArgb(235, 96, 96);
    private static readonly Color RowSelect = Color.FromArgb(56, 65, 72);

    private static readonly HotkeyAction[] AllActions = [
        HotkeyAction.VolumeUp,
        HotkeyAction.VolumeDown,
        HotkeyAction.Mute,
        HotkeyAction.Duck,
        HotkeyAction.HoldDuck,
        HotkeyAction.NowPlaying,
        HotkeyAction.Bookmark,
        HotkeyAction.Next,
        HotkeyAction.Previous,
        HotkeyAction.Pause,
        HotkeyAction.Like,
        HotkeyAction.Resync
    ];

    private readonly RadioSettings working;
    private readonly Action<RadioSettings>? onPreviewOsd;
    private readonly CheckBox osdEnabled, osdHideTitles, softFadeCheck, unfocusMuteCheck;
    private readonly NumericUpDown durationNum, duckNum;
    private readonly TrackBar opacityTrack;
    private readonly Label opacityValue, captureStatus;
    private readonly ListBox hotkeyList;
    private readonly Button previewBtn, assignBtn, clearBtn, resetBtn, saveBtn, cancelBtn;
    private readonly Font itemFont = new("Segoe UI", 9f, FontStyle.Regular);
    private readonly Font bindFont = new("Segoe UI", 9f, FontStyle.Bold);
    private HotkeyAction? capturingAction;

    public RadioSettings Result => working;

    public SettingsDialog(RadioSettings current, Action<RadioSettings>? onPreviewOsd = null)
    {
        working = current.Clone();
        this.onPreviewOsd = onPreviewOsd;

        Text = "Настройки — Dirt Town Radio";
        SuspendLayout();
        ClientSize = new Size(560, 658);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        KeyPreview = true;
        BackColor = Coal;
        ForeColor = Paper;
        Font = new Font("Segoe UI", 9.5f);

        AddLabel(this, "НАСТРОЙКИ ПУЛЬТА", 18, 14, 524, 26, 12f, Accent, true);

        // Section 1: OSD
        var osdPanel = new Panel { BackColor = PanelInk, Bounds = new Rectangle(18, 48, 524, 170) };
        Controls.Add(osdPanel);
        AddLabel(osdPanel, "УВЕДОМЛЕНИЯ ПОВЕРХ ИГРЫ (OSD)", 14, 10, 300, 20, 8.5f, Accent, true);
        osdEnabled = new CheckBox {
            Text = "Уведомления поверх игры",
            Checked = working.OsdEnabled,
            Bounds = new Rectangle(14, 36, 260, 24),
            ForeColor = Paper,
            BackColor = PanelInk,
            UseMnemonic = false
        };
        osdPanel.Controls.Add(osdEnabled);

        previewBtn = MakeButton(osdPanel, "Проверить уведомление", 316, 32, 194, 30, () => {
            SyncToWorking();
            this.onPreviewOsd?.Invoke(working.Clone());
        }, accent: false);

        AddLabel(osdPanel, "Угол экрана:", 14, 70, 118, 24, 9f, Dim);
        var corners = new[] {
            (OsdCorner.TopLeft, "↖", "Левый верхний"), (OsdCorner.TopRight, "↗", "Правый верхний"),
            (OsdCorner.BottomLeft, "↙", "Левый нижний"), (OsdCorner.BottomRight, "↘", "Правый нижний")
        };
        int x = 136;
        foreach (var (corner, arrow, name) in corners) {
            var choice = new RadioButton {
                Text = arrow, AccessibleName = name + " угол уведомлений", Appearance = Appearance.Button,
                Font = new Font("Segoe UI Symbol", 12f), FlatStyle = FlatStyle.Flat, BackColor = SurfaceAlt,
                Cursor = Cursors.Hand, Bounds = new Rectangle(x, 67, 40, 30), TextAlign = ContentAlignment.MiddleCenter,
                Checked = working.OsdCorner == corner, ForeColor = working.OsdCorner == corner ? Coal : Paper
            };
            choice.FlatAppearance.BorderSize = 0;
            choice.FlatAppearance.CheckedBackColor = Accent;
            choice.CheckedChanged += (_, _) => {
                choice.ForeColor = choice.Checked ? Coal : Paper;
                if (choice.Checked) working.OsdCorner = corner;
            };
            osdPanel.Controls.Add(choice);
            x += 44;
        }

        AddLabel(osdPanel, "Длительность (с):", 318, 70, 126, 24, 9f, Dim);
        durationNum = new NumericUpDown {
            Minimum = 1.5m,
            Maximum = 8.0m,
            Increment = 0.5m,
            DecimalPlaces = 1,
            Value = Math.Clamp((decimal)working.OsdDurationSec, 1.5m, 8.0m),
            BackColor = SurfaceAlt,
            ForeColor = Paper,
            BorderStyle = BorderStyle.FixedSingle,
            Bounds = new Rectangle(448, 69, 62, 25),
            AccessibleName = "Длительность OSD в секундах"
        };
        osdPanel.Controls.Add(durationNum);

        AddLabel(osdPanel, "Прозрачность:", 14, 106, 118, 24, 9f, Dim);
        opacityTrack = new TrackBar {
            Minimum = 30,
            Maximum = 100,
            Value = Math.Clamp(working.OsdOpacityPercent, 30, 100),
            SmallChange = 5,
            LargeChange = 10,
            TickFrequency = 10,
            TickStyle = TickStyle.None,
            AutoSize = false,
            BackColor = PanelInk,
            Bounds = new Rectangle(136, 102, 308, 30),
            AccessibleName = "Прозрачность уведомлений OSD"
        };
        osdPanel.Controls.Add(opacityTrack);
        opacityValue = AddLabel(osdPanel, opacityTrack.Value + " %", 448, 106, 62, 24, 9.5f, Accent, true, ContentAlignment.MiddleRight);
        opacityTrack.ValueChanged += (_, _) => opacityValue.Text = opacityTrack.Value + " %";

        osdHideTitles = new CheckBox {
            Text = "Скрывать трек и исполнителя",
            AccessibleDescription = "Только в уведомлениях поверх игры",
            Checked = working.OsdHideTitles,
            Bounds = new Rectangle(14, 136, 496, 24),
            ForeColor = Paper,
            BackColor = PanelInk,
            UseMnemonic = false
        };
        osdPanel.Controls.Add(osdHideTitles);

        // Section 2: Audio
        var audioPanel = new Panel { BackColor = PanelInk, Bounds = new Rectangle(18, 226, 524, 112) };
        Controls.Add(audioPanel);
        AddLabel(audioPanel, "ЗВУК И ПОВЕДЕНИЕ", 14, 10, 280, 20, 8.5f, Accent, true);
        AddLabel(audioPanel, "Уровень приглушения (%):", 14, 38, 200, 24, 9f, Dim);
        duckNum = new NumericUpDown {
            Minimum = 5,
            Maximum = 50,
            Increment = 5,
            DecimalPlaces = 0,
            Value = Math.Clamp(working.DuckPercent, 5, 50),
            BackColor = SurfaceAlt,
            ForeColor = Paper,
            BorderStyle = BorderStyle.FixedSingle,
            Bounds = new Rectangle(220, 37, 68, 25),
            AccessibleName = "Уровень приглушения в процентах"
        };
        audioPanel.Controls.Add(duckNum);

        softFadeCheck = new CheckBox {
            Text = "Плавное нарастание при посадке",
            Checked = working.SoftFadeIn,
            Bounds = new Rectangle(14, 74, 244, 24),
            ForeColor = Paper,
            BackColor = PanelInk,
            UseMnemonic = false
        };
        audioPanel.Controls.Add(softFadeCheck);

        unfocusMuteCheck = new CheckBox {
            Text = "Приглушать при сворачивании игры",
            Checked = working.MuteWhenUnfocused,
            Bounds = new Rectangle(266, 74, 246, 24),
            ForeColor = Paper,
            BackColor = PanelInk,
            UseMnemonic = false
        };
        audioPanel.Controls.Add(unfocusMuteCheck);

        // Section 3: Hotkeys
        var keysPanel = new Panel { BackColor = PanelInk, Bounds = new Rectangle(18, 346, 524, 252) };
        Controls.Add(keysPanel);
        AddLabel(keysPanel, "ГОРЯЧИЕ КЛАВИШИ", 14, 10, 176, 20, 8.5f, Accent, true);
        captureStatus = AddLabel(keysPanel, "Выберите действие и нажмите «Назначить»", 196, 10, 314, 20, 8.5f, Dim, false, ContentAlignment.MiddleRight);

        hotkeyList = new ListBox {
            Bounds = new Rectangle(14, 34, 496, 136),
            BackColor = SurfaceAlt,
            ForeColor = Paper,
            BorderStyle = BorderStyle.FixedSingle,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 22,
            IntegralHeight = false,
            AccessibleName = "Список горячих клавиш"
        };
        foreach (var act in AllActions) hotkeyList.Items.Add(act);
        hotkeyList.SelectedIndex = 0;
        hotkeyList.DrawItem += DrawHotkeyItem;
        hotkeyList.DoubleClick += (_, _) => BeginCapture();
        keysPanel.Controls.Add(hotkeyList);

        assignBtn = MakeButton(keysPanel, "Назначить", 14, 176, 128, 30, BeginCapture, accent: false);
        clearBtn = MakeButton(keysPanel, "Очистить", 150, 176, 116, 30, ClearSelectedHotkey, accent: false);
        resetBtn = MakeButton(keysPanel, "Сбросить по умолчанию", 274, 176, 236, 30, ResetDefaultHotkeys, accent: false);

        AddLabel(keysPanel,
            "Опрос GetAsyncKeyState не перехватывает нажатие у игры — лучше использовать Ctrl+Shift, F-клавиши, Numpad или Media.",
            14, 212, 496, 32, 8.25f, Dim);

        // Footer
        cancelBtn = MakeButton(this, "Отмена", 278, 608, 126, 36, () => {
            DialogResult = DialogResult.Cancel;
            Close();
        }, accent: false);
        saveBtn = MakeButton(this, "Сохранить", 412, 608, 130, 36, () => {
            SyncToWorking();
            DialogResult = DialogResult.OK;
            Close();
        }, accent: true);

        AcceptButton = saveBtn;
        CancelButton = cancelBtn;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(true);
        UpdateListScale();
    }

    private void UpdateListScale()
    {
        double scale = Math.Max(1.0, DeviceDpi / 96.0);
        hotkeyList.ItemHeight = Math.Max(22, (int)Math.Round(22 * scale));
        hotkeyList.Invalidate();
    }

    protected override void OnShown(EventArgs e)
    {
        FitWorkingArea();
        base.OnShown(e);
    }

    private void FitWorkingArea()
    {
        // At 125–200% the fixed height can strand Save below the taskbar on a laptop.
        var work = Screen.FromControl(this).WorkingArea;
        int target = saveBtn.Bottom - AutoScrollPosition.Y + (int)Math.Ceiling(14 * DeviceDpi / 96d) + (Height - ClientSize.Height);
        if (target <= work.Height && !AutoScroll) return;
        AutoScroll = true;
        AutoScrollMargin = new Size(0, 8);
        int desiredWidth = (int)Math.Ceiling(560 * DeviceDpi / 96d) + SystemInformation.VerticalScrollBarWidth + (Width - ClientSize.Width);
        Size = new Size(Math.Min(desiredWidth, work.Width), Math.Min(target, work.Height));
        Location = new Point(Math.Clamp(Left, work.Left, Math.Max(work.Left, work.Right - Width)),
            Math.Clamp(Top, work.Top, Math.Max(work.Top, work.Bottom - Height)));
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
        if (Visible) BeginInvoke(new Action(() => { if (!IsDisposed) FitWorkingArea(); }));
    }

    internal static string ActionLabel(HotkeyAction action) => action switch {
        HotkeyAction.VolumeUp => "Громкость +",
        HotkeyAction.VolumeDown => "Громкость −",
        HotkeyAction.Mute => "Без звука",
        HotkeyAction.Duck => "Приглушить",
        HotkeyAction.HoldDuck => "Рация — приглушить при удержании",
        HotkeyAction.NowPlaying => "Что играет (карточка в игре)",
        HotkeyAction.Bookmark => "Закладка на трек",
        HotkeyAction.Next => "Следующий трек (хост)",
        HotkeyAction.Previous => "Предыдущий трек (хост)",
        HotkeyAction.Pause => "Пауза эфира (хост)",
        HotkeyAction.Like => "Нравится (лайк)",
        HotkeyAction.Resync => "Ресинхронизация (гость)",
        _ => action.ToString()
    };

    private void SyncToWorking()
    {
        working.OsdEnabled = osdEnabled.Checked;
        working.OsdHideTitles = osdHideTitles.Checked;
        working.OsdDurationSec = Math.Clamp((double)durationNum.Value, 1.5, 8.0);
        working.OsdOpacityPercent = Math.Clamp(opacityTrack.Value, 30, 100);
        working.DuckPercent = Math.Clamp((int)duckNum.Value, 5, 50);
        working.SoftFadeIn = softFadeCheck.Checked;
        working.MuteWhenUnfocused = unfocusMuteCheck.Checked;
    }

    private HotkeyAction? SelectedAction => hotkeyList.SelectedItem is HotkeyAction act ? act : null;

    private void BeginCapture()
    {
        if (SelectedAction is not { } action) return;
        capturingAction = action;
        captureStatus.ForeColor = Accent;
        captureStatus.Text = $"Нажмите комбинацию для «{ActionLabel(action)}» (Esc — отмена)…";
        hotkeyList.Focus();
    }

    private void CancelCapture(string? note = null, Color? color = null)
    {
        capturingAction = null;
        captureStatus.ForeColor = color ?? Dim;
        captureStatus.Text = note ?? "Выберите действие и нажмите «Назначить»";
    }

    private void ClearSelectedHotkey()
    {
        CancelCapture();
        if (SelectedAction is not { } action) return;
        working.Hotkeys[action] = default;
        hotkeyList.Invalidate();
        captureStatus.ForeColor = Dim;
        captureStatus.Text = $"Клавиша «{ActionLabel(action)}» очищена";
    }

    private void ResetDefaultHotkeys()
    {
        CancelCapture();
        working.Hotkeys = RadioSettings.DefaultHotkeys();
        hotkeyList.Invalidate();
        captureStatus.ForeColor = Accent;
        captureStatus.Text = "Горячие клавиши сброшены по умолчанию";
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (capturingAction is { } target) {
            bool ctrl = (keyData & Keys.Control) != 0;
            bool alt = (keyData & Keys.Alt) != 0;
            bool shift = (keyData & Keys.Shift) != 0;
            Keys code = keyData & Keys.KeyCode;

            if (code is Keys.None or Keys.ControlKey or Keys.ShiftKey or Keys.Menu
                or Keys.LControlKey or Keys.RControlKey or Keys.LShiftKey or Keys.RShiftKey
                or Keys.LMenu or Keys.RMenu or Keys.LWin or Keys.RWin) {
                return true;
            }
            if (code == Keys.Escape && !ctrl && !alt && !shift) {
                CancelCapture("Назначение отменено");
                return true;
            }

            var binding = new HotkeyBinding(ctrl, alt, shift, (int)code);
            if (!binding.IsSafeForGame()) {
                captureStatus.ForeColor = ErrRed;
                captureStatus.Text = "Небезопасно для игры: выберите Ctrl/Alt/Shift, F1–F12, Numpad или Media";
                return true;
            }

            foreach (var kv in working.Hotkeys.ToArray()) {
                if (kv.Key != target && kv.Value == binding) {
                    working.Hotkeys[kv.Key] = default;
                }
            }
            working.Hotkeys[target] = binding;
            hotkeyList.Invalidate();
            CancelCapture($"Назначено: {binding.Format()}", Accent);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void DrawHotkeyItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= hotkeyList.Items.Count) return;
        var action = (HotkeyAction)hotkeyList.Items[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using var bg = new SolidBrush(selected ? RowSelect : (e.Index % 2 == 0 ? SurfaceAlt : PanelInk));
        e.Graphics.FillRectangle(bg, e.Bounds);

        double scale = Math.Max(1.0, DeviceDpi / 96.0);
        int pad = (int)Math.Round(8 * scale);
        int rightW = (int)Math.Round(160 * scale);
        int gap = (int)Math.Round(10 * scale);
        int leftW = Math.Max(40, e.Bounds.Width - pad * 2 - rightW - gap);
        Rectangle leftRect = new(e.Bounds.X + pad, e.Bounds.Y, leftW, e.Bounds.Height);
        Rectangle rightRect = new(e.Bounds.Right - pad - rightW, e.Bounds.Y, rightW, e.Bounds.Height);
        var binding = working.GetHotkey(action);

        TextRenderer.DrawText(e.Graphics, ActionLabel(action), itemFont, leftRect, Paper,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(e.Graphics, binding.Format(), bindFont, rightRect, binding.IsEmpty ? Dim : Accent,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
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

    protected override void Dispose(bool disposing)
    {
        if (disposing) {
            itemFont.Dispose();
            bindFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
