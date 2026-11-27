using System;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VisionDesk {
    internal static class StartupTests {
        static readonly BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
        static T Field<T>(MainForm form,string name){return (T)typeof(MainForm).GetField(name,Flags).GetValue(form);}
        internal static async Task Run(Action<bool,string> check) {
            foreach(bool reject in new[]{false,true}) {
                var handler=new Handler{Reject=reject};using(var client=new CloudClient("synthetic-startup-only",handler))using(var form=new MainForm(true,client)) {
                    IntPtr handle=form.Handle;Field<TextBox>(form,"account").Text="synthetic@example.invalid";Field<TextBox>(form,"password").Text="synthetic-password-only";Field<ComboBox>(form,"country").SelectedIndex=1;
                    check(form.Text=="GuardCamera 1.0.0","the window uses the new product name and version");
                    await form.TryStartupLogin();check(handler.Logins==0,"startup does not log in without remembered-account preference");
                    Field<CheckBox>(form,"rememberAccount").Checked=true;Field<CheckBox>(form,"autoLogin").Checked=false;await form.TryStartupLogin();check(handler.Logins==0,"startup honors disabled automatic-login preference");
                    Field<CheckBox>(form,"autoLogin").Checked=true;await form.TryStartupLogin();await form.TryStartupLogin();
                    check(handler.Logins==1,"startup performs exactly one authentication attempt");
                    if(reject)check(!client.IsLoggedIn&&Field<TabControl>(form,"tabs").SelectedIndex==0&&Field<TextBox>(form,"password").TextLength>0,"failed startup keeps manual login available without retries");
                    else {
                        check(client.IsLoggedIn&&Field<TextBox>(form,"password").TextLength==0&&handler.Catalogues==1,"automatic login uses the normal account flow, clears the password field and loads devices");
                        handler.Expire=true;
                        await (Task)typeof(MainForm).GetMethod("RefreshCameras",Flags).Invoke(form,null);
                        Application.DoEvents();
                        check(!client.IsLoggedIn&&Field<TabControl>(form,"tabs").SelectedIndex==0&&Field<Button>(form,"login").Enabled
                            &&Field<Label>(form,"status").Text.Contains("HTTP 401")&&handler.Logins==1&&handler.Catalogues==2,
                            "a rejected catalogue session returns to manual login without reauthentication");
                        check(Field<Button>(form,"play").Text=="Запуск","the live-view button uses the requested label");
                    }
                    typeof(MainForm).GetMethod("StopAllVideo",Flags).Invoke(form,null);client.ClearSession();
                }
            }
        }
        sealed class Handler:HttpMessageHandler {
            internal bool Reject,Expire;
            internal int Logins,Catalogues;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel) {
                string json;
                if(request.RequestUri.AbsolutePath=="/v3/users/login/v2"){Logins++;json=Reject?"{\"meta\":{\"code\":9999}}":"{\"meta\":{\"code\":200},\"loginSession\":{\"sessionId\":\"synthetic-session-only\"},\"loginUser\":{\"userId\":\"synthetic-user-only\",\"username\":\"Test\"}}";}
                else if(request.RequestUri.AbsolutePath=="/v3/userdevices/v1/devices/pagelist"){
                    Catalogues++;
                    if(Expire)return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized){Content=new StringContent("")});
                    json="{\"meta\":{\"code\":200},\"deviceInfos\":[],\"cameraInfos\":[]}";
                }
                else throw new InvalidOperationException("Unexpected mocked startup request: "+request.RequestUri.AbsolutePath);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(json)});
            }
        }
    }
}
