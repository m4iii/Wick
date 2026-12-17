using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wick;

enum Kind { Mouse, Keyboard, Microphone, Headset, Bluetooth }
enum Link { Live, Waiting, Stale, Offline, Busy, DriverMissing, OtherDriver, NoTransmitter, Multiple, NoStatus, Paused, WaitForIdle, EchoOnly, InvalidBattery }
record Reading(string Id, string Name, Kind Kind, string Via, int? Percent, bool? Charging,
    Link Link, DateTimeOffset Time, int? Millivolts = null, int? Gauge = null, bool? NoiseCancelling = null)
{
    public bool Fresh => Link == Link.Live && Percent is >= 0 and <= 100;
    // Kept separate from Charging so a prior observation cannot become a live state.
    public bool LastCharging { get; init; }
    [JsonIgnore] public bool ShowBolt=>Fresh?Charging==true:LastCharging && Link!=Link.Offline;
    public bool CanRotate => Fresh;
    // Keep the last sample for the history and its age, never as an offline gauge.
    [JsonIgnore] public int? DisplayPercent => Link==Link.Offline ? null : Percent;
    public string Level => DisplayPercent is int p ? (Gauge.HasValue?"≈":"")+$"{p}%" : "—";
    public string State => Link switch
    {
        Link.Stale when Kind==Kind.Keyboard => "未收到回复",
        Link.EchoOnly => "仅收到回显", Link.InvalidBattery => "电量数据异常",
        Link.Waiting => "等待读数", Link.Offline => "未连接", Link.Stale => "暂无响应",
        Link.Paused => "仅手动刷新", Link.WaitForIdle => "等待空闲", Link.DriverMissing => "缺少 WinUSB 驱动", Link.OtherDriver => "驱动不兼容",
        Link.NoTransmitter => "等待发射器", Link.Multiple => "检测到多个接收器",
        Link.NoStatus => "未收到状态", Link.Busy => "接口不可用",
        _ => Charging == true ? (Percent == 100 && Gauge==null ? "已充满" : "正在充电") : "已连接"
    };
    public string Age(DateTimeOffset now)
    {
        if (Percent == null) return "尚无读数";
        string text=Elapsed(Time,now);
        return Fresh ? text : "上次 · " + text;
    }
    static string Elapsed(DateTimeOffset start,DateTimeOffset now)
    {
        long seconds=Math.Max(0,(long)(now-start).TotalSeconds);
        if(seconds<60)return $"{seconds}s 前";
        if(seconds<3600)return $"{seconds/60}min 前";
        if(seconds<86400)return $"{seconds/3600}h 前";
        long days=seconds/86400;
        if(days<7)return $"{days}天前";
        var end=now.ToOffset(start.Offset);
        int months=(end.Year-start.Year)*12+end.Month-start.Month;
        if(start.AddMonths(months)>end)months--;
        if(months<1)return $"{days/7}周前";
        return months<12?$"{months}个月前":$"{months/12}年前";
    }
}

record Sample(DateTimeOffset Time, int Percent, bool? Charging);
class Track
{
    public Reading? Last { get; set; }
    public List<Sample> Samples { get; set; } = [];
    public bool Warned { get; set; }
    // Reading and Sample are immutable. Copy the list before handing it off.
    public Track Snapshot()=>new(){Last=Last,Samples=[..Samples],Warned=Warned};
    public Reading Accept(Reading r)
    {
        if (!r.Fresh)
        {
            if (r.Kind==Kind.Microphone || Last is null || Last.Time > r.Time.AddMinutes(1)) return r;
            return r with { Time = Last.Time, Percent = Last.Percent, Charging = null, Millivolts = null,
                LastCharging = r.Kind==Kind.Keyboard && r.Link!=Link.Offline && Last.Charging==true,
                Link = r.Link == Link.Waiting ? Link.Stale : r.Link };
        }
        Last = r;
        Samples.RemoveAll(s => s.Time < r.Time.AddDays(-7) || s.Time > r.Time);
        var prev = Samples.LastOrDefault();
        if (prev == null || r.Time - prev.Time >= TimeSpan.FromMinutes(5) ||
            prev.Percent != r.Percent || prev.Charging != r.Charging)
            Samples.Add(new(r.Time, r.Percent!.Value, r.Charging));
        if (Samples.Count > 5000) Samples.RemoveRange(0, Samples.Count - 5000);
        return r;
    }
    public bool ShouldAlert(Reading r, int threshold)
    {
        if (!r.Fresh) return false;
        if (r.Charging == true || r.Percent > threshold + 3) Warned = false;
        if (threshold <= 0 || r.Charging == true || r.Percent > threshold || Warned) return false;
        return Warned = true;
    }

