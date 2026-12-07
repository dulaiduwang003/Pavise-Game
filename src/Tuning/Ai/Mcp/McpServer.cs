using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace PaviseApp
{
    // 本机 Streamable HTTP 传输 只监听 127.0.0.1 每个请求必须带口令 浏览器页面发起的跨站请求一律拒绝
    internal sealed class McpServer : IDisposable
    {
        internal const string Path = "/mcp";
        private const int MaxBodyBytes = 1 << 20;

        private readonly McpProtocol protocol;
        private readonly string token;
        private readonly int port;
        private HttpListener listener;
        private Thread worker;
        private volatile bool stopping;

        // 单个请求处理失败时通知外部写日志 服务继续运行
        internal Action<Exception> Failed;

        internal McpServer(McpProtocol protocol, int port, string token)
        {
            if (protocol == null || string.IsNullOrEmpty(token)) throw new ArgumentException("MCP server needs a protocol and a token");
            this.protocol = protocol;
            this.port = port;
            this.token = token;
        }

        internal static string Endpoint(int port) { return "http://127.0.0.1:" + port.ToString(System.Globalization.CultureInfo.InvariantCulture) + Path; }

        internal void Start()
        {
            var http = new HttpListener();
            http.Prefixes.Add("http://127.0.0.1:" + port.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/");
            http.Start();
            listener = http;
            worker = new Thread(Loop) { IsBackground = true, Name = "Pavise MCP" };
            worker.Start();
        }

        public void Dispose()
        {
            stopping = true;
            HttpListener http = listener;
            listener = null;
            if (http != null) { try { http.Close(); } catch { } }
            Thread thread = worker;
            worker = null;
            if (thread != null && thread != Thread.CurrentThread) thread.Join(3000);
        }

        private void Loop()
        {
            while (!stopping)
            {
                HttpListenerContext context;
                try { context = listener.GetContext(); }
                catch { if (stopping) return; continue; }
                try { Serve(context); }
                catch (Exception error)
                {
                    try { context.Response.Abort(); } catch { }
                    Action<Exception> failed = Failed;
                    if (failed != null) { try { failed(error); } catch { } }
                }
            }
        }

        // 请求逐个处理 工具会切到界面线程执行 不需要并发
        private void Serve(HttpListenerContext context)
        {
            HttpListenerRequest request = context.Request;
            HttpListenerResponse response = context.Response;
            int status = Admit(request.HttpMethod, request.Url.AbsolutePath, request.Headers["Authorization"], request.Headers["Origin"], token);
            // 拒绝时也先读完请求体 否则客户端收不到状态码
            string body = ReadBody(request);
            if (status == 200 && body == null) status = 413;
            if (status != 200) { Reply(response, status, null); return; }
            string answer = protocol.Handle(body);
            Reply(response, answer == null ? 202 : 200, answer);
        }

        // 超过上限返回 null
        private static string ReadBody(HttpListenerRequest request)
        {
            if (request.ContentLength64 > MaxBodyBytes) return null;
            using (var memory = new MemoryStream())
            {
                var buffer = new byte[8192];
                int read;
                while ((read = request.InputStream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (memory.Length + read > MaxBodyBytes) return null;
                    memory.Write(buffer, 0, read);
                }
                return Encoding.UTF8.GetString(memory.ToArray());
            }
        }

        // 只接受 POST 到 /mcp 带正确口令 有 Origin 时必须来自本机
        internal static int Admit(string method, string path, string authorization, string origin, string token)
        {
            if (!string.Equals(path, Path, StringComparison.Ordinal) && !string.Equals(path, Path + "/", StringComparison.Ordinal)) return 404;
            if (!LocalOrigin(origin)) return 403;
            if (!TokenMatches(authorization, token)) return 401;
            if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase)) return 405;
            return 200;
        }

        internal static bool LocalOrigin(string origin)
        {
            if (string.IsNullOrEmpty(origin)) return true;
            Uri uri;
            if (!Uri.TryCreate(origin, UriKind.Absolute, out uri)) return false;
            return (uri.Scheme == "http" || uri.Scheme == "https") && (uri.Host == "127.0.0.1" || uri.Host == "localhost" || uri.Host == "[::1]");
        }

        internal static bool TokenMatches(string authorization, string token)
        {
            const string prefix = "Bearer ";
            if (string.IsNullOrEmpty(token) || authorization == null || !authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            byte[] given = Encoding.UTF8.GetBytes(authorization.Substring(prefix.Length).Trim());
            byte[] expected = Encoding.UTF8.GetBytes(token);
            int difference = given.Length ^ expected.Length;
            for (int i = 0; i < expected.Length; i++) difference |= expected[i] ^ (i < given.Length ? given[i] : 0);
            return difference == 0;
        }

        internal static string NewToken()
        {
            var bytes = new byte[32];
            using (RandomNumberGenerator random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        private static void Reply(HttpListenerResponse response, int status, string json)
        {
            response.StatusCode = status;
            if (status == 405) response.Headers["Allow"] = "POST";
            if (json != null)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(json);
                response.ContentType = "application/json; charset=utf-8";
                response.ContentLength64 = bytes.Length;
                response.OutputStream.Write(bytes, 0, bytes.Length);
            }
            // 没有正文时明确长度为 0 否则保持连接的客户端下一次请求会被重置
            else response.ContentLength64 = 0;
            response.Close();
        }
    }
}
