using System.Drawing;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Forms;
using WinDrop;

static class Performance
{
    public static void Run()
    {
        using var sample=new Bitmap(4032,3024);
        using var output=new MemoryStream();
        using(var g=Graphics.FromImage(sample))
        {
            g.Clear(Color.CornflowerBlue);
            for(int i=0;i<4000;i+=8) g.DrawLine(Pens.White,i,0,0,i);
        }
        sample.Save(output,ImageFormat.Jpeg);
        var photos=Enumerable.Range(0,3).Select(i=>new Photo(output.ToArray(),".jpg")).ToArray();
        var inbox=new Inbox();
        foreach(var photo in photos) inbox.Add(photo);
        using var form=new Preview(null,inbox);
        form.ClientSize=new Size(1320,890);
        var view=form.Controls.OfType<PhotoView>().Single();
        var timer=new System.Windows.Forms.Timer { Interval=10 };
        int page=0;
        var sw=Stopwatch.StartNew();
        timer.Tick+=(_,_)=>{
            if(view.Image==null) return;
            timer.Stop();
            view.Update();
            Console.WriteLine($"Page {page}: {sw.Elapsed.TotalMilliseconds:F1} ms");
            if(page==0)
            {
                void Mouse(string name,int x)
                {
                    typeof(PhotoView).GetMethod(name,BindingFlags.NonPublic|BindingFlags.Instance)!
                        .Invoke(view,new object[]{new MouseEventArgs(MouseButtons.Left,1,x,350,0)});
                    view.Update();
                }
                Mouse("OnMouseDown",300);
                sw.Restart();
                for(int i=1;i<=16;i++) Mouse("OnMouseMove",300+i*12);
                Console.WriteLine($"Draw: {sw.Elapsed.TotalMilliseconds/16:F2} ms per move");
                Mouse("OnMouseUp",492);
            }
            if(++page==6){ form.Close(); return; }
            sw.Restart();
            form.Display(photos[page%3]);
            if(view.Image!=null){view.Update();Console.WriteLine($"Synchronous redraw: {sw.Elapsed.TotalMilliseconds:F2} ms");}
            timer.Start();
        };
        form.Shown+=(_,_)=>timer.Start();
        form.Display(photos[0]);
        Application.Run(form);
        timer.Dispose();
    }
}
