# Using MDNote

This guide explains MDNote's menus and screen in top-menu order. For adding headings, lists, and tables, see **Help → Writing Markdown**.

## 1. File

| Menu | Shortcut | Description |
| --- | --- | --- |
| Continue previous session | | Closes unsaved documents without prompting and reopens them as they were on next launch (off by default). |
| Recent files | | Reopen a recent document. At the bottom, **Clear recent files** empties the list, and **Disable recent files** empties it and stops recording. |
| Recover Unsaved Documents… | | Recover or delete documents closed without saving. |
| ![New](guide-new.png) New | Ctrl+N, Ctrl+T | Open a new document. |
| ![Open](guide-open.png) Open… | Ctrl+O | Open an MD or TXT file. |
| Open with Encoding… | | Reopen a file with a chosen encoding when text looks garbled. |
| ![Save](guide-save.png) Save | Ctrl+S | Save the current document. |
| Save as… | Ctrl+Shift+S | Save with a new name and encoding. Choosing **HTML files (*.html)** creates only a separate .html file and keeps the open document unchanged. |
| Print… | Ctrl+P | Print the document. |
| Exit | Alt+F4 | Close the current window only (other windows stay open). |

- You can also open files by dragging them into the window or double-clicking them in File Explorer.
- Saving an HTML file created via **Save as…** in the same folder as the document keeps its images visible.
      HTML tables export as tables and Mermaid diagrams as images, while formulas stay as plain text.
- If another program modifies or deletes an open file, MDNote asks whether to reload it or notifies you that it is gone.
      When saving over an externally modified file, it asks before **Overwrite**.
- Unsaved text is offered for recovery on launch and kept until handled in **Recover Unsaved Documents…** (**Recover selected**, **Delete selected**, or **Later**).
- In **Save as…**, choose UTF-8, UTF-8 (BOM), UTF-16 LE/BE, or ANSI; files opened in Shift JIS, GBK, Big5, Windows-1252, or UTF-32 LE/BE can also choose **Keep current encoding**.
      If any characters cannot be saved in the chosen encoding, MDNote prompts you to save as UTF-8.
- ANSI follows your Windows language (CP949 for Korean, GBK for Simplified Chinese, Big5 for Traditional Chinese, Shift JIS for Japanese, Windows-1252 for English), and non-UTF-8 files are also read with it.
- If switching between MD and TXT mode makes the mode differ from the file extension, saving suggests the matching extension to prevent overwriting the original file.
- When closing an unsaved document, choose **Save**, **Discard**, or **Cancel**.
      When multiple windows close together (such as during Windows shutdown), clicking **Cancel** stops closing the remaining windows.

## 2. Edit

| Menu | Shortcut | Description |
| --- | --- | --- |
| ![edit](guide-btn-edit.en.png) Toggle editing | Ctrl+E | Switch between the **Read** and **Edit** views. |
| Always open for editing | | Open documents ready for editing right away. |
| ![txt](guide-btn-txt.png) TXT mode | | Convert an MD document to plain text or back (same as the **TXT** button at the right end of the status bar). |
| Start new documents in TXT mode | | Start new documents in TXT mode. |
| Undo / Redo | Ctrl+Z / Ctrl+Y | Undo or redo the last edit. Consecutive typing (including Backspace) groups into one step; moving the cursor, pressing Delete, pasting, cutting, running a command, or switching focus or documents starts a new step. |
| Select all | Ctrl+A | Select the entire document. |
| Copy | Ctrl+C | Copy the selected text. |
| Copy without formatting | Ctrl+Shift+C | Copy selected text as visible plain text without formatting. |
| Cut | Ctrl+X | Cut the selected text. |
| Paste | Ctrl+V | Paste while keeping formatting. |
| Paste without formatting | Ctrl+Shift+V | Paste plain text only. |
| Insert image… | Ctrl+Shift+I | Insert an image. |
| ![find](guide-find.png) Find… | Ctrl+F | Find text. |
| ![replace](guide-replace.png) Replace… | Ctrl+H | Find and replace text. |
| Go To Line… | Ctrl+G | Enter a line number and click **Go To** to jump to the start of that line (matches the status bar line number; works in Read, Edit, and TXT). If out of range, "The line number is beyond the total number of lines." appears in the dialog. |

