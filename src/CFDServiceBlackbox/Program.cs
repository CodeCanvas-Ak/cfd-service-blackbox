using System.Text.Json;
using System.Text.Json.Serialization;
using CFDServiceBlackbox.Api;
using CFDServiceBlackbox.Acceptance;
using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Execution;
using CFDServiceBlackbox.Infrastructure;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Observability;
using CFDServiceBlackbox.Security;
using CFDServiceBlackbox.Storage;
using CFDServiceBlackbox.Scheduling;
using CFDServiceBlackbox.Transport;
using Microsoft.Extensions.FileProviders;

var launchDirectory = Directory.GetCurrentDirectory();
var webRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot");
var options = BlackboxOptions.Load(launchDirectory);
options.RuntimeRoot = BlackboxOptions.ResolveRuntimeRoot(launchDirectory, options.RuntimeRoot);

RuntimeRootProcessLock? runtimeRootLock = null;
var persistenceDryRun = args.Contains("--migrate-persistence", StringComparer.Ordinal) &&
                        !args.Contains("--apply", StringComparer.Ordinal);
if (!persistenceDryRun)
{
    runtimeRootLock = RuntimeRootProcessLock.TryAcquire(options.RuntimeRoot);
    if (!runtimeRootLock.Acquired)
    {
        Console.Error.WriteLine(JsonSerializer.Serialize(new
        {
            event_id = OperationalEventIds.RuntimeRootAlreadyOwned.Id,
            event_name = OperationalEventIds.RuntimeRootAlreadyOwned.Name,
            code = "RUNTIME_ROOT_ALREADY_OWNED",
            target_accessed = false
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        runtimeRootLock.Dispose();
        Environment.ExitCode = 23;
        return;
    }
}
using (runtimeRootLock)
{

if (args.Contains("--migrate-persistence", StringComparer.Ordinal))
{
    var allowedArguments = new HashSet<string>(StringComparer.Ordinal)
    {
        "--migrate-persistence",
        "--apply",
        "--confirm-runtime-quiesced",
        "--confirm-backup-created"
    };
    var unknownArguments = args.Where(argument => !allowedArguments.Contains(argument)).ToArray();
    if (unknownArguments.Length > 0)
        throw new ArgumentException("Unknown persistence migration argument.");

    var applyMigration = args.Contains("--apply", StringComparer.Ordinal);
    if (applyMigration &&
        (!args.Contains("--confirm-runtime-quiesced", StringComparer.Ordinal) ||
         !args.Contains("--confirm-backup-created", StringComparer.Ordinal)))
    {
        throw new InvalidOperationException(
            "Applied persistence migration requires a quiesced runtime and a verified external backup.");
    }

    var migration = new PersistenceMigrationService(options.RuntimeRoot);
    var migrationResults = await migration.MigrateAsync(dryRun: !applyMigration).ConfigureAwait(false);
    Console.WriteLine(JsonSerializer.Serialize(
        new
        {
            mode = applyMigration ? "APPLY" : "DRY_RUN",
            target_accessed = false,
            runtime_root = "<configured-runtime-root>",
            results = migrationResults
        },
        new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    return;
}

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = launchDirectory,
    WebRootPath = webRootPath
});
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(logging =>
{
    logging.IncludeScopes = true;
    logging.UseUtcTimestamp = true;
    logging.TimestampFormat = "O";
});
builder.WebHost.UseUrls(options.ServerUrl);
builder.Services.AddSingleton(options);
builder.Services.AddSingleton<IBlackboxEvidenceStore>(sp =>
    new BlackboxEvidenceStore(launchDirectory, options.RuntimeRoot));
builder.Services.AddSingleton<HttpClient>(_ =>
    DirectIntranetHttpClientFactory.CreateClient());
builder.Services.AddSingleton<IAiApiKeyStore>(_ => new PersistentAiApiKeyStore(options.RuntimeRoot));
builder.Services.AddSingleton<HttpBlackboxTransport>(sp =>
    new HttpBlackboxTransport(options, sp.GetRequiredService<HttpClient>(), aiApiKeyStore: sp.GetRequiredService<IAiApiKeyStore>()));
builder.Services.AddSingleton<IBlackboxTransport>(sp =>
    new AuthenticatedBrowserTransport(options, sp.GetRequiredService<HttpBlackboxTransport>()));
builder.Services.AddSingleton<IAuthenticatedMonitorStatusReader>(_ =>
    new AuthenticatedMonitorStatusReader(launchDirectory));
builder.Services.AddSingleton<IAuthenticatedMonitorHistoryReader>(_ =>
    new AuthenticatedMonitorHistoryReader(launchDirectory));
builder.Services.AddSingleton<AuthenticatedMonitorRunner>(_ =>
    new AuthenticatedMonitorRunner(launchDirectory));
builder.Services.AddSingleton<IAuthenticatedMonitorRunner>(sp =>
    sp.GetRequiredService<AuthenticatedMonitorRunner>());
builder.Services.AddSingleton<BlackboxScenarioExecutor>();
builder.Services.AddSingleton<IBlackboxRunManager, BlackboxRunManager>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<LocalWriteCapabilityService>();
builder.Services.AddSingleton<QuickTestThrottle>();
builder.Services.AddSingleton<OperationalMetrics>();
builder.Services.AddSingleton<IRuntimeDiskProbe, RuntimeDiskProbe>();
builder.Services.AddSingleton<OperationalHealthService>();
builder.Services.AddSingleton<ILocalAvailabilitySnapshotStore>(_ =>
    new LocalAvailabilitySnapshotStore(options.RuntimeRoot));
builder.Services.AddSingleton<LocalAvailabilityMonitorService>();
builder.Services.AddSingleton<IAcceptanceBatchService, AcceptanceBatchService>();
builder.Services.AddSingleton<IBlackboxScheduleService, BlackboxScheduleService>();
builder.Services.AddHostedService<BlackboxScheduleWorker>();
builder.Services.AddHostedService<LocalAvailabilityMonitorWorker>();
builder.Services.ConfigureHttpJsonOptions(json =>
    json.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow);

var app = builder.Build();
app.UseMiddleware<OperationalLoggingMiddleware>();
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    context.Response.ContentType = "application/json; charset=utf-8";
    await context.Response.WriteAsJsonAsync(new
    {
        code = "BLACKBOX_RUNNER_ERROR",
        error = "BLACKBOX_RUNNER_ERROR",
        message = "黑盒执行器自身异常。"
    });
}));

app.Use(async (context, next) =>
{
    context.Response.Headers.ContentSecurityPolicy =
        "default-src 'self'; base-uri 'none'; connect-src 'self'; form-action 'none'; frame-ancestors 'none'; img-src 'self' data:; object-src 'none'; script-src 'self'; style-src 'self'";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers.XContentTypeOptions = "nosniff";
    await next(context).ConfigureAwait(false);
});
app.UseApiVersionCompatibility();
app.UseRouting();
app.UseMiddleware<LocalControlPlaneSecurity>();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context =>
    {
        context.Context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        context.Context.Response.Headers.Pragma = "no-cache";
        context.Context.Response.Headers.Expires = "0";
    }
});

