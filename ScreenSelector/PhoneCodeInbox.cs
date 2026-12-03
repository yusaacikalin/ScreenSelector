using System.Diagnostics;

namespace ScreenSelector;

internal sealed class PhoneCodeInbox(string serial, long startedAt)
{
    private const long MessageLifetimeMilliseconds = 120_000;
    private readonly Stopwatch _elapsed = Stopwatch.StartNew();
    private readonly HashSet<long> _examined = [];
    private PhoneSms? _lastCopied;

    internal string Serial => serial;

    internal async Task<(PhoneSms Message, string Code)?> FindLatestAsync(AdbPhoneSms adb, string? senderFilter,
        CancellationToken cancellationToken)
    {
        var since = Math.Max(startedAt, startedAt + _elapsed.ElapsedMilliseconds - MessageLifetimeMilliseconds);
        var messages = await adb.ReadInboxAsync(serial, since, cancellationToken).ConfigureAwait(false);
        _examined.IntersectWith(messages.Select(message => message.Id));
        var allowedSenders = ParseSenders(senderFilter);

        foreach (var message in messages)
        {
            if (_examined.Contains(message.Id) || !IsNewer(message) ||
                (allowedSenders.Length != 0 && !allowedSenders.Contains(message.Sender.Trim(), StringComparer.OrdinalIgnoreCase)))
                continue;

            var body = await adb.ReadBodyAsync(serial, message.Id, cancellationToken).ConfigureAwait(false);
            var code = body is null ? null : PhoneCodeParser.Find(body);
            if (code is not null) return (message, code);
            _examined.Add(message.Id);
        }
        return null;
    }

    internal static string[] ParseSenders(string? senderFilter) =>
        (senderFilter ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    internal void MarkCopied(PhoneSms message) => _lastCopied = message;

    private bool IsNewer(PhoneSms message) =>
        _lastCopied is null || message.ReceivedAt > _lastCopied.ReceivedAt ||
        (message.ReceivedAt == _lastCopied.ReceivedAt && message.Id > _lastCopied.Id);
}
