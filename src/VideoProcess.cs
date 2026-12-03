using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace VisionDesk {
    // The native engine is deliberately isolated from the account/UI process.
    // Credentials are passed through inherited anonymous pipes, never argv/files.
    public sealed class VideoProcess : IDisposable {
        Process process;
        readonly object gate=new object();
        static readonly object runtimeFiles=new object();
        readonly SemaphoreSlim writeGate=new SemaphoreSlim(1,1);
        readonly Dictionary<int,TaskCompletionSource<object>> replies=new Dictionary<int,TaskCompletionSource<object>>();
        readonly TaskCompletionSource<bool> outputDrained=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int nextId;
        volatile bool disposed;
        Exception terminalError;
        readonly CancellationTokenSource tokenLifetime=new CancellationTokenSource();
        internal Func<int,CancellationToken,Task<string[]>> RenewTokens;
        public string LastTokenError {get;private set;}
        internal CloudException TokenAccessDenial {get;private set;}
        long lastFrameTick;
        public TimeSpan FrameAge {get{long at=Interlocked.Read(ref lastFrameTick);return at==0?TimeSpan.MaxValue:TimeSpan.FromSeconds(Math.Max(0,(Stopwatch.GetTimestamp()-at)/(double)Stopwatch.Frequency));}}
        internal void ObserveFrameActivity(){Interlocked.Exchange(ref lastFrameTick,Stopwatch.GetTimestamp());}
        readonly string workerExecutable,workerArguments;
        readonly int testDeadline;
        public VideoProcess():this(Assembly.GetExecutingAssembly().Location,"--video-worker",0){}
        internal VideoProcess(string executable,string arguments,int deadline) {workerExecutable=executable;workerArguments=arguments;testDeadline=deadline;}
        public event Action<uint,uint> Message;
        public event Action<string> Stage;
        public event Action<Exception> Failed;
        public event Action<int,int> PictureSize;
        public event Action FirstFrame;
        public event Action<string> FrameError;
        internal int LastFrameErrorCode {get;private set;}
        internal event Action<uint,uint> NativeReport;
        internal event Action<int,int> FirstPacket;
        public string LastStage {get;private set;}
        public string LastNativeReport {get;private set;}
        public int? LastExitCode {get;private set;}
        public bool IsRunning {get{return !disposed&&process!=null&&!process.HasExited;}}
        static string Encode(object value){return new JavaScriptSerializer().Serialize(value);}
        void EnsureStarted() {
            if(disposed)throw new ObjectDisposedException("VideoProcess");
            if(process!=null)return;
            var info=new ProcessStartInfo(workerExecutable,workerArguments) {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,
                WorkingDirectory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VisionDesk","VideoRuntime")
            };
            // Multiple cells can warm up together. Do not rewrite a shared
            // logging configuration while another worker is reading it.
            lock(runtimeFiles){Directory.CreateDirectory(info.WorkingDirectory);string target=Path.Combine(info.WorkingDirectory,"log4cxx.properties");string source=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"log4cxx.properties");if(!File.Exists(target)||File.ReadAllText(target)!=File.ReadAllText(source))File.Copy(source,target,true);}
            process=new Process {StartInfo=info,EnableRaisingEvents=true};
            process.Exited+=OnProcessExited;
            if(!process.Start())throw new IOException("Не удалось запустить видеодвижок.");
            // Vendor diagnostics are not copied to application logs or UI.
            process.ErrorDataReceived+=delegate {};process.BeginErrorReadLine();
            Task.Run((Func<Task>)ReadReplies);
        }
        async void OnProcessExited(object sender,EventArgs args) {
            if(disposed)return;
            int code;
            try{code=((Process)sender).ExitCode;}
            catch(InvalidOperationException){return;}
            // The process can exit while its final stage and SDK report are still in stdout.
            await Task.WhenAny(outputDrained.Task,Task.Delay(500)).ConfigureAwait(false);
            UnexpectedExit(new IOException(ExitDescription(code,LastStage)),code);
        }
        async Task ReadReplies() {
            try {
                string line;
                while((line=await process.StandardOutput.ReadLineAsync().ConfigureAwait(false))!=null) {
                    if(line.Length>32768)throw new InvalidDataException("Неверный ответ видеодвижка.");
                    object response;try{response=new JavaScriptSerializer().DeserializeObject(line);}catch{continue;}
                    if(Json.Text(response,"kind")=="token-request") {QueueTokens(response);continue;}
                    if(Json.Text(response,"kind")=="frame-pulse"){ObserveFrameActivity();continue;}
                    if(Json.Text(response,"kind")=="first-frame"){ObserveFrameActivity();var handler=FirstFrame;if(handler!=null)handler();continue;}
                    if(Json.Text(response,"kind")=="first-packet"){ObserveFrameActivity();var handler=FirstPacket;if(handler!=null)handler(Json.Int(response,"type"),Json.Int(response,"bytes"));continue;}
                    if(Json.Text(response,"kind")=="picture-size"){var handler=PictureSize;if(handler!=null)handler(Json.Int(response,"width"),Json.Int(response,"height"));continue;}
                    if(Json.Text(response,"kind")=="frame-error"){
                        LastFrameErrorCode=Json.Int(response,"code");
                        var handler=FrameError;if(handler!=null)handler(Json.Text(response,"message","Не удалось подключить выдачу кадров. Код SDK: "+LastFrameErrorCode));continue;
                    }
                    if(Json.Text(response,"kind")=="stage") {LastStage=Json.Text(response,"name");var handler=Stage;if(handler!=null)handler(LastStage);continue;}
                    if(Json.Text(response,"kind")=="native-report"){
                        uint type=unchecked((uint)Json.Int(response,"type")),code=unchecked((uint)Json.Int(response,"code"));
                        LastNativeReport="type: "+type+", code: "+code;
                        var report=NativeReport;if(report!=null)report(type,code);continue;
                    }
                    if(Json.Text(response,"kind")=="event") {var handler=Message;if(handler!=null)handler((uint)Json.Int(response,"type"),(uint)Json.Int(response,"code"));continue;}
                    int id=Json.Int(response,"id");TaskCompletionSource<object> completion;
                    lock(gate){if(!replies.TryGetValue(id,out completion))continue;replies.Remove(id);}
                    string error=Json.Text(response,"error");
                    if(error.Length>0)completion.TrySetException(Json.Text(response,"errorKind")=="sdk"?new VideoException(Json.Text(response,"operation"),Json.Int(response,"sdkCode"),Json.Int(response,"result")):(Exception)new InvalidOperationException(error));else completion.TrySetResult(response);
                }
            }catch(Exception){/* A failed output stream follows the same path as EOF. */}
            finally{outputDrained.TrySetResult(true);}
            if(disposed)return;
            // EOF can also happen while the process is still running. Give an
            // exiting process time to publish its code before reporting a pipe failure.
            try{if(process.WaitForExit(250))return;}
            catch(InvalidOperationException){if(disposed)return;}
            UnexpectedExit(new IOException("Потеряна связь с видеодвижком."));
        }
        internal static string ExitDescription(int? code,string stage){
            if(unchecked((uint)code.GetValueOrDefault())==0xC0000417)
                return "Видеокомпонент аварийно завершился на этапе «"+stage+"» (C0000417). Нажмите «Копировать код» для диагностики.";
            return "Видеодвижок завершился на этапе «"+stage+"»."+(code.HasValue?" Код процесса: "+code.Value.ToString("X8")+".":"")+" Аккаунт остаётся подключён.";
        }
        void UnexpectedExit(Exception error,int? code=null){
            lock(gate){
                if(disposed||terminalError!=null)return;
                terminalError=error;
                LastExitCode=code;
                FailReplies(error);
            }
            var handler=Failed;if(handler!=null)handler(error);
        }
        void FailReplies(Exception error) {foreach(var reply in replies.Values)reply.TrySetException(error);replies.Clear();}
        void QueueTokens(object request){Task.Run(()=>RefreshTokens(request));}
        async Task WritePacket(object packet,CancellationToken cancel) {
            byte[] bytes=Encoding.UTF8.GetBytes(Encode(packet)+"\n");
            try{
                await writeGate.WaitAsync(cancel).ConfigureAwait(false);
                try{
                    cancel.ThrowIfCancellationRequested();
                    var input=process.StandardInput.BaseStream;
                    await input.WriteAsync(bytes,0,bytes.Length,cancel).ConfigureAwait(false);
                    await input.FlushAsync(cancel).ConfigureAwait(false);
                }finally{writeGate.Release();}
            }finally{Array.Clear(bytes,0,bytes.Length);}
        }
        async Task RefreshTokens(object request) {
            string[] values=null;
            try {
                int count=Json.Int(request,"count");
                if(count<1||count>10||RenewTokens==null)throw new InvalidOperationException();
                using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(tokenLifetime.Token)) {
                    deadline.CancelAfter(5000);
                    values=await RenewTokens(count,deadline.Token).ConfigureAwait(false);
                    LastTokenError=null;
                    TokenAccessDenial=null;
                }
            }catch(Exception e){
                var cloud=e as CloudException;
                if(cloud!=null&&cloud.IsAccessDenied)TokenAccessDenial=cloud;
                LastTokenError=cloud==null?e.GetType().Name:cloud.Diagnostic;
            }
            try {if(!disposed)await WritePacket(new {op="tokens",tokenRequestId=Json.Int(request,"tokenRequestId"),tokens=values??new string[0]},tokenLifetime.Token).ConfigureAwait(false);}
            catch(Exception){/* A stopped worker no longer needs the response. */}
            finally{if(values!=null)Array.Clear(values,0,values.Length);}
        }
        async Task<object> Request(string op,IDictionary<string,object> args,CancellationToken cancel,int timeoutMs=12000) {
            EnsureStarted();int id=Interlocked.Increment(ref nextId);
            var completion=new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock(gate){
                if(disposed)throw new ObjectDisposedException("VideoProcess");
                if(terminalError!=null)throw terminalError;
                replies.Add(id,completion);
            }
            try {
                IOException writeError=null;
                try{await WritePacket(new {id=id,op=op,args=args},cancel).ConfigureAwait(false);}
                catch(IOException error){writeError=error;}
                if(writeError!=null){
                    // Prefer the worker's exit status when stdin closes while a command is sent.
                    var finished=await Task.WhenAny(completion.Task,Task.Delay(650,cancel)).ConfigureAwait(false);
                    cancel.ThrowIfCancellationRequested();
                    if(finished==completion.Task)return await completion.Task.ConfigureAwait(false);
                    throw writeError;
                }
                Task timeout=Task.Delay(testDeadline>0?Math.Min(timeoutMs,testDeadline):timeoutMs,cancel);
                if(await Task.WhenAny(completion.Task,timeout).ConfigureAwait(false)!=completion.Task){Dispose();cancel.ThrowIfCancellationRequested();throw new TimeoutException("Видеодвижок остановлен по таймауту на этапе «"+LastStage+"». Основное окно продолжает работать.");}
                return await completion.Task.ConfigureAwait(false);
            }finally{lock(gate){replies.Remove(id);}}
        }
        public Task Probe(string directory,string host,CancellationToken cancel) {return Request("probe",new Dictionary<string,object>{{"directory",directory},{"host",host}},cancel);}
        public Task Start(string directory,StreamContext context,IntPtr window,Camera camera,string key,DateTime? from,DateTime? until,CancellationToken cancel,string clipPath=null,string encoder=null) {
            return StartStream(directory,context,window,camera,key,from,until,cancel,clipPath,encoder,null);
        }
        internal Task DownloadArchive(string directory,StreamContext context,Camera camera,string key,ArchiveRange range,string rawPath,CancellationToken cancel){
            return StartStream(directory,context,IntPtr.Zero,camera,key,range.From,range.Until,cancel,null,null,rawPath);
        }
        internal Task RecordArchive(string directory,StreamContext context,IntPtr window,Camera camera,string key,ArchiveRange range,string path,bool decoded,CancellationToken cancel){
            return StartStream(directory,context,window,camera,key,range.From,range.Until,cancel,path,decoded?"sdk-decoded":"sdk-mux",null);
        }
        Task StartStream(string directory,StreamContext context,IntPtr window,Camera camera,string key,DateTime? from,DateTime? until,CancellationToken cancel,string clipPath,string encoder,string rawPath) {
            if(from.HasValue!=until.HasValue)throw new ArgumentException("Укажите обе границы архива.");
            var utc=from.HasValue?new ArchiveRange(from.Value,until.Value).ToTransportUtc(camera):null;
            return Request("start",new Dictionary<string,object>{{"directory",directory},{"feature",context.FeatureCode},{"tokens",context.Tokens},{"window",window.ToInt64().ToString()},
                {"device",Encode(context.DeviceParameters(camera,key))},{"server",Encode(context.ServerParameters())},
                {"from",ArchiveRange.WorkerTime(from)},{"until",ArchiveRange.WorkerTime(until)},
                {"fromUtc",ArchiveRange.WorkerTime(utc==null?(DateTime?)null:utc.From)},{"untilUtc",ArchiveRange.WorkerTime(utc==null?(DateTime?)null:utc.Until)},
                {"clip",clipPath??""},{"encoder",encoder??""},{"rawArchive",rawPath??""}},cancel,18000);
        }
        internal Task FinishClip(CancellationToken cancel){
            return Request("finish-clip",null,cancel,23000);
        }
        public Task Sound(bool enabled,CancellationToken cancel){return Request("sound",new Dictionary<string,object>{{"enabled",enabled}},cancel);}
        public Task Capture(string path,CancellationToken cancel){return Request("capture",new Dictionary<string,object>{{"path",path}},cancel);}
        public async Task<string> FrameStream(bool enabled,CancellationToken cancel){var response=await Request("frames",new Dictionary<string,object>{{"enabled",enabled}},cancel).ConfigureAwait(false);return Json.Text(response,"url");}
        public Task Ptz(string serial,int channel,int command,bool start,CancellationToken cancel){return Request("ptz",new Dictionary<string,object>{{"serial",serial},{"channel",channel},{"command",command},{"start",start}},cancel,4000);}
        public void Dispose() {
            if(disposed)return;disposed=true;
            tokenLifetime.Cancel();
            lock(gate){FailReplies(new OperationCanceledException("Видеодвижок остановлен."));}
            var p=process;
            if(p!=null) {
                try{p.StandardInput.Close();}catch{}
                try{if(!p.HasExited)p.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
                // Do not wait for a native stop/finalizer on the UI thread.
                Task.Run(delegate {try{p.WaitForExit(2500);}catch(InvalidOperationException){}finally{p.Dispose();}});
            }
        }
    }
    public static class VideoWorker {
        static readonly object outputGate=new object();
        static void Send(object value){lock(outputGate){Console.Out.WriteLine(new JavaScriptSerializer().Serialize(value));Console.Out.Flush();}}
        public static void Run() {
            // A GUI executable has no console code page. Use the redirected pipe
            // streams directly; setting Console.OutputEncoding throws on Windows.
            Console.SetIn(new StreamReader(Console.OpenStandardInput(),new UTF8Encoding(false)));
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true});
            NativeStream sdk=null;
            FramePublisher publisher=null;
            ArchiveClipWriter clip=null;
            ArchivePacketWriter raw=null;
            ArchiveDecodedWriter decoded=null;
            string loadedDirectory=null;
            string savePath=null;
            bool saving=false;
            StreamWriter frameTimes=null;
            var frameTimesGate=new object();
            Action closeFrameTimes=delegate{
                lock(frameTimesGate){if(frameTimes!=null){frameTimes.Dispose();frameTimes=null;}}
            };
            long lastPulse=0;
            using(var input=new VideoWorkerInput(Console.In,Send))try {
                foreach(object request in input.Commands.GetConsumingEnumerable()) {
                    int id=Json.Int(request,"id");var a=Json.Get(request,"args");string op=Json.Text(request,"op");
                    try {
                        switch(op) {
                            case "probe":case "start":
                                var tokens=Json.List(Json.Get(a,"tokens"));var values=new string[tokens.Count];for(int n=0;n<values.Length;n++)values[n]=Convert.ToString(tokens[n]);
                                string directory=Json.Text(a,"directory");
                                if(sdk==null||!String.Equals(directory,loadedDirectory,StringComparison.OrdinalIgnoreCase)) {
                                    if(sdk!=null)sdk.Dispose();sdk=new NativeStream();
                                    sdk.Stage+=delegate(string name){Send(new {kind="stage",name=name});};sdk.Report+=delegate(uint type,uint code){Send(new {kind="native-report",type=type,code=code});};
                                    sdk.Message+=delegate(uint type,uint code){if(type==3&&Volatile.Read(ref raw)==null)try{input.Commands.Add(new Dictionary<string,object>{{"op","attach-display"}});}catch(InvalidOperationException){}Send(new {kind="event",type=type,code=code});};
                                    sdk.PictureSize=delegate(int width,int height){Send(new {kind="picture-size",width=width,height=height});};
                                    sdk.FirstFrame=delegate{
                                        Send(new{kind="first-frame"});
                                        if(savePath!=null&&decoded==null)try{input.Commands.Add(new Dictionary<string,object>{{"op","attach-record"}});}catch(InvalidOperationException){}
                                    };
                                    sdk.Frame=delegate(IntPtr data,int size,int width,int height,int type){
                                        long now=Stopwatch.GetTimestamp(),previousPulse=Interlocked.Read(ref lastPulse);
                                        if(now-previousPulse>=Stopwatch.Frequency&&Interlocked.CompareExchange(ref lastPulse,now,previousPulse)==previousPulse)Send(new{kind="frame-pulse"});
                                        var output=Volatile.Read(ref publisher);
                                        if(output!=null)output.Offer(data,size,width,height,type);
                                        var recording=Volatile.Read(ref clip);
                                        if(recording!=null)recording.Offer(data,size,width,height,type);
                                    };
                                    sdk.RenewTokens=input.RequestTokens;
                                    sdk.Initialize(directory,values);loadedDirectory=directory;
                                }else sdk.SetTokens(values);
                                Array.Clear(values,0,values.Length);
                                if(op=="probe")sdk.Probe();
                                else {
                                    var range=ArchiveRange.ParseWorker(Json.Text(a,"from"),Json.Text(a,"until"));
                                    var utc=ArchiveRange.ParseWorker(Json.Text(a,"fromUtc"),Json.Text(a,"untilUtc"));
                                    if((range==null)!=(utc==null))throw new ArgumentException("Для архива нужны обе границы в UTC.");
                                    string rawPath=Json.Text(a,"rawArchive");
                                    if(rawPath.Length>0){
                                        if(utc==null||raw!=null)throw new ArgumentException("Нужен новый сеанс с заданным интервалом архива.");
                                        raw=new ArchivePacketWriter(rawPath);
                                        sdk.Download(Json.Text(a,"feature"),Json.Text(a,"device"),Json.Text(a,"server"),utc,delegate(IntPtr data,int bytes,int kind){
                                            if(raw.Append(data,bytes))Send(new{kind="first-packet",type=kind,bytes=bytes});
                                            long now=Stopwatch.GetTimestamp(),previousPacket=Interlocked.Read(ref lastPulse);
                                            if(now-previousPacket>=Stopwatch.Frequency&&Interlocked.CompareExchange(ref lastPulse,now,previousPacket)==previousPacket)Send(new{kind="frame-pulse"});
                                        });
                                        break;
                                    }
                                    long handle;if(!Int64.TryParse(Json.Text(a,"window"),out handle)||handle==0)throw new ArgumentException("Не задано окно видео.");
                                    string clipPath=Json.Text(a,"clip");
                                    if(clipPath.Length>0&&range==null)throw new ArgumentException("Сначала укажите интервал архива.");
                                    string mode=Json.Text(a,"encoder");
                                    if(mode=="sdk-mux"||mode=="sdk-decoded"){
                                        savePath=clipPath;
                                        if(mode=="sdk-decoded"){
                                            decoded=new ArchiveDecodedWriter(ArchiveClipWriter.FindEncoder(),savePath);
                                            sdk.ArchiveFrame=decoded.Offer;
                                            Send(new{kind="stage",name="Сохранение декодированных кадров архива"});
                                        }
                                        lock(frameTimesGate){
                                            frameTimes=new StreamWriter(new FileStream(savePath+".pts.csv",FileMode.CreateNew,FileAccess.Write,FileShare.Read),new UTF8Encoding(false));
                                            frameTimes.WriteLine("sdk_timestamp");
                                        }
                                        sdk.FrameTimestamp=delegate(int stamp){
                                            lock(frameTimesGate){
                                                if(frameTimes!=null)frameTimes.WriteLine(stamp.ToString(System.Globalization.CultureInfo.InvariantCulture));
                                            }
                                        };
                                        clipPath="";
                                    }
                                    var previousClip=Interlocked.Exchange(ref clip,clipPath.Length==0?null:new ArchiveClipWriter(mode,clipPath));
                                    if(previousClip!=null)previousClip.Dispose();
                                    sdk.Start(new IntPtr(handle),Json.Text(a,"feature"),Json.Text(a,"device"),Json.Text(a,"server"),
                                        utc==null?(DateTime?)null:utc.From,utc==null?(DateTime?)null:utc.Until);
                                }break;
                            case "attach-display":
                                try{
                                    if(sdk!=null){
                                        Send(new{kind="stage",name="Подключение вывода кадров"});
                                        sdk.AttachDisplay();
                                    }
                                }catch(VideoException error){Send(new {kind="frame-error",code=error.SdkCode});}
                                continue;
                            case "attach-record":
                                try{
                                    if(sdk!=null&&savePath!=null&&!saving){
                                        Send(new{kind="stage",name="Сохранение исходного видео средствами SDK"});
                                        sdk.StartSave(savePath);
                                        saving=true;
                                    }
                                }catch(VideoException error){Send(new{kind="frame-error",code=error.SdkCode});}
                                continue;
                            case "frames":
                                var previous=Interlocked.Exchange(ref publisher,null);if(previous!=null)previous.Dispose();
                                if(Json.Text(a,"enabled")=="True") {if(sdk==null)throw new InvalidOperationException("Сначала запустите видео.");sdk.AttachDisplay();var next=new FramePublisher();next.Failed=delegate(string error){Send(new {kind="frame-error",message=error});};Volatile.Write(ref publisher,next);}
                                Send(new {id=id,url=publisher==null?"":publisher.Url});continue;
                            case "sound":if(sdk!=null)sdk.Sound(Json.Text(a,"enabled")=="True");break;
                            case "finish-clip":
                                if(decoded!=null){decoded.Finish();closeFrameTimes();}
                                else if(saving){
                                    try{sdk.StopSave();}
                                    catch(VideoException error){
                                        // Archive EOF can close the SDK recording before this command runs.
                                        if(error.SdkCode!=0)throw;
                                        using(var finishedFile=File.Open(savePath,FileMode.Open,FileAccess.Read,FileShare.Read)){
                                            if(finishedFile.Length==0)throw;
                                        }
                                        Send(new{kind="stage",name="SDK уже закрыл файл архива"});
                                    }
                                    saving=false;
                                    closeFrameTimes();
                                }
                                else if(raw!=null)raw.Finish();
                                else using(var recording=Interlocked.Exchange(ref clip,null)){
                                    if(recording==null)throw new InvalidOperationException("Сохранение архива не запущено.");
                                    recording.Finish();
                                }
                                break;
                            case "capture":if(sdk==null)throw new InvalidOperationException("Видео не запущено.");sdk.Capture(Json.Text(a,"path"));break;
                            case "ptz":if(sdk!=null)sdk.Ptz(Json.Text(a,"serial"),Json.Int(a,"channel"),Json.Int(a,"command"),Json.Text(a,"start")=="True");break;
                            default:throw new InvalidOperationException("Неизвестная команда видеодвижка.");
                        }
                        Send(new {id=id});
                    }catch(VideoException e){Send(new {id=id,errorKind="sdk",error="SDK error",operation=e.Operation,sdkCode=e.SdkCode,result=e.Result});}
                    catch(Exception e){Send(new {id=id,error=e is DllNotFoundException?"Не найдена зависимость видеобиблиотеки. Нужна полная установка компонента.":e.Message});}
                }
            }finally{input.Dispose();if(clip!=null)clip.Dispose();if(publisher!=null)publisher.Dispose();try{if(sdk!=null)sdk.Dispose();}finally{closeFrameTimes();if(raw!=null)raw.Dispose();if(decoded!=null)decoded.Dispose();}}
        }
    }
}
