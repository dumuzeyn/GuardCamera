using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace VisionDesk {
    internal sealed class ArchiveTimeline : Control {
        const int MarginX=20;
        DateTime start, end;
        IEnumerable<ArchiveRecording> recordings=new ArchiveRecording[0];
        internal event Action<DateTime> TimeSelected;

        internal ArchiveTimeline(){
            DoubleBuffered=true;
            SetStyle(ControlStyles.Selectable,true);
            TabStop=true;
            AccessibleName="Время начала архива";
            AccessibleRole=AccessibleRole.Slider;
            ResizeRedraw=true;
        }

        internal void SetInterval(DateTime from,DateTime until){
            start=from;end=until;
            AccessibleDescription=from.ToString("dd.MM.yyyy HH:mm:ss");
            Invalidate();
        }

        internal void SetRecordings(IEnumerable<ArchiveRecording> value){
            recordings=value??new ArchiveRecording[0];
            Invalidate();
        }

        int TrackWidth {get{return Math.Max(1,ClientSize.Width-MarginX*2);}}
        int At(double seconds){return MarginX+(int)Math.Round(TrackWidth*seconds/86400);}

        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            var track=new Rectangle(MarginX,23,TrackWidth,8);
            using(var trackBrush=new SolidBrush(Color.FromArgb(219,228,231)))
            using(var selectionBrush=new SolidBrush(Color.FromArgb(24,164,115)))
            using(var recordingBrush=new SolidBrush(Color.FromArgb(74,126,186)))
            using(var eventBrush=new SolidBrush(Color.FromArgb(215,124,59)))
            using(var tickPen=new Pen(Color.FromArgb(103,117,125))){
                e.Graphics.FillRectangle(trackBrush,track);
                DateTime day=start.Date;
                foreach(var record in recordings){
                    int left=At(Math.Max(0,(record.Begin-day).TotalSeconds));
                    int right=At(Math.Min(86400,(record.End-day).TotalSeconds));
                    if(right>=left)e.Graphics.FillRectangle(record.IsEvent?eventBrush:recordingBrush,left,track.Y,Math.Max(1,right-left),track.Height);
                }
                int first=At(start.TimeOfDay.TotalSeconds);
                int last=At(Math.Min(86400,Math.Max(0,(end-start.Date).TotalSeconds)));
                if(last>first)e.Graphics.FillRectangle(selectionBrush,first,track.Bottom-2,last-first,2);
                e.Graphics.FillEllipse(selectionBrush,first-4,track.Y-2,9,12);
                for(int hour=0;hour<=24;hour+=4){
                    int x=At(hour*3600);
                    string label=hour.ToString("00")+":00";
                    var textSize=TextRenderer.MeasureText(label,Font);
                    int left=Math.Min(Math.Max(0,x-textSize.Width/2),Math.Max(0,ClientSize.Width-textSize.Width));
                    TextRenderer.DrawText(e.Graphics,label,Font,new Point(left,0),ForeColor);
                    e.Graphics.DrawLine(tickPen,x,19,x,22);
                }
            }
            if(Focused)ControlPaint.DrawFocusRectangle(e.Graphics,ClientRectangle);
        }

        protected override void OnMouseDown(MouseEventArgs e){
            base.OnMouseDown(e);
            if(e.Button!=MouseButtons.Left)return;
            Focus();
            int pixel=Math.Max(0,Math.Min(TrackWidth,e.X-MarginX));
            SelectTime(start.Date.AddSeconds(Math.Min(86399,Math.Round(pixel*86400.0/TrackWidth))));
        }

        protected override bool IsInputKey(Keys key){
            return key==Keys.Left||key==Keys.Right||base.IsInputKey(key);
        }

        protected override void OnKeyDown(KeyEventArgs e){
            base.OnKeyDown(e);
            if(e.KeyCode==Keys.Left||e.KeyCode==Keys.Right){
                SelectTime(start.AddSeconds(e.KeyCode==Keys.Left?-10:10));
                e.Handled=true;
            }
        }
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
        void SelectTime(DateTime value){var handler=TimeSelected;if(handler!=null)handler(value);}
    }
}
