using System;

namespace PaviseApp
{
    // 超频页和设备中断页默认隐藏 在设置里打开 只影响导航入口
    // 已应用的超频守护 崩溃恢复和中断恢复照常运行 需要确认的事项等页面重新显示时再处理
    internal static class PageVisibility
    {
        internal const string OverclockKey = "ShowOverclockPageV1";
        internal const string InterruptKey = "ShowInterruptPageV1";
        internal const string MigratedKey = "PageVisibilityMigratedV1";

        internal static event Action Changed;

        internal static bool Overclock { get { return Settings.Load(OverclockKey, false); } }

        internal static bool Interrupts { get { return Settings.Load(InterruptKey, false); } }

        internal static string KeyOf(PageId page)
        {
            return page == PageId.Graphics ? OverclockKey : page == PageId.Interrupt ? InterruptKey : null;
        }

        internal static bool Shown(int page)
        {
            string key = KeyOf((PageId)page);
            return key == null || Settings.Load(key, false);
        }

        internal static bool Set(PageId page, bool shown)
        {
            string key = KeyOf(page);
            if (key == null) return false;
            if (!Settings.Save(key, shown) || Settings.Load(key, !shown) != shown) return false;
            Action changed = Changed;
            if (changed != null) changed();
            return true;
        }

        // 升级时只核对一次 已有超频配置或已应用超频 已有中断分配记录的老用户自动打开对应页面
        internal static void MigrateOnce(Func<bool> hasOverclock, Func<bool> hasInterrupts)
        {
            if (Settings.Load(MigratedKey, false)) return;
            bool oc = false, irq = false;
            try { oc = hasOverclock != null && hasOverclock(); } catch { oc = true; }
            try { irq = hasInterrupts != null && hasInterrupts(); } catch { irq = true; }
            if (oc && !Settings.Save(OverclockKey, true)) return;
            if (irq && !Settings.Save(InterruptKey, true)) return;
            Settings.Save(MigratedKey, true);
        }

        internal static bool HasOverclockState()
        {
            if (GpuOverclock.HasResidue || GpuOverclock.ApplyAtStartup || GpuOverclock.ActiveSlot != 0) return true;
            for (int slot = 1; slot <= GpuOverclock.SlotCount; slot++)
                if (!GpuOverclock.IsSlotFree(slot)) return true;
            return false;
        }

        internal static bool HasInterruptState()
        {
            return IrqPolicyStore.Pending;
        }
    }
}
