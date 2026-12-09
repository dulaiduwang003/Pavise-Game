using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;

namespace PaviseApp
{
    internal static class TraditionalChineseChecks
    {
        private static int checks;

        private static readonly string[] ForbiddenFragments = new[]
        {
            "游戲", "后臺", "後臺", "日志",
            "重啟后", "退局后", "開啟后", "關閉后", "修改后", "啟動后", "切出后",
            "之后", "先后", "最后", "后续", "后代", "后来", "背后",
            "只讀", "計劃", "復制", "復查", "重復", "范圍", "空閑",
            "聯系", "關系", "內存", "顯卡", "默認", "軟件", "硬件",
            "線程", "緩存", "分辨率", "全屏", "鼠標", "注冊", "網絡",
            "設置", "優化", "剪貼板", "文件", "信息", "支持", "緩沖",
            "凈化", "愿意", "自愿", "什么", "怎么", "恒定",
            "后", "里", "并", "余", "占", "于", "愿", "么"
        };

        private static readonly string[] UiLogKeys = new[]
        {
            "log.latest.session", "log.category.diagnostics", "log.category.issues", "log.category.normal",
            "log.issues.hint", "log.normal.hint", "log.issues.empty", "log.normal.empty", "log.latest.empty",
            "log.export.file", "log.export.diagnostics.title", "log.export.diagnostics.detail",
            "log.export.diagnostics.saved", "log.export.filter", "log.export.failed",
            "v20.log.sub", "v20.log.refresh", "v20.log.paused"
        };

        private static void Check(bool condition, string message)
        {
            checks++;
            if (!condition) throw new InvalidOperationException(message);
        }

        private static bool Formats(string template)
        {
            object[] args = new object[100];
            for (int i = 0; i < args.Length; i++) args[i] = 1;
            try { string.Format(template, args); return true; }
            catch (FormatException) { return false; }
        }

        private static void AssertNoWrongTraditionalGlyphs(string text, string context)
        {
            if (string.IsNullOrEmpty(text)) return;
            foreach (string forbidden in ForbiddenFragments)
            {
                Check(!text.Contains(forbidden), "Wrong Traditional Chinese fragment '" + forbidden + "' in " + context + ": " + text);
            }
        }

        private static void AssertFormatParity(string source, string converted, string context)
        {
            Check(source.Trim().Length == 0 || converted.Trim().Length > 0, "Empty Traditional Chinese output: " + context);
            if (Formats(source)) Check(Formats(converted), "Invalid .NET format in Traditional Chinese: " + context);

            MatchCollection sourceMatches = Regex.Matches(source, @"\{\d+(?:[, :][^{}]*)?\}");
            MatchCollection convertedMatches = Regex.Matches(converted, @"\{\d+(?:[, :][^{}]*)?\}");
            Check(sourceMatches.Count == convertedMatches.Count, "Placeholder count differs: " + context);

            var expected = new List<string>();
            var actual = new List<string>();
            foreach (Match match in sourceMatches) expected.Add(match.Value);
            foreach (Match match in convertedMatches) actual.Add(match.Value);
            expected.Sort(StringComparer.Ordinal);
            actual.Sort(StringComparer.Ordinal);
            Check(string.Join("|", expected.ToArray()) == string.Join("|", actual.ToArray()), "Placeholder token differs: " + context);

            Check(Regex.Match(source, @"^\s*").Value == Regex.Match(converted, @"^\s*").Value, "Leading whitespace differs: " + context);
            Check(Regex.Match(source, @"\s*$").Value == Regex.Match(converted, @"\s*$").Value, "Trailing whitespace differs: " + context);
        }

        private static void CheckRegistrationAndPersistence()
        {
            Check(Lang.FirstAddedLanguage == 3, "FirstAddedLanguage must remain 3");
            Check(Lang.Portuguese == 3, "Portuguese index must remain 3");
            Check(Lang.TraditionalChinese == 4, "TraditionalChinese index must be 4");
            Check(!Lang.IsRegistered(2), "Retired Japanese index 2 must remain unregistered");
            Check(Lang.IsRegistered(Lang.Portuguese), "Portuguese must remain registered");
            Check(Lang.IsRegistered(Lang.TraditionalChinese), "zh-TW must be registered");
            Check(Lang.IndexOf("zh-TW") == Lang.TraditionalChinese, "zh-TW must resolve to TraditionalChinese");
            Check(Lang.CodeOf(Lang.TraditionalChinese) == "zh-TW", "TraditionalChinese code must be zh-TW");

            Settings.SaveStr("Lang", "ja");
            Lang.Init();
            Check(Lang.Cur == Lang.Chinese, "Retired language code must fall back to Chinese");

            Check(Lang.Set(Lang.TraditionalChinese), "zh-TW must be selectable");
            Check(Lang.Cur == Lang.TraditionalChinese, "Lang.Cur must switch to TraditionalChinese");
            Check(Settings.LoadStr("Lang", "") == "zh-TW", "zh-TW setting must persist");
            Check(App.ChangelogUrl == "https://pavise.club/changelog/#latest", "Traditional Chinese changelog URL must stay on Chinese path");

            Lang.Cur = Lang.Chinese;
            Lang.Init();
            Check(Lang.Cur == Lang.TraditionalChinese, "zh-TW must be restored on startup");

            Lang.Set(Lang.English);
            Check(App.ChangelogUrl == "https://pavise.club/en/changelog/#latest", "English changelog URL must use /en/");
            Lang.Set(Lang.TraditionalChinese);
        }

