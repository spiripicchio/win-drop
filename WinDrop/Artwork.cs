using System.Drawing.Drawing2D;

namespace WinDrop;

static class Artwork
{
    public static readonly Color Ink=Color.FromArgb(41,40,38);
    public static Bitmap Icon(string name,int size=20)
    {
        var bmp=new Bitmap(size,size);
        using var g=Graphics.FromImage(bmp);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.ScaleTransform(size/24f,size/24f);
        using var p=new Pen(SystemInformation.HighContrast ? SystemColors.MenuText : Ink,1.5f*24/size)
            { LineJoin=LineJoin.Round, StartCap=LineCap.Round, EndCap=LineCap.Round };
        void Line(params Point[] pts)=>g.DrawLines(p,pts);
        void Box(int x,int y,int w,int h,int r=2)
        {
            using var path=new GraphicsPath();
            path.AddArc(x,y,r*2,r*2,180,90);
            path.AddArc(x+w-r*2,y,r*2,r*2,270,90);
            path.AddArc(x+w-r*2,y+h-r*2,r*2,r*2,0,90);
            path.AddArc(x,y+h-r*2,r*2,r*2,90,90);
            path.CloseFigure();
            g.DrawPath(p,path);
        }
        switch(name)
        {
            case "Save":
                Line(new(12,3),new(12,15)); Line(new(7,10),new(12,15),new(17,10));
                Line(new(3,15),new(3,20),new(21,20),new(21,15)); break;
            case "Copy":
                Box(8,8,13,13); Line(new(5,16),new(3,16),new(3,3),new(16,3),new(16,5)); break;
            case "Zoom in": case "Zoom out":
                Line(new(5,12),new(19,12));
                if(name=="Zoom in") Line(new(12,5),new(12,19)); break;
            case "Fit":
                Line(new(4,9),new(4,5),new(9,5)); Line(new(15,5),new(20,5),new(20,9));
                Line(new(4,15),new(4,19),new(9,19)); Line(new(15,19),new(20,19),new(20,15)); break;
            case "Rotate left": case "Rotate right":
                if(name=="Rotate right") { g.TranslateTransform(24,0); g.ScaleTransform(-1,1); }
                g.DrawArc(p,4,5,16,16,125,-275);
                Line(new(4,3),new(4,9),new(10,9)); break;
            case "Crop":
                Line(new(6,2),new(6,18),new(22,18));
                Line(new(2,6),new(18,6),new(18,22)); break;
            case "Undo":
                Line(new(9,4),new(4,9),new(9,14));
                Line(new(4,9),new(15,9));
                g.DrawArc(p,10,9,10,10,-90,180);
                Line(new(15,19),new(10,19)); break;
            case "Marker":
                Line(new(4,16),new(6,11),new(15,2),new(20,7),new(11,16),new(4,16));
                Line(new(6,11),new(11,16)); break;
            case "Previous": Line(new(15,5),new(8,12),new(15,19)); break;
            case "Next": Line(new(9,5),new(16,12),new(9,19)); break;
            case "Photos":
                Box(3,4,18,16); g.DrawEllipse(p,7,8,3,3);
                Line(new(5,20),new(15,10),new(21,16)); break;
            case "Phone": Box(6,2,12,20,3); Line(new(11,18),new(13,18)); break;
            case "Refresh":
                g.DrawArc(p,4,4,16,16,-35,290); Line(new(4,5),new(4,11),new(10,11)); break;
            case "Exit":
                g.DrawArc(p,4,4,16,16,-50,280); Line(new(12,2),new(12,12)); break;
        }
        return bmp;
    }
}

sealed class ToolbarRenderer : ToolStripSystemRenderer
{
    protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
    {
        if(SystemInformation.HighContrast) { base.OnRenderButtonBackground(e); return; }
        if(e.Item is not ToolStripButton b || b.Width<6 || b.Height<6) return;
        bool pressed=b.Checked || b.Pressed;
        bool hover=b.Selected && b.Enabled;
        Color top=!b.Enabled ? Color.FromArgb(243,243,243) : pressed ? Color.FromArgb(212,226,246) : Color.White;
        Color bottom=!b.Enabled ? top : pressed ? Color.FromArgb(229,239,253) :
            hover ? Color.FromArgb(225,235,249) : Color.FromArgb(244,244,245);
        Color outline=!b.Enabled ? Color.FromArgb(217,217,217) : pressed ? Color.FromArgb(95,131,180) :
            hover ? Color.FromArgb(118,147,183) : Color.FromArgb(185,187,191);
        var r=new Rectangle(1,1,b.Width-3,b.Height-4);
        using var fill=new LinearGradientBrush(r,top,bottom,LinearGradientMode.Vertical);
        using var border=new Pen(outline);
        var g=e.Graphics;
        var state=g.Save();
        g.SmoothingMode=SmoothingMode.AntiAlias;
        var radius=new Size(6,6);
        if(!pressed && b.Enabled)
        {
            using var shadow=new SolidBrush(Color.FromArgb(20,Color.Black));
            g.FillRoundedRectangle(shadow,new Rectangle(r.X,r.Y+1,r.Width,r.Height),radius);
        }
        g.FillRoundedRectangle(fill,r,radius);
        g.DrawRoundedRectangle(border,r,radius);
        g.Restore(state);
    }
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var line=new Pen(Color.FromArgb(219,217,214));
        int y=e.ToolStrip.Dock==DockStyle.Bottom ? 0 : e.ToolStrip.Height-1;
        e.Graphics.DrawLine(line,0,y,e.ToolStrip.Width,y);
    }
}
