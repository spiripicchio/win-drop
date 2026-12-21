using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace WinDrop;

// Issue exactly one server certificate. Only the public root survives issuance.
// No certificate is installed in the Windows trust store.
sealed class LocalTls(X509Certificate2 server, X509Certificate2 root) : IDisposable
{
    public X509Certificate2 Server { get; }=server;
    public X509Certificate2 Root { get; }=root;
    public string Fingerprint=>Root.GetCertHashString(HashAlgorithmName.SHA256);
    record Bundle(byte[] Certificate,byte[] PublicRoot);

    public static LocalTls Open(string folder,IPAddress address)
    {
        Directory.CreateDirectory(folder);
        var path=Path.Combine(folder,$"https-{address}.bin");
        if(File.Exists(path))
        {
            var data=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
            try
            {
                var bundle=JsonSerializer.Deserialize<Bundle>(data)!;
                var saved=Load(bundle);
                if(saved.Server.NotAfter.ToUniversalTime()>DateTime.UtcNow && saved.Server.MatchesHostname(address.ToString()))
                    return saved;
                saved.Dispose();
            }
            finally { CryptographicOperations.ZeroMemory(data); }
        }
        var now=DateTimeOffset.UtcNow;
        using var issuerKey=RSA.Create(3072);
        var id=Convert.ToHexString(RandomNumberGenerator.GetBytes(5));
        var ca=new CertificateRequest($"CN=WinDrop {id}",issuerKey,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        ca.CertificateExtensions.Add(new X509BasicConstraintsExtension(true,true,0,true));
        ca.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign,true));
        ca.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(ca.PublicKey,false));
        using var issuer=ca.CreateSelfSigned(now.AddMinutes(-10),now.AddDays(366));
        using var key=RSA.Create(2048);
        var req=new CertificateRequest($"CN={address}",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        var names=new SubjectAlternativeNameBuilder();
        names.AddIpAddress(address);
        req.CertificateExtensions.Add(names.Build());
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature|X509KeyUsageFlags.KeyEncipherment,true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection {new Oid("1.3.6.1.5.5.7.3.1")},false));
        req.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(issuer,true,false));
        using var leaf=req.Create(issuer,now.AddMinutes(-5),now.AddDays(365),RandomNumberGenerator.GetBytes(16));
        using var signed=leaf.CopyWithPrivateKey(key);
        var fresh=new Bundle(signed.Export(X509ContentType.Pfx),issuer.RawData);
        var raw=JsonSerializer.SerializeToUtf8Bytes(fresh);
        try
        {
            File.WriteAllBytes(path+".tmp",ProtectedData.Protect(raw,null,DataProtectionScope.CurrentUser));
            File.Move(path+".tmp",path,true);
            return Load(fresh);
        }
        finally { CryptographicOperations.ZeroMemory(raw); CryptographicOperations.ZeroMemory(fresh.Certificate); }
    }

    static LocalTls Load(Bundle bundle)=>new(
        X509CertificateLoader.LoadPkcs12(bundle.Certificate,null,X509KeyStorageFlags.UserKeySet),
        X509CertificateLoader.LoadCertificate(bundle.PublicRoot));

    public void Dispose() { Server.Dispose(); Root.Dispose(); }
}

sealed class Pairings(string folder,TimeProvider? clock=null)
{
    public record Device(string Hash,DateTimeOffset Created)
    {
        public string Id=>Hash[..8];
    }
    readonly TimeProvider time=clock??TimeProvider.System;
    readonly object gate=new();
    readonly string path=Path.Combine(folder,"phones.json");
    Device[] devices=Read(Path.Combine(folder,"phones.json"));
    string? invitation;
    DateTimeOffset until;
    public event Action? Changed;
    public Device[] List() { lock(gate) return devices.ToArray(); }
    static Device[] Read(string path)=>File.Exists(path) ?
        JsonSerializer.Deserialize<Device[]>(File.ReadAllBytes(path))??[] : [];
    static string Hash(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public string Invite()
    {
        lock(gate)
        {
            until=time.GetUtcNow().AddMinutes(5);
            return invitation=Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        }
    }
    public void Cancel() { lock(gate) invitation=null; }

    public string? Exchange(string code)
    {
        string token;
        lock(gate)
        {
            if(invitation==null || code.Length!=48 || time.GetUtcNow()>=until || devices.Length>=32 ||
                !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(code),Encoding.ASCII.GetBytes(invitation))) return null;
            invitation=null;
            token=Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            Store([..devices,new Device(Hash(token),time.GetUtcNow())]);
        }
        Changed?.Invoke();
        return token;
    }
    public bool Accept(string token,string? scanned=null)
    {
        if(token.Length!=64) return false;
        string hash=Hash(token);
        lock(gate)
        {
            if(!devices.Any(d=>d.Hash==hash)) return false;
            if(scanned==invitation) invitation=null;
            return true;
        }
    }
    public void Revoke(Device? device=null)
    {
        lock(gate)
        {
            invitation=null;
            Store(device==null ? [] : devices.Where(d=>d!=device).ToArray());
        }
        Changed?.Invoke();
    }
    void Store(Device[] next)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(path+".tmp",JsonSerializer.SerializeToUtf8Bytes(next));
        File.Move(path+".tmp",path,true);
        devices=next;
    }
    public static string DeviceId(string token)=>Hash(token)[..8];
}
