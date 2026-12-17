using System.Text.Json.Serialization;
using System.Text.Json;

namespace MiaoShell;

public sealed class Entry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Dir { get; set; } = "";
    public string Command { get; set; } = "";
    public string Description { get; set; } = "";
    public List<string> Tags { get; set; } = new();
    public string Shell { get; set; } = "";
    public string Category { get; set; } = "";
    public bool Pin { get; set; }
    public uint UseCount { get; set; }
    public long LastUsedAt { get; set; }
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
}

public sealed class Settings
{
    public string LaunchMode { get; set; } = "tab";
    public string Shell { get; set; } = "powershell";
    public string Theme { get; set; } = "dark";
    public bool UseWindowsTerminal { get; set; } = true;
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };
}
