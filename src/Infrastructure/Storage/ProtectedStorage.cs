using System;
using System.Collections.Generic;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace PaviseApp
{
    // 早期测试版把数据目录和设置注册表锁成仅管理员可写 与线程绑定的恢复记录冲突 启动时识别这种锁并还原成继承的默认权限
    internal static class ProtectedStorage
    {
        internal const string MarkerName = "StorageProtectedV1";

        private const string RegistryPath = "Software\\PaviseAuto";

        private static readonly List<string> report = new List<string>();

        private static readonly SecurityIdentifier LocalSystem = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);

        private static readonly SecurityIdentifier Administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

        private static readonly SecurityIdentifier OwnerRights = new SecurityIdentifier("S-1-3-4");

        private const RegistryRights RegistryWriteMask = RegistryRights.SetValue | RegistryRights.CreateSubKey | RegistryRights.CreateLink
            | RegistryRights.Delete | RegistryRights.ChangePermissions | RegistryRights.TakeOwnership;

        private const FileSystemRights FileWriteMask = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteExtendedAttributes
            | FileSystemRights.WriteAttributes | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
            | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

        // 启动时调用 日志还没就绪 结果先攒着 由 FlushReport 写出
        internal static void ReleaseAtStartup(string dataDir)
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
                Note(false, "无法读取当前用户身份 存储锁未检查 " + error.GetType().Name, "Current user identity unavailable; storage lock not checked " + error.GetType().Name);
                return;
            }
            bool released = ReleaseRegistry(user);
            List<string> dirs = new List<string>();
            if (IsDedicatedDataDirectory(dataDir)) dirs.Add(Path.GetFullPath(dataDir));
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(local)) dirs.Add(Path.Combine(local, "PaviseAuto"));
            foreach (string dir in dirs) released &= ReleaseDirectory(dir, user);
            if (released) ClearMarker();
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

        internal static bool IsDedicatedDataDirectory(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return false;
            string name = Path.GetFileName(Path.GetFullPath(dir).TrimEnd('\\', '/'));
            return string.Equals(name, "PaviseAuto", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "PaviseAuto.Data", StringComparison.OrdinalIgnoreCase);
        }

        private static bool ReleaseRegistry(SecurityIdentifier user)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegistryPath, RegistryKeyPermissionCheck.ReadWriteSubTree,
                    RegistryRights.ReadKey | RegistryRights.ChangePermissions | RegistryRights.TakeOwnership))
                {
                    if (key == null) return true;
                    RegistrySecurity security = key.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
                    if (!RegistryProtected(security)) return true;
                    foreach (RegistryAccessRule rule in security.GetAccessRules(true, false, typeof(SecurityIdentifier)))
                        security.RemoveAccessRuleSpecific(rule);
                    security.SetAccessRuleProtection(false, false);
                    security.SetOwner(user);
                    key.SetAccessControl(security);
                    if (RegistryProtected(key.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner)))
                        throw new IOException("settings key release did not verify");
                }
                Note(true, "设置注册表已恢复默认权限", "Settings registry restored to default permissions");
                return true;
            }
            catch (Exception error)
            {
                Note(false, "设置注册表恢复默认权限失败 " + error.GetType().Name, "Settings registry permission restore failed " + error.GetType().Name);
                return false;
            }
        }

        private static void ClearMarker()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegistryPath, true))
                    if (key != null && key.GetValue(MarkerName) != null) key.DeleteValue(MarkerName, false);
            }
            catch
            {
            }
        }

        private static bool ReleaseDirectory(string dir, SecurityIdentifier user)
        {
            try
            {
                if (!Directory.Exists(dir) || (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) return true;
                DirectorySecurity security = Directory.GetAccessControl(dir, AccessControlSections.Access | AccessControlSections.Owner);
                if (!DirectoryProtected(security)) return true;
                foreach (FileSystemAccessRule rule in security.GetAccessRules(true, false, typeof(SecurityIdentifier)))
                    security.RemoveAccessRuleSpecific(rule);
                security.SetAccessRuleProtection(false, false);
                security.SetOwner(user);
                Directory.SetAccessControl(dir, security);
                if (DirectoryProtected(Directory.GetAccessControl(dir, AccessControlSections.Access | AccessControlSections.Owner)))
                    throw new IOException("data directory release did not verify");
                Note(true, "数据目录已恢复默认权限 " + dir, "Data directory restored to default permissions " + dir);
                return true;
            }
            catch (Exception error)
            {
                Note(false, "数据目录恢复默认权限失败 " + dir + " " + error.GetType().Name, "Data directory permission restore failed " + dir + " " + error.GetType().Name);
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