var evidenceStore = app.Services.GetRequiredService<IBlackboxEvidenceStore>();
await evidenceStore.InitializeAsync();
var manager = app.Services.GetRequiredService<IBlackboxRunManager>();
await manager.InitializeAsync();
var schedules = app.Services.GetRequiredService<IBlackboxScheduleService>();
await schedules.InitializeAsync();
var acceptanceBatches = app.Services.GetRequiredService<IAcceptanceBatchService>();
await acceptanceBatches.InitializeAsync();

var publicRoot = Path.GetFullPath(options.RuntimeRoot);
Directory.CreateDirectory(publicRoot);
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/runtime/blackbox-runs", out var remaining) &&
        !BlackboxPublicEvidencePathPolicy.IsAllowed(remaining.Value))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }
    await next(context).ConfigureAwait(false);
});
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(publicRoot),
    RequestPath = "/runtime/blackbox-runs",
    OnPrepareResponse = context =>
    {
        context.Context.Response.Headers.CacheControl = "no-store";
    }
});

app.MapGet("/api/status", (IBlackboxRunManager runs, BlackboxOptions cfg) =>
    Results.Ok(new
    {
        service = "online",
        state = "READY",
        active_run_id = runs.ActiveRunId,
        listener = cfg.ServerUrl,
        target_access_enabled = cfg.HasFoundationAccess,
        target_service_configured = cfg.IsApprovedTarget,
        target_access_blocked_reason = cfg.FoundationBlockedReason,
        readonly_access_enabled = cfg.HasReadOnlyAccess,
        readonly_access_blocked_reason = cfg.ReadOnlyBlockedReason,
        expected_revit_version = cfg.ExpectedRevitVersion,
        expected_executor_version = cfg.ExpectedExecutorVersion,
        release_metadata_configured = cfg.HasReleaseMetadata,
        allow_executor_observation = cfg.AllowExecutorObservation,
        allow_command_tests = cfg.AllowCommandTests,
        allow_sse_negative_tests = cfg.AllowSseNegativeTests,
        allow_ai_command_orchestration = cfg.AllowAiCommandOrchestration,
        ai_command_orchestration_enabled = cfg.HasAiCommandOrchestrationAccess,
        ai_command_orchestration_blocked_reason = cfg.AiCommandOrchestrationBlockedReason,
        ai_connectivity_enabled = cfg.HasAiConnectivityAccess,
        ai_connectivity_blocked_reason = cfg.AiConnectivityBlockedReason,
        skill_package_metadata_configured = cfg.HasSkillPackageMetadata,
        skill_package_enabled = cfg.HasSkillPackageAccess,
        skill_package_blocked_reason = cfg.SkillPackageBlockedReason
    }));

