using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace PaviseApp
{
    internal sealed class IrqPolicyValues
    {
        internal bool Exists;
        internal int? Policy;
        internal ulong? Mask;

        internal static IrqPolicyValues Read(RegistryKey key)
        {
            var values = new IrqPolicyValues { Exists = key != null };
            if (key == null) return values;
            foreach (string name in key.GetValueNames())
            {
                if (string.Equals(name, "DevicePolicy", StringComparison.OrdinalIgnoreCase))
                {
                    if (key.GetValueKind(name) != RegistryValueKind.DWord) throw new InvalidDataException(name);
                    values.Policy = (int)key.GetValue(name);
                }
                if (string.Equals(name, "AssignmentSetOverride", StringComparison.OrdinalIgnoreCase))
                {
                    var bytes = key.GetValue(name) as byte[];
                    if (key.GetValueKind(name) != RegistryValueKind.Binary || bytes == null || bytes.Length != 8)
                        throw new InvalidDataException(name);
                    values.Mask = BitConverter.ToUInt64(bytes, 0);
                }
            }
            return values;
        }

        internal bool Same(IrqPolicyValues other)
        {
            return other != null && Exists == other.Exists && Policy == other.Policy && Mask == other.Mask;
        }

        internal static IrqPolicyValues Pin(ulong mask)
        {
            return new IrqPolicyValues { Exists = true, Policy = 4, Mask = mask };
        }
    }

    internal sealed class IrqBackup
    {
        internal string Id, Boot, Service, Version;
        internal ulong Target;
        internal IrqPolicyValues Original;

        internal bool Matches(IrqEndpoint endpoint)
        {
            var d = endpoint.Device;
            return Id == endpoint.Id && d.Service == Service && d.DriverVersion == Version && d.ConfigurationKnown
                && d.IsPinned && d.Mask == Target;
        }

        internal string Encode()
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(1);
                writer.Write(Id);
                writer.Write(Boot);
                writer.Write(Service);
                writer.Write(Version);
                writer.Write(Target);
                writer.Write(Original.Exists);
                writer.Write(Original.Policy.HasValue);
                if (Original.Policy.HasValue) writer.Write(Original.Policy.Value);
                writer.Write(Original.Mask.HasValue);
                if (Original.Mask.HasValue) writer.Write(Original.Mask.Value);
                writer.Flush();
                var bytes = stream.ToArray();
                using (var sha = SHA256.Create())
                    return Convert.ToBase64String(bytes) + "." + Convert.ToBase64String(sha.ComputeHash(bytes));
            }
        }

        internal static IrqBackup Decode(string id, string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 8192 || text.IndexOf('.') < 0) throw new InvalidDataException("IRQ backup");
            var bytes = Convert.FromBase64String(text.Substring(0, text.IndexOf('.')));
            using (var reader = new BinaryReader(new MemoryStream(bytes)))
            {
                if (reader.ReadInt32() != 1) throw new InvalidDataException("IRQ backup version");
                var backup = new IrqBackup { Id = reader.ReadString(), Boot = reader.ReadString(),
                    Service = reader.ReadString(), Version = reader.ReadString(), Target = reader.ReadUInt64(),
                    Original = new IrqPolicyValues { Exists = reader.ReadBoolean() } };
                if (reader.ReadBoolean()) backup.Original.Policy = reader.ReadInt32();
                if (reader.ReadBoolean()) backup.Original.Mask = reader.ReadUInt64();
                if ((id != null && id != backup.Id) || !BootSessionIdentity.Valid(backup.Boot) || backup.Target == 0 ||
                    !IrqPolicy.ValidId(backup.Id) || backup.Encode() != text)
                    throw new InvalidDataException("IRQ backup identity or checksum");
                return backup;
            }
        }
    }

    // All production paths are rooted here. No registry path, value name or backup
    // contents are accepted from an MCP caller. Restore never creates a device instance.
    internal sealed class IrqPolicyStore
    {
        private const string PolicyKey = "Affinity Policy";
        private const string Suffix = @"\Device Parameters\Interrupt Management";
        private const string Journal = @"SOFTWARE\Pavise\DeviceInterruptsV1";
        private readonly RegistryKey hive;
        private readonly string prefix;
        private readonly string journal;

        internal IrqPolicyStore()
        {
            hive = Registry.LocalMachine;
            prefix = @"SYSTEM\CurrentControlSet\Enum\";
            journal = Journal;
        }

#if PAVISE_IRQ_CHECKS
        internal IrqPolicyStore(string testRoot)
        {
            if (!testRoot.StartsWith(@"Software\PaviseIrqTest-", StringComparison.Ordinal)) throw new ArgumentException();
            hive = Registry.CurrentUser;
            prefix = testRoot + @"\Enum\";
            journal = testRoot + @"\Journal";
        }
        internal Action<string> Fault;
#endif

        internal static bool Pending
        {
            get
            {
                try { using (var key = Registry.LocalMachine.OpenSubKey(Journal)) return key != null && key.ValueCount > 0; }
                catch { return true; }
            }
        }

        private static string Name(string id)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(id.ToUpperInvariant()))).Replace("-", "");
        }

        internal IrqBackup Backup(string id)
        {
            using (var key = hive.OpenSubKey(journal))
            {
                if (key == null) return null;
                string name = Name(id);
                if (!Array.Exists(key.GetValueNames(), n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))) return null;
                if (key.GetValueKind(name) != RegistryValueKind.String) throw new InvalidDataException("IRQ backup type");
                return IrqBackup.Decode(id, key.GetValue(name) as string);
            }
        }

        internal string[] PendingIds()
        {
            using (var key = hive.OpenSubKey(journal))
            {
                if (key == null) return new string[0];
                string[] names = key.GetValueNames();
                for (int i = 0; i < names.Length; i++)
                {
                    string id = IrqBackup.Decode(null, key.GetValue(names[i]) as string).Id;
                    if (Name(id) != names[i]) throw new InvalidDataException("IRQ backup key");
                    names[i] = id;
                }
                return names;
            }
        }

        private void JournalWrite(IrqBackup backup, bool remove)
        {
            using (var key = hive.CreateSubKey(journal))
            {
                if (remove)
                {
                    RequireBackup(backup);
                    key.DeleteValue(Name(backup.Id), true);
                }
                else
                {
                    if (Backup(backup.Id) != null) throw new IOException("IRQ backup exists");
                    key.SetValue(Name(backup.Id), backup.Encode(), RegistryValueKind.String);
                }
                key.Flush();
            }
            if (!remove) RequireBackup(backup);
            else if (Backup(backup.Id) != null) throw new IOException("IRQ backup deletion");
        }

        private void RequireBackup(IrqBackup expected)
        {
            var actual = Backup(expected.Id);
            if (actual == null || actual.Encode() != expected.Encode()) throw new IOException("IRQ backup changed");
        }

        private RegistryKey Device(string id, bool writable)
        {
            if (!IrqPolicy.ValidId(id)) throw new InvalidDataException("PCI instance");
            RegistryKey key = hive.OpenSubKey(prefix + id + Suffix, writable);
            if (key == null) throw new IOException(Lang.Text("设备已移除或无法访问", "Device is absent or inaccessible"));
            return key;
        }

        internal IrqPolicyValues Read(string id)
        {
            using (var parent = Device(id, false))
            using (var key = parent.OpenSubKey(PolicyKey))
                return IrqPolicyValues.Read(key);
        }

        internal void Change(IrqBackup backup, bool restore)
        {
#if PAVISE_SELFTEST
            if (hive == Registry.LocalMachine) throw new InvalidOperationException("Hardware writes disabled in tests");
#endif
            var pinned = IrqPolicyValues.Pin(backup.Target);
            var before = restore ? pinned : backup.Original;
            var after = restore ? backup.Original : pinned;
            if (restore)
            {
                RequireBackup(backup);
                if (after.Same(Read(backup.Id))) { JournalWrite(backup, true); return; }
            }
            if (!before.Same(Read(backup.Id))) throw new IOException(Lang.Text("配置已由外部更改", "External configuration change"));
            if (!restore) JournalWrite(backup, false);
            bool committed = false;
            try
            {
                Exchange(backup.Id, before, after);
                committed = true;
#if PAVISE_IRQ_CHECKS
                if (Fault != null) Fault("after-commit");
#endif
                if (!after.Same(Read(backup.Id))) throw new IOException("IRQ readback");
            }
            catch (Exception failure)
            {
                try
                {
                    // A failed restore leaves a retryable receipt. Never overwrite a third-party change.
                    if (!restore)
                    {
                        if (committed) Exchange(backup.Id, after, before);
                        if (!before.Same(Read(backup.Id))) throw new IOException("IRQ rollback readback");
                        JournalWrite(backup, true);
                    }
                }
                catch (Exception rollback)
                {
                    throw new IOException(Lang.Text("回滚未核实，保留备份。", "Rollback unconfirmed, backup retained. ")
                        + failure.Message + " / " + rollback.Message, failure);
                }
                throw;
            }
            if (restore) JournalWrite(backup, true);
        }

        // KTM commits both values together. No fallback to two independent writes.
        private void Exchange(string id, IrqPolicyValues before, IrqPolicyValues after)
        {
            using (var parent = Device(id, true))
            using (var tx = CreateTransaction(IntPtr.Zero, IntPtr.Zero, 0, 0, 0, 5000, null))
            {
                if (tx.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
                SafeRegistryHandle handle;
                int disposition;
                int rc = RegCreateKeyTransactedW(parent.Handle, PolicyKey, 0, null, 0, 0x2001F,
                    IntPtr.Zero, out handle, out disposition, tx, IntPtr.Zero);
                if (rc != 0) throw new Win32Exception(rc);
                using (var key = RegistryKey.FromHandle(handle))
                {
                    var current = IrqPolicyValues.Read(key);
                    current.Exists = disposition == 2;
                    if (!before.Same(current)) throw new IOException("IRQ configuration changed since preview");
                    if (after.Mask.HasValue) key.SetValue("AssignmentSetOverride", BitConverter.GetBytes(after.Mask.Value), RegistryValueKind.Binary);
                    else key.DeleteValue("AssignmentSetOverride", false);
#if PAVISE_IRQ_CHECKS
                    if (Fault != null) Fault("between-values");
#endif
                    if (after.Policy.HasValue) key.SetValue("DevicePolicy", after.Policy.Value, RegistryValueKind.DWord);
                    else key.DeleteValue("DevicePolicy", false);
                    if (after.Exists && !after.Same(IrqPolicyValues.Read(key))) throw new IOException("IRQ staged readback");
                    if (!after.Exists && (key.ValueCount != 0 || key.SubKeyCount != 0)) throw new IOException("IRQ key contains external settings");
                }
                if (!after.Exists)
                {
                    rc = RegDeleteKeyTransactedW(parent.Handle, PolicyKey, 0, 0, tx, IntPtr.Zero);
                    if (rc != 0) throw new Win32Exception(rc);
                }
                if (!CommitTransaction(tx)) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }

        [DllImport("ktmw32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern SafeFileHandle CreateTransaction(IntPtr attrs, IntPtr id, int options, int isolation,
            int flags, int timeout, string description);
        [DllImport("ktmw32.dll", SetLastError = true)]
        private static extern bool CommitTransaction(SafeFileHandle transaction);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int RegCreateKeyTransactedW(SafeRegistryHandle key, string name, int reserved, string cls,
            int options, int access, IntPtr security, out SafeRegistryHandle result, out int disposition, SafeFileHandle tx, IntPtr extended);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int RegDeleteKeyTransactedW(SafeRegistryHandle key, string name, int access,
            int reserved, SafeFileHandle tx, IntPtr extended);
    }
}
