namespace CFDServiceBlackbox.Observability;

public static class OperationalEventIds
{
    public static readonly EventId RequestStarted = new(1001, nameof(RequestStarted));
    public static readonly EventId RequestCompleted = new(1002, nameof(RequestCompleted));
    public static readonly EventId WriteCapabilityRejected = new(1101, nameof(WriteCapabilityRejected));
    public static readonly EventId RuntimeRootAlreadyOwned = new(1201, nameof(RuntimeRootAlreadyOwned));
    public static readonly EventId ScheduleTickFailed = new(1301, nameof(ScheduleTickFailed));
    public static readonly EventId HealthSourceUnavailable = new(1401, nameof(HealthSourceUnavailable));
    public static readonly EventId AvailabilityProbeFailed = new(1402, nameof(AvailabilityProbeFailed));
    public static readonly EventId RunStarted = new(2001, nameof(RunStarted));
    public static readonly EventId RunCompleted = new(2002, nameof(RunCompleted));
    public static readonly EventId RunFailed = new(2003, nameof(RunFailed));
    public static readonly EventId StepCompleted = new(2101, nameof(StepCompleted));
}
