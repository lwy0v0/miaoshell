use miaoshell::cli;

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();

    // 有参数且不是 gui -> 命令行模式
    let cli_mode = !args.is_empty() && args[0] != "gui";

    if cli_mode {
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

    // 无参数（或 gui）：启动独立的图形界面程序
    launch_gui();
}

fn launch_gui() {
    let gui = match std::env::current_exe() {
        Ok(p) => p.with_file_name("miaoshell-gui.exe"),
        Err(_) => {
            show_message("miaoshell", "无法定位程序目录。");
            std::process::exit(1);
        }
    };

    if !gui.exists() {
        show_message(
            "miaoshell 界面未安装",
            "找不到 miaoshell-gui.exe（它应该和 miaoshell.exe 放在同一个目录）。\n\n\
             终端里的 ms 命令仍然可用：\n  ms -List\n  ms <名称>",
        );
        std::process::exit(1);
    }

    match std::process::Command::new(&gui).spawn() {
        Ok(_) => {}
        Err(e) => {
            show_message("miaoshell", &format!("无法启动界面：{e}"));
            std::process::exit(1);
        }
    }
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
