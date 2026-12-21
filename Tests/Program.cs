using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Keys=System.Windows.Forms.Keys;
using WinDrop;
using System.Net;

if(args.Contains("--perf")) { var run=new Thread(Performance.Run); run.SetApartmentState(ApartmentState.STA); run.Start(); run.Join(); return; }
if(args.Contains("--toast-test")) { var thread=new Thread(ToastTest.Run); thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join(); return; }
var lan = new Lan(IPAddress.Loopback,IPAddress.Parse("255.255.255.0"));
if(lan.Includes(IPAddress.Parse("127.0.1.1"))) throw new Exception("Subnet");
var home=Guid.NewGuid();
var other=Guid.NewGuid();
var homeLan=new Lan(IPAddress.Parse("192.168.1.5"),lan.Mask);
var trusted=new Lan.Link(home,Guid.NewGuid(),1,homeLan,"home",false);
var office=new Lan.Link(other,Guid.NewGuid(),0,lan,"work",true);
var domain=office with {Category=2};
var now=DateTimeOffset.UtcNow;
var approval=new Lan.Grant(office,now.AddHours(1));
if(Lan.Select([office,trusted],null,now)!=trusted ||
    Lan.Select([office,domain],null,now)!=null ||
    Lan.Select([office],approval,now)!=office ||
    Lan.Select([office],approval,now.AddHours(1))!=null ||
    Lan.Select([domain],approval,now)!=null ||
    Lan.Select([domain],new(domain,now.AddHours(1)),now)!=domain ||
    Lan.Select([office with {Profile=Guid.NewGuid()}],approval,now)!=null ||
    Lan.Select([],approval,now)!=null) throw new Exception("Network consent");
