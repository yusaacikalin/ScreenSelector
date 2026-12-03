using System.Text.RegularExpressions;

namespace ScreenSelector;

internal static class PhoneCodeParser
{
    private const string Digits = @"(?:\p{Nd}{4,6}|\p{Nd}{3}[- \u00a0]\p{Nd}{3})";
    private const string Code = @"(?<![\p{L}\p{N}])(?<!\p{Nd}[.,/:\-])(?<code>" + Digits +
        @")(?![\p{L}\p{N}]|[.,/:\-]\p{Nd})";
    private const string TurkishCodeLabel =
        @"(?:kod(?:u(?:nuz(?:dur)?|dur|nu)?|lu)?|sifre(?:niz(?:dir)?|si(?:dir|ni)?)?|parola(?:niz(?:dir)?|si(?:dir|ni)?)?)";
    private const string StrongLabel =
        @"(?:(?:dogrulama|onay|guvenlik|giris|islem|tek\s+kullanimlik|3d\s+secure)\s+" + TurkishCodeLabel +
        @"|(?:verification|confirmation|security|login|sign-in|authentication|transaction|one[- ]time|sms)\s+" +
        @"(?:code|passcode|password|pin)|otp(?:\s+(?:code|kodu(?:nuz)?))?)";
    private const string LooseLabel = TurkishCodeLabel + @"|code|passcode";
    private const string AfterLabel = """(?:\s*\(otp\))?(?:\s+(?:is|numarasi|asagidadir))?\s*[:=：–—-]?\s*[\[("']?\s*""";
    private const string BeforeLabel = """\s*[\])"']?\s*[,;:–—-]?\s*(?:(?:is\s+(?:(?:your|the)\s+)?|sizin\s+))?""";
    private const string Currency = @"(?![ \u00a0]+(?:tl|try|usd|eur|gbp)\b|[ \u00a0]*[₺€$£])";

    private static readonly Regex BareCode = new(@"^" + Digits + "$");
    private static readonly Regex[] StrongPatterns = CreatePatterns(StrongLabel);
    private static readonly Regex[] LoosePatterns = CreatePatterns(LooseLabel);
    private static readonly Regex NonVerificationPrefix = new(
        @"\b(?:indirim|kampanya|kupon|referans|takip|kargo|siparis|posta|alan|sube|banka|magaza|musteri|hata|" +
        @"discount|promo|promotion|coupon|referral|reference|tracking|order|postal|zip|area|error)\s*$");

    internal static string? Find(string body)
    {
        var text = body.Trim().Replace('İ', 'i').ToLowerInvariant()
            .Replace('ı', 'i').Replace('ç', 'c').Replace('ğ', 'g')
            .Replace('ö', 'o').Replace('ş', 's').Replace('ü', 'u');
        if (BareCode.IsMatch(text)) return NormalizeDigits(text);

        var codes = FindMatches(text, StrongPatterns, excludeNonVerification: false);
        if (codes.Length == 0) codes = FindMatches(text, LoosePatterns, excludeNonVerification: true);
        return codes.Length == 1 ? codes[0] : null;
    }

    private static Regex[] CreatePatterns(string labels)
    {
        var label = @"(?<![\p{L}\p{N}])(?<label>" + labels + @")(?![\p{L}\p{N}])";
        return [new Regex(label + AfterLabel + Code + Currency), new Regex(Code + BeforeLabel + label)];
    }

    private static string[] FindMatches(string text, Regex[] patterns, bool excludeNonVerification) =>
        patterns.SelectMany(pattern => pattern.Matches(text))
            .Where(match => !excludeNonVerification ||
                            !NonVerificationPrefix.IsMatch(text[..match.Groups["label"].Index]))
            .Select(match => NormalizeDigits(match.Groups["code"].Value))
            .Distinct()
            .Take(2)
            .ToArray();

    private static string NormalizeDigits(string value) =>
        new(value.Where(char.IsDigit).Select(digit => (char)('0' + char.GetNumericValue(digit))).ToArray());
}
