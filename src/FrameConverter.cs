using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace VisionDesk {
    internal static class FrameConverter {
        static readonly ImageCodecInfo jpegCodec=Array.Find(ImageCodecInfo.GetImageEncoders(),codec=>codec.MimeType=="image/jpeg");
        // Pinned display-callback types: UYVY=1, YV12=3, RGB32 DIB=7.
        internal static int RequiredBytes(int width,int height,int type) {
            if(width<1||height<1||width>8192||height>8192||(long)width*height>16777216)return 0;
            if(type==3)return (width%2==0&&height%2==0)?width*height*3/2:0;
            if(type==1)return width%2==0?width*height*2:0;
            return type==7?width*height*4:0;
        }
        static byte Clip(int value){return (byte)Math.Max(0,Math.Min(255,value));}
        static void Yuv(byte[] output,int at,int y,int u,int v) {
            int c=Math.Max(0,y-16),d=u-128,e=v-128;
            output[at]=Clip((298*c+516*d+128)>>8);
            output[at+1]=Clip((298*c-100*d-208*e+128)>>8);
            output[at+2]=Clip((298*c+409*e+128)>>8);
        }
        internal static byte[] Bgr(byte[] input,int width,int height,int type) {
            int required=RequiredBytes(width,height,type);
            if(required==0||input==null||input.Length<required)throw new InvalidDataException("Неподдерживаемый формат кадра.");
            var output=new byte[width*height*3];int plane=width*height;
            for(int y=0;y<height;y++)for(int x=0;x<width;x++) {
                int at=(y*width+x)*3;
                if(type==3){int uv=(y/2)*(width/2)+x/2;Yuv(output,at,input[y*width+x],input[plane+plane/4+uv],input[plane+uv]);}
                else if(type==1){int pair=(y*width+(x&~1))*2;Yuv(output,at,input[pair+(x%2==0?1:3)],input[pair],input[pair+2]);}
                else {int pixel=((height-1-y)*width+x)*4;output[at]=input[pixel];output[at+1]=input[pixel+1];output[at+2]=input[pixel+2];}
            }
            return output;
        }
        internal static byte[] Jpeg(byte[] input,int width,int height,int type) {
            byte[] bgr=Bgr(input,width,height,type);
            using(var bitmap=new Bitmap(width,height,PixelFormat.Format24bppRgb)) {
                var bits=bitmap.LockBits(new Rectangle(0,0,width,height),ImageLockMode.WriteOnly,bitmap.PixelFormat);
                try{for(int row=0;row<height;row++)Marshal.Copy(bgr,row*width*3,IntPtr.Add(bits.Scan0,row*bits.Stride),width*3);}
                finally{bitmap.UnlockBits(bits);}
                using(var output=new MemoryStream())using(var parameters=new EncoderParameters(1)){parameters.Param[0]=new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,90L);bitmap.Save(output,jpegCodec,parameters);return output.ToArray();}
            }
        }
    }
}
