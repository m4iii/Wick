using System.Drawing.Imaging;
using Wick.Devices;

namespace Wick;

static class Tests
{
    public static int Run()
    {
        using StreamWriter log=new("work/test.log",false){AutoFlush=true};
        int n=0;
        void Check(bool ok,string msg)
        {
            if(!ok)throw new InvalidOperationException(msg);
            n++;
            log.WriteLine($"OK   {msg}");
        }
        var at=new DateTimeOffset(2026,12,15,15,30,0,TimeSpan.FromHours(8));
        var atk=Convert.FromHexString("0804000000025F000FF0000000000000E9");
        var mouse=Radio.MouseReply(atk)! with {Time=at};
        Check(mouse is {Percent:95, Charging:false, Millivolts:4080},"ATK status, voltage and checksum");
        var order=new List<byte>();
        var woke=Radio.MousePoll(cmd=>{order.Add(cmd);return cmd==3?new byte[17]:atk;});
        Check(order.SequenceEqual(new byte[]{3,4}) && woke.Percent==95,"10C9 can return a battery after zero status");
        Check(!Radio.MousePoll(_=>null).Fresh,"no reply is not zero percent");
        atk[6]=0;Check(Radio.MouseReply(atk)==null,"reject bad checksum");
        Check(Radio.MouseReply([])==null,"reject truncated report");
        byte[] key=new byte[64];
        Convert.FromHexString("0420001A06").CopyTo(key,0);
        Check(Radio.KeyReply(key)==null,"ignore Rainy75 echo");
        key[8]=54;key[9]=1;
        var keyboard=Radio.KeyReply(key)! with {Time=at};
        Check(keyboard is { Percent:54,Charging:true },"Rainy75 battery and charge state");
        Check(keyboard.Age(at.AddSeconds(-1))=="0s 前" && keyboard.Age(at.AddMilliseconds(59999))=="59s 前",
            "second age floors at zero and stays in seconds through 59.999s");
        Check(keyboard.Age(at.AddMinutes(1))=="1min 前" && keyboard.Age(at.AddSeconds(3599))=="59min 前",
            "switch to minutes at 60 seconds");
        Check(keyboard.Age(at.AddHours(1))=="1h 前" && keyboard.Age(at.AddSeconds(86399))=="23h 前" &&
            keyboard.Age(at.AddDays(1))=="1天前","hours and day boundaries");
        Check(keyboard.Age(at.AddDays(7))=="1周前" && keyboard.Age(at.AddMonths(1))=="1个月前" &&
            keyboard.Age(at.AddYears(1))=="1年前","weeks, calendar months and years");
        var leap=keyboard with {Time=new DateTimeOffset(2024,1,31,9,0,0,at.Offset)};
        Check(leap.Age(leap.Time.AddDays(28))=="4周前" && leap.Age(leap.Time.AddDays(29))=="1个月前" &&
            (keyboard with {Percent=null}).Age(at)=="尚无读数","short month boundary and absent readings");
        key[1]=0x57;
        Check(Radio.KeyReply(key) is {Percent:54,Charging:true},"keyboard status with a changed reply checksum");
        key[4]=3;
        Check(Radio.KeyReply(key)==null,"do not accept other response lengths");
        key[4]=6;
        key[8]=125;
        Check(Radio.KeyReply(key)==null,"reject out-of-range battery");
        var offline=new Reading("demo:bt","HUAWEI FreeClip",Kind.Headset,"蓝牙",null,null,Link.Offline,at);
        var prefs=new Preferences();
        List<Reading> list=[mouse,keyboard,offline];
        TestRotation(Check,mouse,keyboard,offline);
        var unplugged=keyboard with {Charging=false};
        var change=new Track();
        change.Accept(unplugged);
        var plugged=change.Accept(keyboard with {Time=at.AddSeconds(12)});
        Check(plugged.Charging==true && change.Samples.Count==2 && plugged.State=="正在充电","charge-only update without a percentage change");
        Check(!change.Accept(unplugged with{Time=at.AddSeconds(24)}).Charging!.Value && change.Samples.Count==3,"unplug at unchanged level");
        Check(!prefs.QueryKeyboardWhenIdle && !Radio.KeyboardDue(prefs.QueryKeyboardWhenIdle,true,1,0,()=>throw new Exception()),
            "default never even checks idle time for keyboard polling");
        Check(!Radio.KeyboardDue(true,false,1,0,()=>true) && !Radio.KeyboardDue(true,true,100,101,()=>true)
            && !Radio.KeyboardDue(true,true,101,101,()=>false),"absent, cooling down or active prevents a keyboard check");
        Check(Radio.IdleMs>=20000 && Radio.KeyboardDue(true,true,101,101,()=>true),"idle-only mode requires long inactivity");
        Check(Radio.KeyboardDelayMs(30,0)==30000 && Radio.KeyboardDelayMs(300,0)==300000 &&
            Radio.KeyboardDelayMs(30,1)==240000 && Radio.KeyboardDelayMs(300,1)==600000 &&
            Radio.KeyboardDelayMs(15,8)==960000,"idle keyboard honors configured success interval and backs off on missed reports");
        key[8]=54;
        TestKeyboardQuery(Check,key);
        var pausedTrack=new Track();
        pausedTrack.Accept(plugged);
        var paused=pausedTrack.Accept(Radio.Placeholder(false,Link.Paused) with {Time=plugged.Time.AddMinutes(1)});
        Check(paused is {Link:Link.Paused,Fresh:false,CanRotate:false,Charging:null,Percent:54} &&
            paused.Time==plugged.Time && pausedTrack.Samples.Count==1,"paused keyboard keeps only a timestamped history value");
        Check(paused.ShowBolt && paused.Age(plugged.Time.AddMinutes(2))=="上次 · 2min 前" &&
            pausedTrack.Accept(paused with {Link=Link.Stale}).ShowBolt,"last known charging survives manual mode and a missed reply");
        Check(paused.Level=="54%" && pausedTrack.Accept(paused with {Link=Link.Offline}) is {ShowBolt:false,Level:"—"},
            "manual keyboard retains its reading until the receiver disconnects");
        var unplugTrack=new Track();
        unplugTrack.Accept(plugged);
        var noPower=unplugTrack.Accept(unplugged with {Time=plugged.Time.AddMinutes(1)});
        Check(!noPower.ShowBolt && !unplugTrack.Accept(paused with {Time=noPower.Time.AddMinutes(1)}).ShowBolt,
            "new unplugged report clears both current and historical bolts");
        Check(!pausedTrack.ShouldAlert(paused,99) && pausedTrack.Estimate(paused)==null,
            "paused keyboard cannot cause a warning or estimate");
        Check(Hid.KeyboardOpens==0 && Hid.KeyboardWrites==0,"offline checks do not touch the keyboard");
        Track track=new();
        Check(track.Estimate(mouse)==null,"no prediction on empty history");
        var first=mouse with {Time=at.AddMinutes(-40),Percent=100};
        track.Accept(first);
        track.Accept(mouse with {Time=at.AddMinutes(-20),Percent=97});
        track.Accept(mouse);
        Check(track.Estimate(mouse)?.TotalMinutes==760,"estimate from consecutive discharging samples");
        var stale=track.Accept(Radio.Placeholder(true,Link.Stale) with {Time=at.AddMinutes(1)});
        Check(stale.Percent==95 && !stale.Fresh && track.Samples.Count==3,"last known value never creates a fresh measurement");
        Check(track.Estimate(stale)==null,"no estimate when offline");
        Check(track.Estimate(mouse with {Time=at.AddHours(1)})==null,"no estimate across a time gap");
        Check(track.Estimate(mouse with {Charging=true})==null,"break on charge-state change");
        var low=mouse with{Percent=15};
        Check(track.ShouldAlert(low,15) && !track.ShouldAlert(low,15),"single notification per low-battery event");
        Check(!track.ShouldAlert(mouse,15) && track.ShouldAlert(low,15),"alert rearms after recovery");
        Check(!track.ShouldAlert(low with{Charging=true},15),"suppress while charging");
        var temp=Path.GetFullPath("work/test-data"); Local.Root=temp;
        TestIntervals(Check,mouse,keyboard,offline);
        TestKeyboardValidity(Check,mouse,keyboard);
        TestDeviceRemovals(Check,mouse,keyboard,offline with {Id="bt-test"});
        TestReceivers(Check);
        TestWake(Check);
        TestSnapshots(Check,mouse);
        TestFollowStrip(Check,mouse);
        TestChargeAlerts(Check,mouse,keyboard);
        TestReleases(Check);
        TestAboutMenu(Check);
        Local.Save("keyboard.json",pausedTrack);
        var restored=Local.Load<Track>("keyboard.json");
        var historical=restored.Accept(Radio.Placeholder(false,Link.Paused) with {Time=plugged.Time.AddMinutes(2)});
        Check(historical.ShowBolt && !historical.Fresh && historical.Time==plugged.Time &&
            restored.Samples.Count==1,"charge marker is restored after restart without creating a new sample");
        foreach(bool expanded in new[]{false,true})
        {
            using var bmp=Ink.Surface(525,PanelArt.Height(expanded,3)*3/2);
            using var g=Graphics.FromImage(bmp);
            Ink.Setup(g,1.5f);
            var renderTime=plugged.Time.AddMinutes(2);
            new PanelArt(new Ink(true),prefs).Paint(g,historical,restored,
                [mouse with {Time=renderTime.AddSeconds(-43)},historical,offline],expanded,false,0,-1,renderTime,false);
            bmp.Save($"work/history-{(expanded?"detail":"compact")}.png",ImageFormat.Png);
        }
        Local.Save("history.json",track);
        Check(Local.Load<Track>("history.json").Last?.Percent==95,"history round-trip");
        Local.Save("history.json",track);
        Check(Local.Load<Track>("history.json").Samples.Count==3,"atomic replace");
        track=new();
        for(int i=0;i<=288;i++)
        {
            double t=i/288d;
            int level=(int)(t<0.2?74-42*t:t<0.4?65-40*(t-0.2):t<0.55?57+280*(t-0.4):99-9*(t-0.55));
            track.Accept(mouse with{Percent=level,Time=at.AddMinutes((i-288)*5),Charging=t>=.4 && t<.55});
        }
        Check(track.Samples.Count==289,"24-hour chart data");
        foreach (var theme in new[]{new Ink(false),new Ink(true)})
        {
            string id=theme.Dark?"dark":"light";
            foreach(bool expanded in new[]{false,true})
            {
                int h=PanelArt.Height(expanded,list.Count);
                using var bmp=Ink.Surface(525,(int)(1.5*h));
                using var g=Graphics.FromImage(bmp);
                Ink.Setup(g,1.5f);
                new PanelArt(theme,prefs).Paint(g,mouse,track,list,expanded,false,0,-1,at,false);
                bmp.Save($"work/{id}-{(expanded?"overview":"hover")}.png",ImageFormat.Png);
            }
            using var strip=TaskbarStrip.Draw(mouse,prefs,theme,1.5f,72,true);
            using var surface=Ink.Surface(strip.Width+32,strip.Height);
            using var sg=Graphics.FromImage(surface);
            sg.Clear(theme.Paper);
            sg.DrawImageUnscaled(strip,16,0);
            surface.Save($"work/{id}-strip.png",ImageFormat.Png);
        }
        using(var bmp=Ink.Surface(525,PanelArt.Height(true,list.Count)*3/2))
        using(var g=Graphics.FromImage(bmp))
        {
            Ink.Setup(g,1.5f);
            var initial=new Track();
            initial.Accept(keyboard);
            new PanelArt(new Ink(false),prefs).Paint(g,keyboard,initial,list,true,false,0,-1,at,false);
            bmp.Save("work/first.png",ImageFormat.Png);
        }
        Check(true,"render hover, overview, first reading, taskbar at 150%");
        var anchor=new Rectangle(240,600,88,72);
        var above=new Rectangle(22,147,525,441);
        var below=new Rectangle(22,684,525,441);
        Check(MonitorApp.InHoverGap(anchor,above,new(284,588)) && MonitorApp.InHoverGap(anchor,above,new(284,599)),
            "slow movement across the scaled gap to the list is supported");
        Check(MonitorApp.InHoverGap(anchor,below,new(284,680)) && !MonitorApp.InHoverGap(anchor,below,new(284,684)),
            "top taskbar gap ends at the list");
        Check(!MonitorApp.InHoverGap(anchor,above,new(330,612)) && !MonitorApp.InHoverGap(anchor,above,new(548,590)) &&
            !MonitorApp.InHoverGap(Rectangle.Empty,above,new(284,590)), "leaving sideways or losing the taskbar does not trap the popup");
        TestPopupPlacement(Check);
        TestHistoryChart(Check);
        TestRowRefresh(Check,mouse,keyboard);
        TestAutomaticRefresh(Check,mouse,keyboard);
        TestBluetooth(Check,at);
        TestHover(Check,at,mouse,keyboard,offline);
        TestMic(Check,at,mouse,keyboard);
        log.WriteLine($"{n} checks passed");
        return 0;
    }

