namespace Wick.Devices;

// One user click or idle check. Publish only the completed counters, never HID data.
sealed class KeyboardQuery(bool manual)
{
    const int RetryMs=1500, MaxRequests=3, TimeoutMs=19000;
    public bool Manual { get; }=manual;
    public DateTimeOffset Started { get; }=DateTimeOffset.Now;
    public int Sent { get; private set; }
    public int Reports { get; private set; }
    public int Echoes { get; private set; }
    public int Rejected { get; private set; }
    public long ElapsedMs { get; private set; }
    public Link? Result { get; private set; }

    public Reading? Run(CancellationToken token)
    {
        long start=Environment.TickCount64;
        var reading=Read(token);
        ElapsedMs=Environment.TickCount64-start;
        Result=reading?.Link;
        return reading;
    }

    Reading? Read(CancellationToken token)
    {
        bool Allowed()=>Radio.KeyboardAllowed(Manual,token,Hid.Idle);
        try
        {
            if(!Allowed())return null;
            var endpoint=Hid.FindKeyboard(Allowed);
            if(!Allowed())return null;
            if(endpoint==null)return Radio.Placeholder(false,Link.Busy);
            using var dev=new Hid(endpoint);
            return Poll(Allowed,dev.Ask,dev.Next,()=>Environment.TickCount64);
        }
        catch(IOException){return Radio.Placeholder(false,Link.Busy);}
    }

    internal Reading? Poll(Func<bool> allowed,Func<byte[],bool> send,Func<int,byte[]?> receive,Func<long> now)
    {
        byte[] request=[4,0x20,0,0x1a,6];
        // Both modes use the same exchange. The idle guard is checked again
        // between reads and before each retry, including the 1.5 s boundary.
        long next=now(), deadline=next+TimeoutMs;
        while(allowed())
        {
            long time=now();
            if(time>=deadline)break;
            if(Sent<MaxRequests && time>=next)
            {
                if(!send(request))return Radio.Placeholder(false,Link.Busy);
                Sent++;
                time=now();
                next=time+RetryMs;
            }
            // Keep listening on the same handle between writes and after the last one.
            long until=Sent<MaxRequests?Math.Min(next,deadline):deadline;
            if(time>=until)break;
            if(receive((int)Math.Min(500,until-time)) is not {} report)continue;
            Reports++;
            if(Radio.KeyReply(report) is {} key)return key;
            if(report.Length==64 && report.AsSpan(0,5).SequenceEqual(request) &&
                !report.AsSpan(5).ContainsAnyExcept((byte)0))Echoes++;
            else if(report is [4,_,_,0x1a,6,..])Rejected++;
        }
        if(!allowed())return null;
        var result=Reports==0 ? Link.Stale : Reports==Echoes ? Link.EchoOnly :
            Rejected>0 ? Link.InvalidBattery : Link.NoStatus;
        return Radio.Placeholder(false,result);
    }
}
