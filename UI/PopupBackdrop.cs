using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Wick;

sealed partial class Popup
{
    [StructLayout(LayoutKind.Sequential)]
    struct Margins { public int Left,Right,Top,Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct BitmapHeader
    {
        public uint Size;
        public int Width,Height;
        public ushort Planes,Bits;
        public uint Compression,ImageSize;
        public int XPixels,YPixels;
        public uint Colors,Important;
    }
    [DllImport("dwmapi.dll")]
    static extern int DwmExtendFrameIntoClientArea(nint window,ref Margins margins);
    [DllImport("gdi32.dll")]
    static extern int SetDIBitsToDevice(nint dc,int x,int y,int width,int height,int srcX,int srcY,
        uint start,uint lines,nint pixels,ref BitmapHeader info,uint usage);

    bool acrylic;
    Bitmap? panelBuffer,buttonBuffer;

    internal void UpdateBackdrop()
    {
        if(!IsHandleCreated || !OperatingSystem.IsWindowsVersionAtLeast(10,0,22621))return;
        int night=Palette.Dark?1:0;
        DwmSetWindowAttribute(Handle,20,ref night,sizeof(int));
        // DWMSBT_TRANSIENTWINDOW lets Windows manage the flyout material and
        // respect system transparency preferences. No screen capture or blur pass.
        int material=SystemInformation.HighContrast?1:3;
        bool available=DwmSetWindowAttribute(Handle,38,ref material,sizeof(int))==0 && material==3;
        var margins=new Margins {Left=available?-1:0};
        acrylic=DwmExtendFrameIntoClientArea(Handle,ref margins)==0 && available;
        DoubleBuffered=!acrylic;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // PanelArt paints the background together with the foreground.
    }

    void DrawPanel(Graphics g,int buttonOnly,bool glass)
    {
        Ink.Setup(g,zoom);
        var current=Current;
        new PanelArt(Palette,Prefs,angles).Paint(g,current,Records.GetValueOrDefault(current?.Id??""),Rows,
            Expanded,week,offset,hovered,ageAt,Busy,capacity,buttonOnly,glass,historySlot);
    }

    // The standard WinForms back buffer loses the alpha channel required by DWM.
    // Transfer the premultiplied pixels directly, limiting spinner frames to one button.
    bool PaintGlass(PaintEventArgs e,int buttonOnly)
    {
        var rect=buttonOnly<0?ClientRectangle:e.ClipRectangle;
        if(rect.IsEmpty)return true;
        ref var buffer=ref (buttonOnly<0?ref panelBuffer:ref buttonBuffer);
        if(buffer==null || buffer.Size!=rect.Size)
        {
            buffer?.Dispose();
            buffer=Ink.Surface(rect.Width,rect.Height);
        }
        using(var g=Graphics.FromImage(buffer))
        {
            g.TranslateTransform(-rect.X,-rect.Y);
            DrawPanel(g,buttonOnly,true);
        }
        var info=new BitmapHeader {Size=(uint)Marshal.SizeOf<BitmapHeader>(),Width=rect.Width,
            Height=-rect.Height,Planes=1,Bits=32};
        var pixels=buffer.LockBits(new Rectangle(Point.Empty,rect.Size),ImageLockMode.ReadOnly,buffer.PixelFormat);
        try
        {
            nint dc=e.Graphics.GetHdc();
            try
            {
                return SetDIBitsToDevice(dc,rect.X,rect.Y,rect.Width,rect.Height,0,0,0,
                    (uint)rect.Height,pixels.Scan0,ref info,0)>0;
            }
            finally {e.Graphics.ReleaseHdc(dc);}
        }
        finally {buffer.UnlockBits(pixels);}
    }
}
