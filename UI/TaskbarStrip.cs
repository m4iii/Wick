using System.Runtime.InteropServices;

namespace Wick;

// Owned by our thread. Explorer hosts only the child HWND, no code runs in Explorer.
sealed class TaskbarStrip(Action<bool> click,Action movement,Action leave,Action<int> scroll) : NativeWindow,IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct MouseTrack { public uint Size,Flags; public nint Window; public uint HoverTime; }
    [DllImport("user32.dll")] static extern bool TrackMouseEvent(ref MouseTrack track);
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left,Top,Right,Bottom; public Rectangle Value=>Rectangle.FromLTRB(Left,Top,Right,Bottom); }
    [StructLayout(LayoutKind.Sequential,Pack=1)] struct Blend { public byte Op,Flags,Alpha,Format; }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern nint FindWindowW(string cls,string? title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern nint FindWindowExW(nint parent,nint after,string cls,string? title);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint wnd,out Rect rect);
    [DllImport("user32.dll")] static extern bool GetClientRect(nint wnd,out Rect rect);
    [DllImport("user32.dll")] static extern bool ScreenToClient(nint wnd,ref Point pt);
    [DllImport("user32.dll")] static extern bool IsWindow(nint wnd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint wnd);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint wnd);
    [DllImport("user32.dll")] static extern nint WindowFromPoint(Point p);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint h,int n);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint wnd,nint after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll",SetLastError=true)] static extern bool UpdateLayeredWindow(nint hwnd,nint dst,nint dest,
        ref Size size,nint src,ref Point source,uint key,ref Blend blend,uint flags);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc,nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);

    nint parent;
    string last="";
    bool visible,tracking;
    int wheelRemainder;
    // High-resolution wheels can send several partial deltas per notch.
    internal static int WheelSteps(nint wParam,ref int remainder)
    {
        const int notch=120;
        remainder+=unchecked((short)(wParam>>16));
        int steps=-(remainder/notch); // positive wheel delta moves up the list
        remainder%=notch;
        return steps;
    }
    public bool Visible=>visible && Handle!=0 && IsWindowVisible(Handle);
    public Rectangle Bounds=>Handle!=0 && GetWindowRect(Handle,out var rc)?rc.Value:Rectangle.Empty;
    public bool Hit(Point p)=>Visible && Bounds.Contains(p) && WindowFromPoint(p)==Handle;
    public bool Hover;
    public int HitCount { get; private set; }
    public int PaintCount { get; private set; }
    protected override void WndProc(ref Message m)
    {
        switch(m.Msg)
        {
            case 0x200: // WM_MOUSEMOVE
                HitCount++;
                if(!tracking)
                {
                    MouseTrack track=new(){Size=(uint)Marshal.SizeOf<MouseTrack>(),Flags=2,Window=Handle}; // TME_LEAVE
                    tracking=TrackMouseEvent(ref track);
                }
                movement();
                return;
            case 0x2A3: // WM_MOUSELEAVE
                wheelRemainder=0;
                tracking=false;
                leave();
                return;
            case 0x20A: // WM_MOUSEWHEEL, signed screen coordinates
                if(!Hit(new Point(unchecked((int)m.LParam))))break;
                int steps=WheelSteps(m.WParam,ref wheelRemainder);
                if(steps!=0)scroll(steps);
                return;
            case 0x202: case 0x205:
                click(m.Msg==0x205);
                return;
            case 0x21: m.Result=3; return;
            case 0x84: m.Result=1; return;
        }
        base.WndProc(ref m);
    }
    void Hide()
    {
        if(Handle!=0 && visible)ShowWindow(Handle,0);
        visible=tracking=false;last="";wheelRemainder=0;
    }
    public void Sync(Reading? device,Preferences prefs,Ink ink)
    {
        nint bar=FindWindowW("Shell_TrayWnd",null);
        if(device==null || prefs.TrayOnly || bar==0 || !IsWindowVisible(bar) || !GetClientRect(bar,out var area)) { Hide();return; }
        nint tray=FindWindowExW(bar,0,"TrayNotifyWnd",null);
        if(tray==0 || !GetWindowRect(tray,out var box)) { Hide();return; }
        var pos=box.Value.Location;
        ScreenToClient(bar,ref pos);
        int h=area.Value.Height;
        float scale=Math.Max(1,GetDpiForWindow(bar)/96f);
        if(h<24 || h>110*scale || pos.X<100) {Hide();return;}
        int right=pos.X-StripArt.TrayGap(scale);
        int gap=(int)(4*scale);
        // Respect any already running copy of the reference widgets.
        foreach(var cls in new[]{"WirelessBatteryLiteStrip","BatteryHubStrip","BatteryHub.Taskbar.Strip","TrafficMonitorTaskbarWnd"})
        {
            var sibling=FindWindowExW(bar,0,cls,null);
            if(sibling==0 || !IsWindowVisible(sibling) || !GetWindowRect(sibling,out var b)) continue;
            var pt=b.Value.Location;
            ScreenToClient(bar,ref pt);
            if(pt.X<right && pt.X+b.Value.Width>=right-(int)(28*scale))right=pt.X-gap;
        }
        string current=$"{right}/{h}/{scale}/{ink.Dark}/{Hover}/{device.Id}/{device.Level}/{device.Link}/{device.Charging}/{prefs.IsLow(device)}";
        if(parent==bar && last==current && Visible)return;
        var layout=new StripArt(device,scale,ink.Dark);
        // A shorter percentage must not move the hit target out from under the mouse.
        int width=Hover && parent==bar && Visible ? Math.Max(layout.Width,Bounds.Width) : layout.Width;
        int x=right-width;
        if (x<area.Right*0.53){Hide();return;}
        if(parent!=bar || Handle==0 || !IsWindow(Handle))
        {
            if(Handle!=0 && IsWindow(Handle)) DestroyHandle();
            parent=bar;
            last="";
            wheelRemainder=0;
            visible=tracking=false;
            CreateHandle(new CreateParams{
                Caption="Wick", Parent=bar, Style=0x40000000|0x04000000,
                ExStyle=0x00080000|0x08000000, X=x,Y=0,Width=width,Height=h
            });
        }
        if(Handle==0)return;
        using var image=layout.Paint(device,prefs,ink,h,Hover,width);
        if(!SetWindowPos(Handle,0,x,0,width,h,0x10|0x4000) || !Compose(image))
        {
            Hide();return;
        }
        ShowWindow(Handle,4);
        last=current;
        visible=true;
        PaintCount++;
    }
    public static Bitmap Draw(Reading d,Preferences prefs,Ink ink,float scale,int height,bool hot)=>
        new StripArt(d,scale,ink.Dark).Paint(d,prefs,ink,height,hot);
    internal bool ClearOfTray(out int separation)
    {
        separation=-1;
        var tray=FindWindowExW(parent,0,"TrayNotifyWnd",null);
        if(tray==0 || !GetWindowRect(tray,out var r))return false;
        var b=Bounds;
        separation=r.Left-b.Right;
        float scale=Math.Max(1,GetDpiForWindow(parent)/96f);
        int mid=b.Top+b.Height/2;
        return separation>=StripArt.TrayGap(scale)
            && Hit(new Point(b.Right-(int)(12*scale),mid))
            && WindowFromPoint(new Point(r.Left+1,mid))!=Handle
            && WindowFromPoint(new Point(r.Left+(int)(16*scale),mid))!=Handle;
    }
    bool Compose(Bitmap image)
    {
        nint dc=CreateCompatibleDC(0);
        nint bmp=image.GetHbitmap(Color.FromArgb(0));
        nint old=SelectObject(dc,bmp);
        try
        {
            var size=image.Size;
            Point pt=new();
            Blend blend=new(){Alpha=255,Format=1};
            bool result=UpdateLayeredWindow(Handle,0,0,ref size,dc,ref pt,0,ref blend,2);
            if(!result)Local.Error(new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
            return result;
        }
        finally {SelectObject(dc,old);DeleteObject(bmp);DeleteDC(dc);}
    }
    public void Dispose(){if(Handle!=0 && IsWindow(Handle))DestroyHandle();}
}
