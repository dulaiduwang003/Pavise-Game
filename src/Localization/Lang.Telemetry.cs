using System.Collections.Generic;

namespace PaviseApp
{
    internal static partial class Lang
    {
        private static void AddTelemetryMessages(Dictionary<string, string[]> messages)
        {
            messages.Add("overview.thermal.packagePower", new[] { "封装 {0:0} W", "Package {0:0} W", null, "Encapsulamento {0:0} W", "封裝 {0:0} W" });
            messages.Add("overview.thermal.devicePower", new[] { "设备 {0:0} W", "Device {0:0} W", null, "Dispositivo {0:0} W", "裝置 {0:0} W" });
            messages.Add("overview.gpu.lastReading", new[] { "上次读数", "Last reading", null, "Última leitura", "上次讀數" });
            messages.Add("overview.gpu.sampling", new[] { "正在采样", "Sampling", null, "Coletando dados", "正在採樣" });
        }
    }
}
