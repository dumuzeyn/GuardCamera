using System;
using System.IO;
using System.Runtime.InteropServices;

namespace VisionDesk {
    // Keep the bytes delivered by NetStream, including their original container timestamps.
    internal sealed class ArchivePacketWriter : IDisposable {
        readonly object gate=new object();
        readonly FileStream stream;
        byte[] buffer=new byte[65536];
        long length;
        bool closed;
        IOException failure;

        internal ArchivePacketWriter(string path){stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read);}

        internal bool Append(IntPtr data,int bytes){
            if(data==IntPtr.Zero||bytes<=0||bytes>4*1024*1024)throw new IOException("Некорректный архивный пакет.");
            lock(gate){
                if(closed)return false;
                if(failure!=null)throw failure;
                try{
                    if(buffer.Length<bytes)buffer=new byte[bytes];
                    Marshal.Copy(data,buffer,0,bytes);
                    stream.Write(buffer,0,bytes);
                    bool first=length==0;
                    length+=bytes;
                    return first;
                }catch(IOException error){failure=error;throw;}
            }
        }

        internal void Finish(){
            lock(gate){
                if(failure!=null)throw failure;
                if(length==0)throw new IOException("SDK не вернул архивные пакеты.");
                stream.Flush(true);
            }
            Dispose();
        }

        public void Dispose(){
            lock(gate){
                if(closed)return;
                closed=true;
                try{stream.Dispose();}finally{Array.Clear(buffer,0,buffer.Length);}
            }
        }
    }
}
