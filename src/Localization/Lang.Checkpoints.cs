using System.Collections.Generic;

namespace PaviseApp
{
    internal static partial class Lang
    {
        private static void AddCheckpointMessages(Dictionary<string, string[]> messages)
        {
            messages.Add("checkpoint.title", new[] { "调优检查点", "Tuning checkpoints", null, "Pontos de restauração de ajustes", "調校檢查點" });
            messages.Add("checkpoint.description", new[]
            {
                "保存支持的全局和逐游戏调优设置，包括逐游戏提优范围。还原时列出失败的项目。",
                "Save supported global and per-game tuning settings, including per-game boost scope. Restore reports any failures.", null,
                "Salva os ajustes globais e por jogo compatíveis, incluindo o escopo da priorização por jogo. A restauração informa as falhas.",
                "儲存支援的全域和個別遊戲調校設定，包括個別遊戲的提優範圍。還原時列出失敗的項目。"
            });
            messages.Add("checkpoint.operation", new[]
            {
                "通过 MCP 手动创建或还原，可只还原一个游戏。", "Create or restore manually through MCP. Restore can target one game.", null,
                "Crie ou restaure manualmente pelo MCP. A restauração pode abranger apenas um jogo.", "透過 MCP 手動建立或還原，可只還原一個遊戲。"
            });
        }
    }
}
