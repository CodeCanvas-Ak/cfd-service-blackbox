using CFDServiceBlackbox.Models;

namespace CFDServiceBlackbox.Observability;

public sealed record OperationalCounterSnapshot(
    long RequestCount,
    long RequestErrorCount,
    long RunStartedCount,
    long RunCompletedCount,
    long RunNonPassedCount,
    long RunErrorCount,
    long StepCompletedCount,
    long StepErrorCount,
    long OperationalErrorCount)
{
    public long ErrorCount => RequestErrorCount + RunErrorCount + StepErrorCount + OperationalErrorCount;
}

public sealed class OperationalMetrics
{
    private long _requestCount;
    private long _requestErrorCount;
    private long _runStartedCount;
    private long _runCompletedCount;
    private long _runNonPassedCount;
    private long _runErrorCount;
    private long _stepCompletedCount;
    private long _stepErrorCount;
    private long _operationalErrorCount;

    public OperationalCounterSnapshot Snapshot() => new(
        Interlocked.Read(ref _requestCount),
        Interlocked.Read(ref _requestErrorCount),
        Interlocked.Read(ref _runStartedCount),
        Interlocked.Read(ref _runCompletedCount),
        Interlocked.Read(ref _runNonPassedCount),
        Interlocked.Read(ref _runErrorCount),
        Interlocked.Read(ref _stepCompletedCount),
        Interlocked.Read(ref _stepErrorCount),
        Interlocked.Read(ref _operationalErrorCount));

    public OperationalCounterSnapshot RecordRequest(int statusCode)
    {
        Interlocked.Increment(ref _requestCount);
        if (statusCode >= StatusCodes.Status400BadRequest)
            Interlocked.Increment(ref _requestErrorCount);
        return Snapshot();
    }

    public void RecordRunStarted() => Interlocked.Increment(ref _runStartedCount);

    public void RecordRunCompleted(BlackboxRunState state)
    {
        Interlocked.Increment(ref _runCompletedCount);
        if (state != BlackboxRunState.PASSED)
            Interlocked.Increment(ref _runNonPassedCount);
        if (state == BlackboxRunState.ERROR)
            Interlocked.Increment(ref _runErrorCount);
    }

    public void RecordStepCompleted(BlackboxRunState state)
    {
        Interlocked.Increment(ref _stepCompletedCount);
        if (state == BlackboxRunState.ERROR)
            Interlocked.Increment(ref _stepErrorCount);
    }

    public void RecordOperationalError() => Interlocked.Increment(ref _operationalErrorCount);
}
