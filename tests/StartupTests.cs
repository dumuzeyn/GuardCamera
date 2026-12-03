using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VisionDesk {
    internal static class StartupTests {
        static readonly BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
        static T Field<T>(MainForm form,string name){return (T)typeof(MainForm).GetField(name,Flags).GetValue(form);}
        internal static async Task Run(Action<bool,string> check) {
            foreach(bool reject in new[]{false,true}) {
                var handler=new Handler{Reject=reject};using(var client=new CloudClient("synthetic-startup-only",handler))using(var form=new MainForm(true,client)) {
                    IntPtr handle=form.Handle;Field<TextBox>(form,"account").Text="synthetic@example.invalid";Field<TextBox>(form,"password").Text="synthetic-password-only";Field<ComboBox>(form,"country").SelectedIndex=1;
                    check(form.Text=="GuardCamera "+AppInfo.Version,"the window uses the product name and current version");
                    var local=new System.Collections.Generic.Dictionary<string,object>{{"action","archive"}};
                    check(LocalError(form,local)=="sign_in_required","local playback cannot open a camera while signed out");
                    await form.TryStartupLogin();check(handler.Logins==0,"startup does not log in without remembered-account preference");
                    Field<CheckBox>(form,"rememberAccount").Checked=true;Field<CheckBox>(form,"autoLogin").Checked=false;await form.TryStartupLogin();check(handler.Logins==0,"startup honors disabled automatic-login preference");
                    Field<CheckBox>(form,"autoLogin").Checked=true;await form.TryStartupLogin();await form.TryStartupLogin();
                    check(handler.Logins==1,"startup performs exactly one authentication attempt");
                    if(reject)check(!client.IsLoggedIn&&Field<TabControl>(form,"tabs").SelectedIndex==0&&Field<TextBox>(form,"password").TextLength>0,"failed startup keeps manual login available without retries");
                    else {
                        check(client.IsLoggedIn&&Field<TextBox>(form,"password").TextLength==0&&handler.Catalogues==1,"automatic login uses the normal account flow, clears the password field and loads devices");
                        check(LocalError(form,local)=="invalid_range","local archive commands require a complete time range");
                        await CheckArchiveGrid(form,handler,check);
                        handler.Expire=true;
                        await (Task)typeof(MainForm).GetMethod("RefreshCameras",Flags).Invoke(form,null);
                        Application.DoEvents();
                        check(!client.IsLoggedIn&&Field<TabControl>(form,"tabs").SelectedIndex==0&&Field<Button>(form,"login").Enabled
                            &&Field<Label>(form,"status").Text.Contains("HTTP 401")&&handler.Logins==1&&handler.Catalogues==2,
                            "a rejected catalogue session returns to manual login without reauthentication");
                        check(Field<Button>(form,"play").Text=="Запуск","the live-view button uses the requested label");
                    }
                    typeof(MainForm).GetMethod("StopAllVideo",Flags).Invoke(form,null);client.ClearSession();
                }
            }
        }
        static string LocalError(MainForm form,System.Collections.Generic.IDictionary<string,object> request){
            return Json.Text(Json.Serializer.DeserializeObject(Json.Serializer.Serialize(form.HandleLocalCommand(request))),"error");
        }
        static async Task CheckArchiveGrid(MainForm form,Handler handler,Action<bool,string> check){
            var mode=Field<ComboBox>(form,"layoutMode");
            Field<CheckBox>(form,"autoPlay").Checked=false;
            mode.SelectedItem=4;
            var wall=Field<CameraWall>(form,"wall");
            wall.Prepare=delegate{return Task.FromResult(new StreamContext{
                FeatureCode="0123456789abcdef0123456789abcdef",UserId="synthetic-archive-user",
                Cas="127.0.0.1",CasPort=9,Stun="127.0.0.1",StunPort=9,Vtm="127.0.0.1",VtmPort=9,
                Tokens=new[]{"synthetic-token"}
            });};
            wall.PrepareArchive=delegate(Camera camera,ArchiveRange requestRange,CancellationToken cancel){return wall.Prepare(camera,cancel);};
            wall.CreateEngine=()=>new VideoProcess(Assembly.GetExecutingAssembly().Location,"--fixture-wall-archive",4000);
            Field<TextBox>(form,"sdkPath").Text="unused";
            var cameras=Enumerable.Range(1,3).Select(channel=>new Camera{
                Serial="SYNTHETIC-ARCHIVE",Name="Camera "+channel,DeviceName="Fixture",Channel=channel,
                Status=Json.Serializer.DeserializeObject("{\"isEncrypt\":false}"),RecorderUtcOffset=TimeSpan.FromHours(3)
            }).ToArray();
            wall.Tiles[0].Assign(cameras[0],CameraStream.Sub);
            wall.Tiles[1].Assign(cameras[1],CameraStream.Sub);
            wall.Select(0);
            var from=new DateTime(2024,1,15,9,20,0);
            var until=new DateTime(2024,1,15,9,23,0);
            Field<DateTimePicker>(form,"from").Value=from;
            Field<DateTimePicker>(form,"until").Value=until;
            await (Task)typeof(MainForm).GetMethod("BeginArchive",Flags).Invoke(form,new object[]{true});
            var range=ArchiveRange.FromPicker(from,until);
            check(wall.Tiles.Take(2).All(tile=>tile.Playing&&tile.MatchesArchive(range)),
                "archive grid sends the same selected time interval to each assigned camera");
            typeof(MainForm).GetMethod("SelectCamera",Flags).Invoke(form,new object[]{cameras[2],false,cameras[2].Serial});
            var deadline=DateTime.UtcNow.AddSeconds(4);
            while((!wall.Active.Playing||wall.Active.Camera!=cameras[2])&&DateTime.UtcNow<deadline)await Task.Delay(30);
            check(wall.Active.Playing&&wall.Active.Camera==cameras[2]&&wall.Active.MatchesArchive(range),
                "changing cameras keeps the selected archive interval even with live autoplay disabled");
            typeof(MainForm).GetMethod("ClearArchiveMode",Flags).Invoke(form,null);

            const string key="synthetic-updated-archive-key";
            handler.FreshPlaybackStatus=new {isEncrypt=true,encryptPwd=StreamContext.VerificationHash(key)};
            object stale=new System.Collections.Generic.Dictionary<string,object>{
                {"isEncrypt",true},{"encryptPwd",StreamContext.VerificationHash("synthetic-previous-archive-key")}
            };
            for(int index=0;index<cameras.Length;index++){
                cameras[index].Status=stale;
                wall.Tiles[index].Assign(cameras[index],CameraStream.Main);
            }
            await Task.WhenAll(wall.Tiles[0].Start("unused",key,from,until),wall.Tiles[1].Start("unused",key,from,until));
            check(wall.Tiles.Take(2).All(tile=>tile.Playing&&tile.MatchesArchive(range))&&handler.KeyRefreshes==1&&handler.ReadOnlyKeyRefresh,
                "archive grid refreshes a stale verifier once per recorder and starts both channels with the valid code");
            await wall.Tiles[2].Start("unused","synthetic-wrong-archive-key",from,until);
            check(wall.Tiles[2].Engine==null&&wall.Tiles[2].Diagnostic.Contains("mismatch-after-refresh")&&handler.KeyRefreshes==2,
                "a fresh mismatch rejects the archive code before creating a video worker");

            string storePath=Path.Combine(Path.GetTempPath(),"GuardCamera-test-codes-"+Guid.NewGuid().ToString("N")+".bin");
            try{
                var store=new DeviceKeyStore(storePath);
                var cloud=Field<CloudClient>(form,"cloud");
                var target=cameras[2];
                const string common="synthetic-wrong-shared-code";
                store.SaveCommon(cloud.Host,cloud.UserId,common);
                store.Save(cloud.Host,cloud.UserId,target.Serial,key);
                typeof(MainForm).GetField("deviceKeys",Flags).SetValue(form,store);

                await wall.Tiles[2].Start("unused",store.GetForPlayback(cloud.Host,cloud.UserId,target.Serial),from,until);
                check(wall.Tiles[2].Playing&&handler.KeyRefreshes==3&&store.GetCommon(cloud.Host,cloud.UserId)==common,
                    "an archive uses the verified old code for this recorder when the shared code mismatches");

                store.Forget(cloud.Host,cloud.UserId,target.Serial);
                store.Save(cloud.Host,cloud.UserId,"SYNTHETIC-ANOTHER-RECORDER",key);
                await wall.Tiles[2].Start("unused",store.GetForPlayback(cloud.Host,cloud.UserId,target.Serial),from,until);
                check(wall.Tiles[2].Engine==null&&wall.Tiles[2].Diagnostic.Contains("mismatch-after-refresh")&&handler.KeyRefreshes==4,
                    "verified fallback never tries a saved code belonging to another recorder");
            }finally{
                typeof(MainForm).GetField("deviceKeys",Flags).SetValue(form,null);
                File.Delete(storePath);
            }
            mode.SelectedItem=1;
        }
        sealed class Handler:HttpMessageHandler {
            internal bool Reject,Expire;
            internal int Logins,Catalogues,KeyRefreshes;
            internal bool ReadOnlyKeyRefresh;
            internal object FreshPlaybackStatus;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel) {
                string json;
                if(request.RequestUri.AbsolutePath=="/v3/users/login/v2"){Logins++;json=Reject?"{\"meta\":{\"code\":9999}}":"{\"meta\":{\"code\":200},\"loginSession\":{\"sessionId\":\"synthetic-session-only\"},\"loginUser\":{\"userId\":\"synthetic-user-only\",\"username\":\"Test\"}}";}
                else if(request.RequestUri.AbsolutePath=="/v3/userdevices/v1/devices/pagelist"&&FreshPlaybackStatus!=null&&request.Headers.CacheControl!=null){
                    KeyRefreshes++;
                    ReadOnlyKeyRefresh=request.Method==HttpMethod.Get&&request.Content==null&&request.Headers.CacheControl.NoCache
                        &&!request.ToString().Contains("synthetic-updated-archive-key");
                    await Task.Delay(40,cancel);
                    json=Json.Serializer.Serialize(new {meta=new {code=200},statusInfos=new System.Collections.Generic.Dictionary<string,object>{{"SYNTHETIC-ARCHIVE",FreshPlaybackStatus}}});
                }
                else if(request.RequestUri.AbsolutePath=="/v3/userdevices/v1/devices/pagelist"){
                    Catalogues++;
                    if(Expire)return new HttpResponseMessage(HttpStatusCode.Unauthorized){Content=new StringContent("")};
                    json="{\"meta\":{\"code\":200},\"deviceInfos\":[],\"cameraInfos\":[]}";
                }
                else throw new InvalidOperationException("Unexpected mocked startup request: "+request.RequestUri.AbsolutePath);
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(json)};
            }
        }
    }
}