- When **Always open for editing** is on (default), documents open straight into the editing view; when off, they open in **Read** view.
      In basic mode, the editing view hides symbols like `#` and `**`; turning on **Markdown Live Preview** reveals symbols only on the cursor line and selected lines.
- Switching to **TXT mode** strips formatting symbols and leaves only visible text, separating table cells with Tabs.
      Switching from TXT back to MD does not turn existing symbols into formatting; press `Ctrl+Z` to undo an accidental switch.
- **Paste** preserves bold, italic, strikethrough, links, and custom text colors, while TXT mode pastes plain text only.
      Subheading boxes on web pages (such as Google AI summaries) become headings, and button text such as source labels is dropped.
- **Inserting images**: Paste a copied image with `Ctrl+V`, paste or drag in an image file, or choose **Insert image…** to display it right away.
      Pasting an image while inside a code block places it on the line right below the block.
- **Saving images**: Saving creates a folder matching the document name (e.g., `Memo.md` → `Memo\`), moves only the images still used in the document, and updates their links (deleted images are excluded; images already in the folder stay put).
      Images used during **Save as…** or shared with another open document are copied to the new folder, and image links inside code blocks or inline code are left unchanged.
      Unsaved images are staged in `Documents\MDNote\images` (`<exe folder>\data\images` in the USB portable build), and unused images older than 7 days are sent to the Recycle Bin on launch.
- Pressing the same shortcut again closes **Find…** or **Replace…**.
- Turn on the `.*` button (**Use regular expression**, off by default) next to `Aa` in the Find bar to search with patterns and use capture groups like `$1` in Replace.
- Move lines with `Alt+↑/↓` and duplicate lines up or down with `Shift+Alt+↑/↓` (no menu item).
- **Right-click in the body**: Shows **Cut**, **Copy**, **Copy without formatting**, **Paste**, **Paste without formatting**, and **Select all**, plus **Link** when text is selected while editing MD.
      **Read** view shows only **Copy**, **Copy without formatting**, and **Select all**, and inside a code block **Copy code** appears at the top. Right-clicking outside the selected text moves the cursor there.

## 3. View

| Menu | Shortcut | Description |
| --- | --- | --- |
| Open files in tabs | | Open files in new tabs when on, or in new windows when off. |
| Word wrap | | Wrap lines to fit the window width. |
| Heading level marks | | Choose **Slash bars** (default), **# symbols**, or **Off**. Clicking the item itself toggles it on or off using the last style. |
| ![outline](guide-outline.png) Outline | F10 | Same as the top-right **Outline** button; opens and closes the outline panel. |
| Increase text size / Decrease text size | Ctrl++ / Ctrl+- | Also adjusted with `Ctrl+mouse wheel`. |
| Reset text size | Ctrl+0 | Return to the default text size. |
| Line spacing | | Choose 100%, 125%, 150%, 200%, or **Custom**. |
| Font and size… | | Set the default font and size. |
| Default text color… / Reset default text color | | Set or reset the default text color for the whole document. |
| Markdown Live Preview | | Show only the cursor line and selected lines as source text (with symbols) while editing (off uses basic mode). |
| ![dark](guide-btn-dark.png) Dark mode | | Switch to a dark theme. |
| Focus mode | | Choose **Paragraph**, **Line**, or **Off** (default) to keep only the active paragraph or line clear. |
| Typewriter mode | | Keep the line being typed centered vertically in the window (off by default). |
| Zen mode | | Hide the menu, toolbars, tabs, status bar, and side panels and show the text centered across the whole screen. Press `Esc` to exit. |
| Use GPU acceleration | | Off by default (CPU rendering) to use less memory at the same typing and scrolling speed. Turn on if scrolling stutters on large or high-DPI screens; applies to all windows immediately and is remembered. |

- Turning off **Open files in tabs** splits any open tabs into separate windows.
- **Word wrap** does not add line breaks to the file; when off, long lines scroll horizontally.
- **Basic mode** (first-launch default) displays the entire document formatted, hiding symbols like `**` and `#` even on the cursor line.
- Turning on **Markdown Live Preview** (Live mode) shows source text only on the cursor line and selected lines while editing (**Read** view always stays formatted), and your choice is remembered on next launch.
- **Line spacing** defaults to 150% and applies to both MD and TXT.
- **Text color** on the formatting toolbar applies only to selected text and works separately from **Default text color…**.
- In **Read** view, `Space` scrolls down one screen and `Shift+Space` scrolls up one screen (also outside Zen mode).
      You can still edit in Zen mode with `Ctrl+E`; while editing, `Space` types a space and line numbers sit right beside the text.
- Zen mode always starts in **Read** view when turned on, and returns to your previous state when turned off (back to editing if you were editing).
      If you have unsaved changes, it asks whether to save before turning on.
      Move the mouse to the top of the screen to show the title bar. You can adjust the text column width with the **Text width** slider (at its widest, it reaches nearly to the screen edges), and minimize the window or exit the mode with X. Turn on the pin button to the right of the slider to keep the title bar shown; the text then starts below it.
- View settings only change how the screen looks and do not affect file contents.

## 4. Shortcuts

| Key | Default action | Key | Default action |
| --- | --- | --- | --- |
| F1 | Editing mode | F7 | Inline code |
| F2 | Source editing | F8 | Code block |
| F3 | Last heading level | F9 | Insert table |
| F4 | Last list style | F10 | Outline |
| F5 | Toggle task list | F11 | Previous tab |
| F6 | Quote | F12 | Next tab |

- **Highlight** is `Ctrl+Shift+H`. **Superscript**, **Subscript**, and **Insert Date/Time** have no default key or menu item; assign them to `F1`–`F12` in the **Shortcuts** menu.
      Pressing **Insert Date/Time** inserts the current date and time at the cursor in your Windows format (replaces selected text; works in TXT editing too).
- In the **Shortcuts** menu, you can reassign `F1`–`F12` or click **Restore defaults**.
      `F1`–`F12` shortcuts do not run while focus is inside an input field such as Find/Replace or the text size box.

## 5. Language

| Menu | Description |
| --- | --- |
| 한국어(Korean) · English · 日本語(Japanese) · 简体中文(Simplified Chinese) · 繁體中文(Traditional Chinese) | Change the language of menus and screen labels. |

- Help documents also open in the selected language.

## 6. Help

| Menu | Description |
| --- | --- |
| Writing Markdown | Open an example document with Markdown syntax and writing tips. |
| Using MDNote | Open this guide. |
| Check for updates | Check GitHub for a new version right away and open the release page (download and installation are manual). |
| Check for updates automatically | Check for a new version on each launch and show a notice above the status bar (off by default; selectable during setup). Click **Details** for release info, or check **Skip this version** to mute notices for that release. |
| About MDNote | Check the app version. |

## 7. Toolbars and Screen

| Tool | Location | Description |
| --- | --- | --- |
| Formatting toolbar | Below the menu bar (while editing) | Buttons for Heading, text styling, Highlight, Inline code, List, To-do, Quote, Code block, Link, Image, and Table. |
| ![Source](guide-btn-source.en.png) Source | Far right of the formatting toolbar | Edit the raw source with symbols and HTML tags visible. |
| TXT | Right end of the status bar | Same as Edit → **TXT mode** (pressed: `.txt`, unpressed: `.md`, **T** icon in narrow windows). |
| ![outline](guide-outline.png) Outline | Top right | Opens the outline panel (`F10`, same as View → **Outline**). Supports jumping to headings and opening **Files** in the same folder. |
| Table toolbar | When the cursor is inside a table | Buttons for Align left, center, and right, Add/Remove row, Add/Remove column, Delete table, Add paragraph below, and indent/outdent (change alignment here rather than editing the `---` row). |

- Turning off **Source** returns to the formatted view.
- In TXT mode, you edit plain text with line numbers shown.
- **Status bar**: The bottom left shows line, column, and total character count, plus the selected count like `Ln 3, Col 5   12 selected` when text is selected (excluding front matter).
      In basic mode, the selected count excludes hidden symbols like `**` and counts only visible text, while Live view, Source view, and total count measure source characters.
- **Outline and Files buttons**: The **Outline** button shows a list icon beside its label; in narrow windows, **Outline** and **Source** show icons only.
      Since TXT documents have no headings, the **Outline** button changes to **Files** and opens the folder's file list.
- Hovering over the Edit, Source, Outline, or TXT button shows a one-line description of its action.
- **Outline | Files panel**: The top-right panel has two tabs (**Outline | Files**); drag its left edge to resize.
- **Outline tab**: Leading `/` bars indicate heading level (`/` level 1, `//` level 2, …), and arrows fold or unfold sub-headings (long titles scroll horizontally).
- **Files tab**: Lists `.md`, `.markdown`, and `.txt` files in the current document's folder, loading subfolders when expanded.
      Use the top-right icons for **Open another folder** and **Refresh**, click a file to open it in a tab (or switch to it if open), and right-click for **Show in Explorer** and **Copy path**.
- **YAML front matter**: Front matter between two `---` lines at the very top of a document appears as a small grey box and is excluded from the outline, character count, HTML export, and printing.
- **Highlight and inline code**: `==text==` appears with a yellow background via the toolbar button (`Ctrl+Shift+H`). Right next to it, `<>` is Inline code and `</>` is Code block.
- **Superscript and subscript**: Written as `<sup>2</sup>` and `<sub>2</sub>`; assign keys in the **Shortcuts** menu to use them (no default key).
- **HTML tags**: Renders `<b>` `<i>` `<s>` `<u>` `<mark>` `<kbd>` `<sup>` `<sub>` `<small>` `<abbr title>` `<img src width height>`, centered `<p align="center">` / `<div align="center">`, `<h1>`–`<h6>`, `<hr>`, `<pre>`, and `<table>` tables.
      `<details><summary>` renders as a titled open box (non-collapsible), and scripts remain plain text.
- **Footnotes** (`[^1]`): Hover over a footnote number to preview its text in a tooltip, and click `↩` at the end of the footnote to jump back.
- **Table of contents**: Put `[TOC]` alone on a line to insert a table of contents there.
- **Emoji**: Colon-wrapped shortcodes such as `:tada:` render as emoji.
- **Copy code block**: Hover over a code block to show a copy icon at the right end of its opening fence line; the pointer changes to a hand over the icon, and clicking copies just the code.
- **Scrollbars**: Wider for easier grabbing, and thicker on hover.
- **Heading level bars**: `/` bars matching the heading level appear to the left in the heading's color (1 for H1 to 6 for H6; the cursor line in Live mode shows `#` symbols instead).
      Change them to faint `#` symbols or turn them off under View → **Heading level marks**.
- **Callouts**: Put `[!NOTE]`, `[!TIP]`, `[!IMPORTANT]`, `[!WARNING]`, or `[!CAUTION]` on the first line of a quote to display a colored callout box with an icon and title (see **Help → Writing Markdown**).

## 8. Typing Behavior

| Location | Key | Behavior |
| --- | --- | --- |
| Start of a line | `-`, `*`, `+`, or `1.` followed by a half-width space or Tab | Starts a list right away (a full-width space is treated as normal text). |
| Start of a line | Type `` ``` `` (optionally with a language name, such as `` ```python ``), then Enter | Creates a code block with its closing line and places the cursor inside. |
| Inside a list | Tab / Shift+Tab | Indent or outdent by one level. |
| Start of a plain line | Tab | Indents one level, aligning the text start with the text start of a bullet, number, or checkbox list at the same level. |
| Empty list item | Enter | Creates another empty item at the same level. |
| Start of a list item | Backspace | First press removes the list marker; second press removes the indent. |
| Opening or closing line of a code block | Backspace / Delete | Removes both top and bottom ```` ``` ```` lines and leaves the contents as normal paragraphs. |
| Non-empty checkbox line | Enter | Creates a new checkbox line below. |
| Inside bold, italic, strikethrough, or inline code | Enter | Continues the formatting onto the new line in both basic and Live modes. |
| Inside a table cell | Home / End | Jump to the start or end of that cell. |
| Inside a table cell | ↑ / ↓ | Move between lines inside the cell, or from the last line to the same column in the row below. |
| Inside a table | Tab / Shift+Tab | Move to the next or previous cell and select its text (Tab in the last cell adds a new row). With a selection, moves to the next or previous cell without deleting text. |
| Right before or after a table | Enter | Inserts a blank line outside the table. |
| Inside a table | Ctrl+] / Ctrl+[ | Indent the entire table into the list item above, or outdent it back out. |
| Body, list, or table | Alt+↑ / Alt+↓ | Move the current line (or selected lines) up or down. |
| Body, list, or table | Shift+Alt+↑ / Shift+Alt+↓ | Duplicate the current line (or selected lines) above or below. |
| With text selected | Ctrl+V (web URL) | Paste a single-line `http://` or `https://` address to turn the selection into a `[text](URL)` link. |

