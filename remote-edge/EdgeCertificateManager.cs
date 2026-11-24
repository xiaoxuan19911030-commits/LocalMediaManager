using System.Collections.Frozen;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace LocalMediaManager.RemoteEdge;

public static class EdgeRequestPolicy
{
    public const long DefaultMaxBodyBytes = 64L * 1024 * 1024;
    public const long ImageUploadMaxBodyBytes = 65L * 1024 * 1024;
    public const long BackupUploadMaxBodyBytes = 2L * 1024 * 1024 * 1024;

    public static long MaxBodyBytesForPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return DefaultMaxBodyBytes;
        if (path.Equals("/api/settings/data-safety/backup/upload", StringComparison.OrdinalIgnoreCase))
            return BackupUploadMaxBodyBytes;
        if ((path.StartsWith("/api/videos/", StringComparison.OrdinalIgnoreCase)
                && path.Contains("/images/", StringComparison.OrdinalIgnoreCase)
                && path.EndsWith("/upload", StringComparison.OrdinalIgnoreCase))
            || (path.StartsWith("/api/actors/", StringComparison.OrdinalIgnoreCase)
                && path.EndsWith("/image/upload", StringComparison.OrdinalIgnoreCase)))
            return ImageUploadMaxBodyBytes;
        return DefaultMaxBodyBytes;
    }
}

public sealed class EdgeCertificateManager : IDisposable
{
    public static readonly TimeSpan CaLifetime = TimeSpan.FromDays(7300);      // 20 years (~2046, within UTCTime range)
    public static readonly TimeSpan LeafLifetime = TimeSpan.FromDays(3650);    // 10 years, auto-renewed before expiry
    public static readonly TimeSpan RenewBeforeExpiry = TimeSpan.FromDays(90);

    private const int MaxDynamicSans = 32;
    private readonly object _gate = new();
    private readonly string _caCertPath;
    private readonly string _caKeyPath;
    private readonly string _leafCertPath;
    private readonly string _leafKeyPath;
    private readonly string _extraSansPath;
    private readonly HashSet<string> _configuredSans;
    private readonly Func<DateTimeOffset> _clock;
    private volatile X509Certificate2? _caCert;
    private volatile X509Certificate2 _leafCert;
    private HashSet<string> _activeSans = new(StringComparer.OrdinalIgnoreCase);
    private volatile FrozenSet<string> _activeSansSnapshot = FrozenSet<string>.Empty;
    private int _dynamicSanCount;

