using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VisionDesk {
    public sealed partial class MainForm {
        string localDownloadState="idle";

        async Task DownloadLocalArchive(Camera camera,ArchiveRange range,string target,string format){
            string staging=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VisionDesk","ArchiveExport");
            string partial=Path.Combine(staging,Guid.NewGuid().ToString("N")+(format=="encoded"?".mp4":Path.GetExtension(target)));
            string traceFile=Path.ChangeExtension(target,"trace.log");
            var logGate=new object();
            Action<string> trace=delegate(string entry){
                try{lock(logGate)File.AppendAllText(traceFile,DateTime.UtcNow.ToString("o",CultureInfo.InvariantCulture)+" "+entry+Environment.NewLine);}
                catch(IOException){}
                catch(UnauthorizedAccessException){}
            };
            localDownloadState="preparing";
            using(var cancel=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
            using(var targetWindow=new Panel{Visible=false,Size=new System.Drawing.Size(320,240)})
            using(var engine=new VideoProcess()){
                archiveExportCancellation=cancel;
                var token=cancel.Token;
                var completed=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                engine.RenewTokens=cloud.PlayTokens;
                engine.Stage+=delegate(string stage){trace("worker.stage "+stage);};
                engine.NativeReport+=delegate(uint type,uint code){trace("worker.report type="+type+" code="+code);};
                engine.FirstPacket+=delegate(int type,int bytes){trace("media.first-packet type="+type+" bytes="+bytes);};
                engine.FirstFrame+=delegate{trace("media.first-decoded-frame");};
                engine.FrameError+=delegate{completed.TrySetException(new VideoException("archive-callback",engine.LastFrameErrorCode,-1));};
                engine.Message+=delegate(uint type,uint code){
                    trace("worker.event type="+type+" code="+code);
                    if(type==5)completed.TrySetResult(true);
                    else if(type==0||type==2)completed.TrySetException(new VideoException("archive-download",unchecked((int)code),-1));
                };
                engine.Failed+=delegate(Exception error){completed.TrySetException(error);};
                try{
                    Directory.CreateDirectory(staging);
                    var transport=range.ToTransportUtc(camera);
                    trace("archive.begin channel="+camera.Channel+" local="+ArchiveRange.WorkerTime(range.From)+"/"+ArchiveRange.WorkerTime(range.Until)
                        +" utc="+ArchiveRange.NativeUtcTime(transport.From)+"/"+ArchiveRange.NativeUtcTime(transport.Until));
                    string key=await ResolvePlaybackKey(camera,GetDeviceKey(camera.Serial),token);
                    trace("device-key.accepted");
                    var context=await cloud.PrepareArchive(camera,range,token,trace);
                    try{
                        if(format=="source")await engine.DownloadArchive(sdkPath.Text,context,camera,key,range,partial,token);
                        else await engine.RecordArchive(sdkPath.Text,context,targetWindow.Handle,camera,key,range,partial,format=="decoded",token);
                    }
                    finally{context.Clear();}
                    localDownloadState="receiving";
                    trace("sdk.download-accepted");
                    var elapsed=Stopwatch.StartNew();
                    var limit=(range.Until-range.From)+TimeSpan.FromMinutes(2);
                    while(!completed.Task.IsCompleted){
                        await Task.WhenAny(completed.Task,Task.Delay(500,token));
                        token.ThrowIfCancellationRequested();
                        if(completed.Task.IsCompleted)break;
                        if(elapsed.Elapsed>=limit)throw new TimeoutException("media.completion-timeout");
                        var age=engine.FrameAge;
                        if(age==TimeSpan.MaxValue){
                            if(elapsed.Elapsed>=TimeSpan.FromSeconds(40))throw new TimeoutException("media.first-packet-timeout");
                        }else if(age>=TimeSpan.FromSeconds(20)){
                            if(elapsed.Elapsed-age<(range.Until-range.From)-TimeSpan.FromSeconds(3))throw new TimeoutException("media.stalled");
                            trace("media.no-end-event; validate output duration");
                            completed.TrySetResult(true);
                        }
                    }
                    await completed.Task;
                    await engine.FinishClip(token);
                    File.Move(partial,target);
                    if(File.Exists(partial+".pts.csv"))File.Move(partial+".pts.csv",target+".pts.csv");
                    trace("archive.saved bytes="+new FileInfo(target).Length);
                    localDownloadState="saved";
                }catch(Exception error){
                    var sdkError=error as VideoException;
                    var cloudError=error as CloudException;
                    string cloudCode=cloudError==null?"":System.Text.RegularExpressions.Regex.Match(cloudError.Code,@"^(?:HTTP )?[0-9]{1,9}$").Value;
                    trace("archive.failed type="+error.GetType().Name
                        +(sdkError==null?"":" operation="+sdkError.Operation+" sdkCode="+sdkError.SdkCode+" result="+sdkError.Result)
                        +(cloudCode.Length==0?"":" cloudCode="+cloudCode)
                        +(engine.LastExitCode.HasValue?" exit="+engine.LastExitCode.Value.ToString("X8"):"")
                        +(error is TimeoutException&&error.Message.StartsWith("media.",StringComparison.Ordinal)?" point="+error.Message:""));
                    localDownloadState="failed";
                }finally{
                    engine.Dispose();
                    if(completed.Task.IsFaulted)GC.KeepAlive(completed.Task.Exception);
                    archiveExportCancellation=null;
                    if(!closing)UpdateControls();
                }
            }
            await RemoveTemporaryClip(partial);
            await RemoveTemporaryClip(partial+".pts.csv");
        }
    }
}
