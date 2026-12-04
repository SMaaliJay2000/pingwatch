using Microsoft.Extensions.Logging;
using PingWatch.Application.Checks;
using PingWatch.Domain;

namespace PingWatch.Infrastructure.Checks;

// Alerts don't come from here: they are queued in the transaction that records the change.
// This only logs what happened, after the commit.
internal sealed class LoggingEventPublisher(ILogger<LoggingEventPublisher> logger) : IDomainEventPublisher
{
    public ValueTask PublishAsync(IDomainEvent domainEvent, CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "{Event} for monitor {MonitorId}", domainEvent.GetType().Name, domainEvent.MonitorId);

        return ValueTask.CompletedTask;
    }
}
