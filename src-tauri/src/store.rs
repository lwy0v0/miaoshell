use crate::model::{Entry, Settings};
use std::fs;
use std::path::PathBuf;

pub fn data_dir() -> PathBuf {
    let base = std::env::var_os("APPDATA")
        .map(PathBuf::from)
        .unwrap_or_else(std::env::temp_dir);
    base.join("miaoshell")
}

pub fn entries_path() -> PathBuf {
    data_dir().join("entries.json")
}

pub fn settings_path() -> PathBuf {
    data_dir().join("settings.json")
}

pub fn shell_script_path() -> PathBuf {
    data_dir().join("shell").join("ms.ps1")
}

pub struct Store {
    pub entries: Vec<Entry>,
    pub settings: Settings,
}

impl Store {
    pub fn load() -> Self {
        let entries = fs::read_to_string(entries_path())
            .ok()
            .and_then(|s| serde_json::from_str::<Vec<Entry>>(&s).ok())
            .unwrap_or_default();
        let settings = fs::read_to_string(settings_path())
            .ok()
            .and_then(|s| serde_json::from_str::<Settings>(&s).ok())
            .unwrap_or_default();
        Self { entries, settings }
    }

    pub fn save_entries(&self) -> Result<(), String> {
        write_json(&entries_path(), &self.entries)
    }

    pub fn save_settings(&self) -> Result<(), String> {
        write_json(&settings_path(), &self.settings)
    }

    pub fn find(&self, key: &str) -> Option<&Entry> {
        self.entries
            .iter()
            .find(|e| e.id == key || e.name.eq_ignore_ascii_case(key))
    }

    /// 先精确匹配，再按名称前缀匹配（唯一命中才算），方便在终端少打字。
    pub fn resolve(&self, key: &str) -> Result<&Entry, String> {
        if let Some(e) = self.find(key) {
            return Ok(e);
        }
        let lower = key.to_lowercase();
        let hits: Vec<&Entry> = self
            .entries
            .iter()
            .filter(|e| e.name.to_lowercase().starts_with(&lower))
            .collect();
        match hits.len() {
            0 => Err(format!("没有找到启动项: {key}")),
            1 => Ok(hits[0]),
            _ => Err(format!(
                "「{key}」匹配到多个启动项: {}",
                hits.iter()
                    .map(|e| e.name.clone())
                    .collect::<Vec<_>>()
                    .join(", ")
            )),
        }
    }
}

pub fn write_json<T: serde::Serialize>(path: &PathBuf, value: &T) -> Result<(), String> {
    if let Some(parent) = path.parent() {
        fs::create_dir_all(parent).map_err(|e| format!("无法创建目录 {}: {e}", parent.display()))?;
    }
    let text = serde_json::to_string_pretty(value).map_err(|e| e.to_string())?;
    let tmp = path.with_extension("json.tmp");
    fs::write(&tmp, text).map_err(|e| format!("写入 {} 失败: {e}", tmp.display()))?;
    fs::rename(&tmp, path).map_err(|e| format!("覆盖 {} 失败: {e}", path.display()))?;
    Ok(())
}
