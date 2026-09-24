using System.Text.Json.Serialization;
using CFDServiceBlackbox.Execution;
using CFDServiceBlackbox.Models;

namespace CFDServiceBlackbox.Acceptance;

public static class AcceptanceBatchStatuses
{
    public const string Incomplete = "INCOMPLETE";
    public const string Blocked = "BLOCKED";
    public const string ReadyForOwnerReview = "READY_FOR_OWNER_REVIEW";
}

public static class AcceptanceTrackKinds
{
    public const string Automated = "AUTOMATED";
    public const string Manual = "MANUAL";
}

public static class AcceptanceTrackStatuses
{
    public const string NotLinked = "NOT_LINKED";
    public const string NotReviewed = "NOT_REVIEWED";
    public const string Invalidated = "INVALIDATED";
}

public static class AcceptanceManualTrackStatuses
{
    public const string Passed = "PASSED";
    public const string Failed = "FAILED";
    public const string Blocked = "BLOCKED";
    public const string Inconclusive = "INCONCLUSIVE";
    public const string NotAuthorized = "NOT_AUTHORIZED";
    public const string NotApplicable = "NOT_APPLICABLE";
    public const string DeferredByDesign = "DEFERRED_BY_DESIGN";
    public const string RiskAccepted = "RISK_ACCEPTED";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        Passed,
        Failed,
        Blocked,
        Inconclusive,
        NotAuthorized,
        NotApplicable,
        DeferredByDesign,
        RiskAccepted
    };
}

public static class AcceptanceAttributionCategories
{
    public const string TargetService = "TARGET_SERVICE";
    public const string Environment = "ENVIRONMENT";
    public const string Executor = "EXECUTOR";
    public const string Contract = "CONTRACT";
    public const string Runner = "RUNNER";
    public const string Evidence = "EVIDENCE";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        TargetService, Environment, Executor, Contract, Runner, Evidence
    };
}

public static class AcceptanceAuthorizationStates
{
    public const string Authorized = "AUTHORIZED";
    public const string Expired = "EXPIRED";
    public const string Revoked = "REVOKED";
    public const string NotVerified = "NOT_VERIFIED";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        Authorized, Expired, Revoked, NotVerified
    };
}

public static class AcceptanceTrackIds
{
    public const string Foundation = "foundation";
    public const string Release = "release";
    public const string Executor = "executor";
    public const string Command = "command";
    public const string Sse = "sse";
    public const string ReleaseDeployment = "release_deployment";
    public const string CleanInstallEnrollment = "clean_install_enrollment";
    public const string LegacyBootstrap = "legacy_bootstrap";
    public const string ProxyBypassRestore = "proxy_bypass_restore";
    public const string UpdateE2E = "update_e2e";
    public const string CommandSafetyFailure = "command_safety_failure";
    public const string CommandOracle = "command_oracle";
    public const string WebsocketRecovery = "websocket_recovery";
    public const string MultiDevice = "multi_device";
    public const string ExitRestart = "exit_restart";
    public const string AiSession = "ai_session";
    public const string AiCommandOrchestration = "ai_command_orchestration";
    public const string SkillPackage = "skill_package";
    public const string P0P1Closure = "p0_p1_closure";

    public const string LegacyClientRevit = "client_revit";

    public static IReadOnlyDictionary<string, string> AutomatedScenarioIds { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [Foundation] = BlackboxScenarioIds.Foundation,
            [Release] = BlackboxScenarioIds.ReleaseContract,
            [Executor] = BlackboxScenarioIds.ExecutorReadOnly,
            [Command] = BlackboxScenarioIds.CommandReadOnly,
            [Sse] = BlackboxScenarioIds.SseNegative,
            [AiCommandOrchestration] = BlackboxScenarioIds.AiCommandOrchestration,
            [SkillPackage] = BlackboxScenarioIds.RevitCommandSkillPackage
        };

    public static IReadOnlyList<string> Manual { get; } =
        [
            ReleaseDeployment,
            CleanInstallEnrollment,
            LegacyBootstrap,
            ProxyBypassRestore,
            UpdateE2E,
            CommandSafetyFailure,
            CommandOracle,
            WebsocketRecovery,
            ExitRestart,
            AiSession,
            P0P1Closure
        ];

    public static IReadOnlyList<string> All { get; } =
        [Foundation, Release, Executor, Command, Sse, AiCommandOrchestration, SkillPackage, .. Manual];

