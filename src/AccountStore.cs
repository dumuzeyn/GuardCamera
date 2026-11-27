using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace VisionDesk {
    internal sealed class SavedLogin : IDisposable {
        internal string Account,Password;
        internal int AreaId;
        public void Dispose(){Account=null;Password=null;}
    }
    // Separate fresh AES and MAC keys, wrapped for this Windows user.
    internal sealed class AccountStore {
        static readonly byte[] Purpose=Encoding.UTF8.GetBytes("VisionDesk.Account.v1");
        static readonly byte[] KeyPurpose=Encoding.UTF8.GetBytes("VisionDesk.Account.AesKeys.v2");
        static readonly byte[] Header=Encoding.ASCII.GetBytes("VDLA2");
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        readonly string path;
        internal AccountStore(string file){path=Path.GetFullPath(file);}
        internal SavedLogin Load() {
            if(!File.Exists(path))return null;
            long size=new FileInfo(path).Length;if(size<1||size>65536)throw new InvalidDataException("Повреждено хранилище входа.");
            byte[] stored=File.ReadAllBytes(path);
            bool legacy=stored.Length<Header.Length;
            if(!legacy) for(int i=0;i<Header.Length;i++) legacy|=stored[i]!=Header[i];
            byte[] plain=legacy?ProtectedData.Unprotect(stored,Purpose,DataProtectionScope.CurrentUser):Decrypt(stored);
            try {
                if(plain.Length<16||plain[0]!='V'||plain[1]!='D'||plain[2]!='A'||plain[3]!=1)throw new InvalidDataException("Неизвестный формат хранилища входа.");
                int area=BitConverter.ToInt32(plain,4),accountSize=BitConverter.ToInt32(plain,8),passwordSize=BitConverter.ToInt32(plain,12);
                if(area<0||area>999999||accountSize<1||accountSize>4096||passwordSize<1||passwordSize>16384||16L+accountSize+passwordSize!=plain.Length)throw new InvalidDataException("Повреждено хранилище входа.");
                var login=new SavedLogin{AreaId=area,Account=Utf8.GetString(plain,16,accountSize),Password=Utf8.GetString(plain,16+accountSize,passwordSize)};
                if(legacy) {
                    try { Save(login.Account,login.Password,login.AreaId); }
                    catch { login.Dispose();throw; }
                }
                return login;
            }finally{Array.Clear(plain,0,plain.Length);}
        }
        internal void Save(string account,string password,int area) {
            if(String.IsNullOrWhiteSpace(account)||String.IsNullOrEmpty(password)||account.IndexOf('\0')>=0||password.IndexOf('\0')>=0||area<0||area>999999)throw new ArgumentException("Недопустимые данные для сохранения входа.");
            byte[] user=null,secret=null,plain=null;
            try {
                user=Utf8.GetBytes(account);secret=Utf8.GetBytes(password);
                if(user.Length>4096||secret.Length>16384)throw new ArgumentException("Данные входа слишком длинные.");
                plain=new byte[16+user.Length+secret.Length];plain[0]=(byte)'V';plain[1]=(byte)'D';plain[2]=(byte)'A';plain[3]=1;
                Buffer.BlockCopy(BitConverter.GetBytes(area),0,plain,4,4);Buffer.BlockCopy(BitConverter.GetBytes(user.Length),0,plain,8,4);Buffer.BlockCopy(BitConverter.GetBytes(secret.Length),0,plain,12,4);
                Buffer.BlockCopy(user,0,plain,16,user.Length);Buffer.BlockCopy(secret,0,plain,16+user.Length,secret.Length);
                byte[] encrypted=Encrypt(plain);
                string directory=Path.GetDirectoryName(path);Directory.CreateDirectory(directory);
                var current=WindowsIdentity.GetCurrent().User;var system=new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null);
                var rights=new DirectorySecurity();rights.SetOwner(current);rights.SetAccessRuleProtection(true,false);
                foreach(var identity in new[]{current,system})rights.AddAccessRule(new FileSystemAccessRule(identity,FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
                Directory.SetAccessControl(directory,rights);
                SecureStore.AtomicWrite(path,encrypted,false);
                var fileRights=new FileSecurity();fileRights.SetOwner(current);fileRights.SetAccessRuleProtection(true,false);
                foreach(var identity in new[]{current,system})fileRights.AddAccessRule(new FileSystemAccessRule(identity,FileSystemRights.FullControl,AccessControlType.Allow));
                File.SetAccessControl(path,fileRights);
                if(File.Exists(path+".bak"))File.Delete(path+".bak");
            }finally{if(user!=null)Array.Clear(user,0,user.Length);if(secret!=null)Array.Clear(secret,0,secret.Length);if(plain!=null)Array.Clear(plain,0,plain.Length);}
        }
        static Aes CreateAes(byte[] keys,byte[] iv){
            var aes=Aes.Create();
            byte[] key=new byte[32];
            try {
                Buffer.BlockCopy(keys,0,key,0,key.Length);
                aes.KeySize=256;
                aes.Mode=CipherMode.CBC;
                aes.Padding=PaddingMode.PKCS7;
                aes.Key=key;
                aes.IV=iv;
                return aes;
            } catch { aes.Dispose();throw; }
            finally { Array.Clear(key,0,key.Length); }
        }
        static byte[] Tag(byte[] keys,byte[] envelope,int length){
            byte[] key=new byte[32];
            try {
                Buffer.BlockCopy(keys,32,key,0,key.Length);
                using(var mac=new HMACSHA256(key))return mac.ComputeHash(envelope,0,length);
            } finally { Array.Clear(key,0,key.Length); }
        }
        static byte[] Encrypt(byte[] plain){
            byte[] keys=new byte[64],iv=new byte[16];
            try {
                using(var random=RandomNumberGenerator.Create()){random.GetBytes(keys);random.GetBytes(iv);}
                byte[] wrapped=ProtectedData.Protect(keys,KeyPurpose,DataProtectionScope.CurrentUser);
                byte[] cipher;
                using(var aes=CreateAes(keys,iv))
                using(var transform=aes.CreateEncryptor()) cipher=transform.TransformFinalBlock(plain,0,plain.Length);
                int offset=Header.Length+sizeof(int);
                int contentLength=offset+wrapped.Length+iv.Length+cipher.Length;
                byte[] envelope=new byte[contentLength+32];
                Buffer.BlockCopy(Header,0,envelope,0,Header.Length);
                Buffer.BlockCopy(BitConverter.GetBytes(wrapped.Length),0,envelope,Header.Length,sizeof(int));
                Buffer.BlockCopy(wrapped,0,envelope,offset,wrapped.Length);
                offset+=wrapped.Length;
                Buffer.BlockCopy(iv,0,envelope,offset,iv.Length);
                Buffer.BlockCopy(cipher,0,envelope,offset+iv.Length,cipher.Length);
                Buffer.BlockCopy(Tag(keys,envelope,contentLength),0,envelope,contentLength,32);
                return envelope;
            } finally { Array.Clear(keys,0,keys.Length); }
        }
        static byte[] Decrypt(byte[] envelope){
            int offset=Header.Length+sizeof(int);
            if(envelope.Length<offset+1+16+16+32)throw new InvalidDataException("Повреждено хранилище входа.");
            int wrappedLength=BitConverter.ToInt32(envelope,Header.Length);
            if(wrappedLength<1||wrappedLength>4096)throw new InvalidDataException("Повреждено хранилище входа.");
            int cipherLength=envelope.Length-offset-wrappedLength-16-32;
            if(cipherLength<16||cipherLength%16!=0)throw new InvalidDataException("Повреждено хранилище входа.");
            byte[] wrapped=new byte[wrappedLength],iv=new byte[16];
            Buffer.BlockCopy(envelope,offset,wrapped,0,wrappedLength);
            byte[] keys=ProtectedData.Unprotect(wrapped,KeyPurpose,DataProtectionScope.CurrentUser);
            try {
                if(keys.Length!=64)throw new CryptographicException("Недопустимые ключи хранилища входа.");
                int contentLength=envelope.Length-32;
                byte[] tag=Tag(keys,envelope,contentLength);
                int difference=0;
                for(int i=0;i<tag.Length;i++)difference|=tag[i]^envelope[contentLength+i];
                if(difference!=0)throw new CryptographicException("Нарушена целостность хранилища входа.");
                offset+=wrappedLength;
                Buffer.BlockCopy(envelope,offset,iv,0,iv.Length);
                using(var aes=CreateAes(keys,iv))
                using(var transform=aes.CreateDecryptor()) return transform.TransformFinalBlock(envelope,offset+iv.Length,cipherLength);
            } finally { Array.Clear(keys,0,keys.Length); }
        }
        internal void Forget(){if(File.Exists(path))File.Delete(path);if(File.Exists(path+".bak"))File.Delete(path+".bak");}
    }
}
