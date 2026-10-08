using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using CFDServiceBlackbox.Execution;

namespace CFDServiceBlackbox.Observability;

public static class AuthenticatedMonitorResultNames
{
    public const string Pass = "Pass";
    public const string Fail = "Fail";
    public const string NotConfigured = "Not configured";
    public const string ReauthenticationRequired = "Re-authentication required";
    public const string NotAuthorized = "Not authorized";
    public const string DeferredByDesign = "Deferred by design";
}

public static class AuthenticatedMonitorSessionStates
{
    public const string NotChecked = "NOT_CHECKED";
    public const string Authenticated = "AUTHENTICATED";
    public const string ReauthenticationRequired = "REAUTHENTICATION_REQUIRED";
    public const string NotAuthorized = "NOT_AUTHORIZED";
    public const string Error = "ERROR";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        NotChecked, Authenticated, ReauthenticationRequired, NotAuthorized, Error
    };
}

public sealed record AuthenticatedMonitorIdentity
{
    [JsonPropertyName("authenticated")] public bool Authenticated { get; init; }
    [JsonPropertyName("account_present")] public bool AccountPresent { get; init; }
    [JsonPropertyName("device_present")] public bool DevicePresent { get; init; }
}

public sealed record AuthenticatedMonitorSurfaceStatus
{
    [JsonPropertyName("unauthenticated_gate_checked")] public bool UnauthenticatedGateChecked { get; init; }
    [JsonPropertyName("unauthenticated_gate_passed")] public bool UnauthenticatedGatePassed { get; init; }
    [JsonPropertyName("authenticated_floating_checked")] public bool AuthenticatedFloatingChecked { get; init; }
    [JsonPropertyName("authenticated_floating_visible")] public bool AuthenticatedFloatingVisible { get; init; }
}

public sealed record AuthenticatedMonitorAiStatus
{
    [JsonPropertyName("request_sent")] public bool RequestSent { get; init; }
    [JsonPropertyName("sse_started")] public bool SseStarted { get; init; }
    [JsonPropertyName("terminal_received")] public bool TerminalReceived { get; init; }
    [JsonPropertyName("tool_call_detected")] public bool ToolCallDetected { get; init; }
    [JsonPropertyName("provider_or_key_input_required")] public bool ProviderOrKeyInputRequired { get; init; }
    [JsonPropertyName("conversation_restored")] public bool ConversationRestored { get; init; }
}

/// <summary>
/// Strictly redacted operational projection of the authenticated browser monitor.
/// It is local status, not black-box run evidence or a field-acceptance verdict.
/// </summary>
public sealed record AuthenticatedMonitorStatus
{
    [JsonPropertyName("session_verification"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AuthenticatedSessionVerification? SessionVerification { get; init; }
    public const string FixedMonitorName = "Copilot for Design 认证与固定文字 AI 监测";

    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; init; } = 1;

    [JsonPropertyName("monitor_name")]
    public string MonitorName { get; init; } = FixedMonitorName;

    [JsonPropertyName("result")]
    public string Result { get; init; } = AuthenticatedMonitorResultNames.NotConfigured;

    [JsonPropertyName("observed_at_utc")]
    public DateTimeOffset? ObservedAtUtc { get; init; }

    [JsonPropertyName("failure_stage")]
    public string? FailureStage { get; init; } = "认证监测状态";

    [JsonPropertyName("redacted_summary")]
    public string RedactedSummary { get; init; } = "尚无可验证的认证监测脱敏摘要。";

    [JsonPropertyName("target_accessed")] public bool TargetAccessed { get; init; }
    [JsonPropertyName("profile_configured")] public bool ProfileConfigured { get; init; }
    [JsonPropertyName("session_state")] public string SessionState { get; init; } = AuthenticatedMonitorSessionStates.NotChecked;
    [JsonPropertyName("surface")] public AuthenticatedMonitorSurfaceStatus Surface { get; init; } = new();
    [JsonPropertyName("identity")] public AuthenticatedMonitorIdentity Identity { get; init; } = new();
    [JsonPropertyName("ai")] public AuthenticatedMonitorAiStatus Ai { get; init; } = new();

    /// <summary>
    /// Indicates that the SSO gate itself is usable by protected black-box
    /// scenarios.  Floating/UI and fixed-text AI checks are separate monitor
    /// evidence and must not prevent the original external test chain from
    /// running once identity and the Django session are confirmed.
    /// </summary>
    [JsonIgnore]
    public bool IsAuthenticatedSessionUsable =>
        TargetAccessed &&
        ProfileConfigured &&
        SessionState == AuthenticatedMonitorSessionStates.Authenticated &&
        Identity.Authenticated &&
        Identity.AccountPresent &&
        Identity.DevicePresent;
}

public interface IAuthenticatedMonitorStatusReader
{
    Task<AuthenticatedMonitorStatus> ReadAsync(CancellationToken cancellationToken = default);
}

public sealed record AuthenticatedMonitorHistoryEntry
{
    [JsonPropertyName("observed_at_utc")] public DateTimeOffset ObservedAtUtc { get; init; }
    [JsonPropertyName("state")] public string State { get; init; } = "UNKNOWN";
    [JsonPropertyName("summary")] public string Summary { get; init; } = string.Empty;
}

public interface IAuthenticatedMonitorHistoryReader
{
    Task<IReadOnlyList<AuthenticatedMonitorHistoryEntry>> ReadAsync(CancellationToken cancellationToken = default);
}

public sealed class AuthenticatedMonitorHistoryReader : IAuthenticatedMonitorHistoryReader
{
    private const int MaximumDocumentBytes = 128 * 1024;
    private const int MaximumEntries = 336;
    private readonly string _historyPath;

