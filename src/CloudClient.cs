using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace VisionDesk {
    // NetStream V17 and its VTM wire protocol use 1=main, 2=sub.
    public enum CameraStream { Main=1, Sub=2 }
    public class Camera {
        public string Serial, Name, DeviceName;
        public int Channel;
        public CameraStream StreamType=CameraStream.Main;
        internal object Device, Connection, Status;
        internal TimeSpan? RecorderUtcOffset;
        internal string StreamBizUrl="";
        internal Camera ForStream(CameraStream stream){
            var copy=(Camera)MemberwiseClone();
            copy.StreamType=stream;
            return copy;
        }
        public override string ToString() { return Name + "  ·  " + Channel; }
    }
    public class Country {
        public int Id;
        public string Name;
        public override string ToString() { return Name; }
    }
    public sealed class CloudException : Exception {
        public readonly string Code;
        public readonly string TempToken;
        public readonly string BizType;
        public readonly string Protocol;
        internal readonly string Operation;
        internal bool IsAccessDenied {get{return Code=="HTTP 401"||Code=="HTTP 403";}}
        internal string Diagnostic {get{return (Operation.Length==0?"":Operation+" | ")+"cloud code: "+Code;}}
        public CloudException(string code,string message,string token="",string bizType="",string protocol="",string operation="") : base(message + " · код " + code) { Code=code; TempToken=token; BizType=bizType;Protocol=protocol;Operation=operation; }
    }
    public static class Json {
        public static JavaScriptSerializer Serializer {get{return new JavaScriptSerializer {MaxJsonLength=16*1024*1024,RecursionLimit=60};}}
        public static IDictionary<string,object> Map(object value) { return value as IDictionary<string,object> ?? new Dictionary<string,object>(); }
        public static object Get(object value,string key) { object result; return Map(value).TryGetValue(key,out result)?result:null; }
        public static string Text(object value,string key,string fallback="") { var result=Get(value,key); return result==null?fallback:Convert.ToString(result); }
        public static int Int(object value,string key,int fallback=0) { int n; return Int32.TryParse(Text(value,key),out n)?n:fallback; }
        public static IList<object> List(object value) {
            var s=value as string;
            if(s!=null) { try { value=Serializer.DeserializeObject(s); } catch { return new object[0]; } }
            var a=value as object[]; if(a!=null) return a;
            var l=value as ArrayList; return l!=null?l.Cast<object>().ToList():new List<object>();
        }
    }
    public sealed class CloudClient : IDisposable {
        readonly HttpClient client;
        readonly string featureCode;
        object cachedSystem;
        DateTime systemExpires;
        readonly SemaphoreSlim systemGate=new SemaphoreSlim(1,1);
        readonly SemaphoreSlim authorizationGate=new SemaphoreSlim(1,1);
        enum Authorization { Unknown, Accepted, Rejected }
        Authorization checkedAuthorization;
        string checkedSession;
        DateTime authorizationCheckExpires;
        const string DevicesPath="v3/userdevices/v1/devices/pagelist";
        const string LogoutPath="v3/users/logout/v2";
        readonly object routeGate=new object();
        sealed class RouteCache {internal string Address;internal int Port;internal DateTime Expires;}
        readonly Dictionary<string,RouteCache> routes=new Dictionary<string,RouteCache>();
        public string Host { get; private set; }
        public string SessionId { get; private set; }
        public string UserName { get; private set; }
        public string UserId { get; private set; }
        public int AreaId { get; private set; }
        public string LastOperation { get; private set; }
        internal event Action<CloudException,string> SessionRejected;
        public bool IsLoggedIn { get { return !String.IsNullOrEmpty(SessionId); } }
        public CloudClient(string featureCode) : this(featureCode,new HttpClientHandler {
            AllowAutoRedirect=false, AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate,
            UseCookies=true, CookieContainer=new CookieContainer(),MaxConnectionsPerServer=6
        }) { }
        internal CloudClient(string featureCode,HttpMessageHandler handler) {
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            if(String.IsNullOrWhiteSpace(featureCode)) throw new ArgumentException("Отсутствует идентификатор установки.");
            // The mobile installation ID is a stable 32-character lowercase hex digest.
            // Derive ours from a random local ID, without collecting hardware identifiers.
            this.featureCode=featureCode.Length==32&&featureCode.All(Uri.IsHexDigit)?featureCode.ToLowerInvariant():HashPassword(featureCode);
            client=new HttpClient(handler); client.Timeout=TimeSpan.FromSeconds(25);
            Host="api.guardingvision.com";
        }
        public static string TrustedHost(string input) {
            Uri u;
            if(!Uri.TryCreate(input.Contains("://")?input:"https://"+input,UriKind.Absolute,out u)
              || u.Scheme!="https" || u.Port!=443 || !String.IsNullOrEmpty(u.UserInfo)
              || (u.AbsolutePath!="/" && u.AbsolutePath!="") || !String.IsNullOrEmpty(u.Query) || !String.IsNullOrEmpty(u.Fragment))
                throw new InvalidOperationException("Облако вернуло недопустимый адрес сервера.");
            string h=u.IdnHost.ToLowerInvariant();
            if(!(h=="guardingvision.com" || h.EndsWith(".guardingvision.com",StringComparison.Ordinal)
              || h=="guardingvisionru.com" || h.EndsWith(".guardingvisionru.com",StringComparison.Ordinal)))
                throw new InvalidOperationException("Передача данных на посторонний сервер заблокирована.");
            return h;
        }
        HttpRequestMessage CreateRequest(HttpMethod method,string path,IDictionary<string,string> fields,bool authenticated) {
            var request=new HttpRequestMessage(method,"https://"+TrustedHost(Host)+"/"+path.TrimStart('/'));
            LastOperation=DescribeOperation(request);
            request.Headers.TryAddWithoutValidation("clientType","57");
            request.Headers.TryAddWithoutValidation("clientVersion","5.1.3.0707");
            request.Headers.TryAddWithoutValidation("customno","2000001");
            request.Headers.TryAddWithoutValidation("appId","GuardingVision");
            request.Headers.TryAddWithoutValidation("featureCode",featureCode);
            // clientNo identifies the distribution channel, not the installation.
            request.Headers.TryAddWithoutValidation("clientNo","");
            request.Headers.TryAddWithoutValidation("appChannel","unkown");
            request.Headers.TryAddWithoutValidation("lang","ru-RU");
            request.Headers.TryAddWithoutValidation("osVersion","Windows");
            request.Headers.TryAddWithoutValidation("netType","WIFI");
            request.Headers.TryAddWithoutValidation("areaId",AreaId.ToString());
            if(authenticated && IsLoggedIn) request.Headers.TryAddWithoutValidation("sessionId",SessionId);
            if(fields!=null) request.Content=new FormUrlEncodedContent(fields);
            return request;
        }
        static string DescribeOperation(HttpRequestMessage request) {
            string path=request.RequestUri.AbsolutePath;
            if(path.StartsWith("/v3/streaming/vtm/",StringComparison.Ordinal))path="/v3/streaming/vtm/{device}/{channel}";
            return request.Method.Method+" "+request.RequestUri.GetLeftPart(UriPartial.Authority)+path;
        }
        static string DevicePagePath(int offset){return DevicesPath+"?groupId=-1&limit=100&offset="+offset+"&filter=STATUS%2CCONNECTION";}
        static CloudException HttpFailure(HttpResponseMessage response,HttpRequestMessage request) {
            int status=(int)response.StatusCode;
            string message=status==401?"Облако отклонило авторизацию запроса"
                :status==403?"Облако запретило доступ к запрошенной операции"
                :status>=500?"Облачный сервис временно недоступен"
                :"Облако отклонило запрос";
            return new CloudException("HTTP "+status,message,operation:DescribeOperation(request));
        }
        async Task<string> SendCore(HttpMethod method,string path,IDictionary<string,string> fields,bool auth,CancellationToken cancel,bool revalidate) {
            using(var request=CreateRequest(method,path,fields,auth)) {
                if(revalidate)request.Headers.CacheControl=new CacheControlHeaderValue{NoCache=true,NoStore=true};
                using(var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cancel).ConfigureAwait(false)) {
                    if((int)response.StatusCode>=300 && (int)response.StatusCode<400)
                        throw new InvalidOperationException("Перенаправление запроса заблокировано. Обновите регион подключения.");
                    if(!response.IsSuccessStatusCode)throw HttpFailure(response,request);
                    if(response.Content.Headers.ContentLength>16*1024*1024) throw new InvalidDataException("Ответ сервера слишком большой.");
                    using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using(var output=new MemoryStream()) {
                        byte[] buffer=new byte[8192]; int n;
                        while((n=await stream.ReadAsync(buffer,0,buffer.Length,cancel).ConfigureAwait(false))>0) {
                            if(output.Length+n>16*1024*1024) throw new InvalidDataException("Ответ сервера слишком большой.");
                            output.Write(buffer,0,n);
                        }
                        return Encoding.UTF8.GetString(output.ToArray());
                    }
                }
            }
        }
        async Task<string> Send(HttpMethod method,string path,IDictionary<string,string> fields,bool auth,CancellationToken cancel,bool revalidate=false) {
            string session=auth?SessionId:null;
            CloudException denial;
            try{return await SendCore(method,path,fields,auth,cancel,revalidate).ConfigureAwait(false);}
            catch(CloudException error){
                if(error.Code!="HTTP 401"||String.IsNullOrEmpty(session)||path==LogoutPath)throw;
                denial=error;
            }
            cancel.ThrowIfCancellationRequested();
            if(SessionId!=session)throw new OperationCanceledException();
            var authorization=path.StartsWith(DevicesPath+"?",StringComparison.Ordinal)
                ?Authorization.Rejected
                :await CheckAuthorization(session,cancel).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            if(SessionId!=session)throw new OperationCanceledException();
            if(authorization==Authorization.Rejected){
                var failure=new CloudException(denial.Code,"Облако отклонило текущую сессию. Войдите в аккаунт заново",operation:denial.Operation);
                var rejected=SessionRejected;
                if(rejected!=null)rejected(failure,session);
                throw failure;
            }
            string message=authorization==Authorization.Accepted
                ?"Облако приняло сессию, но отклонило этот запрос. Скопируйте диагностику"
                :"Облако отклонило авторизацию запроса. Проверка сессии не завершилась. Скопируйте диагностику";
            throw new CloudException(denial.Code,message,operation:denial.Operation);
        }
        async Task<Authorization> CheckAuthorization(string session,CancellationToken cancel) {
            await authorizationGate.WaitAsync(cancel).ConfigureAwait(false);
            try{
                if(SessionId!=session)throw new OperationCanceledException();
                if(checkedSession==session&&authorizationCheckExpires>DateTime.UtcNow)return checkedAuthorization;
                Authorization result=Authorization.Unknown;
                using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel)){
                    deadline.CancelAfter(TimeSpan.FromSeconds(5));
                    try{
                        var page=await SendCore(HttpMethod.Get,DevicePagePath(0),null,true,deadline.Token,true).ConfigureAwait(false);
                        Check(Parse(page));
                        result=Authorization.Accepted;
                    }catch(CloudException error){
                        if(error.Code=="HTTP 401")result=Authorization.Rejected;
                    }catch(Exception error){
                        cancel.ThrowIfCancellationRequested();
                        if(!(error is OperationCanceledException||error is HttpRequestException||error is IOException||error is InvalidOperationException))throw;
                    }
                }
                if(SessionId!=session)throw new OperationCanceledException();
                checkedSession=session;
                checkedAuthorization=result;
                authorizationCheckExpires=DateTime.UtcNow.AddSeconds(5);
                return result;
            }finally{authorizationGate.Release();}
        }
        static IDictionary<string,object> Parse(string text) {
            try { return Json.Map(Json.Serializer.DeserializeObject(text)); }
            catch { throw new InvalidDataException("Облако вернуло неизвестный формат ответа."); }
        }
        public static void Check(object response) {
            var meta=Json.Get(response,"meta");
            string code=Json.Text(meta,"code",Json.Text(response,"resultCode",Json.Text(response,"code","")));
            if(code=="0" || code=="200" || code=="200000") return;
            // Server text can contain foreign-language strings and account information.
            // Display our own message and a bounded numeric diagnostic code only.
            string digits=code.StartsWith("-",StringComparison.Ordinal)?code.Substring(1):code;
            if(digits.Length==0 || code.Length>16 || digits.Any(c=>c<'0'||c>'9')) code="неизвестен";
            string message;
            switch(code) {
                case "-1":message="Облако вернуло общий отказ старого API. Требуется проверить параметры сессии запроса видео";break;
                case "1013":case "101226":
                    message="Облако не приняло логин или пароль. Если они работают на телефоне, проверьте регион аккаунта в настройках ПК-клиента";break;
                case "101013":message="Облако не нашло пользователя. Проверьте логин и аккаунт Guarding Vision";break;
                case "101014":message="Облако отклонило пароль. Проверьте пароль аккаунта Guarding Vision";break;
                case "101015":message="Облако сообщает о блокировке аккаунта. Не повторяйте вход; проверьте доступ через официальный клиент";break;
                case "101100":message="Облако запросило другой регион, но вход завершить не удалось. Проверьте обновления клиента";break;
                default:message="Облако отклонило запрос. Причина пока не распознана клиентом. Сохраните код ошибки";break;
            }
            throw new CloudException(code,message,Json.Text(response,"tempToken"),Json.Text(response,"bizType",Json.Text(Json.Get(response,"contact"),"bizType")),"meta.code="+CodeShape(Json.Get(meta,"code"))+",resultCode="+CodeShape(Json.Get(response,"resultCode"))+",code="+CodeShape(Json.Get(response,"code")));
        }
        static string CodeShape(object value){if(value==null)return "missing";string text=Convert.ToString(value);long n;return text.Length<=16&&Int64.TryParse(text,out n)?"numeric":"other";}
        public async Task<List<Country>> Countries(CancellationToken cancel) {
            var r=Parse(await Send(HttpMethod.Post,"api/area/list",new Dictionary<string,string>(),false,cancel)); Check(r);
            return Json.List(Json.Get(r,"areas")).Select(a=>new Country { Id=Json.Int(a,"id"),Name=Json.Text(a,"name")=="Russia"?"Россия":Json.Text(a,"name") }).OrderBy(a=>a.Name).ToList();
        }
        public async Task SelectArea(int id,CancellationToken cancel) {
            if(IsLoggedIn) throw new InvalidOperationException("Выйдите из аккаунта перед сменой региона.");
            if(id<0)throw new ArgumentOutOfRangeException("id");
            // Russia is a separate cloud root in the mobile server manager. Asking
            // the international root for areaId=114 returns a different EU realm.
            Host=id==114?"api.guardingvisionru.com":"api.guardingvision.com"; AreaId=id;
            if(id==114) return;
            if(id==0) return;
            var r=Parse(await Send(HttpMethod.Post,"api/area/domain",new Dictionary<string,string>{{"areaId",id.ToString()}},false,cancel)); Check(r);
            Host=TrustedHost(Json.Text(r,"domain"));
        }
        public static string HashPassword(string password) {
            byte[] source=Encoding.UTF8.GetBytes(password);
            try { using(var md5=MD5.Create()) { return String.Concat(md5.ComputeHash(source).Select(v=>v.ToString("x2"))); } }
            finally { Array.Clear(source,0,source.Length); }
        }
        public async Task Login(string account,string password,string captcha,string sms,string smsToken,string bizType,CancellationToken cancel) {
            if(String.IsNullOrWhiteSpace(account)||String.IsNullOrWhiteSpace(password)) throw new ArgumentException("Введите логин и пароль облачного аккаунта.");
            var body=new Dictionary<string,string> {
                {"account",account.Trim().Replace(" ","")},{"password",HashPassword(password.Trim())},
                {"featureCode",featureCode},{"cuName","VisionDesk Windows"},
                {"smsToken",smsToken??""},{"redirect",""},
                {"longitude",""},{"latitude",""},{"pushRegisterJson",""},{"pushExtJson",""}
            };
            if(!String.IsNullOrEmpty(captcha))body["imageCode"]=captcha;
            if(!String.IsNullOrEmpty(sms))body["smsCode"]=sms;
            if(!String.IsNullOrEmpty(bizType))body["bizType"]=bizType;
            IDictionary<string,object> r;
            try {
                r=Parse(await Send(HttpMethod.Post,"v3/users/login/v2",body,false,cancel));
                if(Json.Text(Json.Get(r,"meta"),"code")=="101100") {
                    var route=Json.Get(r,"loginArea");
                    string target=Json.Text(route,"apiDomain");
                    if(!String.IsNullOrEmpty(target)) {
                        // Protocol routing is distinct from HTTP redirects. Validate before
                        // forwarding a credential equivalent; retry this response once only.
                        Host=TrustedHost(target); AreaId=Json.Int(route,"areaId",AreaId);
                        body["redirect"]="1";
                        r=Parse(await Send(HttpMethod.Post,"v3/users/login/v2",body,false,cancel));
                    }
                }
            }
            finally { body.Clear(); }
            Check(r);
            string token=Json.Text(Json.Get(r,"loginSession"),"sessionId");
            if(String.IsNullOrEmpty(token)) throw new InvalidDataException("Сервер не выдал сессию входа.");
            var area=Json.Get(r,"loginArea"); string domain=Json.Text(area,"apiDomain");
            if(!String.IsNullOrEmpty(domain)) Host=TrustedHost(domain);
            AreaId=Json.Int(area,"areaId",Json.Int(area,"id",AreaId));
            SessionId=token; UserName=Json.Text(Json.Get(r,"loginUser"),"username",account);UserId=Json.Text(Json.Get(r,"loginUser"),"userId");
        }
        public async Task<byte[]> Captcha(string account,CancellationToken cancel) {
            using(var request=CreateRequest(HttpMethod.Get,"v3/captcha?account="+Uri.EscapeDataString(account)+"&featureCode="+Uri.EscapeDataString(featureCode),null,false))
            using(var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cancel).ConfigureAwait(false)) {
                response.EnsureSuccessStatusCode();
                // Limit the image before loading it into the image decoder.
                using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using(var output=new MemoryStream()) {
                    byte[] buffer=new byte[4096]; int n;
                    while((n=await stream.ReadAsync(buffer,0,buffer.Length,cancel).ConfigureAwait(false))>0) {
                        if(output.Length+n>2*1024*1024) throw new InvalidDataException("Изображение слишком большое."); output.Write(buffer,0,n);
                    }
                    return output.ToArray();
                }
            }
        }
        public async Task<string> SendSecondFactor(string account,string type,string image,CancellationToken cancel) {
            var r=Parse(await Send(HttpMethod.Post,"v3/users/checkcode/mt/unlogin/v5",new Dictionary<string,string>{{"from",account},{"bizType",type},{"imageCode",image??""}},false,cancel)); Check(r);
            return Json.Text(r,"smsToken",Json.Text(Json.Get(r,"data"),"smsToken"));
        }
        async Task<IDictionary<string,object>> ReadDevicePage(int offset,CancellationToken cancel,bool revalidate=false) {
            var page=Parse(await Send(HttpMethod.Get,DevicePagePath(offset),null,true,cancel,revalidate));
            Check(page);
            return page;
        }
        internal sealed class DeviceKeyCheck {
            internal Camera Device;
            internal object Status;
            internal DeviceKeyException Issue;
        }
        internal static DeviceKeyException CheckDeviceKey(Camera camera,string key,bool refreshed=false) {
            try{StreamContext.ValidateKey(camera,key,refreshed);return null;}
            catch(DeviceKeyException error){return error;}
            catch(InvalidDataException error){return new DeviceKeyException("invalid-status",error.Message);}
        }
        internal async Task<List<DeviceKeyCheck>> ValidateDeviceKeys(IEnumerable<Camera> devices,string key,CancellationToken cancel) {
            cancel.ThrowIfCancellationRequested();
            if(!IsLoggedIn)throw new OperationCanceledException();
            var checks=devices.Select(device=>new DeviceKeyCheck{Device=device,Status=device.Status,Issue=CheckDeviceKey(device,key)}).ToList();
            var pending=checks.Where(check=>check.Issue!=null&&check.Issue.CanRefresh)
                .ToDictionary(check=>check.Device.Serial,StringComparer.Ordinal);
            if(pending.Count==0)return checks;
            string session=SessionId;
            bool refreshFailed=false;
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel)){
                deadline.CancelAfter(TimeSpan.FromSeconds(12));
                try {
                    for(int offset=0;offset<10000&&pending.Count>0;offset+=100){
                        deadline.Token.ThrowIfCancellationRequested();
                        var page=await ReadDevicePage(offset,deadline.Token,true);
                        if(SessionId!=session)throw new OperationCanceledException();
                        cancel.ThrowIfCancellationRequested();
                        foreach(var status in Json.Map(Json.Get(page,"statusInfos"))){
                            DeviceKeyCheck check;
                            if(status.Value==null||!pending.TryGetValue(status.Key,out check))continue;
                            check.Issue=CheckDeviceKey(new Camera{Status=status.Value},key,true);
                            if(check.Issue==null||check.Issue.Reason=="mismatch-after-refresh")check.Status=status.Value;
                            pending.Remove(status.Key);
                        }
                        if(Json.List(Json.Get(page,"deviceInfos")).Count<100)break;
                    }
                } catch(Exception error){
                    if(cancel.IsCancellationRequested||SessionId!=session)throw new OperationCanceledException();
                    if(!(error is OperationCanceledException||error is CloudException||error is HttpRequestException||error is IOException))throw;
                    refreshFailed=true;
                }
            }
            foreach(var check in pending.Values)
                check.Issue=refreshFailed
                    ?new DeviceKeyException("refresh-unavailable","Не удалось обновить данные проверки регистратора.")
                    :new DeviceKeyException("no-fresh-status","Облако не вернуло данные проверки для этого регистратора.");
            return checks;
        }
        public async Task<List<Camera>> Cameras(CancellationToken cancel) {
            if(!IsLoggedIn) throw new InvalidOperationException("Сначала войдите в облачный аккаунт.");
            var result=new List<Camera>();
            for(int offset=0;offset<10000;offset+=100) {
                var r=await ReadDevicePage(offset,cancel);
                var devices=Json.List(Json.Get(r,"deviceInfos"));
                var names=devices.ToDictionary(d=>Json.Text(d,"deviceSerial"),d=>Json.Text(d,"name",Json.Text(d,"deviceSerial")));
                var cameras=Json.List(Json.Get(r,"cameraInfos")).ToList();
                if(devices.Count>0) {
                    foreach(var d in devices.Where(d=>!cameras.Any(c=>Json.Text(c,"deviceSerial")==Json.Text(d,"deviceSerial")))) {
                        string serial=Json.Text(d,"deviceSerial");
                        var cr=Parse(await Send(HttpMethod.Get,"v3/userdevices/v1/cameras/info?deviceSerial="+Uri.EscapeDataString(serial),null,true,cancel)); Check(cr);
                        foreach(var c in Json.List(Json.Get(cr,"cameraInfos"))) cameras.Add(c);
                    }
                }
                foreach(var camera in cameras) {
                    string serial=Json.Text(camera,"deviceSerial"); int channel=Json.Int(camera,"channelNo",1);
                    if(String.IsNullOrEmpty(serial)) continue;
                    string deviceName; names.TryGetValue(serial,out deviceName);
                    result.Add(new Camera {Serial=serial,Channel=channel,Name=Json.Text(camera,"cameraName","Канал "+channel),DeviceName=deviceName??serial,
                        Device=devices.FirstOrDefault(d=>Json.Text(d,"deviceSerial")==serial),
                        Connection=Json.Get(Json.Get(r,"connectionInfos"),serial),
                        Status=Json.Get(Json.Get(r,"statusInfos"),serial),StreamBizUrl=Json.Text(camera,"streamBizUrl")});
                }
                if(devices.Count<100) break;
            }
            return result.GroupBy(c=>c.Serial+":"+c.Channel).Select(g=>g.First()).OrderBy(c=>c.DeviceName,StringComparer.CurrentCultureIgnoreCase).ThenBy(c=>c.Serial,StringComparer.Ordinal).ThenBy(c=>c.Channel).ToList();
        }
        internal async Task<List<ArchiveRecording>> ArchiveRecordings(Camera camera,ArchiveRange range,CancellationToken cancel){
            if(!IsLoggedIn)throw new InvalidOperationException("Сначала войдите в облачный аккаунт.");
            string session=SessionId;
            string query="v3/streaming/records?deviceSerial="+Uri.EscapeDataString(camera.Serial)+
                "&channelNo="+camera.Channel.ToString(System.Globalization.CultureInfo.InvariantCulture)+
                "&stopTime="+Uri.EscapeDataString(ArchiveRange.WorkerTime(range.Until))+"&size=50";
            var records=new List<ArchiveRecording>();
            var cursor=range.From;
            for(int page=0;page<32;page++){
                var response=Parse(await Send(HttpMethod.Get,query+"&startTime="+Uri.EscapeDataString(ArchiveRange.WorkerTime(cursor)),null,true,cancel));
                cancel.ThrowIfCancellationRequested();
                if(SessionId!=session)throw new OperationCanceledException();
                Check(response);
                var batch=Json.List(Json.Get(response,"records")).Select(ArchiveRecording.Read)
                    .Where(record=>record!=null&&record.End>cursor&&record.Begin<range.Until).ToArray();
                records.AddRange(batch);
                if(!String.Equals(Json.Text(response,"isFinished"),"false",StringComparison.OrdinalIgnoreCase))return records;
                var next=batch.Select(record=>record.End).DefaultIfEmpty(cursor).Max();
                if(next>=range.Until)return records;
                if(next<=cursor)break;
                cursor=next;
            }
            throw new InvalidDataException("Облако вернуло неполный список записей.");
        }
        internal async Task<StreamContext> PrepareArchive(Camera camera,ArchiveRange range,CancellationToken cancel){
            return await PrepareArchive(camera,range,cancel,null);
        }
        internal async Task<StreamContext> PrepareArchive(Camera camera,ArchiveRange range,CancellationToken cancel,Action<string> trace){
            if(trace!=null)trace("catalogue.request");
            var recordings=await ArchiveRecordings(camera,range,cancel);
            if(trace!=null){
                trace("catalogue.accepted intervals="+recordings.Count);
                foreach(var item in recordings)trace("catalogue.interval "+ArchiveRange.WorkerTime(item.Begin)+" "+ArchiveRange.WorkerTime(item.End));
            }
            if(recordings.Count==0)throw new InvalidOperationException("Облако не нашло архивных записей в выбранном интервале.");
            return await PrepareStream(camera,cancel,trace);
        }
        public async Task<StreamContext> PrepareStream(Camera camera,CancellationToken cancel) {
            return await PrepareStream(camera,cancel,null);
        }
        async Task<StreamContext> PrepareStream(Camera camera,CancellationToken cancel,Action<string> trace) {
            if(!IsLoggedIn)throw new InvalidOperationException("Сначала войдите в облачный аккаунт.");
            if(camera==null||String.IsNullOrEmpty(UserId))throw new InvalidOperationException("В данных входа отсутствует идентификатор пользователя для просмотра.");
            string cas=StreamContext.Address(Json.Text(camera.Device,"casIp"));int port=Json.Int(camera.Device,"casPort");
            if(port<1||port>65535)throw new InvalidDataException("Облако не сообщило порт сервера просмотра устройства.");
            string session=SessionId;
            object system;
            await systemGate.WaitAsync(cancel);
            try{system=cachedSystem;if(system==null||systemExpires<=DateTime.UtcNow) {
                var configuration=Parse(await Send(HttpMethod.Get,"v3/configurations/system/info",null,true,cancel));Check(configuration);
                if(SessionId!=session)throw new OperationCanceledException();
                system=Json.Get(configuration,"systemConfigInfo");cachedSystem=system;systemExpires=DateTime.UtcNow.AddMinutes(5);
            }}finally{systemGate.Release();}
            // VTM is assigned per channel. Empty placeholders cause native
            // CStreamViaVtdu::GetStream to fail with 2018 before requesting video.
            var context=new StreamContext {FeatureCode=featureCode,UserId=UserId,Cas=cas,CasPort=port,Stun=StreamContext.Address(Json.Text(system,"stun1Addr")),StunPort=Json.Int(system,"stun1Port")};
            string routeKey=camera.Serial+":"+camera.Channel;RouteCache cached;
            lock(routeGate){routes.TryGetValue(routeKey,out cached);}
            if(cached!=null&&cached.Expires>DateTime.UtcNow){context.Vtm=cached.Address;context.VtmPort=cached.Port;if(trace!=null)trace("route.cached");}
            else {
                if(trace!=null)trace("route.request");
                var route=Parse(await Send(HttpMethod.Get,"v3/streaming/vtm/"+Uri.EscapeDataString(camera.Serial)+"/"+camera.Channel,null,true,cancel));Check(route);
                if(SessionId!=session)throw new OperationCanceledException();
                context.SetVtm(Json.Get(route,"streamServerConfig"));
                lock(routeGate){routes[routeKey]=new RouteCache{Address=context.Vtm,Port=context.VtmPort,Expires=DateTime.UtcNow.AddSeconds(30)};}
                if(trace!=null)trace("route.accepted");
            }
            if(trace!=null)trace("play-authorization.request");
            context.Tokens=await PlayTokens(10,cancel);
            if(trace!=null)trace("play-authorization.accepted");
            return context;
        }
        public async Task<string[]> PlayTokens(int count,CancellationToken cancel) {
            if(!IsLoggedIn)throw new InvalidOperationException("Сначала войдите в облачный аккаунт.");
            if(count<1||count>10)throw new ArgumentOutOfRangeException("count");
            // The original legacy Retrofit client injects the session and common
            // parameters into FormBody, unlike the v3 header-based client.
            var tokenFields=new Dictionary<string,string>{{"featureCode",featureCode},{"count",count.ToString()},{"sessionId",SessionId},
                {"clientType","57"},{"clientVersion","5.1.3.0707"},{"osVersion","Windows"},{"netType","WIFI"},
                {"clientNo",""},{"appChannel","unkown"},{"areaId",AreaId.ToString()},{"lang","1"}};
            IDictionary<string,object> tokens;
            try{tokens=Parse(await Send(HttpMethod.Post,"api/user/token/get",tokenFields,true,cancel));}finally{tokenFields.Clear();}
            Check(tokens);
            var values=Json.List(Json.Get(tokens,"tokenArray")).Select(t=>Convert.ToString(t)).ToArray();
            if(values.Length<count||values.Length>10||values.Any(t=>String.IsNullOrEmpty(t)||t.Length>256))throw new InvalidDataException("Облако не выдало допустимые токены просмотра.");
            return values;
        }
        public async Task Logout(CancellationToken cancel) {
            try { if(IsLoggedIn) { var r=Parse(await Send(HttpMethod.Delete,LogoutPath,null,true,cancel)); Check(r); } }
            finally { ClearSession(); }
        }
        internal void InvalidateCameraRoute(Camera camera){if(camera!=null)lock(routeGate){routes.Remove(camera.Serial+":"+camera.Channel);}}
        internal void InvalidatePlaybackCache(){cachedSystem=null;systemExpires=default(DateTime);lock(routeGate){routes.Clear();}}
        public void ClearSession() { SessionId=null; UserName=null;UserId=null;checkedSession=null;InvalidatePlaybackCache(); }
        public void Dispose() { ClearSession(); client.Dispose(); }
    }
}
