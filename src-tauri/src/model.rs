use serde::{Deserialize, Serialize};

pub fn now_ms() -> u64 {
    std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map(|d| d.as_millis() as u64)
        .unwrap_or(0)
}

fn default_shell() -> String {
    "powershell".into()
}
fn default_launch_mode() -> String {
    "tab".into()
}
fn default_theme() -> String {
    "dark".into()
}
fn default_true() -> bool {
    true
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct Entry {
    #[serde(default)]
    pub id: String,
    #[serde(default)]
    pub name: String,
    #[serde(default)]
    pub dir: String,
    #[serde(default)]
    pub command: String,
    #[serde(default)]
    pub description: String,
    #[serde(default)]
    pub tags: Vec<String>,
    #[serde(default = "default_shell")]
    pub shell: String,
    #[serde(default)]
    pub category: String,
    #[serde(default)]
    pub pin: bool,
    #[serde(default)]
    pub use_count: u32,
    #[serde(default)]
    pub last_used_at: u64,
    #[serde(default)]
    pub created_at: u64,
    #[serde(default)]
    pub updated_at: u64,
}

impl Entry {
    pub fn new(name: &str, dir: &str, command: &str) -> Self {
        let now = now_ms();
        Self {
            id: format!("e{:x}{:x}", now, name.len()),
            name: name.to_string(),
            dir: dir.to_string(),
            command: command.to_string(),
            description: String::new(),
            tags: Vec::new(),
            shell: String::new(),
            category: String::new(),
            pin: false,
            use_count: 0,
            last_used_at: 0,
            created_at: now,
            updated_at: now,
        }
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct Settings {
    #[serde(default = "default_launch_mode")]
    pub launch_mode: String,
    #[serde(default = "default_shell")]
    pub shell: String,
    #[serde(default = "default_theme")]
    pub theme: String,
    #[serde(default = "default_true")]
    pub use_windows_terminal: bool,
}

impl Default for Settings {
    fn default() -> Self {
        Self {
            launch_mode: "tab".into(),
            shell: "powershell".into(),
            theme: "dark".into(),
            use_windows_terminal: true,
        }
    }
}

/// 把 JSON 序列化成纯 ASCII（非 ASCII 字符转成 \\uXXXX）。
/// 这样即使控制台代码页不是 UTF-8，PowerShell 也能原样解析。
pub fn ascii_json(value: &serde_json::Value) -> String {
    let raw = value.to_string();
    let mut out = String::with_capacity(raw.len());
    for ch in raw.chars() {
        if ch.is_ascii() {
            out.push(ch);
        } else {
            let cp = ch as u32;
            if cp <= 0xFFFF {
                out.push_str(&format!("\\u{:04x}", cp));
            } else {
                let v = cp - 0x10000;
                let hi = 0xD800 + (v >> 10);
                let lo = 0xDC00 + (v & 0x3FF);
                out.push_str(&format!("\\u{:04x}\\u{:04x}", hi, lo));
            }
        }
    }
    out
}
