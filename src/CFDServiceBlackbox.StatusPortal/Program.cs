using System.Text.Json.Serialization;
using CFDServiceBlackbox.StatusPortal;

var launchDirectory = Directory.GetCurrentDirectory();
var webRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot");
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = launchDirectory,
    WebRootPath = webRootPath
});

builder.WebHost.UseUrls("http://127.0.0.1:43121");
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpClient<IRunnerSnapshotSource, RunnerSnapshotSource>(client =>
    {
        client.BaseAddress = new Uri("http://127.0.0.1:43120", UriKind.Absolute);
        client.Timeout = TimeSpan.FromSeconds(10);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CFDServiceBlackbox-StatusPortal/1.0");
    })
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false
    });
builder.Services.AddHttpClient<QuickTestProxy>(client =>
    {
        client.BaseAddress = new Uri("http://127.0.0.1:43120", UriKind.Absolute);
        client.Timeout = TimeSpan.FromSeconds(10);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CFDServiceBlackbox-StatusPortal/1.0");
    })
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = true,
        UseProxy = false
    });
builder.Services.AddSingleton<StatusSnapshotAggregator>();
builder.Services.AddSingleton<StatusPortalSnapshotService>();

var app = builder.Build();

app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    context.Response.ContentType = "application/json; charset=utf-8";
    await context.Response.WriteAsJsonAsync(new PublicApiError(
        "STATUS_PORTAL_ERROR",
        "状态门户暂时无法处理请求。"));
}));

app.Use(async (context, next) =>
{
    context.Response.Headers.CacheControl = "no-store";
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";

    var isQuickTestWrite = HttpMethods.IsPost(context.Request.Method) && context.Request.Path.Equals("/api/quick-test");
    var isQuickTestRead = HttpMethods.IsGet(context.Request.Method) &&
        (context.Request.Path.Equals("/api/quick-test/status") || context.Request.Path.StartsWithSegments("/api/runs"));
    if (!isQuickTestWrite && !isQuickTestRead && (HttpMethods.IsPost(context.Request.Method) ||
        HttpMethods.IsPut(context.Request.Method) ||
        HttpMethods.IsPatch(context.Request.Method) ||
        HttpMethods.IsDelete(context.Request.Method)))
    {
        context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
        context.Response.Headers.Allow = "GET, HEAD, OPTIONS";
        await context.Response.WriteAsJsonAsync(new PublicApiError("METHOD_NOT_ALLOWED", "当前门户仅允许登记的一键测试写入，其余接口保持只读。"));
        return;
    }

    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/v1/status-overview", async (
    StatusPortalSnapshotService snapshots,
    CancellationToken cancellationToken) =>
    Results.Ok(await snapshots.GetAsync(cancellationToken).ConfigureAwait(false)));
app.MapMethods("/api/v1/status-overview", ["HEAD"], () => Results.Ok());

app.MapGet("/api/quick-test/status", async (QuickTestProxy proxy, HttpResponse response, CancellationToken cancellationToken) =>
{
    var result = await proxy.GetStatusAsync(cancellationToken).ConfigureAwait(false);
    if (result.RetryAfter is not null) response.Headers.RetryAfter = result.RetryAfter;
    return Results.Json(result.Body, statusCode: (int)result.StatusCode);
});

app.MapPost("/api/quick-test", async (HttpRequest request, QuickTestProxy proxy, HttpResponse response, CancellationToken cancellationToken) =>
{
    if (request.ContentLength is > 0 ||
        request.Headers.TryGetValue("Transfer-Encoding", out var transferEncoding) &&
        transferEncoding.Any(value => value?.Contains("chunked", StringComparison.OrdinalIgnoreCase) == true))
        return Results.BadRequest(new PublicApiError("REQUEST_BODY_NOT_ALLOWED", "一键测试不接受请求体。"));
    var result = await proxy.StartAsync(cancellationToken).ConfigureAwait(false);
    if (result.RetryAfter is not null) response.Headers.RetryAfter = result.RetryAfter;
    return Results.Json(result.Body, statusCode: (int)result.StatusCode);
});

app.MapGet("/api/runs/{runId}", async (string runId, QuickTestProxy proxy, HttpResponse response, CancellationToken cancellationToken) =>
{
    var result = await proxy.GetRunAsync(runId, cancellationToken).ConfigureAwait(false);
    if (result.RetryAfter is not null) response.Headers.RetryAfter = result.RetryAfter;
    return Results.Json(result.Body, statusCode: (int)result.StatusCode);
});

app.MapGet("/api/v1/checks/{checkKey}", async (
    string checkKey,
    StatusPortalSnapshotService snapshots,
    CancellationToken cancellationToken) =>
{
    if (!PublicCheckCatalog.Contains(checkKey))
        return Results.NotFound(new PublicApiError("CHECK_NOT_FOUND", "找不到指定检查。"));

    var snapshot = await snapshots.GetAsync(cancellationToken).ConfigureAwait(false);
    var check = snapshot.Checks.First(item =>
        string.Equals(item.Key, checkKey, StringComparison.Ordinal));
    return Results.Ok(StatusCheckDetail.From(check));
});
app.MapMethods("/api/v1/checks/{checkKey}", ["HEAD"], (string checkKey) =>
    PublicCheckCatalog.Contains(checkKey)
        ? Results.Ok()
        : Results.NotFound(new PublicApiError("CHECK_NOT_FOUND", "找不到指定检查。")));

app.MapMethods("/api/v1/status-overview", ["OPTIONS"], (HttpResponse response) =>
{
    response.Headers.Allow = "GET, HEAD, OPTIONS";
    return Results.NoContent();
});
app.MapMethods("/api/v1/checks/{checkKey}", ["OPTIONS"], (string checkKey, HttpResponse response) =>
{
    if (!PublicCheckCatalog.Contains(checkKey))
        return Results.NotFound(new PublicApiError("CHECK_NOT_FOUND", "找不到指定检查。"));
    response.Headers.Allow = "GET, HEAD, OPTIONS";
    return Results.NoContent();
});

app.MapFallback("/api/{*path}", () =>
    Results.NotFound(new PublicApiError("API_NOT_FOUND", "找不到指定只读接口。")));

app.Run();

public partial class Program;
