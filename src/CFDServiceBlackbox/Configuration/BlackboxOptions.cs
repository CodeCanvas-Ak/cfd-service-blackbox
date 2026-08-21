using System.Text.Json;

namespace CFDServiceBlackbox.Configuration;

public sealed class BlackboxOptions
{
    public const string DefaultServerUrl = "http://127.0.0.1:43120";
    public const string ApprovedTargetUrl = "http://10.30.1.106:8000";
    public const string DefaultRuntimeRoot = "runtime/blackbox-runs";
    public const int MaxTestDeviceIdLength = 128;

    public string ServerUrl { get; set; } = DefaultServerUrl;
    public bool BlackboxEnabled { get; set; }
    // Deliberately empty: an omitted target must never inherit the approved
    // internal address and accidentally enable network access.
    public string TargetServiceBaseUrl { get; set; } = string.Empty;
    public string? TestDeviceId { get; set; }
    public string? TestConversationId { get; set; }
    public bool AllowExecutorObservation { get; set; }
    public bool AllowCommandTests { get; set; }
    public bool AllowAiTests { get; set; }
    public bool AllowBrowserTests { get; set; }
    public string ExpectedStableVersion { get; set; } = "1.0.13";
    public int RequestTimeoutSeconds { get; set; } = 5;
    public int AgentStateTimeoutSeconds { get; set; } = 3;
    public int MaxResponseBytes { get; set; } = 2 * 1024 * 1024;
    public string RuntimeRoot { get; set; } = DefaultRuntimeRoot;

    public bool IsApprovedTarget =>
        TryParseApprovedTarget(TargetServiceBaseUrl, out _);

    public bool HasFoundationAccess =>
        BlackboxEnabled &&
        IsApprovedTarget &&
        IsValidTestDeviceId(TestDeviceId);

    public bool HasReadOnlyAccess =>
        HasFoundationAccess &&
        AllowExecutorObservation &&
        AllowCommandTests;

    public string? FoundationBlockedReason
    {
        get
        {
            if (!BlackboxEnabled) return "BLACKBOX_NOT_ENABLED";
            if (!IsApprovedTarget) return "TARGET_URL_NOT_ALLOWED";
            if (string.IsNullOrWhiteSpace(TestDeviceId)) return "TEST_DEVICE_ID_NOT_CONFIGURED";
            if (!IsValidTestDeviceId(TestDeviceId)) return "TEST_DEVICE_ID_INVALID";
            return null;
        }
    }

    public string? ReadOnlyBlockedReason
    {
        get
        {
            var foundationReason = FoundationBlockedReason;
            if (foundationReason is not null) return foundationReason;
            if (!AllowExecutorObservation) return "EXECUTOR_OBSERVATION_NOT_ENABLED";
            if (!AllowCommandTests) return "COMMAND_TESTS_NOT_ENABLED";
            return null;
        }
    }

    public string? AiBlockedReason
    {
        get
        {
            var foundationReason = FoundationBlockedReason;
            if (foundationReason is not null) return foundationReason;
            if (!AllowAiTests) return "AI_TESTS_NOT_ENABLED";
            if (string.IsNullOrWhiteSpace(TestConversationId)) return "TEST_CONVERSATION_ID_NOT_CONFIGURED";
            return null;
        }
    }

    public string? BrowserBlockedReason =>
        FoundationBlockedReason ?? (!AllowBrowserTests ? "BROWSER_TESTS_NOT_ENABLED" : null);

    public void Normalize()
    {
        ServerUrl = IsApprovedLoopbackServerUrl(ServerUrl)
            ? new Uri(ServerUrl!, UriKind.Absolute).ToString().TrimEnd('/')
            : DefaultServerUrl;

        RequestTimeoutSeconds = Math.Clamp(RequestTimeoutSeconds, 1, 300);
        AgentStateTimeoutSeconds = Math.Clamp(AgentStateTimeoutSeconds, 1, 300);
        MaxResponseBytes = Math.Clamp(MaxResponseBytes, 1024, 20 * 1024 * 1024);
        RuntimeRoot = string.IsNullOrWhiteSpace(RuntimeRoot)
            ? DefaultRuntimeRoot
            : RuntimeRoot.Trim();
        ExpectedStableVersion = string.IsNullOrWhiteSpace(ExpectedStableVersion)
            ? "1.0.13"
            : ExpectedStableVersion.Trim();
        TestDeviceId = string.IsNullOrWhiteSpace(TestDeviceId)
            ? null
            : TestDeviceId.Trim();
        TestConversationId = string.IsNullOrWhiteSpace(TestConversationId)
            ? null
            : TestConversationId.Trim();
        TargetServiceBaseUrl = TargetServiceBaseUrl?.Trim() ?? string.Empty;
    }

