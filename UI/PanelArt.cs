using System.Drawing.Drawing2D;
using static Wick.Ink;
using Wick.Devices;

namespace Wick;

// The exact same renderer is used by the popup and by the offline visual checks.
sealed class PanelArt(Ink ink, Preferences prefs,IReadOnlyDictionary<int,float>? angles=null)
{
    public const int Width=350, DetailHeight=286, RowHeight=52;
    public const int HoverTop=52, HoverRow=58, HoverPadding=10, DetailTop=282, DetailRows=4;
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
        DetailHeight+Math.Clamp(rows,1,DetailRows)*RowHeight+40:
        HoverTop+Math.Clamp(rows,1,capacity)*HoverRow+HoverPadding;
    public static int RowAt(bool expanded,int y,int count,int capacity,int offset)
    {
        int top=expanded?DetailTop:HoverTop,step=expanded?RowHeight:HoverRow;
        if(y<top || (y-top)%step>=step-5)return -1;
        int row=(y-top)/step;
        return row<capacity && row+offset<count?row:-1;
    }

    public void Paint(Graphics g,Reading? r,Track? record,IReadOnlyList<Reading> rows,bool expanded,
        bool week,int offset,int hover,DateTimeOffset now,bool busy,int capacity=int.MaxValue,int buttonOnly=-1)
    {
        // Do not redraw history, text or other device rows for an animation frame.
        if(buttonOnly>=0)
        {
            DeviceRows(g,rows,expanded?r?.Id:null,offset,hover,now,capacity,expanded,buttonOnly);
            return;
        }
        var h=Height(expanded,rows.Count,capacity);
        g.Clear(ink.Paper);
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
            Box(g,Color.FromArgb(26,accent),18,17,38,38,12);
            StripArt.DrawDevice(g,r,accent,ink.Dark,37,36,20);
            Label(g,prefs.Name(r),text,15,66,13,203,25,true);
            if(r.Id==DjiMic.RxId)Receiver(g,r,accent,hover);
            else
            {
                Label(g,r.Via+"  ·  "+r.State,sub,11.5f,66,37,218,20);
                Label(g,r.Level,r.Fresh?text:sub,37,19,60,144,48,true,numeric:true);
                Label(g,r.Age(now),sub,11.5f,156,64,173,19,align:StringAlignment.Far);
                var eta=record?.Estimate(r);
                var forecast=r.Link==Link.Offline?"连接后更新"
                    : r.Gauge.HasValue? (r.NoiseCancelling==true?"降噪已开":"降噪已关") : eta!=null ? (r.Charging==true?"约需 ":"约剩 ")+Duration(eta.Value)
                    : !r.Fresh? (r.ShowBolt?"上次充电中":r.Percent!=null?"上次记录":"等待设备响应")
                    : r.Charging==true? (r.Percent==100?"已充满":"充电中") :
                      r.Millivolts is int mv ? $"{mv/1000f:0.00} V" : "正在积累续航数据";
                if (r.ShowBolt && r.Gauge==null && r.Percent!=100)
                    Glyph(g,"Bolt",accent,Math.Max(188,309-forecast.Length*12),86,15);
                Label(g,forecast,accent,12,208,83,121,20,true,StringAlignment.Far);
                if (r.DisplayPercent is int percent)
                {
                    Box(g,ink.Edge,20,115,310,7,3.5f);
                    if(percent>0) Box(g,accent,20,115,3.1f*percent,7,3.5f);
                }
                Label(g,r.Gauge.HasValue?"电量历史 · 七档估算":"电量历史",text,12,20,133,178,23,true);
                Box(g,ink.Edge,221,132,109,25,8);
                Box(g,ink.Tile,week?277:223,134,51,21,6);
                Label(g,"24 小时",week?sub:text,10.6f,222,133,52,22,!week,StringAlignment.Center);
                Label(g,"7 天",week?text:sub,11,276,133,52,22,week,StringAlignment.Center);
                Chart(g,r,record?.Samples??[],week,now,accent);
            }
        }
        else
        {
            Label(g,"Wick",text,19,20,13,120,32,true,numeric:true);
            Label(g,"等待无线设备",text,18,24,91,302,35,true,StringAlignment.Center);
            Label(g,"移动鼠标、唤醒键盘，或连接蓝牙耳机。",sub,12,15,136,320,26,align:StringAlignment.Center);
            Label(g,busy?"正在读取电量…":"设备连接后会自动更新",sub,12,20,167,310,24,align:StringAlignment.Center);
        }
        Btn(g,hover,2,"More",273,sub);
        Btn(g,hover,3,"Close",305,sub);
        Line(g,ink.Edge,18,246,332,246);
        Label(g,"所有设备",text,12,20,252,210,26,true);
        Label(g,rows.Count>4?$"{offset+1}–{offset+4} / {rows.Count}   滚轮切换":$"{rows.Count} 台",sub,11,204,252,125,26,align:StringAlignment.Far);
        DeviceRows(g,rows,r?.Id,offset,hover,now,DetailRows,true);
        Label(g,"Wick",sub,12,20,h-33,90,24,true,numeric:true);
        Label(g,r?.Id==DjiMic.RxId?"右键设备可调整显示":"右键设备可设置提醒",sub,11,134,h-32,196,22,align:StringAlignment.Far);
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
            var color=ink.Status(dev,prefs);
            bool onButton=hover==RefreshZone(i);
            Box(g,dev.Id==selected || !expanded && (hover==10+i || onButton)?ink.Selected:hover==10+i?ink.Edge:ink.Tile,
                14,y,322,step-5,10);
            var button=RefreshArea(expanded,i);
            if(onButton)Box(g,Color.FromArgb(30,ink.Accent),button.X,button.Y,30,30,8);
            Glyph(g,"Refresh",ink.Muted,button.X+6,button.Y+6,18,angles?.GetValueOrDefault(i)??0);
            if(buttonOnly>=0)return;
            StripArt.DrawDevice(g,dev,dev.Fresh?ink.Text:ink.Muted,ink.Dark,36.5f,mid);
            Label(g,prefs.Name(dev),ink.Text,expanded?12.5f:13,57,mid-20,167,22,true);
            string state=dev.State+(dev.Percent!=null?" · "+dev.Age(now):"");
            Label(g,state,ink.Muted,expanded?10.5f:11,57,mid,167,19);
            bool bar=!expanded && dev.Fresh;
            int center=bar?mid-5:mid;
            if(dev.ShowBolt)Glyph(g,"Bolt",color,256,center-7,14);
            Label(g,dev.Level,color,dev.Gauge.HasValue?15:17,260,center-17,63,34,true,StringAlignment.Far,true);
            if(bar)
            {
                Box(g,ink.Edge,263,mid+11,60,4,2);
                if(dev.Percent is >0)Box(g,color,263,mid+11,0.6f*dev.Percent.Value,4,2);
            }
        }
    }
    void Receiver(Graphics g,Reading r,Color accent,int hover)
    {
        Label(g,"USB 接收器  ·  已接入",ink.Muted,11.5f,66,37,175,20);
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
    void Chart(Graphics g,Reading r,List<Sample> samples,bool week,DateTimeOffset now,Color accent)
    {
        const float left=20, right=300, top=168, bottom=219;
        var span=TimeSpan.FromHours(week?168:24);
        for(int i=0;i<3;i++)
        {
            float y=top+i*(bottom-top)/2;
            Line(g,ink.Edge,left,y,right,y);
            Label(g,(100-i*50).ToString(),ink.Muted,10,302,y-8,28,16,align:StringAlignment.Far,numeric:true);
        }
        for(int i=0;i<4;i++)
        {
            var stamp=now-span*(1-i/3d);
            var caption=i==3?"现在":stamp.ToLocalTime().ToString(week?"M/d":"HH:mm");
            var alignment=i==0?StringAlignment.Near:i==3?StringAlignment.Far:StringAlignment.Center;
            Label(g,caption,ink.Muted,10.5f,left+i*(right-left)/3-(i==0?0:i==3?48:24),222,48,19,align:alignment);
        }
        using var pen=new Pen(accent,1.7f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round};
        using var fill=new LinearGradientBrush(new PointF(0,top),new PointF(0,bottom),Color.FromArgb(65,accent),Color.FromArgb(3,accent));
        using var dot=new SolidBrush(accent);
        List<PointF> segment=[];
        DateTimeOffset? last=null;
        void Flush()
        {
            if(segment.Count==0)return;
            if(segment.Count==1)g.FillEllipse(dot,segment[0].X-1.6f,segment[0].Y-1.6f,3.2f,3.2f);
            else
            {
                var a=segment.ToArray();
                g.FillPolygon(fill,[..a,new PointF(a[^1].X,bottom),new PointF(a[0].X,bottom)]);
                g.DrawLines(pen,a);
            }
            segment.Clear();
        }
        PointF? end=null;
        bool changed=false;
        foreach(var s in samples)
        {
            if(s.Time<now-span || s.Time>now || s.Percent is <0 or >100)continue;
            if(last!=null && s.Time-last>TimeSpan.FromMinutes(24))Flush();
            last=s.Time;
            var point=new PointF(right-(float)((now-s.Time)/span)*(right-left),bottom-s.Percent*(bottom-top)/100);
            if(end!=null && end.Value.Y!=point.Y) changed=true;
            segment.Add(point);
            end=point;
        }
        Flush();
        if(end is {} e)
        {
            g.FillEllipse(dot,e.X-3.2f,e.Y-3.2f,6.4f,6.4f);
            if(!changed && (now-samples[0].Time).TotalMinutes<15)
                Label(g,"已开始记录",ink.Muted,11,23,e.Y<191?195:174,190,20);
        }
        else Label(g,"暂无电量记录",ink.Muted,11,60,171,160,18);
    }
}
