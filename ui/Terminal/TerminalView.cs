using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace MiaoShell.Terminal;

/// <summary>
/// 把 VtScreen 画出来，并把键盘输入写回 ConPTY 的一个终端控件。
/// </summary>
public sealed class TerminalView : FrameworkElement
{
    private const double BaseFontSize = 13.5;

    private readonly VtScreen _screen = new(80, 24);
    private readonly ConPtySession _session;
    private readonly Typeface _typeface;
    private readonly Dictionary<uint, SolidColorBrush> _brushes = new();

    private double _cellW = 8;
    private double _cellH = 17;
    private int _cols = 80;
    private int _rows = 24;
    private int _scrollOffset;
    private bool _focused;

    public string Title { get; private set; } = "终端";
    public bool IsExited { get; private set; }

    public event Action? Exited;

    public TerminalView(ConPtySession session)
    {
        _session = session;
        _typeface = new Typeface(
            new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei Mono, Courier New"),
            FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        Focusable = true;
        ClipToBounds = true;

        MeasureMetrics();

        _session.OutputReceived += OnOutput;
        _session.Exited += OnSessionExited;
        _screen.Respond += text => _session.Write(text);
        _screen.TitleChanged += t =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                Title = t;
                TitleChanged?.Invoke(t);
            });
        };
    }

    public event Action<string>? TitleChanged;

    private void MeasureMetrics()
    {
        var dpi = 1.0;
        try { dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; } catch { }

        var ft = new FormattedText("M", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            _typeface, BaseFontSize, Brushes.White, dpi);
        _cellW = Math.Max(4, Math.Ceiling(ft.WidthIncludingTrailingWhitespace));
        _cellH = Math.Max(8, Math.Ceiling(ft.Height * 1.12));
    }

    // ---------------- 输入输出 ----------------

    private void OnOutput(string text)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _screen.Feed(text);
            InvalidateVisual();
        });
    }

    private void OnSessionExited()
    {
        Dispatcher.BeginInvoke(() =>
        {
            IsExited = true;
            Exited?.Invoke();
            InvalidateVisual();
        });
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);

        var cols = Math.Max(2, (int)(ActualWidth / _cellW));
        var rows = Math.Max(2, (int)(ActualHeight / _cellH));

        if (cols == _cols && rows == _rows) return;
        _cols = cols;
        _rows = rows;
        _screen.Resize(cols, rows);
        _session.Resize((short)cols, (short)rows);
        InvalidateVisual();
    }

    // ---------------- 绘制 ----------------

    private SolidColorBrush BrushFor(uint argb)
    {
        if (_brushes.TryGetValue(argb, out var brush)) return brush;
        var b = new SolidColorBrush(Color.FromArgb(
            (byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        b.Freeze();
        _brushes[argb] = b;
        return b;
    }

    private Color ColorFromResource(string key, Color fallback)
    {
        if (Application.Current?.TryFindResource(key) is SolidColorBrush b) return b.Color;
        return fallback;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        var bg = ColorFromResource("Bg", Color.FromRgb(0x0B, 0x0E, 0x13));
        var fg = ColorFromResource("Text", Color.FromRgb(0xE6, 0xEC, 0xF5));
        var bgBrush = new SolidColorBrush(bg);
        dc.DrawRectangle(bgBrush, null, new Rect(0, 0, w, h));

        var defaultFg = 0xFF000000u | ((uint)fg.R << 16) | ((uint)fg.G << 8) | fg.B;
        var defaultBg = 0xFF000000u | ((uint)bg.R << 16) | ((uint)bg.G << 8) | bg.B;

        var dpi = 1.0;
        try { dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; } catch { }

        var top = _screen.ViewTop(_scrollOffset, _rows);

        for (var r = 0; r < _rows; r++)
        {
            var lineIndex = top + r;
            if (lineIndex >= _screen.TotalLines) break;

            var line = _screen.GetLine(lineIndex);
            var y = r * _cellH;
            var cols = Math.Min(_cols, line.Length);

            // 1. 背景块
            var x = 0;
            while (x < cols)
            {
                var cell = line[x];
                var cellBg = EffectiveBg(cell, defaultBg);
                var runStart = x;
                while (x < cols && EffectiveBg(line[x], defaultBg) == cellBg) x++;

                if (cellBg != defaultBg)
                {
                    dc.DrawRectangle(BrushFor(cellBg), null,
                        new Rect(runStart * _cellW, y, (x - runStart) * _cellW, _cellH));
                }
            }

            // 2. 文本
            x = 0;
            while (x < cols)
            {
                var cell = line[x];
                var styleKey = StyleKey(cell, defaultFg, defaultBg);
                var runStart = x;
                while (x < cols && StyleKey(line[x], defaultFg, defaultBg) == styleKey) x++;

                var sb = new System.Text.StringBuilder(x - runStart);
                for (var i = runStart; i < x; i++)
                {
                    var ch = line[i].Ch;
                    if (ch != '\0') sb.Append(ch);
                }

                var text = sb.ToString();
                if (text.Trim().Length > 0)
                {
                    var color = EffectiveFg(cell, defaultFg, defaultBg);
                    var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        _typeface, BaseFontSize, BrushFor(color), dpi);
                    if (cell.Bold)
                        ft.SetFontWeight(FontWeights.Bold);
                    dc.DrawText(ft, new Point(runStart * _cellW, y));

                    if (cell.Underline)
                    {
                        dc.DrawRectangle(BrushFor(color), null,
                            new Rect(runStart * _cellW, y + _cellH - 2, (x - runStart) * _cellW, 1));
                    }
                }
            }
        }

        // 光标
        if (_scrollOffset == 0 && _screen.CursorVisible && !IsExited)
        {
            var cx = _screen.CursorX;
            var cy = _screen.CursorY;
            if (cy < _rows && cx < _cols)
            {
                var cursor = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255));
                dc.DrawRectangle(cursor, null, new Rect(cx * _cellW, cy * _cellH, _cellW, _cellH));
            }
        }

        // 滚动指示
        if (_scrollOffset > 0)
        {
            var indicator = new FormattedText(
                $"↑ 历史 {_scrollOffset}/{_screen.ScrollbackCount} 行（滚轮回到底部）",
                CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, 12,
                BrushFor(0xFFAAAAAAu), dpi);
            dc.DrawText(indicator, new Point(10, 6));
        }

        // 已退出提示
        if (IsExited)
        {
            var tip = new FormattedText("进程已退出", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                _typeface, 12, BrushFor(0xFFF14C4Cu), dpi);
            dc.DrawText(tip, new Point(w - tip.Width - 12, h - tip.Height - 8));
        }
    }

    private static uint EffectiveFg(TerminalCell cell, uint defaultFg, uint defaultBg)
    {
        var fg = cell.Fg == 0 ? defaultFg : cell.Fg;
        var bg = cell.Bg == 0 ? defaultBg : cell.Bg;
        return cell.Inverse ? bg : fg;
    }

    private static uint EffectiveBg(TerminalCell cell, uint defaultBg)
    {
        if (cell.Inverse) return cell.Fg == 0 ? 0xFFE6ECF5u : cell.Fg;
        return cell.Bg == 0 ? defaultBg : cell.Bg;
    }

    private static int StyleKey(TerminalCell cell, uint defaultFg, uint defaultBg) =>
        unchecked((int)(EffectiveFg(cell, defaultFg, defaultBg) ^ (cell.Bold ? 0x100000000u : 0) ^ (cell.Underline ? 0x200000000u : 0)));

    // ---------------- 输入 ----------------

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus();
        Keyboard.Focus(this);
        base.OnMouseDown(e);
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        _focused = true;
        base.OnGotKeyboardFocus(e);
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        _focused = false;
        base.OnLostKeyboardFocus(e);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        _scrollOffset = Math.Clamp(_scrollOffset + (e.Delta > 0 ? 3 : -3), 0, _screen.ScrollbackCount);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        if (!string.IsNullOrEmpty(e.Text))
        {
            _session.Write(e.Text.Replace("\r\n", "\r"));
            _scrollOffset = 0;
            InvalidateVisual();
        }
        e.Handled = true;
        base.OnTextInput(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        string? send = null;

        if (ctrl && e.Key == Key.V)
        {
            try
            {
                var text = Clipboard.GetText();
                if (!string.IsNullOrEmpty(text))
                {
                    _session.Write(text.Replace("\r\n", "\r").Replace("\n", "\r"));
                    _scrollOffset = 0;
                    InvalidateVisual();
                }
            }
            catch { /* 剪贴板被占用 */ }
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key is >= Key.A and <= Key.Z)
        {
            send = ((char)(e.Key - Key.A + 1)).ToString();
        }
        else
        {
            send = e.Key switch
            {
                Key.Enter => "\r",
                Key.Back => "\x7f",
                Key.Tab => shift ? "\x1b[Z" : "\t",
                Key.Escape => "\x1b",
                Key.Up => "\x1b[A",
                Key.Down => "\x1b[B",
                Key.Right => "\x1b[C",
                Key.Left => "\x1b[D",
                Key.Home => "\x1b[H",
                Key.End => "\x1b[F",
                Key.Insert => "\x1b[2~",
                Key.Delete => "\x1b[3~",
                Key.PageUp => "\x1b[5~",
                Key.PageDown => "\x1b[6~",
                Key.F1 => "\x1bOP",
                Key.F2 => "\x1bOQ",
                Key.F3 => "\x1bOR",
                Key.F4 => "\x1bOS",
                Key.F5 => "\x1b[15~",
                Key.F6 => "\x1b[17~",
                Key.F7 => "\x1b[18~",
                Key.F8 => "\x1b[19~",
                Key.F9 => "\x1b[20~",
                Key.F10 => "\x1b[21~",
                Key.F11 => "\x1b[23~",
                Key.F12 => "\x1b[24~",
                _ => null,
            };
        }

        if (send != null)
        {
            _session.Write(send);
            _scrollOffset = 0;
            e.Handled = true;
            InvalidateVisual();
        }

        base.OnKeyDown(e);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        return new Size(
            double.IsInfinity(availableSize.Width) ? 640 : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? 400 : availableSize.Height);
    }
}
