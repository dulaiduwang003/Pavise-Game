using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PaviseApp
{
    // MCP 框架检查 JSON 协议 口令与来源校验 以及本机 HTTP 往返 只编译 Mcp 目录 不启动 Pavise
    internal static class McpProtocolChecks
    {
        private static int checks;
        private static void Check(bool ok, string why) { Interlocked.Increment(ref checks); if (!ok) throw new InvalidOperationException(why); }

        private static bool Throws(Action action)
        {
            try { action(); return false; }
            catch (FormatException) { return true; }
        }

        private static void Json()
        {
            var value = (Dictionary<string, object>)McpJson.Parse("{\"a\":[1,2.5,-3e2,true,false,null],\"b\":{\"c\":\"x\\\"y\\\\z\\n\\u4e2d\"},\"d\":\"\"}");
            var list = (List<object>)value["a"];
            Check((double)list[0] == 1 && (double)list[1] == 2.5 && (double)list[2] == -300 && (bool)list[3] && !(bool)list[4] && list[5] == null, "scalar parse");
            Check((string)((Dictionary<string, object>)value["b"])["c"] == "x\"y\\z\n中" && (string)value["d"] == "", "string escapes");
            string written = McpJson.Write(value);
            Check(McpJson.Write(McpJson.Parse(written)) == written, "round trip is stable");
            Check(McpJson.Write("a\u0001b\u2028") == "\"a\\u0001b\\u2028\"", "control and separator characters are escaped");
            Check(McpJson.Write(new Dictionary<string, object> { { "n", 3 }, { "f", 0.5 }, { "nan", double.NaN }, { "e", PerformanceProbe.Alpha } })
                == "{\"n\":3,\"f\":0.5,\"nan\":null,\"e\":\"Alpha\"}", "numbers, NaN and enums");
            foreach (string bad in new[] { "", "{", "[1,]", "{\"a\" 1}", "\"\\x\"", "tru", "{} x", "\"a\nb\"", "01", "-01", "1.", "1.e2", "-.5", "2e+", "1e400" })
                Check(Throws(() => McpJson.Parse(bad)), "malformed JSON accepted: " + bad);
            Check((double)McpJson.Parse("0") == 0 && (double)McpJson.Parse("-0.25e+2") == -25, "zero and a signed exponent are valid");
            Check(Throws(() => McpJson.Parse(new string('[', 70) + new string(']', 70))), "deep nesting accepted");
        }

        private enum PerformanceProbe { Alpha }

        private static McpProtocol Protocol(List<string> calls)
        {
            var tools = new[]
            {
                new McpTool("echo", "Echo", new McpSchema().Str("text", "Text").Int("times", "Times", false, 1, 3), true,
                    args => new Dictionary<string, object> { { "text", args.Str("text") }, { "times", args.IntOr("times", 1) } }),
                new McpTool("fail", "Fail", null, false, args => { throw new McpToolException("nope"); }),
                new McpTool("crash", "Crash", null, false, args => { throw new InvalidOperationException("boom"); })
            };
            var protocol = new McpProtocol("9.9", "hello", tools);
            protocol.Called = (tool, ok) => calls.Add(tool.Name + ":" + ok);
            return protocol;
        }

        private static Dictionary<string, object> Call(McpProtocol protocol, string body)
        {
            string answer = protocol.Handle(body);
            return answer == null ? null : (Dictionary<string, object>)McpJson.Parse(answer);
        }

        private static Dictionary<string, object> Map(object value) { return (Dictionary<string, object>)value; }

        private static void Protocol()
        {
            var calls = new List<string>();
            McpProtocol protocol = Protocol(calls);
            var init = Map(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-03-26\"}}")["result"]);
            Check((string)init["protocolVersion"] == "2025-03-26", "supported version echoed");
            Check((string)Map(init["serverInfo"])["version"] == "9.9" && (string)init["instructions"] == "hello", "server info");
            Check(Map(Map(init["capabilities"])["tools"]).ContainsKey("listChanged"), "tools capability");
            init = Map(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":\"x\",\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"1999-01-01\"}}")["result"]);
            Check((string)init["protocolVersion"] == McpProtocol.LatestVersion, "unknown version falls back to latest");

            Check(Call(protocol, "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}") == null, "notifications get no response");
            Check(Map(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"ping\"}")["result"]).Count == 0, "ping");

            var list = (List<object>)Map(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/list\"}")["result"])["tools"];
            Check(list.Count == 3 && (string)Map(list[0])["name"] == "echo", "tool list order");
            var schema = Map(Map(list[0])["inputSchema"]);
            Check((string)schema["type"] == "object" && ((List<object>)schema["required"]).Count == 1 && (bool)schema["additionalProperties"] == false, "input schema");
            Check((bool)Map(Map(list[0])["annotations"])["readOnlyHint"] && !(bool)Map(Map(list[1])["annotations"])["readOnlyHint"], "read-only annotation");

            var ok = Map(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"echo\",\"arguments\":{\"text\":\"hi\",\"times\":2}}}")["result"]);
            Check(!(bool)ok["isError"], "successful call");
            string text = (string)Map(((List<object>)ok["content"])[0])["text"];
            Check(text == "{\"text\":\"hi\",\"times\":2}", "tool result serialized as text");
            var missing = Map(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/call\",\"params\":{\"name\":\"echo\",\"arguments\":{}}}")["result"]);
            Check((bool)missing["isError"], "missing argument is a tool error");
            var wrongType = Map(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"tools/call\",\"params\":{\"name\":\"echo\",\"arguments\":{\"text\":\"a\",\"times\":1.5}}}")["result"]);
            Check((bool)wrongType["isError"], "non-integer rejected");
            foreach (string bad in new[] { "{\"text\":\"a\",\"times\":4}", "{\"text\":\"a\",\"times\":0}", "{\"text\":\"a\",\"extra\":1}", "{\"text\":5}", "{\"text\":\"a\",\"mode\":\"x\"}" })
            {
                var rejected = Map(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":13,\"method\":\"tools/call\",\"params\":{\"name\":\"echo\",\"arguments\":" + bad + "}}")["result"]);
                Check((bool)rejected["isError"], "schema violation reached the tool: " + bad);
            }
            Check((bool)Map(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/call\",\"params\":{\"name\":\"fail\"}}")["result"])["isError"], "tool exception becomes isError");
            Check((bool)Map(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":8,\"method\":\"tools/call\",\"params\":{\"name\":\"crash\"}}")["result"])["isError"], "unexpected exception becomes isError");
            Check((double)Map(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"tools/call\",\"params\":{\"name\":\"nope\"}}")["error"])["code"] == McpProtocol.InvalidParams, "unknown tool is invalid params");
            Check((double)Map(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":10,\"method\":\"tools/call\",\"params\":{\"name\":\"echo\",\"arguments\":[1]}}")["error"])["code"] == McpProtocol.InvalidParams, "array arguments rejected");
            Check(string.Join(",", calls) == "echo:True,echo:False,echo:False,echo:False,echo:False,echo:False,echo:False,echo:False,fail:False,crash:False", "call notifications: " + string.Join(",", calls));

            Check((double)Map(Call(protocol, "{bad")["error"])["code"] == McpProtocol.ParseError, "parse error");
            Check((double)Map(Call(protocol, "{\"id\":1,\"method\":\"ping\"}")["error"])["code"] == McpProtocol.InvalidRequest, "missing jsonrpc");
            Check((double)Map(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":{},\"method\":\"ping\"}")["error"])["code"] == McpProtocol.InvalidRequest, "object id rejected");
            Check((double)Map(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":11,\"method\":\"resources/list\"}")["error"])["code"] == McpProtocol.MethodNotFound, "unknown method");
            Check(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":12,\"result\":{}}") == null, "client responses ignored");

            var batch = (List<object>)McpJson.Parse(protocol.Handle("[{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"},{\"jsonrpc\":\"2.0\",\"method\":\"x\"}]"));
            Check(batch.Count == 1, "batch drops notification responses");
            Check(protocol.Handle("[{\"jsonrpc\":\"2.0\",\"method\":\"x\"}]") == null, "notification-only batch has no response");

            bool duplicate = false;
            try { new McpProtocol("1", "", new[] { new McpTool("a", "", null, true, x => 1), new McpTool("a", "", null, true, x => 2) }); }
            catch (ArgumentException) { duplicate = true; }
            Check(duplicate, "duplicate tool names rejected");
        }

        private static void Prompts()
        {
            McpProtocol plain = Protocol(new List<string>());
            var init = Map(Call(plain, "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}")["result"]);
            Check(!Map(init["capabilities"]).ContainsKey("prompts"), "prompts capability advertised without prompts");
            Check(((List<object>)Map(Call(plain, "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"prompts/list\"}")["result"])["prompts"]).Count == 0, "empty prompt list");

            int reads = 0;
            var presets = new[]
            {
                new McpPrompt("first_task", () => "First", () => "First task", () => { reads++; return "Do the first thing."; }),
                new McpPrompt("second_task", () => "Second", () => "Second task", () => "Do the second thing.")
            };
            var protocol = new McpProtocol("9.9", "hello", new McpTool[0], presets);
            init = Map(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"initialize\",\"params\":{}}")["result"]);
            Check(Map(Map(init["capabilities"])["prompts"]).ContainsKey("listChanged"), "prompts capability");
            var list = (List<object>)Map(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"prompts/list\"}")["result"])["prompts"];
            Check(list.Count == 2 && (string)Map(list[0])["name"] == "first_task"
                && (string)Map(list[0])["title"] == "First" && (string)Map(list[0])["description"] == "First task" && reads == 0, "prompt list order and fields, text read lazily");
            var got = Map(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"prompts/get\",\"params\":{\"name\":\"first_task\",\"arguments\":{}}}")["result"]);
            var message = Map(((List<object>)got["messages"])[0]);
            Check((string)got["description"] == "First task" && (string)message["role"] == "user"
                && (string)Map(message["content"])["type"] == "text" && (string)Map(message["content"])["text"] == "Do the first thing." && reads == 1, "prompt content");
            Check((double)Map(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"prompts/get\",\"params\":{\"name\":\"nope\"}}")["error"])["code"] == McpProtocol.InvalidParams, "unknown prompt is invalid params");
            Check((double)Map(Call(protocol, "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"prompts/get\"}")["error"])["code"] == McpProtocol.InvalidParams, "missing prompt name is invalid params");
            bool duplicate = false;
            try { new McpProtocol("1", "", new McpTool[0], new[] { presets[0], presets[0] }); }
            catch (ArgumentException) { duplicate = true; }
            Check(duplicate, "duplicate prompt names rejected");
        }

        private static void Admission()
        {
            const string token = "0123456789abcdef0123456789abcdef";
            string bearer = "Bearer " + token;
            const string host = "127.0.0.1:47863";
            Check(McpServer.Admit("POST", "/mcp", bearer, null, host, token) == 200, "valid request admitted");
            Check(McpServer.Admit("POST", "/mcp/", bearer, "http://127.0.0.1:6274", host, token) == 200, "local origin admitted");
            Check(McpServer.Admit("POST", "/mcp", bearer, "http://localhost", host, token) == 200, "localhost origin admitted");
            Check(McpServer.Admit("POST", "/other", bearer, null, host, token) == 404, "other paths rejected");
            Check(McpServer.Admit("POST", "/mcp", bearer, "https://evil.example", host, token) == 403, "remote origin rejected");
            Check(McpServer.Admit("POST", "/mcp", bearer, "http://127.0.0.1.evil.example", host, token) == 403, "lookalike origin rejected");
            Check(McpServer.Admit("POST", "/mcp", bearer, "null", host, token) == 403, "opaque origin rejected");
            Check(McpServer.Admit("POST", "/mcp", null, null, host, token) == 401, "missing token rejected");
            Check(McpServer.Admit("POST", "/mcp", "Bearer " + token + "x", null, host, token) == 401, "longer token rejected");
            Check(McpServer.Admit("POST", "/mcp", "Bearer " + token.Substring(1), null, host, token) == 401, "shorter token rejected");
            Check(McpServer.Admit("POST", "/mcp", "Basic " + token, null, host, token) == 401, "other schemes rejected");
            Check(McpServer.Admit("GET", "/mcp", bearer, null, host, token) == 405, "GET has no stream");
            foreach (string accepted in new[] { "127.0.0.1", "LOCALHOST:1234", "[::1]:65535" })
                Check(McpServer.Admit("POST", "/mcp", bearer, null, accepted, token) == 200, "loopback Host rejected");
            foreach (string invalid in new[] { null, "localhost.example", "localhost:", "localhost:65536", "[::1]abc", "[::1" })
                Check(McpServer.Admit("POST", "/mcp", bearer, null, invalid, token) == 403, "invalid Host admitted");
            Check(!McpServer.TokenMatches(bearer, ""), "empty server token never matches");
            string fresh = McpServer.NewToken();
            Check(fresh.Length >= 43 && fresh.IndexOfAny(new[] { '+', '/', '=' }) < 0 && fresh != McpServer.NewToken(), "new tokens are random and URL-safe");
        }

        private static string LastServeError;

        private static int FreePort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        private static int Post(int port, string path, string token, string origin, string method, string body, out string text)
        {
            var request = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + path);
            request.Method = method;
            request.Proxy = null;
            request.Timeout = 10000;
            if (token != null) request.Headers["Authorization"] = "Bearer " + token;
            if (origin != null) request.Headers["Origin"] = origin;
            if (body != null)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(body);
                request.ContentType = "application/json";
                request.Accept = "application/json, text/event-stream";
                using (Stream stream = request.GetRequestStream()) stream.Write(bytes, 0, bytes.Length);
            }
            HttpWebResponse response;
            try { response = (HttpWebResponse)request.GetResponse(); }
            catch (WebException error)
            {
                response = (HttpWebResponse)error.Response;
                if (response == null) throw new WebException((LastServeError == null ? "" : "server: " + LastServeError + " | ") + method + " " + path + " token=" + (token != null) + " origin=" + origin + ": " + error.Message, error);
            }
            using (response)
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                text = reader.ReadToEnd();
                if ((int)response.StatusCode == 200) Check(response.ContentType.StartsWith("application/json"), "JSON content type");
                return (int)response.StatusCode;
            }
        }

        private static void Http()
        {
            int port = FreePort();
            string token = McpServer.NewToken();
            string text;
            using (var server = new McpServer(Protocol(new List<string>()), port, token))
            {
                server.Failed = error => LastServeError = error.GetType().Name + ": " + error.Message;
                server.Start();
                string init = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}";
                Check(Post(port, "/mcp", token, null, "POST", init, out text) == 200 && text.Contains("\"serverInfo\""), "initialize over HTTP");
                Check(Post(port, "/mcp", token, null, "POST", "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}", out text) == 202 && text.Length == 0, "notification accepted with 202");
                Check(Post(port, "/mcp", "wrong", null, "POST", init, out text) == 401, "wrong token over HTTP");
                Check(Post(port, "/mcp", token, "https://evil.example", "POST", init, out text) == 403, "cross-site origin over HTTP");
                Check(Post(port, "/mcp", token, null, "GET", null, out text) == 405, "GET over HTTP");
                Check(Post(port, "/", token, null, "POST", init, out text) == 404, "root path over HTTP");
                Check(Post(port, "/mcp", token, null, "POST", "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"echo\",\"arguments\":{\"text\":\"中文\"}}}", out text) == 200
                    && text.Contains("中文"), "UTF-8 tool call over HTTP");
            }
            bool closed = false;
            try { Post(port, "/mcp", token, null, "POST", "{}", out text); }
            catch (WebException) { closed = true; }
            Check(closed, "server stops listening after dispose");
        }

        private sealed class PendingBody : MemoryStream
        {
            internal readonly TaskCompletionSource<int> Pending = new TaskCompletionSource<int>();

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                return Pending.Task;
            }
        }

        private static void BodyDeadline()
        {
            bool timedOut;
            using (var body = new PendingBody())
            {
                Check(McpServer.ReadBody(body, -1, 20, out timedOut) == null && timedOut, "body deadline not enforced");
                body.Pending.SetResult(0);
            }
        }

        private static void RequestIsolation(bool http)
        {
            const string slow = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"slow\"}}";
            const string ping = "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"ping\"}";
            int port = http ? FreePort() : 0;
            string token = McpServer.NewToken();

            using (var started = new ManualResetEventSlim())
            using (var release = new ManualResetEventSlim())
            {
                int writes = 0;
                var protocol = new McpProtocol("test", "", new[] { new McpTool("slow", "", null, false, args =>
                {
                    if (Interlocked.Increment(ref writes) == 1)
                    {
                        started.Set();
                        if (!release.Wait(5000)) throw new InvalidOperationException("fixture was not released");
                    }
                    return "done";
                }) });
                using (var server = http ? new McpServer(protocol, port, token) : null)
                {
                    if (server != null) server.Start();
                    Func<string, string> invoke = body =>
                    {
                        if (!http) return protocol.Handle(body);
                        string answer;
                        return Post(port, "/mcp", token, null, "POST", body, out answer) == 200 ? answer : "";
                    };
                    var first = Task.Factory.StartNew(() => invoke(slow));
                    try
                    {
                        Check(started.Wait(3000), "first tool did not start");
                        var second = Task.Factory.StartNew(() => protocol.Handle(slow, () => false).Contains("stopping"));
                        Check(invoke(ping).Contains("\"id\":2") && !first.IsCompleted, "slow tool blocked ping");
                        release.Set();
                        Check(first.Wait(3000) && first.Result.Contains("done"), "slow tool did not complete");
                        Check(second.Wait(3000) && second.Result && writes == 1, "stopped server dispatched a queued tool");
                    }
                    finally { release.Set(); }
                }
            }
        }

        private static int Main()
        {
            try
            {
                Json(); Protocol(); Prompts(); Admission(); BodyDeadline(); RequestIsolation(false); Http(); RequestIsolation(true);
                Console.WriteLine("PASS MCP protocol checks=" + checks + "; loopback HTTP only; Pavise not started");
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}
