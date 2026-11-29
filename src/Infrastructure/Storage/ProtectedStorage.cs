using System;
using System.Collections.Generic;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace PaviseApp
{
    // 回执 日志 游戏库都在用户可写的位置 管理员进程恢复时又信任它们 同账户的普通进程能篡改或用链接重定向写入
    // 程序清单要求管理员 所有写入方都已提权 所以原地收紧 管理员和 SYSTEM 可写 本用户只读
    // 注册表键普通进程删不掉也改不了名 目录能被普通进程整体改名换成假的 靠受保护注册表里的标记识别
    internal static class ProtectedStorage
    {
        internal const string MarkerName = "StorageProtectedV1";

        private const string RegistryPath = "Software\\PaviseAuto";

        private static readonly List<string> report = new List<string>();

        private static readonly SecurityIdentifier LocalSystem = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);

        private static readonly SecurityIdentifier Administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

        // OWNER RIGHTS 文件属主默认能改权限 这条把属主的隐含权限限制为只读
        private static readonly SecurityIdentifier OwnerRights = new SecurityIdentifier("S-1-3-4");

        private const RegistryRights RegistryWriteMask = RegistryRights.SetValue | RegistryRights.CreateSubKey | RegistryRights.CreateLink
            | RegistryRights.Delete | RegistryRights.ChangePermissions | RegistryRights.TakeOwnership;

        private const FileSystemRights FileWriteMask = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteExtendedAttributes
            | FileSystemRights.WriteAttributes | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
            | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

        // 启动时调用 日志还没就绪 结果先攒着 由 FlushReport 写出
        internal static void SecureAtStartup(string dataDir)
        {
#if PAVISE_SELFTEST
            return;
#else
            SecurityIdentifier user;
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent()) user = identity.User;
            }
            catch (Exception error)
            {
                Note(false, "无法读取当前用户身份 存储未加锁 " + error.GetType().Name, "Current user identity unavailable; storage not locked " + error.GetType().Name);
                return;
            }
            bool marked;
            if (!SecureRegistry(user, out marked)) return;
            List<string> dirs = new List<string>();
            if (IsDedicatedDataDirectory(dataDir)) dirs.Add(Path.GetFullPath(dataDir));
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(local))
            {
                string localData = Path.Combine(local, "PaviseAuto");
                if (Directory.Exists(localData)) dirs.Add(localData);
            }
            bool allSecured = true;
            foreach (string dir in dirs) allSecured &= SecureDirectory(dir, user, marked);
            if (allSecured && !marked) SetMarker();