- With nothing selected, choosing a text size and **Bold** (in either order) before typing applies both styles together.
- **Move / Duplicate line** (`Alt+↑/↓`, `Shift+Alt+↑/↓`): List items move with their sub-items, and numbered lists ordered 1, 2, 3 renumber automatically (one undo step per press).
      Inside tables, only body rows move among themselves (header and delimiter rows stay fixed), and a line right next to a table jumps past the whole table at once.
- **Paste URL as link**: Pasting a single-line `http://` or `https://` URL turns selected text into `[text](URL)`, or inserts `<URL>` when nothing is selected; links copied from a browser paste as `[site title](URL)`.
      **Paste without formatting** (`Ctrl+Shift+V`) inserts plain text, and pasting inside code, over an existing link, or in TXT mode works as before.
- Press `Backspace` on an empty checkbox line to remove the task box.
- Click checkboxes in either Read or editing view to toggle completion, then press `Ctrl+S` to save the change to the file.
- **Deleting table selections**: Deleting or typing over a partial cell selection keeps pipe dividers (`|`) intact and replaces only cell contents, whereas deleting a whole-table or `Ctrl+A` selection removes the table itself.
- **Table structure and pipes**: The second row (`---` delimiter) cannot be edited directly; use the table toolbar's alignment buttons or **Source** view instead.
      Outer `|` pipes at row edges are optional, and typing `|` inside a cell—inside or outside `` `code` ``—is saved as `\|` and displayed as `|`.
      If there is no list right above the table, the indent button on the table toolbar is dimmed.
