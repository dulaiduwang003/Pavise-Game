using System;
using System.Linq;
using System.Text.RegularExpressions;
namespace PaviseApp {
    internal static class PortugueseIntegrationChecks {
        private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
        public static int Main() {
            try { Run(); return 0; }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }

        private static void Run() {
            Settings.UseTransientStoreForCurrentProcess();
            Logger.WritesEnabled = false;
            Lang.Set(Lang.Portuguese);
            Check(PerformancePolicy.Text("关闭", "Off") == "Desativado", "Performance labels must use PT-BR");
            Check(DsLabels.Pick("关闭", "Off") == "Desativado", "Design labels must use PT-BR");
            Check(LaboratoryActionText.Pick("关闭", "Off", "無効") == "Desativado", "Laboratory labels must use PT-BR");
            Check(Lang.T("irq.fail.denied").StartsWith("O sistema negou a captura de interrupções", StringComparison.Ordinal), "Interrupt capture security notice must use PT-BR");
            using (Lang.Override(Lang.Chinese))
            {
                Check(ServicePauser.StateName(4) == "运行中", "Chinese service state must remain stable");
            }
            Check(ServicePauser.StateName(4) == "运行中", "PT-BR diagnostic service state must stay canonical");
            string features = AiTuningFeatureCatalog.Describe(null);
            Check(!Regex.IsMatch(features, @"[\u4e00-\u9fff]"), "Feature catalog must not contain untranslated Chinese labels");
            Check(features.Contains("[GameFamilyBackground]") && features.Contains("Suprimir processos da família")
                && features.Contains("League of Legends.exe"), "The Portuguese catalog must describe the LoL-only option and its game entry");
            Check(Regex.Matches(features, @"\[env\.enhance\.[^\]]+\]").Count == 12
                && !features.Contains("[EnvPerformanceBundleV1]") && !features.Contains("[EnvNtfsLastAccessV1]"),
                "The Portuguese catalog must show the twelve System enhancements switches");
            string hypervisor = features.Split('\n').Single(line => line.Contains("[env.enhance.hypervisor]"));
            Check(hypervisor.Contains("Ambiente → Melhorias do sistema → Ajustar → controle individual")
                && hypervisor.Contains("WSL2, Hyper-V e alguns sistemas antitrapaça")
                && hypervisor.Contains("Reinicie o computador após aplicar ou restaurar"),
                "The Portuguese hypervisor option must explain where to adjust it, the side effects and the restart");
            string affinity = features.Split('\n').Single(line => line.Contains("[GmGameSchedulingV1]"));
            Check(affinity.Contains("Núcleo duplo automático") && affinity.Contains("Manual") && !affinity.Contains("Automático"),
                "Portuguese affinity catalog must list the supported modes");
            Check(affinity.Contains("sessão reservada de rastreamento completo do sistema")
                && affinity.Contains("Se todas as vagas estiverem ocupadas, a captura recomeça quando a reserva for recuperada"),
                "Portuguese affinity catalog must describe reserved full sampling and retry after reservation recovery");
            string threadBoost = features.Split('\n').Single(line => line.Contains("[" + ThreadBoostSelection.Key + "]"));
            Check(threadBoost.Contains("reserva uma sessão de rastreamento do sistema ao iniciar")
                && threadBoost.Contains("coleta leve em primeiro plano"),
                "Portuguese thread boost catalog must describe reserved lightweight foreground sampling");
            CurrentReleaseNotes();
            Check(!features.Contains("[GameAntiCheatSuppressionV2]") && features.Contains("Anti-cheats são sempre apenas protegidos"),
                "Feature catalog must describe anti-cheats as protection only");
            Check(Lang.T("ac.protectiononly") == "Somente proteção · sem supressão ou fixação de núcleo",
                "Whitelist anti-cheat scope must use PT-BR");
            string prompt = AiTuningPrompt.Build("CPU exemplo", features, "Fazer live em português");
            Check(prompt.Contains("Configuração do computador"), "AI prompt heading must use PT-BR");
            Check(prompt.Contains("Fazer live em português"), "AI prompt must preserve user text");
            string session = "2026-11-09 22:00:00  INFO SESSION [session-a] start | Game\n"
                + "2026-11-09 22:00:01  WARN AUTO [session-a] GmBoost | restore-failed\n"
                + "2026-11-09 22:00:02  INFO AUTO [session-a] AutoTimerTick | restored\n"
                + "2026-11-09 22:00:03  PASS SUPPRESSION success action=background-applied count=1 targets=helper.exe(pid=42,birth=123)\n"
                + "2026-11-09 22:00:04  INFO SESSION [session-a] end | Game\n";
            var events = LogStreamView.ParseEvents(session);
            Check(events.Count == 5 && events.All(entry => entry.SessionToken == "session-a"), "Diagnostic records must keep the session in Portuguese");
            Check(events.Any(entry => entry.Severity == LogEventSeverity.Warning && entry.Raw.Contains("restore-failed")), "Failed restoration must retain its warning level and evidence");
            Check(events.Any(entry => entry.Raw.Contains("helper.exe(pid=42,birth=123)")), "Diagnostic records must retain process identity");
            var note = new ReleaseNote("1", "", new[] { new[] { "中文", "English release note" } });
            Check(note.Item(0) == "English release note", "Missing PT-BR release notes must fall back to English");
            Lang.Cur = Lang.English;
            Check(PerformancePolicy.Text("关闭", "Off") == "Off", "English must remain unchanged");
            Lang.Cur = Lang.Chinese;
            Check(PerformancePolicy.Text("关闭", "Off") == "关闭", "Chinese must remain unchanged");
            Console.WriteLine("PASS PT-BR integration checks");
        }

