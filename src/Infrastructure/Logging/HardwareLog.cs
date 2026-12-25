using System;
using System.Collections.Generic;
using System.Globalization;
using System.Management;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PaviseApp
{
    internal static class HardwareLog
    {
        private sealed class MemoryFacts
        {
            internal ulong Capacity;
            internal int Modules;
            internal string Type;
            internal int ConfiguredSpeed;
            internal int RatedSpeed;
            internal string PartNumbers;
        }

        private static readonly object gate = new object();
        private static MemoryFacts memory;

        internal static void WriteInBackground()
        {
            try { ThreadPool.QueueUserWorkItem(delegate { Write(); }); }
            catch { }
        }

        internal static void Write()
        {
            lock (gate)
            {
                Attempt(WriteSystem);
                Attempt(WriteMachine);
                Attempt(WriteProcessor);
                Attempt(WriteMemory);
                Attempt(WriteGraphics);
                Attempt(WriteDisplays);
            }
        }

        private static void Attempt(Action write)
        {
            try { write(); }
            catch (Exception error)
            {
                Logger.Info(Logger.Format("电脑配置 有一项读取失败：{0}", "PC configuration: one item could not be read: {0}", error.GetType().Name));
            }
        }

        private static string Unknown { get { return Logger.Text("未知", "unknown"); } }

        private static void WriteSystem()
        {
            Logger.Info(Logger.Format("电脑配置 系统：{0}；{1} 位", "PC configuration, system: {0}; {1}-bit",
                SystemAudit.WindowsText(), Environment.Is64BitOperatingSystem ? 64 : 32));
        }

        private static void WriteMachine()
        {
            string machine = "", board = "";
            using (RegistryKey bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS"))
            {
                if (bios != null)
                {
                    machine = Join(bios.GetValue("SystemManufacturer") as string, bios.GetValue("SystemProductName") as string);
                    board = Join(bios.GetValue("BaseBoardManufacturer") as string, bios.GetValue("BaseBoardProduct") as string);
                }
            }
            BatteryChargeStatus battery = SystemInformation.PowerStatus.BatteryChargeStatus;
            string batteryText = battery == BatteryChargeStatus.Unknown ? Unknown
                : (battery & BatteryChargeStatus.NoSystemBattery) != 0 ? Logger.Text("无", "none") : Logger.Text("有", "present");
            Logger.Info(Logger.Format("电脑配置 机型：{0}；主板：{1}；电池：{2}", "PC configuration, model: {0}; motherboard: {1}; battery: {2}",
                OrUnknown(machine), OrUnknown(board), batteryText));
        }

        private static void WriteProcessor()
        {
            string name = "";
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                if (key != null) name = Clean(key.GetValue("ProcessorNameString") as string);
            bool confirmed = CoreMatrix.TopologyCountsConfirmed;
            int threaded = 0, performance = 0, efficient = 0;
            ulong[] cores = confirmed ? CpuTopology.PhysicalCoreMasks() : new ulong[0];
            foreach (ulong core in cores)
            {
                if (CpuTopology.CountSetBits(core) > 1) threaded++;
                if ((core & CpuTopology.PerfMask) != 0) performance++;
                if ((core & CpuTopology.EffMask) != 0) efficient++;
            }
            Logger.Info(Logger.Format("电脑配置 处理器：{0}；{1} 物理核 {2} 逻辑核；超线程：{3}",
                "PC configuration, CPU: {0}; {1} physical cores, {2} logical CPUs; SMT: {3}",
                OrUnknown(name), confirmed ? cores.Length.ToString(CultureInfo.InvariantCulture) : Unknown, Environment.ProcessorCount,
                !confirmed ? Unknown : threaded > 0 ? Logger.Text("有", "present") : Logger.Text("没有或已关闭", "none or off")));
            if (confirmed && CpuTopology.Hybrid && CpuTopology.CoreTypesConfirmed)
                Logger.Info(Logger.Format("电脑配置 核心类型：性能核 {0} 个，能效核 {1} 个",
                    "PC configuration, core types: {0} performance cores, {1} efficiency cores", performance, efficient));
        }

        private static void WriteMemory()
        {
            if (memory == null) memory = ReadMemory();
            MemoryFacts facts = memory;
            if (facts == null)
            {
                Logger.Info(Logger.Text("电脑配置 内存：未读到", "PC configuration, memory: not read"));
                return;
            }
            Logger.Info(Logger.Format("电脑配置 内存：{0} {1}；{2} 条；当前 {3}；模块报告 {4}；型号：{5}",
                "PC configuration, memory: {0} {1}; {2} modules; running at {3}; modules report {4}; part numbers: {5}",
                Capacity(facts.Capacity), facts.Type ?? Unknown, facts.Modules, Speed(facts.ConfiguredSpeed), Speed(facts.RatedSpeed), OrUnknown(facts.PartNumbers)));
        }

        private static MemoryFacts ReadMemory()
        {
            var facts = new MemoryFacts();
            var parts = new List<string>();
            var options = new EnumerationOptions { Timeout = TimeSpan.FromSeconds(5), ReturnImmediately = false, Rewindable = false };
            try
            {
                using (var searcher = new ManagementObjectSearcher(new ManagementScope("\\\\.\\root\\cimv2"),
                    new ObjectQuery("SELECT Capacity, SMBIOSMemoryType, ConfiguredClockSpeed, Speed, PartNumber FROM Win32_PhysicalMemory"), options))
                using (ManagementObjectCollection modules = searcher.Get())
                    foreach (ManagementObject module in modules)
                        using (module)
                        {
                            facts.Modules++;
                            facts.Capacity += Convert.ToUInt64(module["Capacity"] ?? 0UL, CultureInfo.InvariantCulture);
                            if (facts.Type == null)
                                facts.Type = OverviewTelemetryReader.MemoryTypeName(Convert.ToInt32(module["SMBIOSMemoryType"] ?? 0, CultureInfo.InvariantCulture));
                            facts.ConfiguredSpeed = Slowest(facts.ConfiguredSpeed, Convert.ToInt32(module["ConfiguredClockSpeed"] ?? 0, CultureInfo.InvariantCulture));
                            facts.RatedSpeed = Slowest(facts.RatedSpeed, Convert.ToInt32(module["Speed"] ?? 0, CultureInfo.InvariantCulture));
                            string part = Clean(module["PartNumber"] as string);
                            if (part.Length > 0 && !parts.Contains(part)) parts.Add(part);
                        }
            }
            catch (ManagementException) { return null; }
            facts.PartNumbers = string.Join(", ", parts.ToArray());
            return facts.Modules > 0 ? facts : null;
        }

        private static void WriteGraphics()
        {
            GpuAdapter[] adapters = GpuInventory.Adapters();
            if (adapters.Length == 0)
            {
                Logger.Info(Logger.Text("电脑配置 显卡：未读到", "PC configuration, GPU: not read"));
                return;
            }
            Dictionary<string, HashSet<string>> drivers = AiTuningHardwareReport.ReadDriverVersions();
            for (int i = 0; i < adapters.Length; i++)
            {
                GpuAdapter gpu = adapters[i];
                string id = GpuInventory.VenDevKey(gpu.HardwareId), driver = "";
                HashSet<string> versions;
                if (id != null && drivers.TryGetValue(id, out versions)) driver = string.Join(" / ", versions);
                Logger.Info(Logger.Format("电脑配置 显卡 {0}：{1}；{2}；显存 {3}；驱动 {4}；{5}",
                    "PC configuration, GPU {0}: {1}; {2}; video memory {3}; driver {4}; {5}", i + 1, OrUnknown(Clean(gpu.Name)),
                    !gpu.IntegratedKnown ? Logger.Text("类型未确认", "type unconfirmed") : gpu.Integrated ? Logger.Text("核显", "integrated") : Logger.Text("独显", "discrete"),
                    Capacity(gpu.VideoMemoryBytes > 0 ? (ulong)gpu.VideoMemoryBytes : 0), OrUnknown(driver), id ?? Unknown));
            }
        }

        private static void WriteDisplays()
        {
            Screen[] screens = Screen.AllScreens;
            for (int i = 0; i < screens.Length; i++)
            {
                int width, height, current, best;
                if (!DisplayGuard.TryReadMode(screens[i].DeviceName, out width, out height, out current, out best)) continue;
                Logger.Info(Logger.Format("电脑配置 显示器 {0}：{1}×{2}；当前 {3} Hz；此分辨率最高 {4} Hz；{5}",
                    "PC configuration, display {0}: {1}×{2}; running at {3} Hz; up to {4} Hz at this resolution; {5}",
                    i + 1, width, height, current, best, screens[i].Primary ? Logger.Text("主屏", "primary") : Logger.Text("副屏", "secondary")));
            }
        }

        private static int Slowest(int current, int value)
        { return value <= 0 ? current : current <= 0 ? value : Math.Min(current, value); }

        private static string Speed(int value)
        { return value > 0 ? value.ToString(CultureInfo.InvariantCulture) + " MT/s" : Unknown; }

        private static string Capacity(ulong bytes)
        { return bytes > 0 ? (bytes / 1073741824.0).ToString("0.#", CultureInfo.InvariantCulture) + " GB" : Unknown; }

        private static string OrUnknown(string value)
        { return string.IsNullOrEmpty(value) ? Unknown : value; }

        private static string Join(string first, string second)
        { return (Clean(first) + " " + Clean(second)).Trim(); }

        private static string Clean(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            string text = string.Join(" ", value.Split(new[] { ' ', '\t', '\r', '\n', '\0' }, StringSplitOptions.RemoveEmptyEntries));
            if (text.Length > 120) text = text.Substring(0, 120);
            string[] placeholders = { "To be filled by O.E.M.", "Default string", "System manufacturer", "System Product Name", "Not Applicable", "O.E.M.", "None", "Unknown" };
            foreach (string placeholder in placeholders)
                if (string.Equals(text, placeholder, StringComparison.OrdinalIgnoreCase)) return "";
            return text;
        }
    }
}
