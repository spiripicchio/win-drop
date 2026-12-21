using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace WinDrop;

record Lan(IPAddress Address, IPAddress Mask)
{
    public bool Includes(IPAddress? remote) => remote?.AddressFamily == AddressFamily.InterNetwork &&
        new System.Net.IPNetwork(Network(), System.Numerics.BitOperations.PopCount(
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(Mask.GetAddressBytes()))).Contains(remote);

    IPAddress Network() => new(Address.GetAddressBytes().Zip(Mask.GetAddressBytes(),
        (a, m) => (byte)(a & m)).ToArray());

    // INetworkConnection from netlistmgr.h. GetAdapterId returns a GUID which
    // cannot be read through dynamic IDispatch automation.
    [System.Runtime.InteropServices.ComImport]
    [System.Runtime.InteropServices.Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B")]
    [System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsDual)]
    interface IConnection
    {
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Interface)]
        object GetNetwork();
        bool IsConnectedToInternet();
        bool IsConnected();
        int GetConnectivity();
        Guid GetConnectionId();
        Guid GetAdapterId();
    }

    [System.Runtime.InteropServices.ComImport]
    [System.Runtime.InteropServices.Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B")]
    [System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsDual)]
    interface IProfile
    {
        string GetName();
        void SetName(string name);
        string GetDescription();
        void SetDescription(string description);
        Guid GetNetworkId();
    }

    internal record Link(Guid Adapter,Guid Profile,int Category,Lan Network,string Name,bool Gateway)
    {
        public bool Private=>Category==1;
        public string Kind=>Category switch {0=>"Public",1=>"Private",2=>"Domain",_=>"Unknown"};
        public string Label=>$"{Name} · {Kind} · {Network.Address}";
    }
    internal record Grant(Link Target,DateTimeOffset Until)
    {
        public bool Valid(Link[] links,DateTimeOffset now)=>Until>now && links.Contains(Target)
            && Target.Category is 0 or 2 && Target.Profile!=Guid.Empty;
    }
    internal static Link? Select(Link[] links,Grant? permission,DateTimeOffset now)=>
        permission!=null && permission.Valid(links,now) ? permission.Target :
        links.Where(l=>l.Private).OrderByDescending(l=>l.Gateway).FirstOrDefault();

    public static Link[] Find()
    {
        dynamic manager=Activator.CreateInstance(Type.GetTypeFromCLSID(
            new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"))!)!;
        var profiles=new List<(Guid Adapter,Guid Network,int Category)>();
        foreach(object entry in manager.GetNetworkConnections())
        {
            var connection=(IConnection)entry;
            dynamic network=connection.GetNetwork();
            var profile=(IProfile)network;
            profiles.Add((connection.GetAdapterId(),profile.GetNetworkId(),(int)network.GetCategory()));
        }
        var candidates=new List<Link>();
        foreach(var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if(nic.OperationalStatus!=OperationalStatus.Up ||
               nic.NetworkInterfaceType is not (NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet) ||
               !Guid.TryParse(nic.Id,out var id)) continue;
            var matches=profiles.Where(p=>p.Adapter==id).Distinct().ToArray();
            if(matches.Length!=1 || matches[0].Category is <0 or >2 || matches[0].Network==Guid.Empty) continue;
            var props=nic.GetIPProperties();
            bool gateway=props.GatewayAddresses.Any(g=>g.Address.AddressFamily==AddressFamily.InterNetwork);
            foreach(var ip in props.UnicastAddresses)
            {
                if(ip.Address.GetAddressBytes() is [192,168,_,_] or [10,_,_,_] or [172,>=16 and <=31,_,_])
                    candidates.Add(new(id,matches[0].Network,matches[0].Category,new Lan(ip.Address,ip.IPv4Mask),nic.Name,gateway));
            }
        }
        return candidates.ToArray();
    }
}

static class Receiver
{
    public const int Port = 49371;
    const int Limit = 64 * 1024 * 1024;
    public static WebApplication Create(Lan lan, int port, X509Certificate2 certificate, Pairings phones, Func<Photo, bool> receive, Func<bool> permitted)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions {
            Args = [], ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => {
            k.Listen(lan.Address,port,listen=>listen.UseHttps(certificate));
            k.Limits.MaxRequestBodySize = Limit;
            k.Limits.MaxConcurrentConnections = 12;
            k.AddServerHeader = false;
        });
        var app = builder.Build();
        using var reader = new StreamReader(typeof(Receiver).Assembly.GetManifestResourceStream("WinDrop.Send.html")!);
        string page = reader.ReadToEnd().Replace("__CERT_ID__",certificate.Thumbprint);
        app.Use(async (context, next) => {
            if (!permitted() || !context.Request.IsHttps || !lan.Includes(context.Connection.RemoteIpAddress) ||
                context.Request.Host.Host != lan.Address.ToString())
            {
                context.Response.StatusCode = 403;
                return;
            }
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            await next(context);
        });
        app.MapGet("/", () => Results.Content(page, "text/html"));
        app.MapGet("/install/Send to PC.shortcut", () => Results.File(
            typeof(Receiver).Assembly.GetManifestResourceStream("WinDrop.Signed.shortcut")!,
            "application/octet-stream", "Send to PC.shortcut"));
        app.MapPost("/pair/{code}", (string code) => {
            var token=phones.Exchange(code);
            return token==null ? Results.StatusCode(403) : Results.Json(new {token,id=Pairings.DeviceId(token)});
        });
        app.MapPost("/check/{token}", (HttpContext ctx,string token) => phones.Accept(token,ctx.Request.Headers["X-WinDrop-Invite"])
            ? Results.Json(new {id=Pairings.DeviceId(token)}) : Results.StatusCode(403));
        var slots = new SemaphoreSlim(2);
        app.MapPost("/upload/{token}", async (HttpContext ctx, string token) => {
            if (!phones.Accept(token))
                return Results.Text("Invalid link. Scan the PC code again.", statusCode: 403);
            if (ctx.Request.ContentLength > Limit) return Results.StatusCode(413);
            if (!await slots.WaitAsync(0)) return Results.StatusCode(429);
            try
            {
                var header = new byte[16];
                var body = ctx.Request.Body;
                int count = await body.ReadAtLeastAsync(header, 16, false, ctx.RequestAborted);
                string? ext = count == 16 ? Format(header) : null;
                if (ext == null) return Results.Text("Choose a supported photo.", statusCode: 415);
                using var buffer = new MemoryStream((int)(ctx.Request.ContentLength ?? 65536));
                buffer.Write(header);
                await body.CopyToAsync(buffer, ctx.RequestAborted);
                ctx.RequestAborted.ThrowIfCancellationRequested();
                if(!permitted() || !phones.Accept(token)) return Results.StatusCode(403);
                var photo = new Photo(buffer.ToArray(), ext,FileName(ctx.Request,ext));
                return receive(photo) ? Results.Text("Received in WinDrop")
                    : Results.Text("WinDrop is full. Clear recent photos on the PC and retry.", statusCode: 507);
            }
            catch (Microsoft.AspNetCore.Http.BadHttpRequestException e) { return Results.StatusCode(e.StatusCode); }
            finally { slots.Release(); }
        });
        return app;
    }

    static string? FileName(HttpRequest request,string extension)
    {
        var encoded=request.Headers["X-WinDrop-Name"].FirstOrDefault();
        string? name=null;
        if(!string.IsNullOrEmpty(encoded)) name=Uri.UnescapeDataString(encoded);
        else if(System.Net.Http.Headers.ContentDispositionHeaderValue.TryParse(
            request.Headers.ContentDisposition.ToString(),out var cd))
            name=(cd.FileNameStar??cd.FileName)?.Trim('"');
        if(string.IsNullOrWhiteSpace(name) || name.Length>512) return null;
        name=Path.GetFileName(name).Trim();
        if(string.IsNullOrEmpty(name) || name.Length>200 || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
           name.Any(c=>char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format)) return null;
        return Path.HasExtension(name) ? name : name+extension;
    }

    static string? Format(ReadOnlySpan<byte> h)
    {
        if (h is [255,216,255,..]) return ".jpg";
        if (h is [137,80,78,71,13,10,26,10,..]) return ".png";
        if (h.StartsWith("GIF87a"u8) || h.StartsWith("GIF89a"u8)) return ".gif";
        if (h.StartsWith("RIFF"u8) && h[8..].StartsWith("WEBP"u8)) return ".webp";
        if (!h[4..].StartsWith("ftyp"u8)) return null;
        return Encoding.ASCII.GetString(h[8..12]) switch {
            "heic" or "heix" or "hevc" or "hevx" => ".heic",
            "mif1" or "msf1" => ".heif",
            "avif" or "avis" => ".avif",
            _ => null
        };
    }
}
