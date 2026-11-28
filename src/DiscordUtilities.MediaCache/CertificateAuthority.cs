using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace DiscordUtilities.MediaCache;

public sealed class CertificateAuthority : IDisposable
{
    private readonly string _certDir;
    private readonly X509Certificate2 _root;
    private readonly ConcurrentCertCache _issued = new();

    public X509Certificate2 RootCertificate => _root;
    public string RootCertPath => Path.Combine(_certDir, "DiscordUtilities-Root.cer");

    public CertificateAuthority(string certDir)
    {
        _certDir = certDir;
        Directory.CreateDirectory(certDir);
        _root = LoadOrCreateRoot();
    }

    public X509Certificate2 GetCertificateForHost(string host)
    {
        return _issued.GetOrAdd(host, CreateHostCertificate);
    }

    public bool IsRootInstalled()
    {
        using var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly);
        return store.Certificates.Any(c => c.Thumbprint == _root.Thumbprint);
    }

    public void InstallRoot()
    {
        using var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        if (store.Certificates.Any(c => c.Thumbprint == _root.Thumbprint))
            return;
        store.Add(_root);
    }

    public void UninstallRoot()
    {
        using var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        var existing = store.Certificates.Where(c => c.Thumbprint == _root.Thumbprint).ToList();
        foreach (var cert in existing)
            store.Remove(cert);
    }

    private X509Certificate2 LoadOrCreateRoot()
    {
        var pfxPath = Path.Combine(_certDir, "root.pfx");
        if (File.Exists(pfxPath))
        {
            return X509CertificateLoader.LoadPkcs12FromFile(pfxPath, "DiscordUtilities",
                X509KeyStorageFlags.Exportable | X509KeyStorageFlags.PersistKeySet);
        }

        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(
            "CN=Discord Utilities Local CA",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature,
            true));
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));

        var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
        var exportable = X509CertificateLoader.LoadPkcs12(
            cert.Export(X509ContentType.Pfx, "DiscordUtilities"),
            "DiscordUtilities",
            X509KeyStorageFlags.Exportable | X509KeyStorageFlags.PersistKeySet);

        File.WriteAllBytes(pfxPath, exportable.Export(X509ContentType.Pfx, "DiscordUtilities"));
        File.WriteAllBytes(RootCertPath, exportable.Export(X509ContentType.Cert));
        return exportable;
    }

    private X509Certificate2 CreateHostCertificate(string host)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(
            $"CN={host}",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid("1.3.6.1.5.5.7.3.1")], true));

        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(host);
        req.CertificateExtensions.Add(san.Build());
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));

        var serial = RandomNumberGenerator.GetBytes(16);
        serial[0] &= 0x7F;
        using var cert = req.Create(_root, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(2), serial);
        using var withKey = cert.CopyWithPrivateKey(rsa);
        // Persistable cert+key for SslStream
        return X509CertificateLoader.LoadPkcs12(
            withKey.Export(X509ContentType.Pfx),
            password: null as string,
            X509KeyStorageFlags.Exportable);
    }

    public void Dispose()
    {
        _root.Dispose();
        _issued.Dispose();
    }

    private sealed class ConcurrentCertCache : IDisposable
    {
        private readonly Dictionary<string, X509Certificate2> _map = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _lock = new();

        public X509Certificate2 GetOrAdd(string host, Func<string, X509Certificate2> factory)
        {
            lock (_lock)
            {
                if (_map.TryGetValue(host, out var existing))
                    return existing;
                var created = factory(host);
                _map[host] = created;
                return created;
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                foreach (var cert in _map.Values)
                    cert.Dispose();
                _map.Clear();
            }
        }
    }
}
