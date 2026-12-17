using Wick.Devices;

namespace Wick;

// UI thread only. Windows can announce both automatic and interactive resume.
sealed class WakeCycle
{
    long? resumedAt;
    long lastTick;
    public bool Suspended {get;private set;}
    public bool Pending {get;private set;}
    public int Generation {get;private set;}
    public bool Changed(bool sleeping,long now)
    {
        if(sleeping && Suspended)return false;
        if(!sleeping && !Suspended && resumedAt is long previous && now-previous<5000)return false;
        Generation++;
        Suspended=sleeping;
        Pending=!sleeping;
        resumedAt=sleeping?null:now;
        lastTick=now;
        return true;
    }
    // A long gap in the one-second UI pulse also covers missed broadcasts.
    public bool MissedResume(long now)
    {
        bool gap=lastTick!=0 && now-lastTick>=30000;
        lastTick=now;
        return gap;
    }
    public bool BeginSync(long now,bool busy)
    {
        if(!Pending || busy || resumedAt is not long start || now-start<1000)return false;
        Pending=false;
        return true;
    }
    // Sleep must never count as the user's 20 seconds of keyboard/mouse idle.
    public bool CanAutoQuery(long now)=>!Suspended && !Pending &&
        (resumedAt==null || now-resumedAt.Value>=Radio.IdleMs);
}
