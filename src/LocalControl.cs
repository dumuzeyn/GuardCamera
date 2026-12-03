using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VisionDesk {
    internal sealed class LocalControl : IDisposable {
        const int MaxBytes=4096;
        static readonly Encoding Utf8=new UTF8Encoding(false,true);
        readonly object gate=new object();
        readonly string pipeName;
        readonly PipeSecurity security=new PipeSecurity();
        readonly Func<IDictionary<string,object>,Task<object>> command;
        NamedPipeServerStream active;
        bool disposed;

        internal static string PipeName(SecurityIdentifier sid,int session){
            return "GuardCamera-control-v1-"+sid.Value+"-"+session;
        }

        internal LocalControl(Func<IDictionary<string,object>,Task<object>> command,string nameSuffix=""){
            using(var identity=WindowsIdentity.GetCurrent())
            using(var process=Process.GetCurrentProcess()){
                pipeName=PipeName(identity.User,process.SessionId)+nameSuffix;
                security.SetAccessRuleProtection(true,false);
                security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
                    PipeAccessRights.FullControl,AccessControlType.Deny));
                security.AddAccessRule(new PipeAccessRule(identity.User,PipeAccessRights.FullControl,AccessControlType.Allow));
            }
            this.command=command;
        }

        internal Task Listen(){
            var first=OpenPipe();
            return Serve(first);
        }

        NamedPipeServerStream OpenPipe(){
            lock(gate){
                if(disposed)return null;
                active=new NamedPipeServerStream(pipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous,MaxBytes,MaxBytes,security);
                return active;
            }
        }

        async Task Serve(NamedPipeServerStream pipe){
            while(pipe!=null){
                var client=pipe;
                using(client){
                    try{
                        await client.WaitForConnectionAsync().ConfigureAwait(false);
                        using(var timeout=new Timer(delegate{client.Dispose();},null,5000,Timeout.Infinite))
                        using(var reader=new BinaryReader(client,Utf8,true))
                        using(var writer=new BinaryWriter(client,Utf8,true)){
                            var request=ReadRequest(reader);
                            object result=new{ok=false,error="invalid_request"};
                            if(request!=null){
                                var response=command(request);
                                if(await Task.WhenAny(response,Task.Delay(4000)).ConfigureAwait(false)==response)
                                    result=await response.ConfigureAwait(false);
                                else result=new{ok=false,error="timeout"};
                            }
                            var bytes=Utf8.GetBytes(Json.Serializer.Serialize(result));
                            writer.Write(bytes.Length);
                            writer.Write(bytes);
                            writer.Flush();
                        }
                    }catch(IOException){}
                    catch(ObjectDisposedException){}
                    catch(OperationCanceledException){}
                }
                pipe=OpenPipe();
            }
        }

        static IDictionary<string,object> ReadRequest(BinaryReader reader){
            int length=reader.ReadInt32();
            if(length<2||length>MaxBytes)return null;
            byte[] bytes=reader.ReadBytes(length);
            if(bytes.Length!=length)return null;
            try{return Json.Serializer.DeserializeObject(Utf8.GetString(bytes)) as IDictionary<string,object>;}
            catch(ArgumentException){return null;}
            catch(InvalidOperationException){return null;}
        }

        public void Dispose(){
            lock(gate){
                disposed=true;
                if(active!=null){active.Dispose();active=null;}
            }
        }
    }
}