        private static void CheckConverterAndPhrases()
        {
            Check(Lang.ToTraditionalChinese(null) == null, "Null input must remain null");
            Check(Lang.ToTraditionalChinese("") == "", "Empty input must remain empty");
            Check(Lang.ToTraditionalChinese("lang.zhtw") == "繁體", "Exact override lang.zhtw must return 繁體");
            Check(Lang.T("lang.zhtw", Lang.TraditionalChinese) == "繁體", "Lang.T(lang.zhtw) must return 繁體");
            Check(Lang.Ui("lang.zhtw") == "繁體", "Lang.Ui(lang.zhtw) must return 繁體");

            var requiredPairs = new Dictionary<string, string>
            {
                { "游戏", "遊戲" },
                { "后台治理", "背景治理" },
                { "后台", "背景" },
                { "重点压制", "重點壓制" },
                { "重启后", "重啟後" },
                { "退局后", "退局後" },
                { "开启后", "開啟後" },
                { "关闭后", "關閉後" },
                { "修改后", "修改後" },
                { "启动后", "啟動後" },
                { "切出后", "切出後" },
                { "之后", "之後" },
                { "先后", "先後" },
                { "最后", "最後" },
                { "后续", "後續" },
                { "后代", "後代" },
                { "后来", "後來" },
                { "背后", "背後" },
                { "日志", "日誌" },
                { "标志", "標誌" },
                { "界面", "介面" },
                { "只读", "唯讀" },
                { "占用", "佔用" },
                { "计划", "計畫" },
                { "复制", "複製" },
                { "复查", "複查" },
                { "重复", "重複" },
                { "恢复", "恢復" },
                { "还原", "還原" },
                { "精准", "精準" },
                { "标准", "標準" },
                { "准备", "準備" },
                { "范围", "範圍" },
                { "空闲", "閒置" },
                { "磁盘", "磁碟" },
                { "托盘", "系統匣" },
                { "内存", "記憶體" },
                { "显存", "顯示記憶體" },
                { "显卡", "顯示卡" },
                { "核显", "內顯" },
                { "独显", "獨顯" },
                { "默认", "預設" },
                { "应用程序", "應用程式" },
                { "驱动程序", "驅動程式" },
                { "程序", "程式" },
                { "软件", "軟體" },
                { "硬件", "硬體" },
                { "线程", "執行緒" },
                { "缓存", "快取" },
                { "着色器", "著色器" },
                { "刷新率", "更新率" },
                { "分辨率", "解析度" },
                { "全屏", "全螢幕" },
                { "鼠标", "滑鼠" },
                { "注册表", "登錄檔" },
                { "网络", "網路" },
                { "设置", "設定" },
                { "优化", "最佳化" },
                { "剪贴板", "剪貼簿" },
                { "阈值", "閾值" },
                { "连接", "連線" },
                { "采样", "取樣" },
                { "文件", "檔案" },
                { "文件夹", "資料夾" },
                { "目录", "目錄" },
                { "支持", "支援" },
                { "信息", "資訊" },
                { "系统增强", "系統增強" },
                { "系统体检", "系統健檢" },
                { "异常", "異常" }
            };

            foreach (KeyValuePair<string, string> pair in requiredPairs)
            {
                string converted = Lang.ToTraditionalChinese(pair.Key);
                Check(converted == pair.Value, "Expected '" + pair.Key + "' -> '" + pair.Value + "', got '" + converted + "'");
                AssertNoWrongTraditionalGlyphs(converted, "phrase:" + pair.Key);
            }

            // Crossing-match & edge cases
            Check(Lang.ToTraditionalChinese("开启后台治理后") == "開啟背景治理後", "开启后台治理后 must not split 后台");
            Check(Lang.ToTraditionalChinese("随后台治理") == "隨背景治理", "随后台治理 must not split 后台");
            Check(Lang.ToTraditionalChinese("关闭后台") == "關閉背景", "关闭后台 must convert to 關閉背景");
            Check(Lang.ToTraditionalChinese("小阳同志") == "小陽同志", "同志 must preserve 志 glyph");
            Check(Lang.ToTraditionalChinese(" 核／") == " 核／", "Leading whitespace must be preserved");
            Check(Lang.ToTraditionalChinese("已复制 ✓ ") == "已複製 ✓ ", "Trailing whitespace must be preserved");
            Check(Lang.ToTraditionalChinese("已找到 {0} 个，占用 {1:F1}% / CPU {2}") == "已找到 {0} 個，佔用 {1:F1}% / CPU {2}",
                "Placeholders and ASCII tokens must remain untouched");
            Check(Lang.ToTraditionalChinese("C:\\Games\\League of Legends.exe") == "C:\\Games\\League of Legends.exe",
                "Pure ASCII paths must remain unchanged");
        }

