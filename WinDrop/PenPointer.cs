using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace WinDrop;

// Use a real alpha cursor so its outline is independent of the pixels underneath.
sealed class PenPointer : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct IconInfo
    {
        public int IsIcon, X, Y;
        public IntPtr Mask, Color;
    }
    [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr icon,out IconInfo info);
    [DllImport("user32.dll")] static extern IntPtr CreateIconIndirect(ref IconInfo info);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] static extern bool DestroyCursor(IntPtr cursor);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

    readonly IntPtr handle;
    public Cursor Cursor { get; }

    public PenPointer()
    {
        int n=SystemInformation.CursorSize.Width;
        float s=n/32f;
        using var bitmap=new Bitmap(n,n);
        using(var g=Graphics.FromImage(bitmap))
        {
            g.ScaleTransform(s,s);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            Point[] body=[new(3,28),new(5,20),new(22,3),new(28,9),new(11,26)];
            using var outline=new Pen(Color.White,4) {LineJoin=LineJoin.Round};
            g.DrawPolygon(outline,body);
            g.FillPolygon(Brushes.Black,body);
            g.FillPolygon(Brushes.White,new Point[]{new(6,25),new(7,21),new(10,24)});
            using var band=new Pen(Color.White,1.6f);
            g.DrawLine(band,19,6,25,12);
            g.DrawLine(Pens.White,8,20,18,10);
        }
        var icon=bitmap.GetHicon();
        try
        {
            if(!GetIconInfo(icon,out var info)) throw new System.ComponentModel.Win32Exception();
            try
            {
                info.IsIcon=0;
                info.X=(int)Math.Round(3*s);
                info.Y=(int)Math.Round(28*s);
                handle=CreateIconIndirect(ref info);
            }
            finally { DeleteObject(info.Mask); DeleteObject(info.Color); }
        }
        finally { DestroyIcon(icon); }
        Cursor=handle!=IntPtr.Zero ? new Cursor(handle) : Cursors.Arrow;
    }

    public void Dispose()
    {
        if(handle==IntPtr.Zero) return;
        Cursor.Dispose();
        DestroyCursor(handle);
    }
}
