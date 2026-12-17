use crate::launcher::which;
use crate::store;
use std::fs;
use std::path::PathBuf;
use std::process::Command;

pub const MARK_START: &str = "# >>> miaoshell >>>";
pub const MARK_END: &str = "# <<< miaoshell <<<";

pub fn exe_path() -> String {
    std::env::current_exe()
        .map(|p| p.display().to_string())
        .unwrap_or_else(|_| "miaoshell.exe".into())
}

fn ps_quote(s: &str) -> String {
    s.replace('\'', "''")
}

pub fn script_text(exe: &str) -> String {
    TEMPLATE.replace("__EXE__", &ps_quote(exe))
}

fn detect_profile(program: &str) -> Option<PathBuf> {
    let out = Command::new(program)
        .args(["-NoProfile", "-Command", "Write-Output $PROFILE"])
        .output()
        .ok()?;
    let text = String::from_utf8_lossy(&out.stdout).trim().to_string();
    if text.is_empty() {
        None
    } else {
        Some(PathBuf::from(text))
    }
}

pub fn target_profiles(explicit: Option<&str>) -> Vec<PathBuf> {
    if let Some(p) = explicit {
        return vec![PathBuf::from(p)];
    }
    let mut out: Vec<PathBuf> = Vec::new();
    if let Some(p) = detect_profile("powershell.exe") {
        out.push(p);
    }
    if which("pwsh.exe").is_some() {
        if let Some(p) = detect_profile("pwsh.exe") {
            if !out.contains(&p) {
                out.push(p);
            }
        }
    }
    if out.is_empty() {
        if let Some(user) = std::env::var_os("USERPROFILE") {
            out.push(
                PathBuf::from(user)
                    .join("Documents")
                    .join("WindowsPowerShell")
                    .join("Microsoft.PowerShell_profile.ps1"),
            );
        }
    }
    out
}

pub fn primary_profile() -> Option<PathBuf> {
    target_profiles(None).into_iter().next()
}

fn patch_profile(profile: &PathBuf, script: &PathBuf) -> Result<(), String> {
    if let Some(parent) = profile.parent() {
        fs::create_dir_all(parent).map_err(|e| format!("无法创建目录 {}: {e}", parent.display()))?;
    }

    let bytes = match fs::read(profile) {
        Ok(b) => b,
        Err(e) if e.kind() == std::io::ErrorKind::NotFound => Vec::new(),
        Err(e) => return Err(format!("无法读取 {}: {e}", profile.display())),
    };

    let script_str = ps_quote(&script.display().to_string());
    let block = format!(
        "{MARK_START}\r\nif (Test-Path -LiteralPath '{script_str}') {{ . '{script_str}' }}\r\n{MARK_END}\r\n"
    );

    let (has_bom, body) = if bytes.starts_with(&[0xEF, 0xBB, 0xBF]) {
        (true, &bytes[3..])
    } else {
        (false, &bytes[..])
    };

    // 已有标记就不重复写（兼容 GBK 等非 UTF-8 文件）
    let marker = MARK_START.as_bytes();
    if bytes.windows(marker.len()).any(|w| w == marker) {
        return Ok(());
    }

    let updated: Vec<u8> = match std::str::from_utf8(body) {
        Ok(existing) => {
            let mut s = existing.to_string();
            if !s.is_empty() && !s.ends_with('\n') {
                s.push_str("\r\n");
            }
            s.push_str(&block);
            s.into_bytes()
        }
        Err(_) => {
            // 非 UTF-8（多半是 GBK）：只做字节级追加，绝不重写已有内容
            let mut v = body.to_vec();
            if !v.is_empty() && !v.ends_with(b"\n") {
                v.extend_from_slice(b"\r\n");
            }
            v.extend_from_slice(block.as_bytes());
            v
        }
    };

    let mut out: Vec<u8> = Vec::with_capacity(updated.len() + 3);
    if has_bom {
        out.extend_from_slice(&[0xEF, 0xBB, 0xBF]);
    }
    out.extend_from_slice(&updated);

    fs::write(profile, out).map_err(|e| format!("写入 {} 失败: {e}", profile.display()))?;
    Ok(())
}

pub fn install(explicit_profile: Option<String>) -> Result<String, String> {
    let exe = exe_path();
    let text = script_text(&exe);
    let script_path = store::shell_script_path();
    if let Some(parent) = script_path.parent() {
        fs::create_dir_all(parent).map_err(|e| format!("无法创建目录 {}: {e}", parent.display()))?;
    }
    // PowerShell 5.1 按 ANSI 读取无 BOM 的 .ps1，中文会乱码 —— 必须写 UTF-8 BOM
    let mut content = Vec::with_capacity(text.len() + 3);
    content.extend_from_slice(&[0xEF, 0xBB, 0xBF]);
    content.extend_from_slice(text.as_bytes());
    fs::write(&script_path, content).map_err(|e| format!("写入 {} 失败: {e}", script_path.display()))?;

    let profiles = target_profiles(explicit_profile.as_deref());
    if profiles.is_empty() {
        return Err("没有找到 PowerShell 配置文件路径".into());
    }
    let mut touched: Vec<String> = Vec::new();
    for p in &profiles {
        patch_profile(p, &script_path)?;
        touched.push(p.display().to_string());
    }
    Ok(touched.join("\n"))
}

