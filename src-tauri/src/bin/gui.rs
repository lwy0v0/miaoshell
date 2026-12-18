#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

use miaoshell::{commands, store, AppState};
use std::sync::Mutex;

fn main() {
    let state = store::Store::load();

    tauri::Builder::default()
        .manage(AppState(Mutex::new(state)))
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
        ])
        .run(tauri::generate_context!())
        .expect("启动 miaoshell 界面失败");
}
