using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MiaoShell.Terminal;

namespace MiaoShell;

public partial class MainWindow : Window
{
    private List<Entry> _entries = new();
    private Settings _settings = new();
    private readonly List<TerminalTab> _tabs = new();
    private TerminalTab? _active;
    private DispatcherTimer? _toastTimer;
    private int _terminalCounter;

    private sealed class TerminalTab
    {
        public required ConPtySession Session { get; init; }
        public required TerminalView View { get; init; }
        public string Title { get; set; } = "终端";
        public bool Exited { get; set; }
    }

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _settings = Store.LoadSettings();
        _entries = Store.LoadEntries();
        ThemeManager.Apply(_settings.Theme);
        RefreshQuick();
        OpenTerminal("终端 1", Launcher.BuildSessionCommand(_settings.Shell, null, null));
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        foreach (var t in _tabs)
        {
            try { t.Session.Dispose(); } catch { }
        }
    }

    // ---------------- 终端 ----------------

    private void OnNewTerminal(object sender, RoutedEventArgs e)
    {
        _terminalCounter++;
        OpenTerminal($"终端 {_terminalCounter + 1}", Launcher.BuildSessionCommand(_settings.Shell, null, null));
    }

    private void OpenTerminal(string title, string commandLine)
    {
        ConPtySession session;
        try
        {
            session = new ConPtySession(commandLine,
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), 80, 24);
        }
        catch (Exception ex)
        {
            Error("无法启动终端：" + ex.Message);
            return;
        }

        var view = new TerminalView(session) { Visibility = Visibility.Collapsed };
        var tab = new TerminalTab { Session = session, View = view, Title = title };
        _tabs.Add(tab);
        TerminalHost.Children.Add(view);

        view.TitleChanged += t =>
        {
            if (string.IsNullOrWhiteSpace(t)) return;
            tab.Title = t;
            RefreshTabs();
            RefreshTerminalList();
        };
        view.Exited += () =>
        {
            tab.Exited = true;
            RefreshTabs();
            RefreshTerminalList();
        };

        SelectTerminal(tab);
    }

    private void SelectTerminal(TerminalTab tab)
    {
        _active = tab;
        foreach (var t in _tabs)
        {
            t.View.Visibility = ReferenceEquals(t, tab) ? Visibility.Visible : Visibility.Collapsed;
        }
        tab.View.InvalidateVisual();
        RefreshTabs();
        RefreshTerminalList();
        Dispatcher.BeginInvoke(() => Keyboard.Focus(tab.View), DispatcherPriority.Input);
    }

    private void CloseTerminal(TerminalTab tab)
    {
        try { tab.Session.Dispose(); } catch { }
        TerminalHost.Children.Remove(tab.View);
        var index = _tabs.IndexOf(tab);
        _tabs.Remove(tab);

        if (ReferenceEquals(_active, tab))
        {
            _active = null;
            if (_tabs.Count > 0)
            {
                SelectTerminal(_tabs[Math.Min(index, _tabs.Count - 1)]);
            }
            else
            {
                OpenTerminal("终端 1", Launcher.BuildSessionCommand(_settings.Shell, null, null));
            }
        }

        RefreshTabs();
        RefreshTerminalList();
    }

    private void RefreshTabs()
    {
        TabStrip.Children.Clear();
        var res = Application.Current.Resources;

        foreach (var tab in _tabs)
        {
            var active = ReferenceEquals(tab, _active);
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 4, 0) };

            var title = new Button
            {
                Content = string.IsNullOrWhiteSpace(tab.Title) ? "终端" : tab.Title,
                Style = (Style)res["TabBtn"],
                Background = active ? (Brush)res["Panel"] : Brushes.Transparent,
                Foreground = active ? (Brush)res["Text"] : (Brush)res["Muted"],
                MaxWidth = 190,
                ToolTip = tab.Title,
            };
            title.Click += (_, _) => SelectTerminal(tab);

            var close = new Button
            {
                Content = "✕",
                Style = (Style)res["GhostBtn"],
                Padding = new Thickness(4, 2, 4, 2),
                FontSize = 10,
                ToolTip = "关闭终端",
            };
            close.Click += (_, _) => CloseTerminal(tab);

            panel.Children.Add(title);
            panel.Children.Add(close);
            TabStrip.Children.Add(panel);
        }
    }

    private void RefreshTerminalList()
    {
        TerminalListPanel.Children.Clear();
        var res = Application.Current.Resources;

        for (var i = 0; i < _tabs.Count; i++)
        {
            var tab = _tabs[i];
            var active = ReferenceEquals(tab, _active);

            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 3), LastChildFill = true };

            var close = new Button
            {
                Content = "✕",
                Style = (Style)res["GhostBtn"],
                Padding = new Thickness(4, 1, 4, 1),
                FontSize = 10,
                ToolTip = "关闭终端",
            };
            close.Click += (_, _) => CloseTerminal(tab);
            DockPanel.SetDock(close, Dock.Right);
            row.Children.Add(close);

            var label = new Button
            {
                Content = $"{i + 1}. {tab.Title}{(tab.Exited ? "（已退出）" : "")}",
                Style = (Style)res["TabBtn"],
                Background = active ? (Brush)res["AccentSoft"] : Brushes.Transparent,
                Foreground = active ? (Brush)res["Text"] : (Brush)res["Muted"],
                HorizontalContentAlignment = HorizontalAlignment.Left,
                FontSize = 12,
            };
            label.Click += (_, _) => SelectTerminal(tab);
            row.Children.Add(label);

            TerminalListPanel.Children.Add(row);
        }
    }

    // ---------------- 右侧：快捷运行 ----------------

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        RefreshQuick();
    }

    private static bool Matches(Entry entry, string q) =>
        $"{entry.Name} {entry.Dir} {entry.Command} {entry.Description} {entry.Category} {string.Join(' ', entry.Tags)}"
            .ToLowerInvariant().Contains(q);

    private void RefreshQuick()
    {
        QuickPanel.Children.Clear();
        var res = Application.Current.Resources;
        var q = SearchBox.Text.Trim().ToLowerInvariant();

        var filtered = _entries.Where(e => q.Length == 0 || Matches(e, q)).ToList();

        if (filtered.Count == 0)
        {
            QuickPanel.Children.Add(new TextBlock
            {
                Text = _entries.Count == 0
                    ? "还没有启动项。点右上角的 ＋ 新建一个，或用终端里的 ms -Add 命令登记。"
                    : $"没有匹配「{SearchBox.Text.Trim()}」的启动项。",
                Foreground = (Brush)res["Muted"],
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(6, 8, 6, 0),
            });
            return;
        }

        var groups = filtered
            .GroupBy(e => string.IsNullOrWhiteSpace(e.Category) ? "未分类" : e.Category.Trim())
            .OrderBy(g => g.Key)

            .ToList();

        foreach (var group in groups)
        {
            QuickPanel.Children.Add(new TextBlock
            {
                Text = group.Key,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)res["Faint"],
                Margin = new Thickness(6, 8, 0, 5),
            });

            foreach (var entry in group.OrderByDescending(x => x.Pin).ThenBy(x => x.Name))
            {
                QuickPanel.Children.Add(BuildQuickRow(entry));
            }
        }
    }

    private UIElement BuildQuickRow(Entry entry)
    {
        var res = Application.Current.Resources;

        var border = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 8, 6, 8),
            Margin = new Thickness(0, 0, 0, 4),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
        };
        border.MouseEnter += (_, _) => border.Background = (Brush)res["Panel"];
        border.MouseLeave += (_, _) => border.Background = Brushes.Transparent;
        border.MouseLeftButtonUp += (_, _) => RunEntryInTab(entry);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var texts = new StackPanel();
        texts.Children.Add(new TextBlock
        {
            Text = (entry.Pin ? "★ " : "") + entry.Name,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)res["Text"],
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (!string.IsNullOrWhiteSpace(entry.Dir))
        {
            texts.Children.Add(new TextBlock
            {
                Text = entry.Dir,
                FontSize = 10.5,
                FontFamily = new FontFamily("Consolas"),
                Foreground = (Brush)res["Faint"],
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 1, 0, 0),
            });
        }
        grid.Children.Add(texts);

        var edit = new Button
        {
            Content = "✎",
            ToolTip = "编辑",
            Style = (Style)res["GhostBtn"],
            Padding = new Thickness(6, 2, 6, 2),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
        };
        edit.Click += (_, _) => OnEditEntry(entry);
        Grid.SetColumn(edit, 1);
        grid.Children.Add(edit);

        border.Child = grid;

        var menu = new ContextMenu();

        var miRun = new MenuItem { Header = "在新终端标签里运行" };
        miRun.Click += (_, _) => RunEntryInTab(entry);
        menu.Items.Add(miRun);

        var miPin = new MenuItem { Header = entry.Pin ? "取消置顶" : "置顶" };
        miPin.Click += (_, _) => TogglePin(entry);
        menu.Items.Add(miPin);

        var miOpen = new MenuItem { Header = "打开目录" };
        miOpen.Click += (_, _) => SafeOpenFolder(entry.Dir);
        menu.Items.Add(miOpen);

        menu.Items.Add(new Separator());

        var miEdit = new MenuItem { Header = "编辑…" };
        miEdit.Click += (_, _) => OnEditEntry(entry);
        menu.Items.Add(miEdit);

        var miDelete = new MenuItem { Header = "删除" };
        miDelete.Click += (_, _) => RemoveEntry(entry);
        menu.Items.Add(miDelete);

        border.ContextMenu = menu;
        return border;
    }

    private void RunEntryInTab(Entry entry)
    {
        var shell = string.IsNullOrWhiteSpace(entry.Shell) ? _settings.Shell : entry.Shell;
        var commandLine = Launcher.BuildSessionCommand(shell, entry.Dir, entry.Command);
        OpenTerminal(entry.Name, commandLine);

        entry.UseCount++;
        entry.LastUsedAt = Store.NowMs();
        SaveEntries();
    }

    private void TogglePin(Entry entry)
    {
        entry.Pin = !entry.Pin;
        entry.UpdatedAt = Store.NowMs();
        SaveEntries();
        RefreshQuick();
    }

    private void SafeOpenFolder(string dir)
    {
        try { Launcher.OpenFolder(dir); }
        catch (Exception ex) { Error(ex.Message); }
    }

    // ---------------- 启动项增删改 ----------------

    private void OnNewEntry(object sender, RoutedEventArgs e)
    {
        var dlg = new EntryDialog(null, _entries.Select(x => x.Name)) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result == null) return;
        ApplySaved(dlg.Result);
        ShowToast($"已添加「{dlg.Result.Name}」");
    }

    private void OnEditEntry(Entry entry)
    {
        var dlg = new EntryDialog(entry, _entries.Select(x => x.Name)) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result == null) return;
        ApplySaved(dlg.Result);
        ShowToast($"已保存「{dlg.Result.Name}」");
    }

    private void ApplySaved(Entry result)
    {
        var now = Store.NowMs();
        if (string.IsNullOrEmpty(result.Id))
        {
            result.Id = "u" + Guid.NewGuid().ToString("N")[..12];
            result.CreatedAt = now;
            _entries.Add(result);
        }
        else
        {
            var idx = _entries.FindIndex(x => x.Id == result.Id);
            if (idx >= 0) _entries[idx] = result;
            else _entries.Add(result);
        }
        result.UpdatedAt = now;

        if (!SaveEntries())
        {
            _entries.Remove(result);
            return;
        }
        RefreshQuick();
    }

    private bool SaveEntries()
    {
        try
        {
            Store.SaveEntries(_entries);
            return true;
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            Error("保存失败：" + App.Describe(ex) + "\n\n数据目录：\n" + Store.DataDir);
            return false;
        }
    }

    private void RemoveEntry(Entry entry)
    {
        var answer = MessageBox.Show(this, $"删除「{entry.Name}」？", "miaoshell",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        _entries.Remove(entry);
        SaveEntries();
        RefreshQuick();
        ShowToast($"已删除「{entry.Name}」");
    }

    // ---------------- 设置窗口 ----------------

    private void OnOpenSettings(object sender, RoutedEventArgs e)
    {
        var win = new SettingsWindow(_settings) { Owner = this };
        win.SettingsSaved += updated =>
        {
            _settings = updated;
            ThemeManager.Apply(_settings.Theme);
        };
        win.ShowDialog();
    }

    // ---------------- 提示 ----------------

    private void ShowToast(string message)
    {
        ToastText.Text = message;
        Toast.Visibility = Visibility.Visible;
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
        _toastTimer.Tick += (_, _) =>
        {
            Toast.Visibility = Visibility.Collapsed;
            _toastTimer?.Stop();
        };
        _toastTimer.Start();
    }

    private void Error(string message) =>
        MessageBox.Show(this, message, "miaoshell", MessageBoxButton.OK, MessageBoxImage.Error);
}
