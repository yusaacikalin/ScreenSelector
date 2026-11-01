using System.Diagnostics;
using ScreenSelector;

internal static class TranslationChecks
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    internal static async Task RunAsync()
    {
        var longText = new string('a', 4999) + "😀" + string.Concat(Enumerable.Repeat(" Test sentence.\n", 1000));
        var chunks = TranslationClient.SplitText(longText).ToArray();
        Require(string.Concat(chunks) == longText, "Chunking dropped source text");
        Require(chunks.All(part => part.Length <= 5000 && !char.IsHighSurrogate(part[^1]) &&
                                  !char.IsLowSurrogate(part[0])), "Invalid website chunk or split Unicode character");

        var calls = new List<string>();
        var running = 0;
        var maximumRunning = 0;
        var client = new TranslationClient(async (text, source, target, ct) =>
        {
            maximumRunning = Math.Max(maximumRunning, Interlocked.Increment(ref running));
            try
            {
                calls.Add(text);
                await Task.Delay(20, ct);
                return new TranslationResult(target + ":" + text, "en");
            }
            finally { Interlocked.Decrement(ref running); }
        });
        var repeated = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => client.TranslateAsync("Save", "auto", "tr", CancellationToken.None)));
        Require(calls.Count == 1 && repeated.All(r => r.Text == "tr:Save"), "Concurrent duplicate translations missed cache");
        await Task.WhenAll(client.TranslateAsync("Open", "en", "tr", CancellationToken.None),
            client.TranslateAsync("Close", "en", "tr", CancellationToken.None));
        Require(maximumRunning == 1, "Website requests overlapped");
        await client.TranslateAsync("Save", "auto", "de", CancellationToken.None);
        Require(calls.Count == 4, "Target languages shared the wrong cache entry");
        var splitResult = await client.TranslateAsync(longText, "en", "tr", CancellationToken.None);
        Require(splitResult.Text.Contains("😀") && calls.Skip(4).SequenceEqual(chunks.Distinct()), "Long text did not reach the website in order");
        var before = calls.Count;
        Require((await client.TranslateAsync("Türkçe", "tr", "tr", CancellationToken.None)).Text == "Türkçe" &&
                calls.Count == before, "Same-language text made a website request");

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try
        {
            await client.TranslateAsync("Save", "auto", "tr", cancelled.Token);
            throw new Exception("A cancelled cached request succeeded");
        }
        catch (OperationCanceledException) { }

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationClient = new TranslationClient(async (text, source, target, ct) =>
        {
            if (text == "cancel") { started.TrySetResult(); await Task.Delay(Timeout.Infinite, ct); }
            return new TranslationResult("ok", "en");
        });
        using var inFlight = new CancellationTokenSource();
        var pending = cancellationClient.TranslateAsync("cancel", "en", "tr", inFlight.Token);
        await started.Task;
        inFlight.Cancel();
        try { await pending; throw new Exception("An active request ignored cancellation"); }
        catch (OperationCanceledException) { }
        Require((await cancellationClient.TranslateAsync("next", "en", "tr", CancellationToken.None)).Text == "ok",
            "Cancellation blocked the next request");

        var attempts = 0;
        var retryClient = new TranslationClient((text, source, target, ct) =>
        {
            if (++attempts == 1) throw new InvalidOperationException("Website unavailable");
            return Task.FromResult(new TranslationResult("Kaydet", "en"));
        });
        try { await retryClient.TranslateAsync("Save", "en", "tr", CancellationToken.None); }
        catch (InvalidOperationException) { }
        Require((await retryClient.TranslateAsync("Save", "en", "tr", CancellationToken.None)).Text == "Kaydet" && attempts == 2,
            "A website error was cached as translated text");
        Console.WriteLine("PASS: website queue, duplicate cache, language separation, Unicode chunking, cancellation and retry");
    }

    internal static async Task CheckWebsiteAsync()
    {
        foreach (var (text, source, target, expected) in new[]
        {
            ("Please save your changes before closing the window.", "auto", "tr", "kaydedin"),
            ("Bu bilgisayar", "auto", "tr", "bilgisayar"),
            ("Merhaba dünya", "tr", "en", "world"),
            ("Save your changes. Close the window.\n\nPlease open the file. 😀", "en", "tr", "😀"),
            ("Hello world", "en", "zh", "世界")
        })
        {
            var watch = Stopwatch.StartNew();
            var result = await TranslationService.TranslateAsync(text, source, target, CancellationToken.None);
            Require(result.Text.Contains(expected, StringComparison.OrdinalIgnoreCase), "Unexpected website result: " + result.Text);
            if (text.Contains('\n'))
                Require(result.Text.Contains(". ") && result.Text.Contains("\n\n") && !result.Text.Contains("alternatives"),
                    "Sentence spacing/paragraphs were lost or tooltip text leaked into the result");
            Require(result.DetectedSourceLanguage == (source == "auto" ? (target == "tr" && text.StartsWith("Bu") ? "tr" : "en") : source),
                "Source language was not detected: " + result.DetectedSourceLanguage);
            Console.WriteLine($"WEB ({watch.Elapsed.TotalSeconds:F1}s, {result.DetectedSourceLanguage}->{target}): {result.Text}");
            watch.Restart();
            var cached = await TranslationService.TranslateAsync(text, source, target, CancellationToken.None);
            Require(cached == result && watch.Elapsed < TimeSpan.FromMilliseconds(100), "Repeat translation did not use cache");
        }
        Console.WriteLine("PASS: real Google Translate page, auto detection, unchanged target language, reverse translation, cache");
        Require(await GoogleTranslateWebsite.IsBrowserOpenAsync(), "Browser closed before the idle interval");
        Console.WriteLine("Checking that the browser is released after 30 seconds idle...");
        await Task.Delay(TimeSpan.FromSeconds(32));
        Require(!await GoogleTranslateWebsite.IsBrowserOpenAsync(), "Idle browser was left running");
        Console.WriteLine("PASS: idle browser released");
    }
}
