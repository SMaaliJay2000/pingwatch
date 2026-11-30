using PingWatch.Application.Alerts;
using PingWatch.Domain;

namespace PingWatch.Worker;

/// <summary>Sends queued alerts and queues the hourly reminders.</summary>
internal sealed class AlertDispatcherService(
    IServiceScopeFactory scopes, TimeProvider time, ILogger<AlertDispatcherService> logger) : BackgroundService
{
    private const int MaxSending = 50;

    // One account's slow or dead endpoints can hold only these many of the slots above.
    private const int MaxSendingPerAccount = 5;

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ReminderCheckInterval = TimeSpan.FromSeconds(30);

    // Far longer than a send can take. If a worker dies mid-send, another retries after this.
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var sending = new HashSet<Task>();
        var nextReminderCheck = DateTimeOffset.MinValue;

        while (!stoppingToken.IsCancellationRequested)
        {
            if (time.GetUtcNow() >= nextReminderCheck)
            {
                nextReminderCheck = time.GetUtcNow() + ReminderCheckInterval;
                await LogFailureAsync(
                    () => InScopeAsync<AlertPlanner>(planner => planner.QueueRemindersAsync(stoppingToken)),
                    "Queuing reminders failed",
                    stoppingToken);
            }

            await LogFailureAsync(
                async () =>
                {
                    foreach (var delivery in await ClaimAsync(MaxSending - sending.Count, stoppingToken))
                    {
                        sending.Add(SendAsync(delivery, stoppingToken));
                    }
                },
                "Claiming alerts failed",
                stoppingToken);

            // Wakes at the next poll, or sooner when a finished send frees a slot.
            await Task.WhenAny([.. sending, Task.Delay(PollInterval, time, stoppingToken)]);
            sending.RemoveWhere(task => task.IsCompleted);
        }

        await Task.WhenAll(sending);
    }

    private async Task<IReadOnlyList<AlertDelivery>> ClaimAsync(int room, CancellationToken cancellationToken)
    {
        if (room <= 0)
        {
            return [];
        }

        await using var scope = scopes.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IAlertStore>();

        return await store.ClaimDueAsync(room, MaxSendingPerAccount, time.GetUtcNow(), Lease, cancellationToken);
    }

    private Task SendAsync(AlertDelivery delivery, CancellationToken cancellationToken) => LogFailureAsync(
        () => InScopeAsync<AlertDeliveryProcessor>(
            processor => processor.DeliverAsync(delivery, cancellationToken)),
        $"Alert delivery {delivery.Id} could not be processed",
        cancellationToken);

    private async Task InScopeAsync<TService>(Func<TService, Task> action) where TService : notnull
    {
        // A scope each: concurrent work must not share a DbContext.
        await using var scope = scopes.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<TService>());
    }

    // A database blip must not stop the dispatcher. Whatever it interrupts is tried again.
    private async Task LogFailureAsync(Func<Task> action, string failure, CancellationToken cancellationToken)
    {
        try
        {
            await action();
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "{Failure}", failure);
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }
}