    public static bool IsValidTestDeviceId(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= MaxTestDeviceIdLength &&
        !value.Any(char.IsControl);

    public static string ResolveRuntimeRoot(string contentRoot, string? configured)
    {
        if (string.IsNullOrWhiteSpace(contentRoot))
            throw new ArgumentException("Content root is required.", nameof(contentRoot));

        var contentDirectory = Path.GetFullPath(contentRoot);
        var fallback = Path.Combine(contentDirectory, "runtime", "blackbox-runs");
        var requested = string.IsNullOrWhiteSpace(configured)
            ? DefaultRuntimeRoot
            : configured.Trim();
        requested = requested.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        if (requested.Any(char.IsControl) ||
            requested.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
            requested.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(segment => segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            return fallback;

        try
        {
            var candidate = Path.IsPathRooted(requested)
                ? Path.GetFullPath(requested)
                : Path.GetFullPath(Path.Combine(contentDirectory, requested));
            var relative = Path.GetRelativePath(contentDirectory, candidate);
            var escapesRoot = relative is "." or ".." ||
                              relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                              relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal) ||
                              Path.IsPathRooted(relative);
            if (escapesRoot)
                return fallback;

            return candidate;
        }
        catch (ArgumentException)
        {
            return fallback;
        }
        catch (NotSupportedException)
        {
            return fallback;
        }
    }

    public static bool IsApprovedLoopbackServerUrl(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) return false;
        return string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(uri.Host, "127.0.0.1", StringComparison.Ordinal) &&
               uri.Port == 43120 &&
               uri.AbsolutePath is "/" or "" &&
               string.IsNullOrEmpty(uri.Query) &&
               string.IsNullOrEmpty(uri.Fragment);
    }

    public static bool TryParseApprovedTarget(string? value, out Uri target)
    {
        target = default!;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(uri.Host, "10.30.1.106", StringComparison.Ordinal) ||
            uri.Port != 8000 ||
            uri.AbsolutePath is not "/" and not "" ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment))
            return false;

        target = new Uri("http://10.30.1.106:8000/", UriKind.Absolute);
        return true;
    }

    public static BlackboxOptions Load(string launchDirectory)
    {
        var options = new BlackboxOptions();
        var candidates = new[]
        {
            Path.Combine(launchDirectory, "blackbox.config.local.json"),
            Path.Combine(AppContext.BaseDirectory, "blackbox.config.local.json")
        };

        foreach (var path in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(path)) continue;
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                Apply(document.RootElement, options);
            }
            catch (JsonException)
            {
                // Malformed optional local configuration remains fail-closed.
                options.BlackboxEnabled = false;
            }
        }

        options.Normalize();
        return options;
    }

    private static void Apply(JsonElement root, BlackboxOptions options)
    {
        if (root.ValueKind != JsonValueKind.Object) return;
        foreach (var property in root.EnumerateObject())
        {
            if (property.Name.Equals("Blackbox", StringComparison.OrdinalIgnoreCase) &&
                property.Value.ValueKind == JsonValueKind.Object)
            {
                Apply(property.Value, options);
                continue;
            }

            switch (property.Name.ToLowerInvariant())
            {
                case "server_url": options.ServerUrl = property.Value.ToString(); break;
                case "blackbox_enabled": options.BlackboxEnabled = ReadBool(property.Value, options.BlackboxEnabled); break;
                case "target_service_base_url": options.TargetServiceBaseUrl = property.Value.ToString(); break;
                case "test_device_id": options.TestDeviceId = property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.ToString(); break;
                case "test_conversation_id": options.TestConversationId = property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.ToString(); break;
                case "allow_executor_observation": options.AllowExecutorObservation = ReadBool(property.Value, options.AllowExecutorObservation); break;
                case "allow_command_tests": options.AllowCommandTests = ReadBool(property.Value, options.AllowCommandTests); break;
                case "allow_ai_tests": options.AllowAiTests = ReadBool(property.Value, options.AllowAiTests); break;
                case "allow_browser_tests": options.AllowBrowserTests = ReadBool(property.Value, options.AllowBrowserTests); break;
                case "expected_stable_version": options.ExpectedStableVersion = property.Value.ToString(); break;
                case "request_timeout_seconds": options.RequestTimeoutSeconds = ReadInt(property.Value, options.RequestTimeoutSeconds); break;
                case "agent_state_timeout_seconds": options.AgentStateTimeoutSeconds = ReadInt(property.Value, options.AgentStateTimeoutSeconds); break;
                case "max_response_bytes": options.MaxResponseBytes = ReadInt(property.Value, options.MaxResponseBytes); break;
                case "runtime_root": options.RuntimeRoot = property.Value.ToString(); break;
            }
        }
    }

    private static bool ReadBool(JsonElement value, bool fallback) =>
        value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(value.GetString(), out var parsed) => parsed,
            _ => fallback
        };

    private static int ReadInt(JsonElement value, int fallback) =>
        value.TryGetInt32(out var parsed) ? parsed : fallback;
}
