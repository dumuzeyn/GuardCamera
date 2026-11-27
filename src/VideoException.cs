using System;

namespace VisionDesk {
    // Only structured, non-secret information crosses the diagnostic boundary.
    public sealed class VideoException : InvalidOperationException {
        public readonly string Operation;
        public readonly int SdkCode;
        public readonly int Result;
        public VideoException(string operation,int code,int result)
            :base(Describe(code)+" Код SDK: "+code+".") {Operation=operation;SdkCode=code;Result=result;}
        internal static string Describe(int code) {
            switch(code) {
                case 26106:case 6106:return "Устройство не отдало видео выбранного канала. Причина может относиться к самому каналу или выбранному потоку HD/SD. Проверяются оба потока; при повторном отказе проверка выполняется реже.";
                case 2012:return "Видеодвижок не принял код регистратора. Проверьте его в разделе «Устройства» и обновите список.";
                case 2018:return "Не переданы допустимые адрес и порт сервера видео (VTM). Обновите список камер и повторите запуск.";
                case 2001:return "Видеодвижок не смог получить разрешение на поток у сервера устройства.";
                case 2002:return "Видеодвижок не смог получить токен просмотра.";
                case 2004:return "Не удалось запустить воспроизведение. Попробуйте другой поток: основной (HD) или дополнительный (SD).";
                case 2021:case 2025:case 2027:case 2054:return "Сервер не передал видео за отведённое время. Проверьте, что регистратор доступен в мобильном приложении.";
                case 2022:case 2606:return "Сервер отклонил токен просмотра. Нажмите «Запуск», чтобы получить новое разрешение.";
                case 2044:case 2611:return "У аккаунта нет разрешения на просмотр этого канала.";
                case 2049:case 2615:return "Регистратор отклонил номер канала. Обновите список камер и выберите доступный канал.";
                case 2050:case 2651:case 3053:case 5451:case 25451:return "Регистратор не поддерживает выбранный поток. Переключите основной (HD) или дополнительный (SD).";
                case 2052:return "Адрес сервера устройства устарел. Обновите список камер.";
                case 2053:case 2654:return "Срок предоставленного доступа к камере истёк.";
                case 2058:case 2059:return "Не получен токен просмотра. Повторите запуск кнопкой «Запуск».";
                case 2604:return "Регистратор не в сети. Проверьте его подключение к интернету.";
                case 2610:return "Достигнут предел одновременных подключений к регистратору. Закройте лишние просмотры.";
                case 2029:return "Видеодвижок не смог расшифровать видеопоток.";
                case 300001:return "Видеобиблиотека не смогла разобрать ответ облака. Требуется проверить совместимость адреса платформы и способа авторизации видео.";
                case 300002:return "Видеобиблиотека получила ответ облака в неподдерживаемом формате.";
                case 310002:return "Токен видеобиблиотеки недействителен или истёк. Сессия входа и токен видео могут различаться.";
                case 200006:return "Видеобиблиотека отклонила код шифрования устройства.";
                default:return "Видеобиблиотека отклонила операцию.";
            }
        }
        internal static bool CanTryMain(uint code,CameraStream stream){return stream==CameraStream.Sub&&(code==26106||code==6106||code==25451||code==5451||code==2651);}
        internal static bool CanTryOther(uint code){return code==26106||code==6106||code==25451||code==5451||code==2651;}
        public string Diagnostic {get{return "sdk operation: "+Operation+" | sdk code: "+SdkCode+" | result: "+Result;}}
    }
}
