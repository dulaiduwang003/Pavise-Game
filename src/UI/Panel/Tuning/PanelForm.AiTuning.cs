using System;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private bool aiTuningPromptOpen;

        // 网页版 AI 不能接入 MCP 用完整提示词
        private async void ShowAiTuningPrompt(string goal)
        {
            if (aiTuningPromptOpen || IsDisposed || Disposing) return;
            aiTuningPromptOpen = true;
            try
            {
                string display = Screen.FromControl(this).DeviceName;
                GameMode mode = gameMode;
                int language = Lang.Effective;
                string features = await Task.Run(delegate
                {
                    using (Lang.Override(language)) return AiTuningFeatureCatalog.Describe(mode);
                });
                if (IsDisposed || Disposing || !UiActive) return;
                using (var dialog = new AiTuningPromptDialog(features, display) { InitialGoals = goal }) ShowDim(dialog);
            }
            catch (Exception)
            {
                if (!IsDisposed && !Disposing && UiActive)
                    PaviseDialog.Warn(this, PerformancePolicy.Text("AI 调优提示词", "AI tuning prompt"),
                        PerformancePolicy.Text("未能生成完整功能说明，请重试。", "Could not generate the complete feature description. Please retry."));
            }
            finally { aiTuningPromptOpen = false; }
        }
    }
}