app.MapGet("/health/live", () => Results.Ok(new
{
    // Keep the public health contract aligned with the formal test plan.
    // `UP` was an older local-only value and caused a false contract failure
    // when the same endpoint was exercised through the black-box validator.
    status = "live",
    target_accessed = false
}));

app.MapGet("/health/ready", async (
    OperationalHealthService health,
    CancellationToken cancellationToken) =>
{
    var snapshot = await health.ReadAsync(cancellationToken).ConfigureAwait(false);
    return Results.Json(snapshot, statusCode: snapshot.Ready
        ? StatusCodes.Status200OK
        : StatusCodes.Status503ServiceUnavailable);
});

app.MapGet("/api/metrics", async (
    OperationalHealthService health,
    CancellationToken cancellationToken) =>
    Results.Ok(await health.ReadAsync(cancellationToken).ConfigureAwait(false)));

app.MapGet("/api/auth-monitor/status", async (
    IAuthenticatedMonitorStatusReader reader,
    CancellationToken cancellationToken) =>
    Results.Ok(await reader.ReadAsync(cancellationToken).ConfigureAwait(false)));

app.MapGet("/api/auth-monitor/history", async (
    IAuthenticatedMonitorHistoryReader reader,
    CancellationToken cancellationToken) =>
    Results.Ok(new { entries = await reader.ReadAsync(cancellationToken).ConfigureAwait(false) }));

app.MapPost("/api/auth-monitor/run", async (
    AuthenticatedMonitorRunner runner,
    CancellationToken cancellationToken) =>
{
    var started = await runner.TryStartAsync(cancellationToken).ConfigureAwait(false);
    return started
        ? Results.Accepted("/api/auth-monitor/status", new { started = true })
        : Results.Conflict(new { code = "AUTH_MONITOR_ALREADY_RUNNING", error = "AUTH_MONITOR_ALREADY_RUNNING", message = "认证监测正在执行或当前入口不可用。" });
});

// The key is accepted only over the loopback control plane and persisted by
// the current-user DPAPI store. Responses never echo it and no evidence or
// logging path receives it.
app.MapGet("/api/ai-credentials/status", (IAiApiKeyStore keys) =>
    Results.Ok(new { configured = keys.HasKey }));

app.MapPut("/api/ai-credentials", (AiApiKeyRequest request, IAiApiKeyStore keys) =>
{
    var value = request.ApiKey?.Trim();
    if (string.IsNullOrWhiteSpace(value) || value.Length > 512)
        return Results.BadRequest(new { code = "AI_API_KEY_INVALID", error = "AI_API_KEY_INVALID", message = "API Key 不能为空且长度不能超过 512。" });
    keys.Set(value);
    return Results.Ok(new { configured = true });
});

