namespace CS2Chaos.Binds;

public static class KeyNames
{
    private static readonly Dictionary<string, InputKey> Table = Build();

    public static InputKey? FromCs2(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        return Table.TryGetValue(name.Trim(), out var k) ? k : null;
    }

    private static Dictionary<string, InputKey> Build()
    {
        var t = new Dictionary<string, InputKey>(StringComparer.OrdinalIgnoreCase);
        void K(string n, int sc) => t[n] = InputKey.Scan(sc);

        const string row1 = "qwertyuiop"; // 0x10..
        for (int i = 0; i < row1.Length; i++) K(row1[i].ToString(), 0x10 + i);
        const string row2 = "asdfghjkl"; // 0x1E..
        for (int i = 0; i < row2.Length; i++) K(row2[i].ToString(), 0x1E + i);
        const string row3 = "zxcvbnm"; // 0x2C..
        for (int i = 0; i < row3.Length; i++) K(row3[i].ToString(), 0x2C + i);

        for (int d = 1; d <= 9; d++) K(d.ToString(), 0x01 + d);
        K("0", 0x0B);

        for (int f = 1; f <= 10; f++) K("F" + f, 0x3A + f);
        K("F11", 0x57);
        K("F12", 0x58);
        int[] f13 = { 0x64, 0x65, 0x66, 0x67, 0x68, 0x69, 0x6A, 0x6B, 0x6C, 0x6D, 0x6E, 0x76 }; // F13..F24
        for (int i = 0; i < f13.Length; i++) K("F" + (13 + i), f13[i]);

        K("SPACE", 0x39); K("TAB", 0x0F); K("ENTER", 0x1C); K("ESCAPE", 0x01);
        K("BACKSPACE", 0x0E); K("CAPSLOCK", 0x3A);
        K("SHIFT", 0x2A); K("RSHIFT", 0x36);
        K("CTRL", 0x1D); K("RCTRL", 0xE01D);
        K("ALT", 0x38); K("RALT", 0xE038);
        K("INS", 0xE052); K("DEL", 0xE053); K("HOME", 0xE047); K("END", 0xE04F);
        K("PGUP", 0xE049); K("PGDN", 0xE051);
        K("UPARROW", 0xE048); K("DOWNARROW", 0xE050);
        K("LEFTARROW", 0xE04B); K("RIGHTARROW", 0xE04D);

        int[] kp = { 0x52, 0x4F, 0x50, 0x51, 0x4B, 0x4C, 0x4D, 0x47, 0x48, 0x49 }; // KP_0..KP_9
        for (int i = 0; i < kp.Length; i++) K("KP_" + i, kp[i]);
        K("KP_DEL", 0x53); K("KP_ENTER", 0xE01C); K("KP_PLUS", 0x4E);
        K("KP_MINUS", 0x4A); K("KP_MULTIPLY", 0x37); K("KP_SLASH", 0xE035);

        K("`", 0x29); K("-", 0x0C); K("=", 0x0D); K("[", 0x1A); K("]", 0x1B);
        K("\\", 0x2B); K(";", 0x27); K("'", 0x28); K(",", 0x33); K(".", 0x34); K("/", 0x35);

        for (int m = 1; m <= 5; m++) t["MOUSE" + m] = InputKey.Mouse(m);
        t["MWHEELUP"] = InputKey.WheelUp;
        t["MWHEELDOWN"] = InputKey.WheelDown;
        return t;
    }
}
