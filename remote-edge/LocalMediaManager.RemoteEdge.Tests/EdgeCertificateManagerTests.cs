using System.Security.Cryptography.X509Certificates;
using LocalMediaManager.RemoteEdge;
using Xunit;

namespace LocalMediaManager.RemoteEdge.Tests;

public sealed class EdgeCertificateManagerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lmm-edge-cert-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void CreatesTwentyYearPrivateCaAndTenYearLeafSignedByCa()
    {
        string caCert = Path.Combine(_root, "lmm-local-ca.crt");
        string caKey = Path.Combine(_root, "lmm-local-ca.key");
        string leafCert = Path.Combine(_root, "edge-ca.crt");
        string leafKey = Path.Combine(_root, "edge-ca.key");

        DateTimeOffset now = new(2026, 11, 22, 0, 0, 0, TimeSpan.Zero);
        using var manager = new EdgeCertificateManager(
            caCert, caKey, leafCert, leafKey,
            ["WN-sol.local", "192.168.10.21", "192.168.3.17"],
            () => now);

        Assert.True(File.Exists(caCert));
        Assert.True(File.Exists(caKey));
        Assert.True(File.Exists(leafCert));
        Assert.True(File.Exists(leafKey));
        Assert.NotNull(manager.RootCaCertificate);

        X509Certificate2 ca = manager.RootCaCertificate!;
        X509Certificate2 leaf = manager.CurrentLeafCertificate;
        Assert.True((ca.NotAfter.ToUniversalTime() - now.UtcDateTime).TotalDays > 7290);
        Assert.True((leaf.NotAfter.ToUniversalTime() - now.UtcDateTime).TotalDays > 3640);
        Assert.Equal(ca.Subject, leaf.Issuer);

        var san = leaf.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single();
        Assert.Contains("WN-sol.local", san.EnumerateDnsNames());
        Assert.Contains("192.168.10.21", san.EnumerateIPAddresses().Select(ip => ip.ToString()));
        Assert.Contains("192.168.3.17", san.EnumerateIPAddresses().Select(ip => ip.ToString()));
    }

    [Fact]
    public void AutoRenewsExpiringLeafAndAddsNewLanIpUnderSamePersistentCa()
    {
        string caCert = Path.Combine(_root, "lmm-local-ca.crt");
        string caKey = Path.Combine(_root, "lmm-local-ca.key");
        string leafCert = Path.Combine(_root, "edge-ca.crt");
        string leafKey = Path.Combine(_root, "edge-ca.key");

        DateTimeOffset clock = new(2026, 11, 22, 0, 0, 0, TimeSpan.Zero);
        using var manager = new EdgeCertificateManager(
            caCert, caKey, leafCert, leafKey,
            ["WN-sol.local", "192.168.10.21"],
            () => clock);

        string originalCaThumbprint = manager.RootCaCertificate!.Thumbprint;
        string originalLeafThumbprint = manager.CurrentLeafCertificate.Thumbprint;

        // Dynamic LAN IP addition keeps the same trusted 20-year CA
        Assert.True(manager.EnsurePrivateIpSan("192.168.50.88:47931"));
        Assert.Equal(originalCaThumbprint, manager.RootCaCertificate!.Thumbprint);
        Assert.NotEqual(originalLeafThumbprint, manager.CurrentLeafCertificate.Thumbprint);
        var updatedSan = manager.CurrentLeafCertificate.Extensions
            .OfType<X509SubjectAlternativeNameExtension>().Single();
        Assert.Contains("192.168.50.88", updatedSan.EnumerateIPAddresses().Select(ip => ip.ToString()));

        // Advance clock to within 30 days of leaf expiry -> SelectCertificate auto-renews under same CA
        string beforeRenewThumbprint = manager.CurrentLeafCertificate.Thumbprint;
        clock = manager.CurrentLeafCertificate.NotAfter.ToUniversalTime().AddDays(-30);
        X509Certificate2 renewed = manager.SelectCertificate("WN-sol.local");
        Assert.Equal(originalCaThumbprint, manager.RootCaCertificate!.Thumbprint);
        Assert.NotEqual(beforeRenewThumbprint, renewed.Thumbprint);
        Assert.True((renewed.NotAfter.ToUniversalTime() - clock.UtcDateTime).TotalDays > 3600);
    }

    [Fact]
    public void RejectsPublicIpForDynamicSanExpansion()
    {
        string caCert = Path.Combine(_root, "lmm-local-ca.crt");
        string caKey = Path.Combine(_root, "lmm-local-ca.key");
        string leafCert = Path.Combine(_root, "edge-ca.crt");
        string leafKey = Path.Combine(_root, "edge-ca.key");

        using var manager = new EdgeCertificateManager(caCert, caKey, leafCert, leafKey, ["WN-sol.local"]);
        Assert.False(manager.EnsurePrivateIpSan("8.8.8.8:47931"));
    }

    [Fact]
    public void PathScopedRequestBodyLimitsAllowBackupAndImageUploads()
    {
        Assert.Equal(EdgeRequestPolicy.BackupUploadMaxBodyBytes, EdgeRequestPolicy.MaxBodyBytesForPath("/api/settings/data-safety/backup/upload"));
        Assert.Equal(EdgeRequestPolicy.ImageUploadMaxBodyBytes, EdgeRequestPolicy.MaxBodyBytesForPath("/api/videos/42/images/poster/upload"));
        Assert.Equal(EdgeRequestPolicy.DefaultMaxBodyBytes, EdgeRequestPolicy.MaxBodyBytesForPath("/api/videos"));
    }
}
