![MDNote](screenshots/banner.png)

[English](README.md) · [한국어](README.ko.md) · [日本語](README.ja.md) · [简体中文](README.zh-CN.md) · **繁體中文**

像記事本一樣輕巧快速的 Windows 版 Markdown 與 TXT 編輯器。

## MDNote 的優點

- **不懂符號也能寫的 Markdown**：像 Word 一樣書寫，自動儲存為標準 Markdown（所見即所得）。
- **輕巧快速**：數百萬字的大型文件也能流暢開啟、不卡頓。
- **一套軟體處理 MD 與 TXT**：支援 MD↔TXT 雙向轉換，並能以多種編碼儲存。
- **免費開源**（GPL v3）

![MDNote](screenshots/zh-TW.png)

![輸入示範](screenshots/demo.webp)

## 下載

[下載最新版本 (Releases)](https://github.com/Lahai-Roi/MDNote/releases/latest)

- 安裝版：`MDNote-Setup-<版本>.exe`
- 可攜版：`MDNote-<版本>-portable.zip`
- USB 可攜版：`MDNote-<版本>-portable-usb.zip`（設定儲存在執行資料夾中）
- **winget**：安裝用 `winget install LahaiRoi.MDNote`，更新用 `winget upgrade LahaiRoi.MDNote`
- Windows 10/11 64 位元。未簽章，若跳出警告請點選 **其他資訊 → 仍要執行**

## 主要功能

- **所見即所得編輯 (WYSIWYG)**：隱藏 `#`、`**` 等符號。可在 **即時模式** 或 **原始碼** 中檢視符號。
- **工具列與表格編輯**：像文書處理軟體一樣透過按鈕插入格式、清單、程式碼、連結、圖片與表格，並直接在儲存格內修改表格。
- **支援多種格式**：支援 GitHub 風格格式、數學公式、流程圖 (Mermaid)、註腳、`[TOC]`、表情符號與 HTML 匯出等。
- **大綱、檔案樹與搜尋**：支援依標題摺疊章節、在大綱中拖曳移動章節，以及側邊欄檔案瀏覽與搜尋。
- **文件比較 (Diff)**：可在獨立視窗中直接比較兩個已開啟的分頁或外部檔案。
- **支援多種畫面模式**（**深色、專注、打字機、禪模式**）

![深色模式](screenshots/en-dark.png)

## 畫面功能一覽

| | |
|---|---|
| ![即時模式](screenshots/features/en-live.png)<br>**即時模式**：僅在正在編輯的該行顯示 MD 語法。 | ![表格編輯](screenshots/features/en-table.png)<br>**表格編輯**：透過上方工具按鈕即可輕鬆編輯表格。 |
| ![TXT 模式](screenshots/features/en-txt.png)<br>**TXT 模式**：用來閱讀與修改 TXT 檔案，亦支援 `CRLF`、`LF` 切換。 | ![提示框與摺疊](screenshots/features/en-github.png)<br>**提示框**：支援 GitHub / Obsidian 風格提示框、`<details>` 語法等。 |
| ![流程圖](screenshots/features/en-mermaid.png)<br>**流程圖 (Mermaid)**：支援 Mermaid 語法。 | ![數學公式](screenshots/features/en-math.png)<br>**數學公式**：繪製各式數學公式（`$…$` 與 `$$…$$`）。 |
| ![禪模式](screenshots/features/en-immersive.png)<br>**禪模式**：隱藏畫面上所有干擾選單，專注於閱讀本身。 | ![大綱](screenshots/features/en-outline.png)<br>**大綱與檔案**：顯示目前標題 (H1~6) 位置，支援點擊跳轉、拖曳移動章節，以及檔案樹瀏覽與搜尋。 |
| ![專注模式](screenshots/features/en-focus.png)<br>**專注模式**：僅醒目顯示輸入中的段落或行，專注於目前編輯的部分。 | ![快速鍵](screenshots/features/en-shortcuts.png)<br>**快速鍵**：可為各項功能自由設定快速鍵。 |

## 使用方式

請參閱 **說明** 選單中的 **MD檔案撰寫方法** 與 **MDNote使用說明**。

## 限制

- 僅適用於 Windows 10/11 64 位元。
- 流程圖以 Windows 內建引擎繪製。超過 2 萬字或引擎不支援的語法會顯示為原始碼。
- 匯出 PDF 請在列印中選擇「Microsoft Print to PDF」。

## 常見問題

**儲存的檔案在其他程式中也能開啟嗎？**<br>
可以。檔案會儲存為標準 Markdown 或 TXT。文字顏色等 Markdown 沒有的格式會以 HTML 標籤儲存。

**我想看著 Markdown 符號打字。**<br>
開啟 **檢視 → Markdown 即時預覽**，或按下右上角的 **原始碼** 按鈕。

**我想移除此程式。**<br>
安裝版請從 Windows 設定的應用程式清單中解除安裝；可攜版直接刪除資料夾即可。

## 隱私權

- 不收集任何資料。只有在按下 **檢查更新**、開啟 **自動檢查更新**（預設關閉），或載入文件中的遠端圖片時才會連線至網際網路。
- 復原用複本與設定僅保留在本機電腦（USB 可攜版儲存在執行資料夾中）。

## 錯誤回報

請在 [Issues](https://github.com/Lahai-Roi/MDNote/issues) 寫下發生錯誤時的情況、Windows 版本與輸入語言，我們會盡快處理。

## 從原始碼建置

```powershell
.\src\build.ps1
```

使用 .NET Framework 4.8 編譯器產生 `src\MDNote.exe`。安裝檔以 [NSIS 3](https://nsis.sourceforge.io/) 製作（[src/installer/README.md](src/installer/README.md)）。

## 授權條款

[GNU General Public License v3.0](LICENSE)。包含修改版 [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) (MIT)（[THIRD_PARTY_NOTICES.txt](src/THIRD_PARTY_NOTICES.txt)）。

Copyright (c) 2026 Lahai-Roi
