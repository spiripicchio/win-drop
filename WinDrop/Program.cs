using Microsoft.AspNetCore.Builder;
using Microsoft.Win32;
using Microsoft.Toolkit.Uwp.Notifications;


namespace WinDrop;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(true, @"Local\WinDrop.PhotoReceiver", out bool first);
        if (!first) { MessageBox.Show("WinDrop is running. Right-click its tray icon for options."); return; }
        ApplicationConfiguration.Initialize();
        using var app = new TrayApp();
        Application.Run(app);
    }
}

sealed class TrayApp : ApplicationContext
{
    readonly Inbox inbox = new();
    readonly TrayMenu menu = new();
    readonly Control dispatcher = new();
    Preview? preview;
    bool useToasts;
    Photo? fallback;
    readonly string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WinDrop");
    readonly Pairings phones;
    LocalTls? tls;
    Lan.Link[] links=[];
    volatile Lan.Grant? permission;
    volatile Lan.Link? current;
    readonly NotifyIcon tray = new() { Text = "WinDrop", Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) };
    readonly System.Windows.Forms.Timer timer = new() { Interval = 5000 };
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    WebApplication? server;
    bool changing, quitting;

    public TrayApp()
    {
        phones=new Pairings(folder);
        menu.NewInvitation=phones.Invite;
        menu.Export.Click+=(_,_)=>ExportCertificate();
        menu.Devices.DropDownOpening+=(_,_)=>ShowDevices();
        menu.Devices.DropDownItems.Add("No phones paired");
        menu.Office.DropDownOpening+=(_,_)=>ShowNetworks();
        menu.Office.DropDownItems.Add("Checking networks…");
        using var run = Registry.CurrentUser.OpenSubKey(RunKey);
        menu.Startup.Checked = run?.GetValue("WinDrop") != null;
        menu.Startup.Click += (_,_) => {
            try
            {
                using var r = Registry.CurrentUser.CreateSubKey(RunKey);
                if (menu.Startup.Checked) r.DeleteValue("WinDrop",false);
                else r.SetValue("WinDrop", $"\"{Application.ExecutablePath}\" --tray");
                menu.Startup.Checked=!menu.Startup.Checked;
            }
            catch(Exception ex) { MessageBox.Show(ex.Message,"WinDrop startup"); }
        };
        menu.ExitItem.Click+=(_,_)=>ExitThread();
        tray.ContextMenuStrip=menu;
        tray.BalloonTipClicked += (_,_)=>{ if(fallback!=null) OpenPhoto(fallback,true); };
        _ = dispatcher.Handle; // Marshal receiver and toast callbacks onto the tray thread.
        try
        {
            ToastNotificationManagerCompat.OnActivated += activation => {
                if(!quitting) dispatcher.BeginInvoke(()=>ActivatePhoto(activation.Argument));
            };
            useToasts=true;
            ToastNotificationManagerCompat.History.Clear();
        }
        catch { useToasts=false; }
        tray.Visible=true;
        timer.Tick += async (_,_)=>await RefreshNetwork();
        dispatcher.BeginInvoke(async ()=>{ timer.Start(); await RefreshNetwork(); });
    }

    void ActivatePhoto(string argument)
    {
        if(quitting) return;
        var args=ToastArguments.Parse(argument);
        if(args.TryGetValue("photo",out string id) && inbox.List().FirstOrDefault(p=>p.Id==id) is Photo photo)
            OpenPhoto(photo,true);
        else
            MessageBox.Show("This photo is no longer in memory. Send it again from your phone.",
                "WinDrop",MessageBoxButtons.OK,MessageBoxIcon.Information);
    }

    void OpenPhoto(Photo photo, bool autoCopy=false)
    {
        if(!inbox.List().Contains(photo)) return;
        if(preview==null || preview.IsDisposed)
        {
            preview=new Preview(tray.Icon,inbox);
            preview.PhotoDismissed+=id=>{
                if(useToasts) try { ToastNotificationManagerCompat.History.Remove(id[..16]); } catch { }
            };
            preview.FormClosed+=(_,_)=>{
                preview=null;
                if(fallback!=null && !inbox.List().Contains(fallback)) fallback=null;
                UpdateMenu();
            };
        }
        preview.Display(photo,autoCopy);
    }

    void ClearPhotos()
    {
        if(MessageBox.Show("Remove all photos from memory? Unsaved pictures will be lost from WinDrop.",
            "WinDrop",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning)!=DialogResult.OK) return;
        preview?.Close();
        fallback=null;
        inbox.Clear();
        menu.Recent.Visible=false;
        UpdateMenu();
        ClearNotifications();
    }

    void ClearNotifications()
    {
        if(useToasts) try { ToastNotificationManagerCompat.History.Clear(); } catch { }
    }

    void UpdateMenu()
    {
        var photos=menu.Photos;
        while(photos.DropDownItems.Count>0) photos.DropDownItems[0].Dispose();
        var items=inbox.List();
        preview?.UpdateTitle();
        photos.Enabled=items.Length>0;
        photos.Text=items.Length>0 ? $"Recent photos ({items.Length})" : "Recent photos";
        foreach(var item in items.Reverse())
            photos.DropDownItems.Add(item.Label,null,(_,_)=>OpenPhoto(item));
        photos.DropDownItems.Add(new ToolStripSeparator());
        photos.DropDownItems.Add("Clear photos…",null,(_,_)=>ClearPhotos());
    }

    bool Receive(Photo photo)
    {
        if(quitting || !inbox.Add(photo)) return false;
        dispatcher.BeginInvoke(()=> {
            if(quitting || !inbox.List().Contains(photo)) return;
            menu.Recent.Text=$"Last received at {photo.Time:T}";
            menu.Recent.Visible=true;
            UpdateMenu();
            if(useToasts)
            {
                try
                {
                    new ToastContentBuilder().AddArgument("photo",photo.Id)
                        .AddText("Photo received").AddText($"{photo.Label}  ·  Click to copy and preview")
                        .Show(toast=>toast.Tag=photo.Id[..16]);
                    return;
                }
                catch { useToasts=false; }
            }
            fallback=photo;
            tray.ShowBalloonTip(5000,"Photo received","Click to copy and preview the latest photo",ToolTipIcon.Info);
        });
        return true;
    }
    void ExportCertificate()
    {
        if(tls==null || current==null) return;
        var active=tls;
        using var dialog=new SaveFileDialog {
            Filter="Public certificate (*.cer)|*.cer",
            FileName=$"WinDrop-{current.Network.Address}-{active.Fingerprint[..8]}.cer",
            OverwritePrompt=true };
        if(dialog.ShowDialog()!=DialogResult.OK || active!=tls) return;
        try
        {
            File.WriteAllBytes(dialog.FileName,active.Root.RawData);
            MessageBox.Show("Send only this .cer file to your iPhone through a trusted channel. Verify its SHA-256 fingerprint before trusting it. Get IT approval on managed devices."+
                $"\n\n{active.Fingerprint}\n\nInstall the profile, then go to Settings → General → About → Certificate Trust Settings. Enable full trust only for this verified WinDrop certificate. This changes trust across iOS."+
                "\n\nReturn to Pair iPhone and scan the QR code.","WinDrop certificate");
        }
        catch(Exception ex) { MessageBox.Show(ex.Message,"Certificate export failed"); }
    }

    void ShowDevices()
    {
        var items=menu.Devices.DropDownItems;
        items.Clear();
        var list=phones.List();
        if(list.Length==0) items.Add("No phones paired").Enabled=false;
        foreach(var phone in list)
            items.Add($"Revoke {phone.Id} · {phone.Created.LocalDateTime:g}",null,(_,_)=>Revoke(phone));
        items.Add("Revoke all and cancel QR code…",null,(_,_)=>Revoke(null));
    }

    void Revoke(Pairings.Device? phone)
    {
        string target=phone==null ? "all phones" : phone.Id;
        if(MessageBox.Show($"Revoke {target}? Affected shortcuts will need new links.","WinDrop",
            MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
        try { phones.Revoke(phone); }
        catch(Exception ex) { MessageBox.Show(ex.Message,"Could not revoke"); }
    }

    void ShowNetworks()
    {
        var items=menu.Office.DropDownItems;
        items.Clear();
        if(permission!=null)
            items.Add("Stop office access",null,async (_,_)=>{ permission=null; await RefreshNetwork(); });
        else
        {
            foreach(var link in links.Where(l=>!l.Private))
                items.Add("Allow for 1 hour · "+link.Label.Replace("&","&&"),null,async (_,_)=>{
                    var answer=MessageBox.Show(link.Label+
                        "\n\nThis network is not classified as Private. WinDrop will accept HTTPS connections from the local subnet for one hour or until this network changes or WinDrop exits."+
                        "\n\nUse only with permission. Do not share your pairing QR or private link. Firewall rules and Wi-Fi isolation may still block access. Continue?",
                        "Allow office access?",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2);
                    if(answer!=DialogResult.Yes || quitting) return;
                    permission=new Lan.Grant(link,DateTimeOffset.UtcNow.AddHours(1));
                    await RefreshNetwork();
                });
            if(items.Count==0) items.Add("No Public or domain network available").Enabled=false;
        }
    }

    async Task RefreshNetwork()
    {
        if(changing || quitting) return;
        changing=true;
        try
        {
            string reason="";
            try { links=Lan.Find(); }
            catch(Exception ex) { links=[]; reason="Network check failed: "+ex.GetBaseException().Message; }
            var now=DateTimeOffset.UtcNow;
            if(permission!=null && !permission.Valid(links,now)) permission=null;
            var next=Lan.Select(links,permission,now);
            if(next!=null && next==current && tls!=null && tls.Server.NotAfter.ToUniversalTime()>DateTime.UtcNow) return;
            current=null;
            phones.Cancel();
            if(reason=="") reason=links.Length==0 ? "No eligible local IPv4 network" : "Open Office access to allow HTTPS";
            menu.Pause(next==null ? reason : "Starting HTTPS");
            if(server!=null) { await server.DisposeAsync(); server=null; }
            tls?.Dispose();
            tls=null;
            if(next==null || quitting) return;
            tls=LocalTls.Open(folder,next.Network.Address);
            bool Permitted()=>current==next && (next.Private ||
                permission is { } grant && grant.Target==next && DateTimeOffset.UtcNow<grant.Until);
            server=Receiver.Create(next.Network,Receiver.Port,tls.Server,phones,Receive,Permitted);
            await server.StartAsync();
            current=next;
            menu.Ready(next.Network.Address,next.Kind,permission?.Until);
        }
        catch(Exception ex) { current=null; menu.Pause(ex.GetBaseException().Message); }
        finally { changing=false; }
    }

    protected override void ExitThreadCore()
    {
        quitting=true;
        timer.Stop();
        tray.Visible=false;
        ClearNotifications();
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing)
        {
            quitting=true;
            timer.Dispose();
            preview?.Dispose();
            tray.Dispose();
            menu.Dispose();
            server?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            tls?.Dispose();
            dispatcher.Dispose();
        }
        base.Dispose(disposing);
    }
}
