using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using PingWatch.Domain;

namespace PingWatch.Application.Alerts;

/// <summary>
/// The one PingWatch bot that every account's Telegram channels use. Without both values the
/// option is off: it isn't offered, and the worker doesn't listen for people pressing Start.
/// </summary>
public sealed class TelegramOptions
{
    public const string Section = "Telegram";

    /// <summary>From @BotFather. A secret: it is never logged or sent to the web app.</summary>
    public string? BotToken { get; init; }

    /// <summary>The bot's @name without the @, used to build the link people open.</summary>
    public string? BotUsername { get; init; }

    /// <summary>Only changed by tests, which talk to a stand-in server.</summary>
    public string ApiBase { get; init; } = "https://api.telegram.org";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(BotToken) && !string.IsNullOrWhiteSpace(BotUsername);
}

/// <summary>Someone pressed Start in a chat with the bot, with the code from the link they opened.</summary>
public sealed record TelegramStart(long ChatId, string ChatName, string? Payload);

/// <param name="NextOffset">Where to continue from, once these have been handled. Null when there were none.</param>
public sealed record TelegramUpdates(long? NextOffset, IReadOnlyList<TelegramStart> Starts);

public interface ITelegramApi
{
    /// <exception cref="AlertSendException">Not delivered. The message is safe to show.</exception>
    Task SendMessageAsync(long chatId, string text, CancellationToken cancellationToken);

    /// <summary>Waits up to <paramref name="timeoutSec"/> for people to write to the bot.</summary>
    /// <exception cref="AlertSendException">Telegram could not be reached or refused.</exception>
    Task<TelegramUpdates> GetUpdatesAsync(long offset, int timeoutSec, CancellationToken cancellationToken);
}

/// <summary>The code in the link that connects a chat to a channel.</summary>
public static class TelegramLink
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    // The channel id as 32 hex digits, an underscore, and 16 characters. Telegram allows 64.
    private const int IdLength = 32;
    private const int SecretLength = 16;

    public static string NewSecret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(12))
        .Replace('+', '-').Replace('/', '_');

    public static string Payload(Guid channelId, string secret) => $"{channelId:N}_{secret}";

    /// <summary>The ids and code in what came after /start, or null if it isn't one of ours.</summary>
    public static (Guid ChannelId, string Secret)? Parse(string? payload)
    {
        if (payload is not { Length: IdLength + 1 + SecretLength } || payload[IdLength] != '_'
            || !Guid.TryParseExact(payload[..IdLength], "N", out var channelId)
            || !payload[(IdLength + 1)..].All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            return null;
        }

        return (channelId, payload[(IdLength + 1)..]);
    }

    /// <summary>Whether the code is the one the channel is waiting for, and still fresh.</summary>
    public static bool Matches(ChannelConfig config, string secret, DateTimeOffset now) =>
        config.LinkSecret is { } expected
        && config.LinkExpiresAt > now
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(secret));
}

/// <summary>Reads what Telegram's getUpdates answers with.</summary>
public static partial class TelegramUpdateReader
{
    private const int NameLength = 100;

    // "/start", "/start code" and, in a group, "/start@TheBot code".
    [GeneratedRegex(@"^/start(?:@(?<bot>[A-Za-z0-9_]+))?(?:\s+(?<payload>\S+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex StartCommand();

    /// <summary>Only the Start commands addressed to this bot are returned. Everything else is skipped.</summary>
    public static TelegramUpdates Read(string json, string botUsername)
    {
        using var document = JsonDocument.Parse(json);
        var starts = new List<TelegramStart>();
        long? last = null;

        if (document.RootElement.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.Array)
        {
            foreach (var update in result.EnumerateArray())
            {
                if (update.TryGetProperty("update_id", out var id) && id.TryGetInt64(out var updateId))
                {
                    last = Math.Max(last ?? updateId, updateId);
                }

                if (ReadStart(update, botUsername) is { } start)
                {
                    starts.Add(start);
                }
            }
        }

        return new TelegramUpdates(last + 1, starts);
    }

    private static TelegramStart? ReadStart(JsonElement update, string botUsername)
    {
        if (!update.TryGetProperty("message", out var message)
            || !message.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String
            || !message.TryGetProperty("chat", out var chat)
            || !chat.TryGetProperty("id", out var chatId) || !chatId.TryGetInt64(out var id)
            || StartCommand().Match(text.GetString()!.Trim()) is not { Success: true } match)
        {
            return null;
        }

        // In a group, a command can be meant for another bot.
        if (match.Groups["bot"] is { Success: true } bot
            && !bot.Value.Equals(botUsername, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return new TelegramStart(
            id, ChatName(chat), match.Groups["payload"] is { Success: true } payload ? payload.Value : null);
    }

    private static string ChatName(JsonElement chat)
    {
        string? Text(string name) => chat.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

        var name = chat.TryGetProperty("type", out var type) && type.GetString() == "private"
            ? string.Join(' ', new[] { Text("first_name"), Text("last_name") }.Where(part => !string.IsNullOrWhiteSpace(part)))
            : Text("title");

        name = new string([.. (name ?? "").Where(c => !char.IsControl(c))]).Trim();

        return name.Length == 0
            ? "Telegram chat"
            : name.Length <= NameLength ? name : name[..NameLength];
    }
}

/// <summary>
/// Connects a Telegram chat to a channel when its owner presses Start in the bot. It runs in the
/// worker, which has no signed-in user: the code in the link is the proof.
/// </summary>
public sealed class TelegramLinker(
    IChannelStore channels,
    IChannelProtector protector,
    ITelegramApi telegram,
    TimeProvider time,
    ILogger<TelegramLinker> logger)
{
    public const string HowToStart =
        "To connect this chat, open PingWatch, go to Alert channels, add a Telegram channel and press Connect.";

    public const string BadLink =
        "This link has expired or was already used. In PingWatch, choose Connect again to get a new one.";

    public const string Connected = "Connected. PingWatch will send alerts for your monitors to this chat.";

    public async Task HandleStartAsync(TelegramStart start, CancellationToken cancellationToken)
    {
        await ReplyAsync(start.ChatId, await LinkAsync(start, cancellationToken), cancellationToken);
    }

    private async Task<string> LinkAsync(TelegramStart start, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(start.Payload))
        {
            return HowToStart;
        }

        if (TelegramLink.Parse(start.Payload) is not { } link
            || await channels.FindForVerificationAsync(link.ChannelId, cancellationToken) is not
                { Type: AlertChannelType.Telegram } channel)
        {
            return BadLink;
        }

        var config = protector.Unprotect(channel.ConfigJson);

        // The same Start delivered twice, such as after a restart.
        if (config.ChatId == start.ChatId && config.LinkSecret is null)
        {
            return Connected;
        }

        if (!TelegramLink.Matches(config, link.Secret, time.GetUtcNow()))
        {
            return BadLink;
        }

        channel.ConfigJson = protector.Protect(config with
        {
            ChatId = start.ChatId,
            ChatName = start.ChatName,
            LinkSecret = null,
            LinkExpiresAt = null,
        });
        channel.IsVerified = true;
        await channels.SaveAsync(cancellationToken);

        return Connected;
    }

    // Best effort: the chat is linked whether or not the reply gets through.
    private async Task ReplyAsync(long chatId, string text, CancellationToken cancellationToken)
    {
        try
        {
            await telegram.SendMessageAsync(chatId, text, cancellationToken);
        }
        catch (AlertSendException exception)
        {
            logger.LogWarning("Could not answer a Telegram chat: {Reason}", exception.Message);
        }
    }
}