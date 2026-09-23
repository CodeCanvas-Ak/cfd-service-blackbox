using System.Text.Json;
using System.Globalization;
using CFDServiceBlackbox.Models;

namespace CFDServiceBlackbox.Configuration;

public sealed class BlackboxOptions
{
    public const string CurrentExecutorVersion = "2.0.8";
    public const string DefaultServerUrl = "http://127.0.0.1:43120";
    public const string ApprovedTargetUrl = "http://XZA000766616.lhwork.net";
    public const string ApprovedAiServiceUrl = "https://sub.youngala.com";
    public const string DefaultRuntimeRoot = "runtime/blackbox-runs";
    public const int MaxTestDeviceIdLength = 128;
    public const string CanonicalSkillPackagePath = "/revit-command-template.zip";
    public const string CanonicalSkillPackageFileName = "revit-command-template.zip";
    public const string CanonicalSkillPackageContentType = "application/zip";
    public const long CanonicalSkillPackageSizeBytes = 20160;

    public string ServerUrl { get; set; } = DefaultServerUrl;
    public bool BlackboxEnabled { get; set; }
    // Deliberately empty: an omitted target must never inherit the approved
    // internal address and accidentally enable network access.
    public string TargetServiceBaseUrl { get; set; } = string.Empty;
    public string AiServiceBaseUrl { get; set; } = ApprovedAiServiceUrl;
    // The endpoint is registered by default; an API key is still required at
    // runtime and is never read from configuration or persisted.
    public bool AiConnectivityEnabled { get; set; } = true;
    public string? TestDeviceId { get; set; }
    public bool AllowExecutorObservation { get; set; }
    public bool AllowCommandTests { get; set; }
    public bool AllowSseNegativeTests { get; set; }
    public bool AllowAiCommandOrchestration { get; set; }
    public string? AiOrchestrationSecondCommandId { get; set; }
    public string? SkillPackagePath { get; set; }
    public string? ExpectedSkillPackageFileName { get; set; }
    public string? ExpectedSkillPackageContentType { get; set; }
    public long? ExpectedSkillPackageSizeBytes { get; set; }
    public string? ExpectedSkillPackageSha256 { get; set; }
    public bool RequireSkillPackageZip { get; set; } = true;
    public string ExpectedRevitVersion { get; set; } = "2019";
    public string ExpectedExecutorVersion { get; set; } = CurrentExecutorVersion;
    public long? ExpectedSetupSizeBytes { get; set; }
    public string? ExpectedSetupSha256 { get; set; }
    public long? ExpectedUpdateSizeBytes { get; set; }
    public string? ExpectedUpdateSha256 { get; set; }
    public int RequestTimeoutSeconds { get; set; } = 5;
    public int AgentStateTimeoutSeconds { get; set; } = 3;
    public int MaxResponseBytes { get; set; } = 2 * 1024 * 1024;
    public string RuntimeRoot { get; set; } = DefaultRuntimeRoot;
    public bool SchedulerEnabled { get; set; }
    public string SchedulePlanId { get; set; } = "weekday.foundation.v2";
    public string ScheduleTimeLocal { get; set; } = "10:00";
    public string ScheduleWindowStartLocal { get; set; } = "09:00";
    public string ScheduleWindowEndLocal { get; set; } = "18:00";
    public List<int> ScheduleWeekdays { get; set; } = [1, 2, 3, 4, 5];
    public string? ScheduleAuthorizationReference { get; set; }
    public DateTimeOffset? ScheduleAuthorizedFromUtc { get; set; }
    public DateTimeOffset? ScheduleAuthorizedUntilUtc { get; set; }
    // Local-only availability observation is deliberately opt-in. It never
    // enables black-box target access and does not create runs or PASS results.
    public bool LocalAvailabilityMonitorEnabled { get; set; }
    public int LocalAvailabilityMonitorIntervalSeconds { get; set; } = 15 * 60;
    public bool IsScheduleConfigurationValid { get; private set; } = true;
    public bool IsScheduleWindowConfigurationValid { get; private set; } = true;

