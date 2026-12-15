using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using static Wick.Ink;

namespace Wick;

// Horizontal percentage layout, BatteryHub v2.9 (src/bin/taskbar.rs).
// All widths below are ink widths in physical pixels, including the final percent sign.
sealed class StripArt
{
    readonly record struct Mark(int W,int H,byte[] Alpha);
    static readonly Dictionary<(string,int,bool,bool),Mark> cache=[];
    readonly Mark icon,level,tail;
    readonly int pad,iconGap,tailGap,inset,litWidth;
    public int Width { get; }
    public int LevelLeft=>pad+icon.W+iconGap;
    public int LevelRight=>LevelLeft+level.W;
    public static int TrayGap(float scale)=>(int)(2*scale);

    public StripArt(Reading d,float scale,bool dark)
    {
        int Px(int v)=>(int)Math.Round(v*scale,MidpointRounding.AwayFromZero);
        pad=Px(8);
        iconGap=Px(5);
        inset=Px(4);
        icon=DeviceMark(d,Px(16),dark);
        // The Segoe UI fallback uses one logical pixel less.
        level=Measure(d.Level,Px(13),false,dark,Px(12));
        if(d.Charging==true)
        {
            tailGap=Px(2);
            tail=Measure("\uE945",Px(11),true,dark);
        }
        Width=LevelRight+tailGap+tail.W+pad;
        litWidth=Width-pad+Px(14)/2;
    }

    public Bitmap Paint(Reading d,Preferences prefs,Ink ink,int height,bool hot,int minWidth=0)
    {
        int extra=Math.Max(0,minWidth-Width);
        var bmp=Surface(Width+extra,height);
        using var g=Graphics.FromImage(bmp);
        g.Clear(Color.FromArgb(1,0,0,0));
        Setup(g,1);
        var background=ink.Dark?Color.FromArgb(21,Color.White):Color.FromArgb(14,Color.Black);
        if(hot)Box(g,background,0,inset,litWidth+extra,height-2*inset,inset);
        if(extra>0)g.TranslateTransform(extra/2,0);
        Color fg=d.Fresh && !prefs.IsLow(d) && d.Percent>35 && d.Charging!=true?ink.Text:ink.Status(d,prefs);
        int top=(height-icon.H)/2;
        PaintMark(g,icon,fg,pad,top);
        PaintMark(g,level,fg,LevelLeft,(height-level.H)/2);
        if(tail.W>0)PaintMark(g,tail,fg,LevelRight+tailGap,(height-tail.H)/2);
        return bmp;
    }

    // Use the same DPI-specific Windows glyph and transmitter number on every surface.
    static Mark DeviceMark(Reading d,int pixels,bool dark)
    {
        string symbol=d.Kind switch {
            Kind.Mouse=>"\uE962", Kind.Keyboard=>"\uE765", Kind.Microphone=>"\uE720",
            Kind.Headset=>"\uE7F6", Kind.Bluetooth=>"\uE702", _=>"\uE83F"
        };
        var mark=Measure(symbol,pixels,true,dark);
        if(d.Kind!=Kind.Microphone || !d.Gauge.HasValue || d.Id.Length==0)return mark;
        var number=Measure(d.Id[^1..],(pixels+1)/2,false,dark);
        int x=mark.W-number.W;
        if(x<1 || number.H>=mark.H)return mark;
        // Clear only the glyph mask so a highlighted row remains visible behind the number.
        var alpha=(byte[])mark.Alpha.Clone();
        for(int y=0;y<=number.H;y++)
        {
            Array.Clear(alpha,y*mark.W+x-1,number.W+1);
            if(y<number.H)Array.Copy(number.Alpha,y*number.W,alpha,y*mark.W+x,number.W);
        }
        return new(mark.W,mark.H,alpha);
    }

    public static void DrawDevice(Graphics g,Reading device,Color color,bool dark,float cx,float cy,float size=16)
    {
        // Panels use logical coordinates and ToolStrip uses physical pixels.
        PointF[] points=[new(cx,cy),new(cx+size,cy)];
        g.TransformPoints(CoordinateSpace.Device,CoordinateSpace.World,points);
        int pixels=Math.Max(1,(int)Math.Round(points[1].X-points[0].X,MidpointRounding.AwayFromZero));
        var mark=DeviceMark(device,pixels,dark);
        var state=g.Save();
        g.ResetTransform();
        PaintMark(g,mark,color,(int)Math.Round(points[0].X-mark.W/2f),(int)Math.Round(points[0].Y-mark.H/2f));
        g.Restore(state);
    }

