namespace Wick;

// One clock per device, shared by the compact and expanded lists. UI thread only.
sealed class RowRefresh
{
    internal const int CooldownMs=20000;
    internal const int TurnMs=640;
    internal const int RepeatMs=320;
    sealed class Entry(long started,Task? automatic=null)
    {
        internal readonly long Started=started;
        internal readonly Task? Automatic=automatic;
        internal bool ManualPending=automatic==null;
        internal bool Pending=>ManualPending || Automatic is {IsCompleted:false};
        internal long? LastRepeat;
    }
    readonly Dictionary<string,Entry> entries=[];
    internal bool ManualPending(string id)=>entries.TryGetValue(id,out var entry) && entry.ManualPending;

    // Watch the existing I/O task. This never starts a second read, reserves
    // the manual cooldown or turns an automatic poll into an explicit request.
    internal bool Watch(string id,long now,Task read)
    {
        if(Locked(id,now) || entries.GetValueOrDefault(id)?.Automatic==read)return false;
        Start(id,new(now,read));
        return true;
    }
    void Start(string id,Entry next)
    {
        foreach(var pair in entries)
            if(!Locked(pair.Key,next.Started) && Angle(pair.Key,next.Started)==null)entries.Remove(pair.Key);
        entries[id]=next;
    }

    // An extra click briefly speeds up a running arrow or turns a resting one once.
    // Neither animation advances the time of the actual reading.
    internal float? Angle(string id,long now,long opened=0)
    {
        if(!entries.TryGetValue(id,out var entry))return null;
        long elapsed=now-entry.Started;
        // A fast poll gets one full turn in the open list. Never replay a
        // completed background poll when the user opens the panel later.
        bool active=entry.Pending || elapsed<TurnMs && (entry.Automatic==null || entry.Started>=opened);
        float angle=active?(elapsed%TurnMs)*360f/TurnMs:0;
        if(entry.LastRepeat is long tap && now-tap is >=0 and <RepeatMs)
            return (angle+(now-tap)*360f/RepeatMs)%360f;
        return active?angle:null;
    }
    internal int Seconds(string id,long now)=>
        entries.TryGetValue(id,out var entry) && entry.Automatic==null?
            (int)(Math.Max(0,entry.Started+CooldownMs-now+999)/1000):0;
    internal bool Locked(string id,long now)=>entries.TryGetValue(id,out var entry) &&
        entry.Automatic==null && (entry.ManualPending || now-entry.Started<CooldownMs);
    // Record every click. Only the caller that starts a read may finish it.
    internal bool Click(string id,long now)
    {
        if(Locked(id,now))
        {
            entries[id].LastRepeat=now;
            return false;
        }
        Start(id,new(now));
        return true;
    }
    internal void Forget(string id)=>entries.Remove(id);
    internal void Finish(string id)
    {
        if(entries.TryGetValue(id,out var entry))entry.ManualPending=false;
    }
}
