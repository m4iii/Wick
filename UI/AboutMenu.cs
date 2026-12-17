using System.Diagnostics;
using System.Net.Http;

namespace Wick;

// Keep the result in memory if the user closes the menu while GitHub responds.
sealed class AboutMenu(Func<CancellationToken,Task<ReleaseInfo>> lookup,CancellationToken stop)
{
    MenuCommand? check,notes,download;
    ReleaseInfo? latest;
    bool busy;
    string? status;

    internal MenuCommand Build(ToolStripDropDownMenu? menu=null)
    {
        var root=new MenuCommand("关于 Wick","\uE946",null,false);
        if(menu!=null)root.DropDown=menu;
        root.SetValue("v"+ReleaseInfo.Current);
        MenuCommand Link(string label,string glyph,Func<string> url,string? detail=null)
        {
            var item=new MenuCommand(label,glyph,null,false);
            item.SetValue(detail);
            item.Click+=(_,_)=>{
                try {Process.Start(new ProcessStartInfo(url()){UseShellExecute=true})?.Dispose();}
                catch(System.ComponentModel.Win32Exception ex)
                {
                    Local.Error(ex);
                    status="浏览器打开失败";
                    Refresh();
                }
            };
            root.DropDownItems.Add(item);
            return item;
        }
        check=new("检查更新","\uE72C",null,false){KeepOpen=true};
        root.DropDownItems.Add(check);
        BindCheck(root.DropDown,check);
        notes=Link("更新说明","\uE81C",()=>latest?.Notes??ReleaseInfo.Project+"/releases/latest");
        download=Link("下载新版","\uE896",()=>latest?.Download??ReleaseInfo.Project+"/releases/latest");
        root.DropDownItems.Add(new ToolStripSeparator());
        Link("项目主页","\uE774",()=>ReleaseInfo.Project,"m4iii/Wick");
        Link("反馈问题","\uE8BD",()=>ReleaseInfo.Project+"/issues");
        Link("开源许可","\uE8A5",()=>ReleaseInfo.Project+"/blob/main/LICENSE","MIT");
        Refresh();
        return root;
    }

    void BindCheck(ToolStripDropDown menu,MenuCommand command)
    {
        // ToolStrip closes a real mouse-selected submenu before it dispatches
        // the command's Click event. Only veto that particular close.
        bool keepOpen=false;
        menu.ItemClicked+=(_,e)=>keepOpen=e.ClickedItem==command;
        menu.Closing+=(_,e)=>{
            if(keepOpen && e.CloseReason==ToolStripDropDownCloseReason.ItemClicked)e.Cancel=true;
            keepOpen=false;
        };
        // Even a fast response gets one visible turn. Closing the menu stops
        // drawing immediately, without interrupting the lookup.
        var timer=new System.Windows.Forms.Timer{Interval=30};
        long started=0;
        void Spin()
        {
            if(!menu.Visible || timer.Enabled)return;
            started=Environment.TickCount64;
            command.RefreshAngle=0;
            timer.Start();
        }
        timer.Tick+=(_,_)=>{
            long ms=Environment.TickCount64-started;
            if(!busy && ms>=RowRefresh.TurnMs)timer.Stop();
            command.RefreshAngle=timer.Enabled?360f*(ms%RowRefresh.TurnMs)/RowRefresh.TurnMs:null;
            command.Invalidate();
        };
        command.Click+=(_,_)=>{Spin();_=CheckAsync();};
        menu.Opened+=(_,_)=>{if(busy)Spin();};
        menu.Closed+=(_,_)=>{timer.Stop();command.RefreshAngle=null;};
        menu.Disposed+=(_,_)=>timer.Dispose();
    }

    void Refresh()
    {
        if(check==null || check.IsDisposed || stop.IsCancellationRequested)return;
        check.SetValue(status);
        notes!.SetValue(latest==null?null:"v"+latest.Version);
        download!.SetValue(latest==null?null:"v"+latest.Version);
        download.Available=latest is {HasZip:true} && latest.Version>ReleaseInfo.Current;
    }
    async Task CheckAsync()
    {
        if(busy || stop.IsCancellationRequested)return;
        busy=true;
        status="正在检查…";
        Refresh();
        try
        {
            latest=await lookup(stop);
            status=latest.Version>ReleaseInfo.Current?"发现新版":"已是最新版本";
        }
        catch(OperationCanceledException){status="超时，点击重试";}
        catch(HttpRequestException ex) when((int?)ex.StatusCode is 403 or 429){status="请求受限";}
        catch(HttpRequestException){status="网络错误，重试";}
        catch(Exception ex){Local.Error(ex);status="检查失败，重试";}
        finally {busy=false;Refresh();}
    }
}
