using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace VisionDesk {
    // Experimental Win32 NetStream V17 bridge. No OpenSDK AppKey, account
    // session, HTTP requests, or extracted vendor credentials are used here.
    internal sealed class NativeStream : IDisposable {
        [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetDefaultDllDirectories(uint flags);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr AddDllDirectory(string path);
        [DllImport("kernel32.dll")]static extern bool RemoveDllDirectory(IntPtr cookie);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr LoadLibraryEx(string path,IntPtr file,uint flags);
        [DllImport("kernel32.dll",CharSet=CharSet.Ansi)]static extern IntPtr GetProcAddress(IntPtr module,string name);
        [DllImport("kernel32.dll")]static extern bool FreeLibrary(IntPtr module);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int InitFn(string directory);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int SimpleFn();
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int SessionFn(int session);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int PlayFn(int session,IntPtr window,[MarshalAs(UnmanagedType.LPUTF8Str)]string feature,int type,[MarshalAs(UnmanagedType.LPUTF8Str)]string device,[MarshalAs(UnmanagedType.LPUTF8Str)]string server,[MarshalAs(UnmanagedType.LPUTF8Str)]string from,[MarshalAs(UnmanagedType.LPUTF8Str)]string until,int stream);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void MessageFn(int session,uint type,uint code,IntPtr info,IntPtr user);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int MessageHandlerFn(MessageFn callback,IntPtr user);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int TokensFn(IntPtr clientSession,int count,IntPtr output,IntPtr user);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int TokensHandlerFn(TokensFn callback,IntPtr user);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int CaptureFn(int session,string path);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void DisplayFn(int session,IntPtr data,int size,int width,int height,int stamp,int type,IntPtr user);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int DisplayHandlerFn(int session,DisplayFn callback,IntPtr user);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate void DataFn(int session,IntPtr user,int type,IntPtr data,int size);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int DataHandlerFn(int session,DataFn callback,IntPtr user);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int SaveFn(int session,[MarshalAs(UnmanagedType.LPUTF8Str)]string path,int format);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int BufferFn(int frames);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int SizeFn(int session,out int width,out int height);
        IntPtr module,cookie;
        bool initialized;
        int session=-1;
        SimpleFn fini,lastError,alloc;
        SessionFn free,stop,soundOn,soundOff;
        PlayFn play;
        CaptureFn capture;
        MessageFn callback;
        TokensFn tokenCallback;
        DisplayFn displayCallback;
        DataFn dataCallback;
        DisplayHandlerFn setDisplay;
        SizeFn getPictureSize;
        internal Action<int,int> PictureSize;
        internal Action FirstFrame;
        internal Action<IntPtr,int,int,int,int> Frame;
        internal Action<int> FrameTimestamp;
        internal Action<IntPtr,int,int,int,int,int> ArchiveFrame;
        int pictureWidth,pictureHeight;
        bool hasFrame;
        string[] tokens;
        internal Func<int,string[]> RenewTokens;
        readonly object tokenGate=new object();
        public event Action<uint,uint> Message;
        public event Action<uint,uint> Report;
        public event Action<string> Stage;
        void Progress(string stage){var h=Stage;if(h!=null)h(stage);}
        T Bind<T>(string name)where T:class {IntPtr p=GetProcAddress(module,name);if(p==IntPtr.Zero)throw new NotSupportedException("Видеокомпонент не поддерживает "+name);return Marshal.GetDelegateForFunctionPointer(p,typeof(T))as T;}
        void Check(string operation,int result){if(result!=0)throw new VideoException("ns-"+operation,lastError(),result);}
        public void Initialize(string directory,string[] playTokens) {
            Progress("Загрузка движка NetStream");
            if(IntPtr.Size!=4)throw new NotSupportedException("Видеокомпонент требует x86.");
            string file=Path.GetFullPath(Path.Combine(directory,"NetStream.dll"));
            if(!File.Exists(file))throw new FileNotFoundException("В выбранной папке отсутствует NetStream.dll.");
            // This private ABI has only been checked against this exact build.
            using(var sha=SHA256.Create())using(var input=File.OpenRead(file))
                if(BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant()!="92964559f335d0fca1c0411977ec40f5633b739eeee368d9f18cf9c969ec9d32")
                    throw new NotSupportedException("Версия NetStream не проверена с этим адаптером. Нужен совместимый компонент Guarding Vision 3.11.0.50.");
            if(!SetDefaultDllDirectories(0x1000))throw new InvalidOperationException("Не удалось настроить загрузку видеокомпонента.");
            cookie=AddDllDirectory(Path.GetDirectoryName(file));if(cookie==IntPtr.Zero)throw new InvalidOperationException("Не удалось подключить каталог видеокомпонента.");
            module=LoadLibraryEx(file,IntPtr.Zero,0x1100);if(module==IntPtr.Zero)throw new InvalidOperationException("Не удалось загрузить NetStream. Код Windows: "+Marshal.GetLastWin32Error());
            lastError=Bind<SimpleFn>("NS_GetLastError");fini=Bind<SimpleFn>("NS_FiniLib");alloc=Bind<SimpleFn>("NS_AllocSession");
            free=Bind<SessionFn>("NS_FreeSession");stop=Bind<SessionFn>("NS_Stop_V17");play=Bind<PlayFn>("NS_Play_V17");
            soundOn=Bind<SessionFn>("NS_OpenSound");soundOff=Bind<SessionFn>("NS_CloseSound");capture=Bind<CaptureFn>("NS_JPEGCapture");
            setDisplay=Bind<DisplayHandlerFn>("NS_SetDisplayCallBack");
            getPictureSize=Bind<SizeFn>("NS_GetPictureSize");
            displayCallback=delegate(int id,IntPtr data,int size,int width,int height,int stamp,int type,IntPtr user){try{
                var timestamp=FrameTimestamp;
                if(timestamp!=null&&data!=IntPtr.Zero&&size>0&&width>0&&height>0)timestamp(stamp);
                ObserveDisplay(data,size,width,height,type);
                var archiveFrame=ArchiveFrame;if(archiveFrame!=null)archiveFrame(data,size,width,height,type,stamp);
            }catch{/* Never unwind a managed error into the renderer. */}};
            Progress("Инициализация NetStream");Check("initialize",Bind<InitFn>("NS_InitLib")(Path.GetDirectoryName(file)));initialized=true;
            // A short display queue reduces preview latency; never drop source frames.
            Check("display-buffer",Bind<BufferFn>("NS_SetDisplayBuf")(2));
            tokens=playTokens==null?new string[0]:(string[])playTokens.Clone();
            tokenCallback=SupplyTokens;Check("token-callback",Bind<TokensHandlerFn>("NS_SetFnGetTokenCallBack")(tokenCallback,IntPtr.Zero));
            callback=delegate(int id,uint type,uint code,IntPtr info,IntPtr user){try{
                var report=Report;if(report!=null)report(type,code);
                var h=Message;if(h==null)return;
                uint normalized;if(TryNormalizeEvent(type,code,out normalized))h(normalized,code);
            }catch{/* Never unwind across a native callback. */}};
            Check("message-callback",Bind<MessageHandlerFn>("NS_SetMessageHandler")(callback,IntPtr.Zero));
        }
        internal void ObserveDisplay(IntPtr data,int size,int width,int height,int type) {
            if(data==IntPtr.Zero||size<1||width<1||height<1||width>8192||height>8192)return;
            if(width!=pictureWidth||height!=pictureHeight){pictureWidth=width;pictureHeight=height;var dimensions=PictureSize;if(dimensions!=null)dimensions(width,height);}
            if(!hasFrame){hasFrame=true;var first=FirstFrame;if(first!=null)first();}
            var handler=Frame;if(handler!=null)handler(data,size,width,height,type);
        }
        internal static bool TryNormalizeEvent(uint type,uint code,out uint normalized) {
            normalized=type;
            // CNetStream::SetPlayStartEvent emits type 3 on actual playback.
            // 90/91/92 are additional reports, whose values aren't playback
            // error codes. Never turn every nonzero informational value fatal.
            if(type==3)return code==0;
            if(type==0||type==2||type==5)return true;
            if(type==28){normalized=0;return true;}
            return false;
        }
        internal int SupplyTokens(IntPtr clientSession,int count,IntPtr output,IntPtr user) {
            try {lock(tokenGate){
                if(output==IntPtr.Zero||count<1||count>10)return -1;
                if(tokens==null||tokens.Length<count) {
                    if(tokens!=null)Array.Clear(tokens,0,tokens.Length);
                    tokens=RenewTokens==null?null:RenewTokens(count);
                }
                if(tokens==null||tokens.Length<count||tokens.Length>10||tokens.Any(t=>String.IsNullOrEmpty(t)||t.Length>256))return -1;
                byte[] data=Encoding.UTF8.GetBytes(Json.Serializer.Serialize(new {tokenArray=tokens.Take(count).ToArray()})+"\0");
                // V17 provides a fixed 4096-byte callback buffer.
                if(data.Length>4096)return -1;
                try{Marshal.Copy(data,0,output,data.Length);}finally{Array.Clear(data,0,data.Length);}
                var remaining=tokens.Skip(count).ToArray();Array.Clear(tokens,0,tokens.Length);tokens=remaining;return 0;
            }}catch{return -1;}
        }
        public void Probe(){session=alloc();if(session<0)throw new VideoException("ns-allocate",lastError(),session);Check("free",free(session));session=-1;}
        internal void SetTokens(string[] values){lock(tokenGate){if(tokens!=null)Array.Clear(tokens,0,tokens.Length);tokens=values==null?new string[0]:(string[])values.Clone();}}
        internal void AttachDisplay(){if(session>=0){int width,height;if(getPictureSize(session,out width,out height)==0&&width>0&&height>0&&width<=8192&&height<=8192){var dimensions=PictureSize;if(dimensions!=null)dimensions(width,height);}Check("display-callback",setDisplay(session,displayCallback,IntPtr.Zero));}}
        internal static string PrepareDeviceMetadata(string device) {
            object parsed;
            try{parsed=Json.Serializer.DeserializeObject(device);}catch(ArgumentException){return device;}
            var map=parsed as System.Collections.Generic.IDictionary<string,object>;
            if(map==null||!map.ContainsKey("UserName"))return device;
            string user=Json.Text(map,"UserName");
            if(user.Length==0)return device;
            // In this pinned ABI UserName scopes the local device-key cache.
            // Its AESEncrypt function copies the cache identity into a 32-byte
            // stack buffer with sprintf, including NUL. A 32-byte cloud user ID
            // overruns that buffer. Keep the real account ID in server.userid;
            // use a stable 30-byte ASCII pseudonym for this local-only field.
            byte[] input=Encoding.UTF8.GetBytes(user);
            try{using(var sha=SHA256.Create())map["UserName"]="vd"+BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant().Substring(0,28);}
            finally{Array.Clear(input,0,input.Length);}
            return Json.Serializer.Serialize(map);
        }
        public void Start(IntPtr window,string feature,string device,string server,DateTime? from,DateTime? until) {
            hasFrame=false;pictureWidth=pictureHeight=0;
            device=PrepareDeviceMetadata(device);
            Progress("Создание сессии NetStream");session=alloc();if(session<0)throw new VideoException("ns-allocate",lastError(),session);
            bool archive=from.HasValue;
            Progress(archive?"Запрос архива":"Запрос потока с токеном просмотра");
            int result=play(session,window,feature,archive?1:0,device,server,ArchiveRange.NativeUtcTime(from),ArchiveRange.NativeUtcTime(until),-1);
            if(archive)Progress(result==0
                ?"Ожидание кадров архива (NS_Play_V17 вернул 0)"
                :"Чтение ошибки архива (NS_Play_V17 вернул "+result.ToString(CultureInfo.InvariantCulture)+")");
            Check(archive?"archive":"play",result);
        }
        internal void Download(string feature,string device,string server,ArchiveRange utc,Action<IntPtr,int,int> receive){
            Progress("Создание сессии выгрузки");
            session=alloc();
            if(session<0)throw new VideoException("ns-allocate",lastError(),session);
            dataCallback=delegate(int id,IntPtr user,int type,IntPtr data,int size){
                try{if(data!=IntPtr.Zero&&size>0)receive(data,size,type);}
                catch{/* Never unwind across a native callback. */}
            };
            Check("download-callback",Bind<DataHandlerFn>("NS_SetDataCallBack")(session,dataCallback,IntPtr.Zero));
            Progress("Запрос выгрузки архива");
            int result=play(session,IntPtr.Zero,feature,3,PrepareDeviceMetadata(device),server,
                ArchiveRange.NativeUtcTime(utc.From),ArchiveRange.NativeUtcTime(utc.Until),3);
            Check("archive-download",result);
        }
        public void Sound(bool enabled){Check("sound",enabled?soundOn(session):soundOff(session));}
        internal void StartSave(string path){Check("archive-save-start",Bind<SaveFn>("NS_StartSave")(session,path,0));}
        internal void StopSave(){Check("archive-save-stop",Bind<SessionFn>("NS_StopSave")(session));}
        public void Capture(string path){Check("capture",capture(session,path));}
        public void Ptz(string serial,int channel,int command,bool start){throw new NotSupportedException("PTZ нового видеоадаптера ещё не проверен.");}
        public void Dispose(){try{if(session>=0){stop(session);free(session);session=-1;}if(initialized)fini();}finally{initialized=false;if(tokens!=null)Array.Clear(tokens,0,tokens.Length);if(module!=IntPtr.Zero){FreeLibrary(module);module=IntPtr.Zero;}if(cookie!=IntPtr.Zero){RemoveDllDirectory(cookie);cookie=IntPtr.Zero;}}}
    }
}
