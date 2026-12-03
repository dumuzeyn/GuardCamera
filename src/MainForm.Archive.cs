using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VisionDesk {
    public sealed partial class MainForm {
        Button replayWall, exportArchive, cancelArchiveExport;
        ArchiveRange activeArchive;
        bool archiveWholeWall;
        CancellationTokenSource archiveExportCancellation;
        Task exportPending=Task.FromResult(0);
        FlowLayoutPanel archiveActions;
        ArchiveTimeline archiveTimeline;
        Label archiveCatalogueStatus;
        CancellationTokenSource archiveCatalogueCancellation;
        Camera archiveCatalogueCamera;
        DateTime archiveCatalogueDay;

        Control BuildArchivePanel(FlowLayoutPanel actions){
            archiveActions=actions;
            var panel=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Margin=Padding.Empty};
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute,39));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute,39));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute,36));
            panel.Controls.Add(actions,0,0);
            var navigation=new FlowLayoutPanel {Dock=DockStyle.Fill,Margin=Padding.Empty,WrapContents=false};
            var day=new Label {Width=168,Height=32,Padding=new Padding(3,8,0,0),TextAlign=ContentAlignment.TopCenter};
            archiveCatalogueStatus=new Label {Width=220,Height=32,Padding=new Padding(6,8,0,0),AutoEllipsis=true};
            navigation.Controls.AddRange(new Control[]{
                Button("← День",delegate{MoveArchiveStart(from.Value.AddDays(-1));},false,78),
                day,
                Button("День →",delegate{MoveArchiveStart(from.Value.AddDays(1));},false,78),
                Button("−10 с",delegate{MoveArchiveStart(from.Value.AddSeconds(-10));},false,68),
                Button("+10 с",delegate{MoveArchiveStart(from.Value.AddSeconds(10));},false,68),
                archiveCatalogueStatus
            });
            panel.Controls.Add(navigation,0,1);
            archiveTimeline=new ArchiveTimeline {Dock=DockStyle.Fill,Margin=Padding.Empty};
            archiveTimeline.TimeSelected+=MoveArchiveStart;
            panel.Controls.Add(archiveTimeline,0,2);
            Action update=delegate{
                day.Text=from.Value.ToString("dd.MM.yyyy HH:mm:ss",CultureInfo.InvariantCulture);
                archiveTimeline.SetInterval(from.Value,until.Value);
            };
            from.ValueChanged+=delegate{update();RefreshArchiveCatalogue();};
            until.ValueChanged+=delegate{update();};
            update();
            return panel;
        }

        async void RefreshArchiveCatalogue(){
            var camera=archiveOpen&&cloud.IsLoggedIn&&!closing?selected:null;
            var day=from.Value.Date;
            if(camera==archiveCatalogueCamera&&(camera==null||day==archiveCatalogueDay))return;
            if(archiveCatalogueCancellation!=null)archiveCatalogueCancellation.Cancel();
            archiveCatalogueCamera=camera;
            archiveCatalogueDay=day;
            archiveTimeline.SetRecordings(null);
            archiveCatalogueStatus.Text=camera==null?"":"Поиск записей…";
            if(camera==null)return;
            using(var load=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token)){
                archiveCatalogueCancellation=load;
                try{
                    var dayRange=new ArchiveRange(day,day.AddDays(1).AddSeconds(-1));
                    var records=await cloud.ArchiveRecordings(camera,dayRange,load.Token);
                    if(load.IsCancellationRequested)return;
                    archiveTimeline.SetRecordings(records);
                    archiveCatalogueStatus.Text=records.Count==0?"За этот день записей нет":"Записей: "+records.Count;
                }catch(OperationCanceledException){}
                catch(Exception){
                    if(!load.IsCancellationRequested)archiveCatalogueStatus.Text="Список записей недоступен";
                }finally{
                    if(archiveCatalogueCancellation==load)archiveCatalogueCancellation=null;
                }
            }
        }

        void MoveArchiveStart(DateTime start){
            var duration=until.Value-from.Value;
            if(duration.TotalSeconds<1)duration=TimeSpan.FromMinutes(3);
            if(start<from.MinDate||start>from.MaxDate||start>until.MaxDate-duration)return;
            from.Value=start;
            until.Value=start+duration;
        }

        void UpdateArchiveControls(){
            bool available=!closing&&!busy&&cloud.IsLoggedIn;
            bool exporting=archiveExportCancellation!=null;
            replay.Enabled=available&&selected!=null;
            replayWall.Visible=IsWallMode;
            replayWall.Enabled=available&&IsWallMode&&wall.Tiles.Any(tile=>tile.Camera!=null);
            exportArchive.Enabled=available&&selected!=null&&!exporting;
            cancelArchiveExport.Visible=exporting;
            streamQuality.Enabled=streamQuality.Enabled&&activeArchive==null;
            RefreshArchiveCatalogue();
        }

        void ClearArchiveMode(){
            if(activeArchive==null)return;
            activeArchive=null;
            archiveWholeWall=false;
            autoPlayDelay.Stop();
            if(wall!=null)wall.UpdateTiles(delegate{
                foreach(var tile in wall.Tiles.Where(tile=>tile.IsArchive))tile.Stop();
            });
            UpdateControls();
        }

        async Task BeginArchive(bool wholeWall){
            if(closing||busy||!cloud.IsLoggedIn||(!wholeWall&&selected==null))return;
            ArchiveRange range;
            try{range=ArchiveRange.FromPicker(from.Value,until.Value);}
            catch(ArgumentException error){SetStatus(error.Message);return;}
            activeArchive=range;
            archiveWholeWall=wholeWall&&IsWallMode;
            autoPlayDelay.Stop();
            syncingBrowser=true;
            try{streamQuality.SelectedIndex=1;}
            finally{syncingBrowser=false;}
            UpdateControls();
            if(archiveWholeWall)await StartAssignedTiles(range,true);
            else await StartVideo(true);
        }

        async Task ExportArchive(){
            if(closing||busy||!cloud.IsLoggedIn||selected==null||archiveExportCancellation!=null)return;
            try{
                var range=ArchiveRange.FromPicker(from.Value,until.Value);
                var camera=selected.ForStream(CameraStream.Main);
                string encoder=ArchiveClipWriter.FindEncoder();
                if(encoder.Length==0)throw new InvalidOperationException("Для сохранения MP4 установите FFmpeg и добавьте его папку в PATH.");
                string directory=sdkPath.Text;
                if(String.IsNullOrWhiteSpace(directory))throw new InvalidOperationException("Выберите совместимый видеокомпонент в настройках.");
                string session=cloud.SessionId;
                using(var dialog=new SaveFileDialog{
                    Filter="Видео MP4|*.mp4",DefaultExt="mp4",OverwritePrompt=true,
                    FileName="archive-channel-"+camera.Channel+"-"+range.From.ToString("yyyyMMdd-HHmm")+".mp4",
                    Title="Сохранить видео из архива — MP4 без звука"
                }){
                    if(dialog.ShowDialog(this)!=DialogResult.OK||closing||session!=cloud.SessionId)return;
                    exportPending=SaveArchiveClip(camera,range,directory,encoder,dialog.FileName,session);
                    await exportPending;
                }
            }catch(DeviceKeyException error){
                diagnostic=AppInfo.DisplayName+" | "+DateTime.UtcNow.ToString("u")+" | device key check: "+error.Reason;
                if(!closing)SetStatus(error.Message);
            }catch(CloudException error){
                diagnostic=CloudDiagnostic(error);
                SetStatus(error.Message);
            }catch(OperationCanceledException){
                if(!closing)SetStatus("Сохранение архива отменено.");
            }catch(Exception error){
                if(!closing)SetStatus(error.Message);
            }
        }

        async Task SaveArchiveClip(Camera camera,ArchiveRange range,string directory,string encoder,string target,string session){
            string temporaryFile=Path.Combine(Path.GetDirectoryName(target),".guardcamera-"+Guid.NewGuid().ToString("N")+".mp4");
            bool replace=File.Exists(target);
            using(var cancellation=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
            using(var renderTarget=new Panel{Size=new Size(320,240),Visible=false})
            using(var engine=new VideoProcess()){
                var token=cancellation.Token;
                archiveExportCancellation=cancellation;
                var completed=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                engine.RenewTokens=cloud.PlayTokens;
                engine.Message+=delegate(uint type,uint code){
                    if(type==5)completed.TrySetResult(true);
                    else if(type==0||type==2)completed.TrySetException(new VideoException("archive",unchecked((int)code),-1));
                };
                engine.Failed+=delegate(Exception error){completed.TrySetException(error);};
                engine.FrameError+=delegate(string error){completed.TrySetException(new IOException(error));};
                ExceptionDispatchInfo failed=null;
                try{
                    UpdateControls();
                    if(archiveOpen)ApplyWorkspace();
                    SetStatus("Сохранение архива "+range.Caption+" · подключение…");
                    string key=await ResolvePlaybackKey(camera,GetDeviceKey(camera.Serial),token);
                    var context=await cloud.PrepareArchive(camera,range,token);
                    try{
                        await engine.Start(directory,context,renderTarget.Handle,camera,key,range.From,range.Until,token,temporaryFile,encoder);
                    }finally{context.Clear();}
                    var waiting=Stopwatch.StartNew();
                    var playbackLimit=(range.Until-range.From)+TimeSpan.FromMinutes(2);
                    while(!completed.Task.IsCompleted){
                        await Task.WhenAny(completed.Task,Task.Delay(500,token));
                        token.ThrowIfCancellationRequested();
                        if(completed.Task.IsCompleted)break;
                        if(waiting.Elapsed>=playbackLimit)throw new TimeoutException("Видеокомпонент не подтвердил конец архива. Файл не сохранён.");
                        var age=engine.FrameAge;
                        if(age==TimeSpan.MaxValue){
                            if(waiting.Elapsed>=TimeSpan.FromSeconds(35))throw new TimeoutException("Архив не отдал первый кадр за 35 секунд.");
                        }else{
                            if(age>=TimeSpan.FromSeconds(20))throw new TimeoutException("Архив перестал отдавать кадры. Файл не сохранён.");
                            SetStatus("Сохранение архива "+range.Caption+" · "+waiting.Elapsed.ToString(@"hh\:mm\:ss"));
                        }
                    }
                    await completed.Task;
                    await engine.FinishClip(token);
                    token.ThrowIfCancellationRequested();
                    if(session!=cloud.SessionId)throw new OperationCanceledException();
                    if(replace&&File.Exists(target))File.Replace(temporaryFile,target,null);
                    else File.Move(temporaryFile,target);
                    SetStatus("Видео из архива сохранено в выбранный файл.");
                }catch(Exception error){
                    var failure=error as VideoException;
                    diagnostic=AppInfo.DisplayName+" | "+DateTime.UtcNow.ToString("u")+" | archive export | stage: "+engine.LastStage+
                        " | exit: "+(engine.LastExitCode.HasValue?engine.LastExitCode.Value.ToString("X8"):"none")+
                        " | "+(failure==null?error.GetType().Name:failure.Diagnostic);
                    failed=ExceptionDispatchInfo.Capture(error);
                }
                engine.Dispose();
                if(completed.Task.IsFaulted)GC.KeepAlive(completed.Task.Exception);
                await RemoveTemporaryClip(temporaryFile);
                archiveExportCancellation=null;
                if(!closing){UpdateControls();if(archiveOpen)ApplyWorkspace();}
                if(failed!=null)failed.Throw();
            }
        }

        async Task RemoveTemporaryClip(string path){
            for(int attempt=0;attempt<10;attempt++){
                try{File.Delete(path);return;}
                catch(IOException){}
                catch(UnauthorizedAccessException){break;}
                await Task.Delay(200);
            }
            SetStatus("Не удалось удалить временный файл экспорта.");
        }
    }
}
