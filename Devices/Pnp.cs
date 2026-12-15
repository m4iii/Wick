using System.Runtime.InteropServices;

namespace Wick.Devices;

static class Pnp
{
    [StructLayout(LayoutKind.Sequential)]
    struct Property(Guid guid, uint id) { public Guid Key=guid; public uint Index=id; }
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)]
    static extern int CM_Get_Device_ID_List_SizeW(out uint size,string filter,uint flags);
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)]
    static extern int CM_Get_Device_ID_ListW(string filter,[Out]char[] buffer,uint size,uint flags);
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)]
    public static extern int CM_Locate_DevNodeW(out uint dev,string path,uint flags);
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)]
    static extern int CM_Get_DevNode_PropertyW(uint dev,ref Property key,out uint type,[Out]byte[] value,ref int size,uint flags);
    public static byte[]? Read(uint dev,string id,uint index)
    {
        var key=new Property(new Guid(id),index);
        var buf=new byte[512];
        int n=buf.Length;
        return CM_Get_DevNode_PropertyW(dev,ref key,out _,buf,ref n,0)==0 && n>0 ? buf[..n]:null;
    }

    public static string[] Present(string bus)
    {
        const uint presentEnumerator=0x101;
        for(int attempt=0;attempt<2;attempt++)
        {
            if(CM_Get_Device_ID_List_SizeW(out uint size,bus,presentEnumerator)!=0 || size>4000000)break;
            char[] list=new char[size];
            if(CM_Get_Device_ID_ListW(bus,list,size,presentEnumerator)==0)
                return new string(list).Split('\0',StringSplitOptions.RemoveEmptyEntries);
        }
        return [];
    }
}