    static void TestWake(Action<bool,string> check)
    {
        var wake=new WakeCycle();
        int before=wake.Generation;
        check(wake.Changed(true,1000) && !wake.CanAutoQuery(90000) && wake.Generation!=before,
            "sleep invalidates in-flight results and disables polling");
        check(wake.Changed(false,95000) && !wake.Changed(false,95200) && wake.Pending,
            "automatic and interactive resume coalesce");
        check(!wake.BeginSync(95999,false) && !wake.BeginSync(96000,true) &&
            wake.BeginSync(97000,false) && !wake.BeginSync(98000,false),
            "resume waits for drivers and old readers and starts only once");
        check(!wake.CanAutoQuery(114999) && wake.CanAutoQuery(115000),
            "sleep cannot satisfy keyboard idle, even after a long break");
        check(!wake.MissedResume(116000) && wake.MissedResume(150000) && !wake.MissedResume(151000),
            "a missed resume produces one signal after a long timer gap");
        var clicks=new RowRefresh();
        var schedule=new RefreshSchedule(new Preferences{IntervalSeconds=3600},clicks);
        string[] sources=[Radio.MouseId,"bt-demo",DjiMic.RxId,"dji-mini-tx1"];
        foreach(var id in sources.Append(Radio.KeyboardId))schedule.Finish(id,100000);
        clicks.Click("bt-demo",100000);clicks.Finish("bt-demo");
        schedule.AfterResume();
        check(!schedule.Due("bt-demo",102000) && sources.All(id=>schedule.Due(id,120000)) &&
            schedule.Next(Radio.KeyboardId)==3700000,"wake refresh bypasses hour-long safe intervals but keeps manual cooldown and keyboard schedule");
    }
    static void TestSnapshots(Action<bool,string> check,Reading mouse)
    {
        var writer=new SnapshotWriter();
        var p=new Preferences();
        p.RefreshIntervals[mouse.Id]=1800;
        var track=new Track();
        track.Accept(mouse);
        int thread=Environment.CurrentManagedThreadId,worker=0,calls=0;
        writer.Enqueue("counter",()=>calls+=100);
        writer.Enqueue("counter",()=>{worker=Environment.CurrentManagedThreadId;calls++;});
        writer.Save("sample-test.json",track.Snapshot());
        writer.Save("prefs-test.json",p.Snapshot());
        track.Samples.Clear();p.RefreshIntervals.Clear();
        writer.Flush();
        check(calls==1 && worker!=thread,"same-file writes coalesce on a background worker");
        check(Local.Load<Track>("sample-test.json").Samples.Count==1 &&
            Local.Load<Preferences>("prefs-test.json").RefreshSeconds(mouse.Id)==1800,
            "queued settings and history snapshots cannot change during serialization");
        writer.Enqueue("again",()=>writer.Enqueue("again",()=>calls++));
        writer.Flush();
        check(calls==2,"flush drains writes added while the worker is active");
    }
    static void TestFollowStrip(Action<bool,string> check,Reading mouse)
    {
        int reads=0;
        using var popup=new Popup{Prefs=new(),Palette=new Ink(true),Refreshes=new(),
            Rows=Enumerable.Range(0,7).Select(i=>mouse with {Id=$"item-{i}"}).ToList(),
            Expanded=true,Selected="item-0",Details=_=>reads++,UpdateNow=()=>reads++,
            RefreshDevice=_=>reads++,EnableMic=()=>reads++,Options=_=>reads++};
        popup.FollowStrip("item-6");
        check(popup.Current?.Id=="item-6" && popup.Expanded && popup.ButtonCenter("item-6").Y>0,
            "taskbar wheel reveals the selected device outside the detail viewport");
        popup.FollowStrip("item-0");
        popup.FollowStrip("gone");
        check(popup.Current?.Id=="item-0" && popup.ButtonCenter("item-0").Y>0 && reads==0,
            "taskbar wheel returns to the first row without opening or querying a device");
    }
    static void TestReceivers(Action<bool,string> check)
    {
        var watch=new ReceiverWatch();
        var connected=new Receivers(10,20,30,1,Link.Live);
        check(watch.Begin(10) && watch.Observe(connected)==default && !watch.Due(60000),
            "USB startup establishes a baseline without an extra poll");
        watch.Signal(60001);
        watch.Signal(60050);
        check(watch.Due(60100) && watch.Begin(60100) && !watch.Begin(60101) && watch.Observe(connected)==default,
            "USB bursts coalesce, unrelated devices do not wake the DJI reader");
        watch.Signal(60200);
        check(!watch.Due(60500) && watch.Begin(61100) && watch.Observe(connected with {MicCount=0,Mic=0,MicState=Link.Offline})==(false,false,true),
            "changes during an earlier scan survive throttling, including microphone removal");
        check(!watch.Due(62500) && watch.Begin(62800) && watch.Observe(connected)==(false,false,true) && !watch.Due(99999),
            "one delayed check detects late drivers, then stops polling");
        check(watch.Observe(connected with {Mouse=99,Keyboard=100})==(true,true,false),
            "fast USB replug with reused paths changes both HID sessions independently of DJI");
        check(watch.Observe(connected with {Mouse=99,Keyboard=100,MicState=Link.DriverMissing})==(false,false,true),
            "a change of DJI driver state is detected even when the instance stayed connected");
        check(Hid.KeyboardOpens==0 && Hid.KeyboardWrites==0,"USB detection does not query keyboard battery");
    }

