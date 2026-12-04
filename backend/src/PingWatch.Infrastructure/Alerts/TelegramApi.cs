using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using PingWatch.Application.Alerts;
using PingWatch.Domain;
using PingWatch.Infrastructure.Checks;

namespace PingWatch.Infrastructure.Alerts;

/// <summary>
/// The two Bot API calls we use. The bot's token is part of every address, so these requests are never
/// logged, and nothing here puts an address or an answer from Telegram into an error message.
/// </summary>
internal sealed class TelegramApi(IHttpClientFactory clients, TelegramOptions options) : ITelegramApi
{
    /// <summary>A client whose timeout is longer than a long poll.</summary>
    public const string PollClientName = "telegram-poll";

    public static readonly TimeSpan PollTimeout = TimeSpan.FromSeconds(40);

    private const int MaxMessageLength = 4096;
    private const long MaxAnswerBytes = 1_000_000;

    public Task SendMessageAsync(long chatId, string text, CancellationToken cancellationToken) =>
        CallAsync(
            AlertHttp.ClientName,
            "sendMessage",
            new
            {
                chat_id = chatId,
                // Plain text: with no parse mode, a monitor's name can't turn into formatting or a link.
                text = text.Length <= MaxMessageLength ? text : text[..(MaxMessageLength - 1)] + "…",
                link_preview_options = new { is_disabled = true },
            },
            cancellationToken);

    public async Task<TelegramUpdates> GetUpdatesAsync(
        long offset, int timeoutSec, CancellationToken cancellationToken)
    {
        var answer = await CallAsync(
            PollClientName,
            "getUpdates",
            new { offset, timeout = timeoutSec, limit = 50, allowed_updates = new[] { "message" } },
            cancellationToken);

        try
        {
            return TelegramUpdateReader.Read(answer, options.BotUsername!);
        }
        catch (JsonException exception)
        {
            throw new AlertSendException("Telegram's answer could not be read.", exception);
        }
    }

    private async Task<string> CallAsync(
        string clientName, string method, object body, CancellationToken cancellationToken)
    {
        if (!options.IsConfigured)
        {
            throw new AlertSendException("Telegram isn't set up on this server.");
        }

        using var client = clients.CreateClient(clientName);
        using var request = new HttpRequestMessage(
            HttpMethod.Post, $"{options.ApiBase.TrimEnd('/')}/bot{options.BotToken}/{method}")
        {
            Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(body)),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        request.Headers.UserAgent.ParseAdd("PingWatch/1.0");

        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            await response.Content.LoadIntoBufferAsync(MaxAnswerBytes, cancellationToken);
            var answer = await response.Content.ReadAsStringAsync(cancellationToken);

            return response.IsSuccessStatusCode
                ? answer
                : throw new AlertSendException(Describe(response.StatusCode, answer));
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AlertSendException("Telegram did not answer in time.", exception);
        }
        catch (HttpRequestException exception)
        {
            // Its message is chosen by CheckFailures, and holds no address.
            throw new AlertSendException(CheckFailures.Describe(exception), exception);
        }
    }

    /// <summary>What went wrong, in words that are safe to show and tell the user what to do.</summary>
    internal static string Describe(HttpStatusCode status, string answer)
    {
        var description = Description(answer);

        return (int)status switch
        {
            401 => "Telegram rejected the PingWatch bot's credentials. Please let us know.",
            403 => "Telegram won't let the bot write to this chat. It may have been blocked or removed. "
                + "Connect the channel again.",
            400 when description.Contains("chat not found", StringComparison.OrdinalIgnoreCase) =>
                "Telegram can't find this chat. Connect the channel again.",
            400 when description.Contains("upgraded to a supergroup", StringComparison.OrdinalIgnoreCase) =>
                "Telegram turned this group into a supergroup, which gives it a new id. Connect the channel again.",
            409 => "Another program is already reading this bot's messages.",
            429 => "Telegram asked us to slow down. We'll try again.",
            _ => $"Telegram answered HTTP {(int)status}.",
        };
    }

    private static string Description(string answer)
    {
        try
        {
            using var document = JsonDocument.Parse(answer);

            return document.RootElement.TryGetProperty("description", out var text)
                && text.ValueKind == JsonValueKind.String
                    ? text.GetString() ?? ""
                    : "";
        }
        catch (JsonException)
        {
            return "";
        }
    }
}

internal sealed class TelegramAlertSender(ITelegramApi telegram) : IAlertSender
{
    public AlertChannelType Type => AlertChannelType.Telegram;

    public Task SendAsync(ChannelConfig config, AlertMessage message, CancellationToken cancellationToken) =>
        telegram.SendMessageAsync(
            config.ChatId ?? throw new AlertSendException("This channel isn't connected to a Telegram chat yet."),
            ChatPayload.Text(message),
            cancellationToken);
}