    public bool IsApprovedTarget =>
        TryParseApprovedTarget(TargetServiceBaseUrl, out _);

    public bool IsApprovedAiService => TryParseApprovedAiService(AiServiceBaseUrl, out _);

    public bool HasAiConnectivityAccess => AiConnectivityEnabled && IsApprovedAiService;

    public string? AiConnectivityBlockedReason =>
        !AiConnectivityEnabled ? "AI_CONNECTIVITY_NOT_ENABLED" :
        !IsApprovedAiService ? "AI_SERVICE_URL_NOT_ALLOWED" : null;

    public bool HasFoundationAccess =>
        BlackboxEnabled &&
        IsApprovedTarget &&
        IsValidTestDeviceId(TestDeviceId);

    public bool HasReadOnlyAccess =>
        HasFoundationAccess &&
        AllowExecutorObservation &&
        AllowCommandTests;

    public bool HasExecutorObservationAccess =>
        HasFoundationAccess &&
        AllowExecutorObservation;

    public bool HasSseNegativeAccess =>
        HasFoundationAccess &&
        AllowSseNegativeTests;

    public bool HasReleaseMetadata =>
        ExpectedSetupSizeBytes > 0 && IsSha256(ExpectedSetupSha256) &&
        ExpectedUpdateSizeBytes > 0 && IsSha256(ExpectedUpdateSha256);

    public string? ReleaseBlockedReason => HasReleaseMetadata ? null : "RELEASE_METADATA_NOT_CONFIGURED";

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

    public string? SseNegativeBlockedReason
    {
        get
        {
            var foundationReason = FoundationBlockedReason;
            if (foundationReason is not null) return foundationReason;
            if (!AllowSseNegativeTests) return "SSE_NEGATIVE_TESTS_NOT_ENABLED";
            return null;
        }
    }

    public bool HasAiCommandOrchestrationAccess =>
        HasFoundationAccess && AllowExecutorObservation && AllowAiCommandOrchestration;

    public string? AiCommandOrchestrationBlockedReason
    {
        get
        {
            var foundationReason = FoundationBlockedReason;
            if (foundationReason is not null) return foundationReason;
            if (!AllowAiCommandOrchestration) return "AI_COMMAND_ORCHESTRATION_NOT_ENABLED";
            if (!AllowExecutorObservation) return "EXECUTOR_OBSERVATION_NOT_ENABLED";
            return null;
        }
    }

    public bool HasSkillPackageMetadata =>
        string.Equals(SkillPackagePath, CanonicalSkillPackagePath, StringComparison.Ordinal) &&
        string.Equals(ExpectedSkillPackageFileName, CanonicalSkillPackageFileName, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(ExpectedSkillPackageContentType, CanonicalSkillPackageContentType, StringComparison.OrdinalIgnoreCase) &&
        ExpectedSkillPackageSizeBytes == CanonicalSkillPackageSizeBytes &&
        IsSha256(ExpectedSkillPackageSha256);

    public bool HasSkillPackageAccess => HasFoundationAccess && HasSkillPackageMetadata;
    public string? SkillPackageBlockedReason => HasSkillPackageMetadata ? null : "SKILL_PACKAGE_METADATA_NOT_CONFIGURED";

    private static bool IsRegisteredPath(string? path) =>
        !string.IsNullOrWhiteSpace(path) && path.StartsWith("/", StringComparison.Ordinal) &&
        !path.StartsWith("//", StringComparison.Ordinal) && !path.Contains("..", StringComparison.Ordinal) &&
        !path.Contains('\\') && !path.Contains("://", StringComparison.Ordinal) &&
        !path.Contains("?", StringComparison.Ordinal) && !path.Contains("#", StringComparison.Ordinal);

    private static bool IsApprovedSecondCommandId(string? commandId) =>
        !string.IsNullOrWhiteSpace(commandId) && commandId.Length <= 200 &&
        !string.Equals(commandId, BlackboxScenarioIds.ReadOnlyCommandId, StringComparison.Ordinal) &&
        commandId.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or ':' or '-');

