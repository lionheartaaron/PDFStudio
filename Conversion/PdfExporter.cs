using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PuppeteerSharp;
using PuppeteerSharp.Media;
using Spectre.Console;
using PdfStudio.App;

namespace PdfStudio.Conversion;

internal static class PdfExporter
{
    private static readonly string CacheDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PDFStudio", "chromium");

    // Guards the download so a warm-up call racing a render's own EnsureBrowserAsync (or two
    // renders firing close together on first run) waits on one download instead of kicking off
    // two concurrent BrowserFetcher.DownloadAsync() calls against the same destination folder.
    private static readonly SemaphoreSlim DownloadGate = new(1, 1);

    // Set once by WarmUpAsync (desktop UI only). When on, ExportAsync reuses a single
    // long-lived browser instead of launching/tearing one down per render — see AcquireBrowserAsync.
    private static bool _warmModeEnabled;
    private static Task<IBrowser>? _warmBrowserTask;
    private static readonly object WarmLock = new();

    /// <summary>True if a private Chromium build has already been downloaded.</summary>
    public static bool IsBrowserInstalled() =>
        new BrowserFetcher(new BrowserFetcherOptions { Path = CacheDir })
            .GetInstalledBrowsers().Any();

    /// <summary>
    /// Downloads Chromium if it is missing — console-free, for the desktop UI.
    /// <paramref name="progress"/> receives a 0–100 percentage when available.
    /// Returns immediately if a build is already present.
    /// </summary>
    public static async Task EnsureBrowserAsync(IProgress<int>? progress)
    {
        if (IsBrowserInstalled()) return;

        await DownloadGate.WaitAsync();
        try
        {
            var fetcher = new BrowserFetcher(new BrowserFetcherOptions { Path = CacheDir });
            if (fetcher.GetInstalledBrowsers().Any()) return; // someone else finished it first

            // The fetcher doesn't surface byte-level progress here; report a coarse start/finish
            // so callers can show an indeterminate "downloading" state.
            progress?.Report(0);
            await fetcher.DownloadAsync();
            progress?.Report(100);
        }
        finally
        {
            DownloadGate.Release();
        }
    }

    /// <summary>
    /// Enables the desktop UI's persistent-browser mode and launches it: one Chromium instance
    /// is downloaded/started once and then reused by every subsequent <see cref="ExportAsync"/>
    /// call (preview renders, exports) instead of each paying its own launch+CDN-fetch cost.
    /// Safe to call once at GUI startup; callers don't need to await it before rendering —
    /// <see cref="EnsureBrowserAsync(IProgress{int})"/>'s download gate and the cached launch
    /// task mean a render that starts mid-warm-up just waits on the same download/launch.
    /// </summary>
    public static async Task WarmUpAsync(IProgress<int>? progress = null)
    {
        _warmModeEnabled = true;
        await EnsureBrowserAsync(progress);
        await GetWarmBrowserAsync();
    }

    // CloseAsync sends "Browser.close" over the CDP websocket and awaits the reply — with no
    // timeout of its own. If Chromium is wedged (or the connection is half-dead but not yet
    // marked closed), that await never returns. GuiEntry blocks the process's Main thread on
    // ShutdownWarmBrowserAsync, so a stuck CloseAsync means the whole exe outlives its window,
    // sitting invisible in Task Manager until force-killed. Bound the wait and hard-kill the
    // process tree if the graceful close doesn't land in time.
    private static readonly TimeSpan WarmBrowserShutdownTimeout = TimeSpan.FromSeconds(3);

    /// <summary>Closes the persistent browser started by <see cref="WarmUpAsync"/>, if any, so no
    /// orphaned Chromium process outlives the GUI. Call once on app shutdown.</summary>
    public static async Task ShutdownWarmBrowserAsync()
    {
        Task<IBrowser>? task;
        lock (WarmLock) { task = _warmBrowserTask; _warmBrowserTask = null; }
        if (task is null) return;

        IBrowser? browser = null;
        try
        {
            browser = await task.ConfigureAwait(false);

            var closeTask = browser.CloseAsync();
            var completed = await Task.WhenAny(closeTask, Task.Delay(WarmBrowserShutdownTimeout))
                .ConfigureAwait(false);
            if (completed != closeTask)
                throw new TimeoutException("Chromium did not close within the shutdown timeout.");
        }
        catch
        {
            // Graceful close failed or timed out — make sure the Chromium process tree doesn't
            // survive us regardless of why (killing an already-exited process is a no-op).
            try { browser?.Process?.Kill(entireProcessTree: true); }
            catch { /* best-effort shutdown */ }
        }
    }

    private static Task<IBrowser> GetWarmBrowserAsync()
    {
        lock (WarmLock)
        {
            _warmBrowserTask ??= LaunchBrowserAsync();
            return _warmBrowserTask;
        }
    }

    private static Task<IBrowser> LaunchBrowserAsync() =>
        Puppeteer.LaunchAsync(new LaunchOptions
        {
            Headless       = true,
            ExecutablePath = GetChromiumExecutable(),
            Args           = ["--no-sandbox", "--disable-setuid-sandbox", "--disable-dev-shm-usage"]
        });

