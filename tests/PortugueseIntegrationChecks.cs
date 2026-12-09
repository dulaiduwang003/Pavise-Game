using System;
using System.Linq;
using System.Text.RegularExpressions;
namespace PaviseApp {
    internal static class PortugueseIntegrationChecks {
        private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
        private static void CheckAntiCheatCopy(int language, string summary, string aceScope, string protectedServices,
            string cadence)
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
            Check(affinity.Contains("Núcleo duplo automático") && affinity.Contains("Manual") && !affinity.Contains("Automático"),
                "Portuguese affinity catalog must list the supported modes");
            Check(affinity.Contains("sessão reservada de rastreamento completo do sistema")
                && affinity.Contains("Se todas as vagas estiverem ocupadas, a captura recomeça quando a reserva for recuperada"),
                "Portuguese affinity catalog must describe reserved full sampling and retry after reservation recovery");
            string threadBoost = features.Split('\n').Single(line => line.Contains("[" + ThreadBoostSelection.Key + "]"));
            Check(threadBoost.Contains("reserva uma sessão de rastreamento do sistema ao iniciar")
                && threadBoost.Contains("coleta leve em primeiro plano"),
                "Portuguese thread boost catalog must describe reserved lightweight foreground sampling");
            string[] currentNotes = { "AI 可以通过 MCP 自己跑台架验证调优效果，还能帮你检查外设驱动有没有被压制、游戏库和白名单有没有设错。", "AI tools can run the bench over MCP to verify their tuning, and can check whether peripheral drivers are being governed or the library and whitelist are set up wrong.", "Ferramentas de IA podem rodar a bancada pelo MCP para confirmar o ajuste e verificar se drivers de periféricos estão sendo controlados ou se a biblioteca e a lista de permissões estão configuradas errado." };
            int[] noteLanguages = { Lang.Chinese, Lang.English, Lang.Portuguese };
            string[] newEnglishNotes;
            using (Lang.Override(Lang.English))
                newEnglishNotes = Enumerable.Range(0, 7).Select(ReleaseNotes.Current.Item).ToArray();
            for (int i = 0; i < noteLanguages.Length; i++)
                using (Lang.Override(noteLanguages[i]))
                {
                    ReleaseNote current = ReleaseNotes.Current;
                    Check(current.Count == 7, "The current release must show all seven notes");
                    Check(Enumerable.Range(0, current.Count).Any(item => current.Item(item) == currentNotes[i]), "The bench MCP note is missing a translation");
                    if (noteLanguages[i] == Lang.Portuguese)
                        for (int item = 0; item < newEnglishNotes.Length; item++)
                            Check(!string.IsNullOrWhiteSpace(current.Item(item)) && current.Item(item) != newEnglishNotes[item],
                                "Every 3.3.2.2 note must have a PT-BR translation: " + item);
                    for (int item = 0; noteLanguages[i] != Lang.Chinese && item < current.Count; item++)
                        Check(!current.Item(item).Any(c => c >= '一' && c <= '鿿'), "The current release note is missing a translation: " + item);
                }
            string feature = features.Split('\n').Single(line => line.Contains("[" + AntiCheatSuppressionPolicy.Key + "]"));
            Check(feature.Contains("somente aos processos ACE") && feature.Contains("EasyAntiCheat, BattlEye")
                && feature.Contains("recebem apenas proteção") && !feature.Contains("a cada segundo")
                && !feature.Contains("bloqueia aumentos temporários de prioridade"),
                "Feature catalog must describe ACE-only suppression and protection for EasyAntiCheat and BattlEye");
            Check(Lang.T("ac.pergame") == "Supressão por jogo na Biblioteca · Ajuste avançado",
                "Whitelist anti-cheat scope must use PT-BR");
            CheckAntiCheatCopy(Lang.Portuguese, "somente ACE", "somente aos processos ACE instalados",
                "EasyAntiCheat, BattlEye, Vanguard e componentes incluídos na pasta do jogo recebem apenas proteção", "a cada segundo");
            CheckAntiCheatCopy(Lang.English, "ACE only", "only to ACE processes installed",
                "EasyAntiCheat, BattlEye, Vanguard and game-bundled components receive protection only", "every second");
            CheckAntiCheatCopy(Lang.Chinese, "仅适用于 ACE", "只在本游戏对局中压制装在正式位置的 ACE 进程",
                "EasyAntiCheat、BattlEye、Vanguard 和游戏目录自带的组件仅保护", "每秒核验");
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
