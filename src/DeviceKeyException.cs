using System;

namespace VisionDesk {
    public sealed class DeviceKeyException : InvalidOperationException {
        public readonly string Reason;
        internal bool CanRefresh {get{return Reason=="mismatch"||Reason=="invalid-verifier"||Reason=="invalid-status";}}
        public DeviceKeyException(string reason,string message):base(message){Reason=reason;}
    }
}