    static void TestChargeAlerts(Action<bool,string> check,Reading mouse,Reading keyboard)
    {
        var alerts=new ChargeAlerts();
        var full=keyboard with {Percent=100,Charging=true};
        var almost=full with {Percent=99};
        check(!alerts.Observe(full) && !alerts.Observe(almost) && !alerts.Observe(full),
            "no full notification at startup or on 100/99/100 jitter");
        check(!alerts.Observe(almost with {Charging=false}) && !alerts.Observe(almost) &&
            !alerts.Observe(almost with {Link=Link.Stale}) && alerts.Observe(full) && !alerts.Observe(full),
            "one full notification per charging session across an unanswered query");
        check(!alerts.Observe(mouse with {Charging=true}) && alerts.Observe(mouse with {Percent=100,Charging=false}),
            "different devices charge independently and some turn charging off at full");
        alerts.Forget(full.Id);
        check(!alerts.Observe(almost) && !alerts.Observe(almost with {Link=Link.Offline}) && !alerts.Observe(full),
            "disconnect ends the charge session");
        alerts.Forget(full.Id);
        check(!alerts.Observe(almost) && !alerts.Observe(full with {Gauge=1}) &&
              !alerts.Observe(full with {Charging=null}),"estimated levels and missing charging state never notify");
        var p=new Preferences();
        check(p.NotifyWhenFull,"full alerts default on for existing installations");
        p.NotifyWhenFull=false;
        Local.Save("charge.json",p);
        check(!Local.Load<Preferences>("charge.json").NotifyWhenFull,"full alert preference survives restart");
    }

    static void TestReleases(Action<bool,string> check)
    {
        var release=ReleaseInfo.Parse("""{"tag_name":"v1.10.0","assets":[{"name":"Wick-1.10.0-win-x64.zip","browser_download_url":"https://invalid.example/"}]}""");
        check(release.Version>new Version(1,9,9) && release.Download==ReleaseInfo.Project+"/releases/download/v1.10.0/Wick-1.10.0-win-x64.zip",
            "numeric version comparison and same-project Windows asset");
        var source=ReleaseInfo.Parse("""{"tag_name":"1.2.3","assets":[]}""");
        check(source.Version==new Version(1,2,3) && source.Download==source.Notes,
            "no Windows ZIP leads to release notes instead of a guessed download");
        foreach(string tag in new[]{"v2.0.0-beta","../other","1.2.3.4","v0.0.0/other",""})
        {
            try{ReleaseInfo.Parse(System.Text.Json.JsonSerializer.Serialize(new{tag_name=tag}));check(false,"invalid tag accepted");}
            catch(System.Text.Json.JsonException){check(true,"reject invalid release tag "+tag);}
        }
        foreach(string flag in new[]{"draft","prerelease"})
        {
            try{ReleaseInfo.Parse("{\"tag_name\":\"v1.2.3\",\""+flag+"\":true}");check(false,"unstable release accepted");}
            catch(System.Text.Json.JsonException){check(true,"ignore "+flag+" releases");}
        }
    }

    // PerformClick alone skips the mouse path that asks the submenu to close
    // before Click is dispatched. Replay that sequence without showing UI.
    sealed class AboutMenuProbe : ToolStripDropDownMenu
    {
        internal bool WouldClose(MenuCommand command,ToolStripDropDownCloseReason reason=ToolStripDropDownCloseReason.ItemClicked)
        {
            OnItemClicked(new(command));
            var e=new ToolStripDropDownClosingEventArgs(reason);
            OnClosing(e);
            return !e.Cancel;
        }
    }
    static void TestAboutMenu(Action<bool,string> check)
    {
        int calls=0;
        var result=new ReleaseInfo(ReleaseInfo.Current,"v"+ReleaseInfo.Current,true);
        var about=new AboutMenu(_=>{calls++;return Task.FromResult(result);},CancellationToken.None);
        using var menu=new AboutMenuProbe();
        using var root=about.Build(menu);
        static MenuCommand Find(MenuCommand parent,string text)=>parent.DropDownItems.OfType<MenuCommand>().Single(i=>i.Label==text);
        var command=Find(root,"检查更新");
        var download=Find(root,"下载新版");
        check(root.HasDropDownItems && root.Value=="v"+ReleaseInfo.Current && command.KeepOpen &&
            !download.Available && calls==0,"About is a local submenu with no background update check");
        check(!menu.WouldClose(command) && !menu.WouldClose(command),
            "mouse selection keeps the About submenu visible before the check click is delivered");
        check(menu.WouldClose(Find(root,"项目主页")) && menu.WouldClose(command,ToolStripDropDownCloseReason.AppClicked),
            "regular links and outside clicks still dismiss the About submenu");
        command.PerformClick();
        check(calls==1 && command.Value=="已是最新版本" && !download.Available,"current release shows inline without a redundant download");
        result=new(new Version(0,0,1),"v0.0.1",true);
        command.PerformClick();
        check(command.Value=="已是最新版本" && Find(root,"更新说明").Value==result.Tag && !download.Available,
            "a newer local build is up to date, keeps the public tag and never offers a downgrade");
        result=new(new Version(999,0,0),"v999.0.0",false);
        command.PerformClick();
        check(command.Value=="发现新版" && !download.Available && Find(root,"更新说明").Value==result.Tag,
            "new source-only release offers notes without a broken asset");
        result=result with {HasZip=true};
        command.PerformClick();
        using var reopened=about.Build();
        check(calls==4 && download.Available && Find(reopened,"下载新版").Value==result.Tag &&
            Find(reopened,"下载新版").Available,"a newer portable package remains available on reopening without another request");
    }

    static void TestDeviceRemovals(Action<bool,string> check,Reading mouse,Reading keyboard,Reading offline)
    {
        var now=offline.Time;
        var live=offline with {Link=Link.Live,Percent=62};
        var prefs=new Preferences();
        prefs.Names[live.Id]="耳机";
        prefs.Hidden.Add(live.Id);
        prefs.RefreshIntervals[live.Id]=1800;
        var removed=new DeviceRemovals(prefs);
        var oldScan=removed.BeginDiscovery();
        removed.Remove(offline,now);
        check(!removed.Discover(true,true,[live],oldScan) && removed.Contains(live.Id),
            "an earlier scan cannot undo a later deletion");
        check(!removed.Discover(true,true,[offline,live with {Id="bt-other"}],removed.BeginDiscovery()) &&
            removed.Contains(live.Id) && !removed.Contains("bt-other"),"cached offline device stays removed, same-name devices are independent");
        Local.Save("removed.json",prefs);
        prefs=Local.Load<Preferences>("removed.json");
        removed=new DeviceRemovals(prefs);
        check(removed.Contains(live.Id) && removed.Discover(true,true,[live],removed.BeginDiscovery()) &&
            !removed.Contains(live.Id) && prefs.Name(live)=="耳机" && prefs.RefreshSeconds(live.Id)==1800 && prefs.Hidden.Contains(live.Id),
            "after restart only a real connection restores an offline device and keeps preferences");
        removed.Remove(live,now);
        removed.Remove(keyboard with {Link=Link.Paused},now);
        removed.Remove(mouse,now);
        check(!removed.Discover(true,true,[live],removed.BeginDiscovery()) && prefs.Removed.Count==3,
            "a refresh of the same connection never revives deleted devices");
        check(removed.Discover(true,false,[offline],removed.BeginDiscovery()) && prefs.Removed.Count==3 &&
            !removed.Discover(true,false,[],removed.BeginDiscovery()),"record disconnections once without displaying offline rows");
        check(removed.Discover(true,true,[live],removed.BeginDiscovery()) && prefs.Removed.Count==1 && removed.Contains(mouse.Id),
            "keyboard and Bluetooth reconnect independently of the removed mouse");
        var arrivals=removed.BeginDiscovery();
        arrivals[mouse.Id]=now.ToFileTime();
        check(!removed.Discover(false,true,[],arrivals) && prefs.Removed[mouse.Id]!=0,
            "unavailable HID collection cannot rearm a still-connected receiver");
        check(!removed.Discover(true,true,[],arrivals),"same receiver arrival does not restore mouse");
        arrivals[mouse.Id]++;
        check(removed.Discover(true,true,[],arrivals) && !removed.Contains(mouse.Id),
            "a newer USB arrival between scans restores a receiver");
        var rx=DjiMic.Receiver(Link.NoTransmitter,now);
        var tx=new Reading("dji-mini-tx1","TX1",Kind.Microphone,"2.4 GHz",85,false,Link.Live,now);
        var other=tx with {Id="dji-mini-tx2"};
        removed.Remove(tx,now);
        var pending=removed.BeginMicRead();
        check(pending.Length==1 && removed.BeginDiscovery().Count==0 && !removed.Microphones(pending,[rx with {Link=Link.Busy}],0) &&
            !removed.Microphones(pending,[tx,other],0) && removed.Contains(tx.Id) && !removed.Contains(other.Id),
            "a receiver timeout is not a TX reconnect and TX2 stays visible");
        check(removed.Microphones(pending,[other],0) && removed.Contains(tx.Id) &&
            removed.Microphones(pending,[tx,other],0) && !removed.Contains(tx.Id),"TX1 returns after leaving a valid report");
        removed.Remove(rx,now);
        pending=removed.BeginMicRead();
        check(!removed.Microphones(pending,[tx],0) && !removed.Microphones(pending,[rx],0) &&
            removed.Microphones(pending,[],0) && removed.Microphones(pending,[rx],0) && removed.BeginMicRead().Length==0,
            "receiver removal survives transmitter changes until USB reconnects");
    }

