using System;
using System.Globalization;
using System.IO;

namespace PaviseApp
{
    // 旧版后台 NVIDIA 渲染限帧 写在驱动的逐程序配置里 目标是程序路径 值是帧数或 absent
    internal sealed class RetiredNvBackgroundFps : RetiredAction
    {
        private const uint SettingFrlFpsBackground = 277041174u;

        internal RetiredNvBackgroundFps() : base("AutoBackgroundFpsV1", "后台 NVIDIA 渲染限帧", "NVIDIA background rendering cap") { }

        internal override bool AcceptsTarget(string target)
        {
            return !string.IsNullOrEmpty(target) && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        }

        internal override string Read(string target)
        {
#if PAVISE_SELFTEST
            throw new InvalidOperationException("Unmocked NVIDIA read");
#else
            return WithProfile(target, delegate(IntPtr session, IntPtr profile)
            {
                uint value;
                int found = NvApi.TryGetDword(session, profile, SettingFrlFpsBackground, out value);
                if (found < 0) throw new RetiredActionUnavailable("NVIDIA setting unavailable");
                return found == 0 ? "absent" : value.ToString(CultureInfo.InvariantCulture);
            });
#endif
        }

        internal override bool Write(string target, string value)
        {
#if PAVISE_SELFTEST
            throw new InvalidOperationException("Unmocked NVIDIA write");
#else
            uint frames = 0;
            if (value != "absent" && !uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out frames)) return false;
            return WithProfile(target, delegate(IntPtr session, IntPtr profile)
            {
                bool written = value == "absent"
                    ? NvApi.DeleteSetting(session, profile, SettingFrlFpsBackground)
                    : NvApi.SetDword(session, profile, SettingFrlFpsBackground, frames);
                return written && NvApi.SaveSession(session);
            });
#endif
        }

        private static T WithProfile<T>(string target, Func<IntPtr, IntPtr, T> work)
        {
            if (!NvApi.Available) throw new RetiredActionUnavailable("NVIDIA unavailable");
            using (GameNvNativeGate.Enter())
            {
                IntPtr session;
                if (!NvApi.TryOpenSession(out session)) throw new RetiredActionUnavailable("NVIDIA session unavailable");
                try
                {
                    IntPtr profile;
                    if (!NvApi.FindOrCreateAppProfile(session, Path.GetFileName(target), out profile))
                        throw new RetiredActionUnavailable("NVIDIA profile unavailable");
                    return work(session, profile);
                }
                finally { NvApi.CloseSession(session); }
            }
        }
    }
}
