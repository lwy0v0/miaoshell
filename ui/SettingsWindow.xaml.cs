using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;

namespace MiaoShell;

public partial class SettingsWindow : Window
{
    private readonly Settings _settings;
    private bool _loading = true;

    public event Action<Settings>? SettingsSaved;

    public SettingsWindow(Settings settings)
    {
        InitializeComponent();
        _settings = settings;
        Loaded += (_, _) =>
        {
            RefreshUi();
            _loading = false;
        };
    }

    private void RefreshUi()
    {
        RbDark.IsChecked = _settings.Theme != "light";
        RbLight.IsChecked = _settings.Theme == "light";

        var shell = string.IsNullOrWhiteSpace(_settings.Shell) ? "powershell" : _settings.Shell;
        for (var i = 0; i < CbShell.Items.Count; i++)
        {
            if ((CbShell.Items[i] as System.Windows.Controls.ComboBoxItem)?.Content?.ToString() == shell)
            {
                CbShell.SelectedIndex = i;
                break;
            }
        }

        WtHint.Text = Launcher.WtAvailable
            ? "已检测到 Windows Terminal（wt.exe）。终端标签在 miaoshell 内运行。"
            : "未检测到 Windows Terminal（wt.exe）。";

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        var v = version == null ? "0.1.0" : $"{version.Major}.{version.Minor}.{version.Build}";
        FooterText.Text = $"miaoshell v{v} · Windows 专用";

        DataFileText.Text = Store.EntriesPath;
        ExePathText.Text = Environment.ProcessPath ?? "-";
        ShellScriptPath.Text = ShellIntegration.ScriptPath;
        ProfilePath.Text = ShellIntegration.ProfilePath;

        var installed = ShellIntegration.IsInstalled();
        ShellStatus.Text = installed ? "已安装" : "未安装";
        ShellStatus.Foreground = (System.Windows.Media.Brush)Application.Current.Resources[installed ? "Ok" : "Warn"];
        BtnInstall.Content = installed ? "重新安装集成" : "安装集成";
    }

    private void OnSettingChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _settings.Shell = (CbShell.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Content?.ToString() ?? "powershell";
        Store.SaveSettings(_settings);
        SettingsSaved?.Invoke(_settings);
    }

    private void OnThemeChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.Theme = RbLight.IsChecked == true ? "light" : "dark";
        Store.SaveSettings(_settings);
        ThemeManager.Apply(_settings.Theme);
        SettingsSaved?.Invoke(_settings);
    }

    private void OnInstallShell(object sender, RoutedEventArgs e)
    {
        var cli = ShellIntegration.CliExe();
        if (cli == null)
        {
            MessageBox.Show(this,
                "找不到 miaoshell.exe。它应该和界面程序放在同一目录；\n也可以在终端里直接执行 miaoshell init。",
                "miaoshell", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        try
        {
            var psi = new ProcessStartInfo(cli, "init")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEnd();
            var err = p.StandardError.ReadToEnd();
            p.WaitForExit();

            if (p.ExitCode == 0)
            {
                RefreshUi();
                MessageBox.Show(this, "Shell 集成已安装。\n重开一个 PowerShell 窗口（或 . $PROFILE）即可使用 ms。",
                    "miaoshell", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                MessageBox.Show(this, string.IsNullOrWhiteSpace(err) ? output : err,
                    "安装失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "miaoshell", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnRevealData(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Store.DataDir);
            Launcher.OpenFolder(Store.DataDir);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "miaoshell", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
