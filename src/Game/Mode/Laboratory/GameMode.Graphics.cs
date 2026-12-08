using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private void PreStageDriverTuning(List<GameProfile> copy, string armedName)
        {
            if (stopping || benchRunActive || (sessionRecoveryCaptured && sessionRecoveryRoutes != null && !sessionRecoveryRoutes.Complete))
            {
                return;
            }
            GameProfile armed = null;
            foreach (GameProfile item in copy)
            {
                if (string.Equals(item.Name, armedName, StringComparison.OrdinalIgnoreCase))
                {
                    armed = item;
                    break;
                }
            }
            if (armed == null || !PreStageAllowed(armed))
            {
                return;
            }
            string path = armed.ExecutablePath;
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            PolicySnapshot policySnapshot;
            try
            {
                policySnapshot = PolicyResolver.For(armed);
            }
            catch
            {
                return;
            }
            NvGamePlan plan = AutomaticPreStagePlan(policySnapshot, Native.OnAcPower());
            QueuePreStagedNvPlan(armed, path, plan);
        }
        // 驱动设置须在游戏启动前写入 普通档案只预写有渲染记录的登记 exe
        // 持 sync 时不读文件 只核对记录本身
        private bool PreStageAllowed(GameProfile profile, bool readFile = true)
        {
            RendererObservationStore store = rendererObservations;
            return profile.ForceTrigger || (store != null && (readFile ? store.HasUnchangedRecord(profile.Id, profile.ExecutablePath)
                : store.Knows(profile.Id, profile.ExecutablePath)));
        }
    }
}
