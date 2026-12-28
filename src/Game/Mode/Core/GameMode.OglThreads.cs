using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private static readonly string[] NvOpenGlModules = { "nvoglv64.dll", "nvoglv32.dll" };

        private static readonly string[] OpenGlRuntime = { "opengl32.dll" };

        private static readonly string[] VulkanRuntime = { "vulkan-1.dll" };

        private const long OglDetectDelayTicks = 20L * TimeSpan.TicksPerSecond;

        private int oglDetectPid;

        private long oglDetectCreation;

        private long oglDetectDue;

        private bool oglDetectDone;

        private int oglKeptPending;

        private string keptOglLibrary = "";

        private void StepOglThreadDetect()
        {
            int pid;
            long creation;
            string path;
            lock (sync)
            {
                GameDetection detection = activeDetection;
                if (detection == null || detection.Profile == null || string.IsNullOrEmpty(detection.Profile.ExecutablePath)
                    || !detection.RendererCandidateSelected || detection.RendererSafetyOnly || detection.RendererPid <= 0) return;
                pid = detection.RendererPid;
                creation = detection.RendererCreation;
                path = detection.Profile.ExecutablePath;
            }
            long now = DateTime.UtcNow.Ticks;
            if (pid != oglDetectPid || creation != oglDetectCreation)
            {
                oglDetectPid = pid;
                oglDetectCreation = creation;
                oglDetectDue = now + OglDetectDelayTicks;
                oglDetectDone = false;
                return;
            }
            if (oglDetectDone || now < oglDetectDue) return;
            oglDetectDone = true;
            if (NvDrsTweaks.IsOglKept(path) || !Native.ProcessHasAnyModule(pid, NvOpenGlModules)
                || !Native.ProcessHasAnyModule(pid, OpenGlRuntime) || Native.ProcessHasAnyModule(pid, VulkanRuntime)) return;
            if (!NvDrsTweaks.DriverAvailable() || !NvDrsTweaks.KeepOgl(path)) return;
            Interlocked.Exchange(ref oglKeptPending, 1);
            string name = Path.GetFileName(path);
            Logger.Info(Logger.Format("识别到 NVIDIA OpenGL 游戏：{0}，退出后开启驱动线程优化，下次启动生效", "NVIDIA OpenGL game detected: {0}; driver threaded optimization turns on after exit and applies on next launch", name));
        }

        private void QueueOglSyncAfterSessionLocked()
        {
            if (Interlocked.Exchange(ref oglKeptPending, 0) != 0) QueueKeptNvSyncLocked(profiles);
        }

        private static string OglLibraryOf(IList<GameProfile> list)
        {
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (GameProfile profile in list)
            {
                if (profile == null || string.IsNullOrEmpty(profile.ExecutablePath)) continue;
                string name = Path.GetFileName(profile.ExecutablePath);
                if (string.IsNullOrEmpty(name) || !seen.Add(name)) continue;
                names.Add(name + "|" + profile.ExecutablePath);
            }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return string.Join("\n", names.ToArray());
        }

        private void SyncKeptOglThreads(string library, string busyActive, string busyArmed, string busyStaged)
        {
            var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in (library ?? "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int split = line.IndexOf('|');
                if (split > 0) paths[line.Substring(0, split)] = line.Substring(split + 1);
            }
            HashSet<string> kept = NvDrsTweaks.OglKeptExecutables();
            if (kept.Count == 0) return;
            foreach (string name in kept)
                if (!paths.ContainsKey(name) && NvDrsTweaks.ReleaseOgl(name))
                    Logger.Info(Logger.Format("NVIDIA OpenGL 驱动线程优化已还原：{0}", "NVIDIA OpenGL driver threaded optimization restored: {0}", name));
            if (!NvDrsTweaks.DriverAvailable()) return;
            foreach (string name in kept)
            {
                string path;
                if (!paths.TryGetValue(name, out path)) continue;
                if (!NvDrsTweaks.NeedsKeptOglWrite(path)) continue;
                if (string.Equals(name, busyActive, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, busyArmed, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, busyStaged, StringComparison.OrdinalIgnoreCase)
                    || !NvDrsTweaks.WriteKeptOgl(path)) Interlocked.Exchange(ref oglKeptPending, 1);
                else
                    Logger.Info(Logger.Format("NVIDIA OpenGL 驱动线程优化已开启：{0}，下次启动生效", "NVIDIA OpenGL driver threaded optimization on: {0}; applies on next launch", name));
            }
        }
    }
}
