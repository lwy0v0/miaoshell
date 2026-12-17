using System.IO;
using System.Text.Json;

namespace MiaoShell;

public static class Store
{
    public static string DataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "miaoshell");

    public static string EntriesPath => Path.Combine(DataDir, "entries.json");

    public static string SettingsPath => Path.Combine(DataDir, "settings.json");

    public static List<Entry> LoadEntries()
    {
        try
        {
            if (!File.Exists(EntriesPath)) return new List<Entry>();
            var text = File.ReadAllText(EntriesPath);
            return JsonSerializer.Deserialize<List<Entry>>(text, Json.Options) ?? new List<Entry>();
        }
        catch
        {
            return new List<Entry>();
        }
    }

    public static void SaveEntries(List<Entry> entries)
    {
        Directory.CreateDirectory(DataDir);
        var tmp = EntriesPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(entries, Json.Options));
        File.Move(tmp, EntriesPath, true);
    }

    public static Settings LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new Settings();
            var text = File.ReadAllText(SettingsPath);
            return JsonSerializer.Deserialize<Settings>(text, Json.Options) ?? new Settings();
        }
        catch
        {
            return new Settings();
        }
    }

    public static void SaveSettings(Settings settings)
    {
        Directory.CreateDirectory(DataDir);
        var tmp = SettingsPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Json.Options));
        File.Move(tmp, SettingsPath, true);
    }

    public static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}
