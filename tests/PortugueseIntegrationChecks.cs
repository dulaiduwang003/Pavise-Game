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
            Check(affinity.Contains("O modo Manual") && affinity.Contains("O Núcleo duplo automático foi removido") && !affinity.Contains("Automático"),
                "Portuguese affinity catalog must list only the Manual mode and state that Auto dual core was removed");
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
                "唯一官网 https://pavise.club/",
                "Only official website  https://pavise.club/",
                "Único site oficial  https://pavise.club/"
            };
            string[][] expectedItems =
            {
                new[]
                {
                    "新增    依赖链加速、键鼠响应保护",
                    "New    Dependency boosting and mouse and keyboard input protection",
                    "Novidades    Aceleração de dependências e proteção de entrada de mouse e teclado"
                },
                new[]
                {
                    "新增    设备中断手动分配",
                    "New    Manual device interrupt assignment",
                    "Novidades    Atribuição manual de interrupções de dispositivos"
                },
                new[]
                {
                    "新增    显卡超频、风扇曲线、超频配置与保护",
                    "New    GPU overclocking, fan curves, profiles and safeguards",
                    "Novidades    Overclock da GPU, curvas das ventoinhas, perfis e proteção"
                },
                new[]
                {
                    "新增    体检评分与结果摘要",
                    "New    Checkup score and summary",
                    "Novidades    Pontuação e resumo da verificação"
                },
                new[]
                {
                    "新增    按游戏设置 ACE 压制",
                    "New    Per-game ACE suppression",
                    "Novidades    Supressão do ACE por jogo"
                },
                new[]
                {
                    "回归    计时器恒定节拍",
                    "Back    Constant timer tick",
                    "De volta    Tick constante do temporizador"
                },
                new[]
                {
                    "回归    一键配置、推荐与极限预设",
                    "Back    One-click setup with Recommended and Extreme presets",
                    "De volta    Configuração com um clique e predefinições Recomendada e Extrema"
                },
                new[]
                {
                    "优化    游戏线程提优、渲染线程亲和性、后台调度",
                    "Improved    Game thread boost, render thread affinity and background scheduling",
                    "Melhorias    Prioridade de threads do jogo, afinidade de renderização e agendamento em segundo plano"
                },
                new[]
                {
                    "优化    设备中断分配与恢复",
                    "Improved    Interrupt assignment and restore",
                    "Melhorias    Atribuição e restauração de interrupções"
                },
                new[]
                {
                    "优化    显卡伪装、GPU 占用率监测、核显补帧",
                    "Improved    GPU name changes, GPU usage monitoring and iGPU frame generation",
                    "Melhorias    Nome da GPU, monitoramento de uso e geração de quadros pela iGPU"
                },
                new[]
                {
                    "优化    对局电源计划、手动清理内存、NVIDIA 最高性能优先",
                    "Improved    Game power plan, manual memory cleanup and NVIDIA Prefer maximum performance",
                    "Melhorias    Plano de energia do jogo, limpeza manual de memória e desempenho máximo da NVIDIA"
                },
                new[]
                {
                    "优化    游戏库、进程规则、游戏识别",
                    "Improved    Game Library, Process Rules and game detection",
                    "Melhorias    Biblioteca de Jogos, Regras de Processos e detecção de jogos"
                },
                new[]
                {
                    "移除    渲染线程自动双核、后台 CPU 硬限额",
                    "Removed    Auto dual core for rendering and the background CPU cap",
                    "Removidos    Núcleo duplo automático e limite de CPU em segundo plano"
                },
                new[]
                {
                    "移除    实验室显卡锁频、功耗墙拉满、NVIDIA 着色器缓存无上限",
                    "Removed    Lab GPU clock lock, maximum power limit and unlimited NVIDIA shader cache",
                    "Removidos    Trava de clock da GPU no laboratório, limite de potência no máximo e cache de shaders ilimitado da NVIDIA"
                },
                new[]
                {
                    "移除    EPP 功耗让路、网卡低延迟模式、NVIDIA 低延迟，升级后自动还原其改动；手动着色器缓存清理一并移除",
                    "Removed    EPP power yield, low-latency network adapter mode and NVIDIA low latency; their changes are restored after upgrading; manual shader cache cleanup is also removed",
                    "Removidos    Cessão de energia por EPP, modo de baixa latência da placa de rede e baixa latência NVIDIA; as alterações são restauradas após a atualização; a limpeza manual do cache de shaders também foi removida"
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
