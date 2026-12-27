# Hotkey Customizer

轻量级 Windows 10/11 **F9–F12** 自定义热键与网络自动化工具（支持 OEM 免 FnLock 热键层及标准 Windows PC），内置单文件图形化安装与分键配置器 **`HotkeyCustomizer_Setup.exe`**。

## 主要特性

- **分键独立图形化配置（5 个分页）**：
  - `F9 键` / `F10 键` / `F11 键` / `F12 键`：每个按键独立选择动作模式（校园网 ⇄ 热点切换、Win+A 快速设置、Win+N 通知中心、屏幕方向旋转、启动程序/脚本/网址、自定义组合键、输入固定文本、屏蔽、恢复默认）及 `pass_modifiers`。
  - `通用与网络自动化`：开机自启（无 UAC / 无控制台黑框）、OEM 热键层模式 / 标准 F9–F12 拦截模式切换、插拔校园网网线自动切换、开机热点看门狗与等待秒数、防抖间隔及日志开关。
- **高 DPI 响应式界面与自定义背景**：显式 DPI 缩放与居中卡片布局（适配 100%–200% 缩放及高分屏最大化），内置渐变网格背景，支持导入自定义 `PNG/JPG/BMP` 壁纸并自动叠加可读性蒙版。
- **双通道热键与防抢键**：支持联想 `AppLaunch` / `UserDefinedKey`（保留标准 F1–F12）与 `WH_KEYBOARD_LL` 低级钩子；支持 250ms 防抖、管理员窗口响应及 GUI 程序自动降权启动（保留资源管理器拖拽文件功能）。
- **校园网 / 热点自动化**：
  - 全部校园网与热点参数存储在本地 `campus_config.json`，密码使用 Windows DPAPI（`LocalMachine`）加密，**零个人隐私硬编码**。
  - 插拔有线校园网自动切换：插线优先走有线线路（保持 Wi-Fi 连接）并认证；拔线自动连接热点。
  - 开机第 0 秒通过 `SYSTEM` 启动任务预屏蔽 Windows 强制门户浏览器弹窗，联网成功后自动恢复探测。
- **一键安装与彻底卸载**：自动备份原始 Lenovo 热键注册表项，卸载时可一键恢复默认设置。

## 快速使用

1. 前往 **Releases** 下载单文件 `HotkeyCustomizer_Setup.exe`（零外部依赖，直接双击运行）。
2. 在各按键分页中设置动作；如需校园网自动认证，在 **`F10 键`** 分页填写自己的校园网 SSID、热点 SSID、门户域名/IP 与账号密码。
3. 点击 **“一键安装 / 应用配置”**，按提示授权 UAC 即可在后台静默运行。
4. 后续随时可再次打开 `HotkeyCustomizer_Setup.exe` 或右键托盘 **`F`** 图标编辑 `config.ini`（保存即热更新）。

## 从源码编译

需要 Windows 10/11（自带 .NET Framework 4.8 `csc.exe`，无需安装 Visual Studio 或 .NET SDK）：

```cmd
:: 编译单文件图形化安装/配置器 -> dist\HotkeyCustomizer_Setup.exe
build_setup.cmd

:: 或仅编译主程序与 F12 桥接器 -> FKeyHub.exe / FKeyF12.exe
build.cmd
```

运行内置自检：

```cmd
dist\HotkeyCustomizer_Setup.exe --self-test
```

## 目录结构

| 路径 | 说明 |
|---|---|
| `src/` | `FKeyHub.exe` 与 `FKeyF12.exe` 源码（`Config.cs`、`ActionRunner.cs`、`HotkeyEngine.cs`、`WiredWatcher.cs`、`Program.cs`、`FKeyF12.cs`） |
| `setup_src/` | 单文件安装与分键配置器源码（`SetupModels.cs`、`SetupInstaller.cs`、`SetupForm.cs`） |
| `setup_src/payload/` | 便携化 PowerShell 脚本（`campus_connect.ps1`、`boot_wifi_watchdog.ps1`） |
| `config.example.ini` | `config.ini` 示例配置 |
| `build.cmd` / `build_setup.cmd` | 编译与打包脚本 |
