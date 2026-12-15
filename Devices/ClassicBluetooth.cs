using System.Runtime.InteropServices;

namespace Wick.Devices;

// Windows' local list of classic Bluetooth devices. Never request an over-the-air inquiry.
static class ClassicBluetooth
{
    [StructLayout(LayoutKind.Sequential)]
    struct Search
    {
        public uint Size;
        public int Authenticated,Remembered,Unknown,Connected,IssueInquiry;
        public byte Timeout;
        public nint Radio;
    }
    [StructLayout(LayoutKind.Sequential)]
    unsafe struct DeviceInfo
    {
        public uint Size;
        public ulong Address;
        public uint Class;
        public int Connected,Remembered,Authenticated;
        public fixed ushort LastSeenAndUsed[16]; // two SYSTEMTIME structures
        public fixed char Name[248];
    }
    [DllImport("BluetoothApis.dll")] static extern nint BluetoothFindFirstDevice(ref Search search,ref DeviceInfo info);
    [DllImport("BluetoothApis.dll")] static extern bool BluetoothFindNextDevice(nint find,ref DeviceInfo info);
    [DllImport("BluetoothApis.dll")] static extern bool BluetoothFindDeviceClose(nint find);

    public static Dictionary<ulong,bool> Connections()
    {
        Dictionary<ulong,bool> links=[];
        Search search=new(){Size=(uint)Marshal.SizeOf<Search>(),Authenticated=1,Remembered=1,Connected=1,IssueInquiry=0};
        DeviceInfo info=new(){Size=(uint)Marshal.SizeOf<DeviceInfo>()};
        try
        {
            nint find=BluetoothFindFirstDevice(ref search,ref info);
            if(find==0)return links;
            try
            {
                do
                {
                    // Win32 BOOL may contain a bit mask. Keep a live link on any local radio.
                    links[info.Address]=info.Connected!=0 || links.GetValueOrDefault(info.Address);
                }while(BluetoothFindNextDevice(find,ref info));
            }
            finally { BluetoothFindDeviceClose(find); }
        }
        catch(Exception e) when(e is DllNotFoundException or EntryPointNotFoundException) { }
        return links;
    }
}
