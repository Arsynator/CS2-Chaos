namespace CS2Chaos.Console;

public static class ConsoleSetup
{
    public const string Folder = "cs2chaos";
    public const string File = "cmd.cfg";

    /// <summary>The line the streamer pastes into CS2's console once.</summary>
    public static string ConsoleLine(string keyName) => $"bind {keyName} \"exec cs2chaos/cmd\"";

    /// <summary>
    /// Creates (or empties) <c>game\csgo\cfg\cs2chaos\cmd.cfg</c> under the CS2 install dir and returns the
    /// <c>game\csgo\cfg</c> directory (the <c>cfgDir</c> that <see cref="GameConsole"/> takes).
    /// Throws <see cref="DirectoryNotFoundException"/> if <c>game\csgo\cfg</c> does not exist; nothing is created then.
    /// </summary>
    public static string Install(string cs2InstallDir)
    {
        var cfg = Path.Combine(cs2InstallDir, "game", "csgo", "cfg");
        if (!Directory.Exists(cfg)) throw new DirectoryNotFoundException($"CS2 cfg folder not found: {cfg}");
        var folder = Path.Combine(cfg, Folder);
        Directory.CreateDirectory(folder);
        System.IO.File.WriteAllBytes(Path.Combine(folder, File), Array.Empty<byte>());
        return cfg;
    }
}
