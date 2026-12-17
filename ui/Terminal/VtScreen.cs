using System.Text;

namespace MiaoShell.Terminal;

public struct TerminalCell
{
    public char Ch;
    public uint Fg;      // 0 = 默认前景色；否则 0xFFRRGGBB
    public uint Bg;      // 0 = 默认背景色
    public bool Bold;
    public bool Underline;
    public bool Inverse;
}

/// <summary>
/// 一个够用的 VT 屏幕模型：光标、颜色、擦除、滚动、滚动历史。
/// 只做 PowerShell / npm 这类交互式命令行需要的子集，不追求 xterm 全特性。
/// </summary>
public sealed class VtScreen
{
    private enum ParserState
    {
        Ground,
        Escape,
        Csi,
        Osc,
        OscEsc,
        Skip,
    }

    private const int MaxScrollback = 2000;

    private readonly List<TerminalCell[]> _grid = new();
    private readonly List<TerminalCell[]> _scrollback = new();

    private int _cx;
    private int _cy;
    private uint _fg;
    private uint _bg;
    private bool _bold;
    private bool _underline;
    private bool _inverse;
    private bool _pendingWrap;
    private int _savedX;
    private int _savedY;
    private int _scrollTop;
    private int _scrollBottom;

    private ParserState _state = ParserState.Ground;
    private readonly StringBuilder _param = new();
    private readonly StringBuilder _osc = new();

    public int Cols { get; private set; }
    public int Rows { get; private set; }
    public int CursorX => _cx;
    public int CursorY => _cy;
    public bool CursorVisible { get; private set; } = true;
    public int ScrollbackCount => _scrollback.Count;
    public int TotalLines => _scrollback.Count + _grid.Count;

    /// <summary>需要回写给 PTY 的应答（例如光标位置查询）。</summary>
    public event Action<string>? Respond;

    public event Action<string>? TitleChanged;

    public VtScreen(int cols, int rows)
    {
        Cols = Math.Max(2, cols);
        Rows = Math.Max(2, rows);
        Reset();
    }

    // ---------------- 屏幕访问 ----------------

    private static TerminalCell[] NewLine(int cols)
    {
        var line = new TerminalCell[cols];
        for (var i = 0; i < cols; i++) line[i].Ch = ' ';
        return line;
    }

    public TerminalCell[] GetLine(int index)
    {
        if (index < _scrollback.Count) return _scrollback[index];
        var g = index - _scrollback.Count;
        if (g < 0) g = 0;
        if (g >= _grid.Count) g = _grid.Count - 1;
        return _grid[g];
    }

    /// <summary>总行数里从顶部算起的第几行开始显示（供渲染视口用）。</summary>
    public int ViewTop(int scrollOffset, int rows)
    {
        var top = TotalLines - rows - scrollOffset;
        if (top < 0) top = 0;
        var maxTop = Math.Max(0, TotalLines - rows);
        return Math.Min(top, maxTop);
    }

    // ---------------- 尺寸与重置 ----------------

    public void Resize(int cols, int rows)
    {
        cols = Math.Max(2, cols);
        rows = Math.Max(2, rows);
        if (cols == Cols && rows == Rows) return;

        // 调整每一行的宽度（数组长度不可变，必须换新数组）
        for (var i = 0; i < _grid.Count; i++) _grid[i] = ResizeLine(_grid[i], cols);
        for (var i = 0; i < _scrollback.Count; i++) _scrollback[i] = ResizeLine(_scrollback[i], cols);

        if (rows < Rows)
        {
            var remove = Rows - rows;
            for (var i = 0; i < remove; i++)
            {
                var top = _grid[0];
                _grid.RemoveAt(0);
                PushScrollback(top);
            }
        }
        else if (rows > Rows)
        {
            for (var i = 0; i < rows - Rows; i++) _grid.Add(NewLine(cols));
        }

        Cols = cols;
        Rows = rows;
        _scrollTop = 0;
        _scrollBottom = Rows - 1;

        _cx = Math.Min(_cx, Cols - 1);
        _cy = Math.Min(_cy, Rows - 1);
        _pendingWrap = false;
    }

