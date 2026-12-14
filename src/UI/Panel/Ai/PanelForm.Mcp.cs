using System;
using System.Collections.Generic;
using System.Threading;

namespace PaviseApp
{
    // MCP 服务的启停和工具注册 工具按领域分在 PanelForm.McpTools.*.cs 里 执行时切到界面线程 走和界面点击相同的代码
    internal partial class PanelForm
    {
        private const int McpUiTimeoutMs = 30000;

        private readonly object mcpToolGate = new object();
        private McpServer mcpServer;
        private int mcpGeneration;
        [ThreadStatic]
        private static int? mcpInvokingGeneration;
        private string mcpLastError;
        private long mcpLastCallTicks;
        private string mcpLastCallName;

        internal bool McpRunning { get { return mcpServer != null; } }
        internal string McpLastError { get { return mcpLastError; } }

        internal string McpLastCall
        {
            get
            {
                long ticks = Interlocked.Read(ref mcpLastCallTicks);
                return ticks == 0 ? null : new DateTime(ticks, DateTimeKind.Utc).ToLocalTime().ToString("HH:mm:ss") + " · " + mcpLastCallName;
            }
        }

        // 每个领域一组 新增领域在这里加一行
        private IEnumerable<McpTool> McpTools()
        {
            var tools = new List<McpTool>();
            tools.AddRange(McpStatusTools());
            tools.AddRange(McpStrategyTools());
            tools.AddRange(McpConfigurationPresetTools());
            tools.AddRange(McpLibraryTools());
            tools.AddRange(McpProtectionTools());
            tools.AddRange(McpSystemTools());
            tools.AddRange(McpCheckupTools());
            tools.AddRange(McpCheckpointTools());
            tools.AddRange(McpGpuOverclockTools());
            return tools;
        }

