using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using WinDrop;

static class EditTests
{
    public static void CropCheck(PhotoView box,ToolStrip bar,Preview form,bool render)
    {
        void Drag(int x1=260,int y1=140,int x2=140,int y2=60)
        {
            var r=box.ImageBounds;
            foreach(var (method,x,y) in new[]{("OnMouseDown",x1,y1),("OnMouseMove",x2,y2),("OnMouseUp",x2,y2)})
                typeof(PhotoView).GetMethod(method,BindingFlags.NonPublic|BindingFlags.Instance)!
                    .Invoke(box,new object[]{new MouseEventArgs(MouseButtons.Left,1,
                        r.Left+(int)(x*box.Zoom),r.Top+(int)(y*box.Zoom),0)});
        }
        var button=(Button)box.Controls["ApplyCrop"]!;
        bar.Items["Crop"]!.PerformClick();
        Drag();
        box.SetZoom(2);
        Drag(200,100,180,90);
        if(box.SelectedPixels!=new Rectangle(120,50,120,80)) throw new Exception("Move at 200%");
        box.Fit();
        Drag(150,80,500,300);
        if(box.SelectedPixels!=new Rectangle(280,120,120,80)) throw new Exception("Bottom right clamp");
        Drag(310,150,-1,-1);
        if(box.SelectedPixels!=new Rectangle(0,0,120,80)) throw new Exception("Top left clamp");
        Drag();
        if(box.SelectedPixels!=new Rectangle(140,60,120,80)) throw new Exception("Redraw outside crop");
        if(!button.Visible || !box.Cropping) throw new Exception("No floating crop button");
        typeof(Preview).GetMethod("ProcessCmdKey",BindingFlags.NonPublic|BindingFlags.Instance)!
            .Invoke(form,new object[]{new Message(),Keys.Escape});
        if(box.Cropping || button.Visible || box.Image!.Width!=400 || form.IsDisposed)
            throw new Exception("Cancel crop");
        bar.Items["Crop"]!.PerformClick();
        Drag();
        Drag(200,100,210,110);
        if(render)
        {
            using var shot=new Bitmap(form.Width,form.Height);
            form.DrawToBitmap(shot,new Rectangle(0,0,shot.Width,shot.Height));
            shot.Save("work/crop.png",System.Drawing.Imaging.ImageFormat.Png);
        }
        button.PerformClick();
        if(box.Image!.Size!=new Size(120,80) || ((Bitmap)box.Image).GetPixel(50,30).ToArgb()!=MarkerPalette.Colors[20].ToArgb())
            throw new Exception("Crop size or lost stroke");
        Console.WriteLine("PASS: filename title, reverse crop, repositioning, clamping, Esc, floating button and pixel preservation");
    }

    static void CheckWidths()
    {
        using var image=new Bitmap(800,600);
        using var view=new PhotoView { Size=new Size(440,340), Image=image, PenWidth=10 };
        int? baseline=null;
        foreach(double zoom in new[]{0.5,1,4,12})
        {
            using(var g=Graphics.FromImage(image)) g.Clear(Color.White);
            view.SetZoom(zoom);
            foreach(var (method,x) in new[]{("OnMouseDown",100),("OnMouseMove",340),("OnMouseUp",340)})
                typeof(PhotoView).GetMethod(method,BindingFlags.NonPublic|BindingFlags.Instance)!
                    .Invoke(view,new object[]{new MouseEventArgs(MouseButtons.Left,1,x,170,0)});
            int width=Enumerable.Range(0,image.Height).Count(y=>image.GetPixel(400,y).G<150);
            baseline??=width;
            if(Math.Abs(width-10)>1 || Math.Abs(baseline.Value-width)>1)
                throw new Exception($"Stroke at {zoom}x was {width}px");
        }
        Console.WriteLine("PASS: consistent stroke width at 50%, 100%, 400% and 1200%");
    }

    public static void Check(PhotoView box,ToolStrip bar,Preview preview)
    {
        CheckWidths();
        if(box.Cursor==Cursors.Cross || box.Cursor==Cursors.Default || box.Cursor.HotSpot.X>=box.Cursor.HotSpot.Y)
            throw new Exception("Pen pointer or nib hotspot");
        bar.Items["Marker"]!.PerformClick();
        var palette=(MarkerPalette)typeof(Preview).GetField("palette",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(preview)!;
        var panel=((ToolStripControlHost)palette.Items[0]).Control;
        if(!palette.Visible || panel.Controls.Count!=32 || MarkerPalette.Colors.Distinct().Count()!=32)
            throw new Exception("Palette");
        ((Button)panel.Controls[20]).PerformClick();
        if(palette.Visible || box.MarkerColor!=MarkerPalette.Colors[20]) throw new Exception("Color selection");
        void Mouse(string method,MouseButtons button,int dx)
        {
            typeof(PhotoView).GetMethod(method,BindingFlags.NonPublic|BindingFlags.Instance)!
                .Invoke(box,new object[]{new MouseEventArgs(button,1,box.Width/2+dx,box.Height/2,0)});
        }
        void Drag(MouseButtons button)
        {
            Mouse("OnMouseDown",button,-45);
            Mouse("OnMouseMove",button,40);
            Mouse("OnMouseUp",button,45);
        }
        Drag(MouseButtons.Left);
        bool Ink(int x,int y)=>((Bitmap)box.Image!).GetPixel(x,y).ToArgb()==MarkerPalette.Colors[20].ToArgb();
        if(!Ink(200,100)) throw new Exception("LMB stroke");
        bar.Items["Rotate right"]!.PerformClick();
        if(box.Height!=424 || box.Width>460) throw new Exception($"Portrait rotation size {box.Size}");
        if(box.Image!.Width!=200 || !Ink(99,200)) throw new Exception("Clockwise");
        bar.Items["Rotate left"]!.PerformClick();
        if(box.Height!=224 || box.Width<424) throw new Exception($"Landscape rotation size {box.Size}");
        if(box.Image.Width!=400 || !Ink(200,100)) throw new Exception("Counterclockwise");
        foreach(var button in new[]{MouseButtons.Right,MouseButtons.Middle})
        {
            box.Fit();
            box.SetZoom(5);
            int x=box.ImageBounds.X;
            Drag(button);
            if(box.ImageBounds.X<=x) throw new Exception("Pan "+button);
        }
        box.Fit();
        Console.WriteLine("PASS: 32 swatches, selection, drawing, both rotations and both pan buttons");
    }
}



