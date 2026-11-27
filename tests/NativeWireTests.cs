using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace VisionDesk {
    internal static class NativeWireTests {
        // Observe the real WinExe worker and pinned DLL, not a mock serializer.
        // All service addresses and test data are synthetic and loopback-only.
        internal static async Task Run(string directory,Action<bool,string> assert) {
            foreach(CameraStream stream in new[]{CameraStream.Main,CameraStream.Sub}) {
                var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
                try {
                    int port=((IPEndPoint)listener.LocalEndpoint).Port;
                    var context=new StreamContext{FeatureCode="0123456789abcdef0123456789abcdef",UserId="synthetic-wire-probe",Cas="127.0.0.1",CasPort=9,Stun="127.0.0.1",StunPort=9,Vtm="127.0.0.1",VtmPort=port,Tokens=Enumerable.Repeat("synthetic-token-only",10).ToArray()};
                    var camera=new Camera{Serial="SYNTHETIC25451",Channel=7,StreamType=stream,Status=Json.Serializer.DeserializeObject("{\"isEncrypt\":false}")};
                    string exe=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,AppInfo.Name+".exe");
                    using(var engine=new VideoProcess(exe,"--video-worker",0))
                    using(var deadline=new CancellationTokenSource(30000)) {
                        var failure=new TaskCompletionSource<uint>();engine.Message+=delegate(uint type,uint code){if(type==0||type==2)failure.TrySetResult(code);};
                        Task<TcpClient> accepted=listener.AcceptTcpClientAsync();
                        Task started=engine.Start(directory,context,new IntPtr(1),camera,"",null,null,deadline.Token);
                        await started;
                        Task completed=await Task.WhenAny(accepted,failure.Task,Task.Delay(26000));
                        if(completed==failure.Task)throw new InvalidOperationException("Synthetic VTM probe failed with SDK code "+failure.Task.Result);
                        assert(completed==accepted,"NATIVE loopback VTM receives the "+stream+" request; last report: "+engine.LastNativeReport);
                        using(var client=await accepted)using(var input=client.GetStream()) {
                            byte[] bytes=new byte[8192];int length=0;string wire="";
                            while(length<bytes.Length) {
                                int n=await input.ReadAsync(bytes,length,bytes.Length-length,deadline.Token);if(n==0)break;
                                length+=n;wire=Encoding.ASCII.GetString(bytes,0,length);
                                if(wire.IndexOf("&timestamp=",StringComparison.Ordinal)>=0)break;
                            }
                            var url=Regex.Match(wire,"ysproto://[ -~]+");
                            assert(url.Success,"NATIVE emits a VTM live URL for "+stream);
                            string expected=stream==CameraStream.Main?"1":"2";
                            assert(Regex.IsMatch(url.Value,@"[?&]stream="+expected+@"(?:&|$)"),"NATIVE outgoing "+stream+" wire request uses stream="+expected);
                            assert(url.Value.Contains("127.0.0.1:"+port+"/live?")&&url.Value.Contains("&chn=7&"),"NATIVE preserves the selected channel and test VTM route");
                        }
                    }
                    context.Clear();
                }finally{listener.Stop();}
            }
        }
    }
}