Console.WriteLine("PASS: private default, public/domain opt-in, roaming and expiry");
if(args.Contains("--network-test"))
{
    var live=Lan.Find();
    foreach(var link in live) Console.WriteLine(link.Label);
    if(live.Length==0) throw new Exception("Missing live adapters");
}
var inbox=new Inbox();
var temp=Directory.CreateTempSubdirectory("WinDropSecure-");
try
{
    using var cert=LocalTls.Open(temp.FullName,lan.Address);
    using var again=LocalTls.Open(temp.FullName,lan.Address);
    if(cert.Root.HasPrivateKey || cert.Fingerprint!=again.Fingerprint || !again.Server.HasPrivateKey)
        throw new Exception("TLS storage");
    var clock=new TestClock();
    var phones=new Pairings(temp.FullName,clock);
    var stale=phones.Invite();
    clock.Advance();
    if(phones.Exchange(stale)!=null) throw new Exception("Expired invitation");
    bool open=true;
    await using var app=Receiver.Create(lan,0,again.Server,phones,inbox.Add,()=>open);
    await app.StartAsync();
    var address=new Uri(app.Urls.Single());
    if(address.Scheme!="https") throw new Exception("Non TLS");
    using var handler=new SocketsHttpHandler { UseProxy=false };
    handler.SslOptions.CertificateChainPolicy=new X509ChainPolicy {
        TrustMode=X509ChainTrustMode.CustomRootTrust,RevocationMode=X509RevocationMode.NoCheck,
        CustomTrustStore={ cert.Root }};
    using var client=new HttpClient(handler) { BaseAddress=address };
    using var plain=new HttpClient(new HttpClientHandler{UseProxy=false});
    try
    {
        var resp=await plain.GetAsync(new UriBuilder(address){Scheme="http"}.Uri);
        if(resp.IsSuccessStatusCode) throw new Exception("Plaintext served");
    }
    catch(HttpRequestException) { }
    var invite=phones.Invite();
    using var paired=await client.PostAsync("/pair/"+invite,null);
    var key=(await paired.Content.ReadFromJsonAsync<Dictionary<string,string>>())!["token"];
    if((await client.PostAsync("/pair/"+invite,null)).StatusCode!=HttpStatusCode.Forbidden ||
        !new Pairings(temp.FullName).Accept(key)) throw new Exception("One-time code/persistence");
    var reused=phones.Invite();
    using var confirm=new HttpRequestMessage(HttpMethod.Post,"/check/"+key);
    confirm.Headers.Add("X-WinDrop-Invite",reused);
    if(!(await client.SendAsync(confirm)).IsSuccessStatusCode || phones.Exchange(reused)!=null)
        throw new Exception("Returning phone left QR active");
    var another=phones.Exchange(phones.Invite())!;
    if(File.ReadAllText(Path.Combine(temp.FullName,"phones.json")).Contains(key))
        throw new Exception("Plaintext token persisted");
    open=false;
    if((await client.GetAsync("/")).StatusCode!=HttpStatusCode.Forbidden) throw new Exception("Grant ended");
    open=true;
    Console.WriteLine("PASS: HTTPS chain and IP, no HTTP, DPAPI reload, expiring one-use QR, stored credentials, closed grant");
    if(!(await client.GetStringAsync("/")).Contains("Choose photos")) throw new Exception("Page");
    var signed=await client.GetByteArrayAsync("/install/Send%20to%20PC.shortcut");
    if(!signed.AsSpan().StartsWith("AEA1"u8)) throw new Exception("Shortcut download");
    var png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
    async Task Check(string token, byte[] data,int status)
    {
        using var content=new ByteArrayContent(data);
        if(token==another) content.Headers.Add("X-WinDrop-Name",Uri.EscapeDataString("../Café 42.png"));
        using var response=await client.PostAsync("/upload/"+token,content);
        if((int)response.StatusCode!=status) throw new Exception(response.ToString());
    }
    await Check("wrong",png,403);
    await Check(key,new byte[40],415);
    await Check(key,[],415);
    await Check(key,png,200);
    phones.Revoke(phones.List()[0]);
    await Check(key,png,403);
    key=another;
    await Check(key,png,200);
    var received=inbox.List();
    if(received.Length!=2 || received.Any(p=>p.Extension!=".png" || !p.Bytes.SequenceEqual(png)))
        throw new Exception("Photo data");
    if(received[1].FileName!="Café 42.png" || !received[0].FileName.StartsWith("WinDrop-"))
        throw new Exception("Filename transport or fallback");
    using var image=await received[0].Decode();
    if(image.Width!=1 || image.Height!=1) throw new Exception("Preview dimensions");
    for(int i=2;i<40;i++) inbox.Add(new Photo(png,".png"));
    await Check(key,png,507);
    inbox.Clear();
    if(inbox.List().Length!=0) throw new Exception("Clear");
    await Check(key,png,200);
    Console.WriteLine("PASS: page, shortcut, subnet, auth, rotation, invalid files, memory uploads, byte equality, preview, capacity and clearing");
}

finally { temp.Delete(true); }