    static void TestKeyboardQuery(Action<bool,string> check,byte[] key)
    {
        byte[] request=Convert.FromHexString("0420001A06");
        byte[] echo=new byte[64];
        request.CopyTo(echo,0);
        var invalid=(byte[])key.Clone();
        invalid[8]=125;
        long ms=0;
        List<long> writes=[];
        KeyboardQuery query=new(false);
        Reading? Run(bool manual,int replyAt=int.MaxValue,byte[]? first=null,
            int cancelAt=int.MaxValue,int failOn=0)
        {
            ms=0;
            writes.Clear();
            query=new(manual);
            bool Allowed()=>Radio.KeyboardAllowed(manual,new CancellationToken(manual && ms>=cancelAt),
                ()=>manual ? throw new Exception("manual query checked idle time") : ms<cancelAt);
            bool Send(byte[] frame)
            {
                writes.Add(ms);
                return frame.AsSpan().SequenceEqual(request) && writes.Count!=failOn;
            }
            byte[]? Receive(int wait)
            {
                if(wait is <=0 or >500)throw new Exception("invalid read timeout");
                if(first!=null && ms==0){ms=1;return first;}
                ms=Math.Min(ms+wait,replyAt);
                return ms==replyAt?key:null;
            }
            return query.Poll(Allowed,Send,Receive,()=>ms);
        }
        check(Run(false,cancelAt:0)==null && writes.Count==0,"no idle write when input has resumed before the query");
        check(Run(false,cancelAt:1500)==null && writes.SequenceEqual([0L]),
            "input at the first retry prevents a second write");
        check(Run(false,cancelAt:3000)==null && writes.SequenceEqual([0L,1500L]),
            "input at the second retry prevents a third write");
        check(Run(false,cancelAt:4000)==null && writes.Count==3 && ms==4000,
            "idle cancellation during the reply wait is not a timeout");
        check(Run(false,30,echo)?.Fresh==true && writes.SequenceEqual([0L]),
            "automatic first reply stops retries");
        check(Run(false,3000,new byte[64]) is {Percent:54,Charging:true} && query.Reports==2 &&
            writes.SequenceEqual([0L,1500L]),"reply at a retry boundary avoids another write");
        check(Run(false,4130) is {Percent:54,Charging:true} && writes.SequenceEqual([0L,1500L,3000L]) &&
            !query.Manual,"automatic queries use the same request sequence as manual refresh");
        check(Run(false,18000)?.Fresh==true && writes.Count==3,"late automatic reply accepted without a fourth write");
        check(Run(false)?.Link==Link.Stale && writes.Count==3 && ms==19000,"same timeout in both modes");
        check(Run(true,30,echo)?.Fresh==true && query.Echoes==1 && writes.SequenceEqual([0L]),
            "first valid manual result after an echo stops retries immediately");
        check(Run(true,1700,invalid)?.Fresh==true && query.Rejected==1 && writes.SequenceEqual([0L,1500L]),
            "valid response to second request suppresses third write");
        check(Run(true,4130) is {Percent:54,Charging:true} && writes.SequenceEqual([0L,1500L,3000L]) && ms==4130,
            "Rainy75 manual response at 4.13 seconds works during input");
        check(Run(true,18000)?.Fresh==true && writes.Count==3,"late response is accepted without a fourth write");
        check(Run(true)?.Link==Link.Stale && query.Reports==0 && query.Sent==3 && writes.Count==3 &&
            ms==19000 && ms<RowRefresh.CooldownMs,"silent receiver times out within the click cooldown");
        check(Run(true,first:echo)?.Link==Link.EchoOnly && query.Echoes==1,"echo alone is not a battery value");
        check(Run(true,first:invalid)?.Link==Link.InvalidBattery && query.Rejected==1,"identify rejected battery data");
        check(Run(true,first:new byte[64])?.Link==Link.NoStatus,"unrelated reports are not battery replies");
        check(Run(true,cancelAt:1500)==null && writes.Count==1,"disconnect or shutdown cancels pending writes");
        check(Run(true,failOn:1)?.Link==Link.Busy && writes.Count==1 && query.Sent==0,"stop on initial write failure");
        check(Run(true,failOn:2)?.Link==Link.Busy && writes.Count==2 && query.Sent==1,"stop on failed retry");
    }

    static void TestIntervals(Action<bool,string> check,Reading mouse,Reading keyboard,Reading offline)
    {
        var prefs=System.Text.Json.JsonSerializer.Deserialize<Preferences>("""{"IntervalSeconds":60}""",Local.Json)!;
        var bt=offline with {Id="bt-test",Percent=90,Link=Link.Live};
        var tx=new Reading("dji-mini-tx1","DJI Mic Mini TX1",Kind.Microphone,"2.4 GHz",70,false,Link.Live,mouse.Time,Gauge:3);
        var tx2=tx with {Id="dji-mini-tx2"};
        Reading[] all=[mouse,keyboard,bt,tx,tx2];
        var clicks=new RowRefresh();
        var plan=new RefreshSchedule(prefs,clicks);
        const long start=90000;
        check(all.All(r=>plan.Due(r.Id,start) && prefs.RefreshSeconds(r.Id)==60),
            "old mouse interval becomes global, all devices start with a fresh discovery");
        foreach(var r in all)plan.Finish(r.Id,start);
        check(all.All(r=>!plan.Due(r.Id,start+59999) && plan.Due(r.Id,start+60000)),
            "mouse, idle keyboard, Bluetooth and both transmitters inherit the same interval");
        prefs.RefreshIntervals[mouse.Id]=60;
        prefs.RefreshIntervals[tx.Id]=15;
        prefs.RefreshIntervals[tx2.Id]=300;
        prefs.RefreshIntervals[bt.Id]=120;
        prefs.RefreshIntervals[keyboard.Id]=30;
        prefs.IntervalSeconds=15;
        check(plan.Next(mouse.Id)==start+60000 && plan.Next(keyboard.Id)==start+30000 &&
            plan.Next(bt.Id)==start+120000 && plan.Next(tx2.Id)==start+300000,
            "a pinned interval stays independent even when previously equal to global");
        check(plan.Accept(tx,tx,start+15000,false) && !plan.Accept(tx2,tx2,start+15000,false) &&
            !plan.Accept(bt,bt,start+15000,false),"faster shared readings leave slower siblings unchanged");
        check(plan.Accept(bt,bt with {Link=Link.Offline},start+1,false) &&
            plan.Accept(offline,bt,start+1,false) && plan.Accept(null,tx,start+1,false),
            "connection changes bypass a long device interval");
        check(plan.Accept(bt,bt,start+1000,true) && clicks.Click(bt.Id,start+1000) &&
            plan.Accept(bt,bt,start+2000,false),"opening a view and explicit refresh can request an early read");
        clicks.Finish(bt.Id);
        prefs.RefreshIntervals.Remove(bt.Id);
        check(!plan.Accept(bt,bt,start+20000,true) && !plan.Due(bt.Id,start+20000) && plan.Due(bt.Id,start+21000),
            "manual twenty-second cooldown survives switching back to global");
        prefs.IntervalSeconds=300;
        check(!plan.Due(bt.Id,start+299999) && plan.Due(bt.Id,start+300000),
            "following devices use a new global interval without resetting their last poll");
        check(!Radio.KeyboardDue(true,true,start+30000,plan.Next(keyboard.Id),()=>false) &&
            Radio.KeyboardDue(true,true,start+30000,plan.Next(keyboard.Id),()=>true) &&
            !Radio.KeyboardDue(true,true,start+30000,plan.Next(keyboard.Id,1),()=>true),
            "a per-keyboard interval cannot bypass idle or failure protection");
        Local.Save("intervals.json",prefs);
        var restored=Local.Load<Preferences>("intervals.json");
        check(restored.IntervalSeconds==300 && !restored.RefreshIntervals.ContainsKey(bt.Id) &&
            restored.RefreshSeconds(mouse.Id)==60 && restored.RefreshSeconds(tx.Id)==15 &&
            restored.RefreshSeconds(keyboard.Id)==30,"interval selections survive restart");

        prefs.IntervalSeconds=3600;
        prefs.RefreshIntervals[keyboard.Id]=3600;
        check(plan.Next(bt.Id)==start+3600000 && plan.Next(mouse.Id)==start+60000 &&
            !plan.Due(bt.Id,start+3599999) && plan.Due(bt.Id,start+3600000),
            "global hour does not change pinned devices or refresh a second early");
        long due=plan.Next(keyboard.Id);
        check(due==start+3600000 && !Radio.KeyboardDue(true,true,due-1,due,()=>true) &&
            !Radio.KeyboardDue(true,true,due,due,()=>false) &&
            Radio.KeyboardDue(true,true,due+20000,due,()=>true),
            "keyboard interval and idle time are independent gates");
        foreach(int seconds in new[]{600,900,1800,3600})
        {
            prefs.RefreshIntervals[keyboard.Id]=seconds;
            check(plan.Next(keyboard.Id)==start+seconds*1000L,
                $"keyboard interval can be set to {seconds}s");
        }
        prefs.IntervalSeconds=30;
        Local.Save("intervals.json",prefs);
        restored=Local.Load<Preferences>("intervals.json");
        check(restored.RefreshSeconds(keyboard.Id)==3600 && restored.RefreshSeconds(bt.Id)==30,
            "hourly keyboard override survives restart without changing global");
        restored.RefreshIntervals[bt.Id]=0;
        restored.RefreshIntervals[mouse.Id]=int.MaxValue;
        check(restored.RefreshSeconds(mouse.Id)==3600 && restored.RefreshSeconds(bt.Id)==15,
            "invalid device intervals remain bounded by the available options");
    }

