<span style="font-size:24px">**<ins>[Markdown Syntax Reference](https://commonmark.org/help/)</ins>**</span>

This document is an example to help you learn Markdown syntax.
Let's plan a 4-day, 3-night trip to Osaka & Kyoto with a friend in Markdown!


# 4-Day, 3-Night Osaka & Kyoto Trip Plan

---

> **[Writing tip]**
>
> Put `#` at the start of a line to make a heading.
> One `#` is the largest heading (H1), and you can use up to six (H6).
> On screen, `/` bars matching the number of `#` symbols appear to the left of the heading to show its level.
>
> - Place the cursor in a paragraph and pick a heading level (H1–H6) from the **![H2](guide-heading.png) arrow next to Heading (Body)**.
> - Clicking the button applies the last heading level you used, and clicking the same button again clears the formatting.

---

[TOC]

---

> **[Writing tip]**
>
> Type `[TOC]` on a line by itself to generate a table of contents like the one above. It updates automatically when you edit headings, and clicking an item jumps to that heading.

---

## 1. Picking the Trip Dates

**Sat, Nov 7 – Tue, Nov 10**, *Osaka & Kyoto* trip with Mark
Day 1: ~~go shopping right after landing~~ <ins>drop bags at the hotel first</ins>
Kyoto is packed on weekends, so let's go on **Monday**!
Kyoto autumn leaves peak[^1] from mid-November, so they should just be starting to turn

Last day is an ==early morning flight==, so we have to head to the airport early—only **two and a half days** to actually explore
<span style="color:#B91C1C">Don't get greedy and overpack the schedule!!!</span>

> Don't try to cram everything in—take a café break at least once a day
> Rain knocks all the autumn leaves off, so definitely check the weather forecast

[^1]: Look up this year's autumn foliage forecast before leaving

---

> **[Writing tip]**
>
> Wrap text like ![B](guide-bold.png) `**bold**`, ![A](guide-italic.png) `*italic*`, ![U](guide-underline.png) `<ins>underline</ins>`, and ![S](guide-strike.png) `~~strikethrough~~` to apply each style.
>
> Wrap text with ![Highlight](guide-mark.png) `==highlight==` or ![inline](guide-inline.png) `` `inline` `` to add a yellow or gray background.
>
> ![A▾](guide-color.png) Write text color as `<span style="color:#B91C1C">text</span>`. Replace `#B91C1C` with any color value you want.
>
> Put `> ` at the start of a line to make a ![>](guide-quote.png) quote. To split paragraphs inside a quote, insert a line with just `>`.
>
> Put `[^1]` in the text and `[^1]: note` separately below to create a **footnote**.
> Hover over the number next to "peak" above to preview the note, and click ↩ at the end of the note to jump back to the text.

---

## 2. Packing List

- Passport (make sure plenty of validity is left!!!)
- Phone
  - eSIM (register before departure)
  - Power bank (no checked bags, carry-on only)
  - Plug adapter (Japan uses 110V flat two-pin outlets)
- Wallet
  - 2 overseas-ready cards
  - 20,000–30,000 yen cash
  - Coin pouch (Japan uses tons of coins)
- Comfy walking shoes
- Folding umbrella, light jacket (mornings and evenings are still chilly)

> [!WARNING] Passport Heads-Up
> Make sure there are at least 6 months left before expiration!

---

> **[Writing tip]**
>
> Type `-` followed by a half-width space (or Tab) at the start of a line to make a ![•](guide-bullet.png) bulleted list (full-width spaces don't work).
> In raw text, add two extra spaces at the start to indent.
>
> - Choose between a bulleted list and a numbered list from the **arrow next to List**. Clicking the button itself inserts the last list style you used.
> - **Tab** indents one level, and **Shift+Tab** outdents one level.
> - Pressing **Enter** on an empty item adds another empty item at the same level. Pressing **Backspace** once removes the list marker, and pressing it twice removes the indent too.
>
> Put `[!NOTE]`, `[!TIP]`, `[!IMPORTANT]`, `[!WARNING]`, or `[!CAUTION]` on the first line of a quote to turn it into a callout box with a colored bar and icon like "Passport Heads-Up" above.
> Text after the marker becomes the title; leave it blank to use the type name like "Warning".

---

## 3. Pre-Trip To-Do

- [x] Book flights (Incheon ↔ Kansai)
- [x] Book hotel (Namba)
- [ ] Register on Visit Japan Web & screenshot immigration/customs QR codes
- [ ] Buy travel insurance
- [ ] Buy & activate eSIM
- [ ] Add ICOCA (transit card) to phone wallet
- [ ] Prepare yen cash

---

> **[Writing tip]**
>
> Create a ![☑](guide-check.png) checkbox list with `- [ ] ` and `- [x] `.
>
> - Click a box in either Read mode or Edit mode to toggle completion. Save with **Ctrl+S** to keep changes in the file.

---

## 4. Day 1

1. Get to Incheon Airport 2.5 hours before departure
2. Check luggage and clear departure control
3. Clear immigration at Kansai Airport (keep Visit Japan Web QR screenshot ready)
4. Take Nankai Rapi:t to Namba (about 35 min) and drop bags at the hotel
5. Stroll around Dotonbori and grab dinner

---

> **[Writing tip]**
>
> Type a number and period like `1.` followed by a space at the start of a line to make a ![1](guide-number.png) numbered list.

---

## 5. Itinerary

| Date | Morning | Afternoon | Notes |
| :---: | --- | --- | --- |
| Day 1 (11/7 Sat) | Arrive at Kansai | Check-in, Dotonbori | Airport → Namba |
| Day 2 (11/8 Sun) | Osaka Castle | Kuromon Market, Shinsaibashi | Osaka city |
| Day 3 (11/9 Mon) | Fushimi Inari | Nishiki Market, Gion | Kyoto day trip |
| Day 4 (11/10 Tue) | Check-out | Depart Kansai | Remember tax-free refund |

---

> **[Writing tip]**
>
> Separate table cells with `|` (outer `|` at both ends can be omitted), and put a `---` line under the first row to make it a header row.
>
> - Click the **![table](guide-table.png) Table** button to pick the number of columns and rows and insert a table.
> - Place the cursor in a table to show the table toolbar, where you can set left/center/right alignment or use ![row-add](guide-row-add.png) **Add row**, ![row-remove](guide-row-remove.png) **Remove row**, ![column-add](guide-column-add.png) **Add column**, ![column-remove](guide-column-remove.png) **Remove column**, and ![table-delete](guide-table-delete.png) **Delete table**.
>
> Press Tab / Shift+Tab inside a table to move to the next/previous cell, and press Tab in the last cell to add a new row.
>
> Selecting and deleting some cells clears only their contents while keeping the table, whereas selecting and deleting the whole table removes the table itself.

---

## 6. Hotel & Getting Around

Staying at a business hotel near Namba Station
Should be super easy to get around

### 6-1. Hotel

- 5-minute walk from Namba Station
- 3 nights, no breakfast
- Twin room (2 people)

#### Check-In Notes

- Check-in 15:00 / check-out 11:00
- If we arrive early, drop bags at the front desk first
- Osaka accommodation tax: 600 yen per person, paid on site

### 6-2. Airport to Hotel

<table>
  <tr>
    <th>Route</th>
    <th>Train</th>
    <th>Time &amp; Fare</th>
  </tr>
  <tr>
    <td rowspan="2">Kansai Airport → Namba</td>
    <td>Nankai Rapi:t</td>
    <td>~35 min, 1,670 yen (all reserved seats)</td>
  </tr>
  <tr>
    <td>Nankai Airport Express</td>
    <td>~45 min, 970 yen (take this if bags are light)</td>
  </tr>
</table>

<details>
<summary>Show airport ticket note</summary>

Booking the Rapi:t express ticket online ahead of time can get you a discount.

</details>

---

> **[Writing tip]**
>
> When you need to merge table cells, you can use an HTML table like the one above.
> HTML tables do not currently have a table toolbar, so they must be edited in raw text.
>
> To fold away long extra notes, write `<details><summary>Title</summary>…</details>`.
> Click the title row to fold and unfold it, and write `<details open>` to have it expanded from the start.

---

### 6-3. Kyoto Day (Day 3)

Walking all day, so wear comfy shoes
Fushimi Inari gets packed after 10 AM, so we're heading out early

#### Day Trip Route
1. Leave hotel at 7:00, Midosuji Line to Umeda → JR Special Rapid to Kyoto Station (~1 hr)
2. Transfer to JR Nara Line, get off at Inari Station, arrive at Fushimi Inari before 8:00
   - Full summit round trip takes 2–3 hrs, so just go up to Yotsutsuji viewpoint and head back down
   - Grab lunch at Nishiki Market
3. Explore Gion streets in the afternoon
4. Grab dinner and head back to Osaka (Hankyu Kyoto-Kawaramachi → Umeda)

##### Stop 1: Fushimi Inari
- Gotta go early while it's empty for good photos
- About 1 to 1.5 hrs round trip to Yotsutsuji. Lots of stairs, might be rough?

###### Market & Alley Rules
- No eating while walking in Nishiki Market—finish in front of the stall you bought from
- No photos in south Gion private alleys (main Hanamikoji street is OK)

---

> **[Writing tip]**
>
> Step down ![H2](guide-heading.png) heading levels from `###` (H3) to `######` (H6) to add subheadings.
> Indent with three spaces when placing a bulleted list under a numbered list.

---

## 7. Estimated Budget

Generous **per-person estimate**. Changes with exchange rates and booking timing, so update with actual amounts as we pay.

| Item | Per Person | Total (2) | Notes |
| --- | ---: | ---: | :--- |
| Flights (round trip) | ~300,000 KRW | ~600,000 KRW | Budget airline—pray for no delays!!! |
| Hotel (3 nights) | ~225,000 KRW | ~450,000 KRW | 2 people, 1 room |
| Food (4 days) | ~450,000 KRW | ~850,000 KRW | Draft beer with every meal is a must |
| Transit | ~70,000 KRW | ~140,000 KRW | Includes airport & Kyoto round trips |
| Admissions & activities | ~50,000 KRW | ~100,000 KRW |  |
| Souvenirs & extras | ~100,000 KRW | ~200,000 KRW | Raid the drugstores |
| **Total** | **~1,195,000 KRW** | **~2,390,000 KRW** | |

---

> **[Writing tip]**
>
> In raw text, set table alignment with `:` on the second row (`---:` right, `:---` left, `:---:` center).

---

## 8. Places to Check Out

Spots worth dropping by if we have extra time

- Osaka
  | Place | Est. Time | Time of Day |
  | --- | ---: | --- |
  | Osaka Castle Main Keep | ~1 hr 30 min | Morning (opens 9:00) |
  | Kuromon Market? | ~1 hr | Before lunch |
  | Dotonbori River Cruise | ~20 min | Evening |
- Kyoto
  - Fushimi Inari (early morning)
  - Nishiki Market street snacks
  - Gion matcha dessert shop (need to buy gifts)
- Souvenirs to Bring Back
  - Snacks for friends
  - Drugstore essentials

Heard Kuromon Market is pricey and all tourists—probably skippable?

---

> **[Writing tip]**
>
> Put two spaces in front of every line of a table to nest it under the list item right above.
>
> - Click the **Indent** button on the table toolbar to move a table into the list item above it.

---

## 9. Booking Number & Useful Links

[Visit Japan Web](https://www.vjw.digital.go.jp/)

[Japan National Tourism Organization](https://www.japan.travel/)

[Kyoto City Official Travel Guide](https://kyoto.travel/en/)

Hotel booking number: `OSAKA-EXAMPLE-2026`. Mark confirmed items `Booked` and stuff to double-check `Needs check`.

---

> **[Writing tip]**
>
> ![link](guide-link.png) Write links as `[display text](URL)`. You can also select text and click **Link** to enter a URL.
>
> - With text selected, pasting a single-line URL starting with `http://` or `https://` (Ctrl+V) turns it right into a `[text](URL)` link. Press **Ctrl+Shift+V** (Paste without formatting) to replace it with the plain URL text instead.
> - Hold **Ctrl** and click a link while editing to open it. In Read mode, just click it.
>
> ![inline](guide-inline.png) Wrap text in `` ` `` to create **inline code** like `Needs check`, keeping the body font while making it stand out.

---

## 10. Exchange Rate & Tax-Free

Rate is **100 JPY ≈ 850 KRW**, so just multiply by 8.5

```text
KRW = JPY × 8.5
e.g.) 1,000 JPY × 8.5 = ~8,500 KRW
e.g.) 5,000 JPY × 8.5 = ~42,500 KRW
```

Starting Nov 2026, tax-free refunds happen all at once at the airport, so hang on to all receipts and items until departure!!

---

> **[Writing tip]**
>
> Put a ```` ``` ```` line above and below your text to make a ![code](guide-code.png) code block.
> You can write a language name after the opening line, like `text` above.
>
> - Formatting like bold does not apply inside code blocks.

---

## 11. Route Map

![Route map](example-image.png)

---

> **[Writing tip]**
>
> Insert an image with `![description](filename)`—just like a link with `!` in front.
>
> - Use the **![image](guide-image.png) Insert image** button or drag an image file into the editor window.
> - Keep image files in the same folder as the MD file (or a subfolder) and write a relative path from the MD file, such as the filename or `images/map.png`.
> - That way, images still show up on another PC as long as you move the MD file and image folder together. Full paths starting with a drive letter like `C:\Users\...` won't work on another PC.

---

## 12. Kyoto Day Flow

Decide the route based on the weather that morning.

```mermaid
flowchart TD
  A[Hotel check-out] --> B[Osaka Station]
  B --> C[Kyoto Station]
  C --> D{Raining?}
  D -->|Yes| E[Tearful Nishiki Market]
  D -->|No| F[Happy Fushimi Inari]
  E --> G[Hotel check-in]
  F --> G
```

---

> **[Writing tip]**
>
> Write steps or branches in a ```` ```mermaid ```` code block to display them as a diagram.
>
> - `A[text] --> B[text]` draws boxes and an arrow, `{text}` draws a decision diamond, and `-->|Yes|` puts text on the arrow.
> - If the syntax is wrong, it stays as a code block. Other Mermaid formats like sequence diagrams (`sequenceDiagram`), pie charts (`pie`), Gantt charts (`gantt`), and mindmaps (`mindmap`) work the same way.