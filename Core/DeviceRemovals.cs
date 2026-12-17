using Wick.Devices;

namespace Wick;

// A zero timestamp means a disconnect was already observed. Otherwise only
// a disconnect or a newer Windows device arrival can end the current session.
sealed class DeviceRemovals(Preferences prefs)
{
    public bool Contains(string id)=>prefs.Removed.ContainsKey(id);
    static bool IsMic(string id)=>id.StartsWith("dji-mini-",StringComparison.Ordinal);
    // Workers only inspect IDs removed before the read started. Never use a
    // reply that was already in flight at deletion as evidence of a reconnect.
    public Dictionary<string,long> BeginDiscovery()=>prefs.Removed.Keys.Where(id=>!IsMic(id)).ToDictionary(id=>id,_=>0L);
    public string[] BeginMicRead()=>prefs.Removed.Keys.Where(IsMic).ToArray();
    public void Remove(Reading row,DateTimeOffset now)=>
        prefs.Removed[row.Id]=row.Link==Link.Offline?0:now.ToFileTime();

    bool Observe(string id,bool connected,long arrival)
    {
        if(!prefs.Removed.TryGetValue(id,out long removed))return false;
        if(connected)
            return (removed==0 || arrival>removed) && prefs.Removed.Remove(id);
        if(removed==0)return false;
        prefs.Removed[id]=0;
        return true;
    }

    public bool Discover(bool mouse,bool keyboard,List<Reading> bluetooth,Dictionary<string,long> arrivals)
    {
        bool changed=false;
        foreach(var (id,arrival) in arrivals)
        {
            bool connected;
            // A temporarily inaccessible HID collection does not mean the USB
            // receiver has gone away. Wait for a usable endpoint to restore it.
            if(id==Radio.MouseId || id==Radio.KeyboardId)
            {
                connected=id==Radio.MouseId?mouse:keyboard;
                if(!connected && arrival!=0)continue;
            }
            else if(id.StartsWith("bt-",StringComparison.Ordinal))
                connected=bluetooth.Any(r=>r.Id==id && r.Link==Link.Live);
            else continue;
            changed|=Observe(id,connected,arrival);
        }
        return changed;
    }

    public bool Microphones(string[] pending,Reading[] results,long arrival)
    {
        bool changed=false;
        // A busy receiver or a timeout tells us nothing about transmitter presence.
        foreach(string id in pending)
        {
            if(id==DjiMic.RxId)changed|=Observe(id,results.Length!=0,arrival);
            else if(results is not [{Id:DjiMic.RxId,Link:not Link.NoTransmitter}])
                changed|=Observe(id,results.Any(r=>r.Id==id),arrival);
        }
        return changed;
    }
}
