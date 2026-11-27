using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace VisionDesk {
    internal sealed class FramePublisher : IDisposable {
        readonly LocalFrameServer server=new LocalFrameServer();
        long nextFrame;
        int busy;
        int failureReported;
        volatile bool disposed;
        internal string Url {get{return server.Url;}}
        internal Action<string> Failed;
        void Fail(string message){if(Interlocked.Exchange(ref failureReported,1)==0){var handler=Failed;if(handler!=null)handler(message);}}
        internal void Offer(IntPtr data,int size,int width,int height,int type) {
            if(disposed||Stopwatch.GetTimestamp()<Interlocked.Read(ref nextFrame))return;
            int expected=FrameConverter.RequiredBytes(width,height,type);
            if(expected==0){Fail("Неподдерживаемый формат кадра для ИИ: "+type+".");return;}
            if(data==IntPtr.Zero||size<expected||Interlocked.CompareExchange(ref busy,1,0)!=0)return;
            try {
                var copy=new byte[expected];Marshal.Copy(data,copy,0,copy.Length);
                Interlocked.Exchange(ref nextFrame,Stopwatch.GetTimestamp()+Stopwatch.Frequency/5);
                Task.Run(delegate{try{if(!disposed)server.Publish(FrameConverter.Jpeg(copy,width,height,type),width,height);}catch(ArgumentException){Fail("Не удалось преобразовать кадр для ИИ.");}catch(System.IO.IOException){Fail("Не удалось сформировать JPEG кадр.");}catch(ExternalException){Fail("Не удалось закодировать кадр для ИИ.");}finally{Array.Clear(copy,0,copy.Length);Interlocked.Exchange(ref busy,0);}});
            }catch{Interlocked.Exchange(ref busy,0);}
        }
        public void Dispose(){disposed=true;server.Dispose();}
    }
}
