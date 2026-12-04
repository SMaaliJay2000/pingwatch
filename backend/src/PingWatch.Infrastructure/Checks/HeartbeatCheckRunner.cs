using PingWatch.Application.Checks;
using PingWatch.Domain;

namespace PingWatch.Infrastructure.Checks;

// A heartbeat is claimed only when its ping is late, so there is nothing to go and look at.
internal sealed class HeartbeatCheckRunner : ICheckRunner
{
    public MonitorType Type => MonitorType.Heartbeat;

    public Task<CheckRunResult> RunAsync(CheckJob job, CancellationToken cancellationToken) =>
        Task.FromResult(CheckRunResult.Down(HeartbeatRules.MissedPing));
}