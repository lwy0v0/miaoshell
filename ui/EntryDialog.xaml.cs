using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MiaoShell;

public partial class EntryDialog : Window
{
    private readonly Entry? _source;
    private readonly HashSet<string> _taken;

    public Entry? Result { get; private set; }

    public EntryDialog(Entry? existing, IEnumerable<string> takenNames)
    {
        InitializeComponent();

        _source = existing;
        _taken = new HashSet<string>(
            takenNames.Where(n => !string.Equals(n, existing?.Name, StringComparison.OrdinalIgnoreCase)),
            StringComparer.OrdinalIgnoreCase);

        if (existing != null)
        {
            Title = "编辑启动项";
            Header.Text = "编辑启动项";
            NameBox.Text = existing.Name;
            CategoryBox.Text = existing.Category;
            DirBox.Text = existing.Dir;
            CmdBox.Text = existing.Command;
            DescBox.Text = existing.Description;
            TagsBox.Text = string.Join(", ", existing.Tags);
            PinBox.IsChecked = existing.Pin;
            SelectShell(existing.Shell);
        }
        else
        {
            SelectShell("");
        }

        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
    }

    private void SelectShell(string shell)
    {
        var target = string.IsNullOrWhiteSpace(shell) ? "跟随全局设置" : shell.Trim().ToLowerInvariant();
        for (var i = 0; i < ShellBox.Items.Count; i++)
        {
            if ((ShellBox.Items[i] as ComboBoxItem)?.Content?.ToString() == target)
            {
                ShellBox.SelectedIndex = i;
                return;
            }
        }
        ShellBox.SelectedIndex = 0;
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "选择项目目录",
            Multiselect = false,
        };
        if (!string.IsNullOrWhiteSpace(DirBox.Text))
        {
            try { dlg.InitialDirectory = DirBox.Text; } catch { /* 忽略非法路径 */ }
        }
        if (dlg.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
        {
            DirBox.Text = dlg.FolderName;
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();

    private void OnSave(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;

        var name = NameBox.Text.Trim();
        if (name.Length == 0) { Fail("请填写名称"); return; }
        if (name.Any(char.IsWhiteSpace)) { Fail("名称不能包含空格"); return; }
        if (_taken.Contains(name)) { Fail($"名称已存在：{name}"); return; }

        var dir = DirBox.Text.Trim();
        if (dir.Length == 0) { Fail("请填写目录"); return; }

        var selectedShell = (ShellBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "";
        var shell = selectedShell == "跟随全局设置" ? "" : selectedShell;

        var entry = _source != null ? Clone(_source) : new Entry();
        entry.Name = name;
        entry.Dir = dir;
        entry.Command = CmdBox.Text.Trim();
        entry.Description = DescBox.Text.Trim();
        entry.Tags = TagsBox.Text
            .Split(new[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim())
            .Where(t => t.Length > 0)
            .ToList();
        entry.Shell = shell;
        entry.Category = CategoryBox.Text.Trim();
        entry.Pin = PinBox.IsChecked == true;

        Result = entry;
        DialogResult = true;
    }

    private void Fail(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private static Entry Clone(Entry e) => new()
    {
        Id = e.Id,
        Name = e.Name,
        Dir = e.Dir,
        Command = e.Command,
        Description = e.Description,
        Tags = new List<string>(e.Tags),
        Shell = e.Shell,
        Category = e.Category,
        Pin = e.Pin,
        UseCount = e.UseCount,
        LastUsedAt = e.LastUsedAt,
        CreatedAt = e.CreatedAt,
        UpdatedAt = e.UpdatedAt,
    };
}