    static void TestKeyboardValidity(Action<bool,string> check,Reading mouse,Reading keyboard)
    {
        var prefs=new Preferences();
        var plan=new RefreshSchedule(prefs,new RowRefresh());
        var at=keyboard.Time;
        bool Expired(double seconds)=>plan.KeyboardExpired(keyboard,at.AddSeconds(seconds));
        foreach(int seconds in new[]{15,30,60,120,300,600,900,1800,3600})
        {
            prefs.IntervalSeconds=seconds;
            check(!Expired(seconds-0.001) && Expired(seconds) && Expired(seconds+1),
                $"inherited keyboard validity ends at {seconds}s");
        }
        prefs.IntervalSeconds=30;
        prefs.RefreshIntervals[keyboard.Id]=1800;
        check(!Expired(301) && !Expired(1799) && Expired(1800),
            "a pinned 30-minute keyboard stays fresh past the old five-minute limit");
        prefs.IntervalSeconds=3600;
        check(Expired(1800),"a longer global interval cannot override a pinned keyboard");
        prefs.RefreshIntervals.Remove(keyboard.Id);
        check(!Expired(1800) && Expired(3600),"following global reuses the original sample time");
        prefs.RefreshIntervals[keyboard.Id]=15;
        check(Expired(15) && !Expired(14.9) && Expired(-1),"short overrides and clock rollback expire correctly");
        check(!plan.KeyboardExpired(mouse,at.AddDays(1)) &&
            new[]{Link.Offline,Link.Stale,Link.Busy,Link.WaitForIdle,Link.Paused}.All(state=>
                !plan.KeyboardExpired(keyboard with {Link=state},at.AddDays(1))),
            "expiry cannot overwrite another device, an earlier failure or a disconnect");
        prefs.RefreshIntervals[keyboard.Id]=3600;
        plan.Finish(keyboard.Id,50000);
        check(!Expired(961) && plan.Next(keyboard.Id)==3650000 && plan.Next(keyboard.Id,1)==1010000,
            "hourly validity is independent of the unchanged 16-minute failure retry");
    }

    static void TestHistoryChart(Action<bool,string> check)
    {
        var now=new DateTimeOffset(2026,12,16,1,29,0,TimeSpan.FromHours(8));
        Sample[] history=[
            new(now.AddDays(-7).AddTicks(-1),55,false),new(now.AddDays(-7),60,false),
            new(now.AddHours(-24),90,false),new(now.AddHours(-2),90,false),
            new(now.AddMinutes(-89),85,false),new(now.AddMinutes(-88),90,false),
            new(now.AddMinutes(-80),85,false),new(now.AddMinutes(-60),70,false),
            new(now,0,false),new(now,101,false),new(now.AddTicks(1),100,true)];
        int[] day=new int[24],week=new int[28];
        HistoryChart.SelectSamples(history,now,false,day);
        HistoryChart.SelectSamples(history,now,true,week);
        check(day[0]==2 && day[22]==6 && day[23]==8 && day.Count(i=>i>=0)==3,
            "hourly bars use the last valid value across midnight, preserving gaps and true zero");
        check(week[0]==1 && week[24]==2 && week[27]==8 && week.Count(i=>i>=0)==3,
            "weekly bars cover exactly seven days, with six hours per bar");
        HistoryChart.SelectSamples([],now,false,day);
        check(day.All(i=>i<0),"empty history never invents a zero reading");
        foreach(bool seven in new[]{false,true})
        {
            int count=seven?28:24;
            check(Enumerable.Range(0,count).All(i=>HistoryChart.Hit(20+(i+.5f)*273/count,170,seven)==i)
                && HistoryChart.Hit(293,170,seven)==-1 && HistoryChart.Hit(225,120,seven)==-1,
                $"bar hover follows every column and excludes axis and tabs, week={seven}");
        }
    }

    static void TestAutomaticRefresh(Action<bool,string> check,Reading mouse,Reading keyboard)
    {
        var clock=new RowRefresh();
        var plan=new RefreshSchedule(new Preferences {IntervalSeconds=15},clock);
        var slow=new TaskCompletionSource();
        const long at=50000;
        check(clock.Watch(keyboard.Id,at,slow.Task) && clock.Angle(keyboard.Id,at+160)==90 &&
            clock.Angle(mouse.Id,at+160)==null,"automatic poll turns only its own row");
        check(!clock.Watch(keyboard.Id,at+100,slow.Task) && clock.Angle(keyboard.Id,at+320)==180,
            "joining an active read preserves the original animation phase");
        check(!clock.ManualPending(keyboard.Id) && !clock.Locked(keyboard.Id,at) && clock.Seconds(keyboard.Id,at)==0,
            "automatic feedback never claims manual privileges or starts a click cooldown");
        check(clock.Watch(mouse.Id,at,Task.CompletedTask) && clock.Angle(mouse.Id,at+160,at)==90 &&
            clock.Angle(mouse.Id,at+RowRefresh.TurnMs,at)==null,"a fast automatic result gets one full turn");
        check(clock.Angle(mouse.Id,at+160,at+50)==null && clock.Angle(keyboard.Id,at+800,at+700)==90,
            "reopening the panel shows only a still-running background read");
        plan.Finish(mouse.Id,at);
        check(plan.Due(mouse.Id,at+15000),"a 15-second poll is not stretched by the manual cooldown");
        slow.SetResult();
        check(clock.Angle(keyboard.Id,at+810)==null,"slow automatic animation stops on task completion");
        var shared=new TaskCompletionSource();
        check(clock.Watch(mouse.Id,at+900,shared.Task) && clock.Click(mouse.Id,at+950) &&
            !clock.Watch(mouse.Id,at+970,shared.Task),"manual refresh can join a running poll without losing click state");
        shared.SetResult();
        check(clock.ManualPending(mouse.Id) && clock.Angle(mouse.Id,at+1750)==90,
            "background completion cannot finish a subsequent manual request");
        clock.Finish(mouse.Id);
        check(!clock.Watch(mouse.Id,at+2000,Task.CompletedTask) && !clock.Click(mouse.Id,at+2000) &&
            clock.Angle(mouse.Id,at+2160)==180 && clock.Angle(mouse.Id,at+2320)==null &&
            !clock.Locked(mouse.Id,at+20950),"short repeat and original 20-second expiry survive overlapping updates");
        var canceled=new TaskCompletionSource();
        clock.Watch(keyboard.Id,at+3000,canceled.Task);
        canceled.SetCanceled();
        check(clock.Angle(keyboard.Id,at+4000)==null,"canceled background read cannot leave an arrow spinning");
    }

    static void TestRowRefresh(Action<bool,string> check,Reading mouse,Reading keyboard)
    {
        var clock=new RowRefresh();
        long at=50000;
        int opens=0,requests=0,options=-1;
        string last="";
        using var panel=new Popup {
            Prefs=new(),Palette=new Ink(false),Rows=[mouse,keyboard],Selected=mouse.Id,Refreshes=clock,
            Details=_=>opens++,UpdateNow=()=>throw new Exception("global refresh"),
            EnableMic=()=>throw new Exception(),Options=i=>options=i,
            RefreshDevice=r=>{
                if(!clock.Click(r.Id,at))return;
                requests++;
                last=r.Id;
                clock.Finish(r.Id);
            }
        };
        static Point Center(bool full,int row)
        {
            var rect=PanelArt.RefreshArea(full,row);
            return new(rect.Left+15,rect.Top+15);
        }
        Point key=Center(false,1);
        var body=new Point(100,key.Y);
        panel.ExerciseClick(body,()=>panel.Rows.Reverse(),MouseButtons.Right);
        check(options==-1,"a reordered list cannot open the wrong deletion menu");
        panel.Rows.Reverse();
        panel.ExerciseClick(body,button:MouseButtons.Right);
        check(options==1,"right click opens menu for the intended row");
        panel.ExerciseClick(key,()=>panel.Rows.Reverse());
        check(requests==0 && opens==0,"row reorder during press cannot target a different receiver");
        panel.Rows.Reverse();
        panel.ExerciseClick(key);
        check(clock.Angle(mouse.Id,at)==null && clock.Angle(keyboard.Id,at+RowRefresh.TurnMs/4)==90 &&
            clock.Angle(keyboard.Id,at+RowRefresh.TurnMs)==null,"only clicked row turns once on an immediate result");
        panel.ExerciseClick(key);
        check(requests==1 && opens==0 && last==keyboard.Id && clock.Seconds(keyboard.Id,at)==20,
            "double click dispatches exactly one keyboard refresh without opening details");
        panel.ExerciseClick(Center(false,0));
        check(requests==2 && last==mouse.Id,"separate mouse refresh still works during keyboard cooldown");
        panel.ExerciseClick(new Point(100,key.Y));
        check(opens==1 && requests==2,"remaining row opens detail normally");
        panel.Expanded=true;
        check(panel.Zone(new Point(246,115))==5 && panel.Zone(new Point(305,115))==6 &&
            panel.Zone(new Point(305,147))==0,"history tabs match labels and avoid the chart");
        check(panel.Zone(new Point(288,23))==2 && panel.Zone(new Point(320,23))==3 &&
            panel.Zone(new Point(320,45))==0,"detail menu and close targets avoid the status line");
        at+=5000;
        panel.ExerciseClick(Center(true,1));
        check(clock.Angle(keyboard.Id,at+RowRefresh.RepeatMs/2)==180 &&
            clock.Angle(keyboard.Id,at+RowRefresh.RepeatMs)==null && RowRefresh.RepeatMs<RowRefresh.TurnMs &&
            clock.Angle(mouse.Id,at)==null && requests==2 && clock.Seconds(keyboard.Id,at)==15,
            "cached click turns only the clicked arrow briefly without a new read or extended expiry");
        at+=14999;
        panel.ExerciseClick(Center(true,1));
        check(requests==2 && clock.Seconds(keyboard.Id,at)==1 && panel.Selected==mouse.Id,
            "shared cooldown survives view switches and does not change detail selection");
        check(clock.Angle(keyboard.Id,at)==0 && !clock.ManualPending(keyboard.Id),
            "another cached click gives feedback without claiming an in-flight query");
        at++;
        check(!clock.Locked(mouse.Id,at),"cooldown expires without a timer tick or repaint");
        panel.ExerciseClick(Center(true,1));
        check(requests==3 && last==keyboard.Id && panel.Selected==mouse.Id,"button re-enables exactly at 20s");
        check(clock.Click(mouse.Id,at) && !clock.Click(mouse.Id,at+RowRefresh.TurnMs*2) &&
            clock.Angle(mouse.Id,at+RowRefresh.TurnMs*2+RowRefresh.RepeatMs/2)==270 &&
            clock.ManualPending(mouse.Id),"tap during a pending query adds feedback without starting a second operation");
        check(clock.Angle(mouse.Id,at+RowRefresh.TurnMs*6+RowRefresh.TurnMs/2)==180 &&
            clock.Angle(keyboard.Id,at+RowRefresh.TurnMs*6)==null,"slow device keeps turning after other queries finish");
        check(!clock.Click(mouse.Id,at+25000),"an outstanding refresh cannot overlap even after timeout");
        clock.Finish(mouse.Id);
        check(clock.Angle(mouse.Id,at+25000+RowRefresh.RepeatMs)==null && !clock.Locked(mouse.Id,at+25000),
            "brief repeat animation never keeps a completed request locked");
        check(Radio.KeyboardAllowed(true,CancellationToken.None,()=>throw new Exception()) &&
            !Radio.KeyboardAllowed(false,CancellationToken.None,()=>false) &&
            !Radio.KeyboardAllowed(true,new CancellationToken(true),()=>true),"only explicit keyboard requests may bypass idle, never cancellation");
        check(Hid.KeyboardWrites==0 && Hid.KeyboardOpens==0,"button tests never open the real keyboard");
    }