        private static void CurrentReleaseNotes()
        {
            string[] expectedIntroduction =
            {
                "Pavise 免费开源，只有 Windows 版，可以继续用自己喜欢的版本。唯一官网是 https://pavise.club/ ，pavise.com.cn 等仿冒网站在分发带毒盗版，谨防银狐木马。运行时 CPU 一直 100% 请全盘杀毒。笔记本使用时如果卡顿，建议先清灰再用。",
                "Pavise is free, open source and Windows-only, and you can keep using whichever version you like. The only official site is https://pavise.club/; fake sites such as pavise.com.cn spread pirated copies with malware, so beware of the Silver Fox trojan. If CPU stays at 100% while Pavise runs, do a full antivirus scan. If your laptop stutters while using it, clean out the dust first.",
                "O Pavise é gratuito, de código aberto e só para Windows, e você pode continuar usando a versão que preferir. O único site oficial é https://pavise.club/; sites falsos como pavise.com.cn distribuem cópias piratas com malware, então cuidado com o trojan Silver Fox. Se a CPU ficar em 100% com o Pavise aberto, faça uma verificação antivírus completa. Se o notebook travar durante o uso, limpe a poeira antes."
            };
            string[][] expectedItems =
            {
                new[]
                {
                    "「游戏线程提优」加入依赖链加速，在前台持续高负载时更早识别主逻辑线程。一条或两条工作线程反复排队、拖慢画面提交时，可将它们从普通优先级提高一级。相关核心持续空闲后逐条撤回。",
                    "Game thread boost detects the main logic thread earlier under sustained foreground load. Dependency boosting can raise one or two worker threads from Normal to Above Normal when they repeatedly wait for CPU time and delay frame submission. Each boost ends when the affected CPUs stay mostly idle.",
                    "Com carga alta contínua em primeiro plano, o Pavise identifica mais cedo a thread de lógica principal. A aceleração das dependências pode elevar de Normal para Acima do normal a prioridade de uma ou duas threads auxiliares que aguardam a CPU repetidamente e atrasam a apresentação de quadros. Cada aumento de prioridade é revertido quando os núcleos envolvidos permanecem pouco ocupados."
                },
                new[]
                {
                    "渲染亲和性「自动双核」新增高负载分组。混合架构 CPU 在高负载时，可为渲染和主逻辑线程各分配两颗不同的性能核。负载降低后自动解除分组。其他游戏线程保持原范围。",
                    "On busy hybrid CPUs, Auto dual core can give the render and main threads separate pairs of performance cores. Both return to their original ranges when load drops. Other game threads keep their CPU ranges.",
                    "Em CPUs híbridas sob alta carga, o modo Núcleo duplo automático pode atribuir pares distintos de núcleos de desempenho às threads de renderização e principal. Quando a carga diminui, ambas voltam aos núcleos originais. As outras threads mantêm os núcleos disponíveis."
                },
                new[]
                {
                    "取消开发版的后台 CPU 硬限额。开局锁核避开游戏选用和渲染预留的整颗物理核。若所选 E 核与游戏共用 L2 缓存且有合适的备用簇，后台会换簇。可用逻辑核不足 3 个时，采用优先级和磁盘限速。已识别且继续运行的键鼠工具获得输入响应保护。",
                    "The development CPU quota has been removed. Background pinning avoids entire physical cores used by the game or reserved for rendering. Background tasks can move to a suitable E-core cluster to avoid sharing L2 cache with the game. If fewer than three logical CPUs remain, Pavise applies priority and disk limits. Recognized mouse and keyboard utilities that keep running receive input protection.",
                    "A cota de CPU da versão de desenvolvimento foi removida. A afinidade de processos em segundo plano exclui núcleos físicos inteiros usados pelo jogo ou reservados à renderização. Os processos em segundo plano podem passar para outro grupo de núcleos de eficiência para evitar o compartilhamento do cache L2 com o jogo. Se restarem menos de três processadores lógicos, o Pavise aplica os limites de prioridade e de disco. Utilitários reconhecidos de mouse e teclado que permanecem abertos recebem proteção de entrada."
                },
                new[]
                {
                    "「设备中断」提供逐核 ISR/DPC 观测和 ETW 采集开销自动对照。选核建议来自台架实测。MCP 可启动、查询和取消测试。设备分配与恢复需本机确认，重启后可核验落点。通过 MCP 应用或恢复网卡低延迟设置也需要确认。",
                    "The Device Interrupts page shows ISR and DPC activity by CPU and can compare ETW collection overhead automatically. CPU suggestions use benchmark measurements. MCP can start, query and cancel tests. Device assignments and restores require local confirmation. Placement can be verified after restarting. MCP also requires confirmation to apply or restore network adapter latency settings.",
                    "A página Interrupções de dispositivos mostra a atividade de ISR e DPC por processador e compara automaticamente o custo da coleta de ETW. As sugestões de núcleos usam medições do teste. O MCP pode iniciar, consultar e cancelar testes. Atribuir ou restaurar a afinidade de dispositivos exige confirmação local. É possível verificar a distribuição após reiniciar. Aplicar ou restaurar ajustes de latência do adaptador de rede via MCP também exige confirmação."
                },
                new[]
                {
                    "新增「超频」页，可实时查看温度、频率和功耗。根据 NVIDIA 或 AMD 显卡的驱动支持情况，可调节核心、显存、功耗和风扇曲线，保存 5 套配置，也可通过 MCP 调整。",
                    "The new Overclock page shows live temperature, clock speeds and power draw. Depending on your NVIDIA or AMD driver, you can tune core and memory clocks, power limits and fan curves. Save up to five profiles or adjust settings through MCP.",
                    "A nova página Overclock mostra temperatura, frequências e consumo em tempo real. Conforme os recursos do driver NVIDIA ou AMD, você pode ajustar as frequências do núcleo e da memória, os limites de potência e a curva das ventoinhas. Salve até cinco perfis ou faça ajustes via MCP."
                },
                new[]
                {
                    "其他软件更改已核验的超频参数时，Pavise 会提示并重新应用这些参数。持续冲突时会降低重试频率。异常退出后，下次启动会尝试恢复原值并暂停超频。换卡或使用未绑定显卡的旧配置时需手动应用。首次进入「超频」页会提示确认风险。",
                    "If another app changes verified GPU settings, Pavise alerts you and reapplies them. Persistent conflicts slow down retries. After an unexpected exit, Pavise attempts recovery and pauses overclocking on the next launch. Apply settings manually after a GPU change or when using an unbound profile. The Overclock page asks you to acknowledge the risks on your first visit.",
                    "Se outro aplicativo alterar os ajustes verificados da GPU, o Pavise avisa e os reaplica. Os intervalos entre tentativas aumentam se o conflito persistir. Após uma saída inesperada, o Pavise tenta restaurar os ajustes e pausa o overclock na próxima inicialização. Aplique os ajustes manualmente ao trocar de GPU ou usar um perfil sem vínculo com a GPU. A página de overclock solicita a confirmação dos riscos na primeira visita."
                },
                new[]
                {
                    "「一键配置」回归，提供「推荐」和「极限」两套预设。应用前可逐项对比新旧设置、查看影响和重启要求，重启后仍可撤销。移除实验室的显卡锁频和功耗墙拉满选项，极限预设也取消这两项。启动时可按旧版记录还原已下架的设置，并提示还原结果。",
                    "One-click setup returns with Recommended and Extreme presets. Review the settings changes, their effects and restart requirements before applying. You can undo a preset even after a restart. The lab no longer locks the GPU clock or raises the power limit. The Extreme preset drops both settings. On startup, Pavise can restore retired settings from earlier recovery records and show the result.",
                    "A configuração com um clique voltou com as predefinições Recomendada e Extrema. Antes de aplicar, compare as alterações, seus efeitos e a necessidade de reiniciar. É possível desfazer uma predefinição mesmo após reiniciar. O laboratório e a predefinição Extrema deixam de fixar o clock da GPU e de aumentar o limite de potência. Na inicialização, o Pavise pode restaurar ajustes descontinuados usando os registros anteriores e mostrar o resultado."
                },
                new[]
                {
                    "显卡伪装遇到驱动无法重启时，会尝试列出占用显卡的程序或 Hyper-V 虚拟机，关闭后可直接重试。概况页读取 GPU 占用率短暂失败后会自动重试。",
                    "If a GPU name change requires a driver restart and Windows blocks it, Pavise looks for apps or Hyper-V virtual machines using the GPU. Close them and retry. The Overview page also retries temporary GPU usage read failures.",
                    "Se o Windows impedir a reinicialização do driver ao alterar o nome da GPU, o Pavise procura aplicativos ou máquinas virtuais do Hyper-V que estejam usando a GPU. Feche-os e tente novamente. A Visão geral também repete a leitura do uso da GPU após falhas temporárias."
                },
                new[]
                {
                    "对局电源计划沿用原计划的 USB、PCIe、硬盘和无线网卡节能设置，减少部分扩展坞上 2.4 GHz 无线鼠标受到的干扰。手动清理内存时，改按实际游戏会话判断是否正在对局。",
                    "The game power plan keeps your USB, PCIe, disk and Wi-Fi power settings to reduce interference with 2.4 GHz mice on some docks. Manual memory cleanup now checks for an active game session.",
                    "O plano de energia de jogos mantém os ajustes de USB, PCIe, disco e Wi-Fi do plano original para reduzir a interferência em mouses de 2,4 GHz em algumas estações de acoplamento. A limpeza manual de memória agora verifica se há uma sessão de jogo ativa."
                },
                new[]
                {
                    "体检页新增评分和结果摘要，显示已核验项与需关注的问题，并支持刷新修复结果。",
                    "The checkup page adds a score and results summary, with verified checks and issues that need attention. Results can be refreshed after applying a fix.",
                    "A página de verificação agora mostra uma pontuação e um resumo, com os itens verificados e os problemas que exigem atenção. É possível atualizar os resultados após aplicar uma correção."
                },
                new[]
                {
                    "核显补帧优先呈现游戏原帧。捕获帧率接近屏幕刷新率时，自动隐藏覆盖层并暂停补帧。帧率回落且显示有余量时自动恢复。",
                    "Integrated GPU frame generation prioritizes original frames. When the capture rate approaches the display refresh rate, Pavise hides the overlay and pauses frame generation. Frame generation resumes once the frame rate drops enough to leave room for extra frames.",
                    "A geração de quadros pela GPU integrada prioriza os quadros originais. Quando a taxa de captura se aproxima da taxa de atualização da tela, o Pavise oculta a sobreposição e pausa a geração de quadros. A geração volta quando a taxa de quadros cai o suficiente para exibir quadros extras."
                },
                new[]
                {
                    "游戏库和进程规则页调整了布局。游戏识别增加进程索引，复用已核验的进程身份，减少重复检查。",
                    "The Game Library and Process Rules pages have updated layouts. Game detection now uses an index to reuse verified process identities and reduce repeated checks.",
                    "As páginas Biblioteca de Jogos e Regras de Processos têm novos layouts. A detecção de jogos agora usa um índice para reutilizar identidades de processos já verificadas e reduzir verificações repetidas."
                },
            };
            int[] languages = { Lang.Chinese, Lang.English, Lang.Portuguese };
            ReleaseNote current = ReleaseNotes.Current;
            Check(current.Count == expectedItems.Length, "The release-note count differs across languages");
            for (int language = 0; language < languages.Length; language++)
                using (Lang.Override(languages[language]))
                {
                    string languageCode = Lang.CodeOf(languages[language]);
                    Check(!Regex.IsMatch(current.FormatBody(), "四角州行[动動]|彩蛋|Four Corners|Quatro Cantos|Easter egg|Surpresa", RegexOptions.IgnoreCase),
                        "The update notes disclose the Easter egg in " + languageCode);
                    Check(current.Introduction == expectedIntroduction[language],
                        "Unexpected release-note introduction for " + languageCode);
                    for (int item = 0; item < expectedItems.Length; item++)
                        Check(current.Item(item) == expectedItems[item][language],
                            "Unexpected release note " + (item + 1) + " for " + languageCode);
                }
        }
    }
}
