# miaoshell

Windows 上的**快捷命令启动器**：把常去的项目目录和要跑的命令存成一条「启动项」，
然后在终端里一条命令直达，或用界面管理。

- `ms 名称` —— 在当前 PowerShell 窗口里 `cd` 到该目录并执行命令（支持名称前缀）
- `ms 名称 -New` —— 在新标签页 / 新窗口里跑
- `ms -Add 名称 命令` —— 把当前目录登记为启动项
- `ms -List` / `ms -Remove 名称` / `ms -Init` / `ms -Help`
- `ms` —— 打开界面

## 技术栈

| 部分 | 用什么 |
|---|---|
| 界面 | **Tauri 2 + Vue 3 + TypeScript + Vite** |
| 命令行 | Rust（`miaoshell.exe`） |
| shell 集成 | PowerShell 脚本（`ms` 函数） |

两个可执行文件：

| 文件 | 说明 |
|---|---|
| `miaoshell-gui.exe` | Tauri 界面（标准 GUI 子系统，`windows_subsystem = "windows"`） |
| `miaoshell.exe` | 命令行：`list / add / remove / run / init / where / __resolve / __names` |

`miaoshell.exe` 不带参数时会启动 `miaoshell-gui.exe`。

## 开发

```powershell
npm install                # 若 npm 默认缓存目录不可写：npm install --cache .npm-cache
npm run build              # vue-tsc + vite build → dist/
cd src-tauri
cargo build --release --features custom-protocol
# 生成 target/release/miaoshell-gui.exe 和 miaoshell.exe
```

> `--features custom-protocol` 不能省：Tauri 2 用这个特性区分生产/开发模式，不带它时窗口会去加载
> `devUrl`（127.0.0.1:1420），生产包就会显示“无法访问此页面 / 拒绝连接”。用 `tauri build` 时 CLI 会自动加。

也可以 `npm run dev` 起 Vite 开发服务器，然后 `cargo tauri dev`（需要 `@tauri-apps/cli`）。

## 数据

- 启动项：`%APPDATA%\miaoshell\entries.json`（写不进去时会退到 exe 旁边的 `miaoshell-data\`）
- 设置：`%APPDATA%\miaoshell\settings.json`
- shell 脚本：`%APPDATA%\miaoshell\shell\ms.ps1`

## 目录结构

```
src/                  Vue 前端
  App.vue             主界面（启动项列表 + 设置 + 编辑弹窗）
  api.ts              调用 Tauri invoke
  types.ts
  styles.css
src-tauri/            Rust 后端
  src/
    bin/gui.rs        Tauri 界面入口（GUI 子系统）
    main.rs           命令行入口（控制台子系统）
    commands.rs       Tauri 命令
    cli.rs            CLI 子命令
    init.rs           生成 PowerShell 集成（ms.ps1）并写入 $PROFILE
    launcher.rs       启动条目（Windows Terminal / powershell / cmd）
    store.rs          JSON 读写（原子写入）
    model.rs          Entry / Settings
  tauri.conf.json
```

## 注意

- 命令在「当前窗口」模式下由 PowerShell 的 `Invoke-Expression` 执行，请写 PowerShell 语法
  （PS 5.1 不支持 `&&`，多条命令用 `;` 连接）。
- 条目名称不能包含空格。
