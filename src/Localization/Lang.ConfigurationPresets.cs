using System.Collections.Generic;

namespace PaviseApp
{
    internal static partial class Lang
    {
        private static void AddConfigurationPresetMessages(Dictionary<string, string[]> messages)
        {
            messages.Add("config.preset.title", new[] { "一键配置", "One-click setup", null, "Configuração em um clique", "一鍵設定" });
            messages.Add("config.preset.intro", new[] { "选择预设，查看每项设置和代价后再应用。", "Choose a preset and review its settings and trade-offs before applying.", null, "Escolha uma predefinição e confira os ajustes e impactos antes de aplicar.", "選擇預設，查看每項設定和代價後再套用。" });
            messages.Add("config.preset.recommended", new[] { "推荐", "Recommended", null, "Recomendado", "推薦" });
            messages.Add("config.preset.extreme", new[] { "极限", "Extreme", null, "Extremo", "極限" });
            messages.Add("config.preset.undo", new[] { "撤销本次一键配置", "Undo last setup", null, "Desfazer configuração", "復原本次一鍵設定" });
            messages.Add("config.preset.apply", new[] { "应用", "Apply", null, "Aplicar", "套用" });
            messages.Add("config.preset.working", new[] { "正在逐项处理…", "Processing settings…", null, "Processando configurações…", "正在逐項處理…" });
            messages.Add("config.preset.noChanges", new[] { "没有需要应用的改动。", "There are no changes to apply.", null, "Não há alterações para aplicar.", "沒有需要套用的變更。" });
            messages.Add("config.preset.result", new[] { "一键配置结果", "Setup results", null, "Resultado da configuração", "一鍵設定結果" });
            messages.Add("config.preset.undoResult", new[] { "撤销结果", "Undo results", null, "Resultado da reversão", "復原結果" });
            messages.Add("config.preset.on", new[] { "开启", "On", null, "Ativado", "開啟" });
            messages.Add("config.preset.off", new[] { "关闭", "Off", null, "Desativado", "關閉" });
            messages.Add("config.preset.unknown", new[] { "未知", "Unknown", null, "Desconhecido", "未知" });
            messages.Add("config.preset.managed", new[] { "托管", "Managed", null, "Gerenciado", "託管" });
            messages.Add("config.preset.power.off", new[] { "关闭托管", "Management off", null, "Gerenciamento desativado", "關閉託管" });
            messages.Add("config.preset.gameDvr", new[] { "Game DVR 后台录制", "Game DVR background recording", null, "Gravação em segundo plano do Game DVR", "Game DVR 背景錄製" });
            messages.Add("config.preset.restart.system", new[] { "需重启电脑", "Restart PC", null, "Reinicie o computador", "需重新啟動電腦" });
            messages.Add("config.preset.restart.process", new[] { "需重启游戏", "Restart game", null, "Reinicie o jogo", "需重新啟動遊戲" });
            messages.Add("config.preset.status.applied", new[] { "已应用", "Applied", null, "Aplicado", "已套用" });
            messages.Add("config.preset.status.restored", new[] { "已恢复", "Restored", null, "Restaurado", "已還原" });
            messages.Add("config.preset.status.skipped", new[] { "已跳过", "Skipped", null, "Ignorado", "已略過" });
            messages.Add("config.preset.status.failed", new[] { "失败", "Failed", null, "Falhou", "失敗" });
            messages.Add("config.preset.status.unchanged", new[] { "已是目标值", "Already set", null, "Já configurado", "已是目標值" });
            PresetMessage(messages, "guide.open", "打开预设", "Open presets", "Abrir predefinições", "開啟預設");
            PresetMessage(messages, "guide.close", "关闭", "Close", "Fechar", "關閉");
            PresetMessage(messages, "guide.intro", "选择预设，对照当前值与新值，确认后逐项应用。", "Choose a preset and compare the current and new values. Apply to make the changes in order.", "Escolha uma predefinição e compare os valores atuais e novos. Ao aplicar, as mudanças são feitas em ordem.", "選擇預設，對照目前值與新值，確認後逐項套用。");
            PresetMessage(messages, "guide.recommended", "开启常用游戏设置和全部系统增强。系统增强含安全相关设置。", "Enables common gaming settings and all system enhancements, including security-related changes.", "Ativa ajustes comuns para jogos e todos os aprimoramentos do sistema, inclusive mudanças de segurança.", "開啟常用遊戲設定和全部系統增強。系統增強含安全相關設定。");
            PresetMessage(messages, "guide.extreme", "包含推荐的全部设置，再调整驱动、计时和电源策略。可能增加功耗和温度。", "Includes Recommended plus driver, timer and power settings that may increase power use and heat.", "Inclui o modo Recomendado e ajustes de driver, temporização e energia que podem aumentar o consumo e o calor.", "包含推薦的全部設定，再調整驅動程式、計時和電源策略。可能增加耗電和溫度。");
            PresetMessage(messages, "guide.settings", "逐项预览", "Settings preview", "Prévia dos ajustes", "逐項預覽");
            PresetMessage(messages, "guide.processed", "处理明细", "Results by setting", "Resultado por ajuste", "處理明細");
            PresetMessage(messages, "guide.reading", "正在读取…", "Reading…", "Lendo…", "正在讀取…");
            PresetMessage(messages, "guide.current", "当前值  {0}", "Current  {0}", "Atual  {0}", "目前值  {0}");
            PresetMessage(messages, "guide.new", "新值  {0}", "New  {0}", "Novo  {0}", "新值  {0}");
            PresetMessage(messages, "guide.before", "处理前  {0}", "Before  {0}", "Antes  {0}", "處理前  {0}");
            PresetMessage(messages, "guide.target", "目标值  {0}", "Target  {0}", "Alvo  {0}", "目標值  {0}");
            PresetMessage(messages, "guide.benefit", "好处  {0}", "Benefit  {0}", "Benefício  {0}", "好處  {0}");
            PresetMessage(messages, "guide.cost", "代价  {0}", "Trade-off  {0}", "Impacto  {0}", "代價  {0}");
            PresetMessage(messages, "guide.previewCount", "{0} · 将更改 {1} · 将跳过 {2}", "{0} · Changes {1} · Skips {2}", "{0} · Alterações {1} · Ignorados {2}", "{0} · 將變更 {1} · 將略過 {2}");
            PresetMessage(messages, "guide.resultCount", "{0} · 完成 {1} · 跳过 {2} · 失败 {3}", "{0} · Completed {1} · Skipped {2} · Failed {3}", "{0} · Concluídos {1} · Ignorados {2} · Falhas {3}", "{0} · 完成 {1} · 略過 {2} · 失敗 {3}");
            PresetMessage(messages, "guide.resume", "可在环境页撤销本次一键配置。", "You can undo this setup on the Environment page.", "Você pode desfazer esta configuração na página Ambiente.", "可在環境頁復原本次一鍵設定。");
            PresetMessage(messages, "guide.busy", "暂时无法应用，请稍后重试。", "Setup is unavailable right now. Try again shortly.", "A configuração está indisponível no momento. Tente novamente em instantes.", "暫時無法套用，請稍後重試。");
            PresetMessage(messages, "restart.none", "无需重启", "No restart needed", "Sem reiniciar", "無需重新啟動");
            PresetMessage(messages, "lab.epp", "EPP 功耗让路", "EPP power yielding", "Redistribuição de energia por EPP", "EPP 功耗讓路");
            PresetMessage(messages, "lab.gpuClock", "锁定 GPU 最高频率", "Lock maximum GPU clock", "Fixar clock máximo da GPU", "鎖定 GPU 最高頻率");
            PresetMessage(messages, "lab.gpuPower", "GPU 功耗上限拉满", "Maximum GPU power limit", "Limite máximo de potência da GPU", "GPU 功耗上限拉滿");
            PresetMessage(messages, "lab.cpuIdle", "CPU 空闲策略", "CPU idle policy", "Política de ociosidade da CPU", "CPU 閒置策略");
            PresetMessage(messages, "idle.default", "跟随电源计划", "Follow power plan", "Seguir plano de energia", "跟隨電源計畫");
            PresetMessage(messages, "idle.threshold", "提高空闲门槛", "Raise idle threshold", "Elevar limiar de ociosidade", "提高閒置門檻");
            PresetMessage(messages, "idle.disabled", "禁止空闲", "Disable idle", "Desativar ociosidade", "禁止閒置");
            AddConfigurationPresetDetails(messages);
        }

