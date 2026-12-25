using System;
using System.IO;
using System.Linq;

namespace PaviseApp
{
    internal static class ChineseLogChecks
    {
        private static int checks;

        private static void Check(bool condition, string reason)
        {
            checks++;
            if (!condition) throw new InvalidOperationException(reason);
        }

        private static void RoundTrip(string source)
        {
            string record = LogText.Record(source);
            Check(LogText.Canonical(record) == source, "中文记录往返改变了诊断字段：" + source + " -> " + record + " -> " + LogText.Canonical(record));
        }

        private static void CheckRecords()
        {
            foreach (int language in new[] { Lang.Chinese, Lang.English, Lang.Portuguese })
            {
                Lang.Cur = language;
                bool chineseDiagnostics = language != Lang.English;
                Check(Lang.T("auto.log.started") == (chineseDiagnostics ? "已开始接管" : "Session management started"), "日志资源偏离当前语言的诊断约定");
                RoundTrip("INFO SESSION [session-a] start | THREAD helper.exe 线程 游戏");
                RoundTrip("INFO SESSION [session-a] end | 游戏 原名");
                RoundTrip("INFO SESSION [session-a] start | 结果=applied 状态=stopped");
                // 这两条测的是中文写入时状态码会翻成中文 写入语言跟随界面 所以要显式按中文写
                Check(LogText.Record("INFO SESSION [session-a] start | 测试", 0).Contains("] 开始 |"), "会话开始状态未中文化");
                Check(LogText.Record("INFO SESSION [session-a] end | 测试", 0).Contains("] 结束 |"), "会话结束状态未中文化");
                RoundTrip("INFO AUTO [session-a] GmBoost | applied");
                foreach (string state in new[] { "started", "restored", "restoring", "stopped", "ready", "pending", "failed", "unverified", "configured", "fso-configured", "pending-reboot", "restore-pending-reboot", "timer-requested", "timer-locked", "timer-limited", "timer-unverified", "unsupported", "unchanged", "canceled", "skipped", "waiting", "exhausted" })
                    RoundTrip("INFO AUTO [session-a] TimerTick | " + state);
                RoundTrip("INFO THREAD [session-a] result=stopped");
                RoundTrip("WARN AUTO [session-a] GmBoost | restore-failed");
                RoundTrip("PASS THREAD exclusive verified: THREAD helper.exe pid=42 physical=0x3 workers=1 workerMask=0xC");
                RoundTrip("INFO GAME placement verified pid=42 mask=0x3 name=线程 THREAD helper.exe");
                RoundTrip("PASS SUPPRESSION success action=background-applied count=2 targets=THREAD helper.exe(pid=42,birth=123);线程.exe(pid=43,birth=124)");
                RoundTrip("INFO STARTUP path=C:\\游戏目录\\THREAD helper.exe");
                RoundTrip("INFO STARTUP path=C:\\游戏目录\\state=applied");

                string session = "2026-11-09 22:00:00  " + LogText.Record("INFO SESSION [session-a] start | 测试游戏") + "\n"
                    + "2026-11-09 22:00:01  INFO AUTO [session-a] GmBoost | applied\n"
                    + "2026-11-09 22:00:02  " + LogText.Record("WARN AUTO [session-a] GmBoost | restore-failed") + "\n"
                    + "2026-11-09 22:00:03  " + LogText.Record("INFO SESSION [session-a] end | 测试游戏");
                var entries = LogStreamView.ParseEvents(session);
                Check(entries.Count == 4, "新旧日志混合解析丢失记录");
                Check(entries.All(entry => entry.SessionToken == "session-a"), "会话归属丢失");
                int warnings, errors;
                LogStreamView.CountIssues(session, out warnings, out errors);
                Check(warnings == 1 && errors == 0, "中文告警级别改变");
                string name = "THREAD helper.exe";
                string raw = "2026-11-09 22:01:00  信息 线程整核隔离已核验：" + name + " 进程编号=42 物理核掩码=0x3";
                var parsed = LogStreamView.Parse(raw);
                Check(parsed.Raw == raw && parsed.Message.Contains(name), "诊断展示改写了进程名称");
                Check(LogText.Record("信息 路径=C:\\游戏目录\\THREAD helper.exe").Contains("C:\\游戏目录\\THREAD helper.exe"), "日志写入改写了路径");
            }
        }

