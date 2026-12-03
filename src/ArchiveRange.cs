using System;
using System.Globalization;

namespace VisionDesk {
    internal sealed class ArchiveRange {
        internal readonly DateTime From, Until;
        internal ArchiveRange(DateTime from,DateTime until){
            From=WallClock(from);
            Until=WallClock(until);
            if(Until<=From)throw new ArgumentException("Конец архива должен быть позже начала.");
        }
        static DateTime WallClock(DateTime value){
            return new DateTime(value.Year,value.Month,value.Day,value.Hour,value.Minute,value.Second,DateTimeKind.Unspecified);
        }
        internal static ArchiveRange FromPicker(DateTime from,DateTime until){
            return new ArchiveRange(from,until);
        }
        internal static ArchiveRange ParseWorker(string from,string until){
            if(from.Length==0&&until.Length==0)return null;
            DateTime start,end;
            if(!DateTime.TryParseExact(from,"s",CultureInfo.InvariantCulture,DateTimeStyles.None,out start)
                ||!DateTime.TryParseExact(until,"s",CultureInfo.InvariantCulture,DateTimeStyles.None,out end))
                throw new ArgumentException("Видеодвижок получил неверный интервал архива.");
            return new ArchiveRange(start,end);
        }
        internal static string WorkerTime(DateTime? value){return value.HasValue?value.Value.ToString("s",CultureInfo.InvariantCulture):"";}
        internal static string NativeTime(DateTime? value){return value.HasValue?value.Value.ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture):null;}
        internal string Caption {get{return From.ToString("dd.MM.yyyy HH:mm:ss")+" — "+Until.ToString("dd.MM.yyyy HH:mm:ss");}}
    }
}
