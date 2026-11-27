using System;

namespace VisionDesk {
    public sealed class DeviceKeyException : InvalidOperationException {
        public readonly string Reason;
        public DeviceKeyException(string reason,string message):base(message){Reason=reason;}
    }
}
