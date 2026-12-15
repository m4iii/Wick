using Wick.Devices;
using System.Text.Json;
using System.Runtime.InteropServices;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Wick;
static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        bool cli = args.Length>0;
        try
        {
            if(args is ["--enable-dji"])return MicDriver.Enable();
            if(args is ["--quit"])
            {
                if(EventWaitHandle.TryOpenExisting(@"Local\Wick.Peripherals.Quit",out var quit))
                {using(quit) quit.Set();}
                return 0;
            }
            bool smoke=args.Contains("--smoke");
            if (cli && !smoke)
            {
                Directory.CreateDirectory("work");
                if(args[0]=="--make-icon"){Tests.WriteIcon(); return 0;}
                if(args[0]=="--test") return Tests.Run();
                if(args is ["--dji"])
                {
                    var trace=new List<string>();
                    var readings=DjiMic.Poll(CancellationToken.None,trace.Add);
                    if(readings is [{Link:Link.DriverMissing}])trace.Add(MicDriver.Probe(trace.Add));
                    File.WriteAllBytes("work/dji.json",JsonSerializer.SerializeToUtf8Bytes(new { trace,readings },Local.Json));
                    return 0;
                }
                if(args[0]=="--scan")
                {
                    var trace=new List<string>();
                    var devices=Hid.Discover(trace.Add);
                    var results=Bluetooth.Poll();
                    Radio.Trace=line=>{lock(trace)trace.Add(line);};
                    if(devices.Mouse is {} mouse)results.Add(Radio.PollMouse(mouse,CancellationToken.None));
                    if(devices.Keyboard && !args.Contains("--mouse"))results.Add(Radio.Placeholder(false,Link.Paused));
                    if(!args.Contains("--mouse"))results.AddRange(DjiMic.Poll(CancellationToken.None));
                    File.WriteAllLines("work/interfaces.log",trace);
                    File.WriteAllBytes("work/scan.json",JsonSerializer.SerializeToUtf8Bytes(results,Local.Json));
                    return 0;
                }
                return 2;
            }
            using var singleton=new Mutex(true,@"Local\Wick.Peripherals.v1",out bool first);
            if (!first)
            {
                if (!smoke && EventWaitHandle.TryOpenExisting(@"Local\Wick.Peripherals.Open",out var open))
                {using(open) open.Set();}
                return smoke?3:0;
            }
            Application.ThreadException+=(_,e)=>Local.Error(e.Exception);
            using var context=new MonitorApp(smoke,args.Contains("--exercise"));
            Application.Run(context);
            return 0;
        }
        catch (Exception e)
        {
            if(cli) {Directory.CreateDirectory("work");File.WriteAllText("work/failure.log",e.ToString());}
            else { Local.Error(e); MessageBox.Show("Wick 无法启动。"+e.Message,"Wick"); }
            return 1;
        }
    }
}
