# kiss-desktop

Windows 桌面划词翻译。选中文字，按热键，浮窗显示译文。

> **0.3.0 起重写为原生 WinForms（.NET Framework 4.8）**：不再包含 Electron / Chromium / React。
> 后台常驻工作集约 15–35 MB（任务管理器「内存」通常 5–20 MB），启动即时、托盘待命。

![platform](https://img.shields.io/badge/platform-Windows-blue)
![license](https://img.shields.io/badge/license-GPL--3.0-green)
![runtime](https://img.shields.io/badge/runtime-.NET%20Framework%204.8-512BD4)
[![release](https://img.shields.io/github/v/release/txz990/kiss-desktop)](https://github.com/txz990/kiss-desktop/releases/latest)

## 下载

到 [Releases](https://github.com/txz990/kiss-desktop/releases/latest) 下载最新版：

- `kiss-desktop-0.3.0.exe` — 单文件免安装
- `kiss-desktop-0.3.0.exe.sha256` — SHA256 校验

需要 Windows 10 1903+ / Windows 11 与 .NET Framework 4.8（系统自带）。exe 未签名，首次运行可能触发 SmartScreen。

## 亮点

- **全局热键取词**：默认 `Alt+D`，可在设置里录制改键。用 `RegisterHotKey` 独占注册，
  前台程序收不到这个按键 —— 不会出现「Alt+D 同时打开浏览器地址栏」的问题。
- **三层取词**（优先不碰剪贴板、不模拟按键）：
  1. **UI Automation TextPattern**：Chrome / Edge / Electron / Office / UWP 等现代控件；
  2. **Win32 控件消息**：经典 Edit / RichEdit（`EM_GETSEL` + `WM_GETTEXT`）；
  3. **模拟复制兜底**：`Ctrl+C` + **剪贴板序列号**判断复制完成，之后还原原剪贴板。
- **无焦点浮窗**：显示时不抢焦点，20 秒自动收起；显示原文、译文、英/美音标。
  点「英 /…/」或「美 /…/」音标药丸即可用对应口音朗读；顶部只有设置 / 关闭。
- **翻译引擎**：
  - Google 免费接口（默认，失败后依次尝试 MyMemory、Index-Translate）；
  - 哔哩哔哩 [Index-Translate](https://github.com/bilibili/Index-Translate) 公共接口（无需 API Key）；
  - MyMemory 免费接口（单次 500 字符以内，有每日额度）；
  - 任意 **OpenAI 兼容**端点（Ollama / LM Studio / DeepSeek / OpenAI 等）。
- **单词音标与释义**：有道词典公开接口；点英/美音标药丸用系统 TTS 朗读。
- **开机自启动**（当前用户注册表，无需管理员）、**单实例**、托盘菜单「翻译剪贴板」兜底。
- 纯原生窗口，没有 GPU / 渲染进程，后台内存只有旧版的零头。

## 系统要求

- Windows 10 1903+ / Windows 11（64 位）
- **.NET Framework 4.8**（Windows 10/11 自带，无需安装）
- 构建需要 PowerShell 5.1+ 和系统自带的 `csc.exe`；**不需要 Node / npm**

## 构建与运行

```powershell
# 在仓库根目录
powershell -ExecutionPolicy Bypass -File scripts/build.ps1

# 产物：build\kiss-desktop.exe（约 90 KB，单文件）
build\kiss-desktop.exe
```

`package.json` 只提供命令别名：`npm run build` / `npm test` / `npm start`。

## 使用

1. 启动后程序驻留**系统托盘**。双击托盘图标或右键「设置」。
2. 在任意程序里选中文字，按热键（默认 `Alt+D`）。
3. 浮窗显示原文与译文；英文单词会显示英/美音标药丸，点药丸朗读；20 秒后自动收起。
4. 托盘右键菜单：
   - **设置**
   - **翻译剪贴板**：先 `Ctrl+C` 复制，再点这里；适合管理员程序 / 终端等取不到选区的场景
   - **开机自动启动**
   - **退出**

### 引擎配置

| 引擎 | 说明 |
|---|---|
| Google（默认） | 失败或限流（HTTP 429）时依次尝试 MyMemory、Index-Translate。程序会自动使用系统代理 / `HTTPS_PROXY`。 |
| MyMemory | 仅使用 MyMemory，有每日额度，适合短文本。 |
| 哔哩哔哩 Index-Translate | 直接使用官方公共接口（`Index-Translate-9B`），无需 API Key。Google 和 MyMemory 经常限流时可选。 |
| 自定义接口 | OpenAI 兼容，填 URL（通常以 `/v1/chat/completions` 结尾）、API Key、模型名。 |

目标语言默认「自动」：中文→英文，其它→中文；也可以在设置里固定为中文 / English / 日本語 等。

### 兼容性与限制

- **支持**：浏览器（Chrome / Edge / Firefox 等）、Electron 应用、Office、记事本、
  WinForms / Win32 输入框、多数现代应用。
- **管理员程序**：普通权限的本程序无法向高权限窗口注入输入。需要本程序也以管理员身份运行，
  或先用 `Ctrl+C` 复制，再用托盘菜单「翻译剪贴板」。
- **终端**：Windows Terminal / conhost / mintty 使用 `Ctrl+Shift+C`，PuTTY 使用 `Ctrl+Insert`；
  终端里关闭了复制快捷键时会失败。
- 完全不暴露选区、也不支持 `Ctrl+C` 的程序无法自动取词。
- 取词失败时托盘会给出原因；日志在 `%APPDATA%\kiss-desktop\app.log`。

## 诊断

```powershell
build\kiss-desktop.exe --selftest      # 热键 / UIA / 翻译 / 内存自检
build\kiss-desktop.exe --capture-test  # 读取当前前台选区的文字（写 %TEMP%\kiss-desktop-capture.txt）
build\kiss-desktop.exe --demo-popup    # 只显示一个示例浮窗，用于检查 UI

# 离线翻译测试（模拟限流、超时、取消和引擎切换）
powershell -ExecutionPolicy Bypass -File scripts/test-translation.ps1

# 完整本地测试（编译 + 离线翻译测试 + 自检 + 取词夹具）
powershell -ExecutionPolicy Bypass -File scripts/test.ps1
```

- 配置：`%APPDATA%\kiss-desktop\config.json`
- 日志：`%APPDATA%\kiss-desktop\app.log`
- 首次运行会尝试从旧 Electron 版的 `kiss-desktop.json` 迁移热键、引擎、自启动设置；旧文件保留。

## 内存实测

Windows 11、150% DPI：

- 空闲（仅托盘，60 秒定期回收工作集）：**工作集约 15–35 MB**，
  任务管理器「内存」（私有工作集）通常 **5–20 MB**
- 浮窗显示时：工作集约 **60 MB**
- 提交内存（Commit）约 25–60 MB，取决于是否打开过设置页 / 翻译接口

对比旧 Electron 版空闲约 **528 MB 工作集**（两个 Chromium 渲染进程 + GPU 进程 + 工具进程）。

## 隐私

- 无遥测、无账号。
- 默认模式依次将原文发送给 Google、MyMemory、哔哩哔哩 Index-Translate，获得译文后停止。单选 MyMemory、Index-Translate 或自定义接口时，翻译请求只发给所选服务。
- 符合词典查询条件的英文单词或短语还会发送给有道查询音标和释义。
- 自定义 API Key 保存在本机 `config.json`，只随自定义接口请求发送。

## 目录结构

```
app/             C# 源码（主程序、取词、翻译、UI）
tests/           翻译回归测试、取词测试夹具
scripts/         构建 / 测试脚本
assets/          图标
build/           编译产物（不提交）
```

## 从 0.2.x 升级

0.3.0 是原生重写，旧 Electron 版已被替换。首次运行会读取
`%APPDATA%\kiss-desktop\kiss-desktop.json`，迁移热键、引擎、自启动等设置，原文件保留不删。

> 旧版默认的有道 / 微软免费端点已失效，迁移时统一改为 Google；
> 可在设置里切换 MyMemory 或自定义接口。

## License

[GPL-3.0](LICENSE)。翻译功能最初参考 [kiss-translator](https://github.com/fishjar/kiss-translator) 的思路；
0.3.0 为独立原生实现。