    private static TerminalCell[] ResizeLine(TerminalCell[] line, int cols)
    {
        if (line.Length == cols) return line;
        var next = new TerminalCell[cols];
        for (var i = 0; i < cols; i++) next[i].Ch = ' ';
        var copy = Math.Min(line.Length, cols);
        Array.Copy(line, next, copy);
        return next;
    }

    private void Reset()
    {
        _grid.Clear();
        _scrollback.Clear();
        for (var i = 0; i < Rows; i++) _grid.Add(NewLine(Cols));
        _cx = 0;
        _cy = 0;
        _fg = 0;
        _bg = 0;
        _bold = false;
        _underline = false;
        _inverse = false;
        _pendingWrap = false;
        _savedX = 0;
        _savedY = 0;
        _scrollTop = 0;
        _scrollBottom = Rows - 1;
        CursorVisible = true;
        _state = ParserState.Ground;
    }

    private void PushScrollback(TerminalCell[] line)
    {
        _scrollback.Add(line);
        if (_scrollback.Count > MaxScrollback) _scrollback.RemoveAt(0);
    }

    // ---------------- 输入解析 ----------------

    public void Feed(string data)
    {
        foreach (var ch in data)
        {
            switch (_state)
            {
                case ParserState.Ground:
                    HandleGround(ch);
                    break;
                case ParserState.Escape:
                    HandleEscape(ch);
                    break;
                case ParserState.Csi:
                    HandleCsi(ch);
                    break;
                case ParserState.Osc:
                    if (ch == '\x07')
                    {
                        FinishOsc();
                    }
                    else if (ch == '\x1b')
                    {
                        _state = ParserState.OscEsc;
                    }
                    else if (_osc.Length < 512)
                    {
                        _osc.Append(ch);
                    }
                    break;
                case ParserState.OscEsc:
                    if (ch == '\\') FinishOsc();
                    else _state = ParserState.Osc;
                    break;
                case ParserState.Skip:
                    _state = ParserState.Ground;
                    break;
            }
        }
    }

    private void FinishOsc()
    {
        var text = _osc.ToString();
        _osc.Clear();
        _state = ParserState.Ground;

        // OSC 0/2: 窗口标题
        var sep = text.IndexOf(';');
        if (sep > 0)
        {
            var id = text[..sep];
            if (id == "0" || id == "2")
            {
                var title = text[(sep + 1)..].Trim();
                if (title.Length > 0) TitleChanged?.Invoke(title);
            }
        }
    }

    private void HandleGround(char ch)
    {
        switch (ch)
        {
            case '\x1b':
                _state = ParserState.Escape;
                _param.Clear();
                break;
            case '\r':
                _cx = 0;
                _pendingWrap = false;
                break;
            case '\n':
                LineFeed();
                break;
            case '\b':
                if (_cx > 0) _cx--;
                _pendingWrap = false;
                break;
            case '\t':
                _cx = Math.Min(Cols - 1, (_cx / 8 + 1) * 8);
                _pendingWrap = false;
                break;
            case '\x07':
                break;
            default:
                if (ch >= ' ') PutChar(ch);
                break;
        }
    }

    private void HandleEscape(char ch)
    {
        _state = ParserState.Ground;
        switch (ch)
        {
            case '[':
                _state = ParserState.Csi;
                _param.Clear();
                break;
            case ']':
                _state = ParserState.Osc;
                _osc.Clear();
                break;
            case '(':
            case ')':
            case '*':
            case '+':
                _state = ParserState.Skip;
                break;
            case 'M':
                ReverseIndex();
                break;
            case 'D':
                LineFeed();
                break;
            case 'E':
                _cx = 0;
                LineFeed();
                break;
            case '7':
                _savedX = _cx;
                _savedY = _cy;
                break;
            case '8':
                _cx = Math.Min(_savedX, Cols - 1);
                _cy = Math.Min(_savedY, Rows - 1);
                break;
            case 'c':
                Reset();
                break;
        }
    }

    private void HandleCsi(char ch)
    {
        if (ch >= 0x40 && ch <= 0x7E)
        {
            var final = ch;
            var raw = _param.ToString();
            _param.Clear();
            _state = ParserState.Ground;
            ExecuteCsi(final, raw);
        }
        else if (_param.Length < 128)
        {
            _param.Append(ch);
        }
    }

