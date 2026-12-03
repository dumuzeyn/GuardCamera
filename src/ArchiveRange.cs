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
        // The pinned NetStream archive path copies each timestamp into 17 bytes.
        // Its VTM playback request uses a 16-character UTC timestamp plus NUL.
        internal static string NativeUtcTime(DateTime? value){return value.HasValue?value.Value.ToString("yyyyMMdd'T'HHmmss'Z'",CultureInfo.InvariantCulture):null;}

        internal static bool TryParseUtcOffset(string text,out TimeSpan offset){
            offset=TimeSpan.Zero;
            if(text==null||text.Length!=6||(text[0]!='+'&&text[0]!='-')||text[3]!=':')return false;
            TimeSpan unsigned;
            if(!TimeSpan.TryParseExact(text.Substring(1),@"hh\:mm",CultureInfo.InvariantCulture,out unsigned)
                ||unsigned>TimeSpan.FromHours(14))return false;
            offset=text[0]=='-'?-unsigned:unsigned;
            return true;
        }

        internal ArchiveRange ToTransportUtc(Camera camera){
            if(camera.RecorderUtcOffset.HasValue)return ApplyOffset(camera.RecorderUtcOffset.Value);
            string zoneId=Json.Text(camera.Status,"timeZone",
                Json.Text(Json.Get(camera.Status,"optionals"),"timeZone",Json.Text(camera.Device,"timeZone"))).Trim();
            TimeSpan offset;
            string offsetText=zoneId.StartsWith("UTC",StringComparison.Ordinal)||zoneId.StartsWith("GMT",StringComparison.Ordinal)
                ?zoneId.Substring(3):zoneId;
            if(TryParseUtcOffset(offsetText,out offset))return ApplyOffset(offset);
            if(zoneId=="Europe/Moscow")zoneId="Russian Standard Time";

            TimeZoneInfo zone;
            try{zone=TimeZoneInfo.FindSystemTimeZoneById(zoneId);}
            catch(TimeZoneNotFoundException){throw new InvalidOperationException("Часовой пояс регистратора недоступен. Для локальной команды архива можно указать смещение регистратора от UTC.");}
            catch(InvalidTimeZoneException){throw new InvalidOperationException("Часовой пояс регистратора недействителен.");}
            if(zone.IsInvalidTime(From)||zone.IsInvalidTime(Until)||zone.IsAmbiguousTime(From)||zone.IsAmbiguousTime(Until))
                throw new InvalidOperationException("Граница архива неоднозначна в часовом поясе регистратора. Укажите точное смещение от UTC.");
            return new ArchiveRange(TimeZoneInfo.ConvertTimeToUtc(From,zone),TimeZoneInfo.ConvertTimeToUtc(Until,zone));
        }

        ArchiveRange ApplyOffset(TimeSpan offset){
            return new ArchiveRange(new DateTimeOffset(From,offset).UtcDateTime,new DateTimeOffset(Until,offset).UtcDateTime);
        }
        internal string Caption {get{return From.ToString("dd.MM.yyyy HH:mm:ss")+" — "+Until.ToString("dd.MM.yyyy HH:mm:ss");}}
    }
}
