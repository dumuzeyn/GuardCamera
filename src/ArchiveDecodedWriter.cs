using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace VisionDesk {
    // Fallback for devices whose SDK recorder cannot export encoded video.
    // Every decoded frame is queued once, with its original SDK timestamp.
    internal sealed class ArchiveDecodedWriter : IDisposable {
        sealed class Frame {internal byte[] Bytes;internal int Timestamp;}
        readonly BlockingCollection<Frame> queue=new BlockingCollection<Frame>(24);
        readonly ConcurrentBag<byte[]> buffers=new ConcurrentBag<byte[]>();
        readonly object gate=new object();
        readonly string encoder,path;
        Task writer;
        Process process;
        IOException error;
        int width,height,type;
        bool closed,disposed;

        internal ArchiveDecodedWriter(string encoder,string path){
            if(!Path.IsPathRooted(encoder)||!File.Exists(encoder)||!String.Equals(Path.GetFileName(encoder),"ffmpeg.exe",StringComparison.OrdinalIgnoreCase))
                throw new FileNotFoundException("Для сохранения декодированного архива нужен FFmpeg.");
            this.encoder=encoder;this.path=path;
        }

        internal void Offer(IntPtr data,int size,int columns,int rows,int pixelType,int stamp){
            int bytes=FrameConverter.RequiredBytes(columns,rows,pixelType);
            lock(gate){
                if(closed||error!=null)return;
                if(data==IntPtr.Zero||bytes==0||size<bytes){error=new IOException("Неподдерживаемый архивный кадр.");return;}
                if(writer==null){width=columns;height=rows;type=pixelType;writer=Task.Run((Action)Write);}
                if(columns!=width||rows!=height||pixelType!=type){error=new IOException("Формат архивного видео изменился.");return;}
                byte[] copy;
                if(!buffers.TryTake(out copy))copy=new byte[bytes];
                Marshal.Copy(data,copy,0,bytes);
                if(!queue.TryAdd(new Frame{Bytes=copy,Timestamp=stamp})){
                    buffers.Add(copy);
                    error=new IOException("FFmpeg не успевает сохранять архив без пропусков.");
                }
            }
        }

        void Write(){
            var sample=new List<Frame>();
            foreach(var frame in queue.GetConsumingEnumerable()){
                if(process==null){
                    sample.Add(frame);
                    if(sample.Count<30)continue;
                    Open(sample);
                    foreach(var start in sample)WriteFrame(start);
                    sample.Clear();
                }else WriteFrame(frame);
            }
            if(process==null)throw new IOException("Недостаточно кадров для определения частоты архива.");
            process.StandardInput.Close();
            if(!process.WaitForExit(10000)||process.ExitCode!=0)throw new IOException("FFmpeg не смог завершить архив.");
        }

        void Open(List<Frame> sample){
            var elapsed=unchecked((uint)(sample[sample.Count-1].Timestamp-sample[0].Timestamp));
            if(elapsed==0)throw new IOException("SDK не вернул метки времени кадров.");
            double measured=(sample.Count-1)*1000.0/elapsed;
            int rate=Enumerable.Range(1,60).OrderBy(value=>Math.Abs(value-measured)).First();
            if(Math.Abs(rate-measured)>1)throw new IOException("Не удалось определить частоту архивных кадров.");
            string pixel=type==3?"yuv420p":type==1?"uyvy422":"bgra";
            string dimensions=width.ToString(CultureInfo.InvariantCulture)+"x"+height.ToString(CultureInfo.InvariantCulture);
            var info=new ProcessStartInfo(encoder,"-nostdin -loglevel error -n -f rawvideo -pix_fmt "+pixel+" -s "+dimensions+
                " -framerate "+rate.ToString(CultureInfo.InvariantCulture)+" -i pipe:0 -an "+(type==7?"-vf vflip ":"")+
                "-c:v libx264 -preset ultrafast -crf 16 -g "+rate.ToString(CultureInfo.InvariantCulture)+" -threads 4 -f matroska \""+path+"\""){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true
            };
            lock(gate){
                if(disposed)throw new ObjectDisposedException("ArchiveDecodedWriter");
                if(error!=null)throw error;
                process=Process.Start(info);
                process.ErrorDataReceived+=delegate{};
                process.BeginErrorReadLine();
            }
        }

        void WriteFrame(Frame frame){
            var input=process.StandardInput.BaseStream;
            var bytes=frame.Bytes;
            if(type==3){
                int area=width*height,chroma=area/4;
                input.Write(bytes,0,area);
                input.Write(bytes,area+chroma,chroma);
                input.Write(bytes,area,chroma);
            }else input.Write(bytes,0,bytes.Length);
            buffers.Add(bytes);
        }

        internal void Finish(){
            Task pending;
            lock(gate){
                if(error!=null)throw error;
                closed=true;queue.CompleteAdding();pending=writer;
            }
            try{
                if(pending==null||!pending.Wait(12000)||!File.Exists(path)||new FileInfo(path).Length==0)
                    throw new IOException("Декодированный архив не завершён.");
            }catch(AggregateException failure){throw new IOException("Не удалось записать декодированный архив.",failure.InnerException);}
        }

        public void Dispose(){
            lock(gate){
                if(disposed)return;
                closed=true;disposed=true;queue.CompleteAdding();
                if(process!=null){
                    try{if(!process.HasExited)process.Kill();}catch(InvalidOperationException){}
                    process.Dispose();
                }
            }
        }
    }
}
