use crate::model::{now_ms, Entry, Settings};
use crate::store::{self, Store};
use crate::{init, launcher, AppState};
use serde::Serialize;
use tauri::State;

fn lock<'a>(state: &'a State<'_, AppState>) -> Result<std::sync::MutexGuard<'a, Store>, String> {
    state.0.lock().map_err(|_| "状态被破坏".to_string())
}

#[derive(Serialize)]
pub struct AppInfo {
    pub version: String,
    pub exe: String,
    pub data_file: String,
    pub data_dir: String,
    pub shell_script: String,
    pub profile: String,
    pub shell_installed: bool,
    pub wt_available: bool,
}

#[tauri::command]
pub fn list_entries(state: State<AppState>) -> Result<Vec<Entry>, String> {
    crate::log::log("cmd list_entries (frontend is running)");
    Ok(lock(&state)?.entries.clone())
}

#[tauri::command]
pub fn save_entry(state: State<AppState>, mut entry: Entry) -> Result<Entry, String> {
    let mut store = lock(&state)?;

    entry.name = entry.name.trim().to_string();
    entry.dir = entry.dir.trim().to_string();
    entry.command = entry.command.trim().to_string();
    entry.description = entry.description.trim().to_string();
    entry.category = entry.category.trim().to_string();
    entry.tags = entry
        .tags
        .iter()
        .map(|t| t.trim().to_string())
        .filter(|t| !t.is_empty())
        .collect();

    if entry.name.is_empty() {
        return Err("名称不能为空".into());
    }
    if entry.name.chars().any(|c| c.is_whitespace()) {
        return Err("名称不能包含空格".into());
    }
    if entry.dir.is_empty() {
        return Err("目录不能为空".into());
    }

    let now = now_ms();
    if entry.id.is_empty() {
        if store
            .entries
            .iter()
            .any(|e| e.name.eq_ignore_ascii_case(&entry.name))
        {
            return Err(format!("名称已存在: {}", entry.name));
        }
        entry.id = format!("e{:x}{:x}", now, store.entries.len() + 1);
        entry.created_at = now;
    } else if store
        .entries
        .iter()
        .any(|e| e.id != entry.id && e.name.eq_ignore_ascii_case(&entry.name))
    {
        return Err(format!("名称已存在: {}", entry.name));
    }

    entry.updated_at = now;

    match store.entries.iter_mut().find(|e| e.id == entry.id) {
        Some(slot) => *slot = entry.clone(),
        None => store.entries.push(entry.clone()),
    }
    store.save_entries()?;
    Ok(entry)
}

#[tauri::command]
pub fn delete_entry(state: State<AppState>, id: String) -> Result<(), String> {
    let mut store = lock(&state)?;
    let before = store.entries.len();
    store.entries.retain(|e| e.id != id);
    if store.entries.len() == before {
        return Err("条目不存在".into());
    }
    store.save_entries()?;
    Ok(())
}

#[tauri::command]
pub fn run_entry(state: State<AppState>, id: String, mode: Option<String>) -> Result<String, String> {
    let mut store = lock(&state)?;
    let entry = store
        .entries
        .iter()
        .find(|e| e.id == id)
        .cloned()
        .ok_or_else(|| "条目不存在".to_string())?;

    let window = mode.as_deref() == Some("window");
    let shown = launcher::launch(&entry, &store.settings, window, false)?;

    if let Some(e) = store.entries.iter_mut().find(|e| e.id == id) {
        e.use_count += 1;
        e.last_used_at = now_ms();
    }
    let _ = store.save_entries();

    Ok(shown)
}

#[tauri::command]
pub fn open_dir(state: State<AppState>, id: String) -> Result<(), String> {
    let store = lock(&state)?;
    let entry = store
        .entries
        .iter()
        .find(|e| e.id == id)
        .ok_or_else(|| "条目不存在".to_string())?;
    launcher::open_folder(&entry.dir)
}

#[tauri::command]
pub fn get_settings(state: State<AppState>) -> Result<Settings, String> {
    Ok(lock(&state)?.settings.clone())
}

#[tauri::command]
pub fn save_settings(state: State<AppState>, settings: Settings) -> Result<Settings, String> {
    let mut store = lock(&state)?;
    store.settings = settings;
    store.save_settings()?;
    Ok(store.settings.clone())
}

#[tauri::command]
pub fn install_shell() -> Result<String, String> {
    init::install(None)
}

#[tauri::command]
pub fn app_info() -> AppInfo {
    crate::log::log("cmd app_info (frontend is running)");
    let profile = init::primary_profile()
        .map(|p| p.display().to_string())
        .unwrap_or_else(|| "未找到".into());

    AppInfo {
        version: env!("CARGO_PKG_VERSION").into(),
        exe: init::exe_path(),
        data_file: store::entries_path().display().to_string(),
        data_dir: store::data_dir().display().to_string(),
        shell_script: store::shell_script_path().display().to_string(),
        profile,
        shell_installed: init::is_installed(),
        wt_available: launcher::wt_available(),
    }
}

#[tauri::command]
pub fn reveal_data() -> Result<(), String> {
    launcher::open_folder(&store::data_dir().display().to_string())
}

#[tauri::command]
pub fn pick_folder() -> Result<Option<String>, String> {
    launcher::pick_folder()
}
