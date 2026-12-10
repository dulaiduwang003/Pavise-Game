using System;
using System.Collections.Generic;

namespace PaviseApp
{
    // 一条 MCP prompt 文字在每次读取时生成 跟随当前界面语言
    internal sealed class McpPrompt
    {
        internal readonly string Name;
        private readonly Func<string> title, description, text;

        internal McpPrompt(string name, Func<string> title, Func<string> description, Func<string> text)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("MCP prompt name is required");
            Name = name; this.title = title; this.description = description; this.text = text;
        }

        internal string Title { get { return title(); } }
        internal string Description { get { return description(); } }
        internal string Text { get { return text(); } }
    }

    // MCP 的 JSON-RPC 处理 与传输方式无关 输入一条请求文本 输出响应文本 通知没有响应时返回 null
    internal sealed class McpProtocol
    {
        internal const string LatestVersion = "2025-06-18";
        private static readonly string[] SupportedVersions = { "2025-06-18", "2025-03-26", "2024-11-05" };

        internal const int ParseError = -32700, InvalidRequest = -32600, MethodNotFound = -32601, InvalidParams = -32602, InternalError = -32603;

        private readonly Dictionary<string, McpTool> tools = new Dictionary<string, McpTool>(StringComparer.Ordinal);
        private readonly List<McpTool> order = new List<McpTool>();
        private readonly List<McpPrompt> prompts = new List<McpPrompt>();
        private readonly string serverVersion;
        private readonly string instructions;
        private readonly object toolGate;

        // 每次调用工具后通知外部 用于写日志和显示最近调用
        internal Action<McpTool, bool> Called;
        internal Func<McpTool, McpArgs, object> InvokeTool { get; set; }

        internal McpProtocol(string serverVersion, string instructions, IEnumerable<McpTool> toolList, IEnumerable<McpPrompt> promptList = null, object toolGate = null)
        {
            this.serverVersion = serverVersion ?? "";
            this.instructions = instructions ?? "";
            this.toolGate = toolGate ?? new object();
            foreach (McpTool tool in toolList)
            {
                if (tools.ContainsKey(tool.Name)) throw new ArgumentException("Duplicate MCP tool " + tool.Name);
                tools.Add(tool.Name, tool);
                order.Add(tool);
            }
            if (promptList == null) return;
            foreach (McpPrompt prompt in promptList)
            {
                if (prompts.Exists(item => item.Name == prompt.Name)) throw new ArgumentException("Duplicate MCP prompt " + prompt.Name);
                prompts.Add(prompt);
            }
        }

        internal IList<McpTool> Tools { get { return order.AsReadOnly(); } }

        internal string Handle(string body, Func<bool> mayCallTool = null)
        {
            object message;
            try { message = McpJson.Parse(body); }
            catch (FormatException) { return McpJson.Write(Error(null, ParseError, "Parse error")); }
            var batch = message as List<object>;
            if (batch == null) return Serialize(HandleOne(message, mayCallTool));
            if (batch.Count == 0) return McpJson.Write(Error(null, InvalidRequest, "Empty batch"));
            // 有工具调用的批次与其它工具互斥 保留批次内部的执行顺序
            if (batch.Exists(IsToolCall))
            {
                lock (toolGate) return HandleBatch(batch, mayCallTool);
            }
            return HandleBatch(batch, mayCallTool);
        }

        private static bool IsToolCall(object message)
        {
            return Equals(Get(message as Dictionary<string, object>, "method"), "tools/call");
        }

        private string HandleBatch(List<object> batch, Func<bool> mayCallTool)
        {
            var responses = new List<object>();
            foreach (object item in batch)
            {
                object response = HandleOne(item, mayCallTool);
                if (response != null) responses.Add(response);
            }
            return responses.Count == 0 ? null : McpJson.Write(responses);
        }

        private static string Serialize(object response) { return response == null ? null : McpJson.Write(response); }

        private object HandleOne(object message, Func<bool> mayCallTool)
        {
            var request = message as Dictionary<string, object>;
            if (request == null || !Equals(Get(request, "jsonrpc"), "2.0")) return Error(null, InvalidRequest, "Invalid request");
            object id;
            bool hasId = request.TryGetValue("id", out id);
            if (hasId && id != null && !(id is string) && !(id is double)) return Error(null, InvalidRequest, "Invalid id");
            var method = Get(request, "method") as string;
            // 客户端发来的响应或通知不需要回复
            if (method == null) return hasId ? null : Error(null, InvalidRequest, "Missing method");
            if (!hasId) return null;
            var parameters = Get(request, "params") as Dictionary<string, object> ?? new Dictionary<string, object>(StringComparer.Ordinal);
            try
            {
                switch (method)
                {
                case "initialize": return Result(id, Initialize(parameters));
                case "ping": return Result(id, new Dictionary<string, object>(StringComparer.Ordinal));
                case "tools/list": return Result(id, ListTools());
                case "tools/call":
                    lock (toolGate)
                    {
                        if (mayCallTool != null && !mayCallTool()) return Error(id, InternalError, "MCP server is stopping");
                        return CallTool(id, parameters);
                    }
                case "prompts/list": return Result(id, ListPrompts());
                case "prompts/get": return GetPrompt(id, parameters);
                default: return Error(id, MethodNotFound, "Method not found: " + method);
                }
            }
            catch (Exception error)
            {
                return Error(id, InternalError, error.GetType().Name + ": " + error.Message);
            }
        }

        private Dictionary<string, object> Initialize(Dictionary<string, object> parameters)
        {
            var requested = Get(parameters, "protocolVersion") as string;
            string version = Array.IndexOf(SupportedVersions, requested) >= 0 ? requested : LatestVersion;
            var capabilities = new Dictionary<string, object>(StringComparer.Ordinal)
                { { "tools", new Dictionary<string, object>(StringComparer.Ordinal) { { "listChanged", false } } } };
            if (prompts.Count > 0) capabilities["prompts"] = new Dictionary<string, object>(StringComparer.Ordinal) { { "listChanged", false } };
            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "protocolVersion", version },
                { "capabilities", capabilities },
                { "serverInfo", new Dictionary<string, object>(StringComparer.Ordinal)
                    { { "name", "pavise" }, { "title", "Pavise" }, { "version", serverVersion } } },
                { "instructions", instructions }
            };
        }

        private Dictionary<string, object> ListTools()
        {
            var list = new List<object>(order.Count);
            foreach (McpTool tool in order) list.Add(tool.Describe());
            return new Dictionary<string, object>(StringComparer.Ordinal) { { "tools", list } };
        }

        // 常用任务 支持 prompts 的客户端可以直接选用 文字跟随 Pavise 当前的界面语言
        private Dictionary<string, object> ListPrompts()
        {
            var list = new List<object>(prompts.Count);
            foreach (McpPrompt prompt in prompts)
                list.Add(new Dictionary<string, object>(StringComparer.Ordinal)
                    { { "name", prompt.Name }, { "title", prompt.Title }, { "description", prompt.Description } });
            return new Dictionary<string, object>(StringComparer.Ordinal) { { "prompts", list } };
        }

        private object GetPrompt(object id, Dictionary<string, object> parameters)
        {
            var name = Get(parameters, "name") as string;
            McpPrompt prompt = name == null ? null : prompts.Find(item => item.Name == name);
            if (prompt == null) return Error(id, InvalidParams, "Unknown prompt: " + (name ?? ""));
            return Result(id, new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "description", prompt.Description },
                { "messages", new object[] { new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        { "role", "user" },
                        { "content", new Dictionary<string, object>(StringComparer.Ordinal) { { "type", "text" }, { "text", prompt.Text } } }
                    } } }
            });
        }

        private object CallTool(object id, Dictionary<string, object> parameters)
        {
            var name = Get(parameters, "name") as string;
            McpTool tool;
            if (name == null || !tools.TryGetValue(name, out tool)) return Error(id, InvalidParams, "Unknown tool: " + (name ?? ""));
            object rawArguments = Get(parameters, "arguments");
            if (rawArguments != null && !(rawArguments is Dictionary<string, object>)) return Error(id, InvalidParams, "Tool arguments must be an object");
            object value;
            bool failed = false;
            var arguments = rawArguments as Dictionary<string, object>;
            string invalid = tool.Validate(arguments);
            if (invalid != null) { value = invalid; failed = true; }
            else try
            {
                var input = new McpArgs(arguments);
                Func<McpTool, McpArgs, object> invoke = InvokeTool;
                value = invoke != null ? invoke(tool, input) : tool.Run(input);
            }
            catch (McpToolException error) { value = error.Message; failed = true; }
            catch (Exception error) { value = error.GetType().Name + ": " + error.Message; failed = true; }
            Action<McpTool, bool> called = Called;
            if (called != null) { try { called(tool, !failed); } catch { } }
            string text = value as string ?? McpJson.Write(value);
            return Result(id, new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "content", new object[] { new Dictionary<string, object>(StringComparer.Ordinal) { { "type", "text" }, { "text", text } } } },
                { "isError", failed }
            });
        }

        private static object Get(Dictionary<string, object> map, string key)
        {
            object value;
            return map != null && map.TryGetValue(key, out value) ? value : null;
        }

        private static Dictionary<string, object> Result(object id, object result)
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) { { "jsonrpc", "2.0" }, { "id", id }, { "result", result } };
        }

        internal static Dictionary<string, object> Error(object id, int code, string message)
        {
            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "jsonrpc", "2.0" },
                { "id", id },
                { "error", new Dictionary<string, object>(StringComparer.Ordinal)
                    { { "code", code }, { "message", message ?? "" } } }
            };
        }
    }
}