    private void ExecuteCsi(char final, string raw)
    {
        var priv = raw.StartsWith('?');
        if (priv) raw = raw[1..];

        var parts = raw.Split(';');

        int P(int index, int fallback)
        {
            if (index >= parts.Length) return fallback;
            return int.TryParse(parts[index], out var v) ? v : fallback;
        }

        int N(int index, int fallback)
        {
            var v = P(index, fallback);
            return v <= 0 ? fallback : v;
        }

        switch (final)
        {
            case 'A': _cy = Math.Max(0, _cy - N(0, 1)); _pendingWrap = false; break;
            case 'B': _cy = Math.Min(Rows - 1, _cy + N(0, 1)); _pendingWrap = false; break;
            case 'C': _cx = Math.Min(Cols - 1, _cx + N(0, 1)); _pendingWrap = false; break;
            case 'D': _cx = Math.Max(0, _cx - N(0, 1)); _pendingWrap = false; break;
            case 'E': _cy = Math.Min(Rows - 1, _cy + N(0, 1)); _cx = 0; break;
            case 'F': _cy = Math.Max(0, _cy - N(0, 1)); _cx = 0; break;
            case 'G': _cx = Math.Clamp(N(0, 1) - 1, 0, Cols - 1); _pendingWrap = false; break;
            case 'd': _cy = Math.Clamp(N(0, 1) - 1, 0, Rows - 1); _pendingWrap = false; break;
            case 'H':
            case 'f':
                _cy = Math.Clamp(N(0, 1) - 1, 0, Rows - 1);
                _cx = Math.Clamp(N(1, 1) - 1, 0, Cols - 1);
                _pendingWrap = false;
                break;
            case 'J':
                EraseDisplay(P(0, 0));
                break;
            case 'K':
                EraseLine(P(0, 0));
                break;
            case 'm':
                ApplySgr(parts);
                break;
            case 'L':
                InsertLines(N(0, 1));
                break;
            case 'M':
                DeleteLines(N(0, 1));
                break;
            case 'P':
                DeleteChars(N(0, 1));
                break;
            case '@':
                InsertChars(N(0, 1));
                break;
            case 'X':
                EraseChars(N(0, 1));
                break;
            case 'S':
                ScrollUp(N(0, 1));
                break;
            case 'T':
                ScrollDown(N(0, 1));
                break;
            case 'r':
                _scrollTop = Math.Clamp(N(0, 1) - 1, 0, Rows - 1);
                _scrollBottom = Math.Clamp(N(1, Rows) - 1, _scrollTop, Rows - 1);
                if (_scrollTop == _scrollBottom) { _scrollTop = 0; _scrollBottom = Rows - 1; }
                _cx = 0;
                _cy = 0;
                break;
            case 's':
                _savedX = _cx;
                _savedY = _cy;
                break;
            case 'u':
                _cx = Math.Min(_savedX, Cols - 1);
                _cy = Math.Min(_savedY, Rows - 1);
                break;
            case 'h':
                if (priv && P(0, 0) == 25) CursorVisible = true;
                break;
            case 'l':
                if (priv && P(0, 0) == 25) CursorVisible = false;
                break;
            case 'n':
                if (P(0, 0) == 6) Respond?.Invoke($"\x1b[{_cy + 1};{_cx + 1}R");
                break;
            case 'c':
                Respond?.Invoke("\x1b[?1;0c");
                break;
        }
    }

    // ---------------- 绘制操作 ----------------

    /// <summary>中日韩等全角字符在终端里占两格。</summary>
    public static bool IsWide(char ch)
    {
        return (ch >= 0x1100 && ch <= 0x115F)
            || (ch >= 0x2E80 && ch <= 0x303E)
            || (ch >= 0x3041 && ch <= 0x33FF)
            || (ch >= 0x3400 && ch <= 0x4DBF)
            || (ch >= 0x4E00 && ch <= 0x9FFF)
            || (ch >= 0xA000 && ch <= 0xA4CF)
            || (ch >= 0xAC00 && ch <= 0xD7A3)
            || (ch >= 0xF900 && ch <= 0xFAFF)
            || (ch >= 0xFE30 && ch <= 0xFE6F)
            || (ch >= 0xFF00 && ch <= 0xFF60)
            || (ch >= 0xFFE0 && ch <= 0xFFE6);
    }