        private static void CheckWriter()
        {
            // 前面的循环停在别的语言上 写入检查测的是中文日志
            Lang.Cur = 0;
            Logger.LogPath = Path.Combine(Environment.CurrentDirectory, "chinese-test.log");
            Logger.WritesEnabled = true;
            Logger.Info("日志中文检查");
            Logger.Warn("测试告警");
            Logger.Error("测试失败");
            Logger.RuntimeIdentity();
            HardwareLog.Write();
            Logger.RepeatedError("测试来源", "测试重复失败", 100);
            Logger.RepeatedError("测试来源", "测试重复失败", 101);
            Logger.RepeatedRecovered("测试来源");
            string text = File.ReadAllText(Logger.LogPath);
            Check(text.Contains("信息 日志中文检查"), "信息标签未中文化");
            Check(text.Contains("警告 测试告警") && text.Contains("失败 测试失败"), "告警或失败标签丢失");
            Check(text.Contains("运行时 身份 版本=" + App.Version) && text.Contains("构建标识="), "构建身份信息丢失");
            Check(text.Contains("信息 电脑配置 系统：Windows") && text.Contains("电脑配置 处理器：") && text.Contains("电脑配置 内存：")
                && text.Contains("电脑配置 显卡") && !text.Contains("读取失败："), "启动日志缺少电脑配置");
            Check(text.Contains("信息 测试来源 | 重复次数=1") && text.Contains("已恢复"), "节流或恢复说明级别错误或丢失");
            long length = new FileInfo(Logger.LogPath).Length;
            Logger.WritesEnabled = false;
            Logger.Info("关闭日志后不应写入");
            Check(new FileInfo(Logger.LogPath).Length == length, "日志关闭后仍写入");
            Logger.WritesEnabled = true;
        }

        private static void CheckExplicitWriter()
        {
            Logger.LogPath = Path.Combine(Environment.CurrentDirectory, "explicit-severity-test.log");
            foreach (int language in new[] { Lang.Chinese, Lang.English, Lang.Portuguese })
            {
                Logger.Clear();
                Lang.Cur = language;
                int builds = 0;
                bool chinese = language != Lang.English;
                Logger.InfoFormat("{0} 个失败", "{0} failures", 0);
                Logger.Info(() => { builds++; return Lang.T("log.procnotify.3"); });
                Logger.Warn("需要重启", "Restart required");
                Logger.ErrorFormat("写入 {0} 未确认", "Write {0} unconfirmed", "test");
                Logger.Success("已完成", "Applied");
                Logger.RepeatedInfo("fixture", "retry pending", 100);
                Logger.RepeatedInfo("fixture", "retry pending", 101);
                Logger.RepeatedRecovered("fixture");
                Logger.RepeatedWarn("warning fixture", "priority check interrupted", 100);
                Logger.RepeatedWarn("warning fixture", "priority check interrupted", 101);
                Logger.RepeatedRecovered("warning fixture");

                string text = File.ReadAllText(Logger.LogPath);
                int warnings, errors;
                LogStreamView.CountIssues(text, out warnings, out errors);
                Check(warnings == 2 && errors == 1, "显式级别受正文关键词影响");
                Check(text.Contains(chinese ? "信息 0 个失败" : "INFO 0 failures"), "双语格式没有使用诊断语言");
                Check(builds == 1 && text.Contains(chinese ? "信息 进程发现快速通道不可用" : "INFO Process discovery fast path unavailable"), "日志构造器没有按诊断语言执行一次");
                Check(text.Contains(chinese ? "成功 已完成" : "PASS Applied"), "成功标签没有使用诊断语言");
                Check(File.ReadAllLines(Logger.LogPath).Length == 11, "重复信息或警告未合并");
            }
        }

        public static int Main()
        {
            try
            {
                CheckRecords();
                CheckWriter();
                CheckExplicitWriter();
                Console.WriteLine("通过：中文日志、新旧格式兼容、会话归属、级别与原始数据保留，共 " + checks + " 项检查；未启动产品、未访问真实设置。");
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
