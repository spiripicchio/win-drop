using System.Drawing.Drawing2D;

namespace WinDrop;

interface IEdit
{
    Bitmap Apply(Bitmap image);
}

sealed class Turn(bool clockwise) : IEdit
{
    public Bitmap Apply(Bitmap image)
    {
        image.RotateFlip(clockwise ?
        RotateFlipType.Rotate90FlipNone : RotateFlipType.Rotate270FlipNone);
        return image;
    }
}

sealed class Stroke(Color color,float width) : IEdit
{
    readonly List<PointF> points=[];

    public void Append(Image image,PointF point)
    {
        if(points.Count>0 && points[^1]==point) return;
        points.Add(point);
        Draw(image,points.Count-1);
    }

    public Bitmap Apply(Bitmap image) { Draw(image,0); return image; }

    void Draw(Image image,int start)
    {
        using var g=Graphics.FromImage(image);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using var pen=new Pen(color,width) { StartCap=LineCap.Round,EndCap=LineCap.Round };
        if(start==0)
        {
            using var brush=new SolidBrush(color);
            g.FillEllipse(brush,points[0].X-width/2,points[0].Y-width/2,width,width);
        }
        for(int i=Math.Max(1,start);i<points.Count;i++)
            g.DrawLine(pen,points[i-1],points[i]);
    }
}

sealed class MarkerPalette : ToolStripDropDown
{
    internal static readonly Color[] Colors=Array.ConvertAll(new[]{
        "161616","525252","888888","C7C7C7","FFFFFF","875637","D7A672","F3DDC2",
        "FFAEAE","FFCB92","FFEE91","BDE697","8DE6D9","9CD5FF","C7B6FF","FFB3D8",
        "EC3434","FF8422","FFD600","5DB434","00AEA2","157CF3","884BE4","F43991",
        "99192B","AC460C","AD8600","246A35","006866","123F9B","50248E","9D1C63"
    },hex=>ColorTranslator.FromHtml("#"+hex));

    Color selected=Colors[16];

    public MarkerPalette(Action<Color> choose)
    {
        Padding=new Padding(6);
        BackColor=Color.White;
        var grid=new Panel { Size=new Size(8*34,4*34),BackColor=Color.White };
        for(int i=0;i<Colors.Length;i++)
        {
            var color=Colors[i];
            var swatch=new Swatch(color,()=>selected==color) {
                AccessibleName=ColorTranslator.ToHtml(color),FlatStyle=FlatStyle.Flat,
                Size=new Size(34,34),Location=new Point(i%8*34,i/8*34),
                TabIndex=i,Cursor=Cursors.Hand
            };
            swatch.Click+=(_,_)=>{ selected=color; Close(); choose(color); grid.Invalidate(true); };
            grid.Controls.Add(swatch);
        }
        Items.Add(new ToolStripControlHost(grid) { AutoSize=false,Size=grid.Size,Margin=Padding.Empty });
    }
}

sealed class Swatch(Color color,Func<bool> selected) : Button
{
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        g.Clear(Color.White);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.ScaleTransform(Width/34f,Height/34f);
        using var fill=new SolidBrush(color);
        using var outline=new Pen(Color.FromArgb(26,Color.Black));
        g.FillEllipse(fill,4,4,26,26);
        g.DrawEllipse(outline,4,4,26,26);
        if(Focused || ClientRectangle.Contains(PointToClient(Cursor.Position)))
            g.DrawEllipse(Pens.Black,1,1,32,32);
        if(!selected()) return;
        var dark=0.299*color.R+0.587*color.G+0.114*color.B<150;
        using var mark=new Pen(dark ? Color.White : Color.Black,2) {
            StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round
        };
        g.DrawLines(mark,new Point[]{new(11,17),new(15,21),new(23,13)});
    }
}
