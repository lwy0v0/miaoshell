use serde_json::json;
use std::collections::HashMap;
use std::fs::File;
use std::io::{Read, Write};
use std::os::windows::io::FromRawHandle;
use std::sync::{Arc, Mutex};
use std::thread;
use tauri::{AppHandle, Emitter, State};

#[repr(C)]
#[derive(Copy, Clone)]
struct Coord {
    x: i16,
    y: i16,
}

#[repr(C)]
struct SecurityAttributes {
    n_length: u32,
    lp_security_descriptor: *mut core::ffi::c_void,
    b_inherit_handle: i32,
}

#[repr(C)]
struct StartupInfoW {
    cb: u32,
    lp_reserved: *mut u16,
    lp_desktop: *mut u16,
    lp_title: *mut u16,
    dw_x: u32,
    dw_y: u32,
    dw_x_size: u32,
    dw_y_size: u32,
    dw_x_count_chars: u32,
    dw_y_count_chars: u32,
    dw_fill_attribute: u32,
    dw_flags: u32,
    w_show_window: u16,
    cb_reserved2: u16,
    lp_reserved2: *mut u8,
    h_std_input: isize,
    h_std_output: isize,
    h_std_error: isize,
}

#[repr(C)]
struct StartupInfoExW {
    startup_info: StartupInfoW,
    lp_attribute_list: *mut core::ffi::c_void,
}

#[repr(C)]
struct ProcessInformation {
    h_process: isize,
    h_thread: isize,
    dw_process_id: u32,
    dw_thread_id: u32,
}

const PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE: usize = 0x00020016;
const EXTENDED_STARTUPINFO_PRESENT: u32 = 0x00080000;
const CREATE_UNICODE_ENVIRONMENT: u32 = 0x00000400;

#[link(name = "kernel32")]
extern "system" {
    fn CreatePipe(
        ph_read: *mut isize,
        ph_write: *mut isize,
        sa: *const SecurityAttributes,
        size: u32,
    ) -> i32;
    fn CreatePseudoConsole(
        size: Coord,
        h_input: isize,
        h_output: isize,
        flags: u32,
        ph_pc: *mut isize,
    ) -> i32;
    fn ResizePseudoConsole(hpc: isize, size: Coord) -> i32;
    fn ClosePseudoConsole(hpc: isize);
    fn CloseHandle(h: isize) -> i32;
    fn InitializeProcThreadAttributeList(
        list: *mut core::ffi::c_void,
        count: u32,
        flags: u32,
        size: *mut usize,
    ) -> i32;
    fn UpdateProcThreadAttribute(
        list: *mut core::ffi::c_void,
        flags: u32,
        attribute: usize,
        value: *mut core::ffi::c_void,
        size: usize,
        prev: *mut core::ffi::c_void,
        ret_size: *mut usize,
    ) -> i32;
    fn DeleteProcThreadAttributeList(list: *mut core::ffi::c_void);
    fn CreateProcessW(
        app: *const u16,
        cmd: *mut u16,
        pa: *mut core::ffi::c_void,
        ta: *mut core::ffi::c_void,
        inherit: i32,
        flags: u32,
        env: *mut core::ffi::c_void,
        cwd: *const u16,
        si: *mut StartupInfoExW,
        pi: *mut ProcessInformation,
    ) -> i32;
    fn TerminateProcess(h: isize, code: u32) -> i32;
}

pub struct Session {
    hpc: isize,
    writer: Mutex<File>,
    process: isize,
    pub pid: u32,
}

unsafe impl Send for Session {}
unsafe impl Sync for Session {}

#[derive(Default)]
pub struct PtyManager {
    sessions: Mutex<HashMap<String, Arc<Session>>>,
}

fn wide(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(std::iter::once(0)).collect()
}

fn base64(input: &[u8]) -> String {
    const TABLE: &[u8; 64] = b"ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    let mut out = String::new();
    for chunk in input.chunks(3) {
        let b0 = chunk[0] as u32;
        let b1 = *chunk.get(1).unwrap_or(&0) as u32;
        let b2 = *chunk.get(2).unwrap_or(&0) as u32;
        let n = (b0 << 16) | (b1 << 8) | b2;
        out.push(TABLE[((n >> 18) & 63) as usize] as char);
        out.push(TABLE[((n >> 12) & 63) as usize] as char);
        out.push(if chunk.len() > 1 {
            TABLE[((n >> 6) & 63) as usize] as char
        } else {
            '='
        });
        out.push(if chunk.len() > 2 {
            TABLE[(n & 63) as usize] as char
        } else {
            '='
        });
    }
    out
}

fn base64_utf16(s: &str) -> String {
    let bytes: Vec<u8> = s.encode_utf16().flat_map(|c| c.to_le_bytes()).collect();
    base64(&bytes)
}

