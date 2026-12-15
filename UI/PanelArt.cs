using System.Drawing.Drawing2D;
using static Wick.Ink;
using Wick.Devices;

namespace Wick;

// The exact same renderer is used by the popup and by the offline visual checks.
sealed class PanelArt(Ink ink, Preferences prefs,IReadOnlyDictionary<int,float>? angles=null)
{
    public const int Width=350, RowHeight=52;
    public const int HoverTop=52, HoverRow=58, HoverPadding=10, DetailTop=276, DetailRows=4;
    internal static readonly Rectangle DayTab=new(218,101,61,31),WeekTab=new(279,101,52,31);
    // Negative zones below -1 are the refresh buttons, indexed by visible row.
    public static int RefreshZone(int row)=>-2-row;
    public static Rectangle RefreshArea(bool expanded,int row)
    {
        int step=expanded?RowHeight:HoverRow;
        int mid=(expanded?DetailTop:HoverTop)+row*step+(step-5)/2;
        return new(226,mid-15,30,30);
    }

    public static int Capacity(bool expanded,int availableHeight,float scale)=>expanded?DetailRows:
        Math.Max(1,(int)Math.Floor((availableHeight/scale-HoverTop-HoverPadding)/HoverRow));
    public static int Height(bool expanded,int rows,int capacity=int.MaxValue)=>expanded?
        DetailTop+Math.Clamp(rows,1,DetailRows)*RowHeight+10:
        HoverTop+Math.Clamp(rows,1,capacity)*HoverRow+HoverPadding;
    public static int RowAt(bool expanded,int y,int count,int capacity,int offset)
    {
        int top=expanded?DetailTop:HoverTop,step=expanded?RowHeight:HoverRow;
        if(y<top || (y-top)%step>=step-5)return -1;
        int row=(y-top)/step;
        return row<capacity && row+offset<count?row:-1;
    }

