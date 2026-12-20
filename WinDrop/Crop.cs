using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace WinDrop;

sealed class Crop(Rectangle region) : IEdit
{
    public Bitmap Apply(Bitmap source)
    {
        var cropped=source.Clone(region,PixelFormat.Format32bppArgb);
        source.Dispose();
        return cropped;
    }
}

sealed partial class PhotoView
{
    readonly Button applyCrop=new() {
        Text="Crop",Name="ApplyCrop",Size=new Size(86,36),Visible=false,
        FlatStyle=FlatStyle.Flat,BackColor=Color.White,ForeColor=Artwork.Ink,
        Cursor=Cursors.Hand,TabStop=false
    };
    Point? cropStart;
    Rectangle selection;
    Rectangle moveOrigin;
    internal Rectangle SelectedPixels => selection;

    void BeginSelection(Point location)
    {
        moveOrigin=SelectionBounds().Contains(location) ? selection : Rectangle.Empty;
        cropStart=ToPixel(location);
        if(moveOrigin.IsEmpty) selection=Rectangle.Empty;
        Cursor=moveOrigin.IsEmpty ? Cursors.Arrow : Cursors.SizeAll;
        applyCrop.Hide();
        Capture=true;
        Invalidate();
    }

    Cursor CropCursor(Point location) =>
        (cropStart!=null ? !moveOrigin.IsEmpty : SelectionBounds().Contains(location))
            ? Cursors.SizeAll : Cursors.Arrow;

    public bool Cropping { get; private set; }
    internal event Action? CropModeChanged;

    void InitCrop()
    {
        applyCrop.FlatAppearance.BorderColor=Color.DimGray;
        applyCrop.Click+=(_,_)=>CommitCrop();
        Controls.Add(applyCrop);
    }

    public void ToggleCrop()
    {
        if(Cropping) { CancelCrop(); return; }
        if(image==null) return;
        EndGesture();
        Cropping=true;
        Cursor=Cursors.Arrow;
        Focus();
        CropModeChanged?.Invoke();
        Invalidate();
    }

    public void CancelCrop()
    {
        if(!Cropping) return;
        Cropping=false;
        cropStart=null;
        selection=Rectangle.Empty;
        applyCrop.Hide();
        EndGesture();
        CropModeChanged?.Invoke();
        Invalidate();
    }

    public void CommitCrop()
    {
        if(!Cropping || image is not Bitmap source || selection.IsEmpty) return;
        var crop=new Crop(selection);
        CancelCrop();
        image=crop.Apply(source);
        Edited?.Invoke(crop);
        Fit();
        Focus();
    }

    Point ToPixel(Point location)
    {
        var r=ImageBounds;
        return new Point(
            Math.Clamp((int)Math.Round((location.X-r.X)*(double)image!.Width/r.Width),0,image.Width),
            Math.Clamp((int)Math.Round((location.Y-r.Y)*(double)image.Height/r.Height),0,image.Height));
    }

    void SelectTo(Point location)
    {
        if(cropStart is not Point start) return;
        var end=ToPixel(location);
        if(!moveOrigin.IsEmpty)
        {
            // Use the original anchor so hitting an edge never changes the grab point.
            selection=new Rectangle(
                Math.Clamp(moveOrigin.X+end.X-start.X,0,image!.Width-moveOrigin.Width),
                Math.Clamp(moveOrigin.Y+end.Y-start.Y,0,image.Height-moveOrigin.Height),
                moveOrigin.Width,moveOrigin.Height);
            Invalidate();
            return;
        }
        selection=start.X==end.X || start.Y==end.Y ? Rectangle.Empty :
            Rectangle.FromLTRB(Math.Min(start.X,end.X),Math.Min(start.Y,end.Y),
                               Math.Max(start.X,end.X),Math.Max(start.Y,end.Y));
        Invalidate();
    }

    Rectangle SelectionBounds()
    {
        if(image==null || selection.IsEmpty) return Rectangle.Empty;
        var rect=ImageBounds;
        int X(int x)=>rect.X+(int)Math.Round(x*(double)rect.Width/image.Width);
        int Y(int y)=>rect.Y+(int)Math.Round(y*(double)rect.Height/image.Height);
        return Rectangle.FromLTRB(X(selection.Left),Y(selection.Top),X(selection.Right),Y(selection.Bottom));
    }

    void PositionCropButton()
    {
        var r=Rectangle.Intersect(SelectionBounds(),ClientRectangle);
        if(!Cropping || cropStart!=null || drag!=null || r.Width<=0 || r.Height<=0)
        {
            applyCrop.Hide();
            return;
        }
        int x=r.Left+(r.Width-applyCrop.Width)/2;
        int y=r.Bottom+8;
        if(y+applyCrop.Height+6>Height)
            y=r.Top>=applyCrop.Height+14 ? r.Top-applyCrop.Height-8 : r.Bottom-applyCrop.Height-8;
        applyCrop.Location=new Point(Math.Clamp(x,4,Math.Max(4,Width-applyCrop.Width-4)),
            Math.Clamp(y,4,Math.Max(4,Height-applyCrop.Height-4)));
        applyCrop.Show();
    }

    void PaintCrop(Graphics g)
    {
        if(!Cropping || selection.IsEmpty) return;
        var r=SelectionBounds();
        var state=g.Save();
        g.SetClip(ImageBounds,CombineMode.Intersect);
        using var shade=new SolidBrush(Color.FromArgb(128,Color.Black));
        using var outside=new Region(ImageBounds);
        outside.Exclude(r);
        g.FillRegion(shade,outside);
        g.Restore(state);
        using var border=new Pen(Color.FromArgb(165,Color.Black),3);
        g.DrawRectangle(border,r);
        g.DrawRectangle(Pens.White,r);
        if(r.Width<30 || r.Height<30) return;
        using var grid=new Pen(Color.FromArgb(140,Color.White));
        for(int i=1;i<=2;i++)
        {
            int x=r.Left+r.Width*i/3,y=r.Top+r.Height*i/3;
            g.DrawLine(grid,x,r.Top,x,r.Bottom);
            g.DrawLine(grid,r.Left,y,r.Right,y);
        }
    }
}
