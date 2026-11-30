using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using PingWatch.Infrastructure.Alerts;

namespace PingWatch;

/// <summary>Throwaway certificates for encrypting key files, as production must.</summary>
internal static class TestCertificate
{
    private const string Password = "only-for-tests";

    /// <summary>Data Protection settings for keys in the folder, with a new certificate beside them.</summary>
    public static Dictionary<string, string?> KeySettings(DirectoryInfo keys)
    {
        var path = Path.Combine(keys.FullName, $"certificate-{Guid.NewGuid():N}.pfx");
        Create(path);

        return new Dictionary<string, string?>
        {
            [AlertingRegistration.KeysPathSetting] = keys.FullName,
            [AlertingRegistration.CertificatePathSetting] = path,
            [AlertingRegistration.CertificatePasswordSetting] = Password,
        };
    }

    private static void Create(string path)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=PingWatch test keys", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, Password));
    }
}
