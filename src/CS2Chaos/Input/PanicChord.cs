using CS2Chaos.Binds;

namespace CS2Chaos.Input;

/// <summary>Emergency chord, e.g. "Ctrl+Alt+End": required modifiers plus a trigger key.</summary>
public sealed record PanicChord(bool Ctrl, bool Alt, bool Shift, InputKey Key)
{
    public static PanicChord Parse(string s)
    {
        var parts = s.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) throw new FormatException("Empty panic chord.");

        bool ctrl = false, alt = false, shift = false;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl": ctrl = true; break;
                case "alt": alt = true; break;
                case "shift": shift = true; break;
                default: throw new FormatException($"Unknown modifier '{parts[i]}' in panic chord '{s}'.");
            }
        }

        var key = KeyNames.FromCs2(parts[^1])
            ?? throw new FormatException($"Unknown key '{parts[^1]}' in panic chord '{s}'.");
        return new PanicChord(ctrl, alt, shift, key);
    }
}
