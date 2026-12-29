using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace DirtRadio;

internal static class BookmarkChecks
{
    public static void Run(Action<bool, string> check, bool headless)
    {
        var song = new HistoryEntry(DateTimeOffset.UnixEpoch, 1, 0, "Вечерний рейс", "Road Band");
        var repeat = song with { At = song.At.AddMinutes(4), Title = "Рейс" };
        var album = song with { Album = 2 };
        var marks = new SessionBookmarks();
        check(!marks.Toggle(song with { Id = 0 }) && marks.Count == 0, "Неверный ID отклоняется");
        check(marks.Toggle(song) && marks.Contains(1, 0), "Трек без альбома");
        check(marks.Toggle(album) && marks.Count == 2, "Альбом входит в ключ");
        check(!marks.Toggle(repeat) && !marks.Contains(1, 0) && marks.Contains(1, 2), "Повтор снимает ту же закладку");
        check(new SessionBookmarks().Count == 0, "Закладки не общие между запусками");
        for (ulong id = 2; id <= 20; ++id) marks.Toggle(song with { Id = id });
        check(marks.Count == 20 && marks.Contains(1, 2), "Двадцатая закладка не вытесняет первую");
        check(marks.Toggle(song) && marks.Count == 20 && !marks.Contains(1, 2) && marks.Contains(2, 0), "Вытеснение старейшей по порядку добавления");
        check(HistoryDialog.Matches(song, "РОЙС") == false && HistoryDialog.Matches(song, "РЕЙС") &&
            HistoryDialog.Matches(song, "bAnD"), "Поиск по названию и артисту без учёта регистра");
        if (headless) return;

        var radio = new Radio();
        var history = (List<HistoryEntry>)radio.History;
        history.AddRange(new[] { song, album, repeat });
        using var dialog = new HistoryDialog(radio);
        _ = dialog.Handle;
        foreach (Control child in dialog.Controls) _ = child.Handle;
        var list = dialog.Controls.OfType<ListBox>().Single();
        var filter = dialog.Controls.OfType<CheckBox>().Single();
        var search = dialog.Controls.OfType<TextBox>().Single();
        var play = dialog.Controls.OfType<Button>().Single(b => b.Text == "Включить (хост)");
        var bookmark = dialog.Controls.OfType<Button>().Single(b => b.Text == "В закладки");
        check(!dialog.Visible && !play.Enabled && bookmark.Enabled && Equals(list.SelectedItem, repeat), "Без активации: свежий трек, закладка доступна, повтор отключён");
        typeof(HistoryDialog).GetMethod("ActivateSelected", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(dialog, null);
        check(dialog.Controls.OfType<Label>().Any(l => l.Text.Contains("Для повтора нужен")), "Запрещённый повтор не подменяется копированием");
        list.SelectedIndex = 2;
        dialog.ToggleSelected();
        check(radio.Bookmarks.Contains(1, 0) && Equals(list.SelectedItem, song) && bookmark.Text == "Снять закладку", "Закладка не меняет выделение");
        history.Add(song with { Id = 3, Artist = "Другая группа" });
        dialog.Reload();
        check(list.SelectedIndex == 3 && Equals(list.SelectedItem, song), "Сохраняется именно выбранное прослушивание");
        search.Text = "  rOAd  ";
        check(list.Items.Count == 3 && Equals(list.SelectedItem, song), "Поиск игнорирует крайние пробелы");
        filter.Checked = true;
        history.Clear();
        radio.Bookmarks.Toggle(album);
        dialog.Reload();
        check(list.Items.Count == 2 && Equals(list.SelectedItem, song), "Закладки переживают очистку истории и обновление извне");
        dialog.ToggleSelected();
        check(list.Items.Count == 1 && Equals(list.SelectedItem, album), "После снятия выбирается соседний трек");
        search.Text = "Нет совпадений";
        check(list.Items.Count == 0 && !bookmark.Enabled && !play.Enabled, "Нет действий без результата");
        search.Clear();
        check(Equals(list.SelectedItem, album) && !dialog.Visible, "Сброс поиска без показа окна");
    }
}
