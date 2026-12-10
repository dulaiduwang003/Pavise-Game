using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    // 旧版视觉效果精简 用 SystemParametersInfo 关掉桌面动画 记录的目标是效果名 值是 0/1
    internal sealed class RetiredVisualEffects : RetiredAction
    {
        private sealed class Effect
        {
            internal readonly string Name;
            internal readonly uint Get, Set;
            internal readonly bool UiParam, Animation;

            internal Effect(string name, uint get, uint set, bool uiParam = false, bool animation = false)
            {
                Name = name; Get = get; Set = set; UiParam = uiParam; Animation = animation;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AnimationInfo
        {
            internal uint Size;
            internal int MinAnimate;
        }

        private static readonly Effect[] Effects =
        {
            new Effect("WindowAnimation", 72u, 73u, false, true),
            new Effect("ClientAnimation", 4162u, 4163u),
            new Effect("MenuAnimation", 4098u, 4099u),
            new Effect("ComboAnimation", 4100u, 4101u),
            new Effect("ListSmoothScroll", 4102u, 4103u),
            new Effect("SelectionFade", 4116u, 4117u),
            new Effect("TooltipAnimation", 4118u, 4119u),
            new Effect("CursorShadow", 4122u, 4123u),
            new Effect("DropShadow", 4132u, 4133u),
            new Effect("DragFullWindows", 38u, 37u, true)
        };

        // 写入用户配置并广播 旧版只广播不落盘 恢复要保证重启后也是原值
        private const uint UpdateAndBroadcast = 3u;

        internal RetiredVisualEffects() : base("MatchVisualEffectsV1", "视觉效果精简", "Reduced visual effects") { }

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        private static extern bool SpiAnimation(uint action, uint param, ref AnimationInfo value, uint flags);

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        private static extern bool SpiGet(uint action, uint param, ref int value, uint flags);

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        private static extern bool SpiSet(uint action, uint param, IntPtr value, uint flags);

        internal override bool AcceptsTarget(string target)
        {
            return Find(target) != null;
        }

        private static Effect Find(string target)
        {
            foreach (Effect effect in Effects)
                if (effect.Name == target) return effect;
            return null;
        }

        internal override string Read(string target)
        {
#if PAVISE_SELFTEST
            throw new InvalidOperationException("Unmocked visual effect read");
#else
            Effect effect = Find(target);
            int value = 0;
            bool ok;
            if (effect.Animation)
            {
                var info = new AnimationInfo { Size = (uint)Marshal.SizeOf(typeof(AnimationInfo)) };
                ok = SpiAnimation(effect.Get, info.Size, ref info, 0u);
                value = info.MinAnimate;
            }
            else ok = SpiGet(effect.Get, 0u, ref value, 0u);
            if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot read desktop effect: " + target);
            return value != 0 ? "1" : "0";
#endif
        }

        internal override bool Write(string target, string value)
        {
#if PAVISE_SELFTEST
            throw new InvalidOperationException("Unmocked visual effect write");
#else
            Effect effect = Find(target);
            if (value != "0" && value != "1") return false;
            int on = value == "1" ? 1 : 0;
            if (effect.Animation)
            {
                var info = new AnimationInfo { Size = (uint)Marshal.SizeOf(typeof(AnimationInfo)), MinAnimate = on };
                return SpiAnimation(effect.Set, info.Size, ref info, UpdateAndBroadcast);
            }
            return SpiSet(effect.Set, effect.UiParam ? (uint)on : 0u, effect.UiParam ? IntPtr.Zero : new IntPtr(on), UpdateAndBroadcast);
#endif
        }
    }
}
