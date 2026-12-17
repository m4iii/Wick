using Wick.Devices;

namespace Wick;

// Monotonic completion times, independent of the cached battery timestamps.
// Re-evaluate preferences on each tick so a menu change takes effect immediately.
sealed class RefreshSchedule(Preferences prefs,RowRefresh clicks)
{
    readonly Dictionary<string,long> completed=[];
    public void Finish(string id,long now)=>completed[id]=now;
    public void Forget(string id)=>completed.Remove(id);
    public void AfterResume()
    {
        // Make safe sources due without resetting keyboard timing or manual locks.
        foreach(var id in completed.Keys.ToArray())
            if(id!=Radio.KeyboardId)completed.Remove(id);
    }

    public long Next(string id,int keyboardMisses=0)
    {
        if(!completed.TryGetValue(id,out long last))return 0;
        int seconds=prefs.RefreshSeconds(id);
        return last+(id==Radio.KeyboardId?Radio.KeyboardDelayMs(seconds,keyboardMisses):seconds*1000L);
    }

    // Validity starts at the sample time, independent of polling attempts,
    // the manual click cooldown and the separate retry delay after a miss.
    public bool KeyboardExpired(Reading reading,DateTimeOffset now)=>
        reading.Id==Radio.KeyboardId && reading.Fresh &&
        (now<reading.Time || now-reading.Time>=TimeSpan.FromSeconds(prefs.RefreshSeconds(reading.Id)));

    public bool Due(string id,long now,bool onOpen=false)=>
        !clicks.Locked(id,now) && (onOpen || now>=Next(id));

    // A single Windows enumeration or DJI report may include several devices.
    // Publish connection changes promptly, but don't advance slower siblings' clocks.
    public bool Accept(Reading? previous,Reading incoming,long now,bool onOpen)=>
        previous==null || (previous.Link==Link.Offline)!=(incoming.Link==Link.Offline) ||
        clicks.ManualPending(incoming.Id) || Due(incoming.Id,now,onOpen);
}
