using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Windows.Graphics.Imaging;

namespace WinDrop;

sealed class Photo(byte[] bytes, string extension,string? name=null)
{
    public byte[] Bytes { get; } = bytes;
    public string Extension { get; } = extension;
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public DateTime Time { get; } = DateTime.Now;
    public string FileName => name ?? $"WinDrop-{Time:yyyyMMdd-HHmmss-fff}{Extension}";
    public string Label => $"{Time:HH:mm:ss.fff}    {Extension[1..].ToUpperInvariant()}    {Bytes.Length/1048576d:0.##} MB";

    public float? PenWidth { get; set; }
    public List<IEdit> Edits { get; }=[];
    public async Task<Bitmap> Decode()
    {
        using var stream=new MemoryStream(Bytes,false);
        using var source=stream.AsRandomAccessStream();
        var decoder=await BitmapDecoder.CreateAsync(source);
        int w=checked((int)decoder.OrientedPixelWidth), h=checked((int)decoder.OrientedPixelHeight);
        if((long)w*h>64000000) throw new InvalidDataException("Image too large");
        var pixels=await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Straight,
            new BitmapTransform(),ExifOrientationMode.RespectExifOrientation,ColorManagementMode.ColorManageToSRgb);
        byte[] data=pixels.DetachPixelData();
        if(data.Length!=w*h*4) throw new InvalidDataException();
        var bitmap=new Bitmap(w,h,PixelFormat.Format32bppArgb);
        try
        {
            var area=bitmap.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,bitmap.PixelFormat);
            try { Marshal.Copy(data,0,area.Scan0,data.Length); }
            finally { bitmap.UnlockBits(area); }
            foreach(var edit in Edits) bitmap=edit.Apply(bitmap);
            return bitmap;
        }
        catch { bitmap.Dispose(); throw; }
    }
}

sealed class Inbox
{
    readonly List<Photo> items=[];
    public bool Add(Photo photo)
    {
        lock(items)
        {
            if(items.Count>=40 || items.Sum(p=>p.Bytes.Length)+photo.Bytes.Length>256*1024*1024) return false;
            items.Add(photo);
            return true;
        }
    }
    public Photo[] List() { lock(items) return items.ToArray(); }
    public void Remove(Photo photo) { lock(items) items.Remove(photo); }
    public void Clear() { lock(items) items.Clear(); }
}

sealed class Preview : Form
{
    readonly PhotoView picture=new() { Dock=DockStyle.Fill };
    readonly ToolStripLabel info=new() { ForeColor=Color.FromArgb(85,82,78) };
    readonly ToolStripLabel metadata=new() { Alignment=ToolStripItemAlignment.Right, ForeColor=Color.FromArgb(85,82,78) };
    readonly ToolStripButton undo;
    readonly MarkerPalette palette;
    readonly ToolStripButton marker,left,right,copy, previous, next, fit, percent, plus, minus;
    readonly ToolStripLabel count=new() { Padding=new Padding(4,0,4,0) };
    readonly PhotoCache cache=new();
    readonly SemaphoreSlim decoding=new(1);
    readonly Inbox inbox;
    readonly Action<Image> writeClipboard;
    int revision, copyRequest;
    Photo? current;

