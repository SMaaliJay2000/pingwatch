using System.Collections.Concurrent;
using System.Net;
using System.Net.Mail;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using PingWatch.Application.Email;
using PingWatch.Infrastructure;
using PingWatch.Infrastructure.Email;

namespace PingWatch.UnitTests;

public class SmtpEmailSenderTests
{
    private static readonly EmailMessage Message = new("user@example.com", "Subject here", "Body here");

    [Fact]
    public void A_login_is_refused_without_tls()
    {
        var add = () => new ServiceCollection().AddSmtpEmail(new SmtpOptions
        {
            Host = "smtp.example.com", From = "a@example.com", Username = "user", Password = "secret",
        });

        add.Should().Throw<InvalidOperationException>().WithMessage("*Smtp:UseTls*");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void A_username_needs_a_password(string? password)
    {
        var add = () => new ServiceCollection().AddSmtpEmail(new SmtpOptions
        {
            Host = "smtp.example.com", From = "a@example.com", Username = "user", Password = password,
            UseTls = true,
        });

        add.Should().Throw<InvalidOperationException>().WithMessage("*Smtp:Password*");
    }

    // Shows that the stand-in server really receives mail, so the next test means something.
    [Fact]
    public async Task Without_tls_or_a_login_the_message_is_delivered()
    {
        await using var server = new PlainSmtpServer();

        await SendAsync(server, useTls: false);

        server.Received.Should().Contain(line => line.StartsWith("MAIL FROM", StringComparison.Ordinal))
            .And.Contain("Body here");
    }

    [Fact]
    public async Task With_tls_on_nothing_is_sent_to_a_server_that_does_not_offer_it()
    {
        await using var server = new PlainSmtpServer();

        var send = () => SendAsync(server, useTls: true, username: "user", password: "secret");

        await send.Should().ThrowAsync<SmtpException>().WithMessage("*secure*");
        server.Received.Should().NotContain(line =>
            line.StartsWith("AUTH", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("MAIL", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Body here"));
    }

    private static async Task SendAsync(
        PlainSmtpServer server, bool useTls, string? username = null, string? password = null)
    {
        await using var services = new ServiceCollection()
            .AddSmtpEmail(new SmtpOptions
            {
                Host = "127.0.0.1", Port = server.Port, From = "from@example.com",
                UseTls = useTls, Username = username, Password = password,
            })
            .BuildServiceProvider();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await services.GetRequiredService<IEmailSender>().SendAsync(Message, timeout.Token);
    }

    /// <summary>Just enough SMTP, with no TLS, to see what a client sends.</summary>
    private sealed class PlainSmtpServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _serving;

        public PlainSmtpServer()
        {
            _listener.Start();
            _serving = ServeAsync();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public ConcurrentQueue<string> Received { get; } = new();

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            await _serving;
            _listener.Stop();
            _stop.Dispose();
        }

        private async Task ServeAsync()
        {
            try
            {
                using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                await using var stream = client.GetStream();
                using var reader = new StreamReader(stream);
                await using var writer = new StreamWriter(stream) { NewLine = "\r\n", AutoFlush = true };
                await writer.WriteLineAsync("220 test");

                var inData = false;
                while (await reader.ReadLineAsync(_stop.Token) is { } line)
                {
                    Received.Enqueue(line);
                    if (inData)
                    {
                        if (line == ".")
                        {
                            inData = false;
                            await writer.WriteLineAsync("250 queued");
                        }

                        continue;
                    }

                    inData = line == "DATA";
                    await writer.WriteLineAsync(
                        inData ? "354 go on" : line == "QUIT" ? "221 bye" : "250 ok");
                }
            }
            catch (Exception exception) when (exception is OperationCanceledException or IOException)
            {
                // The client hung up, or the test is over.
            }
        }
    }
}