#endif
        }

        internal static void FlushReport()
        {
            string[] lines;
            lock (report) { lines = report.ToArray(); report.Clear(); }
            foreach (string line in lines)
            {
                if (line.StartsWith("W", StringComparison.Ordinal)) Logger.Warn(line.Substring(1));
                else Logger.Info(line.Substring(1));
            }
        }

        private static void Note(bool info, string chinese, string english)
        {
            lock (report) report.Add((info ? "I" : "W") + Logger.Text(chinese, english));
        }

        // 只锁 Pavise 专用目录 自定义或异常路径不动
        internal static bool IsDedicatedDataDirectory(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return false;
            string name = Path.GetFileName(Path.GetFullPath(dir).TrimEnd('\\', '/'));
            return string.Equals(name, "PaviseAuto", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "PaviseAuto.Data", StringComparison.OrdinalIgnoreCase);
        }

        private static bool SecureRegistry(SecurityIdentifier user, out bool marked)
        {
            marked = false;
            try
            {
                using (RegistryKey created = Registry.CurrentUser.CreateSubKey(RegistryPath)) { }
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegistryPath, RegistryKeyPermissionCheck.ReadWriteSubTree,
                    RegistryRights.ReadKey | RegistryRights.ChangePermissions | RegistryRights.TakeOwnership))
                {
                    if (key == null) throw new IOException("settings key unavailable");
                    marked = string.Equals(key.GetValue(MarkerName) as string, "1", StringComparison.Ordinal);
                    if (RegistryProtected(key.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner))) return true;
                    RegistrySecurity security = new RegistrySecurity();
                    security.SetOwner(Administrators);
                    security.SetAccessRuleProtection(true, false);
                    security.AddAccessRule(new RegistryAccessRule(LocalSystem, RegistryRights.FullControl, InheritanceFlags.ContainerInherit, PropagationFlags.None, AccessControlType.Allow));
                    security.AddAccessRule(new RegistryAccessRule(Administrators, RegistryRights.FullControl, InheritanceFlags.ContainerInherit, PropagationFlags.None, AccessControlType.Allow));
                    security.AddAccessRule(new RegistryAccessRule(user, RegistryRights.ReadKey, InheritanceFlags.ContainerInherit, PropagationFlags.None, AccessControlType.Allow));
                    security.AddAccessRule(new RegistryAccessRule(OwnerRights, RegistryRights.ReadKey, InheritanceFlags.ContainerInherit, PropagationFlags.None, AccessControlType.Allow));
                    key.SetAccessControl(security);
                    if (!RegistryProtected(key.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner)))
                        throw new IOException("settings key protection did not verify");
                }
                Note(true, "设置注册表已加锁 仅管理员可写", "Settings registry locked to administrator writes");
                return true;
            }
            catch (Exception error)
            {
                Note(false, "设置注册表加锁失败 保持原状 " + error.GetType().Name, "Settings registry lock failed; left unchanged " + error.GetType().Name);
                return false;
            }
        }

        private static void SetMarker()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegistryPath, true))
                    if (key != null) key.SetValue(MarkerName, "1", RegistryValueKind.String);
            }
            catch
            {
            }
        }

        private static bool SecureDirectory(string dir, SecurityIdentifier user, bool marked)
        {
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                bool redirected = (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0;
                if (!redirected && DirectoryProtected(Directory.GetAccessControl(dir, AccessControlSections.Access | AccessControlSections.Owner))) return true;
                // 已加过锁的目录变回可写或成了链接 说明被整体替换 里面的回执不能拿来做管理员恢复 移到一边
                // 重置后新建的空目录没有可信问题 直接加锁
                bool empty = !redirected && Directory.GetFileSystemEntries(dir).Length == 0;
                if (redirected || (marked && !empty))
                {
                    string aside = dir + ".untrusted-" + DateTime.Now.ToString("yyyyMMddHHmmss");
                    Directory.Move(dir, aside);
                    Directory.CreateDirectory(dir);
                    Note(false, "数据目录被替换过 已移到 " + aside + " 并新建空目录", "Data directory was replaced; moved to " + aside + " and recreated empty");
                }
                DirectorySecurity security = new DirectorySecurity();
                security.SetOwner(Administrators);
                security.SetAccessRuleProtection(true, false);
                InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                security.AddAccessRule(new FileSystemAccessRule(LocalSystem, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
                security.AddAccessRule(new FileSystemAccessRule(Administrators, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
                security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize, inherit, PropagationFlags.None, AccessControlType.Allow));
                security.AddAccessRule(new FileSystemAccessRule(OwnerRights, FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize, inherit, PropagationFlags.None, AccessControlType.Allow));
                Directory.SetAccessControl(dir, security);
                if (!DirectoryProtected(Directory.GetAccessControl(dir, AccessControlSections.Access | AccessControlSections.Owner)))
                    throw new IOException("data directory protection did not verify");
                Note(true, "数据目录已加锁 仅管理员可写 " + dir, "Data directory locked to administrator writes " + dir);
                return true;
            }
            catch (Exception error)
            {
                Note(false, "数据目录加锁失败 保持原状 " + dir + " " + error.GetType().Name, "Data directory lock failed; left unchanged " + dir + " " + error.GetType().Name);
                return false;
            }
        }

        private static bool Trusted(IdentityReference identity)
        {
            return identity.Equals(LocalSystem) || identity.Equals(Administrators);
        }

        internal static bool RegistryProtected(RegistrySecurity security)
        {
            IdentityReference owner = security.GetOwner(typeof(SecurityIdentifier));
            if (owner == null || !Trusted(owner) || !security.AreAccessRulesProtected) return false;
            foreach (RegistryAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                if (rule.AccessControlType == AccessControlType.Allow && !Trusted(rule.IdentityReference) && (rule.RegistryRights & RegistryWriteMask) != 0) return false;
            return true;
        }

        internal static bool DirectoryProtected(DirectorySecurity security)
        {
            IdentityReference owner = security.GetOwner(typeof(SecurityIdentifier));
            if (owner == null || !Trusted(owner) || !security.AreAccessRulesProtected) return false;
            bool ownerLimited = false;
            foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            {
                if (rule.AccessControlType != AccessControlType.Allow) continue;
                if (rule.IdentityReference.Equals(OwnerRights)) ownerLimited = true;
                if (!Trusted(rule.IdentityReference) && (rule.FileSystemRights & FileWriteMask) != 0) return false;
            }
            return ownerLimited;
        }
    }
}