    public Preview(Icon? icon, Inbox inbox, Action<Image>? writeClipboard=null)
    {
        this.inbox=inbox;
        this.writeClipboard=writeClipboard ?? Clipboard.SetImage;
        Icon=icon;
        StartPosition=FormStartPosition.CenterScreen;
        Font=new Font("Segoe UI",10);
        MinimumSize=new(456,235);
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        Size=new Size(Math.Min(area.Width,600),Math.Min(area.Height,360));
        ToolStrip Strip(DockStyle dock)=>new() {
            GripStyle=ToolStripGripStyle.Hidden, Padding=new Padding(10,dock==DockStyle.Top?8:4,10,dock==DockStyle.Top?8:4),
            BackColor=Color.FromArgb(242,242,244), ForeColor=Artwork.Ink, Font=Font, Renderer=new ToolbarRenderer(), Dock=dock
        };
        var bar=Strip(DockStyle.Top);
        var footer=Strip(DockStyle.Bottom);
        footer.AutoSize=false;
        footer.Height=footer.Padding.Vertical+Math.Max(38,Font.Height+18);
        bar.AutoSize=false;
        bar.Height=bar.Padding.Vertical+Math.Max(38,Font.Height+18);
        ToolStripButton Add(string name,string text,string tip,Action action,ToolStrip? owner=null)
        {
            var button=new ToolStripButton(text,name=="Actual size" ? null : Artwork.Icon(name),(_,_)=>action()) {
                Name=name, AccessibleName=name, ToolTipText=tip, Padding=new Padding(9,7,text.Length==0?9:11,7),
                ImageScaling=ToolStripItemImageScaling.None, Margin=new Padding(2,0,2,0),
                AutoToolTip=false
            };
            (owner??bar).Items.Add(button);
            return button;
        }
        var save=Add("Save","Save","Save photo (Ctrl+S)",SavePhoto);

        copy=Add("Copy","Copy","Copy to clipboard (Ctrl+C)",Copy);
        left=Add("Rotate left","","Rotate left 90°",()=>picture.Rotate(false));
        right=Add("Rotate right","","Rotate right 90°",()=>picture.Rotate(true));
        var crop=Add("Crop","Crop","Crop photo (C)",picture.ToggleCrop);
        picture.CropModeChanged+=()=>{
            crop.Checked=picture.Cropping;
            info.Text=picture.Cropping ? "Drag to crop · Esc to cancel" : current?.Edits.Count>0 ? "Edited" : "In memory";
        };
        marker=Add("Marker","Marker","Choose marker color",ShowPalette);
        undo=Add("Undo","","Undo last edit (Ctrl+Z)",Undo);
        palette=new MarkerPalette(SetMarker);
        palette.Closed+=(_,_)=>marker.Checked=false;
        SetMarker(picture.MarkerColor);
        minus=Add("Zoom out","","Zoom out (−)",()=>picture.ZoomBy(-1));
        percent=Add("Actual size","100%","Actual size (1)",()=>picture.SetZoom(1));
        percent.AutoSize=false;
        percent.Size=new Size(TextRenderer.MeasureText("1600%",Font).Width+16,36);
        plus=Add("Zoom in","","Zoom in (+)",()=>picture.ZoomBy(1));
        fit=Add("Fit","Fit","Fit to window (0)",picture.Fit);

        footer.Items.Add(info);
        previous=Add("Previous","","Previous photo (Left)",()=>Browse(-1),footer);
        footer.Items.Add(count);
        next=Add("Next","","Next photo (Right)",()=>Browse(1),footer);
        footer.Items.Add(metadata);
        picture.Edited+=edit=>{
            current!.Edits.Add(edit);
            if(edit is Turn or Crop) SizeToPhoto(picture.Image!.Size);
            undo.Enabled=true;
            info.Text="Edited";
            UpdateMetadata();
        };

        // Measure each group before distributing the two flexible gaps.
        int WidthOf(ToolStripItem item)=>item.AutoSize ? item.GetPreferredSize(Size.Empty).Width : item.Width;
        int Group(params ToolStripItem[] items)=>items.Sum(i=>WidthOf(i)+4);
        void Arrange()
        {
            if(bar.Width<1) return;
            bar.SuspendLayout();
            int width=bar.Width-bar.Padding.Horizontal-8;
            bool compact=width<535;
            percent.Padding=new Padding(2,5,2,5);
            percent.Width=compact ? 60 : TextRenderer.MeasureText("1600%",Font).Width+16;
            percent.Height=compact ? 34 : 38;
            foreach(var button in bar.Items.OfType<ToolStripButton>().Where(b=>b!=percent))
                button.Padding=width<445 ? new Padding(3,5,3,5) : compact ? new Padding(4,5,4,5) : width<580 ? new Padding(7,7,7,7) : new Padding(10,7,string.IsNullOrEmpty(button.Text)?10:12,7);
            var labels=new[]{save,copy,marker,crop,fit};
            foreach(var button in labels) button.DisplayStyle=ToolStripItemDisplayStyle.ImageAndText;
            int FileWidth()=>Group(save,copy);
            int ToolsWidth()=>Group(left,right,crop,marker,undo);
            int ZoomWidth()=>Group(minus,percent,plus,fit);
            foreach(var button in labels.Reverse())
            {
                if(FileWidth()+ToolsWidth()+ZoomWidth()+32<=width) break;
                button.DisplayStyle=ToolStripItemDisplayStyle.Image;
            }
            int space=Math.Max(0,width-FileWidth()-ToolsWidth()-ZoomWidth());
            int gap=Math.Min(16,space/2);
            int leading=Math.Clamp((width-ToolsWidth())/2-FileWidth(),gap,space-gap);
            left.Margin=new Padding(leading+2,0,2,0);
            minus.Margin=new Padding(space-leading+2,0,2,0);
            bar.ResumeLayout(true);
            bar.PerformLayout();
        }
        bar.SizeChanged+=(_,_)=>Arrange();
        foreach(var button in new[]{save,copy,marker,crop,fit}) button.TextChanged+=(_,_)=>Arrange();
        Shown+=(_,_)=>Arrange();
        footer.SizeChanged+=(_,_)=>AlignFooter();
        info.TextChanged+=(_,_)=>AlignFooter();
        metadata.TextChanged+=(_,_)=>AlignFooter();
        count.TextChanged+=(_,_)=>AlignFooter();
        void AlignFooter()
        {
            int width=footer.Width-footer.Padding.Horizontal-20;
            int group=Group(previous,count,next);
            int start=WidthOf(info)+info.Margin.Horizontal;
            int end=WidthOf(metadata)+metadata.Margin.Horizontal;
            bool many=inbox.List().Length>1;
            metadata.Available=width>start+end+(many?group:0)+32;
            if(!metadata.Available) end=0;
            int padding=Math.Max(0,Math.Min((width-group)/2-start,width-start-end-group));
            previous.Margin=new Padding(padding+2,0,2,0);
            footer.PerformLayout();
        }
        picture.ZoomChanged+=()=>{
            bool ready=picture.Image!=null;
            crop.Enabled=left.Enabled=right.Enabled=fit.Enabled=percent.Enabled=marker.Enabled=ready;
            undo.Enabled=ready && current?.Edits.Count>0;
            minus.Enabled=ready && picture.Zoom>Math.Min(picture.FitScale,0.05);
            plus.Enabled=ready && picture.Zoom<16;
            fit.Checked=ready && picture.Fitting;
            percent.Text=ready ? $"{picture.Zoom*100:0.#}%" : "—";
        };
        Controls.Add(picture);
        Controls.Add(footer);
        Controls.Add(bar);
    }

