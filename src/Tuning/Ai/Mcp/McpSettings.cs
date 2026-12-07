using System.Globalization;

namespace PaviseApp
{
    // MCP 服务的开关 端口和口令 口令首次读取时生成并保存
    internal static class McpSettings
    {
        internal const string EnabledKey = "McpServerV1";
        internal const string PortKey = "McpPortV1";
        internal const string TokenKey = "McpTokenV1";
        internal const int DefaultPort = 47863;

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
                string token = Settings.LoadStr(TokenKey, "");
                if (token.Length >= 32) return token;
                token = McpServer.NewToken();
                return Settings.SaveStr(TokenKey, token) ? token : null;
            }
        }

        internal static string RegenerateToken()
        {
            string token = McpServer.NewToken();
            return Settings.SaveStr(TokenKey, token) ? token : null;
        }
    }
}
