using Microsoft.AspNetCore.Builder;
using Microsoft.Win32;
using Microsoft.Toolkit.Uwp.Notifications;
using System.Security.Cryptography;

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
    readonly string keyPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinDrop", "key");
    readonly NotifyIcon tray = new() { Text = "WinDrop", Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) };
    readonly System.Windows.Forms.Timer timer = new() { Interval = 5000 };
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    volatile string secret = "";
    WebApplication? server;
    Lan? current;
    bool changing, quitting;

    public TrayApp()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(keyPath)!);
        secret = File.Exists(keyPath) ? File.ReadAllText(keyPath) : "";
        if (secret.Length!=32 || !secret.All(char.IsAsciiHexDigitLower)) Rotate();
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
        menu.NewCode.Click+=(_,_)=>Rotate();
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
    void Rotate()
    {
        if (secret.Length==32 && secret.All(char.IsAsciiHexDigitLower) && MessageBox.Show("Replace your link? Existing shortcuts will need the new URL.",
            "WinDrop",MessageBoxButtons.OKCancel)!=DialogResult.OK) return;
        string next = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        try { File.WriteAllText(keyPath,next); }
        catch(Exception ex) when(secret.Length==32) { MessageBox.Show(ex.Message,"WinDrop pairing"); return; }
        secret=next;
        if(current!=null) menu.Ready(current.Address,secret);
    }
    async Task RefreshNetwork()
    {
        if(changing || quitting) return;
        changing=true;
        try
        {
            Lan? next;
            try { next=Lan.Find(); } catch { next=null; }
            if(next!=null && next==current) return;
            current=null;
            menu.Pause("Connect to a private network");
            if(server!=null) { await server.DisposeAsync(); server=null; }
            if(next==null || quitting) return;
            server=Receiver.Create(next,Receiver.Port,()=>secret,Receive);
            await server.StartAsync();
            menu.Ready(next.Address,secret);
            current=next;
        }
        catch(Exception ex) { menu.Pause(ex.GetBaseException().Message); }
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
            dispatcher.Dispose();
        }
        base.Dispose(disposing);
    }
}
