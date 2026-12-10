using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace PaviseApp
{
    // 蓝天 (Clevo) 双态低噪风道控制器
    // 仅在用户主动开启「笔记本厂商性能模式」且本机核验为蓝天 InsydeDCHU 时按需生效，
    // 复用 ClevoPerformanceController 的 DriverStore 安全加载、3 秒超时工作线程与崩溃标记保护。
    // - 智能日常态（未玩游戏）：动态记录原电源方案并切至 Windows 内置平衡方案 + EC 安静档 + 低速常转微风曲线（不完全停转防积热、前台流畅不卡顿）
    // - 游戏会话态：保留原生智能模式切屏前台豁免语义，自动切至温和高效游戏风道曲线（抑制原厂 60C 满转噪音，>=90C 强制满转保护）
    // - 退出 / 休眠 / 关守护 / 异常崩溃：持久残留标记保障下次启动自愈，无条件归还主板 EC 自动风扇并恢复原电源方案
    internal static class ClevoSmartSilentController
    {
        private enum ThermalProfile
        {
            Off = 0,
            SmartQuiet = 1,
            GameQuietPerf = 2,
            ManualCompetitive = 3
        }

        // Windows 全版本固定内置「平衡」电源方案 GUID；原方案动态读取保存，绝不硬编码特定机型 GUID
        private static readonly Guid BalancedScheme = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e");

        internal const string FanOverrideKey = "ClevoFanOverrideV1";

        private static readonly object stateLock = new object();
        private static Timer fanTimer;
        private static int timerTickBusy;
        private static bool initialized;
        private static bool hardwareSupported;
        private static ThermalProfile activeProfile = ThermalProfile.Off;
        private static bool fanOverrideActive;
        private static int lastAppliedPct = -1;
        private static Guid savedPowerScheme = Guid.Empty;
        private static bool powerEventHooked;

        internal static bool HasFanResidue
        {
            get
            {
                try { return Settings.LoadStr(FanOverrideKey, "") == "1"; }
                catch { return false; }
            }
        }

        [DllImport("powrprof.dll")]
        private static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

        [DllImport("powrprof.dll")]
        private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr hMem);

        private static void EnsureInitializedLocked()
        {
            if (initialized) return;
            if (!Settings.LoadCached(LaptopPerfMode.PreferenceKey, false) && !HasFanResidue) return;
            initialized = true;
            hardwareSupported = ClevoPerformanceController.IsHardwareAvailable();
            if (hardwareSupported && !powerEventHooked)
            {
                powerEventHooked = true;
                try { SystemEvents.PowerModeChanged += OnPowerModeChanged; }
                catch { }
            }
        }

        private static void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e != null && e.Mode == PowerModes.Suspend)
            {
                ShutdownRestore();
            }
        }

        internal static void HealFromCrash()
        {
#if !PAVISE_SELFTEST
            if (!HasFanResidue) return;
            lock (stateLock)
            {
                try
                {
                    if (ClevoPerformanceController.RestoreAutoFan())
                    {
                        Settings.SaveStr(FanOverrideKey, "");
                        Logger.Info(() => Logger.Text("蓝天风道自愈：检测到上次未归还风扇控制，已恢复主板自动温控", "Clevo fan crash recovery: restored firmware automatic fan control"));
                    }
                }
                catch { }
            }
#endif
        }

        internal static void UpdateState(bool guardEnabled, bool smartSelected, bool gameActive, bool shuttingDown)
        {
#if PAVISE_SELFTEST
            return;
#else
            bool featureEnabled = Settings.LoadCached(LaptopPerfMode.PreferenceKey, false);
            if (shuttingDown || !guardEnabled || !featureEnabled)
            {
                if (activeProfile != ThermalProfile.Off || fanOverrideActive || HasFanResidue)
                {
                    ShutdownRestore();
                }
                return;
            }

            ThermalProfile target;
            if (gameActive)
            {
                target = ThermalProfile.GameQuietPerf;
            }
            else if (smartSelected)
            {
                // 等待上一局 EC 档位快照结清后再进入日常安静态，避免与退局恢复竞争 EC
                if (LaptopPerfMode.HasResidue) return;
                target = ThermalProfile.SmartQuiet;
            }
            else
            {
                target = ThermalProfile.ManualCompetitive;
            }

            if (initialized && !hardwareSupported) return;
            if (target == activeProfile && fanOverrideActive) return;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    ApplyProfile(target);
                }
                catch
                {
                    ShutdownRestore();
                }
            });
