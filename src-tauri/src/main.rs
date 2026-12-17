mod cli;
mod init;
mod launcher;
mod model;
mod store;

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();

    // 有参数且不是 gui -> CLI 模式
    let cli_mode = !args.is_empty() && args[0] != "gui";

    if cli_mode {
        // 控制台子系统：输出能被 PowerShell / cmd 正常捕获
        set_console_utf8();
        let code = match cli::run(&args) {
            Ok(code) => code,
            Err(err) => {
                eprintln!("miaoshell: {err}");
                1
            }
        };
        std::process::exit(code);
    }

    // GUI 模式：脱离控制台，启动原生界面（WPF）
    detach_console();
    install_panic_hook();
    launch_ui();
}

fn launch_ui() {
    let ui = match std::env::current_exe() {
        Ok(p) => p.with_file_name("miaoshell-ui.exe"),
        Err(_) => {
            show_message("miaoshell", "无法定位程序目录。");
            std::process::exit(1);
        }
    };

    if !ui.exists() {
        show_message(
            "miaoshell 界面未安装",
            "找不到 miaoshell-ui.exe（它应该和 miaoshell.exe 放在同一个目录）。\n\n\
             终端里的 ms 命令仍然可用：\n  ms -List\n  ms <名称>",
        );
        std::process::exit(1);
    }

    match std::process::Command::new(&ui).spawn() {
        Ok(_) => {}
        Err(e) => {
            show_message("miaoshell", &format!("无法启动界面：{e}"));
            std::process::exit(1);
        }
    }
}

fn write_error_log(text: &str) -> Option<std::path::PathBuf> {
    let dir = store::data_dir();
    let _ = std::fs::create_dir_all(&dir);
    let path = dir.join("error.log");
    let _ = std::fs::write(&path, text);
    Some(path)
}

fn install_panic_hook() {
    std::panic::set_hook(Box::new(|info| {
        let message = info.to_string();
        let log = write_error_log(&message);
        let body = match log {
            Some(p) => format!("{message}\n\n日志：{}", p.display()),
            None => message,
        };
        show_message("miaoshell 出错", &body);
    }));
}

#[cfg(windows)]
fn show_message(title: &str, body: &str) {
    use std::ffi::OsStr;
    use std::os::windows::ffi::OsStrExt;

    fn wide(s: &str) -> Vec<u16> {
        OsStr::new(s).encode_wide().chain(std::iter::once(0)).collect()
    }

    #[link(name = "user32")]
    extern "system" {
        fn MessageBoxW(
            hwnd: *mut core::ffi::c_void,
            text: *const u16,
            caption: *const u16,
            utype: u32,
        ) -> i32;
    }

    let t = wide(title);
    let b = wide(body);
    unsafe {
        // MB_OK | MB_ICONERROR
        MessageBoxW(std::ptr::null_mut(), b.as_ptr(), t.as_ptr(), 0x10);
    }
}

#[cfg(not(windows))]
fn show_message(_title: &str, _body: &str) {}

#[cfg(windows)]
fn set_console_utf8() {
    #[link(name = "kernel32")]
    extern "system" {
        fn SetConsoleOutputCP(wCodePageID: u32) -> i32;
    }
    unsafe {
        SetConsoleOutputCP(65001);
    }
}

#[cfg(not(windows))]
fn set_console_utf8() {}

#[cfg(windows)]
fn detach_console() {
    #[link(name = "kernel32")]
    extern "system" {
        fn FreeConsole() -> i32;
    }
    unsafe {
        FreeConsole();
    }
}

#[cfg(not(windows))]
fn detach_console() {}
