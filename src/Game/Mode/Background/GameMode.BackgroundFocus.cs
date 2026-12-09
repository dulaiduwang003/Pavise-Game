using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal partial class GameMode
    {
        // 重点压制已移除 老版本保存的名单清掉一次 恢复数据时也一并删
        internal const string RetiredFocusSettingKey = "BackgroundFocusProgramsV1";
        private bool retiredFocusCleared;

        private void ClearRetiredFocusRules()
        {
            if (retiredFocusCleared) return;
            retiredFocusCleared = true;
            if (Settings.LoadStr(RetiredFocusSettingKey, "").Length > 0) Settings.SaveStr(RetiredFocusSettingKey, "");
        }
    }
}
