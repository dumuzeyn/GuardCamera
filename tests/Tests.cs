using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VisionDesk {
    public static class Tests {
        [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Ansi)]static extern IntPtr GetProcAddress(IntPtr module,string name);
        [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.StdCall)]delegate int NativeKeyFn(string serial,string verifier,IntPtr key,string user,int reserved);
        static int ProbeNativeKey(NativeStream engine,string verifier,string key) {
            IntPtr module=(IntPtr)typeof(NativeStream).GetField("module",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(engine);
            var fn=(NativeKeyFn)System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer(GetProcAddress(module,"NS_ProcDevCurrentKey_V17"),typeof(NativeKeyFn));
            IntPtr buffer=System.Runtime.InteropServices.Marshal.AllocHGlobal(4096);
            try{for(int i=0;i<4096;i++)System.Runtime.InteropServices.Marshal.WriteByte(buffer,i,0);byte[] text=Encoding.UTF8.GetBytes(key);System.Runtime.InteropServices.Marshal.Copy(text,0,buffer,text.Length);return fn("SYNTHETIC0001",verifier,buffer,"synthetic-user-only",0);}
            finally{System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer);}
        }
        static int count;
        static void Assert(bool value,string name) {if(!value)throw new Exception("FAIL: "+name);count++;Console.WriteLine("PASS "+name);}
        static void Throws(Action action,string name) {bool failed=false;try{action();}catch{failed=true;}Assert(failed,name);}
        [STAThread] public static int Main(string[] args) {
            if(args.Contains("--recovery-soak")){try{RecoveryTests.Soak(Assert).GetAwaiter().GetResult();Console.WriteLine("Passed: "+count);return 0;}catch(Exception error){Console.Error.WriteLine(error);return 1;}}
            if(args.Contains("--fixture-pulse")){string line;int step=0;while((line=Console.ReadLine())!=null){var request=Json.Serializer.DeserializeObject(line);Console.WriteLine(Json.Serializer.Serialize(new{kind=++step==2?"first-frame":"frame-pulse"}));Console.WriteLine(Json.Serializer.Serialize(new{id=Json.Int(request,"id")}));}return 0;}
            if(args.Contains("--fixture-browser-preview"))return BrowseTests.Preview();
            if(args.Any(a=>a.StartsWith("--fixture-wall",StringComparison.Ordinal))) {
                using(var pulse=new System.Threading.Timer(delegate{Console.WriteLine("{\"kind\":\"frame-pulse\"}");},null,Timeout.Infinite,1000)){
                string line;while((line=Console.ReadLine())!=null){var request=Json.Serializer.DeserializeObject(line);int id=Json.Int(request,"id");if(Json.Text(request,"op")=="start"){
                    if(args.Contains("--fixture-wall-archive")){
                        var input=Json.Get(request,"args");
                        if(Json.Text(input,"from")!="2024-01-15T09:20:00"||Json.Text(input,"until")!="2024-01-15T09:23:00"
                            ||Json.Text(input,"fromUtc")!="2024-01-15T06:20:00"||Json.Text(input,"untilUtc")!="2024-01-15T06:23:00"){
                            Console.WriteLine(Json.Serializer.Serialize(new{id=id,error="Wrong archive interval"}));continue;
                        }
                    }
                    if(args.Contains("--fixture-wall-dual-error")){Console.WriteLine("{\"kind\":\"event\",\"type\":0,\"code\":26106}");Console.WriteLine(Json.Serializer.Serialize(new{id=id,errorKind="sdk",error="synthetic SDK failure",operation="ns-play",sdkCode=26106,result=-1}));continue;}
                    bool missingSub=args.Contains("--fixture-wall-require-main")&&Json.Int(Json.Serializer.DeserializeObject(Json.Text(Json.Get(request,"args"),"device")),"StreamType")==2;
                    if(missingSub||args.Contains("--fixture-wall-error")||args.Contains("--fixture-wall-2027"))Console.WriteLine(Json.Serializer.Serialize(new{kind="event",type=0,code=missingSub?26106:args.Contains("--fixture-wall-2027")?2027:25451}));
                    else{Console.WriteLine("{\"kind\":\"picture-size\",\"width\":640,\"height\":360}");Console.WriteLine("{\"kind\":\"event\",\"type\":3,\"code\":0}");if(args.Contains("--fixture-wall-delayed")){Console.WriteLine(Json.Serializer.Serialize(new{id=id}));Thread.Sleep(350);Console.WriteLine("{\"kind\":\"first-frame\"}");pulse.Change(1000,1000);continue;}Console.WriteLine("{\"kind\":\"first-frame\"}");if(!args.Contains("--fixture-wall-no-pulse"))pulse.Change(1000,1000);}}
                    Console.WriteLine(Json.Serializer.Serialize(new{id=id}));}}return 0;
            }
            if(args.Contains("--fixture-layout-preview"))return FrameTests.PreviewLayout();
            if(args.Contains("--fixture-frame-server"))return FrameTests.ServeFixture();
            if(args.Contains("--video-worker")){VideoWorker.Run();return 0;}
            if(args.Length==2&&args[0]=="--native-wire-only"){try{NativeWireTests.Run(args[1],Assert).GetAwaiter().GetResult();Console.WriteLine("Passed: "+count);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
            if(args.Contains("--fixture-hang")){Console.ReadLine();Thread.Sleep(Timeout.Infinite);return 0;}
            if(args.Contains("--fixture-crash")){Console.ReadLine();return 42;}
            bool archiveReturned=args.Contains("--fixture-archive-exit-after-return");
            if(archiveReturned||args.Contains("--fixture-archive-exit")){
                Console.ReadLine();
                using(var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false))){
                    output.WriteLine("{\"kind\":\"stage\",\"name\":\"warming up\"}");
                    output.WriteLine(Json.Serializer.Serialize(new {kind="stage",name="Запрос архива"}));
                    output.WriteLine("{\"kind\":\"native-report\",\"type\":90,\"code\":10253}");
                    if(archiveReturned)output.WriteLine(Json.Serializer.Serialize(new {kind="stage",name="Ожидание кадров архива (NS_Play_V17 вернул 0)"}));
                }
                return unchecked((int)0xC0000417);
            }
            if(args.Contains("--fixture-unicode-path")){
                using(var input=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8)){
                    var packet=Json.Serializer.DeserializeObject(input.ReadLine());
                    string directory=Json.Text(Json.Get(packet,"args"),"directory");
                    Console.WriteLine(Json.Serializer.Serialize(new{
                        id=Json.Int(packet,"id"),error=directory==@"C:\Архив\录像"?"":"The worker received a different path."
                    }));
                    input.ReadLine();
                    return 0;
                }
            }
            if(args.Contains("--fixture-first-frame")) {
                Console.ReadLine();Console.WriteLine("{\"kind\":\"event\",\"type\":3,\"code\":0}");Console.WriteLine("{\"id\":1}");
                Console.ReadLine();Console.WriteLine("{\"kind\":\"first-frame\"}");Console.WriteLine("{\"id\":2}");Console.ReadLine();return 0;
            }
            if(args.Contains("--fixture-sdk-error")){Console.ReadLine();Console.WriteLine("{\"id\":1,\"errorKind\":\"sdk\",\"error\":\"DO NOT COPY server secret@example.invalid\",\"operation\":\"live\",\"sdkCode\":300001,\"result\":-1}");Console.ReadLine();return 0;}
            if(args.Contains("--fixture-late-crash")){Console.ReadLine();Console.WriteLine("{\"id\":1}");Thread.Sleep(100);return 42;}
            if(args.Contains("--fixture-token-cycle")) {
                Console.ReadLine();
                for(int i=1;i<=2;i++) {
                    Console.WriteLine(Json.Serializer.Serialize(new {kind="token-request",tokenRequestId=i,count=2}));
                    var response=Json.Serializer.DeserializeObject(Console.ReadLine());
                    var tokens=Json.List(Json.Get(response,"tokens"));
                    if(Json.Text(response,"op")!="tokens"||Json.Int(response,"tokenRequestId")!=i||tokens.Count!=2||Convert.ToString(tokens[0])!="renewal-"+i) {
                        Console.WriteLine("{\"id\":1,\"error\":\"Token exchange failed\"}");Console.ReadLine();return 1;
                    }
                }
                Console.WriteLine("{\"id\":1}");Console.ReadLine();return 0;
            }
            if(args.Contains("--fixture-token-failure")) {
                Console.ReadLine();Console.WriteLine("{\"kind\":\"token-request\",\"tokenRequestId\":1,\"count\":2}");
                var response=Json.Serializer.DeserializeObject(Console.ReadLine());
                Console.WriteLine(Json.List(Json.Get(response,"tokens")).Count==0?"{\"id\":1}":"{\"id\":1,\"error\":\"Expected empty token reply\"}");Console.ReadLine();return 0;
            }
            string nativeDirectory=args.FirstOrDefault(a=>a.StartsWith("--native-directory=",StringComparison.Ordinal));
            try {Run(args.Contains("--online"),args.Contains("--native")||nativeDirectory!=null,nativeDirectory==null?null:nativeDirectory.Substring("--native-directory=".Length)).GetAwaiter().GetResult();Console.WriteLine("Passed: "+count);return 0;}
            catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
        static async Task Run(bool online,bool native,string nativeDirectory) {
            BrowseTests.Run(Assert);
            ArchiveTests.Run(Assert);
            LocalControlTests.Run(Assert);
            PlaybackTests.Run(Assert);
            RecoveryTests.Run(Assert);
            await BrowseTests.ProcessChecks(Assert);
            await FrameTests.Run(Assert);
            Assert(CloudClient.TrustedHost("apiieu.guardingvision.com")=="apiieu.guardingvision.com","valid regional host");
            Assert(CloudClient.TrustedHost("https://pushrus.guardingvisionru.com")=="pushrus.guardingvisionru.com","valid RU domain boundary");
            foreach(string value in new[]{"http://api.guardingvision.com","https://api.guardingvision.com.evil.example","https://evilguardingvision.com","https://user@api.guardingvision.com","https://api.guardingvision.com:8443","https://api.guardingvision.com/path","https://api.guardingvision.com/?x=1","https://127.0.0.1","https://api.guardingvision.com/#x"})
                Throws(()=>CloudClient.TrustedHost(value),"reject untrusted destination: "+value);
            Assert(CloudClient.HashPassword("password")=="5f4dcc3b5aa765d61d8327deb882cf99","observed legacy password representation");
            var routeContext=new StreamContext{Cas="cas.example.invalid",CasPort=8666,Stun="stun.example.invalid",StunPort=6001};
            Throws(()=>routeContext.ServerParameters(),"old empty VTM placeholders cannot be dispatched to the native engine");
            routeContext.SetVtm(Json.Serializer.DeserializeObject("{\"domain\":\"vtm.example.invalid\",\"externalIp\":\"192.0.2.1\",\"port\":8555}"));
            Assert(Json.Text(routeContext.ServerParameters(),"vtmIP")=="vtm.example.invalid"&&Json.Int(routeContext.ServerParameters(),"vtmPort")==8555,"native server metadata receives the assigned VTM domain and port");
            routeContext.SetVtm(Json.Serializer.DeserializeObject("{\"domain\":\"\",\"externalIp\":\"192.0.2.1\",\"port\":8555}"));
            Assert(routeContext.Vtm=="192.0.2.1","VTM external address is used when domain is absent");
            foreach(string invalid in new[]{"{}","{\"domain\":\"https://example.invalid/path\",\"port\":8555}","{\"domain\":\"vtm.example.invalid\",\"port\":0}","{\"domain\":\"vtm.example.invalid\",\"port\":-1}","{\"domain\":\"vtm.example.invalid\",\"port\":65536}"})
                Throws(()=>routeContext.SetVtm(Json.Serializer.DeserializeObject(invalid)),"missing or invalid VTM route rejected before requesting tokens");
            Throws(()=>CloudClient.Check(new Dictionary<string,object>()),"missing result code fails closed");
            Assert(StreamContext.VerificationHash("synthetic-key-234")=="e1c231ba32aa39c345fd38067a9d1f7c","device verifier matches independently calculated double-MD5 vector");
            var encryptedCamera=new Camera{Serial="SYNTHETIC0001",Channel=1,Status=Json.Serializer.DeserializeObject("{\"isEncrypt\":1,\"encryptPwd\":\"e1c231ba32aa39c345fd38067a9d1f7c\"}")};
            StreamContext.ValidateKey(encryptedCamera,"synthetic-key-234");
            Assert(true,"device code is accepted against an independent cloud verifier");
            Throws(()=>StreamContext.ValidateKey(encryptedCamera,"wrong-test-code"),"wrong code is rejected locally before obtaining play tokens");
            Throws(()=>StreamContext.ValidateKey(encryptedCamera,"synthetic-key-234 "),"verification preserves the exact code without silent rewriting");
            var testContext=new StreamContext{UserId="synthetic-user"};var encryptedParameters=testContext.DeviceParameters(encryptedCamera,"synthetic-key-234");
            Assert(Json.Get(encryptedParameters,"IsEncrypt") is bool&&(bool)Json.Get(encryptedParameters,"IsEncrypt"),"native encryption flag is a JSON boolean, as required by the SDK parser");
            Assert(Json.Text(encryptedParameters,"PermanentKeyMd5")=="e1c231ba32aa39c345fd38067a9d1f7c","native verifier comes from the cloud response, not single uppercase MD5");
            var unencryptedCamera=new Camera{Serial="SYNTHETIC0002",Channel=1,Status=Json.Serializer.DeserializeObject("{\"isEncrypt\":false}")};
            var plainParameters=testContext.DeviceParameters(unencryptedCamera,"");
            Assert(Json.Get(plainParameters,"IsEncrypt") is bool&&!(bool)Json.Get(plainParameters,"IsEncrypt"),"unencrypted camera remains unencrypted without requesting a code");
            Assert(unencryptedCamera.StreamType==CameraStream.Main,"new cameras default to the main stream");
            unencryptedCamera.StreamType=CameraStream.Main;
            Assert(Json.Int(testContext.DeviceParameters(unencryptedCamera,""),"StreamType")==1,"HD requests native main stream 1, not unsupported stream 0");
            unencryptedCamera.StreamType=CameraStream.Sub;
            Assert(Json.Int(testContext.DeviceParameters(unencryptedCamera,""),"StreamType")==2,"SD requests native substream 2, not main stream 1");
            foreach(int invalid in new[]{-1,0,3}){unencryptedCamera.StreamType=(CameraStream)invalid;Throws(()=>testContext.DeviceParameters(unencryptedCamera,""),"unsupported stream selection is rejected before native playback: "+invalid);}
            Assert(VideoException.Describe(25451)==VideoException.Describe(5451)&&VideoException.Describe(25451).Contains("поток"),"extended unsupported-stream code has a specific local explanation");
            encryptedCamera.Status=Json.Serializer.DeserializeObject("{\"isEncrypt\":1,\"encryptPwd\":\"E1C231BA32AA39C345FD38067A9D1F7C\"}");
            Assert(Json.Text(testContext.DeviceParameters(encryptedCamera,"synthetic-key-234"),"PermanentKeyMd5")=="e1c231ba32aa39c345fd38067a9d1f7c","uppercase cloud verifier accepts the same code and is normalized for the SDK");
            encryptedCamera.Status=Json.Serializer.DeserializeObject("{\"isEncrypt\":1}");
            var missingVerifier=testContext.DeviceParameters(encryptedCamera,"synthetic-key-234");
            Assert(Json.Text(missingVerifier,"PermanentKeyMd5")==""&&Json.Text(missingVerifier,"PermanentKey")=="synthetic-key-234"&&(bool)Json.Get(missingVerifier,"IsEncrypt"),"a missing cloud verifier preserves the entered code and encrypted playback mode");
            Throws(()=>testContext.DeviceParameters(encryptedCamera,""),"encrypted device still requires the user's code when the verifier is absent");
            uint normalized;
            string longUser=new string('u',32);
            string boundedMetadata=NativeStream.PrepareDeviceMetadata(Json.Serializer.Serialize(new {UserName=longUser,Serial="SYNTHETIC0001"}));
            string cacheUser=Json.Text(Json.Serializer.DeserializeObject(boundedMetadata),"UserName");
            Assert(Encoding.UTF8.GetByteCount(cacheUser)==30&&!boundedMetadata.Contains(longUser),"native cache identity fits the 32-byte buffer including NUL");
            Assert(boundedMetadata==NativeStream.PrepareDeviceMetadata(Json.Serializer.Serialize(new {UserName=longUser,Serial="SYNTHETIC0001"})),"native cache identity is stable between attempts");
            Assert(cacheUser!=Json.Text(Json.Serializer.DeserializeObject(NativeStream.PrepareDeviceMetadata(Json.Serializer.Serialize(new {UserName=longUser+"other"}))),"UserName"),"native cache identities remain isolated by account");
            string unicodeCache=Json.Text(Json.Serializer.DeserializeObject(NativeStream.PrepareDeviceMetadata(Json.Serializer.Serialize(new {UserName=new string('Ж',32)}))),"UserName");
            Assert(Encoding.UTF8.GetByteCount(unicodeCache)==30&&unicodeCache.All(c=>c<128),"native cache identity is bounded by bytes for non-ASCII accounts");
            Assert(NativeStream.PrepareDeviceMetadata("INVALID JSON")=="INVALID JSON","malformed metadata still reaches native validation without rewritten contents");
            Assert(NativeStream.TryNormalizeEvent(3,0,out normalized)&&normalized==3,"actual native play-start event opens the video surface");
            Assert(!NativeStream.TryNormalizeEvent(91,0,out normalized)&&!NativeStream.TryNormalizeEvent(92,0,out normalized),"native reports 91 and 92 never substitute for play-start");
            Assert(!NativeStream.TryNormalizeEvent(90,2012,out normalized),"nonzero informational report does not terminate playback");
            Assert(NativeStream.TryNormalizeEvent(0,2012,out normalized)&&normalized==0,"real key exception still stops playback");
            try{CloudClient.Check(Json.Serializer.DeserializeObject("{\"resultCode\":-1,\"resultDes\":\"secret@example.invalid\"}"));}
            catch(CloudException e){Assert(e.Code=="-1"&&!e.Message.Contains("secret@"),"legacy signed error code is retained without server text");}
            try{CloudClient.Check(Json.Serializer.DeserializeObject("{\"resultCode\":\"secret@example.invalid\"}"));}
            catch(CloudException e){Assert(e.Code=="неизвестен"&&e.Protocol.Contains("resultCode=other")&&!e.Protocol.Contains("secret@"),"unknown envelope diagnostic contains only fixed field shapes");}
            try {CloudClient.Check(Json.Serializer.DeserializeObject("{\"meta\":{\"code\":9999,\"message\":\"登录失败 secret@example.invalid\"}}"));}
            catch(CloudException e){Assert(e.Code=="9999"&&!e.Message.Contains("登录")&&!e.Message.Contains("secret@"),"localized message excludes server text and account data");}
            try {CloudClient.Check(Json.Serializer.DeserializeObject("{\"meta\":{\"code\":1013,\"message\":\"请输入正确的用户名或密码\"}}"));}
            catch(CloudException e){Assert(e.Code=="1013"&&e.Message.Contains("логин или пароль")&&!e.Message.Contains("请输入"),"observed 1013 has a Russian explanation");}
            foreach(string mode in new[]{"success","untrusted","repeat","rejected"}) {
                var routing=new RoutingHandler(mode);
                using(var client=new CloudClient("test",routing)) {
                    await client.SelectArea(0,CancellationToken.None);
                    bool success=false;try{await client.Login("test@example.invalid","password","","","","",CancellationToken.None);success=true;}catch(CloudException){}catch(InvalidOperationException){}
                    Assert(success==(mode=="success"),"automatic login result: "+mode);
                    Assert(routing.Calls==((mode=="untrusted"||mode=="rejected")?1:2),"bounded regional retry: "+mode);
                    if(success)Assert(client.AreaId==114&&client.Host=="apiieu.guardingvision.com","region supplied by cloud without country selection");
                }
            }
            var russianRouting=new RoutingHandler("russia");
            using(var client=new CloudClient("test",russianRouting)) {
                await client.SelectArea(114,CancellationToken.None);
                Assert(russianRouting.Calls==0,"selecting Russia does not query the international area resolver");
                await client.Login(" test @example.invalid "," password ","","","","",CancellationToken.None);
                Assert(client.IsLoggedIn&&client.Host=="apiirus.guardingvisionru.com"&&client.AreaId==114,"Russian account login stays in Russian cloud through regional retry");
                Assert(russianRouting.Calls==2,"Russian flow has one initial request and one explicit routing retry");
                Assert(client.LastOperation=="POST https://apiirus.guardingvisionru.com/v3/users/login/v2","diagnostic reports destination without account, password or query");
            }
            var mock=new ScenarioHandler();
            using(var client=new CloudClient("test-client-only",mock)) {
                var regions=await client.Countries(CancellationToken.None);Assert(regions.Count==1&&regions[0].Id==114,"parse public region list");
                await client.SelectArea(142,CancellationToken.None);Assert(client.Host=="apiieu.guardingvision.com","international regional routing");
                await client.Login("test@example.invalid","password","","","","",CancellationToken.None);Assert(client.IsLoggedIn,"parse login session");
                var cameras=await client.Cameras(CancellationToken.None);Assert(cameras.Count==1&&cameras[0].Name=="Test Camera"&&cameras[0].Channel==2,"fetch channels when omitted by device list");
                Assert(!client.LastOperation.Contains("TEST00001")&&!client.LastOperation.Contains("?"),"camera identifiers excluded from diagnostic");
                var context=await client.PrepareStream(cameras[0],CancellationToken.None);
                Assert(context.Tokens.Length==10&&context.UserId=="test-user"&&context.Cas=="cas.example.invalid","obtain separate play tokens and camera server metadata");
                Assert(context.Vtm=="vtm.example.invalid"&&context.VtmPort==8555,"play preparation fetches per-channel streamServerConfig before tokens");
                var deviceParameters=context.DeviceParameters(cameras[0],"test-code-only");
                Assert(Json.Int(deviceParameters,"IsEncrypt")==0&&Json.Int(deviceParameters,"InternetCmdPort")==8000,"parse status and connection metadata maps keyed by device serial");
                string parameters=Json.Serializer.Serialize(context.ServerParameters());
                Assert(!parameters.Contains("test-session-only")&&!parameters.Contains("test-token"),"server metadata contains neither account session nor play tokens in URLs");
                context.Clear();Assert(context.Tokens==null,"release per-play token references after dispatch");
                int beforeCached=mock.Calls;
                var cachedContext=await client.PrepareStream(cameras[0],CancellationToken.None);
                Assert(mock.Calls==beforeCached+1&&mock.TokenRequests==2,"repeat connection reuses recent metadata but always gets fresh tokens");cachedContext.Clear();
                client.InvalidatePlaybackCache();
                mock.InvalidVtm=true;
                bool missingRoute=false;try{await client.PrepareStream(cameras[0],CancellationToken.None);}catch(InvalidDataException){missingRoute=true;}
                Assert(missingRoute&&mock.TokenRequests==2,"missing VTM route blocks playback before consuming another token batch");
                Assert(!client.LastOperation.Contains("TEST00001")&&client.LastOperation.EndsWith("vtm/{device}/{channel}"),"per-channel route diagnostics redact the serial from URL path");
                mock.RequestTokenCount=2;
                Assert((await client.PlayTokens(2,CancellationToken.None)).Length==2,"token renewal requests the count required by the native callback");
                mock.ShortTokens=true;
                bool shortBatch=false;try{await client.PlayTokens(2,CancellationToken.None);}catch(InvalidDataException){shortBatch=true;}
                Assert(shortBatch,"short cloud token batch fails before returning it to native playback");
                await client.Logout(CancellationToken.None);Assert(!client.IsLoggedIn,"logout clears local session");
                Assert(client.UserId==null&&mock.Calls==14,"logout clears user ID; bounded account and stream metadata flow");
            }
            using(var client=new CloudClient("test",new RedirectHandler())) {
                bool rejected=false;try{await client.Countries(CancellationToken.None);}catch(InvalidOperationException){rejected=true;}Assert(rejected,"HTTP redirect does not forward credentials");
            }
            using(var engine=new VideoProcess()) {
                bool rejected=false;
                try{await engine.Probe(Path.Combine(Path.GetTempPath(),"VisionDesk-no-sdk-"+Guid.NewGuid().ToString("N")),"api.guardingvisionru.com",CancellationToken.None);}catch(InvalidOperationException){rejected=true;}
                Assert(rejected,"isolated video worker reports missing SDK without crashing its parent");
            }
            string self=System.Reflection.Assembly.GetExecutingAssembly().Location;
            await RecoveryTests.PulseChecks(Assert,self);
            await RecoveryCloudTests.Run(Assert);
            using(var engine=new VideoProcess(self,"--fixture-unicode-path",3000)){
                await engine.Probe(@"C:\Архив\录像","",CancellationToken.None);
                Assert(true,"the video worker receives a Unicode library path unchanged");
            }
            using(var engine=new VideoProcess(self,"--fixture-first-frame",3000)) {
                int connected=0;var frame=new TaskCompletionSource<bool>();
                engine.Message+=delegate(uint type,uint code){if(type==3)connected++;};engine.FirstFrame+=delegate{frame.TrySetResult(true);};
                await engine.Probe("unused","api.guardingvisionru.com",CancellationToken.None);
                Assert(connected==1&&!frame.Task.IsCompleted,"worker connection acknowledgement cannot substitute for a decoded frame");
                await engine.Probe("unused","api.guardingvisionru.com",CancellationToken.None);
                Assert(await Task.WhenAny(frame.Task,Task.Delay(1000))==frame.Task,"first decoded frame notification survives the worker pipe independently of play-start");
            }
            using(var engine=new VideoProcess(self,"--fixture-token-cycle",3000)) {
                int renewals=0;
                engine.RenewTokens=delegate(int requested,CancellationToken cancel){Assert(requested==2,"native requested token count reaches parent");int batch=Interlocked.Increment(ref renewals);return Task.FromResult(new[]{"renewal-"+batch,"spare-"+batch});};
                await engine.Probe("unused","api.guardingvisionru.com",CancellationToken.None);
                Assert(renewals==2&&engine.LastTokenError==null,"worker obtains two fresh token batches while the original command is waiting");
            }
            using(var engine=new VideoProcess(self,"--fixture-token-failure",3000)) {
                engine.RenewTokens=delegate{throw new CloudException("2002","secret@example.invalid");};
                await engine.Probe("unused","api.guardingvisionru.com",CancellationToken.None);
                Assert(engine.LastTokenError=="cloud code: 2002","renewal failure unblocks worker and reports a numeric diagnostic without server data");
            }
            using(var reader=new FixtureReader())using(var input=new VideoWorkerInput(reader,delegate(object request){
                int id=Json.Int(Json.Serializer.DeserializeObject(Json.Serializer.Serialize(request)),"tokenRequestId");
                reader.Lines.Add(Json.Serializer.Serialize(new {op="tokens",tokenRequestId=id-1,tokens=new[]{"stale"}}));
                reader.Lines.Add("{\"id\":77,\"op\":\"sound\"}");
                reader.Lines.Add(Json.Serializer.Serialize(new {op="tokens",tokenRequestId=id,tokens=new[]{"fresh"}}));
            })) {
                string[] tokens=await Task.Run(()=>input.RequestTokens(1));
                Assert(tokens!=null&&tokens.Single()=="fresh","worker input resolves matching token reply and ignores stale request IDs");
                object command;Assert(input.Commands.TryTake(out command,2000)&&Json.Int(command,"id")==77,"commands remain queued while the native callback waits for tokens");
                input.Dispose();Assert(input.RequestTokens(1)==null,"stopping worker cancels further token requests");
            }
            using(var engine=new VideoProcess(self,"--fixture-sdk-error",2000)) {
                VideoException failure=null;try{await engine.Probe("unused","api.guardingvisionru.com",CancellationToken.None);}catch(VideoException e){failure=e;}
                Assert(failure!=null&&failure.SdkCode==300001&&failure.Result==-1&&failure.Operation=="live","numeric SDK error survives child-process protocol");
                Assert(!failure.Message.Contains("secret@")&&!failure.Diagnostic.Contains("secret@")&&failure.Message.Contains("разобрать"),"SDK diagnostic uses local explanation and excludes arbitrary response text");
            }
            using(var engine=new VideoProcess(self,"--fixture-late-crash",2000)) {
                var failed=new TaskCompletionSource<bool>();engine.Failed+=delegate{failed.TrySetResult(true);};
                await engine.Probe("unused","api.guardingvisionru.com",CancellationToken.None);
                Assert(await Task.WhenAny(failed.Task,Task.Delay(2000))==failed.Task,"worker crash after an acknowledged command is reported without another request");
                Assert(engine.LastExitCode==42,"closed worker pipe retains the actual numeric process exit code");
            }
            using(var engine=new VideoProcess(self,"--fixture-hang",300)) {
                bool timedOut=false;try{await engine.Probe("unused","api.guardingvisionru.com",CancellationToken.None);}catch(TimeoutException){timedOut=true;}
                Assert(timedOut&&!engine.IsRunning,"hung video process is killed at deadline without blocking caller");
            }
            using(var engine=new VideoProcess(self,"--fixture-crash",2000)) {
                bool failed=false;try{await engine.Probe("unused","api.guardingvisionru.com",CancellationToken.None);}catch(IOException){failed=true;}
                Assert(failed,"video crash is reported as an error without terminating parent");
            }
            using(var engine=new VideoProcess(self,"--fixture-archive-exit",2000)) {
                var notification=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                engine.Stage+=delegate(string stage){if(stage=="warming up")Thread.Sleep(150);};
                engine.Failed+=delegate(Exception error){notification.TrySetResult(engine.LastNativeReport);};
                IOException failure=null;
                try{await engine.Probe("unused","",CancellationToken.None);}catch(IOException error){failure=error;}
                Assert(failure!=null&&failure.Message.Contains("Запрос архива")&&failure.Message.Contains("C0000417"),
                    "worker exit retains the archive stage even when stdout is buffered");
                Assert(await Task.WhenAny(notification.Task,Task.Delay(2000))==notification.Task&&notification.Task.Result=="type: 90, code: 10253",
                    "archive failure notification includes the final SDK report");
                IOException retryFailure=null;
                try{await engine.Probe("unused","",CancellationToken.None);}catch(IOException error){retryFailure=error;}
                Assert(Object.ReferenceEquals(retryFailure,failure),"a command given to an exited worker returns its original failure");
            }
            using(var engine=new VideoProcess(self,"--fixture-archive-exit-after-return",2000)) {
                IOException failure=null;
                try{await engine.Probe("unused","",CancellationToken.None);}catch(IOException error){failure=error;}
                Assert(failure!=null&&failure.Message.Contains("NS_Play_V17 вернул 0")&&failure.Message.Contains("C0000417"),
                    "an archive exit after the SDK returned keeps the later stage and numeric result");
            }
            if(native) {
                string directory=nativeDirectory??NativeSdk.FindInstalled();Assert(!String.IsNullOrEmpty(directory),"NATIVE video component selected");
                using(var engine=new VideoProcess()){await engine.Probe(directory,"api.guardingvisionru.com",CancellationToken.None);Assert(true,"NATIVE DLL load, ABI bindings and session allocation without account credentials");}
                using(var engine=new NativeStream()) {
                    engine.Initialize(directory,Enumerable.Repeat("synthetic-test-token-only",10).ToArray());
                    Assert(ProbeNativeKey(engine,CloudClient.HashPassword("synthetic-key-234").ToUpperInvariant(),"synthetic-key-234")!=0,"NATIVE reproduces rejection of the old single-uppercase-MD5 metadata");
                    Assert(ProbeNativeKey(engine,"e1c231ba32aa39c345fd38067a9d1f7c","synthetic-key-234")==0,"NATIVE accepts the same key with the independently supplied double-MD5 verifier");
                    Assert(ProbeNativeKey(engine,StreamContext.VerificationHash("тесткод-123"),"тесткод-123")==0,"NATIVE key check accepts UTF-8 code bytes consistent with the mobile client");
                    IntPtr buffer=System.Runtime.InteropServices.Marshal.AllocHGlobal(4104);
                    try {
                        for(int i=0;i<4104;i++)System.Runtime.InteropServices.Marshal.WriteByte(buffer,i,0x5a);
                        Assert(engine.SupplyTokens(IntPtr.Zero,10,buffer,IntPtr.Zero)==0,"NATIVE callback supplies bounded synthetic token JSON");
                        Assert(Json.List(Json.Get(Json.Serializer.DeserializeObject(System.Runtime.InteropServices.Marshal.PtrToStringAnsi(buffer)),"tokenArray")).Count==10,"NATIVE callback emits expected token array");
                        Assert(System.Runtime.InteropServices.Marshal.ReadByte(buffer,4096)==0x5a,"NATIVE callback respects fixed buffer boundary");
                        Assert(engine.SupplyTokens(IntPtr.Zero,10,buffer,IntPtr.Zero)==-1,"NATIVE consumed tokens are never reused");
                        int renewals=0;engine.RenewTokens=delegate(int requested){renewals++;return Enumerable.Repeat("fresh-native-token-"+renewals,requested).ToArray();};
                        Assert(engine.SupplyTokens(IntPtr.Zero,2,buffer,IntPtr.Zero)==0&&renewals==1,"NATIVE depleted token callback requests a fresh batch");
                        Assert(engine.SupplyTokens(IntPtr.Zero,2,buffer,IntPtr.Zero)==0&&renewals==2,"NATIVE callback consumes renewed tokens once and renews again");
                        Assert(engine.SupplyTokens(IntPtr.Zero,11,buffer,IntPtr.Zero)==-1&&renewals==2,"NATIVE invalid callback count cannot trigger a cloud request");
                        engine.RenewTokens=delegate{return new string[0];};
                        Assert(engine.SupplyTokens(IntPtr.Zero,1,buffer,IntPtr.Zero)==-1,"NATIVE failed renewal returns an error instead of reusing consumed tokens");
                    }finally{System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer);}
                    VideoException failure=null;try{engine.Start(new IntPtr(1),"synthetic-test-feature","INVALID JSON","{}",null,null);}catch(VideoException e){failure=e;}
                    Assert(failure!=null&&failure.Operation=="ns-play","NATIVE nine-argument V17 ABI rejects malformed metadata before network playback");
                }
                await NativeWireTests.Run(directory,Assert);
            }
            string root=Path.Combine(Path.GetTempPath(),"VisionDesk-tests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
            try {
                AccountStoreTests.Run(Assert,root);
                string file=Path.Combine(root,"settings.bin");
                SecureStore.SaveLocal(file,"{\"areaId\":114}");SecureStore.SaveLocal(file,"{\"areaId\":314}");
                bool recovered;Assert(SecureStore.LoadLocal(file,out recovered)=="{\"areaId\":314}"&&!recovered,"DPAPI round trip");
                Assert(!Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("areaId"),"no plaintext settings at rest");
                string keyFile=Path.Combine(root,"device-codes.bin");var vault=new DeviceKeyStore(keyFile);
                vault.Save("apiirus.guardingvisionru.com","test-user","TEST00001","synthetic-camera-code");
                vault=new DeviceKeyStore(keyFile);
                Assert(vault.Get("apiirus.guardingvisionru.com","test-user","TEST00001")=="synthetic-camera-code","device code survives restart for the same account and recorder");
                Assert(vault.Get("api.guardingvisionru.com","test-user","TEST00001")=="synthetic-camera-code","the same Russian account and recorder recover a saved code across cloud host aliases");
                Assert(vault.Get("apiirus.guardingvisionru.com","other-user","TEST00001")==""&&vault.Get("apiieu.guardingvision.com","test-user","TEST00001")==""&&vault.Get("apiirus.guardingvisionru.com","test-user","TEST00002")=="","codes are isolated by account, cloud and device");
                string raw=Encoding.UTF8.GetString(File.ReadAllBytes(keyFile));Assert(!raw.Contains("synthetic-camera-code")&&!raw.Contains("TEST00001")&&!raw.Contains("test-user"),"device code and device identity are encrypted at rest");
                vault.Save("apiirus.guardingvisionru.com","test-user","TEST00002","second-test-code");
                Assert(!File.Exists(keyFile+".bak"),"code updates do not create stale backup copies");
                vault.Forget("api.guardingvisionru.com","test-user","TEST00001");vault=new DeviceKeyStore(keyFile);
                Assert(vault.Get("apiirus.guardingvisionru.com","test-user","TEST00001")==""&&vault.Get("apiirus.guardingvisionru.com","test-user","TEST00002")=="second-test-code","forget removes one device without losing another");
                vault.Forget("apiirus.guardingvisionru.com","test-user","TEST00002");Assert(!File.Exists(keyFile)&&!File.Exists(keyFile+".bak"),"forget final device leaves no code file or backup");
                SecureStore.SaveLocal(keyFile,"[]",false);Throws(()=>new DeviceKeyStore(keyFile),"malformed code storage is not silently replaced");
                File.WriteAllBytes(file,new byte[]{1,2,3});
                Assert(SecureStore.LoadLocal(file,out recovered)=="{\"areaId\":114}"&&recovered,"recover last valid atomic backup");
                string pass="test passphrase only 2026";byte[] backup=SecureStore.Export("{\"areaId\":114}",pass);
                Assert(SecureStore.Import(backup,pass)=="{\"areaId\":114}","portable authenticated backup round trip");
                byte[] altered=(byte[])backup.Clone();altered[40]^=1;
                Throws(()=>SecureStore.Import(altered,pass),"reject tampered ciphertext before decryption");
                Throws(()=>SecureStore.Import(backup,"wrong passphrase"),"reject incorrect backup passphrase");
                Throws(()=>SecureStore.Export("{}","short"),"reject weak backup passphrase");
                Throws(()=>SecureStore.Import(new byte[20],pass),"reject truncated backup");
                Assert(!backup.SequenceEqual(SecureStore.Export("{\"areaId\":114}",pass)),"fresh salt and IV per backup");
            } finally {Directory.Delete(root,true);}
            if(online) using(var client=new CloudClient(Guid.NewGuid().ToString())) {
                var countries=await client.Countries(CancellationToken.None);Assert(countries.Any(c=>c.Id==114),"LIVE public API returns Russia");
                await client.SelectArea(114,CancellationToken.None);Assert(client.Host=="api.guardingvisionru.com","LIVE Russia selects separate cloud root");var russianCountries=await client.Countries(CancellationToken.None);Assert(russianCountries.Any(c=>c.Id==114),"LIVE Russian public API over verified HTTPS");
                Assert(!client.IsLoggedIn,"LIVE smoke test sends no account credentials");
            }
        }
        sealed class RedirectHandler:HttpMessageHandler {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken) {var r=new HttpResponseMessage(HttpStatusCode.Redirect);r.Headers.Location=new Uri("https://example.invalid/");return Task.FromResult(r);}
        }
        sealed class FixtureReader:TextReader {
            internal readonly System.Collections.Concurrent.BlockingCollection<string> Lines=new System.Collections.Concurrent.BlockingCollection<string>();
            public override string ReadLine(){try{return Lines.Take();}catch(InvalidOperationException){return null;}}
            protected override void Dispose(bool disposing){Lines.CompleteAdding();base.Dispose(disposing);}
        }
        sealed class RoutingHandler:HttpMessageHandler {
            readonly string mode;public int Calls;
            public RoutingHandler(string scenario){mode=scenario;}
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel) {
                Calls++;string body=await request.Content.ReadAsStringAsync();
                Assert(request.RequestUri.AbsolutePath=="/v3/users/login/v2","routing performs login only");
                Assert(request.Headers.GetValues("appId").Single()=="GuardingVision"&&request.Headers.GetValues("featureCode").Single()==CloudClient.HashPassword("test"),"observed app namespace and device identity headers");
                string initial=mode=="russia"?"api.guardingvisionru.com":"api.guardingvision.com";
                string target=mode=="russia"?"apiirus.guardingvisionru.com":"apiieu.guardingvision.com";
                Assert(request.RequestUri.Host==(Calls==1?initial:target),"credential destination on route step "+Calls);
                Assert(request.Headers.GetValues("appChannel").Single()=="unkown"&&request.Headers.GetValues("clientNo").Single()=="","distribution channel is separate from installation identity");
                Assert(body.Contains("featureCode="+CloudClient.HashPassword("test")),"same 32-character installation ID in body and header");
                Assert(body.Contains("account=test%40example.invalid")&&body.Contains("password=5f4dcc3b5aa765d61d8327deb882cf99"),"mobile account and password normalization");
                Assert(!body.Contains("bizType=")&&!body.Contains("imageCode=")&&!body.Contains("smsCode="),"absent optional challenges are omitted as in Retrofit");
                Assert(body.Contains(Calls==1?"redirect=&":"redirect=1&"),"redirect flag on route step "+Calls);
                string json;
                if(mode=="rejected")json="{\"meta\":{\"code\":9999}}";
                else if(Calls==1||mode=="repeat")json="{\"meta\":{\"code\":101100},\"loginArea\":{\"apiDomain\":\""+(mode=="untrusted"?"api.guardingvision.com.evil.invalid":target)+"\",\"areaId\":114}}";
                else json="{\"meta\":{\"code\":200},\"loginSession\":{\"sessionId\":\"test-session-only\"},\"loginArea\":{\"apiDomain\":\""+target+"\",\"areaId\":114}}";
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(json,Encoding.UTF8,"application/json")};
            }
        }
        sealed class ScenarioHandler:HttpMessageHandler {
            public int Calls;
            public int RequestTokenCount=10;
            public bool ShortTokens;
            public bool InvalidVtm;
            public int TokenRequests;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel) {
                Calls++;string path=request.RequestUri.AbsolutePath;string body=request.Content==null?"":await request.Content.ReadAsStringAsync();
                Assert(request.RequestUri.Scheme=="https","HTTPS request "+Calls);
                if(path.Contains("login/v2")){
                    Assert(!body.Contains("password=password")&&body.Contains("5f4dcc3b5aa765d61d8327deb882cf99"),"login request uses observed form encoding");
                    Assert(!request.Headers.Contains("sessionId"),"no session on login request");
                }
                if(path.Contains("userdevices")||path.Contains("configurations")||path.Contains("streaming")||path.Contains("token/get")||request.Method==HttpMethod.Delete)Assert(request.Headers.GetValues("sessionId").Single()=="test-session-only","session header on authorized request");
                string json;
                switch(path) {
                    case "/api/area/list":json="{\"resultCode\":\"0\",\"areas\":\"[{\\\"id\\\":114,\\\"name\\\":\\\"Russia\\\"}]\"}";break;
                    case "/api/area/domain":json="{\"resultCode\":\"0\",\"domain\":\"apiieu.guardingvision.com\"}";break;
                    case "/v3/users/login/v2":json="{\"meta\":{\"code\":200},\"loginSession\":{\"sessionId\":\"test-session-only\"},\"loginArea\":{\"apiDomain\":\"apiieu.guardingvision.com\",\"areaId\":114},\"loginUser\":{\"username\":\"Test\",\"userId\":\"test-user\"}}";break;
                    case "/v3/userdevices/v1/devices/pagelist":json="{\"meta\":{\"code\":200},\"deviceInfos\":[{\"deviceSerial\":\"TEST00001\",\"name\":\"Test device\",\"casIp\":\"cas.example.invalid\",\"casPort\":8666}],\"statusInfos\":{\"TEST00001\":{\"isEncrypt\":0}},\"connectionInfos\":{\"TEST00001\":{\"netCmdPort\":8000}}}";break;
                    case "/v3/configurations/system/info":Assert(request.Method==HttpMethod.Get,"server metadata uses observed GET endpoint");json="{\"meta\":{\"code\":200},\"systemConfigInfo\":{\"stun1Addr\":\"stun.example.invalid\",\"stun1Port\":6001}}";break;
                    case "/v3/streaming/vtm/TEST00001/2":Assert(request.Method==HttpMethod.Get,"VTM routing uses observed per-device and per-channel GET endpoint");json=InvalidVtm?"{\"meta\":{\"code\":200}}":"{\"meta\":{\"code\":200},\"streamServerConfig\":{\"domain\":\"vtm.example.invalid\",\"externalIp\":\"192.0.2.1\",\"port\":8555}}";break;
                    case "/api/user/token/get":TokenRequests++;Assert(request.Method==HttpMethod.Post&&body.Contains("count="+RequestTokenCount)&&body.Contains("featureCode="),"play tokens use observed bounded POST form");Assert(body.Contains("sessionId=test-session-only")&&body.Contains("clientType=57")&&body.Contains("areaId=114")&&body.Contains("clientVersion=5.1.3.0707"),"legacy token endpoint receives authorization and metadata in the form body");Assert(!body.Contains("accessToken")&&!body.Contains("appKey"),"account session is never substituted for an OpenSDK token");json=Json.Serializer.Serialize(new{resultCode="0",tokenArray=Enumerable.Repeat("test-play-token-only",ShortTokens?1:RequestTokenCount).ToArray()});break;
                    case "/v3/userdevices/v1/cameras/info":json="{\"meta\":{\"code\":200},\"cameraInfos\":[{\"deviceSerial\":\"TEST00001\",\"cameraName\":\"Test Camera\",\"channelNo\":2}]}";break;
                    case "/v3/users/logout/v2":json="{\"meta\":{\"code\":200}}";break;
                    default:throw new InvalidOperationException("Unexpected mock endpoint");
                }
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(json,Encoding.UTF8,"application/json")};
            }
        }
    }
}
