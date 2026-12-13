using System.Text.Json;

namespace CS2Chaos.Core;

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    public static AppSettings Load(string path)
    {
        if (!File.Exists(path)) return new AppSettings();
        try
        {
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options);
            if (s is null) throw new JsonException("null settings");
            return s;
        }
        catch (JsonException)
        {
            File.Move(path, path + ".bad", overwrite: true);
            return new AppSettings();
        }
    }

    public static void Save(string path, AppSettings s)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, JsonSerializer.Serialize(s, Options));
    }
}
