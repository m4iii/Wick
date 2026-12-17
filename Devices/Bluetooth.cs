using static Wick.Devices.Pnp;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Wick.Devices;

// Windows attaches the percentage to a service node, e.g. Hands-Free AG, not necessarily the root.
static class Bluetooth
{
    internal sealed record Node(string Key,string Name,bool Root,ulong? Address,bool? Connected,int? Percent);
    const string ClassicPrefix=@"BTHENUM\DEV_";
    internal static ulong? AddressOf(string path)
    {
        if(!path.StartsWith(ClassicPrefix,StringComparison.OrdinalIgnoreCase))return null;
        var id=path.AsSpan(ClassicPrefix.Length);
        return id.Length>=13 && id[12]=='\\' &&
            ulong.TryParse(id[..12],NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out var address) &&
            address!=0 ? address : null;
    }
    static IEnumerable<string> Paths()
    {
        foreach(var bus in new[]{"BTHENUM","BTHLEDEVICE","BTHLE","BTHHFENUM","HID"})
            foreach(string id in Present(bus))
                if(bus!="HID" || id.Contains("BTH",StringComparison.OrdinalIgnoreCase) || id.Contains("00001812")) yield return id;
    }
    public static List<Reading> Poll(Dictionary<string,long>? arrivals=null)
    {
        List<Node> nodes=[];
        foreach(string path in Paths())
        {
            if(CM_Locate_DevNodeW(out var dev,path,0)!=0) continue;
            bool root=path.StartsWith(ClassicPrefix,StringComparison.OrdinalIgnoreCase) ||
                      path.StartsWith(@"BTHLE\DEV_",StringComparison.OrdinalIgnoreCase);
            var value=Read(dev,"104EA319-6EE2-4701-BD47-8DDBF425BBE5",2);
            if(!root && value is not [<=100]) continue;
            byte[] container=Read(dev,"8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C",2) ?? Encoding.UTF8.GetBytes(path);
            string key="bt-"+Convert.ToHexString(SHA256.HashData(container))[..16];
            if(root && arrivals!=null && arrivals.TryGetValue(key,out long last))
                arrivals[key]=Math.Max(last,LastArrival(dev));
            const string deviceProp="A45C254E-DF1C-4EFD-8020-67D146A850E0";
            string name=Encoding.Unicode.GetString(Read(dev,deviceProp,14)??Read(dev,deviceProp,2)??[]).TrimEnd('\0');
            var flag=Read(dev,"83DA6326-97A6-4088-9453-A1923F573B29",15);
            nodes.Add(new(key,name,root,AddressOf(path),flag is [var b]?b!=0:null,value is [<=100]?value[0]:null));
        }
        if(!nodes.Any(n=>n.Percent.HasValue))return [];
        var links=nodes.Any(n=>n.Address.HasValue)?ClassicBluetooth.Connections():[];
        return Resolve(nodes,links,DateTimeOffset.Now);
    }

    // The Hands-Free AG service can be inactive while the headset itself is connected.
    // Join by Windows container, never by a display name or enumeration order.
    internal static List<Reading> Resolve(IEnumerable<Node> nodes,Dictionary<ulong,bool> links,DateTimeOffset now)
    {
        List<Reading> devices=[];
        foreach(var group in nodes.GroupBy(n=>n.Key))
        {
            var battery=group.Where(n=>n.Percent is >=0 and <=100)
                .OrderByDescending(n=>n.Connected==true).ThenByDescending(n=>n.Root).FirstOrDefault();
            if(battery==null)continue;
            var roots=group.Where(n=>n.Root).ToArray();
            var radio=roots.Where(n=>n.Address is {} a && links.ContainsKey(a)).ToArray();
            // A known disconnection outranks any cached level or stale service flag.
            bool live=radio.Length>0 ? radio.Any(n=>links[n.Address!.Value]) :
                roots.Any(n=>n.Connected.HasValue) ? roots.Any(n=>n.Connected==true) : battery.Connected==true;
            string name=roots.FirstOrDefault(n=>n.Name.Length>0)?.Name ??
                Regex.Replace(battery.Name,@"\s+(Hands.Free( AG| HF)?|Stereo|Avrcp.*)$","",RegexOptions.IgnoreCase);
            string description=name+" "+battery.Name;
            var kind=Regex.IsMatch(description,"hands.free|headset|headphone|pods|buds|freeclip|耳机",RegexOptions.IgnoreCase)?Kind.Headset:
                     Regex.IsMatch(description,"mouse|鼠标",RegexOptions.IgnoreCase)?Kind.Mouse:
                     Regex.IsMatch(description,"keyboard|键盘",RegexOptions.IgnoreCase)?Kind.Keyboard:Kind.Bluetooth;
            devices.Add(new(group.Key,name.Length==0?"蓝牙设备":name,kind,"蓝牙",live?battery.Percent:null,
                null,live?Link.Live:Link.Offline,now));
        }
        return devices;
    }
}
