using System;
using System.Collections.Generic;
using System.Threading;

namespace PaviseApp
{
    // MCP 服务的启停和工具注册 工具按领域分在 PanelForm.McpTools.*.cs 里 执行时切到界面线程 走和界面点击相同的代码
    internal partial class PanelForm
    {
        private const int McpUiTimeoutMs = 30000;

        private McpServer mcpServer;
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
                string name = Volatile.Read(ref mcpLastCallName);
                return ticks == 0 ? null : new DateTime(ticks, DateTimeKind.Utc).ToLocalTime().ToString("HH:mm:ss") + " · " + (name ?? "");
            }
        }

        // 每个领域一组 新增领域在这里加一行
        private IEnumerable<McpTool> McpTools()
        {
            var tools = new List<McpTool>();
            tools.AddRange(McpStatusTools());
            tools.AddRange(McpStrategyTools());
            tools.AddRange(McpLibraryTools());
            tools.AddRange(McpProtectionTools());
            tools.AddRange(McpSystemTools());
            tools.AddRange(McpCheckupTools());
            tools.AddRange(McpBenchTools());
            return tools;
        }

        internal McpProtocol CreateMcpProtocol()
        {
            var protocol = new McpProtocol(App.Version, McpInstructions, McpTools());
            protocol.Called = (tool, succeeded) =>
            {
                Volatile.Write(ref mcpLastCallName, tool.Name ?? "");
                Interlocked.Exchange(ref mcpLastCallTicks, DateTime.UtcNow.Ticks);
                // 只在 AI 页正开着时刷新最近调用 对局中连续调用不做多余的界面重排
                try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)RefreshAiPresentationIfShown); } catch (InvalidOperationException) { }
                if (!tool.ReadOnly)
                    Logger.Info(Logger.Format("MCP 调用 {0}{1}", "MCP call {0}{1}", tool.Name, succeeded ? "" : Logger.Text("（失败）", " (failed)")));
            };
            return protocol;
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
            + "- Add only real games to the library; use list_running_processes to pick the process that actually renders, and remove anything you added only for testing.\n"
            + "- To measure the effect of a change, run start_bench before and after it (it takes several minutes and the user must not touch the PC meanwhile).\n"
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

        // 在界面线程执行并等待结果 界面忙超过 30 秒时返回失败 不让客户端一直挂着
        private T OnUi<T>(Func<T> work)
        {
            if (IsDisposed || Disposing) throw new McpToolException("Pavise is closing");
            if (!InvokeRequired) return work();
            T result = default(T);
            Exception failure = null;
            const int Pending = 0, Running = 1, TimedOut = 2;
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
                            if (IsDisposed || Disposing) throw new McpToolException("Pavise is closing");
                            result = work();
                        }
                        catch (Exception error) { failure = error; }
                        finally { try { done.Set(); } catch (ObjectDisposedException) { } }
                    });
                }
                catch (InvalidOperationException) { throw new McpToolException("Pavise window is not ready"); }
                if (!done.WaitOne(McpUiTimeoutMs))
                {
                    if (Interlocked.CompareExchange(ref state, TimedOut, Pending) == Pending || !done.WaitOne(5000))
                    {
                        throw new McpToolException("Pavise UI did not respond within 30 seconds");
                    }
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
