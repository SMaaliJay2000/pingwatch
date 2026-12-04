namespace PingWatch.Application.StatusPages;

/// <param name="AppHost">The host people open PingWatch at. Customers point their domain at it.</param>
public sealed record CustomDomainOptions(string AppHost);

/// <summary>Whether a name already leads to this server in DNS.</summary>
public interface ICustomDomainDns
{
    /// <summary>
    /// True when <paramref name="domain"/> resolves to an address that PingWatch's own host does too.
    /// That holds for a CNAME to it, or an A or AAAA record with the same address.
    /// </summary>
    Task<bool> PointsHereAsync(string domain, CancellationToken cancellationToken);
}

public static class CustomDomains
{
    public const int MaxLength = 253;

    /// <summary>What is stored and compared: trimmed, in lower case, without a trailing dot.</summary>
    public static string Normalize(string? value) => (value ?? "").Trim().TrimEnd('.').ToLowerInvariant();

    /// <summary>
    /// A name such as status.example.com. It needs at least three parts, because a bare domain
    /// can't have a CNAME record, and its last part can't be a number, so addresses are out.
    /// </summary>
    public static bool IsValid(string domain)
    {
        if (domain.Length is 0 or > MaxLength)
        {
            return false;
        }

        var labels = domain.Split('.');

        return labels.Length >= 3
            && labels.All(IsLabel)
            && !labels[^1].All(char.IsAsciiDigit);
    }

    /// <summary>The app's own host, or a name under it.</summary>
    public static bool IsOwn(string domain, string appHost) =>
        domain == appHost || domain.EndsWith("." + appHost, StringComparison.Ordinal);

    private static bool IsLabel(string label) =>
        label.Length is >= 1 and <= 63
        && label[0] != '-'
        && label[^1] != '-'
        && label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');
}