using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace VisionDesk {
    internal sealed class CameraSelectionStore {
        internal const int AddedCameras=0;
        internal const int AddedLimit=256;
        readonly string directory;
        internal CameraSelectionStore(string directory){this.directory=directory;}
        string PathFor(string host,string user,string serial,int count){
            if(String.IsNullOrEmpty(user)||String.IsNullOrEmpty(serial)||(count!=AddedCameras&&!CameraWall.Modes.Contains(count)))
                throw new ArgumentException("Выберите устройство и размер раскладки.");
            host=CloudClient.TrustedHost(host);
            if(host=="apiirus.guardingvisionru.com")host="api.guardingvisionru.com";
            string scope=Json.Serializer.Serialize(new object[]{host,user,serial,count});
            using(var sha=SHA256.Create()){
                string name=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(scope))).Replace("-","");
                return Path.Combine(directory,name+".bin");
            }
        }
        static bool IsCameraKey(string key){
            if(String.IsNullOrEmpty(key))return false;
            int split=key.IndexOf(':');
            int channel;
            return split>0&&split<=64&&key.Take(split).All(c=>c<128&&(Char.IsLetterOrDigit(c)||c=='-'||c=='_'))
                &&Int32.TryParse(key.Substring(split+1),out channel)&&channel>=1&&channel<=4096;
        }
        static void Validate(string[] channels,int count){
            int limit=count==AddedCameras?AddedLimit:count;
            if(channels==null||(count!=AddedCameras&&channels.Length==0)||channels.Length>limit
                ||channels.Any(key=>!IsCameraKey(key))||channels.Distinct(StringComparer.Ordinal).Count()!=channels.Length)
                throw new InvalidDataException("В раскладке указаны недопустимые каналы.");
        }
        internal string[] Get(string host,string user,string serial,int count){
            string file=PathFor(host,user,serial,count);
            if(!File.Exists(file))return null;
            if(new FileInfo(file).Length>32768)throw new InvalidDataException("Файл раскладки слишком большой.");
            bool recovered;
            var channels=Json.Serializer.Deserialize<string[]>(SecureStore.LoadLocal(file,out recovered));
            Validate(channels,count);
            return channels;
        }
        internal void Save(string host,string user,string serial,int count,string[] channels){
            Validate(channels,count);
            SecureStore.SaveLocal(PathFor(host,user,serial,count),Json.Serializer.Serialize(channels),false);
        }
    }
}
