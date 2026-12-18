use std::fs::{self, OpenOptions};
use std::io::Write;
use std::path::PathBuf;
use std::sync::Mutex;
use std::time::{SystemTime, UNIX_EPOCH};

static LOCK: Mutex<()> = Mutex::new(());

/// 日志候选位置：%APPDATA%\miaoshell\app.log → exe 同目录 app.log → 临时目录 app.log。
fn candidates() -> Vec<PathBuf> {
    let mut paths = Vec::new();

    if let Some(base) = std::env::var_os("APPDATA") {
        paths.push(PathBuf::from(base).join("miaoshell").join("app.log"));
    }
    if let Ok(exe) = std::env::current_exe() {
        if let Some(parent) = exe.parent() {
            paths.push(parent.join("app.log"));
        }
    }
    paths.push(std::env::temp_dir().join("miaoshell-app.log"));

    paths
}

/// 当前实际能写的日志路径（给界面显示用）。
pub fn log_path() -> PathBuf {
    for path in candidates() {
        if let Some(parent) = path.parent() {
            let _ = fs::create_dir_all(parent);
        }
        if let Ok(mut f) = OpenOptions::new().create(true).append(true).open(&path) {
            let _ = f.write_all(b"");
            return path;
        }
    }
    candidates().pop().unwrap_or_else(|| PathBuf::from("app.log"))
}

fn stamp() -> String {
    let ms = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_millis())
        .unwrap_or(0);
    let secs = ms / 1000;
    let millis = ms % 1000;
    let h = (secs / 3600) % 24;
    let m = (secs / 60) % 60;
    let s = secs % 60;
    format!("{:02}:{:02}:{:02}.{:03}", h, m, s, millis)
}

pub fn log(message: &str) {
    let _guard = LOCK.lock();
    for path in candidates() {
        if let Some(parent) = path.parent() {
            let _ = fs::create_dir_all(parent);
        }
        if let Ok(mut file) = OpenOptions::new().create(true).append(true).open(&path) {
            let _ = writeln!(file, "[{}] {}", stamp(), message);
            return;
        }
    }
}
