using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace PaviseApp
{
    internal static partial class Lang
    {
        private const uint MapTraditionalChinese = 0x04000000;
        private const int TraditionalCacheLimit = 4096;
        private static readonly object traditionalGate = new object();
        private static readonly Dictionary<string, string> traditionalCache = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<char, List<KeyValuePair<string, string>>> traditionalPhrases = TraditionalPhrases();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int LCMapStringEx(string locale, uint flags, string source, int sourceLength,
            [Out] char[] destination, int destinationLength, IntPtr version, IntPtr reserved, IntPtr sortHandle);

        internal static string ToTraditionalChinese(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            bool needsMapping = false;
            foreach (char ch in text)
            {
                if (ch >= '\u3400') { needsMapping = true; break; }
            }
            if (!needsMapping) return text;

            bool cache = text.Length <= TraditionalCacheLimit;
            if (cache)
            {
                lock (traditionalGate)
                {
                    string result;
                    if (traditionalCache.TryGetValue(text, out result)) return result;
                }
            }

            string converted = ConvertTraditional(text);
            if (cache)
            {
                lock (traditionalGate)
                {
                    if (traditionalCache.Count >= TraditionalCacheLimit) traditionalCache.Clear();
                    traditionalCache[text] = converted;
                }
            }
            return converted;
        }

        private static string ConvertTraditional(string text)
        {
            var output = new StringBuilder(text.Length);
            int start = 0;
            for (int index = 0; index < text.Length;)
            {
                char ch = text[index];
                if (ch == '{' && index + 1 < text.Length && text[index + 1] == '{')
                {
                    index += 2;
                    continue;
                }
                int end = ch == '{' ? FormatItemEnd(text, index) : index;
                if (end > index)
                {
                    AppendTraditional(output, text, start, index);
                    output.Append(text, index, end - index);
                    start = index = end;
                    continue;
                }

                List<KeyValuePair<string, string>> choices;
                if (traditionalPhrases.TryGetValue(ch, out choices))
                {
                    foreach (var choice in choices)
                    {
                        if (index + choice.Key.Length > text.Length
                            || string.CompareOrdinal(text, index, choice.Key, 0, choice.Key.Length) != 0)
                            continue;
                        AppendTraditional(output, text, start, index);
                        output.Append(choice.Value);
                        end = index + choice.Key.Length;
                        break;
                    }
                    if (end > index)
                    {
                        start = index = end;
                        continue;
                    }
                }
                index++;
            }
            AppendTraditional(output, text, start, text.Length);
            return output.ToString();
        }

        private static int FormatItemEnd(string text, int start)
        {
            int i = start + 1;
            while (i < text.Length && text[i] >= '0' && text[i] <= '9') i++;
            if (i == start + 1) return start;
            while (i < text.Length && text[i] == ' ') i++;
            if (i == text.Length || (text[i] != '}' && text[i] != ',' && text[i] != ':')) return start;
            while (i < text.Length && text[i] != '{' && text[i] != '}') i++;
            return i < text.Length && text[i] == '}' ? i + 1 : start;
        }

        private static void AppendTraditional(StringBuilder output, string text, int start, int end)
        {
            if (end == start) return;
            int i = start;
            while (i < end && text[i] < '\u3400') i++;
            if (i == end)
            {
                output.Append(text, start, end - start);
                return;
            }
            string source = text.Substring(start, end - start);
            // 术语和占位符已分段 其余内容交给 Windows 转换
            int size = LCMapStringEx("zh-TW", MapTraditionalChinese, source, source.Length, null, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (size > 0)
            {
                var buffer = new char[size];
                int length = LCMapStringEx("zh-TW", MapTraditionalChinese, source, source.Length, buffer, size, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (length > 0)
                {
                    output.Append(buffer, 0, length);
                    return;
                }
            }
            output.Append(source);
        }

        // 字符转换之外补台湾常用的系统和游戏术语 同一起始字优先匹配长词
        private static Dictionary<char, List<KeyValuePair<string, string>>> TraditionalPhrases()
        {
            var words = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "后台治理", "背景治理" }, { "后台压制", "背景抑制" }, { "后台", "背景" },
                { "前台", "前景" }, { "后端", "後端" }, { "后续", "後續" }, { "后面", "後面" },
                { "启动后", "啟動後" }, { "启用后", "啟用後" }, { "开启后", "開啟後" }, { "关闭后", "關閉後" },
                { "应用后", "套用後" }, { "保存后", "儲存後" }, { "退出后", "結束後" },
                { "后才能", "後才能" }, { "后生效", "後生效" }, { "退局后", "離開對局後" },
                { "稳定后", "穩定後" }, { "退局", "離開對局" }, { "一并", "一併" },
                { "并限制", "並限制" }, { "并回滚", "並回復" }, { "并能", "並能" },
                { "重启后", "重新啟動後" }, { "重启", "重新啟動" }, { "启用", "啟用" },
                { "系统体检", "系統健檢" }, { "体检", "健檢" }, { "系统增强", "系統增強" },
                { "软件", "軟體" }, { "硬件", "硬體" }, { "固件", "韌體" }, { "网络", "網路" },
                { "鼠标", "滑鼠" }, { "打印机", "印表機" }, { "摄像头", "攝影機" },
                { "笔记本电脑", "筆記型電腦" }, { "笔记本", "筆記型電腦" }, { "台式机", "桌上型電腦" },
                { "台式", "桌上型" }, { "电脑", "電腦" }, { "外设", "周邊裝置" },
                { "内存页", "記憶體分頁" }, { "内存", "記憶體" },
                { "显存", "顯示記憶體" }, { "显卡", "顯示卡" }, { "核显", "內顯" }, { "独显", "獨顯" },
                { "集显", "內顯" }, { "图形", "圖形" }, { "缓存", "快取" }, { "缓冲区", "緩衝區" },
                { "显示器", "顯示器" }, { "刷新率", "更新率" }, { "分辨率", "解析度" },
                { "设置", "設定" }, { "磁盘", "磁碟" },
                { "图标", "圖示" }, { "屏幕", "螢幕" }, { "切屏", "切換視窗" }, { "多屏", "多螢幕" },
                { "全屏", "全螢幕" }, { "对话框", "對話方塊" }, { "窗口", "視窗" },
                { "剪贴板", "剪貼簿" }, { "托盘", "系統匣" }, { "右键", "滑鼠右鍵" },
                { "进程", "處理程序" }, { "线程", "執行緒" }, { "调度", "排程" }, { "定时器", "計時器" },
                { "性能", "效能" }, { "优先级", "優先順序" }, { "提优", "提升優先順序" }, { "负载", "負載" },
                { "范围", "範圍" }, { "实时优先级", "即時優先順序" },
                { "深度调优里", "進階調校中" }, { "深度调优", "進階調校" },
                { "物理核心", "實體核心" }, { "物理核", "實體核心" }, { "逻辑核", "邏輯核心" },
                { "核占用", "核心使用率" }, { "占用率", "使用率" }, { "拓扑", "拓撲" },
                { "文件夹", "資料夾" }, { "文件名", "檔名" }, { "文件", "檔案" },
                { "路径", "路徑" }, { "日志", "日誌" }, { "文本", "文字" }, { "信息", "資訊" },
                { "数据", "資料" }, { "数据库", "資料庫" }, { "标识符", "識別碼" }, { "配置", "設定" },
                { "默认", "預設" }, { "预设", "預設" }, { "自定义", "自訂" }, { "注册表", "登錄檔" },
                { "注册项", "登錄項目" }, { "用户", "使用者" }, { "账号", "帳號" }, { "账户", "帳戶" },
                { "密码", "密碼" }, { "密钥", "金鑰" }, { "链接", "連結" }, { "连接", "連線" },
                { "客户端", "用戶端" }, { "服务器", "伺服器" }, { "协议", "協定" }, { "接口", "介面" }, { "界面", "介面" },
                { "加载", "載入" }, { "下载", "下載" }, { "提交", "提交" }, { "参数", "參數" },
                { "复制", "複製" }, { "粘贴", "貼上" }, { "打印", "列印" }, { "保存", "儲存" },
                { "导出", "匯出" }, { "导入", "匯入" },
                { "撤销", "復原" }, { "恢复", "還原" }, { "回滚", "回復" }, { "异常", "異常" },
                { "调用", "呼叫" }, { "扫描", "掃描" }, { "检测", "偵測" }, { "质量", "品質" },
                { "驱动程序", "驅動程式" }, { "驱动", "驅動程式" }, { "程序", "程式" },
                { "移动", "移動" }, { "屏蔽", "封鎖" }, { "卸载", "解除安裝" }, { "安装", "安裝" },
                { "游戏", "遊戲" }, { "渲染", "算繪" }, { "动画", "動畫" }, { "帧率", "影格率" },
                { "帧时间", "影格時間" }, { "补帧", "插幀" }, { "关卡", "關卡" },
                { "英雄联盟", "英雄聯盟" }, { "星海游鲸", "星海遊鯨" }, { "组件", "元件" },
                { "控件", "控制項" }, { "供电", "供電" }, { "电源", "電源" }, { "优化", "最佳化" },
                { "电源计划", "電源計畫" }, { "空闲", "閒置" },
                { "禁用", "停用" }, { "开启", "開啟" }, { "关闭", "關閉" }, { "稳定", "穩定" }
            };
            var grouped = new Dictionary<char, List<KeyValuePair<string, string>>>();
            foreach (var word in words)
            {
                List<KeyValuePair<string, string>> group;
                if (!grouped.TryGetValue(word.Key[0], out group))
                    grouped.Add(word.Key[0], group = new List<KeyValuePair<string, string>>());
                group.Add(word);
            }
            foreach (var group in grouped.Values)
                group.Sort((left, right) => right.Key.Length.CompareTo(left.Key.Length));
            return grouped;
        }
    }
}