    private void PutChar(char ch)
    {
        if (_pendingWrap)
        {
            _cx = 0;
            LineFeed();
            _pendingWrap = false;
        }

        if (_cy > Rows - 1) _cy = Rows - 1;
        if (_cx > Cols - 1) _cx = Cols - 1;

        var width = IsWide(ch) ? 2 : 1;
        if (_cx + width > Cols)
        {
            _cx = 0;
            LineFeed();
        }

        var line = _grid[_cy];
        if (_cx + width > line.Length)
        {
            width = 1;
            if (_cx >= line.Length) _cx = line.Length - 1;
        }

        line[_cx] = new TerminalCell
        {
            Ch = ch,
            Fg = _fg,
            Bg = _bg,
            Bold = _bold,
            Underline = _underline,
            Inverse = _inverse,
        };

        if (width == 2)
        {
            // 占位格：渲染时跳过
            line[_cx + 1] = new TerminalCell
            {
                Ch = '\0',
                Fg = _fg,
                Bg = _bg,
                Bold = _bold,
                Underline = _underline,
                Inverse = _inverse,
            };
        }

        if (_cx + width >= Cols)
        {
            _pendingWrap = true;
        }
        else
        {
            _cx += width;
        }
    }

    private void LineFeed()
    {
        _pendingWrap = false;
        if (_cy == _scrollBottom) ScrollUp(1);
        else _cy = Math.Min(Rows - 1, _cy + 1);
    }

    private void ReverseIndex()
    {
        _pendingWrap = false;
        if (_cy == _scrollTop) ScrollDown(1);
        else _cy = Math.Max(0, _cy - 1);
    }

    private void ScrollUp(int n)
    {
        for (var i = 0; i < n; i++)
        {
            var line = _grid[_scrollTop];
            _grid.RemoveAt(_scrollTop);
            if (_scrollBottom == Rows - 1) PushScrollback(line);
            _grid.Insert(_scrollBottom, NewLine(Cols));
        }
    }

    private void ScrollDown(int n)
    {
        for (var i = 0; i < n; i++)
        {
            _grid.RemoveAt(_scrollBottom);
            _grid.Insert(_scrollTop, NewLine(Cols));
        }
    }

    private void EraseDisplay(int mode)
    {
        switch (mode)
        {
            case 0:
                EraseLine(0);
                for (var y = _cy + 1; y < Rows; y++) _grid[y] = NewLine(Cols);
                break;
            case 1:
                EraseLine(1);
                for (var y = 0; y < _cy; y++) _grid[y] = NewLine(Cols);
                break;
            default:
                for (var y = 0; y < Rows; y++) _grid[y] = NewLine(Cols);
                break;
        }
    }

    private void EraseLine(int mode)
    {
        var line = _grid[_cy];
        switch (mode)
        {
            case 0:
                for (var x = _cx; x < Cols; x++) line[x] = new TerminalCell { Ch = ' ' };
                break;
            case 1:
                for (var x = 0; x <= _cx && x < Cols; x++) line[x] = new TerminalCell { Ch = ' ' };
                break;
            default:
                for (var x = 0; x < Cols; x++) line[x] = new TerminalCell { Ch = ' ' };
                break;
        }
    }

    private void EraseChars(int n)
    {
        var line = _grid[_cy];
        for (var x = _cx; x < Math.Min(Cols, _cx + n); x++) line[x] = new TerminalCell { Ch = ' ' };
    }

    private void InsertChars(int n)
    {
        var line = _grid[_cy];
        n = Math.Min(n, Cols - _cx);
        for (var x = Cols - 1; x >= _cx + n; x--) line[x] = line[x - n];
        for (var x = _cx; x < _cx + n && x < Cols; x++) line[x] = new TerminalCell { Ch = ' ' };
    }

