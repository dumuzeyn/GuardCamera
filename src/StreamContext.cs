using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Linq;

namespace VisionDesk {
    // In-memory, per-play authorization. Never serialized into saved settings.
    public sealed class StreamContext {
        public string FeatureCode,UserId,Cas,Stun,Vtm;
        public int CasPort,StunPort,VtmPort;
        public string[] Tokens;
        internal static bool IsEncrypted(Camera camera) {
            object value=Json.Get(camera.Status,"isEncrypt");if(value==null)return true;
            if(value is bool)return (bool)value;
            int number;if(!Int32.TryParse(Convert.ToString(value),out number)||(number!=0&&number!=1))throw new InvalidDataException("Облако вернуло неизвестный режим шифрования устройства.");
            return number==1;
        }
        internal static string VerificationHash(string key){return CloudClient.HashPassword(CloudClient.HashPassword(key));}
        static string KeyVerifier(Camera camera){return Json.Text(camera.Status,"encryptPwd").Trim().ToLowerInvariant();}
        internal static void ValidateKey(Camera camera,string key,bool refreshed=false) {
            bool encrypted=IsEncrypted(camera);
            if(!encrypted&&!refreshed)return;
            if(String.IsNullOrEmpty(key))throw new DeviceKeyException("missing-key","Введите код регистратора в разделе «Устройства».");
            string verifier=KeyVerifier(camera);
            if(refreshed&&(!encrypted||verifier.Length==0))
                throw new DeviceKeyException("no-fresh-verifier","Облако не прислало проверочное значение кода для этого регистратора.");
            // Mobile checks the verifier when the cloud supplies one.
            // With no verifier, leave verification to the video component.
            if(verifier.Length==0)return;
            if(verifier.Length!=32||!verifier.All(Uri.IsHexDigit))throw new DeviceKeyException("invalid-verifier","Облако вернуло неподдерживаемое значение для проверки кода.");
            string actual=VerificationHash(key);int difference=0;for(int i=0;i<32;i++)difference|=actual[i]^verifier[i];
            if(difference!=0)throw new DeviceKeyException(refreshed?"mismatch-after-refresh":"mismatch",refreshed
                ?"Код не совпал и после обновления данных. Сверьте код шифрования в настройках этого регистратора."
                :"Код устройства не совпал с проверочным значением облака. Проверьте код шифрования выбранного регистратора.");
        }
        internal static string Address(string value) {
            IPAddress ip;
            if(String.IsNullOrWhiteSpace(value)||value.Length>253||value.Contains("://")||value.IndexOfAny(new[]{'/', '\\', '@', '?', '#', '\r', '\n', '\0'})>=0)
                throw new InvalidDataException("Облако вернуло недопустимый адрес сервера просмотра.");
            if(!IPAddress.TryParse(value,out ip)&&Uri.CheckHostName(value)!=UriHostNameType.Dns)
                throw new InvalidDataException("Облако вернуло недопустимый адрес сервера просмотра.");
            return value;
        }
        internal object DeviceParameters(Camera camera,string key) {
            if(camera==null||String.IsNullOrEmpty(camera.Serial)||camera.Serial.Length>64||camera.Serial.Any(c=>c>127||!(Char.IsLetterOrDigit(c)||c=='-'||c=='_'))||camera.Channel<1||camera.Channel>4096)
                throw new InvalidDataException("Недопустимые параметры канала просмотра.");
            if(key!=null&&key.Length>128)throw new ArgumentException("Код шифрования слишком длинный.");
            if(camera.StreamType!=CameraStream.Main&&camera.StreamType!=CameraStream.Sub)throw new ArgumentOutOfRangeException("StreamType");
            if(camera.StreamBizUrl!=null&&camera.StreamBizUrl.Length>4096)throw new InvalidDataException("Облако вернуло слишком длинные параметры маршрута видео.");
            ValidateKey(camera,key);
            return new Dictionary<string,object> {
                {"Serial",camera.Serial},{"Channel",camera.Channel},{"TransProto",0},{"StreamType",(int)camera.StreamType},
                {"IsEncrypt",IsEncrypted(camera)},{"PermanentKey",key??""},
                // This is the independent double-MD5 verifier returned by the
                // cloud, not a checksum fabricated from the entered code.
                {"PermanentKeyMd5",KeyVerifier(camera)},
                // NativeStream converts this local cache identity to bounded
                // ASCII. ServerParameters retains the exact cloud user ID.
                {"UserName",UserId},
                {"streamBizUrl",camera.StreamBizUrl??""},
                {"InternetIP",OptionalAddress(Json.Text(camera.Connection,"netIp"))},{"InternetCmdPort",Port(Json.Int(camera.Connection,"netCmdPort"))},
                {"InternetStreamPort",Port(Json.Int(camera.Connection,"netStreamPort"))},{"InnerIP",OptionalAddress(Json.Text(camera.Connection,"localIp"))},
                {"InnerCmdPort",Port(Json.Int(camera.Connection,"localCmdPort"))},{"InnerStreamPort",Port(Json.Int(camera.Connection,"localStreamPort"))},
                {"devNATType",Json.Int(camera.Connection,"netType")},{"ClientType",57},{"ClientVersion","5.1.3.0707"},
                {"MaxChannel",Json.Int(camera.Device,"channelNumber",camera.Channel)}
            };
        }
        static string OptionalAddress(string value){return String.IsNullOrEmpty(value)?"":Address(value);}
        static int Port(int value){if(value<0||value>65535)throw new InvalidDataException("Недопустимый порт сервера просмотра.");return value;}
        internal void SetVtm(object configuration) {
            string domain=Json.Text(configuration,"domain");
            if(String.IsNullOrWhiteSpace(domain))domain=Json.Text(configuration,"externalIp");
            if(String.IsNullOrWhiteSpace(domain))throw new InvalidDataException("Облако не сообщило адрес сервера видео для выбранного канала (VTM). Обновите список камер и повторите запуск.");
            int port=Json.Int(configuration,"port");
            if(port<1||port>65535)throw new InvalidDataException("Облако не сообщило допустимый порт сервера видео (VTM).");
            string address=Address(domain);
            Vtm=address;VtmPort=port;
        }
        internal object ServerParameters() {
            if(VtmPort<1||VtmPort>65535)throw new InvalidDataException("Не задан допустимый порт сервера видео (VTM).");
            return new Dictionary<string,object>{{"casIP",Address(Cas)},{"casPort",Port(CasPort)},{"vtmIP",Address(Vtm)},{"vtmPort",VtmPort},{"stunIP",Address(Stun)},{"stunPort",Port(StunPort)},{"tokenUrl",""},{"userid",UserId}};
        }
        public void Clear(){if(Tokens!=null)Array.Clear(Tokens,0,Tokens.Length);Tokens=null;}
    }
}
