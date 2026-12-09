using System;
using System.Diagnostics;
using System.Globalization;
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
        private const int MaxConcurrentRequests = 4;

        private readonly McpProtocol protocol;
        private readonly string token;
        private readonly int port;
        internal int BodyReadTimeoutMs = 5000;
        private HttpListener listener;
        private Thread worker;
        private SemaphoreSlim workers;
        private CancellationTokenSource stopSignal;
        private int activeWorkers;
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
            http.Prefixes.Add("http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + "/");
            stopSignal = new CancellationTokenSource();
            workers = new SemaphoreSlim(MaxConcurrentRequests, MaxConcurrentRequests);
            http.Start();
            listener = http;
            worker = new Thread(Loop) { IsBackground = true, Name = "Pavise MCP" };
            worker.Start();
        }

        public void Dispose()
        {
            stopping = true;
            CancellationTokenSource signal = stopSignal;
            stopSignal = null;
            if (signal != null) { try { signal.Cancel(); } catch { } }
            HttpListener http = listener;
            listener = null;
            if (http != null) { try { http.Close(); } catch { } }
            Thread thread = worker;
            worker = null;
            if (thread != null && thread != Thread.CurrentThread) thread.Join(3000);
            SpinWait.SpinUntil(() => Volatile.Read(ref activeWorkers) == 0, 3000);
            if (signal != null) { try { signal.Dispose(); } catch { } }
            SemaphoreSlim sem = workers;
            workers = null;
            if (sem != null && Volatile.Read(ref activeWorkers) == 0) { try { sem.Dispose(); } catch { } }
        }

        private void Loop()
        {
            SemaphoreSlim sem = workers;
            CancellationTokenSource signal = stopSignal;
            while (!stopping)
            {
                if (sem != null && signal != null)
                {
                    try { sem.Wait(signal.Token); }
                    catch { if (stopping) return; continue; }
                }
                HttpListenerContext context;
                try { context = listener.GetContext(); }
                catch
                {
                    if (sem != null) { try { sem.Release(); } catch { } }
                    if (stopping) return;
                    continue;
                }
                Interlocked.Increment(ref activeWorkers);
                try
                {
                    if (!ThreadPool.QueueUserWorkItem(delegate { ServeWorker(context, sem); }))
                    {
                        Interlocked.Decrement(ref activeWorkers);
                        if (sem != null) { try { sem.Release(); } catch { } }
                        try { context.Response.Abort(); } catch { }
                    }
                }
                catch
                {
                    Interlocked.Decrement(ref activeWorkers);
                    if (sem != null) { try { sem.Release(); } catch { } }
                    try { context.Response.Abort(); } catch { }
                }
            }
        }

        private void ServeWorker(HttpListenerContext context, SemaphoreSlim sem)
        {
            try { Serve(context); }
            catch (Exception error)
            {
                try { context.Response.Abort(); } catch { }
                Action<Exception> failed = Failed;
                if (failed != null) { try { failed(error); } catch { } }
            }
            finally
            {
                if (sem != null) { try { sem.Release(); } catch { } }
                Interlocked.Decrement(ref activeWorkers);
            }
        }

        // 有界并发处理请求 慢工具不会阻塞 ping 等轻量探测
        private void Serve(HttpListenerContext context)
        {
            HttpListenerRequest request = context.Request;
            HttpListenerResponse response = context.Response;
            int status = Admit(request.HttpMethod, request.Url.AbsolutePath, request.Headers["Authorization"], request.Headers["Origin"], request.Headers["Host"], token);
            // 拒绝时也先读完请求体 否则客户端收不到状态码
            bool timedOut;
            string body = ReadBody(request, BodyReadTimeoutMs, out timedOut);
            if (timedOut)
            {
                Reply(response, status != 200 ? status : 408, null, true);
                return;
            }
            if (status == 200 && body == null) status = 413;
            if (status != 200) { Reply(response, status, null, false); return; }
            string answer = protocol.Handle(body);
            Reply(response, answer == null ? 202 : 200, answer, false);
        }

        // 超时或超过上限返回 null
        private static string ReadBody(HttpListenerRequest request, int timeoutMs, out bool timedOut)
        {
            timedOut = false;
            if (request.ContentLength64 > MaxBodyBytes) return null;
            Stopwatch watch = Stopwatch.StartNew();
            using (var memory = new MemoryStream())
            {
                var buffer = new byte[8192];
                Stream input = request.InputStream;
                while (true)
                {
                    int remaining = timeoutMs - (int)watch.ElapsedMilliseconds;
                    if (remaining <= 0) { timedOut = true; return null; }
                    IAsyncResult asyncRead = input.BeginRead(buffer, 0, buffer.Length, null, null);
                    if (!asyncRead.IsCompleted && !asyncRead.AsyncWaitHandle.WaitOne(remaining))
                    {
                        timedOut = true;
                        return null;
                    }
                    int read = input.EndRead(asyncRead);
                    if (read == 0) break;
                    if (memory.Length + read > MaxBodyBytes) return null;
                    memory.Write(buffer, 0, read);
                }
                return Encoding.UTF8.GetString(memory.ToArray());
            }
        }

        // 只接受 POST 到 /mcp 带正确口令 Host 与 Origin 均必须为本机回环地址
        internal static int Admit(string method, string path, string authorization, string origin, string token)
        {
            return Admit(method, path, authorization, origin, "127.0.0.1", token);
        }

        internal static int Admit(string method, string path, string authorization, string origin, string host, string token)
        {
            if (!string.Equals(path, Path, StringComparison.Ordinal) && !string.Equals(path, Path + "/", StringComparison.Ordinal)) return 404;
            if (!LocalHost(host) || !LocalOrigin(origin)) return 403;
            if (!TokenMatches(authorization, token)) return 401;
            if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase)) return 405;
            return 200;
        }

        internal static bool LocalHost(string host)
        {
            if (string.IsNullOrEmpty(host)) return false;
            host = host.Trim();
            string name;
            string portPart = null;
            if (host.StartsWith("[", StringComparison.Ordinal))
            {
                int close = host.IndexOf(']');
                if (close < 0) return false;
                name = host.Substring(0, close + 1);
                if (close + 1 < host.Length)
                {
                    if (host[close + 1] != ':') return false;
                    portPart = host.Substring(close + 2);
                }
            }
            else
            {
                int colon = host.IndexOf(':');
                if (colon >= 0)
                {
                    if (host.IndexOf(':', colon + 1) >= 0) return false;
                    name = host.Substring(0, colon);
                    portPart = host.Substring(colon + 1);
                }
                else
                {
                    name = host;
                }
            }
            if (!string.Equals(name, "127.0.0.1", StringComparison.Ordinal)
                && !string.Equals(name, "localhost", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(name, "[::1]", StringComparison.Ordinal))
            {
                return false;
            }
            if (portPart == null) return true;
            int parsedPort;
            return int.TryParse(portPart, NumberStyles.None, CultureInfo.InvariantCulture, out parsedPort)
                && parsedPort >= 1 && parsedPort <= 65535;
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