    void SizeToPhoto(Size image)
    {
        if(WindowState!=FormWindowState.Normal) return;
        var area=Screen.FromControl(this).WorkingArea;
        var chrome=new Size(Width-picture.Width+2*PhotoView.Inset,Height-picture.Height+2*PhotoView.Inset);
        double fit=Math.Min(1,Math.Min((area.Width*0.92-chrome.Width)/image.Width,
                                      (area.Height*0.92-chrome.Height)/image.Height));
        var width=Math.Max(MinimumSize.Width,(int)Math.Ceiling(image.Width*fit)+chrome.Width);
        var height=Math.Max(MinimumSize.Height,(int)Math.Ceiling(image.Height*fit)+chrome.Height);
        int x=Math.Clamp(Left+(Width-width)/2,area.Left,Math.Max(area.Left,area.Right-width));
        int y=Math.Clamp(Top+(Height-height)/2,area.Top,Math.Max(area.Top,area.Bottom-height));
        Bounds=new Rectangle(x,y,width,height);
    }

    void UpdateMetadata()
    {
        metadata.Text=current!=null && picture.Image is Image img ?
            $"{img.Width} × {img.Height}    ·    {current.Extension[1..].ToUpperInvariant()}" : "";
    }

    void Undo()
    {
        if(current is Photo photo && picture.Image!=null && photo.Edits.Count>0)
        {
            photo.Edits.RemoveAt(photo.Edits.Count-1);
            Display(photo,reload:true);
        }
    }

    void ShowPalette()
    {
        picture.CancelCrop();
        marker.Checked=true;
        if(marker.GetCurrentParent() is ToolStrip strip)
            palette.Show(strip,new Point(marker.Bounds.Left,marker.Bounds.Bottom+4));
    }

    void SetMarker(Color color)
    {
        picture.MarkerColor=color;
        var icon=Artwork.Icon("Marker");
        using var g=Graphics.FromImage(icon);
        using var brush=new SolidBrush(color);
        g.FillRectangle(brush,1,16,18,4);
        if(color.GetBrightness()>0.9f) g.DrawRectangle(Pens.Gray,1,16,17,3);
        var old=marker.Image;
        marker.Image=icon;
        old?.Dispose();
        picture.Focus();
    }

    public void UpdateTitle()
    {
        var items=inbox.List();
        if(current==null) return;
        int index=Array.IndexOf(items,current);
        previous.Visible=next.Visible=count.Visible=items.Length>1;
        count.Text=$"{index+1} / {items.Length}";
        Text=$"WinDrop   ·   {current.FileName}   ·   Received at {current.Time:T}";
        if(picture.Image!=null) Prefetch(current);
    }

