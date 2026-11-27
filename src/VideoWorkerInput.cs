using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace VisionDesk {
    // Token replies must be readable even while native Start blocks waiting for
    // its synchronous token callback. Ordinary video commands remain serialized.
    internal sealed class VideoWorkerInput : IDisposable {
        internal readonly BlockingCollection<object> Commands=new BlockingCollection<object>();
        readonly object gate=new object();
        readonly Action<object> send;
        TaskCompletionSource<string[]> pending;
        int nextId,pendingId;
        bool closed;
        internal VideoWorkerInput(TextReader reader,Action<object> send) {
            this.send=send;
            Task.Run(delegate {
                try {
                    string line;
                    while((line=reader.ReadLine())!=null) {
                        if(line.Length>32768)break;
                        object request;
                        try{request=new JavaScriptSerializer().DeserializeObject(line);}catch{break;}
                        if(Json.Text(request,"op")=="tokens") {
                            lock(gate) {
                                if(pending!=null&&Json.Int(request,"tokenRequestId")==pendingId) {
                                    var list=Json.List(Json.Get(request,"tokens"));
                                    var values=new string[list.Count];for(int i=0;i<values.Length;i++)values[i]=Convert.ToString(list[i]);
                                    if(!pending.TrySetResult(values))Array.Clear(values,0,values.Length);
                                }
                            }
                        }else Commands.Add(request);
                    }
                }catch(IOException){}catch(ObjectDisposedException){}catch(InvalidOperationException){}
                finally{Dispose();Commands.CompleteAdding();}
            });
        }
        internal string[] RequestTokens(int count) {
            if(count<1||count>10)return null;
            TaskCompletionSource<string[]> reply;
            int id;
            bool delivered=false;
            lock(gate) {
                if(closed||pending!=null)return null;
                id=++nextId;pendingId=id;reply=pending=new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            try {
                send(new {kind="token-request",tokenRequestId=id,count=count});
                if(!reply.Task.Wait(6500))return null;
                string[] values=reply.Task.GetAwaiter().GetResult();delivered=true;return values;
            }catch(AggregateException){return null;}catch(OperationCanceledException){return null;}
            finally{lock(gate){if(!delivered){reply.TrySetCanceled();if(reply.Task.Status==TaskStatus.RanToCompletion){var abandoned=reply.Task.Result;Array.Clear(abandoned,0,abandoned.Length);}}pending=null;}}
        }
        public void Dispose() {lock(gate){if(closed)return;closed=true;if(pending!=null)pending.TrySetCanceled();}}
    }
}
