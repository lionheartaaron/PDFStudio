using Xunit;

// Commands drive a single shared static AnsiConsole.Console (see ConsoleCapture) and several
// static, process-wide services (font resolution, PuppeteerSharp's Chromium instance). Running
// test collections in parallel would race on that shared state, so the whole assembly runs
// sequentially — simpler and more reliable than auditing every command for hidden statics.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
