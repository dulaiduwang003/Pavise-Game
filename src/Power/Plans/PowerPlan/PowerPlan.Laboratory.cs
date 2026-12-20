using System;
using System.Collections.Generic;
using Microsoft.Win32;

namespace PaviseApp
{
    internal static partial class PowerPlan
    {
        // 实验室处理器修改与普通电源计划所有者共用同一把锁
        internal static object LaboratoryGate { get { return lk; } }
#if PAVISE_SELFTEST
        internal static Func<bool> LaboratoryRestoreForTest;
#endif
        private static bool RestoreLaboratoryBeforeCoreChange()
        {
#if PAVISE_SELFTEST || PAVISE_PERFLAB
            // 隔离测试未注入实验室后端时 跳过原生电源访问
#if PAVISE_SELFTEST
            if (LaboratoryRestoreForTest != null) return LaboratoryRestoreForTest();
#endif
            return true;
#else
            return LaboratoryPower.Restore();
#endif
        }
        private static bool LaboratoryHasResidue
        {
            get
            {
#if PAVISE_SELFTEST || PAVISE_PERFLAB
                return false;
#else
                return LaboratoryPower.HasResidue;
#endif
            }
        }

        internal sealed class NativeLaboratoryPower : ILaboratoryPowerPlatform, ILaboratoryCurrentPowerPlatform
        {
            public long Now { get { return checked((long)Native.GetTickCount64() * TimeSpan.TicksPerMillisecond); } }
            public bool OnAc { get { return Native.ConfirmedAcPower(); } }
            public Guid ActivePlan() { return Current() ?? Guid.Empty; }
            public string DeviceIdentity
            {
                get
                {
                    // Windows 标准计划 GUID 会在不同电脑重复 不能使用简短的显示签名判断归属
                    try
                    {
                        using (RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                        using (RegistryKey key = machine.OpenSubKey("SOFTWARE\\Microsoft\\Cryptography"))
                        {
                            Guid value;
                            return key != null && Guid.TryParse(key.GetValue("MachineGuid", null) as string, out value)
                                && value != Guid.Empty ? value.ToString("N") : null;
                        }
                    }
                    catch { return null; }
                }
            }
            public int PlanStatus(Guid scheme)
            {
                List<Guid> schemes;
                if (!TryEnumerateSchemes(out schemes)) return -1;
                return schemes.Contains(scheme) ? 1 : 0;
            }
            public Guid ActiveManagedPlan()
            {
                ManagedPolicyRecord record;
                if (!AutomaticSelection || !active || !ReadManagedPolicy(out record) || record == null
                    || Current() != record.Plan || !ManagedPlans.IsOwned(record.Plan)) return Guid.Empty;
                return record.Plan;
            }
            public int OwnerStatus(Guid scheme)
            {
                int status = PlanStatus(scheme);
                if (status != 1) return status;
                return ManagedPlans.IsOwned(scheme) ? 1 : -1;
            }
            public uint? Read(Guid scheme, Guid setting)
            { uint value; return ReadAc(scheme, SubProcessor, setting, out value) ? (uint?)value : null; }
            public bool Write(Guid scheme, Guid setting, uint value)
            { return WriteAc(scheme, SubProcessor, setting, value); }
            public bool Flush(Guid scheme)
            {
                Guid? current = Current();
                if (!current.HasValue) return false;
                if (current.Value != scheme) return true;
                // 用户已主动离开的计划 不能有意再切回
                Guid? confirmed = Current();
                return confirmed.HasValue && (confirmed.Value != scheme || Set(scheme) && Current() == scheme);
            }
            public bool Load(out string receipt) { return Settings.TryLoadStr(LaboratoryPower.ReceiptKey, out receipt); }
            public bool Save(string receipt) { return Settings.SaveStrDurable(LaboratoryPower.ReceiptKey, receipt); }
        }
    }
}
