using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

namespace PaviseApp
{
    // 核对功能目录 MCP 工具和对照表 新功能漏接 工具改名或对照表过期都会失败
    internal static class McpCoverageChecks
    {
        private static int checks;
        private static void Check(bool ok, string why) { checks++; if (!ok) throw new InvalidOperationException(why); }

        private static List<McpTool> RegisteredTools()
        {
            // 工具注册只构造说明和参数结构 不需要真实窗口
            var form = (PanelForm)FormatterServices.GetUninitializedObject(typeof(PanelForm));
            MethodInfo method = typeof(PanelForm).GetMethod("McpTools", BindingFlags.Instance | BindingFlags.NonPublic);
            Check(method != null, "PanelForm.McpTools is missing");
            return ((IEnumerable<McpTool>)method.Invoke(form, null)).ToList();
        }

        // 复制给 AI 的内容 带地址 密钥 目标和第一步要调用的工具 网页版走完整提示词
        private static void ClientPrompts()
        {
            const string endpoint = "http://127.0.0.1:47863/mcp", token = "fixture-token-0123456789abcdef0123";
            foreach (int language in new[] { Lang.Chinese, Lang.English, Lang.Portuguese })
                using (Lang.Override(language))
                {
                    string text = McpClientPrompt.Build(McpClient.Agent, endpoint, token, "CS2 steady FPS");
                    Check(text.Contains(endpoint) && text.Contains("Authorization: Bearer " + token) && text.Contains("CS2 steady FPS")
                        && text.Contains("get_tuning_context") && text.Contains("get_status") && text.Contains("claude mcp add --transport http pavise "),
                        "copied text lacks connection, goal or first steps: " + language);
                    Check(text.Length < 1800, "copied text is no longer short: " + text.Length);
                    Check(text.Contains(Lang.Text("都能回滚", "can be rolled back")) || (language == Lang.Portuguese && text.Contains("pode ser desfeita")), "copied text does not say every change can be rolled back: " + language);
                    Check(!McpClientPrompt.Build(McpClient.Agent, endpoint, token, " ").Contains(": " + Environment.NewLine), "blank goal left an empty goal line");
                    foreach (string shown in new[] { text, McpClientPrompt.Kinds, McpClientPrompt.PasteHint(McpClient.Agent), McpClientPrompt.PasteHint(McpClient.Web), McpClientPrompt.Label(McpClient.Web) })
                    {
                        Check(shown.Length > 0, "client text missing");
                        if (language != Lang.Chinese) Check(!shown.Any(c => c >= '一' && c <= '鿿'), "client text is not translated: " + shown);
                    }
                }
            bool web = false;
            try { McpClientPrompt.Build(McpClient.Web, endpoint, token, ""); } catch (ArgumentException) { web = true; }
            Check(web && !McpClientPrompt.UsesMcp(McpClient.Web) && McpClientPrompt.UsesMcp(McpClient.Agent), "web AI must use the full prompt");
            Check(McpClientPrompt.Selected == McpClient.Agent && McpClientPrompt.Select(McpClient.Web) && McpClientPrompt.Selected == McpClient.Web, "client choice is not remembered");
        }

        private static void TelemetryResourcesAndCheckpoints()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "Pavise-TelTest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string prevSessions = SessionTelemetryStore.PathForTest;
            string prevCheckpoints = TuningCheckpointStore.PathForTest;
            try
            {
                SessionTelemetryStore.PathForTest = Path.Combine(tempDir, SessionTelemetryStore.FileName);
                TuningCheckpointStore.PathForTest = Path.Combine(tempDir, TuningCheckpointStore.FileName);

                var form = (PanelForm)FormatterServices.GetUninitializedObject(typeof(PanelForm));
                McpProtocol liveProtocol = form.CreateMcpProtocol();
                string initJson = liveProtocol.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}");
                var initResult = (Dictionary<string, object>)((Dictionary<string, object>)McpJson.Parse(initJson))["result"];
                var caps = (Dictionary<string, object>)initResult["capabilities"];
                Check(caps.ContainsKey("resources"), "CreateMcpProtocol must advertise resources capability");

                string listJson = liveProtocol.Handle("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"resources/list\"}");
                Check(listJson.Contains("pavise://sessions/latest") && listJson.Contains("pavise://sessions/history"),
                    "CreateMcpProtocol resources/list missing session URIs");

