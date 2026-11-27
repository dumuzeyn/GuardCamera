using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VisionDesk {
    internal static class BrowseTests {
        static readonly BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
        static Camera Camera(int channel,string serial="SYNTHETICWALL"){return new Camera{Serial=serial,Channel=channel,Name="Camera "+channel.ToString("00"),DeviceName="Учебная зона",Status=Json.Serializer.DeserializeObject("{\"isEncrypt\":false}")};}
        internal static void Run(Action<bool,string> check) {
            foreach(int count in CameraWall.Modes){Size shape=CameraWall.Shape(count);check(shape.Width*shape.Height==count,"grid shape has exactly "+count+" cells");}
            foreach(Size source in new[]{new Size(640,480),new Size(1920,1080),new Size(704,576)}) {
                var bounds=VideoLayout.WallBounds(new Size(920,380),new Size(4,4),Enumerable.Repeat(source,16).ToArray(),27,new Size(4,4),4);
                check(bounds.All(b=>b.Width>0&&b.Height>31&&new Rectangle(0,0,920,380).Contains(b)&&Math.Abs((b.Width-4)*source.Height-(b.Height-31)*source.Width)<=Math.Max(source.Width,source.Height)),"16-cell windows follow decoded aspect ratio including D1: "+source);
                check(!bounds[0].IntersectsWith(bounds[1])&&!bounds[0].IntersectsWith(bounds[4]),"aspect-aware cells do not overlap: "+source);
            }
            var cameras=Enumerable.Range(1,16).Select(i=>Camera(i)).ToList();cameras.Add(Camera(1,"OTHERDEVICE"));
            check(CameraCatalog.Groups(cameras,"").Count()==2,"devices with equal friendly names remain separate by serial");
            check(CameraCatalog.Groups(cameras,"  уЧЕБНАЯ ЗОНА ").Sum(g=>g.Count())==17,"device search handles Russian case and surrounding whitespace");
            check(CameraCatalog.Groups(cameras,"Camera 16").Single().Single().Channel==16,"camera-name search keeps only matching channels");
            check(CameraCatalog.Groups(cameras,"otherdevice").Single().Key=="OTHERDEVICE","device serial is searchable without changing the cloud list");
            using(var wall=new CameraWall()) {
                var retained=wall.Active;
                int detachments=0;
                retained.ParentChanged+=delegate{detachments++;};
                wall.Active.Assign(cameras[0],CameraStream.Sub);wall.SetCount(16);wall.Select(15);wall.AssignActive(cameras[0],CameraStream.Main);
                check(wall.ActiveIndex==0&&wall.Tiles.Count(t=>t.Camera==cameras[0])==1,"assigning an already-open camera selects its cell without duplicate streams");
                wall.Select(15);wall.SetCount(4);check(wall.ActiveIndex==3&&wall.Tiles[0].Camera==cameras[0],"shrinking grid preserves remaining cells and clamps selected index");
                check(detachments==0&&ReferenceEquals(retained,wall.Tiles[0]),"resizing the grid never reparents retained video tiles");
                int updates=0;wall.Changed+=delegate{updates++;};
                wall.UpdateTiles(delegate{wall.Tiles[1].Assign(cameras[1],CameraStream.Main);wall.Tiles[2].Assign(cameras[2],CameraStream.Main);});
                check(updates==1,"a bulk tile assignment publishes one UI refresh");
                wall.Tiles[0].ShowIssue("Синтетический код не задан");check(wall.Tiles[0].Diagnostic.Contains("preparation failed"),"preparation failures remain available to the copy-diagnostic button");
            }
            string root=Path.Combine(Path.GetTempPath(),"VisionDesk-view-tests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
            try {
                string file=Path.Combine(root,"last-view.bin");var store=new ViewHistoryStore(file);
                var scene=new ViewScene{Count=12,Recorder="SYNTHETICWALL",Slots=new List<ViewSlot>{new ViewSlot{Index=0,Serial="SYNTHETICWALL",Channel=1,Stream=CameraStream.Main},new ViewSlot{Index=11,Serial="OTHERDEVICE",Channel=2,Stream=CameraStream.Sub}}};
                store.Save("api.guardingvisionru.com","test-user",scene);var saved=new ViewHistoryStore(file).Get("api.guardingvisionru.com","test-user");
                check(saved.Count==12&&saved.Recorder=="SYNTHETICWALL"&&saved.Slots[1].Index==11&&saved.Slots[1].Stream==CameraStream.Sub,"last view round-trips recorder context, grid, empty gaps, channel and per-cell quality");
                check(store.Get("api.guardingvisionru.com","other-user")==null&&store.Get("api.guardingvision.com","test-user")==null,"last view is isolated by account and cloud");
                check(!Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("SYNTHETICWALL"),"last-view camera identifiers are encrypted on disk");
                store.Save("api.guardingvisionru.com","test-user",scene);check(!File.Exists(file+".bak"),"history replacement leaves no stale backup");
                bool rejected=false;try{scene.Slots.Add(new ViewSlot{Index=0,Serial="INVALID",Channel=1,Stream=CameraStream.Main});store.Save("api.guardingvisionru.com","test-user",scene);}catch(InvalidDataException){rejected=true;}check(rejected,"duplicate or invalid history cells are rejected before replacing the saved view");
                using(var form=new MainForm(true)){
                    var formType=typeof(MainForm);
                    var cloud=(CloudClient)formType.GetField("cloud",Flags).GetValue(form);
                    typeof(CloudClient).GetProperty("SessionId").GetSetMethod(true).Invoke(cloud,new object[]{"synthetic-session"});
                    typeof(CloudClient).GetProperty("UserId").GetSetMethod(true).Invoke(cloud,new object[]{"synthetic-user"});
                    string keys=Path.Combine(root,"device-codes.bin");
                    formType.GetField("deviceKeys",Flags).SetValue(form,new DeviceKeyStore(keys));
                    using(var editor=(Control)formType.GetMethod("CreateDeviceKeyEditor",Flags).Invoke(form,null)){
                        var field=editor.Controls.OfType<TextBox>().Single();
                        field.Text="synthetic-device-code";
                        var save=editor.Controls.OfType<Button>().Single(b=>b.Text=="Сохранить");
                        typeof(Button).GetMethod("OnClick",Flags).Invoke(save,new object[]{EventArgs.Empty});
                        var reopened=new DeviceKeyStore(keys);
                        check(field.UseSystemPasswordChar&&field.Text.Length==0&&cameras.All(camera=>reopened.GetForPlayback(cloud.Host,cloud.UserId,camera.Serial)=="synthetic-device-code"),"one masked input saves a common code for all recorder channels");
                        reopened.Save("api.guardingvisionru.com","synthetic-user",cameras[0].Serial,"old-recorder-code");
                        reopened.SaveCommon("apiirus.guardingvisionru.com","synthetic-user","synthetic-shared-ru");
                        check(reopened.GetForPlayback("api.guardingvisionru.com","synthetic-user",cameras[0].Serial)=="synthetic-shared-ru"
                            &&reopened.GetForPlayback("api.guardingvisionru.com","other-user",cameras[0].Serial)=="","shared code has priority across Russian cloud aliases and is isolated by account");
                        reopened.ForgetCommon("api.guardingvisionru.com","synthetic-user");
                        check(reopened.GetForPlayback("apiirus.guardingvisionru.com","synthetic-user",cameras[0].Serial)=="old-recorder-code"
                            &&reopened.GetCommon(cloud.Host,cloud.UserId)=="synthetic-device-code","forgetting a shared code preserves old per-device keys and other cloud settings");
                        reopened.SaveCommon("apiirus.guardingvisionru.com","other-user","synthetic-other-account");
                    }
                    var second=cameras.Last();
                    form.SaveIndividualDeviceCode(second,"synthetic-other-device-code",CancellationToken.None).GetAwaiter().GetResult();
                    var afterOverride=new DeviceKeyStore(keys);
                    check(afterOverride.GetForPlayback(cloud.Host,cloud.UserId,second.Serial)=="synthetic-other-device-code"
                        &&afterOverride.GetForPlayback(cloud.Host,cloud.UserId,cameras[0].Serial)=="synthetic-device-code",
                        "a saved recorder override wins only for that recorder");
                    check(afterOverride.GetCommon("api.guardingvisionru.com","other-user")=="synthetic-other-account",
                        "saving an override merges newer entries from another client instance");
                    afterOverride.ForgetOverride(cloud.Host,cloud.UserId,second.Serial);
                    check(afterOverride.GetForPlayback(cloud.Host,cloud.UserId,second.Serial)=="synthetic-device-code",
                        "resetting a recorder override restores the account's common code");
                    CheckCameraSelection(form,cloud,cameras,root,check);
                    cloud.Dispose();
                }
            }finally{Directory.Delete(root,true);}
            using(var form=new MainForm(true)) {
                IntPtr handle=form.Handle;var items=(List<Camera>)typeof(MainForm).GetField("cameraItems",Flags).GetValue(form);items.AddRange(cameras);
                typeof(MainForm).GetMethod("RenderCameraTree",Flags).Invoke(form,null);typeof(MainForm).GetMethod("RenderDevices",Flags).Invoke(form,new object[]{items});
                var tree=(TreeView)typeof(MainForm).GetField("cameras",Flags).GetValue(form);check(tree.Nodes.Count==2,"UI device tree groups by physical device rather than display name");
                ((TextBox)typeof(MainForm).GetField("deviceSearch",Flags).GetValue(form)).Text="Camera 16";
                check(tree.Nodes.Count==2,"typing in search does not rebuild the view before the debounce expires");
                typeof(MainForm).GetMethod("FlushBrowserSearch",Flags).Invoke(form,null);
                check(tree.Nodes.Count==1&&tree.Nodes[0].Nodes.Count==1&&items.Count==17,"search filters the UI without deleting the original camera catalogue");
                var mode=(ComboBox)typeof(MainForm).GetField("layoutMode",Flags).GetValue(form);
                foreach(int count in new[]{4,9,12,16,1}){mode.SelectedItem=count;check(form.IsWallMode==(count>1),"UI switches to layout "+count+" without account login or native playback");}
                mode.SelectedItem=4;
                form.FillEmptyWall(cameras[0]);
                var grid=(CameraWall)typeof(MainForm).GetField("wall",Flags).GetValue(form);
                check(grid.Tiles.All(tile=>tile.Camera!=null&&tile.Stream==CameraStream.Main),"new grid cells use the main stream again, including automatically placed cameras");
                var open=typeof(MainForm).GetMethod("OpenCamera",Flags);
                open.Invoke(form,new object[]{cameras.Last()});
                check(grid.Active.Camera==cameras.Last()&&grid.Tiles.Count(tile=>tile.Camera!=null)==1,"a click on another recorder replaces the grid and leaves unused cells blank");
                open.Invoke(form,new object[]{cameras[8]});
                check(grid.Active.Camera==cameras[8]&&grid.Tiles.All(tile=>tile.Camera!=null&&tile.Camera.Serial==cameras[8].Serial),"switching back opens the clicked camera and fills only its recorder");
                open.Invoke(form,new object[]{cameras[9]});
                check(grid.Active.Camera==cameras[9]&&grid.Tiles.All(tile=>tile.Camera.Serial==cameras[9].Serial),"clicking a camera already in the grid selects its existing tile");
                ((TextBox)typeof(MainForm).GetField("deviceSearch",Flags).GetValue(form)).Clear();
                typeof(MainForm).GetField("layoutRecorder",Flags).SetValue(form,null);
                typeof(MainForm).GetMethod("RenderCameraTree",Flags).Invoke(form,null);
                tree.SelectedNode=tree.Nodes.Cast<TreeNode>().Single(rootNode=>rootNode.Nodes.Cast<TreeNode>().Any(node=>node.Tag==cameras.Last()));
                typeof(MainForm).GetMethod("TreeCameraSelected",Flags).Invoke(form,new object[]{true});
                check(grid.Active.Camera==cameras.Last(),"selecting a recorder in the viewer switches to its first camera");
                ((CloudClient)typeof(MainForm).GetField("cloud",Flags).GetValue(form)).Dispose();
            }
        }
        static void CheckCameraSelection(MainForm form,CloudClient cloud,List<Camera> catalogue,string root,Action<bool,string> check){
            Type type=typeof(MainForm);
            var store=new CameraSelectionStore(Path.Combine(root,"layouts"));
            type.GetField("cameraSelections",Flags).SetValue(form,store);
            ((TextBox)type.GetField("sdkPath",Flags).GetValue(form)).Text="";
            ((CheckBox)type.GetField("autoPlay",Flags).GetValue(form)).Checked=false;
            var local=catalogue[0];
            var extra=catalogue.Last();
            var unrelated=Camera(2,"THIRDRECORDER");
            ((List<Camera>)type.GetField("cameraItems",Flags).GetValue(form)).AddRange(catalogue.Concat(new[]{unrelated}));
            string serial=local.Serial;
            string externalKey=CameraCatalog.Key(extra);
            store.Save(cloud.Host,cloud.UserId,serial,CameraSelectionStore.AddedCameras,new[]{externalKey});
            store.Save(cloud.Host,cloud.UserId,serial,4,new[]{CameraCatalog.Key(catalogue[7]),externalKey});
            store.Save(cloud.Host,cloud.UserId,serial,9,new[]{CameraCatalog.Key(catalogue[12])});
            store.Save(cloud.Host,cloud.UserId,serial,16,new[]{CameraCatalog.Key(catalogue[14])});
            store.Save(cloud.Host,cloud.UserId,serial,1,new[]{externalKey});
            check(new CameraSelectionStore(Path.Combine(root,"layouts")).Get(cloud.Host,cloud.UserId,serial,4).SequenceEqual(new[]{CameraCatalog.Key(catalogue[7]),externalKey})
                &&store.Get(cloud.Host,cloud.UserId,extra.Serial,4)==null&&store.Get(cloud.Host,"other-user",serial,4)==null,
                "saved camera selections are encrypted and isolated by recorder, account and layout size");
            typeof(MainForm).GetMethod("OpenCamera",Flags).Invoke(form,new object[]{local});
            var tree=(TreeView)type.GetField("cameras",Flags).GetValue(form);
            check(tree.Nodes.Count==3&&tree.Nodes[0].Nodes.Cast<TreeNode>().All(node=>((Camera)node.Tag).Serial==serial)
                &&tree.Nodes[1].Nodes.Count==1&&tree.Nodes[1].Nodes[0].Tag==extra
                &&tree.Nodes[2].Text=="Добавить камеры…","the sidebar lists the current recorder, only explicitly added cameras, and an add action at the bottom");
            var mode=(ComboBox)type.GetField("layoutMode",Flags).GetValue(form);
            var wall=(CameraWall)type.GetField("wall",Flags).GetValue(form);
            mode.SelectedItem=4;
            check(wall.Tiles[0].Camera==catalogue[7]&&wall.Tiles[1].Camera==extra&&wall.Tiles.Skip(2).All(tile=>tile.Camera==null),
                "a chosen four-camera layout preserves its selected local and added cameras and leaves its remaining cells empty");
            tree.SelectedNode=tree.Nodes[1].Nodes[0];
            type.GetMethod("TreeCameraSelected",Flags).Invoke(form,new object[]{true});
            check(wall.Active.Camera==extra&&(string)type.GetField("layoutRecorder",Flags).GetValue(form)==serial,
                "clicking an added camera leaves the viewer scoped to its original recorder");
            mode.SelectedItem=9;
            check(wall.Tiles[0].Camera==catalogue[12]&&wall.Tiles.Skip(1).All(tile=>tile.Camera==null),"nine-camera mode restores its own selection");
            mode.SelectedItem=16;
            check(wall.Tiles[0].Camera==catalogue[14]&&wall.Tiles.Skip(1).All(tile=>tile.Camera==null),"sixteen-camera mode restores its own selection");
            mode.SelectedItem=1;
            check(type.GetField("selected",Flags).GetValue(form)==extra,"single-camera mode can use a camera explicitly added from another recorder");
            mode.SelectedItem=4;
            check(wall.Tiles[0].Camera==catalogue[7]&&wall.Tiles[1].Camera==extra,"returning to a mode restores its own camera choices");
        }
        static StreamContext Context(){return new StreamContext{FeatureCode="0123456789abcdef0123456789abcdef",UserId="synthetic-grid-user",Cas="127.0.0.1",CasPort=9,Stun="127.0.0.1",StunPort=9,Vtm="127.0.0.1",VtmPort=9,Tokens=Enumerable.Repeat("synthetic-token",10).ToArray()};}
        internal static Task ProcessChecks(Action<bool,string> check) {
            var completion=new TaskCompletionSource<bool>();var thread=new Thread(delegate(){
                using(var host=new Form()) {
                    IntPtr handle=host.Handle;
                    host.BeginInvoke(new Action(async delegate {
                        try {
                            await StartupTests.Run(check);
                            string self=Assembly.GetExecutingAssembly().Location;int created=0;
                            using(var wall=new CameraWall()){
                                host.Controls.Add(wall);wall.CreateEngine=()=>new VideoProcess(self,"--fixture-wall-no-pulse",4000);wall.Prepare=delegate{return Task.FromResult(Context());};wall.InvalidateRoutes=delegate{};
                                wall.Tiles[0].Assign(Camera(1),CameraStream.Main);wall.Tiles[1].Assign(Camera(2),CameraStream.Main);await Task.WhenAll(wall.Tiles[0].Start("unused","",null,null),wall.Tiles[1].Start("unused","",null,null));
                                var stable=wall.Tiles[1].Engine;bool restored=true;
                                for(int outage=0;outage<5;outage++){
                                    var tile=wall.Tiles[0];var old=tile.Engine;typeof(VideoProcess).GetField("lastFrameTick",Flags).SetValue(old,System.Diagnostics.Stopwatch.GetTimestamp()-21*System.Diagnostics.Stopwatch.Frequency);tile.CheckHealth();
                                    var timer=(System.Windows.Forms.Timer)typeof(CameraTile).GetField("retryTimer",Flags).GetValue(tile);check(timer.Enabled&&tile.Starting&&!tile.Playing&&timer.Interval>=1500,"stalled live cell schedules paced recovery: outage "+(outage+1));timer.Interval=20;
                                    var deadline=DateTime.UtcNow.AddSeconds(4);while(!tile.Playing&&DateTime.UtcNow<deadline)await Task.Delay(20);restored&=tile.Playing&&tile.Engine!=old&&wall.Tiles[1].Engine==stable&&wall.Tiles[1].Playing;
                                }
                                check(restored,"five consecutive lost-frame recoveries replace only the failed worker and preserve a healthy cell");
                                var stopped=wall.Tiles[0];typeof(VideoProcess).GetField("lastFrameTick",Flags).SetValue(stopped.Engine,System.Diagnostics.Stopwatch.GetTimestamp()-21*System.Diagnostics.Stopwatch.Frequency);stopped.CheckHealth();stopped.Stop();await Task.Delay(80);check(stopped.Engine==null&&!stopped.Starting&&!((System.Windows.Forms.Timer)typeof(CameraTile).GetField("retryTimer",Flags).GetValue(stopped)).Enabled,"Stop cancels ongoing automatic recovery without reopening the cell");
                            }
                            using(var wall=new CameraWall()) {
                                host.Controls.Add(wall);wall.CreateEngine=()=>new VideoProcess(self,++created==2?"--fixture-wall-error":"--fixture-wall",4000);wall.Prepare=delegate{return Task.FromResult(Context());};wall.InvalidateRoutes=delegate{};
                                wall.Tiles[0].Assign(Camera(1),CameraStream.Sub);wall.Tiles[1].Assign(Camera(2),CameraStream.Sub);
                                await Task.WhenAll(wall.Tiles[0].Start("unused","",null,null),wall.Tiles[1].Start("unused","",null,null));await Task.Delay(120);
                                check(wall.Tiles[0].Playing&&wall.Tiles[0].Engine.IsRunning&&!wall.Tiles[1].Playing,"a failed camera worker leaves another cell playing; cell 1: "+wall.Tiles[0].Diagnostic+"; cell 2: "+wall.Tiles[1].Diagnostic+"; handles: "+wall.Tiles[0].IsHandleCreated+", playing: "+wall.Tiles[0].Playing);
                                wall.SetCount(9);await Task.Delay(30);check(wall.Tiles[0].Playing&&wall.Tiles[0].Engine.IsRunning,"increasing grid size preserves an existing playback worker");wall.SetCount(4);
                                wall.Tiles[1].Assign(Camera(3),CameraStream.Sub);await wall.Tiles[1].Start("unused","",null,null);await Task.Delay(80);wall.Tiles[1].Stop();
                                check(wall.Tiles[0].Playing&&wall.Tiles[0].Engine.IsRunning,"stopping or replacing the active cell does not stop other cells");
                                wall.StopAll();check(wall.Tiles.All(t=>t.Engine==null&&!t.Playing&&!t.Starting),"stop all closes every worker and clears cell state");
                                int setups=0,max=0;wall.Prepare=async delegate(Camera c,CancellationToken token){setups++;max=Math.Max(max,setups);try{await Task.Delay(150,token);return Context();}finally{setups--;}};
                                foreach(var tile in wall.Tiles)tile.Assign(Camera(tile.Index+1),CameraStream.Sub);
                                var tasks=wall.Tiles.Select(t=>t.Start("unused","",null,null)).ToArray();await Task.Delay(50);wall.StopAll();await Task.WhenAll(tasks);
                                check(max<=2&&wall.SetupSlots.CurrentCount==2&&wall.Tiles.All(t=>t.Engine==null),"bulk setup is bounded to two and stop cancels queued starts");
                            }
                            created=0;
                            using(var wall=new CameraWall()) {
                                host.Controls.Add(wall);wall.CreateEngine=()=>new VideoProcess(self,++created==1?"--fixture-wall-2027":"--fixture-wall",4000);int prepared=0;wall.Prepare=delegate{prepared++;return Task.FromResult(Context());};wall.InvalidateRoutes=delegate{};wall.Active.Assign(Camera(1),CameraStream.Sub);
                                await wall.Active.Start("unused","",null,null);var deadline=DateTime.UtcNow.AddSeconds(6);while(!wall.Active.Playing&&DateTime.UtcNow<deadline)await Task.Delay(50);
                                check(wall.Active.Playing&&created==2&&prepared==2,"grid header timeout retries once with a fresh worker and authorization context");
                            }
                            created=0;
                            using(var wall=new CameraWall()) {
                                host.Controls.Add(wall);wall.CreateEngine=()=>{created++;return new VideoProcess(self,"--fixture-wall-require-main",4000);};wall.Prepare=delegate{return Task.FromResult(Context());};wall.InvalidateRoutes=delegate{};wall.Active.Assign(Camera(1),CameraStream.Sub);
                                await wall.Active.Start("unused","",null,null);var deadline=DateTime.UtcNow.AddSeconds(6);while(!wall.Active.Playing&&DateTime.UtcNow<deadline)await Task.Delay(50);
                                check(wall.Active.Playing&&wall.Active.Stream==CameraStream.Main&&created==2,"26106 fallback sends actual main-stream metadata to the new worker");
                            }
                            foreach(string failure in new[]{"--fixture-crash","--fixture-wall-dual-error"}) {
                                created=0;using(var wall=new CameraWall()) {
                                    host.Controls.Add(wall);wall.CreateEngine=()=>new VideoProcess(self,++created==1?failure:"--fixture-wall",4000);wall.Prepare=delegate{return Task.FromResult(Context());};wall.InvalidateRoutes=delegate{};wall.Active.Assign(Camera(1),CameraStream.Sub);
                                    await wall.Active.Start("unused","",null,null);var end=DateTime.UtcNow.AddSeconds(8);while(!wall.Active.Playing&&DateTime.UtcNow<end)await Task.Delay(50);
                                    check(wall.Active.Playing&&created==2,"one fresh-worker recovery survives a crash or simultaneous SDK event and failure reply: "+failure);
                                    check(wall.Active.Diagnostic.Contains("recovered from:"),"recovered camera retains the original failure in copyable diagnostics");
                                }
                            }
                            using(var wall=new CameraWall()) {
                                host.Controls.Add(wall);int negotiating=0,maxNegotiating=0;wall.CreateEngine=()=>new VideoProcess(self,"--fixture-wall-delayed",4000);wall.Prepare=delegate{negotiating++;maxNegotiating=Math.Max(maxNegotiating,negotiating);return Task.FromResult(Context());};wall.FrameReady+=delegate{negotiating--;};wall.InvalidateRoutes=delegate{};
                                foreach(var tile in wall.Tiles)tile.Assign(Camera(tile.Index+1),CameraStream.Main);await Task.WhenAll(wall.Tiles.Select(tile=>tile.Start("unused","",null,null)));
                                check(maxNegotiating<=2&&wall.Tiles.All(tile=>tile.Playing),"startup slots remain held until decoded frames instead of launching every negotiation at once");
                            }
                            using(var wall=new CameraWall()) {
                                host.Controls.Add(wall);int prepared=0;wall.CreateEngine=()=>new VideoProcess(self,"--fixture-wall",4000);wall.Prepare=delegate{if(++prepared==1){var cancelled=new TaskCompletionSource<StreamContext>();cancelled.SetCanceled();return cancelled.Task;}return Task.FromResult(Context());};wall.InvalidateRoutes=delegate{};wall.Active.Assign(Camera(1),CameraStream.Main);
                                await wall.Active.Start("unused","",null,null);var end=DateTime.UtcNow.AddSeconds(8);while(!wall.Active.Playing&&DateTime.UtcNow<end)await Task.Delay(50);
                                check(wall.Active.Playing&&prepared==2&&wall.Active.Diagnostic.Contains("startup authorization timeout"),"HTTP cancellation without user Stop cannot leave a cell preparing forever");
                            }
                            using(var form=new MainForm(true)) {
                                IntPtr formHandle=form.Handle;var t=typeof(MainForm);var cloud=(CloudClient)t.GetField("cloud",Flags).GetValue(form);
                                typeof(CloudClient).GetProperty("SessionId").GetSetMethod(true).Invoke(cloud,new object[]{"synthetic-session-only"});typeof(CloudClient).GetProperty("UserId").GetSetMethod(true).Invoke(cloud,new object[]{"synthetic-user-only"});
                                ((TextBox)t.GetField("sdkPath",Flags).GetValue(form)).Text="unused";var list=(List<Camera>)t.GetField("cameraItems",Flags).GetValue(form);list.AddRange(Enumerable.Range(1,16).Select(i=>Camera(i)));
                                var wall=(CameraWall)t.GetField("wall",Flags).GetValue(form);created=0;wall.CreateEngine=delegate{created++;return new VideoProcess(self,"--fixture-wall-require-main",4000);};
                                var preparedCameras=new List<Camera>();
                                wall.Prepare=delegate(Camera camera,CancellationToken token){preparedCameras.Add(camera);return Task.FromResult(Context());};
                                var scene=new ViewScene{Count=4,Slots=new List<ViewSlot>{new ViewSlot{Index=0,Serial="SYNTHETICWALL",Channel=1,Stream=CameraStream.Main},new ViewSlot{Index=3,Serial="UNAVAILABLE",Channel=9,Stream=CameraStream.Sub}}};t.GetField("lastScene",Flags).SetValue(form,scene);
                                await (Task)t.GetMethod("RestoreLastView",Flags).Invoke(form,null);await Task.Delay(80);
                                check(form.IsWallMode&&wall.Tiles[0].Camera==list[0]&&wall.Tiles[0].Stream==CameraStream.Main&&wall.Tiles[3].Camera==null&&created==1,"last view restores grid and quality using only currently accessible cameras");
                                ((CheckBox)t.GetField("autoPlay",Flags).GetValue(form)).Checked=false;var mode=(ComboBox)t.GetField("layoutMode",Flags).GetValue(form);mode.SelectedItem=1;preparedCameras.Clear();mode.SelectedItem=16;
                                var end=DateTime.UtcNow.AddSeconds(35);while(wall.Tiles.Any(tile=>!tile.Playing)&&DateTime.UtcNow<end)await Task.Delay(50);
                                var firstAttempts=preparedCameras.GroupBy(camera=>camera.Channel).Select(group=>group.First()).ToList();
                                check(wall.Tiles.All(tile=>tile.Playing)&&firstAttempts.Count==16&&firstAttempts.All(camera=>camera.StreamType==CameraStream.Main),
                                    "all sixteen HD-only channels start on the main stream by default");
                                var retained=wall.Tiles.Take(9).Select(tile=>tile.Engine).ToArray();
                                preparedCameras.Clear();mode.SelectedItem=9;mode.SelectedItem=16;end=DateTime.UtcNow.AddSeconds(35);while(wall.Tiles.Any(tile=>!tile.Playing)&&DateTime.UtcNow<end)await Task.Delay(50);
                                check(wall.Tiles.All(tile=>tile.Playing)&&wall.Tiles.Take(9).Select(tile=>tile.Engine).SequenceEqual(retained)
                                    &&preparedCameras.Select(camera=>camera.Channel).Distinct().OrderBy(channel=>channel).SequenceEqual(Enumerable.Range(10,7)),
                                    "enlarging the grid fills only new cells and preserves working workers");
                                var oldWorkers=wall.Tiles.Select(tile=>tile.Engine).ToArray();
                                var second=Camera(2,"SYNTHETICSECOND");
                                list.Add(Camera(1,second.Serial));list.Add(second);
                                ((CheckBox)t.GetField("autoPlay",Flags).GetValue(form)).Checked=true;
                                t.GetMethod("OpenCamera",Flags).Invoke(form,new object[]{second});
                                end=DateTime.UtcNow.AddSeconds(12);
                                while(wall.Tiles.Count(tile=>tile.Playing)<2&&DateTime.UtcNow<end)await Task.Delay(50);
                                check(wall.Active.Camera==second&&wall.Tiles.Count(tile=>tile.Playing)==2
                                    &&wall.Tiles.All(tile=>!oldWorkers.Contains(tile.Engine)&&(tile.Camera==null||tile.Camera.Serial==second.Serial)),
                                    "changing recorders stops the previous streams and decodes frames only from the new recorder");
                                t.GetMethod("StopAllVideo",Flags).Invoke(form,null);cloud.ClearSession();cloud.Dispose();
                            }
                            completion.TrySetResult(true);
                        }catch(Exception e){completion.TrySetException(e);}finally{Application.ExitThread();}
                    }));Application.Run();
                }
            });thread.SetApartmentState(ApartmentState.STA);thread.IsBackground=true;thread.Start();return completion.Task;
        }
        internal static int Preview() {
            Application.EnableVisualStyles();using(var form=new MainForm(true)) {
                var items=(List<Camera>)typeof(MainForm).GetField("cameraItems",Flags).GetValue(form);items.AddRange(Enumerable.Range(1,16).Select(i=>Camera(i)));items.AddRange(Enumerable.Range(1,4).Select(i=>{var c=Camera(i,"SECONDDEVICE");c.DeviceName="Тестовое устройство Б";return c;}));
                typeof(MainForm).GetMethod("RenderDevices",Flags).Invoke(form,new object[]{items});typeof(MainForm).GetMethod("RenderCameraTree",Flags).Invoke(form,null);
                var cloud=(CloudClient)typeof(MainForm).GetField("cloud",Flags).GetValue(form);
                typeof(CloudClient).GetProperty("SessionId").GetSetMethod(true).Invoke(cloud,new object[]{"synthetic-preview-session"});
                typeof(CloudClient).GetProperty("UserId").GetSetMethod(true).Invoke(cloud,new object[]{"synthetic-preview-user"});
                string fixturePath=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"),"device-codes.bin");
                typeof(MainForm).GetField("deviceKeys",Flags).SetValue(form,new DeviceKeyStore(fixturePath));
                typeof(MainForm).GetMethod("RenderDevices",Flags).Invoke(form,new object[]{items});
                var tabs=(TabControl)typeof(MainForm).GetField("tabs",Flags).GetValue(form);form.StartPosition=FormStartPosition.Manual;form.Location=new Point(-32000,-32000);form.ShowInTaskbar=false;form.Size=new Size(1254,841);form.Show();tabs.SelectedIndex=1;Application.DoEvents();Directory.CreateDirectory("research");
                using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save("research/device-browser.png");}
                cloud.ClearSession();
                tabs.SelectedIndex=2;var mode=(ComboBox)typeof(MainForm).GetField("layoutMode",Flags).GetValue(form);var wall=(CameraWall)typeof(MainForm).GetField("wall",Flags).GetValue(form);
                foreach(int count in new[]{4,9,12,16}){mode.SelectedItem=count;for(int i=0;i<count;i++){
                    var tile=wall.Tiles[i];tile.Assign(items[i],CameraStream.Sub);typeof(CameraTile).GetField("source",Flags).SetValue(tile,new Size(640,480));typeof(CameraTile).GetProperty("Playing",Flags).GetSetMethod(true).Invoke(tile,new object[]{true});
                    var image=(Panel)typeof(CameraTile).GetField("surface",Flags).GetValue(tile);image.Visible=true;((Label)typeof(CameraTile).GetField("message",Flags).GetValue(tile)).Visible=false;
                    if(image.Tag==null){image.Tag="synthetic";image.Paint+=delegate(object sender,PaintEventArgs e){var panel=(Panel)sender;e.Graphics.Clear(Color.FromArgb(30,88,91));using(var brush=new SolidBrush(Color.FromArgb(48,115,110)))for(int y=0;y<panel.Height;y+=24)for(int x=0;x<panel.Width;x+=24)if((x/24+y/24)%2==0)e.Graphics.FillRectangle(brush,x,y,24,24);e.Graphics.DrawRectangle(Pens.White,0,0,Math.Max(0,panel.Width-1),Math.Max(0,panel.Height-1));};}
                }wall.PerformLayout();foreach(var tile in wall.Tiles)typeof(CameraTile).GetMethod("LayoutFrame",Flags).Invoke(tile,null);Application.DoEvents();using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save("research/grid-"+count+".png");}}
                ((CloudClient)typeof(MainForm).GetField("cloud",Flags).GetValue(form)).Dispose();
                var view=(Panel)typeof(MainForm).GetField("video",Flags).GetValue(form);
                form.Size=new Size(1254,841);typeof(MainForm).GetMethod("ApplyWorkspace",Flags).Invoke(form,null);Application.DoEvents();
                if(view.ClientSize.Width<form.ClientSize.Width*.9||view.ClientSize.Height<form.ClientSize.Height*.72)throw new InvalidOperationException("Viewing workspace is still crowded by panels.");
                using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save("research/grid-16-user-size.png");}
                if(!wall.FillFrame)throw new InvalidOperationException("Grid did not select cover mode.");
                typeof(MainForm).GetField("fullScreen",Flags).SetValue(form,true);typeof(MainForm).GetMethod("ApplyWorkspace",Flags).Invoke(form,null);Application.DoEvents();
                if(view.ClientSize.Height<form.ClientSize.Height*.9)throw new InvalidOperationException("Fullscreen workspace still reserves toolbar space.");
                using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save("research/grid-fullscreen.png");}
            }Console.WriteLine("Rendered offscreen synthetic device list and 4/9/12/16 grids without camera login.");return 0;
        }
    }
}
