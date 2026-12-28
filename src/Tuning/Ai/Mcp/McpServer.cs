using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PaviseApp
{
    // 本机 Streamable HTTP 传输 只监听 127.0.0.1 每个请求必须带口令 浏览器页面发起的跨站请求一律拒绝
    internal sealed class McpServer : IDisposable
    {
        internal const string Path = "/mcp";
        private const int MaxBodyBytes = 1 << 20;
        private const int MaxConcurrentRequests = 4;

        private readonly McpProtocol protocol;
        private readonly string token;
        private readonly int port;
        private readonly int bodyTimeoutMs;
        private readonly object workerGate = new object();
        private HttpListener listener;
        private Thread worker;
        private int activeWorkers;
        private volatile bool stopping;

        // 单个请求处理失败时通知外部写日志 服务继续运行
        internal Action<Exception> Failed;

        internal McpServer(McpProtocol protocol, int port, string token, int bodyTimeoutMs = 5000)
        {
            if (protocol == null || string.IsNullOrEmpty(token)) throw new ArgumentException("MCP server needs a protocol and a token");
            this.protocol = protocol;
            this.port = port;
            this.token = token;
            this.bodyTimeoutMs = bodyTimeoutMs;
        }

        internal static string Endpoint(int port) { return "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + Path; }

        internal void Start()
        {
            var http = new HttpListener();
            listener = http;
            http.Prefixes.Add("http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + "/");
            http.Start();
            var thread = new Thread((ThreadStart)(() => Loop(http))) { IsBackground = true, Name = "Pavise MCP" };
            thread.Start();
            worker = thread;
        }

        public void Dispose()
        {
            lock (workerGate)
            {
                stopping = true;
                Monitor.PulseAll(workerGate);
            }
            HttpListener http = listener;
            listener = null;
            if (http != null) { try { http.Close(); } catch { } }
            Thread thread = worker;
            worker = null;
            if (thread != null && thread != Thread.CurrentThread) thread.Join(3000);
        }

        private void Loop(HttpListener http)
        {
            while (!stopping)
            {
                lock (workerGate)
                {
                    while (!stopping && activeWorkers >= MaxConcurrentRequests) Monitor.Wait(workerGate);
                    if (stopping) return;
                }
                HttpListenerContext context;
                try { context = http.GetContext(); }
                catch { if (stopping) return; Thread.Sleep(200); continue; }

                lock (workerGate) activeWorkers++;
                try
                {
                    if (ThreadPool.QueueUserWorkItem(state => ServeWorker((HttpListenerContext)state), context)) continue;
                }
                catch (Exception error) { ReportFailure(error); }
                WorkerDone();
                Abort(context.Response);
            }
        }

        private void ServeWorker(HttpListenerContext context)
        {
            try
            {
                if (stopping) Abort(context.Response);
                else Serve(context);
            }
            catch (Exception error)
            {
                Abort(context.Response);
                ReportFailure(error);
            }
            finally { WorkerDone(); }
        }

        private void ReportFailure(Exception error)
        {
            Action<Exception> failed = Failed;
            if (!stopping && failed != null) { try { failed(error); } catch { } }
        }

        private void WorkerDone()
        {
            lock (workerGate)
            {
                activeWorkers--;
                Monitor.Pulse(workerGate);
            }
        }

        private static void Abort(HttpListenerResponse response)
        {
            try { response.Abort(); } catch { }
        }

        private void Serve(HttpListenerContext context)
        {
            HttpListenerRequest request = context.Request;
            HttpListenerResponse response = context.Response;
            int status = Admit(request.HttpMethod, request.Url.AbsolutePath, request.Headers["Authorization"], request.Headers["Origin"], request.Headers["Host"], token);
            if (status != 200) { Reply(response, status, null, true); return; }
            bool timedOut;
            string body = ReadBody(request.InputStream, request.ContentLength64, bodyTimeoutMs, out timedOut);
            if (body == null) { Reply(response, timedOut ? 408 : 413, null, true); return; }
            if (stopping) { Abort(response); return; }
            string answer = protocol.Handle(body, () => !stopping);
            Reply(response, answer == null ? 202 : 200, answer, false);
        }

        // 单个截止时间覆盖整个请求体 超时响应会关闭连接并结束未完成的读取
        internal static string ReadBody(Stream input, long contentLength, int timeoutMs, out bool timedOut)
        {
            timedOut = false;
            if (contentLength > MaxBodyBytes) return null;
            Stopwatch elapsed = Stopwatch.StartNew();
            using (var memory = new MemoryStream())
            {
                var buffer = new byte[8192];
                while (true)
                {
                    int remaining = timeoutMs - (int)elapsed.ElapsedMilliseconds;
                    if (remaining <= 0) { timedOut = true; return null; }
                    Task<int> read = input.ReadAsync(buffer, 0, buffer.Length);
                    if (!read.Wait(remaining))
                    {
                        read.ContinueWith(task => task.Exception.Handle(error => true), CancellationToken.None,
                            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                        timedOut = true;
                        return null;
                    }
                    int count = read.Result;
                    if (count == 0) break;
                    if (memory.Length + count > MaxBodyBytes) return null;
                    memory.Write(buffer, 0, count);
                }
                return Encoding.UTF8.GetString(memory.ToArray());
            }
        }

        // 只接受 POST 到 /mcp 带正确口令 Host 和提供的 Origin 都须为回环地址
        internal static int Admit(string method, string path, string authorization, string origin, string host, string token)
        {
            if (!string.Equals(path, Path, StringComparison.Ordinal) && !string.Equals(path, Path + "/", StringComparison.Ordinal)) return 404;
            if (!LocalHost(host) || !LocalOrigin(origin)) return 403;
            if (!TokenMatches(authorization, token)) return 401;
            if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase)) return 405;
            return 200;
        }

        private static bool LocalHost(string host)
        {
            if (string.IsNullOrEmpty(host)) return false;
            int end = host[0] == '[' ? host.IndexOf(']') + 1 : host.IndexOf(':');
            if (end < 0) end = host.Length;
            string name = host.Substring(0, end);
            if (name != "127.0.0.1" && name != "[::1]" && !string.Equals(name, "localhost", StringComparison.OrdinalIgnoreCase)) return false;
            int port;
            return end == host.Length || (host[end] == ':' && int.TryParse(host.Substring(end + 1), NumberStyles.None, CultureInfo.InvariantCulture, out port)
                && port > 0 && port <= 65535);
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

        private static void Reply(HttpListenerResponse response, int status, string json, bool closeConnection)
        {
            response.StatusCode = status;
            if (closeConnection) response.KeepAlive = false;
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
