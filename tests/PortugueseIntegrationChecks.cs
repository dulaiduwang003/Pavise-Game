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
            string[] currentNotes = { "启动时按恢复记录还原已下架功能留下的系统改动（前台时间片、NTFS 最后访问时间、视觉效果、8.3 短文件名、Defender 扫描排除、NVIDIA 后台限帧）；记录已丢失的前台时间片和最后访问时间，如果仍是 Pavise 写过的值，就改回 Windows 默认。", "On startup Pavise restores system changes left by retired features (foreground quantum, NTFS last-access updates, visual effects, 8.3 short names, Defender scan exclusions, NVIDIA background frame cap) from their recovery records; where the records are gone and foreground quantum or last-access updates still hold a value Pavise wrote, they are set back to the Windows default.", "Ao iniciar, o Pavise restaura pelos registros de recuperação as alterações do sistema deixadas por recursos descontinuados (quantum de primeiro plano, atualização do último acesso NTFS, efeitos visuais, nomes curtos 8.3, exclusões de verificação do Defender, limite de quadros em segundo plano da NVIDIA); quando os registros se perderam e o quantum de primeiro plano ou o último acesso ainda têm um valor escrito pelo Pavise, eles voltam ao padrão do Windows." };
            const int expectedNoteCount = 5;
            int[] noteLanguages = { Lang.Chinese, Lang.English, Lang.Portuguese };
            string[] newEnglishNotes;
            using (Lang.Override(Lang.English))
                newEnglishNotes = Enumerable.Range(0, expectedNoteCount).Select(ReleaseNotes.Current.Item).ToArray();
            for (int i = 0; i < noteLanguages.Length; i++)
                using (Lang.Override(noteLanguages[i]))
                {
                    ReleaseNote current = ReleaseNotes.Current;
                    Check(current.Count == expectedNoteCount, "The current release must show the expected notes");
                    Check(Enumerable.Range(0, current.Count).Any(item => current.Item(item) == currentNotes[i]), "The retired feature restore note is missing a translation");
                    if (noteLanguages[i] == Lang.Portuguese)
                        for (int item = 0; item < newEnglishNotes.Length; item++)
                            Check(!string.IsNullOrWhiteSpace(current.Item(item)) && current.Item(item) != newEnglishNotes[item],
                                "Every 3.3.2.3 note must have a PT-BR translation: " + item);
                    for (int item = 0; noteLanguages[i] != Lang.Chinese && item < current.Count; item++)
                        Check(!current.Item(item).Any(c => c >= '一' && c <= '鿿'), "The current release note is missing a translation: " + item);
                }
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
    }
}
