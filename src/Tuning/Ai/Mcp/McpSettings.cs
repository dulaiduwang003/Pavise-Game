using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace PaviseApp
{
    // MCP 服务的开关 端口和口令 口令由当前 Windows 用户的 DPAPI 保护
    internal static class McpSettings
    {
        internal const string EnabledKey = "McpServerV1";
        internal const string PortKey = "McpPortV1";
        internal const string TokenKey = "McpTokenV1";
        internal const int DefaultPort = 47863;
        private const string ProtectedPrefix = "dpapi:";
        private static readonly object tokenGate = new object();

        internal static bool Enabled
        {
            get { return Settings.Load(EnabledKey, false); }
        }

        internal static bool SetEnabled(bool on) { return Settings.Save(EnabledKey, on); }

        internal static int Port
        {
            get
            {
                int port;
                return int.TryParse(Settings.LoadStr(PortKey, ""), NumberStyles.None, CultureInfo.InvariantCulture, out port) && port >= 1024 && port <= 65535 ? port : DefaultPort;
            }
        }

        internal static string Token
        {
            get
            {
                lock (tokenGate)
                {
                    string stored;
                    if (!Settings.TryLoadStr(TokenKey, out stored)) return null;
                    if (stored.StartsWith(ProtectedPrefix, StringComparison.Ordinal))
                    {
                        // 解密失败时保留已存密文 由用户明确更新口令
                        return ReadProtectedToken(stored.Substring(ProtectedPrefix.Length));
                    }
                    // 旧口令原值迁移 已配置的客户端可继续连接
                    return SaveProtectedToken(stored.Length >= 32 ? stored : McpServer.NewToken());
                }
            }
        }

        internal static string RegenerateToken()
        {
            lock (tokenGate) return SaveProtectedToken(McpServer.NewToken());
        }

        private static string SaveProtectedToken(string token)
        {
            byte[] plain = Encoding.UTF8.GetBytes(token);
            try
            {
                string stored = ProtectedPrefix + Convert.ToBase64String(ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser));
                return Settings.SaveStr(TokenKey, stored) ? token : null;
            }
            catch (CryptographicException)
            {
                return null;
            }
            catch (NotSupportedException) { return null; }
            finally { Array.Clear(plain, 0, plain.Length); }
        }

        private static string ReadProtectedToken(string stored)
        {
            byte[] plain = null;
            try
            {
                plain = ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser);
                string token = Encoding.UTF8.GetString(plain);
                return token.Length >= 32 ? token : null;
            }
            catch (FormatException) { return null; }
            catch (CryptographicException) { return null; }
            catch (NotSupportedException) { return null; }
            finally { if (plain != null) Array.Clear(plain, 0, plain.Length); }
        }
    }
}
