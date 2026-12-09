using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace PaviseApp
{
    // MCP 框架检查 JSON 协议 口令与来源校验 以及本机 HTTP 往返 只编译 Mcp 目录 不启动 Pavise
    internal static class McpProtocolChecks
    {
        private static int checks;
        private static void Check(bool ok, string why) { checks++; if (!ok) throw new InvalidOperationException(why); }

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
            foreach (string bad in new[] { "", "{", "[1,]", "{\"a\" 1}", "\"\\x\"", "tru", "{} x", "\"a\nb\"", "01x", "01", "-01", "00", "-00", "01.5", "-01.5", "1.", ".5", "1e", "1e+", "1e309", "{\"a\":01}", "[01]" })
                Check(Throws(() => McpJson.Parse(bad)), "malformed JSON accepted: " + bad);
            Check((double)McpJson.Parse("0") == 0 && (double)McpJson.Parse("-0") == 0 && (double)McpJson.Parse("0.5") == 0.5 && (double)McpJson.Parse("-0.5") == -0.5 && (double)McpJson.Parse("0e0") == 0 && (double)McpJson.Parse("-0.25e+2") == -25, "valid zero and fractional numbers");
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

        private static void Admission()
        {
            const string token = "0123456789abcdef0123456789abcdef";
            string bearer = "Bearer " + token;
            Check(McpServer.Admit("POST", "/mcp", bearer, null, token) == 200, "valid request admitted");
            Check(McpServer.Admit("POST", "/mcp/", bearer, "http://127.0.0.1:6274", token) == 200, "local origin admitted");
            Check(McpServer.Admit("POST", "/mcp", bearer, "http://localhost", token) == 200, "localhost origin admitted");
            Check(McpServer.Admit("POST", "/other", bearer, null, token) == 404, "other paths rejected");
            Check(McpServer.Admit("POST", "/mcp", bearer, "https://evil.example", token) == 403, "remote origin rejected");
            Check(McpServer.Admit("POST", "/mcp", bearer, "http://127.0.0.1.evil.example", token) == 403, "lookalike origin rejected");
            Check(McpServer.Admit("POST", "/mcp", bearer, "null", token) == 403, "opaque origin rejected");
            Check(McpServer.Admit("POST", "/mcp", null, null, token) == 401, "missing token rejected");
            Check(McpServer.Admit("POST", "/mcp", "Bearer " + token + "x", null, token) == 401, "longer token rejected");
            Check(McpServer.Admit("POST", "/mcp", "Bearer " + token.Substring(1), null, token) == 401, "shorter token rejected");
            Check(McpServer.Admit("POST", "/mcp", "Basic " + token, null, token) == 401, "other schemes rejected");
            Check(McpServer.Admit("GET", "/mcp", bearer, null, token) == 405, "GET has no stream");
            Check(!McpServer.TokenMatches(bearer, ""), "empty server token never matches");
            foreach (string goodHost in new[] { "127.0.0.1", "127.0.0.1:47863", "localhost", "LOCALHOST:47863", "[::1]", "[::1]:47863" })
                Check(McpServer.Admit("POST", "/mcp", bearer, null, goodHost, token) == 200, "loopback host rejected: " + goodHost);
            foreach (string badHost in new[] { null, "", "   ", "evil.example", "evil.example:47863", "127.0.0.1.evil.example", "localhost.evil.example", "127.0.0.1:0", "127.0.0.1:65536", "127.0.0.1:abc", "[::1]:0", "[::1]bad", "::1" })
                Check(McpServer.Admit("POST", "/mcp", bearer, null, badHost, token) == 403, "non-loopback or invalid host admitted: " + (badHost ?? "<null>"));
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

        private static string RawHttp(int port, string rawRequest)
        {
            using (var client = new TcpClient("127.0.0.1", port))
            {
                client.ReceiveTimeout = 5000;
                using (NetworkStream stream = client.GetStream())
                {
                    byte[] bytes = Encoding.ASCII.GetBytes(rawRequest);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush();
                    var buffer = new byte[4096];
                    int read = stream.Read(buffer, 0, buffer.Length);
                    return Encoding.UTF8.GetString(buffer, 0, read);
                }
            }
        }

        private static void ConcurrencyAndHostHttp()
        {
            int port = FreePort();
            string token = McpServer.NewToken();
            using (var slowEntered = new ManualResetEvent(false))
            using (var releaseSlow = new ManualResetEvent(false))
            {
                var tools = new[]
                {
                    new McpTool("slow", "Slow tool", null, true, args =>
                    {
                        slowEntered.Set();
                        releaseSlow.WaitOne(10000);
                        return new Dictionary<string, object> { { "ok", true } };
                    })
                };
                var protocol = new McpProtocol("9.9", "hello", tools);
                using (var server = new McpServer(protocol, port, token))
                {
                    server.BodyReadTimeoutMs = 200;
                    server.Start();

                    string badHostResp = RawHttp(port, "POST /mcp HTTP/1.1\r\nHost: evil.example:" + port + "\r\nAuthorization: Bearer " + token + "\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}");
                    Check(badHostResp.StartsWith("HTTP/1.1 403", StringComparison.Ordinal), "HTTP DNS rebinding host not rejected: " + badHostResp);

                    string pingJson = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}";
                    string localhostResp = RawHttp(port, "POST /mcp HTTP/1.1\r\nHost: localhost:" + port + "\r\nAuthorization: Bearer " + token + "\r\nContent-Type: application/json\r\nContent-Length: " + Encoding.UTF8.GetByteCount(pingJson) + "\r\nConnection: close\r\n\r\n" + pingJson);
                    Check(localhostResp.StartsWith("HTTP/1.1 200", StringComparison.Ordinal), "localhost Host header rejected: " + localhostResp);

                    string stalledResp = RawHttp(port, "POST /mcp HTTP/1.1\r\nHost: 127.0.0.1:" + port + "\r\nAuthorization: Bearer " + token + "\r\nContent-Length: 100\r\n\r\n{\"a\":");
                    Check(stalledResp.StartsWith("HTTP/1.1 408", StringComparison.Ordinal), "stalled request body did not return 408: " + stalledResp);

                    int slowStatus = 0;
                    string slowBody = null;
                    Exception slowError = null;
                    var slowThread = new Thread((ThreadStart)delegate
                    {
                        try
                        {
                            slowStatus = Post(port, "/mcp", token, null, "POST", "{\"jsonrpc\":\"2.0\",\"id\":10,\"method\":\"tools/call\",\"params\":{\"name\":\"slow\"}}", out slowBody);
                        }
                        catch (Exception ex)
                        {
                            slowError = ex;
                        }
                    });
                    slowThread.Start();
                    Check(slowEntered.WaitOne(5000), "slow tool never started");

                    string pingBody;
                    int pingStatus = Post(port, "/mcp", token, null, "POST", "{\"jsonrpc\":\"2.0\",\"id\":11,\"method\":\"ping\"}", out pingBody);
                    Check(pingStatus == 200 && pingBody.Contains("\"id\":11"), "ping blocked while slow tool active");

                    releaseSlow.Set();
                    Check(slowThread.Join(5000), "slow request did not complete after release");
                    Check(slowError == null && slowStatus == 200 && slowBody != null && slowBody.Contains("\"id\":10"), "slow request failed");
                }
            }
        }

        private static int Main()
        {
            try
            {
                Json(); Protocol(); Admission(); Http(); ConcurrencyAndHostHttp();
                Console.WriteLine("PASS MCP protocol checks=" + checks + "; loopback HTTP only; Pavise not started");
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}
