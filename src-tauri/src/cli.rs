use crate::model::{ascii_json, now_ms, Entry};
use crate::store::{self, Store};
use crate::{init, launcher};
use serde_json::json;

pub fn help_text() -> String {
    format!(
        "miaoshell {} — Windows 快捷命令启动器\n\
\n\
终端集成（装好 PowerShell 集成后可用）:\n\
  ms                      打开图形界面\n\
  ms <名称>                在当前窗口 cd 到目录并执行命令（支持名称前缀）\n\
  ms <名称> -New           在新标签页 / 新窗口中运行\n\
  ms -List                列出所有启动项\n\
  ms -Add <名称> [命令]    把当前目录登记为启动项\n\
  ms -Remove <名称>        删除启动项\n\
  ms -Init                安装 / 重装 PowerShell 集成\n\
\n\
直接调用:\n\
  miaoshell gui                        打开图形界面\n\
  miaoshell list [--json]              列出启动项\n\
  miaoshell add <名称> [命令] [--dir <目录>] [--desc <描述>] [--tag a,b]\n\
  miaoshell remove <名称>              删除启动项\n\
  miaoshell run <名称> [--window|--tab] [--dry]   新标签页 / 新窗口运行\n\
  miaoshell init [--print] [--profile <路径>]     安装 PowerShell 集成\n\
  miaoshell where                      显示数据文件与程序路径\n\
  miaoshell --version / --help\n",
        env!("CARGO_PKG_VERSION")
    )
}

pub fn run(args: &[String]) -> Result<i32, String> {
    let first = args[0].as_str();
    let rest = &args[1..];
    match first {
        "list" | "ls" => cmd_list(rest),
        "add" => cmd_add(rest),
        "remove" | "rm" | "delete" => cmd_remove(rest),
        "run" | "open" => cmd_run(rest),
        "__resolve" => cmd_resolve(rest),
        "__names" => cmd_names(),
        "init" => init::cmd_init(rest),
        "where" | "info" => cmd_where(),
        "-h" | "--help" | "help" => {
            print!("{}", help_text());
            Ok(0)
        }
        "-V" | "--version" | "version" => {
            println!("miaoshell {}", env!("CARGO_PKG_VERSION"));
            Ok(0)
        }
        other => Err(format!("未知命令: {other}（用 --help 查看用法）")),
    }
}

fn cmd_list(rest: &[String]) -> Result<i32, String> {
    let store = Store::load();
    if rest.iter().any(|a| a == "--json") {
        let value = serde_json::to_value(&store.entries).map_err(|e| e.to_string())?;
        println!("{}", ascii_json(&value));
        return Ok(0);
    }
    if store.entries.is_empty() {
        println!("还没有任何启动项。用 `miaoshell add <名称> <命令>` 或打开界面新建。");
        return Ok(0);
    }
    let mut list: Vec<&Entry> = store.entries.iter().collect();
    list.sort_by(|a, b| {
        b.pin
            .cmp(&a.pin)
            .then(a.name.to_lowercase().cmp(&b.name.to_lowercase()))
    });
    let width = list
        .iter()
        .map(|e| e.name.chars().count())
        .max()
        .unwrap_or(2)
        .max(4);
    println!("{:<width$}  {}", "名称", "目录 / 命令", width = width);
    println!("{}", "-".repeat(width + 32));
    for e in list {
        let target = if e.command.is_empty() {
            e.dir.clone()
        } else {
            format!("{}  > {}", e.dir, e.command)
        };
        println!("{:<width$}  {}", e.name, target, width = width);
    }
    Ok(0)
}

