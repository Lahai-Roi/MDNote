![MDNote](screenshots/banner.png)

**English** · [한국어](README.ko.md) · [日本語](README.ja.md) · [简体中文](README.zh-CN.md) · [繁體中文](README.zh-TW.md)

A fast, Notepad-light Markdown & TXT editor for Windows.

## Why MDNote

- **Markdown without memorizing symbols**: Write like in Word, and it saves as standard Markdown (WYSIWYG).
- **Light and fast**: Opens large multi-million-character documents smoothly without lag.
- **MD and TXT in one app**: Supports two-way MD↔TXT conversion and saves in various encodings.
- **Free & open source** (GPL v3)

![MDNote](screenshots/en.png)

![Typing demo](screenshots/demo.webp)

## Download

[Download Latest Release (Releases)](https://github.com/Lahai-Roi/MDNote/releases/latest)

- Installer: `MDNote-Setup-<version>.exe`
- Portable: `MDNote-<version>-portable.zip`
- Portable USB: `MDNote-<version>-portable-usb.zip` (stores settings in the app folder)
- **winget**: `winget install LahaiRoi.MDNote` to install, `winget upgrade LahaiRoi.MDNote` to update
- Windows 10/11 64-bit. Unsigned binary — if warned, click **More info → Run anyway**

## Key Features

- **WYSIWYG editing**: Hides symbols like `#` and `**`. View symbols in **Live Mode** or **Source**.
- **Toolbar & table editing**: Insert formatting, lists, code, links, images, and tables via buttons, and edit tables right inside cells.
- **Rich formatting**: Supports GitHub-style formatting, math, diagrams (Mermaid), footnotes, `[TOC]`, emoji, HTML export, and more.
- **Outline, file tree & search**: Fold sections by heading, drag headings in the outline to reorder chapters, and browse or search files in the sidebar.
- **Document comparison (Diff)**: Compare two open tabs or external files side by side in a dedicated window.
- **Multiple view modes** (**Dark, Focus, Typewriter, and Zen modes**)

![Dark mode](screenshots/en-dark.png)

## Features at a Glance

| | |
|---|---|
| ![Live mode](screenshots/features/en-live.png)<br>**Live Mode**: Reveal MD syntax only on the line currently being edited. | ![Table editing](screenshots/features/en-table.png)<br>**Table Editing**: Easily edit tables using the top toolbar buttons. |
| ![TXT mode](screenshots/features/en-txt.png)<br>**TXT Mode**: Read and edit plain TXT files. Also supports `CRLF` / `LF` switching. | ![Callouts and details](screenshots/features/en-github.png)<br>**Callouts**: Supports GitHub/Obsidian-style callouts, `<details>` folding, and more. |
| ![Mermaid](screenshots/features/en-mermaid.png)<br>**Diagrams (Mermaid)**: Supports Mermaid diagram syntax. | ![Math](screenshots/features/en-math.png)<br>**Math**: Renders math expressions (`$…$` and `$$…$$`). |
| ![Zen mode](screenshots/features/en-immersive.png)<br>**Zen Mode**: Hide distracting menus to focus purely on reading. | ![Outline](screenshots/features/en-outline.png)<br>**Outline & Files**: Shows current heading (H1–6) position with click-to-jump, drag-to-reorder chapters, file tree browsing, and sidebar search. |
| ![Focus mode](screenshots/features/en-focus.png)<br>**Focus Mode**: Highlights only the active paragraph or line so you can focus on what you're editing. | ![Shortcuts](screenshots/features/en-shortcuts.png)<br>**Shortcuts**: Freely assign keyboard shortcuts to various actions. |

## How to Use

See **Writing Markdown** and **Using MDNote** under the **Help** menu.

## Limitations

- Windows 10/11 64-bit only.
- Diagrams render via the built-in Windows engine. Blocks over 20,000 characters or unsupported syntax show as source.
- For PDF export, choose 'Microsoft Print to PDF' in Print.

## FAQ

**Can other apps open saved files?**<br>
Yes. Files are saved as standard Markdown or TXT. Formatting not native to Markdown (like text color) is saved as HTML tags.

**I want to see Markdown symbols while typing.**<br>
Enable **View → Markdown Live Preview** or click the **Source** button at the top right.

**I want to uninstall the app.**<br>
For the installer version, uninstall from Windows Settings → Apps. For the portable version, just delete the folder.

## Privacy

- Collects no data. It connects to the internet only when you click **Check for updates**, enable **Check for updates automatically** (off by default), or load remote images in a document.
- Recovery copies and settings stay solely on your PC (or inside the app folder for Portable USB).

## Bug Reports

Please open an issue in [Issues](https://github.com/Lahai-Roi/MDNote/issues) with the situation when the bug occurred, your Windows version, and your input language, and we will address it as quickly as possible.

## Build from Source

```powershell
.\src\build.ps1
```

Builds `src\MDNote.exe` using the .NET Framework 4.8 compiler. The installer is built with [NSIS 3](https://nsis.sourceforge.io/) ([src/installer/README.md](src/installer/README.md)).

## License

[GNU General Public License v3.0](LICENSE). Includes modified [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) (MIT) ([THIRD_PARTY_NOTICES.txt](src/THIRD_PARTY_NOTICES.txt)).

Copyright (c) 2026 Lahai-Roi