    public AuthenticatedMonitorHistoryReader(string launchDirectory)
    {
        if (string.IsNullOrWhiteSpace(launchDirectory))
            throw new ArgumentException("Launch directory is required.", nameof(launchDirectory));

        _historyPath = Path.Combine(Path.GetFullPath(launchDirectory), "runtime", "auth-monitor", "history.json");
    }

    public async Task<IReadOnlyList<AuthenticatedMonitorHistoryEntry>> ReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(_historyPath)) return [];

        try
        {
            if (HasReparsePoint(_historyPath) || new FileInfo(_historyPath).Length > MaximumDocumentBytes)
                return [];

            await using var stream = new FileStream(
                _historyPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                options: FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("schema_version", out var schema) ||
                schema.ValueKind != JsonValueKind.Number || schema.GetInt32() != 1 ||
                !root.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
                return [];

            return entries.EnumerateArray()
                .Select(ParseEntry)
                .Where(entry => entry is not null)
                .Select(entry => entry!)
                .TakeLast(MaximumEntries)
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
                                   InvalidOperationException or FormatException or OverflowException)
        {
            return [];
        }
    }

    private static AuthenticatedMonitorHistoryEntry? ParseEntry(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty("observed_at_utc", out var observed) || observed.ValueKind != JsonValueKind.String ||
            !DateTimeOffset.TryParse(observed.GetString(), out var observedAt) || observedAt.Offset != TimeSpan.Zero ||
            !element.TryGetProperty("state", out var state) || state.ValueKind != JsonValueKind.String ||
            state.GetString() is not ("HEALTHY" or "ATTENTION" or "UNKNOWN") ||
            !element.TryGetProperty("summary", out var summary) || summary.ValueKind != JsonValueKind.String)
            return null;

        var summaryText = summary.GetString() ?? string.Empty;
        return summaryText.Length <= 512 && !summaryText.Any(char.IsControl)
            ? new AuthenticatedMonitorHistoryEntry { ObservedAtUtc = observedAt, State = state.GetString()!, Summary = summaryText }
            : null;
    }

    private static bool HasReparsePoint(string path)
    {
        var current = new FileInfo(path);
        if ((current.Attributes & FileAttributes.ReparsePoint) != 0) return true;
        for (var directory = current.Directory; directory is not null; directory = directory.Parent)
        {
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) return true;
        }
        return false;
    }
}

public sealed partial class AuthenticatedMonitorStatusReader : IAuthenticatedMonitorStatusReader
{
    private const int MaximumDocumentBytes = 4096;
    private const string MissingSummary = "尚无可验证的认证监测脱敏摘要。";
    private const string InvalidSummary = "认证监测摘要缺失、损坏或未通过严格脱敏校验。";

