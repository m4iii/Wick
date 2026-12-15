namespace Wick.Devices;

// Mic Mini v2 push reports. Only consume checksummed status frames, never identity or audio packets.
// Protocol and coarse gauge mapping: hogancv/dji-mic-mini-monitor (MIT, see THIRD-PARTY-NOTICES.md).
sealed class MicFrames
{
    const int MaxFrame=118;
    readonly byte[] pending=new byte[MaxFrame];
    int count;
    public int Accepted { get; private set; }
    public Reading[]? Latest { get; private set; }
    static readonly int?[] Levels=[null,100,85,70,55,40,20,5];

    static ushort Checksum(ReadOnlySpan<byte> bytes,int seed)
    {
        int crc=seed;
        foreach(var b in bytes)
        {
            crc ^= b;
            for(int j=0;j<8;j++) crc=(crc>>1)^((crc&1)==0?0:0x8408);
        }
        return (ushort)crc;
    }
    static Reading[]? Parse(ReadOnlySpan<byte> data,DateTimeOffset now)
    {
        if(Checksum(data,0x3692)!=0 && Checksum(data,0)!=0xbb01)return null;
        int n=(data.Length-54)/32;
        if(n==0) return [DjiMic.Receiver(Link.NoTransmitter,now)];
        var rows=new Reading[n];
        for(int i=0;i<n;i++)
        {
            var slot=data.Slice(52+i*32,32);
            int unit=slot[1], flags=slot[7], gauge=(flags>>2)&7;
            if(unit is not (1 or 2) || (i==1 && unit==data[53]))return null;
            rows[i]=new($"dji-mini-tx{unit}",$"DJI Mic Mini TX{unit}",Kind.Microphone,"2.4 GHz",
                Levels[gauge],(flags&2)!=0,gauge==0?Link.Waiting:Link.Live,now,
                Gauge:gauge,NoiseCancelling:(flags&1)!=0);
        }
        return rows;
    }

    // Retain at most one partial frame, even when the receiver starts in the middle of a stream.
    public void Feed(ReadOnlySpan<byte> bytes,DateTimeOffset now)
    {
        foreach(byte b in bytes)
        {
            if(count==0 && b!=0x55)continue;
            pending[count++]=b;
            while(count>0)
            {
                var window=pending.AsSpan(0,count);
                if(window[0]==0x55 && (count<2 || window[1] is 54 or 86 or 118)
                   && (count<12 || window[9..12] is [0x5b,0x03,0x03]))
                {
                    if(count<2 || count<window[1])break;
                    int len=window[1];
                    if(Parse(window[..len],now) is {} status)
                    {
                        Accepted++;
                        Latest=status;
                        window[len..].CopyTo(pending);
                        count-=len;
                        continue;
                    }
                }
                int next=window[1..].IndexOf((byte)0x55)+1;
                if(next==0){count=0;break;}
                window[next..].CopyTo(pending);
                count-=next;
            }
        }
    }
}
