using System.Globalization;

namespace PdfStudio.Conversion;

internal static class HtmlTemplate
{
    /// <summary>
    /// Wraps a rendered Markdown body in the full themed HTML document. The look — fonts,
    /// colors, code theme and mermaid palette — comes from <paramref name="style"/> (see
    /// <see cref="DocumentStyle"/>). <paramref name="extraFonts"/> carries any ad-hoc fonts a
    /// document's font areas reference, so they're loaded/embedded alongside the style's fonts.
    /// </summary>
    public static string Build(
        string htmlBody, string title, DocumentStyle style, IEnumerable<FontRef>? extraFonts = null)
    {
        // Only pull in the mermaid runtime (an external CDN module) when the document
        // actually uses it. Markdig's Diagrams extension (part of UseAdvancedExtensions)
        // renders ```mermaid fences as <pre class="mermaid">…</pre>; we also tolerate the
        // language-mermaid form in case the extension is ever swapped out.
        bool hasMermaid = htmlBody.Contains("class=\"mermaid\"", StringComparison.Ordinal)
                       || htmlBody.Contains("language-mermaid", StringComparison.Ordinal);
        string mermaidModule = hasMermaid ? BuildMermaidModule(style) : string.Empty;

        // Bundled fonts inline as @font-face; the rest come from one Google-Fonts <link>.
        var fontCss = FontAssets.BuildFontCss(style.Fonts.Concat(extraFonts ?? []));
        string fontFaceStyle = string.IsNullOrEmpty(fontCss.FontFaceCss)
            ? string.Empty
            : $"<style>\n{fontCss.FontFaceCss}  </style>";
        string fontLinks = fontCss.CdnLinkHtml;

        // Only pay for the Google Fonts handshake when a document actually pulls a family from
        // there — the curated styles embed their fonts as data: URIs and need no preconnect at
        // all, but the hint was previously unconditional, opening a needless DNS+TLS round trip
        // to Google's servers (and delaying network-idle) on every render of the common case.
        string preconnect = string.IsNullOrEmpty(fontLinks)
            ? string.Empty
            : """
              <link rel="preconnect" href="https://fonts.googleapis.com" />
              <link rel="preconnect" href="https://fonts.gstatic.com" crossorigin />
              """;

        // The two curated themes are bundled and served locally (see HighlightAssets); a custom
        // style naming some other stylesheet URL still gets it fetched live, same as before.
        string hljsUrl = HighlightAssets.TryGetLocalThemePath(style.HighlightThemeUrl) ?? style.HighlightThemeUrl;
        string fontSize = style.BaseFontPt.ToString(CultureInfo.InvariantCulture);
        string rootVars = BuildRootVars(style);

        return $$"""
        <!DOCTYPE html>
        <html lang="en">
        <head>
          <meta charset="UTF-8" />
          <meta name="viewport" content="width=device-width, initial-scale=1.0" />
          <title>{{title}}</title>

          <!-- Fonts -->
          {{preconnect}}
          {{fontLinks}}
          {{fontFaceStyle}}

          <!-- Syntax Highlighting -->
          <link rel="stylesheet" href="{{hljsUrl}}" />
          <script src="{{HighlightAssets.ScriptPath}}"></script>

          <style>
            /* Reset & Base */
            *, *::before, *::after { box-sizing: border-box; margin: 0; padding: 0; }

        {{rootVars}}

            body {
              font-family: var(--font-body);
              font-size: {{fontSize}}pt;
              line-height: 1.55;
              color: var(--text-primary);
              background: #fff;
              max-width: var(--page-width);
              margin: 0 auto;
              padding: 0 24px;
              -webkit-font-smoothing: antialiased;
            }

            /* Cover Block */
            .doc-cover {
              padding: 28px 0 18px;
              border-bottom: 3px solid var(--accent);
              margin-bottom: 28px;
              page-break-after: avoid;
            }

            .doc-cover h1 {
              font-family: var(--font-body);
              font-size: 22pt;
              font-weight: 700;
              line-height: 1.2;
              color: var(--text-primary);
              letter-spacing: -0.02em;
              margin: 0 0 8px;
              border: none;
              padding: 0;
            }

            /* First content element must not double-gap after the cover rule */
            main > *:first-child { margin-top: 0 !important; }

            /* Headings */
            h1, h2, h3, h4, h5, h6 {
              font-family: var(--font-body);
              font-weight: 700;
              color: var(--text-primary);
              line-height: 1.25;
              margin-top: 1.5em;
              margin-bottom: .35em;
              page-break-after: avoid;
              break-after: avoid;
            }

            /* H1 - major section title: full-width underline */
            h1 { font-size: 16pt; letter-spacing: -.02em; border-bottom: 2px solid var(--border); padding-bottom: .25em; }

            /* H2 - subsection: left accent bar, no underline */
            h2 {
              font-size: 13pt;
              letter-spacing: -.01em;
              border-left: 4px solid var(--accent);
              padding-left: .55em;
              color: var(--text-primary);
            }

            /* H3 - sub-subsection: thinner left bar in muted accent */
            h3 {
              font-size: 11pt;
              border-left: 3px solid var(--accent-soft);
              padding-left: .5em;
              color: var(--accent);
            }

            h4 { font-size: 10pt; color: var(--text-secondary); font-weight: 600; }
            h5 { font-size: 9.5pt; color: var(--text-secondary); font-weight: 600; }
            h6 { font-size: 9pt;   color: var(--text-muted);     font-weight: 600; }

            /* Auto anchors from Markdig */
            h1 a, h2 a, h3 a, h4 a, h5 a, h6 a { color: inherit; text-decoration: none; }

            /* Paragraphs */
            p { margin-bottom: .65em; orphans: 3; widows: 3; }

            /* Links */
            a { color: var(--accent); text-decoration: underline; text-underline-offset: 2px; }

            /* Strong / Em */
            strong { font-weight: 600; }
            em     { font-style: italic; }

            /* Horizontal Rule */
            hr {
              border: none;
              border-top: 1px solid var(--border);
              margin: 1.2em 0;
              page-break-after: avoid;
            }

            /* Lists */
            ul, ol {
              padding-left: 1.5em;
              margin-bottom: .65em;
            }
            li { margin-bottom: .18em; }
            li > ul, li > ol { margin-top: .18em; margin-bottom: .18em; }

            /* Task lists */
            ul.contains-task-list { list-style: none; padding-left: .3em; }
            .task-list-item { display: flex; align-items: flex-start; gap: .45em; }
            .task-list-item input[type="checkbox"] {
              margin-top: .22em;
              accent-color: var(--accent);
              width: 13px; height: 13px;
              flex-shrink: 0;
              cursor: default;
            }

            /* Blockquote */
            blockquote {
              border-left: 3px solid var(--quote-bar);
              background: var(--accent-light);
              padding: .55em 1em;
              margin: .9em 0;
              border-radius: 0 4px 4px 0;
              color: var(--text-secondary);
              page-break-inside: avoid;
              break-inside: avoid;
            }
            blockquote p:last-child { margin-bottom: 0; }

            /* Inline Code */
            code {
              font-family: var(--font-mono);
              font-size: .83em;
              background: var(--code-bg);
              border: 1px solid var(--code-border);
              border-radius: 3px;
              padding: .1em .35em;
              color: var(--code-text);
              white-space: pre-wrap;
              word-break: break-word;        /* don't split identifiers mid-char */
              overflow-wrap: break-word;
            }

            /* Code Blocks */
            pre {
              position: relative;            /* anchor for the lang badge */
              background: var(--pre-bg);
              border: 1px solid var(--code-border);
              border-radius: 6px;
              padding: .65em 5em .65em .9em; /* right padding keeps text clear of badge */
              margin: .8em 0;
              overflow-x: auto;
              page-break-inside: avoid;
              break-inside: avoid;
            }
            pre code {
              font-family: var(--font-mono);
              font-size: .82em;
              background: none;
              border: none;
              padding: 0;
              color: inherit;
              white-space: pre;
              word-break: normal;
              overflow-wrap: normal;
              border-radius: 0;
            }

            /* Tables */
            /* Wrapper div provides border-radius + overflow clip.
               border-collapse:collapse and border-radius are incompatible,
               so the radius lives on the wrapper instead of the table. */
            .table-wrapper {
              border: 1px solid var(--border);
              border-radius: 6px;
              overflow: hidden;              /* clips thead corners */
              margin: .9em 0;
              page-break-inside: avoid;
              break-inside: avoid;
            }
            table {
              width: 100%;
              border-collapse: collapse;
              font-size: .84em;
              table-layout: auto;
            }
            thead tr {
              background: var(--accent);
              color: var(--thead-text);
            }
            thead th {
              padding: .35em .65em;
              font-weight: 600;
              text-align: left;
              font-size: .88em;
              letter-spacing: .025em;
              border-right: 1px solid rgba(255,255,255,.18); /* column separator */
            }
            thead th:last-child { border-right: none; }
            tbody tr:nth-child(even) { background: var(--table-stripe); }
            td {
              padding: .28em .65em;
              border-bottom: 1px solid var(--border);
              border-right: 1px solid var(--border);  /* subtle column lines */
              vertical-align: top;
              word-break: break-word;
              overflow-wrap: anywhere;
            }
            td:last-child { border-right: none; }
            tbody tr:last-child td { border-bottom: none; }
            /* Inline code inside table cells - break freely to avoid overflow */
            td code { word-break: break-all; overflow-wrap: anywhere; white-space: pre-wrap; }

            /* Code block language badge */
            pre .lang-badge {
              position: absolute;
              top: .4em;
              right: .6em;
              font-family: var(--font-mono);
              font-size: 7pt;
              font-weight: 500;
              color: var(--text-muted);
              letter-spacing: .06em;
              text-transform: uppercase;
              user-select: none;
              pointer-events: none;
            }

            /* Print: show href after external links */
            @media print {
              /* A form-field box is an anchor too (its href is how the exporter finds it — see
                 FormFieldProcessor), but it is not a link the reader should chase. Exclude it, or
                 every field would be followed by a sentinel URL. */
              a[href^="http"]:not(.pdf-field)::after {
                content: " (" attr(href) ")";
                font-size: .78em;
                color: var(--text-muted);
                word-break: break-all;
              }
              /* Suppress URL expansion inside tables - would destroy column widths */
              td a[href^="http"]:not(.pdf-field)::after,
              th a[href^="http"]:not(.pdf-field)::after { content: none; }
            }

            /* Lists: handle loose items (Markdig wraps them in <p>) */
            li > p { margin-bottom: .18em; }
            li > p:last-child { margin-bottom: 0; }

            /* Font areas: an author-inserted region overriding the body font. Both the
               property and the custom prop are set so the override reaches inherited text
               (p/li/td) and var-driven text (headings) alike; code keeps --font-mono. */
            .font-area { }

            /* Images */
            img {
              max-width: 100%;
              height: auto;
              border-radius: 4px;
              display: block;
              margin: .9em auto;
              page-break-inside: avoid;
              break-inside: avoid;
            }

            /* Mermaid Diagrams.
               Markdig emits <pre class="mermaid">, so reset the code-block <pre> styling
               (background/border/padding/monospace) once mermaid has rendered the SVG. */
            .mermaid {
              margin: 1.1em 0;
              text-align: center;
              page-break-inside: avoid;
              break-inside: avoid;
              background: none;
              border: none;
              padding: 0;
              line-height: initial;
              white-space: normal;
            }
            .mermaid svg {
              max-width: 100%;
              height: auto;
              display: block;
              margin: 0 auto;
            }
            /* Fallback styling if a diagram hasn't rendered (raw source stays visible).
               mermaid marks processed nodes with data-processed, so this targets only
               the un-rendered state. */
            .mermaid:not([data-processed]) {
              font-family: var(--font-mono);
              font-size: .82em;
              white-space: pre-wrap;
              text-align: left;
              background: var(--code-bg);
              border: 1px solid var(--code-border);
              border-radius: 6px;
              padding: .65em .9em;
              color: var(--text-secondary);
            }

            /* Figures (Markdig) */
            figure {
              margin: .9em 0;
              page-break-inside: avoid;
              break-inside: avoid;
            }
            figcaption {
              text-align: center;
              font-size: .82em;
              color: var(--text-muted);
              margin-top: .3em;
            }

            /* Definition Lists */
            dl { margin-bottom: .65em; }
            dt { font-weight: 600; margin-top: .45em; }
            dd { margin-left: 1.2em; color: var(--text-secondary); }

            /* Footnotes */
            .footnotes {
              margin-top: 1.8em;
              padding-top: .8em;
              border-top: 1px solid var(--border);
              font-size: .84em;
              color: var(--text-secondary);
            }

            /* Math */
            .math { font-style: italic; color: var(--text-secondary); }

            /* Form Fields
               Each box is an anchor whose sentinel URL Chromium turns into a link annotation —
               that annotation's rectangle is how the exporter learns where the field landed
               (see FormFieldProcessor). The border is painted into the page, so the field stays
               visible even when the form is flattened or printed blank. */
            .pdf-field {
              display: inline-block;
              vertical-align: middle;
              box-sizing: border-box;
              /* No text in the box, and none of the anchor's own styling. */
              font-size: 0;
              line-height: 0;
              white-space: nowrap;
              overflow: hidden;
              text-decoration: none !important;
              border: 1px solid var(--border);
              border-radius: 3px;
              background: #f8fafc;
            }
            .pdf-field--check  { border-radius: 2px; }
            .pdf-field--area   { vertical-align: top; }
            .pdf-field--choice::after {
              content: "\25BE";              /* ▾ — reads as a dropdown at a glance */
              float: right;
              margin: 1px 4px 0 0;
              font-size: 8pt;
              line-height: 1.6;
              color: var(--text-secondary);
            }
            .pdf-field--sign {
              border-style: dashed;
              background: transparent;
              vertical-align: top;
            }
            .pdf-field--sign::after {
              content: "Signature";
              display: block;
              margin: 4px 0 0 6px;
              font-size: 7.5pt;
              line-height: 1;
              color: var(--text-secondary);
            }
            /* A malformed marker is shown, not silently dropped. */
            .pdf-field-error {
              display: inline-block;
              padding: 0 5px;
              border: 1px solid #fca5a5;
              border-radius: 3px;
              background: #fee2e2;
              color: #b91c1c;
              font-size: .82em;
            }

            /* Page Break Helpers */
            .page-break { page-break-after: always; break-after: always; }

            /* Keep section headings with their first paragraph/element */
            h1 + p, h2 + p, h3 + p,
            h1 + ul, h2 + ul, h3 + ul,
            h1 + ol, h2 + ol, h3 + ol,
            h1 + table, h2 + table, h3 + table { page-break-before: avoid; break-before: avoid; }

            /* Print Overrides */
            @media print {
              body { max-width: none; padding: 0; font-size: {{fontSize}}pt; }
              a    { color: var(--accent); }
              pre, blockquote, table, figure { page-break-inside: avoid; break-inside: avoid; }
              h1, h2, h3, h4 { page-break-after: avoid; break-after: avoid; }
            }
          </style>
        </head>
        <body>
          <div class="doc-cover">
            <h1>{{title}}</h1>
          </div>
          <main>
            {{htmlBody}}
          </main>
          <script>
            // Promote ```mermaid fenced blocks to diagram nodes *before* highlighting,
            // so highlight.js leaves them alone and the mermaid module can render them.
            // textContent yields the decoded source (entities like --&gt; become -->).
            document.querySelectorAll('pre > code.language-mermaid').forEach(code => {
              const holder = document.createElement('div');
              holder.className = 'mermaid';
              holder.textContent = code.textContent;
              code.closest('pre').replaceWith(holder);
            });

            // Syntax highlighting + language badge
            document.querySelectorAll('pre code').forEach(block => {
              hljs.highlightElement(block);
              const lang = (block.className.match(/language-(\S+)/) || [])[1];
              if (lang && lang !== 'plaintext' && lang !== 'text') {
                const badge = document.createElement('span');
                badge.className = 'lang-badge';
                badge.textContent = lang;
                block.closest('pre').appendChild(badge);
              }
            });

            // Task list checkboxes: read-only
            document.querySelectorAll('.task-list-item input[type="checkbox"]').forEach(cb => {
              cb.disabled = true;
            });

            // Tables: wrap for border-radius + smart column nowrap
            document.querySelectorAll('table').forEach(table => {
              // Wrap in a div so border-radius works alongside border-collapse:collapse
              const wrapper = document.createElement('div');
              wrapper.className = 'table-wrapper';
              table.parentNode.insertBefore(wrapper, table);
              wrapper.appendChild(table);

              // Measure max text length per column; short columns get nowrap
              const rows = Array.from(table.querySelectorAll('tr'));
              if (!rows.length) return;
              const colCount = Math.max(...rows.map(r => r.cells.length));
              for (let c = 0; c < colCount; c++) {
                const cells = rows.map(r => r.cells[c]).filter(Boolean);
                const maxLen = Math.max(...cells.map(cell => cell.textContent.trim().length));
                if (maxLen <= 28) {
                  cells.forEach(cell => { cell.style.whiteSpace = 'nowrap'; });
                }
              }
            });

            // When there are no diagrams, the page is ready to print immediately.
            // Otherwise the mermaid module below flips this flag once it finishes.
            if (!document.querySelector('.mermaid')) window.__renderReady = true;
          </script>
          {{mermaidModule}}
        </body>
        </html>
        """;
    }

