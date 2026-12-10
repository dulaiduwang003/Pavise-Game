using System.Collections.Generic;

namespace PaviseApp
{
    internal static partial class Lang
    {
        private static void AddPortablePresetMessages(Dictionary<string, string[]> messages)
        {
            messages.Add("lib.portable.title", new[] { "预设", "Presets", null, "Predefinições", "預設" });
            messages.Add("lib.portable.import", new[] { "导入预设", "Import preset", null, "Importar predefinição", "匯入預設" });
            messages.Add("lib.portable.export", new[] { "导出预设", "Export preset", null, "Exportar predefinição", "匯出預設" });
            messages.Add("lib.portable.filter", new[] { "JSON 预设 (*.json)|*.json", "JSON presets (*.json)|*.json", null, "Predefinições JSON (*.json)|*.json", "JSON 預設 (*.json)|*.json" });
            messages.Add("lib.portable.invalid", new[] { "无法读取预设。请选择有效的 JSON 文件。", "Could not read the preset. Select a valid JSON file.", null, "Não foi possível ler a predefinição. Selecione um arquivo JSON válido.", "無法讀取預設。請選擇有效的 JSON 檔案。" });
            messages.Add("lib.portable.version", new[] { "不支持这个预设版本。", "This preset version is unsupported.", null, "Esta versão da predefinição não é compatível.", "不支援這個預設版本。" });
            messages.Add("lib.portable.writeFailed", new[] { "无法写入预设文件。", "Could not write the preset file.", null, "Não foi possível gravar o arquivo de predefinição.", "無法寫入預設檔案。" });
            messages.Add("lib.portable.saveFailed", new[] { "无法保存游戏设置，原档案已保留。", "Could not save the game settings. The original profile was retained.", null, "Não foi possível salvar as configurações do jogo. O perfil original foi preservado.", "無法儲存遊戲設定，原設定檔已保留。" });
            messages.Add("lib.portable.changed", new[] { "游戏设置已变化，请重新预览。", "The game settings changed. Preview the preset again.", null, "As configurações do jogo mudaram. Visualize a predefinição novamente.", "遊戲設定已變更，請重新預覽。" });
            messages.Add("lib.portable.busy", new[] { "Pavise 正在恢复或重置设置，请稍后重试。", "Pavise is restoring or resetting settings. Please retry shortly.", null, "O Pavise está restaurando ou redefinindo as configurações. Tente novamente em instantes.", "Pavise 正在還原或重設設定，請稍後再試。" });
            messages.Add("lib.portable.unsupported", new[] { "此设置不能随预设迁移", "This setting cannot be transferred", null, "Esta configuração não pode ser transferida", "此設定無法隨預設移轉" });
            messages.Add("lib.portable.badValue", new[] { "设置值无效或不可迁移", "Invalid or non-portable value", null, "Valor inválido ou não transferível", "設定值無效或無法移轉" });
            messages.Add("lib.portable.manual", new[] { "保留此游戏在本机手动选择的渲染亲和性", "Retains this game's local manual render affinity", null, "Mantém a afinidade de renderização definida manualmente neste computador", "保留此遊戲在本機手動選擇的渲染親和性" });
            messages.Add("lib.portable.inconsistent", new[] { "亲和性开关与模式不一致", "The affinity switch and mode conflict", null, "O controle e o modo de afinidade são incompatíveis", "親和性開關與模式不一致" });
            messages.Add("lib.portable.lol", new[] { "仅适用于《英雄联盟》的游戏进程", "Only applies to the League of Legends game process", null, "Aplica-se apenas ao processo do jogo League of Legends", "僅適用於《英雄聯盟》的遊戲程序" });
            messages.Add("lib.portable.range", new[] { "请先为此游戏保存本机 CPU 范围", "Save a local CPU range for this game first", null, "Primeiro, salve um intervalo de CPUs local para este jogo", "請先為此遊戲儲存本機 CPU 範圍" });
            messages.Add("lib.portable.master", new[] { "全局渲染线程调度已关闭", "Global render thread scheduling is off", null, "O agendamento global da thread de renderização está desativado", "全域渲染執行緒排程已關閉" });
            messages.Add("lib.portable.noChanges", new[] { "没有可应用的变化。", "There are no changes to apply.", null, "Não há alterações para aplicar.", "沒有可套用的變更。" });
            messages.Add("lib.portable.preview", new[] { "将为「{0}」保存 {1} 项变更。", "Save {1} changes for {0}.", null, "Salvar {1} alterações para {0}.", "將為「{0}」儲存 {1} 項變更。" });
            messages.Add("lib.portable.skipped", new[] { "跳过 {0}：{1}", "Skipped {0}: {1}", null, "Ignorado {0}: {1}", "略過 {0}：{1}" });
            messages.Add("lib.portable.row", new[] { "{0}  {1} → {2}", "{0}  {1} → {2}", null, "{0}  {1} → {2}", "{0}  {1} → {2}" });
            messages.Add("lib.portable.unknown", new[] { "未知设置", "Unknown setting", null, "Configuração desconhecida", "未知設定" });
            messages.Add("lib.portable.default", new[] { "默认值", "Default", null, "Padrão", "預設值" });
            messages.Add("lib.portable.affinity", new[] { "渲染亲和性模式", "Render affinity mode", null, "Modo de afinidade de renderização", "渲染親和性模式" });
            messages.Add("lib.portable.autoAvoid", new[] { "自动双核和整核避让", "Auto dual core with whole-core avoidance", null, "Dois núcleos automáticos com isolamento de núcleo inteiro", "自動雙核與整核避讓" });
            messages.Add("lib.portable.auto", new[] { "自动双核", "Auto dual core", null, "Dois núcleos automáticos", "自動雙核" });
            messages.Add("lib.portable.off", new[] { "关", "Off", null, "Desativado", "關" });
            messages.Add("lib.portable.on", new[] { "开", "On", null, "Ativado", "開" });
        }
    }
}