        private static void PresetMessage(Dictionary<string, string[]> messages, string key,
            string chinese, string english, string portuguese, string traditional)
        {
            messages.Add("config.preset." + key, new[] { chinese, english, null, portuguese, traditional });
        }

        private static void PresetDetail(Dictionary<string, string[]> messages, string key,
            string[] what, string[] benefit, string[] cost)
        {
            string prefix = "info." + key;
            PresetMessage(messages, prefix + ".what", what[0], what[1], what[2], what[3]);
            PresetMessage(messages, prefix + ".benefit", benefit[0], benefit[1], benefit[2], benefit[3]);
            PresetMessage(messages, prefix + ".cost", cost[0], cost[1], cost[2], cost[3]);
        }

        private static void AddConfigurationPresetDetails(Dictionary<string, string[]> messages)
        {
            PresetDetail(messages, "GmSuppress",
                new[] { "对局期间约束抢占资源的后台任务。", "Limits competing background tasks during gameplay.", "Limita tarefas em segundo plano durante o jogo.", "對局期間限制搶占資源的背景工作。" },
                new[] { "减少后台争用，降低突发卡顿。", "Reduces resource contention and sudden stutters.", "Reduz a disputa por recursos e travamentos repentinos.", "減少背景工作爭用資源和突發卡頓。" },
                new[] { "后台任务可能放慢或延后。", "Background work may slow down or be deferred.", "Tarefas em segundo plano podem ficar lentas ou ser adiadas.", "背景工作可能放慢或延後。" });
            PresetDetail(messages, "GmBoost",
                new[] { "把游戏进程的性能优先级调高。", "Raises the game process's performance priority.", "Eleva a prioridade de desempenho do processo do jogo.", "提高遊戲處理程序的效能優先順序。" },
                new[] { "资源紧张时，游戏能更早获得调度。", "The game gets scheduled sooner when resources are busy.", "O jogo é agendado mais cedo quando os recursos estão ocupados.", "資源吃緊時，遊戲能更早獲得排程。" },
                new[] { "同时运行的其他任务可能响应较慢。", "Other active tasks may respond more slowly.", "Outras tarefas ativas podem responder mais devagar.", "同時執行的其他工作可能回應較慢。" });
            PresetDetail(messages, "GmThreadBoostStrategyV1",
                new[] { "给游戏的重点线程增加调度优先权。", "Raises scheduling priority for key game threads.", "Eleva a prioridade de agendamento das threads importantes do jogo.", "提高遊戲重點執行緒的排程優先順序。" },
                new[] { "减少重点线程等 CPU 的时间。", "Reduces time key threads spend waiting for CPU time.", "Reduz a espera das threads importantes pela CPU.", "減少重點執行緒等待 CPU 的時間。" },
                new[] { "CPU 吃满时，其他线程可能多等一会。", "Other threads may wait longer when the CPU is saturated.", "Outras threads podem esperar mais quando a CPU está saturada.", "CPU 滿載時，其他執行緒可能等得更久。" });
            PresetDetail(messages, "PowerPlanChoice",
                new[] { "让 Pavise 按场景托管 Windows 电源计划。", "Lets Pavise manage the Windows power plan for each scenario.", "Permite que o Pavise gerencie o plano de energia do Windows conforme o cenário.", "讓 Pavise 依情境託管 Windows 電源計畫。" },
                new[] { "对局中更快响应负载变化，退局后恢复。", "Helps respond to load changes in games and restores the plan afterward.", "Ajuda a reagir à carga durante o jogo e restaura o plano ao sair.", "對局中更快回應負載變化，退局後還原。" },
                new[] { "对局功耗和风扇转速可能增加。", "Power draw and fan speed may rise while gaming.", "O consumo e a rotação das ventoinhas podem subir durante o jogo.", "對局耗電和風扇轉速可能增加。" });
            PresetDetail(messages, "GameDvrOff",
                new[] { "关闭 Windows Game DVR 后台录制。", "Turns off Windows Game DVR background capture.", "Desativa a captura em segundo plano do Game DVR do Windows.", "關閉 Windows Game DVR 背景錄製。" },
                new[] { "减少录制占用的编码和磁盘资源。", "Frees up encoding and disk resources used by recording.", "Libera recursos de codificação e disco usados pela gravação.", "減少錄製占用的編碼和磁碟資源。" },
                new[] { "无法用 Game DVR 保存过去一段游戏画面。", "Game DVR can no longer save a clip of recent gameplay.", "O Game DVR deixa de salvar clipes dos últimos instantes de jogo.", "無法用 Game DVR 儲存稍早的遊戲畫面。" });
            PresetDetail(messages, "WindowedOptimizations",
                new[] { "在支持的 Windows 上，让 DX10/11 窗口或无边框游戏使用翻转呈现。", "Uses flip presentation for windowed or borderless DX10/11 games on supported Windows versions.", "Usa a apresentação flip em jogos DX10/11 em janela ou sem bordas em versões compatíveis do Windows.", "在支援的 Windows 上，讓 DX10/11 視窗或無邊框遊戲使用翻轉呈現。" },
                new[] { "可降低显示延迟，并支持可变刷新率和自动 HDR。", "Can reduce display latency and enable variable refresh rate and Auto HDR.", "Pode reduzir a latência de exibição e habilitar taxa de atualização variável e HDR automático.", "可降低顯示延遲，並支援可變更新率和自動 HDR。" },
                new[] { "少数旧游戏或叠加层可能有兼容问题。", "Some older games or overlays may have compatibility issues.", "Alguns jogos antigos ou sobreposições podem ter problemas de compatibilidade.", "少數舊遊戲或疊加層可能有相容性問題。" });
            PresetDetail(messages, Lang.SystemEnhancementKey("MemoryIntegrity"),
                new[] { "关闭 Windows 对内核代码的完整性检查。", "Turns off Windows kernel code integrity checks.", "Desativa as verificações de integridade de código do kernel do Windows.", "關閉 Windows 對核心程式碼的完整性檢查。" },
                new[] { "可减少部分 CPU 负载中的检查开销。", "Can reduce checking overhead in some CPU workloads.", "Pode reduzir o custo das verificações em algumas cargas de CPU.", "可減少部分 CPU 負載中的檢查成本。" },
                new[] { "削弱对恶意内核驱动的保护。", "Weakens protection against malicious kernel drivers.", "Reduz a proteção contra drivers maliciosos no kernel.", "削弱對惡意核心驅動程式的防護。" });
            PresetDetail(messages, Lang.SystemEnhancementKey("VirtualizationSecurity"),
                new[] { "关闭基于虚拟化的安全（VBS）。", "Turns off virtualization-based security (VBS).", "Desativa a segurança baseada em virtualização (VBS).", "關閉虛擬化型安全性（VBS）。" },
                new[] { "可减少部分硬件上的虚拟化开销。", "Can reduce virtualization overhead on some hardware.", "Pode reduzir o custo de virtualização em alguns equipamentos.", "可減少部分硬體上的虛擬化成本。" },
                new[] { "内存完整性和依赖 VBS 的其他安全功能也会受影响。", "Memory Integrity and other security features that rely on VBS are affected.", "Afeta a Integridade da Memória e outros recursos de segurança que dependem da VBS.", "記憶體完整性和依賴 VBS 的其他安全功能也會受影響。" });
            PresetDetail(messages, Lang.SystemEnhancementKey("Hypervisor"),
                new[] { "阻止虚拟机监控程序随 Windows 启动。", "Stops the hypervisor from starting with Windows.", "Impede que o hipervisor seja iniciado com o Windows.", "阻止 Hypervisor 隨 Windows 啟動。" },
                new[] { "可减少某些游戏中的虚拟化开销。", "Can reduce virtualization overhead in some games.", "Pode reduzir o custo de virtualização em alguns jogos.", "可減少某些遊戲中的虛擬化成本。" },
                new[] { "Hyper-V、WSL2 和部分反作弊可能无法运行。", "Hyper-V, WSL2 and some anti-cheat software may stop working.", "Hyper-V, WSL2 e alguns sistemas antitrapaça podem parar de funcionar.", "Hyper-V、WSL2 和部分反作弊可能無法執行。" });
            PresetDetail(messages, Lang.SystemEnhancementKey("CpuBasic"),
                new[] { "关闭 Spectre V2 和 Meltdown 的软件缓解。", "Turns off software mitigations for Spectre V2 and Meltdown.", "Desativa as mitigações por software de Spectre V2 e Meltdown.", "關閉 Spectre V2 和 Meltdown 的軟體緩解措施。" },
                new[] { "可减少部分系统调用和上下文切换的开销。", "Can reduce overhead for some system calls and context switches.", "Pode reduzir o custo de algumas chamadas de sistema e trocas de contexto.", "可減少部分系統呼叫和內容切換的成本。" },
                new[] { "系统对这些 CPU 漏洞的防护减弱。", "The system has less protection against these CPU vulnerabilities.", "O sistema fica menos protegido contra essas vulnerabilidades de CPU.", "系統對這些 CPU 漏洞的防護減弱。" });
            PresetDetail(messages, Lang.SystemEnhancementKey("CpuExpanded"),
                new[] { "在基础项之上取消 SSBD、AMD BTI 等显式缓解。", "Also removes explicit mitigations such as SSBD and AMD BTI.", "Também remove mitigações explícitas como SSBD e AMD BTI.", "在基礎項目之外取消 SSBD、AMD BTI 等明確緩解措施。" },
                new[] { "支持的 CPU 上可进一步减少软件缓解开销。", "Can further reduce mitigation overhead on supported CPUs.", "Pode reduzir ainda mais o custo das mitigações em CPUs compatíveis.", "在支援的 CPU 上可進一步減少軟體緩解成本。" },
                new[] { "进一步削弱对 CPU 侧信道漏洞的保护。", "Further weakens protection against CPU side-channel vulnerabilities.", "Reduz ainda mais a proteção contra vulnerabilidades de canal lateral da CPU.", "進一步削弱對 CPU 側通道漏洞的防護。" });
            PresetDetail(messages, Lang.SystemEnhancementKey("AudioIdle"),
                new[] { "在交流供电时关闭音频设备的空闲省电。", "Disables audio device idle power saving on AC power.", "Desativa a economia de energia ociosa do áudio na tomada.", "在交流供電時關閉音訊裝置的閒置省電。" },
                new[] { "缩短无声之后第一次出声的等待。", "Makes the first sound after silence start sooner.", "Reduz a espera para reproduzir o primeiro som após o silêncio.", "縮短無聲後第一次發聲的等待。" },
                new[] { "插电空闲时音频设备耗电可能增加。", "The audio device may draw more power while idle on AC.", "O dispositivo de áudio pode consumir mais energia ocioso na tomada.", "插電閒置時音訊裝置的耗電可能增加。" });
            PresetDetail(messages, Lang.SystemEnhancementKey("NetworkThrottling"),
                new[] { "移除 Windows 多媒体调度的网络处理节流。", "Removes network processing throttling from Windows multimedia scheduling.", "Remove a limitação do processamento de rede do agendamento multimídia do Windows.", "移除 Windows 多媒體排程的網路處理節流。" },
                new[] { "网络繁忙时可能让游戏数据更快通过。", "May let game packets through sooner when the network is busy.", "Pode processar pacotes do jogo mais cedo quando a rede está ocupada.", "網路繁忙時可能讓遊戲資料更快通過。" },
                new[] { "高吞吐网络任务可能占用更多 CPU。", "High-throughput network transfers may use more CPU time.", "Transferências de rede intensas podem usar mais tempo de CPU.", "高流量網路工作可能占用更多 CPU。" });
            PresetDetail(messages, Lang.SystemEnhancementKey("BackgroundCpuReserve"),
                new[] { "在多媒体调度中为低优先级工作保留 10% CPU。", "Reserves 10% of CPU time for lower-priority work in multimedia scheduling.", "Reserva 10% do tempo da CPU para tarefas de menor prioridade no agendamento multimídia.", "在多媒體排程中為低優先順序工作保留 10% CPU。" },
                new[] { "多媒体游戏任务在争用时能获得更多 CPU 时间。", "Multimedia game tasks can get more CPU time when competing for resources.", "Tarefas multimídia do jogo podem receber mais tempo de CPU sob disputa.", "多媒體遊戲工作在資源爭用時能獲得更多 CPU 時間。" },
                new[] { "高负载下，低优先级任务的保留时间较少。", "Lower-priority tasks have less time reserved under heavy load.", "Tarefas de menor prioridade têm menos tempo reservado sob carga alta.", "高負載時，低優先順序工作的保留時間較少。" });
            PresetDetail(messages, Lang.SystemEnhancementKey("GamesScheduling"),
                new[] { "把多媒体调度的 Games 任务类别设为 High。", "Sets the multimedia Games task category to High.", "Define a categoria da tarefa multimídia Games como High.", "將多媒體排程的 Games 工作類別設為 High。" },
                new[] { "使用 Games 类别的线程可获得更高调度优先级。", "Threads using the Games category can get higher scheduling priority.", "Threads na categoria Games podem receber prioridade de agendamento maior.", "使用 Games 類別的執行緒可獲得更高排程優先順序。" },
                new[] { "CPU 争用时，其他任务可能等得更久。", "Other tasks may wait longer during CPU contention.", "Outras tarefas podem esperar mais sob disputa pela CPU.", "CPU 資源爭用時，其他工作可能等得更久。" });
            PresetDetail(messages, Lang.SystemEnhancementKey("GamesGpuPriority"),
                new[] { "把多媒体调度的 Games GPU Priority 设为 8。", "Sets Games GPU Priority to 8 in multimedia scheduling.", "Define GPU Priority de Games como 8 no agendamento multimídia.", "將多媒體排程的 Games GPU Priority 設為 8。" },
                new[] { "读取该值的组件可以使用游戏 GPU 优先级。", "Components that read the value can use it as the game's GPU priority.", "Componentes que leem o valor podem usá-lo como prioridade de GPU do jogo.", "讀取該值的元件可將它用作遊戲 GPU 優先順序。" },
                new[] { "依赖系统和驱动支持，实际效果可能有限。", "The effect depends on system and driver support and may be limited.", "O efeito depende do sistema e do driver e pode ser limitado.", "取決於系統及驅動程式支援，實際效果可能有限。" });
            PresetDetail(messages, Lang.SystemEnhancementKey("GamesIoPriority"),
                new[] { "把多媒体调度的 Games 磁盘 I/O 优先级设为 High。", "Sets the multimedia Games disk I/O priority to High.", "Define a prioridade de E/S de disco de Games como High.", "將多媒體排程的 Games 磁碟 I/O 優先順序設為 High。" },
                new[] { "读取该值的组件可优先处理游戏的磁盘请求。", "Components that read the value can prioritize game disk requests.", "Componentes que leem o valor podem priorizar solicitações de disco do jogo.", "讀取該值的元件可優先處理遊戲的磁碟請求。" },
                new[] { "磁盘繁忙时其他读取可能变慢，收益取决于系统支持。", "Other disk reads may slow when storage is busy. Benefits depend on system support.", "Outras leituras podem ficar mais lentas quando o disco está ocupado. O benefício depende do sistema.", "磁碟繁忙時其他讀取可能變慢，效益取決於系統支援。" });
            PresetDetail(messages, "GmPauseUpdate",
                new[] { "对局时暂停 Windows 更新，结束后恢复。", "Pauses Windows Update during gameplay and resumes it afterward.", "Pausa o Windows Update durante o jogo e o retoma ao sair.", "對局時暫停 Windows 更新，結束後恢復。" },
                new[] { "减少下载和安装造成的网速波动、磁盘占用。", "Reduces network and disk contention from downloads and installs.", "Reduz a disputa por rede e disco causada por downloads e instalações.", "減少下載和安裝造成的網速波動、磁碟占用。" },
                new[] { "更新会推迟到退局后继续。", "Updates are deferred until gameplay ends.", "As atualizações ficam adiadas até o fim do jogo.", "更新會延後到退局後繼續。" });
            PresetDetail(messages, "NvMaxPerf",
                new[] { "把 NVIDIA 驱动电源模式设为最高性能优先。", "Sets the NVIDIA driver power mode to Prefer maximum performance.", "Define o modo de energia do driver NVIDIA como Preferir desempenho máximo.", "將 NVIDIA 驅動程式的電源模式設為最高效能優先。" },
                new[] { "减少显卡降频后重新升频的等待。", "Reduces the wait for the GPU to ramp its clock back up.", "Reduz a espera para a GPU voltar a elevar o clock.", "減少顯示卡降頻後重新升頻的等待。" },
                new[] { "功耗、温度和风扇噪声可能上升。", "Power draw, heat and fan noise may increase.", "O consumo, o calor e o ruído das ventoinhas podem subir.", "耗電、溫度和風扇噪音可能上升。" });
            PresetDetail(messages, "NvShaderCache",
                new[] { "关闭 Pavise 的 NVIDIA 着色器缓存无上限设置，沿用驱动配置。", "Turns off Pavise's unlimited NVIDIA shader cache setting and leaves the driver policy in effect.", "Desativa o ajuste de cache de shaders ilimitado do Pavise e mantém a política do driver.", "關閉 Pavise 的 NVIDIA 著色器快取無上限設定，沿用驅動程式設定。" },
                new[] { "驱动可按自身设置控制缓存的磁盘占用。", "Lets the driver manage disk use according to its own cache settings.", "Permite que o driver controle o uso de disco conforme suas configurações de cache.", "驅動程式可依自身設定控制快取的磁碟占用。" },
                new[] { "缓存受限时，重新编译着色器可能造成卡顿。", "With a limited cache, shader recompilation can cause stuttering.", "Com cache limitado, recompilar shaders pode causar travamentos.", "快取受限時，重新編譯著色器可能造成卡頓。" });
            PresetDetail(messages, "GameNvLowLatencyV1",
                new[] { "为支持的游戏开启 NVIDIA 驱动低延迟。", "Enables NVIDIA driver low latency for supported games.", "Ativa a baixa latência do driver NVIDIA para jogos compatíveis.", "為支援的遊戲開啟 NVIDIA 驅動程式低延遲。" },
                new[] { "减少排队的渲染帧，缩短输入到画面的等待。", "Queues fewer render frames to shorten the wait from input to display.", "Enfileira menos quadros para reduzir o tempo entre a entrada e a exibição.", "減少排隊的渲染影格，縮短從輸入到畫面的等待。" },
                new[] { "表现取决于游戏接口，少数游戏可能掉帧或更卡。", "Results depend on the graphics API. Some games may run slower or stutter.", "O resultado depende da API gráfica. Alguns jogos podem perder quadros ou engasgar.", "表現取決於遊戲介面，少數遊戲可能掉影格或更卡。" });
            PresetDetail(messages, "AutoGlobalTimer",
                new[] { "在支持的系统上启用更细的全局计时器分辨率。", "Enables finer global timer resolution on supported systems.", "Ativa uma resolução mais fina do temporizador global em sistemas compatíveis.", "在支援的系統上啟用更細的全域計時器解析度。" },
                new[] { "有短等待的游戏可能更快被唤醒。", "Games that use short waits may wake sooner.", "Jogos que usam esperas curtas podem ser retomados mais cedo.", "使用短暫等待的遊戲可能更快喚醒。" },
                new[] { "系统唤醒更频繁，可能增加耗电。", "More frequent system wake-ups may increase power use.", "Ativações mais frequentes do sistema podem elevar o consumo de energia.", "系統喚醒更頻繁，可能增加耗電。" });
            PresetDetail(messages, "LabEppYieldV1",
                new[] { "关闭插电玩游戏时由 EPP 将共享功耗从 CPU 让给 GPU 的策略。", "Turns off the AC gaming policy that shifts shared power from the CPU to the GPU via EPP.", "Desativa a política que transfere potência compartilhada da CPU para a GPU via EPP ao jogar na tomada.", "關閉插電遊戲時由 EPP 將共享功耗從 CPU 讓給 GPU 的策略。" },
                new[] { "CPU 可继续按当前电源计划响应负载。", "The CPU keeps responding to load according to the active power plan.", "A CPU continua respondendo à carga conforme o plano de energia ativo.", "CPU 可繼續依目前電源計畫回應負載。" },
                new[] { "共享功耗受限的笔记本上，GPU 可能没有额外余量。", "The GPU may have less headroom on laptops with a shared power limit.", "A GPU pode ter menos margem em notebooks com limite de potência compartilhado.", "共享功耗受限的筆電上，GPU 可能沒有額外餘裕。" });
            PresetDetail(messages, "LabGpuClockMaxV1",
                new[] { "向支持的独显请求锁定驱动允许的最高频率。", "Requests a lock at the highest clock allowed by a supported discrete GPU driver.", "Solicita fixar o maior clock permitido pelo driver de uma GPU dedicada compatível.", "向支援的獨立顯示卡要求鎖定驅動程式允許的最高頻率。" },
                new[] { "可减少 GPU 频率波动带来的画面不稳。", "Can reduce uneven frame times caused by GPU clock changes.", "Pode reduzir variações no tempo de quadro causadas por mudanças no clock da GPU.", "可減少 GPU 頻率波動造成的畫面不穩。" },
                new[] { "轻负载也可能增耗增热，仍受显卡保护限制。", "May increase power use and heat even at low load. GPU safeguards still apply.", "Pode elevar consumo e calor mesmo em carga leve. As proteções da GPU continuam valendo.", "輕載也可能增加耗電和熱量，仍受顯示卡保護限制。" });
            PresetDetail(messages, "LabGpuPowerMaxV1",
                new[] { "向支持的独显请求驱动允许的最高功耗上限。", "Requests the highest power limit allowed by a supported discrete GPU driver.", "Solicita o maior limite de potência permitido pelo driver de uma GPU dedicada compatível.", "向支援的獨立顯示卡要求驅動程式允許的最高功耗上限。" },
                new[] { "显卡受功耗限制时可维持更高频率。", "Can sustain a higher GPU clock when performance is limited by power.", "Pode sustentar um clock maior quando o desempenho da GPU é limitado pela potência.", "顯示卡受功耗限制時可維持更高頻率。" },
                new[] { "满载功耗、温度和噪声可能上升。", "Power draw, temperature and noise may rise under load.", "O consumo, a temperatura e o ruído podem subir sob carga.", "滿載耗電、溫度和噪音可能上升。" });
            PresetDetail(messages, "LabCpuIdleStrategyV1",
                new[] { "在交流供电的对局中提高 CPU 进入深度空闲的门槛。", "Raises the threshold for entering deep CPU idle while gaming on AC power.", "Eleva o limiar para entrar em ociosidade profunda da CPU durante jogos na tomada.", "在交流供電的對局中提高 CPU 進入深度閒置的門檻。" },
                new[] { "可缩短轻负载时 CPU 从深度空闲唤醒的时间。", "Can shorten wake-up time from deep idle at light loads.", "Pode reduzir o tempo de retorno após ociosidade profunda em cargas leves.", "可縮短輕負載時 CPU 從深度閒置喚醒的時間。" },
                new[] { "空闲功耗和温度可能上升。", "Idle power draw and temperature may rise.", "O consumo e a temperatura em repouso podem subir.", "閒置耗電和溫度可能上升。" });
        }
    }
}
