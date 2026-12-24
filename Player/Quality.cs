using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Automation;

namespace DirtRadio;

internal static class Quality
{
    private const string Manual = "Не удалось подтвердить качество. В Яндекс Музыке откройте «Настройки звука» → «Превосходное» (Sound settings → Superb) и проверьте выбор вручную.";
    private const string Confirmed = "Яндекс Музыка: выбрано качество «Превосходное» (Superb).";

    // One explicit request from a worker thread. Never activate a window or simulate user input.
    public static string SelectSuperb()
    {
        try
        {
            var window = PlayerWindow();
            if (window == null) return Manual;
            var settings = Find(window, "Настройки звука", "Sound settings", buttonOnly: true);
            if (settings == null || !settings.Current.IsEnabled) return Manual;

            var menu = Pattern<ExpandCollapsePattern>(settings, ExpandCollapsePattern.Pattern);
            if (menu?.Current.ExpandCollapseState != ExpandCollapseState.Expanded)
            {
                // Don't confuse a pre-existing item in the library with the newly opened menu.
                if (Option(window) != null) return Manual;
                if (menu?.Current.ExpandCollapseState == ExpandCollapseState.Collapsed) menu.Expand();
                else if (Pattern<InvokePattern>(settings, InvokePattern.Pattern) is { } open) open.Invoke();
                else return Manual;
            }

            var choice = WaitForOption(window, selected: false);
            if (choice == null) return Manual;
            if (IsSelected(choice)) return Confirmed;
            if (!choice.Current.IsEnabled) return Manual;

            if (Pattern<SelectionItemPattern>(choice, SelectionItemPattern.Pattern) is { } item)
                item.Select();
            else if (Pattern<TogglePattern>(choice, TogglePattern.Pattern) is { } toggle &&
                     toggle.Current.ToggleState == ToggleState.Off)
                toggle.Toggle();
            else if (choice.Current.ControlType is var kind &&
                     (kind == ControlType.Button || kind == ControlType.MenuItem || kind == ControlType.RadioButton) &&
                     Pattern<InvokePattern>(choice, InvokePattern.Pattern) is { } press) press.Invoke();
            else return Manual;

            // Electron may recreate or close the menu. A successful call alone isn't confirmation.
            return WaitForOption(window, selected: true) == null ? Manual : Confirmed;
        }
        catch (Exception) { return Manual; }
    }

    private static AutomationElement? PlayerWindow()
    {
        var candidates = Process.GetProcessesByName(YandexProcess.Name);
        try
        {
            AutomationElement? window = null;
            foreach (var process in candidates)
            {
                if (!YandexProcess.IsOfficial(process.Id)) continue;
                var hwnd = process.MainWindowHandle;
                if (hwnd == IntPtr.Zero) continue;
                var candidate = AutomationElement.FromHandle(hwnd);
                if (candidate.Current.ProcessId != process.Id || candidate.Current.IsOffscreen) continue;
                if (window != null) return null;
                window = candidate;
            }
            return window;
        }
        finally { foreach (var process in candidates) process.Dispose(); }
    }

    private static T? Pattern<T>(AutomationElement element, AutomationPattern id) where T : class =>
        element.TryGetCurrentPattern(id, out var value) ? value as T : null;

    private static bool IsSelected(AutomationElement choice) =>
        Pattern<SelectionItemPattern>(choice, SelectionItemPattern.Pattern)?.Current.IsSelected == true ||
        Pattern<TogglePattern>(choice, TogglePattern.Pattern)?.Current.ToggleState == ToggleState.On;

    private static AutomationElement? WaitForOption(AutomationElement window, bool selected)
    {
        var timer = Stopwatch.StartNew();
        do
        {
            var option = Option(window);
            if (option != null && (!selected || IsSelected(option))) return option;
            Thread.Sleep(100);
        } while (timer.ElapsedMilliseconds < 1500);
        return null;
    }

    private static AutomationElement? Option(AutomationElement window) =>
        Find(window, "Превосходное", "Superb", buttonOnly: false);

    private static AutomationElement? Find(AutomationElement window, string russian, string english, bool buttonOnly)
    {
        var names = new OrCondition(new PropertyCondition(AutomationElement.NameProperty, russian),
                                    new PropertyCondition(AutomationElement.NameProperty, english));
        AutomationElement? result = null;
        foreach (AutomationElement element in window.FindAll(TreeScope.Descendants, names))
        {
            var info = element.Current;
            if (info.IsOffscreen || !YandexProcess.IsOfficial(info.ProcessId)) continue;
            if (info.ControlType != ControlType.Button && (buttonOnly ||
                (info.ControlType != ControlType.RadioButton && info.ControlType != ControlType.CheckBox &&
                 info.ControlType != ControlType.MenuItem && info.ControlType != ControlType.ListItem))) continue;
            if (result != null) throw new InvalidOperationException("Ambiguous sound control");
            result = element;
        }
        return result;
    }
}
