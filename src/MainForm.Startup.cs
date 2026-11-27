using System.Threading.Tasks;
using System.Windows.Forms;

namespace VisionDesk {
    public sealed partial class MainForm {
        readonly CheckBox autoLogin=new CheckBox{Text="Входить автоматически при запуске",AutoSize=true};
        readonly bool startupLoginAllowed;
        bool startupLoginAttempted;
        void ConfigureStartupLogin() {
            autoLogin.Checked=Json.Text(settings,"autoLogin","True")=="True";autoLogin.Enabled=rememberAccount.Checked;
            credentials.Controls.Add(autoLogin);
            autoLogin.CheckedChanged+=delegate{settings["autoLogin"]=autoLogin.Checked;try{SaveSettings();}catch{SetStatus("Не удалось сохранить настройку автоматического входа.");}};
            rememberAccount.CheckedChanged+=delegate{autoLogin.Enabled=rememberAccount.Checked&&!busy;};
        }
        internal async Task TryStartupLogin() {
            if(!startupLoginAllowed||startupLoginAttempted||closing||busy||cloud.IsLoggedIn||!rememberAccount.Checked||!autoLogin.Checked||string.IsNullOrWhiteSpace(account.Text)||password.TextLength==0)return;
            startupLoginAttempted=true;tabs.SelectedIndex=0;SetStatus("Автоматический вход в сохранённый аккаунт…");
            await Login();
            if(!cloud.IsLoggedIn&&!closing)tabs.SelectedIndex=0;
        }
    }
}
