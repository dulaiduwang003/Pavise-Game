using System;
using System.Text;
using Microsoft.Win32;

namespace PaviseApp
{
    // 一项按字段存的显卡偏好 读值 写值 和本方回执的存取 测试换成内存实现
    internal interface IGraphicsPreferenceStore
    {
        // 字段不存在时返回 null 值认不出时抛异常
        string ReadValue();

        bool WriteValue(string value);

        string LoadReceipt();

        bool SaveReceipt(string value);
    }

    // 回执只持有本次写入 原值和目标值都按字段存 null 表示原本没有这个字段 不表示系统默认值
    // 写之前先存准备回执 写到一半退出 下次照回执恢复 外部改过的值不覆盖
    internal sealed class GraphicsPreferenceTransaction
    {
        private readonly IGraphicsPreferenceStore store;

        private readonly object gate = new object();

        internal GraphicsPreferenceTransaction(IGraphicsPreferenceStore store)
        {
            this.store = store;
        }

        internal static string Receipt(string original, string applied, char phase)
        {
            return "G2|" + Pack(original) + "|" + Pack(applied) + "|" + phase;
        }

        private static string Transition(string original, string previous, string target)
        {
            return "G3|" + Pack(original) + "|" + Pack(previous) + "|" + Pack(target) + "|P";
        }

        private static string Pack(string value)
        {
            return value == null ? "-" : Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
        }

        private static string Unpack(string value)
        {
            return value == "-" ? null : Encoding.UTF8.GetString(Convert.FromBase64String(value));
        }

