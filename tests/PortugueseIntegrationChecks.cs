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
                    "新增    对局中压制 Windows 更新、扫描等系统维护任务",
                    "New    Windows Update, scans and other maintenance tasks are held back during matches",
                    "Novidades    Windows Update, verificações e outras tarefas de manutenção são contidas durante as partidas"
                },
                new[]
                {
                    "新增    NVIDIA OpenGL 游戏驱动线程优化，下次启动游戏生效",
                    "New    NVIDIA driver threaded optimization for OpenGL games, effective from the next launch",
                    "Novidades    Otimização de threads do driver NVIDIA para jogos OpenGL, válida a partir da próxima inicialização"
                },
                new[]
                {
                    "新增    入局切换美式键盘，退局恢复原输入法",
                    "New    US keyboard during matches; the previous input method returns afterwards",
                    "Novidades    Teclado americano durante as partidas; o método de entrada anterior volta ao final"
                },
                new[]
                {
                    "新增    体检提示显示器接在主板接口、内存未开 XMP",
                    "New    Checkup reports a monitor plugged into the motherboard and memory running without XMP",
                    "Novidades    A verificação avisa sobre monitor ligado à placa-mãe e memória sem XMP"
                },
                new[]
                {
                    "新增    设备中断手动选核支持更多 PCI 设备，并显示只读原因",
                    "New    Manual interrupt core selection supports more PCI devices and shows why a device is read-only",
                    "Novidades    A escolha manual de núcleos para interrupções aceita mais dispositivos PCI e mostra por que um deles é somente leitura"
                },
                new[]
                {
                    "回归    着色器缓存清理，每次清理前确认",
                    "Back    Shader cache cleanup, with a confirmation each time",
                    "De volta    Limpeza do cache de shaders, com confirmação a cada vez"
                },
                new[]
                {
                    "优化    6 核 12 线程及以下的无小核 CPU，默认不再把后台挤到 3 个线程，减少对游戏的拖累",
                    "Improved    CPUs without E-cores and with up to 12 threads no longer squeeze background apps onto 3 threads by default, which could slow games down",
                    "Melhorias    CPUs sem núcleos E e com até 12 threads não concentram mais os apps em segundo plano em 3 threads por padrão, o que podia deixar os jogos mais lentos"
                },
                new[]
                {
                    "优化    升级后统一关闭各游戏的 NVIDIA 最高性能优先并还原驱动设置，需要时在游戏库里逐个打开",
                    "Improved    NVIDIA Prefer maximum performance is turned off for all games once after upgrading and driver settings are restored; turn it on per game in the library",
                    "Melhorias    Após a atualização, o desempenho máximo NVIDIA é desativado uma vez em todos os jogos e o driver é restaurado; ative por jogo na biblioteca se precisar"
                },
                new[]
                {
                    "优化    核显补帧更换算法，快速移动的画面更清楚",
                    "Improved    New iGPU frame generation algorithm with clearer fast motion",
                    "Melhorias    Novo algoritmo de geração de quadros pela iGPU, com movimentos rápidos mais nítidos"
                },
                new[]
                {
                    "优化    核显补帧提示：禁止用于竞技游戏，个别带反作弊的游戏可能因此封禁账号",
                    "Improved    iGPU frame generation notice: not for competitive games; some games with anti-cheat may ban accounts for it",
                    "Melhorias    Aviso da geração de quadros pela iGPU: não use em jogos competitivos; alguns jogos com antitrapaça podem banir a conta"
                },
                new[]
                {
                    "优化    一键预设两档都开启全部系统增强，失败的可以重试",
                    "Improved    Both one-click presets turn on every system enhancement, and failed ones can be retried",
                    "Melhorias    As duas predefinições rápidas ativam todos os aprimoramentos do sistema, e os que falharem podem ser repetidos"
                },
                new[]
                {
                    "优化    手动绑定渲染线程时，优先于游戏自己设置的核心",
                    "Improved    A manually pinned render thread overrides the cores set by the game",
                    "Melhorias    A fixação manual da thread de renderização tem prioridade sobre os núcleos definidos pelo jogo"
                },
                new[]
                {
                    "优化    后台压制放行更多手柄映射软件和 Xbox 派对语音",
                    "Improved    Background suppression exempts more controller mapping tools and Xbox party chat",
                    "Melhorias    A contenção em segundo plano isenta mais programas de mapeamento de controle e o chat de grupo do Xbox"
                },
                new[]
                {
                    "修复    8 核 CPU 后台绑核不生效",
                    "Fixed    Background core pinning not working on 8-core CPUs",
                    "Correções    Fixação de núcleos em segundo plano que não funcionava em CPUs de 8 núcleos"
                },
                new[]
                {
                    "修复    用户文件夹移到其他盘或用户名特殊时，开机自启等功能失败",
                    "Fixed    Autostart and other features failing with a relocated user folder or an unusual user name",
                    "Correções    Início automático e outros recursos que falhavam com a pasta do usuário em outro disco ou nome de usuário incomum"
                },
                new[]
                {
                    "修复    显卡电源设置读取失败时，对局电源计划无法应用",
                    "Fixed    Game power plan not applied when graphics power settings could not be read",
                    "Correções    Plano de energia do jogo não aplicado quando as configurações de energia da GPU não podiam ser lidas"
                },
                new[]
                {
                    "修复    显卡超频恢复一直未完成，导致无法再次超频",
                    "Fixed    GPU overclock restore never finishing, which blocked overclocking again",
                    "Correções    Restauração do overclock da GPU que nunca terminava e impedia um novo overclock"
                },
                new[]
                {
                    "修复    自启副本被删除后，开机自启失效",
                    "Fixed    Autostart no longer working after its startup copy was deleted",
                    "Correções    Início automático que parava de funcionar depois que sua cópia de inicialização era excluída"
                },
                new[]
                {
                    "修复    显卡曲线压平后重启变形，更新后需重新压平并应用一次",
                    "Fixed    Flattened GPU curve changing shape after a restart; flatten and apply it once more after updating",
                    "Correções    Curva da GPU nivelada que mudava de forma após reiniciar; nivele e aplique mais uma vez após atualizar"
                },
                new[]
                {
                    "修复    系统增强重启后仍显示待重启",
                    "Fixed    System enhancements still showing a pending restart after restarting",
                    "Correções    Aprimoramentos do sistema que ainda mostravam reinício pendente após reiniciar"
                },
                new[]
                {
                    "移除    按游戏的 ACE 压制、关闭 CFG 和关闭硬件影子栈 (CET)，升级后自动还原其改动",
                    "Removed    Per-game ACE suppression, CFG disabling and CET Shadow Stack disabling; their changes are restored after upgrading",
                    "Removidos    Supressão do ACE e desativação do CFG e da pilha de sombra (CET) por jogo; as alterações são restauradas após a atualização"
                },
                new[]
                {
                    "移除    后备提优，游戏不允许修改线程优先级时不再处理",
                    "Removed    Fallback thread boost; games that refuse thread priority changes are left alone",
                    "Removidos    Impulso alternativo de threads; jogos que recusam mudanças de prioridade não são mais alterados"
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