    public EdgeCertificateManager(
        string caCertPath,
        string caKeyPath,
        string leafCertPath,
        string leafKeyPath,
        IEnumerable<string> configuredHostnames,
        Func<DateTimeOffset>? clock = null)
    {
        _caCertPath = caCertPath;
        _caKeyPath = caKeyPath;
        _leafCertPath = leafCertPath;
        _leafKeyPath = leafKeyPath;
        _extraSansPath = Path.Combine(Path.GetDirectoryName(leafCertPath) ?? ".", "edge-extra-sans.txt");
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _configuredSans = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "localmediamanager-remote-edge",
            "localhost",
            "127.0.0.1",
        };
        foreach (string raw in configuredHostnames)
        {
            string? normalized = NormalizeSanEntry(raw);
            if (normalized is not null) _configuredSans.Add(normalized);
        }
        LoadExtraSans();
        _leafCert = InitializeCertificates();
    }

    public string CaCertificatePath => _caCertPath;
    public X509Certificate2 CurrentLeafCertificate => _leafCert;
    public X509Certificate2? RootCaCertificate => _caCert;

    public X509Certificate2 SelectCertificate(string? serverName)
    {
        string? candidate = NormalizeDynamicHost(serverName);
        X509Certificate2 current = _leafCert;
        X509Certificate2? ca = _caCert;
        // Lock-free hot path for already-covered hosts and non-expiring certs.
        if (ca is null) return current;
        if (!NeedsRenewal(current, _clock()) && (candidate is null || _activeSansSnapshot.Contains(candidate)))
            return current;

        lock (_gate)
        {
            bool needsRenew = _caCert is not null && NeedsRenewal(_leafCert, _clock());
            bool canExpand = candidate is not null && !_activeSans.Contains(candidate) && _dynamicSanCount < MaxDynamicSans;
            if (needsRenew || canExpand)
            {
                if (canExpand && candidate is not null && _configuredSans.Add(candidate))
                {
                    _dynamicSanCount++;
                    PersistExtraSan(candidate);
                }
                RenewLeafLocked();
            }
            return _leafCert;
        }
    }

    public bool EnsurePrivateIpSan(string? hostHeaderValue)
    {
        if (string.IsNullOrWhiteSpace(hostHeaderValue)) return false;
        if (_caCert is null) return false;
        string host = StripPort(hostHeaderValue);
        // Fast lock-free check before parsing IP / acquiring _gate.
        if (_activeSansSnapshot.Contains(host)) return false;
        if (!IPAddress.TryParse(host, out IPAddress? ip)) return false;
        if (!EdgeLanAccess.IsAllowed(ip)) return false;
        string normalized = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4().ToString() : ip.ToString();
        if (_activeSansSnapshot.Contains(normalized)) return false;
        lock (_gate)
        {
            if (_caCert is null || _activeSans.Contains(normalized) || _dynamicSanCount >= MaxDynamicSans) return false;
            if (_configuredSans.Add(normalized))
            {
                _dynamicSanCount++;
                PersistExtraSan(normalized);
            }
            RenewLeafLocked();
            return true;
        }
    }

    private X509Certificate2 InitializeCertificates()
    {
        DateTimeOffset now = _clock();
        // If an external operator supplied a standalone leaf cert with no CA key
        // and no CA cert alongside it, honor it without overwriting.
        bool caExists = FileNonEmpty(_caCertPath) && FileNonEmpty(_caKeyPath);
        bool leafExists = FileNonEmpty(_leafCertPath) && FileNonEmpty(_leafKeyPath);

        if (!caExists && leafExists && !string.Equals(Path.GetFileName(_leafCertPath), "edge-ca.crt", StringComparison.OrdinalIgnoreCase))
        {
            X509Certificate2 external = LoadForKestrel(_leafCertPath, _leafKeyPath);
            SetActiveSans(ReadSansFromCert(external));
            return external;
        }

        _caCert = EnsureRootCa(now);
        if (leafExists)
        {
            try
            {
                X509Certificate2 loaded = LoadForKestrel(_leafCertPath, _leafKeyPath);
                HashSet<string> existingSans = ReadSansFromCert(loaded);
                bool signedByCurrentCa = IsSignedBy(loaded, _caCert);
                bool coversConfigured = _configuredSans.All(san => existingSans.Contains(san));
                if (signedByCurrentCa && !NeedsRenewal(loaded, now) && coversConfigured)
                {
                    SetActiveSans(existingSans);
                    return loaded;
                }
                loaded.Dispose();
            }
            catch
            {
                // Corrupt or unreadable leaf cert will be cleanly regenerated from the persistent CA.
            }
        }

        return IssueAndPersistLeaf(_caCert, _configuredSans, now);
    }

    private void RenewLeafLocked()
    {
        if (_caCert is null) return;
        DateTimeOffset now = _clock();
        if (NeedsRenewal(_caCert, now))
        {
            X509Certificate2 oldCa = _caCert;
            _caCert = CreateAndPersistRootCa(now);
            oldCa.Dispose();
        }
        X509Certificate2 next = IssueAndPersistLeaf(_caCert, _configuredSans, now);
        // Do not immediately dispose the previous cert because active TLS handshakes may still reference it;
        // the GC finalizer safely releases it once no connections reference it.
        _leafCert = next;
    }

    private X509Certificate2 EnsureRootCa(DateTimeOffset now)
    {
        if (FileNonEmpty(_caCertPath) && FileNonEmpty(_caKeyPath))
        {
            try
            {
                X509Certificate2 loaded = X509Certificate2.CreateFromPemFile(_caCertPath, _caKeyPath);
                if (loaded.HasPrivateKey && loaded.NotAfter > now.AddDays(30))
                    return loaded;
                loaded.Dispose();
            }
            catch
            {
                // Regenerate CA only if existing CA files are corrupt or expired.
            }
        }
        return CreateAndPersistRootCa(now);
    }

    private X509Certificate2 CreateAndPersistRootCa(DateTimeOffset now)
    {
        using RSA rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            new X500DistinguishedName("CN=Local Media Manager Private CA, O=Local Media Manager"),
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(
            certificateAuthority: true, hasPathLengthConstraint: true, pathLengthConstraint: 0, critical: true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, critical: true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false));

        DateTimeOffset notBefore = now.AddDays(-1);
        DateTimeOffset notAfter = now.Add(CaLifetime);
        using X509Certificate2 created = request.CreateSelfSigned(notBefore, notAfter);
        string certPem = created.ExportCertificatePem();
        string keyPem = rsa.ExportPkcs8PrivateKeyPem();
        WriteFileAtomic(_caCertPath, certPem, isSecret: false);
        WriteFileAtomic(_caKeyPath, keyPem, isSecret: true);
        return X509Certificate2.CreateFromPemFile(_caCertPath, _caKeyPath);
    }

    private X509Certificate2 IssueAndPersistLeaf(X509Certificate2 caCert, IEnumerable<string> sans, DateTimeOffset now)
    {
        using RSA rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            new X500DistinguishedName("CN=localmediamanager-remote-edge"),
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") }, critical: false));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(
            caCert, includeKeyIdentifier: true, includeIssuerAndSerial: false));

        var sanBuilder = new SubjectAlternativeNameBuilder();
        var applied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string entry in sans)
        {
            if (IPAddress.TryParse(entry, out IPAddress? ip))
            {
                IPAddress normalizedIp = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
                if (applied.Add(normalizedIp.ToString())) sanBuilder.AddIpAddress(normalizedIp);
            }
            else if (applied.Add(entry))
            {
                sanBuilder.AddDnsName(entry);
            }
        }
        request.CertificateExtensions.Add(sanBuilder.Build());

        DateTimeOffset notBefore = now.AddDays(-1);
        DateTimeOffset maxLeafExpiry = caCert.NotAfter.ToUniversalTime().AddMinutes(-5);
        DateTimeOffset targetExpiry = now.Add(LeafLifetime);
        DateTimeOffset notAfter = targetExpiry <= maxLeafExpiry ? targetExpiry : maxLeafExpiry;

        byte[] serial = RandomNumberGenerator.GetBytes(16);
        serial[0] &= 0x7F;
        if (serial.All(b => b == 0)) serial[^1] = 1;

        using X509Certificate2 issued = request.Create(caCert, notBefore, notAfter, serial);
        string certPem = issued.ExportCertificatePem();
        string keyPem = rsa.ExportPkcs8PrivateKeyPem();
        WriteFileAtomic(_leafCertPath, certPem, isSecret: false);
        WriteFileAtomic(_leafKeyPath, keyPem, isSecret: true);
        SetActiveSans(applied);
        return LoadForKestrel(_leafCertPath, _leafKeyPath);
    }

    private void SetActiveSans(HashSet<string> sans)
    {
        _activeSans = sans;
        _activeSansSnapshot = sans.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    private static bool NeedsRenewal(X509Certificate2 cert, DateTimeOffset now) =>
        cert.NotAfter.ToUniversalTime() - now.UtcDateTime < RenewBeforeExpiry;

    private static bool IsSignedBy(X509Certificate2 leaf, X509Certificate2 ca)
    {
        if (!string.Equals(leaf.Issuer, ca.Subject, StringComparison.Ordinal)) return false;
        using var chain = new X509Chain();
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.AllowUnknownCertificateAuthority;
        chain.ChainPolicy.ExtraStore.Add(ca);
        if (!chain.Build(leaf)) return false;
        return chain.ChainElements.Count >= 2
            && string.Equals(chain.ChainElements[^1].Certificate.Thumbprint, ca.Thumbprint, StringComparison.OrdinalIgnoreCase);
    }

    private static HashSet<string> ReadSansFromCert(X509Certificate2 cert)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        X509SubjectAlternativeNameExtension? sanExt = cert.Extensions
            .OfType<X509SubjectAlternativeNameExtension>()
            .FirstOrDefault();
        if (sanExt is null) return result;
        foreach (string dns in sanExt.EnumerateDnsNames())
            if (!string.IsNullOrWhiteSpace(dns)) result.Add(dns.Trim());
        foreach (IPAddress ip in sanExt.EnumerateIPAddresses())
            result.Add((ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString());
        return result;
    }

    private static X509Certificate2 LoadForKestrel(string certPath, string keyPath)
    {
        X509Certificate2 loaded = X509Certificate2.CreateFromPemFile(certPath, keyPath);
        if (!OperatingSystem.IsWindows()) return loaded;
        using (loaded)
        {
            return new X509Certificate2(loaded.Export(X509ContentType.Pkcs12));
        }
    }

    private static bool FileNonEmpty(string path) =>
        File.Exists(path) && new FileInfo(path).Length > 0;

    private static void WriteFileAtomic(string path, string content, bool isSecret)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        string temp = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temp, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(temp, isSecret
                ? UnixFileMode.UserRead | UnixFileMode.UserWrite
                : UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        }
        File.Move(temp, path, overwrite: true);
    }

    private void LoadExtraSans()
    {
        if (!File.Exists(_extraSansPath)) return;
        try
        {
            foreach (string line in File.ReadAllLines(_extraSansPath))
            {
                string? normalized = NormalizeSanEntry(line);
                if (normalized is not null) _configuredSans.Add(normalized);
            }
        }
        catch { }
    }

    private void PersistExtraSan(string entry)
    {
        try
        {
            string? directory = Path.GetDirectoryName(_extraSansPath);
            if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
            File.AppendAllText(_extraSansPath, entry + "\n", new UTF8Encoding(false));
        }
        catch { }
    }

    private static string? NormalizeSanEntry(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string trimmed = raw.Trim();
        if (trimmed.Length > 253) return null;
        if (IPAddress.TryParse(trimmed, out IPAddress? ip))
            return (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString();
        return IsValidDnsName(trimmed) ? trimmed : null;
    }

    private static string? NormalizeDynamicHost(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string trimmed = raw.Trim().TrimEnd('.');
        if (trimmed.Length is 0 or > 253) return null;
        if (IPAddress.TryParse(trimmed, out IPAddress? ip))
            return EdgeLanAccess.IsAllowed(ip) ? (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString() : null;
        // Restrict dynamic DNS expansion to LAN-scoped hostnames (.local / .lan / single-label).
        if (!IsValidDnsName(trimmed)) return null;
        bool lanScopedDns = !trimmed.Contains('.')
            || trimmed.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || trimmed.EndsWith(".lan", StringComparison.OrdinalIgnoreCase);
        return lanScopedDns ? trimmed : null;
    }

    private static bool IsValidDnsName(string value)
    {
        if (value.Contains("..", StringComparison.Ordinal) || value.StartsWith('-') || value.EndsWith('-')) return false;
        foreach (char c in value)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '-')) return false;
        }
        return true;
    }

    private static string StripPort(string hostHeader)
    {
        string trimmed = hostHeader.Trim();
        if (trimmed.StartsWith('['))
        {
            int end = trimmed.IndexOf(']');
            return end > 1 ? trimmed[1..end] : trimmed;
        }
        int colon = trimmed.LastIndexOf(':');
        return colon > 0 ? trimmed[..colon] : trimmed;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _leafCert.Dispose();
            _caCert?.Dispose();
        }
    }
}
