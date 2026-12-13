using CS2Chaos.Binds;
using CS2Chaos.Input;

namespace CS2Chaos.Effects;

/// <summary>
/// A console "-action" (no key code) releases the action for every key, including one the streamer is still
/// physically holding. Handler for <c>GameConsole.RestoreLinesSent</c>: re-presses those keys afterwards.
/// </summary>
public static class HeldKeyRepress
{
    /// <summary>
    /// For each line "-x" (a single token), re-presses every keyboard key bound to "+x" that is physically held and
    /// not blocked by any effect, only while <paramref name="focused"/> (a throwing focus check counts as unfocused).
    /// Re-press = Up then untracked Down (<see cref="InputFilter.RepressIfHeldAndUnblocked"/>): the game never saw the
    /// key go up, so a lone Down would be an autorepeat that doesn't re-fire the + bind. The held/blocked check and the
    /// enqueue are atomic under the filter lock. Other lines are ignored.
    /// Mouse buttons (same purity rule) are re-pressed only with a <paramref name="mouse"/> source and
    /// <paramref name="bindOverridden"/> (key name → an active console owner changed its bind): held, not overridden,
    /// then <see cref="IInjector.RepressButton"/> (Up, tracked Down). Without either, mouse buttons are left alone.
    /// </summary>
    public static void OnRestoreLinesSent(IReadOnlyList<string> lines, BindMap binds, InputFilter filter, IInjector injector, Func<bool> focused,
        IPhysicalMouse? mouse = null, Func<string, bool>? bindOverridden = null)
    {
        var keys = new List<InputKey>();
        var buttons = new List<InputKey>();
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length < 2 || line[0] != '-' || line.Any(char.IsWhiteSpace) || line.Contains(';')) continue;
            var action = "+" + line[1..];
            if (!binds.KeyNamesByAction.TryGetValue(action, out var names)) continue;
            foreach (var name in names)
            {
                // Only keys whose whole bind is +/- actions: re-pressing "+duck; slot3" would re-run slot3.
                if (!binds.RawBindings.TryGetValue(name, out var rawBind) || !OnlyHoldActions(rawBind)) continue;
                if (KeyNames.FromCs2(name) is not { } k) continue;
                if (k.Kind == InputKind.Key && !keys.Contains(k) && filter.IsPhysicallyDown(k) && !filter.IsBlocked(k))
                    keys.Add(k);
                // Mouse: the bind file may still say "+x" while an active effect has the button unbound or swapped
                // (no_shoot, mouse_swap), so the console's own record decides; never re-press into such a block.
                else if (k.Kind == InputKind.MouseButton && mouse is not null && bindOverridden is not null
                         && !buttons.Contains(k) && !filter.IsBlocked(k) && !bindOverridden(name) && mouse.IsDown(k))
                    buttons.Add(k);
            }
        }
        if (keys.Count == 0 && buttons.Count == 0) return;

        bool isFocused;
        try { isFocused = focused(); }
        catch (Exception) { isFocused = false; }
        if (!isFocused) return;

        if (keys.Count > 0) filter.RepressIfHeldAndUnblocked(keys, injector); // re-checks held/blocked under the lock
        foreach (var b in buttons) injector.RepressButton(b, mouse!.IsDown);   // re-checks on the injector thread
    }

    /// <summary>True when every action of the raw bind starts with "+" or "-" (a press/release pair, safe to replay).</summary>
    private static bool OnlyHoldActions(string raw)
    {
        var actions = BindKeys.ActionsOf(raw);
        return actions.Count > 0 && actions.All(a => a[0] is '+' or '-');
    }
}
