use crate::model::{Entry, Settings};
use std::path::PathBuf;
use std::process::Command;

pub fn which(name: &str) -> Option<PathBuf> {
    let path = std::env::var_os("PATH")?;
    for dir in std::env::split_paths(&path) {
        let candidate = dir.join(name);
        if candidate.is_file() {
            return Some(candidate);
        }
    }
    None
}

pub fn wt_available() -> bool {
    which("wt.exe").is_some()
}

pub fn shell_exe(kind: &str) -> &'static str {
    match kind {
        "pwsh" => "pwsh.exe",
        "cmd" => "cmd.exe",
        _ => "powershell.exe",
    }
}

pub struct LaunchPlan {
    pub program: String,
    pub args: Vec<String>,
    pub via_terminal: bool,
}

pub fn plan(entry: &Entry, settings: &Settings, force_window: bool) -> LaunchPlan {
    let dir = if entry.dir.trim().is_empty() {
        ".".to_string()
    } else {
        entry.dir.trim().to_string()
    };
    let shell = if entry.shell.trim().is_empty() {
        settings.shell.clone()
    } else {
        entry.shell.trim().to_string()
    };
    let window = force_window || settings.launch_mode == "window";
    let command = entry.command.trim().to_string();
    let sh = shell_exe(&shell);

    if settings.use_windows_terminal && wt_available() {
        let mut args: Vec<String> = vec![
            "-w".into(),
            if window { "-1".into() } else { "0".into() },
            "new-tab".into(),
            "--title".into(),
            entry.name.clone(),
            "-d".into(),
            dir,
            sh.to_string(),
        ];
        if shell == "cmd" {
            if !command.is_empty() {
                args.push("/K".into());
                args.push(command);
            }
        } else {
            args.push("-NoExit".into());
            if !command.is_empty() {
                args.push("-Command".into());
                args.push(command);
            }
        }
        return LaunchPlan {
            program: which("wt.exe")
                .map(|p| p.display().to_string())
                .unwrap_or_else(|| "wt.exe".into()),
            args,
            via_terminal: true,
        };
    }

    let full = if shell == "cmd" {
        let mut s = format!("cd /d \"{dir}\"");
        if !command.is_empty() {
            s.push_str(" && ");
            s.push_str(&command);
        }
        s
    } else {
        let mut s = format!("Set-Location -LiteralPath '{}'", dir.replace('\'', "''"));
        if !command.is_empty() {
            s.push_str("; ");
            s.push_str(&command);
        }
        s
    };

    let args = if shell == "cmd" {
        vec!["/K".into(), full]
    } else {
        vec!["-NoExit".into(), "-Command".into(), full]
    };

    LaunchPlan {
        program: sh.to_string(),
        args,
        via_terminal: false,
    }
}

pub fn render(p: &LaunchPlan) -> String {
    let mut s = p.program.clone();
    for a in &p.args {
        if a.contains(' ') || a.contains('\t') {
            s.push_str(&format!(" \"{a}\""));
        } else {
            s.push_str(&format!(" {a}"));
        }
    }
    s
}

pub fn launch(entry: &Entry, settings: &Settings, force_window: bool, dry: bool) -> Result<String, String> {
    let p = plan(entry, settings, force_window);
    let shown = render(&p);
    if dry {
        return Ok(shown);
    }
    let mut cmd = Command::new(&p.program);
    cmd.args(&p.args);
    #[cfg(windows)]
    {
        use std::os::windows::process::CommandExt;
        if !p.via_terminal {
            // 独立控制台窗口，避免占用当前终端
            cmd.creation_flags(0x0000_0010);
        }
    }
    cmd.spawn()
        .map_err(|e| format!("无法启动 {}: {e}", p.program))?;
    Ok(shown)
}

pub fn open_folder(dir: &str) -> Result<(), String> {
    let target = if dir.trim().is_empty() { "." } else { dir.trim() };
    Command::new("explorer.exe")
        .arg(target)
        .spawn()
        .map(|_| ())
        .map_err(|e| format!("无法打开目录: {e}"))
}

/// 用 Windows 系统自带的文件夹选择框（powershell + WinForms），不引入额外依赖。
pub fn pick_folder() -> Result<Option<String>, String> {
    let script = r#"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -AssemblyName System.Windows.Forms
$dlg = New-Object System.Windows.Forms.FolderBrowserDialog
$dlg.Description = '选择项目目录'
$dlg.ShowNewFolderButton = $true
$form = New-Object System.Windows.Forms.Form
$form.TopMost = $true
$result = $dlg.ShowDialog($form)
$form.Dispose()
if ($result -eq [System.Windows.Forms.DialogResult]::OK) { [Console]::Out.Write($dlg.SelectedPath) }
"#;

    let mut cmd = Command::new("powershell.exe");
    cmd.args(["-NoProfile", "-STA", "-Command", script]);
    #[cfg(windows)]
    {
        use std::os::windows::process::CommandExt;
        cmd.creation_flags(0x0800_0000); // CREATE_NO_WINDOW
    }
    let out = cmd
        .output()
        .map_err(|e| format!("无法打开目录选择框: {e}"))?;
    let text = String::from_utf8_lossy(&out.stdout).trim().to_string();
    if text.is_empty() {
        Ok(None)
    } else {
        Ok(Some(text))
    }
}
