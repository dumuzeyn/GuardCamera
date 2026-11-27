using System;
using System.IO;

namespace VisionDesk {
    internal static class NativeSdk {
        public static string FindInstalled() {
            foreach(string root in new[]{Environment.GetEnvironmentVariable("ProgramW6432"),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)}) {
                if(String.IsNullOrEmpty(root))continue;
                string path=Path.Combine(root,"Guarding Vision Station","Guarding Vision","Guarding Vision Client");
                if(File.Exists(Path.Combine(path,"NetStream.dll")))return path;
            }
            return "";
        }
    }
}
