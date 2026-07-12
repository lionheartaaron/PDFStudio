# Bundled fonts

These TrueType fonts are embedded in the app so the built-in document **Styles** (and the
Author font picker) render with the right typography — accurately in the in-app preview and
fully offline in exported PDFs (via `@font-face` data URIs), without depending on the Google
Fonts CDN.

All are licensed under the **SIL Open Font License, Version 1.1** (see `OFL.txt`), which
permits bundling and redistribution.

| File(s) | Family | Source | Used by |
|---------|--------|--------|---------|
| `Inter-Regular` / `-Medium` / `-SemiBold` / `-Bold` / `-Italic` / `-BoldItalic` | Inter (static) | [rsms/inter](https://github.com/rsms/inter) v4.1 | **Default Blue** — the body font of every document that doesn't say otherwise |
| `JetBrainsMono-Regular` / `-Bold` / `-Italic` / `-BoldItalic` | JetBrains Mono (static) | [JetBrains/JetBrainsMono](https://github.com/JetBrains/JetBrainsMono) v2.304 | Code in **every** built-in style |
| `Lora.ttf` | Lora (variable, wght) | [google/fonts](https://github.com/google/fonts) | Autumn |
| `SourceSans3.ttf` | Source Sans 3 (variable, wght) | google/fonts | Corporate |
| `Nunito.ttf` | Nunito (variable, wght) | google/fonts | Festival |
| `SpaceMono-*` (4 faces) | Space Mono (static) | google/fonts | Japan Business |

## Why static faces, not variable fonts

**Prefer static faces.** Skia's PDF backend — the one Chromium uses for print-to-PDF, and so the
one behind every PDF this app exports — *cannot embed a variable font*. When it meets one it falls
back to emitting each glyph as a **Type 3 outline procedure**: the page still looks correct, but
the text is no longer text. It cannot be selected, searched, copied, or read by a screen reader.

This was measured, not assumed. Rendering one document containing a variable font and a static
font side by side produces:

| Font | Kind | In the PDF |
|------|------|-----------|
| Inter, Roboto | variable | `/Subtype /Type3` — glyph outlines, no `/BaseFont`, no text |
| Space Mono, Georgia | static | `/Subtype /Type0` with a `/ToUnicode` map — real, selectable text |

Inter and JetBrains Mono carry the default style (body, headings, and all code), so both ship as
static faces — only the weights and styles the template actually asks for (400/500/600/700 plus
italics). With those two bundled, a default-style document exports with **zero** Type 3 fonts.

Lora, Source Sans 3 and Nunito are still variable, so the three styles that use them (Autumn,
Corporate, Festival) still export their body text as outlines. Swapping them for static instances
would fix that too.

Merriweather is listed in Default Blue's font set but the template never references `--font-serif`,
so it is fetched and never drawn.

Copyright and Reserved Font Names for each family are recorded in the upstream `OFL.txt` of
that family; the bundled `OFL.txt` carries the license terms in full.
