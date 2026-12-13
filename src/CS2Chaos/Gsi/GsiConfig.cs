using System.Globalization;

namespace CS2Chaos.Gsi;

public static class GsiConfig
{
    public const string FileName = "gamestate_integration_cs2chaos.cfg";

    public static string Render(int port)
    {
        var p = port.ToString(CultureInfo.InvariantCulture);
        return "\"CS2 Chaos\"\r\n{\r\n" +
               $"\t\"uri\" \"http://127.0.0.1:{p}/gsi\"\r\n" +
               "\t\"timeout\" \"1.0\"\r\n" +
               "\t\"buffer\" \"0.0\"\r\n" +
               "\t\"throttle\" \"0.05\"\r\n" +
               "\t\"heartbeat\" \"5.0\"\r\n" +
               "\t\"data\"\r\n\t{\r\n" +
               "\t\t\"provider\" \"1\"\r\n" +
               "\t\t\"map\" \"1\"\r\n" +
               "\t\t\"round\" \"1\"\r\n" +
               "\t\t\"player_id\" \"1\"\r\n" +
               "\t\t\"player_state\" \"1\"\r\n" +
               "\t\t\"player_weapons\" \"1\"\r\n" +
               "\t}\r\n}\r\n";
    }

    /// <summary>Writes the cfg into &lt;dir&gt;\game\csgo\cfg; never creates folders. Returns the full path.</summary>
    public static string Install(string cs2InstallDir, int port)
    {
        var cfgDir = Path.Combine(cs2InstallDir, "game", "csgo", "cfg");
        if (!Directory.Exists(cfgDir))
            throw new DirectoryNotFoundException($"CS2 cfg folder not found: {cfgDir}");
        var path = Path.Combine(cfgDir, FileName);
        File.WriteAllText(path, Render(port));
        return path;
    }
}
