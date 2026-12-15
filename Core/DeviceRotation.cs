namespace Wick;

// Keep the current device by ID when a poll refreshes its value or reorders the rows.
sealed class DeviceRotation(Preferences prefs)
{
    readonly List<Reading> low=[], normal=[];
    List<Reading> Active=>low.Count!=0?low:normal;
    int index;
    long deadline;
    int interval;
    public bool LowOnly=>low.Count!=0;
    public Reading? Current=>Active.Count==0?null:Active[index];
    public IEnumerable<string> Queue=>Active.Select(r=>r.Id);

    public void Update(IEnumerable<Reading> rows,long now)
    {
        var id=Current?.Id;
        bool wasLow=LowOnly;
        low.Clear();
        normal.Clear();
        foreach(var device in rows)
        {
            if(!device.CanRotate || prefs.Hidden.Contains(device.Id))continue;
            (prefs.IsLow(device)?low:normal).Add(device);
        }
        int pos=Active.FindIndex(d=>d.Id==id);
        index=Math.Max(0,pos);
        if(pos<0 || wasLow!=LowOnly || interval!=prefs.RotationSeconds)
        {
            interval=Math.Clamp(prefs.RotationSeconds,2,60);
            Restart(now);
        }
    }
    public void Restart(long now)=>deadline=now+interval*1000L;
    public bool Step(int steps,long now)
    {
        int count=Active.Count;
        if(count<2 || steps==0)return false;
        Restart(now);
        int next=(index+steps%count+count)%count;
        if(next==index)return false;
        index=next;
        return true;
    }
    public void Tick(long now,bool paused)
    {
        if(paused || Active.Count<2){Restart(now);return;}
        if(now>=deadline)Step(1,now);
    }
}