    private static readonly HashSet<string> RequiredProperties = new(StringComparer.Ordinal)
    {
        "schema_version", "monitor_name", "result", "utc_time", "request_id", "failure_stage", "redacted_summary",
        "target_accessed", "profile_configured", "session_state", "authenticated", "account_present", "device_present",
        "unauthenticated_gate_checked", "unauthenticated_gate_passed", "authenticated_floating_checked", "authenticated_floating_visible",
        "ai_request_sent", "sse_started", "terminal_received", "tool_call_detected", "provider_or_key_input_required",
        "conversation_restored"
    };

    // The reader deliberately accepts only phrases emitted by the controlled monitor.
    // This prevents a tampered status file from becoming an arbitrary local data exfiltration surface.
    private static readonly HashSet<(string Result, string Stage, string Summary)> AllowedProjections = new()
    {
        (AuthenticatedMonitorResultNames.NotConfigured, "认证监测门禁", "未显式启用正式认证监测；未访问目标。"),
        (AuthenticatedMonitorResultNames.NotConfigured, "认证监测前置", "持久浏览器 Profile 未配置或路径不符合固定安全边界；未访问目标。"),
        (AuthenticatedMonitorResultNames.NotAuthorized, "认证监测授权", "本轮认证浏览器监测未获得显式本地授权；未访问目标。"),
        (AuthenticatedMonitorResultNames.DeferredByDesign, "认证监测计划", "本轮认证浏览器监测按明确计划延期；未访问目标。"),
        (AuthenticatedMonitorResultNames.ReauthenticationRequired, "SSO Session", "当前 Profile 未建立有效认证 Session；未执行受保护 AI 请求。"),
        (AuthenticatedMonitorResultNames.ReauthenticationRequired, "SSO Session", "受保护 AI 请求返回 401；需要本人在原 Profile 中重新认证。"),
        (AuthenticatedMonitorResultNames.ReauthenticationRequired, "SSO Session", "受保护页面或请求返回 401；需要本人在原 Profile 中重新认证。"),
        (AuthenticatedMonitorResultNames.ReauthenticationRequired, "认证监测证据", "认证监测摘要已过期；需要重新验证当前 Session。"),
        (AuthenticatedMonitorResultNames.Fail, "未登录门禁", "未登录页面未满足固定门禁或暴露了受保护内容；未执行登录和 AI 请求。"),
        (AuthenticatedMonitorResultNames.Fail, "身份状态", "认证状态已返回，但账户或设备信息不完整。"),
        (AuthenticatedMonitorResultNames.Fail, "身份状态", "无法从受保护会话确认认证状态；未执行受保护 AI 请求。"),
        (AuthenticatedMonitorResultNames.Fail, "SSO Session", "登录入口不唯一或不可操作；未执行受保护 AI 请求。"),
        (AuthenticatedMonitorResultNames.Fail, "Floating 主界面", "认证已建立，但 Floating 主界面未完整显示受保护控件；未执行 AI 请求。"),
        (AuthenticatedMonitorResultNames.Fail, "Floating 主界面（专项提示）", "认证监测未完成；未输出原始异常或响应正文。"),
        (AuthenticatedMonitorResultNames.Fail, "Floating 主界面（专项提示）", "认证已建立；Floating 控件专项检查未通过，继续执行受保护测试链路。"),
        (AuthenticatedMonitorResultNames.Fail, "固定文字 AI 前置", "页面出现不应要求用户输入的 Provider、Model 或 API key 提示。"),
        (AuthenticatedMonitorResultNames.Fail, "固定文字 AI", "固定无工具文字 AI 未正常建立并结束 SSE。"),
        (AuthenticatedMonitorResultNames.Fail, "认证监测执行", "认证监测未完成；未输出原始异常或响应正文。"),
        (AuthenticatedMonitorResultNames.Fail, "认证监测证据", "认证监测结果未能写入本机受控状态文件。"),
        (AuthenticatedMonitorResultNames.Pass, "", "SSO Session、/api/me、固定文字 AI 和正常 SSE 终止满足脱敏监测合同。")
    };

    private readonly string _statusPath;
    private readonly TimeProvider? _clock;
    private readonly TimeSpan? _freshnessWindow;
    private readonly AuthenticatedBrowserSessionValidator? _sessionValidator;