app.MapDelete("/api/ai-credentials", (IAiApiKeyStore keys) =>
{
    keys.Clear();
    return Results.NoContent();
});

app.MapGet("/api/scenarios", async (
    IBlackboxRunManager runs,
    BlackboxOptions cfg,
    IAuthenticatedMonitorStatusReader authMonitor,
    IAiApiKeyStore aiKeyStore,
    CancellationToken cancellationToken) =>
{
    var authStatus = await authMonitor.ReadAsync(cancellationToken).ConfigureAwait(false);
    var authenticatedSessionUsable = authStatus.IsAuthenticatedSessionUsable;
    return Results.Ok(runs.Scenarios.Select(scenario => new
    {
        id = scenario.Id,
        title = scenario.Title,
        @short = scenario.Short,
        description = scenario.Description,
        detail = scenario.Detail,
        contract_id = scenario.ContractId,
        case_ids = scenario.CaseIds,
        requirement_ids = scenario.RequirementIds,
        risk = scenario.Risk,
        is_suite = scenario.IsSuite,
        included_scenario_ids = scenario.IncludedScenarioIds,
        execution_surface = scenario.ExecutionSurface,
        requires_authenticated_browser_session = scenario.RequiresAuthenticatedBrowserSession,
        enabled = (!scenario.RequiresAuthenticatedBrowserSession || authenticatedSessionUsable) &&
            (string.Equals(scenario.Id, BlackboxScenarioIds.AcceptanceSuite, StringComparison.OrdinalIgnoreCase)
            ? cfg.HasReadOnlyAccess && cfg.HasReleaseMetadata
            : string.Equals(scenario.Id, BlackboxScenarioIds.FullCheckSuite, StringComparison.OrdinalIgnoreCase)
            ? cfg.HasReadOnlyAccess && cfg.HasReleaseMetadata && cfg.HasAiCommandOrchestrationAccess &&
              cfg.HasAiConnectivityAccess && aiKeyStore.HasKey && cfg.HasSkillPackageAccess
            : string.Equals(scenario.Id, BlackboxScenarioIds.ReleaseContract, StringComparison.OrdinalIgnoreCase)
            ? cfg.HasFoundationAccess && cfg.HasReleaseMetadata
            : string.Equals(scenario.Id, BlackboxScenarioIds.ExecutorReadOnly, StringComparison.OrdinalIgnoreCase)
            ? cfg.HasExecutorObservationAccess
            : string.Equals(scenario.Id, BlackboxScenarioIds.CommandReadOnly, StringComparison.OrdinalIgnoreCase) ||
              string.Equals(scenario.Id, BlackboxScenarioIds.CommandConcurrency, StringComparison.OrdinalIgnoreCase) ||
              string.Equals(scenario.Id, BlackboxScenarioIds.AgentCommandSurface, StringComparison.OrdinalIgnoreCase)
                ? cfg.HasReadOnlyAccess
            : string.Equals(scenario.Id, BlackboxScenarioIds.SseNegative, StringComparison.OrdinalIgnoreCase)
                    ? cfg.HasSseNegativeAccess
                    : string.Equals(scenario.Id, BlackboxScenarioIds.AiCommandOrchestration, StringComparison.OrdinalIgnoreCase)
                        ? cfg.HasAiCommandOrchestrationAccess
            : string.Equals(scenario.Id, BlackboxScenarioIds.RevitCommandSkillPackage, StringComparison.OrdinalIgnoreCase)
                        ? cfg.HasSkillPackageAccess
                    : string.Equals(scenario.Id, BlackboxScenarioIds.AiConnectivity, StringComparison.OrdinalIgnoreCase)
                        ? cfg.HasAiConnectivityAccess && aiKeyStore.HasKey
                    : cfg.HasFoundationAccess),
        blocked_reason = scenario.RequiresAuthenticatedBrowserSession && !authenticatedSessionUsable
            ? "AUTHENTICATED_BROWSER_SESSION_REQUIRED"
            : string.Equals(scenario.Id, BlackboxScenarioIds.AcceptanceSuite, StringComparison.OrdinalIgnoreCase)
            ? cfg.ReadOnlyBlockedReason ?? (!cfg.HasReleaseMetadata ? "RELEASE_METADATA_NOT_CONFIGURED" : null)
            : string.Equals(scenario.Id, BlackboxScenarioIds.FullCheckSuite, StringComparison.OrdinalIgnoreCase)
            ? cfg.ReadOnlyBlockedReason ?? cfg.AiCommandOrchestrationBlockedReason ?? cfg.AiConnectivityBlockedReason ??
              (!aiKeyStore.HasKey ? "AI_API_KEY_NOT_CONFIGURED" : null) ?? cfg.SkillPackageBlockedReason
            : string.Equals(scenario.Id, BlackboxScenarioIds.ReleaseContract, StringComparison.OrdinalIgnoreCase)
            ? cfg.FoundationBlockedReason ?? (!cfg.HasReleaseMetadata ? "RELEASE_METADATA_NOT_CONFIGURED" : null)
            : string.Equals(scenario.Id, BlackboxScenarioIds.ExecutorReadOnly, StringComparison.OrdinalIgnoreCase)
            ? cfg.FoundationBlockedReason ?? (!cfg.AllowExecutorObservation ? "EXECUTOR_OBSERVATION_NOT_ENABLED" : null)
            : string.Equals(scenario.Id, BlackboxScenarioIds.CommandReadOnly, StringComparison.OrdinalIgnoreCase) ||
              string.Equals(scenario.Id, BlackboxScenarioIds.CommandConcurrency, StringComparison.OrdinalIgnoreCase) ||
              string.Equals(scenario.Id, BlackboxScenarioIds.AgentCommandSurface, StringComparison.OrdinalIgnoreCase)
                ? cfg.ReadOnlyBlockedReason
                : string.Equals(scenario.Id, BlackboxScenarioIds.SseNegative, StringComparison.OrdinalIgnoreCase)
                    ? cfg.SseNegativeBlockedReason
                : string.Equals(scenario.Id, BlackboxScenarioIds.AiCommandOrchestration, StringComparison.OrdinalIgnoreCase)
                    ? cfg.AiCommandOrchestrationBlockedReason
                : string.Equals(scenario.Id, BlackboxScenarioIds.RevitCommandSkillPackage, StringComparison.OrdinalIgnoreCase)
                    ? cfg.FoundationBlockedReason ?? cfg.SkillPackageBlockedReason
                : string.Equals(scenario.Id, BlackboxScenarioIds.AiConnectivity, StringComparison.OrdinalIgnoreCase)
                    ? cfg.AiConnectivityBlockedReason ?? (!aiKeyStore.HasKey ? "AI_API_KEY_NOT_CONFIGURED" : null)
                    : cfg.FoundationBlockedReason
    }));
});

