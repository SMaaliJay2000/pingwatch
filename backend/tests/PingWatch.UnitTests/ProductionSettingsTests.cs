using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PingWatch.Application.Alerts;
using PingWatch.Application.Email;
using PingWatch.Infrastructure.Alerts;
using PingWatch.Infrastructure.Hosting;
using PingWatch.Worker;
using Serilog.Events;

namespace PingWatch.UnitTests;

public sealed class DataProtectionCertificateTests : IDisposable
{
    private readonly DirectoryInfo _keys = Directory.CreateTempSubdirectory("pingwatch-cert-");

    public void Dispose() => _keys.Delete(recursive: true);

    [Fact]
    public void Key_files_are_encrypted_with_the_certificate()
    {
        using var services = Services(TestCertificate.KeySettings(_keys));

        Protector(services).Protect(new ChannelConfig(Email: "a@example.com"));

        var keyFile = File.ReadAllText(_keys.GetFiles("key-*.xml").Single().FullName);
        keyFile.Should().Contain("EncryptedXmlDecryptor").And.NotContain("<masterKey");
    }

    // Two processes (the API and the worker), or one after a restart.
    [Fact]
    public void Another_process_with_the_same_folder_and_certificate_can_read_the_settings()
    {
        var settings = TestCertificate.KeySettings(_keys);
        string stored;
        using (var first = Services(settings))
        {
            stored = Protector(first).Protect(new ChannelConfig(Email: "a@example.com"));
        }

        using var second = Services(settings);

        Protector(second).Unprotect(stored).Email.Should().Be("a@example.com");
    }

    [Fact]
    public void The_key_folder_alone_does_not_open_the_settings()
    {
        string stored;
        using (var first = Services(TestCertificate.KeySettings(_keys)))
        {
            stored = Protector(first).Protect(new ChannelConfig(Email: "a@example.com"));
        }

        using var thief = Services(TestCertificate.KeySettings(_keys));
        var read = () => Protector(thief).Unprotect(stored);

        read.Should().Throw<CryptographicException>();
    }

    // Docker can put an empty folder where a missing file was meant to be mounted.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_missing_certificate_is_reported_by_name(bool folderInItsPlace)
    {
        var path = Path.Combine(_keys.FullName, "absent.pfx");
        if (folderInItsPlace)
        {
            Directory.CreateDirectory(path);
        }

        var settings = TestCertificate.KeySettings(_keys);
        settings[AlertingRegistration.CertificatePathSetting] = path;

        var add = () => Services(settings);

        add.Should().Throw<InvalidOperationException>()
            .WithMessage("*DataProtection:CertificatePath*no certificate file*absent.pfx*");
    }

    private static IChannelProtector Protector(ServiceProvider services) =>
        services.GetRequiredService<IChannelProtector>();

    private static ServiceProvider Services(Dictionary<string, string?> settings) =>
        new ServiceCollection()
            .AddLogging()
            .AddChannelProtection(
                new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), isDevelopment: false)
            .BuildServiceProvider();
}

public class SchedulerAlertTests
{
    private const string Founder = "founder@example.com";
    private static readonly DateTimeOffset Start = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    private readonly ManualTime _time = new(Start);
    private readonly RecordingEmail _email = new();
    private readonly SchedulerHealth _health;

    public SchedulerAlertTests() => _health = new SchedulerHealth(_time);

    [Fact]
    public async Task The_founder_is_emailed_once_for_each_stall()
    {
        var watchdog = Watchdog(Founder);
        _health.RecordCycle();

        await AdvanceAndCheckAsync(watchdog, 60);
        _email.Sent.Should().BeEmpty("60 s is still allowed");

        await AdvanceAndCheckAsync(watchdog, 1);
        _email.Sent.Should().ContainSingle().Which.To.Should().Be(Founder);

        for (var minute = 0; minute < 5; minute++)
        {
            await AdvanceAndCheckAsync(watchdog, 60);
        }

        _email.Sent.Should().HaveCount(1, "one stall is one email");

        _health.RecordCycle();
        await watchdog.CheckAsync(default);
        await AdvanceAndCheckAsync(watchdog, 61);

        _email.Sent.Should().HaveCount(2, "a new stall is a new email");
    }

    [Fact]
    public async Task A_failed_email_is_tried_again_until_it_goes()
    {
        var watchdog = Watchdog(Founder);
        _email.Failing = true;

        await AdvanceAndCheckAsync(watchdog, 61);
        await AdvanceAndCheckAsync(watchdog, 10);
        _email.Attempts.Should().Be(2);

        _email.Failing = false;
        await AdvanceAndCheckAsync(watchdog, 10);
        await AdvanceAndCheckAsync(watchdog, 10);

        _email.Sent.Should().ContainSingle();
        _email.Attempts.Should().Be(3);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task With_no_address_nothing_is_sent(string? address)
    {
        await AdvanceAndCheckAsync(Watchdog(address), 600);

        _email.Attempts.Should().Be(0);
    }

    private SchedulerWatchdog Watchdog(string? address) =>
        new(_health, new MonitoringOptions(address), _email, _time, NullLogger<SchedulerWatchdog>.Instance);

    private async Task AdvanceAndCheckAsync(SchedulerWatchdog watchdog, int seconds)
    {
        _time.Advance(seconds);
        await watchdog.CheckAsync(default);
    }

    private sealed class RecordingEmail : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];

        public int Attempts { get; private set; }

        public bool Failing { get; set; }

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            Attempts++;
            if (Failing)
            {
                throw new IOException("The mail server is down.");
            }

            Sent.Add(message);
            return Task.CompletedTask;
        }
    }
}

public class RequestLogLevelTests
{
    [Theory]
    [InlineData("/health/live", 200, LogEventLevel.Verbose)]
    [InlineData("/health/ready", 200, LogEventLevel.Verbose)]
    [InlineData("/health/ready", 503, LogEventLevel.Error)]
    [InlineData("/api/v1/monitors", 200, LogEventLevel.Information)]
    [InlineData("/api/v1/monitors", 404, LogEventLevel.Information)]
    [InlineData("/api/v1/monitors", 500, LogEventLevel.Error)]
    [InlineData("/healthy-sites", 200, LogEventLevel.Information)]
    public void Only_failing_health_probes_are_worth_logging(string path, int status, LogEventLevel level)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Response.StatusCode = status;

        LoggingSetup.RequestLevel(context, 1, null).Should().Be(level);
    }
}