- **Formulas**: Inline `$E=mc^2$` and block `$$ … $$` (or ```` ```math ```` blocks) render as math formulas, revealing their source when you place the cursor inside.
      This also works in table cells, while ordinary text like `$5 and $10` stays plain text (there is no formula toolbar button).
- **Mermaid diagrams**: ```` ```mermaid ```` blocks render as diagrams (flowchart, sequence, pie, Gantt, mindmap, class, state, etc.) shortly after you stop typing, and show their source when clicked or entered.
      Invalid syntax stays as a code block, and non-ASCII names in `gitGraph`, `requirement`, and `xychart` must be wrapped in quotes.
- **HTML tables** (`<table>`…`</table>`): Render as tables in basic, Live, and Read modes as well as in print and HTML export (single-line tables work too, unless other text follows `</table>` on the same line).
      Supports merged cells (`colspan`/`rowspan`), alignment, bold, italic, code, strikethrough, `<br>` line breaks, and `<th>` headers, while ignoring colors, fonts, borders, and widths.
      Click the table or move the cursor inside to edit the raw HTML source directly (no table toolbar).

## 9. Tabs and Windows

| Shortcut | Behavior |
| --- | --- |
| Ctrl+W | Close tab |
| Ctrl+Tab / Ctrl+Shift+Tab | Next tab / Previous tab |
| Ctrl+Shift+T | Reopen closed tab (saved files only) |

- Drag tabs to reorder them, and middle-click a tab to close it.
- Right-click a tab to show **Close**, **Close other tabs**, **Close tabs to the right**, **Show in Explorer**, and **Copy path** (unsaved tabs ask before closing).
- If an empty window is already open, opening a file reuses that window instead of opening a new one.
- Window position and size, along with View, Edit, and Language settings, are preserved across restarts and updates.

## 10. Known Limitations

- Mermaid diagrams use an engine built into Windows; if unavailable, or if a diagram exceeds 20,000 characters or 400 lines, it stays as a code block.
- An HTML table (`<table>`) containing a nested table, missing its closing `</table>`, or exceeding 400 lines or 20,000 characters is shown as raw source.
- `Alt+drag` rectangular selection is unavailable in basic mode's editing screen, but works in Live mode and in ![Source](guide-btn-source.en.png) **Source** view.
      To extend rectangular selection with the keyboard, use `Shift+Alt+←/→` horizontally and `Ctrl+Shift+Alt+↑/↓` vertically (`Alt+drag` itself is unchanged).