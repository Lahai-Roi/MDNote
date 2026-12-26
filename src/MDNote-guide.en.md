# Using MDNote

This guide explains the menus and screen in menu order.
For headings, lists, and tables, see **Help → Writing Markdown**.

## 1. File

| Menu | Shortcut | Description |
| --- | --- | --- |
| Continue previous session | | Closes unsaved documents without prompting and reopens them on next launch. |
| Remember last position per file | | Reopening a file returns to its last position. |
| Recent files | | Shows a list of recently used documents. |
| Recover Unsaved Documents… | | Recover or delete documents closed without saving. |
| ![New](guide-new.png) New | Ctrl+N, Ctrl+T | Open a new document. |
| ![Open](guide-open.png) Open… | Ctrl+O | Open an MD or TXT file. |
| Open with Encoding… | | Reopen a file with a chosen encoding when text looks garbled. |
| ![Save](guide-save.png) Save | Ctrl+S | Save the current document. |
| Save as… | Ctrl+Shift+S | Save with a new name and encoding. Choosing **HTML files (*.html)** creates only a separate .html file and keeps the open document unchanged. |
| Compare Documents… | | Compare two documents or clipboard text side by side. |
| Print… | Ctrl+P | Print the document (also used for saving as PDF). |
| Exit | Alt+F4 | Close the current window only (other windows stay open). |

- Saving an HTML file created via **Save as…** in the same folder as the document keeps its images visible.
      HTML tables export as tables and Mermaid diagrams as images, while formulas stay as plain text.
- You can choose the encoding from the bottom-right menu when using **Save as…**.
- ANSI follows your Windows language (CP949 for Korean, GBK for Simplified Chinese, Big5 for Traditional Chinese, Shift JIS for Japanese, Windows-1252 for English), and non-UTF-8 files are also read with it.

## 2. Edit

| Menu | Shortcut | Description |
| --- | --- | --- |
| ![edit](guide-btn-edit.en.png) Toggle editing | Ctrl+E | Switch between the **Read** and **Edit** views. |
| Always open for editing | | Launches the app in **Edit** view. |
| ![txt](guide-btn-txt.png) TXT mode | | Convert an MD document to plain text or back (same as the **TXT** button at the right end of the status bar). |
| Start new documents in TXT mode | | Start new documents in TXT mode. |
| Undo / Redo | Ctrl+Z / Ctrl+Y | Undo or redo the last edit. |
| Select all | Ctrl+A | Select the entire document. |
| Copy | Ctrl+C | Copy the selected text. |
| Copy without formatting | Ctrl+Shift+C | Copy selected text as plain text without formatting. |
| Cut | Ctrl+X | Cut the selected text. |
| Paste | Ctrl+V | Paste while keeping formatting. |
| Paste without formatting | Ctrl+Shift+V | Paste plain text only. |
| Insert image… | Ctrl+Shift+I | Insert an image. |
| ![find](guide-find.png) Find… | Ctrl+F | Search text. |
| ![replace](guide-replace.png) Replace… | Ctrl+H | Find and replace text. |
| Go To Line… | Ctrl+G | Jump to the entered line number. |
| Line Marks | Ctrl+F2 / Alt+F2 / Shift+F2 | Click a line number or press Ctrl+F2 to mark or unmark a line; Alt+F2 goes to the next mark and Shift+F2 goes to the previous mark. Marks are not saved and disappear when the document is closed. |
| Navigate Back / Navigate Forward | Alt+← / Alt+→ | Move back or forward between recent positions. |
| Sort Lines Ascending / Sort Lines Descending | | Sort the selected lines. |
| Remove Duplicate Lines | | Keep only one copy of duplicate lines in the selection. |

- Switching to **TXT mode** strips formatting symbols and leaves only visible text, separating table cells with Tabs.
      Switching from TXT back to MD does not turn existing symbols into formatting; press `Ctrl+Z` to undo an accidental switch.
