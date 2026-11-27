namespace VisionDesk {
    internal sealed class PlaybackRetry {
        bool live,pending;
        readonly LiveRecovery recovery=new LiveRecovery();
        Camera target;
        CameraStream stream;
        internal CameraStream TargetStream {get;private set;}
        internal bool ChangedStream {get{return TargetStream!=stream;}}
        internal int Attempt {get{return recovery.Attempt;}}
        internal int DelayMs {get{return recovery.DelayMs;}}
        internal void Healthy(System.TimeSpan duration){recovery.Healthy(duration);}
        internal void Begin(bool archive){Cancel();live=!archive;}
        internal void Cancel(){live=false;pending=false;target=null;recovery.Reset();}
        internal bool Schedule(uint code,Camera camera,CameraStream selectedStream) {
            if(!live||pending||camera==null||!recovery.Plan(code,selectedStream,0,false))return false;
            pending=true;target=camera;stream=selectedStream;TargetStream=recovery.Target;return true;
        }
        internal bool Take(Camera camera,CameraStream selectedStream,bool loggedIn) {
            bool valid=pending&&loggedIn&&object.ReferenceEquals(target,camera)&&stream==selectedStream;
            pending=false;target=null;return valid;
        }
    }
}
