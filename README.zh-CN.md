![MDNote](screenshots/banner.png)

[English](README.md) · [한국어](README.ko.md) · [日本語](README.ja.md) · **简体中文** · [繁體中文](README.zh-TW.md)

像记事本一样轻巧快速的 Windows 版 Markdown 与 TXT 编辑器。

## MDNote 的优势

- **不懂符号也能写的 Markdown**：像 Word 一样书写，自动保存为标准 Markdown（所见即所得）。
- **轻巧快速**：数百万字的大型文档也能流畅打开、不卡顿。
- **一个软件搞定 MD 与 TXT**：支持 MD↔TXT 双向转换，并可以多种编码保存。
- **免费开源**（GPL v3）

![MDNote](screenshots/zh-CN.png)

![输入演示](screenshots/demo.webp)

## 下载

[下载最新版本 (Releases)](https://github.com/Lahai-Roi/MDNote/releases/latest)

- 安装版：`MDNote-Setup-<版本>.exe`
- 便携版：`MDNote-<版本>-portable.zip`
- U 盘便携版：`MDNote-<版本>-portable-usb.zip`（设置保存在程序目录中）
- **winget**：安装用 `winget install LahaiRoi.MDNote`，更新用 `winget upgrade LahaiRoi.MDNote`
- Windows 10/11 64 位。未签名，若弹出警告请点击 **更多信息 → 仍要运行**

## 主要功能

- **所见即所得编辑 (WYSIWYG)**：隐藏 `#`、`**` 等符号。可在 **实时模式** 或 **源码** 中查看符号。
- **工具栏与表格编辑**：像文字处理软件一样通过按钮插入格式、列表、代码、链接、图片和表格，并在单元格内直接修改表格。
- **支持多种格式**：支持 GitHub 风格格式、数学公式、流程图 (Mermaid)、脚注、`[TOC]`、表情符号与 HTML 导出等。
- **大纲、文件树与搜索**：支持按标题折叠章节、在大纲中拖动移动章节，以及侧边栏文件浏览与搜索。
- **文档比较 (Diff)**：可在独立窗口中直接比较两个已打开的标签页或外部文件。
- **支持多种视图模式**（**深色、专注、打字机、禅模式**）

![深色模式](screenshots/en-dark.png)

## 功能一览

| | |
|---|---|
| ![实时模式](screenshots/features/en-live.png)<br>**实时模式**：仅在当前编辑行显示 MD 语法符号。 | ![表格编辑](screenshots/features/en-table.png)<br>**表格编辑**：通过顶部工具栏按钮轻松编辑表格。 |
| ![TXT 模式](screenshots/features/en-txt.png)<br>**TXT 模式**：用于阅读和编辑 TXT 文件，支持 `CRLF` 与 `LF` 转换。 | ![提示框与折叠](screenshots/features/en-github.png)<br>**提示框**：支持 GitHub / Obsidian 风格提示框、`<details>` 折叠等格式。 |
| ![流程图](screenshots/features/en-mermaid.png)<br>**流程图 (Mermaid)**：支持 Mermaid 语法。 | ![数学公式](screenshots/features/en-math.png)<br>**数学公式**：渲染各类公式（`$…$` 与 `$$…$$`）。 |
| ![禅模式](screenshots/features/en-immersive.png)<br>**禅模式**：隐藏所有干扰菜单，纯粹专注于阅读。 | ![大纲](screenshots/features/en-outline.png)<br>**大纲与文件**：显示当前标题 (H1~6) 位置，支持点击跳转、拖动移动章节，以及文件树浏览与搜索。 |
| ![专注模式](screenshots/features/en-focus.png)<br>**专注模式**：仅高亮当前输入的段落或行，让你专注于正在编辑的内容。 | ![快捷键](screenshots/features/en-shortcuts.png)<br>**快捷键**：可为各项功能自由设置快捷键。 |

## 使用方法

请参阅 **帮助** 菜单中的 **MD文件编写方法** 与 **MDNote使用说明**。

## 限制

- 仅限 Windows 10/11 64 位。
- 流程图由 Windows 内置引擎渲染。超过 2 万字或引擎不支持的语法将以源码显示。
- 导出 PDF 请在打印中选择“Microsoft Print to PDF”。

## 常见问题

**保存的文件在其他软件中也能打开吗？**<br>
可以。文件保存为标准 Markdown 或 TXT。文字颜色等 Markdown 没有的格式会保存为 HTML 标签。

**我想边看 Markdown 符号边写。**<br>
开启 **视图 → Markdown 实时预览**，或点击右上角的 **源码** 按钮。

**我想卸载该程序。**<br>
安装版请在 Windows 设置的应用列表中卸载；便携版直接删除文件夹即可。

## 隐私

- 不收集任何数据。仅在点击 **检查更新**、开启 **自动检查更新**（默认关闭），或加载文档中的远程图片时才会联网。
- 恢复副本和设置仅保存在本机（U 盘便携版保存在程序目录中）。

## 反馈 Bug

请在 [Issues](https://github.com/Lahai-Roi/MDNote/issues) 中写明发生 Bug 时的情况、Windows 版本及输入语言，我们会尽快处理。

## 从源码构建

```powershell
.\src\build.ps1
```

使用 .NET Framework 4.8 编译器生成 `src\MDNote.exe`。安装包使用 [NSIS 3](https://nsis.sourceforge.io/) 制作（[src/installer/README.md](src/installer/README.md)）。

## 许可证

[GNU General Public License v3.0](LICENSE)。包含修改版 [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) (MIT)（[THIRD_PARTY_NOTICES.txt](src/THIRD_PARTY_NOTICES.txt)）。

Copyright (c) 2026 Lahai-Roi