app.MapGet("/api/monitor-profiles", () => Results.Ok(new
{
    profiles = BlackboxMonitorProfileCatalog.All.Select(profile => new
    {
        profile_id = profile.ProfileId,
        title = profile.Title,
        scenario_ids = profile.Scenarios.Select(item => item.ScenarioId),
        failure_stages = profile.Scenarios.Select(item => item.FailureStage),
        retry_count = profile.RetryCount,
        stop_on_non_passed = profile.StopOnNonPassed,
        arbitrary_scenarios_allowed = false,
        arbitrary_cron_allowed = false,
        immediate_run_allowed = false
    })
}));

app.MapPost("/api/runs", async (
    BlackboxRunRequest request,
    HttpRequest httpRequest,
    IBlackboxRunManager runs,
    CancellationToken cancellationToken) =>
{
    if (!BlackboxMonitorProfileCatalog.TryCreateRunContext(
            request.ScenarioId,
            httpRequest.Headers,
            out var startContext,
            out var monitorHeaderError))
    {
        return Results.BadRequest(new
        {
            code = "INVALID_MONITOR_RUN_CONTEXT",
            error = "INVALID_MONITOR_RUN_CONTEXT",
            message = monitorHeaderError
        });
    }

    var started = await runs.StartAsync(request.ScenarioId, startContext, cancellationToken).ConfigureAwait(false);
    if (started.Started)
    {
        var run = started.Run!;
        return Results.Accepted($"/api/runs/{run.RunId}", run);
    }

    return started.ErrorCode switch
    {
        "SCENARIO_NOT_FOUND" => Results.NotFound(new
        {
            code = started.ErrorCode,
            error = started.ErrorCode,
            message = started.ErrorMessage
        }),
        "RUN_ALREADY_ACTIVE" => Results.Conflict(new
        {
            code = started.ErrorCode,
            error = started.ErrorCode,
            message = started.ErrorMessage,
            active_run_id = runs.ActiveRunId,
            run = started.Run
        }),
        _ => Results.BadRequest(new
        {
            code = started.ErrorCode ?? "RUN_CREATE_FAILED",
            error = started.ErrorCode ?? "RUN_CREATE_FAILED",
            message = started.ErrorMessage ?? "无法创建黑盒运行。"
        })
    };
}).WithName("CreateBlackboxRun");