    public static IReadOnlyDictionary<string, string> LegacyAutomatedScenarioIds { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [Foundation] = BlackboxScenarioIds.HistoricalFoundationV2,
            [Executor] = BlackboxScenarioIds.HistoricalExecutorReadOnlyV2,
            [Command] = BlackboxScenarioIds.HistoricalCommandReadOnlyV2,
            [Sse] = BlackboxScenarioIds.HistoricalSseNegativeV1
        };

    public static IReadOnlyList<string> LegacyManual { get; } =
        [LegacyClientRevit, CommandOracle, WebsocketRecovery, MultiDevice, ExitRestart];

    public static IReadOnlyList<string> LegacyAll { get; } =
        [Foundation, Executor, Command, Sse, .. LegacyManual];
}

public static class AcceptanceContract
{
    public const int CurrentSchemaVersion = 2;
    public const int LegacySchemaVersion = 1;
    public const string CurrentId = "revit-executor-formal-2.0.11";
    public const string LegacyId = "revit-executor-formal-2.0.3";
    public const string CurrentRevitVersion = "2019";
    public static IReadOnlySet<string> RetiredCurrentIds { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "revit-executor-formal-2.0.6",
        "revit-executor-formal-2.0.8",
        "revit-executor-formal-2.0.9",
        "revit-executor-formal-2.0.10"
    };
}

public sealed record AcceptanceTrackDefinition(
    string TrackId,
    string Kind,
    string Title,
    string Description,
    IReadOnlyList<string> RequirementIds,
    IReadOnlyList<string> AllowedStatuses,
    string? ScenarioId = null);

public static class AcceptanceTrackCatalog
{
    public static IReadOnlyList<AcceptanceTrackDefinition> Current { get; } =
    [
        Automated(AcceptanceTrackIds.Foundation, "公开入口与健康契约", "验证正式入口、Floating shell 与公开健康状态；不访问 Agent 或其他受保护 API。", BlackboxScenarioIds.Foundation, "PLAN2-7.1"),
        Automated(AcceptanceTrackIds.Release, "发布与更新契约", "验证 canonical Setup、Update ZIP、方法矩阵与 production 更新接口。", BlackboxScenarioIds.ReleaseContract, "P0-06", "P0-07", "P0-08", "P0-09"),
        Automated(AcceptanceTrackIds.Executor, "Executor 与 Registry", "验证 Executor 2.0.11 状态以及固定 Registry 约束。", BlackboxScenarioIds.ExecutorReadOnly, "P0-10", "P0-11"),
        Automated(AcceptanceTrackIds.Command, "只读 Command", "关联固定 GetCurrentDocumentInfoCommand 自动化证据。", BlackboxScenarioIds.CommandReadOnly, "P0-12"),
        Automated(AcceptanceTrackIds.Sse, "SSE 安全负例", "仅关联 OPTIONS、空对象和非法 JSON 安全负例。", BlackboxScenarioIds.SseNegative, "P0-14", "P0-15"),
        Automated(AcceptanceTrackIds.AiCommandOrchestration, "AI → Command 编排", "验证对话中按顺序调用两个只读 Revit Command 并形成终态。", BlackboxScenarioIds.AiCommandOrchestration, "P0-18"),
        Automated(AcceptanceTrackIds.SkillPackage, "Revit 命令开发技能包", "验证固定 canonical 接口返回非空 ZIP 技能包。", BlackboxScenarioIds.RevitCommandSkillPackage, "P0-20"),
        Manual(AcceptanceTrackIds.ReleaseDeployment, "发布与部署复核", "复核黑盒测试机可验证的 2.0.11 最终制品、release metadata、安装结果与外部部署行为；executor_source_commit 与 release_commit 仅作为提供方声明的 provenance 保留，测试机未独立验证。", "P0-06", "P0-07", "P0-08", "P0-09"),
        Manual(AcceptanceTrackIds.CleanInstallEnrollment, "干净安装与首次连接", "复核 Revit 2019 上的 2.0.11 干净安装、enrollment 与首次连接。"),
        Manual(AcceptanceTrackIds.LegacyBootstrap, "旧版本 Bootstrap", "复核受代理影响的旧版本通过 canonical 2.0.11 Setup 完成 bootstrap；可经受控复核标记不适用。"),
        Manual(AcceptanceTrackIds.ProxyBypassRestore, "代理绕过与恢复", "复核隔离环境中的 direct-intranet 行为以及代理现场恢复。"),
        Manual(AcceptanceTrackIds.UpdateE2E, "后续版本更新 E2E", "复核从 2.0.10 到 2.0.11 的完整更新，或记录直接风险授权。"),
        Manual(AcceptanceTrackIds.CommandSafetyFailure, "Command 安全失败", "链接外部受控的未知或不允许 Command 安全失败证据。", "P0-13"),
        Manual(AcceptanceTrackIds.CommandOracle, "Command Revit Oracle", "由独立 Revit Oracle 复核只读 Command 业务值。", "P0-12"),
        Manual(AcceptanceTrackIds.WebsocketRecovery, "WebSocket 恢复", "复核认证、断线恢复与兼容边界。"),
        Manual(AcceptanceTrackIds.ExitRestart, "退出与重启", "复核客户端退出、Revit 重启和状态恢复。"),
        Manual(AcceptanceTrackIds.AiSession, "AI 会话外部证据", "链接正常 AI SSE 与会话生命周期的独立受控证据。", "P0-16", "P0-17"),
        Manual(AcceptanceTrackIds.P0P1Closure, "P0/P1 缺陷闭环", "复核切流范围内 P0/P1 缺陷、归因和处置均已闭环。")
    ];