    static void TestBluetooth(Action<bool,string> check,DateTimeOffset now)
    {
        const ulong address=0x1122334455AA;
        check(Bluetooth.AddressOf(@"bthenum\Dev_1122334455aA\dummy")==address &&
            Bluetooth.AddressOf(@"BTHLE\DEV_1122334455AA\dummy")==null &&
            Bluetooth.AddressOf(@"BTHENUM\DEV_1122334455ZZ\dummy")==null,"classic device address parsing excludes LE and invalid keys");
        var root=new Bluetooth.Node("bt-a","HUAWEI FreeClip",true,address,true,null);
        var ag=new Bluetooth.Node("bt-a","HUAWEI FreeClip Hands-Free AG",false,null,false,90);
        Dictionary<ulong,bool> connected=new(){[address]=true};
        var headset=Bluetooth.Resolve([ag,root],connected,now).Single();
        check(headset is {Id:"bt-a",Name:"HUAWEI FreeClip",Kind:Kind.Headset,Percent:90,Fresh:true,CanRotate:true},
            "connected FreeClip gets 90 percent from inactive Hands-Free AG");
        check(Bluetooth.Resolve([root,ag],connected,now).Single()==headset,"battery lookup independent of service order");
        check(Bluetooth.Resolve([root with {Connected=false},ag],connected,now).Single()==headset,
            "connected device wins over false node flags");
        var disconnected=Bluetooth.Resolve([root,ag with {Connected=true}],new(){[address]=false},now).Single();
        check(disconnected is {Percent:null,Link:Link.Offline,CanRotate:false},
            "disconnected headphones do not publish cached 90 percent as live");
        var track=new Track();
        track.Accept(headset);
        var last=track.Accept(disconnected with {Time=now.AddMinutes(1)});
        check(!last.Fresh && !last.CanRotate && last.Time==now && !track.ShouldAlert(last,95) && track.Samples.Count==1,
            "disconnected history keeps the last timestamp and never triggers alerts");
        check(last is {State:"未连接",Level:"—",DisplayPercent:null} && last.Age(now.AddMinutes(18))=="上次 · 18min 前" &&
            track.Last==headset && track.Samples.Single().Percent==90,
            "FreeClip hides cached 90 percent in every current gauge but keeps the timestamp and history");
        check(track.Accept(headset with {Time=now.AddMinutes(19),Percent=0}) is {Level:"0%",DisplayPercent:0,CanRotate:true},
            "reconnecting restores the reported level, including a real zero");
        check(Bluetooth.Resolve([root,ag],[],now).Single().Fresh &&
            !Bluetooth.Resolve([root with {Connected=false},ag with {Connected=true}],[],now).Single().Fresh,
            "fallback uses device root before service state");
        var other=Bluetooth.Resolve([root,ag,root with {Key="bt-b",Address=address+1},ag with {Key="bt-b",Percent=15}],
            new(){[address]=true,[address+1]=false},now);
        check(other.Count==2 && other.Single(r=>r.Fresh).Percent==90 && other.Single(r=>!r.Fresh).Id=="bt-b",
            "same display name cannot merge separate containers");
        check(Bluetooth.Resolve([root,ag with {Percent=101}],connected,now).Count==0 &&
            Bluetooth.Resolve([root,ag with {Percent=0}],connected,now).Single().Percent==0,
            "reject invalid Bluetooth values and preserve zero");
        check(Bluetooth.Resolve([ag with {Connected=true}],[],now).Single().Fresh &&
            !Bluetooth.Resolve([ag with {Connected=null}],[],now).Single().Fresh,"service-only nodes need a real link flag");
        check(Bluetooth.Resolve([root with {Address=null},ag],new(){[address]=false},now).Single().Fresh,
            "classic radio lookup does not disconnect a low energy device");
    }

    static void TestPopupPlacement(Action<bool,string> check)
    {
        // The 150% screenshot has a 525 x 441 Wick list and a 540 x 604 shell flyout.
        var work=new Rectangle(6,6,3828,2076);
        var list=new Rectangle(3048,1635,525,441);
        var bluetooth=new Rectangle(3282,1466,540,604);
        var moved=PopupPlacement.Avoid(list,work,bluetooth,12);
        check(moved==new Rectangle(2745,1635,525,441) && !moved.IntersectsWith(bluetooth),
            "Bluetooth overlap at 150% moves left by 303px with a 12px margin");
        check(PopupPlacement.Avoid(list,work,Rectangle.Empty,12)==list &&
            PopupPlacement.Avoid(list,work,new(0,0,300,300),12)==list,
            "ordinary hover keeps the original placement");
        check(PopupPlacement.Avoid(new(30,1600,525,441),work,new(0,1400,550,650),12).Left==562,
            "move right when the flyout is at the left edge");
        var portrait=new Rectangle(0,0,840,1600);
        check(PopupPlacement.Avoid(new(300,1100,525,441),portrait,new(280,870,550,670),12).Bottom==858,
            "narrow screen uses free space above the obstruction");
        check(PopupPlacement.Avoid(list,work,work,12)==list,"no offscreen move if no placement fits");
        var target=new Rectangle(3266,2088,88,72);
        check(MonitorApp.InHoverGap(target,moved,new(3310,2080)) &&
            MonitorApp.InHoverGap(target,new(2700,1635,525,441),new(3240,2110)) &&
            !MonitorApp.InHoverGap(target,moved,new(3355,2080)), "cross a shifted popup gap without trapping the pointer on the tray");
    }