app.MapPost("/api/quick-test", async (
    IBlackboxRunManager runs,
    QuickTestThrottle throttle,
    HttpResponse httpResponse,
    CancellationToken cancellationToken) =>
{
    var admission = throttle.TryReserve();
    if (!admission.Allowed)
    {
        httpResponse.Headers.RetryAfter = admission.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var response = Results.Json(new
        {
            code = "QUICK_TEST_COOLDOWN",
            error = "QUICK_TEST_COOLDOWN",
            message = admission.RetryAfterSeconds <= 1
                ? "已有一键测试正在启动，请稍后再试。"
                : $"一键测试冷却中，请在 {admission.RetryAfterSeconds} 秒后再试。",
            retry_after_seconds = admission.RetryAfterSeconds
        }, statusCode: StatusCodes.Status429TooManyRequests);
        return response;
    }

    try
    {
        var started = await runs.StartAsync(BlackboxScenarioIds.FullCheckSuite, BlackboxRunStartContext.Manual, cancellationToken).ConfigureAwait(false);
        if (!started.Started)
        {
            throttle.Release();
            return started.ErrorCode switch
            {
                "RUN_ALREADY_ACTIVE" => Results.Conflict(new
                {
                    code = started.ErrorCode,
                    error = started.ErrorCode,
                    message = started.ErrorMessage,
                    active_run_id = runs.ActiveRunId,
                    run = started.Run
                }),
                "AUTHENTICATED_BROWSER_SESSION_REQUIRED" => Results.Json(new
                {
                    code = started.ErrorCode,
                    error = started.ErrorCode,
                    message = started.ErrorMessage
                }, statusCode: StatusCodes.Status403Forbidden),
                _ => Results.BadRequest(new
                {
                    code = started.ErrorCode ?? "QUICK_TEST_CREATE_FAILED",
                    error = started.ErrorCode ?? "QUICK_TEST_CREATE_FAILED",
                    message = started.ErrorMessage ?? "无法创建一键测试。"
                })
            };
        }

        throttle.Commit();
        var run = started.Run!;
        return Results.Accepted($"/api/runs/{run.RunId}", run);
    }
    catch
    {
        throttle.Release();
        throw;
    }
}).WithName("CreateQuickTest");

app.MapGet("/api/quick-test/status", (QuickTestThrottle throttle) =>
{
    var status = throttle.GetStatus();
    return Results.Ok(new
    {
        available = status.Allowed,
        retry_after_seconds = status.RetryAfterSeconds
    });
}).WithName("GetQuickTestStatus");

app.MapGet("/api/runs", async (
    HttpRequest request,
    IBlackboxRunManager runs,
    CancellationToken cancellationToken) =>
{
    if (!BlackboxHistoryQueryParser.TryParse(request.Query, out var query, out var error))
    {
        return Results.BadRequest(new
        {
            code = "INVALID_HISTORY_QUERY",
            error = "INVALID_HISTORY_QUERY",
            message = error
        });
    }

    return Results.Ok(await runs.ListAsync(query, cancellationToken).ConfigureAwait(false));
});