    // Schema v2 originally included multi_device. Keep its exact definition only
    // for fail-closed validation of already-persisted batches; it is not part of
    // the current catalog and is removed in memory after a successful load.
    internal static AcceptanceTrackDefinition RetiredCurrentMultiDevice { get; } =
        Manual(AcceptanceTrackIds.MultiDevice, "多设备隔离", "复核多个批准测试设备之间的身份与会话隔离。");

    public static IReadOnlyList<AcceptanceTrackDefinition> Legacy { get; } =
    [
        Automated(AcceptanceTrackIds.Foundation, "基础服务契约（legacy）", "Executor 2.0.3 契约下冻结的基础服务自动化轨道。", BlackboxScenarioIds.HistoricalFoundationV2),
        Automated(AcceptanceTrackIds.Executor, "Executor 与 Registry（legacy）", "Executor 2.0.3 契约下冻结的状态与 Registry 轨道。", BlackboxScenarioIds.HistoricalExecutorReadOnlyV2),
        Automated(AcceptanceTrackIds.Command, "只读 Command（legacy）", "Executor 2.0.3 契约下冻结的只读 Command 轨道。", BlackboxScenarioIds.HistoricalCommandReadOnlyV2),
        Automated(AcceptanceTrackIds.Sse, "SSE 安全负例（legacy）", "Executor 2.0.3 契约下冻结的 SSE 安全负例轨道。", BlackboxScenarioIds.HistoricalSseNegativeV1),
        Manual(AcceptanceTrackIds.LegacyClientRevit, "客户端与 Revit（legacy）", "旧契约下冻结的客户端与 Revit 人工证据。"),
        Manual(AcceptanceTrackIds.CommandOracle, "Command Revit Oracle（legacy）", "旧契约下冻结的独立 Revit Oracle 复核。"),
        Manual(AcceptanceTrackIds.WebsocketRecovery, "WebSocket 恢复（legacy）", "旧契约下冻结的 WebSocket 恢复证据。"),
        Manual(AcceptanceTrackIds.MultiDevice, "多设备隔离（legacy）", "旧契约下冻结的多设备证据。"),
        Manual(AcceptanceTrackIds.ExitRestart, "退出与重启（legacy）", "旧契约下冻结的退出与重启证据。")
    ];

    public static AcceptanceTrackDefinition? Find(string trackId) =>
        Current.SingleOrDefault(item => string.Equals(item.TrackId, trackId, StringComparison.Ordinal));

    public static AcceptanceTrackDefinition? FindLegacy(string trackId) =>
        Legacy.SingleOrDefault(item => string.Equals(item.TrackId, trackId, StringComparison.Ordinal));

    private static AcceptanceTrackDefinition Automated(
        string id, string title, string description, string scenarioId, params string[] requirements) =>
        new(id, AcceptanceTrackKinds.Automated, title, description, requirements, [], scenarioId);

    private static AcceptanceTrackDefinition Manual(
        string id, string title, string description, params string[] requirements)
    {
        var statuses = new List<string>
        {
            AcceptanceManualTrackStatuses.Passed,
            AcceptanceManualTrackStatuses.Failed,
            AcceptanceManualTrackStatuses.Blocked,
            AcceptanceManualTrackStatuses.Inconclusive,
            AcceptanceManualTrackStatuses.NotAuthorized,
            AcceptanceManualTrackStatuses.DeferredByDesign
        };
        if (string.Equals(id, AcceptanceTrackIds.LegacyBootstrap, StringComparison.Ordinal))
            statuses.Add(AcceptanceManualTrackStatuses.NotApplicable);
        if (string.Equals(id, AcceptanceTrackIds.UpdateE2E, StringComparison.Ordinal))
            statuses.Add(AcceptanceManualTrackStatuses.RiskAccepted);
        return new(id, AcceptanceTrackKinds.Manual, title, description, requirements, statuses);
    }
}