        internal McpProtocol CreateMcpProtocol()
        {
            var protocol = new McpProtocol(App.Version, McpInstructions, McpTools(), McpPromptPreset.Prompts, mcpToolGate);
            int generation = Volatile.Read(ref mcpGeneration);
            protocol.InvokeTool = (tool, args) => InvokeMcpTool(generation, tool, args);
            protocol.Called = (tool, succeeded) =>
            {
                mcpLastCallName = tool.Name;
                Interlocked.Exchange(ref mcpLastCallTicks, DateTime.UtcNow.Ticks);
                // 只在 AI 页正开着时刷新最近调用 对局中连续调用不做多余的界面重排
                try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)RefreshAiPresentationIfShown); } catch (InvalidOperationException) { }
                if (!tool.ReadOnly)
                    Logger.Info(Logger.Format("MCP 调用 {0}{1}", "MCP call {0}{1}", tool.Name, succeeded ? "" : Logger.Text("（失败）", " (failed)")));
            };
            return protocol;
        }

        // 记录调用来自哪次服务启动 关停前已分派的请求不能转到新一轮服务执行
        private object InvokeMcpTool(int generation, McpTool tool, McpArgs args)
        {
            if (generation != Volatile.Read(ref mcpGeneration)) throw new McpToolException("MCP server is stopping");
            int? previous = mcpInvokingGeneration;
            mcpInvokingGeneration = generation;
            try { return tool.Run(args); }
            finally { mcpInvokingGeneration = previous; }
        }

        // 客户端连上时先收到这段介绍 get_tuning_context 开头也带上 写清楚一切都能回滚 免得 AI 把 Pavise 当成一次性改系统的工具
        internal const string McpInstructions = "Pavise is a free Windows game runtime resource orchestrator. These tools operate it exactly like clicking the same control in Pavise.\n"
            + "Everything Pavise does can be rolled back - to undo any change, just turn the same option off:\n"
            + "- Most features only act during a game session and restore automatically when the game exits.\n"
            + "- Persistent changes (system enhancements, GPU spoofing, checkup repairs, per-game CFG and fullscreen settings) keep a record of the original value; "
            + "turning the option off, or the matching restore action, puts the original back. After an abnormal exit Pavise restores on its next start.\n"
            + "- So you can try settings freely and measure; nothing is a one-way change.\n"
            + "Rules:\n"
            + "- Change the system only through these tools. Never edit the registry, services or power settings yourself or with other programs: "
            + "Pavise does not track or restore such changes, and it stops managing values that something else changed.\n"
            + "- If a request reports that a value was changed externally and ownership was released, request it again once; Pavise takes it over again.\n"
            + "- Results say when a restart is needed (for example system enhancements). Per-game settings usually apply from the next game session.\n"
            + "- For one-click configuration, use preview_configuration_preset and show the changes to the user before applying the approved preview. Both presets can turn off Windows security protections. Undo the latest preset with undo_configuration_preset.\n"
            + "- Add only real games to the library; use list_running_processes to pick the process that actually renders, and remove anything you added only for testing.\n"
            + "- Talk to the user in plain words with the names shown in Pavise (status, whitelist, game library, power plan). Never show tool names such as get_status to the user.\n"
            + "Tuning checklist - always give a recommendation for each of these, even when the user's goal is narrow:\n"
            + "- Run mode (set_scene_mode): smart if the user alt-tabs or keeps a browser or voice chat open; competitive for heavy background contention while staying in the game.\n"
            + "- Power plan (set_power_plan): managed is Pavise's software-scheduled plan matched to this CPU and is the recommended choice.\n"
            + "- Background governance (set_background_governance).\n"
            + "- If League of Legends is in the library (get_lol_status): turn on shell_launch_cleanup and headless_in_match; turn on family process suppression "
            + "(set_game_setting key GameFamilyBackground) - a real, effective optimization that only acts during matches and restores afterwards; turn it off only if lobby chat or loading misbehaves; "
            + "and recommend the add-on cleanup, which removes add-on layers such as the AI coach and recording and is one of the most effective League of Legends gains. "
            + "The tools cannot delete files, so when get_lol_status reports add-ons tell the user to run the cleanup from the League of Legends card after fully exiting the game and WeGame.\n"
            + "Start with get_tuning_context: it returns this PC's hardware, every feature with its key and purpose, and the current global and per-game settings.";

        internal bool StartMcp()
        {
            StopMcp();
            mcpLastError = null;
            string token = McpSettings.Token;
            if (token == null) { mcpLastError = Lang.Text("无法保存连接密钥", "Could not save the connection key"); return false; }
            McpServer server = null;
            try
            {
                server = new McpServer(CreateMcpProtocol(), McpSettings.Port, token);
                server.Failed = error => Logger.Warn(Logger.Format("MCP 请求处理失败：{0}", "MCP request failed: {0}", error.GetType().Name + ": " + error.Message));
                server.Start();
                mcpServer = server;
                Logger.Info(Logger.Format("MCP 服务已启动 {0}", "MCP server started {0}", McpServer.Endpoint(McpSettings.Port)));
                return true;
            }
            catch (Exception error)
            {
                if (server != null) server.Dispose();
                mcpLastError = error.Message;
                Logger.Warn(Logger.Format("MCP 服务启动失败：{0}", "MCP server failed to start: {0}", error.Message));
                return false;
            }
        }

        internal void StopMcp()
        {
            Interlocked.Increment(ref mcpGeneration);
            McpServer server = mcpServer;
            mcpServer = null;
            if (server == null) return;
            server.Dispose();
            Logger.Info(Logger.Text("MCP 服务已停止", "MCP server stopped"));
        }

        private void StartMcpIfEnabled()
        {
            if (mcpServer == null && McpSettings.Enabled) StartMcp();
        }

        // 只取消超时而尚未开始的操作 已开始的工作仍等到实际结果
        private T OnUi<T>(Func<T> work)
        {
            int generation = mcpInvokingGeneration ?? Volatile.Read(ref mcpGeneration);
            if (IsDisposed || Disposing || generation != Volatile.Read(ref mcpGeneration)) throw new McpToolException("Pavise is closing");
            if (!InvokeRequired) return work();
            T result = default(T);
            Exception failure = null;
            const int Pending = 0, Running = 1, Cancelled = 2;
            int state = Pending;
            using (var done = new ManualResetEvent(false))
            {
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        if (Interlocked.CompareExchange(ref state, Running, Pending) != Pending) return;
                        try
                        {
                            if (IsDisposed || Disposing || generation != Volatile.Read(ref mcpGeneration))
                                throw new McpToolException("Pavise is closing");
                            result = work();
                        }
                        catch (Exception error) { failure = error; }
                        finally { done.Set(); }
                    });
                }
                catch (InvalidOperationException) { throw new McpToolException("Pavise window is not ready"); }
                if (!done.WaitOne(McpUiTimeoutMs))
                {
                    if (Interlocked.CompareExchange(ref state, Cancelled, Pending) == Pending)
                        throw new McpToolException("Pavise UI did not respond within 30 seconds");
                    done.WaitOne();
                }
            }
            if (failure is McpToolException) throw failure;
            if (failure != null) throw new McpToolException(failure.GetType().Name + ": " + failure.Message);
            return result;
        }

        private void OnUi(Action work)
        {
            OnUi<bool>(() => { work(); return true; });
        }

        // 工具通用的返回值
        private static Dictionary<string, object> McpOk(string message = null)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal) { { "ok", true } };
            if (message != null) result["message"] = message;
            return result;
        }

        private static Dictionary<string, object> McpMap(params object[] pairs)
        {
            var map = new Dictionary<string, object>(StringComparer.Ordinal);
            for (int i = 0; i + 1 < pairs.Length; i += 2) map[(string)pairs[i]] = pairs[i + 1];
            return map;
        }
    }
}