/// 生成给 ConPTY 的命令行（跟 Windows Terminal 那套保持一致）。
pub fn build_shell_command(shell: &str, dir: &str, command: &str) -> String {
    let sh = if shell.trim().is_empty() {
        "powershell"
    } else {
        shell.trim()
    };
    let sh = sh.to_lowercase();
    let d = dir.trim();
    let cmd = command.trim();

    if d.is_empty() && cmd.is_empty() {
        return match sh.as_str() {
            "cmd" => "cmd.exe".into(),
            "pwsh" => "pwsh.exe -NoLogo".into(),
            _ => "powershell.exe -NoLogo".into(),
        };
    }

    if sh == "cmd" {
        let mut inner = String::new();
        if !d.is_empty() {
            inner.push_str(&format!("cd /d \"{d}\""));
        }
        if !cmd.is_empty() {
            if !inner.is_empty() {
                inner.push_str(" && ");
            }
            inner.push_str(cmd);
        }
        return format!("cmd.exe /K \"{inner}\"");
    }

    let mut script = String::new();
    if !d.is_empty() {
        script.push_str(&format!(
            "Set-Location -LiteralPath '{}'",
            d.replace('\'', "''")
        ));
    }
    if !cmd.is_empty() {
        if !script.is_empty() {
            script.push_str("; ");
        }
        script.push_str(cmd);
    }

    let exe = if sh == "pwsh" {
        "pwsh.exe"
    } else {
        "powershell.exe"
    };
    format!("{exe} -NoLogo -NoExit -EncodedCommand {}", base64_utf16(&script))
}

pub fn spawn(
    app: AppHandle,
    mgr: &PtyManager,
    shell: &str,
    dir: &str,
    command: &str,
    cols: u16,
    rows: u16,
) -> Result<String, String> {
    let cols = cols.clamp(2, 400) as i16;
    let rows = rows.clamp(2, 200) as i16;

    let sa = SecurityAttributes {
        n_length: std::mem::size_of::<SecurityAttributes>() as u32,
        lp_security_descriptor: std::ptr::null_mut(),
        b_inherit_handle: 1,
    };

    let mut input_read: isize = 0;
    let mut input_write: isize = 0;
    let mut output_read: isize = 0;
    let mut output_write: isize = 0;
    let mut hpc: isize = 0;

    unsafe {
        if CreatePipe(&mut input_read, &mut input_write, &sa, 0) == 0 {
            return Err("CreatePipe(input) 失败".into());
        }
        if CreatePipe(&mut output_read, &mut output_write, &sa, 0) == 0 {
            CloseHandle(input_read);
            CloseHandle(input_write);
            return Err("CreatePipe(output) 失败".into());
        }

        let hr = CreatePseudoConsole(
            Coord { x: cols, y: rows },
            input_read,
            output_write,
            0,
            &mut hpc,
        );
        CloseHandle(input_read);
        CloseHandle(output_write);
        if hr != 0 {
            CloseHandle(input_write);
            CloseHandle(output_read);
            return Err(format!("CreatePseudoConsole 失败: 0x{hr:08x}"));
        }
    }

    // 进程启动
    let mut attr_size: usize = 0;
    let attr_ptr: *mut core::ffi::c_void;
    let mut attr_buf: Vec<u64>;

    unsafe {
        InitializeProcThreadAttributeList(std::ptr::null_mut(), 1, 0, &mut attr_size);
        let words = attr_size.div_ceil(8).max(1);
        attr_buf = vec![0u64; words];
        attr_ptr = attr_buf.as_mut_ptr() as *mut core::ffi::c_void;

        if InitializeProcThreadAttributeList(attr_ptr, 1, 0, &mut attr_size) == 0 {
            ClosePseudoConsole(hpc);
            CloseHandle(input_write);
            CloseHandle(output_read);
            return Err("InitializeProcThreadAttributeList 失败".into());
        }

        if UpdateProcThreadAttribute(
            attr_ptr,
            0,
            PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE,
            hpc as *mut core::ffi::c_void,
            std::mem::size_of::<isize>(),
            std::ptr::null_mut(),
            std::ptr::null_mut(),
        ) == 0
        {
            DeleteProcThreadAttributeList(attr_ptr);
            ClosePseudoConsole(hpc);
            CloseHandle(input_write);
            CloseHandle(output_read);
            return Err("UpdateProcThreadAttribute 失败".into());
        }
    }

    let cmdline = build_shell_command(shell, dir, command);
    let mut cmd_w = wide(&cmdline);
    let cwd_w = if dir.trim().is_empty() {
        None
    } else {
        Some(wide(dir.trim()))
    };

    let mut si: StartupInfoExW = unsafe { std::mem::zeroed() };
    si.startup_info.cb = std::mem::size_of::<StartupInfoExW>() as u32;
    si.lp_attribute_list = attr_ptr;

    let mut pi: ProcessInformation = unsafe { std::mem::zeroed() };

    let ok = unsafe {
        CreateProcessW(
            std::ptr::null(),
            cmd_w.as_mut_ptr(),
            std::ptr::null_mut(),
            std::ptr::null_mut(),
            0,
            EXTENDED_STARTUPINFO_PRESENT | CREATE_UNICODE_ENVIRONMENT,
            std::ptr::null_mut(),
            cwd_w.as_ref().map(|v| v.as_ptr()).unwrap_or(std::ptr::null()),
            &mut si,
            &mut pi,
        )
    };

    unsafe {
        DeleteProcThreadAttributeList(attr_ptr);
    }

    if ok == 0 {
        unsafe {
            ClosePseudoConsole(hpc);
            CloseHandle(input_write);
            CloseHandle(output_read);
        }
        return Err(" CreateProcessW 失败".into());
    }

    unsafe {
        CloseHandle(pi.h_thread);
    }

    let writer = unsafe { File::from_raw_handle(input_write as *mut core::ffi::c_void) };
    let mut reader = unsafe { File::from_raw_handle(output_read as *mut core::ffi::c_void) };

    let id = format!("pty-{}", pi.dw_process_id);

    let session = Arc::new(Session {
        hpc,
        writer: Mutex::new(writer),
        process: pi.h_process,
        pid: pi.dw_process_id,
    });

    mgr.sessions
        .lock()
        .map_err(|_| "sessions 锁失败".to_string())?
        .insert(id.clone(), session);

    // 读线程：把输出推给前端
    let app_handle = app.clone();
    let id_clone = id.clone();
    thread::spawn(move || {
        let mut buf = [0u8; 8192];
        let mut pending: Vec<u8> = Vec::new();

        loop {
            let n = match reader.read(&mut buf) {
                Ok(0) => break,
                Ok(n) => n,
                Err(_) => break,
            };
            pending.extend_from_slice(&buf[..n]);

            loop {
                match std::str::from_utf8(&pending) {
                    Ok(text) => {
                        if !text.is_empty() {
                            let _ = app_handle.emit(
                                "pty-output",
                                json!({ "id": id_clone, "data": text }),
                            );
                        }
                        pending.clear();
                        break;
                    }
                    Err(err) => {
                        let valid = err.valid_up_to();
                        if valid > 0 {
                            let text = String::from_utf8_lossy(&pending[..valid]).to_string();
                            let _ = app_handle.emit(
                                "pty-output",
                                json!({ "id": id_clone, "data": text }),
                            );
                            pending.drain(..valid);
                            continue;
                        }
                        if let Some(bad) = err.error_len() {
                            let text = String::from_utf8_lossy(&pending[..bad]).to_string();
                            let _ = app_handle.emit(
                                "pty-output",
                                json!({ "id": id_clone, "data": text }),
                            );
                            pending.drain(..bad);
                            continue;
                        }
                        break;
                    }
                }
            }
        }

        let _ = app_handle.emit("pty-exit", json!({ "id": id_clone }));
    });

    Ok(id)
}

