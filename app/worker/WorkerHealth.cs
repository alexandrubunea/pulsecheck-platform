using Microsoft.Extensions.Diagnostics.HealthChecks;

public sealed class WorkerHealthState
{
    public volatile bool ColdStartCompleted;
    public volatile bool LastTickSucceeded = true;
}

public sealed class WorkerReadyHealthCheck : IHealthCheck
{
    private readonly WorkerHealthState _state;

    public WorkerReadyHealthCheck(WorkerHealthState state) => _state = state;

    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (!_state.ColdStartCompleted)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy("ColdStart has not completed yet."));
        }

        if (!_state.LastTickSucceeded)
        {
            return Task.FromResult(HealthCheckResult.Degraded("Last worker tick encountered errors."));
        }

        return Task.FromResult(HealthCheckResult.Healthy());
    }
}