                string emptyLatest = liveProtocol.Handle("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"resources/read\",\"params\":{\"uri\":\"pavise://sessions/latest\"}}");
                Check(emptyLatest.Contains("\\\"available\\\":false"), "empty latest session resource should report available=false");

                // 验证被动采样统计、热量叠加、20 条环形缓冲区上限与 A/B 对比
                var settingsA = new Dictionary<string, string>(StringComparer.Ordinal) { { "policy.NvMaxPerf", "0" }, { "game.GameNvLowLatencyV1", "0" } };
                string hashA = SessionTelemetryStore.ComputeHash(settingsA);
                SessionTelemetryRecorder.BeginSession("GameAlpha", "p1", 1234, 999L, "smart", false, settingsA, hashA);
                var intervalsA = new List<double>(1000);
                for (int i = 0; i < 990; i++) intervalsA.Add(10.0);
                for (int i = 0; i < 9; i++) intervalsA.Add(20.0);
                intervalsA.Add(100.0);
                SessionTelemetryRecorder.RecordFrameIntervals(1234, 999L, intervalsA);
                SessionTelemetryRecorder.RecordPausedServices(new[] { "wuauserv", "DoSvc" });
                SessionTelemetryRecorder.RecordPausedServices(new[] { "DoSvc", "bits" });
                SessionTelemetryRecorder.RecordThermal(new ThermalPowerSnapshot
                {
                    GpuTemperatureCelsius = 66.0,
                    GpuBoardPowerWatts = 190.0,
                    CpuPackagePowerWatts = 55.0,
                    CpuTemperatureCelsius = 62.0,
                    GpuThrottled = true,
                    GpuThermalThrottled = true,
                    GpuThrottleReasons = "thermal,power"
                });
                SessionTelemetryRecorder.RecordThermal(new ThermalPowerSnapshot
                {
                    GpuTemperatureCelsius = 74.0,
                    GpuBoardPowerWatts = 210.0,
                    CpuPackagePowerWatts = 65.0
                });
                SessionTelemetryEntry baseline = SessionTelemetryRecorder.CompleteAndSave("GameAlpha", 95.0, 4, settingsA, hashA);
                Check(baseline != null && baseline.FrameSamples == 1000 && baseline.Stutters == 1
                    && Math.Abs(baseline.Low1Fps.Value - (10000.0 / 280.0)) < 0.05
                    && Math.Abs(baseline.Low01Fps.Value - 10.0) < 0.05
                    && baseline.PausedServiceCount == 3 && baseline.SuppressedCount == 4
                    && baseline.PeakGpuTempCelsius == 74.0 && baseline.AvgGpuTempCelsius == 70.0
                    && baseline.GpuThrottled && baseline.GpuThermalThrottled
                    && baseline.ThrottleFlags.Contains("thermal") && baseline.SettingsHash == hashA,
                    "session telemetry computation mismatch");

                var settingsB = new Dictionary<string, string>(StringComparer.Ordinal) { { "policy.NvMaxPerf", "1" }, { "game.GameNvLowLatencyV1", "1" } };
                string hashB = SessionTelemetryStore.ComputeHash(settingsB);
                SessionTelemetryRecorder.BeginSession("GameAlpha", "p1", 1235, 1001L, "competitive", false, settingsB, hashB);
                var intervalsB = new List<double>(1000);
                for (int i = 0; i < 1000; i++) intervalsB.Add(8.0);
                SessionTelemetryRecorder.RecordFrameIntervals(1235, 1001L, intervalsB);
                SessionTelemetryEntry candidate = SessionTelemetryRecorder.CompleteAndSave("GameAlpha", 90.0, 2, settingsB, hashB);
                Check(candidate != null && Math.Abs(candidate.AverageFps.Value - 125.0) < 0.05 && candidate.Stutters == 0,
                    "candidate session telemetry mismatch");

                Dictionary<string, object> diff = SessionTelemetryStore.Compare(baseline, candidate);
                Check((bool)diff["settingsChanged"] && ((List<object>)diff["settingsDelta"]).Count == 2
                    && (double)((Dictionary<string, object>)diff["metrics"])["averageFpsDelta"] > 20.0
                    && (int)((Dictionary<string, object>)diff["metrics"])["stuttersDelta"] == -1,
                    "compare_session_telemetry diff mismatch");