public sealed record AcceptanceBatchCreateRequest(
    [property: JsonPropertyName("label")] string? Label,
    [property: JsonPropertyName("device_alias")] string? DeviceAlias,
    [property: JsonPropertyName("test_model_alias")] string? TestModelAlias,
    [property: JsonPropertyName("authorization_reference")] string? AuthorizationReference,
    [property: JsonPropertyName("authorized_from_utc")] DateTimeOffset AuthorizedFromUtc,
    [property: JsonPropertyName("authorized_until_utc")] DateTimeOffset AuthorizedUntilUtc)
{
    [JsonPropertyName("revit_version")]
    public string? RevitVersion { get; init; }

    [JsonPropertyName("executor_version")]
    public string? ExecutorVersion { get; init; }

    [JsonPropertyName("authorization_state")]
    public string? AuthorizationState { get; init; }

    [JsonPropertyName("last_online_at_utc")]
    public DateTimeOffset? LastOnlineAtUtc { get; init; }
}

public sealed record AcceptanceTrackUpdateRequest
{
    [JsonPropertyName("run_id")]
    public string? RunId { get; init; }

    [JsonPropertyName("status")]
    public string? Status { get; init; }

    [JsonPropertyName("reviewer_alias")]
    public string? ReviewerAlias { get; init; }

    [JsonPropertyName("evidence_reference")]
    public string? EvidenceReference { get; init; }

    [JsonPropertyName("observed_at_utc")]
    public DateTimeOffset? ObservedAtUtc { get; init; }

    [JsonPropertyName("attribution_category")]
    public string? AttributionCategory { get; init; }

    [JsonPropertyName("internal_defect_reference")]
    public string? InternalDefectReference { get; init; }

    [JsonPropertyName("risk_authorization_reference")]
    public string? RiskAuthorizationReference { get; init; }

    [JsonPropertyName("ai_session_summary")]
    public AcceptanceAiSessionSummary? AiSessionSummary { get; init; }
}

public sealed class AcceptanceAiSessionSummary
{
    [JsonPropertyName("http_status")]
    public int HttpStatus { get; set; }

    [JsonPropertyName("content_type")]
    public string ContentType { get; set; } = string.Empty;

    [JsonPropertyName("text_event_count")]
    public int TextEventCount { get; set; }

    [JsonPropertyName("first_business_event_ms")]
    public long FirstBusinessEventMs { get; set; }

    [JsonPropertyName("terminal_event")]
    public string TerminalEvent { get; set; } = string.Empty;

    [JsonPropertyName("terminal_event_ms")]
    public long TerminalEventMs { get; set; }

    [JsonPropertyName("tool_event_count")]
    public int ToolEventCount { get; set; }

    [JsonPropertyName("retry_event_count")]
    public int RetryEventCount { get; set; }

    [JsonPropertyName("conversation_persisted")]
    public bool ConversationPersisted { get; set; }

    // Nullable only for read-only compatibility with historical schema-v2 evidence.
    // Every newly submitted PASSED review must explicitly set this to true.
    [JsonPropertyName("provider_or_key_input_not_required")]
    public bool? ProviderOrKeyInputNotRequired { get; set; }
}

public sealed class AcceptanceAiCommandOrchestrationSummary
{
    [JsonPropertyName("http_status")] public int HttpStatus { get; set; }
    [JsonPropertyName("content_type")] public string ContentType { get; set; } = string.Empty;
    [JsonPropertyName("event_order")] public IReadOnlyList<string> EventOrder { get; set; } = [];
    [JsonPropertyName("tool_event_count")] public int ToolEventCount { get; set; }
    [JsonPropertyName("command_result_count")] public int CommandResultCount { get; set; }
    [JsonPropertyName("retry_event_count")] public int RetryEventCount { get; set; }
    [JsonPropertyName("first_business_event_ms")] public long FirstBusinessEventMs { get; set; }
    [JsonPropertyName("terminal_event")] public string TerminalEvent { get; set; } = string.Empty;
    [JsonPropertyName("terminal_event_ms")] public long TerminalEventMs { get; set; }
    [JsonPropertyName("conversation_persisted")] public bool ConversationPersisted { get; set; }
    [JsonPropertyName("command_id_fingerprints")] public IReadOnlyList<string>? CommandIdFingerprints { get; set; }
}

