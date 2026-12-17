namespace PaviseApp
{
    // 这里只移除已退役的开关和历史独立记录。资源 Job 的解除和核验由后台恢复日志负责。
    internal static class RetiredBackgroundCpuCap
    {
        internal const string ReceiptKey = "BackgroundCpuCapGroupsV2";
        internal const string LegacyReceiptKey = "BackgroundCpuCapJobsV1";
        internal const string RetiredSetting = "GmBackgroundCpuCapV1";

        internal static bool HasReceipts()
        {
            string value;
            bool ignored;
            return Settings.TryLoadStoredBool(RetiredSetting, out ignored)
                || (Settings.TryLoadStr(ReceiptKey, out value) && !string.IsNullOrEmpty(value))
                || (Settings.TryLoadStr(LegacyReceiptKey, out value) && !string.IsNullOrEmpty(value));
        }

        internal static bool Retire()
        {
            if (!HasReceipts()) return true;
            bool ignored;
            bool removed = !Settings.TryLoadStoredBool(RetiredSetting, out ignored) || Settings.TryRemove(RetiredSetting, true);
            string value;
            if (Settings.TryLoadStr(ReceiptKey, out value) && !string.IsNullOrEmpty(value)) Settings.Remove(ReceiptKey);
            if (Settings.TryLoadStr(LegacyReceiptKey, out value) && !string.IsNullOrEmpty(value)) Settings.Remove(LegacyReceiptKey);
            bool clean = removed && !HasReceipts();
            if (clean) Logger.Info(Logger.Text("启动 事件=旧CPU限制回执 结果=已移除", "STARTUP event=retired-cpu-cap-receipts result=removed"));
            else Logger.Info(Logger.Text("启动 事件=旧CPU限制回执 结果=已保留", "STARTUP event=retired-cpu-cap-receipts result=retained"));
            return clean;
        }
    }
}