pub fn is_installed() -> bool {
    if !store::shell_script_path().is_file() {
        return false;
    }
    let marker = MARK_START.as_bytes();
    target_profiles(None).iter().any(|p| {
        fs::read(p)
            .map(|b| b.windows(marker.len()).any(|w| w == marker))
            .unwrap_or(false)
    })
}

pub fn cmd_init(rest: &[String]) -> Result<i32, String> {
    let print_only = rest.iter().any(|a| a == "--print");
    let mut profile: Option<String> = None;
    let mut i = 0;
    while i < rest.len() {
        if rest[i] == "--profile" {
            profile = rest.get(i + 1).cloned();
            i += 2;
            continue;
        }
        i += 1;
    }
    if print_only {
        print!("{}", script_text(&exe_path()));
        return Ok(0);
    }
    let touched = install(profile)?;
    println!("已写入 shell 脚本: {}", store::shell_script_path().display());
    println!("已更新 PowerShell 配置文件:");
    for line in touched.lines() {
        println!("  {line}");
    }
    println!("新开一个 PowerShell 窗口，或执行 `. $PROFILE` 使其生效。");
    Ok(0)
}

const TEMPLATE: &str = r##"# miaoshell PowerShell 集成
# 由 `ms -Init` / `miaoshell init` 生成；重新运行即可覆盖更新。

$global:__MsExe = '__EXE__'

function __MsStartGui {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $global:__MsExe
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    [void][System.Diagnostics.Process]::Start($psi)
}

function ms {
    [CmdletBinding()]
    param(
        [Parameter(Position = 0, ValueFromRemainingArguments = $true)]
        [string[]]$Rest,
        [switch]$New,
        [switch]$Window,
        [switch]$Gui,
        [switch]$List,
        [switch]$Init,
        [switch]$Add,
        [switch]$Remove,
        [switch]$Help
    )

    $exe = $global:__MsExe

    if ($Init)   { & $exe init --profile $PROFILE; return }
    if ($List)   { & $exe list; return }
    if ($Add)    { & $exe add @Rest; return }
    if ($Remove) { & $exe remove @Rest; return }
    if ($Help)   { & $exe --help; return }

    $hasName = ($Rest -and $Rest.Count -ge 1)
    if ($Gui -or -not $hasName) {
        __MsStartGui
        return
    }

    $name  = $Rest[0]
    $extra = @()
    if ($Rest.Count -gt 1) { $extra = @($Rest[1..($Rest.Count - 1)]) }

    if ($New -or $Window) {
        $a = @('run', $name)
        if ($extra.Count -gt 0) { $a += $extra }
        if ($Window) { $a += '--window' } else { $a += '--tab' }
        & $exe @a
        return
    }
    if ($extra.Count -gt 0) {
        & $exe run $name @extra
        return
    }

    $prev = [Console]::OutputEncoding
    try {
        [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
        $json = & $exe __resolve $name
    } finally {
        [Console]::OutputEncoding = $prev
    }
    if ($LASTEXITCODE -ne 0) { return }

    $info = $null
    try { $info = $json | ConvertFrom-Json } catch { Write-Warning "miaoshell: 解析 $name 失败"; return }
    if (-not $info) { return }

    if ($info.dir) {
        if (Test-Path -LiteralPath $info.dir) {
            Set-Location -LiteralPath $info.dir
        } else {
            Write-Warning "miaoshell: 目录不存在: $($info.dir)"
            return
        }
    }
    if ($info.command) {
        Write-Host ("> " + $info.command) -ForegroundColor DarkGray
        Invoke-Expression $info.command
    }
}

Register-ArgumentCompleter -Native -CommandName ms -ScriptBlock {
    param($wordToComplete, $commandAst, $cursorPosition)
    $exe = $global:__MsExe
    if (-not $exe) { return }
    $prev = [Console]::OutputEncoding
    try {
        [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
        $names = & $exe __names 2>$null
    } finally {
        [Console]::OutputEncoding = $prev
    }
    foreach ($n in $names) {
        if ($n -and $n.StartsWith($wordToComplete)) {
            [System.Management.Automation.CompletionResult]::new($n, $n, 'ParameterValue', $n)
        }
    }
}

function msg { __MsStartGui }
function msl { & $global:__MsExe list }
"##;