#endif
        }

        internal static void OnGameSessionStarting()
        {
#if !PAVISE_SELFTEST
            if (!Settings.LoadCached(LaptopPerfMode.PreferenceKey, false)) return;
            if (initialized && !hardwareSupported) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    ApplyProfile(ThermalProfile.GameQuietPerf);
                }
                catch
                {
                    ShutdownRestore();
                }
            });
#endif
        }

        internal static void ShutdownRestore()
        {
#if !PAVISE_SELFTEST
            lock (stateLock)
            {
                activeProfile = ThermalProfile.Off;
                StopTimerLocked();
                SafeReleaseFanLocked();
                RestoreSavedSchemeLocked();
            }
#endif
        }

        private static void ApplyProfile(ThermalProfile target)
        {
            lock (stateLock)
            {
                EnsureInitializedLocked();
                if (!hardwareSupported) return;
                if (target == ThermalProfile.Off)
                {
                    activeProfile = ThermalProfile.Off;
                    StopTimerLocked();
                    SafeReleaseFanLocked();
                    RestoreSavedSchemeLocked();
                    return;
                }

                ThermalProfile previous = activeProfile;
                activeProfile = target;

                if (target == ThermalProfile.SmartQuiet && previous != ThermalProfile.SmartQuiet)
                {
                    try
                    {
                        int curMode;
                        if (ClevoPerformanceController.Read(out curMode) && curMode != ClevoPerformanceController.ModeQuiet)
                        {
                            ClevoPerformanceController.Write(ClevoPerformanceController.ModeQuiet);
                        }
                        Guid currentScheme;
                        if (savedPowerScheme == Guid.Empty && TryGetActiveScheme(out currentScheme) && currentScheme != BalancedScheme)
                        {
                            savedPowerScheme = currentScheme;
                        }
                        TryActivateScheme(BalancedScheme);
                        Logger.Info(() => Logger.Text("蓝天智能静音：平衡电源 + 安静档 + 低噪常转微风", "Clevo smart silent: Balanced + Quiet EC + ultra-quiet low-RPM fan curve"));
                    }
                    catch { }
                }
                else if (target == ThermalProfile.ManualCompetitive && previous == ThermalProfile.SmartQuiet)
                {
                    try
                    {
                        int curMode;
                        if (ClevoPerformanceController.Read(out curMode) && curMode != ClevoPerformanceController.ModePerformance)
                        {
                            ClevoPerformanceController.Write(ClevoPerformanceController.ModePerformance);
                        }
                        RestoreSavedSchemeLocked();
                        Logger.Info(() => Logger.Text("蓝天控制：已切换至电竞常驻模式（性能档 + 低噪高效风道）", "Clevo control: switched to persistent competitive mode with quiet-perf fan curve"));
                    }
                    catch { }
                }
                else if (target == ThermalProfile.GameQuietPerf && previous != ThermalProfile.GameQuietPerf)
                {
                    Logger.Info(() => Logger.Text("蓝天游戏低噪散热：已启用温和高效游戏风扇曲线", "Clevo game quiet-perf cooling: smooth performance fan curve active"));
                }

                ApplyFanStepLocked();
                StartTimerLocked();
            }
        }

        private static void StartTimerLocked()
        {
            if (fanTimer == null)
            {
                fanTimer = new Timer(OnFanTimerTick, null, 2000, 2000);
            }
            else
            {
                fanTimer.Change(2000, 2000);
            }
        }

        private static void StopTimerLocked()
        {
            if (fanTimer != null)
            {
                try { fanTimer.Change(Timeout.Infinite, Timeout.Infinite); }
                catch { }
            }
        }

        private static void OnFanTimerTick(object state)
        {
            if (Interlocked.CompareExchange(ref timerTickBusy, 1, 0) != 0) return;
            try
            {
                lock (stateLock)
                {
                    if (activeProfile == ThermalProfile.Off || !hardwareSupported) return;
                    ApplyFanStepLocked();
                }
            }
            catch
            {
                ShutdownRestore();
            }
            finally
            {
                Interlocked.Exchange(ref timerTickBusy, 0);
            }
        }

        private static void ApplyFanStepLocked()
        {
            int cpuTemp, gpuTemp;
            if (!ClevoPerformanceController.TryReadTemps(out cpuTemp, out gpuTemp))
            {
                SafeReleaseFanLocked();
                return;
            }
            int hot = Math.Max(cpuTemp, gpuTemp);
            int targetPct = (activeProfile == ThermalProfile.SmartQuiet)
                ? ComputeSmartQuietDuty(hot)
                : ComputeGameQuietPerfDuty(hot);

            // 升速瞬时响应防积热；降速平滑缓降（每2秒最多降6%），消除忽大忽小噪音
            int finalPct = targetPct;
            if (lastAppliedPct >= 0 && targetPct < lastAppliedPct && hot < 88)
            {
                int floorPct = lastAppliedPct - 6;
                if (finalPct < floorPct) finalPct = floorPct;
            }
            if (hot >= 90) finalPct = 100;

            if (!fanOverrideActive)
            {
                try { Settings.SaveStr(FanOverrideKey, "1"); }
                catch { }
            }

            byte rawDuty = (byte)Math.Round(finalPct * 255.0 / 100.0);
            if (ClevoPerformanceController.TrySetFanDuty(rawDuty, rawDuty))
            {
                fanOverrideActive = true;
                lastAppliedPct = finalPct;
            }
            else
            {
                SafeReleaseFanLocked();
            }
        }

        // 日常智能静音曲线（低速常转不积热、几乎无声）：
        // <= 66C: 15% | 67..74C: 20% | 75..81C: 32% | 82..86C: 52% | 87..89C: 82% | >= 90C: 100%
        internal static int ComputeSmartQuietDuty(int tempC)
        {
            if (tempC <= 66) return 15;
            if (tempC <= 74) return 20;
            if (tempC <= 81) return 32;
            if (tempC <= 86) return 52;
            if (tempC <= 89) return 82;
            return 100;
        }

        // 游戏低噪高效曲线（抑制原厂 60C 满转噪音，同时高温足量散热保帧率）：
        // <= 68C: 35% | 69..76C: 48% | 77..82C: 62% | 83..87C: 78% | 88..89C: 94% | >= 90C: 100%
        internal static int ComputeGameQuietPerfDuty(int tempC)
        {
            if (tempC <= 68) return 35;
            if (tempC <= 76) return 48;
            if (tempC <= 82) return 62;
            if (tempC <= 87) return 78;
            if (tempC <= 89) return 94;
            return 100;
        }

        private static void SafeReleaseFanLocked()
        {
            if (!fanOverrideActive && !HasFanResidue) return;
            fanOverrideActive = false;
            lastAppliedPct = -1;
            try
            {
                if (ClevoPerformanceController.RestoreAutoFan())
                {
                    Settings.SaveStr(FanOverrideKey, "");
                }
            }
            catch { }
        }

        private static void RestoreSavedSchemeLocked()
        {
            if (savedPowerScheme == Guid.Empty) return;
            Guid toRestore = savedPowerScheme;
            savedPowerScheme = Guid.Empty;
            TryActivateScheme(toRestore);
        }

        private static void TryActivateScheme(Guid target)
        {
            try
            {
                Guid current;
                if (TryGetActiveScheme(out current) && current == target) return;
                Guid copy = target;
                PowerSetActiveScheme(IntPtr.Zero, ref copy);
            }
            catch { }
        }

        private static bool TryGetActiveScheme(out Guid scheme)
        {
            scheme = Guid.Empty;
            IntPtr ptr;
            if (PowerGetActiveScheme(IntPtr.Zero, out ptr) != 0 || ptr == IntPtr.Zero) return false;
            try
            {
                scheme = (Guid)Marshal.PtrToStructure(ptr, typeof(Guid));
                return true;
            }
            finally
            {
                LocalFree(ptr);
            }
        }
    }
}
