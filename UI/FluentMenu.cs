using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using static Wick.Ink;

namespace Wick;

// Keep ToolStrip's focus, keyboard navigation, accessibility and submenu positioning.
sealed class MenuCommand(string label,string glyph,string? value,bool toggle) :
    ToolStripMenuItem(label.Replace("&","&&"))
{
    internal readonly string Label=label, Glyph=glyph;
    internal string? Value {get;private set;}=value;
    internal readonly bool Toggle=toggle;
    internal Reading? Device;
    internal bool Low;
    internal bool KeepOpen;
    internal float? RefreshAngle;
    protected override bool DismissWhenClicked=>!KeepOpen && base.DismissWhenClicked;
    internal void SetValue(string? value)
    {
        Value=value;
        AccessibleName=value==null?Label:Label+" "+value;
        if(SystemInformation.HighContrast)Text=AccessibleName.Replace("&","&&");
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        if(Owner?.Renderer is FluentMenu theme)theme.PaintCommand(e.Graphics,this);
        else base.OnPaint(e);
    }
}

sealed class FluentMenu : ToolStripRenderer, IDisposable
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint window,int key,ref int value,int bytes);
    readonly float scale;
    readonly bool dark;
    readonly Font body,small,number,symbol,chevron;
    readonly Color paper,hover,text,muted,line,accent;
    // Keep a short crossing delay local to this menu tree. Repeated moves within
    // one row must not postpone the switch, even with a high-polling-rate mouse.
    readonly System.Windows.Forms.Timer switchTimer=new(){Interval=60};
    MenuCommand? pending;
    const TextFormatFlags MeasureFlags=TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix;
    const TextFormatFlags Format=MeasureFlags|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis;
    static int Measure(string caption,Font font)=>
        TextRenderer.MeasureText(caption,font,new Size(int.MaxValue,int.MaxValue),MeasureFlags).Width;

    FluentMenu(bool dark,float scale)
    {
        switchTimer.Tick+=SwitchSubmenu;
        this.dark=dark;
        this.scale=scale;
        paper=Hex(dark?0x2c2c2c:0xf9f9f9);
        hover=Hex(dark?0x3b3b3b:0xebebeb);
        line=Hex(dark?0x454545:0xe0e0e0);
        text=Hex(dark?0xf5f5f5:0x1b1b1b);
        muted=Hex(dark?0xc4c4c4:0x616161);
        accent=Hex(dark?0x76c7ff:0x0067c0);
        body=new("Microsoft YaHei UI",14*scale,GraphicsUnit.Pixel);
        small=new("Microsoft YaHei UI",12*scale,GraphicsUnit.Pixel);
        number=new("Segoe UI",14*scale,FontStyle.Regular,GraphicsUnit.Pixel);
        symbol=new("Segoe Fluent Icons",16*scale,GraphicsUnit.Pixel);
        chevron=new("Segoe Fluent Icons",11*scale,GraphicsUnit.Pixel);
    }
    void TrackRow(object? sender,MouseEventArgs e)
    {
        if(sender is not MenuCommand {Selected:true,Enabled:true} row || row==pending ||
            e.Button!=MouseButtons.None || row.Pressed)return;
        CancelSwitch();
        if(!row.HasDropDownItems && row.Owner?.Items.OfType<MenuCommand>().Any(c=>c.Pressed)!=true)return;
        pending=row;
        row.Owner?.Invalidate();
        switchTimer.Start();
    }
    void CancelSwitch()
    {
        switchTimer.Stop();
        pending=null;
    }
    void SwitchSubmenu(object? sender,EventArgs e)
    {
        var row=pending;
        CancelSwitch();
        if(row is not {IsDisposed:false,Enabled:true,Selected:true,Owner:ToolStripDropDown {Visible:true} parent})return;
        foreach(var sibling in parent.Items.OfType<MenuCommand>())
            if(sibling!=row && sibling.Pressed && sibling.HasDropDownItems)sibling.HideDropDown();
        if(!parent.Visible || row.IsDisposed)return;
        if(row.HasDropDownItems && !row.Pressed)row.ShowDropDown();
    }
    int Px(float n)=>(int)Math.Round(n*scale,MidpointRounding.AwayFromZero);
    public static void Apply(ContextMenuStrip menu,bool dark,float scale)
    {
        if(SystemInformation.HighContrast)return;
        var style=new FluentMenu(dark,scale);
        menu.Disposed+=(_,_)=>style.Dispose();
        style.Style(menu,true);
    }
    void Style(ToolStripDropDownMenu m,bool root)
    {
        m.SuspendLayout();
        m.ShowImageMargin=m.ShowCheckMargin=false;
        m.DropShadowEnabled=true;
        m.BackColor=paper;
        m.ForeColor=text;
        m.Renderer=this;
        m.Font=body;
        int width=Px(root?292:156);
        bool branches=m.Items.OfType<MenuCommand>().Any(c=>c.HasDropDownItems);
        if(branches)m.Closed+=(_,_)=>{if(pending?.Owner==m)CancelSwitch();};
        foreach(ToolStripItem item in m.Items)
        {
            if(item is not MenuCommand cmd)continue;
            if(branches)
            {
                cmd.MouseMove+=TrackRow;
                cmd.MouseLeave+=(_,_)=>{if(pending==cmd)CancelSwitch();};
            }
            int label=Measure(cmd.Label,body);
            int value=cmd.KeepOpen?Px(124):cmd.Value==null?0:Math.Min(Px(108),Measure(cmd.Value,small))+Px(16);
            int tail=cmd.Device!=null?Px(110):cmd.Toggle?Px(64):cmd.HasDropDownItems?Px(42):Px(20);
            width=Math.Max(width,Math.Min(Px(360),Px(42)+label+value+tail));
            if(cmd.HasDropDownItems && cmd.DropDown is ToolStripDropDownMenu child)Style(child,false);
        }
        m.MinimumSize=m.MaximumSize=new(width,0);
        for(int i=0;i<m.Items.Count;i++)
        {
            var item=m.Items[i];
            item.AutoSize=false;
            item.Margin=new Padding(0,i==0?Px(3):0,0,i==m.Items.Count-1?Px(3):0);
            int height=item is ToolStripSeparator?9:item is MenuCommand {Device:not null}?48:36;
            item.Size=new(width,Px(height));
        }
        m.HandleCreated+=StyleWindow;
        if(m.IsHandleCreated)StyleWindow(m,EventArgs.Empty);
        m.ResumeLayout(true);
    }
    void StyleWindow(object? sender,EventArgs e)
    {
        if(sender is not ToolStripDropDownMenu m)return;
        int corners=2,night=dark?1:0,border=ColorTranslator.ToWin32(Hex(dark?0x464646:0xd3d3d3));
        DwmSetWindowAttribute(m.Handle,20,ref night,4);
        DwmSetWindowAttribute(m.Handle,33,ref corners,4);
        DwmSetWindowAttribute(m.Handle,34,ref border,4);
    }
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)=>e.Graphics.Clear(paper);
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y=e.Item.Height/2;
        Line(e.Graphics,line,Px(12),y,e.Item.Width-Px(12),y);
    }
    public void PaintCommand(Graphics g,MenuCommand item)
    {
        int w=item.Width,h=item.Height,mid=h/2;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        bool hot=item.Selected || item.Pressed && pending?.Owner!=item.Owner;
        if(hot)Box(g,hover,Px(5),Px(1),w-Px(10),h-2*Px(1),Px(5));
        void Draw(string label,Font font,Color color,int left,int top,int right,int bottom,TextFormatFlags align=0)
        {
            if(right>left)TextRenderer.DrawText(g,label,font,Rectangle.FromLTRB(left,top,right,bottom),color,Format|align);
        }
        int end=w-Px(16),left=Px(42);
        if(item.HasDropDownItems)
        {
            Draw("\uE76C",chevron,muted,w-Px(34),0,w-Px(12),h,TextFormatFlags.HorizontalCenter);
            end=w-Px(40);
        }
        if(item.Device is {} d)
        {
            StripArt.DrawDevice(g,d,text,dark,Px(23),mid,Px(16));
            Color level=!d.Fresh?muted:d.Charging==true?accent:item.Low?Hex(dark?0xff958a:0xc42b1c):text;
            Draw(d.Level,number,level,end-Px(55),0,end,h,TextFormatFlags.Right);
            if(d.ShowBolt)
            {
                int span=Measure(d.Level,number);
                Glyph(g,"Bolt",level,end-span-Px(17),mid-Px(7),Px(14));
            }
            end-=Px(76);
            Draw(item.Label,body,text,left,Px(3),end,Px(26));
            Draw(d.State,small,muted,left,Px(25),end,h-Px(3));
            return;
        }
        if(item.RefreshAngle is float angle)
            Ink.Glyph(g,"Refresh",accent,Px(13),mid-Px(10),Px(20),angle);
        else if(item.Glyph.Length!=0 || item.Checked)
            Draw(item.Glyph.Length==0?"\uE73E":item.Glyph,symbol,item.Glyph.Length==0?accent:text,
                Px(10),0,Px(36),h,TextFormatFlags.HorizontalCenter);
        if(item.Toggle)
        {
            int width=Px(34),height=Px(18),x=end-width,y=mid-height/2;
            Box(g,item.Checked?accent:hot?hover:paper,x,y,width,height,height/2f,item.Checked?null:muted);
            int dot=Px(10);
            using var brush=new SolidBrush(item.Checked?(dark?Color.Black:Color.White):muted);
            g.FillEllipse(brush,(item.Checked?end-height:x)+(height-dot)/2,mid-dot/2,dot,dot);
            end=x-Px(12);
        }
        if(item.Value!=null)
        {
            int span=Math.Min(Px(108),Measure(item.Value,small)+Px(2));
            Draw(item.Value,small,muted,end-span,0,end,h,TextFormatFlags.Right);
            end-=span+Px(12);
        }
        Draw(item.Label,body,text,left,0,end,h);
    }
    public void Dispose()
    {
        switchTimer.Dispose();
        body.Dispose();small.Dispose();number.Dispose();symbol.Dispose();chevron.Dispose();
    }
}
