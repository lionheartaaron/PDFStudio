<div align="center">

# PDFStudio

### **A free, MIT-licensed toolkit for PDFs: editing, security, signing, and Markdown-native authoring**

[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat&logo=dotnet)](https://dotnet.microsoft.com/)
[![Avalonia UI](https://img.shields.io/badge/UI-Avalonia-6C39A8?style=flat)](https://avaloniaui.net/)
[![Windows | Linux | macOS](https://img.shields.io/badge/Platform-Windows%20%7C%20Linux%20%7C%20macOS-0078D6?style=flat)]()
[![Offline-first](https://img.shields.io/badge/Offline-first-2ea44f?style=flat)]()
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)

*Merge, split, edit, encrypt, and sign PDFs, or write documents from scratch in Markdown with a live real-PDF preview. One engine, no subscription, nothing metered, no file ever leaves your machine.*

[Why](#why) • [Quick Start](#quick-start) • [Desktop App](#desktop-app) • [Features](#features) • [Usage](#usage) • [Signing](#a-note-on-signing) • [Forms](#a-note-on-forms) • [How It Works](#how-it-works)

<br>

<table>
<tr>
<td width="50%">

![Author tab in light theme: Markdown source next to its live, real PDF preview, showing headings, a syntax-highlighted code block, and a data table](Screenshots/author-light.avif)

</td>
<td width="50%">

![Author tab in dark theme, live preview rendering Mermaid git-graph and sequence diagrams](Screenshots/author-dark-flowcharts.avif)

</td>
</tr>
<tr>
<td width="50%" align="center"><sub>Write Markdown on the left, get the real exported PDF on the right &mdash; updated a few seconds after you stop typing</sub></td>
<td width="50%" align="center"><sub>Git-graph and sequence diagrams, rendered live and themed to match the document</sub></td>
</tr>
<tr>
<td width="50%">

![Sign & Fill tab: a guided walkthrough for signing and completing a PDF's fillable fields, with a captured signature ready to place](Screenshots/sign-and-fill.avif)

</td>
<td width="50%">

![Author tab in dark theme, live preview rendering Mermaid Sankey and pie chart diagrams](Screenshots/author-dark-charts.avif)

</td>
</tr>
<tr>
<td width="50%" align="center"><sub>Sign & Fill walks you field by field through signing and completing a document</sub></td>
<td width="50%" align="center"><sub>Sankey diagrams, pie charts, and more, all in the same live preview</sub></td>
</tr>
</table>

</div>

---

## Why

Adobe Reader already lets you sign a PDF for free. That's not the wall. The wall sits one
step later: touch the document's structure (merge two files, split one apart, reorder or delete
a page, edit its metadata, convert it) and Reader stops, and Acrobat Pro's subscription starts.
None of that work is hard (PDF is a 30-year-old, fully documented format), but everything past
*viewing and signing* has been fenced off and rented back a feature at a time.

PDFStudio removes that wall, and also replaces something people reach for out of habit rather
than merit:

| | Instead of | PDFStudio gives you |
|---|---|---|
| 📄 | **Acrobat Pro's subscription** | One free binary (desktop app and CLI) that edits, combines, secures, signs, and authors PDFs |
| 📝 | **Word, for anything that needs to look right** | A plain-text Markdown editor with a *live, real PDF preview*: you see the actual export pipeline's output, not an approximation |
| ✅ | **A green checkmark that means nothing past your own desk** | Honest trust reporting: self-signed identity works the same way here as in Acrobat, and PDFStudio says so instead of hiding it |

**On Word:** it wasn't built for this. It was built for print, then bent sideways to also
produce screens' worth of formatting cruft, fragile layout, and files that render differently
depending on whose machine opens them. PDFStudio's Author tab renders the *actual* output
pipeline a few seconds after you stop typing (the same PDF you'll export, paginated, styled,
with diagrams and fillable fields), not Word's guess at what printing might look like. Plain
text in, real PDF out. No format lock-in, no "which version of Office," no corrupted `.docx`
you can't recover.

**On trust:** a self-signed signature is trusted on your own machine the instant you create it
(same as Acrobat), but on a stranger's machine, Acrobat's self-signed IDs say "identity unknown"
too, until they import your certificate once. That gate is how self-signed identity works
everywhere; PDFStudio just says so, instead of showing a reassuring tick that means nothing past
your own desk. See [A note on signing](#a-note-on-signing) for the full honest breakdown.

Powered by [PdfSharp](https://github.com/empira/PDFsharp) for PDF work,
[Markdig](https://github.com/xoofx/markdig) + [PuppeteerSharp](https://github.com/hardkoded/puppeteer-sharp)
for Markdown conversion (with [Mermaid](https://mermaid.js.org/) diagrams), [YamlDotNet](https://github.com/aaubry/YamlDotNet)
for the frontmatter block, [SkiaSharp](https://github.com/mono/SkiaSharp) for reading images,
[Docnet](https://github.com/GowenGit/docnet) (PDFium) for the live preview,
[Avalonia](https://avaloniaui.net/) (with [AvaloniaEdit](https://github.com/AvaloniaUI/AvaloniaEdit) for the
Markdown editor) for the desktop UI, and [Spectre.Console](https://spectreconsole.net/) for the interactive
terminal UI.

Run it with no arguments and it opens a full desktop application. Pass a command and it
behaves as a CLI, with flags for scripting, or prompts when you leave arguments out. Same
engine either way: nothing in the GUI is a special case the CLI can't also do.

---

## Quick Start

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download) (to build) or the matching runtime (to run a published build).

### 1. Clone & build
```bash
git clone https://github.com/lionheartaaron/PDFStudio.git
cd PDFStudio
dotnet build -c Release
```
The executable is produced at `bin/Release/net10.0/pdfstudio.exe` (Windows) or
`bin/Release/net10.0/pdfstudio` (Linux/macOS).

### 2. Run it
```bash
pdfstudio                # no args → opens the desktop app
pdfstudio info report.pdf   # a command → runs as a CLI
```

Prebuilt installers (Windows MSI + portable zip, Linux .deb + AppImage, macOS .dmg for
Apple Silicon and Intel) are built by [`.github/workflows/release.yml`](.github/workflows/release.yml)
on every tagged release.

---

## Desktop App

Launch `pdfstudio` with no arguments (or double-click it) to open the [Avalonia](https://avaloniaui.net/)
desktop UI. It has seven tabs:

<details>
<summary><b>Author: Markdown editor with a live, real PDF preview</b></summary>
<br>

A split view: you write Markdown on the left, and the right pane shows the actual rendered PDF
(not an approximation): a few seconds after you stop typing, the document is re-rendered
through the real convert pipeline and its pages are shown, paginated. This is the Word
replacement: what you see is what gets exported, because it *is* what gets exported, just
rendered early.

- **New** opens a Word-like dialog to start from a searchable template gallery (Blank, report,
  letter, meeting notes, résumé, article, fax memo, flyer, plus signable Services Agreement,
  NDA, Photo & Media Release and Application Form; the last four carry real, fillable form
  and signature fields) with a style dropdown. New, Open and Load Example prompt before
  discarding unsaved edits.
- A **Document** menu chooses the document style, a named bundle of fonts + color scheme
  (5 built-ins: Default Blue, Autumn, Corporate, Festival, Japan Business, plus custom styles
  you create and save), and configures the running header & footer (three cells each, with
  `{title}` / `{author}` / `{date}` / `{time}` / `{page}` / `{pages}` tokens, and an option to
  omit them from the first page) and the document metadata (title/author/subject/keywords/creator
  + custom fields), all stored in the file's YAML frontmatter (the `---` block at the top, kept
  out of the editor by default; toggle it on in Settings to hand-edit it). Built-in style fonts
  are bundled with the app, so styled PDFs embed their fonts and render the same offline.
  Because Inter and JetBrains Mono (which carry Default Blue, body and code) are bundled as
  static faces rather than variable fonts, a Default Blue document exports with real, selectable,
  searchable text. Autumn, Corporate and Festival still use variable Google Fonts (Lora, Source
  Sans 3, Nunito); Chromium's PDF backend can't embed a variable font, so those three styles'
  body text is still flattened to non-selectable outline glyphs on export, same look, not real
  text. Japan Business (Space Mono) is unaffected.
- A **Font** toolbar button opens a picker (bundled Google fonts, previewed in-face and
  embedded offline, or any installed system font) and starts a font area that overrides the
  body font from that point until the next font marker, an "End font area" marker, or the end
  of the document; the markers show as clickable chips in the editor. Headings in an area
  follow its font; code stays monospaced. An optional size (in points) can be set alongside the
  font; when set, it overrides every element in the area, headings included, to that exact size.
- A **Field** toolbar button (and Insert → Form Field) drops a fillable form field (text, text
  area, checkbox or dropdown) into the text, and **✍ Signature** places a signature block. They
  flow with the document like any other content, and the live preview shows them as the real,
  interactive fields they become.
- **Document → Digital Signature** signs the PDF on export: the first time, one click creates
  your signing identity; after that it just signs (see [A note on signing](#a-note-on-signing)).
- **Export PDF** opens a dialog to confirm metadata, choose page setup (size + margins), and
  either password-protect or digitally sign the PDF (not both: encrypting would rewrite the
  bytes a signature covers, and break it).

</details>

<details>
<summary><b>Composer: combine mixed sources into one document</b></summary>
<br>

Combine a mix of Markdown, image and PDF sources into one document. Drag files in or add
them, reorder them, set metadata (title/author/subject/keywords) and security (encryption +
permissions), then Preview or Export.

</details>

<details>
<summary><b>Converter: images and Markdown into PDF</b></summary>
<br>

Images → PDF (page size, orientation, fit, margin, JPEG quality) and Markdown → PDF.

</details>

<details>
<summary><b>Organize: rearrange an existing PDF's pages</b></summary>
<br>

Open a PDF and rotate / remove / extract / reorder / split its pages, with a live page preview.

</details>

<details>
<summary><b>Secure: inspect, encrypt, and decrypt</b></summary>
<br>

Inspect a PDF (pages, size, encryption, permissions, metadata), edit its metadata, and encrypt
(AES-128/256 with permissions) or decrypt it.

</details>

<details>
<summary><b>Sign & Fill: walk through signing and completing a document</b></summary>
<br>

Open a PDF that needs completing and let it walk you through. When a document has signature
fields, a **Sign this document** banner appears: you confirm who you're signing as once, then it
steps through every empty field in reading order (type a value, tick a box, pick from a
dropdown, or add your signature), with a Fill in / Skip choice on each (skip the fields that
are someone else's to complete). Date lines fill in with today automatically, and the field
it's on is spotlighted on the page as you go. At the end a "Your document is signed!" panel
takes you straight to Save. Every signature is a standard digital signature (see below), and
because they're appended, a document already signed by another party keeps their signature
intact: the fields you fill beside your signature are covered by it.

You can also work on the page by hand: drag a box to place a *signature block* or a form field
(text, checkbox, dropdown, list, or an empty signature field for someone else), then **Apply
fields** writes a real AcroForm; **Fill form…** and **Flatten** edit or freeze an existing form;
**Sign one field…** signs a single block. **Capture signature…** takes your handwriting, drawn
with the mouse, typed in a handwriting face, or imported as a PNG. Reopening a signed PDF shows
whether each signature is intact and whether the signer is trusted on this computer, and badges
each signed block on the page.

You can open a PDF here directly: drag a PDF onto the window, or run `pdfstudio open file.pdf`,
and an unsigned document lands on this tab ready to sign or fill.

</details>

<details>
<summary><b>Settings</b></summary>
<br>

Light/dark/system theme, preview cadence, whether to show the frontmatter block in the editor,
export defaults, and Chromium status.

</details>

Preferences are stored in `%APPDATA%/PDFStudio/settings.json`.

---

## Features

#### Create
| Command | What it does |
|---|---|
| `convert` | Markdown → polished, print-ready PDF (GitHub-flavored Markdown, syntax-colored code, smart page breaks, Mermaid diagrams: flowcharts, sequence/ER diagrams, pie charts, themed to match the document, rendered by headless Chromium). Honours the document's YAML frontmatter, including `style:`; `--style <name>` overrides it. Field markers like `[[text: full_name]]` become real fillable form fields, see [A note on forms](#a-note-on-forms) |
| `image` | One or more images (PNG, JPEG, WebP, GIF, BMP, …) → PDF, one image per page, aspect ratio preserved and centred, orientation auto-matched to each image |

#### Combine & split
| Command | What it does |
|---|---|
| `merge` | Combine multiple PDFs into one, stripping metadata. Image files listed alongside PDFs are converted to pages on the fly |
| `split` | Split into one file per page, fixed-size chunks, or arbitrary ranges |
| `extract` | Copy selected pages (in any order) into a new PDF |
| `remove` | Drop selected pages |
| `reorder` | Rearrange a document's pages |
| `nup` | 2-up / 4-up imposition (several source pages per sheet) |

#### Edit
| Command | What it does |
|---|---|
| `rotate` | Rotate pages by 90 / 180 / 270 degrees |
| `meta` | View or edit document metadata (title, author, subject, keywords, creator, dates, custom keys) |
| `watermark` | Stamp semi-transparent text or an image onto pages |
| `optimize` | Flate-compress content streams, see [the honest note](#a-note-on-optimize) |

#### Forms
| Command | What it does |
|---|---|
| `form list` | Every field, its type, current value, options and page |
| `form fill` | Set values (`--set Name=Aaron`, repeatable, or `--data values.json`). No `--set` prompts per field. `--flatten` burns the values in |
| `form flatten` | Burn current values into the page and remove the form: renders identically everywhere, no longer editable |
| `form add` | Create fields from a JSON spec (`--from fields.json`): text (incl. multi-line), checkbox, dropdown, list box, radio group, signature |

#### Secure
| Command | What it does |
|---|---|
| `protect` | Encrypt with owner/user passwords and granular permissions (AES-128 or AES-256) |
| `unlock` | Remove a password from a PDF you can open |
| `sign` | Apply a standard PDF digital signature (`/Adobe.PPKLite`, `/SubFilter /adbe.pkcs7.detached`), see [A note on signing](#a-note-on-signing) |
| `cert` | Create a self-signed signing certificate (`cert new [--trust]`), describe one (`cert info`), or export the shareable public certificate (`cert export`) |

#### Inspect
| Command | What it does |
|---|---|
| `info` | Pages, page size, PDF version, encryption status + permissions, full metadata, digital signatures |
| `verify` | Recompute the signed byte range and validate the PKCS#7 blob; understands counter-signatures and reports certificate trust. Exits non-zero if a signature is present but doesn't hold up |

Most page/edit operations share a page-range syntax: `1-3,5,8-` (ranges, single pages,
open-ended ends, plus `even` / `odd` / `all` / `last`).

---

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download) (to build) or the matching runtime (to run).
- Only `convert` needs Chromium; it downloads a private copy once on first use
  (to `%LOCALAPPDATA%/PDFStudio/chromium`). Every other command is pure PdfSharp, no download.
- `convert` fetches web fonts and (for documents that use them) the Mermaid runtime from CDNs at
  render time, so it needs internet access. Without it, text still converts; diagrams fall back
  to showing their source. Syntax-coloring themes are bundled with the app and served locally,
  not fetched.
- `image` and image-in-`merge` use SkiaSharp to decode files: no download, no browser.
- Text watermarks, signature appearances, and flattened form fields resolve fonts themselves —
  an installed font on the machine (Arial, or its equivalent on Linux/macOS) where there is one,
  one of the app's own bundled faces otherwise — so they render (and need no download) on
  Windows, Linux and macOS alike.
- `sign`, `cert`, `verify` and `form` are fully offline and need no download; signing uses .NET's
  in-box cryptography. The only exception is `sign --tsa`, which contacts a timestamp authority.

---

## Usage

```
pdfstudio                     Launch the desktop app (Author, Composer, Converter, …)
pdfstudio menu                Interactive terminal menu (the old no-arg behaviour)
pdfstudio <command> [args]    Run a command (add --help to any command)
pdfstudio --help              Full command list
pdfstudio --version           Show version
```

### Output policy for editing commands

Editing commands (`meta`, `rotate`, `remove`, `extract`, `reorder`, `protect`, `unlock`,
`watermark`, `nup`, `optimize`, `sign`, `form`) never overwrite your input by default. They write
a sibling file named `"<name> (<operation>).pdf"`. Override with:

- `-o, --output <path>`: write to an explicit path.
- `-i, --in-place`: overwrite the original (confirmed unless `-y`).
- `-p, --password <pw>`: supply a password for an encrypted input.

<details>
<summary><b>Examples</b></summary>

```bash
# Inspect
pdfstudio info report.pdf

# Metadata
pdfstudio meta report.pdf                                  # view
pdfstudio meta report.pdf --title "Q3 Report" --author "A. Lionheart"
pdfstudio meta report.pdf --set Department=Finance --clear # custom key + clear standard fields

# Pages
pdfstudio split report.pdf                    # one file per page
pdfstudio split report.pdf --every 10         # chunks of 10 pages
pdfstudio split report.pdf --ranges 1-3,4-6   # a file per range
pdfstudio extract report.pdf --pages 2-5,8 -o excerpt.pdf
pdfstudio remove  report.pdf --pages 3,7
pdfstudio rotate  report.pdf 90 --pages 2-4
pdfstudio reorder report.pdf --order 3,1,2,4,5
pdfstudio nup     report.pdf --per 2 --landscape

# Forms
# Author one in Markdown ([[text: full_name]], [[check: agree]], [[sign: applicant]])
# and `convert` turns the markers into real fillable fields:
pdfstudio convert application.md -o application.pdf

pdfstudio form list  application.pdf                       # what fields are in there?
pdfstudio form fill  application.pdf --set FullName="Aaron Lionheart" --set Agree=Yes
pdfstudio form fill  application.pdf --data values.json --flatten
pdfstudio form flatten application.pdf                     # burn values in; no longer editable
pdfstudio form add   contract.pdf --from fields.json       # create a fillable form

# Sign
pdfstudio cert new --name "Aaron Lionheart" --password s3cret -o signing.pfx
pdfstudio sign contract.pdf --cert signing.pfx --reason "Approval" --location "London, UK"
pdfstudio sign contract.pdf --cert signing.pfx --rect 60,90,250,72 --image signature.png
pdfstudio sign contract.pdf --cert signing.pfx --invisible          # crypto only, nothing drawn
pdfstudio sign contract.pdf --cert signing.pfx --tsa http://timestamp.digicert.com
pdfstudio verify "contract (signed).pdf"                            # is it still intact?

# Secure
pdfstudio protect report.pdf --owner s3cret --user opener --no-copy --aes256
pdfstudio unlock  report.pdf --password s3cret

# Watermark / stamp
pdfstudio watermark report.pdf --text DRAFT --opacity 0.15 --color red
pdfstudio watermark report.pdf --image logo.png --position topright --scale 0.25

# Combine / convert
pdfstudio merge ./invoices -o all-invoices.pdf
pdfstudio merge cover.png report.pdf appendix.jpg -o packet.pdf   # images become pages
pdfstudio merge ./mixed --images                                  # folder scan incl. images
pdfstudio convert notes.md notes.pdf                              # ```mermaid blocks render
pdfstudio convert notes.md notes.pdf --style Autumn               # apply a document style

# Images → PDF
pdfstudio image photo.jpg                              # → photo.pdf (A4, aspect preserved)
pdfstudio image ./scans -o scans.pdf                  # a folder of images, one per page
pdfstudio image slide.png --page fit                  # page sized exactly to the image
pdfstudio image cover.png --fit cover --page letter   # fill the page, crop overflow
```
</details>

### Drag & drop

Drop a `.md` file, a folder, or PDFs onto the executable and PDFStudio picks the right action:
a Markdown file → `convert`; a folder or multiple PDFs → `merge`; a single PDF → a per-file
action menu (info, split, rotate, protect, …).

---

## A note on signing

The signature is the real thing: `/Filter /Adobe.PPKLite`, `/SubFilter /adbe.pkcs7.detached`, a
detached PKCS#7/CMS blob computed over the document's `/ByteRange`. `pdfstudio verify` recomputes
that range and checks the blob against it, so flipping a single byte anywhere in the signed
region turns the verdict to *not intact*.

Signing is meant to be one click. Acrobat opens with a certificate chooser, which is where most
people give up and send an unsigned PDF instead. Here, the first time you sign, one button mints
a signing identity and remembers it; every signature after that is just *Sign*. You can also sign
with a digital ID already on this computer, the same IDs Acrobat uses (`sign --list-ids`, or the
dropdown in the sign dialog), or bring your own `.pfx`.

<details>
<summary><b>Signing more than once: the way Acrobat does it</b></summary>
<br>

A signed document is signed by appending an incremental update (ISO 32000 §7.5.6): the original
bytes are left untouched and the new signature is added after them. This is exactly how Acrobat
signs, and it is what makes two-party documents work: party A signs one block, saves, sends the
file on; party B opens the *signed* file and signs the other block, and A's signature stays
valid because the bytes A signed never changed.

`verify` understands this. An earlier signature necessarily stops short of the end of a
counter-signed file; PDFStudio confirms a *later* valid signature covers the rest and reports
"intact, then countersigned by …" instead of crying tampering. And it is not fooled: if the
appended update changed a page (or anything other than adding a signature), that earlier
signature is reported as broken, naming what was swapped.

Author a document with a signature block per party (`[[sign: client_signature]]`,
`[[sign: provider_signature]]`, the Services Agreement and NDA templates do this), then
`sign … --field <name>` each in turn.

</details>

<details>
<summary><b>Trust: the honest version</b></summary>
<br>

This is the part Adobe's marketing glosses over. When you sign in Acrobat with a self-signed
digital ID, the green check you see is only on your own machine, because Acrobat automatically
trusts IDs created on that machine. Send the file to someone else and their Acrobat shows
*"validity unknown / the signer's identity is unknown"*, the identical result you get from any
self-signed signature, PDFStudio's included. The *only* way to a green check on a stranger's
machine with no action from them is a certificate from a CA on the Adobe Approved Trust List
(AATL), which costs money and is issued per-person after identity checks. That gate (not any
magic in the signing itself) is the real "stranglehold."

PDFStudio does not pretend otherwise. What it does:

- Trusts your identity on this computer when you create it (a one-time Windows prompt), so your
  own signatures show as valid here, matching the Acrobat experience.
- Signs with an ID your machine already trusts (`--id`), the cleanest path to a no-warnings
  signature for a user who already has a digital ID.
- Gives you the file to share: a public `.cer` written next to every identity (`cert export`
  makes one from any `.pfx`). A recipient imports it once and your signature is valid for them
  forever, the same one-time step Acrobat's own self-signed IDs require.
- Tells the truth in `verify`: "trusted on this computer", "self-signed, not trusted unless you
  trust this certificate", or "trusted, chains to a root this computer trusts", rather than a
  reassuring tick that means nothing to the next reader.

The bigger point: a PDFStudio signature is a standard ISO 32000 signature that any compliant
tool verifies, and `pdfstudio verify` is an independent checker that needs no Adobe product at
all. The liberation isn't obtaining a blessed certificate; it's not needing Adobe to be the
arbiter of whether a signature is real.

</details>

<details>
<summary><b>Other honest limits</b></summary>
<br>

- Your minted signing key is stored without a password. That is what makes one-click signing
  possible, and it means anyone who can read your Windows user profile could sign as you, the
  same trust model as a browser's saved passwords. The key lives in
  `%APPDATA%/PDFStudio/Certificates/`. If that isn't good enough, sign with a store ID (`--id`)
  or import a password-protected `.pfx`: PDFStudio remembers where it is but never what unlocks
  it, and asks every time.
- An optional RFC-3161 timestamp proves *when* you signed and keeps the signature valid after
  the certificate expires. It is off by default (matching a fresh Acrobat) because it needs the
  internet. And, contrary to a common belief, it does not make a self-signed signer trusted;
  that is the certificate-trust question above.
- Signing does not encrypt. An encrypted PDF must be unlocked before it can be signed
  (encrypt-then-sign is the wrong order, and sign-then-encrypt would break the byte range), so
  `sign` refuses an encrypted input and says why.
- Verification checks integrity and reports trust separately. It proves the document is
  unmodified and identifies the signer's certificate, and it reports whether that certificate is
  trusted *on this computer*; it does not claim a self-signed certificate is CA-backed.

</details>

---

## A note on forms

<details open>
<summary><b>Authoring a form in Markdown</b></summary>
<br>

Drop a field marker into the text and it becomes a real, fillable PDF field. The Field and
✍ Signature toolbar buttons write these for you, but they are plain text and can be typed:

| Marker | Becomes |
|---|---|
| `[[text: full_name]]` | a single-line text field |
| `[[text: address size=340x72 multiline]]` | a multi-line text area |
| `[[text: email required]]` | a mandatory field |
| `[[check: agree]]` / `[[check: news checked]]` | a checkbox, optionally ticked |
| `[[choice: plan; Basic, Pro, Premium Annual]]` | a dropdown (choices follow the `;`) |
| `[[sign: applicant]]` | where the digital signature is drawn |

Options: `size=WxH` (CSS px), `value=…`, `required`, `readonly`, `multiline`, `checked`. A
marker inside a code fence stays literal text, so a document can document the syntax. A
malformed or duplicate marker is shown in the page as an error, never silently dropped.

**How the fields find their place.** A Markdown document has no coordinates: where a field
lands depends on reflow, pagination and page size, and only the browser that lays the document
out knows the answer. So PDFStudio asks it: each marker is rendered as a sized box that is also
a link, and Chromium's print-to-PDF records every link as an annotation with its exact
rectangle and page. After the render, PDFStudio harvests those rectangles, discards the links,
and builds real AcroForm widgets in their place. The layout engine does the layout; nothing is
guessed. (Real hyperlinks in your document are left alone.)

Because the box's border is painted into the page itself, the field is visible in any viewer
(including a printed or flattened copy) while the widget on top makes it interactive.

</details>

<details>
<summary><b>Building forms on an existing PDF</b></summary>
<br>

`form add` (and the Sign & Fill tab) writes AcroForm fields at the PDF-object level (widget
annotations, `/AcroForm`, `/DA`/`/DR`, appearance streams) because PdfSharp can read and fill
forms but not create them. The generated fields round-trip through PdfSharp's own parser as the
correct typed fields and render as a real interactive form.

Filled values rely on `/NeedAppearances`, which asks the viewer to draw the field contents. Most
viewers honour it; the ones that don't will show an empty-looking field. `flatten` is the fix
and the safer choice for anything you send onwards: it draws the values into the page itself and
removes the form, so the result looks the same in every viewer (and can no longer be edited).

</details>

---

## A note on `optimize`

PdfSharp can flate-compress content streams and drop unused/duplicate objects on save, but it
does not downsample or re-encode embedded images. So `optimize` helps text/vector-heavy PDFs but
does little for image-heavy ones, and can occasionally make an already-compact file slightly
larger. The command reports the before/after size honestly.

---

## How It Works

| Area | Library |
|---|---|
| PDF read/write/edit | PdfSharp |
| Encryption / permissions | PdfSharp (AES-128 / AES-256) |
| Digital signatures | PdfSharp + .NET PKCS#7 / CMS |
| Certificates | .NET X.509 (in-box, no CA needed) |
| Form fields (AcroForm) | PdfSharp + low-level PDF objects |
| Form field placement | Chromium link annotations (see [above](#a-note-on-forms)) |
| Markdown parse | Markdig |
| Frontmatter (YAML) | YamlDotNet |
| Mermaid diagrams | mermaid.js (CDN, in-page) |
| HTML → PDF | PuppeteerSharp (headless Chromium) |
| Image decode | SkiaSharp |
| PDF → bitmap (preview) | Docnet.Core (PDFium) |
| Desktop UI | Avalonia (AvaloniaEdit for the Markdown editor) |
| App icons | Material Design Icons (Apache-2.0) |
| Console UI | Spectre.Console |

```
PDFStudio/
├── Commands/      # thin CLI wrappers, one per command
├── Pdf/           # PageRange, PdfDocumentAccess, one service per concern
│   ├── Signing/   #   certificates and digital signatures
│   └── Forms/     #   reading, filling, flattening and building AcroForms
├── Conversion/     # Markdown → PDF pipeline (Markdig + PuppeteerSharp + Mermaid)
├── Imaging/        # image → PDF
├── Merging/        # PDF merging
├── App/             # shared CLI plumbing
├── Gui/             # desktop app (Views/ + ViewModels/ + Services/)
├── Templates/       # the Author tab's starter document gallery
├── Assets/          # bundled fonts + syntax-highlight themes, embedded offline
└── Packaging/       # Windows MSI, Linux .deb/AppImage, macOS .app installers
```

The desktop app is a thin MVVM shell over the very same services the CLI uses: no business
logic is duplicated.

---

## Testing

```bash
dotnet test
```
An xUnit test suite (`Tests/`) covering PDF operations, signing/verification, and form handling.
Runs on every push/PR via [`.github/workflows/ci.yml`](.github/workflows/ci.yml).

---

## Releasing

See [RELEASING.md](RELEASING.md) for the `develop` → `main` branch flow and how to cut a
tagged release.

---

## License

MIT. Use freely in personal and commercial projects.

---

<div align="center">

**PDFStudio** · *Everything past viewing and signing, without the subscription.*

[GitHub](https://github.com/lionheartaaron/PDFStudio) • [Issues](https://github.com/lionheartaaron/PDFStudio/issues)

</div>
