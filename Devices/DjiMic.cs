using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System.Text;
using System.Runtime.InteropServices;

namespace Wick.Devices;

static class DjiMic
{
    public const string RxId="dji-mini-rx";
    public const string InterfaceId="{0EF8F37F-30E9-4F7B-8309-65FBBA944CF0}";
    const string Hardware=@"USB\VID_2CA3&PID_4011&MI_06";
    const string DeviceProperties="A45C254E-DF1C-4EFD-8020-67D146A850E0";
    const byte BulkIn=0x86;
    public static bool Matches(string id)=>id.StartsWith(Hardware+@"\",StringComparison.OrdinalIgnoreCase);
    public static string[] Connected()=>Pnp.Present("USB").Where(Matches).ToArray();
    public static long ReceiverArrival(string[]? devices=null)=>Pnp.UsbArrival(Hardware,devices);
    public static bool VendorInterface(uint dev)
    {
        bool Includes(uint index,string value)=>Encoding.Unicode.GetString(Pnp.Read(dev,DeviceProperties,index)??[])
            .Split('\0').Contains(value,StringComparer.OrdinalIgnoreCase);
        return Includes(3,Hardware) && Includes(4,@"USB\Class_ff&SubClass_f0&Prot_00");
    }
    public static Reading Receiver(Link link,DateTimeOffset now)=>
        new(RxId,"DJI Mic Mini",Kind.Microphone,"USB 接收器",null,null,link,now);

    [DllImport("cfgmgr32.dll")] static extern int CM_Get_DevNode_Status(out uint status,out uint problem,uint node,uint flags);
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)]
    static extern int CM_Get_Device_Interface_List_SizeW(out uint n,ref Guid guid,string id,uint flags);
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)]
    static extern int CM_Get_Device_Interface_ListW(ref Guid guid,string id,[Out] char[] buf,uint n,uint flags);

    public static Link Inspect(string id,Action<string>? log=null)
    {
        if(!Matches(id) || Pnp.CM_Locate_DevNodeW(out uint dev,id,0)!=0 ||
            CM_Get_DevNode_Status(out _,out uint problem,dev,0)!=0)return Link.Offline;
        string service=Encoding.Unicode.GetString(Pnp.Read(dev,DeviceProperties,6)??[]).TrimEnd('\0');
        log?.Invoke($"MI_06 · problem={problem} · service={(service.Length==0?"none":service)}");
        if(problem==28 && service.Length==0)return Link.DriverMissing;
        if(problem!=0)return Link.Busy;
        return service.Equals("WINUSB",StringComparison.OrdinalIgnoreCase)?Link.Live:Link.OtherDriver;
    }
    static IEnumerable<string> Paths(string id)
    {
        HashSet<Guid> guids=[new(InterfaceId),new("A5DCBF10-6530-11D2-901F-00C04FB951ED")];
        try
        {
            using var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\"+id+@"\Device Parameters");
            if(key?.GetValue("DeviceInterfaceGUIDs") is string[] list)
                foreach(string entry in list)if(Guid.TryParse(entry,out var g))guids.Add(g);
            if(key?.GetValue("DeviceInterfaceGUID") is string single && Guid.TryParse(single,out var guid))guids.Add(guid);
        }
        catch(UnauthorizedAccessException) { }
        catch(System.Security.SecurityException) { }
        string prefix=@"\\?\"+id.Replace('\\','#')+"#";
        foreach(var item in guids)
        {
            var guid=item;
            if(CM_Get_Device_Interface_List_SizeW(out uint size,ref guid,id,0)!=0 || size is <2 or >65536)continue;
            char[] buffer=new char[size];
            if(CM_Get_Device_Interface_ListW(ref guid,id,buffer,size,0)!=0)continue;
            foreach(string path in new string(buffer).Split('\0',StringSplitOptions.RemoveEmptyEntries))
                if(path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))yield return path;
        }
    }
    [StructLayout(LayoutKind.Sequential,Pack=1)]
    struct Descriptor
    {
        public byte Length,Type,Number,Alternate,Endpoints,Class,Subclass,Protocol,Name;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Pipe
    {
        public int Type;
        public byte Id;
        public ushort Packet;
        public byte Interval;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string path,uint access,uint share,nint security,uint mode,uint flags,nint template);
    [DllImport("winusb.dll",SetLastError=true)] static extern bool WinUsb_Initialize(SafeFileHandle file,out nint usb);
    [DllImport("winusb.dll")] static extern bool WinUsb_Free(nint usb);
    [DllImport("winusb.dll")] static extern bool WinUsb_QueryInterfaceSettings(nint usb,byte alt,out Descriptor desc);
    [DllImport("winusb.dll")] static extern bool WinUsb_QueryPipe(nint usb,byte alt,byte index,out Pipe pipe);
    [DllImport("winusb.dll")] static extern bool WinUsb_SetPipePolicy(nint usb,byte pipe,uint policy,uint length,ref uint value);
    [DllImport("winusb.dll",SetLastError=true)]
    static extern bool WinUsb_ReadPipe(nint usb,byte pipe,[Out] byte[] bytes,uint length,out uint count,nint overlapped);

    static bool Ready(nint usb)
    {
        if(!WinUsb_QueryInterfaceSettings(usb,0,out var desc) || desc.Number!=6 || desc.Class!=0xff)return false;
        for(byte i=0;i<desc.Endpoints;i++)
        {
            if(!WinUsb_QueryPipe(usb,0,i,out var pipe) || pipe.Type!=2 || pipe.Id!=BulkIn)continue;
            uint timeout=700;
            return WinUsb_SetPipePolicy(usb,BulkIn,3,sizeof(uint),ref timeout);
        }
        return false;
    }
    public static Reading[] Poll(CancellationToken stop,Action<string>? log=null)
    {
        Reading[] Status(Link state)=>[Receiver(state,DateTimeOffset.Now)];
        var nodes=Connected();
        log?.Invoke($"2CA3:4011 · MI_06 count={nodes.Length}");
        if(nodes.Length==0)return [];
        if(nodes.Length>1)return Status(Link.Multiple);
        string id=nodes[0];
        var state=Inspect(id,log);
        if(state==Link.Offline)return [];
        if(state!=Link.Live)return Status(state);

        // WinUSB requires an overlapped handle. Read synchronously on the worker, with a
        // mandatory pipe timeout. There is no outstanding transfer when the buffer is released.
        foreach(string path in Paths(id))
        {
            using var file=CreateFileW(path,0xc0000000,3,0,3,0x40000000,0);
            if(file.IsInvalid || !WinUsb_Initialize(file,out nint usb))
            {log?.Invoke($"Open failed · Win32 {Marshal.GetLastPInvokeError()}");continue;}
            try
            {
                if(!Ready(usb)){log?.Invoke("MI_06 bulk 86 unavailable");continue;}
                var frames=new MicFrames();
                byte[] buffer=new byte[512];
                long end=Environment.TickCount64+3500;
                while(!stop.IsCancellationRequested && Environment.TickCount64<end)
                {
                    if(!WinUsb_ReadPipe(usb,BulkIn,buffer,(uint)buffer.Length,out uint used,0))
                    {
                        int code=Marshal.GetLastPInvokeError();
                        if(code==121)continue;
                        log?.Invoke($"Read failed · Win32 {code}");
                        return code==1167?[]:Status(Link.Busy);
                    }
                    if(used==0){stop.WaitHandle.WaitOne(20);continue;}
                    frames.Feed(buffer.AsSpan(0,(int)used),DateTimeOffset.Now);
                    if(frames.Accepted>=3 && frames.Latest![0].Id!=RxId)break;
                }
                log?.Invoke($"Valid status frames={frames.Accepted}");
                return frames.Latest??Status(Link.NoStatus);
            }
            finally { WinUsb_Free(usb); }
        }
        log?.Invoke("No usable WinUSB interface path");
        return Status(Link.Busy);
    }
}
