using System.IO;
using System.Windows;

namespace MiaoShell;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            Report(args.Exception);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) Report(ex);
        };

        base.OnStartup(e);

        var settings = Store.LoadSettings();
        ThemeManager.Apply(settings.Theme);
    }

    /// <summary>把异常写进日志（%APPDATA%\miaoshell\error.log，失败则退到程序目录）。</summary>
    public static void LogError(Exception ex)
    {
        var text = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n";
        string[] targets =
        {
            Path.Combine(Store.DataDir, "error.log"),
            Path.Combine(AppContext.BaseDirectory, "error.log"),
        };

        foreach (var path in targets)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text);
                return;
            }
            catch
            {
                // 换下一个位置
            }
        }
    }

    /// <summary>页面顶部截断的异常描述，避免弹一屏堆栈。</summary>
    public static string Describe(Exception ex)
    {
        var first = ex.GetType().Name + "：" + ex.Message;
        return first.Length > 600 ? first[..600] + "…" : first;
    }

    private static void Report(Exception ex)
    {
        LogError(ex);
        try
        {
            MessageBox.Show(Describe(ex), "miaoshell 出错", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch
        {
            // 忽略
        }
    }
}
