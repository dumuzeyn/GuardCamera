using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace VisionDesk {
    internal static class RecoveryCloudTests {
        internal static async Task Run(Action<bool,string> check){
            var handler=new Handler();using(var client=new CloudClient("synthetic-recovery-only",handler)){
                await client.Login("test@example.invalid","synthetic-password-only","","","","",CancellationToken.None);
                var cameras=await client.Cameras(CancellationToken.None);check(cameras.Count==3&&handler.FallbackA==0&&handler.FallbackB==1,"mixed device page fetches missing recorder channels without omitting them or refetching complete devices");
                check(cameras[0].Channel==2&&cameras[1].Channel==10,"camera catalogue orders channels numerically instead of 1,10,11,2");
                var contexts=await Task.WhenAll(client.PrepareStream(cameras[0],CancellationToken.None),client.PrepareStream(cameras[2],CancellationToken.None));foreach(var c in contexts)c.Clear();
                check(handler.SystemCalls==1&&handler.RouteA==1&&handler.RouteB==1,"parallel camera setup shares one system-configuration request");
                client.InvalidateCameraRoute(cameras[0]);(await client.PrepareStream(cameras[2],CancellationToken.None)).Clear();(await client.PrepareStream(cameras[0],CancellationToken.None)).Clear();
                check(handler.SystemCalls==1&&handler.RouteA==2&&handler.RouteB==1&&handler.Tokens==4,"a failed channel refreshes its route without invalidating healthy channels or reusing play tokens");
                check(handler.Logins==1,"stream recovery never reauthenticates or uses saved account passwords");
                await CheckDeviceKeyRefresh(client,handler,cameras[0],cameras[2],check);
            }
            await CheckPlaybackAuthorization(check);
        }
        static async Task CheckPlaybackAuthorization(Action<bool,string> check) {
            foreach(bool expired in new[]{false,true}){
                var handler=new Handler{TokenStatus=HttpStatusCode.Unauthorized,CatalogueStatus=expired?HttpStatusCode.Unauthorized:HttpStatusCode.OK};
                using(var client=new CloudClient("synthetic-authorization-only",handler)){
                    await client.Login("test@example.invalid","synthetic-password-only","","","","",CancellationToken.None);
                    int rejected=0;
                    client.SessionRejected+=delegate{Interlocked.Increment(ref rejected);};
                    var errors=await Task.WhenAll(ReadTokenDenial(client),ReadTokenDenial(client));
                    check(errors.All(error=>error!=null&&error.Code=="HTTP 401"&&error.Operation.EndsWith("/api/user/token/get",StringComparison.Ordinal)
                        &&!error.Diagnostic.Contains("synthetic-session")&&!error.Message.Contains("example.invalid")),
                        "401 diagnostics retain the failing request instead of the later session probe");
                    check(handler.AuthorizationChecks==1&&handler.Tokens==2&&handler.Logins==1,
                        "concurrent token denials share a single catalogue check without retrying login");
                    check(expired?rejected==2&&errors.All(error=>error.Message.Contains("Войдите")):rejected==0&&client.IsLoggedIn&&errors.All(error=>error.Message.Contains("приняло сессию")),
                        expired?"a catalogue 401 confirms the session was rejected":"a playback-only 401 keeps the accepted session");
                }
            }
            var forbidden=new Handler{TokenStatus=HttpStatusCode.Forbidden};
            using(var client=new CloudClient("synthetic-forbidden-only",forbidden)){
                await client.Login("test@example.invalid","synthetic-password-only","","","","",CancellationToken.None);
                var failure=await ReadTokenDenial(client);
                check(failure!=null&&failure.Code=="HTTP 403"&&forbidden.AuthorizationChecks==0&&client.IsLoggedIn,
                    "HTTP 403 reports a permission denial without invalidating the session");
            }
        }
        static async Task<CloudException> ReadTokenDenial(CloudClient client){
            try{await client.PlayTokens(1,CancellationToken.None);return null;}
            catch(CloudException error){return error;}
        }
        static async Task CheckDeviceKeyRefresh(CloudClient client,Handler handler,Camera camera,Camera second,Action<bool,string> check) {
            const string entered="synthetic-current-device-key";
            var oldStatus=new Dictionary<string,object>{{"isEncrypt",true},{"encryptPwd",StreamContext.VerificationHash("synthetic-old-device-key")}};
            var newStatus=new Dictionary<string,object>{{"isEncrypt",true},{"encryptPwd",StreamContext.VerificationHash(entered)}};
            camera.Status=oldStatus;
            second.Status=oldStatus;
            handler.FreshStatuses=new Dictionary<string,object>{{camera.Serial,newStatus},{second.Serial,oldStatus},{"OTHER-RECORDER",newStatus}};
            var checks=await client.ValidateDeviceKeysForSave(new[]{camera,second},entered,CancellationToken.None);
            check(checks[0].Issue==null&&Json.Text(checks[0].Status,"encryptPwd")==Json.Text(newStatus,"encryptPwd")&&handler.KeyRefreshes==1&&handler.RefreshIsReadOnly,
                "a single authenticated metadata refresh revalidates the common code without submitting it");
            check(checks[1].Issue!=null&&checks[1].Issue.Reason=="mismatch-after-refresh","a recorder can reject the common code independently of the recorder that accepted it");
            check(ReferenceEquals(camera.Status,oldStatus),"verification leaves the previous metadata in place until the caller applies a successful save");
            await client.ValidateDeviceKeysForSave(new[]{camera,second},"synthetic-old-device-key",CancellationToken.None);
            check(handler.KeyRefreshes==1,"local verifier match makes no extra cloud request");
            await ExpectKeyRejection(client,camera,"synthetic-wrong-device-key","mismatch-after-refresh",check);
            handler.FreshStatuses[camera.Serial]=new Dictionary<string,object>{{"isEncrypt",true}};
            await ExpectKeyRejection(client,camera,entered,"no-fresh-verifier",check);
            handler.FreshStatuses.Remove(camera.Serial);
            await ExpectKeyRejection(client,camera,entered,"no-fresh-status",check);
            check(handler.Logins==1&&handler.Tokens==4&&handler.FallbackA==0&&handler.FallbackB==1,
                "revalidating a key does not reauthenticate, request play tokens, or reload channels");
        }
        static async Task ExpectKeyRejection(CloudClient client,Camera camera,string key,string reason,Action<bool,string> check) {
            var error=(await client.ValidateDeviceKeysForSave(new[]{camera},key,CancellationToken.None)).Single().Issue;
            check(error!=null&&error.Reason==reason&&!error.Message.Contains(key),"device key rejection has a safe diagnostic: "+reason);
        }
        sealed class Handler:HttpMessageHandler {
            internal int Logins,FallbackA,FallbackB,SystemCalls,RouteA,RouteB,Tokens,KeyRefreshes,AuthorizationChecks;
            internal HttpStatusCode TokenStatus=HttpStatusCode.OK,CatalogueStatus=HttpStatusCode.OK;
            internal bool RefreshIsReadOnly;
            internal Dictionary<string,object> FreshStatuses;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){
                string path=request.RequestUri.AbsolutePath,json;
                if(path.EndsWith("login/v2")){Interlocked.Increment(ref Logins);json="{\"meta\":{\"code\":200},\"loginSession\":{\"sessionId\":\"synthetic-session\"},\"loginUser\":{\"userId\":\"synthetic-user\"}}";}
                else if(path.EndsWith("devices/pagelist")&&request.Headers.CacheControl!=null){
                    if(FreshStatuses==null){
                        Interlocked.Increment(ref AuthorizationChecks);
                        await Task.Delay(40,token);
                        return new HttpResponseMessage(CatalogueStatus){Content=new StringContent("{\"meta\":{\"code\":200}}")};
                    }
                    KeyRefreshes++;
                    RefreshIsReadOnly=request.Method==HttpMethod.Get&&request.Content==null
                        &&request.Headers.CacheControl.NoCache&&request.Headers.CacheControl.NoStore
                        &&request.Headers.GetValues("sessionId").Single()=="synthetic-session"
                        &&request.RequestUri.Query=="?groupId=-1&limit=100&offset=0&filter=STATUS%2CCONNECTION"
                        &&!request.Headers.ToString().Contains("synthetic-current-device-key");
                    json=Json.Serializer.Serialize(new{meta=new{code=200},deviceInfos=new[]{new{deviceSerial="TESTA"}},statusInfos=FreshStatuses});
                }
                else if(path.EndsWith("devices/pagelist"))json="{\"meta\":{\"code\":200},\"deviceInfos\":[{\"deviceSerial\":\"TESTA\",\"name\":\"A\",\"casIp\":\"cas.example.invalid\",\"casPort\":8666},{\"deviceSerial\":\"TESTB\",\"name\":\"B\",\"casIp\":\"cas.example.invalid\",\"casPort\":8666}],\"cameraInfos\":[{\"deviceSerial\":\"TESTA\",\"channelNo\":10},{\"deviceSerial\":\"TESTA\",\"channelNo\":2}]}";
                else if(path.EndsWith("cameras/info")){bool a=request.RequestUri.Query.Contains("TESTA");if(a)FallbackA++;else FallbackB++;json="{\"meta\":{\"code\":200},\"cameraInfos\":[{\"deviceSerial\":\"TESTB\",\"channelNo\":9}]}";}
                else if(path.EndsWith("system/info")){Interlocked.Increment(ref SystemCalls);await Task.Delay(80,token);json="{\"meta\":{\"code\":200},\"systemConfigInfo\":{\"stun1Addr\":\"stun.example.invalid\",\"stun1Port\":6001}}";}
                else if(path.Contains("/streaming/vtm/")){if(path.Contains("TESTA"))Interlocked.Increment(ref RouteA);else Interlocked.Increment(ref RouteB);json="{\"meta\":{\"code\":200},\"streamServerConfig\":{\"domain\":\"vtm.example.invalid\",\"port\":8555}}";}
                else if(path.EndsWith("token/get")){
                    Interlocked.Increment(ref Tokens);
                    if(TokenStatus!=HttpStatusCode.OK)return new HttpResponseMessage(TokenStatus){Content=new StringContent("synthetic-private-body@example.invalid")};
                    json=Json.Serializer.Serialize(new{resultCode="0",tokenArray=Enumerable.Repeat("synthetic-play-token",10).ToArray()});
                }
                else throw new InvalidOperationException("Unexpected test endpoint");
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(json)};
            }
        }
    }
}
