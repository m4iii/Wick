namespace Wick;

// One clock per device, shared by the compact and expanded lists. UI thread only.
sealed class RowRefresh
{
    internal const int CooldownMs=20000;
    internal const int TurnMs=640;
    internal const int RepeatMs=320;
    sealed class Entry(long started)
    {
        internal readonly long Started=started;
        internal bool Pending=true;
        internal long? LastRepeat;
    }
    readonly Dictionary<string,Entry> entries=[];
    internal bool InProgress(string id)=>entries.TryGetValue(id,out var entry) && entry.Pending;

    // An extra click briefly speeds up a running arrow or turns a resting one once.
    // Neither animation advances the time of the actual reading.
    internal float? Angle(string id,long now)
    {
        if(!entries.TryGetValue(id,out var entry))return null;
        long elapsed=now-entry.Started;
        bool active=entry.Pending || elapsed<TurnMs;
        float angle=active?(elapsed%TurnMs)*360f/TurnMs:0;
        if(entry.LastRepeat is long tap && now-tap is >=0 and <RepeatMs)
            return (angle+(now-tap)*360f/RepeatMs)%360f;
        return active?angle:null;
    }
    internal int Seconds(string id,long now)=>
        entries.TryGetValue(id,out var entry)?(int)(Math.Max(0,entry.Started+CooldownMs-now+999)/1000):0;
    internal bool Locked(string id,long now)=>entries.TryGetValue(id,out var entry) &&
        (entry.Pending || now-entry.Started<CooldownMs);
    // Record every click. Only the caller that starts a read may finish it.
    internal bool Click(string id,long now)
    {
        if(Locked(id,now))
        {
            entries[id].LastRepeat=now;
            return false;
        }
        foreach(var pair in entries)
            if(!Locked(pair.Key,now) && Angle(pair.Key,now)==null)entries.Remove(pair.Key);
        entries[id]=new(now);
        return true;
    }
    internal void Finish(string id)=>entries[id].Pending=false;
}