- **Paste** preserves text formatting (bold, italic, underline, strikethrough, links, etc.), while TXT mode pastes plain text only.
- Pasting an image while inside a code block places it on the line right below the block.
- When saving after **Insert image…**, a folder matching the document name (e.g., `Memo.md` → `Memo\`) is created, attached images are copied there, and links are updated.
      Image links inside code blocks or inline code are left unchanged.
      Unsaved images are stored in `Documents\MDNote\images` (`<exe folder>\data\images` in the USB portable build) and sent to the Recycle Bin on launch after 7 days.
- Turn on the `.*` button (**Use regular expression**) next to `Aa` in the Find bar to search with regex patterns and use capture groups like `$1` in Replace.
- Turn on **Preview** in Replace to choose which matches to change before **Replace all** runs.

## 3. View

| Menu | Shortcut | Description |
| --- | --- | --- |
| Open files in tabs | | Open multiple documents as tabs in a single window. |
| Word wrap | | Wrap lines automatically to fit the window width. |
| Heading level marks | | Choose how to show each ![guide-heading](guide-heading.png) heading level. |
| ![outline](guide-outline.png) Outline | F10 | Open or close the Outline and file tree panel. |
| Heading Folding | | Fold or unfold sections by heading on screen without changing the file. |
| Increase text size / Decrease text size | Ctrl++ / Ctrl+- | Also adjusted with `Ctrl+mouse wheel`. |
| Reset text size | Ctrl+0 | Reset text to the default size (100%). |
| Line spacing | | Set the line spacing. |
| Font and size… | | Set the default font and size. |
| Default text color… / Reset default text color | | Set or reset the default text color for the whole document. |
| Markdown Live Preview | | Show only the selected line as source text (with symbols) in Edit view. |
| ![dark](guide-btn-dark.png) Dark mode | | Switch to a dark theme. |
| Focus mode | | Keep only the paragraph or line at the cursor clear. |
| Typewriter mode | | Keep the line being typed centered in the window. |
| Zen mode | | Hide all UI and show only the text. Press `Esc` to exit. |
| Use GPU acceleration | | Uses less memory while keeping typing and scrolling speed. Recommended if scrolling stutters on high-DPI or large displays. |

- Turning off **Open files in tabs** splits any open tabs into separate windows.
- Right-click a heading in the **Outline** to copy the chapter to a new tab or the clipboard.
- **Word wrap** does not add line breaks to the file.
- **Text color** on the formatting toolbar applies only to selected text and works separately from **Default text color…**.
- In **Read** view, `Space` scrolls down one screen and `Shift+Space` scrolls up one screen.
- View settings only change how the screen looks and do not affect file contents.

## 4. Shortcuts

- In the **Shortcuts** menu, you can assign Primary and Secondary shortcuts for each command.
      Click an empty slot and press your key combination to save it (up to one each of Shift, Ctrl, Alt, and a key).
      Press `Esc` to cancel while assigning a key.
- `F1`–`F12` shortcuts do not run inside input fields such as **Find** or **Replace**.

## 5. Language

| Menu | Description |
| --- | --- |
| 한국어(Korean) · English · 日本語(Japanese) · 简体中文(Simplified Chinese) · 繁體中文(Traditional Chinese) | Change the language of menus and screen labels. |

- Help documents also open in the selected language.

## 6. Help

| Menu | Description |
| --- | --- |
| Writing Markdown | Learn the basics of writing Markdown. |
| Using MDNote | Open this document. |
| Check for updates | Check GitHub for a new version and open the release page. |
| Check for updates automatically | Check for a new version on each launch and show a notice above the status bar. |
| About MDNote | Check the current version and license. |

## 7. Toolbars and Screen

| Tool | Location | Description |
| --- | --- | --- |
| Formatting toolbar | Below the menu bar (Edit view) | Buttons for text formatting and content insertion. |
| ![Source](guide-btn-source.en.png) Source | Far right of the formatting toolbar | Edit the raw source with Markdown symbols and HTML tags visible. |
| TXT | Right end of the bottom status bar | Same as Edit → **TXT mode**. |
| ![outline](guide-outline.png) Outline | Top right | Same as View → **Outline**. |
| Table toolbar | When the cursor is inside a table | Buttons for editing Markdown tables. |

- Click `CRLF` or `LF` on the right side of the **bottom status bar** to switch the line ending format.
- **Table of contents**: Put `[TOC]` alone on a line to insert a table of contents there.
- **Emoji**: Colon-wrapped names such as `:tada:` render as emoji.
- **Callouts**: Put `[!NOTE]`, `[!TIP]`, `[!IMPORTANT]`, `[!WARNING]`, or `[!CAUTION]` on the first line of a quote to display a box with a colored bar, icon, and title (see **Help → Writing Markdown**).
- **Formulas**: Inline `$E=mc^2$` and block `$$ … $$` (including ```` ```math ```` blocks) render as math formulas.
      This also works inside tables, while ordinary text like `$5 and $10` stays as plain text.
- **Mermaid diagrams**: ```` ```mermaid ```` blocks render as diagrams (flowchart, sequence, pie, Gantt, mindmap, class, state, etc.).
      Invalid syntax stays as a code block, and non-English names in `gitGraph`, `requirement`, and `xychart` must be wrapped in quotes.
- **HTML tables** (`<table>`…`</table>`): HTML tables currently have no editing toolbar.
      Color, font, border, and width styling is not rendered.

## 8. Tabs and Windows

| Shortcut | Behavior |
| --- | --- |
| Ctrl+W | Close tab |
| Ctrl+Tab / Ctrl+Shift+Tab | Next tab / Previous tab |
| Ctrl+Shift+T | Reopen closed tab (saved files only) |

- Middle-click a tab to close it.

## 9. Known Limitations

- Mermaid diagrams use an engine built into Windows; if unavailable, or if a diagram exceeds 20,000 characters or 400 lines, it stays as a code block.
- An HTML table (`<table>`) containing a nested table, missing its closing `</table>`, or exceeding 400 lines or 20,000 characters is shown as raw source.
- `Alt+drag` rectangular selection is unavailable in basic mode's Edit view, but works in Live mode and in ![Source](guide-btn-source.en.png) **Source** view.
      To extend rectangular selection with the keyboard, use `Shift+Alt+←/→` horizontally and `Ctrl+Shift+Alt+↑/↓` vertically (`Alt+drag` itself is unchanged).