    void Browse(int direction)
    {
        var items=inbox.List();
        int i=Array.IndexOf(items,current);
        if(i>=0 && items.Length>1) Display(items[(i+direction+items.Length)%items.Length]);
    }

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr hWnd,int command);

    internal bool IsShownOnDesktop => IsHandleCreated && IsWindowVisible(Handle)
        && WindowState!=FormWindowState.Minimized;

    void Reveal(bool notification)
    {
        Show();
        if(WindowState==FormWindowState.Minimized) WindowState=FormWindowState.Normal;
        // A hidden process launch can consume the first ShowWindow call.
        if(!IsWindowVisible(Handle)) ShowWindow(Handle,5); // SW_SHOW
        if(notification)
        {
            // A toast can leave the preview behind the foreground application.
            TopMost=true;
            TopMost=false;
        }
        BringToFront();
        Activate();
    }

    void Prefetch(Photo photo)
    {
        var items=inbox.List();
        int i=Array.IndexOf(items,photo);
        if(i<0 || items.Length<2) return;
        cache.Warm(items[(i+1)%items.Length]);
        if(items.Length>2) cache.Warm(items[(i+items.Length-1)%items.Length]);
    }

    public async void Display(Photo photo, bool autoCopy=false,bool reload=false)
    {
        int request=++revision;
        if(autoCopy) copyRequest=request;
        if(current!=null && picture.Image is Bitmap previousFrame)
        {
            picture.Image=null;
            if(reload) previousFrame.Dispose();
            else cache.Store(current,previousFrame);
        }
        current=photo;
        UpdateTitle();
        copy.Enabled=false;
        metadata.Text="";
        info.Text="Loading…";
        Reveal(autoCopy);
        await decoding.WaitAsync();
        try
        {
            if(request!=revision && request!=copyRequest) return;
            var image=await cache.Get(photo);
            // Browsing during decoding must still copy the notification's photo.
            if(request!=revision)
            {
                using(image)
                    if(request==copyRequest) PutOnClipboard(image,false);
                return;
            }
            SizeToPhoto(image.Size);
            picture.Image=image;
            // Preserve the initial fit-view thickness across zoom, resize and navigation.
            photo.PenWidth ??= (float)(5/picture.FitScale);
            picture.PenWidth=photo.PenWidth.Value;
            copy.Enabled=true;
            UpdateMetadata();
            info.Text=photo.Edits.Count>0 ? "Edited" : "In memory";
            if(request==copyRequest) Copy();
            Prefetch(photo);
        }
        catch { if(request==revision) info.Text="Preview unavailable. Save original."; }
        finally { decoding.Release(); }
    }

    void SavePhoto()
    {
        if(current is not Photo photo) return;
        bool edited=photo.Edits.Count>0;
        if(edited && picture.Image==null) return;
        string ext=edited ? ".png" : photo.Extension;
        using var dialog=new SaveFileDialog {
            FileName=$"WinDrop-{photo.Time:yyyyMMdd-HHmmss-fff}{ext}",
            Filter=edited ? "Edited PNG (*.png)|*.png" : $"Original photo (*{ext})|*{ext}",
            InitialDirectory=Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            OverwritePrompt=true };
        if(dialog.ShowDialog(this)!=DialogResult.OK) return;
        try
        {
            if(edited)
            {
                if(current!=photo || picture.Image==null) return;
                picture.Image.Save(dialog.FileName,ImageFormat.Png);
            }
            else File.WriteAllBytes(dialog.FileName,photo.Bytes);
            if(current==photo) info.Text="Saved";
        }
        catch(Exception ex) { MessageBox.Show(this,ex.Message,"Could not save"); }
    }

    void Copy()
    {
        if(picture.Image!=null) PutOnClipboard(picture.Image,true);
    }

    void PutOnClipboard(Image image,bool showStatus)
    {
        try { writeClipboard(image); if(showStatus) info.Text="Copied to clipboard"; }
        catch(Exception ex) when(ex is ExternalException or ArgumentException)
        { info.Text="Clipboard busy. Try again."; }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        var code=key & Keys.KeyCode;
        if((key & Keys.Alt)==0)
        {
            if(code is Keys.Add or Keys.Oemplus) { picture.ZoomBy(1); return true; }
            if(code is Keys.Subtract or Keys.OemMinus) { picture.ZoomBy(-1); return true; }
            if(code is Keys.D0 or Keys.NumPad0) { picture.Fit(); return true; }
            if(code is Keys.D1 or Keys.NumPad1) { picture.SetZoom(1); return true; }
        }
        if(key==Keys.C) { picture.ToggleCrop(); return true; }
        if(key==Keys.Escape && picture.Cropping) { picture.CancelCrop(); return true; }
        if(key==Keys.Enter && picture.Cropping) { picture.CommitCrop(); return true; }
        if(key==Keys.Left || key==Keys.Right) { Browse(key==Keys.Left ? -1 : 1); return true; }
        if(key==(Keys.Control|Keys.Z)) { Undo(); return true; }
        if(key==(Keys.Control|Keys.S)) { SavePhoto(); return true; }
        if(key==(Keys.Control|Keys.C)) { Copy(); return true; }
        if(key==Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg,key);
    }

    public event Action<string>? PhotoDismissed;

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if(current!=null)
        {
            inbox.Remove(current);
            PhotoDismissed?.Invoke(current.Id);
        }
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing)
        {
            cache.Dispose();
            palette.Dispose();
            revision++;
            copyRequest=0;
            current=null;
            picture.Image?.Dispose();
            picture.Image=null;
        }
        base.Dispose(disposing);
    }
}






