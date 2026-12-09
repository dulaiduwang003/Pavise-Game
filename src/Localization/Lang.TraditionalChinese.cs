using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace PaviseApp
{
    internal static partial class Lang
    {
        private const uint LcmapTraditionalChinese = 0x04000000u;
        private const int MaxTraditionalChineseCacheEntries = 4096;

        private static readonly object TraditionalChineseCacheGate = new object();
        private static readonly Dictionary<string, string> TraditionalChineseCache = new Dictionary<string, string>(StringComparer.Ordinal);

        // 介面鍵值精確覆寫（不更動 M 既有結構，確保既有多語檢查不受影響）
        private static readonly Dictionary<string, string> TraditionalChineseMessages = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "lang.zhtw", "繁體" },
            { "log.export.filter", "日誌檔案 (*.log)|*.log|文字檔 (*.txt)|*.txt" },
            { "donate.loading", "QR Code 載入中…" },
            { "donate.failed", "QR Code 載入失敗，請檢查網路後重試。" }
        };

        // Stage (a): 字串級精確覆寫
        private static readonly Dictionary<string, string> TraditionalChineseExactOverrides = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "lang.zhtw", "繁體" },
            { "开关", "開關" },
            { "开", "開" },
            { "关", "關" },
            { "后台", "背景" },
            { "后台治理", "背景治理" },
            { "重点压制", "重點壓制" },
            { "系统增强", "系統增強" },
            { "系统体检", "系統健檢" }
        };

        // Stage (b): 按首字分組並依詞長降序排列的繁中多義詞消歧與 IT/遊戲術語詞典
        private static readonly Dictionary<char, KeyValuePair<string, string>[]> TraditionalChinesePhrases = BuildTraditionalChinesePhrases();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int LCMapStringEx(
            string lpLocaleName,
            uint dwMapFlags,
            string lpSrcStr,
            int cchSrc,
            StringBuilder lpDestStr,
            int cchDest,
            IntPtr lpVersionInformation,
            IntPtr lpReserved,
            IntPtr sortHandle);

        internal static string ToTraditionalChinese(string simplified)
        {
            if (string.IsNullOrEmpty(simplified)) return simplified;

            string exact;
            if (TraditionalChineseExactOverrides.TryGetValue(simplified, out exact)) return exact;

            if (IsPureAscii(simplified)) return simplified;

            lock (TraditionalChineseCacheGate)
            {
                string cached;
                if (TraditionalChineseCache.TryGetValue(simplified, out cached)) return cached;
            }

            string converted = ConvertToTraditionalChineseCore(simplified);

            lock (TraditionalChineseCacheGate)
            {
                if (TraditionalChineseCache.Count >= MaxTraditionalChineseCacheEntries)
                {
                    TraditionalChineseCache.Clear();
                }
                TraditionalChineseCache[simplified] = converted;
            }

            return converted;
        }

        private static string ConvertToTraditionalChineseCore(string simplified)
        {
            var output = new StringBuilder(simplified.Length + 16);
            var gap = new StringBuilder();
            int index = 0;

            while (index < simplified.Length)
            {
                char current = simplified[index];

                // 完整保留 .NET 格式預留位置（例如 {0}、{1:F1}）與 ASCII/英文詞彙
                if (current == '{')
                {
                    int placeholderLength = FormatPlaceholderLength(simplified, index);
                    if (placeholderLength > 0)
                    {
                        FlushGap(output, gap);
                        output.Append(simplified, index, placeholderLength);
                        index += placeholderLength;
                        continue;
                    }
                }

                if (current < 0x80)
                {
                    FlushGap(output, gap);
                    output.Append(current);
                    index++;
                    continue;
                }

                KeyValuePair<string, string>[] candidates;
                if (TraditionalChinesePhrases.TryGetValue(current, out candidates))
                {
                    string matched = null;
                    int matchedLength = 0;
                    for (int i = 0; i < candidates.Length; i++)
                    {
                        KeyValuePair<string, string> pair = candidates[i];
                        string source = pair.Key;
                        if (index + source.Length > simplified.Length) continue;
                        if (string.CompareOrdinal(simplified, index, source, 0, source.Length) != 0) continue;

                        // 防止「开启后」「随后」類後綴截斷後方的「后台」「后端」複合詞
                        if (source[source.Length - 1] == '后'
                            && source != "然后"
                            && source != "之后"
                            && index + source.Length < simplified.Length
                            && (simplified[index + source.Length] == '台' || simplified[index + source.Length] == '端'))
                        {
                            continue;
                        }

                        matched = pair.Value;
                        matchedLength = source.Length;
                        break;
                    }

                    if (matched != null)
                    {
                        FlushGap(output, gap);
                        output.Append(matched);
                        index += matchedLength;
                        continue;
                    }
                }

                gap.Append(current);
                index++;
            }

            FlushGap(output, gap);
            return output.ToString();
        }

        private static void FlushGap(StringBuilder output, StringBuilder gap)
        {
            if (gap.Length == 0) return;
            output.Append(ConvertGapWithNls(gap.ToString()));
            gap.Length = 0;
        }

        // Stage (c): 使用 kernel32.dll LCMapStringEx 轉換剩餘字元並做一簡對多繁清理
        private static string ConvertGapWithNls(string gap)
        {
            if (string.IsNullOrEmpty(gap)) return gap;

            string mapped = gap;
            int required = LCMapStringEx("zh-CN", LcmapTraditionalChinese, gap, gap.Length, null, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (required > 0)
            {
                var buffer = new StringBuilder(required);
                int written = LCMapStringEx("zh-CN", LcmapTraditionalChinese, gap, gap.Length, buffer, required, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (written > 0)
                {
                    mapped = buffer.ToString(0, written);
                }
            }

            if (mapped.IndexOf("游戲", StringComparison.Ordinal) >= 0) mapped = mapped.Replace("游戲", "遊戲");
            if (mapped.IndexOf("后臺", StringComparison.Ordinal) >= 0) mapped = mapped.Replace("后臺", "後台");
            if (mapped.IndexOf("日志", StringComparison.Ordinal) >= 0) mapped = mapped.Replace("日志", "日誌");

            return mapped
                .Replace('后', '後')
                .Replace('里', '裡')
                .Replace('并', '並')
                .Replace('余', '餘')
                .Replace('占', '佔')
                .Replace('于', '於')
                .Replace('愿', '願')
                .Replace('恒', '恆')
                .Replace('么', '麼')
                .Replace('凈', '淨')
                .Replace('賬', '帳')
                .Replace('閑', '閒')
                .Replace('云', '雲')
                .Replace('采', '採')
                .Replace('沖', '衝');
        }

        private static bool IsPureAscii(string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                if (value[i] >= 0x80) return false;
            }
            return true;
        }

        private static int FormatPlaceholderLength(string text, int index)
        {
            if (index >= text.Length || text[index] != '{') return 0;
            if (index + 1 < text.Length && text[index + 1] == '{') return 2;
            int pos = index + 1;
            if (pos >= text.Length || text[pos] < '0' || text[pos] > '9') return 0;
            while (pos < text.Length && text[pos] >= '0' && text[pos] <= '9') pos++;
            if (pos < text.Length && (text[pos] == ',' || text[pos] == ':' || text[pos] == ' '))
            {
                while (pos < text.Length && text[pos] != '}' && text[pos] != '{') pos++;
            }
            if (pos < text.Length && text[pos] == '}') return pos - index + 1;
            return 0;
        }

        private static Dictionary<char, KeyValuePair<string, string>[]> BuildTraditionalChinesePhrases()
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                // 背景／前景／後綴消歧
                { "后台治理", "背景治理" },
                { "后台压制", "背景壓制" },
                { "后台", "背景" },
                { "前台", "前景" },
                { "后端", "後端" },
                { "重点压制", "重點壓制" },
                { "重启后", "重啟後" },
                { "退局后", "退局後" },
                { "开启后", "開啟後" },
                { "关闭后", "關閉後" },
                { "修改后", "修改後" },
                { "启动后", "啟動後" },
                { "切出后", "切出後" },
                { "退出后", "退出後" },
                { "保存后", "儲存後" },
                { "恢复后", "恢復後" },
                { "还原后", "還原後" },
                { "清理后", "清理後" },
                { "确认后", "確認後" },
                { "写入后", "寫入後" },
                { "完成后", "完成後" },
                { "结束后", "結束後" },
                { "更新后", "更新後" },
                { "登录后", "登入後" },
                { "之后", "之後" },
                { "先后", "先後" },
                { "最后", "最後" },
                { "后续", "後續" },
                { "后代", "後代" },
                { "后来", "後來" },
                { "背后", "背後" },
                { "前后", "前後" },
                { "然后", "然後" },
                { "稍后", "稍後" },
                { "随后", "隨後" },
                { "此后", "此後" },
                { "后者", "後者" },
                { "后半", "後半" },
                { "延后", "延後" },

                // 遊戲／日誌／標誌／介面
                { "游戏", "遊戲" },
                { "网游", "網遊" },
                { "星海游鲸", "星海遊鯨" },
                { "米哈游", "米哈遊" },
                { "日志", "日誌" },
                { "标志", "標誌" },
                { "同志", "同志" },
                { "界面", "介面" },

                // 多義繁體字消歧
                { "只读", "唯讀" },
                { "占用", "佔用" },
                { "独占", "獨佔" },
                { "占比", "佔比" },
                { "计划", "計畫" },
                { "复制", "複製" },
                { "复查", "複查" },
                { "重复", "重複" },
                { "复核", "覆核" },
                { "复测", "複測" },
                { "复用", "複用" },
                { "复杂", "複雜" },
                { "反复", "反覆" },
                { "恢复", "恢復" },
                { "修复", "修復" },
                { "还原", "還原" },
                { "录制", "錄製" },
                { "绘制", "繪製" },
                { "视觉定制", "視覺自訂" },
                { "定制", "自訂" },
                { "精准", "精準" },
                { "标准", "標準" },
                { "准备", "準備" },
                { "范围", "範圍" },
                { "规范", "規範" },
                { "示范", "示範" },
                { "空闲", "閒置" },
                { "忙闲度", "忙閒度" },
                { "这里", "這裡" },
                { "那里", "那裡" },
                { "哪里", "哪裡" },
                { "里面", "裡面" },
                { "公里", "公里" },
                { "里程", "里程" },
                { "阿里", "阿里" },
                { "关系", "關係" },
                { "联系", "聯繫" },
                { "合并", "合併" },
                { "一并", "一併" },
                { "并入", "併入" },
                { "并发", "併發" },
                { "其余", "其餘" },
                { "剩余", "剩餘" },
                { "余量", "餘量" },
                { "多余", "多餘" },
                { "空余", "空餘" },
                { "余核", "餘核" },
                { "干净", "乾淨" },
                { "取舍", "取捨" },
                { "宽松", "寬鬆" },
                { "粘滞键", "相黏鍵" },
                { "未注册", "未註冊" },
                { "斗鱼", "鬥魚" },
                { "云深不知处", "雲深不知處" },
                { "云保护", "雲端保護" },
                { "云文件", "雲端檔案" },

                // 臺灣正體 IT 與遊戲術語
                { "磁盘", "磁碟" },
                { "硬盘", "硬碟" },
                { "读盘", "讀取磁碟" },
                { "托盘", "系統匣" },
                { "内存", "記憶體" },
                { "显存", "顯示記憶體" },
                { "独立显卡", "獨立顯示卡" },
                { "集成显卡", "內建顯示卡" },
                { "显卡", "顯示卡" },
                { "核显", "內顯" },
                { "独显", "獨顯" },
                { "默认", "預設" },
                { "应用程序", "應用程式" },
                { "驱动程序", "驅動程式" },
                { "程序", "程式" },
                { "软件", "軟體" },
                { "硬件", "硬體" },
                { "超线程", "超執行緒" },
                { "多线程", "多執行緒" },
                { "单线程", "單執行緒" },
                { "线程", "執行緒" },
                { "物理核心", "實體核心" },
                { "物理核", "實體核" },
                { "物理内存", "實體記憶體" },
                { "缓存", "快取" },
                { "着色器", "著色器" },
                { "刷新率", "更新率" },
                { "刷新", "重新整理" },
                { "分辨率", "解析度" },
                { "全屏", "全螢幕" },
                { "多屏", "多螢幕" },
                { "主屏", "主螢幕" },
                { "息屏", "關閉螢幕" },
                { "锁屏", "鎖定螢幕" },
                { "录屏", "螢幕錄影" },
                { "抓屏", "螢幕擷取" },
                { "花屏", "畫面破圖" },
                { "切屏", "切換視窗" },
                { "屏幕", "螢幕" },
                { "鼠标", "滑鼠" },
                { "注册表", "登錄檔" },
                { "网络", "網路" },
                { "设置", "設定" },
                { "优化", "最佳化" },
                { "剪贴板", "剪貼簿" },
                { "阈值", "閾值" },
                { "连接", "連線" },
                { "链接", "連結" },
                { "采样", "取樣" },
                { "采集", "採集" },
                { "采用", "採用" },
                { "采信", "採信" },
                { "文件夹", "資料夾" },
                { "配置文件", "設定檔" },
                { "文本文件", "文字檔" },
                { "日志文件", "日誌檔案" },
                { "页面文件", "分頁檔" },
                { "文件", "檔案" },
                { "目录", "目錄" },
                { "支持", "支援" },
                { "信息", "資訊" },
                { "系统增强", "系統增強" },
                { "系统体检", "系統健檢" },
                { "体检窗口", "健檢時窗" },
                { "体检", "健檢" },
                { "异常", "異常" },
                { "台式机", "桌上型電腦" },
                { "台式设备", "桌上型裝置" },
                { "台式型号", "桌上型型號" },
                { "台式", "桌上型" },
                { "平台", "平台" },
                { "控制面板", "控制台" },
                { "控制台", "控制台" },
                { "这台", "這台" },
                { "另一台", "另一台" },
                { "每台", "每台" },
                { "一台", "一台" },
                { "两台", "兩台" },
                { "多台", "多台" },
                { "性能台架", "效能台架" },
                { "台架", "台架" },
                { "笔记本", "筆記型電腦" },
                { "时间窗口", "時間時窗" },
                { "窗口内", "時窗內" },
                { "连续两窗", "連續兩個時窗" },
                { "窗口", "視窗" },
                { "弹窗", "彈出視窗" },
                { "快捷键", "快速鍵" },
                { "快捷方式", "捷徑" },
                { "二维码", "QR Code" },
                { "自定义", "自訂" },
                { "当前", "目前" },
                { "保存", "儲存" },
                { "添加", "新增" },
                { "创建", "建立" },
                { "禁用", "停用" },
                { "重置", "重設" },
                { "卸载", "解除安裝" },
                { "打不开", "無法開啟" },
                { "打开", "開啟" },
                { "粘贴到", "貼到" },
                { "粘贴", "貼上" },
                { "杀毒", "防毒" },
                { "在线", "線上" },
                { "离线", "離線" },
                { "字节", "位元組" },
                { "32 位", "32 位元" },
                { "64 位", "64 位元" },
                { "进程位数", "進程位元數" },
                { "句柄", "控制代碼" },
                { "掩码", "遮罩" },
                { "队列", "佇列" },
                { "文本", "文字" },
                { "字符", "字元" },
                { "列表", "清單" },
                { "音频", "音訊" },
                { "视频", "視訊" },
                { "推流", "串流" },
                { "带宽", "頻寬" },
                { "密钥", "金鑰" },
                { "缩略图", "縮圖" },
                { "字体", "字型" },
                { "图标", "圖示" },
                { "菜单", "選單" },
                { "页签", "分頁" },
                { "共享运行时", "共用執行階段" },
                { "运行库", "執行階段" },
                { "运行", "執行" },
                { "插件", "附加元件" },
                { "内置", "內建" },
                { "高级", "進階" },
                { "接口", "介面" },
                { "远程", "遠端" },
                { "组件", "元件" },
                { "构建", "建置" },
                { "消息", "訊息" },
                { "渠道", "管道" },
                { "加载", "載入" },
                { "登录", "登入" },
                { "组策略", "群組原則" },
                { "任务管理器", "工作管理員" },
                { "卓越性能", "終極效能" },
                { "高性能", "高效能" },
                { "性能", "效能" },
                { "数据包", "封包" },
                { "数据", "資料" },
                { "设备", "裝置" },
                { "兼容性", "相容性" },
                { "兼容", "相容" },
                { "优先级", "優先順序" },
                { "本地", "本機" },
                { "用户", "使用者" },
                { "全盘", "全盤" }
            };

            var grouped = new Dictionary<char, List<KeyValuePair<string, string>>>();
            foreach (KeyValuePair<string, string> entry in map)
            {
                char head = entry.Key[0];
                List<KeyValuePair<string, string>> bucket;
                if (!grouped.TryGetValue(head, out bucket))
                {
                    bucket = new List<KeyValuePair<string, string>>();
                    grouped[head] = bucket;
                }
                bucket.Add(entry);
            }

            var result = new Dictionary<char, KeyValuePair<string, string>[]>(grouped.Count);
            foreach (KeyValuePair<char, List<KeyValuePair<string, string>>> bucket in grouped)
            {
                bucket.Value.Sort(ComparePhraseLengthDescending);
                result[bucket.Key] = bucket.Value.ToArray();
            }
            return result;
        }

        private static int ComparePhraseLengthDescending(KeyValuePair<string, string> left, KeyValuePair<string, string> right)
        {
            int lengthComparison = right.Key.Length.CompareTo(left.Key.Length);
            return lengthComparison != 0 ? lengthComparison : StringComparer.Ordinal.Compare(left.Key, right.Key);
        }
    }
}