    public void Normalize()
    {
        ServerUrl = IsApprovedLoopbackServerUrl(ServerUrl)
            ? new Uri(ServerUrl!, UriKind.Absolute).ToString().TrimEnd('/')
            : DefaultServerUrl;

        RequestTimeoutSeconds = Math.Clamp(RequestTimeoutSeconds, 1, 300);
        AgentStateTimeoutSeconds = Math.Clamp(AgentStateTimeoutSeconds, 1, 300);
        MaxResponseBytes = Math.Clamp(MaxResponseBytes, 1024, 20 * 1024 * 1024);
        LocalAvailabilityMonitorIntervalSeconds = Math.Clamp(LocalAvailabilityMonitorIntervalSeconds, 60, 24 * 60 * 60);
        RuntimeRoot = string.IsNullOrWhiteSpace(RuntimeRoot)
            ? DefaultRuntimeRoot
            : RuntimeRoot.Trim();
        ExpectedRevitVersion = string.IsNullOrWhiteSpace(ExpectedRevitVersion)
            ? "2019"
            : ExpectedRevitVersion.Trim();
        ExpectedExecutorVersion = string.IsNullOrWhiteSpace(ExpectedExecutorVersion)
            ? CurrentExecutorVersion
            : ExpectedExecutorVersion.Trim();
        var secondCommandId = string.IsNullOrWhiteSpace(AiOrchestrationSecondCommandId)
            ? null : AiOrchestrationSecondCommandId.Trim();
        AiOrchestrationSecondCommandId = IsApprovedSecondCommandId(secondCommandId)
            ? secondCommandId
            : null;
        SkillPackagePath = string.IsNullOrWhiteSpace(SkillPackagePath) ? null : SkillPackagePath.Trim();
        ExpectedSkillPackageFileName = string.IsNullOrWhiteSpace(ExpectedSkillPackageFileName) ? null : ExpectedSkillPackageFileName.Trim();
        ExpectedSkillPackageContentType = string.IsNullOrWhiteSpace(ExpectedSkillPackageContentType) ? null : ExpectedSkillPackageContentType.Trim();
        ExpectedSkillPackageSha256 = NormalizeSha256(ExpectedSkillPackageSha256);
        if (ExpectedSkillPackageSizeBytes <= 0) ExpectedSkillPackageSizeBytes = null;
        ExpectedSetupSha256 = NormalizeSha256(ExpectedSetupSha256);
        ExpectedUpdateSha256 = NormalizeSha256(ExpectedUpdateSha256);
        if (ExpectedSetupSizeBytes <= 0) ExpectedSetupSizeBytes = null;
        if (ExpectedUpdateSizeBytes <= 0) ExpectedUpdateSizeBytes = null;
        TestDeviceId = string.IsNullOrWhiteSpace(TestDeviceId)
            ? null
            : TestDeviceId.Trim();
        TargetServiceBaseUrl = TargetServiceBaseUrl?.Trim() ?? string.Empty;
        AiServiceBaseUrl = AiServiceBaseUrl?.Trim() ?? ApprovedAiServiceUrl;
        SchedulePlanId = string.IsNullOrWhiteSpace(SchedulePlanId)
            ? "weekday.foundation.v2"
            : SchedulePlanId.Trim();
        var scheduleTimeValid = TryNormalizeLocalTime(ScheduleTimeLocal, out var scheduleTime);
        var windowStartValid = TryNormalizeLocalTime(ScheduleWindowStartLocal, out var windowStart);
        var windowEndValid = TryNormalizeLocalTime(ScheduleWindowEndLocal, out var windowEnd);
        ScheduleTimeLocal = scheduleTimeValid ? scheduleTime : "10:00";
        ScheduleWindowStartLocal = windowStartValid ? windowStart : "09:00";
        ScheduleWindowEndLocal = windowEndValid ? windowEnd : "18:00";
        var configuredWeekdays = ScheduleWeekdays;
        ScheduleWeekdays = configuredWeekdays
            .Where(day => day is >= 1 and <= 7)
            .Distinct()
            .OrderBy(day => day)
            .ToList();
        var weekdaysValid = configuredWeekdays.Count > 0 && ScheduleWeekdays.Count == configuredWeekdays.Distinct().Count();
        if (ScheduleWeekdays.Count == 0)
            ScheduleWeekdays = [1, 2, 3, 4, 5];
        var start = TimeOnly.ParseExact(ScheduleWindowStartLocal, "HH:mm", CultureInfo.InvariantCulture);
        var trigger = TimeOnly.ParseExact(ScheduleTimeLocal, "HH:mm", CultureInfo.InvariantCulture);
        var end = TimeOnly.ParseExact(ScheduleWindowEndLocal, "HH:mm", CultureInfo.InvariantCulture);
        IsScheduleWindowConfigurationValid &= windowStartValid &&
                                              windowEndValid &&
                                              start < end;
        IsScheduleConfigurationValid &= scheduleTimeValid &&
                                        weekdaysValid &&
                                        IsScheduleWindowConfigurationValid &&
                                        trigger >= start &&
                                        trigger <= end;
        ScheduleAuthorizationReference = IsValidAuthorizationReference(ScheduleAuthorizationReference)
            ? ScheduleAuthorizationReference!.Trim()
            : null;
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
            !string.Equals(uri.Host, "XZA000766616.lhwork.net", StringComparison.OrdinalIgnoreCase) ||
            uri.Port != 80 ||
            uri.AbsolutePath is not "/" and not "" ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment))
            return false;

        target = new Uri("http://XZA000766616.lhwork.net/", UriKind.Absolute);
        return true;
    }

    public static bool TryParseApprovedAiService(string? value, out Uri target)
    {
        target = default!;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(uri.Host, "sub.youngala.com", StringComparison.OrdinalIgnoreCase) ||
            uri.Port != 443 || uri.AbsolutePath is not "/" and not "" ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment)) return false;
        target = new Uri(ApprovedAiServiceUrl + "/", UriKind.Absolute);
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
                case "ai_service_base_url": options.AiServiceBaseUrl = property.Value.ToString(); break;
                case "ai_connectivity_enabled": options.AiConnectivityEnabled = ReadBool(property.Value, options.AiConnectivityEnabled); break;
                case "test_device_id": options.TestDeviceId = property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.ToString(); break;
                case "allow_executor_observation": options.AllowExecutorObservation = ReadBool(property.Value, options.AllowExecutorObservation); break;
                case "allow_command_tests": options.AllowCommandTests = ReadBool(property.Value, options.AllowCommandTests); break;
                case "allow_sse_negative_tests": options.AllowSseNegativeTests = ReadBool(property.Value, options.AllowSseNegativeTests); break;
                case "allow_ai_command_orchestration": options.AllowAiCommandOrchestration = ReadBool(property.Value, options.AllowAiCommandOrchestration); break;
                case "ai_orchestration_second_command_id": options.AiOrchestrationSecondCommandId = property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.ToString(); break;
                case "skill_package_path": options.SkillPackagePath = property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.ToString(); break;
                case "expected_skill_package_file_name": options.ExpectedSkillPackageFileName = property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.ToString(); break;
                case "expected_skill_package_content_type": options.ExpectedSkillPackageContentType = property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.ToString(); break;
                case "expected_skill_package_size_bytes": options.ExpectedSkillPackageSizeBytes = ReadLong(property.Value, options.ExpectedSkillPackageSizeBytes); break;
                case "expected_skill_package_sha256": options.ExpectedSkillPackageSha256 = property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.ToString(); break;
                case "require_skill_package_zip": options.RequireSkillPackageZip = ReadBool(property.Value, options.RequireSkillPackageZip); break;
                case "expected_revit_version": options.ExpectedRevitVersion = property.Value.ToString(); break;
                case "expected_executor_version": options.ExpectedExecutorVersion = property.Value.ToString(); break;
                case "expected_setup_size_bytes": options.ExpectedSetupSizeBytes = ReadLong(property.Value, options.ExpectedSetupSizeBytes); break;
                case "expected_setup_sha256": options.ExpectedSetupSha256 = property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.ToString(); break;
                case "expected_update_size_bytes": options.ExpectedUpdateSizeBytes = ReadLong(property.Value, options.ExpectedUpdateSizeBytes); break;
                case "expected_update_sha256": options.ExpectedUpdateSha256 = property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.ToString(); break;
                case "request_timeout_seconds": options.RequestTimeoutSeconds = ReadInt(property.Value, options.RequestTimeoutSeconds); break;
                case "agent_state_timeout_seconds": options.AgentStateTimeoutSeconds = ReadInt(property.Value, options.AgentStateTimeoutSeconds); break;
                case "max_response_bytes": options.MaxResponseBytes = ReadInt(property.Value, options.MaxResponseBytes); break;
                case "runtime_root": options.RuntimeRoot = property.Value.ToString(); break;
                case "scheduler_enabled": options.SchedulerEnabled = ReadBool(property.Value, options.SchedulerEnabled); break;
                case "schedule_plan_id": options.SchedulePlanId = property.Value.ToString(); break;
                case "schedule_time_local": options.ScheduleTimeLocal = property.Value.ToString(); break;
                case "schedule_window_start_local": options.ScheduleWindowStartLocal = property.Value.ToString(); break;
                case "schedule_window_end_local": options.ScheduleWindowEndLocal = property.Value.ToString(); break;
                case "schedule_weekdays": options.ScheduleWeekdays = ReadWeekdays(property.Value, options.ScheduleWeekdays); break;
                case "schedule_authorization_reference": options.ScheduleAuthorizationReference = property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.ToString(); break;
                case "schedule_authorized_from_utc": options.ScheduleAuthorizedFromUtc = ReadDateTimeOffset(property.Value, options.ScheduleAuthorizedFromUtc); break;
                case "schedule_authorized_until_utc": options.ScheduleAuthorizedUntilUtc = ReadDateTimeOffset(property.Value, options.ScheduleAuthorizedUntilUtc); break;
                case "local_availability_monitor_enabled": options.LocalAvailabilityMonitorEnabled = ReadBool(property.Value, options.LocalAvailabilityMonitorEnabled); break;
                case "local_availability_monitor_interval_seconds": options.LocalAvailabilityMonitorIntervalSeconds = ReadInt(property.Value, options.LocalAvailabilityMonitorIntervalSeconds); break;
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

    private static long? ReadLong(JsonElement value, long? fallback) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var parsed) ? parsed : fallback;

    private static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static string? NormalizeSha256(string? value)
    {
        var normalized = value?.Trim().ToLowerInvariant();
        return IsSha256(normalized) ? normalized : null;
    }

    private static List<int> ReadWeekdays(JsonElement value, List<int> fallback)
    {
        if (value.ValueKind != JsonValueKind.Array) return fallback;
        return value.EnumerateArray()
            .Where(item => item.TryGetInt32(out _))
            .Select(item => item.GetInt32())
            .ToList();
    }

    private static DateTimeOffset? ReadDateTimeOffset(JsonElement value, DateTimeOffset? fallback)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        return DateTimeOffset.TryParse(
            value.ToString(),
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : fallback;
    }

    private static bool TryNormalizeLocalTime(string? value, out string normalized)
    {
        var valid = TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed);
        normalized = valid ? parsed.ToString("HH:mm", CultureInfo.InvariantCulture) : string.Empty;
        return valid;
    }

    private static bool IsValidAuthorizationReference(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= 128 &&
        !value.Any(char.IsControl);
}
