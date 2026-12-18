#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

use miaoshell::{commands, log, pty, store, AppState};
use std::sync::Mutex;

fn main() {
    std::panic::set_hook(Box::new(|info| {
        log::log(&format!("PANIC: {info}"));
    }));

    log::log("==== app start ====");
    log::log(&format!("log file: {}", log::log_path().display()));
    log::log(&format!("exe: {:?}", std::env::current_exe().ok()));

    let state = store::Store::load();
    log::log(&format!("data dir: {}", store::data_dir().display()));

    let result = tauri::Builder::default()
        .manage(AppState(Mutex::new(state)))
        .manage(pty::PtyManager::default())
        .setup(|app| {
            log::log("setup: creating webview window");

            // 允许通过环境变量覆盖 WebView2 参数，便于排查
            let extra_args = std::env::var("MIAOSHELL_BROWSER_ARGS").ok();
            if let Some(args) = &extra_args {
                log::log(&format!("browser args override: {args}"));
            }

            let mut builder = tauri::WebviewWindowBuilder::new(
                app,
                "main",
                tauri::WebviewUrl::App("index.html".into()),
            )
            .title("miaoshell")
            .inner_size(1080.0, 720.0)
            .min_inner_size(860.0, 560.0)
            .center();

            if let Some(args) = extra_args {
                builder = builder.additional_browser_args(&args);
            }

            // Tauri 在 Windows 上默认把 WebView2 数据目录放在 %LOCALAPPDATA%\<identifier>；
            // 那里写不进去时 create_dir_all 会失败，导致 "Failed to setup app: 拒绝访问"。
            // 这里显式指定到我们自己的、已经确认可写的数据目录下。
            let webview_dir = store::data_dir().join("webview");
            let _ = std::fs::create_dir_all(&webview_dir);
            log::log(&format!("webview data dir: {}", webview_dir.display()));
            builder = builder.data_directory(webview_dir);

            match builder.build() {
                Ok(_) => log::log("setup: window built OK"),
                Err(err) => {
                    log::log(&format!("setup: window build FAILED: {err}"));
                    return Err(err.into());
                }
            }

            Ok(())
        })
        .invoke_handler(tauri::generate_handler![
            commands::list_entries,
            commands::save_entry,
            commands::delete_entry,
            commands::run_entry,
            commands::open_dir,
            commands::get_settings,
            commands::save_settings,
            commands::install_shell,
            commands::app_info,
            commands::reveal_data,
            commands::pick_folder,
            pty::pty_spawn,
            pty::pty_write,
            pty::pty_resize,
            pty::pty_close,
        ])
        .run(tauri::generate_context!());

    match result {
        Ok(()) => log::log("run() exited normally"),
        Err(err) => log::log(&format!("run() FAILED: {err}")),
    }
}
