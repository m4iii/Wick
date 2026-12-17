namespace Wick;

// Session-only. An old history sample cannot trigger a notification on startup.
sealed class ChargeAlerts
{
    // false = charging below 100, true = full already seen during this charge.
    readonly Dictionary<string,bool> charging=[];
    public void Forget(string id)=>charging.Remove(id);
    public bool Observe(Reading r)
    {
        if(r.Link==Link.Offline)Forget(r.Id);
        if(!r.Fresh || r.Gauge!=null || r.Charging==null)return false;
        bool full=r.Percent==100;
        bool notify=full && charging.TryGetValue(r.Id,out bool seenFull) && !seenFull;
        // Some devices drop the charging flag on the last step to 100%.
        if(r.Charging==false)Forget(r.Id);
        else if(full)charging[r.Id]=true;
        else charging.TryAdd(r.Id,false);
        return notify;
    }
}