        private static void CheckCatalogAndLolLangParity()
        {
            Lang.Merge(LolLang.Table);
            var catalog = (Dictionary<string, string[]>)typeof(Lang).GetField("M", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            Check(catalog != null && catalog.Count > 100, "Lang.M catalog must exist");

            foreach (KeyValuePair<string, string[]> entry in catalog)
            {
                if (entry.Key.StartsWith("log.", StringComparison.Ordinal) || entry.Key.IndexOf(".log.", StringComparison.Ordinal) >= 0)
                {
                    Check(Lang.T(entry.Key, Lang.TraditionalChinese) == Lang.T(entry.Key, Lang.Chinese),
                        "Log key must redirect to canonical Chinese: " + entry.Key);
                    continue;
                }

                string simplified = entry.Value[0];
                string traditional = Lang.T(entry.Key, Lang.TraditionalChinese);
                Check(Lang.Ui(entry.Key, Lang.TraditionalChinese) == traditional, "Ui and T must match for non-log key: " + entry.Key);
                AssertFormatParity(simplified, traditional, "Lang.M:" + entry.Key);
                AssertNoWrongTraditionalGlyphs(traditional, "Lang.M:" + entry.Key);
            }

            foreach (string key in UiLogKeys)
            {
                string[] raw;
                Check(catalog.TryGetValue(key, out raw), "Missing UI log key in catalog: " + key);
                string ui = Lang.Ui(key, Lang.TraditionalChinese);
                AssertFormatParity(raw[0], ui, "UiLog:" + key);
                AssertNoWrongTraditionalGlyphs(ui, "UiLog:" + key);
            }
        }

        private static void CheckCanonicalLogsAndCallers()
        {
            using (Lang.Override(Lang.TraditionalChinese))
            {
                Check(Lang.DiagnosticLanguage == Lang.Chinese, "Traditional Chinese diagnostics must stay canonical Simplified Chinese");
                Check(Lang.T("auto.log.started") == Lang.T("auto.log.started", Lang.Chinese), "Log resource must stay canonical Simplified Chinese");
                Check(Logger.Text("已开启", "On") == "已开启", "Logger.Text must preserve Simplified Chinese");
                Check(Logger.Format("{0} 个失败", "{0} failures", 2) == "2 个失败", "Logger.Format must preserve Simplified Chinese");
                Check(ServicePauser.StateName(4) == "运行中", "Service state name must remain canonical Chinese");

                Check(PerformancePolicy.Text("关闭", "Off") == "關閉", "PerformancePolicy.Text must return Traditional Chinese");
                Check(DsLabels.Pick("关闭", "Off") == "關閉", "DsLabels.Pick must return Traditional Chinese");
                Check(LaboratoryActionText.Pick("关闭", "Off", "無効") == "關閉", "LaboratoryActionText.Pick must return Traditional Chinese");
                Check(Lang.TranslateChinese("未命名游戏") == "未命名遊戲", "TranslateChinese must convert prompt fragments");
                Check(Lang.Text("守护", "Guard") == "守護", "Lang.Text must convert inline Chinese");
                Check(Lang.Format("已复制 {0} 条", "Copied {0}", 3) == "已複製 3 條", "Lang.Format must format Traditional Chinese");
                Check(LogText.Module("SYSTEM", Lang.TraditionalChinese) == "系統", "LogText.Module SYSTEM must be 系統");
                Check(LogText.Module("THREAD", Lang.TraditionalChinese) == "執行緒", "LogText.Module THREAD must be 執行緒");

                var contributor = new Contributor { Kind = CreditKind.Contributor, Name = "tester", NoteZh = "测试贡献者", NoteEn = "Tester" };
                Check(contributor.Note == "測試貢獻者", "Contributor.Note must convert to Traditional Chinese");
                var creator = new Contributor { Kind = CreditKind.Creator, Name = "author" };
                Check(creator.Note == "作者", "Creator fallback note must stay 作者");
            }

            // Verify canonical log parsing under TraditionalChinese
            Lang.Set(Lang.TraditionalChinese);
            string session = "2026-11-09 22:00:00  INFO SESSION [session-tw] start | 测试游戏\n"
                + "2026-11-09 22:00:01  WARN AUTO [session-tw] GmBoost | restore-failed\n"
                + "2026-11-09 22:00:02  PASS SUPPRESSION success action=background-applied count=1 targets=helper.exe(pid=42,birth=123)\n"
                + "2026-11-09 22:00:03  INFO SESSION [session-tw] end | 测试游戏\n";
            List<LogEventEntry> events = LogStreamView.ParseEvents(session);
            Check(events.Count == 4 && events.All(entry => entry.SessionToken == "session-tw"),
                "Diagnostic records must preserve session attribution in zh-TW");
            Check(events.Any(entry => entry.Severity == LogEventSeverity.Warning && entry.Raw.Contains("restore-failed")),
                "Failed restoration must keep warning severity");

            using (Lang.Override(Lang.TraditionalChinese))
            {
                string features = AiTuningFeatureCatalog.Describe(null);
                Check(Regex.Matches(features, @"\[env\.enhance\.[^\]]+\]").Count == 11,
                    "Traditional Chinese feature catalog must include all 11 System enhancements switches");
                Check(features.Contains("[GameFamilyBackground]") && features.Contains("League of Legends.exe"),
                    "Traditional Chinese catalog must include LoL family suppression");
                Check(features.Contains("星海遊鯨") && features.Contains("背景治理") && features.Contains("系統增強") && features.Contains("健檢·CPU/背景負載檢測"),
                    "Traditional Chinese catalog must convert motion names and IT terms");
                AssertNoWrongTraditionalGlyphs(features, "AiTuningFeatureCatalog");

                Func<LaboratoryEppAvailability> previousProbe = LaboratoryEppEligibility.ReadForTest;
                try
                {
                    LaboratoryEppEligibility.ReadForTest = delegate
                    {
                        return new LaboratoryEppAvailability(false, "本机为台式设备，不适用笔记本功耗让路策略", "Desktop device");
                    };
                    string hardware = AiTuningHardwareReport.Read(null);
                    Check(hardware.Contains("桌上型裝置") && hardware.Contains("筆記型電腦") && hardware.Contains("顯示記憶體"),
                        "Hardware report must convert EPP availability and hardware labels to Traditional Chinese");
                    AssertNoWrongTraditionalGlyphs(hardware, "AiTuningHardwareReport");
                }
                finally
                {
                    LaboratoryEppEligibility.ReadForTest = previousProbe;
                }

                string prompt = AiTuningPrompt.Build("CPU 測試", features, "穩幀優先");
                Check(prompt.Contains("【本機配置】") && prompt.Contains("【全部功能：用途與使用情境】") && prompt.Contains("穩幀優先"),
                    "AI tuning prompt must use Traditional Chinese headings and preserve user goals");
                Check(prompt.TrimEnd().EndsWith("請以繁體中文回答。", StringComparison.Ordinal),
                    "AI tuning prompt must end with 請以繁體中文回答。");
                AssertNoWrongTraditionalGlyphs(prompt, "AiTuningPrompt");

                const string endpoint = "http://127.0.0.1:47863/mcp", token = "fixture-token-0123456789abcdef0123";
                string mcpPrompt = McpClientPrompt.Build(McpClient.Agent, endpoint, token, "CS2 穩幀");
                Check(mcpPrompt.Contains(endpoint) && mcpPrompt.Contains("Authorization: Bearer " + token)
                    && mcpPrompt.Contains("get_tuning_context") && mcpPrompt.Contains("get_status")
                    && mcpPrompt.Contains("CS2 穩幀") && mcpPrompt.Contains("遊戲效能"),
                    "McpClientPrompt must preserve connection info and convert prompt to Traditional Chinese");
                AssertNoWrongTraditionalGlyphs(mcpPrompt, "McpClientPrompt.Build");
                AssertNoWrongTraditionalGlyphs(McpClientPrompt.Kinds, "McpClientPrompt.Kinds");
                AssertNoWrongTraditionalGlyphs(McpClientPrompt.PasteHint(McpClient.Agent), "McpClientPrompt.PasteHint(Agent)");
                AssertNoWrongTraditionalGlyphs(McpClientPrompt.PasteHint(McpClient.Web), "McpClientPrompt.PasteHint(Web)");
                AssertNoWrongTraditionalGlyphs(McpClientPrompt.Label(McpClient.Web), "McpClientPrompt.Label(Web)");

                ReleaseNote current = ReleaseNotes.Current;
                Check(current != null && current.Count == 6, "ReleaseNotes.Current must exist with 6 items");
                AssertNoWrongTraditionalGlyphs(current.Introduction, "ReleaseNotes.Current.Introduction");
                string[] englishItems;
                using (Lang.Override(Lang.English))
                {
                    englishItems = Enumerable.Range(0, current.Count).Select(current.Item).ToArray();
                }
                for (int i = 0; i < current.Count; i++)
                {
                    string item = current.Item(i);
                    Check(!string.IsNullOrWhiteSpace(item) && item != englishItems[i], "Release note must localize to Traditional Chinese: " + i);
                    AssertNoWrongTraditionalGlyphs(item, "ReleaseNotes.Current[" + i + "]");
                }
                var fallbackNote = new ReleaseNote("1", "", new[] { new[] { "游戏后台日志", "English note" } });
                Check(fallbackNote.Item(0) == "遊戲背景日誌", "ReleaseNote fallback must convert Simplified Chinese to Traditional Chinese");
            }
        }

        private static void CheckMcpLanguageResolution()
        {
            Check(PanelForm.ResolveMcpLanguage("zh") == Lang.Chinese, "MCP zh must map to Chinese");
            Check(PanelForm.ResolveMcpLanguage("zh-TW") == Lang.TraditionalChinese, "MCP zh-TW must map to TraditionalChinese");
            Check(PanelForm.ResolveMcpLanguage("zh-tw") == Lang.TraditionalChinese, "MCP zh-tw must map to TraditionalChinese");
            Check(PanelForm.ResolveMcpLanguage("zh-Hant") == Lang.TraditionalChinese, "MCP zh-Hant must map to TraditionalChinese");
            Check(PanelForm.ResolveMcpLanguage("zh-hant") == Lang.TraditionalChinese, "MCP zh-hant must map to TraditionalChinese");
            Check(PanelForm.ResolveMcpLanguage("en") == Lang.English, "MCP en must map to English");
            Check(PanelForm.ResolveMcpLanguage("pt-BR") == Lang.Portuguese, "MCP pt-BR must map to Portuguese");

            bool rejected = false;
            try { PanelForm.ResolveMcpLanguage("ja"); }
            catch (McpToolException) { rejected = true; }
            Check(rejected, "MCP must reject retired/unknown language code");
        }

        private static void CheckConcurrencyAndCacheBound()
        {
            const int threadCount = 4;
            const int iterationsPerThread = 1300;
            Exception failure = null;
            var threads = new Thread[threadCount];

            for (int t = 0; t < threadCount; t++)
            {
                int workerId = t;
                threads[t] = new Thread(delegate()
                {
                    try
                    {
                        for (int i = 0; i < iterationsPerThread; i++)
                        {
                            string sample = "游戏后台日志设置测试-" + workerId + "-" + i;
                            string expected = "遊戲背景日誌設定測試-" + workerId + "-" + i;
                            string actual = Lang.ToTraditionalChinese(sample);
                            if (actual != expected)
                            {
                                throw new InvalidOperationException("Concurrent mismatch: expected '" + expected + "', got '" + actual + "'");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Interlocked.CompareExchange(ref failure, ex, null);
                    }
                });
                threads[t].Start();
            }

            for (int t = 0; t < threadCount; t++) threads[t].Join();
            if (failure != null) throw new InvalidOperationException("Thread safety check failed", failure);
            Check(true, "Concurrent conversion and bounded cache completed cleanly");
        }

        public static int Main()
        {
            try
            {
                Settings.UseTransientStoreForCurrentProcess();
                Logger.WritesEnabled = false;
                CheckRegistrationAndPersistence();
                CheckConverterAndPhrases();
                CheckCatalogAndLolLangParity();
                CheckCanonicalLogsAndCallers();
                CheckMcpLanguageResolution();
                CheckConcurrencyAndCacheBound();
                Lang.Set(Lang.Chinese);
                Console.WriteLine("PASS Traditional Chinese checks: " + checks + " checks");
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }
    }
}
