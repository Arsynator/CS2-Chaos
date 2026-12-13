using Microsoft.Win32;

namespace CS2Chaos.Binds;

public static class Cs2Paths
{
    private const string BindFileName = "cs2_user_keys_0_slot0.vcfg";
    private const string Cs2FolderName = "Counter-Strike Global Offensive";

    public static string? FindSteamPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            var p = key?.GetValue("SteamPath") as string;
            return string.IsNullOrWhiteSpace(p) ? null : p.Replace('/', Path.DirectorySeparatorChar);
        }
        catch { return null; }
    }

    /// <summary>Most recently written userdata/&lt;id&gt;/730/local/cfg/cs2_user_keys_0_slot0.vcfg.</summary>
    public static string? FindBindFile(string steamPath)
    {
        var userdata = Path.Combine(steamPath, "userdata");
        if (!Directory.Exists(userdata)) return null;
        return Directory.EnumerateDirectories(userdata)
            .Select(d => Path.Combine(d, "730", "local", "cfg", BindFileName))
            .Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    public static string? FindCs2InstallDir(string steamPath)
    {
        var libraries = new List<string> { steamPath };
        var vdf = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
        try
        {
            if (File.Exists(vdf))
            {
                var root = KeyValues.Parse(File.ReadAllText(vdf));
                var folders = root.Children.FirstOrDefault(n => n.Key.Equals("libraryfolders", StringComparison.OrdinalIgnoreCase));
                if (folders is not null)
                {
                    // Libraries that list app 730 first, then the rest.
                    foreach (var lib in folders.Children.Where(c => c.Value is null))
                    {
                        var path = lib.Children.FirstOrDefault(c => c.Key.Equals("path", StringComparison.OrdinalIgnoreCase))?.Value;
                        if (string.IsNullOrWhiteSpace(path)) continue;
                        var apps = lib.Children.FirstOrDefault(c => c.Key.Equals("apps", StringComparison.OrdinalIgnoreCase));
                        bool has730 = apps?.Children.Any(a => a.Key == "730") == true;
                        if (has730) libraries.Insert(0, path); else libraries.Add(path);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException) { }

        foreach (var lib in libraries)
        {
            var dir = Path.Combine(lib, "steamapps", "common", Cs2FolderName);
            if (Directory.Exists(dir)) return dir;
        }
        return null;
    }
}
