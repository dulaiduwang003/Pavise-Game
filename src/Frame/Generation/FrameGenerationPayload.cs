using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Threading;

namespace PaviseApp
{
    internal static class FrameGenerationPayload
    {
        internal const string ResourceName = "Pavise.FrameGeneration.Helper.exe";
        private const string FileName = "PaviseFrameGen.exe";
        private static readonly object sync = new object();
        // 验证后一直持有只读句柄 直到本进程退出 覆盖调用方启动 helper 的时间
        private static FileStream verifiedImage;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string existing, string destination, uint flags);

        internal static string GetExecutablePath()
        {
            lock (sync)
            {
                if (verifiedImage != null) return verifiedImage.Name;
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                using (Stream embedded = typeof(FrameGenerationPayload).Assembly.GetManifestResourceStream(ResourceName))
                {
                    if (embedded == null) throw new InvalidDataException("The frame-generation component is missing.");
                    bool elevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
                    string parent = Environment.GetFolderPath(elevated ? Environment.SpecialFolder.ProgramFiles : Environment.SpecialFolder.LocalApplicationData);
                    if (string.IsNullOrEmpty(parent) || !Path.IsPathRooted(parent)) throw new IOException("The component cache is unavailable.");
                    string cache = EnsureDirectory(parent, elevated ? "PaviseFrameGeneration" : "PaviseAuto", elevated);
                    cache = EnsureDirectory(cache, elevated ? identity.User.Value : "FrameGeneration", elevated);
                    verifiedImage = OpenImage(embedded, cache, elevated);
                    return verifiedImage.Name;
                }
            }
        }

        // 各进程写各自的临时文件 用 MoveFileEx 在同一目录原子发布或修复损坏文件
        internal static FileStream OpenImage(Stream embedded, string cache, bool elevated)
        {
            long length = embedded.Length;
            if (length <= 0) throw new InvalidDataException("The embedded component is empty.");
            embedded.Position = 0;
            string hash;
            using (SHA256 sha = SHA256.Create()) hash = Hash(sha, embedded);
            string folder = EnsureDirectory(cache, hash, elevated);
            string target = Path.Combine(folder, FileName);
            FileStream verified = OpenVerified(target, length, hash, elevated);
            if (verified != null) return verified;

            string temporary = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (FileStream output = elevated
                    ? new FileStream(temporary, FileMode.CreateNew, FileSystemRights.FullControl,
                        FileShare.None, 8192, FileOptions.None, ProtectedFileSecurity())
                    : new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    embedded.Position = 0;
                    embedded.CopyTo(output);
                    output.Flush(true);
                }
                // REPLACE_EXISTING 加 WRITE_THROUGH 另一个进程可能已验证并持有目标
                for (int attempt = 0; ; ++attempt)
                {
                    bool published = MoveFileEx(temporary, target, 0x1 | 0x8);
                    int error = published ? 0 : Marshal.GetLastWin32Error();
                    verified = OpenVerified(target, length, hash, elevated);
                    if (verified != null) return verified;
                    if (published) throw new InvalidDataException("Frame-generation component verification failed.");
                    // 并发修复时 另一个进程可能暂时持有正在核验的损坏文件
                    if (attempt >= 12 || (error != 5 && error != 32 && error != 33))
                        throw new Win32Exception(error, "Cannot publish the verified frame-generation component.");
                    Thread.Sleep(25);
                }
            }
            finally
            {
                try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        private static FileStream OpenVerified(string path, long length, string expectedHash, bool elevated)
        {
            NoReparse.CheckPath(path);
            FileStream stream;
            try { stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
            catch (FileNotFoundException) { return null; }
            try
            {
                if (elevated) CheckProtected(File.GetAccessControl(path));
                using (SHA256 sha = SHA256.Create())
                    if (stream.Length != length || Hash(sha, stream) != expectedHash) return null;
                FileStream result = stream;
                stream = null;
                return result;
            }
            finally { if (stream != null) stream.Dispose(); }
        }

        private static string Hash(SHA256 sha, Stream stream)
        {
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        private static string EnsureDirectory(string parent, string name, bool elevated)
        {
            string path = Path.Combine(parent, name);
            NoReparse.CheckPath(path);
            if (elevated)
            {
                var security = new DirectorySecurity();
                // 所有者是管理员组 普通用户只能读取和执行 父目录不给缓存带入可写 ACE
                security.SetSecurityDescriptorSddlForm("O:BAD:P(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)(A;OICI;GRGX;;;BU)");
                Directory.CreateDirectory(path, security);
                CheckProtected(Directory.GetAccessControl(path));
            }
            else Directory.CreateDirectory(path);
            NoReparse.CheckPath(path);
            return path;
        }

        private static FileSecurity ProtectedFileSecurity()
        {
            var security = new FileSecurity();
            security.SetSecurityDescriptorSddlForm("O:BAD:P(A;;FA;;;BA)(A;;FA;;;SY)(A;;GRGX;;;BU)");
            return security;
        }

        private static void CheckProtected(FileSystemSecurity security)
        {
            var owner = (SecurityIdentifier)security.GetOwner(typeof(SecurityIdentifier));
            if (!Trusted(owner) || !security.AreAccessRulesProtected)
                throw new UnauthorizedAccessException("The frame-generation cache has an unexpected owner or inherited permissions.");
            // GR 和 GX 也可能被 Windows 映射成具体的读和执行权限
            const uint genericReadExecute = 0xA0000000;
            uint readExecute = genericReadExecute | (uint)(FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize);
            foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            {
                if (rule.AccessControlType == AccessControlType.Allow && !Trusted((SecurityIdentifier)rule.IdentityReference)
                    && ((uint)rule.FileSystemRights & ~readExecute) != 0)
                    throw new UnauthorizedAccessException("The frame-generation cache may be written by an unprivileged account.");
            }
            // 缺少 DACL 时 Windows 视为不受限制
            var raw = new RawSecurityDescriptor(security.GetSecurityDescriptorBinaryForm(), 0);
            if (raw.DiscretionaryAcl == null || raw.DiscretionaryAcl.Count == 0)
                throw new UnauthorizedAccessException("The frame-generation cache has no approved access rules.");
        }

        private static bool Trusted(SecurityIdentifier sid)
        {
            return sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || sid.IsWellKnown(WellKnownSidType.LocalSystemSid);
        }
    }
}
