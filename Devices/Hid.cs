using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;

namespace Wick.Devices;

record Endpoint(string Path, string Product, ushort Page, ushort Usage, int Input, int Output, byte Report)
{
    public bool Mouse => Report==8;
}

sealed class Hid : IDisposable
{
    private readonly SafeFileHandle file;
    private readonly ManualResetEvent signal = new(false);
    private readonly Endpoint endpoint;
    private const uint AsyncFlag=0x40000000;
    [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)]
    static extern int CM_Get_Device_Interface_List_SizeW(out uint n,ref Guid id,string? device,uint flags);
    [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)]
    static extern int CM_Get_Device_Interface_ListW(ref Guid id,string? device,[Out] char[] buf,uint n,uint flags);
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")] static extern byte HidD_GetPreparsedData(SafeFileHandle f,out nint data);
    [DllImport("hid.dll")] static extern byte HidD_FreePreparsedData(nint data);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(nint data,[Out] ushort[] caps);
    [DllImport("hid.dll")] static extern int HidP_InitializeReportForID(int type,byte id,nint data,[Out] byte[] report,int size);
    [DllImport("hid.dll")] static extern byte HidD_GetProductString(SafeFileHandle f,[Out] byte[] text,int bytes);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string path,uint access,uint share,nint security,uint mode,uint flags,nint template);
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern unsafe bool ReadFile(SafeFileHandle f,byte* buf,int len,nint ignored,NativeOverlapped* ov);
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern unsafe bool WriteFile(SafeFileHandle f,byte* buf,int len,nint ignored,NativeOverlapped* ov);
    [DllImport("kernel32.dll")] static extern unsafe bool CancelIoEx(SafeFileHandle f,NativeOverlapped* ov);
    [DllImport("kernel32.dll")] static extern unsafe bool GetOverlappedResult(SafeFileHandle f,NativeOverlapped* ov,out int bytes,bool wait);
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput input);
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size, Tick; }
    public static bool Idle()
    {
        LastInput x=new(){Size=8};
        return GetLastInputInfo(ref x) && unchecked(Environment.TickCount-(int)x.Tick)>=Radio.IdleMs;
    }

    // Open only vendor collections for battery queries. No keyboard or pointer input reads.
    private static Endpoint? Inspect(string path, SafeFileHandle f, bool mouse, Action<string>? trace)
    {
        if (f.IsInvalid || HidD_GetPreparsedData(f,out nint data)==0) return null;
        try
        {
            ushort[] caps=new ushort[32];
            if (HidP_GetCaps(data,caps)!=0x110000 || caps[1]<0xff00) return null;
            byte[] text=new byte[256];
            if(HidD_GetProductString(f,text,text.Length)==0) return null;
            string product=Encoding.Unicode.GetString(text).TrimEnd('\0',' ');
            byte report=(byte)(mouse?8:4);
            int input=caps[2], output=caps[3];
            bool valid=input is >=17 and <=128 && output is >=17 and <=128 &&
                HidP_InitializeReportForID(0,report,data,new byte[input],input)==0x110000 &&
                HidP_InitializeReportForID(1,report,data,new byte[output],output)==0x110000;
            trace?.Invoke($"{product} {caps[1]:X4}:{caps[0]:X4} in={input} out={output} report={report} supported={valid}");
            if (!valid) return null;
            if (mouse)
            {
                if (!product.Equals("Nearlink Mouse Dongle",StringComparison.OrdinalIgnoreCase) ||
                    caps[1]!=0xff02 || caps[0]!=2) return null;
            }
            else if (!product.Equals("Wireless Gaming Keyboard",StringComparison.OrdinalIgnoreCase)
                || caps[1]!=0xff1c || caps[0]!=0x92 || input!=64 || output!=64) return null;
            return new(path,product,caps[1],caps[0],input,output,report);
        }
        finally { HidD_FreePreparsedData(data); }
    }
    const string KeyboardHardware="VID_320F&PID_5088",MouseHardware="VID_373B&PID_10C9";
    const string KeyboardPrefix=@"\\?\hid#"+KeyboardHardware+"&";
    const string MousePrefix=@"\\?\hid#"+MouseHardware+"&";
    internal static long ReceiverArrival(bool mouse,string[]? devices=null)=>
        Pnp.UsbArrival(@"USB\"+(mouse?MouseHardware:KeyboardHardware),devices);
    static string[] Paths()
    {
        HidD_GetHidGuid(out Guid id);
        if(CM_Get_Device_Interface_List_SizeW(out uint n,ref id,null,0)!=0 || n>4000000) return [];
        char[] list=new char[n];
        if(CM_Get_Device_Interface_ListW(ref id,null,list,n,0)!=0) return [];
        return new string(list).Split('\0',StringSplitOptions.RemoveEmptyEntries);
    }
    // Normal scans only look for the keyboard's ID in the Windows interface list.
    // Never open its HID collections to discover devices, including on hover or F5.
    public static (Endpoint? Mouse,bool Keyboard) Discover(Action<string>? trace=null)
    {
        var paths=Paths();
        return (Match(paths,true,null,trace),paths.Any(p=>p.StartsWith(KeyboardPrefix,StringComparison.OrdinalIgnoreCase)));
    }
    public static Endpoint? FindKeyboard(Func<bool> allowed)=>Match(Paths(),false,allowed,null);
    public static int KeyboardOpens { get; private set; }
    public static int KeyboardWrites { get; private set; }
    static Endpoint? Match(string[] paths,bool mouse,Func<bool>? allowed,Action<string>? trace)
    {
        Endpoint? result=null;
        foreach(string path in paths)
        {
            if(!path.StartsWith(mouse?MousePrefix:KeyboardPrefix,StringComparison.OrdinalIgnoreCase))continue;
            if(!mouse)
            {
                if(allowed?.Invoke()!=true)return null;
                KeyboardOpens++;
            }
            using var meta=CreateFileW(path,0,3,0,3,AsyncFlag,0);
            if(Inspect(path,meta,mouse,trace) is not {} e)continue;
            if(result!=null)return null;
            result=e;
        }
        return result;
    }
    public Hid(Endpoint e)
    {
        endpoint=e;
        if(!e.Mouse)KeyboardOpens++;
        file=CreateFileW(e.Path,0xc0000000,3,0,3,AsyncFlag,0);
        if (Inspect(e.Path,file,e.Mouse,null)!=e)
        {
            Dispose();
            throw new IOException("接收器忙或接口已变化");
        }
    }
    private unsafe int Transfer(byte[] bytes,int ms,bool write)
    {
        signal.Reset();
        NativeOverlapped ov=new(){EventHandle=signal.SafeWaitHandle.DangerousGetHandle()};
        fixed (byte* data=bytes)
        {
            bool done=write?WriteFile(file,data,bytes.Length,0,&ov):ReadFile(file,data,bytes.Length,0,&ov);
            if (!done)
            {
                if(Marshal.GetLastWin32Error()!=997) throw new IOException("接口已断开");
                if(!signal.WaitOne(ms))
                {
                    // Finish cancellation before unpinning the buffer and releasing OVERLAPPED.
                    CancelIoEx(file,&ov);
                    return GetOverlappedResult(file,&ov,out int late,true)?late:0;
                }
            }
            if(!GetOverlappedResult(file,&ov,out int count,true)) throw new IOException("读取失败");
            return count;
        }
    }
    public bool Ask(byte[] request)
    {
        if(request.Length>endpoint.Output || request[0]!=endpoint.Report) return false;
        if(!endpoint.Mouse)KeyboardWrites++;
        byte[] packet=new byte[endpoint.Output];
        request.CopyTo(packet,0);
        return Transfer(packet,450,true)==packet.Length;
    }
    public byte[]? Next(int ms)
    {
        byte[] packet=new byte[endpoint.Input];
        return Transfer(packet,ms,false)==packet.Length ? packet:null;
    }
    public void Dispose(){file.Dispose();signal.Dispose();}
}
