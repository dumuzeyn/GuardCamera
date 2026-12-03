using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;

namespace VisionDesk {
    internal static class LocalControlTests {
        internal static void Run(Action<bool,string> check){
            string suffix="-test-"+Guid.NewGuid().ToString("N");
            string pipeName;
            using(var identity=WindowsIdentity.GetCurrent())
            using(var process=Process.GetCurrentProcess())
                pipeName=LocalControl.PipeName(identity.User,process.SessionId)+suffix;
            int dispatched=0;
            using(var server=new LocalControl(request=>{
                dispatched++;
                return Task.FromResult<object>(new{ok=true,action=Json.Text(request,"action")});
            },suffix)){
                var serving=server.Listen();
                var valid=Send(pipeName,Encoding.UTF8.GetBytes("{\"action\":\"status\"}"),null);
                check(Json.Text(valid,"action")=="status"&&dispatched==1,"local control delivers a framed command to the app");
                var invalid=Send(pipeName,new byte[0],4097);
                check(Json.Text(invalid,"error")=="invalid_request"&&dispatched==1,"oversized local requests do not reach the player");
                valid=Send(pipeName,Encoding.UTF8.GetBytes("{\"action\":\"stop\"}"),null);
                check(Json.Text(valid,"action")=="stop"&&dispatched==2,"the local channel accepts a new command after a bad request");
                server.Dispose();
                check(serving.Wait(3000),"closing the app stops the local command listener");
            }
        }
        static object Send(string name,byte[] body,int? declaredLength){
            using(var pipe=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.None,TokenImpersonationLevel.Identification))
            using(var reader=new BinaryReader(pipe,Encoding.UTF8,true))
            using(var writer=new BinaryWriter(pipe,Encoding.UTF8,true)){
                pipe.Connect(3000);
                writer.Write(declaredLength??body.Length);
                writer.Write(body);
                writer.Flush();
                return Json.Serializer.DeserializeObject(Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadInt32())));
            }
        }
    }
}
