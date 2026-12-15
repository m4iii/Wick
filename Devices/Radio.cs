using System.Diagnostics;

namespace Wick.Devices;

static class Radio
{
    public static Action<string>? Trace;
    public const string MouseId = "atk-10c9", KeyboardId = "rainy-5088";
    public static Reading Placeholder(bool mouse, Link state = Link.Waiting) =>
        new(mouse?MouseId:KeyboardId,mouse?"ATK 鼠标":"WOB Rainy75",mouse?Kind.Mouse:Kind.Keyboard,
            "2.4 GHz 接收器", null,null,state,DateTimeOffset.Now);
    static byte Checksum(ReadOnlySpan<byte> data)
    {
        int sum=0x55;
        foreach (byte b in data[..16]) sum-=b;
        return unchecked((byte)sum);
    }
    static bool MouseFrame(byte[] r, int command) =>
        r.Length>=17 && r[0]==8 && r[1]==command && r[16]==Checksum(r);
    public static Reading? MouseReply(byte[] r)
    {
        if(!MouseFrame(r,4) || r[5]!=2 || r[6] is 0 or >100 || r[7]>1) return null;
        int mv=r[8]*256+r[9];
        return Placeholder(true,Link.Live) with {Percent=r[6], Charging=r[7]==1,
            Millivolts=mv is >=2500 and <=5000?mv:null};
    }
    public static Reading? KeyReply(byte[] r)
    {
        // Echoes have zero level. Ignore unrelated commands, short frames and rejected queries.
        // Bytes 1 and 2 are a checksum field, not a fixed reply identifier.
        if (r.Length!=64 || r[0]!=4 || r[3]!=0x1a || r[4]!=6 || r[5]!=0 ||
            r[6]!=0 || r[7]>=0xfe || r[8] is 0 or >100 || r[9]>2) return null;
        return Placeholder(false,Link.Live) with {Percent=r[8],Charging=r[9] is 1 or 2};
    }
    public const int IdleMs=20000;
    public static int KeyboardDelayMs(int seconds,int misses)=>misses<=0?seconds*1000:
        Math.Min(960000,Math.Max(120,seconds)*1000<<Math.Min(misses,3));
    internal static bool KeyboardDue(bool enabled,bool present,long now,long next,Func<bool> idle)
        =>enabled && present && now>=next && idle();

    internal static bool KeyboardAllowed(bool manual,CancellationToken token,Func<bool> idle)
        =>!token.IsCancellationRequested && (manual || idle());
    static byte[]? Command(Hid dev,byte command,CancellationToken token)
    {
        byte[] req=new byte[17];
        req[0]=8; req[1]=command; req[16]=Checksum(req);
        if (!dev.Ask(req)) return null;
        var watch=Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds<650 && !token.IsCancellationRequested)
        {
            if(dev.Next(155) is {} response && MouseFrame(response,command))
            {
                Trace?.Invoke($"ATK query={command} status={response[5]} value={response[6]} flag={response[7]} mV={response[8]*256+response[9]}");
                return response;
            }
        }
        return null;
    }
    internal static Reading MousePoll(Func<byte,byte[]?> query)
    {
        // This 10C9 can answer 03 with a zero flag before a valid battery response.
        // Use it as the preamble only. A fresh, checksummed 04 report is authoritative.
        _=query(3);
        return (query(4) is {} reply ? MouseReply(reply) : null) ?? Placeholder(true,Link.Stale);
    }
    public static Reading PollMouse(Endpoint e,CancellationToken token)
    {
        if(!e.Mouse)throw new ArgumentException("Expected a mouse endpoint",nameof(e));
        try
        {
            using var dev=new Hid(e);
            return MousePoll(cmd=>token.IsCancellationRequested ? null:Command(dev,cmd,token));
        }
        catch(IOException) { return Placeholder(true,Link.Busy); }
    }
}
