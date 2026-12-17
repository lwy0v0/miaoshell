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

    private static void Report(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Store.DataDir);
            File.WriteAllText(
                Path.Combine(Store.DataDir, "error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n");
        }
        catch
        {
            // 写日志失败也不影响提示
        }

        try
        {
            MessageBox.Show(ex.ToString(), "miaoshell 出错", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch
        {
            // 忽略
        }
    }
}
