# Repository Guidelines（仓库指南）

## 项目结构与模块组织

这是一个仅面向 Windows 的小型 C# WinForms 应用，品牌名为 **StealthLine（中文名：一线潜伏）**，仓库结构保持扁平：

- `StealthLine.cs` 包含程序入口、`ReaderForm`、文档加载、渲染、设置、导航和 Win32 交互逻辑（命名空间为 `StealthLine`）。
- `app.manifest` 与 `app.ico` 提供可执行文件元数据和图标资源。
- `使用说明.txt` 是功能说明及构建命令参考。
- `StealthLine.exe` 是分发产物，应视为生成文件；只有明确更新分发版本时才重新编译提交。
- `README.md` 是面向 GitHub 的说明文档，修改功能或构建方式时请同步更新。

目前没有单独的 source、test 或 asset 目录，也没有 `.csproj` 文件。

## 伪装机制（重要约束）

伪装是本软件的核心特性，改名或重构时**不要**把这些改掉：

- 主窗口标题必须保持 `FakeSystemTitle()` 的随机系统错误标题（如“系统中断”“错误 0x…”），绝不能改成 `StealthLine` 或文件名。
- 程序集 `AssemblyTitle` / `AssemblyDescription` 保持 `Windows 服务主进程`（用于任务管理器显示），窗口图标保持 `SystemIcons.Error`。
- 品牌名只出现在托盘提示（`szTip`）、「关于」弹窗、错误弹窗标题、日志/配置文件名等不暴露身份的位置。

## 构建、测试与开发命令

在仓库根目录执行以下命令，使用 .NET Framework C# 编译器构建：

```cmd
"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ /win32manifest:app.manifest /win32icon:app.ico /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xml.Linq.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:Microsoft.CSharp.dll /out:StealthLine.exe StealthLine.cs
```

在 Windows 上运行生成的 `StealthLine.exe`。只有在明确更新分发版本时，才同步更新可执行文件。

注意：上述系统自带 `csc.exe` 仅支持 **C# 5** 语法，请勿使用字符串插值 `$"..."`、`nameof`、表达式主体成员等高版本语法。

## 编码风格与命名约定

源文件使用 UTF-8 编码，缩进为 4 个空格，左大括号单独成行，方法应保持职责集中。遵循现有 C# 约定：类型和方法使用 PascalCase，字段和局部变量使用 camelCase，常量使用具有描述性的 UPPER_SNAKE_CASE。保持当前 WinForms/Win32 互操作方式；除非确有必要，不要引入新依赖。

配置保存在 `%APPDATA%\StealthLine\config.ini`（不可写时回退到程序目录 `StealthLine.config.ini`），诊断日志写在程序目录 `StealthLine.log`。`MigrateLegacyConfig()` 会在首次启动且新配置不存在时，从旧版 `%APPDATA%\LineReader\config.ini` 复制迁移配置（保留旧文件作备份）。

## 测试指南

项目未配置自动化测试框架或覆盖率目标。至少应确认能够成功编译，并手动冒烟测试启动、打开 `.txt`/`.docx` 文件、行导航、设置持久化、窗口缩放和全局唤回快捷键。安装 Microsoft Word 时，还应单独测试 `.doc` 支持。

## 提交与拉取请求指南

当前目录没有 Git 历史，无法推断既有提交规范。请使用简短、祈使式的提交信息，例如 `修复文档加载` 或 `新增字体设置`。拉取请求应说明用户可见的变化，列出手动验证步骤，注明 Windows/.NET Framework 前提；涉及界面变化时请附截图或简短录屏。不要提交个人的 `%APPDATA%\StealthLine\config.ini` 数据。
