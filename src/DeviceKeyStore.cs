using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace VisionDesk {
    // Separate from portable settings; encrypted by DPAPI for this Windows user.
    // No backup copy: forgetting a code must not leave it in a previous file.
    public sealed class DeviceKeyStore {
        const string CommonScope="@common";
        static string OverrideScope(string serial){
            if(String.IsNullOrEmpty(serial))throw new ArgumentException("Не выбрано устройство.");
            return "@override:"+serial;
        }
        readonly string path;
        readonly string writeLock;
        IDictionary<string,object> values;
        public DeviceKeyStore(string file) {
            path=Path.GetFullPath(file);
            writeLock=@"Local\GuardCamera.DeviceKeys."+Digest(path.ToUpperInvariant());
            values=ReadValues();
        }
        IDictionary<string,object> ReadValues(){
            bool recovered;
            var entries=Json.Serializer.DeserializeObject(SecureStore.LoadLocal(path,out recovered)??"{}")as IDictionary<string,object>;
            if(recovered)throw new InvalidDataException("Не удалось прочитать хранилище кодов устройств.");
            if(entries==null||entries.Count>4096||entries.Any(v=>v.Key.Length!=64||!v.Key.All(Uri.IsHexDigit)||!(v.Value is string)||((string)v.Value).Length>128))
                throw new InvalidDataException("Некорректный формат хранилища кодов устройств.");
            return entries;
        }
        static string Digest(string text){
            using(var hash=SHA256.Create())return String.Concat(hash.ComputeHash(Encoding.UTF8.GetBytes(text)).Select(v=>v.ToString("x2")));
        }
        static string Scope(string host,string user,string serial) {
            if(String.IsNullOrEmpty(user)||String.IsNullOrEmpty(serial))throw new ArgumentException("Не выбран аккаунт или устройство.");
            return Digest(Json.Serializer.Serialize(new[]{CloudClient.TrustedHost(host),user,serial}));
        }
        static IEnumerable<string> Scopes(string host,string user,string serial) {
            host=CloudClient.TrustedHost(host);
            yield return Scope(host,user,serial);
            // The Russian login flow can end on either of these two hosts.
            if(host=="apiirus.guardingvisionru.com")yield return Scope("api.guardingvisionru.com",user,serial);
            if(host=="api.guardingvisionru.com")yield return Scope("apiirus.guardingvisionru.com",user,serial);
        }
        public string Get(string host,string user,string serial){
            foreach(string scope in Scopes(host,user,serial)){
                string value=Json.Text(values,scope);
                if(value.Length>0)return value;
            }
            return "";
        }
        internal string GetCommon(string host,string user){return Get(host,user,CommonScope);}
        internal string GetOverride(string host,string user,string serial){return Get(host,user,OverrideScope(serial));}
        internal string GetForPlayback(string host,string user,string serial) {
            string specific=GetOverride(host,user,serial);
            if(specific.Length>0)return specific;
            string common=GetCommon(host,user);
            return common.Length>0?common:Get(host,user,serial);
        }
        internal IEnumerable<string> GetPlaybackCandidates(string host,string user,string serial){
            return new[]{GetOverride(host,user,serial),GetCommon(host,user),Get(host,user,serial)}
                .Where(key=>key.Length>0).Distinct(StringComparer.Ordinal);
        }
        internal void SaveOverride(string host,string user,string serial,string key){Save(host,user,OverrideScope(serial),key);}
        internal void ForgetOverride(string host,string user,string serial){Forget(host,user,OverrideScope(serial));}
        internal void SaveCommon(string host,string user,string key){Save(host,user,CommonScope,key);}
        internal void ForgetCommon(string host,string user){Forget(host,user,CommonScope);}
        public void Save(string host,string user,string serial,string key) {
            if(String.IsNullOrEmpty(key)||key.Length>128||key.Any(Char.IsControl))throw new ArgumentException("Введите код устройства длиной до 128 символов.");
            var scopes=Scopes(host,user,serial).ToArray();
            UpdateValues(updated=>{
                foreach(string scope in scopes)updated.Remove(scope);
                updated[scopes[0]]=key;
            });
        }
        public void Forget(string host,string user,string serial) {
            var scopes=Scopes(host,user,serial).ToArray();
            UpdateValues(updated=>{foreach(string scope in scopes)updated.Remove(scope);});
        }
        void UpdateValues(Action<IDictionary<string,object>> change){
            using(var mutex=new Mutex(false,writeLock)){
                bool entered=false;
                try{
                    try{entered=mutex.WaitOne(2000);}
                    catch(AbandonedMutexException){entered=true;}
                    if(!entered)throw new IOException("Хранилище кодов занято. Повторите действие.");
                    var updated=ReadValues();
                    change(updated);
                    if(updated.Count>4096)throw new InvalidDataException("Хранилище кодов заполнено.");
                    if(updated.Count==0){
                        if(File.Exists(path))File.Delete(path);
                    }else SecureStore.SaveLocal(path,Json.Serializer.Serialize(updated),false);
                    values=updated;
                }finally{if(entered)mutex.ReleaseMutex();}
            }
        }
    }
}
