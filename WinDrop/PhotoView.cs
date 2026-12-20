using System.Drawing.Drawing2D;

namespace WinDrop;

sealed partial class PhotoView : Control
{
    Image? image;
    readonly PenPointer pen=new();
    Bitmap? surface;
    Point? lastPoint;
    bool redraw=true;
    bool released;
    double scale=1;
    PointF offset;
    Point? drag;
    Stroke? stroke;
    internal float PenWidth=5;
    internal Color MarkerColor=MarkerPalette.Colors[16];
    internal event Action<IEdit>? Edited;
    public bool Fitting { get; private set; }=true;
    public double Zoom => scale;
    public event Action? ZoomChanged;

    public PhotoView()
    {
        InitCrop();
        DoubleBuffered=true;
        ResizeRedraw=true;
        BackColor=Color.FromArgb(237,236,233);
        AccessibleName="Photo preview";
    }

    [System.ComponentModel.DefaultValue(null)]
    internal Image? Image
    {
        get=>image;
        set { CancelCrop(); EndGesture(); image=value; Fit(); }
    }

    public const int Inset=12;
    public double FitScale => image==null ? 1 : Math.Max(0.001,Math.Min(1,
        Math.Min((Width-2d*Inset)/image.Width,(Height-2d*Inset)/image.Height)));
    public void Fit()
    {
        offset=default;
        Fitting=true;
        scale=FitScale;
        UpdateView();
    }

    public void ZoomBy(int steps,Point? anchor=null)
    {
        if(image==null) return;
        double target=scale*Math.Pow(1.25,steps);
        if((scale<1 && target>1) || (scale>1 && target<1)) target=1;
        SetZoom(target,anchor);
    }

    public void SetZoom(double target,Point? anchor=null)
    {
        if(image==null) return;
        var p=anchor ?? new Point(Width/2,Height/2);
        float x=p.X-Width/2f, y=p.Y-Height/2f;
        var next=Math.Clamp(target,Math.Min(FitScale,0.05),16);
        float ratio=(float)(next/scale);
        offset=new(x+(offset.X-x)*ratio,y+(offset.Y-y)*ratio);
        scale=next;
        Fitting=false;
        UpdateView();
    }

    void UpdateView()
    {
        float dx=Math.Max(0,(float)((image?.Width*scale??0)-Width)/2);
        float dy=Math.Max(0,(float)((image?.Height*scale??0)-Height)/2);
        offset=new(Math.Clamp(offset.X,-dx,dx),Math.Clamp(offset.Y,-dy,dy));
        Cursor=drag!=null ? Cursors.Hand : Cropping ? CropCursor(PointToClient(MousePosition)) : image!=null ? pen.Cursor : Cursors.Default;
        PositionCropButton();
        redraw=true;
        ZoomChanged?.Invoke();
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if(Fitting) Fit(); else UpdateView();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if(stroke==null && cropStart==null) ZoomBy(Math.Sign(e.Delta),e.Location);
        base.OnMouseWheel(e);
    }

    public void Rotate(bool clockwise)
    {
        if(image==null) return;
        EndGesture();
        CancelCrop();
        var edit=new Turn(clockwise);
        edit.Apply((Bitmap)image);
        Edited?.Invoke(edit);
        Fit();
    }

    internal Rectangle ImageBounds
    {
        get
        {
            if(image==null) return Rectangle.Empty;
            int w=Math.Max(1,(int)Math.Round(image.Width*scale));
            int h=Math.Max(1,(int)Math.Round(image.Height*scale));
            return new Rectangle((int)Math.Round((Width-w)/2d+offset.X),(int)Math.Round((Height-h)/2d+offset.Y),w,h);
        }
    }

