using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace VisionDesk {
    internal sealed class ViewSlot {
        internal int Index,Channel;
        internal string Serial;
        internal CameraStream Stream;
    }
    internal sealed class ViewScene {
        internal int Count;
        internal string Recorder;
        internal List<ViewSlot> Slots=new List<ViewSlot>();
    }
    internal sealed class ViewHistoryStore {
        readonly string file;
        internal ViewHistoryStore(string path){file=path;}
        static string Scope(string host,string user) {
            if(String.IsNullOrEmpty(host)||String.IsNullOrEmpty(user))throw new ArgumentException("Нет аккаунта для сохранения просмотра.");
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(host.ToLowerInvariant()+"\n"+user))).Replace("-","").ToLowerInvariant();
        }
        IDictionary<string,object> Load() {
            if(!File.Exists(file))return new Dictionary<string,object>();
            if(new FileInfo(file).Length>128*1024)throw new InvalidDataException("История просмотра слишком велика.");
            bool recovered;return Json.Map(Json.Serializer.DeserializeObject(SecureStore.LoadLocal(file,out recovered)));
        }
        static ViewScene Parse(object data) {
            int count=Json.Int(data,"count");if(!CameraWall.Modes.Contains(count))throw new InvalidDataException("Неподдерживаемая раскладка.");
            string recorder=Json.Text(data,"recorder");
            if(recorder.Length>64||recorder.Any(c=>c>127||!(Char.IsLetterOrDigit(c)||c=='-'||c=='_')))
                throw new InvalidDataException("Некорректное устройство последнего просмотра.");
            var result=new ViewScene{Count=count,Recorder=recorder};var items=Json.List(Json.Get(data,"slots"));if(items.Count>16)throw new InvalidDataException("Слишком много ячеек.");
            foreach(var item in items) {
                var slot=new ViewSlot{Index=Json.Int(item,"index",-1),Serial=Json.Text(item,"serial"),Channel=Json.Int(item,"channel"),Stream=(CameraStream)Json.Int(item,"stream")};
                if(slot.Index<0||slot.Index>=count||slot.Serial.Length<1||slot.Serial.Length>64||slot.Serial.Any(c=>c>127||!(Char.IsLetterOrDigit(c)||c=='-'||c=='_'))||slot.Channel<1||slot.Channel>4096||(slot.Stream!=CameraStream.Main&&slot.Stream!=CameraStream.Sub)||result.Slots.Any(s=>s.Index==slot.Index||s.Serial==slot.Serial&&s.Channel==slot.Channel))throw new InvalidDataException("Некорректная ячейка последнего просмотра.");
                result.Slots.Add(slot);
            }
            return result;
        }
        internal ViewScene Get(string host,string user){var map=Load();object value;return map.TryGetValue(Scope(host,user),out value)?Parse(value):null;}
        internal void Save(string host,string user,ViewScene scene) {
            object serialized=Json.Serializer.DeserializeObject(Json.Serializer.Serialize(new{count=scene.Count,recorder=scene.Recorder,slots=scene.Slots.Select(s=>new{index=s.Index,serial=s.Serial,channel=s.Channel,stream=(int)s.Stream}).ToArray()}));Parse(serialized);
            var map=Load();string scope=Scope(host,user);if(!map.ContainsKey(scope)&&map.Count>=20)map.Remove(map.Keys.First());map[scope]=serialized;
            SecureStore.SaveLocal(file,Json.Serializer.Serialize(map),false);
        }
    }
}
