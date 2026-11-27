using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace VisionDesk {
    internal static class AccountStoreTests {
        static bool Fails(Action work){try{work();return false;}catch(CryptographicException){return true;}catch(InvalidDataException){return true;}catch(ArgumentException){return true;}}
        internal static void Run(Action<bool,string> check,string root) {
            string directory=Path.Combine(root,"Account"),path=Path.Combine(directory,"login.bin");
            var store=new AccountStore(path);
            check(store.Load()==null&&!Directory.Exists(directory),"account store does not create a file or directory before user opts in");
            const string account="synthetic-account@example.invalid",password="тестовый synthetic password!234";
            Directory.CreateDirectory(directory);
            byte[] user=Encoding.UTF8.GetBytes(account),secret=Encoding.UTF8.GetBytes(password);
            var legacy=new byte[16+user.Length+secret.Length];
            Encoding.ASCII.GetBytes("VDA").CopyTo(legacy,0);legacy[3]=1;
            BitConverter.GetBytes(114).CopyTo(legacy,4);
            BitConverter.GetBytes(user.Length).CopyTo(legacy,8);
            BitConverter.GetBytes(secret.Length).CopyTo(legacy,12);
            user.CopyTo(legacy,16);secret.CopyTo(legacy,16+user.Length);
            File.WriteAllBytes(path,ProtectedData.Protect(legacy,Encoding.UTF8.GetBytes("VisionDesk.Account.v1"),DataProtectionScope.CurrentUser));
            using(var login=store.Load())check(login.Account==account&&login.Password==password&&login.AreaId==114,"legacy credentials migrate on load with password and region preserved");
            check(Encoding.ASCII.GetString(File.ReadAllBytes(path),0,5)=="VDLA2","legacy login is atomically replaced with the authenticated AES envelope");
            store.Save(account,password,114);
            using(var login=new AccountStore(path).Load())check(login.Account==account&&login.Password==password&&login.AreaId==114,"AES-256 remembered login survives reopening with Unicode password and region");
            byte[] first=File.ReadAllBytes(path);string raw=Encoding.UTF8.GetString(first);
            check(!raw.Contains(account)&&!raw.Contains(password)&&!raw.Contains("synthetic password"),"remembered login file contains no plaintext account or password");
            var acl=File.GetAccessControl(path);
            var current=WindowsIdentity.GetCurrent().User;var system=new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null);
            var rules=acl.GetAccessRules(true,true,typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Where(r=>r.AccessControlType==AccessControlType.Allow).ToArray();
            check(acl.AreAccessRulesProtected&&rules.Length==2&&rules.All(r=>r.IdentityReference.Equals(current)||r.IdentityReference.Equals(system)),"credential file ACL grants access only to current Windows user and SYSTEM");
            check(Directory.GetAccessControl(directory).AreAccessRulesProtected,"credential directory does not inherit broader file access permissions");
            bool recovered=false;check(Fails(()=>SecureStore.LoadLocal(path,out recovered)),"account ciphertext is isolated from the settings DPAPI purpose");
            store.Save(account,password,114);
            byte[] next=File.ReadAllBytes(path);
            int firstIv=9+BitConverter.ToInt32(first,5),nextIv=9+BitConverter.ToInt32(next,5);
            check(!first.Skip(firstIv).Take(16).SequenceEqual(next.Skip(nextIv).Take(16)),"resaving the same login generates a fresh AES IV");
            store.Save("second-synthetic@example.invalid","second-synthetic-password",0);
            using(var login=store.Load())check(login.Account=="second-synthetic@example.invalid"&&login.Password=="second-synthetic-password"&&login.AreaId==0,"successful replacement retains the new remembered account only");
            check(!File.Exists(path+".bak")&&Directory.GetFiles(directory,"*.tmp").Length==0,"password saves leave no stale backup or temporary copies");
            byte[] broken=File.ReadAllBytes(path);broken[broken.Length-33]^=0x55;File.WriteAllBytes(path,broken);
            check(Fails(()=>store.Load()),"a ciphertext mutation fails the credential integrity check");
            File.WriteAllBytes(path,new byte[70000]);check(Fails(()=>store.Load()),"oversized credential file is rejected before decryption");
            store.Save(account,password,114);File.Copy(path,path+".bak");store.Forget();
            check(store.Load()==null&&!File.Exists(path)&&!File.Exists(path+".bak"),"forget removes both remembered account and any stale backup");
            check(Fails(()=>store.Save(account,"",114))&&!File.Exists(path),"empty password cannot be persisted");
        }
    }
}
