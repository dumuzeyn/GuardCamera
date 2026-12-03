using System;
using System.Globalization;

namespace VisionDesk {
    internal sealed class ArchiveRecording {
        internal readonly DateTime Begin, End;
        internal readonly bool IsEvent;

        ArchiveRecording(DateTime begin,DateTime end,bool isEvent){
            Begin=begin;End=end;IsEvent=isEvent;
        }

        internal static ArchiveRecording Read(object item){
            DateTime begin,end;
            if(!DateTime.TryParseExact(Json.Text(item,"begin"),"s",CultureInfo.InvariantCulture,DateTimeStyles.None,out begin)
                ||!DateTime.TryParseExact(Json.Text(item,"end"),"s",CultureInfo.InvariantCulture,DateTimeStyles.None,out end)
                ||end<=begin)return null;
            return new ArchiveRecording(begin,end,String.Equals(Json.Text(item,"type"),"ALARM",StringComparison.OrdinalIgnoreCase));
        }
    }
}
