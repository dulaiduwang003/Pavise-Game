using System;
using System.IO;

namespace PaviseApp
{
    internal static class NoReparse
    {
#if PAVISE_SELFTEST
        internal static string ProfileRootForTest;
#endif

        private static string ProfileRoot
        {
            get
            {
#if PAVISE_SELFTEST
                if (ProfileRootForTest != null) return ProfileRootForTest;
#endif
                return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            }
        }

        internal static string Parent(string path)
        {
            string parent = Path.GetDirectoryName(path);
            return IsProfileRoot(parent) ? null : parent;
        }

        private static bool IsProfileRoot(string path)
        {
            string profile = ProfileRoot;
            return !string.IsNullOrEmpty(path) && !string.IsNullOrEmpty(profile)
                && string.Equals(path.TrimEnd('\\', '/'), profile.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }

        internal static void CheckPath(string path)
        {
            string fullPath = Path.GetFullPath(path);
            while (!string.IsNullOrEmpty(fullPath))
            {
                if ((File.Exists(fullPath) || Directory.Exists(fullPath)) && (File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new InvalidDataException("Path crosses a reparse point");
                }
                fullPath = Parent(fullPath);
            }
        }

        internal static byte[] ReadBytes(string path, int maximum)
        {
            CheckPath(path);
            using (FileStream fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (fileStream.Length > maximum)
                {
                    throw new InvalidDataException("File too large");
                }
                byte[] rawBytes = new byte[(int)fileStream.Length];
                int bytesValue;
                for (int i = 0; i < rawBytes.Length; i += bytesValue)
                {
                    bytesValue = fileStream.Read(rawBytes, i, rawBytes.Length - i);
                    if (bytesValue <= 0)
                    {
                        throw new EndOfStreamException();
                    }
                }
                return rawBytes;
            }
        }
    }
}