fn cmd_add(rest: &[String]) -> Result<i32, String> {
    let mut positional: Vec<String> = Vec::new();
    let mut dir: Option<String> = None;
    let mut desc = String::new();
    let mut tags: Vec<String> = Vec::new();
    let mut category = String::new();
    let mut i = 0;
    while i < rest.len() {
        match rest[i].as_str() {
            "--dir" => {
                dir = rest.get(i + 1).cloned();
                i += 2;
            }
            "--cat" | "--category" => {
                category = rest.get(i + 1).cloned().unwrap_or_default();
                i += 2;
            }
            "--desc" => {
                desc = rest.get(i + 1).cloned().unwrap_or_default();
                i += 2;
            }
            "--tag" => {
                tags = rest
                    .get(i + 1)
                    .map(|s| {
                        s.split(',')
                            .map(|x| x.trim().to_string())
                            .filter(|x| !x.is_empty())
                            .collect()
                    })
                    .unwrap_or_default();
                i += 2;
            }
            other => {
                positional.push(other.to_string());
                i += 1;
            }
        }
    }

    if positional.is_empty() {
        return Err("用法: miaoshell add <名称> [命令] [--dir <目录>] [--desc <描述>] [--tag a,b]".into());
    }
    let name = positional[0].clone();
    if name.chars().any(|c| c.is_whitespace()) {
        return Err("名称不能包含空格".into());
    }
    let command = if positional.len() > 1 {
        positional[1..].join(" ")
    } else {
        String::new()
    };
    let dir = match dir {
        Some(d) => d,
        None => std::env::current_dir()
            .map_err(|e| e.to_string())?
            .display()
            .to_string(),
    };

    let mut store = Store::load();
    let now = now_ms();
    if let Some(existing) = store
        .entries
        .iter_mut()
        .find(|e| e.name.eq_ignore_ascii_case(&name))
    {
        existing.dir = dir.clone();
        if !command.is_empty() {
            existing.command = command.clone();
        }
        if !desc.is_empty() {
            existing.description = desc.clone();
        }
        if !tags.is_empty() {
            existing.tags = tags.clone();
        }
        if !category.is_empty() {
            existing.category = category.clone();
        }
        existing.updated_at = now;
        let shown = existing.command.clone();
        store.save_entries()?;
        println!("已更新 {name} → {dir} {}", if shown.is_empty() { String::new() } else { format!("> {shown}") });
        return Ok(0);
    }

    let mut entry = Entry::new(&name, &dir, &command);
    entry.description = desc;
    entry.tags = tags;
    entry.category = category;
    entry.created_at = now;
    entry.updated_at = now;
    store.entries.push(entry);
    store.save_entries()?;
    println!("已添加 {name} → {dir} {}", if command.is_empty() { String::new() } else { format!("> {command}") });
    Ok(0)
}

fn cmd_remove(rest: &[String]) -> Result<i32, String> {
    let name = rest
        .first()
        .ok_or_else(|| "用法: miaoshell remove <名称>".to_string())?;
    let mut store = Store::load();
    let before = store.entries.len();
    store.entries.retain(|e| !e.name.eq_ignore_ascii_case(name) && e.id != *name);
    if store.entries.len() == before {
        return Err(format!("没有找到启动项: {name}"));
    }
    store.save_entries()?;
    println!("已删除 {name}");
    Ok(0)
}

fn cmd_run(rest: &[String]) -> Result<i32, String> {
    let name = rest
        .first()
        .ok_or_else(|| "用法: miaoshell run <名称> [--window|--tab] [--dry]".to_string())?;
    let dry = rest.iter().any(|a| a == "--dry");
    let window = rest.iter().any(|a| a == "--window");
    let mut store = Store::load();
    let entry = store.resolve(name)?.clone();
    let shown = launcher::launch(&entry, &store.settings, window, dry)?;
    if dry {
        println!("{shown}");
        return Ok(0);
    }
    if let Some(e) = store.entries.iter_mut().find(|e| e.id == entry.id) {
        e.use_count += 1;
        e.last_used_at = now_ms();
    }
    let _ = store.save_entries();
    Ok(0)
}

fn cmd_resolve(rest: &[String]) -> Result<i32, String> {
    let name = rest.first().ok_or_else(|| "缺少名称".to_string())?;
    let store = Store::load();
    let entry = store.resolve(name)?;
    let shell = if entry.shell.trim().is_empty() {
        store.settings.shell.clone()
    } else {
        entry.shell.clone()
    };
    let value = json!({
        "id": entry.id,
        "name": entry.name,
        "dir": entry.dir,
        "command": entry.command,
        "shell": shell,
        "description": entry.description,
        "tags": entry.tags,
    });
    println!("{}", ascii_json(&value));
    Ok(0)
}

fn cmd_names() -> Result<i32, String> {
    let store = Store::load();
    for e in &store.entries {
        println!("{}", e.name);
    }
    Ok(0)
}

fn cmd_where() -> Result<i32, String> {
    println!("程序:     {}", init::exe_path());
    println!("数据目录: {}", store::data_dir().display());
    println!("启动项:   {}", store::entries_path().display());
    println!("设置:     {}", store::settings_path().display());
    println!("Shell 脚本: {}", store::shell_script_path().display());
    match init::primary_profile() {
        Some(p) => println!("PowerShell 配置: {}", p.display()),
        None => println!("PowerShell 配置: 未找到"),
    }
    println!("集成状态: {}", if init::is_installed() { "已安装" } else { "未安装（在界面设置里或执行 miaoshell init）" });
    Ok(0)
}