    /// <summary>Gets the browser to render with: the shared warm instance in desktop-UI mode
    /// (relaunched once if it was killed/crashed out from under us), or a freshly launched
    /// one-off instance otherwise (CLI, tests) — <paramref name="owned"/> tells the caller
    /// whether it's responsible for closing it afterwards.</summary>
    private static async Task<(IBrowser Browser, bool Owned)> AcquireBrowserAsync()
    {
        if (!_warmModeEnabled)
            return (await LaunchBrowserAsync(), true);

        var browser = await GetWarmBrowserAsync();
        if (browser.IsConnected) return (browser, false);

        // The warm instance died since we launched it — relaunch once and keep it cached.
        lock (WarmLock) { _warmBrowserTask = null; }
        return (await GetWarmBrowserAsync(), false);
    }

    public static async Task EnsureBrowserAsync()
    {
        var fetcher = new BrowserFetcher(new BrowserFetcherOptions { Path = CacheDir });

        if (fetcher.GetInstalledBrowsers().Any()) return;

        AnsiConsole.MarkupLine("[dim]Chromium not found — downloading once to:[/] [grey]{0}[/]", CacheDir);

        await AnsiConsole.Status()
            .Spinner(Spinner.Known.Dots2)
            .SpinnerStyle(Style.Parse(Theme.Accent))
            .StartAsync("Downloading Chromium (this happens only once)…", async _ =>
            {
                await fetcher.DownloadAsync();
            });

        AnsiConsole.MarkupLine("[green]✓[/] Chromium ready.");
    }

    /// <summary>Renders straight to a file on disk — the one place in this pipeline that has
    /// to touch disk, since a real export needs a real file. Preview/in-process callers should
    /// use <see cref="ExportDataAsync"/> instead.</summary>
    public static async Task ExportAsync(string html, string outputPath, PdfRenderOptions options)
    {
        var pdf = await ExportDataAsync(html, options);
        await File.WriteAllBytesAsync(outputPath, pdf);
    }

    /// <summary>Renders Chromium's output straight to a byte array — no temp file.</summary>
    public static async Task<byte[]> ExportDataAsync(string html, PdfRenderOptions options)
    {
        var (browser, owned) = await AcquireBrowserAsync();
        try
        {
            await using var page = await browser.NewPageAsync();

            // Surface the in-page diagram measurements (see HtmlTemplate.fitDiagramsToPage)
            // to the trace listener so it's observable why a tall diagram was scaled down.
            page.Console += (_, e) =>
            {
                var text = e.Message.Text;
                if (text.StartsWith("mermaid diagram", StringComparison.Ordinal) ||
                    text.TrimStart().StartsWith('→'))
                    System.Diagnostics.Debug.WriteLine($"[PDFStudio] {text}");
            };

            // Serve the HTML from a loopback HTTP server rather than a file:// URL. A real
            // http:// origin is required for the mermaid ES module (and the diagram-type
            // chunks it lazily imports) to load from the CDN — Chrome blocks cross-origin
            // module loads on file:// pages, though classic scripts like highlight.js work.
            // The same server also hosts the bundled highlight.js script/theme (HighlightAssets)
            // at their fixed local paths, so those never touch the network either.
            var routes = new Dictionary<string, (byte[] Body, string ContentType)>(HighlightAssets.Routes)
            {
                ["/"] = (Encoding.UTF8.GetBytes(html), "text/html"),
            };
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _ = ServeAsync(listener, routes);   // fire-and-forget; stopped in finally

            try
            {
                // `Load`, not `Networkidle0` — the render-blocking resources this page actually
                // depends on (the hljs script, its theme stylesheet) already block the load
                // event; webfonts and mermaid load asynchronously after it and are waited for
                // explicitly below. Networkidle0 forces a mandatory ~500ms no-network-activity
                // window on top of all that on every single render, for no benefit here.
                await page.GoToAsync($"http://127.0.0.1:{port}/",
                    new NavigationOptions { WaitUntil = [WaitUntilNavigation.Load], Timeout = 60_000 });

                // Two things still load asynchronously after `load`: web fonts (bundled families
                // are instant data: URIs, but a CDN Google Font is a real fetch) and, if the
                // document has one, the mermaid diagram module (window.__renderReady, set by the
                // inline script in HtmlTemplate). Wait for both so nothing is captured half-drawn
                // or in a fallback font. If either stalls (a CDN is unreachable), cap the wait and
                // print anyway — the raw diagram source / fallback font stay visible as a graceful
                // degradation rather than a frozen preview.
                try
                {
                    await page.WaitForFunctionAsync(
                        "() => document.fonts.status === 'loaded' && window.__renderReady === true",
                        new WaitForFunctionOptions { Timeout = 20_000, PollingInterval = 50 });
                }
                catch (WaitTaskTimeoutException)
                {
                    AnsiConsole.MarkupLine("[yellow]![/] [dim]Font or diagram rendering timed out; exporting anyway.[/]");
                }

                return await RenderPdfDataAsync(page, options);
            }
            finally
            {
                listener.Stop();
            }
        }
        finally
        {
            // Warm-mode browsers stay alive for the next render; only close ones we launched
            // just for this call (CLI / tests / warm-up not yet enabled).
            if (owned) await browser.CloseAsync();
        }
    }

