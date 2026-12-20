using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace WinDrop;

record Lan(IPAddress Address, IPAddress Mask)
{
    public bool Includes(IPAddress? remote) => remote?.AddressFamily == AddressFamily.InterNetwork &&
        new System.Net.IPNetwork(Network(), System.Numerics.BitOperations.PopCount(
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(Mask.GetAddressBytes()))).Contains(remote);

    IPAddress Network() => new(Address.GetAddressBytes().Zip(Mask.GetAddressBytes(),
        (a, m) => (byte)(a & m)).ToArray());

    public static Lan? Find()
    {
        // Pause when any public network is active, including after roaming.
        dynamic manager = Activator.CreateInstance(Type.GetTypeFromCLSID(
            new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"))!)!;
        bool trusted = false;
        foreach (dynamic connection in manager.GetNetworkConnections())
        {
            if ((int)connection.GetNetwork().GetCategory() != 1) return null;
            trusted = true;
        }
        if (!trusted) return null;

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up ||
                nic.NetworkInterfaceType is not (NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet))
                continue;
            var props = nic.GetIPProperties();
            if (!props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork)) continue;
            foreach (var ip in props.UnicastAddresses)
            {
                if (ip.Address.GetAddressBytes() is [192,168,_,_] or [10,_,_,_] or [172,>=16 and <=31,_,_])
                    return new(ip.Address, ip.IPv4Mask);
            }
        }
        return null;
    }
}

static class Receiver
{
    public const int Port = 49371;
    const int Limit = 64 * 1024 * 1024;
    public static WebApplication Create(Lan lan, int port, Func<string> key, Func<Photo, bool> receive)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions {
            Args = [], ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => {
            k.Listen(lan.Address, port);
            k.Limits.MaxRequestBodySize = Limit;
            k.Limits.MaxConcurrentConnections = 12;
            k.AddServerHeader = false;
        });
        var app = builder.Build();
        using var reader = new StreamReader(typeof(Receiver).Assembly.GetManifestResourceStream("WinDrop.Send.html")!);
        string page = reader.ReadToEnd();
        app.Use(async (context, next) => {
            if (!lan.Includes(context.Connection.RemoteIpAddress) ||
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
        var slots = new SemaphoreSlim(2);
        app.MapPost("/upload/{token}", async (HttpContext ctx, string token) => {
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(key())))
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
