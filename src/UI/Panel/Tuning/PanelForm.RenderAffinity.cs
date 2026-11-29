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
            gameMode.QueueAceCoreTopologyRefresh();
            try { return dialog.ShowDialog(LibraryDialogOwner); }
            finally { openRenderAffinityDialog = null; }
        }

        internal static void ApplyCorePlacementMarkers(CoreMatrix matrix, CorePlacementMarkers markers)
        { matrix.SetPlacementMarkers(markers.AceMask, markers.RenderMask, markers.Running, markers.AceMismatchKey, markers.RenderMismatchKey); }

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
                (rule, resource) => RecordSchedulingSave(profile.Id, PolicyCatalog.KeyGameScheduling,
                    gameMode.SaveRenderSchedulingConfiguration(profile.Id, expected, expectedResource, expectedResourceEnabled, rule, resource)), null, RenderAffinityDisabledStatus(profile),
                gameMode.LastSchedulingEvidence(profile.Id, false), gameMode.LastSchedulingEvidence(profile.Id, true),
                (rule, allocated) => gameMode.ReadCorePlacementMarkers(FindLibraryProfile(profile.Id), rule, true, allocated)))
                ShowRenderAffinityEditor(dialog);
            criticalThreadExpected = CriticalThreadRule.Raw(FindLibraryProfile(profile.Id));
            criticalThreadError = null;
            SyncCriticalThreadEditor(FindLibraryProfile(profile.Id));
        }

        private static string RenderAffinityDisabledStatus(GameProfile profile)
        {
            // 启停由外层开关管理 分别说明全局和逐游戏停用状态
            if (PolicyResolver.GlobalValue(PolicyCatalog.KeyGameScheduling) != "1")
                return Lang.T("gm.scheduling.masteroff");
            CriticalThreadRule stored = CriticalThreadRule.Parse(CriticalThreadRule.Raw(profile));
            if (PolicyResolver.For(profile).ValueOf(PolicyCatalog.KeyGameScheduling) != "1" || stored == null || !stored.IsUnifiedPreference || stored.IsRetiredAutomatic)
                return Lang.T("gm.scheduling.gameoff");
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
            if (profile == null) return "schedule.manual.changed";
            string expectedResource;
            profile.Overrides.TryGetValue(PolicyCatalog.KeyBoost, out expectedResource);
            bool expectedResourceEnabled = PolicyResolver.For(profile).BoostGame;
            CriticalThreadRule initial = CriticalThreadRule.Parse(expectedRule);
            GameProfile draft = profile.Clone();
            if (plan == null) draft.Overrides.Remove("GmManualCorePlanV2");
            else draft.Overrides["GmManualCorePlanV2"] = plan.Encode();
            draft.Overrides["GmAutoCoresV2"] = enabled ? "1" : "0";
            string conflict = GameMode.ValidateCriticalPreference(draft);
            if (conflict == null)
                return RecordSchedulingSave(profile.Id, PolicyCatalog.KeyAutoCores,
                    gameMode.SaveCoreConfiguration(profile.Id, expectedPlan, expectedRule, expectedEnabled, plan, enabled, initial, null, false, null, switchDraft));
            string explanation = ThreadUi("新核心范围和渲染线程亲和性已选的 CPU 冲突。请在下面重新选核、改为渲染单核，或关闭渲染线程亲和性后保存。\n", "The new CPU range conflicts with the CPUs chosen for render thread affinity. Choose other CPUs below, switch to Single render core, or turn render thread affinity off to save.\n") + Lang.T(conflict);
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
    }
}
