using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace VisionDesk {
    // An explicit local copy of decoded archive video. No listener or cloud upload.
    internal sealed class ArchiveClipWriter : IDisposable {
        readonly object gate=new object();
        readonly string encoder,path;
        Process process;
        Task pending;
        const int FramesPerSecond=10;
        long firstFrameAt=-1, queuedSlot=-1, writtenSlot=-1;
        byte[] previousFrame;
        bool finishing,disposed;
        internal ArchiveClipWriter(string encoder,string path){
            if(!Path.IsPathRooted(encoder)||!File.Exists(encoder)||!String.Equals(Path.GetFileName(encoder),"ffmpeg.exe",StringComparison.OrdinalIgnoreCase))
                throw new FileNotFoundException("Для сохранения MP4 нужен установленный FFmpeg.");
            this.encoder=encoder;
            this.path=Path.GetFullPath(path);
        }
        internal static string FindEncoder(){
            string paths=Environment.GetEnvironmentVariable("PATH")??"";
            foreach(string entry in paths.Split(Path.PathSeparator)){
                string folder=entry.Trim().Trim('"');
                if(folder.Length==0||!Path.IsPathRooted(folder))continue;
                string candidate=Path.Combine(folder,"ffmpeg.exe");
                if(File.Exists(candidate))return Path.GetFullPath(candidate);
            }
            return "";
        }
        void Open(){
            var info=new ProcessStartInfo(encoder,
                "-hide_banner -loglevel error -n -f image2pipe -framerate "+FramesPerSecond+" -vcodec mjpeg -i pipe:0 "
                +"-an -vf pad=ceil(iw/2)*2:ceil(ih/2)*2 -c:v libx264 -preset veryfast -pix_fmt yuv420p -movflags +faststart -f mp4 \""+path+"\""){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true
            };
            process=Process.Start(info);
            process.ErrorDataReceived+=delegate{};
            process.BeginErrorReadLine();
        }
        internal void Offer(IntPtr data,int size,int width,int height,int type){
            int required=FrameConverter.RequiredBytes(width,height,type);
            if(data==IntPtr.Zero||required==0||size<required)return;
            lock(gate){
                if(finishing||(pending!=null&&pending.Status!=TaskStatus.RanToCompletion))return;
                long now=Stopwatch.GetTimestamp();
                if(firstFrameAt<0)firstFrameAt=now;
                long slot=(now-firstFrameAt)*FramesPerSecond/Stopwatch.Frequency;
                if(slot<=queuedSlot)return;
                var copy=new byte[required];
                Marshal.Copy(data,copy,0,required);
                queuedSlot=slot;
                pending=Task.Run(delegate{
                    try{
                        Stream input;
                        lock(gate){
                            if(disposed)return;
                            if(process==null)Open();
                            input=process.StandardInput.BaseStream;
                        }
                        if(slot-writtenSlot>20*FramesPerSecond)throw new IOException("Архивные кадры перестали поступать.");
                        byte[] jpeg=FrameConverter.Jpeg(copy,width,height,type);
                        // Keep playback time when decoding or encoding skips a frame.
                        while(++writtenSlot<slot)input.Write(previousFrame,0,previousFrame.Length);
                        input.Write(jpeg,0,jpeg.Length);
                        if(previousFrame!=null)Array.Clear(previousFrame,0,previousFrame.Length);
                        previousFrame=jpeg;
                    }finally{Array.Clear(copy,0,copy.Length);}
                });
            }
        }
        internal void Finish(){
            Task last;
            lock(gate){finishing=true;last=pending;}
            if(last==null)throw new InvalidOperationException("Архив не отдал ни одного кадра для сохранения.");
            try{
                if(!last.Wait(8000))throw new TimeoutException("Не удалось завершить обработку кадров.");
                if(process==null||writtenSlot<0)throw new InvalidOperationException("Архив не отдал ни одного кадра для сохранения.");
                process.StandardInput.Close();
                if(!process.WaitForExit(12000)||process.ExitCode!=0||!File.Exists(path)||new FileInfo(path).Length==0)
                    throw new IOException("FFmpeg не смог завершить файл MP4.");
            }catch(AggregateException){
                throw new IOException("Не удалось передать архивные кадры в FFmpeg.");
            }
        }
        public void Dispose(){
            Process encoderProcess;
            lock(gate){finishing=true;disposed=true;encoderProcess=process;}
            if(encoderProcess!=null){
                try{if(!encoderProcess.HasExited)encoderProcess.Kill();}
                catch(InvalidOperationException){}
                catch(System.ComponentModel.Win32Exception){}
                encoderProcess.Dispose();
            }
        }
    }
}
