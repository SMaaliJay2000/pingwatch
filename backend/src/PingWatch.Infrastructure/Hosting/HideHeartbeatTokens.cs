using System.Text.RegularExpressions;
using Serilog.Core;
using Serilog.Events;

namespace PingWatch.Infrastructure.Hosting;

/// <summary>
/// A heartbeat address is its own password, and it is part of the path. This hides it in every
/// logged value: the request line, the scope ASP.NET adds, and anything a raised log level shows.
/// </summary>
internal sealed partial class HideHeartbeatTokens : ILogEventEnricher
{
    [GeneratedRegex(@"(?<=/hb/)[^/?#\s""']+", RegexOptions.IgnoreCase)]
    private static partial Regex Token();

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        List<LogEventProperty>? changed = null;

        foreach (var (name, value) in logEvent.Properties)
        {
            // PathString and the like arrive as objects, not as strings.
            if (value is ScalarValue { Value: { } raw }
                && raw.ToString() is { } text
                && text.Contains("/hb/", StringComparison.OrdinalIgnoreCase))
            {
                (changed ??= []).Add(new LogEventProperty(name, new ScalarValue(Token().Replace(text, "***"))));
            }
        }

        // Changed afterwards: the properties can't be edited while they are being read.
        changed?.ForEach(logEvent.AddOrUpdateProperty);
    }
}