    private void DeleteChars(int n)
    {
        var line = _grid[_cy];
        n = Math.Min(n, Cols - _cx);
        for (var x = _cx; x < Cols - n; x++) line[x] = line[x + n];
        for (var x = Cols - n; x < Cols; x++) line[x] = new TerminalCell { Ch = ' ' };
    }

    private void InsertLines(int n)
    {
        if (_cy < _scrollTop || _cy > _scrollBottom) return;
        for (var i = 0; i < n; i++)
        {
            _grid.RemoveAt(_scrollBottom);
            _grid.Insert(_cy, NewLine(Cols));
        }
    }

    private void DeleteLines(int n)
    {
        if (_cy < _scrollTop || _cy > _scrollBottom) return;
        for (var i = 0; i < n; i++)
        {
            _grid.RemoveAt(_cy);
            _grid.Insert(_scrollBottom, NewLine(Cols));
        }
    }

    private void ApplySgr(string[] parts)
    {
        if (parts.Length == 0 || (parts.Length == 1 && parts[0].Length == 0))
        {
            ResetSgr();
            return;
        }

        for (var i = 0; i < parts.Length; i++)
        {
            var code = int.TryParse(parts[i], out var v) ? v : 0;

            switch (code)
            {
                case 0: ResetSgr(); break;
                case 1: _bold = true; break;
                case 4: _underline = true; break;
                case 7: _inverse = true; break;
                case 22: _bold = false; break;
                case 24: _underline = false; break;
                case 27: _inverse = false; break;
                case 39: _fg = 0; break;
                case 49: _bg = 0; break;
                case >= 30 and <= 37: _fg = Palette(code - 30); break;
                case >= 40 and <= 47: _bg = Palette(code - 40); break;
                case >= 90 and <= 97: _fg = Palette(code - 90 + 8); break;
                case >= 100 and <= 107: _bg = Palette(code - 100 + 8); break;
                case 38:
                case 48:
                {
                    var target = code == 38;
                    if (i + 1 < parts.Length && int.TryParse(parts[i + 1], out var mode))
                    {
                        if (mode == 5 && i + 2 < parts.Length &&
                            int.TryParse(parts[i + 2], out var index))
                        {
                            var color = Palette256(index);
                            if (target) _fg = color; else _bg = color;
                            i += 2;
                        }
                        else if (mode == 2 && i + 4 < parts.Length &&
                                 int.TryParse(parts[i + 2], out var r) &&
                                 int.TryParse(parts[i + 3], out var g) &&
                                 int.TryParse(parts[i + 4], out var b))
                        {
                            var color = 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | (uint)b;
                            if (target) _fg = color; else _bg = color;
                            i += 4;
                        }
                    }
                    break;
                }
            }
        }
    }

    private void ResetSgr()
    {
        _fg = 0;
        _bg = 0;
        _bold = false;
        _underline = false;
        _inverse = false;
    }

    public static uint Palette(int index) => index switch
    {
        0 => 0xFF000000,
        1 => 0xFFCD3131,
        2 => 0xFF0DBC79,
        3 => 0xFFE5E510,
        4 => 0xFF2472C8,
        5 => 0xFFBC3FBC,
        6 => 0xFF11A8CD,
        7 => 0xFFE5E5E5,
        8 => 0xFF666666,
        9 => 0xFFF14C4C,
        10 => 0xFF23D18B,
        11 => 0xFFF5F543,
        12 => 0xFF3B8EEA,
        13 => 0xFFD670D6,
        14 => 0xFF29B8DB,
        15 => 0xFFFFFFFF,
        _ => 0xFFE5E5E5,
    };

    public static uint Palette256(int index)
    {
        if (index < 16) return Palette(index);
        if (index < 232)
        {
            var i = index - 16;
            var r = i / 36;
            var g = (i / 6) % 6;
            var b = i % 6;
            return 0xFF000000u | ((uint)(r * 255 / 5) << 16) | ((uint)(g * 255 / 5) << 8) | (uint)(b * 255 / 5);
        }

        var level = 8 + (index - 232) * 10;
        return 0xFF000000u | ((uint)level << 16) | ((uint)level << 8) | (uint)level;
    }
}
