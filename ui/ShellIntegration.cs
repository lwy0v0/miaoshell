using System.IO;

namespace MiaoShell;

public static class ShellIntegration
{
    public const string Marker = "# >>> miaoshell >>>";

    public static string ProfilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "WindowsPowerShell",
        "Microsoft.PowerShell_profile.ps1");

    public static string ScriptPath => Path.Combine(Store.DataDir, "shell", "ms.ps1");

    public static bool IsInstalled()
    {
        try
        {
            if (!File.Exists(ScriptPath) || !File.Exists(ProfilePath)) return false;
            return File.ReadAllText(ProfilePath).Contains(Marker);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>命令行程序（与界面放在同一目录）。</summary>
    public static string? CliExe()
    {
        var candidate = Path.Combine(AppContext.BaseDirectory, "miaoshell.exe");
        return File.Exists(candidate) ? candidate : null;
    }
}
