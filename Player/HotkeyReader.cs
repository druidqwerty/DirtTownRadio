using System;
using System.Collections.Generic;

namespace DirtRadio;

internal sealed class HotkeyReader
{
    private readonly Dictionary<HotkeyAction, HotkeyBinding> snapshot = new();
    private readonly bool[] previous = new bool[256];
    private bool initialized, holding;

    public void Reset()
    {
        initialized = holding = false;
        snapshot.Clear();
        Array.Clear(previous);
    }

    public (HotkeyAction? Pressed, bool HoldDuck) Poll(bool active,
        Dictionary<HotkeyAction, HotkeyBinding> bindings, Func<int, bool> isDown)
    {
        if (!active) {
            if (initialized) Reset();
            return default;
        }

        // Prime on activation and on edits (including edits to the same dictionary).
        bool prime = !initialized || !SameBindings(bindings);
        if (prime) {
            snapshot.Clear();
            foreach (var pair in bindings) snapshot.Add(pair.Key, pair.Value);
            initialized = true;
            holding = false;
        }

        bool ctrl = isDown(0x11), alt = isDown(0x12), shift = isDown(0x10);
        Span<bool> current = stackalloc bool[256];
        current.Clear();
        Span<bool> sampled = stackalloc bool[256];
        sampled.Clear();
        HotkeyAction? pressed = null;
        bool hold = false;
        foreach (var (action, binding) in bindings) {
            if (binding.IsEmpty || !binding.IsSafeForGame() || !Enum.IsDefined(action)) continue;
            int vk = binding.VirtualKey;
            if (!sampled[vk]) {
                current[vk] = isDown(vk);
                sampled[vk] = true;
            }
            if (prime || !current[vk] || ctrl != binding.Ctrl || alt != binding.Alt || shift != binding.Shift) continue;
            // Changing modifiers alone must not start a hold or toggle another action.
            if (action == HotkeyAction.HoldDuck) hold = holding || !previous[vk];
            else if (!previous[vk]) pressed = action;
        }
        current.CopyTo(previous);
        holding = hold;
        return (pressed, hold);
    }

    private bool SameBindings(Dictionary<HotkeyAction, HotkeyBinding> bindings)
    {
        if (snapshot.Count != bindings.Count) return false;
        foreach (var (action, binding) in bindings)
            if (!snapshot.TryGetValue(action, out var old) || old != binding) return false;
        return true;
    }
}