public sealed class AcceptanceSkillPackageSummary
{
    [JsonPropertyName("http_status")] public int HttpStatus { get; set; }
    [JsonPropertyName("content_type")] public string ContentType { get; set; } = string.Empty;
    [JsonPropertyName("response_bytes")] public long ResponseBytes { get; set; }
    [JsonPropertyName("file_name")] public string? FileName { get; set; }
    [JsonPropertyName("is_zip")] public bool IsZip { get; set; }
    [JsonPropertyName("size_verified")] public bool? SizeVerified { get; set; }
    [JsonPropertyName("hash_verified")] public bool? HashVerified { get; set; }
}

public sealed class AcceptanceTrack
{
    [JsonPropertyName("track_id")]
    public string TrackId { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("requirement_ids")]
    public IReadOnlyList<string> RequirementIds { get; set; } = [];

    [JsonPropertyName("allowed_statuses")]
    public IReadOnlyList<string> AllowedStatuses { get; set; } = [];

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = string.Empty;

    [JsonPropertyName("scenario_id")]
    public string? ScenarioId { get; set; }

    [JsonPropertyName("execution_surface")]
    public string? ExecutionSurface => ScenarioDefinition?.ExecutionSurface;

    [JsonPropertyName("requires_authenticated_browser_session")]
    public bool RequiresAuthenticatedBrowserSession =>
        ScenarioDefinition?.RequiresAuthenticatedBrowserSession == true;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("run_id")]
    public string? RunId { get; set; }

    [JsonPropertyName("reviewer_alias")]
    public string? ReviewerAlias { get; set; }

    [JsonPropertyName("evidence_reference")]
    public string? EvidenceReference { get; set; }

    [JsonPropertyName("observed_at_utc")]
    public DateTimeOffset? ObservedAtUtc { get; set; }

    [JsonPropertyName("updated_at_utc")]
    public DateTimeOffset? UpdatedAtUtc { get; set; }

    [JsonPropertyName("attribution_category")]
    public string? AttributionCategory { get; set; }

    [JsonPropertyName("internal_defect_reference")]
    public string? InternalDefectReference { get; set; }

    [JsonPropertyName("risk_authorization_reference_fingerprint")]
    public string? RiskAuthorizationReferenceFingerprint { get; set; }

    [JsonPropertyName("ai_session_summary")]
    public AcceptanceAiSessionSummary? AiSessionSummary { get; set; }

    [JsonPropertyName("ai_command_orchestration_summary")]
    public AcceptanceAiCommandOrchestrationSummary? AiCommandOrchestrationSummary { get; set; }

    [JsonPropertyName("skill_package_summary")]
    public AcceptanceSkillPackageSummary? SkillPackageSummary { get; set; }

    [JsonIgnore]
    private BlackboxScenarioDefinition? ScenarioDefinition =>
        string.IsNullOrWhiteSpace(ScenarioId) ? null : BlackboxCaseCatalog.FindScenario(ScenarioId);
}

public sealed class AcceptanceBatch
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; set; } = AcceptanceContract.LegacySchemaVersion;

    [JsonPropertyName("contract_id")]
    public string ContractId { get; set; } = AcceptanceContract.LegacyId;

    [JsonPropertyName("legacy")]
    public bool Legacy => SchemaVersion == AcceptanceContract.LegacySchemaVersion;

    [JsonPropertyName("read_only")]
    public bool ReadOnly => Legacy ||
        SchemaVersion == AcceptanceContract.CurrentSchemaVersion &&
        !string.Equals(ContractId, AcceptanceContract.CurrentId, StringComparison.Ordinal);

    [JsonPropertyName("batch_id")]
    public string BatchId { get; set; } = string.Empty;

    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    [JsonPropertyName("device_alias")]
    public string DeviceAlias { get; set; } = string.Empty;

    [JsonPropertyName("test_model_alias")]
    public string TestModelAlias { get; set; } = string.Empty;

    [JsonPropertyName("authorization_reference_fingerprint")]
    public string AuthorizationReferenceFingerprint { get; set; } = string.Empty;

    [JsonPropertyName("authorized_from_utc")]
    public DateTimeOffset AuthorizedFromUtc { get; set; }

    [JsonPropertyName("authorized_until_utc")]
    public DateTimeOffset AuthorizedUntilUtc { get; set; }

    [JsonPropertyName("created_at_utc")]
    public DateTimeOffset CreatedAtUtc { get; set; }

    [JsonPropertyName("updated_at_utc")]
    public DateTimeOffset UpdatedAtUtc { get; set; }

    [JsonPropertyName("automated_environment")]
    public AcceptanceAutomatedEnvironment? AutomatedEnvironment { get; set; }

    [JsonPropertyName("environment_profile")]
    public AcceptanceEnvironmentProfile? EnvironmentProfile { get; set; }

    [JsonPropertyName("status")]
    public string Status => AcceptanceStatusDeriver.Derive(SchemaVersion, Tracks);

    [JsonPropertyName("has_exceptions")]
    public bool HasExceptions => Tracks.Any(track =>
        string.Equals(track.Status, AcceptanceManualTrackStatuses.RiskAccepted, StringComparison.Ordinal));

    [JsonPropertyName("tracks")]
    public List<AcceptanceTrack> Tracks { get; set; } = [];
}

