using System.Drawing.Imaging;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Wick;

sealed partial class Popup
{
    internal bool ExerciseOnly;
    internal bool Turning(string id)=>Animating && angles.ContainsKey(Rows.FindIndex(r=>r.Id==id)-offset);

    // Test the same press/release handlers as a real click without moving the pointer.
    internal void ExerciseClick(Point at,Action? whilePressed=null,MouseButtons button=MouseButtons.Left)
    {
        var e=new MouseEventArgs(button,1,at.X,at.Y,0);
        OnMouseDown(e);
        whilePressed?.Invoke();
        OnMouseUp(e);
    }
    internal Point ButtonCenter(string id)
    {
        int row=Rows.FindIndex(r=>r.Id==id)-offset;
        if(row<0 || row>=capacity)throw new InvalidOperationException("button outside viewport");
        var bounds=ButtonBounds(row);
        return new(bounds.X+bounds.Width/2,bounds.Y+bounds.Height/2);
    }
}

sealed partial class MonitorApp
{
    // Exercise close-before-click ordering without displaying a menu on the desktop.
    sealed class SmokeContextMenu : ContextMenuStrip
    {
        public void SelectRefresh()
        {
            OnClosed(new(ToolStripDropDownCloseReason.ItemClicked));
            Items.Cast<ToolStripItem>().Single(x=>x.Text=="立即刷新").PerformClick();
        }
    }
    // Form.Show can activate a second form on the same UI thread. Use an independent
    // non-activating tool window so the test itself never takes focus from the user.
    sealed class TestFlyout(Rectangle bounds) : NativeWindow,IDisposable
    {
        [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool ShowWindow(nint window,int command);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(nint window,uint key,byte alpha,uint flags);
        public Rectangle Bounds=>bounds;
        public int Left=>bounds.Left;
        public void Show()
        {
            CreateHandle(new CreateParams {
                Style=unchecked((int)0x80000000), // WS_POPUP
                ExStyle=0x08000000|0x80000|0x80|0x8, // NOACTIVATE, LAYERED, TOOLWINDOW, TOPMOST
                X=bounds.X,Y=bounds.Y,Width=bounds.Width,Height=bounds.Height
            });
            if(!SetLayeredWindowAttributes(Handle,0,5,2))throw new InvalidOperationException("flyout setup failed");
            ShowWindow(Handle,4); // SW_SHOWNOACTIVATE
        }
        public void Dispose(){if(Handle!=0)DestroyHandle();}
    }
    void CheckPopupOrder(List<string> notes)
    {
        var original=panel.Bounds;
        var focus=TestFlyout.GetForegroundWindow();
        float scale=original.Width/525f;
        int Px(int n)=>(int)Math.Round(n*scale);
        using var flyout=new TestFlyout(new Rectangle(original.Left+Px(234),original.Bottom-Px(610),Px(540),Px(604)));
        flyout.Show();
        PopupPlacement.Raise(flyout.Handle);
        var obstacle=PopupPlacement.Cover(panel.Handle,panel.Bounds);
        if(obstacle.IsEmpty)throw new InvalidOperationException("missing test obstruction");
        notes.Add($"test flyout covers list={obstacle==flyout.Bounds}, setup focus unchanged={TestFlyout.GetForegroundWindow()==focus}");
        PopupPlacement.Raise(panel.Handle);
        var remaining=PopupPlacement.Cover(panel.Handle,panel.Bounds);
        var currentFocus=TestFlyout.GetForegroundWindow();
        if(currentFocus!=focus)throw new InvalidOperationException(
            $"focus changed during test: Wick={currentFocus==panel.Handle}, test flyout={currentFocus==flyout.Handle}");
        if(!remaining.IsEmpty)throw new InvalidOperationException($"hover covered after raise: test flyout={remaining==flyout.Bounds}");
        notes.Add("raised above another topmost window without changing focus");
        // Simulate a shell surface remaining in front after the raise.
        PopupPlacement.Raise(flyout.Handle);
        panel.AvoidOverlap();
        var adjusted=panel.Bounds;
        panel.Place();
        if(adjusted.IntersectsWith(flyout.Bounds) || !Screen.FromRectangle(original).WorkingArea.Contains(adjusted) ||
           panel.Bounds!=adjusted || !PopupPlacement.Cover(panel.Handle,adjusted).IsEmpty || TestFlyout.GetForegroundWindow()!=focus)
            throw new InvalidOperationException("popup placement failed");
        notes.Add($"covered list {original} moved to {adjusted}, obstacle {flyout.Bounds}, separation={flyout.Left-adjusted.Right}");
    }

