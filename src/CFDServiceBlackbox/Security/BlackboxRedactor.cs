using System.Text.RegularExpressions;

namespace CFDServiceBlackbox.Security;

public static class BlackboxRedactor
{
    private static readonly Regex SecretPattern = new(
        "(?i)(x-device-mac|provider[_-]?key|api[_-]?key|token|secret|password|credential)\\s*[:=]\\s*[^\\s,;]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string RedactPath(string path, string? testDeviceId)
    {
        if (string.IsNullOrWhiteSpace(path)) return "/";
        var result = string.IsNullOrWhiteSpace(testDeviceId)
            ? path
            : path.Replace(testDeviceId, "<TEST_DEVICE_ID>", StringComparison.Ordinal);
        return Regex.Replace(result, "(?i)(device_id=)[^&]+", "$1<TEST_DEVICE_ID>");
    }

    public static string FixedExceptionType(string? exceptionType) =>
        string.IsNullOrWhiteSpace(exceptionType) ? "UnknownException" : exceptionType.Trim();

    public static string RedactInline(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        return SecretPattern.Replace(value, "$1=<REDACTED>");
    }
}
