using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VisionDesk {
    internal sealed class BufferedFlowPanel : FlowLayoutPanel {
        internal BufferedFlowPanel(){DoubleBuffered=true;}
    }
    public sealed partial class MainForm {
        CameraWall wall;
        readonly ComboBox layoutMode=new ComboBox();
        readonly TextBox deviceSearch=new TextBox(),cameraSearch=new TextBox();
        readonly FlowLayoutPanel commonKeyHost=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Visible=false};
        readonly HashSet<string> collapsedDevices=new HashSet<string>(StringComparer.Ordinal);
        readonly System.Windows.Forms.Timer historyDelay=new System.Windows.Forms.Timer{Interval=500};
        readonly System.Windows.Forms.Timer searchDelay=new System.Windows.Forms.Timer{Interval=160};
        readonly Font deviceHeadingFont=new Font("Segoe UI",13,FontStyle.Bold);
        Button recentView;
        TableLayoutPanel viewerBody;
        ViewHistoryStore viewHistory;
        ViewScene lastScene;
        bool syncingBrowser,changingLayout,wallRefreshQueued;
        bool suppressAutoFill;
        int shownCount=1;
        internal bool IsWallMode {get{return wall!=null&&shownCount>1;}}
        VideoProcess CurrentEngine {get{return IsWallMode?wall.Active.Engine:sdk;}}
        bool CurrentPlaying {get{return IsWallMode?wall.Active.Playing:playing;}}
        bool CurrentStarting {get{return IsWallMode?wall.Active.Starting:starting;}}
        int LayoutCount {get{return layoutMode.SelectedItem is int?(int)layoutMode.SelectedItem:1;}}

        void InitializeBrowser(TableLayoutPanel deviceLayout,FlowLayoutPanel devicesHeader,SplitContainer split,TableLayoutPanel body) {
            InitializeDeviceKeyMenu();
            viewerBody=body;
            layoutMode.DropDownStyle=ComboBoxStyle.DropDownList;
            layoutMode.Width=65;
            layoutMode.Margin=new Padding(0,7,10,0);
            foreach(int count in CameraWall.Modes)layoutMode.Items.Add(count);
            layoutMode.SelectedIndex=0;
            wall=new CameraWall{Visible=false,FillFrame=true};wall.ResolveKey=ResolvePlaybackKey;wall.Prepare=cloud.PrepareStream;wall.PrepareArchive=cloud.PrepareArchive;wall.Renew=cloud.PlayTokens;wall.InvalidateRoutes=cloud.InvalidateCameraRoute;video.Controls.Add(wall);
            wall.SelectionChanged+=SelectWallTile;wall.Changed+=QueueWallRefresh;wall.FrameReady+=QueueRememberView;
            wall.OpenSingle+=delegate(CameraTile tile){
                if(tile.Camera==null)return;
                wall.Select(tile.Index);
                suppressAutoFill=true;
                try{layoutMode.SelectedItem=1;}finally{suppressAutoFill=false;}
                ScheduleAutoPlay();
            };
            layoutMode.SelectedIndexChanged+=delegate{ChangeLayout();};
            var sidebar=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2};sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute,56));sidebar.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            split.Panel1.Controls.Remove(cameras);var searchSide=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false};searchSide.Controls.Add(new Label{Text="Поиск камер",AutoSize=true,ForeColor=Color.DimGray});cameraSearch.Width=210;searchSide.Controls.Add(cameraSearch);sidebar.Controls.Add(searchSide,0,0);sidebar.Controls.Add(cameras,0,1);split.Panel1.Controls.Add(sidebar);
            deviceLayout.Controls.Remove(connection);deviceLayout.Controls.Remove(deviceCards);deviceLayout.RowCount=5;deviceLayout.RowStyles.Clear();foreach(int height in new[]{58,42,34,0})deviceLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,height));deviceLayout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var searchRow=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2};searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,145));searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));searchRow.Controls.Add(new Label{Text="Найти устройство",AutoSize=true,Padding=new Padding(7,7,0,0)},0,0);deviceSearch.Dock=DockStyle.Fill;deviceSearch.Margin=new Padding(4,5,12,5);searchRow.Controls.Add(deviceSearch,1,0);deviceLayout.Controls.Add(searchRow,0,1);deviceLayout.Controls.Add(connection,0,2);deviceLayout.Controls.Add(commonKeyHost,0,3);deviceLayout.Controls.Add(deviceCards,0,4);
            recentView=Button("Последний просмотр",async delegate{await RestoreLastView();},false,220);devicesHeader.Controls.Add(recentView);
            deviceCards.FlowDirection=FlowDirection.TopDown;deviceCards.WrapContents=false;deviceCards.SizeChanged+=delegate{ResizeDeviceRows();};
            deviceSearch.TextChanged+=delegate{SearchChanged(deviceSearch,cameraSearch);};cameraSearch.TextChanged+=delegate{SearchChanged(cameraSearch,deviceSearch);};
            searchDelay.Tick+=delegate{FlushBrowserSearch();};
            Disposed+=delegate{searchDelay.Dispose();deviceHeadingFont.Dispose();};
            if(!temporary){
                string folder=Path.GetDirectoryName(settingsFile);
                viewHistory=new ViewHistoryStore(Path.Combine(folder,"last-view.bin"));
                cameraSelections=new CameraSelectionStore(Path.Combine(folder,"layouts"));
            }
            historyDelay.Tick+=delegate{historyDelay.Stop();RememberView();};
            UpdateBrowseControls();
        }
        void SearchChanged(TextBox source,TextBox peer){
            if(syncingBrowser||closing)return;
            syncingBrowser=true;peer.Text=source.Text;syncingBrowser=false;
            searchDelay.Stop();
            searchDelay.Start();
        }
        void FlushBrowserSearch(){
            searchDelay.Stop();
            if(closing)return;
            RenderDevices(cameraItems);
            RenderCameraTree();
        }
        void QueueWallRefresh(){
            if(!IsWallMode||changingLayout||closing||wallRefreshQueued||!IsHandleCreated)return;
            wallRefreshQueued=true;
            try{BeginInvoke(new Action(delegate{
                wallRefreshQueued=false;
                if(!IsWallMode||closing||IsDisposed)return;
                syncingBrowser=true;
                streamQuality.SelectedIndex=wall.Active.Stream==CameraStream.Main?1:0;
                syncingBrowser=false;
                UpdateControls();
                UpdateWallProgress();
            }));}catch(InvalidOperationException){wallRefreshQueued=false;}
        }
        void RenderCameraTree() {
            syncingBrowser=true;
            cameras.BeginUpdate();
            try{
                cameras.Nodes.Clear();
                var scoped=cameraItems.Where(camera=>layoutRecorder==null||camera.Serial==layoutRecorder);
                foreach(var group in CameraCatalog.Groups(scoped,cameraSearch.Text)){
                    var groupNode=cameras.Nodes.Add(group.First().DeviceName+" · "+group.Count());
                    foreach(var camera in group.OrderBy(c=>c.Channel))AddCameraNode(groupNode,camera,false);
                    groupNode.Expand();
                }
                if(layoutRecorder!=null&&cloud.IsLoggedIn){
                    var extras=AddedCameras(layoutRecorder).Where(camera=>CameraCatalog.Matches(camera,cameraSearch.Text)).ToList();
                    if(extras.Count>0){
                        var extraNode=cameras.Nodes.Add("Добавленные камеры");
                        extraNode.Tag=addedCamerasGroup;
                        foreach(var camera in extras)AddCameraNode(extraNode,camera,true);
                        extraNode.Expand();
                    }
                    cameras.Nodes.Add(new TreeNode("Добавить камеры…"){Tag=addCamerasAction});
                }
            }finally{cameras.EndUpdate();syncingBrowser=false;}
        }
        void AddCameraNode(TreeNode parent,Camera camera,bool showRecorder){
            var node=new TreeNode((showRecorder?camera.DeviceName+" · ":"")+camera.Name+" · "+camera.Channel){Tag=camera};
            parent.Nodes.Add(node);
            if(camera==selected)cameras.SelectedNode=node;
        }
        void RenderDeviceRows(List<Camera> list) {
            if(!cloud.IsLoggedIn&&list.Count==0){ShowEmptyDevices();return;}
            if(cloud.IsLoggedIn&&commonKeyHost.Controls.Count==0){
                commonKeyHost.Controls.Add(CreateDeviceKeyEditor());
                commonKeyHost.Visible=true;
                ((TableLayoutPanel)commonKeyHost.Parent).RowStyles[3].Height=47;
            }
            var groups=CameraCatalog.Groups(list,deviceSearch.Text).ToList();
            deviceCards.SuspendLayout();
            try{
                ClearCards();
                if(groups.Count==0){
                    var message=list.Count==0?"В аккаунте нет камер.":"Ничего не найдено. Измените запрос.";
                    deviceCards.Controls.Add(new Label{Text=message,AutoSize=true,Padding=new Padding(16)});
                    return;
                }
                foreach(var group in groups){
                    string serial=group.Key;
                    var device=group.First();
                    var channels=group.OrderBy(camera=>camera.Channel).ToList();
                    bool expanded=!collapsedDevices.Contains(serial);
                    var row=new BufferedFlowPanel{
                        AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.TopDown,
                        WrapContents=false,BackColor=Surface,Padding=new Padding(12),Margin=new Padding(0,0,0,8)
                    };
                    var channelList=new BufferedFlowPanel{AutoSize=true,Visible=expanded};
                    string caption=device.DeviceName+"   ·   камер: "+channels.Count;
                    Action populate=delegate{
                        if(channelList.Controls.Count>0)return;
                        channelList.SuspendLayout();
                        try{
                            foreach(var channel in channels){
                                var camera=channel;
                                var open=Button(camera.Channel.ToString("00")+" · "+camera.Name,delegate{OpenCamera(camera);},false,220);
                                open.TextAlign=ContentAlignment.MiddleLeft;
                                channelList.Controls.Add(open);
                            }
                        }finally{channelList.ResumeLayout(true);}
                    };
                    var header=Button((expanded?"▾  ":"▸  ")+caption,delegate{},false);
                    header.Click+=delegate{
                        expanded=!expanded;
                        if(expanded)collapsedDevices.Remove(serial);else collapsedDevices.Add(serial);
                        deviceCards.SuspendLayout();
                        row.SuspendLayout();
                        try{
                            if(expanded)populate();
                            header.Text=(expanded?"▾  ":"▸  ")+caption;
                            channelList.Visible=expanded;
                        }finally{row.ResumeLayout(true);deviceCards.ResumeLayout(true);}
                    };
                    header.AutoEllipsis=true;
                    header.TextAlign=ContentAlignment.MiddleLeft;
                    header.Height=42;
                    header.Font=deviceHeadingFont;
                    header.MouseUp+=delegate(object sender,MouseEventArgs e){
                        if(e.Button==MouseButtons.Right)ShowDeviceKeyMenu(device,header,e.Location);
                    };
                    row.SuspendLayout();
                    row.Controls.Add(header);
                    row.Controls.Add(channelList);
                    if(expanded)populate();
                    row.ResumeLayout(false);
                    deviceCards.Controls.Add(row);
                }
                ResizeDeviceRows();
            }finally{deviceCards.ResumeLayout(true);}
        }
        void ResizeDeviceRows(){
            int width=Math.Max(300,deviceCards.ClientSize.Width-32);
            foreach(var row in deviceCards.Controls.OfType<FlowLayoutPanel>()){
                row.MinimumSize=new Size(width,0);
                row.MaximumSize=new Size(width,0);
                row.Width=width;
                foreach(Control child in row.Controls){
                    if(child is FlowLayoutPanel){
                        child.MinimumSize=new Size(width-30,0);
                        child.MaximumSize=new Size(width-30,0);
                    } else {
                        child.MinimumSize=Size.Empty;
                        child.MaximumSize=Size.Empty;
                        child.Height=42;
                    }
                    child.Width=width-30;
                }
            }
        }
        void OpenCamera(Camera camera){
            tabs.SelectedIndex=2;
            SelectCamera(camera);
            syncingBrowser=true;
            try {
                foreach(TreeNode root in cameras.Nodes)
                    foreach(TreeNode node in root.Nodes)
                        if(node.Tag==camera)cameras.SelectedNode=node;
            } finally{syncingBrowser=false;}
        }
        void TreeCameraSelected(bool openGroup){
            if(syncingBrowser||cameras.SelectedNode==null)return;
            var node=cameras.SelectedNode;
            if(node.Tag==addedCamerasGroup)return;
            var camera=node.Tag as Camera;
            if(camera==null&&openGroup&&node.Nodes.Count>0){
                var first=node.Nodes[0].Tag as Camera;
                if(first!=null)SelectCamera(PreferredCamera(first.Serial,LayoutCount)??first,false,first.Serial);
                return;
            }
            if(camera!=null)SelectCamera(camera,node.Parent!=null&&node.Parent.Tag==addedCamerasGroup);
        }
        async void SelectCamera(Camera camera,bool keepRecorder=false,string recorder=null) {
            string destination=recorder??(keepRecorder?layoutRecorder:camera.Serial);
            bool switchedRecorder=layoutRecorder!=destination;
            layoutRecorder=destination;
            bool changedDevice=IsWallMode&&(switchedRecorder||wall.Tiles.All(tile=>tile.Camera==null));
            if(changedDevice){
                autoPlayDelay.Stop();
                ClearWallCameras();
                wall.Active.Assign(camera,CameraWall.DefaultStream);
                FillEmptyWall(camera);
                wall.AssignActive(camera,CameraWall.DefaultStream);
            }else if(IsWallMode)wall.AssignActive(camera,activeArchive==null?SelectedStream():CameraStream.Main);
            else if(selected!=camera)StopVideo();
            selected=camera;
            if(switchedRecorder)RenderCameraTree();
            diagnostic="";title.Text=camera.DeviceName+" · "+camera.Name;RefreshPlaceholder();UpdateControls();
            SetStatus(camera.DeviceName+" · "+camera.Name);
            if(changedDevice&&activeArchive==null&&autoPlay.Checked&&cloud.IsLoggedIn&&!closing)await StartAssignedTiles();
            else if(changedDevice&&activeArchive!=null&&archiveWholeWall&&cloud.IsLoggedIn&&!closing)await StartAssignedTiles(activeArchive);
            else if((IsWallMode&&!wall.Active.MatchesArchive(activeArchive))||(!CurrentPlaying&&!CurrentStarting))ScheduleAutoPlay();
        }
        void ClearWallCameras(){
            if(wall==null)return;
            wall.UpdateTiles(delegate{
                foreach(var tile in wall.Tiles)tile.Assign(null,CameraWall.DefaultStream);
                wall.Select(0);
            });
        }
        void SelectWallTile() {
            if(!IsWallMode||changingLayout)return;selected=wall.Active.Camera;
            syncingBrowser=true;streamQuality.SelectedIndex=wall.Active.Stream==CameraStream.Main?1:0;cameras.SelectedNode=null;foreach(TreeNode root in cameras.Nodes)foreach(TreeNode node in root.Nodes)if(node.Tag==selected)cameras.SelectedNode=node;syncingBrowser=false;
            title.Text=selected==null?"Ячейка "+(wall.ActiveIndex+1):selected.DeviceName+" · "+selected.Name;diagnostic=wall.Active.Diagnostic;sound.Text=wall.Active.Audio?"Звук вкл.":"Звук выкл.";UpdateControls();
        }
        async void ChangeLayout() {
            if(changingLayout||wall==null)return;int count=LayoutCount;Camera camera=selected;bool wasRunning=CurrentPlaying||CurrentStarting;
            changingLayout=true;
            try {
                if(count==1){
                    wall.StopAll();shownCount=1;wall.Visible=false;videoSurface.Visible=true;placeholder.Visible=true;
                    var saved=!suppressAutoFill&&layoutRecorder!=null?LoadCameraSelection(layoutRecorder,1):null;
                    selected=saved!=null?ResolveSelection(layoutRecorder,saved).FirstOrDefault():camera;
                    syncingBrowser=true;streamQuality.SelectedIndex=1;syncingBrowser=false;
                }
                else{
                    if(shownCount==1){
                        StopVideo();
                        shownCount=count;
                        wall.SetCount(count);
                        wall.UpdateTiles(delegate{
                            foreach(var tile in wall.Tiles)tile.Assign(null,CameraWall.DefaultStream);
                            wall.Active.Assign(camera,CameraWall.DefaultStream);
                        });
                    }else{
                        shownCount=count;
                        wall.SetCount(count);
                    }
                    wall.Visible=true;
                    wall.BringToFront();
                    videoSurface.Visible=false;
                    placeholder.Visible=false;
                }
            }finally{changingLayout=false;}
            if(IsWallMode)SelectWallTile();else{title.Text=selected==null?"Просмотр":selected.DeviceName+" · "+selected.Name;RefreshPlaceholder();LayoutVideo();}
            ApplyWorkspace();UpdateControls();
            if(!suppressAutoFill&&!closing&&IsWallMode&&cloud.IsLoggedIn&&cameraItems.Count>0){
                autoPlayDelay.Stop();
                FillEmptyWall(camera);
                RenderCameraTree();
                SelectWallTile();
                if(activeArchive==null||archiveWholeWall)await StartAssignedTiles(activeArchive);
                else ScheduleAutoPlay();
            }else if(!suppressAutoFill&&!IsWallMode){
                RenderCameraTree();
                if((wasRunning&&autoPlay.Checked||activeArchive!=null)&&!CurrentPlaying&&!CurrentStarting)ScheduleAutoPlay();
            }
            QueueRememberView();
        }
        void StopSelectedVideo(){autoPlayDelay.Stop();if(IsWallMode){wall.Active.Stop();UpdateControls();}else StopVideo();}
        void StopAllVideo(){if(historyDelay.Enabled)RememberView();historyDelay.Stop();StopVideo();if(wall!=null)wall.StopAll();UpdateControls();}
        async Task StartWallTile(CameraTile tile,ArchiveRange range) {
            if(closing||tile.Camera==null)return;
            var camera=tile.Camera;
            try {
                if(String.IsNullOrWhiteSpace(sdkPath.Text))throw new InvalidOperationException("Выберите совместимый SDK в настройках.");
                if(range!=null)tile.Assign(camera,CameraStream.Main);
                await tile.Start(sdkPath.Text,GetDeviceKey(camera.Serial),range==null?(DateTime?)null:range.From,range==null?(DateTime?)null:range.Until);
            } catch(Exception error){
                if(tile.IsDisposed||tile.Camera!=camera)return;
                tile.ShowIssue(error.Message);
                var keyError=error as DeviceKeyException;
                if(keyError!=null)tile.Diagnostic="device key check | "+keyError.Reason;
                if(tile==wall.Active){diagnostic=tile.Diagnostic;SetStatus(error.Message);}
            }
        }
        internal void FillEmptyWall(Camera anchor){
            var assigned=wall.Tiles.Where(t=>t.Camera!=null).Select(t=>t.Camera).ToList();
            var current=cameraItems.FirstOrDefault(camera=>camera.Serial==layoutRecorder)??anchor??assigned.FirstOrDefault();
            var ordered=CameraCatalog.WallOrder(cameraItems,anchor!=null&&current!=null&&anchor.Serial==current.Serial?anchor:current);
            var first=current??ordered.FirstOrDefault();
            if(first==null)return;
            string serial=first.Serial;
            layoutRecorder=serial;
            var channels=LoadCameraSelection(serial,LayoutCount);
            if(channels!=null){
                ApplyWallSelection(serial,channels,anchor);
                return;
            }
            var used=new HashSet<string>(assigned.Select(CameraCatalog.Key),StringComparer.Ordinal);
            var available=new Queue<Camera>(ordered.Where(c=>c.Serial==serial&&!used.Contains(CameraCatalog.Key(c))));
            wall.UpdateTiles(delegate{
                foreach(var tile in wall.Tiles.Where(t=>t.Camera==null)){
                    if(available.Count==0)break;
                    tile.Assign(available.Dequeue(),CameraWall.DefaultStream);
                }
            });
        }
        async Task StartAssignedTiles(ArchiveRange range=null,bool restart=false){
            var tasks=wall.Tiles.Where(t=>t.Camera!=null&&(restart||!t.MatchesArchive(range)||(!t.Playing&&!t.Starting)))
                .Select(t=>StartWallTile(t,range)).ToArray();
            await Task.WhenAll(tasks);
            UpdateControls();
        }
        void UpdateBrowseControls(){
            if(wall==null||recentView==null)return;
            recentView.Enabled=!busy&&cloud.IsLoggedIn&&lastScene!=null;
            layoutMode.Enabled=!busy&&!closing;
            if(chooseCameras!=null)chooseCameras.Enabled=!busy&&!closing&&cloud.IsLoggedIn&&cameraItems.Count>0;
        }
        void LoadViewHistory(){lastScene=null;if(viewHistory!=null&&cloud.IsLoggedIn)try{lastScene=viewHistory.Get(cloud.Host,cloud.UserId);}catch{SetStatus("Не удалось прочитать последний просмотр. Текущие камеры доступны.");}UpdateBrowseControls();}
        void QueueRememberView(){if(!closing&&cloud.IsLoggedIn){historyDelay.Stop();historyDelay.Start();}}
        void RememberView() {
            if(!cloud.IsLoggedIn)return;var scene=new ViewScene{Count=IsWallMode?LayoutCount:1,Recorder=layoutRecorder};
            if(IsWallMode){foreach(var tile in wall.Tiles)if(tile.Camera!=null)scene.Slots.Add(new ViewSlot{Index=tile.Index,Serial=tile.Camera.Serial,Channel=tile.Camera.Channel,Stream=tile.Stream});}
            else if(selected!=null)scene.Slots.Add(new ViewSlot{Index=0,Serial=selected.Serial,Channel=selected.Channel,Stream=SelectedStream()});
            if(scene.Slots.Count==0)return;lastScene=scene;if(viewHistory!=null)try{viewHistory.Save(cloud.Host,cloud.UserId,scene);}catch{SetStatus("Просмотр работает, но сохранить последнюю раскладку не удалось.");}UpdateBrowseControls();
        }
        async Task RestoreLastView() {
            if(lastScene==null||!cloud.IsLoggedIn)return;var scene=lastScene;ClearArchiveMode();StopAllVideo();tabs.SelectedIndex=2;deviceSearch.Clear();RenderCameraTree();suppressAutoFill=true;try{layoutMode.SelectedItem=scene.Count;}finally{suppressAutoFill=false;}
            var available=scene.Slots.OrderBy(slot=>slot.Index).Select(slot=>new{
                Slot=slot,Camera=cameraItems.FirstOrDefault(c=>c.Serial==slot.Serial&&c.Channel==slot.Channel)
            }).Where(item=>item.Camera!=null).ToList();
            if(available.Count==0){SetStatus("Камеры последнего просмотра больше не доступны этому аккаунту.");return;}
            layoutRecorder=cameraItems.Any(camera=>camera.Serial==scene.Recorder)?scene.Recorder:available[0].Camera.Serial;
            var allowed=new HashSet<string>(LayoutCameras(layoutRecorder).Select(CameraCatalog.Key),StringComparer.Ordinal);
            int missing=0;
            if(scene.Count==1){
                var item=available[0];
                if(!allowed.Contains(CameraCatalog.Key(item.Camera))){RenderCameraTree();SetStatus("Камера больше не включена в список устройства.");return;}
                SelectCamera(item.Camera,true);
                RenderCameraTree();
                streamQuality.SelectedIndex=item.Slot.Stream==CameraStream.Main?1:0;
                autoPlayDelay.Stop();
                await StartVideo(false);
            }
            else{
                missing=scene.Slots.Count-available.Count;
                changingLayout=true;
                try{
                    ClearWallCameras();
                    foreach(var item in available){
                        if(allowed.Contains(CameraCatalog.Key(item.Camera)))
                            wall.Tiles[item.Slot.Index].Assign(item.Camera,item.Slot.Stream);
                    }
                    var first=wall.Tiles.FirstOrDefault(tile=>tile.Camera!=null);
                    if(first!=null)wall.Select(first.Index);
                }finally{changingLayout=false;}
                SelectWallTile();
                RenderCameraTree();
                await StartAssignedTiles();
                if(missing>0)SetStatus("Восстановлена раскладка. Недоступных камер: "+missing+".");
            }
        }
    }
}
