using System.Net;
using QRCoder;

namespace WinDrop;

sealed class TrayMenu : ContextMenuStrip
{
    readonly ToolStripLabel status = new("WinDrop · Connecting…");
    readonly ToolStripMenuItem help=new("Why is pairing paused?") { Visible=false };
    readonly PictureBox qr = new() {
        Size = new Size(270,270), BackColor = Color.White,
        SizeMode = PictureBoxSizeMode.CenterImage, AccessibleName = "Private iPhone pairing code"
    };
    public ToolStripMenuItem Pair { get; } = new("Pair iPhone") { Enabled=false };
    public ToolStripMenuItem Photos { get; } = new("Recent photos") { Enabled=false };
    public ToolStripLabel Recent { get; } = new() { Visible=false, ForeColor=SystemColors.GrayText };
    public ToolStripMenuItem Office { get; }=new("Office access");
    public ToolStripMenuItem Export { get; }=new("Export iPhone certificate…") { Enabled=false };
    public ToolStripMenuItem Devices { get; }=new("Paired phones");
    readonly ToolStripLabel warning=new() { ForeColor=Color.DarkRed, Visible=false };
    public Func<string>? NewInvitation;
    IPAddress? address;
    public ToolStripMenuItem Startup { get; } = new("Start in tray when I sign in");
    public ToolStripMenuItem ExitItem { get; } = new("Exit WinDrop");

    public TrayMenu()
    {
        Font=new Font("Segoe UI",10);
        if(!SystemInformation.HighContrast)
        {
            BackColor=Color.White;
            ForeColor=Artwork.Ink;
            Renderer=new TrayRenderer();
            Pair.DropDown.Renderer=Renderer;
            Photos.DropDown.Renderer=Renderer;
        }
        Padding=new Padding(3,7,3,7);
        int iconSize=(int)Math.Round(16*DeviceDpi/96d);
        Photos.Image=Artwork.Icon("Photos",iconSize);
        Pair.Image=Artwork.Icon("Phone",iconSize);
        Devices.Image=Artwork.Icon("Refresh",iconSize);
        ExitItem.Image=Artwork.Icon("Exit",iconSize);
        foreach(var item in new[]{Photos,Pair,Office,Export,Devices,Startup,ExitItem})
            item.Padding=new Padding(2,7,8,7);
        status.Font=new Font(Font,FontStyle.Bold);
        status.Padding=new Padding(0,5,0,6);
        Recent.Padding=new Padding(0,0,0,6);
        if(Pair.DropDown is ToolStripDropDownMenu pairing) pairing.ShowImageMargin=false;
        Pair.DropDown.Padding=new Padding(8);
        Pair.DropDownOpening+=(_,_)=>{
            if(address!=null && NewInvitation!=null) DrawQr(address,NewInvitation());
        };
        Pair.DropDownItems.Add(new ToolStripLabel("Scan with iPhone Camera") {
            Font=status.Font, Padding=new Padding(0,6,0,2) });
        Pair.DropDownItems.Add(new ToolStripLabel("First trust this PC’s exported certificate."));
        Pair.DropDownItems.Add(new ToolStripControlHost(qr) { AutoSize=false, Size=qr.Size });
        Pair.DropDownItems.Add(new ToolStripLabel("Send a photo or install the shortcut."));
        Pair.DropDownItems.Add(new ToolStripLabel("HTTPS · Single use · Valid for 5 minutes") {
            Padding=new Padding(0,4,0,6), ForeColor=SystemColors.GrayText });
        help.Click+=(_,_)=>MessageBox.Show(status.ToolTipText+
            "\n\nConnect to Wi-Fi or Ethernet with a local IPv4 address. Public and domain networks require explicit approval in Office access."+
            "\n\nUse only where permitted. WinDrop cannot override network isolation or firewall policy.",
            "WinDrop pairing",MessageBoxButtons.OK,MessageBoxIcon.Information);
        Items.AddRange(new ToolStripItem[] {
            status, warning, help, Recent, new ToolStripSeparator(), Photos, Office, Export, Pair, Devices,
            new ToolStripSeparator(), Startup, ExitItem
        });
    }

