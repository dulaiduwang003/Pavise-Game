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
            Check(Regex.Matches(features, @"\[env\.enhance\.[^\]]+\]").Count == 11
                && !features.Contains("[EnvPerformanceBundleV1]") && !features.Contains("[EnvNtfsLastAccessV1]"),
                "The Portuguese catalog must show the eleven System enhancements switches");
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
                    "后台治理把普通后台锁在 3 个逻辑核上并限制磁盘读写，对局中新启动的后台程序约 2 秒就被压住，后台重时帧率和 1% Low 都更高，键鼠钩子不受影响；下架「重点压制」和 ACE 压制，反作弊统一只保护。",
                    "Background governance now confines ordinary background programs to 3 logical CPUs and limits their disk I/O, suppresses background programs started during a game in about 2 seconds, and raises frame rate and 1% low under heavy background load without affecting keyboard and mouse hooks; focused suppression and ACE suppression have been retired, and anti-cheats are always protected only.",
                    "O controle de segundo plano agora limita os programas comuns em segundo plano a 3 processadores lógicos e restringe a E/S de disco. Programas iniciados durante uma partida são suprimidos em cerca de 2 segundos. Sob carga pesada em segundo plano, a taxa de quadros e o 1% low aumentam sem afetar os hooks de teclado e mouse. O Controle reforçado e a supressão do ACE foram descontinuados. Todos os anti-cheats passam a receber apenas proteção."
                },
                new[]
                {
                    "新增「提优范围」，在深度调优里逐游戏选择只提优关键线程或整个游戏（默认）；线程提优开局 3 秒就开始识别，稳定后还会找出主逻辑线程一并提优；游戏 CPU 实时优先级档位已去掉，最高为高优先级。",
                    "New Boost scope, chosen per game in Advanced tuning: boost only the key threads or the whole game (default); thread boosting starts identifying threads 3 seconds into a game and, once stable, also boosts the main logic thread; the real-time game CPU priority option has been removed, and the highest is now high priority.",
                    "Adicionado o Alcance do aumento de prioridade. No Ajuste avançado, escolha por jogo se deseja priorizar apenas as threads principais ou o jogo inteiro (padrão). A identificação das threads começa 3 segundos após o início da partida. Quando a identificação se estabiliza, a thread principal de lógica também é priorizada. A opção de prioridade de CPU em tempo real do jogo foi removida. A prioridade máxima agora é Alta."
                },
                new[]
                {
                    "渲染亲和性提供自动双核和手动两种模式，手动选核打开时会预选推荐的核心；修复 Intel 12 到 14 代、Ultra 等大小核处理器上电源计划把后台程序挤到性能核的问题。",
                    "Render affinity offers automatic dual-core and manual modes, and manual selection preselects the recommended core; fixed the power plan on Intel hybrid processors (12th to 14th gen, Core Ultra) pushing background programs onto the performance cores.",
                    "A afinidade de renderização oferece os modos Núcleo duplo automático e Manual. A seleção manual já vem com o núcleo recomendado selecionado. Corrigido um problema no plano de energia que direcionava programas em segundo plano aos núcleos de desempenho em processadores híbridos Intel (12ª a 14ª geração e Core Ultra)."
                },
                new[]
                {
                    "新增逐游戏显示设置，对局时自动切换刷新率、分辨率和 HDR，退局或异常退出后还原；游戏配置可以导出导入；AI 可以通过 MCP 创建设置检查点并回滚；概况显示温度和功耗。",
                    "New per-game display settings switch refresh rate, resolution and HDR during a game and restore them after the game or an unexpected exit; game configurations can be exported and imported; AI tools can create setting checkpoints and roll back over MCP; the overview shows temperature and power.",
                    "As novas configurações de tela por jogo alternam a taxa de atualização, a resolução e o HDR durante uma partida e restauram os valores anteriores quando a partida termina ou o jogo é encerrado inesperadamente. As configurações dos jogos podem ser exportadas e importadas. Ferramentas de IA podem criar pontos de restauração das configurações e voltar a eles via MCP. A Visão geral mostra a temperatura e a potência."
                },
                new[]
                {
                    "新增繁体中文界面；新增「窗口化游戏优化」开关；CPU 空闲策略新增「禁止空闲」档，只适合锁定全核频率的超频平台。",
                    "Added Traditional Chinese; added the Windows optimizations for windowed games switch; the CPU idle strategy adds Disable idle, intended only for overclocked platforms with a fixed all-core clock.",
                    "Adicionado o idioma chinês tradicional e a opção Otimizações para jogos em janela do Windows. A estratégia de ociosidade da CPU ganhou a opção Desativar ociosidade, indicada apenas para plataformas com overclock e frequência fixa em todos os núcleos."
                },
                new[]
                {
                    "修复待机内存清理按错误的数值判断阈值、系统增强开了快速启动后一直显示「待重启」、Pavise 中途被关闭后电源计划不再接管；游戏库每个游戏只留一张卡片，并能识别 Xbox 自定义库目录和 EA app 安装的游戏；MCP 服务加固；启动时还原已下架功能留下的系统改动。",
                    "Fixed standby memory cleanup judging its threshold from the wrong value, system enhancements staying \"restart pending\" with Fast Startup on, and the power plan no longer taking over after Pavise was closed partway; the library keeps one card per game and finds games in custom Xbox library folders and from the EA app; the MCP service is hardened; on startup Pavise restores system changes left by retired features.",
                    "Corrigidos três problemas. A limpeza de memória em espera usava o valor errado para verificar o limite. As melhorias do sistema continuavam exibindo \"reinicialização pendente\" com a Inicialização Rápida ativada. O plano de energia deixava de assumir o controle quando o Pavise era fechado durante a aplicação. A biblioteca mantém um cartão por jogo e identifica jogos em pastas personalizadas da biblioteca do Xbox e jogos instalados pelo EA app. A segurança do serviço MCP foi reforçada. Ao iniciar, o Pavise desfaz as alterações no sistema deixadas por recursos descontinuados."
                },
                new[]
                {
                    "内置保护补充国内外常用输入法和同方模具笔记本控制中心，避免被后台压制。",
                    "Built-in protection now covers common input methods and the Tongfang laptop control center so they are not suppressed.",
                    "A proteção integrada agora inclui métodos de entrada comuns e a central de controle de notebooks Tongfang, para que não sejam suprimidos."
                },
            };
            int[] languages = { Lang.Chinese, Lang.English, Lang.Portuguese };
            ReleaseNote current = ReleaseNotes.Current;
            Check(current.Count == expectedItems.Length, "The current release must show seven notes");
            for (int language = 0; language < languages.Length; language++)
                using (Lang.Override(languages[language]))
                {
                    string languageCode = Lang.CodeOf(languages[language]);
                    Check(current.Introduction == expectedIntroduction[language],
                        "Unexpected release-note introduction for " + languageCode);
                    for (int item = 0; item < expectedItems.Length; item++)
                        Check(current.Item(item) == expectedItems[item][language],
                            "Unexpected release note " + (item + 1) + " for " + languageCode);
                }
        }
    }
}