    static void PaintMark(Graphics g,Mark mark,Color color,int left,int top)
    {
        using var tile=Surface(mark.W,mark.H);
        for(int y=0;y<mark.H;y++)
            for(int x=0;x<mark.W;x++)
            {
                byte a=mark.Alpha[y*mark.W+x];
                if(a!=0)tile.SetPixel(x,y,Color.FromArgb(a,color));
            }
        g.DrawImageUnscaled(tile,left,top);
    }

    [DllImport("gdi32.dll",CharSet=CharSet.Unicode)]
    static extern nint CreateFontW(int height,int width,int angle,int orientation,int weight,uint italic,
        uint underline,uint strike,uint charset,uint output,uint clip,uint quality,uint pitch,string family);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc,nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] static extern int SetBkMode(nint dc,int mode);
    [DllImport("gdi32.dll")] static extern bool PatBlt(nint dc,int x,int y,int w,int h,uint op);
    [DllImport("gdi32.dll")] static extern uint SetTextColor(nint dc,uint color);
    [DllImport("gdi32.dll",CharSet=CharSet.Unicode)] static extern int GetTextFaceW(nint dc,int count,StringBuilder name);
    [DllImport("gdi32.dll",CharSet=CharSet.Unicode)] static extern bool TextOutW(nint dc,int x,int y,string text,int length);

    static Mark Measure(string text,int pixels,bool symbol,bool dark,int fallbackPixels=0)
    {
        var key=(text,pixels,symbol,dark);
        if(cache.TryGetValue(key,out var m))return m;
        // Rasterize with Windows' actual font at this DPI. Side bearings vary by glyph and
        // are stripped before horizontal spacing is applied. No assumed character width.
        using var image=new Bitmap((text.Length+2)*pixels+8,2*pixels+8,PixelFormat.Format32bppRgb);
        using(var g=Graphics.FromImage(image))
        {
            var dc=g.GetHdc();
            try
            {
                // GDI+ can supply a temporary DC. Fill that DC before ClearType samples its background.
                PatBlt(dc,0,0,image.Width,image.Height,dark?0x00000042u:0x00FF0062u);
                var preferred=symbol?"Segoe Fluent Icons":"Segoe UI Variable Text";
                var fallback=symbol?"Segoe MDL2 Assets":"Segoe UI";
                foreach(string face in new[]{preferred,fallback})
                {
                    int size=face==fallback && fallbackPixels>0?fallbackPixels:pixels;
                    nint font=CreateFontW(-size,0,0,0,400,0,0,0,1,0,0,5,0,face);
                    if(font==0)continue;
                    var old=SelectObject(dc,font);
                    try
                    {
                        var actual=new StringBuilder(64);
                        GetTextFaceW(dc,actual.Capacity,actual);
                        if(face==preferred && !actual.ToString().Equals(face,StringComparison.OrdinalIgnoreCase))continue;
                        SetBkMode(dc,1);
                        SetTextColor(dc,dark?0xffffffu:0u);
                        if(TextOutW(dc,4,4,text,text.Length))break;
                    }
                    finally {SelectObject(dc,old);DeleteObject(font);}
                }
            }
            finally {g.ReleaseHdc(dc);}
        }
        int left=image.Width,right=-1,top=image.Height,bottom=-1;
        var raw=new byte[image.Width*image.Height];
        for(int y=0;y<image.Height;y++)
        for(int x=0;x<image.Width;x++)
        {
            var c=image.GetPixel(x,y);
            int brightness=(c.R+c.G+c.B)/3;
            byte a=(byte)(dark?brightness:255-brightness);
            if(a==0)continue;
            raw[y*image.Width+x]=a;
            left=Math.Min(left,x);right=Math.Max(right,x);
            top=Math.Min(top,y);bottom=Math.Max(bottom,y);
        }
        if(right<left)throw new InvalidOperationException("无法绘制任务栏文字");
        int w=right-left+1,h=bottom-top+1;
        var cropped=new byte[w*h];
        for(int i=0;i<h;i++)Array.Copy(raw,(top+i)*image.Width+left,cropped,i*w,w);
        if(cache.Count>=256)cache.Clear();
        return cache[key]=new(w,h,cropped);
    }
}