if(args.Contains("--preview-test"))
{
    Exception? failure=null;
    var ui=new Thread(()=>
    {
        try
        {
            if(args.Contains("--dpi")) {
                System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.SystemAware);
                System.Windows.Forms.Application.EnableVisualStyles();
            }
            using(var menu=new TrayMenu())
            {
                Console.WriteLine("DPI "+menu.DeviceDpi);
                menu.NewInvitation=()=>new string('a',48);
                menu.Ready(IPAddress.Loopback);
                menu.Startup.Checked=true;
                menu.Show(new System.Drawing.Point(100,100));
                menu.Pair.ShowDropDown();
                var host=menu.Pair.DropDownItems.OfType<System.Windows.Forms.ToolStripControlHost>().Single();
                var qr=(System.Windows.Forms.PictureBox)host.Control;
                if(!menu.Pair.DropDown.Visible || !qr.Visible || qr.Image==null ||
                    qr.Width<qr.Image.Width || qr.Height<qr.Image.Height ||
                    !menu.Startup.Visible || !menu.Export.Enabled || !menu.Devices.Visible || !menu.Office.Visible || !menu.ExitItem.Visible)
                    throw new Exception("Tray menu or pairing code clipped");
                if(args.Contains("--render"))
                {
                    void Render(System.Windows.Forms.Control c,string name)
                    {
                        using var bmp=new System.Drawing.Bitmap(c.Width,c.Height);
                        c.DrawToBitmap(bmp,c.ClientRectangle);
                        bmp.Save("work/"+name+".png",System.Drawing.Imaging.ImageFormat.Png);
                    }
                    Render(menu,"menu");
                    Render(menu.Pair.DropDown,"pair");
                }
                if(args.Contains("--render")){
                    menu.Pair.HideDropDown();
                    menu.Recent.Text="Last received at 14:34:07";
                    menu.Recent.Visible=true;
                    menu.Photos.Enabled=true;
                    menu.Font=new System.Drawing.Font("Segoe UI",12.5f);
                    menu.Ready(IPAddress.Parse("192.168.100.200"),"Domain",now.AddHours(1));
                    menu.PerformLayout();
                    using var scaled=new System.Drawing.Bitmap(menu.Width,menu.Height);
                    menu.DrawToBitmap(scaled,menu.ClientRectangle);
                    scaled.Save("work/scaled.png",System.Drawing.Imaging.ImageFormat.Png);
                }
                menu.Pause("Offline");
                if(menu.Pair.Enabled || qr.Image!=null || menu.Pair.DropDown.Visible)
                    throw new Exception("Offline pairing");
                menu.Close();
                Console.WriteLine("PASS: tray menu, pairing QR layout and offline state");
            }
            Photo MakePhoto(int width)
            {
                using var source=new System.Drawing.Bitmap(width,200);
                using var g=System.Drawing.Graphics.FromImage(source);
                g.Clear(System.Drawing.Color.SandyBrown);
                using var buffer=new MemoryStream();
                source.Save(buffer,System.Drawing.Imaging.ImageFormat.Png);
                return new Photo(buffer.ToArray(),".png","Sample.png");
            }
            var batch=new Inbox();
            var first=MakePhoto(320);
            var second=MakePhoto(400);
            var third=MakePhoto(480);
            batch.Add(first);
            batch.Add(second);
            batch.Add(third);
            var copies=new List<int>();
            using var preview=new Preview(null,batch,image=>copies.Add(image.Width));
            using var timeout=new System.Windows.Forms.Timer { Interval=100 };
            var keys=new[]{Keys.Right,Keys.Right,Keys.Right,Keys.Control|Keys.Z,Keys.Control|Keys.Z,Keys.Control|Keys.Z,Keys.Control|Keys.Z,Keys.Left,Keys.Escape};
            var widths=new[]{400,480,320,120,400,200,400,400,320};
            int ticks=0, step=0;
            timeout.Tick+=(_,_)=>{
                var box=preview.Controls.OfType<PhotoView>().Single();
                var bar=preview.Controls.OfType<System.Windows.Forms.ToolStrip>().Single(b=>b.Dock==System.Windows.Forms.DockStyle.Top);
                if(box.Image==null && ticks++<50) return;
                ticks=0;
                if(box.Image?.Width!=widths[step] || bar.Items.Count!=11 || !bar.Items[1].Enabled ||
                   bar.Items[0].Image==null || bar.Items[1].Image==null || box.Top<bar.Bottom ||
                   !copies.SequenceEqual(new[]{400}))
                {
                    failure=new Exception($"Preview, navigation or copy failed at step {step}");
                    preview.Close();
                    return;
                }
                if(step==4 && ((System.Drawing.Bitmap)box.Image!).GetPixel(200,100).ToArgb()!=MarkerPalette.Colors[20].ToArgb())
                    failure=new Exception("Edits lost on navigation");
                if(step==4)
                {
                    using var pngStream=new MemoryStream();
                    box.Image!.Save(pngStream,System.Drawing.Imaging.ImageFormat.Png);
                    pngStream.Position=0;
                    using var exported=new System.Drawing.Bitmap(pngStream);
                    if(exported.GetPixel(200,100).ToArgb()!=MarkerPalette.Colors[20].ToArgb())
                        failure=new Exception("Edited PNG");
                }
                if(step==7 && (second.Edits.Count!=0 || ((System.Drawing.Bitmap)box.Image!).GetPixel(200,100).ToArgb()!=System.Drawing.Color.SandyBrown.ToArgb()))
                    failure=new Exception("Undo");
                if(step==0)
                {
                    bar.Items["Zoom in"]!.PerformClick();
                    if(box.Zoom!=1.25 || box.Fitting) failure=new Exception("Zoom in");
                    bar.Items["Zoom out"]!.PerformClick();
                    if(box.Zoom!=1) failure=new Exception("Zoom out");
                    bar.Items["Zoom in"]!.PerformClick();
                    bar.Items["Actual size"]!.PerformClick();
                    if(box.Zoom!=1) failure=new Exception("Actual size");
                    bar.Items["Fit"]!.PerformClick();
                    if(!box.Fitting || box.Zoom!=box.FitScale) failure=new Exception("Fit");
                    try { EditTests.Check(box,bar,preview); }
                    catch(Exception ex) { failure=ex; }
                    try { EditTests.CropCheck(box,bar,preview,args.Contains("--render")); }
                    catch(Exception ex) { failure=ex; preview.Close(); return; }
                    if(args.Contains("--render"))
                    {
                        using var shot=new System.Drawing.Bitmap(preview.Width,preview.Height);
                        preview.DrawToBitmap(shot,new System.Drawing.Rectangle(0,0,shot.Width,shot.Height));
                        shot.Save("work/preview.png",System.Drawing.Imaging.ImageFormat.Png);
                        preview.Width=preview.MinimumSize.Width;
                        preview.PerformLayout();
                        bar.PerformLayout();
                        using var compact=new System.Drawing.Bitmap(preview.Width,preview.Height);
                        preview.DrawToBitmap(compact,new System.Drawing.Rectangle(0,0,compact.Width,compact.Height));
                        compact.Save("work/compact.png",System.Drawing.Imaging.ImageFormat.Png);
                        foreach(int width in new[]{456,460,480,510,520,540,550,560,570,580,620,680,720,768,900,1200})
                        {
                            preview.Width=width;
                            if(width==1200)
                            {
                                using var large=new System.Drawing.Bitmap(preview.Width,preview.Height);
                                preview.DrawToBitmap(large,new System.Drawing.Rectangle(0,0,large.Width,large.Height));
                                large.Save("work/large.png",System.Drawing.Imaging.ImageFormat.Png);
                            }
                            if(width==620)
                            {
                                bar.Items["Save"]!.Text="Bild speichern";
                                bar.Items["Copy"]!.Text="In Zwischenablage kopieren";
                                bar.Items["Marker"]!.Text="[Måřķéř mit Farbe]";
                            }
                            if(width==900)
                            {
                                bar.Items["Save"]!.Text="Save";
                                bar.Items["Copy"]!.Text="Copy";
                                bar.Items["Marker"]!.Text="Marker";
                            }
                            foreach(var strip in preview.Controls.OfType<System.Windows.Forms.ToolStrip>())
                                if(strip.Items.Cast<System.Windows.Forms.ToolStripItem>().Any(i=>i.Available && (i.IsOnOverflow || i.Bounds.Right>strip.Width)))
                                    failure=new Exception($"Toolbar overflow at {width} on {strip.Dock}: "+string.Join(",",strip.Items.Cast<System.Windows.Forms.ToolStripItem>().Select(i=>$"{i.Name} {i.Text} {i.Available} {i.Bounds} {i.IsOnOverflow}")));
                        }
                    }
                }
                typeof(Preview).GetMethod("ProcessCmdKey",System.Reflection.BindingFlags.Instance|
                    System.Reflection.BindingFlags.NonPublic)!.Invoke(preview,new object[]{new System.Windows.Forms.Message(),keys[step++]});
            };
            preview.Shown+=(_,_)=>timeout.Start();
            preview.Display(second,true);
            System.Windows.Forms.Application.Run(preview);
            if(!batch.List().SequenceEqual(new[]{second,third})) throw new Exception("Wrong photo removed on close");
        }
        catch(Exception ex){failure=ex;}
    });
    ui.SetApartmentState(ApartmentState.STA);
    ui.Start();
    ui.Join();
    if(failure!=null) throw failure;
    Console.WriteLine("PASS: edit persistence, undo, PNG, preview, notification auto-copy, both arrows, wraparound, clipboard unchanged during browsing, Esc removal");
}












sealed class TestClock : TimeProvider
{
    DateTimeOffset instant=DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow()=>instant;
    public void Advance()=>instant=instant.AddMinutes(6);
}
