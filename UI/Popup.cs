using System.Runtime.InteropServices;

namespace Wick;

sealed partial class Popup : Form
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint wnd,int key,ref int value,int bytes);
    public required Action<string> Details;
    public required Action UpdateNow;
    public required Action<Reading> RefreshDevice;
    public required RowRefresh Refreshes;
    public required Action EnableMic;
    public required Action<int> Options;
    public event Action? DevicesChanged;
    public event Action<bool>? SleepChanged;
    public required Preferences Prefs;
    public required Ink Palette;
    public Dictionary<string,Track> Records=[];
    public List<Reading> Rows=[];
    public bool Expanded, Busy;
    public string? Selected;
    public long Opened;
    public bool MenuOpen;
    int hovered=-1,historySlot=-1,offset,capacity=PanelArt.DetailRows;
    (MouseButtons Button,int Zone,string? Id)? pressed;
    readonly System.Windows.Forms.Timer animation=new(){Interval=30};
    readonly Dictionary<int,float> angles=[];
    DateTimeOffset ageAt;
    bool week;
    Rectangle anchor,cover;
    internal int HoverOpens {get; private set;}
    internal int HoverShifts {get; private set;}
    float zoom=1,requestedScale=1;
    public Reading? Current=>Rows.FirstOrDefault(x=>x.Id==Selected)??Rows.FirstOrDefault();
    protected override bool ShowWithoutActivation=>!Expanded;
    protected override CreateParams CreateParams
    {
        get {var cp=base.CreateParams;cp.ExStyle|=0x80;return cp;}
    }
    public Popup()
    {
        Text="Wick · 无线设备电量";
        FormBorderStyle=FormBorderStyle.None;
        DoubleBuffered=true;
        AutoScaleMode=AutoScaleMode.None;
        ShowInTaskbar=false;
        TopMost=true;
        StartPosition=FormStartPosition.Manual;
        KeyPreview=true;
        animation.Tick+=(_,_)=>{
            if(angles.Count==1)
            {
                foreach(int row in angles.Keys)Invalidate(ButtonBounds(row));
                return;
            }
            // Separate paints keep concurrent spinners from invalidating the
            // entire list and history chart. OnPaint rebuilds the angle map.
            foreach(int row in angles.Keys.ToArray())
            {
                Invalidate(ButtonBounds(row));
                Update();
            }
        };
        VisibleChanged+=(_,_)=>{
            if(!Visible){animation.Stop();angles.Clear();}
        };
        KeyDown+=(_,e)=>{
            if(e.KeyCode==Keys.Escape)Hide();
            if(e.KeyCode==Keys.F5)UpdateNow?.Invoke();
            if(e.KeyCode is Keys.Down or Keys.Up && Rows.Count>0)
            {
                int next=Math.Clamp(Rows.FindIndex(x=>x.Id==Selected)+(e.KeyCode==Keys.Down?1:-1),0,Rows.Count-1);
                Selected=Rows[next].Id; Reveal();Invalidate();
            }
        };
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing)
        {
            animation.Dispose();
            panelBuffer?.Dispose();
            buttonBuffer?.Dispose();
        }
        base.Dispose(disposing);
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int style=2;
        DwmSetWindowAttribute(Handle,33,ref style,4);
        UpdateBackdrop();
    }
    void Reveal()
    {
        var i=Rows.FindIndex(d=>d.Id==Selected);
        offset=Math.Clamp(i-capacity/2,0,Math.Max(0,Rows.Count-capacity));
    }
    public void Open(Rectangle target,string? id,bool expanded,float scale)
    {
        anchor=target; Selected=id; Expanded=expanded;
        cover=Rectangle.Empty;
        Opened=Environment.TickCount64;
        requestedScale=scale; hovered=historySlot=-1; pressed=null; week=false; offset=0;
        Place();
        if(expanded)Reveal();
        if(!Visible)Show();
        if(expanded) { Activate(); BringToFront(); }
        else
        {
            HoverOpens++;
            PopupPlacement.Raise(Handle);
            AvoidOverlap();
        }
        Invalidate();
    }
    internal void AvoidOverlap()
    {
        // Keep the chosen position for this hover, including subsequent battery updates.
        if(!Visible || Expanded || MenuOpen || !cover.IsEmpty)return;
        var obstacle=PopupPlacement.Cover(Handle,Bounds);
        if(obstacle.IsEmpty)return;
        cover=obstacle;
        var previous=Bounds;
        Place();
        if(Bounds!=previous)HoverShifts++;
        else cover=Rectangle.Empty;
    }
    public void Place()
    {
        var work=Screen.FromRectangle(anchor).WorkingArea;
        zoom=Math.Min(requestedScale,(work.Width-24f)/PanelArt.Width);
        capacity=PanelArt.Capacity(Expanded,work.Height-32,zoom);
        offset=Math.Min(offset,Math.Max(0,Rows.Count-capacity));
        int h=PanelArt.Height(Expanded,Rows.Count,capacity);
        zoom=Math.Min(zoom,(work.Height-32f)/h);
        int width=(int)Math.Ceiling(PanelArt.Width*zoom),height=(int)Math.Ceiling(h*zoom);
        int gap=(int)(8*zoom);
        int x=Math.Clamp(anchor.Left+anchor.Width/2-width/2,work.Left+6,work.Right-width-6);
        int y=anchor.Top-height-gap;
        if (y<work.Top) y=anchor.Bottom+gap;
        y=Math.Clamp(y,work.Top+6,work.Bottom-height-6);
        Bounds=PopupPlacement.Avoid(new(x,y,width,height),Rectangle.Inflate(work,-6,-6),cover,gap);
    }
    public void Reselect(int index)
    {
        if(index>=0 && index<Rows.Count) {Selected=Rows[index].Id;Invalidate();}
    }
    internal void FollowStrip(string id)
    {
        int index=Rows.FindIndex(r=>r.Id==id);
        if(index<0)return;
        Selected=id;
        hovered=historySlot=-1;
        pressed=null;
        if(index<offset || index>=offset+capacity)Reveal();
        Invalidate();
    }
    Rectangle ButtonBounds(int row)
    {
        var area=PanelArt.RefreshArea(Expanded,row);
        return Rectangle.FromLTRB((int)(area.Left*zoom),(int)(area.Top*zoom),
            (int)Math.Ceiling(area.Right*zoom),(int)Math.Ceiling(area.Bottom*zoom));
    }
    internal bool Animating=>animation.Enabled;
    internal void RefreshAges(DateTimeOffset now)
    {
        // Check only visible timestamps. Animation-only paints never reset ageAt.
        bool Changed(Reading item)=>item.Percent!=null && item.Age(now)!=item.Age(ageAt);
        if(Expanded && Current is {} selected && Changed(selected)){Invalidate();return;}
        for(int i=offset;i<Math.Min(offset+capacity,Rows.Count);i++)
            if(Changed(Rows[i])){Invalidate();return;}
    }
    internal void RedrawButton(string id)
    {
        if(!Visible)return;
        int row=Rows.FindIndex(d=>d.Id==id)-offset;
        if(row>=0 && row<capacity)Invalidate(ButtonBounds(row));
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        long now=Environment.TickCount64;
        angles.Clear();
        int buttonOnly=-1;
        for(int i=0;i<capacity && offset+i<Rows.Count;i++)
        {
            if(Refreshes.Angle(Rows[offset+i].Id,now,Opened) is float angle)angles.Add(i,angle);
            if(e.ClipRectangle==ButtonBounds(i))buttonOnly=i;
        }
        animation.Enabled=Visible && angles.Count>0;
        if(buttonOnly<0)ageAt=DateTimeOffset.Now;
        if(!acrylic || !PaintGlass(e,buttonOnly))DrawPanel(e.Graphics,buttonOnly,false);
        base.OnPaint(e);
    }
    internal int Zone(Point p)
    {
        int x=(int)(p.X/zoom),y=(int)(p.Y/zoom);
        if(!Expanded && y is >=10 and <=43 && x is >=301 and <=332)return 2;
        if(Expanded)
        {
            if(y is >=8 and <40 && x is >=273 and <335)return x>=305?3:2;
            if(Current?.Link==Link.DriverMissing && x is >=187 and <=317 && y is >=167 and <=205)return 7;
            if(Current is {} current && current.Id!=Devices.DjiMic.RxId)
            {
                if(PanelArt.DayTab.Contains(x,y))return 5;
                if(PanelArt.WeekTab.Contains(x,y))return 6;
            }
        }
        int row=PanelArt.RowAt(Expanded,y,Rows.Count,capacity,offset);
        if(row>=0 && PanelArt.RefreshArea(Expanded,row).Contains(x,y))return PanelArt.RefreshZone(row);
        return x is >=14 and <=336 && row>=0?10+row:0;
    }
    int RowIndex(int z)=>z<=-2?offset+(-2-z):z>=10?offset+z-10:-1;
    Reading? RefreshTarget(int z)=>z<=-2?Rows.ElementAtOrDefault(RowIndex(z)):null;
    protected override void WndProc(ref Message m)
    {
        if(m.Msg==0x219 && m.WParam==7)DevicesChanged?.Invoke(); // WM_DEVICECHANGE, DBT_DEVNODES_CHANGED
        if(m.Msg==0x218) // WM_POWERBROADCAST
        {
            const int suspend=4,resumeCritical=6,resumeUser=7,resumeAutomatic=18;
            if(m.WParam==suspend)SleepChanged?.Invoke(true);
            else if(m.WParam is resumeCritical or resumeUser or resumeAutomatic)SleepChanged?.Invoke(false);
        }
        // The smoke test drives OnMouseDown/Up directly. Isolate that sequence
        // from desktop mouse messages, as for the test taskbar strip.
        if(ExerciseOnly && m.Msg is >=0x200 and <=0x20e)return;
        // Allow a refresh in the compact list without taking keyboard focus.
        if(m.Msg==0x21 && !Expanded && Zone(PointToClient(Cursor.Position))<=-2)
        {
            m.Result=3; // WM_MOUSEACTIVATE / MA_NOACTIVATE
            return;
        }
        base.WndProc(ref m);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int z=Zone(e.Location);
        Cursor=z>0 || z<=-2?Cursors.Hand:Cursors.Default;
        int bar=Expanded && z==0 && Current?.Id!=Devices.DjiMic.RxId ?
            HistoryChart.Hit(e.X/zoom,e.Y/zoom,week):-1;
        if(hovered!=z || historySlot!=bar){hovered=z;historySlot=bar;Invalidate();}
    }
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hovered=historySlot=-1;Invalidate();}
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        offset=Math.Clamp(offset-Math.Sign(e.Delta),0,Math.Max(0,Rows.Count-capacity)); Invalidate();
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int z=Zone(e.Location);
        pressed=(e.Button,z,Rows.ElementAtOrDefault(RowIndex(z))?.Id);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        int z=Zone(e.Location);
        // Do not target a different device if rows move between press and release.
        var down=pressed;
        pressed=null;
        if(down!=(e.Button,z,Rows.ElementAtOrDefault(RowIndex(z))?.Id))return;
        if(e.Button==MouseButtons.Right){Options(RowIndex(z));return;}
        if(e.Button!=MouseButtons.Left)return;
        ActivateZone(z);
    }
    internal void ActivateZone(int z)
    {
        switch(z)
        {
            case <=-2:
                if(RefreshTarget(z) is {} device)RefreshDevice(device);
                break;
            case 2:Options(-1);break;
            case 3:Hide();break;
            case 5:case 6:week=z==6;historySlot=-1;Invalidate();break;
            case 7:EnableMic();break;
            case >=10:
                int index=RowIndex(z);
                if(index>=Rows.Count)break;
                if(Expanded)Reselect(index);
                else Details(Rows[index].Id);
                break;
        }
    }
    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if(Expanded && !MenuOpen && Environment.TickCount64-Opened>160)Hide();
    }
}
