using System.Drawing.Drawing2D;
using static Wick.Ink;

namespace Wick;

static class HistoryChart
{
    const int Left=20, Right=293, Top=147, Bottom=204;
    static int Count(bool week)=>week?28:24;

    public static int Hit(float x,float y,bool week) =>
        x>=Left && x<Right && y>=Top && y<=Bottom ? (int)((x-Left)*Count(week)/(Right-Left)) : -1;

    // Use the last real sample in each hour (six hours in week view). Preserve
    // gaps and true zeroes, and never average the seven discrete transmitter levels.
    internal static void SelectSamples(IReadOnlyList<Sample> samples,DateTimeOffset now,bool week,Span<int> slots)
    {
        slots.Fill(-1);
        if(slots.Length!=Count(week))throw new ArgumentException("Unexpected chart width",nameof(slots));
        var step=TimeSpan.FromHours(week?6:1);
        var start=now-step*slots.Length;
        for(int i=samples.Count-1;i>=0;i--)
        {
            var s=samples[i];
            if(s.Time<start)break;
            if(s.Time>now || s.Percent is <0 or >100)continue;
            int slot=Math.Min(slots.Length-1,(int)((s.Time-start).Ticks/step.Ticks));
            if(slots[slot]<0)slots[slot]=i;
        }
    }

    public static void Paint(Graphics g,Ink ink,Reading r,IReadOnlyList<Sample> samples,bool week,
        DateTimeOffset now,int hover)
    {
        int count=Count(week);
        Span<int> slots=stackalloc int[count];
        SelectSamples(samples,now,week,slots);
        bool inspecting=hover>=0 && hover<count;
        if(inspecting)
        {
            string caption="此时段无记录";
            if(slots[hover]>=0)
            {
                var s=samples[slots[hover]];
                var local=s.Time.ToLocalTime();
                string stamp=local.ToString(week || local.Date!=now.ToLocalTime().Date?"M/d HH:mm":"HH:mm");
                caption=$"{stamp}  ·  {(r.Gauge.HasValue?"≈":"")}{s.Percent}%";
            }
            Label(g,caption,ink.Muted,11.5f,83,101,134,30,numeric:slots[hover]>=0);
        }

        using var grid=new Pen(Color.FromArgb(42,ink.Text),0.7f){DashPattern=[3,4]};
        for(int i=0;i<3;i++)
        {
            float y=Top+i*(Bottom-Top)/2f;
            if(i==2)Line(g,Color.FromArgb(36,ink.Text),Left,y,Right,y,0.7f);
            else g.DrawLine(grid,Left,y,Right,y);
            Label(g,$"{100-i*50}%",ink.Muted,10.5f,295,y-8,35,16,align:StringAlignment.Far,numeric:true);
        }

        float step=(Right-Left)/(float)count;
        float width=step*0.68f;
        int active=inspecting?hover:count-1;
        int filled=0;
        for(int i=0;i<count;i++)
        {
            float center=Left+(i+0.5f)*step;
            if(slots[i]<0)
            {
                if(inspecting && i==hover)Box(g,Color.FromArgb(18,ink.Text),center-width/2,Top,width,Bottom-Top,2);
                continue;
            }
            filled++;
            int percent=samples[slots[i]].Percent;
            float height=Math.Max(1.5f,percent*(Bottom-Top)/100f);
            Color bar=i==active?ink.Accent:Color.FromArgb(inspecting?116:166,ink.Accent);
            Box(g,bar,center-width/2,Bottom-height,width,height,Math.Min(height/2,2));
        }
        if(filled==0)Label(g,"暂无电量记录",ink.Muted,11,Left,151,190,20);
        else if(filled==1 && slots[^1]>=0 && now-samples[slots[^1]].Time<TimeSpan.FromMinutes(15))
            Label(g,"已开始记录",ink.Muted,11,Left,151,190,20);
        ReadOnlySpan<int> ticks=week?[0,8,16,28]:[0,6,12,18,24];
        foreach(int i in ticks)
        {
            var stamp=now-TimeSpan.FromHours((count-i)*(week?6:1));
            string caption=i==count?"现在":stamp.ToLocalTime().ToString(week?"M/d":"HH:mm");
            var align=i==0?StringAlignment.Near:i==count?StringAlignment.Far:StringAlignment.Center;
            Label(g,caption,ink.Muted,10.5f,Left+i*step-(i==0?0:i==count?44:22),209,44,19,align:align);
        }
    }
}