    // Only use a contiguous run. Do not extrapolate across sleep or a change in charging direction.
    public TimeSpan? Estimate(Reading latest)
    {
        if (!latest.Fresh || latest.Gauge.HasValue || latest.Percent == 0 || latest.Percent == 100 && latest.Charging == true) return null;
        bool up = latest.Charging == true;
        int end = latest.Percent!.Value, count = 0, p = end;
        var start = latest.Time;
        for (int i=Samples.Count-1; i>=0; i--)
        {
            var s=Samples[i];
            if (s.Time > start || start-s.Time > TimeSpan.FromMinutes(24) ||
                latest.Time-s.Time > TimeSpan.FromHours(12) || s.Charging!=latest.Charging ||
                (up ? s.Percent>p : s.Percent<p)) break;
            start=s.Time; p=s.Percent; count++;
        }
        var elapsed=latest.Time-start;
        var delta=Math.Abs(p-end);
        if (count<3 || delta<3 || elapsed.TotalMinutes < (up ? 10 : 30)) return null;
        double minutes=elapsed.TotalMinutes*(up ? 100-end : end)/delta;
        return minutes is >0 and <43200 ? TimeSpan.FromMinutes(minutes) : null;
    }
}

class Preferences
{
    public bool QueryKeyboardWhenIdle { get; set; }
    // Earlier versions used this field for the mouse. Keep it as the global default.
    public int IntervalSeconds { get; set; } = 30;
    public Dictionary<string,int> RefreshIntervals { get; set; } = [];
    public int RefreshSeconds(string id)=>Math.Clamp(RefreshIntervals.GetValueOrDefault(id,IntervalSeconds),15,3600);
    public int Threshold { get; set; } = 15;
    public bool NotifyWhenFull { get; set; } = true;
    public int RotationSeconds { get; set; } = 5;
    public bool TrayOnly { get; set; }
    public HashSet<string> Hidden { get; set; } = [];
    // Separate from the user's permanent taskbar visibility preference.
    public Dictionary<string,long> Removed { get; set; } = [];
    public Dictionary<string, string> Names { get; set; } = [];
    public Dictionary<string,int> Thresholds { get; set; } = [];
    public Preferences Snapshot()
    {
        var copy=(Preferences)MemberwiseClone();
        copy.RefreshIntervals=new(RefreshIntervals);
        copy.Hidden=new(Hidden);
        copy.Removed=new(Removed);
        copy.Names=new(Names);
        copy.Thresholds=new(Thresholds);
        return copy;
    }
    public string Name(Reading r) => Names.GetValueOrDefault(r.Id,r.Name);
    public int Limit(Reading r) => Thresholds.GetValueOrDefault(r.Id,Threshold);
    public bool IsLow(Reading r)
    {
        // Turning off a notification should not remove the device from low-battery rotation.
        int limit=Limit(r);
        if(limit<=0)limit=Threshold>0?Threshold:15;
        return r.CanRotate && r.Percent<=limit;
    }
}

static class Local
{
    public static string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Wick");
    public static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };
    public static T Load<T>(string name) where T:new()
    {
        try { return JsonSerializer.Deserialize<T>(File.ReadAllBytes(Path.Combine(Root,name)), Json) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }
    public static void Save<T>(string name,T value)
    {
        try
        {
            Directory.CreateDirectory(Root);
            var path=Path.Combine(Root,name);
            File.WriteAllBytes(path+".new",JsonSerializer.SerializeToUtf8Bytes(value,Json));
            File.Move(path+".new",path,true);
        }
        catch (Exception ex) { Error(ex); }
    }
    public static void Error(Exception e)
    {
        try
        {
            Directory.CreateDirectory(Root);
            string log=Path.Combine(Root,"errors.log");
            if(File.Exists(log) && new FileInfo(log).Length>256000) File.Move(log,log+".old",true);
            File.AppendAllText(log,$"{DateTimeOffset.Now:u} {e}\n");
        } catch { }
    }
}
