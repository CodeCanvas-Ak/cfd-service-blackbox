using System.Text.Json;
using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Execution;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Storage;
using CFDServiceBlackbox.Transport;
using Microsoft.Extensions.FileProviders;

var launchDirectory = Directory.GetCurrentDirectory();
var webRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot");
var options = BlackboxOptions.Load(launchDirectory);
options.RuntimeRoot = BlackboxOptions.ResolveRuntimeRoot(launchDirectory, options.RuntimeRoot);

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = launchDirectory,
    WebRootPath = webRootPath
});
builder.WebHost.UseUrls(options.ServerUrl);
builder.Services.AddSingleton(options);
builder.Services.AddSingleton<IBlackboxEvidenceStore>(sp =>
    new BlackboxEvidenceStore(launchDirectory, options.RuntimeRoot));
builder.Services.AddSingleton<HttpClient>(_ =>
{
    var handler = new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false
    };
    return new HttpClient(handler, disposeHandler: true);
});
builder.Services.AddSingleton<IBlackboxTransport>(sp =>
    new HttpBlackboxTransport(options, sp.GetRequiredService<HttpClient>()));
builder.Services.AddSingleton<BlackboxScenarioExecutor>();
builder.Services.AddSingleton<IBlackboxRunManager, BlackboxRunManager>();

var app = builder.Build();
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
        expected_stable_version = cfg.ExpectedStableVersion,
        allow_executor_observation = cfg.AllowExecutorObservation,
        allow_command_tests = cfg.AllowCommandTests,
        allow_ai_tests = cfg.AllowAiTests,
        allow_browser_tests = cfg.AllowBrowserTests,
        test_conversation_id_configured = !string.IsNullOrWhiteSpace(cfg.TestConversationId)
    }));

app.MapGet("/api/scenarios", (IBlackboxRunManager runs, BlackboxOptions cfg) =>
    Results.Ok(runs.Scenarios.Select(scenario => new
    {
        id = scenario.Id,
        title = scenario.Title,
        @short = scenario.Short,
        description = scenario.Description,
        detail = scenario.Detail,
        case_ids = scenario.CaseIds,
        risk = scenario.Risk,
        enabled = string.Equals(scenario.Id, BlackboxScenarioIds.ReadOnly, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(scenario.Id, BlackboxScenarioIds.ExecutorReadOnly, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(scenario.Id, BlackboxScenarioIds.CommandE2E, StringComparison.OrdinalIgnoreCase)
            ? cfg.HasReadOnlyAccess
            : string.Equals(scenario.Id, BlackboxScenarioIds.AiReadOnly, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(scenario.Id, BlackboxScenarioIds.ConversationReadOnly, StringComparison.OrdinalIgnoreCase)
                ? cfg.AiBlockedReason is null
                : string.Equals(scenario.Id, BlackboxScenarioIds.BrowserReadOnly, StringComparison.OrdinalIgnoreCase)
                    ? cfg.BrowserBlockedReason is null
            : cfg.HasFoundationAccess,
        blocked_reason = string.Equals(scenario.Id, BlackboxScenarioIds.ReadOnly, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(scenario.Id, BlackboxScenarioIds.ExecutorReadOnly, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(scenario.Id, BlackboxScenarioIds.CommandE2E, StringComparison.OrdinalIgnoreCase)
            ? cfg.ReadOnlyBlockedReason
            : string.Equals(scenario.Id, BlackboxScenarioIds.AiReadOnly, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(scenario.Id, BlackboxScenarioIds.ConversationReadOnly, StringComparison.OrdinalIgnoreCase)
                ? cfg.AiBlockedReason
                : string.Equals(scenario.Id, BlackboxScenarioIds.BrowserReadOnly, StringComparison.OrdinalIgnoreCase)
                    ? cfg.BrowserBlockedReason
                    : cfg.FoundationBlockedReason
    })));

app.MapPost("/api/runs", async (
    BlackboxRunRequest request,
    IBlackboxRunManager runs,
    CancellationToken cancellationToken) =>
{
    var started = await runs.StartAsync(request.ScenarioId, cancellationToken).ConfigureAwait(false);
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

app.MapGet("/api/runs", async (IBlackboxRunManager runs, CancellationToken cancellationToken) =>
    Results.Ok(await runs.ListAsync(cancellationToken).ConfigureAwait(false)));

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

await app.RunAsync();

public partial class Program { }
