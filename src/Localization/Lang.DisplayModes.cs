using System.Collections.Generic;

namespace PaviseApp
{
    internal static partial class Lang
    {
        private static void AddDisplayModeMessages(Dictionary<string, string[]> messages)
        {
            messages.Add("lib.display.title", new[] { "游戏显示设置", "Game display settings", null, "Configurações de tela do jogo", "遊戲顯示設定" });
            messages.Add("lib.display.resolution", new[] { "分辨率", "Resolution", null, "Resolução", "解析度" });
            messages.Add("lib.display.refresh", new[] { "刷新率（Hz）", "Refresh rate (Hz)", null, "Taxa de atualização (Hz)", "更新頻率（Hz）" });
            messages.Add("lib.display.hdr", new[] { "HDR", "HDR", null, "HDR", "HDR" });
            messages.Add("lib.display.keep", new[] { "保持当前设置", "Keep current setting", null, "Manter configuração atual", "保留目前設定" });
            messages.Add("lib.display.on", new[] { "开启", "On", null, "Ativar", "開啟" });
            messages.Add("lib.display.off", new[] { "关闭", "Off", null, "Desativar", "關閉" });
            messages.Add("lib.display.save", new[] { "保存", "Save", null, "Salvar", "儲存" });
            messages.Add("lib.display.cancel", new[] { "取消", "Cancel", null, "Cancelar", "取消" });
            messages.Add("lib.display.noWindow", new[] { "有可确认的游戏窗口时，才会列出该屏幕的模式。",
                "Modes appear when the game window can be identified.", null,
                "Os modos aparecem quando a janela do jogo pode ser identificada.",
                "能確認遊戲視窗時，才會列出該螢幕的模式。" });
            messages.Add("lib.display.preview", new[] { "游戏未运行，先列出 {0} 的模式，开局按游戏所在屏幕生效",
                "The game is not running; listing modes of the current display: {0}. They apply to the display showing the game window.", null,
                "O jogo não está em execução; listando os modos da tela atual: {0}. Eles valem para a tela que exibe a janela do jogo.",
                "遊戲未執行，先列出 {0} 的模式，開局依遊戲所在螢幕生效" });
            messages.Add("lib.display.ambiguous", new[] { "无法确认游戏窗口对应的唯一屏幕。镜像显示期间暂停切换。",
                "The game window’s display could not be uniquely identified. Switching is paused while displays are mirrored.", null,
                "Não foi possível identificar uma única tela para a janela do jogo. A troca fica pausada enquanto as telas estiverem espelhadas.",
                "無法確認遊戲視窗對應的唯一螢幕。鏡像顯示期間暫停切換。" });
            messages.Add("lib.display.target", new[] { "游戏窗口所在屏幕：{0}", "Display showing the game window: {0}", null,
                "Tela que exibe a janela do jogo: {0}", "遊戲視窗所在螢幕：{0}" });
            messages.Add("lib.display.unnamed", new[] { "未命名屏幕", "Unnamed display", null, "Tela sem nome", "未命名螢幕" });
            messages.Add("lib.display.hdrUnsupported", new[] { "此屏幕当前无法切换 HDR。", "HDR cannot be switched on this display right now.", null,
                "Não é possível alternar o HDR nesta tela no momento.", "此螢幕目前無法切換 HDR。" });
            messages.Add("lib.display.invalid", new[] { "请输入有效的分辨率和整数刷新率，例如 1920×1080、144 Hz。",
                "Enter a valid resolution and whole-number refresh rate, such as 1920×1080 and 144 Hz.", null,
                "Insira uma resolução válida e uma taxa de atualização inteira, por exemplo, 1920×1080 e 144 Hz.",
                "請輸入有效的解析度和整數更新頻率，例如 1920×1080、144 Hz。" });
            messages.Add("lib.display.log.applied", new[] { "已应用逐游戏显示设置", "Applied per-game display settings", null,
                "Configurações de tela aplicadas ao jogo", "已套用逐遊戲顯示設定" });
            messages.Add("lib.display.log.external", new[] { "保留已由外部修改的显示模式", "Kept the display mode changed by another application or the user", null,
                "O modo de tela alterado externamente foi mantido", "保留已由外部修改的顯示模式" });
            messages.Add("lib.display.failed", new[] { "游戏显示设置保存失败。", "Could not save game display settings.", null,
                "Não foi possível salvar as configurações de tela do jogo.", "無法儲存遊戲顯示設定。" });
        }
    }
}