    public void Pause(string reason)
    {
        Pair.HideDropDown();
        address=null;
        warning.Visible=false;
        Export.Enabled=Pair.Enabled=false;
        help.Visible=true;
        ReplaceImage(null);
        status.ForeColor=SystemColors.MenuText;
        status.Text="Paused · "+(reason.Length>42 ? reason[..42]+"…" : reason);
        status.ToolTipText=reason;
    }

    void DrawQr(IPAddress address,string secret)
    {
        using var data=QRCodeGenerator.GenerateQrCode($"https://{address}:{Receiver.Port}/#{secret}",QRCodeGenerator.ECCLevel.M);
        using var code=new PngByteQRCode(data);
        using var stream=new MemoryStream(code.GetGraphic(Math.Max(1,qr.Width/data.ModuleMatrix.Count)));
        using var img=Image.FromStream(stream);
        ReplaceImage(new Bitmap(img));
    }

    public void Ready(IPAddress ip,string category="Private",DateTimeOffset? until=null)
    {
        address=ip;
        Export.Enabled=Pair.Enabled=true;
        warning.Text=until==null ? "" : $"{category} · Allowed until {until.Value.LocalDateTime:t}";
        warning.Visible=until!=null;
        help.Visible=false;
        status.ForeColor=SystemInformation.HighContrast ? SystemColors.MenuText : Artwork.Ink;
        status.Text=$"HTTPS · {address}:{Receiver.Port}";
        status.ToolTipText="";
    }

    void ReplaceImage(Image? next)
    {
        var old=qr.Image;
        qr.Image=next;
        old?.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing && !qr.IsDisposed) ReplaceImage(null);
        base.Dispose(disposing);
    }
}

sealed class MenuColors : ProfessionalColorTable
{
    static readonly Color Hover=Color.FromArgb(239,238,235);
    public override Color ToolStripDropDownBackground=>Color.White;
    public override Color ImageMarginGradientBegin=>Color.White;
    public override Color ImageMarginGradientMiddle=>Color.White;
    public override Color ImageMarginGradientEnd=>Color.White;
    public override Color MenuItemSelected=>Hover;
    public override Color MenuItemBorder=>Hover;
    public override Color MenuBorder=>Color.FromArgb(217,215,212);
    public override Color SeparatorDark=>Color.FromArgb(230,228,224);
}

// The framework offsets the image, text and check mark by different amounts
// when menu rows have extra vertical padding. Use one shared row center.
sealed class TrayRenderer : ToolStripProfessionalRenderer
{
    public TrayRenderer() : base(new MenuColors()) { RoundedEdges=false; }

    static Rectangle IconSlot(ToolStripItem item)
    {
        int size=(int)Math.Round(16*item.Owner!.DeviceDpi/96d);
        return new Rectangle((int)Math.Round(17d-size/2d),(item.Height-size)/2,size,size);
    }

    protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
    {
        if(e.ToolStrip is not TrayMenu || e.Image==null) { base.OnRenderItemImage(e); return; }
        var box=IconSlot(e.Item);
        if(e.Item.Enabled) e.Graphics.DrawImage(e.Image,box);
        else
        {
            using var disabled=CreateDisabledImage(e.Image);
            e.Graphics.DrawImage(disabled!,box);
        }
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        if(e.ToolStrip is not TrayMenu) { base.OnRenderItemCheck(e); return; }
        var box=IconSlot(e.Item);
        using var pen=new Pen(Artwork.Ink,2) { LineJoin=System.Drawing.Drawing2D.LineJoin.Round };
        e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        e.Graphics.DrawLines(pen,new PointF[]{
            new(box.X+box.Width*.1f,box.Y+box.Height*.5f),
            new(box.X+box.Width*.4f,box.Y+box.Height*.8f),
            new(box.X+box.Width*.92f,box.Y+box.Height*.2f)});
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if(e.ToolStrip is TrayMenu && e.Item is ToolStripMenuItem)
        {
            int x=(int)Math.Round((32+6*e.ToolStrip.DeviceDpi/96d));
            e.TextRectangle=new Rectangle(x,0,e.Item.Width-x-4,e.Item.Height);
            e.TextFormat=TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding;
        }
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        if(e.Item?.Owner is TrayMenu)
            e.ArrowRectangle=new Rectangle(e.ArrowRectangle.X-4,(e.Item.Height-e.ArrowRectangle.Height)/2,e.ArrowRectangle.Width,e.ArrowRectangle.Height);
        base.OnRenderArrow(e);
    }
}