    void DrawPoint(Point location)
    {
        if(image==null || stroke==null) return;
        var rect=ImageBounds;
        var pixel=new PointF((location.X-rect.X+0.5f)*image.Width/rect.Width-0.5f,
                             (location.Y-rect.Y+0.5f)*image.Height/rect.Height-0.5f);
        stroke.Append(image,pixel);
        var start=lastPoint??location;
        float width=PenWidth*(float)scale;
        if(!redraw && surface!=null)
        {
            using var g=Graphics.FromImage(surface);
            g.SetClip(rect);
            g.SmoothingMode=SmoothingMode.AntiAlias;

            using var brush=new SolidBrush(MarkerColor);
            if(location==start)
                g.FillEllipse(brush,start.X-width/2,start.Y-width/2,width,width);
            else
            {
                using var line=new Pen(brush,width) { StartCap=LineCap.Round, EndCap=LineCap.Round };
                g.DrawLine(line,start,location);
            }
        }
        lastPoint=location;
        var dirty=Rectangle.FromLTRB(Math.Min(start.X,location.X),Math.Min(start.Y,location.Y),
            Math.Max(start.X,location.X)+1,Math.Max(start.Y,location.Y)+1);
        int margin=(int)Math.Ceiling(width/2)+2;
        dirty.Inflate(margin,margin);
        Invalidate(dirty);
    }

    void EndGesture()
    {
        lastPoint=null;
        stroke=null;
        drag=null;
        if(Capture) Capture=false;
        Cursor=Cropping ? CropCursor(PointToClient(MousePosition)) : image==null ? Cursors.Default : pen.Cursor;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if(image==null || drag!=null || stroke!=null || cropStart!=null) return;
        if(Cropping && e.Button==MouseButtons.Left)
        {
            BeginSelection(e.Location);
            return;
        }
        if(e.Button is MouseButtons.Middle or MouseButtons.Right)
        {
            drag=e.Location;
            Cursor=Cursors.Hand;
            Capture=true;
        }
        else if(e.Button==MouseButtons.Left && ImageBounds.Contains(e.Location))
        {
            Capture=true;
            stroke=new Stroke(MarkerColor,PenWidth);
            DrawPoint(e.Location);
            Edited?.Invoke(stroke);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if(e.Button==MouseButtons.Left && cropStart!=null)
        {
            SelectTo(e.Location);
            cropStart=null;
        }
        else if(e.Button==MouseButtons.Left) DrawPoint(e.Location);
        EndGesture();
        PositionCropButton();
        base.OnMouseUp(e);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if(!Capture) { cropStart=null; EndGesture(); PositionCropButton(); }
        base.OnMouseCaptureChanged(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if(cropStart!=null && e.Button==MouseButtons.Left) SelectTo(e.Location);
        else if(Cropping && drag==null) Cursor=CropCursor(e.Location);
        if(stroke!=null && e.Button==MouseButtons.Left) DrawPoint(e.Location);
        if(drag is not Point start || e.Button is not (MouseButtons.Middle or MouseButtons.Right)) return;
        offset=new(offset.X+e.X-start.X,offset.Y+e.Y-start.Y);
        drag=e.Location;
        UpdateView();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if(image==null || Width==0 || Height==0) return;
        if(surface==null || surface.Size!=ClientSize)
        {
            surface?.Dispose();
            surface=new Bitmap(Width,Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            PositionCropButton();
        redraw=true;
        }
        if(redraw)
        {
            var rect=ImageBounds;
            using var g=Graphics.FromImage(surface);
            g.Clear(BackColor);
            g.FillRectangle(Brushes.White,rect);
            g.InterpolationMode=scale>=1 ? InterpolationMode.NearestNeighbor : InterpolationMode.Bilinear;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.DrawImage(image,rect,0,0,image.Width,image.Height,GraphicsUnit.Pixel);
            redraw=false;
        }
        var clip=e.ClipRectangle;
        e.Graphics.DrawImage(surface,clip,clip,GraphicsUnit.Pixel);
        var edge=ImageBounds;
        if(edge.Width>1 && edge.Height>1)
        {
            using var outline=new Pen(Color.FromArgb(26,Color.Black));
            e.Graphics.DrawRectangle(outline,edge.X,edge.Y,edge.Width-1,edge.Height-1);
        }
        PaintCrop(e.Graphics);
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing && !released)
        {
            released=true;
            Cursor=Cursors.Default;
            pen.Dispose();
            surface?.Dispose();
        }
        base.Dispose(disposing);
    }
}