                string latestAfter = liveProtocol.Handle("{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"resources/read\",\"params\":{\"uri\":\"pavise://sessions/latest\"}}");
                Check(latestAfter.Contains(candidate.Id) && latestAfter.Contains("\\\"available\\\":true"),
                    "resources/read latest did not reflect recorded session");

                for (int i = 0; i < 25; i++)
                {
                    SessionTelemetryStore.Add(new SessionTelemetryEntry
                    {
                        Id = "ring-" + i,
                        Game = "RingGame",
                        EndedUtc = DateTime.UtcNow.ToString("o"),
                        SettingsHash = "h" + i
                    });
                }
                List<SessionTelemetryEntry> ring = SessionTelemetryStore.Load();
                Check(ring.Count == SessionTelemetryStore.MaxEntries && ring[0].Id == "ring-24" && ring[19].Id == "ring-5",
                    "session telemetry ring buffer failed bounded 20-entry retention");

                // 验证全局设置与逐游戏覆盖的检查点创建及确定性回滚
                Settings.UseTransientStoreForCurrentProcess();
                Settings.Save("NvMaxPerf", false);
                Settings.Save("GmPauseUpdate", false);
                Settings.Save("GameDvrOff", true);
                Settings.Save(PolicyCatalog.KeyGlobalTimer, false);
                Settings.SaveStr(LaboratoryPower.IdleKey, "default");

                GameMode gm = new GameMode(tempDir, null);
                var profile = new GameProfile { Id = "cp-game-1", Name = "CheckpointGame", ExecutablePath = "C:\\Games\\TestGame.exe", ForceTrigger = false };
                profile.Overrides[PolicyCatalog.KeyGameLowLatency] = "0";
                var profilesField = typeof(GameMode).GetField("profiles", BindingFlags.Instance | BindingFlags.NonPublic);
                ((List<GameProfile>)profilesField.GetValue(gm)).Add(profile);

                TuningCheckpoint cp = TuningCheckpointStore.Capture(gm, "pre-tune");
                Check(cp != null && !string.IsNullOrEmpty(cp.Id) && !cp.GlobalTimerEnabled && cp.Games.Count == 1 && TuningCheckpointStore.Find(cp.Id) != null,
                    "checkpoint capture failed");

                Settings.Save("NvMaxPerf", true);
                Settings.Save("GmPauseUpdate", true);
                Settings.Save("GameDvrOff", false);
                Check(gm.SetEnvironmentPreference(PolicyCatalog.KeyGlobalTimer, true), "failed to mutate AutoGlobalTimer");
                Settings.SaveStr(LaboratoryPower.IdleKey, "threshold");
                Check(gm.SetProfileOverride("cp-game-1", PolicyCatalog.KeyGameLowLatency, "1"), "failed to mutate LowLatency override");
                Check(gm.SetProfileOverride("cp-game-1", PolicyCatalog.KeyBoost, "0"), "failed to add Boost override");

                TuningCheckpointRollbackResult rolled = TuningCheckpointStore.Rollback(cp.Id, null, gm, null);
                Check(rolled.RestoredGlobalCount >= 4 && rolled.RestoredGameCount == 1 && rolled.Skipped.Count == 0
                    && string.Equals(rolled.SettingsHash, cp.SettingsHash, StringComparison.Ordinal),
                    "checkpoint rollback mismatch: global=" + rolled.RestoredGlobalCount + " game=" + rolled.RestoredGameCount
                    + " hashMatch=" + string.Equals(rolled.SettingsHash, cp.SettingsHash, StringComparison.Ordinal)
                    + " skipped=" + McpJson.Write(rolled.Skipped));
                Check(!Settings.Load("NvMaxPerf", true) && !Settings.Load("GmPauseUpdate", true)
                    && Settings.Load("GameDvrOff", false)
                    && !PerformancePolicy.EnvironmentPreference(PolicyCatalog.KeyGlobalTimer)
                    && Settings.LoadStr(LaboratoryPower.IdleKey, "") == "default",
                    "global settings were not restored deterministically: NvMaxPerf=" + Settings.Load("NvMaxPerf", true)
                    + " GmPauseUpdate=" + Settings.Load("GmPauseUpdate", true)
                    + " GameDvrOff=" + Settings.Load("GameDvrOff", false)
                    + " GlobalTimer=" + PerformancePolicy.EnvironmentPreference(PolicyCatalog.KeyGlobalTimer)
                    + " Idle=" + Settings.LoadStr(LaboratoryPower.IdleKey, ""));
                GameProfile restoredProfile = gm.GetProfiles().FirstOrDefault(p => p.Id == "cp-game-1");
                Check(restoredProfile != null && restoredProfile.Overrides[PolicyCatalog.KeyGameLowLatency] == "0"
                    && !restoredProfile.Overrides.ContainsKey(PolicyCatalog.KeyBoost),
                    "per-game overrides were not rolled back deterministically");

