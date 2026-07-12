# Bundled syntax highlighter

`highlight.js` and its two theme stylesheets are embedded in the app and served from the same
loopback HTTP server that serves the rendered document (see `PdfExporter.ExportDataAsync`),
instead of being fetched from `cdnjs.cloudflare.com` on every single render. Code blocks appear
in most Markdown documents, so this was a real, unconditional external dependency on the hot
path of both the Author preview and CLI/GUI export — now it's fully local and works offline.

Licensed under the **BSD 3-Clause License** (see `LICENSE`), which permits bundling and
redistribution.

| File | Purpose | Source |
|------|---------|--------|
| `highlight.min.js` | The highlighter itself | [highlightjs/highlight.js](https://github.com/highlightjs/highlight.js) v11.9.0 |
| `atom-one-light.min.css` | Code theme for every built-in style except Japan Business | same, `src/styles/atom-one-light.css` |
| `grayscale.min.css` | Code theme for Japan Business | same, `src/styles/grayscale.css` |

`DocumentStyle.HighlightThemeUrl` still stores the original cdnjs URL (so existing saved custom
styles on disk keep deserializing unchanged); `HtmlTemplate` maps the two built-in URLs to the
bundled files above and only falls back to a live CDN `<link>` for some other URL a custom style
might carry — see `HighlightAssets`.