    /// <summary>
    /// Minimal loopback HTTP/1.1 server that serves <paramref name="routes"/> by exact request
    /// path (<c>/</c> for the document, plus whatever local assets it references — see
    /// <see cref="HighlightAssets"/>). Uses a raw <see cref="TcpListener"/> (no admin/URL-ACL
    /// needed, unlike <c>HttpListener</c>). Runs until the listener is stopped.
    /// </summary>
    private static async Task ServeAsync(
        TcpListener listener, IReadOnlyDictionary<string, (byte[] Body, string ContentType)> routes)
    {
        try
        {
            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var stream = client.GetStream();
                try
                {
                    var scratch = new byte[8192];
#pragma warning disable CA2022
                    int read = await stream.ReadAsync(scratch);
#pragma warning restore CA2022
                    string path = RequestPath(Encoding.ASCII.GetString(scratch, 0, read));

                    byte[] head;
                    if (routes.TryGetValue(path, out var resource))
                    {
                        head = Encoding.ASCII.GetBytes(
                            "HTTP/1.1 200 OK\r\n" +
                            $"Content-Type: {resource.ContentType}; charset=utf-8\r\n" +
                            $"Content-Length: {resource.Body.Length}\r\n" +
                            "Cache-Control: no-store\r\n" +
                            "Connection: close\r\n\r\n");
                        await stream.WriteAsync(head);
                        await stream.WriteAsync(resource.Body);
                    }
                    else
                    {
                        head = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nConnection: close\r\n\r\n");
                        await stream.WriteAsync(head);
                    }
                    await stream.FlushAsync();
                }
                catch { /* per-connection error; keep serving */ }
            }
        }
        catch (ObjectDisposedException) { /* listener stopped */ }
        catch (InvalidOperationException) { /* listener stopped */ }
        catch (SocketException) { /* listener stopped */ }
    }

    /// <summary>The request-target of an HTTP/1.1 request line ("GET /path HTTP/1.1"). Falls
    /// back to "/" for anything malformed rather than throwing — a partial/odd read should 404
    /// or serve the document, never crash the server loop.</summary>
    private static string RequestPath(string requestLine)
    {
        int start = requestLine.IndexOf(' ');
        int end = start < 0 ? -1 : requestLine.IndexOf(' ', start + 1);
        return start < 0 || end < 0 ? "/" : requestLine[(start + 1)..end];
    }

    private static async Task<byte[]> RenderPdfDataAsync(IPage page, PdfRenderOptions options)
    {
        // Straightforward case: a single render, entirely in memory.
        if (!options.SuppressOnFirstPage || !options.DisplayHeaderFooter)
            return await page.PdfDataAsync(BasePdfOptions(options));

        // "Header/footer off on the first page" is not something Chromium can express in one
        // pass. Render twice from the same already-loaded page (no second navigation): once
        // with the header/footer on every page, and once — just the first page — with them
        // off. Then swap the clean first page into the full document. Body pagination is
        // identical between the two passes because the margins match, so page 1 lines up.
        var full = await page.PdfDataAsync(BasePdfOptions(options));

        var firstOptions = BasePdfOptions(options);
        firstOptions.DisplayHeaderFooter = false;
        firstOptions.HeaderTemplate = null;
        firstOptions.FooterTemplate = null;
        firstOptions.PageRanges = "1";
        var firstClean = await page.PdfDataAsync(firstOptions);

        return MergeFirstPage(full, firstClean);
    }

    private static PdfOptions BasePdfOptions(PdfRenderOptions options) => new()
    {
        Format              = options.Format,
        PrintBackground     = true,
        DisplayHeaderFooter = options.DisplayHeaderFooter,
        HeaderTemplate      = options.HeaderHtml,
        FooterTemplate      = options.FooterHtml,
        MarginOptions       = options.Margins,
    };

    // Replaces page 1 of the full render with the header/footer-free version, preserving the
    // rest of the document (and any /Info Chromium set from the HTML <title>).
    private static byte[] MergeFirstPage(byte[] full, byte[] cleanFirstPage)
    {
        using var fullStream = new MemoryStream(full);
        using var firstStream = new MemoryStream(cleanFirstPage);
        using var doc = PdfReader.Open(fullStream, PdfDocumentOpenMode.Modify);
        using var first = PdfReader.Open(firstStream, PdfDocumentOpenMode.Import);

        // Insert the clean first page at the front, then drop the original (now at index 1).
        doc.InsertPage(0, first.Pages[0]);
        doc.Pages.RemoveAt(1);

        using var outStream = new MemoryStream();
        doc.Save(outStream);
        return outStream.ToArray();
    }

    private static string? GetChromiumExecutable() =>
        new BrowserFetcher(new BrowserFetcherOptions { Path = CacheDir })
            .GetInstalledBrowsers()
            .FirstOrDefault()
            ?.GetExecutablePath();
}
