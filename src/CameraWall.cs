using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VisionDesk {
    internal sealed class CameraWall : Panel {
        internal static readonly int[] Modes={1,4,9,12,16};
        internal const CameraStream DefaultStream=CameraStream.Main;
        readonly List<CameraTile> tiles=new List<CameraTile>();
        bool changing,arranging;
        bool fillFrame;
        internal bool FillFrame {get{return fillFrame;}set{if(fillFrame==value)return;fillFrame=value;foreach(var tile in tiles)tile.RefreshLayout();PerformLayout();}}
        internal readonly SemaphoreSlim SetupSlots=new SemaphoreSlim(2,2);
        internal Func<Camera,string,CancellationToken,Task<string>> ResolveKey;
        internal Func<Camera,CancellationToken,Task<StreamContext>> Prepare;
        internal Func<Camera,ArchiveRange,CancellationToken,Task<StreamContext>> PrepareArchive;
        internal Func<int,CancellationToken,Task<string[]>> Renew;
        internal Action<Camera> InvalidateRoutes;
        internal Func<VideoProcess> CreateEngine=()=>new VideoProcess();
        internal event Action SelectionChanged,Changed,FrameReady;
        internal event Action<CameraTile> OpenSingle;
        internal int ActiveIndex {get;private set;}
        internal CameraTile Active {get{return tiles.Count==0?null:tiles[ActiveIndex];}}
        internal IList<CameraTile> Tiles {get{return tiles.AsReadOnly();}}
        internal CameraWall(){DoubleBuffered=true;Dock=DockStyle.Fill;BackColor=Color.FromArgb(245,247,249);Margin=Padding.Empty;Padding=new Padding(2);SetCount(4);}
        internal static Size Shape(int count){if(!Modes.Contains(count))throw new ArgumentOutOfRangeException("count");int columns=count==1?1:count==4?2:count==9?3:4;return new Size(columns,(count+columns-1)/columns);}
        internal void SetCount(int count) {
            Shape(count);
            if(tiles.Count==count)return;
            UpdateTiles(delegate{
                while(tiles.Count>count){
                    var tile=tiles[tiles.Count-1];
                    tiles.RemoveAt(tiles.Count-1);
                    Controls.Remove(tile);
                    tile.Dispose();
                }
                while(tiles.Count<count){
                    var tile=new CameraTile(this,tiles.Count);
                    tiles.Add(tile);
                    Controls.Add(tile);
                    tile.Chosen+=delegate{Select(tile.Index);};
                    tile.Changed+=NotifyChanged;
                    tile.FrameReady+=delegate{var h=FrameReady;if(h!=null)h();};
                    tile.OpenSingle+=delegate{var h=OpenSingle;if(h!=null)h(tile);};
                }
                Select(Math.Min(ActiveIndex,count-1));
            });
        }
        void NotifyChanged(){if(!changing){var changed=Changed;if(changed!=null)changed();}}
        internal void UpdateTiles(Action update){
            if(changing){update();return;}
            int selected=ActiveIndex;
            changing=true;
            SuspendLayout();
            try{update();}
            finally{changing=false;ResumeLayout(true);}
            if(ActiveIndex!=selected){var selection=SelectionChanged;if(selection!=null)selection();}
            NotifyChanged();
        }
        protected override void OnLayout(LayoutEventArgs e) {
            base.OnLayout(e);
            if(changing||arranging||tiles==null||tiles.Count==0)return;
            arranging=true;
            try{
                Size shape=Shape(tiles.Count);
                Rectangle area=DisplayRectangle;
                if(fillFrame){
                    for(int i=0;i<tiles.Count;i++){
                        int col=i%shape.Width,row=i/shape.Width;
                        int left=area.Width*col/shape.Width+2,top=area.Height*row/shape.Height+2;
                        int right=Math.Max(left,area.Width*(col+1)/shape.Width-2),bottom=Math.Max(top,area.Height*(row+1)/shape.Height-2);
                        SetTileBounds(tiles[i],Rectangle.FromLTRB(left,top,right,bottom),area.Location);
                    }
                    return;
                }
                var known=tiles.FirstOrDefault(t=>t.SourceSize.Width>16&&t.SourceSize.Height>9);
                Size fallback=known==null?new Size(16,9):known.SourceSize;
                var sources=tiles.Select(t=>t.SourceSize.Width>16&&t.SourceSize.Height>9?t.SourceSize:fallback).ToArray();
                var bounds=VideoLayout.WallBounds(area.Size,shape,sources,tiles.Max(t=>t.HeaderHeight),tiles[0].Padding.Size,4);
                for(int i=0;i<tiles.Count;i++)SetTileBounds(tiles[i],bounds[i],area.Location);
            }finally{arranging=false;}
        }
        static void SetTileBounds(CameraTile tile,Rectangle bounds,Point origin){
            bounds.Offset(origin);
            if(tile.Bounds!=bounds)tile.Bounds=bounds;
        }
        internal void Select(int index){if(index<0||index>=tiles.Count)return;bool changed=index!=ActiveIndex;ActiveIndex=index;foreach(var tile in tiles)tile.Highlight=tile.Index==index;if(changing||!changed)return;var h=SelectionChanged;if(h!=null)h();}
        internal void AssignActive(Camera camera,CameraStream stream) {
            var existing=tiles.FirstOrDefault(t=>t.Camera!=null&&camera!=null&&CameraCatalog.Key(t.Camera)==CameraCatalog.Key(camera));
            if(existing!=null&&existing!=Active){Select(existing.Index);return;}Active.Assign(camera,stream);
        }
        internal void StopAll(){UpdateTiles(delegate{foreach(var tile in tiles)tile.Stop();});}
        protected override void Dispose(bool disposing){if(disposing){changing=true;StopAll();}base.Dispose(disposing);}
    }

    internal sealed class CameraTile : Panel {
        readonly CameraWall owner;
        readonly Label heading=new Label(),message=new Label();
        readonly Panel viewport=new Panel(),surface=new Panel();
        readonly System.Windows.Forms.Timer watchdog=new System.Windows.Forms.Timer{Interval=1000};
        readonly System.Windows.Forms.Timer retryTimer=new System.Windows.Forms.Timer{Interval=1500};
        CancellationTokenSource lifetime;
        string key="",directory="";
        string previousFailure="";
        DateTime? from,until;
        bool highlight;
        readonly LiveRecovery recovery=new LiveRecovery();
        long attemptStarted,healthySince;
        Size source=new Size(16,9);
        internal readonly int Index;
        internal Size SourceSize {get{return source;}}
        internal int HeaderHeight {get{return heading.Height;}}
        internal string StatusText {get{return message.Text;}}
        internal Camera Camera {get;private set;}
        internal CameraStream Stream {get;private set;}
        internal VideoProcess Engine {get;private set;}
        internal bool Playing {get;private set;}
        internal bool Starting {get;private set;}
        internal bool IsArchive {get{return from.HasValue;}}
        internal bool MatchesArchive(ArchiveRange range){
            return range==null?!IsArchive:from==range.From&&until==range.Until;
        }
        internal bool Audio;
        internal string Diagnostic="";
        internal event Action Chosen,Changed,FrameReady,OpenSingle;
        internal bool Highlight {get{return highlight;}set{highlight=value;BackColor=value?Color.FromArgb(28,178,124):Color.FromArgb(57,70,77);}}
        internal CameraTile(CameraWall wall,int index) {
            owner=wall;Index=index;DoubleBuffered=true;Dock=DockStyle.None;Margin=new Padding(2);Padding=new Padding(2);
            heading.Dock=DockStyle.Top;heading.Height=27;heading.ForeColor=Color.White;heading.BackColor=Color.FromArgb(36,48,55);heading.Padding=new Padding(5,4,0,0);heading.AutoEllipsis=true;
            viewport.Dock=DockStyle.Fill;viewport.BackColor=Color.FromArgb(21,30,36);surface.BackColor=Color.Black;viewport.Controls.Add(surface);
            message.Dock=DockStyle.Fill;message.TextAlign=ContentAlignment.MiddleCenter;message.ForeColor=Color.FromArgb(184,198,207);message.Padding=new Padding(6);message.AutoEllipsis=true;viewport.Controls.Add(message);
            Controls.Add(viewport);Controls.Add(heading);viewport.SizeChanged+=delegate{LayoutFrame();};
            foreach(Control control in new Control[]{this,heading,viewport,surface,message}){control.MouseDown+=delegate{var h=Chosen;if(h!=null)h();};control.DoubleClick+=delegate{var h=OpenSingle;if(h!=null)h();};}
            watchdog.Tick+=delegate{CheckHealth();};
            retryTimer.Tick+=async delegate{retryTimer.Stop();if(lifetime!=null&&!lifetime.IsCancellationRequested)await StartAttempt();};
            Assign(null,CameraWall.DefaultStream);
        }
        void Notify(){var h=Changed;if(h!=null)h();}
        void Dispatch(Action action){if(IsDisposed||Disposing||!IsHandleCreated)return;try{BeginInvoke(new Action(delegate{if(!IsDisposed&&!Disposing)action();}));}catch(InvalidOperationException){}}
        void LayoutFrame(){
            Rectangle bounds=owner.FillFrame?VideoLayout.CoverBounds(viewport.ClientSize,source):VideoLayout.Bounds(viewport.ClientSize,source,false);
            if(surface.Bounds!=bounds)surface.Bounds=bounds;
            if(message.Visible&&viewport.Controls.GetChildIndex(message)!=0)message.BringToFront();
        }
        internal void RefreshLayout(){LayoutFrame();}
        internal void Assign(Camera camera,CameraStream stream){if(Camera==camera&&Stream==stream)return;Stop();Diagnostic="";previousFailure="";Camera=camera;Stream=stream;source=new Size(16,9);if(!owner.FillFrame)owner.PerformLayout();LayoutFrame();heading.Text=(Index+1)+" · "+(camera==null?"Свободная ячейка":camera.Name);message.Text=camera==null?"Выберите ячейку, затем камеру слева":"Нажмите «Запуск» для этой ячейки";Notify();}
        internal async Task Start(string path,string deviceKey,DateTime? start,DateTime? end) {
            if(Camera==null)return;
            if(!IsHandleCreated)CreateHandle();
            Stop();previousFailure="";directory=path;key=deviceKey;from=start;until=end;recovery.Reset();lifetime=new CancellationTokenSource();await StartAttempt();
        }
        async Task StartAttempt() {
            var current=lifetime;if(current==null||current.IsCancellationRequested||Camera==null)return;
            var token=current.Token;
            Starting=true;Playing=false;message.Visible=true;message.Text=recovery.Attempt>1?"Повторное подключение · "+recovery.Attempt+"…":"Очередь подключения…";Notify();
            bool entered=false;StreamContext context=null;Task<StreamContext> preparation=null;VideoProcess engine=null;
            var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            try {
                string playbackKey=key;
                if(owner.ResolveKey==null)StreamContext.ValidateKey(Camera,playbackKey);
                else playbackKey=await owner.ResolveKey(Camera,playbackKey,token);
                await owner.SetupSlots.WaitAsync(token);entered=true;token.ThrowIfCancellationRequested();
                key=playbackKey;
                message.Text="Подготовка подключения…";Notify();
                engine=owner.CreateEngine();Engine=engine;engine.RenewTokens=owner.Renew;
                engine.PictureSize+=delegate(int w,int h){Dispatch(delegate{if(Engine!=engine||source==new Size(w,h))return;source=new Size(w,h);if(!owner.FillFrame)owner.PerformLayout();LayoutFrame();});};
                engine.FirstFrame+=delegate{Dispatch(delegate{if(Engine!=engine||Playing)return;ready.TrySetResult(true);healthySince=Stopwatch.GetTimestamp();watchdog.Start();Starting=false;Playing=true;surface.Visible=true;message.Visible=false;LayoutFrame();heading.Text="● "+(Index+1)+" · "+Camera.Name+" · "+(Stream==CameraStream.Main?"HD":"SD");Diagnostic="first frame received | size: "+source.Width+"x"+source.Height+" | stream: "+(int)Stream+" | attempt: "+recovery.Attempt+(previousFailure.Length==0?"":" | recovered from: "+previousFailure);Notify();var h=FrameReady;if(h!=null)h();});};
                engine.Message+=delegate(uint type,uint code){Dispatch(delegate{if(Engine!=engine)return;if(type==0||type==2){ready.TrySetResult(false);Fail(code,VideoException.Describe((int)code));}else if(type==3&&!Playing)message.Text="Соединение установлено.\nОжидание кадра…";else if(type==5){ready.TrySetResult(false);Stop();message.Text="Архив завершён";}});};
                engine.Failed+=delegate(Exception error){Dispatch(delegate{if(Engine==engine){ready.TrySetResult(false);WorkerFailure(engine,error.Message);}});};
                engine.FrameError+=delegate(string error){Dispatch(delegate{if(Engine==engine){Diagnostic=error;Notify();}});};
                var camera=Camera.ForStream(from.HasValue?CameraStream.Main:Stream);
                using(var setup=CancellationTokenSource.CreateLinkedTokenSource(token)){
                    setup.CancelAfter(15000);
                    preparation=from.HasValue&&owner.PrepareArchive!=null
                        ?owner.PrepareArchive(camera,new ArchiveRange(from.Value,until.Value),setup.Token)
                        :owner.Prepare(camera,setup.Token);
                    var probe=engine.Probe(directory,"",setup.Token);await Task.WhenAll(preparation,probe);context=preparation.Result;
                    setup.Token.ThrowIfCancellationRequested();
                }
                token.ThrowIfCancellationRequested();if(Engine!=engine)return;
                attemptStarted=Stopwatch.GetTimestamp();watchdog.Start();message.Text="Ожидание первого кадра…";
                await engine.Start(directory,context,surface.Handle,camera,playbackKey,from,until,token);
                // Keep at most two expensive initial negotiations active. Do
                // not occupy a slot indefinitely for an unavailable channel.
                await Task.WhenAny(ready.Task,Task.Delay(6000,token));token.ThrowIfCancellationRequested();
            }catch(OperationCanceledException){
                // HttpClient can cancel its own timeout while the cell's token
                // remains live. That is not a user Stop: recover or finish it.
                if(lifetime==current&&!token.IsCancellationRequested&&(engine==null||Engine==engine)){
                    if(engine!=null)WorkerFailure(engine,"Истекло время подготовки подключения.","startup authorization timeout");
                    else{Stop();message.Text="Истекло время подготовки подключения. Повторите запуск.";Notify();}
                }
            }
            catch(Exception error){
                if(lifetime==current&&!token.IsCancellationRequested&&(engine==null||Engine==engine)){
                    var cloudError=error as CloudException;
                    var sdkError=error as VideoException;
                    if(cloudError!=null)ShowCloudIssue(cloudError);
                    else if(sdkError!=null)Fail((uint)sdkError.SdkCode,sdkError.Message);
                    else if(engine!=null&&(error is TimeoutException||error is System.IO.IOException||error is System.Net.Http.HttpRequestException))WorkerFailure(engine,error.Message);
                    else{
                        var keyError=error as DeviceKeyException;
                        Diagnostic=keyError!=null?"device key check | "+keyError.Reason:"startup error: "+error.GetType().Name;
                        Stop();message.Text=error.Message;Notify();
                    }
                }
            }
            finally{if(context!=null)context.Clear();else if(preparation!=null)ClearTokensLater(preparation);if(entered)owner.SetupSlots.Release();}
        }
        static void ClearTokensLater(Task<StreamContext> preparation){preparation.ContinueWith(t=>{if(t.Status==TaskStatus.RanToCompletion)t.Result.Clear();},TaskScheduler.Default);}
        static TimeSpan Elapsed(long tick){return TimeSpan.FromSeconds(Math.Max(0,(Stopwatch.GetTimestamp()-tick)/(double)Stopwatch.Frequency));}
        internal void CheckHealth(){if(Engine==null)return;var form=FindForm();if(form!=null&&form.WindowState==FormWindowState.Minimized)return;if(Playing){if(Engine.FrameAge>=TimeSpan.FromSeconds(20)){Fail(2027,"Новые кадры не поступают 20 секунд.",true);return;}recovery.Healthy(Elapsed(healthySince));}else if(Starting&&Elapsed(attemptStarted)>=TimeSpan.FromSeconds(35))Fail(2027,"Ожидание первого кадра превысило 35 секунд.",true);}
        internal void ShowIssue(string text){Stop();Diagnostic="cell preparation failed | "+text;message.Text=text;Notify();}
        void ShowCloudIssue(CloudException error){
            Stop();
            Diagnostic=error.Diagnostic;
            message.Text=error.Message;
            Notify();
        }
        void WorkerFailure(VideoProcess engine,string text,string reason="video worker exited") {
            var denied=engine.TokenAccessDenial;
            if(denied!=null){ShowCloudIssue(denied);return;}
            Diagnostic=reason+" | stage: "+engine.LastStage+" | exit: "+(engine.LastExitCode.HasValue?engine.LastExitCode.Value.ToString("X8"):"pending")+" | report: "+engine.LastNativeReport+" | stream: "+(int)Stream;
            previousFailure=Diagnostic;
            watchdog.Stop();Engine=null;engine.Dispose();Playing=false;Audio=false;surface.Visible=false;message.Visible=true;
            if(owner.InvalidateRoutes!=null)owner.InvalidateRoutes(Camera);
            if(!ScheduleRecovery(0)){Stop();message.Text=text;}Notify();
        }
        bool ScheduleRecovery(uint code){
            if(from.HasValue||lifetime==null||lifetime.IsCancellationRequested||!recovery.Plan(code,Stream,Index,true))return false;
            Stream=recovery.Target;
            Starting=true;
            retryTimer.Interval=recovery.DelayMs;
            string reason=VideoException.CanTryOther(code)?"Канал или выбранный поток недоступен.":code==2604?"Регистратор не в сети.":code==2610?"Достигнут лимит подключений.":code==0?"Видеопроцесс перезапускается.":"Поток прерван. Подключаю заново.";
            message.Text=reason+(code==0?"":"\nКод SDK: "+code)+"\nПауза перед повтором: "+Math.Ceiling(recovery.DelayMs/1000.0)+" с · "+(Stream==CameraStream.Main?"HD":"SD");
            retryTimer.Start();
            return true;
        }
        void Fail(uint code,string text,bool local=false) {
            var denied=Engine==null?null:Engine.TokenAccessDenial;
            if(denied!=null){ShowCloudIssue(denied);return;}
            Diagnostic=(local?(Playing?"frame stalled | timeout: 20s":"first frame watchdog | timeout: 35s"):"video SDK | code: "+code)+" | stream: "+(int)Stream+" | attempt: "+recovery.Attempt;
            previousFailure=Diagnostic;
            if(owner.InvalidateRoutes!=null)owner.InvalidateRoutes(Camera);watchdog.Stop();var engine=Engine;Engine=null;if(engine!=null)engine.Dispose();Playing=false;Audio=false;surface.Visible=false;message.Visible=true;
            if(!ScheduleRecovery(code)){Stop();message.Text=text+(local?"":"\nКод SDK: "+code);}Notify();
        }
        internal void Stop(){watchdog.Stop();retryTimer.Stop();var current=lifetime;lifetime=null;if(current!=null){current.Cancel();current.Dispose();}var engine=Engine;Engine=null;if(engine!=null)engine.Dispose();Starting=Playing=Audio=false;key="";surface.Visible=false;message.Visible=true;heading.Text=(Index+1)+" · "+(Camera==null?"Свободная ячейка":Camera.Name);message.Text=Camera==null?"Выберите ячейку, затем камеру слева":"Просмотр остановлен";Notify();}
        protected override void Dispose(bool disposing){if(disposing){Stop();watchdog.Dispose();retryTimer.Dispose();}base.Dispose(disposing);}
    }
}
