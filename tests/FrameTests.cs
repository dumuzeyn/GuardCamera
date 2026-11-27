using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VisionDesk {
    internal static class FrameTests {
        static string Line(Stream stream) {var text=new StringBuilder();int value;while((value=stream.ReadByte())>=0){if(value==10)break;if(value!=13)text.Append((char)value);if(text.Length>4096)throw new InvalidDataException();}return text.ToString();}
        static byte[] Part(Stream stream) {
            if(Line(stream)!="--visionframe")throw new InvalidDataException("Missing MJPEG boundary");
            int length=0;string line;while((line=Line(stream)).Length>0)if(line.StartsWith("Content-Length: ",StringComparison.Ordinal))length=Int32.Parse(line.Substring(16));
            if(length<1||length>32000000)throw new InvalidDataException();
            var data=new byte[length];int at=0;while(at<length){int read=stream.Read(data,at,length-at);if(read<1)throw new EndOfStreamException();at+=read;}Line(stream);return data;
        }
        internal static async Task Run(Action<bool,string> check) {
            Rectangle wide=VideoLayout.Bounds(new Size(800,600),new Size(1920,1080),false);
            check(wide==new Rectangle(0,75,800,450),"16:9 image fits a 4:3 panel without stretching or cropping");
            check(VideoLayout.Bounds(new Size(900,400),new Size(640,480),false)==new Rectangle(183,0,533,400),"4:3 camera keeps its actual aspect ratio in a wide viewport");
            check(VideoLayout.Bounds(new Size(800,600),new Size(640,360),true).Size==new Size(640,360),"100 percent mode retains pixels when the frame fits the viewport");
            check(VideoLayout.Bounds(new Size(800,600),new Size(1920,1080),true)==new Rectangle(0,75,800,450),"oversized frame stays fully visible without scrolling in 100 percent mode");
            check(VideoLayout.WindowBounds(new Rectangle(100,100,1280,860),new Size(920,300),new Size(1280,720),new Size(1060,760),new Rectangle(0,0,2560,1440))==new Rectangle(100,100,1640,1280),"window grows by the actual extra frame space plus existing controls");
            check(VideoLayout.WindowBounds(new Rectangle(-500,100,1280,860),new Size(920,300),new Size(1920,1080),new Size(1060,760),new Rectangle(-1920,0,1920,1080))==new Rectangle(-1920,0,1920,1080),"oversized window stays inside the current monitor including negative coordinates");
            check(VideoLayout.Bounds(Size.Empty,new Size(1920,1080),false)==Rectangle.Empty,"minimized viewport has no invalid render bounds");
            var cover=VideoLayout.CoverBounds(new Size(900,400),new Size(640,480));
            check(cover.Contains(new Rectangle(0,0,900,400))&&cover.Width*480==cover.Height*640&&cover.Y<0,"cover mode fills a wide viewport without bars or distortion and explicitly crops vertically");
            cover=VideoLayout.CoverBounds(new Size(400,600),new Size(1920,1080));
            check(cover.Contains(new Rectangle(0,0,400,600))&&cover.X<0,"cover mode also fills a portrait viewport by cropping the sides");
            var black=FrameConverter.Bgr(new byte[]{16,16,16,16,128,128},2,2,3);
            var white=FrameConverter.Bgr(new byte[]{235,235,235,235,128,128},2,2,3);
            check(black[0]==0&&black[1]==0&&white[0]==255&&white[2]==255,"YV12 studio black and white convert without a range shift");
            byte[] red=FrameConverter.Bgr(new byte[]{81,81,81,81,240,90},2,2,3);
            check(red[0]<3&&red[1]<3&&red[2]>250,"YV12 U and V planes preserve red instead of swapping colors");
            byte[] blue=FrameConverter.Bgr(new byte[]{240,41,110,41},2,1,1);
            check(blue[0]>250&&blue[1]<3&&blue[2]<3,"UYVY packed camera frames preserve blue");
            byte[] dib=FrameConverter.Bgr(new byte[]{255,0,0,0,255,0,0,0,0,0,255,0,0,0,255,0},2,2,7);
            check(dib[2]==255&&dib[6]==255,"bottom-up RGB32 DIB frames are exported right side up");
            check(FrameConverter.RequiredBytes(8192,8192,3)==0&&FrameConverter.RequiredBytes(3,2,3)==0&&FrameConverter.RequiredBytes(-1,1,7)==0,"unsupported frame shapes are bounded before unmanaged memory access");
            byte[] jpeg=FrameConverter.Jpeg(new byte[]{81,81,81,81,240,90},2,2,3);
            using(var memory=new MemoryStream(jpeg))using(var image=Image.FromStream(memory))check(image.Width==2&&image.Height==2,"JPEG preserves original frame resolution");
            using(var server=new LocalFrameServer())using(var http=new HttpClient(new HttpClientHandler{UseProxy=false}){Timeout=TimeSpan.FromSeconds(4)}) {
                check(new Uri(server.Url).Host=="127.0.0.1","frame server binds only to loopback");
                using(var missing=await http.GetAsync(server.Url.Replace("stream.mjpg","frame.jpg")))check(missing.StatusCode==HttpStatusCode.ServiceUnavailable,"empty stream returns waiting status instead of a fabricated frame");
                server.Publish(jpeg,2,2);
                byte[] frame=await http.GetByteArrayAsync(server.Url.Replace("stream.mjpg","frame.jpg"));
                check(Convert.ToBase64String(frame)==Convert.ToBase64String(jpeg),"single-frame endpoint returns actual published JPEG bytes");
                var metadata=Json.Serializer.DeserializeObject(await http.GetStringAsync(server.Url.Replace("stream.mjpg","status.json")));
                check(Json.Int(metadata,"width")==2&&Json.Int(metadata,"height")==2&&Json.Int(metadata,"sequence")==1,"stream status includes native resolution and frame sequence");
                using(var denied=await http.GetAsync(new Uri(new Uri(server.Url),"/stream.mjpg")))check(denied.StatusCode==HttpStatusCode.NotFound,"unguessable session path is required for frame access");
                using(var request=new HttpRequestMessage(HttpMethod.Get,server.Url)){request.Headers.Host="external.invalid";using(var denied=await http.SendAsync(request))check(denied.StatusCode==HttpStatusCode.BadRequest,"foreign Host headers cannot read loopback frames");}
                using(var response=await http.GetAsync(server.Url,HttpCompletionOption.ResponseHeadersRead))using(var stream=await response.Content.ReadAsStreamAsync()) {
                    var reading=Task.Run(()=>Part(stream));
                    check(await Task.WhenAny(reading,Task.Delay(3000))==reading,"MJPEG frame arrives without buffering the complete endless response");
                    using(var memory=new MemoryStream(await reading))using(var image=Image.FromStream(memory))check(image.Size==new Size(2,2),"standard multipart MJPEG carries a decodable full-resolution image");
                    server.Dispose();
                    var end=Task.Run(()=>stream.ReadByte());check(await Task.WhenAny(end,Task.Delay(3000))==end&&await end==-1,"stopping publisher closes an active stream");
                }
            }
        }
        internal static int ServeFixture() {
            const int width=1920,height=1080;int plane=width*height;
            var data=new byte[plane*3/2];for(int i=0;i<plane;i++)data[i]=81;for(int i=plane;i<plane+plane/4;i++)data[i]=240;for(int i=plane+plane/4;i<data.Length;i++)data[i]=90;
            IntPtr pointer=System.Runtime.InteropServices.Marshal.AllocHGlobal(data.Length);
            try{System.Runtime.InteropServices.Marshal.Copy(data,0,pointer,data.Length);using(var publisher=new FramePublisher())using(var timer=new Timer(delegate{publisher.Offer(pointer,data.Length,width,height,3);},null,0,200)) {
                Console.WriteLine(publisher.Url);Console.Out.Flush();Console.ReadLine();using(var stopped=new ManualResetEvent(false)){timer.Dispose(stopped);stopped.WaitOne(3000);}
            }}finally{System.Runtime.InteropServices.Marshal.FreeHGlobal(pointer);}return 0;
        }
        internal static int PreviewLayout() {
            System.Windows.Forms.Application.EnableVisualStyles();
            using(var form=new MainForm(true)) {
                var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
                var tabs=(System.Windows.Forms.TabControl)typeof(MainForm).GetField("tabs",flags).GetValue(form);tabs.SelectedIndex=2;
                typeof(MainForm).GetField("sourceSize",flags).SetValue(form,new Size(1920,1080));
                ((System.Windows.Forms.Label)typeof(MainForm).GetField("title",flags).GetValue(form)).Text="Тестовая камера";
                ((System.Windows.Forms.Label)typeof(MainForm).GetField("placeholder",flags).GetValue(form)).Text="Тест компоновки · без подключения к камерам";
                form.StartPosition=System.Windows.Forms.FormStartPosition.Manual;form.Location=new Point(-32000,-32000);form.ShowInTaskbar=false;form.Show();System.Windows.Forms.Application.DoEvents();form.PerformLayout();
                Directory.CreateDirectory("research");
                foreach(int width in new[]{1280,1060}) {
                    form.Size=new Size(width,860);form.PerformLayout();
                    using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));typeof(MainForm).GetMethod("LayoutVideo",flags).Invoke(form,null);form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save("research/layout-"+width+".png");}
                }
                form.Size=new Size(1060,860);
                tabs.SelectedIndex=0;
                ((System.Windows.Forms.TextBox)typeof(MainForm).GetField("account",flags).GetValue(form)).Text="synthetic-account@example.invalid";
                ((System.Windows.Forms.TextBox)typeof(MainForm).GetField("password",flags).GetValue(form)).Text="synthetic-password-only";
                ((System.Windows.Forms.CheckBox)typeof(MainForm).GetField("rememberAccount",flags).GetValue(form)).Checked=true;
                form.PerformLayout();System.Windows.Forms.Application.DoEvents();
                using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save("research/profile-layout.png");}
                ((CloudClient)typeof(MainForm).GetField("cloud",flags).GetValue(form)).Dispose();
            }
            Console.WriteLine("Rendered synthetic layout without loading account settings or device codes.");return 0;
        }
    }
}
