using System;

namespace VisionDesk {
    // Retries an explicitly started live view, never account authentication.
    // Backoff prevents offline channels from continuously hitting the cloud.
    internal sealed class LiveRecovery {
        int failures;
        bool alternateTried,adaptiveTried;
        internal int Attempt {get;private set;}
        internal int DelayMs {get;private set;}
        internal CameraStream Target {get;private set;}
        internal LiveRecovery(){Reset();}
        internal void Reset(){failures=0;alternateTried=adaptiveTried=false;Attempt=1;DelayMs=0;}
        internal void Healthy(TimeSpan duration){if(duration>=TimeSpan.FromSeconds(30)){failures=0;alternateTried=adaptiveTried=false;}}
        internal static bool Transient(uint code){return code==0||code==2002||code==2021||code==2022||code==2025||code==2027||code==2052||code==2054||code==2058||code==2059||code==2604||code==2606||code==2610;}
        internal bool Plan(uint code,CameraStream stream,int slot,bool adaptive){
            bool unsupported=VideoException.CanTryOther(code);
            if(!unsupported&&!Transient(code))return false;
            Target=stream;failures=Math.Min(failures+1,1000);Attempt=Math.Min(Attempt+1,Int32.MaxValue-1);
            int spread=Math.Max(0,slot)%16*137;
            if(unsupported){
                Target=stream==CameraStream.Main?CameraStream.Sub:CameraStream.Main;
                DelayMs=(alternateTried?60000:750)+spread;
                alternateTried=!alternateTried;
                return true;
            }
            if(adaptive&&stream==CameraStream.Main&&failures>=2&&!alternateTried&&!adaptiveTried){adaptiveTried=true;Target=CameraStream.Sub;}
            int delay=(int)Math.Min(30000,1500*Math.Pow(2,Math.Min(5,failures-1)));
            if(code==2604||code==2610)delay=Math.Max(delay,30000);
            DelayMs=delay+spread;return true;
        }
    }
}
