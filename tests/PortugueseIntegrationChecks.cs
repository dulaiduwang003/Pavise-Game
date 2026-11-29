using System;
using System.Linq;
using System.Text.RegularExpressions;
namespace PaviseApp {
    internal static class PortugueseIntegrationChecks {
        private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
        private static void CheckAntiCheatCopy(int language, string summary, string aceScope, string protectedServices,
            string cadence, string releaseNote)
        {
            using (Lang.Override(language))
            {
                Check(Lang.T("lib.ace.off").Contains(summary) && Lang.T("lib.ace.on").Contains("ACE"),
                    "Deep tuning summaries must describe ACE");
                foreach (string key in new[] { "lib.ace.tip", "lib.ace.confirm" })
                {
                    string copy = Lang.T(key);
                    Check(copy.Contains(aceScope) && copy.Contains(protectedServices) && copy.Contains("Job") && !copy.Contains(cadence),
                        "Anti-cheat option must describe ACE-only suppression and protection-only services: " + key);
                }
                ReleaseNote note = ReleaseNotes.Current;
                Check(Enumerable.Range(0, note.Count).Select(note.Item).Count(line => line == releaseNote) == 1,
                    "Current release notes must include the localized anti-cheat scope exactly once");
            }
        }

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
            Check(affinity.Contains("Um núcleo de renderização") && affinity.Contains("Manual") && !affinity.Contains("Automático"),
                "Portuguese affinity catalog must list the supported modes");
            Check(affinity.Contains("sessão reservada de rastreamento completo do sistema")
                && affinity.Contains("Se todas as vagas estiverem ocupadas, a captura recomeça quando a reserva for recuperada"),
                "Portuguese affinity catalog must describe reserved full sampling and retry after reservation recovery");
            string threadBoost = features.Split('\n').Single(line => line.Contains("[" + ThreadBoostSelection.Key + "]"));
            Check(threadBoost.Contains("reserva uma sessão de rastreamento do sistema ao iniciar")
                && threadBoost.Contains("coleta leve em primeiro plano"),
                "Portuguese thread boost catalog must describe reserved lightweight foreground sampling");
            ReleaseNote affinityRelease = ReleaseNotes.Current;
            string[] renderSamplingNotes =
            {
                "渲染单核和手动渲染亲和性改用完整采样识别渲染线程，系统采样名额被占用时直接提示，名额恢复后自动补做。",
                "Single render core and manual render affinity identify the render thread with full capture again. When system capture slots are taken, the feature reports it and retries once a slot frees up.",
                "Os modos Um núcleo de renderização e Manual voltam a identificar a thread de renderização com captura completa. Quando todas as vagas de captura do sistema estão ocupadas, o Pavise avisa e tenta novamente assim que uma vaga é liberada."
            };
            string[] threadBoostSamplingNotes =
            {
                "游戏线程提优直接轻量采集画面提交事件。采样中断后，游戏返回前台并稳定 5 秒才重试。",
                "Game thread boost uses lightweight frame-presentation sampling. After an interruption it retries once the game has been back in the foreground for 5 seconds.",
                "O aumento de prioridade das threads do jogo usa coleta leve de apresentações de quadros. Após uma interrupção, a coleta é retomada quando o jogo volta ao primeiro plano e permanece nele por 5 segundos."
            };
            int[] noteLanguages = { Lang.Chinese, Lang.English, Lang.Portuguese };
            for (int i = 0; i < noteLanguages.Length; i++)
            {
                using (Lang.Override(noteLanguages[i]))
                {
                    var notes = Enumerable.Range(0, affinityRelease.Count).Select(affinityRelease.Item).ToArray();
                    Check(notes.Count(line => line == renderSamplingNotes[i]) == 1, "The render sampling release note must appear once per language");
                    Check(notes.Count(line => line == threadBoostSamplingNotes[i]) == 1, "The lightweight thread boost release note must appear once per language");
                }
            }
            string feature = features.Split('\n').Single(line => line.Contains("[" + AntiCheatSuppressionPolicy.Key + "]"));
            Check(feature.Contains("somente aos processos ACE") && feature.Contains("EasyAntiCheat, BattlEye")
                && feature.Contains("recebem apenas proteção") && !feature.Contains("a cada segundo")
                && !feature.Contains("bloqueia aumentos temporários de prioridade"),
                "Feature catalog must describe ACE-only suppression and protection for EasyAntiCheat and BattlEye");
            Check(Lang.T("ac.pergame") == "Supressão por jogo na Biblioteca · Ajuste avançado",
                "Whitelist anti-cheat scope must use PT-BR");
            CheckAntiCheatCopy(Lang.Portuguese, "somente ACE", "somente aos processos ACE instalados",
                "EasyAntiCheat, BattlEye, Vanguard e componentes incluídos na pasta do jogo recebem apenas proteção", "a cada segundo",
                "A supressão do ACE volta a alocar o ACE em dois núcleos físicos.");
            CheckAntiCheatCopy(Lang.English, "ACE only", "only to ACE processes installed",
                "EasyAntiCheat, BattlEye, Vanguard and game-bundled components receive protection only", "every second",
                "ACE suppression again places ACE on two physical cores.");
            CheckAntiCheatCopy(Lang.Chinese, "仅适用于 ACE", "只在本游戏对局中压制装在正式位置的 ACE 进程",
                "EasyAntiCheat、BattlEye、Vanguard 和游戏目录自带的组件仅保护", "每秒核验",
                "ACE 反作弊压制恢复为按物理核分配两个核心。");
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
    }
}
