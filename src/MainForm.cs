using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VisionDesk {
    public sealed partial class MainForm : Form {
        static readonly Color Background=Color.FromArgb(245,247,249), Surface=Color.White, Accent=Color.FromArgb(30,175,115), TextColor=Color.FromArgb(29,42,49);
        readonly CloudClient cloud;
        VideoProcess sdk;
        DeviceKeyStore deviceKeys;
        readonly AccountStore savedAccount;
        readonly CheckBox rememberAccount=new CheckBox{Text="Запомнить аккаунт и пароль",AutoSize=true};
        readonly Button forgetAccount;
        string accountStoreError="";
        string keyStoreError="";
        readonly CheckBox autoPlay=new CheckBox {Text="Видео при выборе камеры",AutoSize=true};
        readonly System.Windows.Forms.Timer autoPlayDelay=new System.Windows.Forms.Timer {Interval=250};
        CancellationTokenSource videoCancellation;
        readonly System.Windows.Forms.Timer videoTimeout=new System.Windows.Forms.Timer {Interval=1000};
        long singleStarted,singleHealthy;
        readonly System.Windows.Forms.Timer retryDelay=new System.Windows.Forms.Timer {Interval=1500};
        readonly PlaybackRetry playbackRetry=new PlaybackRetry();
        readonly FlowLayoutPanel credentials=new FlowLayoutPanel();
        readonly Label profileState=new Label();
        readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        readonly string settingsFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VisionDesk","settings.bin");
        readonly TabControl tabs=new TabControl();
        readonly FlowLayoutPanel deviceCards=new BufferedFlowPanel();
        readonly List<Button> navigation=new List<Button>();
        readonly FlowLayoutPanel challenge=new FlowLayoutPanel();
        string diagnostic="";
        readonly TextBox account=new TextBox(), password=new TextBox(), imageCode=new TextBox(), smsCode=new TextBox(), sdkPath=new TextBox();
        readonly ComboBox country=new ComboBox();
        readonly ComboBox streamQuality=new ComboBox();
        readonly Panel videoSurface=new Panel();
        Size sourceSize=new Size(16,9);
        bool layingOutVideo;
        readonly TreeView cameras=new TreeView();
        readonly PictureBox captchaImage=new PictureBox();
        readonly Label status=new Label(), title=new Label(), placeholder=new Label(), connection=new Label(), regionSummary=new Label();
        readonly Panel video=new Panel();
        readonly Button login, deviceLogin, refresh, play, replay, stop, screenshot, sound, logout, requestCode;
        readonly DateTimePicker from=new DateTimePicker(), until=new DateTimePicker();
        readonly List<Camera> cameraItems=new List<Camera>();
        bool busy, starting, playing, audio, closing, fullScreen;
        string smsToken="", bizType="";
        Camera selected;
        Task pending=Task.FromResult(0);
        IDictionary<string,object> settings;
        readonly bool temporary;
        protected override bool ShowWithoutActivation {get{return temporary;}}
        public MainForm():this(false){}
        internal MainForm(bool temporary,CloudClient injectedClient=null) {
            this.temporary=temporary;startupLoginAllowed=!temporary||injectedClient!=null;
            DoubleBuffered=true;AutoScaleMode=AutoScaleMode.Dpi; Font=new Font("Segoe UI",10); BackColor=Background;ForeColor=TextColor;
            Text=AppInfo.DisplayName;MinimumSize=new Size(1060,760);Size=new Size(1280,860);StartPosition=FormStartPosition.CenterScreen;
            if(!temporary){
                var appIcon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if(appIcon!=null){Icon=appIcon;Disposed+=delegate{appIcon.Dispose();};}
            }
            bool recovered=false;
            try { settings=temporary?new Dictionary<string,object>():Json.Map(Json.Serializer.DeserializeObject(SecureStore.LoadLocal(settingsFile,out recovered)??"{}")); }
            catch { settings=new Dictionary<string,object>(); recovered=true; }
            string feature=Json.Text(settings,"featureCode");
            if(String.IsNullOrEmpty(feature)) {feature=Guid.NewGuid().ToString();settings["featureCode"]=feature;}
            cloud=injectedClient??new CloudClient(feature);
            if(!temporary)savedAccount=new AccountStore(Path.Combine(Path.GetDirectoryName(settingsFile),"Account","login.bin"));
            if(!temporary)try{deviceKeys=new DeviceKeyStore(Path.Combine(Path.GetDirectoryName(settingsFile),"device-codes.bin"));}catch{keyStoreError="Не удалось открыть сохранённые коды устройств. Проверьте доступ к хранилищу.";}
            var shell=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(12,8,12,0)};
            shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute,62));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute,64));
            Controls.Add(shell);
            tabs.Dock=DockStyle.Fill;tabs.Appearance=TabAppearance.FlatButtons;tabs.ItemSize=new Size(0,1);tabs.SizeMode=TabSizeMode.Fixed;tabs.Multiline=true;
            shell.Controls.Add(tabs,0,0);
            var loginTab=Page("Профиль");var cameraTab=Page("Устройства");var viewTab=Page("Просмотр");var optionsTab=Page("Настройки");tabs.TabPages.AddRange(new[]{loginTab,cameraTab,viewTab,optionsTab});
            var loginLayout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=3,RowCount=1};loginLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));loginLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,420));loginLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));loginTab.Controls.Add(loginLayout);
            var form=Stack();form.Padding=new Padding(32,12,20,16);loginLayout.Controls.Add(form,1,0);
            AddText(form,"Вход в аккаунт",23,FontStyle.Bold,45);
            regionSummary.Width=340;regionSummary.Height=26;regionSummary.ForeColor=Color.DimGray;form.Controls.Add(regionSummary);
            form.Controls.Add(Button("Изменить регион аккаунта",delegate {tabs.SelectedIndex=3;}));
            profileState.Width=340;profileState.Height=85;profileState.ForeColor=Accent;form.Controls.Add(profileState);
            credentials.Width=340;credentials.AutoSize=true;credentials.FlowDirection=FlowDirection.TopDown;credentials.WrapContents=false;form.Controls.Add(credentials);
            AddText(credentials,"Логин, email или телефон с кодом страны");Field(credentials,account);
            AddText(credentials,"Пароль");password.UseSystemPasswordChar=true;Field(credentials,password);
            credentials.Controls.Add(rememberAccount);ConfigureStartupLogin();
            rememberAccount.CheckedChanged+=delegate{if(!rememberAccount.Checked&&savedAccount!=null)try{savedAccount.Forget();SetStatus("Сохранённый вход удалён. Текущий сеанс остаётся открыт.");}catch{rememberAccount.Checked=true;accountStoreError="Не удалось удалить сохранённый вход. Проверьте доступ к хранилищу.";SetStatus(accountStoreError);}};
            login=Button("Войти",async delegate {await Login();},true);login.Height=43;credentials.Controls.Add(login);
            logout=Button("Выйти из аккаунта",async delegate {await Logout();});form.Controls.Add(logout);
            forgetAccount=Button("Удалить сохранённый вход",delegate{ForgetAccount();});form.Controls.Add(forgetAccount);
            var extra=Button("Картинка / код подтверждения",delegate {challenge.Visible=!challenge.Visible;});credentials.Controls.Add(extra);
            challenge.FlowDirection=FlowDirection.TopDown;challenge.WrapContents=false;challenge.AutoSize=true;challenge.Width=340;challenge.Visible=false;credentials.Controls.Add(challenge);
            var captchaRow=new FlowLayoutPanel {Width=340,Height=50};captchaImage.Size=new Size(210,44);captchaImage.SizeMode=PictureBoxSizeMode.Zoom;captchaRow.Controls.Add(captchaImage);
            captchaRow.Controls.Add(Button("Обновить",async delegate {await Captcha();},false,110));challenge.Controls.Add(captchaRow);
            AddText(challenge,"Код с картинки");Field(challenge,imageCode);
            AddText(challenge,"Код подтверждения");Field(challenge,smsCode);
            requestCode=Button("Запросить код",async delegate {await RequestCode();});challenge.Controls.Add(requestCode);
            var cameraLayout=new TableLayoutPanel {Dock=DockStyle.Fill,RowCount=3,ColumnCount=1};cameraLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,58));cameraLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,40));cameraLayout.RowStyles.Add(new RowStyle(SizeType.Percent,100));cameraTab.Controls.Add(cameraLayout);
            var devicesHeader=new FlowLayoutPanel {Dock=DockStyle.Fill};devicesHeader.Controls.Add(new Label {Text="Мои устройства",Font=new Font("Segoe UI",20,FontStyle.Bold),AutoSize=true,Margin=new Padding(8,3,35,0)});
            refresh=Button("Обновить",async delegate {await RefreshCameras();},false,130);devicesHeader.Controls.Add(refresh);deviceLogin=Button("Войти в аккаунт",delegate {tabs.SelectedIndex=0;},true,180);devicesHeader.Controls.Add(deviceLogin);cameraLayout.Controls.Add(devicesHeader,0,0);
            connection.Dock=DockStyle.Fill;connection.Text="Войдите в аккаунт, чтобы увидеть свои камеры.";connection.ForeColor=Color.DimGray;connection.Padding=new Padding(10,4,0,0);cameraLayout.Controls.Add(connection,0,1);
            deviceCards.Dock=DockStyle.Fill;deviceCards.AutoScroll=true;deviceCards.Padding=new Padding(6);cameraLayout.Controls.Add(deviceCards,0,2);ShowEmptyDevices();
            var split=new SplitContainer {Size=new Size(1200,650),Dock=DockStyle.Fill,SplitterDistance=245,FixedPanel=FixedPanel.Panel1,BackColor=Background};split.Panel1.Padding=new Padding(8);split.Panel2.Padding=new Padding(14,0,6,0);viewTab.Controls.Add(split);
            cameras.Dock=DockStyle.Fill;cameras.BackColor=Surface;cameras.ForeColor=TextColor;cameras.BorderStyle=BorderStyle.None;cameras.HideSelection=false;cameras.ShowLines=false;cameras.FullRowSelect=true;cameras.ItemHeight=34;split.Panel1.Controls.Add(cameras);
            cameras.AfterSelect+=delegate(object sender,TreeViewEventArgs e){
                if(e.Action!=TreeViewAction.Unknown&&(Control.MouseButtons&MouseButtons.Right)==0)TreeCameraSelected(e.Action==TreeViewAction.ByMouse);
            };
            cameras.NodeMouseClick+=delegate(object sender,TreeNodeMouseClickEventArgs e){
                if(e.Button==MouseButtons.Left&&e.Node.Tag==addCamerasAction)AddOtherCameras();
                if(e.Button==MouseButtons.Right&&e.Node.Parent==null&&e.Node.Tag!=addedCamerasGroup&&e.Node.Nodes.Count>0){
                    var device=e.Node.Nodes[0].Tag as Camera;
                    if(device!=null)ShowDeviceKeyMenu(device,cameras,e.Location);
                }
            };
            cameras.KeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.KeyCode!=Keys.Enter||cameras.SelectedNode==null||cameras.SelectedNode.Tag!=addCamerasAction)return;
                e.SuppressKeyPress=true;
                AddOtherCameras();
            };
            var options=Stack();options.Padding=new Padding(20,8,12,20);optionsTab.Controls.Add(options);
            AddText(options,"Настройки",21,FontStyle.Bold,44);
            AddText(options,"Регион подключения",12,FontStyle.Bold);
            AddText(options,"Выберите регион, сохранённый в мобильном аккаунте. Российские аккаунты используют отдельное облако. Выбор запоминается.",10,FontStyle.Regular,70);
            country.DropDownStyle=ComboBoxStyle.DropDownList;country.Width=340;country.Items.Add(new Country {Id=0,Name="Международное облако"});country.Items.Add(new Country {Id=114,Name="Россия · российское облако"});int savedArea=Json.Int(settings,"areaId",0);if(savedArea>0&&savedArea!=114)country.Items.Add(new Country {Id=savedArea,Name="Сохранённый регион · "+savedArea});country.SelectedItem=country.Items.Cast<Country>().FirstOrDefault(c=>c.Id==savedArea)??country.Items[0];options.Controls.Add(country);UpdateRegionSummary();country.SelectedIndexChanged+=delegate {var c=country.SelectedItem as Country;if(c==null)return;settings["areaId"]=c.Id;UpdateRegionSummary();try{SaveSettings();}catch(Exception e){SetStatus(e.Message);}};
            options.Controls.Add(Button("Загрузить список стран",async delegate {await LoadCountries();}));
            AddText(options,"Видеоадаптер",12,FontStyle.Bold);
            AddText(options,"Для видео нужен отдельно установленный совместимый Windows SDK. Подключение экспериментальное; библиотека не включена в проект.",9,FontStyle.Regular,75);
            sdkPath.ReadOnly=true;Field(options,sdkPath);sdkPath.Text=Json.Text(settings,"sdkPath");if(String.IsNullOrWhiteSpace(sdkPath.Text)){sdkPath.Text=NativeSdk.FindInstalled();if(sdkPath.Text.Length>0)settings["sdkPath"]=sdkPath.Text;}options.Controls.Add(Button("Выбрать папку SDK",delegate {ChooseSdk();}));
            options.Controls.Add(Button("Проверить видеокомпонент",async delegate {await ProbeVideo();}));
            AddText(options,"Резервная копия настроек",12,FontStyle.Bold);
            AddText(options,"Зашифрованная копия содержит настройки клиента. Пароли, сеанс входа и код шифрования камеры в неё не входят.",9,FontStyle.Regular,65);
            options.Controls.Add(Button("Экспорт настроек",delegate {ExportSettings();}));options.Controls.Add(Button("Импорт настроек",delegate {ImportSettings();}));options.Controls.Add(Button("О проекте",delegate {ShowAbout();}));
            var body=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4};
            body.RowStyles.Add(new RowStyle(SizeType.Absolute,39));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute,39));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute,0));
            body.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            split.Panel2.Controls.Add(body);
            title.Text="Просмотр";
            play=Button("Запуск",async delegate{await StartVideo(false);},true,85);
            stop=Button("Стоп",StopSelectedVideo,false,85);
            sound=Button("Звук выкл.",ToggleSound,false,105);
            screenshot=Button("Снимок",TakeSnapshot,false,95);
            streamQuality.DropDownStyle=ComboBoxStyle.DropDownList;
            streamQuality.Width=185;
            streamQuality.Margin=new Padding(0,8,0,0);
            streamQuality.Items.AddRange(new object[]{"Дополнительный (SD)","Основной (HD)"});
            streamQuality.SelectedIndex=1;
            streamQuality.SelectedIndexChanged+=delegate{
                if(syncingBrowser||activeArchive!=null)return;
                if(IsWallMode)wall.Active.Assign(selected,SelectedStream());
                else StopVideo();
                ScheduleAutoPlay();
            };
            var archive=new FlowLayoutPanel {Dock=DockStyle.Fill};
            from.Format=until.Format=DateTimePickerFormat.Custom;
            from.CustomFormat=until.CustomFormat="dd.MM.yyyy HH:mm:ss";
            from.Width=until.Width=181;
            from.AccessibleName="Начало архива";
            until.AccessibleName="Конец архива";
            var now=DateTime.Now;
            until.Value=now;
            from.Value=now.AddMinutes(-3);
            replay=Button("Смотреть",async delegate{await BeginArchive(false);},true,105);
            replayWall=Button("Смотреть сетку",async delegate{await BeginArchive(true);},false,123);
            exportArchive=Button("Скачать видео",async delegate{await ExportArchive();},false,124);
            cancelArchiveExport=Button("Отмена",delegate{if(archiveExportCancellation!=null)archiveExportCancellation.Cancel();},false,75);
            archive.Controls.AddRange(new Control[]{from,until,replay,replayWall,exportArchive,cancelArchiveExport});
            body.Controls.Add(BuildArchivePanel(archive),0,2);
            video.Dock=DockStyle.Fill;video.BackColor=Color.FromArgb(24,32,38);video.Margin=new Padding(0,8,0,8);body.Controls.Add(video,0,3);
            videoSurface.BackColor=Color.Black;video.Controls.Add(videoSurface);video.SizeChanged+=delegate{LayoutVideo();};video.Scroll+=delegate{videoSurface.Invalidate();};
            placeholder.Text="Выберите камеру\n\nСписок появится после входа в аккаунт.";placeholder.ForeColor=Color.FromArgb(177,190,199);placeholder.TextAlign=ContentAlignment.MiddleCenter;placeholder.Dock=DockStyle.Fill;placeholder.Font=new Font("Segoe UI",15);video.Controls.Add(placeholder);
            autoPlay.Checked=Json.Text(settings,"autoPlay","True")=="True";
            options.Controls.Add(autoPlay);
            autoPlay.CheckedChanged+=delegate{
                settings["autoPlay"]=autoPlay.Checked;
                try{SaveSettings();}catch(Exception e){SetStatus(e.Message);}
                if(autoPlay.Checked)ScheduleAutoPlay();
                else autoPlayDelay.Stop();
            };
            var statusRow=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=1};statusRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));statusRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,160));shell.Controls.Add(statusRow,0,1);
            status.Text="Готов к входу · проверьте регион аккаунта в профиле";status.Dock=DockStyle.Fill;status.Padding=new Padding(5,8,8,0);status.ForeColor=Color.DimGray;status.Font=new Font("Segoe UI",9);statusRow.Controls.Add(status,0,0);
            statusRow.Controls.Add(Button("Копировать код",delegate {
                string details=tabs.SelectedIndex==1&&deviceKeyDiagnostic.Length>0?deviceKeyDiagnostic:diagnostic;
                if(details.Length>0)Clipboard.SetText(details);
            },false,150),1,0);
            var nav=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=4,RowCount=1,BackColor=Surface};shell.Controls.Add(nav,0,2);
            int[] indices={1,2,0,3};string[] labels={"Устройства","Просмотр","Профиль","Настройки"};
            for(int i=0;i<4;i++){int index=indices[i];nav.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,25));var button=Button(labels[i],delegate {tabs.SelectedIndex=index;});button.Dock=DockStyle.Fill;button.Height=52;button.Tag=index;navigation.Add(button);nav.Controls.Add(button,i,0);}
            tabs.SelectedIndexChanged+=delegate {
                AcceptButton=tabs.SelectedIndex==0?login:null;
                foreach(var button in navigation){
                    bool active=(int)button.Tag==tabs.SelectedIndex;
                    button.ForeColor=active?Accent:Color.DimGray;
                    button.BackColor=active?Color.FromArgb(231,247,239):Surface;
                }
            };
            tabs.SelectedIndex=1;
            KeyPreview=true;KeyDown+=delegate(object s,KeyEventArgs e){if(e.KeyCode==Keys.Escape&&fullScreen) ToggleFullScreen();};
            videoTimeout.Tick+=delegate {CheckSingleHealth();};
            autoPlayDelay.Tick+=async delegate {
                if(busy)return;
                autoPlayDelay.Stop();
                if(!closing&&(autoPlay.Checked||activeArchive!=null)&&selected!=null&&cloud.IsLoggedIn)
                    await StartVideo(activeArchive!=null);
            };
            retryDelay.Tick+=async delegate {if(busy)return;retryDelay.Stop();if(playbackRetry.Take(selected,SelectedStream(),cloud.IsLoggedIn&&!closing)){starting=false;syncingBrowser=true;streamQuality.SelectedIndex=playbackRetry.TargetStream==CameraStream.Main?1:0;syncingBrowser=false;UpdateControls();await StartVideo(false,true);}else StopVideo();};
            FormClosing+=OnClientClosing;
            InitializeBrowser(cameraLayout,devicesHeader,split,body);InitializeWorkspace(shell,nav,split);
            cloud.SessionRejected+=CloudSessionRejected;
            Disposed+=delegate{cloud.SessionRejected-=CloudSessionRejected;};
            Shown+=async delegate {if(recovered) SetStatus("Не удалось прочитать основные настройки. Проверьте их перед сохранением; резервная копия сохранена.");else{try{SaveSettings();}catch(Exception e){SetStatus("Не удалось сохранить идентификатор клиента: "+e.Message);}}if(keyStoreError.Length>0)SetStatus(keyStoreError);UpdateControls();await TryStartupLogin();};
            RestoreAccount();UpdateControls();
        }
        void RestoreAccount() {
            if(savedAccount==null)return;
            try{using(var entry=savedAccount.Load()){if(entry==null)return;account.Text=entry.Account;password.Text=entry.Password;rememberAccount.Checked=true;var area=country.Items.Cast<Country>().FirstOrDefault(c=>c.Id==entry.AreaId);if(area==null){area=new Country{Id=entry.AreaId,Name="Сохранённый регион · "+entry.AreaId};country.Items.Add(area);}country.SelectedItem=area;}}
            catch{accountStoreError="Не удалось прочитать сохранённый вход. Введите данные вручную или удалите сохранённый вход.";SetStatus(accountStoreError);}
        }
        void ForgetAccount() {
            try{if(savedAccount!=null)savedAccount.Forget();rememberAccount.Checked=false;password.Clear();if(!cloud.IsLoggedIn)account.Clear();accountStoreError="";SetStatus("Сохранённый логин и пароль удалены.");}
            catch{SetStatus("Не удалось удалить сохранённый вход. Проверьте доступ к хранилищу.");}
        }
        void ClearCards() {while(deviceCards.Controls.Count>0){var c=deviceCards.Controls[0];deviceCards.Controls.Remove(c);c.Dispose();}}
        void ShowEmptyDevices() {HideDeviceKeyEditor();ClearCards();var empty=new FlowLayoutPanel {Width=520,Height=240,FlowDirection=FlowDirection.TopDown,Padding=new Padding(24),BackColor=Background};AddText(empty,"Ваши камеры — здесь",20,FontStyle.Bold,44);AddText(empty,"Войдите в существующий аккаунт. Здесь появятся доступные вам устройства и каналы.",11,FontStyle.Regular,70);deviceCards.Controls.Add(empty);}
        void RenderDevices(List<Camera> list) {RenderDeviceRows(list);}
        TabPage Page(string text) {return new TabPage(text){BackColor=Surface,ForeColor=TextColor,Padding=new Padding(9)};}
        FlowLayoutPanel Stack() {return new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true};}
        void AddText(FlowLayoutPanel parent,string text,int size=10,FontStyle style=FontStyle.Regular,int height=30) {parent.Controls.Add(new Label {Text=text,Width=340,Height=height,Font=new Font("Segoe UI",size,style),Margin=new Padding(0,8,0,0)});}
        void Field(FlowLayoutPanel parent,TextBox box) {box.Width=340;box.BackColor=Background;box.ForeColor=TextColor;box.BorderStyle=BorderStyle.FixedSingle;parent.Controls.Add(box);}
        Button Button(string text,Action action,bool primary=false,int width=340) {var b=new Button {Text=text,Width=width,Height=35,FlatStyle=FlatStyle.Flat,BackColor=primary?Accent:Color.FromArgb(236,240,243),ForeColor=primary?Color.White:TextColor,Cursor=Cursors.Hand,Margin=new Padding(0,3,6,3)};b.FlatAppearance.BorderSize=0;b.Click+=delegate {action();};return b;}
        void SetStatus(string text) {if(IsDisposed)return;if(InvokeRequired){BeginInvoke(new Action(()=>SetStatus(text)));return;}if(status.Text!=text)status.Text=text;}
        async Task Run(Func<Task> work) {
            if(busy)return;busy=true;UpdateControls();
            try {pending=work();await pending;}
            catch(OperationCanceledException) {if(!closing)SetStatus("Запрос отменён или превышено время ожидания. Повторите действие.");}
            catch(DeviceKeyException e) {diagnostic=AppInfo.DisplayName+" | "+DateTime.UtcNow.ToString("u")+" | device key check: "+e.Reason;SetStatus(e.Message);}
            catch(CloudException e) {diagnostic=CloudDiagnostic(e);SetStatus(e.Message);if(!String.IsNullOrEmpty(e.TempToken)||!String.IsNullOrEmpty(e.BizType))challenge.Visible=true;if(!String.IsNullOrEmpty(e.TempToken))smsToken=e.TempToken;if(!String.IsNullOrEmpty(e.BizType))bizType=e.BizType;}
            catch(Exception e) {SetStatus(e.Message);}
            finally {busy=false;if(!IsDisposed)UpdateControls();}
        }
        async Task LoadCountries() {await Run(async delegate {var list=await cloud.Countries(lifetime.Token);int id=(country.SelectedItem as Country).Id;country.Items.Clear();country.Items.Add(new Country {Id=0,Name="Международное облако"});country.Items.Add(new Country {Id=114,Name="Россия · российское облако"});foreach(var c in list.Where(c=>c.Id!=114))country.Items.Add(c);country.SelectedItem=country.Items.Cast<Country>().FirstOrDefault(c=>c.Id==id)??country.Items[0];});}
        void UpdateRegionSummary() {var area=country.SelectedItem as Country;regionSummary.Text=area!=null&&area.Id==114?"Регион аккаунта: Россия":"Регион аккаунта: международное облако";}
        async Task Login() {
            await Run(async delegate {
                var area=country.SelectedItem as Country;if(area==null)throw new InvalidOperationException("Проверьте режим подключения в настройках.");
                SetStatus(area.Id==114?"Подключение к российскому облаку…":"Подключение к международному облаку…");await cloud.SelectArea(area.Id,lifetime.Token);
                await cloud.Login(account.Text,password.Text,imageCode.Text,smsCode.Text,smsToken,bizType,lifetime.Token);
                UpdateControls();
                string storageWarning="";
                try{if(savedAccount!=null){if(rememberAccount.Checked)savedAccount.Save(account.Text,password.Text,area.Id);else savedAccount.Forget();}}
                catch{storageWarning="Вход выполнен, но сохранить настройки запоминания не удалось. Проверьте доступ к хранилищу.";}
                password.Clear();imageCode.Clear();smsCode.Clear();smsToken="";bizType="";
                settings["areaId"]=area.Id;SaveSettings();diagnostic="";challenge.Visible=false;
                connection.Text="Вход выполнен: "+cloud.UserName;tabs.SelectedIndex=1;SetStatus("Вход выполнен. Загрузка камер…");
                await GetCameras();
                if(storageWarning.Length>0)SetStatus(storageWarning);
            });
        }
        async Task Captcha() {await Run(async delegate {var area=country.SelectedItem as Country;if(area!=null&&cloud.AreaId!=area.Id)await cloud.SelectArea(area.Id,lifetime.Token);byte[] b=await cloud.Captcha(account.Text,lifetime.Token);using(var ms=new MemoryStream(b))using(var i=Image.FromStream(ms)){var old=captchaImage.Image;captchaImage.Image=new Bitmap(i);if(old!=null)old.Dispose();}SetStatus("Введите код с картинки самостоятельно.");});}
        async Task RequestCode() {await Run(async delegate {if(String.IsNullOrEmpty(bizType))throw new InvalidOperationException("Запрос кода доступен после ответа облака о необходимости второго фактора. Если вход отклонён без такого ответа, используйте официальный клиент.");smsToken=await cloud.SendSecondFactor(account.Text,bizType,imageCode.Text,lifetime.Token);SetStatus("Код запрошен. Введите полученный код в поле второго фактора.");});}
        async Task RefreshCameras() {await Run(GetCameras);}
        async Task GetCameras() {
            cloud.InvalidatePlaybackCache();
            var list=await cloud.Cameras(lifetime.Token);StopAllVideo();ClearWallCameras();selected=null;cameraItems.Clear();cameraItems.AddRange(list);
            if(layoutRecorder!=null&&!cameraItems.Any(camera=>camera.Serial==layoutRecorder))layoutRecorder=null;
            RenderCameraTree();LoadViewHistory();
            RenderDevices(list);connection.Text="Камер: "+list.Count+" · "+cloud.UserName;
            if(list.Count==0) SetStatus("Облако не вернуло камер. Проверьте аккаунт и доступы в мобильном приложении. Ничего не перепривязывайте.");
            else SetStatus("Загружено камер: "+list.Count+". Выберите камеру для просмотра.");
        }
        void RefreshPlaceholder() {
            if(IsWallMode)return;
            if(playing||starting)return;
            placeholder.Visible=true;
            placeholder.Text=!cloud.IsLoggedIn?"Войдите в аккаунт Guarding Vision.":selected==null?"Выберите камеру в списке.":
                activeArchive!=null?"Архив "+activeArchive.Caption+"\n\nНажмите «Смотреть» для повторного просмотра.":
                "Камера выбрана: "+selected.Name+"\n\nКод шифрования можно сохранить в разделе «Устройства».\nДля ручного запуска используйте «Запуск».";
        }
        void ScheduleAutoPlay(){
            autoPlayDelay.Stop();
            if((!autoPlay.Checked&&activeArchive==null)||selected==null||!cloud.IsLoggedIn||closing)return;
            try {
                if(StreamContext.IsEncrypted(selected)&&GetDeviceKey(selected.Serial).Length==0)return;
                autoPlayDelay.Start();
            } catch(Exception error){SetStatus(error.Message);}
        }
        async Task ProbeVideo() {
            await Run(async delegate {if(String.IsNullOrWhiteSpace(sdkPath.Text))throw new InvalidOperationException("Совместимый видеокомпонент не найден. Выберите папку полной установки SDK.");SetStatus("Проверка видеобиблиотеки без входа в камеры…");using(var engine=new VideoProcess()){await engine.Probe(sdkPath.Text,cloud.Host,lifetime.Token);}SetStatus("Видеобиблиотека загружается, тестовая сессия создаётся. Совместимость потока проверяется кнопкой «Запуск».");});
        }
        CameraStream SelectedStream(){return streamQuality.SelectedIndex==1?CameraStream.Main:CameraStream.Sub;}
        async Task StartVideo(bool archive,bool retry=false) {
            var range=archive?activeArchive:null;
            if(!archive&&!retry)ClearArchiveMode();
            if(archive&&range==null)return;
            if(IsWallMode){
                wall.Active.Assign(selected,range==null?SelectedStream():CameraStream.Main);
                await StartWallTile(wall.Active,range);
                return;
            }
            await Run(async delegate {
                if(selected==null)throw new InvalidOperationException("Выберите камеру в списке.");
                Camera entry=selected;
                Camera camera=entry.ForStream(range==null?SelectedStream():CameraStream.Main);
                string key=GetDeviceKey(camera.Serial);
                if(String.IsNullOrWhiteSpace(sdkPath.Text)){placeholder.Text="Не найден видеокомпонент.\nОткройте «Настройки» и подключите полную установку SDK.";throw new InvalidOperationException("Видеокомпонент не найден. Откройте «Настройки» → «Видеоадаптер».");}
                StopVideo(retry);if(!retry)playbackRetry.Begin(archive);var engine=new VideoProcess();engine.RenewTokens=cloud.PlayTokens;sdk=engine;var startCancellation=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);videoCancellation=startCancellation;engine.Stage+=delegate(string stage){if(sdk==engine)SetStatus(stage+"…");};engine.Message+=delegate(uint type,uint code){NativeMessage(engine,type,code,camera.StreamType);};
                engine.PictureSize+=delegate(int width,int height){if(IsDisposed||closing)return;try{BeginInvoke(new Action(delegate{if(sdk!=engine)return;sourceSize=new Size(width,height);LayoutVideo();}));}catch(InvalidOperationException){}};
                engine.FirstFrame+=delegate{FirstVideoFrame(engine);};
                engine.FrameError+=delegate(string error){if(sdk==engine)SetStatus(error);};
                starting=true;placeholder.Visible=true;placeholder.Text="Подключение к видеопотоку…\nМожно остановить запуск кнопкой «Стоп».";UpdateControls();SetStatus("Запуск видеопотока в отдельном процессе…");
                engine.Failed+=delegate(Exception error){if(IsDisposed||closing)return;try{BeginInvoke(new Action(delegate{if(sdk!=engine)return;diagnostic=AppInfo.DisplayName+" | "+DateTime.UtcNow.ToString("u")+" | video worker exited | stage: "+engine.LastStage+" | exit: "+(engine.LastExitCode.HasValue?engine.LastExitCode.Value.ToString("X8"):"pending")+" | report: "+engine.LastNativeReport;RecoverSingle(engine,0,error.Message,camera.StreamType);}));}catch(InvalidOperationException){}};
                StreamContext context=null;Task<StreamContext> preparation=null;
                try {
                    key=await ResolvePlaybackKey(entry,key,startCancellation.Token);
                    if(sdk!=engine||selected!=entry)return;
                    camera.Status=entry.Status;
                    singleStarted=Stopwatch.GetTimestamp();videoTimeout.Start();
                    SetStatus(range==null?"Подготовка подключения…":"Архив "+range.Caption+" · подключение…");
                    var warmup=engine.Probe(sdkPath.Text,cloud.Host,startCancellation.Token);
                    preparation=range==null?cloud.PrepareStream(camera,startCancellation.Token):cloud.PrepareArchive(camera,range,startCancellation.Token);
                    await Task.WhenAll(warmup,preparation);context=preparation.Result;
                    startCancellation.Token.ThrowIfCancellationRequested();if(sdk!=engine||selected!=entry)return;
                    LayoutVideo();await engine.Start(sdkPath.Text,context,videoSurface.Handle,camera,key,range==null?(DateTime?)null:range.From,range==null?(DateTime?)null:range.Until,startCancellation.Token);
                }
                catch(Exception e) {
                    if(startCancellation.IsCancellationRequested||sdk!=engine)return;
                    var failure=e as VideoException;
                    diagnostic=AppInfo.DisplayName+" | "+DateTime.UtcNow.ToString("u")+" | "+(archive?"archive":"video")+
                        " | stage: "+engine.LastStage+" | "+(failure!=null?failure.Diagnostic:"exception: "+e.GetType().Name)+
                        (engine.LastExitCode.HasValue?" | exit: "+engine.LastExitCode.Value.ToString("X8"):"")+
                        " | token renewal: "+(engine.LastTokenError??"none");
                    if(failure!=null||e is TimeoutException||e is OperationCanceledException||e is System.Net.Http.HttpRequestException||e is IOException){
                        RecoverSingle(engine,failure==null?0:(uint)failure.SdkCode,e.Message,camera.StreamType);
                        return;
                    }
                    StopVideo();placeholder.Text=e.Message;throw;
                }
                finally {if(context!=null)context.Clear();else if(preparation!=null&&preparation.Status==TaskStatus.RanToCompletion)preparation.Result.Clear();if(videoCancellation==startCancellation)videoCancellation=null;startCancellation.Dispose();}
            });
        }
        void NativeMessage(VideoProcess engine,uint type,uint code,CameraStream streamType) {
            if(IsDisposed||closing)return;try {BeginInvoke(new Action(delegate {
                if(sdk!=engine)return;
                if(type==3&&!playing){placeholder.Text="Соединение установлено. Ожидание первого кадра…\nМожно остановить запуск кнопкой «Стоп».";SetStatus("Соединение установлено. Ожидание первого кадра…");}
                else if(type==0||type==2){
                    diagnostic=AppInfo.DisplayName+" | "+DateTime.UtcNow.ToString("u")+" | video SDK | type: "+type+" | code: "+code+" | stream: "+(int)streamType+" | attempt: "+playbackRetry.Attempt+" | token renewal: "+(engine.LastTokenError??"none");
                    RecoverSingle(engine,code,VideoException.Describe((int)code)+"\nКод SDK: "+code,streamType);
                }
                else if(type==5){StopVideo();placeholder.Text="Архив завершён.";SetStatus(placeholder.Text);}UpdateControls();
            }));}catch(InvalidOperationException){}
        }
        void FirstVideoFrame(VideoProcess engine) {
            if(IsDisposed||closing)return;try{BeginInvoke(new Action(delegate{
                if(sdk!=engine||playing)return;
                singleHealthy=Stopwatch.GetTimestamp();videoTimeout.Start();starting=false;playing=true;placeholder.Visible=false;
                diagnostic=AppInfo.DisplayName+" | "+DateTime.UtcNow.ToString("u")+" | first frame received | attempt: "+playbackRetry.Attempt;
                QueueRememberView();SetStatus(activeArchive!=null?"Архив "+activeArchive.Caption:playbackRetry.Attempt>1?"Видеопоток восстановлен.":"Видеопоток запущен.");UpdateControls();
            }));}catch(InvalidOperationException){}
        }
        void RecoverSingle(VideoProcess engine,uint code,string text,CameraStream stream) {
            if(sdk!=engine)return;
            var denied=engine.TokenAccessDenial;
            if(denied!=null){diagnostic=CloudDiagnostic(denied);text=denied.Message;}
            bool retry=denied==null&&playbackRetry.Schedule(code,selected,stream);
            cloud.InvalidateCameraRoute(selected);
            StopVideo(retry);
            if(retry){
                starting=true;
                retryDelay.Interval=playbackRetry.DelayMs;
                placeholder.Text=text+"\nПовтор через "+Math.Ceiling(retryDelay.Interval/1000.0)+" с · "+(playbackRetry.TargetStream==CameraStream.Main?"HD":"SD")+".\n«Стоп» отменяет восстановление.";
                retryDelay.Start();
            }else placeholder.Text=text;
            SetStatus(placeholder.Text.Replace("\n"," "));
            UpdateControls();
        }
        void CheckSingleHealth(){var engine=sdk;if(engine==null||WindowState==FormWindowState.Minimized)return;if(playing){if(engine.FrameAge>=TimeSpan.FromSeconds(20)){diagnostic=AppInfo.DisplayName+" | frame stalled | timeout: 20s";RecoverSingle(engine,2027,"Новые кадры не поступают 20 секунд.",SelectedStream());}else playbackRetry.Healthy(TimeSpan.FromSeconds((Stopwatch.GetTimestamp()-singleHealthy)/(double)Stopwatch.Frequency));}else if(starting&&(Stopwatch.GetTimestamp()-singleStarted)/(double)Stopwatch.Frequency>=35){diagnostic=AppInfo.DisplayName+" | first frame timeout: 35s";RecoverSingle(engine,2027,"Не удалось получить первый кадр за 35 секунд.",SelectedStream());}}
        void LayoutVideo() {
            if(IsWallMode){placeholder.Visible=false;videoSurface.Visible=false;wall.BringToFront();return;}
            if(layingOutVideo)return;layingOutVideo=true;
            try {
                Rectangle bounds=VideoLayout.CoverBounds(video.ClientSize,sourceSize);
                videoSurface.Bounds=bounds;if(placeholder.Visible)placeholder.BringToFront();
            }finally{layingOutVideo=false;}
        }
        void StopVideo(bool keepRetry=false) {
            retryDelay.Stop();if(!keepRetry)playbackRetry.Cancel();
            autoPlayDelay.Stop();
            videoTimeout.Stop();
            if(videoCancellation!=null)videoCancellation.Cancel();
            var engine=sdk;
            sdk=null;
            if(engine!=null)engine.Dispose();
            starting=false;playing=false;audio=false;sourceSize=new Size(16,9);placeholder.Visible=true;LayoutVideo();video.Invalidate();sound.Text="Звук выкл.";RefreshPlaceholder();UpdateControls();
        }
        async void ToggleSound() {var engine=CurrentEngine;try{if(engine==null)return;bool enabled=!(IsWallMode?wall.Active.Audio:audio);await engine.Sound(enabled,lifetime.Token);if(CurrentEngine!=engine)return;if(IsWallMode)wall.Active.Audio=enabled;else audio=enabled;sound.Text=enabled?"Звук вкл.":"Звук выкл.";}catch(Exception e){SetStatus(e.Message);}}
        async void TakeSnapshot() {var engine=CurrentEngine;if(engine==null)return;using(var dialog=new SaveFileDialog{Filter="JPEG|*.jpg",FileName="camera-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".jpg",Title="Сохранить снимок — JPEG без шифрования",OverwritePrompt=true})if(dialog.ShowDialog(this)==DialogResult.OK){try{await engine.Capture(dialog.FileName,lifetime.Token);SetStatus("Снимок сохранён в выбранный файл.");}catch(Exception e){SetStatus(e.Message);}}}
        string CloudDiagnostic(CloudException error){
            string operation=error.Operation.Length>0?error.Operation:cloud.LastOperation;
            return AppInfo.DisplayName+" | "+DateTime.UtcNow.ToString("u")+" | "+operation+" | cloud code: "+error.Code
                +(error.Code=="неизвестен"?" | format: "+error.Protocol:"");
        }
        void CloudSessionRejected(CloudException error,string session){
            if(closing||IsDisposed||!IsHandleCreated)return;
            try{BeginInvoke(new Action(delegate{
                if(closing||IsDisposed||cloud.SessionId!=session)return;
                string details=CloudDiagnostic(error);
                ClearAccountView("Облако отклонило сессию.");
                diagnostic=details;
                SetStatus(error.Message);
            }));}catch(InvalidOperationException){}
        }
        void ClearAccountView(string message){
            StopAllVideo();
            ClearArchiveMode();
            if(archiveExportCancellation!=null)archiveExportCancellation.Cancel();
            cloud.ClearSession();
            password.Clear();
            imageCode.Clear();
            smsCode.Clear();
            smsToken=bizType="";
            challenge.Visible=false;
            cameras.Nodes.Clear();
            ClearWallCameras();
            selected=null;
            layoutRecorder=null;
            cameraItems.Clear();
            ShowEmptyDevices();
            lastScene=null;
            connection.Text=message;
            RestoreAccount();
            if(fullScreen)ToggleFullScreen();
            tabs.SelectedIndex=0;
            UpdateControls();
        }
        async Task Logout() {
            await Run(async delegate {
                StopAllVideo();
                if(archiveExportCancellation!=null)archiveExportCancellation.Cancel();
                try{await cloud.Logout(lifetime.Token);}
                finally{ClearAccountView("Вы вышли из аккаунта.");SetStatus("Облачная сессия удалена из памяти клиента.");}
            });
        }
        void ChooseSdk() {using(var d=new FolderBrowserDialog{Description="Выберите папку отдельно установленного совместимого SDK. Лицензия компонента должна разрешать его использование."})if(d.ShowDialog(this)==DialogResult.OK){if(!File.Exists(Path.Combine(d.SelectedPath,"NetStream.dll"))){SetStatus("В выбранной папке нет NetStream.dll.");return;}sdkPath.Text=d.SelectedPath;settings["sdkPath"]=d.SelectedPath;SaveSettings();}}
        void SaveSettings() {if(!temporary)SecureStore.SaveLocal(settingsFile,Json.Serializer.Serialize(settings));}
        void ExportSettings() {try{string pass=Prompt("Парольная фраза резервной копии (от 14 символов)",true);if(pass==null)return;using(var d=new SaveFileDialog{Filter="Зашифрованная копия|*.vdbackup",FileName="vision-desk-settings.vdbackup",OverwritePrompt=true})if(d.ShowDialog(this)==DialogResult.OK){SecureStore.AtomicWrite(d.FileName,SecureStore.Export(Json.Serializer.Serialize(settings),pass));SetStatus("Зашифрованная резервная копия сохранена. Храните парольную фразу отдельно.");}}catch(Exception e){SetStatus(e.Message);}}
        void ImportSettings() {try{using(var d=new OpenFileDialog{Filter="Зашифрованная копия|*.vdbackup"})if(d.ShowDialog(this)==DialogResult.OK){if(new FileInfo(d.FileName).Length>16*1024*1024)throw new InvalidDataException("Файл слишком большой.");string pass=Prompt("Парольная фраза резервной копии",true);if(pass==null)return;var restored=Json.Map(Json.Serializer.DeserializeObject(SecureStore.Import(File.ReadAllBytes(d.FileName),pass)));var allowed=new Dictionary<string,object>();allowed["featureCode"]=Json.Text(settings,"featureCode");allowed["areaId"]=Json.Int(restored,"areaId",0);allowed["autoPlay"]=Json.Text(restored,"autoPlay","True")=="True";allowed["autoLogin"]=autoLogin.Checked;/* Never import executable/library paths from portable data. */if(settings.ContainsKey("sdkPath"))allowed["sdkPath"]=settings["sdkPath"];settings=allowed;SaveSettings();SetStatus("Настройки восстановлены. Страна применится при следующем запуске; пути к библиотекам не импортировались.");}}catch(Exception e){SetStatus(e.Message);}}
        string Prompt(string text,bool secret) {using(var f=new Form {Text=text,Size=new Size(520,170),StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,BackColor=Surface,ForeColor=TextColor}){var input=new TextBox{Left=20,Top=20,Width=460,UseSystemPasswordChar=secret};var ok=new Button{Text="Продолжить",DialogResult=DialogResult.OK,Left=320,Top=65,Width=160};f.Controls.AddRange(new Control[]{input,ok});f.AcceptButton=ok;return f.ShowDialog(this)==DialogResult.OK?input.Text:null;}}
        void ShowAbout() {MessageBox.Show(this,AppInfo.DisplayName+"\n\nНезависимый клиент для существующего аккаунта Guarding Vision.\n\nРеализованы запросы входа/списка камер, локальное шифрование настроек и экспериментальный адаптер видео и архива; PTZ нового адаптера ещё не реализован. Вход и список камер проверены пользователем. Видеопоток пока требует проверки совместимости. Полного соответствия мобильному приложению пока нет.\n\nПроект не связан с Hikvision и не содержит их APK, кода или SDK. Совместимость облачного протокола может измениться.","О проекте",MessageBoxButtons.OK,MessageBoxIcon.Information);}
        void ToggleFullScreen() {fullScreen=!fullScreen;FormBorderStyle=fullScreen?FormBorderStyle.None:FormBorderStyle.Sizable;WindowState=fullScreen?FormWindowState.Maximized:FormWindowState.Normal;ApplyWorkspace();}
        void UpdateControls() {
            login.Enabled=!busy&&!cloud.IsLoggedIn;logout.Enabled=!busy&&cloud.IsLoggedIn;logout.Visible=cloud.IsLoggedIn;credentials.Visible=!cloud.IsLoggedIn;profileState.Visible=cloud.IsLoggedIn;
            profileState.Text="Вы вошли в аккаунт: "+cloud.UserName+"\n\nДля смены аккаунта нажмите «Выйти». Ввод пароля сейчас не требуется.";
            refresh.Enabled=!busy&&cloud.IsLoggedIn;play.Enabled=replay.Enabled=!busy&&!CurrentStarting&&cloud.IsLoggedIn&&selected!=null;stop.Enabled=CurrentStarting||CurrentPlaying;sound.Enabled=screenshot.Enabled=!busy&&CurrentPlaying;
            streamQuality.Enabled=!busy&&!CurrentStarting;
            UpdateArchiveControls();
            rememberAccount.Enabled=!busy;autoLogin.Enabled=!busy&&rememberAccount.Checked;forgetAccount.Enabled=!busy;
            country.Enabled=account.Enabled=password.Enabled=!busy&&!cloud.IsLoggedIn;cameras.Enabled=cloud.IsLoggedIn&&!closing;requestCode.Enabled=!busy&&!String.IsNullOrEmpty(bizType);deviceLogin.Visible=!cloud.IsLoggedIn;UpdateBrowseControls();
        }
        async void OnClientClosing(object sender,FormClosingEventArgs e) {
            if(closing)return;e.Cancel=true;closing=true;if(localControl!=null)localControl.Dispose();StopAllVideo();lifetime.Cancel();
            try {try{await Task.WhenAll(pending,exportPending);}catch{}StopAllVideo();if(sdk!=null){sdk.Dispose();sdk=null;}using(var timeout=new CancellationTokenSource(4000)){await cloud.Logout(timeout.Token);}}
            catch {cloud.ClearSession();}
            finally {cloud.Dispose();password.Clear();if(captchaImage.Image!=null)captchaImage.Image.Dispose();lifetime.Dispose();videoTimeout.Dispose();autoPlayDelay.Dispose();retryDelay.Dispose();historyDelay.Dispose();workspaceHints.Dispose();Close();}
        }
    }
    public static class Program {
        [STAThread] public static void Main(string[] args) {
            if(args.Length==1&&args[0]=="--video-worker"){VideoWorker.Run();return;}
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var form=new MainForm();
            if(args.Length==1&&args[0]=="--local-control")form.Shown+=delegate{form.EnableLocalControl();};
            Application.Run(form);
        }
    }
}
