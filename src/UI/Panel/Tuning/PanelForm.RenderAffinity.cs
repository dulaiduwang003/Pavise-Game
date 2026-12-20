using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private GameCardDetailsButton criticalThreadMode;
        private RenderAffinityDialog openRenderAffinityDialog;

        private DialogResult ShowRenderAffinityEditor(RenderAffinityDialog dialog)
        {
            openRenderAffinityDialog = dialog;
            try { return dialog.ShowDialog(LibraryDialogOwner); }
            finally { openRenderAffinityDialog = null; }
        }

        internal static void ApplyCorePlacementMarkers(CoreMatrix matrix, CorePlacementMarkers markers)
        { matrix.SetPlacementMarkers(markers.RenderMask, markers.Running, markers.RenderMismatchKey); }

        private void OpenRenderAffinityEditor()
        {
            GameProfile profile = FindLibraryProfile(criticalThreadProfile);
            if (profile == null) return;
            string expected = CriticalThreadRule.Raw(profile);
            string expectedResource;
            profile.Overrides.TryGetValue(PolicyCatalog.KeyBoost, out expectedResource);
            bool expectedResourceEnabled = PolicyResolver.For(profile).BoostGame;
            CriticalThreadRule initial = CriticalThreadRule.ParseForRuntime(expected);
            using (var dialog = new RenderAffinityDialog(profile, initial,
                (rule, resource) => ApplyRenderAffinityRule(profile.Id, expected, expectedResource, expectedResourceEnabled, rule, resource), null, RenderAffinityDisabledStatus(profile),
                gameMode.LastSchedulingEvidence(profile.Id, false), gameMode.LastSchedulingEvidence(profile.Id, true),
                (rule, allocated) => gameMode.ReadCorePlacementMarkers(FindLibraryProfile(profile.Id), rule, true, allocated)))
                ShowRenderAffinityEditor(dialog);
            ReloadCriticalThreadEditor(profile.Id);
        }

        // 渲染线程亲和性模式的保存 调整窗口和 MCP 共用 返回失败原因
        internal string ApplyRenderAffinityRule(string profileId, string expectedRule, string expectedResource, bool expectedResourceEnabled,
            CriticalThreadRule rule, bool? resource)
        {
            return RecordSchedulingSave(profileId, PolicyCatalog.KeyGameScheduling,
                gameMode.SaveRenderSchedulingConfiguration(profileId, expectedRule, expectedResource, expectedResourceEnabled, rule, resource));
        }

        // 编辑器正显示这款游戏时按已存规则重新载入
        private void ReloadCriticalThreadEditor(string profileId)
        {
            if (!string.Equals(criticalThreadProfile, profileId, System.StringComparison.OrdinalIgnoreCase)) return;
            GameProfile current = FindLibraryProfile(profileId);
            criticalThreadExpected = CriticalThreadRule.Raw(current);
            criticalThreadError = null;
            SyncCriticalThreadEditor(current);
        }

        private static string RenderAffinityDisabledStatus(GameProfile profile)
        {
            // 启停由外层开关管理 分别说明全局和逐游戏停用状态
            if (PolicyResolver.GlobalValue(PolicyCatalog.KeyGameScheduling) != "1")
                return Lang.T("gm.scheduling.masteroff");
            CriticalThreadRule stored = CriticalThreadRule.Parse(CriticalThreadRule.Raw(profile));
            if (PolicyResolver.For(profile).ValueOf(PolicyCatalog.KeyGameScheduling) != "1" || stored == null || !stored.IsUnifiedPreference || stored.IsRetiredAutomatic)
                return Lang.T("gm.scheduling.gameoff");
            // 旧的自动双核开着但已不再运行 提示改用手动选核
            if (!stored.IsOff && !stored.IsManualPin && stored.PinsRenderThread)
                return Lang.T("lib.threads.enable.choose");
            return null;
        }

        private string SaveCoreConfigurationWithRender(GameProfile profile, string expectedPlan, ManualCorePlan plan, bool enabled)
        {
            return SaveCoreConfigurationWithRender(profile, expectedPlan, plan, enabled, CriticalThreadRule.Raw(profile),
                PolicyResolver.For(profile).ValueOf(PolicyCatalog.KeyAutoCores), null);
        }

        private string SaveCoreConfigurationWithRender(GameProfile profile, string expectedPlan, ManualCorePlan plan, bool enabled,
            string expectedRule, string expectedEnabled, CoreRangeSwitchDraft switchDraft)
        {
            GameProfile draft;
            string conflict = ApplyCoreConfiguration(profile, expectedPlan, plan, enabled, expectedRule, expectedEnabled, switchDraft, out draft);
            if (draft == null) return conflict;
            string expectedResource;
            profile.Overrides.TryGetValue(PolicyCatalog.KeyBoost, out expectedResource);
            bool expectedResourceEnabled = PolicyResolver.For(profile).BoostGame;
            CriticalThreadRule initial = CriticalThreadRule.Parse(expectedRule);
            string explanation = ThreadUi("新核心范围和渲染线程亲和性已选的 CPU 冲突。请在下面重新选核，或关闭渲染线程亲和性后保存。\n", "The new CPU range conflicts with the CPUs chosen for render thread affinity. Choose other CPUs below, or turn render thread affinity off to save.\n") + Lang.T(conflict);
            using (var dialog = new RenderAffinityDialog(draft, initial, (rule, resource) =>
                RecordSchedulingSave(profile.Id, PolicyCatalog.KeyAutoCores,
                    gameMode.SaveCoreConfiguration(profile.Id, expectedPlan, expectedRule, expectedEnabled, plan, enabled, rule,
                        expectedResource, expectedResourceEnabled, resource, switchDraft)), explanation, RenderAffinityDisabledStatus(draft),
                gameMode.LastSchedulingEvidence(profile.Id, false), gameMode.LastSchedulingEvidence(profile.Id, true),
                (rule, allocated) => gameMode.ReadCorePlacementMarkers(FindLibraryProfile(profile.Id) == null ? null : draft, rule, true, allocated)))
            {
                if (ShowRenderAffinityEditor(dialog) != DialogResult.OK)
                    return ThreadUi("已取消核心范围修改", "CPU range change cancelled");
            }
            return null;
        }

        // 核心范围的保存 卡片开关 选核页和 MCP 共用 新范围和渲染亲和性已选 CPU 冲突时不保存 由 conflictDraft 带回草案和原因
        internal string ApplyCoreConfiguration(GameProfile profile, string expectedPlan, ManualCorePlan plan, bool enabled,
            string expectedRule, string expectedEnabled, CoreRangeSwitchDraft switchDraft, out GameProfile conflictDraft)
        {
            conflictDraft = null;
            if (profile == null) return "schedule.manual.changed";
            GameProfile draft = profile.Clone();
            if (plan == null) draft.Overrides.Remove(ManualCorePlan.Key);
            else draft.Overrides[ManualCorePlan.Key] = plan.Encode();
            draft.Overrides[PolicyCatalog.KeyAutoCores] = enabled ? "1" : "0";
            string conflict = GameMode.ValidateCriticalPreference(draft);
            if (conflict != null)
            {
                conflictDraft = draft;
                return conflict;
            }
            return RecordSchedulingSave(profile.Id, PolicyCatalog.KeyAutoCores,
                gameMode.SaveCoreConfiguration(profile.Id, expectedPlan, expectedRule, expectedEnabled, plan, enabled,
                    CriticalThreadRule.Parse(expectedRule), null, false, null, switchDraft));
        }
    }
}
