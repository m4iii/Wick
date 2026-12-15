using Microsoft.Win32;
using System.Runtime.InteropServices;
using Wick.Devices;
using System.Text.Json;
using Timer=System.Windows.Forms.Timer;

namespace Wick;

sealed partial class MonitorApp : ApplicationContext
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint handle);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint hwnd);

    readonly Preferences prefs=Local.Load<Preferences>("settings.json");
    readonly Dictionary<string,Track> records=Local.Load<Dictionary<string,Track>>("history.json");
    readonly Dictionary<string,Reading> readings=[];
    readonly List<Reading> rows=[];
    readonly RowRefresh refreshes=new();
    readonly DeviceRotation rotation;
    readonly Timer pulse=new(){Interval=1000},hover=new(){Interval=32};
    readonly CancellationTokenSource stop=new();
    readonly NotifyIcon tray=new();
    readonly TaskbarStrip strip;
    readonly Popup panel;
    readonly Control dispatcher=new();
    Icon? trayIcon;
    int traySize;
    bool trayDark;
    readonly bool smoke;
    readonly long started=Environment.TickCount64;
    ContextMenuStrip? menu;
    Ink ink=new(Ink.SystemDark());
    bool busy,disposed,disabled,micBusy,mouseBusy,keyboardPresent;
    long nextMic,nextView,canRefreshAt;
    int keyboardMisses;
    long nextKeyboard,nextMouse,blockUntil,nextDiscover,lastStatus;
    string? activeId;
    Endpoint? mousePath;
    CancellationTokenSource? keyboardRequest;
    Task idleKeyboardTask=Task.CompletedTask;
    Task mouseRead=Task.CompletedTask,micRead=Task.CompletedTask,discovery=Task.CompletedTask;
    KeyboardQuery? lastKeyboardQuery;
    bool IdleKeyboard=>prefs.QueryKeyboardWhenIdle && !smoke;
    string statusKey="";
    readonly EventWaitHandle requestOpen=new(false,EventResetMode.AutoReset,@"Local\Wick.Peripherals.Open");
    readonly EventWaitHandle requestExit=new(false,EventResetMode.AutoReset,@"Local\Wick.Peripherals.Quit");
    public MonitorApp(bool smoke=false,bool exercise=false)
    {
        this.smoke=smoke;
        _=dispatcher.Handle;
        prefs.IntervalSeconds=Math.Clamp(prefs.IntervalSeconds,15,300);
        prefs.Threshold=Math.Clamp(prefs.Threshold,0,100);
        prefs.RotationSeconds=Math.Clamp(prefs.RotationSeconds,2,60);
        rotation=new DeviceRotation(prefs);
        panel=new Popup {Prefs=prefs,Palette=ink,Rows=rows,Records=records,Details=id=>OpenFull(id),
            Options=OpenMenu,UpdateNow=RefreshNow,RefreshDevice=RefreshDevice,Refreshes=refreshes,
            EnableMic=EnableMic};
        // The short-lived UI test drives the same handlers using synthetic coordinates.
        // Do not mix mouse events from the desktop into that deterministic sequence.
        bool automated=smoke && exercise;
        void LeftSurface(){if(!automated)HoverLeave();}
        strip=new TaskbarStrip(right=>{if(!automated)Post(()=>Clicked(right));},
            ()=>{if(!automated)HoverStart();},LeftSurface,
            steps=>{if(!automated)Post(()=>ScrollStrip(steps));});
        panel.MouseLeave+=(_,_)=>LeftSurface();
        UpdateTrayIcon();
        tray.Text="Wick · 无线设备电量";
        tray.MouseUp+=(_,e)=>{ if(automated)return; if(e.Button==MouseButtons.Right) OpenMenu(-1); else if(e.Button==MouseButtons.Left) OpenFull(null,true); };
        tray.BalloonTipClicked+=(_,_)=>OpenFull(null,true);
        tray.Visible=true;
        pulse.Tick+=(_,_)=>Tick();
        hover.Tick+=(_,_)=>HoverTick(testPoint??Cursor.Position);
        pulse.Start();
        Post(Tick);
        if(smoke && exercise) Post(ExercisePopup);
    }

    void Post(Action action)
    {
        if(!disposed && !dispatcher.IsDisposed)dispatcher.BeginInvoke(action);
    }
    long Now=>Environment.TickCount64;
    void UpdateTrayIcon()
    {
        int size=Math.Max(16,(int)Math.Round(16*Scale()));
        if(trayIcon!=null && traySize==size && trayDark==ink.Dark)return;
        using var bitmap=Ink.TrayBattery(size,ink.Dark);
        nint handle=bitmap.GetHicon();
        Icon next;
        try {using var wrapper=Icon.FromHandle(handle);next=(Icon)wrapper.Clone();}
        finally {DestroyIcon(handle);}
        var previous=trayIcon;
        tray.Icon=panel.Icon=trayIcon=next;
        traySize=size;
        trayDark=ink.Dark;
        previous?.Dispose();
    }
    void Tick()
    {
        if(disposed)return;
        if(requestExit.WaitOne(0)){ExitThread();return;}
        if(requestOpen.WaitOne(0)) OpenFull(null);
        if(smoke && Now-started>38000){SaveStatus(true);ExitThread();return;}
        if(readings.GetValueOrDefault(Radio.KeyboardId) is {Fresh:true} key &&
           (DateTimeOffset.Now-key.Time).TotalMinutes is <0 or >5)
        {
            Apply(Radio.Placeholder(false,IdleKeyboard?Link.WaitForIdle:Link.Paused));
            Publish();
        }
        // Recover if a window was hidden/recreated without delivering a leave event.
        if(strip.Hover && !hover.Enabled)HoverTick(testPoint??Cursor.Position);
        if(strip.Hover && panel.Visible)panel.AvoidOverlap();
        rotation.Tick(Now,strip.Hover || panel.Visible || panel.MenuOpen || enablingMic);
        if(panel.Visible && !panel.MenuOpen && Now>=nextView)RefreshNow();
        if(keyboardRequest==null && !refreshes.InProgress(Radio.KeyboardId) &&
           Radio.KeyboardDue(IdleKeyboard,keyboardPresent,Now,nextKeyboard,Hid.Idle))
            idleKeyboardTask=ReadKeyboard(false);
        if(Now>=nextMic && !MicCooldown())_=ReadMic();
        if(Now>=nextDiscover || Now>=nextMouse)Schedule();
        if((Now-started)/1000%8==0)
        {
            bool dark=Ink.SystemDark();
            if(ink.Dark!=dark) { ink=new Ink(dark);panel.Palette=ink;if(panel.Visible)panel.Invalidate(); }
            UpdateTrayIcon();
        }
        // Advance the displayed age even when no device has reported a new value.
        if(panel.Visible)panel.RefreshAges(DateTimeOffset.Now);
        Sync();
        SaveStatus(false);
    }
    void Sync()
    {
        if(disabled)return;
        try {strip.Sync(rotation.Current,prefs,ink);}
        catch(Exception e) {Local.Error(e);disabled=true;strip.Dispose();}
    }
    // Opening a view refreshes the safe sources only. Coalesce quick re-entries.
    void RefreshNow()
    {
        if(disposed || Now<canRefreshAt)return;
        canRefreshAt=Now+2000;
        nextView=Now+10000;
        if(!mouseBusy && !refreshes.Locked(Radio.MouseId,Now))nextMouse=0;
        if(!MicCooldown())_=ReadMic();
        Schedule();
    }
    bool MicCooldown()=>rows.Any(r=>r.Kind==Kind.Microphone && refreshes.Locked(r.Id,Now));
    async void RefreshDevice(Reading device)
    {
        if(disposed)return;
        bool startRead=refreshes.Click(device.Id,Now);
        panel.RedrawButton(device.Id);
        // The row already contains the latest result. Leave its timestamp, history
        // and any pending read intact when the click only requests visual feedback.
        if(!startRead)return;
        try
        {
            switch(device.Id)
            {
                case Radio.KeyboardId:
                    // A click can arrive while the idle worker is still finishing a read.
                    // Release that handle before starting the manual query.
                    if(!idleKeyboardTask.IsCompleted)
                    {
                        keyboardRequest?.Cancel();
                        await idleKeyboardTask;
                    }
                    if(!disposed)await ReadKeyboard(true);
                    break;
                case Radio.MouseId:
                    await ReadMouse(mousePath);
                    break;
                default:
                    if(device.Kind==Kind.Microphone)await ReadMic();
                    else if(busy)await discovery;
                    else
                    {
                        // The OS lists all Bluetooth properties. Only publish the clicked device.
                        var bt=await Task.Run(Bluetooth.Poll);
                        if(disposed)return;
                        if(busy){await discovery;return;}
                        Apply(bt.FirstOrDefault(r=>r.Id==device.Id) ??
                            device with {Link=Link.Offline,Charging=null,Percent=null});
                        Publish();
                    }
                    break;
            }
        }
        catch(Exception e){Local.Error(e);}
        finally
        {
            refreshes.Finish(device.Id);
        }
    }
    void UpdateKeyboard(bool present)
    {
        if(!present || (!IdleKeyboard && !refreshes.InProgress(Radio.KeyboardId)))keyboardRequest?.Cancel();
        var old=readings.GetValueOrDefault(Radio.KeyboardId);
        if(present && (!keyboardPresent || old==null || !IdleKeyboard && old.Link==Link.WaitForIdle ||
           IdleKeyboard && old.Link==Link.Paused))
        {
            var r=Radio.Placeholder(false,IdleKeyboard?Link.WaitForIdle:Link.Paused);
            if(!records.TryGetValue(r.Id,out var track) || track.Last==null)r=r with {Name="无线键盘"};
            Apply(r);
        }
        keyboardPresent=present;
    }
    async Task ReadKeyboard(bool manual)
    {
        if(smoke || keyboardRequest!=null || (!manual && !IdleKeyboard))return;
        var query=new KeyboardQuery(manual);
        using var request=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        keyboardRequest=request;
        try
        {
            var r=await Task.Run(()=>query.Run(request.Token));
            if(disposed || request.IsCancellationRequested || r==null)return;
            if(r.Fresh)keyboardPresent=true;
            keyboardMisses=r.Fresh?0:Math.Min(3,keyboardMisses+1);
            Apply(r);
        }
        catch(Exception e){ Local.Error(e); }
        finally
        {
            nextKeyboard=Now+Radio.KeyboardDelayMs(keyboardMisses);
            keyboardRequest=null;
            lastKeyboardQuery=query;
            if(!disposed)Publish();
        }
    }
    bool enablingMic;
    async void EnableMic()
    {
        if(disposed || enablingMic || smoke || readings.GetValueOrDefault(DjiMic.RxId)?.Link!=Link.DriverMissing)return;
        enablingMic=true;
        EndHover();
        panel.Hide();
        try
        {
            const string title="Wick · DJI Mic Mini";
            const string prompt="要为 DJI Mic Mini 启用电量读取吗？\n\n仅为未安装驱动的 MI_06 选择 Windows 自带的 WinUSB，必要时为该接口注册设备接口标识。Windows 未自动匹配驱动，手动选择后仍可能无法读取。\n\n不会更换录音和 HID 驱动，也不会添加证书。设备可能短暂重连，请先结束录音。继续需要管理员权限。";
            if(MessageBox.Show(prompt,title,MessageBoxButtons.YesNo,MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            using var helper=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName=Environment.ProcessPath!,Arguments="--enable-dji",Verb="runas",UseShellExecute=true,
                WorkingDirectory=Environment.SystemDirectory,WindowStyle=System.Diagnostics.ProcessWindowStyle.Hidden
            });
            if(helper==null)return;
            await helper.WaitForExitAsync();
            if(disposed)return;
            if(helper.ExitCode==3010) MessageBox.Show("Windows 提示需要重启才能完成驱动设置。请在方便时重启。",title);
            else if(helper.ExitCode!=0) MessageBox.Show($"未能启用电量读取（0x{helper.ExitCode:X8}）。请检查设备管理器中的 MI_06 接口。",title);
            nextMic=0;
        }
        catch(System.ComponentModel.Win32Exception e) when(e.NativeErrorCode==1223) { }
        catch(Exception e){MessageBox.Show(e.Message,"Wick · 电量接口");}
        finally {enablingMic=false;}
    }
    // A click during a background read follows that same task through to completion.
    Task ReadMic()=>micBusy?micRead:(micRead=ReadMicCore());
    async Task ReadMicCore()
    {
        if(disposed || micBusy || enablingMic)return;
        micBusy=true;
        try
        {
            var results=await Task.Run(()=>DjiMic.Poll(stop.Token));
            if(disposed)return;
            ReplaceMic(results);
        }
        catch(Exception e)
        {
            if(!disposed)
            {
                Local.Error(e);
                if(readings.Values.Any(x=>x.Kind==Kind.Microphone))
                    ReplaceMic([DjiMic.Receiver(Link.Busy,DateTimeOffset.Now)]);
            }
        }
        finally
        {
            micBusy=false;
            nextMic=Now+15000;
            if(!disposed)Publish();
        }
    }
    void ReplaceMic(Reading[] results)
    {
        // Replace the entire receiver snapshot. Keep per-TX history, never display ghost devices.
        var previous=readings.Values.Where(x=>x.Kind==Kind.Microphone).Select(x=>x.Id).ToArray();
        foreach(string id in previous)readings.Remove(id);
        foreach(var r in results)
        {
            if(r.Id==DjiMic.RxId)readings[r.Id]=r;
            else Apply(r);
        }
        if(panel.Selected is {} selected && previous.Contains(selected) && !readings.ContainsKey(selected))
            panel.Selected=results.MinBy(x=>x.Id)?.Id;
    }
    void Schedule()
    {
        if(disposed || busy)return;
        discovery=DiscoverAndRead();
    }
    async Task DiscoverAndRead()
    {
        busy=true;
        nextDiscover=Now+30000;
        try
        {
            var (devices,bt)=await Task.Run(()=>(Hid.Discover(),Bluetooth.Poll()));
            if(disposed)return;
            var present=new HashSet<string>();
            foreach(var r in bt){ Apply(r);present.Add(r.Id); }
            UpdateKeyboard(devices.Keyboard);
            if(keyboardPresent)present.Add(Radio.KeyboardId);
            bool arrival=mousePath!=devices.Mouse;
            mousePath=devices.Mouse;
            if(mousePath!=null)
            {
                present.Add(Radio.MouseId);
                if(arrival)Apply(Radio.Placeholder(true));
                if((arrival || Now>=nextMouse) && !mouseBusy && !refreshes.Locked(Radio.MouseId,Now))
                    _=ReadMouse(mousePath);
                else if(!mouseBusy && Now>=nextMouse)nextMouse=Now+refreshes.Seconds(Radio.MouseId,Now)*1000L;
            }
            else nextMouse=nextDiscover;
            foreach(string id in readings.Keys.Where(id=>readings[id].Kind!=Kind.Microphone && !present.Contains(id)).ToList())
            {
                if(readings[id].Link!=Link.Offline)
                    Apply(readings[id] with {Link=Link.Offline,Charging=null,Millivolts=null});
            }
        }
        catch(Exception e)
        {
            Local.Error(e); nextMouse=nextDiscover=Now+15000;
        }
        finally { busy=false; if(!disposed)Publish(); }
    }
    Task ReadMouse(Endpoint? endpoint)=>mouseBusy?mouseRead:(mouseRead=ReadMouseCore(endpoint));
    async Task ReadMouseCore(Endpoint? endpoint)
    {
        mouseBusy=true;
        nextMouse=long.MaxValue;
        try
        {
            if(endpoint==null)
            {
                var devices=await Task.Run(()=>Hid.Discover());
                if(disposed)return;
                endpoint=mousePath??=devices.Mouse;
                if(endpoint==null)
                {
                    Apply(Radio.Placeholder(true,Link.Offline));
                    return;
                }
            }
            var r=await Task.Run(()=>Radio.PollMouse(endpoint,stop.Token));
            if(disposed || mousePath!=endpoint)return;
            Apply(r);
            nextMouse=Now+(r.Fresh?prefs.IntervalSeconds:8)*1000L;
        }
        catch(Exception e){Local.Error(e);}
        finally
        {
            if(nextMouse==long.MaxValue)nextMouse=Now+10000;
            mouseBusy=false;
            if(!disposed)Publish();
        }
    }
    void Apply(Reading r)
    {
        if(!records.TryGetValue(r.Id,out var track))records[r.Id]=track=new Track();
        readings[r.Id]=track.Accept(r);
        if(r.Fresh && track.ShouldAlert(r,prefs.Limit(r)) && !smoke)
            tray.ShowBalloonTip(5000,"Wick · 电量偏低",$"{prefs.Name(r)} 还剩 {r.Level}，记得充电。",ToolTipIcon.Warning);
    }
    void Publish()
    {
        rows.Clear();
        rows.AddRange(readings.Values.OrderBy(r=>r.Link==Link.Offline).ThenBy(r=>r.Kind).ThenBy(r=>r.Name));
        rotation.Update(rows,Now);
        if(panel.Visible && !panel.Expanded && panel.Selected!=rotation.Current?.Id && !panel.MenuOpen)
        {
            if(rotation.Current==null)EndHover();
            else activeId=panel.Selected=rotation.Current.Id;
        }
        var summary=string.Join("  ·  ",rows.Where(x=>x.Link!=Link.Offline)
            .Select(x=>prefs.Name(x)+" "+(x.Percent==null?x.State:x.Level+(x.Charging==true?" 充电中":"")+(x.Fresh?"":"（上次）"))));
        string tip="Wick  ·  "+(summary.Length==0?"查看全部设备":summary);
        if(tray.Text!=tip)tray.Text=tip.Length<=62?tip:tip[..59]+"…";
        panel.Busy=busy || mouseBusy || micBusy || keyboardRequest!=null;
        if(panel.Visible) {panel.Place();panel.Invalidate();}
        if(!smoke && !busy && records.Count>0) SaveHistory();
        Sync();
        SaveStatus(false);
    }
    string lastHistory="";
    void SaveHistory()
    {
        string key=string.Join(';',records.Select(pair=>
            $"{pair.Key}/{pair.Value.Samples.LastOrDefault()?.Time.UtcTicks}/{pair.Value.Warned}"));
        if(lastHistory!=key){Local.Save("history.json",records);lastHistory=key;}
    }
    void SaveStatus(bool force)
    {
        var bounds=strip.Bounds;
        string key=$"{strip.Visible}/{rotation.Current?.Id}/{rotation.LowOnly}/{bounds}/{panel.Visible}/{panel.Selected}/{panel.Expanded}/{lastKeyboardQuery?.Started.UtcTicks}/"+string.Join(',',rows.Select(r=>$"{r.Id}:{r.Link}:{r.Percent}:{r.Charging}:{r.NoiseCancelling}"));
        if(!force && statusKey==key && Now-lastStatus<60000)return;
        if(!force && Now-lastStatus<400)return;
        statusKey=key; lastStatus=Now;
        var obj=new {version=typeof(Program).Assembly.GetName().Version?.ToString(3),at=DateTimeOffset.Now,strip=strip.Visible,x=bounds.X,y=bounds.Y,
            bounds.Width,bounds.Height,strip.PaintCount,strip.HitCount, panel=panel.Visible, panel.Expanded, panel.Selected,
            hitTargets=smoke && strip.Visible && strip.Hit(new Point(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2))?new[]{0}:null,
            visible=strip.Visible && rotation.Current is {} current?new[]{current.Name}:Array.Empty<string>(),
            lowOnly=rotation.LowOnly,rotationSeconds=prefs.RotationSeconds,queue=rotation.Queue.ToArray(),devices=rows.ToArray(),
            idleKeyboard=IdleKeyboard,Hid.KeyboardOpens,Hid.KeyboardWrites,lastKeyboardQuery,panel.HoverOpens,panel.HoverShifts};
        if(smoke)
        {
            Directory.CreateDirectory("work");
            File.WriteAllBytes("work/smoke.json",JsonSerializer.SerializeToUtf8Bytes(obj,Local.Json));
        }
        else Local.Save("status.json",obj);
    }
    void HoverStart()
    {
        if(disposed || strip.Hover || panel.MenuOpen || panel.Visible && panel.Expanded || Now<blockUntil)return;
        strip.Hover=true;
        Post(Sync);
        hover.Start();
    }
    void HoverLeave()
    {
        if(!disposed && strip.Hover)hover.Start();
    }
    internal static bool InHoverGap(Rectangle target,Rectangle popup,Point p)
    {
        if(target.IsEmpty || popup.IsEmpty)return false;
        if((p.Y>=popup.Bottom && p.Y<target.Top) || (p.Y>=target.Bottom && p.Y<popup.Top))
            return p.X>=Math.Min(target.Left,popup.Left) && p.X<Math.Max(target.Right,popup.Right);
        // A shifted list can end short of the taskbar item. Allow crossing that small
        // horizontal gap toward the list too, without extending the opposite side.
        if(p.Y<target.Top || p.Y>=target.Bottom)return false;
        return (p.X>=popup.Right && p.X<target.Left) || (p.X>=target.Right && p.X<popup.Left);
    }
    void HoverTick(Point pt)
    {
        // One short check after enter/leave. Only the unowned gap needs repeat checks.
        hover.Stop();
        if(disposed || !strip.Hover)return;
        if(panel.MenuOpen || panel.Visible && panel.Expanded || Now<blockUntil){EndHover();return;}
        if(strip.Hit(pt) && rotation.Current is {} device)
        {
            if(!panel.Visible || panel.Selected!=device.Id)
            {
                activeId=device.Id;
                panel.Open(strip.Bounds,device.Id,false,Scale());
                panel.Update();
                RefreshNow();
            }
            return;
        }
        if(panel.Visible && panel.Bounds.Contains(pt))return;
        if(!panel.Visible || !InHoverGap(strip.Bounds,panel.Bounds,pt))
        {
            EndHover();
            return;
        }
        hover.Start();
    }
    void EndHover()
    {
        hover.Stop();strip.Hover=false;
        rotation.Restart(Now);
        if(panel.Visible && !panel.Expanded && !panel.MenuOpen)panel.Hide();
        if(!disposed)Sync();
    }
    float Scale()=>strip.Handle!=0?Math.Max(1,GetDpiForWindow(strip.Handle)/96f):dispatcher.DeviceDpi/96f;
    void ScrollStrip(int steps)
    {
        if(disposed || !strip.Visible || panel.MenuOpen || !rotation.Step(steps,Now))return;
        // Do not reopen the hover list or refresh devices when only the icon changes.
        if(panel.Visible && !panel.Expanded)activeId=panel.Selected=rotation.Current!.Id;
        Sync();
    }
    void Clicked(bool right)
    {
        var r=rotation.Current;
        activeId=r?.Id;
        if(right){OpenMenu(-1);return;}
        OpenFull(r?.Id);
    }
    void OpenFull(string? id,bool byTray=false)
    {
        if(menu?.Visible==true)menu.Close();
        if(panel.Visible && panel.Expanded && panel.Selected==id && !byTray){panel.Hide();blockUntil=Now+300;return;}
        bool opening=!panel.Visible;
        EndHover();
        if(id==null || !readings.ContainsKey(id))id=rows.FirstOrDefault(r=>r.Fresh)?.Id??rows.FirstOrDefault()?.Id;
        activeId=id;
        var target=!byTray && strip.Visible ? strip.Bounds : new Rectangle(Cursor.Position,new Size(1,1));
        panel.Open(target,id,true,Scale());
        if(opening)RefreshNow();
        SetForegroundWindow(panel.Handle);
        SaveStatus(true);
    }
    void Change(Action mutation)
    {
        mutation();Local.Save("settings.json",prefs);Publish();
    }
    static MenuCommand Item(string name,Action? action=null,bool check=false,string glyph="",string? value=null,bool toggle=false)
    {
        var item=new MenuCommand(name,glyph,value,toggle){Checked=check};
        if(value!=null)item.AccessibleName=name+" "+value;
        if(action!=null)item.Click+=(_,_)=>action();
        return item;
    }
    ToolStripMenuItem Thresholds(Reading? r)
    {
        int current=r==null ? prefs.Threshold:prefs.Thresholds.GetValueOrDefault(r.Id,-1);
        var sub=Item(r==null?"低电量提醒":"单独设置提醒",glyph:"\uEA8F",
            value:current<0?"跟随全局":current==0?"关闭":$"{current}%");
        if(r!=null)sub.DropDownItems.Add(Item("跟随全局",()=>Change(()=>prefs.Thresholds.Remove(r.Id)),current==-1));
        foreach(int n in new[]{0,5,10,15,20,25,30})
            sub.DropDownItems.Add(Item(n==0?"关闭":$"{n}%",()=>Change(()=>{
                if(r==null)prefs.Threshold=n;else prefs.Thresholds[r.Id]=n;
            }),current==n));
        return sub;
    }
    ToolStripMenuItem DeviceMenu(Reading r)
    {
        var sub=Item(prefs.Name(r));
        sub.Device=r;
        sub.Low=prefs.IsLow(r);
        sub.AccessibleName=$"{prefs.Name(r)}   {r.Level}  ·  {r.State}";
        if(SystemInformation.HighContrast)sub.Text=sub.AccessibleName.Replace("&","&&");
        bool receiver=r.Id==DjiMic.RxId;
        sub.DropDownItems.Add(Item(receiver?"查看接收器状态":"查看历史",()=>Post(()=>OpenFull(r.Id)),glyph:"\uE81C"));
        if(r.Link==Link.DriverMissing)sub.DropDownItems.Add(Item("启用电量读取…",()=>Post(EnableMic),glyph:"\uEBA8"));
        if(r.Id==Radio.KeyboardId)
            sub.DropDownItems.Add(Item("仅空闲时查询键盘电量",()=>Change(()=>{
                prefs.QueryKeyboardWhenIdle=!prefs.QueryKeyboardWhenIdle;
                UpdateKeyboard(keyboardPresent);
            }),IdleKeyboard,"\uE708",toggle:true));
        sub.DropDownItems.Add(Item("在任务栏显示",()=>Change(()=>{
            if(!prefs.Hidden.Add(r.Id))prefs.Hidden.Remove(r.Id);
        }),!prefs.Hidden.Contains(r.Id),"\uE7F4",toggle:true));
        if(!receiver)sub.DropDownItems.Add(Thresholds(r));
        sub.DropDownItems.Add(new ToolStripSeparator());
        sub.DropDownItems.Add(Item("重命名…",()=>Post(()=>{
            string s=Microsoft.VisualBasic.Interaction.InputBox("请输入设备名称。","Wick · 重命名",prefs.Name(r)).Trim();
            if(s.Length>0) Change(()=>prefs.Names[r.Id]=s[..Math.Min(34,s.Length)]);
        }),glyph:"\uE70F"));
        if(prefs.Names.ContainsKey(r.Id))sub.DropDownItems.Add(Item("恢复默认名称",()=>Change(()=>prefs.Names.Remove(r.Id)),glyph:"\uE7A7"));
        return sub;
    }
    const string Startup=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string StartupName="Wick Peripherals";
    static bool Autostart()
    {
        using var key=Registry.CurrentUser.OpenSubKey(Startup);
        return key?.GetValue(StartupName) as string == $"\"{Environment.ProcessPath}\"";
    }
    static void ToggleStartup()
    {
        try
        {
            using var key=Registry.CurrentUser.CreateSubKey(Startup);
            if(Autostart())key.DeleteValue(StartupName,false);
            else key.SetValue(StartupName,$"\"{Environment.ProcessPath}\"");
        }
        catch(Exception e){MessageBox.Show(e.Message,"Wick · 无法更改自启设置");}
    }
    void RefreshFromMenu(string? deviceId)
    {
        if(disposed)return;
        blockUntil=0;
        nextView=Now+10000;
        if(!panel.Visible && strip.Visible && rotation.Current is {} current)
        {
            activeId=current.Id;
            panel.Open(strip.Bounds,current.Id,false,Scale());
        }
        if(panel.Visible && !panel.Expanded)
        {
            strip.Hover=true;
            Sync();
        }
        if(deviceId!=null)
        {
            if(readings.TryGetValue(deviceId,out var row))RefreshDevice(row);
            return;
        }
        // A deliberate whole-list refresh includes manual devices. Start the
        // shared discovery pass once, then let each device finish independently.
        var targets=rows.ToArray();
        if(targets.Length==0){RefreshNow();return;}
        if(targets.Any(r=>!refreshes.Locked(r.Id,Now)))Schedule();
        foreach(var row in targets)
        {
            if(row.Id==Radio.KeyboardId && !keyboardPresent)continue;
            RefreshDevice(row);
        }
    }
    void OpenMenu(int device)
    {
        if(disposed || panel.MenuOpen) return;
        var m=new ContextMenuStrip {ShowImageMargin=false,ShowCheckMargin=true};
        PrepareMenu(m,device);
        m.Show(Cursor.Position);
        SetForegroundWindow(m.Handle);
    }
    void PrepareMenu(ContextMenuStrip m,int device)
    {
        // A device can move while the menu is open. Bind by ID, not by position.
        string? deviceId=device>=0 && device<rows.Count?rows[device].Id:null;
        bool refreshRequested=false;
        panel.MenuOpen=true;
        EndHover();
        menu?.Dispose();
        menu=m;
        m.Items.Add(Item("Wick · 所有设备",()=>Post(()=>OpenFull(activeId)),glyph:"\uE8A9"));
        m.Items.Add(Item("立即刷新",()=>refreshRequested=true,glyph:"\uE72C",
            value:deviceId!=null?prefs.Name(rows[device]):null));
        m.Items.Add(new ToolStripSeparator());
        foreach(var d in rows.OrderByDescending(x=>rows.IndexOf(x)==device))m.Items.Add(DeviceMenu(d));
        if(rows.Count>0)m.Items.Add(new ToolStripSeparator());
        var refresh=Item("鼠标刷新间隔",glyph:"\uE917",value:prefs.IntervalSeconds%60==0?
            $"{prefs.IntervalSeconds/60} 分钟":$"{prefs.IntervalSeconds} 秒");
        foreach(int sec in new[]{15,30,60,120,300})
            refresh.DropDownItems.Add(Item(sec>=60?$"{sec/60} 分钟":$"{sec} 秒",()=>Change(()=>{prefs.IntervalSeconds=sec;nextMouse=0;}),prefs.IntervalSeconds==sec));
        m.Items.Add(refresh);m.Items.Add(Thresholds(null));
        var rotate=Item("任务栏轮播间隔",glyph:"\uE8EE",value:$"{prefs.RotationSeconds} 秒");
        foreach(int seconds in new[]{3,5,10,15,30})
            rotate.DropDownItems.Add(Item($"{seconds} 秒",()=>Change(()=>prefs.RotationSeconds=seconds),prefs.RotationSeconds==seconds));
        m.Items.Add(rotate);
        m.Items.Add(Item("仅使用托盘图标",()=>Change(()=>prefs.TrayOnly=!prefs.TrayOnly),prefs.TrayOnly,"\uE7F4",toggle:true));
        m.Items.Add(Item("登录时启动",ToggleStartup,Autostart(),"\uE7E8",toggle:true));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Item("退出 Wick",()=>Post(ExitThread),glyph:"\uE8BB"));
        FluentMenu.Apply(m,ink.Dark,Scale());
        m.Closed+=(_,_)=>{
            panel.MenuOpen=false;
            // ToolStrip may close before its item's Click event. Dispatch once
            // both have returned, without hiding the list or waiting for I/O.
            Post(()=>{
                if(disposed || menu!=m || panel.MenuOpen)return;
                if(refreshRequested){RefreshFromMenu(deviceId);return;}
                blockUntil=Now+300;
                if(panel.Visible && !panel.Expanded)panel.Hide();
            });
        };
    }
    protected override void ExitThreadCore()
    {
        if(!disposed)
        {
            disposed=true;
            stop.Cancel();
            if(!smoke && records.Count>0)Local.Save("history.json",records);
            pulse.Dispose();hover.Dispose();requestOpen.Dispose();requestExit.Dispose();
            tray.Visible=false;
            tray.Dispose();menu?.Dispose();panel.Dispose();strip.Dispose();trayIcon?.Dispose();dispatcher.Dispose();
        }
        base.ExitThreadCore();
    }
}