    // In-process hit test through the normal hover timer. Does not move the Windows pointer.
    Point? testPoint;
    async void ExercisePopup()
    {
        var notes=new List<string>();
        var radio=new System.Collections.Concurrent.ConcurrentQueue<string>();
        Devices.Radio.Trace=radio.Enqueue;
        var clock=new Stopwatch();
        double firstPaint=-1,hidden=-1;
        int partialPaints=0;
        void Painted(object? sender,PaintEventArgs e)
        {
            if(clock.IsRunning && !panel.Expanded && firstPaint<0)firstPaint=clock.Elapsed.TotalMilliseconds;
            if(e.ClipRectangle.Width<panel.Width/6 && e.ClipRectangle.Height<panel.Width/6)partialPaints++;
        }
        void VisibilityChanged(object? sender,EventArgs e)
        {
            if(clock.IsRunning && !panel.Visible && hidden<0)hidden=clock.Elapsed.TotalMilliseconds;
        }
        panel.Paint+=Painted;
        panel.VisibleChanged+=VisibilityChanged;
        int[] ButtonPixels(Point center,float scale)
        {
            using Bitmap bitmap=new(panel.Width,panel.Height);
            panel.DrawToBitmap(bitmap,panel.ClientRectangle);
            int half=(int)(14*scale);
            int[] pixels=new int[4*half*half];
            int k=0;
            for(int y=center.Y-half;y<center.Y+half;y++)
                for(int x=center.X-half;x<center.X+half;x++)pixels[k++]=bitmap.GetPixel(x,y).ToArgb();
            return pixels;
        }
        async Task CheckTurn(string id,int[] original,float scale)
        {
            int start=partialPaints;
            await Task.Delay(130);
            int frames=partialPaints-start;
            if(!panel.Turning(id) || frames<1 || original.SequenceEqual(ButtonPixels(panel.ButtonCenter(id),scale)))
                throw new InvalidOperationException($"missing refresh animation, frames={frames}");
            notes.Add($"{(panel.Expanded?"detail":"compact")} arrow rotated, {frames} partial paints");
        }
        void Capture(string id)
        {
            notes.Add($"{id}  visible={panel.Visible}  selected={panel.Selected}  bounds={panel.Bounds}  dpi={panel.DeviceDpi}");
            if(!panel.Visible)return;
            using Bitmap bmp=new(panel.Width,panel.Height);
            panel.DrawToBitmap(bmp,panel.ClientRectangle);
            bmp.Save($"work/actual-{id}.png",ImageFormat.Png);
        }
        try
        {
            panel.ExerciseOnly=true;
            await Task.Delay(3100);
            if(disposed || !strip.Visible)throw new InvalidOperationException("taskbar unavailable");
            var names=new HashSet<string>();
            string? refreshed=null;
            long firstClick=0;
            var opening=strip.Bounds;
            testPoint=new Point(opening.Left+opening.Width/2,opening.Top+opening.Height/2);
            HoverStart();
            testPoint=new Point(-25000,-25000);
            HoverLeave();
            await Task.Delay(150);
            if(panel.Visible || strip.Hover || hover.Enabled || canRefreshAt!=0)
                throw new InvalidOperationException("brief pass opened a popup or refreshed devices");
            notes.Add("brief pass ignored");
            // Explorer can still be laying out notification icons after a restart.
            // Measure the anchor only after both hit testing and tray separation pass.
            for(int n=0;n<12 && !strip.ClearOfTray(out int gap);n++)
            {
                notes.Add($"waiting for taskbar layout, bounds={strip.Bounds}, tray gap={gap}px");
                await Task.Delay(100);
                Sync();
            }
            var initial=strip.Bounds;
            for(int i=0;i<3;i++)
            {
                var b=strip.Bounds;
                if(b.Right!=initial.Right || b.Top!=initial.Top || b.Height!=initial.Height || rotation.Current==null)
                    throw new InvalidOperationException("unstable taskbar anchor");
                if(!strip.ClearOfTray(out var separation))throw new InvalidOperationException(
                    $"taskbar boundary mismatch, bounds={b}, tray gap={separation}px");
                testPoint=new Point(b.Left+b.Width/2,b.Top+b.Height/2);
                if(!strip.Hit(testPoint.Value))throw new InvalidOperationException("hit target mismatch");
                long previousRefresh=canRefreshAt;
                firstPaint=-1;
                clock.Restart();
                HoverStart();
                await Task.Delay(250);
                clock.Stop();
                notes.Add($"enter to first paint: {firstPaint:F1} ms");
                if(firstPaint is <0 or >180 || hover.Enabled)throw new InvalidOperationException("slow open or idle timer still running");
                Capture("hover-"+i);
                if(!panel.Visible || panel.Expanded || panel.Selected!=rotation.Current.Id)throw new InvalidOperationException("selection failed");
                float scale=panel.Width/(float)PanelArt.Width;
                int HeaderZone(int x,int y)=>panel.Zone(new Point((int)(x*scale),(int)(y*scale)));
                if(HeaderZone(282,26)!=0 || HeaderZone(316,26)!=2)throw new InvalidOperationException("hover header targets");
                if(canRefreshAt!=previousRefresh)throw new InvalidOperationException("hover forced a device refresh");
                notes.Add($"hover #{i+1} showed existing readings without forcing a refresh");
                Point RowCenter(int n)=>new(panel.Width/2,(int)((PanelArt.HoverTop+PanelArt.HoverRow*(n+0.5f))*scale));
                int visible=Math.Min(rows.Count,(int)Math.Round((panel.Height/scale-PanelArt.HoverTop-PanelArt.HoverPadding)/PanelArt.HoverRow));
                if(visible==0 || rows.Count<=4 && visible!=rows.Count)throw new InvalidOperationException("missing hover rows");
                for(int n=0;n<visible;n++)
                {
                    if(panel.Zone(RowCenter(n))!=10+n)throw new InvalidOperationException("incorrect hover hit area");
                    if(panel.Zone(new Point((int)(241*scale),RowCenter(n).Y))!=PanelArt.RefreshZone(n))
                        throw new InvalidOperationException("missing row refresh target");
                }
                notes.Add($"hover list {visible}/{rows.Count}: "+string.Join(", ",rows.Take(visible).Select(r=>r.Id+" "+r.Level)));
                names.Add(rotation.Current.Id);
                notes.Add($"single slot {b}  right={b.Right}  tray gap={separation}px  lowOnly={rotation.LowOnly}  queue={string.Join(',',rotation.Queue)}");
                // Smoke mode suppresses all keyboard I/O, including simulated manual clicks.
                if(i==0)refreshed=rows.Take(visible).FirstOrDefault(r=>r.Id==Devices.Radio.KeyboardId)?.Id ??
                    rows.Take(visible).FirstOrDefault(r=>r.Id.StartsWith("bt-"))?.Id ??
                    rows.Take(visible).FirstOrDefault(r=>r.Id==Devices.Radio.MouseId)?.Id;
                if(i<=1 && refreshed!=null && rows.FindIndex(r=>r.Id==refreshed) is int buttonIndex &&
                    buttonIndex>=0 && buttonIndex<visible)
                {
                    Point button=panel.ButtonCenter(refreshed);
                    int before=refreshes.Seconds(refreshed,Now);
                    var selection=panel.Selected;
                    var previousReading=rows[buttonIndex];
                    var pixels=ButtonPixels(button,scale);
                    if(i==0)
                    {
                        firstClick=Now;
                        var simulated=new SmokeContextMenu();
                        PrepareMenu(simulated,buttonIndex);
                        if(!panel.Visible)throw new InvalidOperationException("menu hid device list");
                        simulated.SelectRefresh();
                        await Task.Yield();
                        if(!panel.Visible || !strip.Hover || panel.MenuOpen || !refreshes.Locked(refreshed,Now))
                            throw new InvalidOperationException("menu refresh did not resume the list");
                        notes.Add($"menu refresh dispatched after {Now-firstClick} ms, list stayed visible");
                    }
                    panel.ExerciseClick(button);
                    int after=refreshes.Seconds(refreshed,Now);
                    if(!panel.Visible || panel.Expanded || panel.Selected!=selection ||
                       (i==0 && after!=20) || (i==1 && (after>before || after==0)))
                        throw new InvalidOperationException("row cooldown or selection changed unexpectedly");
                    notes.Add($"row refresh {refreshed}, remaining {before}s -> {after}s, no navigation");
                    await CheckTurn(refreshed,pixels,scale);
                    if(i==1)
                    {
                        await Task.Delay(RowRefresh.RepeatMs);
                        if(panel.Turning(refreshed) || !pixels.SequenceEqual(ButtonPixels(panel.ButtonCenter(refreshed),scale)))
                            throw new InvalidOperationException("cached animation did not return to rest");
                        if(refreshes.ManualPending(refreshed) ||
                            (refreshed==Devices.Radio.KeyboardId && !ReferenceEquals(readings[refreshed],previousReading)))
                            throw new InvalidOperationException("cached click changed keyboard reading or started a query");
                        notes.Add("cached click rotated briefly, retained reading and original expiry");
                    }
                }
                if(i==1 && panel.HoverShifts==0)CheckPopupOrder(notes);
                if(i==2 && panel.HoverShifts==1 && panel.Bounds.Left+panel.Bounds.Width/2!=b.Left+b.Width/2)
                    throw new InvalidOperationException("next hover did not reset its alignment");
                if(i>0)
                {
                    int gapY=panel.Bottom<=b.Top?(panel.Bottom+b.Top)/2:(b.Bottom+panel.Top)/2;
                    testPoint=new Point(b.Left+b.Width/2,gapY);
                    HoverLeave();
                    await Task.Delay(260);
                    if(!panel.Visible || !hover.Enabled)throw new InvalidOperationException("lost popup in gap");
                    testPoint=panel.PointToScreen(RowCenter(0));
                    await Task.Delay(140);
                    if(!panel.Visible || hover.Enabled)throw new InvalidOperationException("failed to settle on list");
                    notes.Add("slow crossing into list preserved popup without continuous timer");
                }
                if(i==2)
                {
                    int index=visible>1 && rows[0].Id==rotation.Current.Id?1:0;
                    string id=rows[index].Id;
                    testPoint=panel.PointToScreen(RowCenter(index));
                    long timer=canRefreshAt;
                    await Task.Delay(380);
                    if(!panel.Visible || panel.Expanded)throw new InvalidOperationException("hover list did not stay open");
                    if(canRefreshAt!=timer)throw new InvalidOperationException("redundant refresh on movement");
                    await Task.Delay(11000);
                    if(!panel.Visible || canRefreshAt!=timer)throw new InvalidOperationException("held hover bypassed device intervals");
                    if(refreshed!=null && prefs.RotationSeconds<=6)
                    {
                        notes.Add($"elapsed {Now-firstClick} ms, remaining {refreshes.Seconds(refreshed,Now)} s, in progress={refreshes.ManualPending(refreshed)}");
                        if(refreshes.Locked(refreshed,Now))
                            throw new InvalidOperationException("button did not unlock after 20 seconds");
                    }
                    Capture("all");
                    notes.Add("held hover kept normal polling schedules");
                    index=rows.FindIndex(x=>x.Id==id);
                    panel.ActivateZone(panel.Zone(RowCenter(index)));
                    if(!panel.Visible || !panel.Expanded || panel.Selected!=id)throw new InvalidOperationException("row detail mismatch");
                    if(canRefreshAt!=timer || HeaderZone(255,32)!=0 || HeaderZone(287,32)!=2 || HeaderZone(319,32)!=3)
                        throw new InvalidOperationException("unexpected detail action");
                    notes.Add("opened details from hover: "+id);
                    panel.Hide();
                }
                testPoint=new Point(-25000,-25000);
                hidden=-1;
                clock.Restart();
                HoverLeave();
                await Task.Delay(200);
                clock.Stop();
                if(i<2)
                {
                    notes.Add($"leave {(i==0?"strip":"list")} to hide: {hidden:F1} ms");
                    if(hidden is <0 or >150 || strip.Hover || hover.Enabled)throw new InvalidOperationException("slow dismiss");
                }
                if(panel.Visible || panel.Animating)throw new InvalidOperationException("popup or animation timer lingered");
                if(i<2 && prefs.RotationSeconds<=6)await Task.Delay(6700);
            }
            if(names.Count<2 && rotation.Queue.Count()>1 && prefs.RotationSeconds<=6)
                throw new InvalidOperationException("rotation failed");
            testPoint=null;
            if(rotation.Current!=null)
            {
                Clicked(false);
                await Task.Delay(440);
                Capture("overview");
                if(!panel.Expanded || !panel.Visible)throw new InvalidOperationException("overview failed");
                int kb=rows.FindIndex(r=>r.Id==Devices.Radio.KeyboardId);
                if(kb>=0)
                {
                    panel.Reselect(kb);
                    await Task.Delay(220);
                    Capture("keyboard");
                }
                int mic=rows.FindIndex(r=>r.Kind==Kind.Microphone);
                if(mic>=0)
                {
                    panel.Reselect(mic);
                    await Task.Delay(240);
                    Capture("microphone");
                    if(panel.Current?.Kind!=Kind.Microphone)throw new InvalidOperationException("mic selection failed");
                }
                if(refreshed!=null && rows.FindIndex(r=>r.Id==refreshed) is int index && index>=0 && index<PanelArt.DetailRows)
                {
                    var selected=panel.Selected;
                    float scale=panel.Width/(float)PanelArt.Width;
                    Point pt=panel.ButtonCenter(refreshed);
                    if(panel.Zone(pt)!=PanelArt.RefreshZone(index))throw new InvalidOperationException("detail refresh target missing");
                    var pixels=ButtonPixels(pt,scale);
                    panel.ExerciseClick(pt);
                    panel.ExerciseClick(pt);
                    await CheckTurn(refreshed,pixels,scale);
                    await Task.Delay(RowRefresh.TurnMs);
                    if(!refreshes.ManualPending(refreshed) &&
                       (panel.Turning(refreshed) || !pixels.SequenceEqual(ButtonPixels(panel.ButtonCenter(refreshed),scale))))
                        throw new InvalidOperationException("completed refresh did not restore the arrow");
                    if(panel.Selected!=selected || !panel.Expanded || !refreshes.Locked(refreshed,Now))
                        throw new InvalidOperationException("detail refresh navigated away");
                    notes.Add("expanded list refreshed independently of selected detail");
                }
                panel.Hide();
            }
            notes.Add($"keyboard opens={Devices.Hid.KeyboardOpens}, writes={Devices.Hid.KeyboardWrites}");
            if(Devices.Hid.KeyboardOpens!=0 || Devices.Hid.KeyboardWrites!=0)
                throw new InvalidOperationException("unexpected keyboard access");
            notes.Add("PASS");
        }
        catch(Exception ex){notes.Add(ex.ToString());}
        finally
        {
            panel.Paint-=Painted;
            panel.VisibleChanged-=VisibilityChanged;
            Devices.Radio.Trace=null;
            testPoint=null;
            File.WriteAllLines("work/poll-test.log",radio);
            File.WriteAllLines("work/ui-test.log",notes);
        }
    }
}
