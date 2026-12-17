using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MiaoShell.Terminal;

/// <summary>
/// Windows ConPTY 会话：把 powershell/cmd 跑在伪控制台里，输出通过管道以 VT 序列读出来。
/// </summary>
public sealed class ConPtySession : IDisposable
{
    private const uint PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE = 0x00020016;
    private const uint EXTENDED_STARTUPINFO_PRESENT = 0x00080000;
    private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;

    [StructLayout(LayoutKind.Sequential)]
    private struct COORD
    {
        public short X;
        public short Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)] public bool bInheritHandle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFOEX
    {
        public STARTUPINFO StartupInfo;
        public IntPtr lpAttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CreatePipe(out IntPtr hReadPipe, out IntPtr hWritePipe,
        ref SECURITY_ATTRIBUTES lpPipeAttributes, uint nSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int CreatePseudoConsole(COORD size, IntPtr hInput, IntPtr hOutput,
        uint dwFlags, out IntPtr phPC);

    [DllImport("kernel32.dll")]
    private static extern int ResizePseudoConsole(IntPtr hPC, COORD size);

    [DllImport("kernel32.dll")]
    private static extern void ClosePseudoConsole(IntPtr hPC);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr lpAttributeList,
        int dwAttributeCount, int dwFlags, ref IntPtr lpSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(IntPtr lpAttributeList, uint dwFlags,
        IntPtr attribute, IntPtr lpValue, IntPtr cbSize, IntPtr lpPreviousValue, IntPtr lpReturnSize);

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(IntPtr lpAttributeList);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessW(string? lpApplicationName, StringBuilder lpCommandLine,
        IntPtr lpProcessAttributes, IntPtr lpThreadAttributes, bool bInheritHandles, uint dwCreationFlags,
        IntPtr lpEnvironment, string? lpCurrentDirectory, ref STARTUPINFOEX lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

    private IntPtr _hPC;
    private IntPtr _processHandle;
    private FileStream? _input;
    private FileStream? _output;
    private Thread? _reader;
    private volatile bool _disposed;

    public event Action<string>? OutputReceived;
    public event Action? Exited;
    public int ProcessId { get; private set; }

    public bool HasExited
    {
        get
        {
            if (_processHandle == IntPtr.Zero) return true;
            return WaitForSingleObject(_processHandle, 0) == 0;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    public ConPtySession(string commandLine, string? workingDirectory, short cols, short rows)
    {
        cols = Math.Max((short)2, cols);
        rows = Math.Max((short)2, rows);

        var sa = new SECURITY_ATTRIBUTES
        {
            nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(),
            bInheritHandle = true,
        };

        if (!CreatePipe(out var inputRead, out var inputWrite, ref sa, 0))
            throw new IOException($"CreatePipe 失败: {Marshal.GetLastWin32Error()}");

        if (!CreatePipe(out var outputRead, out var outputWrite, ref sa, 0))
        {
            CloseHandle(inputRead);
            CloseHandle(inputWrite);
            throw new IOException($"CreatePipe 失败: {Marshal.GetLastWin32Error()}");
        }

        var hr = CreatePseudoConsole(new COORD { X = cols, Y = rows }, inputRead, outputWrite, 0, out _hPC);
        // ConPTY 已经持有了输入读端和输出写端
        CloseHandle(inputRead);
        CloseHandle(outputWrite);

        if (hr != 0)
        {
            CloseHandle(inputWrite);
            CloseHandle(outputRead);
            throw new IOException($"CreatePseudoConsole 失败: 0x{hr:X8}");
        }

        var lpSize = IntPtr.Zero;
        InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref lpSize);
        var attrList = Marshal.AllocHGlobal(lpSize);

        try
        {
            if (!InitializeProcThreadAttributeList(attrList, 1, 0, ref lpSize))
                throw new IOException($"InitializeProcThreadAttributeList 失败: {Marshal.GetLastWin32Error()}");

            if (!UpdateProcThreadAttribute(attrList, 0, (IntPtr)PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE,
                    _hPC, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
                throw new IOException($"UpdateProcThreadAttribute 失败: {Marshal.GetLastWin32Error()}");

            var si = new STARTUPINFOEX();
            si.StartupInfo.cb = Marshal.SizeOf<STARTUPINFOEX>();
            si.lpAttributeList = attrList;

            var cmd = new StringBuilder(commandLine, 4096);

            if (!CreateProcessW(null, cmd, IntPtr.Zero, IntPtr.Zero, false,
                    EXTENDED_STARTUPINFO_PRESENT | CREATE_UNICODE_ENVIRONMENT,
                    IntPtr.Zero, workingDirectory, ref si, out var pi))
            {
                var err = Marshal.GetLastWin32Error();
                ClosePseudoConsole(_hPC);
                _hPC = IntPtr.Zero;
                CloseHandle(inputWrite);
                CloseHandle(outputRead);
                throw new IOException($"启动 shell 失败: {err}");
            }

            _processHandle = pi.hProcess;
            ProcessId = pi.dwProcessId;
            CloseHandle(pi.hThread);
        }
        finally
        {
            DeleteProcThreadAttributeList(attrList);
            Marshal.FreeHGlobal(attrList);
        }

        _input = new FileStream(new SafeFileHandle(inputWrite, true), FileAccess.Write, 1);
        _output = new FileStream(new SafeFileHandle(outputRead, true), FileAccess.Read, 4096);

        _reader = new Thread(ReadLoop) { IsBackground = true, Name = "ConPTY-reader" };
        _reader.Start();
    }

    private void ReadLoop()
    {
        var buffer = new byte[8192];
        var chars = new char[8192 * 2];
        var decoder = Encoding.UTF8.GetDecoder();

        try
        {
            while (!_disposed)
            {
                var n = _output!.Read(buffer, 0, buffer.Length);
                if (n <= 0) break;
                var count = decoder.GetChars(buffer, 0, n, chars, 0);
                if (count > 0) OutputReceived?.Invoke(new string(chars, 0, count));
            }
        }
        catch
        {
            // 管道关闭
        }

        if (!_disposed) Exited?.Invoke();
    }

    public void Write(string text)
    {
        if (_disposed || _input == null || text.Length == 0) return;
        try
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            _input.Write(bytes, 0, bytes.Length);
            _input.Flush();
        }
        catch
        {
            // 进程已退出
        }
    }

    public void Resize(short cols, short rows)
    {
        if (_disposed || _hPC == IntPtr.Zero) return;
        cols = Math.Max((short)2, cols);
        rows = Math.Max((short)2, rows);
        ResizePseudoConsole(_hPC, new COORD { X = cols, Y = rows });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try { _input?.Dispose(); } catch { }
        try { _output?.Dispose(); } catch { }

        if (_processHandle != IntPtr.Zero)
        {
            try { TerminateProcess(_processHandle, 0); } catch { }
            try { CloseHandle(_processHandle); } catch { }
            _processHandle = IntPtr.Zero;
        }

        if (_hPC != IntPtr.Zero)
        {
            try { ClosePseudoConsole(_hPC); } catch { }
            _hPC = IntPtr.Zero;
        }
    }
}
