using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VisionDesk {
    // Opt-in, loopback-only decoded video. No camera passwords or cloud tokens
    // appear in the URL. Slow readers never queue frames or stall the decoder.
    internal sealed class LocalFrameServer : IDisposable {
        readonly TcpListener listener=new TcpListener(IPAddress.Loopback,0);
        readonly SemaphoreSlim clients=new SemaphoreSlim(4,4);
        readonly object gate=new object();
        readonly string path="/"+Guid.NewGuid().ToString("N");
        readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        byte[] jpeg;
        long sequence;
        int width,height;
        DateTime timestamp;
        bool disposed;
        internal string Url {get;private set;}
        internal LocalFrameServer() {
            listener.Start(4);int port=((IPEndPoint)listener.LocalEndpoint).Port;
            Url="http://127.0.0.1:"+port+path+"/stream.mjpg";
            Task.Run((Func<Task>)Accept);
        }
        internal void Publish(byte[] frame,int w,int h) {
            if(frame==null||frame.Length<4||frame.Length>32*1024*1024)throw new InvalidDataException("Неверный JPEG кадр.");
            lock(gate){if(disposed)return;jpeg=frame;width=w;height=h;timestamp=DateTime.UtcNow;sequence++;}
        }
        async Task Accept() {
            try{while(!lifetime.IsCancellationRequested){var client=await listener.AcceptTcpClientAsync().ConfigureAwait(false);if(!clients.Wait(0)){client.Close();continue;}ServeInBackground(client);}}
            catch(ObjectDisposedException){}catch(SocketException){}
        }
        void ServeInBackground(TcpClient client){Task.Run(()=>Serve(client));}
        void Serve(TcpClient client) {
            try{using(client)using(var stream=client.GetStream()) {
                client.NoDelay=true;stream.ReadTimeout=3000;stream.WriteTimeout=2000;
                var headers=new StringBuilder();int previous=0;
                while(headers.Length<8192){int c=stream.ReadByte();if(c<0)return;headers.Append((char)c);if(previous=='\r'&&c=='\n'&&headers.ToString().EndsWith("\r\n\r\n",StringComparison.Ordinal))break;previous=c;}
                string[] lines=headers.ToString().Split(new[]{"\r\n"},StringSplitOptions.None);
                string[] request=lines[0].Split(' ');string host="";foreach(string line in lines)if(line.StartsWith("Host:",StringComparison.OrdinalIgnoreCase))host=line.Substring(5).Trim();
                var uri=new Uri(Url);
                if(request.Length!=3||request[0]!="GET"||(host!=uri.Authority&&host!="localhost:"+uri.Port)){Reply(stream,400,"text/plain",Encoding.ASCII.GetBytes("Invalid request"));return;}
                if(request[1]==path+"/status.json") {
                    byte[] data;lock(gate)data=Encoding.UTF8.GetBytes(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new {width=width,height=height,sequence=sequence,utc=timestamp==default(DateTime)?null:timestamp.ToString("o"),fpsLimit=5,format="MJPEG",source="decoded-camera",active=!disposed}));
                    Reply(stream,200,"application/json",data);return;
                }
                if(request[1]==path+"/frame.jpg") {
                    byte[] data;lock(gate)data=jpeg;
                    if(data==null)Reply(stream,503,"text/plain",Encoding.ASCII.GetBytes("Waiting for frame"));else Reply(stream,200,"image/jpeg",data);return;
                }
                if(request[1]!=path+"/stream.mjpg"){Reply(stream,404,"text/plain",new byte[0]);return;}
                Write(stream,"HTTP/1.1 200 OK\r\nContent-Type: multipart/x-mixed-replace; boundary=visionframe\r\nCache-Control: no-store\r\nConnection: close\r\nX-Content-Type-Options: nosniff\r\n\r\n");
                long sent=-1;
                while(!lifetime.IsCancellationRequested) {
                    byte[] data;long current;DateTime time;
                    lock(gate){data=jpeg;current=sequence;time=timestamp;}
                    if(data!=null&&current!=sent) {
                        Write(stream,"--visionframe\r\nContent-Type: image/jpeg\r\nContent-Length: "+data.Length+"\r\nX-Sequence: "+current+"\r\nX-Timestamp: "+time.ToString("o")+"\r\n\r\n");
                        stream.Write(data,0,data.Length);Write(stream,"\r\n");sent=current;
                    }
                    if(lifetime.Token.WaitHandle.WaitOne(40))break;
                }
            }}catch(IOException){}catch(SocketException){}catch(ObjectDisposedException){}
            finally{clients.Release();}
        }
        static void Write(Stream stream,string value){byte[] data=Encoding.ASCII.GetBytes(value);stream.Write(data,0,data.Length);}
        static void Reply(Stream stream,int code,string type,byte[] body){Write(stream,"HTTP/1.1 "+code+(code==200?" OK":" Error")+"\r\nContent-Type: "+type+"\r\nContent-Length: "+body.Length+"\r\nCache-Control: no-store\r\nConnection: close\r\nX-Content-Type-Options: nosniff\r\n\r\n");stream.Write(body,0,body.Length);}
        public void Dispose(){lock(gate){if(disposed)return;disposed=true;jpeg=null;}lifetime.Cancel();listener.Stop();}
    }
}