    /// <summary>The <c>:root</c> custom-property block, sourced from the style's tokens.</summary>
    private static string BuildRootVars(DocumentStyle s) => $$"""
            :root {
              --text-primary:   {{s.TextPrimary}};
              --text-secondary: {{s.TextSecondary}};
              --text-muted:     {{s.TextMuted}};
              --accent:         {{s.Accent}};
              --accent-soft:    {{s.AccentSoft}};
              --accent-light:   {{s.AccentLight}};
              --border:         {{s.Border}};
              --code-bg:        {{s.CodeBg}};
              --code-border:    {{s.CodeBorder}};
              --code-text:      {{s.CodeText}};
              --pre-bg:         {{s.PreBg}};
              --quote-bar:      {{s.QuoteBar}};
              --table-stripe:   {{s.TableStripe}};
              --thead-text:     {{s.TheadText}};
              --page-width:     820px;
              --font-body:      {{s.FontBody}};
              --font-serif:     {{s.FontSerif}};
              --font-mono:      {{s.FontMono}};
            }
        """;

    /// <summary>
    /// ESM module that renders every <c>.mermaid</c> node with a theme derived from the
    /// document <see cref="DocumentStyle"/> (most variables map from the color tokens; the
    /// note pair and pie ramp come from <see cref="MermaidPalette"/>). Injected only when the
    /// document actually contains a mermaid block. Sets <c>window.__renderReady</c> when done
    /// (even on failure) so <see cref="PdfExporter"/> knows when the page is printable.
    /// </summary>
    private static string BuildMermaidModule(DocumentStyle s)
    {
        string Pie(int i) => s.Mermaid.Pie.Count > i ? s.Mermaid.Pie[i] : "#cccccc";
        return $$"""
        <script type="module">
          import mermaid from 'https://cdn.jsdelivr.net/npm/mermaid@11/dist/mermaid.esm.min.mjs';
          (async () => {
            try {
              mermaid.initialize({
                startOnLoad: false,
                securityLevel: 'loose',
                theme: 'base',
                fontFamily: "{{s.FontBody}}",
                themeVariables: {
                  background: '#ffffff',
                  primaryColor: '{{s.AccentLight}}',
                  primaryBorderColor: '{{s.Accent}}',
                  primaryTextColor: '{{s.TextPrimary}}',
                  secondaryColor: '{{s.CodeBg}}',
                  secondaryBorderColor: '{{s.AccentSoft}}',
                  secondaryTextColor: '{{s.TextPrimary}}',
                  tertiaryColor: '#ffffff',
                  tertiaryBorderColor: '{{s.Border}}',
                  tertiaryTextColor: '{{s.TextPrimary}}',
                  lineColor: '{{s.TextSecondary}}',
                  textColor: '{{s.TextPrimary}}',
                  mainBkg: '{{s.AccentLight}}',
                  nodeBorder: '{{s.Accent}}',
                  nodeTextColor: '{{s.TextPrimary}}',
                  clusterBkg: '{{s.CodeBg}}',
                  clusterBorder: '{{s.CodeBorder}}',
                  titleColor: '{{s.TextPrimary}}',
                  edgeLabelBackground: '#ffffff',
                  labelBackground: '#ffffff',
                  fontSize: '14px',
                  actorBkg: '{{s.AccentLight}}',
                  actorBorder: '{{s.Accent}}',
                  actorTextColor: '{{s.TextPrimary}}',
                  actorLineColor: '{{s.TextMuted}}',
                  signalColor: '{{s.TextSecondary}}',
                  signalTextColor: '{{s.TextPrimary}}',
                  noteBkgColor: '{{s.Mermaid.NoteBg}}',
                  noteBorderColor: '{{s.Mermaid.NoteBorder}}',
                  noteTextColor: '{{s.TextSecondary}}',
                  pie1: '{{Pie(0)}}',
                  pie2: '{{Pie(1)}}',
                  pie3: '{{Pie(2)}}',
                  pie4: '{{Pie(3)}}',
                  pie5: '{{Pie(4)}}',
                  pie6: '{{Pie(5)}}'
                },
                flowchart: { useMaxWidth: true, htmlLabels: true, curve: 'basis', padding: 12 },
                sequence: { useMaxWidth: true, mirrorActors: true },
                gantt: { useMaxWidth: true },
                er: { useMaxWidth: true },
                pie: { useMaxWidth: true }
              });
              await mermaid.run({ nodes: document.querySelectorAll('.mermaid') });
              fitViewBoxToContent();
              fitDiagramsToPage();
            } catch (e) {
              console.error('mermaid render failed', e);
            } finally {
              window.__renderReady = true;
            }

            // Mermaid sometimes computes a viewBox that is a little short of what it actually
            // draws — sequence diagrams are the worst offender: a trailing activation
            // rectangle, closing note or self-message loop can render past the bottom edge
            // mermaid reported. The outer <svg>'s default overflow:hidden then flush-clips
            // whatever falls outside that (too-short) viewBox. Rather than guess at a fixed
            // pad, measure the real rendered content with getBBox() and grow the viewBox to
            // actually contain it — diagrams mermaid already measured correctly are untouched.
            function fitViewBoxToContent() {
              const MARGIN = 3; // viewBox units; getBBox() ignores stroke width, so add a sliver back
              document.querySelectorAll('.mermaid svg').forEach(svg => {
                const vb = svg.viewBox && svg.viewBox.baseVal;
                if (!vb) return;
                let bbox;
                try { bbox = svg.getBBox(); } catch { return; } // nothing rendered to measure
                const originalHeight = vb.height;              // vb.height is live — snapshot before mutating
                const neededHeight = (bbox.y + bbox.height) - vb.y + MARGIN;
                if (neededHeight <= originalHeight) return;    // mermaid's own viewBox already covers the content
                svg.setAttribute('viewBox', `${vb.x} ${vb.y} ${vb.width} ${neededHeight}`);
                console.info(`mermaid diagram: grew viewBox height ${Math.round(originalHeight)}→${Math.round(neededHeight)}px ` +
                  `(measured content bottom at ${Math.round(bbox.y + bbox.height)}px)`);
              });
            }

            // Measure every rendered diagram and, when one is taller than a single
            // printable page, scale it down so it fits (aspect ratio preserved).
            //
            // Mermaid renders with useMaxWidth:true, i.e. it scales each diagram to the
            // container *width*. A diagram that is intrinsically tall — sequence diagrams
            // in particular — can therefore end up taller than one page. Since it also
            // carries page-break-inside:avoid, the browser can't split it and clips the
            // bottom. Capping the width to the height-limited size makes it fit one page.
            function fitDiagramsToPage() {
              // Keep in sync with PdfExporter: A4 page, 18mm top + 18mm bottom margins.
              const PAGE_H_MM   = 297, MARGIN_MM = 18;
              const PX_PER_MM   = 96 / 25.4;                 // CSS px at 96 dpi
              const BLOCK_MARGIN_PX = 30;                    // .mermaid top+bottom margin
              const SAFETY      = 0.97;                       // guard against rounding/clip
              const maxPx = (PAGE_H_MM - 2 * MARGIN_MM) * PX_PER_MM * SAFETY - BLOCK_MARGIN_PX;

              document.querySelectorAll('.mermaid svg').forEach(svg => {
                const rect = svg.getBoundingClientRect();
                const vb   = svg.viewBox && svg.viewBox.baseVal;
                const intrinsicW = vb && vb.width  ? vb.width  : rect.width;
                const intrinsicH = vb && vb.height ? vb.height : rect.height;
                console.info(
                  `mermaid diagram: rendered ${Math.round(rect.width)}x${Math.round(rect.height)}px, ` +
                  `intrinsic ${Math.round(intrinsicW)}x${Math.round(intrinsicH)}px, page cap ${Math.round(maxPx)}px`);

                if (rect.height > maxPx && intrinsicH > 0) {
                  // Width whose height-limited render exactly fills one page.
                  const fitWidth = maxPx * (intrinsicW / intrinsicH);
                  svg.style.maxWidth  = fitWidth + 'px';
                  svg.style.maxHeight = maxPx + 'px';
                  console.info(`  → too tall; capped width to ${Math.round(fitWidth)}px`);
                }
              });
            }
          })();
        </script>
        """;
    }
}
