using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace VisionDesk {
    public sealed partial class MainForm {
        LocalControl localControl;
        internal async void EnableLocalControl(){
            try{
                localControl=new LocalControl(DispatchLocalControl);
                await localControl.Listen();
            }catch(Exception){
                if(!closing&&!IsDisposed)SetStatus("Локальные команды недоступны. Проверьте, не запущен ли уже GuardCamera с этим режимом.");
            }
        }

        Task<object> DispatchLocalControl(IDictionary<string,object> request){
            var reply=new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            var expires=DateTime.UtcNow.AddSeconds(4);
            try{
                BeginInvoke(new Action(delegate{
                    if(DateTime.UtcNow>=expires){reply.TrySetResult(new{ok=false,error="timeout"});return;}
                    try{reply.TrySetResult(HandleLocalCommand(request));}
                    catch(Exception){reply.TrySetResult(new{ok=false,error="command_failed"});}
                }));
            }catch(InvalidOperationException){reply.TrySetResult(new{ok=false,error="closing"});}
            return reply.Task;
        }

        internal object HandleLocalCommand(IDictionary<string,object> request){
            if(closing)return new{ok=false,error="closing"};
            string action=Json.Text(request,"action");
            if(action=="status")return LocalControlStatus();
            if(action!="archive"&&action!="live"&&action!="stop")return new{ok=false,error="unknown_command"};
            if(!cloud.IsLoggedIn)return new{ok=false,error="sign_in_required"};
            if(action=="stop"){
                StopSelectedVideo();
                return LocalControlStatus();
            }
            if(busy)return new{ok=false,error="busy"};
            ArchiveRange range=null;
            if(action=="archive"){
                try{
                    range=ArchiveRange.ParseWorker(Json.Text(request,"from"),Json.Text(request,"until"));
                    if(range==null||range.From<from.MinDate||range.Until>until.MaxDate)return new{ok=false,error="invalid_range"};
                }catch(ArgumentException){return new{ok=false,error="invalid_range"};}
            }
            string device=Json.Text(request,"device");
            int channel=Json.Int(request,"channel");
            if(device.Length>0||channel!=0){
                if(device.Length==0||device.Length>128||channel<=0)return new{ok=false,error="invalid_camera"};
                var matches=cameraItems.Where(camera=>camera.Channel==channel&&
                    String.Equals(camera.DeviceName,device,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                if(matches.Length==0)return new{ok=false,error="camera_not_found"};
                if(matches.Length!=1)return new{ok=false,error="ambiguous_camera"};
                if(IsWallMode){
                    suppressAutoFill=true;
                    try{layoutMode.SelectedItem=1;}
                    finally{suppressAutoFill=false;}
                }
                SelectCamera(matches[0]);
            }
            if(selected==null)return new{ok=false,error="camera_required"};
            autoPlayDelay.Stop();
            tabs.SelectedIndex=2;
            diagnostic="";
            if(range!=null){from.Value=range.From;until.Value=range.Until;}
            StartLocalPlayback(range!=null);
            return new{ok=true,accepted=true};
        }

        async void StartLocalPlayback(bool archive){
            try{
                if(archive)await BeginArchive(false);
                else await StartVideo(false);
            }catch(Exception){if(!closing)SetStatus("Локальная команда не смогла запустить видео.");}
        }

        object LocalControlStatus(){
            string details=IsWallMode?wall.Active.Diagnostic:diagnostic;
            return new {
                ok=true, version=AppInfo.Version, loggedIn=cloud.IsLoggedIn, busy=busy,
                cameraCount=cameraItems.Count, channel=selected==null?(int?)null:selected.Channel,
                mode=activeArchive==null?"live":"archive", playing=CurrentPlaying, starting=CurrentStarting,
                exitCode=ReadDiagnosticNumber(details,@"\bexit: ([A-Fa-f0-9]{8})(?: \||$)"),
                sdkCode=ReadDiagnosticNumber(details,@"\bsdk code: (\d{1,9})(?: \||$)")
            };
        }

        static string ReadDiagnosticNumber(string details,string pattern){
            var match=Regex.Match(details,pattern,RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
            return match.Success?match.Groups[1].Value:"";
        }
    }
}