        private static bool Parse(string receipt, out string original, out string applied, out string previous, out char phase)
        {
            original = applied = previous = null;
            phase = '\0';
            try
            {
                string[] parts = receipt.Split('|');
                bool transition = parts.Length == 5 && parts[0] == "G3";
                if (!transition && (parts.Length != 4 || parts[0] != "G2")) return false;
                int phaseIndex = transition ? 4 : 3;
                if (parts[phaseIndex].Length != 1) return false;
                phase = parts[phaseIndex][0];
                if (phase != 'P' && phase != 'A' && phase != 'R' && phase != 'F') return false;
                original = Unpack(parts[1]);
                applied = Unpack(parts[transition ? 3 : 2]);
                previous = transition ? Unpack(parts[2]) : applied;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private bool Save(string value)
        {
            return store.SaveReceipt(value) && store.LoadReceipt() == value;
        }

        // 已经恢复或释放后 不能仅因后来的值又碰巧等于旧目标就重新接管
        private bool Finish(string original, string applied)
        {
            return Save(Receipt(original, applied, 'F')) && Save("");
        }

        internal bool Set(string target)
        {
            lock (gate)
            {
                try
                {
                    string receipt = store.LoadReceipt(), original = null, applied = null, previous = null;
                    char phase = '\0';
                    bool owned = receipt.Length != 0;
                    if (owned && !Parse(receipt, out original, out applied, out previous, out phase)) return false;
                    if (owned && phase == 'F')
                    {
                        if (!Save("")) return false;
                        owned = false;
                    }
                    string current = store.ReadValue();
                    if (owned && current != applied && current != previous && current != original)
                    {
                        // 外部改过后可以接受新的显式请求 但不能拿过时的原值覆盖外部值
                        if (!Finish(original, applied)) return false;
                        owned = false;
                    }
                    if (!owned) original = current;
                    if (current == target)
                    {
                        if (!owned) return true;
                        return current == original ? Finish(original, applied) : Save(Receipt(original, target, 'A'));
                    }
                    if (owned && target == original) return RestoreLocked();
                    string prepared = owned && current != original ? Transition(original, current, target) : Receipt(original, target, 'P');
                    if (!Save(prepared)) return false;
                    if (store.ReadValue() != current)
                    {
                        // 还没开始写 别人这时改了值 保留别人的值
                        Finish(original, target);
                        return false;
                    }
                    if (!store.WriteValue(target) || store.ReadValue() != target) return false;
                    return Save(Receipt(original, target, 'A'));
                }
                catch
                {
                    return false;
                }
            }
        }

        internal bool Restore()
        {
            lock (gate)
            {
                return RestoreLocked();
            }
        }

        private bool RestoreLocked()
        {
            try
            {
                string receipt = store.LoadReceipt();
                if (receipt.Length == 0) return true;
                string original, applied, previous;
                char phase;
                if (!Parse(receipt, out original, out applied, out previous, out phase)) return false;
                if (phase == 'F') return Save("");
                string current = store.ReadValue();
                if (current == original || (current != applied && current != previous)) return Finish(original, applied);
                string restoring = current;
                if (!Save(Receipt(original, restoring, 'R'))) return false;
                current = store.ReadValue();
                if (current != restoring) return Finish(original, restoring);
                if (!store.WriteValue(original) || store.ReadValue() != original) return false;
                return Finish(original, restoring);
            }
            catch
            {
                return false;
            }
        }
    }

    // 窗口化游戏优化 让窗口和无边框的 DX10/DX11 游戏改走翻转呈现 Windows 11 22H2 起才有 不写字段时系统默认开
    // 写在当前用户的 DirectX 全局显卡偏好里 只改 SwapEffectUpgradeEnable 这一项 同一个值里用户的其他字段原样保留
    // 开关直接写系统设置 退出 Pavise 不还原 卸载或清除数据时按回执还原到改动前
    internal sealed class WindowedOptimization
    {
        internal const string Field = "SwapEffectUpgradeEnable";

        internal const string ReceiptKey = "DirectXOwned_SwapEffectUpgradeEnable";

        internal const int MinimumBuild = 22621;

        private const string GpuKey = "SOFTWARE\\Microsoft\\DirectX\\UserGpuPreferences";

        private const string ValueName = "DirectXUserGlobalSettings";

        internal static readonly WindowedOptimization Current = new WindowedOptimization(() => Native.OsBuild() >= MinimumBuild, new FieldStore(ReadGlobal, WriteGlobal));

        private readonly object gate = new object();

        private readonly Func<bool> supported;

        private readonly IGraphicsPreferenceStore store;

        private readonly GraphicsPreferenceTransaction transaction;

        internal WindowedOptimization(Func<bool> supported, IGraphicsPreferenceStore store)
        {
            this.supported = supported;
            this.store = store;
            transaction = new GraphicsPreferenceTransaction(store);
        }

        internal bool Supported
        {
            get { return supported(); }
        }

        // 回执读不出来时按有残留算 不能当成没改过
        internal bool HasResidue
        {
            get
            {
                try
                {
                    return store.LoadReceipt().Length > 0;
                }
                catch
                {
                    return true;
                }
            }
        }

        // 字段不存在时按系统默认算 支持的系统上默认开
        internal bool TryReadState(out bool on)
        {
            on = false;
            try
            {
                string value = store.ReadValue();
                on = value == "1" || (value == null && Supported);
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal bool Set(bool enabled)
        {
            lock (gate)
            {
                try
                {
                    bool on;
                    if (!Supported || !TryReadState(out on)) return false;
                    if (on == enabled && !HasResidue) return true;
                    return transaction.Set(enabled ? "1" : "0");
                }
                catch
                {
                    return false;
                }
            }
        }

        internal bool Restore()
        {
            lock (gate)
            {
                return transaction.Restore();
            }
        }

        private static string ReadGlobal()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(GpuKey))
            {
                object value = key == null ? null : key.GetValue(ValueName);
                if (value != null && !(value is string)) throw new InvalidOperationException("Unexpected graphics preference type");
                return value as string;
            }
        }

        private static void WriteGlobal(string value)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(GpuKey))
            {
                if (key == null) throw new InvalidOperationException("Graphics preferences unavailable");
                if (value == null) key.DeleteValue(ValueName, false);
                else key.SetValue(ValueName, value, RegistryValueKind.String);
            }
        }

        // 整个全局偏好值里只读写本字段 回执存在设置里 测试换掉整串的读写
        internal sealed class FieldStore : IGraphicsPreferenceStore
        {
            private readonly Func<string> read;

            private readonly Action<string> write;

            internal FieldStore(Func<string> read, Action<string> write)
            {
                this.read = read;
                this.write = write;
            }

            public string ReadValue()
            {
                string value = PrefFieldText.ReadField(read(), Field);
                if (value != null && value != "0" && value != "1") throw new InvalidOperationException("Unknown windowed optimization value");
                return value;
            }

            public bool WriteValue(string value)
            {
                if (value != null && value != "0" && value != "1") return false;
                string current = read();
                string next = value == null ? PrefFieldText.RemoveField(current, Field) : PrefFieldText.MergeField(current, Field, value);
                write(string.IsNullOrEmpty(next) ? null : next);
                return ReadValue() == value;
            }

            public string LoadReceipt()
            {
                string value;
                if (!Settings.TryLoadStr(ReceiptKey, out value)) throw new InvalidOperationException("Cannot read the windowed optimization receipt");
                return value;
            }

            public bool SaveReceipt(string value)
            {
                return Settings.SaveStrDurable(ReceiptKey, value);
            }
        }
    }
}
