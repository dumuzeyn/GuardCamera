using System;
using System.Reflection;
using System.Windows.Forms;

namespace VisionDesk {
    internal static class PlaybackTests {
        internal static void Run(Action<bool,string> check) {
            var camera=new Camera();var other=new Camera();var retry=new PlaybackRetry();retry.Begin(false);
            foreach(uint code in new uint[]{2012,2018,2044,2611,2053,2654,2049,2615})check(!retry.Schedule(code,camera,CameraStream.Main),"key, permission and invalid-channel errors never schedule automatic reconnect: "+code);
            check(retry.Schedule(2027,camera,CameraStream.Main)&&retry.Attempt==2,"first live header timeout schedules exactly one second attempt");
            check(retry.Take(camera,CameraStream.Main,true)&&!retry.Take(camera,CameraStream.Main,true),"a pending reconnect is consumed once");
            check(retry.Schedule(2027,camera,CameraStream.Main)&&retry.DelayMs==3000&&!retry.Schedule(2027,camera,CameraStream.Main),"a subsequent timeout backs off and coalesces duplicate errors");
            retry.Begin(true);check(!retry.Schedule(2027,camera,CameraStream.Main),"archive timeout never silently restarts archive playback");
            retry.Begin(false);retry.Schedule(2027,camera,CameraStream.Main);retry.Cancel();check(!retry.Take(camera,CameraStream.Main,true),"stop cancels pending reconnect");
            retry.Begin(false);retry.Schedule(2027,camera,CameraStream.Main);check(!retry.Take(other,CameraStream.Main,true),"camera change invalidates pending reconnect");
            retry.Begin(false);retry.Schedule(2027,camera,CameraStream.Main);check(!retry.Take(camera,CameraStream.Sub,true),"quality change invalidates pending reconnect");
            retry.Begin(false);retry.Schedule(2027,camera,CameraStream.Main);check(!retry.Take(camera,CameraStream.Main,false),"logout invalidates pending reconnect");
            retry.Begin(false);check(retry.Schedule(26106,camera,CameraStream.Sub)&&retry.TargetStream==CameraStream.Main&&retry.ChangedStream,"SD failure 26106 selects HD for a single recovery attempt");
            check(retry.Take(camera,CameraStream.Sub,true)&&retry.Schedule(26106,camera,CameraStream.Main)&&retry.DelayMs>=60000&&retry.TargetStream==CameraStream.Sub,"when both streams reject the channel, the next pair starts after a minute");
            retry.Begin(true);check(!retry.Schedule(26106,camera,CameraStream.Sub),"archive never silently changes stream after 26106");
            check(VideoException.Describe(26106).Contains("канала")&&VideoException.Describe(26106).Contains("SD"),"26106 has an actionable channel and stream explanation");
            using(var native=new NativeStream()) {
                int frames=0,sizes=0;native.FirstFrame=delegate{frames++;};native.PictureSize=delegate{sizes++;};
                native.ObserveDisplay(IntPtr.Zero,6,2,2,3);native.ObserveDisplay(new IntPtr(1),0,2,2,3);native.ObserveDisplay(new IntPtr(1),6,0,2,3);
                check(frames==0&&sizes==0,"invalid display callbacks cannot announce the first frame");
                native.ObserveDisplay(new IntPtr(1),6,2,2,3);native.ObserveDisplay(new IntPtr(1),6,2,2,3);
                check(frames==1&&sizes==1,"valid decoded display callbacks announce first frame once without AI enabled");
            }
            // Create only a hidden window handle; never show a form, load saved
            // credentials, start a worker or call the cloud.
            using(var form=new MainForm(true))using(var engine=new VideoProcess())using(var stale=new VideoProcess()) {
                var flags=BindingFlags.Instance|BindingFlags.NonPublic;Type t=typeof(MainForm);
                IntPtr handle=form.Handle;
                t.GetField("sdk",flags).SetValue(form,engine);t.GetField("starting",flags).SetValue(form,true);
                var timeout=(Timer)t.GetField("videoTimeout",flags).GetValue(form);timeout.Start();
                t.GetMethod("NativeMessage",flags).Invoke(form,new object[]{engine,(uint)3,(uint)0,CameraStream.Main});Application.DoEvents();
                check(!(bool)t.GetField("playing",flags).GetValue(form)&&(bool)t.GetField("starting",flags).GetValue(form)&&timeout.Enabled,"native connected report leaves first-frame waiting state and watchdog active");
                t.GetMethod("FirstVideoFrame",flags).Invoke(form,new object[]{stale});Application.DoEvents();
                check(!(bool)t.GetField("playing",flags).GetValue(form),"late first-frame event from an old worker cannot change the current view");
                t.GetMethod("FirstVideoFrame",flags).Invoke(form,new object[]{engine});Application.DoEvents();
                check((bool)t.GetField("playing",flags).GetValue(form)&&!(bool)t.GetField("starting",flags).GetValue(form)&&timeout.Enabled,"decoded first frame transitions to playback while the liveness monitor stays active");
                var policy=(PlaybackRetry)t.GetField("playbackRetry",flags).GetValue(form);policy.Begin(false);t.GetField("selected",flags).SetValue(form,camera);
                t.GetMethod("NativeMessage",flags).Invoke(form,new object[]{engine,(uint)0,(uint)2027,CameraStream.Main});Application.DoEvents();
                var timer=(Timer)t.GetField("retryDelay",flags).GetValue(form);
                check(timer.Enabled&&(bool)t.GetField("starting",flags).GetValue(form),"UI header timeout queues a cancellable reconnect instead of a terminal error");
                t.GetMethod("StopVideo",flags).Invoke(form,new object[]{false});
                check(!timer.Enabled&&!policy.Take(camera,CameraStream.Main,true),"UI stop cancels both reconnect timer and pending target");
                ((CloudClient)t.GetField("cloud",flags).GetValue(form)).Dispose();
            }
        }
    }
}