#[tauri::command]
pub fn pty_spawn(
    app: AppHandle,
    mgr: State<'_, PtyManager>,
    shell: Option<String>,
    dir: Option<String>,
    command: Option<String>,
    cols: Option<u16>,
    rows: Option<u16>,
) -> Result<String, String> {
    let shell = shell.unwrap_or_else(|| "powershell".into());
    let dir = dir.unwrap_or_default();
    let command = command.unwrap_or_default();
    let id = spawn(
        app,
        &mgr,
        &shell,
        &dir,
        &command,
        cols.unwrap_or(100),
        rows.unwrap_or(30),
    )?;
    crate::log::log(&format!(
        "pty_spawn id={id} shell={shell} dir={dir} cmd={command}"
    ));
    Ok(id)
}

#[tauri::command]
pub fn pty_write(mgr: State<'_, PtyManager>, id: String, data: String) -> Result<(), String> {
    let session = {
        let map = mgr.sessions.lock().map_err(|_| "sessions 锁失败".to_string())?;
        map.get(&id).cloned()
    };
    let Some(session) = session else {
        return Err("终端会话不存在".into());
    };
    let mut writer = session.writer.lock().map_err(|_| "writer 锁失败".to_string())?;
    writer
        .write_all(data.as_bytes())
        .map_err(|e| format!("写入终端失败: {e}"))?;
    let _ = writer.flush();
    Ok(())
}

#[tauri::command]
pub fn pty_resize(
    mgr: State<'_, PtyManager>,
    id: String,
    cols: u16,
    rows: u16,
) -> Result<(), String> {
    let session = {
        let map = mgr.sessions.lock().map_err(|_| "sessions 锁失败".to_string())?;
        map.get(&id).cloned()
    };
    let Some(session) = session else {
        return Ok(());
    };
    unsafe {
        ResizePseudoConsole(
            session.hpc,
            Coord {
                x: cols.clamp(2, 400) as i16,
                y: rows.clamp(2, 200) as i16,
            },
        );
    }
    Ok(())
}

#[tauri::command]
pub fn pty_close(mgr: State<'_, PtyManager>, id: String) -> Result<(), String> {
    let session = {
        let mut map = mgr.sessions.lock().map_err(|_| "sessions 锁失败".to_string())?;
        map.remove(&id)
    };
    if let Some(session) = session {
        unsafe {
            let _ = TerminateProcess(session.process, 0);
            CloseHandle(session.process);
            ClosePseudoConsole(session.hpc);
        }
    }
    Ok(())
}
