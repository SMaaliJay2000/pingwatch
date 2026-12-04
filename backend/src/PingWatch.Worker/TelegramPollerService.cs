using PingWatch.Application.Alerts;

namespace PingWatch.Worker;

/// <summary>
/// Listens for people pressing Start in the bot, and links their chat to the channel in the code.
/// Only one process may read a bot's messages at a time, so only one worker should run.
/// </summary>
internal sealed class TelegramPollerService(
    IServiceScopeFactory scopes,
    ITelegramApi telegram,
    TelegramOptions options,
    TimeProvider time,
    ILogger<TelegramPollerService> logger) : BackgroundService
{
    // Telegram answers sooner if someone writes. The HTTP timeout is longer than this.
    private const int WaitSec = 25;

    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.IsConfigured)
        {
            logger.LogInformation("Telegram isn't set up, so chats can't be linked to channels");
            return;
        }

        long offset = 0;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var updates = await telegram.GetUpdatesAsync(offset, WaitSec, stoppingToken);

                foreach (var start in updates.Starts)
                {
                    await HandleAsync(start, stoppingToken);
                }

                // After handling them all: until then Telegram sends them again.
                offset = updates.NextOffset ?? offset;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Shutting down.
            }
            catch (Exception exception)
            {
                // Only our own wording for a Telegram failure: anything else could hold the bot's token.
                logger.LogWarning(
                    "Reading Telegram messages failed: {Reason}",
                    exception is AlertSendException ? exception.Message : exception.GetType().Name);

                await DelayAsync(stoppingToken);
            }
        }
    }

    // One bad Start must not stop the others, or be handled over and over.
    private async Task HandleAsync(TelegramStart start, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<TelegramLinker>().HandleStartAsync(start, stoppingToken);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogError(exception, "A Telegram chat could not be linked");
        }
    }

    private async Task DelayAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(RetryAfterFailure, time, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }
}