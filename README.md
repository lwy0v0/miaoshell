# miaoshell

Windows 专用的**终端 + 快捷运行面板**。

主体是一个真终端：中间就是可交互的 PowerShell（ConPTY 伪控制台），可以正常敲命令干活。
右侧按分类（一般按项目）列出你保存的快捷运行项，点一下就在新标签里 `cd` 到项目并跑起来。
支持多标签终端，右侧还有终端列表。

同时它还提供一条 shell 命令 `ms`，在**你自己的** PowerShell 窗口里也能打开同一个快捷运行入口：

- `ms 名称` —— 在当前 PowerShell 窗口里 `cd` 到该目录并执行命令（支持名称前缀，少打字）
- `ms 名称 -New` —— 在新标签页 / 新窗口里跑
- `ms -Add 名称 命令` —— 把当前目录登记成启动项
- `ms -List` / `ms -Remove 名称` / `ms -Init` / `ms -Help`
- `ms` —— 打开 miaoshell 窗口

## 技术栈

| 部分 | 用什么 | 体积 |
|---|---|---|
| 命令行 + shell 集成 | Rust | `miaoshell.exe` ≈ 340 KB |
| 终端界面 | C# / .NET 10 + **WPF**，终端内核是 Windows **ConPTY** + 自写 VT 渲染 | `miaoshell-ui.exe` ≈ 270 KB |
| shell 集成脚本 | PowerShell（安装时生成） | 一个 `.ps1` |

**为什么不用 Tauri / Electron / xterm.js**：这些都依赖 Chromium。这台机器上 WebView2 的渲染进程会在启动几秒后崩溃
（`msedgewebview2.exe`，`msedge.dll` 异常码 `0x80000003`），窗口随之消失。WPF 是 Windows 原生的矢量界面，
不碰 Chromium，也不依赖任何浏览器运行时；终端用系统自带的 ConPTY，不需要额外依赖。

## 它是怎么工作的

| 调用方式 | 行为 |
|---|---|
| `miaoshell.exe <子命令>` | 走命令行分支 |
| `miaoshell.exe` | 拉起 `miaoshell-ui.exe` |
| `miaoshell-ui.exe` | 直接开界面 |

界面里的每个终端标签 = 一个 ConPTY 会话（`CreatePseudoConsole` 启动 `powershell.exe`），
输出是 VT 序列，由 `VtScreen` 解析成屏幕模型、`TerminalView` 画出来，键盘输入写回管道。

「cd 到目录」这件事**子进程无法改父 shell 的工作目录**，所以想要在**当前窗口**里切换目录，还得靠那一小段
PowerShell 集成（`ms` 函数）：它调用 `miaoshell.exe __resolve <名称>` 拿到目录，再在当前窗口 `Set-Location`，
然后执行条目里的命令。界面里的快捷运行不需要这个——它自己就是终端，直接开新标签执行。

## 使用

### 1. 首次使用

```powershell
# 命令行安装（推荐）
.\src-tauri\target\release\miaoshell.exe init

# 或者直接开界面，在「设置」里点「安装 PowerShell 集成」
.\src-tauri\target\release\miaoshell-ui.exe
```

装完重开一个 PowerShell 窗口（或 `. $PROFILE`）即可用 `ms`。

### 2. 添加启动项

在项目目录里直接登记：

```powershell
cd D:\data\vue\miaoshell
ms -Add myshell "pnpm dev"
```

或者：

```powershell
miaoshell add blog "code ." --dir D:\data\blog --tag 前端
```

或者界面里点「＋ 新建」。

### 3. 日常使用

```powershell
ms                     # 打开界面
ms miaoshell           # cd 到 miaoshell 目录并执行 pnpm dev
ms miaoshell -New      # 新标签页里跑
ms -List               # 列出所有启动项
ms -Init               # 重装 shell 集成
```

## CLI 参考

```
miaoshell gui                                   打开图形界面
miaoshell list [--json]                         列出启动项
miaoshell add <名称> [命令] [--dir <目录>] [--desc <描述>] [--tag a,b]
miaoshell remove <名称>                          删除启动项
miaoshell run <名称> [--window|--tab] [--dry]     新标签页 / 新窗口运行
miaoshell init [--print] [--profile <路径>]       安装 PowerShell 集成
miaoshell where                                 数据与程序路径
miaoshell --version / --help
```

## 数据位置

- 启动项：`%APPDATA%\miaoshell\entries.json`
- 设置：`%APPDATA%\miaoshell\settings.json`
- Shell 脚本：`%APPDATA%\miaoshell\shell\ms.ps1`

都是纯 JSON，可以直接编辑，也方便备份 / 版本管理。

设置里可切换：打开方式（新标签页 / 新窗口）、是否用 Windows Terminal、默认 Shell（powershell / pwsh / cmd）、主题（深色 / 浅色）。

## 构建

```powershell
# CLI
cd src-tauri
cargo build --release            # 产物: target/release/miaoshell.exe

# 界面
cd ui
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
# 把 publish 目录里的 miaoshell-ui.exe 复制到 src-tauri/target/release/（与 CLI 同目录）
```

两个 exe 必须放在同一目录。

## 目录结构

```
src-tauri/            Rust：命令行主体
  src/
    main.rs           入口：有参数=CLI，无参数=启动界面
    cli.rs            list / add / remove / run / __resolve / __names / init / where
    store.rs          JSON 读写（原子写入）
    launcher.rs       启动器（Windows Terminal / powershell / cmd）
    init.rs           生成 PowerShell 集成脚本并写入 $PROFILE
    model.rs          Entry / Settings
ui/                   C# WPF：终端界面
  App.xaml           调色板 + 控件样式
  MainWindow.xaml    终端标签栏 + 终端区 + 右侧快捷运行 / 终端列表
  EntryDialog.xaml   新建 / 编辑启动项（含分类）
  SettingsWindow.xaml 设置窗口
  Store.cs           与 CLI 共用的 entries.json / settings.json 读写
  Launcher.cs        生成 ConPTY 启动命令行（目录 + 命令）
  Theme.cs           深浅色切换
  ShellIntegration.cs  检测 / 安装 shell 集成（调用 miaoshell.exe init）
  Terminal/
    ConPty.cs        CreatePseudoConsole 封装：启动 shell、读写管道、Resize
    VtScreen.cs      VT 序列解析 + 屏幕模型（光标/颜色/擦除/滚动/历史）
    TerminalView.cs  WPF 渲染与键盘输入
```

## 注意

- PowerShell 5.1 默认不支持 `&&`，条目命令里请用 `;` 连接多条命令。
- 条目名称不能包含空格（`ms 名称` 靠位置参数匹配）。
- 命令在「当前窗口」模式下是在 PowerShell 里 `Invoke-Expression` 执行的，所以请写 PowerShell 语法。
- 「当前窗口」模式依赖 PowerShell 集成；没有集成时只能用 `ms 名称 -New` 这类新开窗口的方式。
