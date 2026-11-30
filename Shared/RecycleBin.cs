using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace FullscreenKit
{
    /// <summary>
    /// The Windows Recycle Bin of the user that is logged in: where it lives on each drive, the original names of the
    /// items in it ($R items are described by their $I companion), and sending things to it.
    /// </summary>
    public static class RecycleBin
    {
        public static string UserSid()
        {
            try { return WindowsIdentity.GetCurrent().User.Value; } catch { return null; }
        }

        /// <summary>"X:\$Recycle.Bin\&lt;user sid&gt;" for every drive that has one.</summary>
        public static List<string> UserFolders()
        {
            var list = new List<string>();
            var sid = UserSid();
            if (sid == null) return list;
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady) continue;
                    var p = Path.Combine(d.RootDirectory.FullName, "$Recycle.Bin", sid);
                    if (Directory.Exists(p)) list.Add(p);
                }
                catch { }
            }
            return list;
        }

        public static bool IsInBin(string path)
        {
            return path != null && path.IndexOf("\\$Recycle.Bin\\", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsBinRoot(string path)
        {
            var sid = UserSid();
            if (path == null || sid == null) return false;
            return path.TrimEnd('\\').EndsWith("\\$Recycle.Bin\\" + sid, StringComparison.OrdinalIgnoreCase);
        }

        static string CompanionOf(string rPath)
        {
            var name = Path.GetFileName(rPath.TrimEnd('\\'));
            if (name == null || !name.StartsWith("$R", StringComparison.OrdinalIgnoreCase)) return null;
            return Path.Combine(Path.GetDirectoryName(rPath.TrimEnd('\\')), "$I" + name.Substring(2));
        }

        /// <summary>Reads the $I file of a $R item: original path, deletion time and size.</summary>
        public static bool TryInfo(string rPath, out string originalPath, out DateTime deleted)
        {
            originalPath = null; deleted = DateTime.MinValue;
            try
            {
                var iPath = CompanionOf(rPath);
                if (iPath == null || !File.Exists(iPath)) return false;
                var b = File.ReadAllBytes(iPath);
                if (b.Length < 28) return false;

                long version = BitConverter.ToInt64(b, 0);
                deleted = DateTime.FromFileTime(BitConverter.ToInt64(b, 16));
                string text;
                if (version == 2)
                {
                    int chars = BitConverter.ToInt32(b, 24);
                    int bytes = Math.Max(0, Math.Min(chars * 2, b.Length - 28));
                    text = Encoding.Unicode.GetString(b, 28, bytes);
                }
                else text = Encoding.Unicode.GetString(b, 24, b.Length - 24);

                originalPath = text.TrimEnd('\0');
                return !string.IsNullOrEmpty(originalPath);
            }
            catch { return false; }
        }

        /// <summary>The name the item had before it was deleted (items outside the bin keep their name).</summary>
        public static string DisplayName(string path, string fallback)
        {
            if (!IsInBin(path)) return fallback;
            string original; DateTime when;
            return TryInfo(path, out original, out when) ? Path.GetFileName(original) : fallback;
        }

        public static string Describe(string path)
        {
            string original; DateTime when;
            if (!TryInfo(path, out original, out when)) return null;
            return "was " + original + "  ·  deleted " + when.ToString("d MMM yyyy, HH:mm");
        }

        /// <summary>Removes the $I file of a $R item that was taken out of the bin or deleted for good.</summary>
        public static void DeleteCompanion(string rPath)
        {
            try { var i = CompanionOf(rPath); if (i != null && File.Exists(i)) File.Delete(i); } catch { }
        }
    }

    /// <summary>SHFileOperation: sends to the Recycle Bin and warns (instead of silently deleting) when it can't.</summary>
    internal static class RecycleNative
    {
        const uint FO_DELETE = 3;
        const ushort FOF_SILENT = 0x0004, FOF_NOCONFIRMATION = 0x0010, FOF_ALLOWUNDO = 0x0040,
                     FOF_NOERRORUI = 0x0400, FOF_WANTNUKEWARNING = 0x4000;

        // the 32-bit header packs this structure to 1 byte, the 64-bit one doesn't
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
        struct Op32
        {
            public IntPtr hwnd; public uint wFunc;
            [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
            [MarshalAs(UnmanagedType.LPWStr)] public string pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpszProgressTitle;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Op64
        {
            public IntPtr hwnd; public uint wFunc;
            [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
            [MarshalAs(UnmanagedType.LPWStr)] public string pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
        static extern int Shfo32(ref Op32 op);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
        static extern int Shfo64(ref Op64 op);

        /// <summary>0 = done. aborted = Windows asked (the item can't go to the bin) and the answer was No.</summary>
        public static int Recycle(string path, out bool aborted)
        {
            ushort flags = (ushort)(FOF_SILENT | FOF_NOCONFIRMATION | FOF_ALLOWUNDO | FOF_NOERRORUI | FOF_WANTNUKEWARNING);
            var from = path + "\0"; // the list must end with two nulls, the marshaller adds the second
            if (IntPtr.Size == 8)
            {
                var op = new Op64 { wFunc = FO_DELETE, pFrom = from, fFlags = flags };
                int rc = Shfo64(ref op);
                aborted = op.fAnyOperationsAborted;
                return rc;
            }
            else
            {
                var op = new Op32 { wFunc = FO_DELETE, pFrom = from, fFlags = flags };
                int rc = Shfo32(ref op);
                aborted = op.fAnyOperationsAborted;
                return rc;
            }
        }
    }
}
