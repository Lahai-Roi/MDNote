![MDNote](screenshots/banner.png)

[English](README.md) · [한국어](README.ko.md) · **日本語** · [简体中文](README.zh-CN.md) · [繁體中文](README.zh-TW.md)

メモ帳のように軽くて速い、Windows用 Markdown・TXT エディターです。

## MDNoteの特長

- **記号を知らなくても書けるMarkdown**: Wordのように書くだけで標準Markdownとして保存されます（WYSIWYG）。
- **軽快で高速**: 数百万字の大容量文書も引っかかりなく開きます。
- **MDとTXTを1つのアプリで**: MD↔TXTの相互変換に対応し、さまざまな文字コードで保存できます。
- **無料・オープンソース**（GPL v3）

![MDNote](screenshots/ja.png)

![入力の様子](screenshots/demo.webp)

## ダウンロード

[最新版をダウンロード (Releases)](https://github.com/Lahai-Roi/MDNote/releases/latest)

- インストーラー版: `MDNote-Setup-<バージョン>.exe`
- ポータブル版: `MDNote-<バージョン>-portable.zip`
- ポータブルUSB版: `MDNote-<バージョン>-portable-usb.zip`（設定を実行フォルダーに保存します）
- **winget**: インストールは `winget install LahaiRoi.MDNote`、更新は `winget upgrade LahaiRoi.MDNote`
- Windows 10/11 64ビット。署名がないため警告が出た場合は **詳細情報 → 実行**

## 主な機能

- **見たまま編集 (WYSIWYG)**: `#` や `**` などの記号を隠します。記号は **ライブモード** や **ソース** で確認できます。
- **ツールバーと表編集**: ワープロのように書式・リスト・コード・リンク・画像・表をボタンで挿入し、表はセル内で直接編集できます。
- **多彩な書式に対応**: GitHub風書式、数式、フローチャート (Mermaid)、脚注、`[TOC]`、絵文字、HTMLエクスポートなどに対応しています。
- **目次・ファイルツリー・検索**: 見出し単位の折りたたみ、目次ドラッグによる章の移動、ファイルツリー閲覧と検索に対応しています。
- **文書比較 (Diff)**: 開いているタブや外部ファイル2つを別ウィンドウで比較できます。
- **多彩な画面モード**（**ダーク・フォーカス・タイプライター・Zen モード**に対応）

![ダークモード](screenshots/en-dark.png)

## 画面で見る機能

| | |
|---|---|
| ![ライブモード](screenshots/features/en-live.png)<br>**ライブモード**: 編集中の行だけMD記法が見えるように表示できます。 | ![表編集](screenshots/features/en-table.png)<br>**表編集**: 上部のツールボタンから手軽に表を編集できます。 |
| ![TXTモード](screenshots/features/en-txt.png)<br>**TXTモード**: TXTファイルを閲覧・編集するモードです。`CRLF`・`LF` の切り替えにも対応しています。 | ![コールアウトと折りたたみ](screenshots/features/en-github.png)<br>**コールアウト**: GitHub・Obsidian風のコールアウトや `<details>` 書式などに対応しています。 |
| ![フローチャート](screenshots/features/en-mermaid.png)<br>**フローチャート (Mermaid)**: Mermaid記法に対応しています。 | ![数式](screenshots/features/en-math.png)<br>**数式**: 各種数式（`$…$` と `$$…$$`）を描画します。 |
| ![Zen モード](screenshots/features/en-immersive.png)<br>**Zen モード**: 画面の邪魔になるメニューをすべて隠し、読むことだけに集中できます。 | ![目次](screenshots/features/en-outline.png)<br>**目次とファイル**: 現在の見出し (H1〜6) の位置表示・クリック移動・ドラッグによる章移動に加え、ファイルツリー閲覧と検索に対応しています。 |
| ![フォーカスモード](screenshots/features/en-focus.png)<br>**フォーカスモード**: 入力中の段落または行だけを強調し、編集中の部分に集中できます。 | ![ショートカット](screenshots/features/en-shortcuts.png)<br>**ショートカット**: さまざまな機能にショートカットキーを自由に設定できます。 |

## 使い方

**ヘルプ** メニューの **MDファイルの書き方** と **MDNoteの使い方** をご覧ください。

## 制限事項

- Windows 10/11 64ビット専用です。
- フローチャートはWindows内蔵エンジンで描画します。2万字を超えるものや未対応の構文は原文のまま表示されます。
- PDF出力は印刷から「Microsoft Print to PDF」を選んでください。

## よくある質問

**保存したファイルは他のアプリでも開けますか？**<br>
はい。標準のMarkdown・TXTとして保存します。文字色などMarkdownにない書式はHTMLタグとして保存されます。

**Markdownの記号を見ながら書きたいです。**<br>
**表示 → Markdown ライブプレビュー** をオンにするか、右上の **ソース** ボタンを押してください。

**アプリを削除したいです。**<br>
インストーラー版はWindowsの設定のアプリ一覧から削除します。ポータブル版はフォルダーを削除するだけです。

## プライバシー

- データを一切収集しません。**更新の確認** を押したとき、**更新を自動的に確認** をオンにしたとき（初期設定はオフ）、または文書内のリモート画像を表示するとき以外はインターネットに接続しません。
- 復元用コピーと設定はPC内（ポータブルUSB版は実行フォルダー内）にのみ保存されます。

## バグ報告

[Issues](https://github.com/Lahai-Roi/MDNote/issues) にバグが発生したときの状況、Windowsのバージョン、入力言語をご記入いただければ、できる限り迅速に対応いたします。

## ソースからのビルド

```powershell
.\src\build.ps1
```

.NET Framework 4.8 コンパイラで `src\MDNote.exe` をビルドします。インストーラーは [NSIS 3](https://nsis.sourceforge.io/) で作成します（[src/installer/README.md](src/installer/README.md)）。

## ライセンス

[GNU General Public License v3.0](LICENSE)。改変した [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) (MIT) を含みます（[THIRD_PARTY_NOTICES.txt](src/THIRD_PARTY_NOTICES.txt)）。

Copyright (c) 2026 Lahai-Roi