app.MapPost("/api/acceptance-batches", async (
    AcceptanceBatchCreateRequest request,
    IAcceptanceBatchService batchService,
    CancellationToken cancellationToken) =>
{
    var result = await batchService.CreateAsync(request, cancellationToken).ConfigureAwait(false);
    return result.Succeeded
        ? Results.Created($"/api/acceptance-batches/{result.Batch!.BatchId}", result.Batch)
        : Results.BadRequest(new
        {
            code = result.ErrorCode,
            error = result.ErrorCode,
            message = result.ErrorMessage
        });
}).WithName("CreateAcceptanceBatch");

app.MapGet("/api/acceptance-batches", async (
    IAcceptanceBatchService batchService,
    CancellationToken cancellationToken) =>
    Results.Ok(new
    {
        batches = await batchService.ListAsync(cancellationToken).ConfigureAwait(false)
    }));

app.MapGet("/api/acceptance-batches/{batchId}", async (
    string batchId,
    IAcceptanceBatchService batchService,
    CancellationToken cancellationToken) =>
{
    var batch = await batchService.GetAsync(batchId, cancellationToken).ConfigureAwait(false);
    return batch is null
        ? Results.NotFound(new
        {
            code = "ACCEPTANCE_BATCH_NOT_FOUND",
            error = "ACCEPTANCE_BATCH_NOT_FOUND",
            message = "找不到指定验收批次。"
        })
        : Results.Ok(batch);
});

app.MapPut("/api/acceptance-batches/{batchId}/tracks/{trackId}", async (
    string batchId,
    string trackId,
    AcceptanceTrackUpdateRequest request,
    IAcceptanceBatchService batchService,
    CancellationToken cancellationToken) =>
{
    var result = await batchService.UpdateTrackAsync(
        batchId,
        trackId,
        request,
        cancellationToken).ConfigureAwait(false);
    if (result.Succeeded) return Results.Ok(result.Batch);

    var error = new
    {
        code = result.ErrorCode,
        error = result.ErrorCode,
        message = result.ErrorMessage
    };
    return result.ErrorCode switch
    {
        "ACCEPTANCE_BATCH_NOT_FOUND" or
        "ACCEPTANCE_TRACK_NOT_FOUND" or
        "ACCEPTANCE_RUN_NOT_FOUND" => Results.NotFound(error),
        "ACCEPTANCE_RUN_NOT_TERMINAL" or
        "ACCEPTANCE_BATCH_READ_ONLY" => Results.Conflict(error),
        _ => Results.BadRequest(error)
    };
}).WithName("UpdateAcceptanceBatchTrack");

app.MapGet("/api/schedules", async (IBlackboxScheduleService scheduleService, CancellationToken cancellationToken) =>
    Results.Ok(new
    {
        schedules = await scheduleService.ListAsync(cancellationToken).ConfigureAwait(false)
    }));

app.MapPut("/api/schedules/{scheduleId}", async (
    string scheduleId,
    BlackboxScheduleUpdateRequest request,
    IBlackboxScheduleService scheduleService,
    CancellationToken cancellationToken) =>
{
    var updated = await scheduleService.UpdateAsync(scheduleId, request, cancellationToken).ConfigureAwait(false);
    if (updated.Updated)
        return Results.Ok(new { schedule = updated.Schedule });

    var error = new
    {
        code = updated.ErrorCode ?? "SCHEDULE_UPDATE_FAILED",
        error = updated.ErrorCode ?? "SCHEDULE_UPDATE_FAILED",
        message = updated.ErrorMessage ?? "无法更新固定计划。"
    };
    return updated.ErrorCode switch
    {
        "SCHEDULE_NOT_FOUND" => Results.NotFound(error),
        "SCHEDULE_RUN_ACTIVE" or
        "SCHEDULE_LEGACY_READ_ONLY" => Results.Conflict(error),
        _ => Results.BadRequest(error)
    };
}).WithName("UpdateBlackboxSchedule");

