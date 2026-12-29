using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace DirtRadio;

internal static class HotkeyChecks
{
    public static void Run(Action<bool, string> check, bool headless)
    {
        var settings = new RadioSettings();
        var bindings = settings.Hotkeys;
        var space = new HotkeyBinding(true, false, true, 0x20);
        var info = new HotkeyBinding(true, false, true, 'I');
        var bookmark = new HotkeyBinding(true, false, true, 'B');
        check(!settings.OsdHideTitles && bindings[HotkeyAction.HoldDuck] == space &&
            bindings[HotkeyAction.NowPlaying] == info && bindings[HotkeyAction.Bookmark] == bookmark,
            "Предустановки рации, карточки, закладки и OSD");
        check(bindings.Count == Enum.GetValues<HotkeyAction>().Length &&
            bindings.Values.Distinct().Count() == bindings.Count &&
            bindings.Values.All(b => !b.IsEmpty && b.IsSafeForGame()), "Все сочетания уникальны и безопасны");

        var reader = new HotkeyReader();
        var down = new HashSet<int> { 0x11, 0x10, 0x20, 'I' };
        (HotkeyAction? Pressed, bool HoldDuck) Poll() => reader.Poll(true, bindings, down.Contains);
        check(reader.Poll(false, bindings, _ => throw new InvalidOperationException()) == (null, false),
            "В фоне клавиатура не опрашивается");
        check(Poll() == (null, false) && Poll() == (null, false), "Зажатые при входе клавиши подавлены");
        down.Remove('I');
        down.Remove(0x20);
        Poll();
        down.Add(0x20);
        check(Poll() == (null, true) && Poll() == (null, true), "Рация действует непрерывно без переключения");
        down.Add('I');
        check(Poll() == (HotkeyAction.NowPlaying, true) && Poll() == (null, true), "Карточка один раз при удержании рации");
        down.Remove(0x10);
        check(!Poll().HoldDuck, "Отпускание модификатора снимает рацию");
        down.Add(0x10);
        check(!Poll().HoldDuck, "Возврат модификатора без нового нажатия не включает рацию");
        down.Remove(0x20);
        Poll();
        down.Add(0x20);
        check(Poll().HoldDuck && !reader.Poll(false, bindings, down.Contains).HoldDuck && !Poll().HoldDuck,
            "Потеря и возврат фокуса снимают рацию");
        down.Remove(0x20);
        Poll();
        down.Add(0x20);
        check(Poll().HoldDuck, "Новое нажатие после возврата фокуса");
        bindings[HotkeyAction.HoldDuck] = new(true, false, true, 'H');
        down.Add('H');
        check(!Poll().HoldDuck && !Poll().HoldDuck, "Переназначение в том же словаре сбрасывает удержание");
        down.Remove('H');
        Poll();
        down.Add('H');
        check(Poll().HoldDuck, "Новое сочетание рации");
        down.Remove('H');
        check(!Poll().HoldDuck, "Отпускание основной клавиши снимает рацию");
        down.Add('M');
        check(Poll() == (HotkeyAction.Duck, false) && Poll() == (null, false), "Обычное приглушение по фронту");
        down.Remove(0x10);
        check(Poll().Pressed == null, "Переход с Ctrl+Shift+M на Ctrl+M не вызывает Mute");
        down.Add(0x10);
        down.Add('B');
        check(Poll().Pressed == HotkeyAction.Bookmark && Poll().Pressed == null, "Закладка один раз");
        reader.Reset();
        check(Poll() == (null, false), "Сброс не запускает зажатые действия");

        string folder = Directory.CreateTempSubdirectory("DirtRadioHotkeys-").FullName;
        try {
            File.WriteAllText(Path.Combine(folder, "settings.json"),
                """{"Hotkeys":{"Like":{"Ctrl":true,"Shift":true,"VirtualKey":66},"Mute":{"VirtualKey":0}}}""");
            var migrated = RadioSettings.Load(folder);
            check(migrated.GetHotkey(HotkeyAction.Like) == bookmark && migrated.GetHotkey(HotkeyAction.Bookmark).IsEmpty &&
                migrated.GetHotkey(HotkeyAction.Mute).IsEmpty && migrated.GetHotkey(HotkeyAction.HoldDuck) == space &&
                migrated.GetHotkey(HotkeyAction.NowPlaying) == info && !migrated.OsdHideTitles,
                "Миграция сохраняет занятые и отключённые клавиши, добавляет свободные");
            migrated.OsdHideTitles = true;
            migrated.Hotkeys[HotkeyAction.HoldDuck] = default;
            RadioSettings.Save(folder, migrated);
            var saved = RadioSettings.Load(folder).Clone();
            check(saved.OsdHideTitles && saved.GetHotkey(HotkeyAction.HoldDuck).IsEmpty && saved.GetHotkey(HotkeyAction.Bookmark).IsEmpty,
                "Сохранение и копирование приватности OSD и снятых назначений");
        } finally {
            Directory.Delete(folder, true);
        }

        if (headless) return;
        using var dialog = new SettingsDialog(settings);
        var controls = dialog.Controls.OfType<Panel>().SelectMany(panel => panel.Controls.Cast<Control>()).ToArray();
        var list = controls.OfType<ListBox>().Single();
        check(Enum.GetValues<HotkeyAction>().All(action => list.Items.Contains(action) && SettingsDialog.ActionLabel(action) != action.ToString()),
            "Все действия доступны для переназначения");
        var privacy = controls.OfType<CheckBox>().Single(box => box.Text == "Скрывать трек и исполнителя");
        check(!privacy.Checked, "Названия в OSD видны по умолчанию");
        var corners = controls.OfType<RadioButton>().ToArray();
        check(corners.Length == 4 && corners.Single(c => c.Checked).Text == "↗", "Выбран правый верхний угол");
        corners.Single(c => c.Text == "↙").Checked = true;
        check(dialog.Result.OsdCorner == OsdCorner.BottomLeft && settings.OsdCorner == OsdCorner.TopRight,
            "Выбор угла сначала применяется только к черновику");
    }
}
