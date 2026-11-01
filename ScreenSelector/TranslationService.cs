namespace ScreenSelector;

internal sealed record TranslationResult(string Text, string DetectedSourceLanguage);
internal sealed record TranslatedTextLine(string Text, RectangleF Bounds, string? SourceText = null);

internal static class TranslationService
{
    private static readonly TranslationClient Client = new(GoogleTranslateWebsite.TranslateAsync);

    public static async Task<IReadOnlyList<TranslatedTextLine>> TranslateLinesAsync(
        IReadOnlyList<OcrTextLine> lines, string sourceLanguage, string targetLanguage,
        CancellationToken cancellationToken)
    {
        // Keep each reply associated with its original bounds; duplicates use the cache.
        var results = new List<TranslatedTextLine>(lines.Count);
        foreach (var line in lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await TranslateAsync(line.Text, sourceLanguage, targetLanguage, cancellationToken);
            results.Add(new TranslatedTextLine(result.Text, line.Bounds, line.Text));
        }
        cancellationToken.ThrowIfCancellationRequested();
        return results;
    }

    public static Task<TranslationResult> TranslateAsync(string text, string sourceLanguage,
        string targetLanguage, CancellationToken cancellationToken) =>
        Client.TranslateAsync(text, sourceLanguage, targetLanguage, cancellationToken);
}

internal sealed class TranslationClient(
    Func<string, string, string, CancellationToken, Task<TranslationResult>> translate)
{
    private readonly SemaphoreSlim _queue = new(1);
    private readonly Dictionary<(string Source, string Target, string Text), TranslationResult> _cache = new();
    private readonly Queue<(string Source, string Target, string Text)> _cacheOrder = new();
    internal const int PageCharacterLimit = 5000;

    internal async Task<TranslationResult> TranslateAsync(string text, string sourceLanguage,
        string targetLanguage, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidOperationException("Çevrilecek metin boş.");
        sourceLanguage = string.IsNullOrWhiteSpace(sourceLanguage) ? "auto" : sourceLanguage;
        if (string.IsNullOrWhiteSpace(targetLanguage) || targetLanguage == "auto")
            throw new InvalidOperationException("Çeviri için bir hedef dil seçin.");
        if (sourceLanguage == targetLanguage) return new TranslationResult(text, sourceLanguage);

        await _queue.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var parts = new List<string>();
            var detected = sourceLanguage;
            foreach (var part in SplitText(text))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(part)) continue;
                var key = (sourceLanguage, targetLanguage, part);
                if (!_cache.TryGetValue(key, out var result))
                {
                    result = await translate(part, sourceLanguage, targetLanguage, cancellationToken)
                        .ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(result.Text))
                        throw new InvalidOperationException("Google Çeviri sayfası boş bir sonuç verdi.");
                    if (_cache.Count >= 500) _cache.Remove(_cacheOrder.Dequeue());
                    _cache.Add(key, result);
                    _cacheOrder.Enqueue(key);
                }
                parts.Add(result.Text);
                if (detected == "auto") detected = result.DetectedSourceLanguage;
            }
            return new TranslationResult(string.Join(Environment.NewLine, parts), detected);
        }
        finally { _queue.Release(); }
    }

    internal static IEnumerable<string> SplitText(string text)
    {
        // Prefer sentence/word boundaries without losing characters or splitting emoji.
        for (var offset = 0; offset < text.Length;)
        {
            var length = Math.Min(PageCharacterLimit, text.Length - offset);
            if (offset + length < text.Length)
            {
                var split = text.LastIndexOfAny(['\n', '.', '!', '?', ' '], offset + length - 1, length);
                if (split >= offset + length / 2) length = split - offset + 1;
                if (char.IsHighSurrogate(text[offset + length - 1]) &&
                    char.IsLowSurrogate(text[offset + length])) length--;
            }
            yield return text.Substring(offset, length);
            offset += length;
        }
    }
}
