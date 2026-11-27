using System;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Windows.Forms;

namespace VisionDesk {
    internal static class RecoveryTests {
        internal static void Run(Action<bool,string> check){
            var recovery=new LiveRecovery();int previous=0;bool bounded=true;
            for(int i=0;i<1000;i++){bounded&=recovery.Plan(2027,CameraStream.Main,15,false)&&recovery.DelayMs>=previous&&recovery.DelayMs<=32055;previous=recovery.DelayMs;}
            check(bounded&&recovery.Attempt==1001,"extended outage remains recoverable with a bounded increasing retry delay");
            recovery.Healthy(TimeSpan.FromSeconds(30));recovery.Plan(2027,CameraStream.Main,0,false);check(recovery.DelayMs==1500,"thirty seconds of healthy playback restores fast recovery for the next outage");
            foreach(uint code in new uint[]{2012,2044,2611,2053,2654,2049,2615,999999})check(!recovery.Plan(code,CameraStream.Main,0,true),"continuous mode never retries a permanent or unknown error: "+code);
            recovery.Reset();recovery.Plan(26106,CameraStream.Main,0,false);check(recovery.Target==CameraStream.Sub&&recovery.DelayMs<2000,"unsupported HD also tries SD instead of reporting an SD-only error");
            recovery.Plan(26106,CameraStream.Sub,0,false);check(recovery.Target==CameraStream.Main&&recovery.DelayMs==60000,"when both qualities fail, the next pair starts after a bounded pause");
            recovery.Plan(26106,CameraStream.Main,0,false);check(recovery.Target==CameraStream.Sub&&recovery.DelayMs==750,"a later pair checks both qualities instead of being pinned to the last failed stream");
            recovery.Reset();for(int i=0;i<2;i++)recovery.Plan(2027,CameraStream.Main,0,true);check(recovery.Target==CameraStream.Sub,"adaptive grid reduces main-stream load after two transport failures");
            recovery.Plan(26106,CameraStream.Sub,0,true);check(recovery.Target==CameraStream.Main&&recovery.DelayMs<2000,"an unsupported adaptive SD downgrade can return promptly to HD");
            recovery.Reset();for(int i=0;i<3;i++)recovery.Plan(2027,CameraStream.Main,0,false);check(recovery.Target==CameraStream.Main,"explicit HD is preserved across transient network failures");
            recovery.Reset();recovery.Plan(2610,CameraStream.Main,0,false);check(recovery.DelayMs>=30000,"device connection-limit errors back off instead of opening another connection immediately");
        }
        internal static async Task PulseChecks(Action<bool,string> check,string executable){
            using(var engine=new VideoProcess(executable,"--fixture-pulse",2000)){
                int first=0;engine.FirstFrame+=delegate{Interlocked.Increment(ref first);};
                await engine.Probe("unused","",CancellationToken.None);check(engine.FrameAge<TimeSpan.FromSeconds(1)&&first==0,"frame heartbeat updates liveness without fabricating a first decoded frame");
                await engine.Probe("unused","",CancellationToken.None);await engine.Probe("unused","",CancellationToken.None);check(first==1&&engine.FrameAge<TimeSpan.FromSeconds(1),"subsequent frame pulses do not repeatedly announce first-frame playback");
            }
        }
        internal static Task Soak(Action<bool,string> check){
            var done=new TaskCompletionSource<bool>();var thread=new Thread(delegate(){using(var host=new Form()){
                IntPtr handle=host.Handle;host.BeginInvoke(new Action(async delegate{try{
                    using(var wall=new CameraWall()){
                        host.Controls.Add(wall);string self=System.Reflection.Assembly.GetExecutingAssembly().Location;
                        wall.CreateEngine=()=>new VideoProcess(self,"--fixture-wall",4000);wall.Prepare=delegate{return Task.FromResult(new StreamContext{FeatureCode="synthetic-soak",UserId="synthetic-soak",Cas="127.0.0.1",CasPort=9,Stun="127.0.0.1",StunPort=9,Vtm="127.0.0.1",VtmPort=9,Tokens=Enumerable.Repeat("synthetic-token",10).ToArray()});};
                        foreach(var tile in wall.Tiles)tile.Assign(new Camera{Serial="SYNTHETICSOAK",Channel=tile.Index+1,Name="Synthetic "+tile.Index,DeviceName="Synthetic",Status=Json.Serializer.DeserializeObject("{\"isEncrypt\":false}")},CameraStream.Sub);
                        await Task.WhenAll(wall.Tiles.Select(t=>t.Start("unused","",null,null)));var engines=wall.Tiles.Select(t=>t.Engine).ToArray();check(wall.Tiles.All(t=>t.Playing),"four synthetic streams started for the 65-second liveness check");
                        Console.WriteLine("Monitoring synthetic frame pulses for 65 seconds; no native SDK or account connections.");bool healthy=true;
                        for(int i=0;i<13;i++){await Task.Delay(5000);healthy&=wall.Tiles.All(t=>t.Playing&&t.Engine==engines[t.Index]&&t.Engine.FrameAge<TimeSpan.FromSeconds(5));}
                        check(healthy,"four streams stay on their original workers beyond both liveness and healthy-reset thresholds");wall.StopAll();check(wall.Tiles.All(t=>t.Engine==null&&!t.Playing&&!t.Starting),"stopping long-lived streams leaves no recovery timers or active workers");
                    }done.TrySetResult(true);
                }catch(Exception error){done.TrySetException(error);}finally{Application.ExitThread();}}));Application.Run();
            }});thread.SetApartmentState(ApartmentState.STA);thread.IsBackground=true;thread.Start();return done.Task;
        }
    }
}
