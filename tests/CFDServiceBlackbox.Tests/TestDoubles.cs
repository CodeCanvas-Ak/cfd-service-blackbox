using System.Net;
using System.Net.Http.Headers;
using System.Text;
using CFDServiceBlackbox.Observability;

namespace CFDServiceBlackbox.Tests;

internal static class TestExecutors
{
    private static readonly IAuthenticatedMonitorStatusReader AuthenticatedMonitor =
        new FixedAuthenticatedMonitorStatusReader();

    public static BlackboxScenarioExecutor CreateAuthenticated(
        BlackboxOptions options,
        IBlackboxEvidenceStore evidence,
        IBlackboxTransport transport) =>
        new(options, evidence, transport, authenticatedMonitor: AuthenticatedMonitor);

    private sealed class FixedAuthenticatedMonitorStatusReader : IAuthenticatedMonitorStatusReader
    {
        private static readonly AuthenticatedMonitorStatus Status = new()
        {
            Result = AuthenticatedMonitorResultNames.Pass,
            TargetAccessed = true,
            ProfileConfigured = true,
            SessionState = AuthenticatedMonitorSessionStates.Authenticated,
            Identity = new AuthenticatedMonitorIdentity
            {
                Authenticated = true,
                AccountPresent = true,
                DevicePresent = true
            }
        };

        public Task<AuthenticatedMonitorStatus> ReadAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Status);
        }
    }
}

internal sealed class RecordingHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _responseFactory;
    public List<HttpRequestMessage> Requests { get; } = [];

    public RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory) =>
        _responseFactory = responseFactory;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(_responseFactory(request));
    }
}

internal sealed class UnknownLengthContent : HttpContent
{
    private readonly byte[] _bytes;

    public UnknownLengthContent(int size) => _bytes = new byte[size];

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        stream.WriteAsync(_bytes).AsTask();

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }
}

internal sealed class FakeBlackboxTransport : IBlackboxTransport
{
    private readonly Func<BlackboxRequest, BlackboxResponse> _factory;
    public List<BlackboxRequest> Requests { get; } = [];

    public FakeBlackboxTransport(Func<BlackboxRequest, BlackboxResponse> factory) =>
        _factory = factory;

    public Task<BlackboxResponse> SendAsync(BlackboxRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Requests.Add(request);
        return Task.FromResult(_factory(request));
    }
}

internal sealed class AsyncFakeBlackboxTransport : IBlackboxTransport
{
    private readonly Func<BlackboxRequest, CancellationToken, Task<BlackboxResponse>> _factory;
    private readonly object _gate = new();
    public List<BlackboxRequest> Requests { get; } = [];

    public AsyncFakeBlackboxTransport(Func<BlackboxRequest, CancellationToken, Task<BlackboxResponse>> factory) =>
        _factory = factory;

    public Task<BlackboxResponse> SendAsync(BlackboxRequest request, CancellationToken cancellationToken = default)
    {
        lock (_gate) Requests.Add(request);
        return _factory(request, cancellationToken);
    }
}

internal sealed class ConcurrentFakeBlackboxTransport : IBlackboxConcurrentTransport
{
    private readonly Func<BlackboxRequest, BlackboxResponse> _singleFactory;
    private readonly Func<IReadOnlyList<BlackboxRequest>, IReadOnlyList<BlackboxResponse>> _concurrentFactory;
    public List<BlackboxRequest> Requests { get; } = [];
    public int ConcurrentCalls { get; private set; }

    public ConcurrentFakeBlackboxTransport(
        Func<BlackboxRequest, BlackboxResponse> singleFactory,
        Func<IReadOnlyList<BlackboxRequest>, IReadOnlyList<BlackboxResponse>> concurrentFactory)
    {
        _singleFactory = singleFactory;
        _concurrentFactory = concurrentFactory;
    }

    public Task<BlackboxResponse> SendAsync(BlackboxRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Requests.Add(request);
        return Task.FromResult(_singleFactory(request));
    }

    public Task<IReadOnlyList<BlackboxResponse>> SendConcurrentAsync(
        IReadOnlyList<BlackboxRequest> requests,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ConcurrentCalls++;
        Requests.AddRange(requests);
        return Task.FromResult(_concurrentFactory(requests));
    }
}

internal static class TestResponses
{
    public static BlackboxResponse Json(int status, string body) =>
        new(true, status, "application/json", Encoding.UTF8.GetByteCount(body), body);

    public static BlackboxResponse Html(int status, string body = "<html><body>Copilot</body></html>") =>
        new(true, status, "text/html", Encoding.UTF8.GetByteCount(body), body);

    public static BlackboxResponse Installer(int status = 200, long bytes = 1234) =>
        new(
            true,
            status,
            "application/octet-stream",
            bytes,
            string.Empty,
            ContentDispositionAttachment: true,
            ContentDispositionFileName: "CopilotForDesign-ProductionNext-Setup.exe",
            HasNoSniff: true,
            HasNoReferrer: true,
            HasImmutableCache: true);

    public static BlackboxResponse Timeout() =>
        new(false, null, null, 0, string.Empty, "TARGET_TIMEOUT", "OperationCanceledException");
}

internal static class TestWait
{
    public static async Task<BlackboxRunResult> UntilTerminalAsync(
        IBlackboxRunManager manager,
        string runId,
        TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (DateTime.UtcNow < deadline)
        {
            var run = await manager.GetAsync(runId);
            if (run is not null && run.State.IsTerminal())
                return run;
            await Task.Delay(20);
        }
        throw new TimeoutException("Run did not reach a terminal state.");
    }
}
