using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace PaviseApp
{
    // MCP 服务的开关 端口和口令 口令使用本机当前用户 DPAPI 加密保存，首次读取时生成并自动迁移旧版明文口令
    internal static class McpSettings
    {
        internal const string EnabledKey = "McpServerV1";
        internal const string PortKey = "McpPortV1";
        internal const string TokenKey = "McpTokenV1";
        internal const int DefaultPort = 47863;
        private const string DpapiPrefix = "dpapi:";
        private const uint CryptProtectUiForbidden = 1u;

        private static readonly object tokenLock = new object();

        [StructLayout(LayoutKind.Sequential)]
        private struct DataBlob
        {
            public uint cbData;
            public IntPtr pbData;
        }

        [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CryptProtectData(
            ref DataBlob pDataIn,
            string szDataDescr,
            IntPtr pOptionalEntropy,
            IntPtr pvReserved,
            IntPtr pPromptStruct,
            uint dwFlags,
            out DataBlob pDataOut);

        [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CryptUnprotectData(
            ref DataBlob pDataIn,
            IntPtr ppszDataDescr,
            IntPtr pOptionalEntropy,
            IntPtr pvReserved,
            IntPtr pPromptStruct,
            uint dwFlags,
            out DataBlob pDataOut);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LocalFree(IntPtr hMem);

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
                lock (tokenLock)
                {
                    string stored = Settings.LoadStr(TokenKey, "");
                    if (stored.StartsWith(DpapiPrefix, StringComparison.Ordinal))
                    {
                        string decrypted = UnprotectToken(stored.Substring(DpapiPrefix.Length));
                        if (!string.IsNullOrEmpty(decrypted) && decrypted.Length >= 32)
                        {
                            return decrypted;
                        }
                    }
                    else if (stored.Length >= 32)
                    {
                        string migrated = ProtectToken(stored);
                        if (migrated != null)
                        {
                            Settings.SaveStr(TokenKey, DpapiPrefix + migrated);
                        }
                        return stored;
                    }
                    return SaveNewTokenLocked();
                }
            }
        }

        internal static string RegenerateToken()
        {
            lock (tokenLock)
            {
                return SaveNewTokenLocked();
            }
        }

        private static string SaveNewTokenLocked()
        {
            string token = McpServer.NewToken();
            string protectedToken = ProtectToken(token);
            if (protectedToken == null)
            {
                return null;
            }
            return Settings.SaveStr(TokenKey, DpapiPrefix + protectedToken) ? token : null;
        }

        private static string ProtectToken(string plaintext)
        {
            if (string.IsNullOrEmpty(plaintext))
            {
                return null;
            }
            byte[] plainBytes = Encoding.UTF8.GetBytes(plaintext);
            DataBlob input = default(DataBlob);
            DataBlob output = default(DataBlob);
            input.cbData = (uint)plainBytes.Length;
            input.pbData = Marshal.AllocHGlobal(plainBytes.Length);
            try
            {
                Marshal.Copy(plainBytes, 0, input.pbData, plainBytes.Length);
                if (!CryptProtectData(ref input, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output) || output.pbData == IntPtr.Zero || output.cbData == 0)
                {
                    return null;
                }
                byte[] cipherBytes = new byte[output.cbData];
                Marshal.Copy(output.pbData, cipherBytes, 0, cipherBytes.Length);
                return Convert.ToBase64String(cipherBytes);
            }
            catch
            {
                return null;
            }
            finally
            {
                Array.Clear(plainBytes, 0, plainBytes.Length);
                ZeroAndFreeHGlobal(input.pbData, (int)input.cbData);
                if (output.pbData != IntPtr.Zero)
                {
                    LocalFree(output.pbData);
                }
            }
        }

        private static string UnprotectToken(string protectedBase64)
        {
            if (string.IsNullOrEmpty(protectedBase64))
            {
                return null;
            }
            byte[] cipherBytes;
            try
            {
                cipherBytes = Convert.FromBase64String(protectedBase64);
            }
            catch
            {
                return null;
            }
            if (cipherBytes.Length == 0)
            {
                return null;
            }
            DataBlob input = default(DataBlob);
            DataBlob output = default(DataBlob);
            input.cbData = (uint)cipherBytes.Length;
            input.pbData = Marshal.AllocHGlobal(cipherBytes.Length);
            try
            {
                Marshal.Copy(cipherBytes, 0, input.pbData, cipherBytes.Length);
                if (!CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output) || output.pbData == IntPtr.Zero || output.cbData == 0)
                {
                    return null;
                }
                byte[] plainBytes = new byte[output.cbData];
                Marshal.Copy(output.pbData, plainBytes, 0, plainBytes.Length);
                string token = Encoding.UTF8.GetString(plainBytes);
                Array.Clear(plainBytes, 0, plainBytes.Length);
                return token;
            }
            catch
            {
                return null;
            }
            finally
            {
                Marshal.FreeHGlobal(input.pbData);
                if (output.pbData != IntPtr.Zero)
                {
                    ZeroAndLocalFree(output.pbData, (int)output.cbData);
                }
            }
        }

        private static void ZeroAndFreeHGlobal(IntPtr ptr, int length)
        {
            if (ptr == IntPtr.Zero)
            {
                return;
            }
            for (int i = 0; i < length; i++)
            {
                Marshal.WriteByte(ptr, i, 0);
            }
            Marshal.FreeHGlobal(ptr);
        }

        private static void ZeroAndLocalFree(IntPtr ptr, int length)
        {
            if (ptr == IntPtr.Zero)
            {
                return;
            }
            for (int i = 0; i < length; i++)
            {
                Marshal.WriteByte(ptr, i, 0);
            }
            LocalFree(ptr);
        }
    }
}
