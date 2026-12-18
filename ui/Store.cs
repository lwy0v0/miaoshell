using System.IO;
using System.Text.Json;

namespace MiaoShell;

public static class Store
{
    private static string? _dataDir;

    /// <summary>
    /// 数据目录：优先 %APPDATA%\miaoshell；写不进去时退到程序同级的 miaoshell-data，
    /// 保证在受限环境（例如沙箱里启动）也能存下来。
    /// </summary>
    public static string DataDir => _dataDir ??= ResolveDataDir();

    private static string ResolveDataDir()
    {
        var candidates = new List<string>();

        try
        {
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(roaming)) candidates.Add(Path.Combine(roaming, "miaoshell"));
        }
        catch
        {
            // 忽略
        }

        try
        {
            candidates.Add(Path.Combine(AppContext.BaseDirectory, "miaoshell-data"));
        }
        catch
        {
            // 忽略
        }

        foreach (var dir in candidates)
        {
            if (IsWritable(dir)) return dir;
        }

        return candidates.Count > 0 ? candidates[0] : Path.Combine(AppContext.BaseDirectory, "miaoshell-data");
    }

    private static bool IsWritable(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, ".write-probe");
            File.WriteAllText(probe, "x");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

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