app.MapDelete("/api/schedules/{scheduleId}/authorization", async (
    string scheduleId,
    IBlackboxScheduleService scheduleService,
    CancellationToken cancellationToken) =>
{
    var result = await scheduleService.RevokeAuthorizationAsync(scheduleId, cancellationToken).ConfigureAwait(false);
    if (result.Updated) return Results.Ok(new { schedule = result.Schedule });
    var error = new { code = result.ErrorCode, error = result.ErrorCode, message = result.ErrorMessage };
    return result.ErrorCode switch
    {
        "SCHEDULE_NOT_FOUND" => Results.NotFound(error),
        "SCHEDULE_LEGACY_READ_ONLY" => Results.Conflict(error),
        _ => Results.BadRequest(error)
    };
}).WithName("RevokeBlackboxScheduleAuthorization");

app.MapPost("/api/schedules/{scheduleId}/resume", async (
    string scheduleId,
    IBlackboxScheduleService scheduleService,
    CancellationToken cancellationToken) =>
{
    var result = await scheduleService.ResumeAsync(scheduleId, cancellationToken).ConfigureAwait(false);
    if (result.Updated) return Results.Ok(new { schedule = result.Schedule });
    var error = new { code = result.ErrorCode, error = result.ErrorCode, message = result.ErrorMessage };
    return result.ErrorCode switch
    {
        "SCHEDULE_NOT_FOUND" => Results.NotFound(error),
        "SCHEDULE_RUN_ACTIVE" or "SCHEDULE_LEGACY_READ_ONLY" or "SCHEDULE_TERMINAL_EVIDENCE_REQUIRED" => Results.Conflict(error),
        _ => Results.BadRequest(error)
    };
}).WithName("ResumeBlackboxSchedule");

app.MapGet("/api/schedules/{scheduleId}/occurrences", async (
    string scheduleId,
    int? limit,
    IBlackboxScheduleService scheduleService,
    CancellationToken cancellationToken) =>
{
    if (!string.Equals(scheduleId, BlackboxScheduleConstants.ScheduleId, StringComparison.OrdinalIgnoreCase))
        return Results.NotFound(new { code = "SCHEDULE_NOT_FOUND", error = "SCHEDULE_NOT_FOUND", message = "找不到指定固定计划。" });
    if (limit is < 1 or > 100)
        return Results.BadRequest(new { code = "SCHEDULE_OCCURRENCE_LIMIT_INVALID", error = "SCHEDULE_OCCURRENCE_LIMIT_INVALID", message = "limit 必须在 1～100 之间。" });
    var occurrences = await scheduleService.GetOccurrencesAsync(scheduleId, limit ?? 20, cancellationToken).ConfigureAwait(false);
    return Results.Ok(new { occurrences });
}).WithName("ListBlackboxScheduleOccurrences");

app.MapGet("/api/runs/{runId}", async (
    string runId,
    IBlackboxRunManager runs,
    CancellationToken cancellationToken) =>
{
    var run = await runs.GetAsync(runId, cancellationToken).ConfigureAwait(false);
    return run is null
        ? Results.NotFound(new { code = "RUN_NOT_FOUND", error = "RUN_NOT_FOUND", message = "找不到指定运行。" })
        : Results.Ok(run);
});

app.MapPost("/api/runs/{runId}/cancel", async (
    string runId,
    IBlackboxRunManager runs,
    CancellationToken cancellationToken) =>
{
    var result = await runs.CancelAsync(runId, cancellationToken).ConfigureAwait(false);
    if (!result.Found)
        return Results.NotFound(new { code = "RUN_NOT_FOUND", error = "RUN_NOT_FOUND", message = "找不到指定运行。" });
    return Results.Ok(new
    {
        run_id = runId,
        accepted = result.Accepted,
        state = result.Run?.State.ToString(),
        run = result.Run
    });
});

app.MapApiContractEndpoints();

// Keep unknown API paths machine-readable and fail-closed.  Without an
// explicit fallback ASP.NET may emit an empty 404 (or let the SPA shell win
// if static-file fallback changes), which violates the public P0-05 contract.
app.MapFallback("/api/{*path}", () =>
    Results.Json(new
    {
        code = "api_not_found",
        error = "api_not_found",
        message = "找不到指定 API。"
    }, statusCode: StatusCodes.Status404NotFound));

await app.RunAsync();
}

public partial class Program { }