    public void Paint(Graphics g,Reading? r,Track? record,IReadOnlyList<Reading> rows,bool expanded,
        bool week,int offset,int hover,DateTimeOffset now,bool busy,int capacity=int.MaxValue,int buttonOnly=-1,bool acrylic=false,
        int historySlot=-1)
    {
        g.Clear(acrylic?Color.FromArgb(ink.Dark?152:168,ink.Paper):ink.Paper);
        // Do not redraw history, text or other device rows for an animation frame.
        if(buttonOnly>=0)
        {
            DeviceRows(g,rows,expanded?r?.Id:null,offset,hover,now,capacity,expanded,buttonOnly);
            return;
        }
        var text=ink.Text;
        var sub=ink.Muted;
        if(!expanded)
        {
            Label(g,"设备电量",text,15,20,11,86,30,true);
            string count=rows.Count>capacity?$"{offset+1}–{offset+capacity} / {rows.Count}  ·  滚轮切换":$"{rows.Count} 台";
            Label(g,count,sub,11.5f,96,12,201,29);
            Btn(g,hover,2,"More",301,sub,12);
            DeviceRows(g,rows,null,offset,hover,now,capacity,false);
            return;
        }
        Color accent = r==null ? ink.Accent : ink.Status(r,prefs);
        if (r!=null)
        {
            StripArt.DrawDevice(g,r,text,ink.Dark,31,32,21);
            Label(g,prefs.Name(r),text,15,53,10,214,24,true);
            if(r.Id==DjiMic.RxId)Receiver(g,r,accent,hover);
            else
            {
                Summary(g,r,record,now);
                Label(g,"电量历史",text,13,20,101,150,30,true);
                Tab(g,DayTab,"24 小时",!week,hover==5);
                Tab(g,WeekTab,"7 天",week,hover==6);
                HistoryChart.Paint(g,ink,r,record?.Samples??[],week,now,historySlot);
            }
        }
        else
        {
            Label(g,"Wick",text,19,20,13,120,32,true,numeric:true);
            Label(g,"等待无线设备",text,18,24,91,302,35,true,StringAlignment.Center);
            Label(g,"移动鼠标、唤醒键盘，或连接蓝牙耳机。",sub,12,15,136,320,26,align:StringAlignment.Center);
            Label(g,busy?"正在读取电量…":"设备连接后会自动更新",sub,12,20,167,310,24,align:StringAlignment.Center);
        }
        Btn(g,hover,2,"More",273,text,9);
        Btn(g,hover,3,"Close",305,text,9);
        Line(g,Color.FromArgb(32,text),0,239,Width,239,0.75f);
        Label(g,"所有设备",text,13,20,244,140,30,true);
        Label(g,rows.Count>4?$"{offset+1}–{offset+4} / {rows.Count}   滚轮切换":$"{rows.Count} 台",sub,11.5f,155,244,175,30,align:StringAlignment.Far);
        DeviceRows(g,rows,r?.Id,offset,hover,now,DetailRows,true);
    }
    void Summary(Graphics g,Reading r,Track? record,DateTimeOffset now)
    {
        string connection=r.Via+"  ·  "+r.State;
        if(r.Percent!=null)connection+="  ·  "+r.Age(now);
        Label(g,connection,ink.Muted,11.5f,53,34,281,20);

        LevelDial(g,r);
        var eta=record?.Estimate(r);
        string detail=r.Link==Link.Offline?"连接后更新"
            : !r.Fresh? (r.ShowBolt?"上次充电中":r.Percent!=null?"上次记录":"等待设备响应")
            : r.Gauge.HasValue? (r.NoiseCancelling==true?"七档估算  ·  降噪已开":"七档估算  ·  降噪已关")
            : eta!=null? (r.Charging==true?"约需 ":"约剩 ")+Duration(eta.Value)
            : r.Millivolts is int mv ? $"{mv/1000f:0.00} V" : "";
        Label(g,detail,ink.Muted,12,162,62,168,27,align:StringAlignment.Far);
    }
    void LevelDial(Graphics g,Reading r)
    {
        if(r.DisplayPercent is not int percent)
        {
            Label(g,"—",ink.Muted,23,20,55,90,38,numeric:true);
            return;
        }
        Color primary=r.Fresh?ink.Text:ink.Muted;
        Color accent=!r.Fresh || prefs.IsLow(r)?ink.Status(r,prefs):ink.Accent;
        var ring=new RectangleF(21.5f,64.5f,21,21);
        using var track=new Pen(Color.FromArgb(40,ink.Text),2.7f);
        using var arc=new Pen(accent,2.7f){StartCap=LineCap.Round,EndCap=LineCap.Round};
        g.DrawEllipse(track,ring);
        if(percent>=100)g.DrawEllipse(arc,ring);
        else if(percent>0)g.DrawArc(arc,ring,-90,percent*3.6f);
        if(r.ShowBolt)Glyph(g,"Bolt",accent,25.5f,68.5f,13);

        float x=53;
        if(r.Gauge.HasValue)
        {
            Label(g,"≈",ink.Muted,17,x,59,19,30,numeric:true);
            x+=16;
        }
        string digits=percent.ToString();
        using var font=new Font("Segoe UI Semibold",25,GraphicsUnit.Pixel);
        float width=g.MeasureString(digits,font,120,StringFormat.GenericTypographic).Width;
        Label(g,digits,primary,25,x,55,84,38,true,numeric:true);
        Label(g,"%",ink.Muted,15,x+width+2,63,25,28,numeric:true);
    }
    void Tab(Graphics g,Rectangle rect,string caption,bool active,bool hot)
    {
        if(hot)Box(g,Color.FromArgb(16,ink.Text),rect.X,rect.Y,rect.Width,rect.Height,4);
        Label(g,caption,active?ink.Text:ink.Muted,12,rect.X,rect.Y,rect.Width,rect.Height-3,
            align:StringAlignment.Center);
        if(active)Box(g,ink.Accent,rect.X+rect.Width/2f-8,rect.Bottom-3,16,2.5f,1.25f);
    }
    void DeviceRows(Graphics g,IReadOnlyList<Reading> rows,string? selected,int offset,int hover,
        DateTimeOffset now,int capacity,bool expanded,int buttonOnly=-1)
    {
        int top=expanded?DetailTop:HoverTop,step=expanded?RowHeight:HoverRow;
        if(rows.Count==0)Label(g,"尚未发现受支持的设备",ink.Muted,12,22,top,304,step-5,align:StringAlignment.Center);
        for(int i=Math.Max(0,buttonOnly);i<capacity && offset+i<rows.Count;i++)
        {
            var dev=rows[offset+i];
            int y=top+i*step,mid=y+(step-5)/2;
            var color=dev.Fresh && !prefs.IsLow(dev) && dev.Charging!=true?ink.Text:ink.Status(dev,prefs);
            bool onButton=hover==RefreshZone(i);
            bool hot=hover==10+i || onButton;
            if(hot || dev.Id==selected)
            {
                Box(g,Color.FromArgb(dev.Id==selected?(hot?30:20):15,ink.Text),10,y,330,step-5,5);
                if(dev.Id==selected)Box(g,ink.Accent,10,mid-9,3,18,1.5f);
            }
            var button=RefreshArea(expanded,i);
            if(onButton)Box(g,Color.FromArgb(30,ink.Accent),button.X,button.Y,30,30,8);
            Glyph(g,"Refresh",ink.Muted,button.X+6,button.Y+6,18,angles?.GetValueOrDefault(i)??0);
            if(buttonOnly>=0)return;
            StripArt.DrawDevice(g,dev,dev.Fresh?ink.Text:ink.Muted,ink.Dark,36.5f,mid);
            Label(g,prefs.Name(dev),ink.Text,13,57,mid-20,167,22);
            string state=dev.State+(dev.Percent!=null?" · "+dev.Age(now):"");
            Label(g,state,ink.Muted,11,57,mid,167,19);
            bool bar=!expanded && dev.Fresh;
            int center=bar?mid-5:mid;
            if(dev.ShowBolt)Glyph(g,"Bolt",color,256,center-7,14);
            Label(g,dev.Level,color,dev.Gauge.HasValue?13:14,260,center-17,63,34,false,StringAlignment.Far,true);
            if(bar)
            {
                Box(g,Color.FromArgb(32,ink.Text),263,mid+11,60,3,1.5f);
                if(dev.Percent is >0)Box(g,prefs.IsLow(dev)?color:ink.Accent,263,mid+11,0.6f*dev.Percent.Value,3,1.5f);
            }
        }
    }
    void Receiver(Graphics g,Reading r,Color accent,int hover)
    {
        Label(g,"USB 接收器  ·  已接入",ink.Muted,11.5f,53,33,215,20);
        Label(g,r.State,ink.Text,21,20,67,313,34,true);
        string summary=r.Link switch
        {
            Link.DriverMissing=>"Windows 未安装接口驱动（代码 28）。",
            Link.NoTransmitter=>"请打开发射器，确认它与接收器已配对。",
            Link.OtherDriver=>"电量接口正使用其他驱动，Wick 不会替换它。",
            Link.Multiple=>"请只连接一个 DJI Mic Mini 接收器。",
            Link.NoStatus=>"接收器暂未上报可识别的电量数据。",
            _=>"请关闭其他占用电量接口的程序后重试。"
        };
        Label(g,summary,ink.Muted,12,20,103,313,23);
        Box(g,ink.Tile,18,141,314,86,12);
        if(r.Link==Link.DriverMissing)
        {
            Label(g,"MI_06  ·  电量接口",accent,12,32,151,280,23,true);
            Label(g,"录音使用独立接口",ink.Muted,11.5f,32,181,156,21);
            Box(g,hover==7?ink.Selected:ink.Paper,187,167,130,38,9,ink.Edge);
            Label(g,"启用电量读取",ink.Accent,12,191,168,120,35,true,StringAlignment.Center);
        }
        else
        {
            Label(g,"发射器电量",accent,12,32,151,280,23,true);
            Label(g,"有读数时会分别显示 TX1 和 TX2。",ink.Text,12,32,177,290,19);
            Label(g,"百分比按七档电量估算。",ink.Muted,11.5f,32,197,290,18);
        }
    }
    void Btn(Graphics g,int hover,int tag,string glyph,int x,Color c,int y=18)
    {
        if(hover==tag)Box(g,ink.Edge,x,y,29,29,8);
        Glyph(g,glyph,c,x+6,y+6,17);
    }
    static string Duration(TimeSpan dt)=>dt.TotalDays>=2?$"{dt.TotalDays:0.#} 天":dt.TotalHours>=1?$"{(int)dt.TotalHours} 小时 {dt.Minutes} 分":$"{Math.Max(1,dt.Minutes)} 分钟";
}
