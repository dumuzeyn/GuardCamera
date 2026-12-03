using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VisionDesk {
    public sealed partial class MainForm {
        string deviceKeyDiagnostic="";
        readonly ContextMenuStrip deviceKeyMenu=new ContextMenuStrip();
        Camera deviceKeyTarget;
        string playbackKeySession;
        readonly Dictionary<string,Task<List<CloudClient.DeviceKeyCheck>>> pendingKeyRefreshes=
            new Dictionary<string,Task<List<CloudClient.DeviceKeyCheck>>>(StringComparer.Ordinal);

        void InitializeDeviceKeyMenu(){
            deviceKeyMenu.Items.Add("Код шифрования устройства…",null,delegate{
                if(deviceKeyTarget!=null)EditDeviceKey(deviceKeyTarget);
            });
            Disposed+=delegate{deviceKeyMenu.Dispose();};
        }
        void ShowDeviceKeyMenu(Camera device,Control source,Point point){
            if(!cloud.IsLoggedIn||closing||deviceKeys==null||String.IsNullOrEmpty(cloud.UserId))return;
            deviceKeyTarget=device;
            deviceKeyMenu.Show(source,point);
        }
        internal async System.Threading.Tasks.Task SaveIndividualDeviceCode(Camera device,string key,CancellationToken cancel){
            string session=cloud.SessionId;
            var checks=await cloud.ValidateDeviceKeys(new[]{device},key,cancel);
            cancel.ThrowIfCancellationRequested();
            if(closing||cloud.SessionId!=session)throw new OperationCanceledException();
            ApplyDeviceKeyStatuses(checks);
            if(checks[0].Issue!=null)throw checks[0].Issue;
            ChangePlaybackCode(()=>deviceKeys.SaveOverride(cloud.Host,cloud.UserId,device.Serial,key),device.Serial);
        }
        void EditDeviceKey(Camera device){
            if(!cloud.IsLoggedIn||closing||deviceKeys==null||String.IsNullOrEmpty(cloud.UserId))return;
            string session=cloud.SessionId;
            using(var cancel=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
            using(var dialog=new Form{
                Text="Код шифрования · "+device.DeviceName,StartPosition=FormStartPosition.CenterParent,
                ClientSize=new Size(430,178),FormBorderStyle=FormBorderStyle.FixedDialog,
                MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false,Font=Font
            }){
                var field=new TextBox{
                    Width=396,Location=new Point(16,33),MaxLength=128,UseSystemPasswordChar=true,AccessibleName="Код шифрования"
                };
                var hint=new Label{Text="Отдельный код шифрования",AutoSize=true,Location=new Point(16,9)};
                bool hasOverride=deviceKeys.GetOverride(cloud.Host,cloud.UserId,device.Serial).Length>0;
                var statusLabel=new Label{
                    Text=hasOverride?"Отдельный код сохранён":"Используется код по умолчанию",
                    AutoEllipsis=true,Size=new Size(396,50),Location=new Point(16,67),ForeColor=Color.DimGray
                };
                var save=Button("Сохранить",delegate{},true,115);
                var remove=Button("Сбросить",delegate{},false,105);
                var close=Button("Закрыть",delegate{},false,105);
                var buttons=new FlowLayoutPanel{Size=new Size(400,44),Location=new Point(16,125),WrapContents=false};
                buttons.Controls.AddRange(new Control[]{save,remove,close});
                remove.Enabled=hasOverride;
                close.DialogResult=DialogResult.Cancel;
                dialog.Controls.AddRange(new Control[]{field,hint,statusLabel,buttons});
                dialog.AcceptButton=save;
                dialog.CancelButton=close;
                dialog.FormClosed+=delegate{cancel.Cancel();};
                save.Click+=async delegate{
                    if(!save.Enabled)return;
                    string key=field.Text;
                    if(key.Length==0){statusLabel.Text="Введите код устройства.";return;}
                    field.Enabled=save.Enabled=remove.Enabled=false;
                    statusLabel.Text="Проверяем код…";
                    try{
                        await SaveIndividualDeviceCode(device,key,cancel.Token);
                        SetStatus("Отдельный код сохранён для «"+device.DeviceName+"».");
                        dialog.DialogResult=DialogResult.OK;
                    }catch(OperationCanceledException){
                        if(!dialog.IsDisposed&&!cancel.IsCancellationRequested)statusLabel.Text="Войдите в аккаунт заново.";
                    }catch(Exception error){
                        if(!dialog.IsDisposed&&!cancel.IsCancellationRequested)statusLabel.Text=error.Message;
                    }finally{
                        if(!dialog.IsDisposed&&!cancel.IsCancellationRequested){
                            field.Enabled=save.Enabled=cloud.SessionId==session;
                            remove.Enabled=hasOverride&&save.Enabled;
                        }
                    }
                };
                remove.Click+=delegate{
                    if(cloud.SessionId!=session){statusLabel.Text="Войдите в аккаунт заново.";return;}
                    try{
                        ChangePlaybackCode(()=>deviceKeys.ForgetOverride(cloud.Host,cloud.UserId,device.Serial),device.Serial);
                        SetStatus("Отдельный код сброшен для «"+device.DeviceName+"».");
                        dialog.DialogResult=DialogResult.OK;
                    }catch(Exception error){statusLabel.Text=error.Message;}
                };
                dialog.ShowDialog(this);
                cancel.Cancel();
            }
        }
        string GetDeviceKey(string serial){
            if(deviceKeys==null||String.IsNullOrEmpty(cloud.UserId))return "";
            return deviceKeys.GetForPlayback(cloud.Host,cloud.UserId,serial);
        }

        internal async Task<string> ResolvePlaybackKey(Camera camera,string key,CancellationToken cancel){
            cancel.ThrowIfCancellationRequested();
            var issue=CloudClient.CheckDeviceKey(camera,key);
            if(issue==null)return key;
            if(!issue.CanRefresh)throw issue;

            string session=cloud.SessionId;
            if(playbackKeySession!=session){pendingKeyRefreshes.Clear();playbackKeySession=session;}
            Task<List<CloudClient.DeviceKeyCheck>> refresh;
            if(!pendingKeyRefreshes.TryGetValue(camera.Serial,out refresh)){
                refresh=cloud.ValidateDeviceKeys(new[]{camera},key,lifetime.Token);
                pendingKeyRefreshes.Add(camera.Serial,refresh);
            }
            try{
                var checks=await refresh;
                cancel.ThrowIfCancellationRequested();
                if(closing||cloud.SessionId!=session)throw new OperationCanceledException();
                var check=checks[0];
                if(check.Issue!=null&&check.Issue.Reason!="mismatch-after-refresh")throw check.Issue;
                ApplyDeviceKeyStatuses(checks);
                camera.Status=check.Status;
                issue=CloudClient.CheckDeviceKey(camera,key,true);
                if(issue==null)return key;
                if(issue.Reason!="mismatch-after-refresh"||deviceKeys==null)throw issue;

                // Old per-device codes can be masked by a newer account default.
                // Only a match against the freshly fetched verifier can select an alternative.
                foreach(string candidate in deviceKeys.GetPlaybackCandidates(cloud.Host,cloud.UserId,camera.Serial)){
                    if(candidate!=key&&CloudClient.CheckDeviceKey(camera,candidate,true)==null)return candidate;
                }
                throw new DeviceKeyException(issue.Reason,"Сохранённые коды не подошли для «"+camera.DeviceName+
                    "». Укажите код этого регистратора в разделе «Устройства».");
            }finally{
                Task<List<CloudClient.DeviceKeyCheck>> pending;
                if(pendingKeyRefreshes.TryGetValue(camera.Serial,out pending)&&pending==refresh){
                    pendingKeyRefreshes.Remove(camera.Serial);
                    if(pendingKeyRefreshes.Count==0)playbackKeySession=null;
                }
            }
        }

        void ChangePlaybackCode(Action update,string recorder=null){
            var active=IsWallMode?wall.Tiles.Where(tile=>tile.Camera!=null&&(tile.Playing||tile.Starting)
                &&(recorder==null||tile.Camera.Serial==recorder)).ToList():new List<CameraTile>();
            var before=active.Select(tile=>tile.Camera.Serial).Distinct().ToDictionary(serial=>serial,GetDeviceKey,StringComparer.Ordinal);
            var single=!IsWallMode&&selected!=null&&(playing||starting)&&(recorder==null||selected.Serial==recorder)?selected:null;
            string singleKey=single==null?"":GetDeviceKey(single.Serial);
            update();
            var changed=new HashSet<string>(before.Keys.Where(serial=>before[serial]!=GetDeviceKey(serial)),StringComparer.Ordinal);
            foreach(var tile in active)
                if(changed.Contains(tile.Camera.Serial))tile.Stop();
            if(single!=null&&singleKey!=GetDeviceKey(single.Serial))StopVideo();
            UpdateControls();
        }
        void ApplyDeviceKeyStatuses(IEnumerable<CloudClient.DeviceKeyCheck> checks){
            var statuses=checks.Where(check=>!ReferenceEquals(check.Device.Status,check.Status))
                .ToDictionary(check=>check.Device.Serial,check=>check.Status,StringComparer.Ordinal);
            foreach(var camera in cameraItems){
                object status;
                if(statuses.TryGetValue(camera.Serial,out status))camera.Status=status;
            }
        }

        void HideDeviceKeyEditor(){
            deviceKeyDiagnostic="";
            deviceKeyTarget=null;
            while(commonKeyHost.Controls.Count>0){
                var editor=commonKeyHost.Controls[0];
                commonKeyHost.Controls.Remove(editor);
                editor.Dispose();
            }
            commonKeyHost.Visible=false;
            var parent=commonKeyHost.Parent as TableLayoutPanel;
            if(parent!=null)parent.RowStyles[3].Height=0;
        }

        Control CreateDeviceKeyEditor(){
            var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false};
            row.Controls.Add(new Label{Text="Общий код шифрования",AutoSize=true,Margin=new Padding(6,11,8,0)});
            var input=new TextBox{
                Width=155,MaxLength=128,UseSystemPasswordChar=true,Margin=new Padding(0,7,6,0),
                AccessibleName="Общий код шифрования камер"
            };
            row.Controls.Add(input);
            var save=Button("Сохранить",delegate{},true,105);
            var forget=Button("Удалить общий код",delegate{},false,145);
            var result=new Label{AutoEllipsis=true,Width=390,Height=31,Margin=new Padding(6,9,0,0),ForeColor=Color.DimGray};
            row.Controls.Add(save);
            row.Controls.Add(forget);
            row.Controls.Add(result);

            bool editable=cloud.IsLoggedIn&&deviceKeys!=null&&!String.IsNullOrEmpty(cloud.UserId);
            bool hasCode=editable&&deviceKeys.GetCommon(cloud.Host,cloud.UserId).Length>0;
            input.Enabled=save.Enabled=editable;
            forget.Visible=hasCode;
            result.Text=!editable?"Хранилище кодов недоступно":hasCode?"Код сохранён":"Код не задан";
            Action saveCode=async delegate {
                if(!editable||closing||!save.Enabled||!cloud.IsLoggedIn)return;
                string code=input.Text;
                if(code.Length==0){result.Text="Введите общий код.";return;}
                string session=cloud.SessionId;
                input.Enabled=save.Enabled=forget.Enabled=false;
                try {
                    var devices=cameraItems.GroupBy(camera=>camera.Serial).Select(group=>group.First())
                        .Where(camera=>deviceKeys.GetOverride(cloud.Host,cloud.UserId,camera.Serial).Length==0).ToList();
                    var verification=cloud.ValidateDeviceKeys(devices,code,lifetime.Token);
                    if(!verification.IsCompleted)result.Text="Сверяем код по регистраторам…";
                    var checks=await verification;
                    if(closing||row.IsDisposed||cloud.SessionId!=session)return;
                    var rejected=checks.Where(check=>check.Issue!=null).ToList();
                    bool saved=checks.Count==0||rejected.Count<checks.Count;
                    if(saved){
                        ChangePlaybackCode(()=>deviceKeys.SaveCommon(cloud.Host,cloud.UserId,code));
                        input.Clear();
                        forget.Visible=true;
                    }
                    ApplyDeviceKeyStatuses(checks);
                    if(rejected.Count==0){
                        deviceKeyDiagnostic="";
                        result.Text="Общий код сохранён";
                        SetStatus("Общий код сохранён для текущего аккаунта.");
                    } else {
                        var names=rejected.Select(check=>check.Device.DeviceName).Distinct().Take(4).ToList();
                        string devicesWithIssues=String.Join(", ",names.Take(3))+(names.Count>3?" и другие":"");
                        result.Text=(saved?"Код сохранён. Сверка: ":"Сверка: ")+devicesWithIssues;
                        SetStatus((saved?"Общий код сохранён. ":"")+rejected[0].Device.DeviceName+" · "+rejected[0].Issue.Message);
                        deviceKeyDiagnostic=AppInfo.DisplayName+" | device key check | "+String.Join(", ",rejected.Take(8).Select(check=>check.Device.DeviceName+": "+check.Issue.Reason));
                    }
                } catch(Exception error){
                    if(closing||row.IsDisposed||cloud.SessionId!=session)return;
                    result.Text=error.Message;
                    SetStatus(error.Message);
                } finally {
                    if(!closing&&!row.IsDisposed&&cloud.SessionId==session)input.Enabled=save.Enabled=forget.Enabled=true;
                }
            };
            save.Click+=delegate{saveCode();};
            input.KeyDown+=delegate(object sender,KeyEventArgs args){
                if(args.KeyCode!=Keys.Enter)return;
                args.SuppressKeyPress=true;
                saveCode();
            };
            forget.Click+=delegate {
                if(!editable||closing||!cloud.IsLoggedIn)return;
                try {
                    ChangePlaybackCode(()=>deviceKeys.ForgetCommon(cloud.Host,cloud.UserId));
                    deviceKeyDiagnostic="";
                    input.Clear();
                    forget.Visible=false;
                    result.Text="Общий код удалён";
                    SetStatus(result.Text);
                } catch(Exception error){SetStatus(error.Message);}
            };
            return row;
        }
    }
}
