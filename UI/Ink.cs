using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using Microsoft.Win32;

namespace Wick;

sealed class Ink
{
    public static Color Hex(int rgb) => Color.FromArgb(unchecked((int)0xff000000) | rgb);
    public readonly bool Dark;
    public readonly Color Paper,Tile,Text,Muted,Edge,Accent,Selected;
    public Ink(bool dark)
    {
        Dark=dark;
        Paper=Hex(dark?0x1d2128:0xf5f7fa);
        Tile=Hex(dark?0x282d36:0xffffff);
        Text=Hex(dark?0xf1f5fa:0x172131);
        Muted=Hex(dark?0xabb7c6:0x556377);
        Edge=Hex(dark?0x39414d:0xdde3eb);
        Accent=Hex(dark?0x89c4ff:0x195fbc);
        Selected=Hex(dark?0x273f5c:0xe4effe);
    }
    public static bool SystemDark()
    {
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","SystemUsesLightTheme",1) is 0; }
        catch { return false; }
    }
    public Color Status(Reading r, Preferences options)
    {
        if(r.Link is Link.DriverMissing or Link.OtherDriver or Link.NoStatus or Link.Multiple)
            return Hex(Dark?0xf6c56a:0xa55a00);
        if(!r.Fresh) return Muted;
        if(r.Charging==true) return Accent;
        if(options.IsLow(r)) return Hex(Dark?0xff8379:0xc53731);
        if(r.Percent<=35) return Hex(Dark?0xf6c56a:0xb56500);
        return Hex(Dark?0x63dbaf:0x08805b);
    }
    public static Bitmap Surface(int w,int h) => new(Math.Max(1,w),Math.Max(1,h),PixelFormat.Format32bppPArgb);
    public static void Setup(Graphics g,float zoom)
    {
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.PixelOffsetMode=PixelOffsetMode.HighQuality;
        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        g.ScaleTransform(zoom,zoom);
    }
    public static GraphicsPath Round(float x,float y,float w,float h,float radius)
    {
        float d=Math.Min(Math.Min(w,h),radius*2);
        GraphicsPath p=new();
        p.AddArc(x,y,d,d,180,90);
        p.AddArc(x+w-d,y,d,d,270,90);
        p.AddArc(x+w-d,y+h-d,d,d,0,90);
        p.AddArc(x,y+h-d,d,d,90,90);
        p.CloseFigure();
        return p;
    }
    public static void Box(Graphics g,Color c,float x,float y,float w,float h,float radius,Color? border=null)
    {
        if (w<=0 || h<=0) return;
        using var path=Round(x,y,w,h,radius);
        using var brush=new SolidBrush(c);
        g.FillPath(brush,path);
        if(border!=null) {using Pen pen=new(border.Value,1);g.DrawPath(pen,path);}
    }
    public static void Line(Graphics g,Color c,float x,float y,float x2,float y2,float width=1)
    {
        using Pen pen=new(c,width);
        g.DrawLine(pen,x,y,x2,y2);
    }
    public static void Label(Graphics g,string text,Color color,float size,float x,float y,float w,float h,
        bool bold=false, StringAlignment align=StringAlignment.Near, bool numeric=false)
    {
        using Font f=new(numeric?"Segoe UI":"Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
        using SolidBrush brush=new(color);
        using StringFormat fmt=new(StringFormat.GenericTypographic){ Alignment=align,LineAlignment=StringAlignment.Center,
            Trimming=StringTrimming.EllipsisCharacter, FormatFlags=StringFormatFlags.NoWrap };
        g.DrawString(text,f,brush,new RectangleF(x,y,w,h),fmt);
    }
    public static void Glyph(Graphics g,string kind,Color color,float x,float y,float size,float angle=0)
    {
        var state=g.Save();
        g.TranslateTransform(x,y);
        g.ScaleTransform(size/24,size/24);
        if(angle!=0)
        {
            g.TranslateTransform(12,12);
            g.RotateTransform(angle);
            g.TranslateTransform(-12,-12);
        }
        using Pen p=new(color,1.85f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
        using SolidBrush b=new(color);
        switch(kind)
        {
            case "Bolt":
                g.FillPolygon(b,new PointF[]{new(14,0),new(3,14),new(10,14),new(8,24),new(21,9),new(14,9)});
                break;
            case "Refresh":
                g.DrawArc(p,3.5f,3.5f,17,17,10,318);
                g.DrawLines(p,new PointF[]{new(14.2f,7.6f),new(19.6f,7.6f),new(19.6f,2.2f)});
                break;
            case "More":
                for(int i=0;i<3;i++)g.FillEllipse(b,3+i*7,10,3.5f,3.5f);
                break;
            case "Close":
                g.DrawLine(p,5,5,19,19);g.DrawLine(p,19,5,5,19);
                break;
            case "Arrow":
                g.DrawLines(p,new PointF[]{new(8,5),new(15,12),new(8,19)});
                break;
        }
        g.Restore(state);
    }

    public static Bitmap TrayBattery(int size,bool dark)
    {
        var bmp=Surface(size,size);
        using var g=Graphics.FromImage(bmp);
        Setup(g,size/24f);
        var color=Hex(dark?0xf5f6f8:0x1a1b1f);
        using var pen=new Pen(color,size<=20?1.9f:1.65f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round};
        using var cell=Round(1.45f,5.65f,18.7f,12.7f,3);
        g.DrawPath(pen,cell);
        g.DrawLine(pen,22.5f,10.55f,22.5f,13.45f);
        Box(g,color,4,8.2f,8.2f,7.6f,1.25f);
        return bmp;
    }
    public static Bitmap Logo(int size)
    {
        var bmp=Surface(size,size);
        using var g=Graphics.FromImage(bmp);
        Setup(g,size/32f);
        Box(g,Hex(0x172131),0,0,32,32,8);
        using var cell=Round(5,9,20,14,3);
        using var pen=new Pen(Hex(0xf2f7fb),2.2f);
        g.DrawPath(pen,cell);
        Box(g,Hex(0xf2f7fb),27,13,2,6,1);
        Box(g,Hex(0x63dbaf),8,12,10,8,1.5f);
        return bmp;
    }
}
