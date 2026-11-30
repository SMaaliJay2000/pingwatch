namespace PingWatch.Application.Checks;

/// <summary>Runs one claimed job and records what happened.</summary>
public sealed class CheckExecutor(
    IEnumerable<ICheckRunner> runners, CheckResultProcessor processor, ICheckStore store, TimeProvider time)
{
    public const int MinDeferralSec = 30;
    public const int MaxDeferralSec = 90;

    public async Task ExecuteAsync(CheckJob job, CancellationToken cancellationToken)
    {
        var runner = runners.Single(r => r.Type == job.Type);

        CheckRunResult result;
        try
        {
            result = await runner.RunAsync(job, cancellationToken);
        }
        catch (TargetBusyException)
        {
            // Nothing was learned about the target, so record nothing: a skipped check is not downtime.
            // Fairness comes from the scheduler, which spaces monitors to fit the host cap. This only
            // covers what it can't foresee, such as bursts, redirects and many hosts on one address.
            var delay = TimeSpan.FromSeconds(Random.Shared.Next(MinDeferralSec, MaxDeferralSec + 1));
            await store.DeferAsync(job.MonitorId, time.GetUtcNow() + delay, cancellationToken);
            return;
        }

        await processor.ProcessAsync(job, result, cancellationToken);
    }
}