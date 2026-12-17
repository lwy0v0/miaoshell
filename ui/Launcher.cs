using System.Diagnostics;
using System.IO;
using System.Text;

namespace MiaoShell;

public static class Launcher
{
    private static string? FindInPath(string exeName)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim('"'), exeName);
                if (File.Exists(candidate)) return candidate;
            }
            catch
            {
                // 忽略非法路径
            }
        }
        return null;
    }

    public static bool WtAvailable => FindInPath("wt.exe") != null;

    private static string ShellExe(string shell) => shell switch
    {
        "pwsh" => "pwsh.exe",
        "cmd" => "cmd.exe",
        _ => "powershell.exe",
    };

    /// <summary>
    /// 生成交给 ConPTY 的命令行。目录 + 命令用 shell 的方式表达；
    /// PowerShell 走 -EncodedCommand，避免中文/引号转义问题。
    /// </summary>
    public static string BuildSessionCommand(string? shell, string? dir, string? command)
    {
        var sh = string.IsNullOrWhiteSpace(shell) ? "powershell" : shell.Trim().ToLowerInvariant();
        var d = (dir ?? "").Trim();
        var cmd = (command ?? "").Trim();

        if (d.Length == 0 && cmd.Length == 0)
        {
            return sh == "cmd" ? "cmd.exe" : $"{ShellExe(sh)} -NoLogo";
        }

        if (sh == "cmd")
        {
            var inner = d.Length > 0 ? $"cd /d \"{d}\"" : "";
            if (cmd.Length > 0) inner = inner.Length > 0 ? inner + " && " + cmd : cmd;
            return $"cmd.exe /K \"{inner}\"";
        }

        var script = new StringBuilder();
        if (d.Length > 0) script.Append($"Set-Location -LiteralPath '{d.Replace("'", "''")}'");
        if (cmd.Length > 0)
        {
            if (script.Length > 0) script.Append("; ");
            script.Append(cmd);
        }

        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script.ToString()));
        return $"{ShellExe(sh)} -NoLogo -NoExit -EncodedCommand {encoded}";
    }

    public static void OpenFolder(string dir)
    {
        var target = string.IsNullOrWhiteSpace(dir) ? "." : dir.Trim();
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{target}\"") { UseShellExecute = true });
    }
}
