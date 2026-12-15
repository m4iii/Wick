using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Wick.Devices;

// Optional, one device instance only. Never stage a package, trust a certificate or change
// the composite parent, USB audio, HID, or any interface with an existing service.
static class MicDriver
{
    [StructLayout(LayoutKind.Sequential)]
    struct Node { public int Size; public Guid Class; public uint DevInst; public nint Reserved; }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    unsafe struct Options
    {
        public int Size,Flags,FlagsEx;
        public nint Parent,Handler,Context,Queue,ClassReserved;
        public int Reserved;
        public fixed char Path[260];
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    unsafe struct Driver
    {
        public int Size,Type;
        public nint Reserved;
        public fixed char Names[256*3];
        public System.Runtime.InteropServices.ComTypes.FILETIME Date;
        public ulong Version;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    unsafe struct Detail
    {
        public int Size;
        public System.Runtime.InteropServices.ComTypes.FILETIME Date;
        public int Offset,Length;
        public nint Reserved;
        public fixed char Section[256];
        public fixed char Inf[260];
        public fixed char Description[256];
        public char FirstId;
    }
    const string Api="setupapi.dll";
    [DllImport(Api,SetLastError=true)] static extern nint SetupDiCreateDeviceInfoList(nint cls,nint hwnd);
    [DllImport(Api)] static extern bool SetupDiDestroyDeviceInfoList(nint set);
    [DllImport(Api,SetLastError=true,CharSet=CharSet.Unicode)]
    static extern bool SetupDiOpenDeviceInfoW(nint set,string instance,nint hwnd,int flags,ref Node node);
    [DllImport(Api,SetLastError=true)] static extern bool SetupDiGetDeviceInstallParamsW(nint set,nint node,ref Options options);
    [DllImport(Api,SetLastError=true)] static extern bool SetupDiSetDeviceInstallParamsW(nint set,nint node,ref Options options);
    [DllImport(Api,SetLastError=true)] static extern bool SetupDiBuildDriverInfoList(nint set,nint node,int kind);
    [DllImport(Api,SetLastError=true)] static extern bool SetupDiEnumDriverInfoW(nint set,ref Node node,int kind,int index,ref Driver driver);
    [DllImport(Api,SetLastError=true)]
    static extern unsafe bool SetupDiGetDriverInfoDetailW(nint set,ref Node node,ref Driver driver,Detail* detail,int size,out int needed);
    [DllImport("newdev.dll",SetLastError=true)]
    static extern bool DiInstallDevice(nint owner,nint set,ref Node node,ref Driver driver,int flags,out bool reboot);
    [DllImport("cfgmgr32.dll")]
    static extern uint CM_Open_DevNode_Key(uint node,uint access,uint profile,uint disposition,out SafeRegistryHandle key,uint flags);

    static void Require(bool ok)
    {
        if(!ok)throw new Win32Exception(Marshal.GetLastPInvokeError());
    }
    public static bool Admin
    {
        get
        {
            using var user=WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }
    public static string Probe(Action<string> log)
    {
        try { SelectInboxDriver(false,log);return "Windows winusb.inf · WINUSB · available"; }
        catch(Exception e) {return e.Message;}
    }
    public static int Enable()
    {
        if(!Admin)return 5;
        try { return SelectInboxDriver(true)?3010:0; }
        catch(Win32Exception e){return e.NativeErrorCode;}
        catch(UnauthorizedAccessException){return 5;}
        catch(Exception){return 1168;}
    }
    static unsafe bool SelectInboxDriver(bool install,Action<string>? log=null)
    {
        var devices=DjiMic.Connected();
        if(devices.Length!=1 || DjiMic.Inspect(devices[0])!=Link.DriverMissing)
            throw new InvalidOperationException("需要一个尚未安装驱动的 DJI Mic Mini 电量接口。");
        string id=devices[0];
        string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"INF","winusb.inf");
        if(!Path.IsPathFullyQualified(path) || path.Length>=260 || !File.Exists(path))throw new FileNotFoundException();
        var set=SetupDiCreateDeviceInfoList(0,0);
        Require(set!=-1);
        try
        {
            Options settings=new(){Size=sizeof(Options)};
            Require(SetupDiGetDeviceInstallParamsW(set,0,ref settings));
            settings.Flags|=0x10000; // DI_ENUMSINGLEINF
            settings.FlagsEx|=0x800; // Include PnP entries in the class list (DI_FLAGSEX_ALLOWEXCLUDEDDRVS).
            (path+"\0").AsSpan().CopyTo(new Span<char>(settings.Path,260));
            Require(SetupDiSetDeviceInstallParamsW(set,0,ref settings));
            const int ClassList=1;
            Require(SetupDiBuildDriverInfoList(set,0,ClassList));
            Node node=new(){Size=sizeof(Node)};
            const int InheritClassDrivers=2;
            Require(SetupDiOpenDeviceInfoW(set,id,0,InheritClassDrivers,ref node));
            if(!DjiMic.VendorInterface(node.DevInst))throw new InvalidOperationException("接口硬件标识不匹配。");
            byte* data=stackalloc byte[8192];
            for(int i=0;i<64;i++)
            {
                Driver driver=new(){Size=sizeof(Driver)};
                if(!SetupDiEnumDriverInfoW(set,ref node,ClassList,i,ref driver))
                {
                    Require(Marshal.GetLastPInvokeError()==259);
                    break;
                }
                var detail=(Detail*)data;
                detail->Size=sizeof(Detail);
                Require(SetupDiGetDriverInfoDetailW(set,ref node,ref driver,detail,8192,out int size));
                if(size<sizeof(Detail) || size>8192)continue;
                string section=new(detail->Section),inf=new(detail->Inf);
                var ids=new ReadOnlySpan<char>(&detail->FirstId,(size-(int)((byte*)&detail->FirstId-data))/2);
                int end=ids.IndexOf('\0');
                log?.Invoke($"{section} · {inf} · {ids[..Math.Max(0,end)].ToString()}");
                if(end<1 || !ids[..end].Equals(@"USB\MS_COMP_WINUSB",StringComparison.OrdinalIgnoreCase) ||
                   !path.Equals(inf,StringComparison.OrdinalIgnoreCase) ||
                   !section.Equals("WINUSB",StringComparison.OrdinalIgnoreCase))continue;
                if(!install)return false;
                if(DjiMic.Inspect(id)!=Link.DriverMissing ||
                   Pnp.CM_Locate_DevNodeW(out uint dev,id,0)!=0 || dev!=node.DevInst)
                    throw new InvalidOperationException("设备状态已变化。");
                return Bind(set,ref node,ref driver);
            }
            throw new InvalidOperationException("Windows 未提供可选择的内置 WinUSB 驱动。");
        }
        finally {SetupDiDestroyDeviceInfoList(set);}
    }

    // Inbox winusb.inf relies on the device supplying an interface GUID. Register one
    // on this exact function only if none exists, so WinUSB can expose its device path.
    static bool Bind(nint set,ref Node node,ref Driver driver)
    {
        const string name="DeviceInterfaceGUIDs";
        const uint queryAndSetValue=3;
        if(CM_Open_DevNode_Key(node.DevInst,queryAndSetValue,0,0,out var handle,0)!=0)
            throw new UnauthorizedAccessException();
        using var store=handle;
        using var key=RegistryKey.FromHandle(handle);
        bool added=key.GetValue(name)==null && key.GetValue("DeviceInterfaceGUID")==null;
        if(added) key.SetValue(name,new[]{DjiMic.InterfaceId},RegistryValueKind.MultiString);
        if(DiInstallDevice(0,set,ref node,ref driver,0,out bool reboot))return reboot;
        int error=Marshal.GetLastPInvokeError();
        if(added && key.GetValue(name) is string[] values && values is [DjiMic.InterfaceId])
            key.DeleteValue(name,false);
        throw new Win32Exception(error);
    }
}
