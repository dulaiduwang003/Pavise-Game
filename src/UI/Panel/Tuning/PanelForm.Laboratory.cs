using System;
using System.Drawing;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private void BuildLaboratoryOptions(Control parent, ref int y)
        {
            string detail = AutoText("插电时调整当前电源计划的 CPU 空闲策略。切档、换计划或退局时恢复，保留外部修改。「禁止 CPU 空闲」仅适合手动超频、全核锁定固定频率的平台；原厂频率的 CPU，尤其是笔记本，会因此降低睿频和帧数。",
                "Adjusts CPU idle policy in the current power plan on AC power. Restores when changing strategy or plan, or leaving the game; preserves external edits. Disable CPU idle is only for manually overclocked platforms with a fixed all-core frequency; on stock CPUs, and especially laptops, it lowers boost clocks and FPS.");
            // 禁止 CPU 空闲只给手动超频 全核锁定固定频率的平台 原厂频率的 CPU 尤其笔记本会压低睿频 帧数反而下降 说明里写明
            string[] titles = { AutoText("跟随原策略", "Follow original"), AutoText("提高空闲门槛", "Raise thresholds"),
                AutoText("禁止 CPU 空闲", "Disable CPU idle") };
            string[] descriptions = {
                AutoText("恢复 Pavise 写入的空闲设置，跟随当前电源计划。", "Restore idle settings written by Pavise and follow the current power plan."),
                AutoText("交流供电时提高深层空闲门槛，切档或退局恢复。", "Raise deep-idle thresholds on AC; restore on strategy change or exit."),
                AutoText("仅适合手动超频、全核锁定固定频率的平台：交流供电时禁止 CPU 空闲，退局恢复。原厂频率的 CPU，尤其是笔记本，会降低睿频和帧数。", "Only for manually overclocked platforms with a fixed all-core frequency: disables CPU idle on AC and restores on exit. On stock CPUs, and especially laptops, it lowers boost clocks and FPS.") };
            var picker = new PerformanceProfilePicker(new[] { 0, 1, 2 }, index => titles[index], index => descriptions[index],
                () => AutoText("选择 CPU 空闲策略", "Choose CPU idle strategy")) { Name = "laboratoryCpuIdle",
                AccessibleName = AutoText("CPU 空闲策略", "CPU idle strategy"), AccessibleDescription = detail,
                Size = new Size(Theme.S(230), Theme.S(38)) };
            int height;
            var card = (PerformanceFeatureCard)MakeAutoCard(parent, 6, y, ScrollContentW, FullTextCardHeight(detail, ScrollContentW, picker, 100),
                picker.AccessibleName, detail, picker, out height);
            card.PickerInHeader = true;
            card.StartsNewRow = true;
            y += height + 8;
            string[] choices = { "default", "threshold", "disabled" };
            // 重复选择当前项不重写配置
            int synchronizedIndex = picker.SelectedIndex;
            Action sync = delegate {
                picker.SetSilently(Array.IndexOf(choices, LaboratorySelection.CanonicalIdle(Settings.LoadStr(LaboratoryPower.IdleKey, "default"))));
                synchronizedIndex = picker.SelectedIndex;
                picker.AccessibleDescription = detail;
                picker.Enabled = !runtimeShutdownBusy && wipeBusy == 0;
                card.SetStatus(gameMode.Laboratory.State(LaboratoryPower.IdleKey), Theme.Dim);
            };
            picker.SelectionChanged += delegate {
                int index = picker.SelectedIndex;
                if (automationUpdating || index < 0 || index >= choices.Length || index == synchronizedIndex) return;
                bool ok = SaveLaboratoryPreference(LaboratoryPower.IdleKey, choices[index]);
                sync(); if (!ok) ShowManualPerformanceSaveFailure();
            };
            automationSync.Add(sync);
        }
        private bool SaveLaboratoryPreference(string key, string value)
        {
            if (runtimeShutdownBusy || wipeBusy != 0 || !LaboratorySelection.IsPreference(key)) return false;
            if (!Settings.SaveStrDurable(key, value) || Settings.LoadStr(key, "") != value) return false;
            ObserveConfigurationPresetPreference(key);
            gameMode.Poke();
            return true;
        }
    }
}