    static byte[] DevicePixels(Bitmap bitmap,int right)
    {
        int x1=right,y1=bitmap.Height,x2=-1,y2=-1;
        for(int y=0;y<bitmap.Height;y++)
        for(int x=0;x<right;x++)
        {
            if(bitmap.GetPixel(x,y).A<=1)continue;
            x1=Math.Min(x1,x);x2=Math.Max(x2,x);
            y1=Math.Min(y1,y);y2=Math.Max(y2,y);
        }
        if(x2<0)throw new InvalidOperationException("missing device glyph");
        var bytes=new List<byte>{(byte)(x2-x1+1),(byte)(y2-y1+1)};
        for(int y=y1;y<=y2;y++)
            for(int x=x1;x<=x2;x++)bytes.Add(bitmap.GetPixel(x,y).A);
        return bytes.ToArray();
    }
    static void CheckSymbols(Action<bool,string> check,Ink theme,Preferences prefs,List<Reading> devices)
    {
        foreach(float scale in new[]{1f,1.25f,1.5f,2f})
        {
            int px=(int)(16*scale);
            using var tray=Ink.TrayBattery(px,theme.Dark);
            var fill=tray.GetPixel(px/3,px/2);
            check(fill.A>235 && (fill.R>190)==theme.Dark && tray.GetPixel(0,0).A==0 &&
                tray.GetPixel(px*2/3,px/2).A==0,$"transparent C tray and contrasting fill, {px}px dark={theme.Dark}");
            foreach(var d in devices)
            {
                var layout=new StripArt(d,scale,theme.Dark);
                using var strip=layout.Paint(d,prefs,theme,3*px,false);
                using var panel=Ink.Surface(3*px,3*px);
                using var g=Graphics.FromImage(panel);
                g.Clear(Color.FromArgb(1,0,0,0));
                Ink.Setup(g,scale);
                StripArt.DrawDevice(g,d,theme.Text,theme.Dark,24,24);
                check(DevicePixels(strip,layout.LevelLeft).SequenceEqual(DevicePixels(panel,panel.Width)),
                    $"matching taskbar and panel glyph pixels for {d.Kind}, {px}px dark={theme.Dark}");
            }
        }
    }
    static void TestHover(Action<bool,string> check,DateTimeOffset now,Reading mouse,Reading keyboard,Reading offline)
    {
        var mic=new Reading("dji-mini-tx1","DJI Mic Mini TX1",Kind.Microphone,"2.4 GHz",55,false,Link.Live,now,Gauge:4);
        var low=mouse with {Percent=10};
        List<Reading> devices=[low,keyboard,mic,offline];
        var prefs=new Preferences();
        prefs.Hidden.Add(mic.Id);
        var run=new DeviceRotation(prefs);
        run.Update(devices,0);
        check(run.LowOnly && run.Queue.Single()==low.Id,"hover fixture with low-only rotation");
        var fit=PanelArt.Capacity(false,1000,1.5f);
        check(fit>=7 && PanelArt.Height(false,7,fit)>PanelArt.Height(false,4,fit),"hover grows beyond four devices");
        check(PanelArt.Height(false,25,fit)*1.5<=1000 &&
            PanelArt.RowAt(false,PanelArt.HoverTop+fit*PanelArt.HoverRow,25,fit,0)==-1,
            "large lists fit the screen and clipped rows are not clickable");
        check(PanelArt.RowAt(false,PanelArt.HoverTop-1,4,fit,0)==-1 &&
            PanelArt.RowAt(false,PanelArt.HoverTop+PanelArt.HoverRow-2,4,fit,0)==-1,
            "hover header and gaps are not device targets");
        foreach(bool dark in new[]{false,true})
        {
            var theme=new Ink(dark);
            CheckSymbols(check,theme,prefs,devices);
            using var bmp=Ink.Surface(525,PanelArt.Height(false,devices.Count)*3/2);
            using var g=Graphics.FromImage(bmp);
            Ink.Setup(g,1.5f);
            new PanelArt(theme,prefs).Paint(g,low,null,devices,false,false,0,-1,now,false);
            for(int i=0;i<devices.Count;i++)
            {
                int y=PanelArt.HoverTop+i*PanelArt.HoverRow;
                bool level=false;
                for(int x=390;x<489 && !level;x++)
                    for(int j=(y+6)*3/2;j<(y+34)*3/2;j++)
                        if(bmp.GetPixel(x,j).ToArgb()!=theme.Paper.ToArgb()){level=true;break;}
                check(level && PanelArt.RowAt(false,y+20,devices.Count,fit,0)==i,
                    $"hover shows and targets row {i} even outside rotation, dark={dark}");
            }
            bmp.Save($"work/{(dark?"dark":"light")}-all.png",ImageFormat.Png);
        }
    }

    static void TestRotation(Action<bool,string> check,Reading mouse,Reading keyboard,Reading offline)
    {
        var prefs=new Preferences();
        var run=new DeviceRotation(prefs);
        var mic=new Reading("dji-mini-tx1","DJI Mic Mini TX1",Kind.Microphone,"2.4 GHz",70,false,Link.Live,mouse.Time,Gauge:3);
        var empty=DjiMic.Receiver(Link.DriverMissing,mouse.Time);
        run.Update([mouse,keyboard,mic,offline,empty],0);
        check(!run.LowOnly && run.Current==mouse && run.Queue.Count()==3,"rotate valid batteries only");
        run.Update([mouse with{Percent=91},keyboard,mic],4500);
        run.Tick(5000,false);
        check(run.Current==keyboard,"a poll does not reset the rotation clock");
        run.Tick(11000,true);
        check(run.Current==keyboard,"hover freezes selection");
        run.Tick(16000,false);
        check(run.Current==mic,"resume on next interval");
        run.Tick(21000,false);
        check(run.Current?.Id==mouse.Id,"healthy list wraps");
        var low1=keyboard with {Charging=false,Percent=15};
        var low2=mic with {Percent=5};
        run.Update([mouse,low1,low2],21200);
        check(run.LowOnly && run.Current==low1 && run.Queue.Count()==2,"low list takes over including exact threshold");
        run.Tick(26200,false);
        check(run.Current==low2,"rotate between low devices only");
        run.Tick(31200,false);
        check(run.Current==low1,"skip healthy devices on wrap");
        run.Update([mouse,keyboard,low2],31300);
        run.Tick(42000,false);
        check(run.Current==low2 && run.Queue.Count()==1,"one low stays visible");
        run.Update([mouse,keyboard,mic],43000);
        check(!run.LowOnly && run.Current==mic && run.Queue.Count()==3,"restore normal queue after recovery");
        prefs.Thresholds[keyboard.Id]=30;
        run.Update([mouse,low1 with{Percent=28},mic],44000);
        check(run.LowOnly && run.Current?.Percent==28,"per-device threshold wins");
        prefs.Hidden.Add(keyboard.Id);
        run.Update([mouse,low1,low2 with {Link=Link.Stale}],45000);
        check(!run.LowOnly && run.Current==mouse,"hidden or stale low battery never blocks rotation");
        run.Update([empty,offline,low1],46000);
        check(run.Current==null && !run.Queue.Any(),"no placeholder in the taskbar");
        var seven=Enumerable.Range(0,7).Select(i=>mouse with {Id=i.ToString()}).ToArray();
        run.Update(seven,47000);
        for(int i=1;i<7;i++)run.Tick(47000+i*5000,false);
        check(run.Current==seven[6],"no five-device limit");
        prefs.Threshold=0;
        run.Update([mouse with {Percent=0},mic],80000);
        check(run.LowOnly && run.Current?.Percent==0,"zero percent and disabled notifications");

        int remainder=0;
        int Wheel(int delta)=>TaskbarStrip.WheelSteps((nint)((delta<<16)|4),ref remainder);
        check(Wheel(60)==0 && Wheel(60)==-1 && Wheel(-120)==1 && Wheel(240)==-2 && remainder==0,
            "wheel decodes signed deltas, fractional and multi-notch input independently of modifier flags");
        var scroll=new DeviceRotation(new Preferences());
        check(!scroll.Step(1,0),"wheel ignores an empty queue");
        scroll.Update([mouse,keyboard,mic,offline,empty],0);
        check(scroll.Step(Wheel(120),100) && scroll.Current==mic && scroll.Step(Wheel(-120),200) && scroll.Current==mouse,
            "wheel up goes to previous, down goes to next and both wrap past unavailable rows");
        check(scroll.Step(Wheel(-240),300) && scroll.Current==mic && scroll.Step(Wheel(240),400) && scroll.Current==mouse,
            "multiple notches move multiple places");
        scroll.Tick(5000,false);
        check(scroll.Current==mouse,"manual switch restarts the full automatic rotation interval");
        scroll.Update([mouse,low1,low2],6000);
        check(scroll.Step(-1,6100) && scroll.Current==low2 && scroll.Step(-1,6200) && scroll.Current==low1,
            "manual scrolling stays inside low-battery group");
        scroll.Update([mouse,low2],6300);
        check(!scroll.Step(1,6400) && scroll.Current==low2,"one available device stays in place on wheel input");
    }