                using (var thermalProbe = new OverviewThermalProbe())
                {
                    ThermalPowerSnapshot snap = thermalProbe.Sample();
                    Check(snap != null, "OverviewThermalProbe.Sample returned null");
                    thermalProbe.Reset();
                }
            }
            finally
            {
                SessionTelemetryRecorder.DiscardSession();
                SessionTelemetryStore.PathForTest = prevSessions;
                TuningCheckpointStore.PathForTest = prevCheckpoints;
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); }
                catch { }
            }
        }

        private static int Main()
        {
            try
            {
                Logger.WritesEnabled = false; Settings.UseTransientStoreForCurrentProcess(); Lang.Cur = 0;
                List<string> keys = AiTuningFeatureCatalog.Keys();
                Check(keys.Count > 80 && keys.Distinct(StringComparer.Ordinal).Count() == keys.Count, "feature catalog keys are missing or repeated");
                foreach (string key in keys)
                {
                    bool exposed = McpCoverage.Exposed.ContainsKey(key), excluded = McpCoverage.Excluded.ContainsKey(key);
                    Check(exposed != excluded, "feature must be either exposed through MCP or explicitly excluded: " + key);
                }
                foreach (string key in McpCoverage.Exposed.Keys.Concat(McpCoverage.Excluded.Keys))
                    Check(keys.Contains(key), "MCP coverage lists a feature that is no longer in the catalog: " + key);
                foreach (var reason in McpCoverage.Excluded) Check(reason.Value.Length > 4, "exclusion has no reason: " + reason.Key);

                List<McpTool> tools = RegisteredTools();
                var protocol = new McpProtocol(App.Version, "", tools);
                var names = new HashSet<string>(tools.Select(tool => tool.Name), StringComparer.Ordinal);
                Check(names.Count == tools.Count && tools.Count >= 60, "MCP tool list is too small or repeats names: " + tools.Count);
                foreach (var entry in McpCoverage.Exposed)
                {
                    Check(entry.Value.Length > 0, "exposed feature names no tool: " + entry.Key);
                    foreach (string tool in entry.Value) Check(names.Contains(tool), "coverage names an unknown MCP tool: " + entry.Key + " -> " + tool);
                }
                foreach (McpTool tool in tools)
                {
                    Check(System.Text.RegularExpressions.Regex.IsMatch(tool.Name, "^[a-z][a-z0-9_]{2,63}$"), "tool name is not snake_case: " + tool.Name);
                    Check(tool.Description.Length >= 20, "tool description is too short: " + tool.Name);
                    Check(McpJson.Parse(McpJson.Write(tool.Describe())) is Dictionary<string, object>, "tool description is not valid JSON: " + tool.Name);
                    foreach (string banned in new[] { "uninstall", "shader", "reset_settings", "install_update", "addon", "factory" })
                        Check(tool.Name.IndexOf(banned, StringComparison.Ordinal) < 0, "excluded operation exposed: " + tool.Name);
                }
                string listed = protocol.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}");
                Check(listed.Contains("\"set_game_setting\"") && listed.Contains("\"list_running_processes\""), "tools/list misses core tools");
                ClientPrompts();
                TelemetryResourcesAndCheckpoints();
                Console.WriteLine("PASS MCP coverage features=" + keys.Count + " tools=" + tools.Count + " excluded=" + McpCoverage.Excluded.Count + " checks=" + checks);
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }

    internal static partial class SelfTests
    {
        public static bool TryHandleRuntimeMode(string[] args) { throw new InvalidOperationException("Coverage checks cannot start Pavise"); }
    }
}