public sealed class AcceptanceAutomatedEnvironment
{
    [JsonPropertyName("target_endpoint_fingerprint")]
    public string TargetEndpointFingerprint { get; set; } = string.Empty;

    [JsonPropertyName("device_fingerprint")]
    public string DeviceFingerprint { get; set; } = string.Empty;

    [JsonPropertyName("expected_revit_version")]
    public string ExpectedRevitVersion { get; set; } = string.Empty;

    [JsonPropertyName("expected_executor_version")]
    public string ExpectedExecutorVersion { get; set; } = string.Empty;
}

public sealed class AcceptanceEnvironmentProfile
{
    [JsonPropertyName("device_alias")]
    public string DeviceAlias { get; set; } = string.Empty;

    [JsonPropertyName("test_model_alias")]
    public string TestModelAlias { get; set; } = string.Empty;

    [JsonPropertyName("revit_version")]
    public string RevitVersion { get; set; } = string.Empty;

    [JsonPropertyName("executor_version")]
    public string ExecutorVersion { get; set; } = string.Empty;

    [JsonPropertyName("authorization_state")]
    public string AuthorizationState { get; set; } = string.Empty;

    [JsonPropertyName("last_online_at_utc")]
    public DateTimeOffset LastOnlineAtUtc { get; set; }
}

public sealed record AcceptanceBatchOperationResult(
    bool Succeeded,
    AcceptanceBatch? Batch,
    string? ErrorCode = null,
    string? ErrorMessage = null);

internal static class AcceptanceStatusDeriver
{
    private static readonly HashSet<string> BlockingStatuses = new(StringComparer.Ordinal)
    {
        BlackboxRunState.FAILED.ToString(),
        BlackboxRunState.BLOCKED.ToString(),
        BlackboxRunState.ERROR.ToString(),
        BlackboxRunState.CANCELLED.ToString(),
        AcceptanceTrackStatuses.Invalidated
    };

    public static string Derive(int schemaVersion, IReadOnlyCollection<AcceptanceTrack> tracks)
    {
        if (tracks.Any(track => BlockingStatuses.Contains(track.Status)))
            return AcceptanceBatchStatuses.Blocked;

        var requiredTrackIds = schemaVersion == AcceptanceContract.LegacySchemaVersion
            ? AcceptanceTrackIds.LegacyAll
            : AcceptanceTrackIds.All;
        var complete = requiredTrackIds.All(trackId =>
        {
            var track = tracks.SingleOrDefault(item => string.Equals(item.TrackId, trackId, StringComparison.Ordinal));
            if (track is null) return false;
            if (string.Equals(track.Status, AcceptanceManualTrackStatuses.Passed, StringComparison.Ordinal))
                return true;
            return schemaVersion == AcceptanceContract.CurrentSchemaVersion &&
                   ((string.Equals(trackId, AcceptanceTrackIds.LegacyBootstrap, StringComparison.Ordinal) &&
                     string.Equals(track.Status, AcceptanceManualTrackStatuses.NotApplicable, StringComparison.Ordinal)) ||
                    (string.Equals(trackId, AcceptanceTrackIds.UpdateE2E, StringComparison.Ordinal) &&
                     string.Equals(track.Status, AcceptanceManualTrackStatuses.RiskAccepted, StringComparison.Ordinal)));
        });

        return complete
            ? AcceptanceBatchStatuses.ReadyForOwnerReview
            : AcceptanceBatchStatuses.Incomplete;
    }
}