    static void RenderRotation(Ink ink,Preferences prefs,string theme,Action<bool,string> check,Reading[] devices)
    {
        foreach(float scale in new[]{1f,1.25f,1.5f,2f})
        {
            int h=(int)(48*scale);
            int Px(int n)=>(int)Math.Round(n*scale,MidpointRounding.AwayFromZero);
            int width=devices.Max(d=>new StripArt(d,scale,ink.Dark).Width)+Px(16);
            using var sample=Ink.Surface(width,h*devices.Length);
            using var gfx=Graphics.FromImage(sample);
            gfx.Clear(ink.Paper);
            var centers=new List<float>();
            for(int i=0;i<devices.Length;i++)
            {
                var layout=new StripArt(devices[i],scale,ink.Dark);
                using var strip=layout.Paint(devices[i],prefs,ink,h,false);
                gfx.DrawImageUnscaled(strip,width-strip.Width-StripArt.TrayGap(scale),h*i);
                float Center(int left,int right)
                {
                    int start=h,end=-1;
                    for(int x=left;x<right;x++)
                        for(int y=0;y<h;y++)
                            if(strip.GetPixel(x,y).A>1){start=Math.Min(y,start);end=Math.Max(end,y);}
                    if(end<start)throw new InvalidOperationException("empty icon or level");
                    return (start+end+1)/2f;
                }
                centers.Add(Center(0,layout.LevelLeft));
                centers.Add(Center(layout.LevelLeft,layout.LevelRight));
                if(strip.Width!=layout.Width)throw new InvalidOperationException("measurement mismatch");
            }
            check(centers.All(c=>Math.Abs(c-h/2f)<=1.5f),$"aligned icons and percentage labels {theme} {scale*100}%");
            var charging=devices.First(d=>d.Kind==Kind.Keyboard) with {Charging=true,Percent=79};
            using var hot=TaskbarStrip.Draw(charging,prefs,ink,scale,h,true);
            using var cold=TaskbarStrip.Draw(charging,prefs,ink,scale,h,false);
            using var plain=TaskbarStrip.Draw(charging with {Charging=false},prefs,ink,scale,h,false);
            (int left,int right) Edges(Bitmap picture,int from,int to)
            {
                int left=picture.Width,right=-1;
                for(int x=from;x<to;x++)
                    for(int y=0;y<h;y++)
                        if(picture.GetPixel(x,y).A>1)
                        {
                            left=Math.Min(left,x);
                            right=Math.Max(right,x);
                            break;
                        }
                return (left,right);
            }
            var parts=new StripArt(charging,scale,ink.Dark);
            var key=Edges(cold,0,parts.LevelLeft);
            var level=Edges(cold,parts.LevelLeft,parts.LevelRight);
            var bolt=Edges(cold,parts.LevelRight,cold.Width);
            check(key.left==Px(8) && cold.Width-1-bolt.right==Px(8) &&
                  level.left-key.right-1==Px(5) && bolt.left-level.right-1==Px(2) &&
                  hot.Size==cold.Size && StripArt.TrayGap(scale)==(int)(2*scale),
                  $"BatteryHub 2.9 spacing {theme} {scale*100}%: {key.left}/{level.left-key.right-1}/{bolt.left-level.right-1}/{cold.Width-1-bolt.right}, tray {StripArt.TrayGap(scale)}");
            check(plain.Width==parts.LevelRight+Px(8) && cold.Width>plain.Width &&
                  plain.Width-1-Edges(plain,0,plain.Width).right==Px(8),
                  $"no unused bolt column {theme} {scale*100}%");
            if(scale==1.5f)
            {
                using var preview=Ink.Surface(hot.Width+36,h);
                using var draw=Graphics.FromImage(preview);
                draw.Clear(ink.Paper);
                draw.DrawImageUnscaled(hot,18,0);
                preview.Save($"work/{theme}-charging-strip.png",ImageFormat.Png);
            }
            sample.Save($"work/{theme}-rotation-{scale*100:0}.png",ImageFormat.Png);
        }
    }
    static void TestMic(Action<bool,string> check,DateTimeOffset at,Reading mouse,Reading keyboard)
    {
        const string root=@"USB\VID_2CA3&PID_4011";
        check(DjiMic.Matches(root+@"&mi_06\test") && !DjiMic.Matches(root+@"\test")
            && !DjiMic.Matches(root+@"&MI_01\test") && !DjiMic.Matches(root+@"&MI_00\test")
            && !DjiMic.Matches(root+@"&MI_060\test") && !DjiMic.Matches(@"USB\VID_2CA3&PID_4012&MI_06\test"),
            "DJI allow-list excludes parent, audio, HID and other models");
        var rx=DjiMic.Receiver(Link.DriverMissing,at);
        check(!rx.Fresh && rx.Level=="—" && rx.State.Contains("WinUSB"),"MI_06 missing driver is not a battery");
        // Synthetic reports with precomputed checksums, including the alternate CRC residue.
        var pair=Convert.FromHexString("5576040000000000005B030300000000000000000000000000000000000000000000000000000000000000000000000000000000000200000000001C0000000000000000000000000000000000000000000000000001000000000007000000000000000000000000000000000000000000000000D69B");
        var empty=Convert.FromHexString("5536040000000000005B0303000000000000000000000000000000000000000000000000000000000000000000000000000000002743");
        var unknown=Convert.FromHexString("5556040000000000005B03030000000000000000000000000000000000000000000000000000000000000000000000000000000000010000000000000000000000000000000000000000000000000000000000000816");
        var parser=new MicFrames();
        parser.Feed([0x01,0x55,0xff,0x55,0x76,0x55,0x55,0x55,..pair[..35]],at);
        check(parser.Latest==null,"resync and wait for complete frame");
        parser.Feed(pair.AsSpan(35),at);
        var rows=parser.Latest!;
        check(rows is [{Id:"dji-mini-tx2",Percent:5,Charging:false,NoiseCancelling:false},
            {Id:"dji-mini-tx1",Percent:100,Charging:true,NoiseCancelling:true}],
            "TX1 and TX2 identified by unit even when reversed");
        var tx1=rows[1];var tx2=rows[0];
        check(tx1.Level=="≈100%" && tx1.State=="正在充电","coarse gauge does not assert charge complete");
        var history=new Track();
        history.Accept(tx1 with {Time=at.AddMinutes(-40),Percent=55,Charging=false});
        history.Accept(tx1 with {Time=at.AddMinutes(-20),Percent=40,Charging=false});
        var current=history.Accept(tx1 with {Percent=20,Charging=false});
        check(history.Estimate(current)==null,"do not predict hours from gauge steps");
        parser.Feed([..empty,..unknown],at);
        var none=history.Accept(parser.Latest!.Single());
        check(parser.Accepted==3 && none is {Gauge:0,Percent:null,Fresh:false} && history.Samples.Count==3,
            "unknown gauge and alternate checksum, no cached or false zero value");
        check(!history.ShouldAlert(none,15) && !history.ShouldAlert(tx2 with{Charging=true},15)
            && history.ShouldAlert(tx2,15) && !history.ShouldAlert(tx2,15),"low gauge alerts once, never when charging");
        parser.Feed(empty,at);
        check(parser.Latest is [{Link:Link.NoTransmitter,Percent:null}],"receiver with no TX replaces previous snapshot");
        var broken=pair.ToArray();broken[59]^=4;
        parser.Feed(broken,at);
        parser.Feed(Convert.FromHexString("5576040000000000005B030300000000000000000000000000000000000000000000000000000000000000000000000000000000000100000000001D00000000000000000000000000000000000000000000000000010000000000180000000000000000000000000000000000000000000000000682"),at);
        parser.Feed(Convert.FromHexString("5556040000000000005B0303000000000000000000000000000000000000000000000000000000000000000000000000000000000003000000000007000000000000000000000000000000000000000000000000A231"),at);
        parser.Feed(Convert.FromHexString("5556040000000000005A030300000000000000000000000000000000000000000000000000000000000000000000000000000000000100000000000400000000000000000000000000000000000000000000000058C2"),at);
        check(parser.Accepted==4,"reject checksum damage, duplicate TX, invalid unit and foreign frame");
        foreach(byte b in pair)parser.Feed([b],at);
        check(parser.Accepted==5 && parser.Latest!.Length==2,"bytewise fragmentation after corruption");
        ushort[] checksums=[0xAEBA,0xBF56,0x8D62,0x9C8E,0xE90A,0xF8E6,0xCAD2,0xDB3E];
        int?[] levels=[null,100,85,70,55,40,20,5];
        var single=unknown.ToArray();
        for(int i=0;i<checksums.Length;i++)
        {
            single[59]=(byte)(i<<2);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(single.AsSpan(84),checksums[i]);
            parser.Feed(single,at);
            check(parser.Latest is [var tx] && tx.Gauge==i && tx.Percent==levels[i] && tx.Id==tx1.Id,
                $"single TX gauge {i}");
        }
        var prefs=new Preferences();
        var rotation=new DeviceRotation(prefs);
        rotation.Update([rx,mouse,tx2],0);
        check(rotation.Current==tx2 && rotation.Queue.Count()==1,"low TX wins over receiver status and healthy mouse");
        foreach(var ink in new[]{new Ink(false),new Ink(true)})
        {
            string theme=ink.Dark?"dark":"light";
            foreach(var device in new[]{rx,tx1,tx2})
            {
                List<Reading> list=device==rx?[mouse,keyboard,rx]:[mouse,keyboard,tx1,tx2];
                using var bmp=Ink.Surface(525,(int)(PanelArt.Height(true,list.Count)*1.5));
                using var g=Graphics.FromImage(bmp);
                Ink.Setup(g,1.5f);
                var readings=new Track();readings.Accept(device);
                new PanelArt(ink,prefs).Paint(g,device,readings,list,true,false,0,-1,at,false);
                bmp.Save($"work/{theme}-{device.Id}.png",ImageFormat.Png);
            }
            RenderRotation(ink,prefs,theme,check,[mouse,keyboard with {Charging=false},tx1 with {Charging=false,Percent=70},tx1,tx2,keyboard]);
        }
        check(true,"DJI details, receiver state and taskbar in both themes");
    }

    public static void WriteIcon()
    {
        // The embedded icon is static. Use the current tray theme for all sizes.
        bool dark=Ink.SystemDark();
        int[] sizes=[16,20,24,32,40,48,64,128,256];
        var data=sizes.Select(size=>{
            using var bmp=Ink.TrayBattery(size,dark);
            using var bytes=new MemoryStream();
            bmp.Save(bytes,ImageFormat.Png);
            return bytes.ToArray();
        }).ToList();
        using var output=new BinaryWriter(File.Create("Wick.ico"));
        output.Write((ushort)0);output.Write((ushort)1);output.Write((ushort)sizes.Length);
        int offset=6+sizes.Length*16;
        for(int i=0;i<sizes.Length;i++)
        {
            output.Write((byte)sizes[i]);output.Write((byte)sizes[i]);
            output.Write((ushort)0);output.Write((ushort)1);output.Write((ushort)32);
            output.Write(data[i].Length);output.Write(offset);
            offset+=data[i].Length;
        }
        foreach(var icon in data)output.Write(icon);
    }
}
