using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace VisionDesk {
    public static class SecureStore {
        static readonly byte[] Entropy=Encoding.UTF8.GetBytes("VisionDesk.Settings.v1");
        static readonly byte[] Header=Encoding.ASCII.GetBytes("VDSK1");
        const int MaxFile=16*1024*1024;
        public static void AtomicWrite(string path,byte[] bytes,bool keepBackup=true) {
            string directory=Path.GetDirectoryName(Path.GetFullPath(path)); Directory.CreateDirectory(directory);
            string temp=Path.Combine(directory,"."+Guid.NewGuid().ToString("N")+".tmp");
            try {
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough)) {
                    stream.Write(bytes,0,bytes.Length); stream.Flush(true);
                }
                if(File.Exists(path)) File.Replace(temp,path,keepBackup?path+".bak":null,true);
                else File.Move(temp,path);
            } finally { if(File.Exists(temp)) File.Delete(temp); }
        }
        public static void SaveLocal(string path,string json,bool keepBackup=true) {
            byte[] plain=Encoding.UTF8.GetBytes(json);
            try { AtomicWrite(path,ProtectedData.Protect(plain,Entropy,DataProtectionScope.CurrentUser),keepBackup); }
            finally { Array.Clear(plain,0,plain.Length); }
        }
        static string ReadLocal(string path) {
            if(new FileInfo(path).Length>MaxFile) throw new InvalidDataException("Файл настроек слишком большой.");
            byte[] plain=ProtectedData.Unprotect(File.ReadAllBytes(path),Entropy,DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(plain); } finally { Array.Clear(plain,0,plain.Length); }
        }
        public static string LoadLocal(string path,out bool recovered) {
            recovered=false;
            if(!File.Exists(path)) {
                if(File.Exists(path+".bak")) { recovered=true; return ReadLocal(path+".bak"); }
                return null;
            }
            try { return ReadLocal(path); }
            catch(CryptographicException) { if(!File.Exists(path+".bak")) throw; recovered=true; return ReadLocal(path+".bak"); }
        }
        static byte[] Random(int count) { byte[] b=new byte[count]; using(var rng=RandomNumberGenerator.Create()) rng.GetBytes(b); return b; }
        static byte[] Derive(string pass,byte[] salt) {
            using(var kdf=new Rfc2898DeriveBytes(pass,salt,600000,HashAlgorithmName.SHA256)) return kdf.GetBytes(64);
        }
        public static byte[] Export(string json,string passphrase) {
            if(passphrase==null || passphrase.Length<14) throw new ArgumentException("Для резервной копии нужна парольная фраза длиной от 14 символов.");
            byte[] salt=Random(16),iv=Random(16),keys=Derive(passphrase,salt),plain=Encoding.UTF8.GetBytes(json);
            byte[] ek=new byte[32],mk=new byte[32]; Buffer.BlockCopy(keys,0,ek,0,32); Buffer.BlockCopy(keys,32,mk,0,32);
            try {
                using(var aes=Aes.Create()) {
                    aes.KeySize=256; aes.Mode=CipherMode.CBC; aes.Padding=PaddingMode.PKCS7; aes.Key=ek; aes.IV=iv;
                    using(var encryptor=aes.CreateEncryptor()) {
                        byte[] cipher=encryptor.TransformFinalBlock(plain,0,plain.Length);
                        using(var output=new MemoryStream()) {
                            output.Write(Header,0,Header.Length);output.Write(salt,0,salt.Length);output.Write(iv,0,iv.Length);output.Write(cipher,0,cipher.Length);
                            byte[] data=output.ToArray();using(var hmac=new HMACSHA256(mk)) {byte[] tag=hmac.ComputeHash(data);output.Write(tag,0,tag.Length);}
                            return output.ToArray();
                        }
                    }
                }
            } finally { Array.Clear(keys,0,keys.Length);Array.Clear(ek,0,ek.Length);Array.Clear(mk,0,mk.Length);Array.Clear(plain,0,plain.Length); }
        }
        public static string Import(byte[] data,string passphrase) {
            if(data==null || data.Length<85 || data.Length>MaxFile) throw new InvalidDataException("Неверный формат резервной копии.");
            for(int i=0;i<Header.Length;i++) if(data[i]!=Header[i]) throw new InvalidDataException("Неизвестная версия резервной копии.");
            byte[] salt=new byte[16],iv=new byte[16];Buffer.BlockCopy(data,5,salt,0,16);Buffer.BlockCopy(data,21,iv,0,16);
            byte[] keys=Derive(passphrase,salt),ek=new byte[32],mk=new byte[32];Buffer.BlockCopy(keys,0,ek,0,32);Buffer.BlockCopy(keys,32,mk,0,32);
            try {
                byte[] tag;using(var mac=new HMACSHA256(mk)) tag=mac.ComputeHash(data,0,data.Length-32);
                int diff=0;for(int i=0;i<32;i++) diff|=tag[i]^data[data.Length-32+i];
                if(diff!=0) throw new CryptographicException("Пароль неверен или резервная копия повреждена.");
                using(var aes=Aes.Create()) {
                    aes.KeySize=256;aes.Mode=CipherMode.CBC;aes.Padding=PaddingMode.PKCS7;aes.Key=ek;aes.IV=iv;
                    using(var decryptor=aes.CreateDecryptor()) {
                        byte[] plain=decryptor.TransformFinalBlock(data,37,data.Length-69);
                        try {return Encoding.UTF8.GetString(plain);} finally {Array.Clear(plain,0,plain.Length);}
                    }
                }
            } finally {Array.Clear(keys,0,keys.Length);Array.Clear(ek,0,ek.Length);Array.Clear(mk,0,mk.Length);}
        }
    }
}
