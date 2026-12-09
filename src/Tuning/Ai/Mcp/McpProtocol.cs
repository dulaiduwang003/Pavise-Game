using System;
using System.Collections.Generic;

namespace PaviseApp
{
    // MCP 的 JSON-RPC 处理 与传输方式无关 输入一条请求文本 输出响应文本 通知没有响应时返回 null
    internal sealed class McpProtocol
    {
        internal const string LatestVersion = "2025-06-18";
        private static readonly string[] SupportedVersions = { "2025-06-18", "2025-03-26", "2024-11-05" };

        internal const int ParseError = -32700, InvalidRequest = -32600, MethodNotFound = -32601, InvalidParams = -32602, InternalError = -32603;

        private readonly Dictionary<string, McpTool> tools = new Dictionary<string, McpTool>(StringComparer.Ordinal);
        private readonly List<McpTool> order = new List<McpTool>();
        private readonly Dictionary<string, McpResource> resources = new Dictionary<string, McpResource>(StringComparer.Ordinal);
        private readonly List<McpResource> resourceOrder = new List<McpResource>();
        private readonly string serverVersion;
        private readonly string instructions;

        // 每次调用工具后通知外部 用于写日志和显示最近调用
        internal Action<McpTool, bool> Called;

        internal McpProtocol(string serverVersion, string instructions, IEnumerable<McpTool> toolList)
            : this(serverVersion, instructions, toolList, null)
        {
        }

        internal McpProtocol(string serverVersion, string instructions, IEnumerable<McpTool> toolList, IEnumerable<McpResource> resourceList)
        {
            this.serverVersion = serverVersion ?? "";
            this.instructions = instructions ?? "";
            if (toolList != null)
            {
                foreach (McpTool tool in toolList)
                {
                    if (tools.ContainsKey(tool.Name)) throw new ArgumentException("Duplicate MCP tool " + tool.Name);
                    tools.Add(tool.Name, tool);
                    order.Add(tool);
                }
            }
            if (resourceList != null)
            {
                foreach (McpResource resource in resourceList)
                {
                    if (resources.ContainsKey(resource.Uri)) throw new ArgumentException("Duplicate MCP resource " + resource.Uri);
                    resources.Add(resource.Uri, resource);
                    resourceOrder.Add(resource);
                }
            }
        }

        internal IList<McpTool> Tools { get { return order.AsReadOnly(); } }

        internal IList<McpResource> Resources { get { return resourceOrder.AsReadOnly(); } }

        internal string Handle(string body)
        {
            object message;
            try { message = McpJson.Parse(body); }
            catch (FormatException) { return McpJson.Write(Error(null, ParseError, "Parse error")); }
            var batch = message as List<object>;
            if (batch == null) return Serialize(HandleOne(message));
            if (batch.Count == 0) return McpJson.Write(Error(null, InvalidRequest, "Empty batch"));
            var responses = new List<object>();
            foreach (object item in batch)
            {
                object response = HandleOne(item);
                if (response != null) responses.Add(response);
            }
            return responses.Count == 0 ? null : McpJson.Write(responses);
        }

        private static string Serialize(object response) { return response == null ? null : McpJson.Write(response); }

        private object HandleOne(object message)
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
                case "tools/call": return CallTool(id, parameters);
                case "resources/list": return resourceOrder.Count == 0 ? Error(id, MethodNotFound, "Method not found: " + method) : Result(id, ListResources());
                case "resources/read": return resourceOrder.Count == 0 ? Error(id, MethodNotFound, "Method not found: " + method) : ReadResource(id, parameters);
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
            {
                { "tools", new Dictionary<string, object>(StringComparer.Ordinal) { { "listChanged", false } } }
            };
            if (resourceOrder.Count > 0)
            {
                capabilities["resources"] = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    { "subscribe", false },
                    { "listChanged", false }
                };
            }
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

        private Dictionary<string, object> ListResources()
        {
            var list = new List<object>(resourceOrder.Count);
            foreach (McpResource resource in resourceOrder) list.Add(resource.Describe());
            return new Dictionary<string, object>(StringComparer.Ordinal) { { "resources", list } };
        }

        private object ReadResource(object id, Dictionary<string, object> parameters)
        {
            var uri = Get(parameters, "uri") as string;
            McpResource resource;
            if (string.IsNullOrEmpty(uri) || !resources.TryGetValue(uri, out resource))
            {
                return Error(id, InvalidParams, "Unknown resource: " + (uri ?? ""));
            }
            object value = resource.Read();
            string text = value as string ?? McpJson.Write(value);
            return Result(id, new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "contents", new object[] { new Dictionary<string, object>(StringComparer.Ordinal) { { "uri", resource.Uri }, { "mimeType", resource.MimeType }, { "text", text } } } }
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
            else try { value = tool.Run(new McpArgs(arguments)); }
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