    public AuthenticatedMonitorStatusReader(
        string launchDirectory,
        TimeProvider? clock = null,
        TimeSpan? freshnessWindow = null,
        AuthenticatedBrowserSessionValidator? sessionValidator = null)
    {
        if (string.IsNullOrWhiteSpace(launchDirectory))
            throw new ArgumentException("Launch directory is required.", nameof(launchDirectory));

        _statusPath = Path.Combine(Path.GetFullPath(launchDirectory), "runtime", "auth-monitor", "status.json");
        _clock = clock;
        _freshnessWindow = freshnessWindow;
        _sessionValidator = sessionValidator;
    }

    public async Task<AuthenticatedMonitorStatus> ReadAsync(CancellationToken cancellationToken = default)
    {
        var status = await ReadMonitorAsync(cancellationToken).ConfigureAwait(false);
        var verification = _sessionValidator?.LatestVerification;
        if (verification is null) return status;
        var age = (_clock ?? TimeProvider.System).GetUtcNow() - verification.ObservedAtUtc;
        return status with
        {
            SessionVerification = age >= TimeSpan.Zero && age <= TimeSpan.FromSeconds(90)
                ? verification
                : verification with { State = "UNKNOWN" }
        };
    }

    private async Task<AuthenticatedMonitorStatus> ReadMonitorAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(_statusPath)) return Unknown(MissingSummary);

        try
        {
            if (HasReparsePoint(_statusPath) || new FileInfo(_statusPath).Length > MaximumDocumentBytes)
                return Unknown(InvalidSummary);

            await using var stream = new FileStream(
                _statusPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                options: FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Unknown(InvalidSummary);

            var properties = root.EnumerateObject().ToArray();
            if (properties.Length != RequiredProperties.Count ||
                properties.Any(item => !RequiredProperties.Contains(item.Name)) ||
                RequiredProperties.Any(name => properties.Count(item => item.NameEquals(name)) != 1))
                return Unknown(InvalidSummary);

            if (!root.TryGetProperty("schema_version", out var schemaVersion) ||
                schemaVersion.ValueKind != JsonValueKind.Number || schemaVersion.GetInt32() != 1 ||
                !TryReadString(root, "monitor_name", out var monitorName) ||
                !string.Equals(monitorName, AuthenticatedMonitorStatus.FixedMonitorName, StringComparison.Ordinal) ||
                !TryReadString(root, "result", out var result) ||
                !TryReadString(root, "utc_time", out var utcText) ||
                !DateTimeOffset.TryParse(utcText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var utcTime) ||
                utcTime.Offset != TimeSpan.Zero ||
                !TryReadString(root, "request_id", out var requestId) ||
                !RequestIdPattern().IsMatch(requestId) ||
                !TryReadString(root, "failure_stage", out var stage) ||
                !TryReadString(root, "redacted_summary", out var summary) ||
                !AllowedProjections.Contains((result, stage, summary)) ||
                !TryReadBoolean(root, "target_accessed", out var targetAccessed) ||
                !TryReadBoolean(root, "profile_configured", out var profileConfigured) ||
                !TryReadString(root, "session_state", out var sessionState) ||
                !AuthenticatedMonitorSessionStates.All.Contains(sessionState) ||
                !TryReadBoolean(root, "unauthenticated_gate_checked", out var unauthenticatedGateChecked) ||
                !TryReadBoolean(root, "unauthenticated_gate_passed", out var unauthenticatedGatePassed) ||
                !TryReadBoolean(root, "authenticated_floating_checked", out var authenticatedFloatingChecked) ||
                !TryReadBoolean(root, "authenticated_floating_visible", out var authenticatedFloatingVisible) ||
                !TryReadBoolean(root, "authenticated", out var authenticated) ||
                !TryReadBoolean(root, "account_present", out var accountPresent) ||
                !TryReadBoolean(root, "device_present", out var devicePresent) ||
                !TryReadBoolean(root, "ai_request_sent", out var aiRequestSent) ||
                !TryReadBoolean(root, "sse_started", out var sseStarted) ||
                !TryReadBoolean(root, "terminal_received", out var terminalReceived) ||
                !TryReadBoolean(root, "tool_call_detected", out var toolCallDetected) ||
                !TryReadBoolean(root, "provider_or_key_input_required", out var providerOrKeyInputRequired) ||
                !TryReadBoolean(root, "conversation_restored", out var conversationRestored) ||
                !FactsAreConsistent(result, stage, targetAccessed, profileConfigured, sessionState,
                    unauthenticatedGateChecked, unauthenticatedGatePassed,
                    authenticatedFloatingChecked, authenticatedFloatingVisible, authenticated,
                    accountPresent, devicePresent, aiRequestSent, sseStarted, terminalReceived, toolCallDetected,
                    providerOrKeyInputRequired, conversationRestored))
                return Unknown(InvalidSummary);

            var status = new AuthenticatedMonitorStatus
            {
                Result = result,
                ObservedAtUtc = utcTime,
                FailureStage = string.IsNullOrEmpty(stage) ? null : stage,
                RedactedSummary = summary,
                TargetAccessed = targetAccessed,
                ProfileConfigured = profileConfigured,
                SessionState = sessionState,
                Surface = new AuthenticatedMonitorSurfaceStatus
                {
                    UnauthenticatedGateChecked = unauthenticatedGateChecked,
                    UnauthenticatedGatePassed = unauthenticatedGatePassed,
                    AuthenticatedFloatingChecked = authenticatedFloatingChecked,
                    AuthenticatedFloatingVisible = authenticatedFloatingVisible
                },
                Identity = new AuthenticatedMonitorIdentity
                {
                    Authenticated = authenticated,
                    AccountPresent = accountPresent,
                    DevicePresent = devicePresent
                },
                Ai = new AuthenticatedMonitorAiStatus
                {
                    RequestSent = aiRequestSent,
                    SseStarted = sseStarted,
                    TerminalReceived = terminalReceived,
                    ToolCallDetected = toolCallDetected,
                    ProviderOrKeyInputRequired = providerOrKeyInputRequired,
                    ConversationRestored = conversationRestored
                }
            };

            if (_freshnessWindow is { } freshnessWindow &&
                _clock is not null &&
                status.ObservedAtUtc is { } observedAtUtc &&
                _clock.GetUtcNow() - observedAtUtc > freshnessWindow)
            {
                return new AuthenticatedMonitorStatus
                {
                    Result = AuthenticatedMonitorResultNames.ReauthenticationRequired,
                    ObservedAtUtc = observedAtUtc,
                    FailureStage = "认证监测证据",
                    RedactedSummary = "认证监测摘要已过期；需要重新验证当前 Session。",
                    TargetAccessed = true,
                    ProfileConfigured = true,
                    SessionState = AuthenticatedMonitorSessionStates.ReauthenticationRequired
                };
            }

            return status;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
                                   ArgumentException or FormatException or OverflowException or InvalidOperationException)
        {
            return Unknown(InvalidSummary);
        }
    }

    private static bool TryReadString(JsonElement root, string name, out string value)
    {
        value = string.Empty;
        if (!root.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String)
            return false;
        value = property.GetString() ?? string.Empty;
        return !value.Any(char.IsControl);
    }

    private static bool TryReadBoolean(JsonElement root, string name, out bool value)
    {
        value = false;
        if (!root.TryGetProperty(name, out var property) ||
            property.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return false;
        value = property.GetBoolean();
        return true;
    }

    private static bool FactsAreConsistent(
        string result,
        string stage,
        bool targetAccessed,
        bool profileConfigured,
        string sessionState,
        bool unauthenticatedGateChecked,
        bool unauthenticatedGatePassed,
        bool authenticatedFloatingChecked,
        bool authenticatedFloatingVisible,
        bool authenticated,
        bool accountPresent,
        bool devicePresent,
        bool aiRequestSent,
        bool sseStarted,
        bool terminalReceived,
        bool toolCallDetected,
        bool providerOrKeyInputRequired,
        bool conversationRestored)
    {
        if (!profileConfigured && targetAccessed ||
            unauthenticatedGatePassed && !unauthenticatedGateChecked ||
            authenticatedFloatingVisible && !authenticatedFloatingChecked ||
            authenticatedFloatingChecked && !authenticated ||
            authenticated != (sessionState == AuthenticatedMonitorSessionStates.Authenticated) ||
            (accountPresent || devicePresent) && !authenticated ||
            (sseStarted || terminalReceived || toolCallDetected || conversationRestored) && !aiRequestSent ||
            conversationRestored && (!terminalReceived || toolCallDetected))
            return false;

        return result switch
        {
            AuthenticatedMonitorResultNames.Pass => targetAccessed && profileConfigured && authenticated &&
                accountPresent && devicePresent && authenticatedFloatingChecked &&
                aiRequestSent && sseStarted && terminalReceived &&
                !toolCallDetected && !providerOrKeyInputRequired && conversationRestored,
            AuthenticatedMonitorResultNames.NotConfigured => !targetAccessed && !profileConfigured &&
                sessionState == AuthenticatedMonitorSessionStates.NotChecked && !aiRequestSent,
            AuthenticatedMonitorResultNames.NotAuthorized => !targetAccessed && !profileConfigured &&
                sessionState == AuthenticatedMonitorSessionStates.NotAuthorized && !aiRequestSent,
            AuthenticatedMonitorResultNames.DeferredByDesign => !targetAccessed && !profileConfigured &&
                sessionState == AuthenticatedMonitorSessionStates.NotChecked && !aiRequestSent,
            AuthenticatedMonitorResultNames.ReauthenticationRequired => targetAccessed && profileConfigured &&
                sessionState == AuthenticatedMonitorSessionStates.ReauthenticationRequired && !authenticated &&
                (stage == "SSO Session" || stage == "认证监测证据"),
            AuthenticatedMonitorResultNames.Fail when stage == "未登录门禁" => targetAccessed && profileConfigured &&
                sessionState == AuthenticatedMonitorSessionStates.NotChecked && unauthenticatedGateChecked &&
                !unauthenticatedGatePassed && !authenticated && !aiRequestSent,
            AuthenticatedMonitorResultNames.Fail when stage == "身份状态" => targetAccessed && profileConfigured && !aiRequestSent,
            AuthenticatedMonitorResultNames.Fail when stage == "SSO Session" => targetAccessed && profileConfigured &&
                sessionState == AuthenticatedMonitorSessionStates.Error && !authenticated && !aiRequestSent,
            AuthenticatedMonitorResultNames.Fail when stage == "Floating 主界面" => targetAccessed && profileConfigured &&
                authenticated && accountPresent && devicePresent && authenticatedFloatingChecked &&
                !authenticatedFloatingVisible && !aiRequestSent,
            AuthenticatedMonitorResultNames.Fail when stage == "Floating 主界面（专项提示）" => targetAccessed && profileConfigured &&
                authenticated && accountPresent && devicePresent && authenticatedFloatingChecked &&
                !authenticatedFloatingVisible && !aiRequestSent,
            AuthenticatedMonitorResultNames.Fail when stage == "固定文字 AI 前置" => targetAccessed && profileConfigured &&
                authenticated && accountPresent && devicePresent && providerOrKeyInputRequired && !aiRequestSent,
            AuthenticatedMonitorResultNames.Fail when stage == "固定文字 AI" => targetAccessed && profileConfigured &&
                authenticated && accountPresent && devicePresent &&
                (!aiRequestSent || !conversationRestored || providerOrKeyInputRequired || !sseStarted || !terminalReceived || toolCallDetected),
            AuthenticatedMonitorResultNames.Fail when stage is "认证监测执行" or "Floating 主界面（专项提示）" => !conversationRestored,
            _ => false
        };
    }

    private static bool HasReparsePoint(string path)
    {
        var current = new FileInfo(path);
        if ((current.Attributes & FileAttributes.ReparsePoint) != 0) return true;
        for (var directory = current.Directory; directory is not null; directory = directory.Parent)
        {
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) return true;
        }
        return false;
    }

    private static AuthenticatedMonitorStatus Unknown(string summary) => new()
    {
        Result = summary == MissingSummary
            ? AuthenticatedMonitorResultNames.NotConfigured
            : AuthenticatedMonitorResultNames.Fail,
        FailureStage = summary == MissingSummary ? null : "认证监测证据",
        RedactedSummary = summary
    };

    [GeneratedRegex("^auth_[a-f0-9]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex RequestIdPattern();
}
