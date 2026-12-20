using Microsoft.Toolkit.Uwp.Notifications;
using WinDrop;

static class ToastTest
{
    [STAThread]
    public static void Run()
    {
        var inbox=new Inbox();
        using var bitmap=new System.Drawing.Bitmap(210,130);
        using var g=System.Drawing.Graphics.FromImage(bitmap);
        g.Clear(System.Drawing.Color.Teal);
        using var ms=new MemoryStream();
        bitmap.Save(ms,System.Drawing.Imaging.ImageFormat.Png);
        var photo=new Photo(ms.ToArray(),".png");
        inbox.Add(photo);
        using var dispatcher=new System.Windows.Forms.Control();
        _=dispatcher.Handle;
        using var timeout=new System.Windows.Forms.Timer { Interval=65000 };
        timeout.Tick+=(_,_)=>System.Windows.Forms.Application.ExitThread();
        timeout.Start();
        using var preview=new Preview(null,inbox,_=>{
            Console.WriteLine("Copy called; visible="+previewShown());
            timeout.Interval=8000;
        });
        bool previewShown()=>System.Windows.Forms.Application.OpenForms.OfType<Preview>().Any(p=>p.IsShownOnDesktop);
        ToastNotificationManagerCompat.OnActivated+=a=>{
            Console.WriteLine("Activated");
            if(ToastArguments.Parse(a.Argument).TryGetValue("photo",out string id) && id==photo.Id)
                dispatcher.BeginInvoke(()=>preview.Display(photo,true));
        };
        new ToastContentBuilder().AddArgument("photo",photo.Id).AddText("WinDrop click test").AddText("Preview test image").SetToastDuration(ToastDuration.Long).Show(t=>t.Tag=photo.Id[..16]);
        Console.WriteLine("Test notification sent");
        System.Windows.Forms.Application.Run();
        ToastNotificationManagerCompat.History.Clear();
    }
}
