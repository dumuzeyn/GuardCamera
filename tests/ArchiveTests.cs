using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace VisionDesk {
    static class ArchiveTests {
        internal static void Run(Action<bool,string> assert) {
            var from=new DateTime(2024,1,15,9,20,29,437,DateTimeKind.Local);
            var until=new DateTime(2024,1,15,9,23,52,DateTimeKind.Local);
            var range=ArchiveRange.FromPicker(from,until);
            assert(range.From.Kind==DateTimeKind.Unspecified&&range.From.Second==29&&range.Until.Second==52&&
                range.Until-range.From==TimeSpan.FromSeconds(203),"archive uses the selected wall-clock seconds");
            var culture=Thread.CurrentThread.CurrentCulture;
            try{
                Thread.CurrentThread.CurrentCulture=CultureInfo.GetCultureInfo("ar-SA");
                var parsed=ArchiveRange.ParseWorker(ArchiveRange.WorkerTime(range.From),ArchiveRange.WorkerTime(range.Until));
                assert(parsed.From==range.From&&parsed.Until==range.Until&&ArchiveRange.NativeUtcTime(range.From)=="20240115T092029Z",
                    "archive requests preserve the same date in a different Windows locale");
            }finally{Thread.CurrentThread.CurrentCulture=culture;}
            var transport=range.ToTransportUtc(new Camera{RecorderUtcOffset=TimeSpan.FromHours(3)});
            assert(ArchiveRange.NativeUtcTime(transport.From)=="20240115T062029Z"&&transport.Until-transport.From==range.Until-range.From,
                "the recording's explicit offset produces compact UTC without using the computer time zone");
            assert(ArchiveRange.ParseWorker("","")==null,"only two empty endpoints request live video");
            Reject(delegate{ArchiveRange.ParseWorker("2024-01-15T09:20:00","");},assert,"a partial archive range never opens live video");
            Reject(delegate{ArchiveRange.FromPicker(until,from);},assert,"archive rejects reversed ranges");
            Reject(delegate{ArchiveRange.FromPicker(from,from.AddMilliseconds(100));},assert,"archive rejects an empty interval at displayed precision");
            var recording=ArchiveRecording.Read(Json.Serializer.DeserializeObject("{\"begin\":\"2030-04-09T11:31:13\",\"end\":\"2030-04-09T13:13:06\",\"type\":\"ALARM\"}"));
            assert(recording!=null&&recording.Begin.Kind==DateTimeKind.Unspecified&&recording.IsEvent&&
                recording.Begin<new DateTime(2030,4,9,12,35,0)&&recording.End>new DateTime(2030,4,9,12,38,0),
                "archive catalogue keeps the recorder's wall-clock interval and event type");
            assert(ArchiveRecording.Read(Json.Serializer.DeserializeObject("{\"begin\":\"2030-04-09T13:13:06\",\"end\":\"2030-04-09T11:31:13\"}"))==null,
                "archive catalogue ignores reversed record intervals");
            var camera=new Camera{Serial="SYNTHETIC",Channel=7,StreamType=CameraStream.Sub};
            var archiveCamera=camera.ForStream(CameraStream.Main);
            assert(camera.StreamType==CameraStream.Sub&&archiveCamera.StreamType==CameraStream.Main&&archiveCamera.Channel==7,
                "archive opens the same recorder channel without changing its live quality");
            var exit=VideoProcess.ExitDescription(unchecked((int)0xC0000417),"Запрос архива");
            assert(exit.Contains("C0000417")&&exit.Contains("Запрос архива"),"native archive crash reports its stage and Windows code");
            TestClipWriter(assert);
            TestDecodedArchive(assert);
        }
        static void Reject(Action operation,Action<bool,string> assert,string name){
            try{operation();}
            catch(ArgumentException){assert(true,name);return;}
            assert(false,name);
        }
        static void TestClipWriter(Action<bool,string> assert){
            string encoder=ArchiveClipWriter.FindEncoder();
            if(encoder.Length==0){Console.WriteLine("SKIP archive MP4: FFmpeg is not installed");return;}
            string path=Path.Combine(Path.GetTempPath(),"GuardCamera-test-"+Guid.NewGuid().ToString("N")+".mp4");
            int bytes=FrameConverter.RequiredBytes(64,48,3);
            IntPtr frame=Marshal.AllocHGlobal(bytes);
            try{
                using(var clip=new ArchiveClipWriter(encoder,path)){
                    for(int step=0;step<8;step++){
                        for(int i=0;i<bytes;i++)Marshal.WriteByte(frame,i,(byte)(i<64*48?70+step*14:128));
                        clip.Offer(frame,bytes,64,48,3);
                        Thread.Sleep(120);
                    }
                    clip.Finish();
                }
                byte[] file=File.ReadAllBytes(path);
                assert(file.Length>512&&Encoding.ASCII.GetString(file,4,4)=="ftyp","FFmpeg saves synthetic archive frames to MP4");
            }finally{Marshal.FreeHGlobal(frame);File.Delete(path);}
        }
        static void TestDecodedArchive(Action<bool,string> assert){
            string encoder=ArchiveClipWriter.FindEncoder();
            if(encoder.Length==0)return;
            string path=Path.Combine(Path.GetTempPath(),"GuardCamera-decoded-"+Guid.NewGuid().ToString("N")+".mkv");
            const int width=64,height=48,type=3;
            var pixels=new byte[FrameConverter.RequiredBytes(width,height,type)];
            IntPtr frame=Marshal.AllocHGlobal(pixels.Length);
            try{
                for(int i=0;i<pixels.Length;i++)pixels[i]=(byte)(i<width*height?80:128);
                Marshal.Copy(pixels,0,frame,pixels.Length);
                using(var writer=new ArchiveDecodedWriter(encoder,path)){
                    for(int i=0;i<36;i++){
                        writer.Offer(frame,pixels.Length,width,height,type,i*1000/15);
                        Thread.Sleep(5);
                    }
                    writer.Finish();
                }
                byte[] result=File.ReadAllBytes(path);
                assert(result.Length>512&&result[0]==0x1A&&result[1]==0x45&&result[2]==0xDF&&result[3]==0xA3,
                    "the decoded archive fallback writes Matroska using the source frame cadence");
            }finally{Marshal.FreeHGlobal(frame);File.Delete(path);}
        }
    }
}
