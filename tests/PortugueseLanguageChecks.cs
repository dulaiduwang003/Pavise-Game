using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Linq;
namespace PaviseApp {
    internal static class Settings {
        private static readonly Dictionary<string,string> Values = new Dictionary<string,string>();
        public static string LoadStr(string key, string fallback) { string value; return Values.TryGetValue(key, out value) ? value : fallback; }
        public static bool SaveStr(string key, string value) { Values[key] = value; return true; }
    }
    internal static class PortugueseLanguageChecks {
        private static int checks;
        private static void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
        private static bool Formats(string template) {
            object[] args = new object[100];
            for (int i = 0; i < args.Length; i++) args[i] = 1;
            try { string.Format(template, args); return true; }
            catch (FormatException) { return false; }
        }
        public static int Main() {
            try { Run(); return 0; }
            catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
        }
        private static void Run() {
            Check(Lang.IsRegistered(Lang.Portuguese), "PT-BR must be registered as a language");
            Check(Lang.IndexOf("pt-BR") == Lang.Portuguese, "PT-BR must resolve to its registered index");
            Check(!Lang.IsRegistered(2), "The retired Japanese index must remain unavailable");
            Settings.SaveStr("Lang", "ja");
            Lang.Init();
            Check(Lang.Cur == Lang.Chinese, "The retired language setting must fall back to Chinese");
            Lang.Set(Lang.Portuguese);
            Check(Lang.Cur == Lang.Portuguese, "PT-BR must be selectable");
            Check(Settings.LoadStr("Lang", "") == "pt-BR", "PT-BR setting must persist");
            Lang.Cur = Lang.Chinese; Lang.Init();
            Check(Lang.Cur == Lang.Portuguese, "PT-BR must be restored on startup");
            Check(Lang.T("set.lang") == "Idioma", "Language label must be in Portuguese");
            Check(Lang.T("mode.pick.competitive").Contains("mantém o controle ao sair da janela do jogo"),
                "Competitive mode must describe retained background governance in Portuguese");
            string governance = Lang.T("background.governance.detail");
            Check(governance.Contains("O modo Inteligente libera o controle ao mudar de janela; o Competitivo o mantém")
                && governance.Contains("mesmos 3 núcleos lógicos") && governance.Contains("limitado a 10 MiB/s")
                && governance.Contains("não são afetados") && governance.Contains("é liberado na hora")
                && !governance.Contains("congel"),
                "Background governance must describe the core limit, protected programs and scene switch-out in Portuguese without freezing");
            Check(Lang.T("background.governance.off") == "Desativado" && Lang.T("background.governance.on") == "Ativado"
                && Lang.T("background.governance.status.off") == "O controle em segundo plano está desativado"
                && Lang.T("background.governance.status.on") == "O controle em segundo plano está ativado",
                "The governance switch and its status must be translated in Portuguese");
            Check(Lang.T("lib.family.suppress") == "Suprimir processos da família"
                && Lang.T("lib.family.compact") == Lang.T("lib.family.suppress"), "The LoL-only option must use the same Portuguese label in both layouts");
            string affinity = Lang.T("gm.scheduling.detail");
            // 说明只介绍手动 不提自动双核 开启时提示先选 CPU
            Check(affinity.Contains("O modo Manual fixa") && !affinity.Contains("Núcleo duplo automático") && !affinity.Contains("Automático")
                && !Lang.T("lib.threads.enable.choose").Contains("Núcleo duplo automático")
                && Lang.T("lib.threads.enable.choose").Contains("Ajustar") && Lang.T("lib.threads.enable.choose") != "lib.threads.enable.choose"
                && Lang.T("lib.threads.enable.default") == "lib.threads.enable.default"
                && Lang.T("lib.portable.auto") == "lib.portable.auto",
                "Render affinity must present only the Manual mode in Portuguese, not mention the removed Auto dual core and ask to choose CPUs first");
            Check(Lang.DiagnosticLanguage == Lang.Chinese, "PT-BR diagnostics must select canonical Chinese");
            Check(Lang.TranslateEnglish("游戏库：已忽略 ") == "游戏库：已忽略 ", "Chinese diagnostic text must not be translated");
            Check(Lang.TranslateChinese("未命名游戏") == "Jogo sem nome", "Prompt descriptions must be translated");
            Check(Lang.TranslateChinese("开关") == "Opção de ativação", "Prompt controls must not disappear");
            Check(Lang.TranslateChinese("竞技") == "Competitivo", "Competitive mode must be correctly named");
            Check(Lang.TranslateChinese("关闭") == "Desativado", "Disabled state must be correctly named");
            Check(Lang.TranslateEnglish("Close") == "Fechar", "Direct text must be translated");
            Check(Lang.TranslateEnglish(" on") == " ativado", "Clear-core on suffix must be translated as ativado");
            Check(Lang.TranslateEnglish("Copied ✓ ") == "Copiado ✓ ", "Copied feedback must be translated with trailing space");
            Check(Lang.TranslateEnglish("Update checks are off") == "A verificação de atualizações está desativada", "Update checks status must be translated");
            Check(Lang.TranslateEnglish("Adjust boot clock and tick parameters") == "Ajustar parâmetros de clock e tick de inicialização", "Boot clock label must use clock terminology");
            Check(Lang.T("white.badge.family") == "Com subprocessos", "Child-process badge must use subprocessos instead of crianças");
            Check(Lang.T("preset.competitive") == "Competitivo", "Competitive mode preset must be named Competitivo");
            Check(Lang.T("v15.library.running") == "Em execução", "Running status must be Em execução");
            Check(Lang.TranslateEnglish("__unknown__") == "__unknown__", "Unknown direct text should fall back to English");
            Check(Lang.T("notes.title").Contains("{0}") && Lang.T("notes.title").Contains("{1}"),
                "The release-note title must retain both version and date placeholders");
            Check(Lang.T("auto.log.started", Lang.Portuguese) == Lang.T("auto.log.started", Lang.Chinese), "Chinese log invariant must remain unchanged");
            var translated = (Dictionary<string, string>)typeof(Lang).GetField("PortugueseMessages", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            foreach (string key in new[] { "log.latest.session", "log.category.diagnostics", "log.category.issues", "log.category.normal", "log.issues.hint", "log.normal.hint", "log.issues.empty", "log.normal.empty", "log.export.file", "log.export.diagnostics.title", "log.export.diagnostics.detail", "log.export.diagnostics.saved", "log.export.filter", "log.export.failed", "v20.log.sub", "v20.log.refresh", "v20.log.paused" })
            {
                string expectedTranslation;
                Check(translated.TryGetValue(key, out expectedTranslation) && Lang.Ui(key) == expectedTranslation,
                    "Log UI label missing translation: " + key);
            }
            Lang.Merge(LolLang.Table);
            var catalog = (Dictionary<string, string[]>)typeof(Lang).GetField("M", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            Check(catalog.Count(entry => entry.Key.StartsWith("env.enhance.", StringComparison.Ordinal)
                && entry.Key.EndsWith(".description", StringComparison.Ordinal)) == 12, "Each System enhancements part needs a description");
            foreach (var entry in catalog) {
                if (entry.Key.StartsWith("log.", StringComparison.Ordinal) || entry.Key.IndexOf(".log.", StringComparison.Ordinal) >= 0) continue;
                string portuguese;
                if (!translated.TryGetValue(entry.Key, out portuguese) && entry.Value.Length > Lang.Portuguese)
                    portuguese = entry.Value[Lang.Portuguese];
                Check(portuguese != null && Lang.Ui(entry.Key) == portuguese, "Missing PT-BR translation: " + entry.Key);
                if (entry.Value.Length < 2) continue;
                Check(entry.Value[1].Trim().Length == 0 || portuguese.Trim().Length > 0, "Empty PT-BR translation: " + entry.Key);
                var source = Regex.Matches(entry.Value[1], @"\{\d+(?:[, :][^{}]*)?\}");
                var target = Regex.Matches(portuguese, @"\{\d+(?:[, :][^{}]*)?\}");
                Check(source.Count == target.Count, "Placeholder count differs: " + entry.Key);
                if (Formats(entry.Value[1])) Check(Formats(portuguese), "Invalid .NET format: " + entry.Key);
                var expected = new List<string>(); var actual = new List<string>();
                foreach (Match item in source) expected.Add(item.Value);
                foreach (Match item in target) actual.Add(item.Value);
                expected.Sort(StringComparer.Ordinal); actual.Sort(StringComparer.Ordinal);
                Check(string.Join("|", expected.ToArray()) == string.Join("|", actual.ToArray()), "Placeholder differs: " + entry.Key);
            }
            var direct = (Dictionary<string, string>)typeof(Lang).GetField("PortugueseDirectMessages", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            foreach (var pair in direct) {
                Check(pair.Key.Trim().Length == 0 || pair.Value.Trim().Length > 0, "Empty direct translation: " + pair.Key);
                if (Formats(pair.Key)) Check(Formats(pair.Value), "Invalid direct .NET format: " + pair.Key);
                var original = Regex.Matches(pair.Key, @"\{\d+(?:[, :][^{}]*)?\}");
                var localized = Regex.Matches(pair.Value, @"\{\d+(?:[, :][^{}]*)?\}");
                var expected = new List<string>(); var actual = new List<string>();
                foreach (Match item in original) expected.Add(item.Value);
                foreach (Match item in localized) actual.Add(item.Value);
                expected.Sort(StringComparer.Ordinal); actual.Sort(StringComparer.Ordinal);
                Check(string.Join("|", expected.ToArray()) == string.Join("|", actual.ToArray()), "Direct text placeholder differs: " + pair.Key);
                Check(Regex.Match(pair.Key, @"^\s*").Value == Regex.Match(pair.Value, @"^\s*").Value, "Leading whitespace differs: " + pair.Key);
                Check(Regex.Match(pair.Key, @"\s*$").Value == Regex.Match(pair.Value, @"\s*$").Value, "Trailing whitespace differs: " + pair.Key);
            }
            var promptFragments = (Dictionary<string, string>)typeof(Lang).GetField("PortuguesePromptMessages", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            foreach (var pair in promptFragments) {
                Check(pair.Key.Trim().Length == 0 || !string.IsNullOrWhiteSpace(pair.Value), "Empty prompt translation: " + pair.Key);
                Check(pair.Key.Count(c => c == '\n') == pair.Value.Count(c => c == '\n'), "Prompt line breaks changed: " + pair.Key);
                Check(!pair.Value.Contains("QPX") && !pair.Value.Contains("[PAVISE"), "Unresolved translation marker: " + pair.Key);
            }
            using (Lang.Override(Lang.TraditionalChinese))
            {
                Check(Lang.TranslateChinese("显示器刷新率、后台治理与后台程序 {0,7:复制} {{线程}}")
                    == "顯示器更新率、背景治理與背景程式 {0,7:复制} {{執行緒}}", "Traditional Chinese terminology or formatting changed");
                Check(Lang.F("set.exitgrace.seconds", 8) == "8 秒", "Traditional Chinese format failed");
            }
            Lang.Set(Lang.English); Check(Settings.LoadStr("Lang", "") == "en", "English setting changed");
            Check(Lang.TranslateChinese("未命名游戏") == "未命名游戏", "Other languages must preserve source prompt strings");
            Lang.Set(Lang.Chinese); Check(Settings.LoadStr("Lang", "") == "zh", "Chinese setting changed");
            Console.WriteLine("PASS Portuguese language checks: " + checks + " checks");
        }
    }
}
