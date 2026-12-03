using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VisionDesk {
    public sealed partial class MainForm {
        CameraSelectionStore cameraSelections;
        Button chooseCameras;
        string layoutRecorder;
        readonly object addCamerasAction=new object();
        readonly object addedCamerasGroup=new object();

        string[] LoadCameraSelection(string serial,int count){
            if(cameraSelections==null||!cloud.IsLoggedIn||String.IsNullOrEmpty(cloud.UserId))return null;
            try{return cameraSelections.Get(cloud.Host,cloud.UserId,serial,count);}
            catch(Exception){SetStatus("Не удалось прочитать сохранённый список камер.");return null;}
        }
        IEnumerable<Camera> AddedCameras(string recorder){
            var keys=new HashSet<string>(LoadCameraSelection(recorder,CameraSelectionStore.AddedCameras)??new string[0],StringComparer.Ordinal);
            return cameraItems.Where(camera=>camera.Serial!=recorder&&keys.Contains(CameraCatalog.Key(camera)));
        }
        IEnumerable<Camera> LayoutCameras(string recorder){
            return cameraItems.Where(camera=>camera.Serial==recorder).Concat(AddedCameras(recorder));
        }
        IEnumerable<Camera> ResolveSelection(string recorder,IEnumerable<string> keys){
            var available=LayoutCameras(recorder).ToDictionary(CameraCatalog.Key,StringComparer.Ordinal);
            foreach(string key in keys){
                Camera camera;
                if(available.TryGetValue(key,out camera))yield return camera;
            }
        }
        Camera PreferredCamera(string recorder,int count){
            var keys=LoadCameraSelection(recorder,count);
            return keys==null?null:ResolveSelection(recorder,keys).FirstOrDefault();
        }
        void ApplyWallSelection(string recorder,string[] keys,Camera preferred){
            var camerasInLayout=ResolveSelection(recorder,keys).ToList();
            var current=preferred??wall.Active.Camera;
            wall.UpdateTiles(delegate{
                for(int i=0;i<wall.Tiles.Count;i++){
                    var tile=wall.Tiles[i];
                    var camera=i<camerasInLayout.Count?camerasInLayout[i]:null;
                    tile.Assign(camera,tile.Camera==camera?tile.Stream:CameraWall.DefaultStream);
                }
                var active=wall.Tiles.FirstOrDefault(tile=>tile.Camera!=null&&tile.Camera==current)??wall.Tiles[0];
                wall.Select(active.Index);
            });
        }
        async Task ChooseCameras(){
            if(busy||closing||!cloud.IsLoggedIn||cameraSelections==null||cameraItems.Count==0)return;
            string recorder=layoutRecorder??(selected??cameraItems[0]).Serial;
            int count=LayoutCount;
            string session=cloud.SessionId;
            var candidates=LayoutCameras(recorder).ToList();
            if(candidates.Count==0)return;
            var saved=LoadCameraSelection(recorder,count);
            var current=IsWallMode?wall.Tiles.Where(tile=>tile.Camera!=null).Select(tile=>tile.Camera):new[]{selected}.Where(camera=>camera!=null);
            var initial=saved??current.Select(CameraCatalog.Key).ToArray();
            string[] keys=PickCameraKeys("Камеры в раскладке",candidates,initial,count,false);
            if(keys==null||closing||cloud.SessionId!=session||LayoutCount!=count)return;
            try{cameraSelections.Save(cloud.Host,cloud.UserId,recorder,count,keys);}
            catch(Exception){SetStatus("Не удалось сохранить список камер.");return;}
            layoutRecorder=recorder;
            autoPlayDelay.Stop();
            if(IsWallMode){
                ApplyWallSelection(recorder,keys,selected);
                RenderCameraTree();
                SelectWallTile();
                if(archiveWholeWall)await StartAssignedTiles(activeArchive);
                else if(activeArchive!=null)ScheduleAutoPlay();
                else if(autoPlay.Checked)await StartAssignedTiles();
            }else {
                var camera=ResolveSelection(recorder,keys).FirstOrDefault();
                if(camera!=null)SelectCamera(camera,true);
                RenderCameraTree();
            }
        }
        void AddOtherCameras(){
            if(busy||closing||!cloud.IsLoggedIn||cameraSelections==null||layoutRecorder==null)return;
            string recorder=layoutRecorder;
            string session=cloud.SessionId;
            var candidates=cameraItems.Where(camera=>camera.Serial!=recorder).ToList();
            if(candidates.Count==0){SetStatus("В аккаунте нет других устройств с камерами.");return;}
            var initial=LoadCameraSelection(recorder,CameraSelectionStore.AddedCameras)??new string[0];
            string[] keys=PickCameraKeys("Добавить камеры из других устройств",candidates,initial,CameraSelectionStore.AddedLimit,true);
            if(keys==null||closing||cloud.SessionId!=session||layoutRecorder!=recorder)return;
            try{cameraSelections.Save(cloud.Host,cloud.UserId,recorder,CameraSelectionStore.AddedCameras,keys);}
            catch(Exception){SetStatus("Не удалось сохранить добавленные камеры.");return;}
            var available=new HashSet<string>(keys,StringComparer.Ordinal);
            if(IsWallMode){
                foreach(var tile in wall.Tiles)
                    if(tile.Camera!=null&&tile.Camera.Serial!=recorder&&!available.Contains(CameraCatalog.Key(tile.Camera)))
                        tile.Assign(null,CameraWall.DefaultStream);
                SelectWallTile();
            }else if(selected!=null&&selected.Serial!=recorder&&!available.Contains(CameraCatalog.Key(selected))){
                StopVideo();
                selected=null;
                title.Text="Просмотр";
                RefreshPlaceholder();
            }
            RenderCameraTree();
            UpdateControls();
            SetStatus("Добавлено камер из других устройств · "+keys.Length);
        }

        string[] PickCameraKeys(string caption,IEnumerable<Camera> candidates,string[] initial,int limit,bool allowEmpty){
            using(var dialog=new Form{
                Text=caption,StartPosition=FormStartPosition.CenterParent,MinimizeBox=false,MaximizeBox=false,
                ShowInTaskbar=false,Size=new Size(520,540),MinimumSize=new Size(410,340),Font=Font
            }){
                var included=new HashSet<string>(initial,StringComparer.Ordinal);
                var ordered=candidates.OrderBy(camera=>camera.Serial==layoutRecorder?0:1)
                    .ThenBy(camera=>camera.DeviceName,StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(camera=>camera.Serial,StringComparer.Ordinal).ThenBy(camera=>camera.Channel).ToList();
                var list=new CheckedListBox{Dock=DockStyle.Fill,CheckOnClick=true,IntegralHeight=false,AccessibleName="Камеры"};
                foreach(var camera in ordered){
                    string label=camera.DeviceName+" · "+camera.Channel.ToString("00")+" "+camera.Name;
                    list.Items.Add(label,included.Contains(CameraCatalog.Key(camera)));
                }
                var status=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
                var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
                var save=Button("Сохранить",delegate{},true,120);save.DialogResult=DialogResult.OK;
                var cancel=Button("Отмена",delegate{},false,105);cancel.DialogResult=DialogResult.Cancel;
                buttons.Controls.Add(save);buttons.Controls.Add(cancel);
                Action<int> update=count=>{
                    status.Text="Выбрано "+count+" из "+limit;
                    save.Enabled=allowEmpty||count>0;
                };
                list.ItemCheck+=delegate(object sender,ItemCheckEventArgs args){
                    int count=list.CheckedItems.Count+(args.NewValue==CheckState.Checked?1:-1);
                    if(count>limit){
                        if(limit==1){
                            foreach(int index in list.CheckedIndices.Cast<int>().ToArray())list.SetItemChecked(index,false);
                            count=1;
                        }else {
                            args.NewValue=args.CurrentValue;
                            count=list.CheckedItems.Count;
                        }
                    }
                    update(count);
                };
                update(list.CheckedItems.Count);
                var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(14)};
                layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute,32));
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute,43));
                layout.Controls.Add(list,0,0);layout.Controls.Add(status,0,1);layout.Controls.Add(buttons,0,2);
                dialog.Controls.Add(layout);
                dialog.AcceptButton=save;dialog.CancelButton=cancel;
                return dialog.ShowDialog(this)==DialogResult.OK
                    ?list.CheckedIndices.Cast<int>().Select(index=>CameraCatalog.Key(ordered[index])).ToArray():null;
            }
        }
    }
}
