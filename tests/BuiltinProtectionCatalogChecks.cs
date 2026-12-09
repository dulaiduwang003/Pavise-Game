using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Microsoft.CSharp;

namespace PaviseApp
{
    // 内置保护登记表的判定层自检：漏接、顺序、焦点原因、运行期集合与单组判定
    internal static class BuiltinProtectionCatalogChecks
    {
        private static int checks;

        private static void Check(bool condition, string reason)
        {
            checks++;
            if (!condition) throw new InvalidOperationException(reason);
        }

        private static string FixturePath(string name)
        {
            if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name + ".exe";
            return "C:\\PaviseCatalogFixture\\" + name;
        }

        private static string SampleName(string id)
        {
            if (id == "anticheat") return AntiCheatCatalog.Groups[0].Procs[0];
            if (id == "voice") return VoiceChatCatalog.ProcessNamesForDisplay()[0];
            if (id == "streaming") return StreamingToolCatalog.ProcessNamesForDisplay()[0];
            if (id == "overlay") return "fraps.exe";
            if (id == "accelerator") return NetAcceleratorCatalog.ProcessNamesForDisplay()[0];
            if (id == "hardware") return HardwareControlCatalog.ProcessNamesForDisplay()[0];
            if (id == "peripheral") return "PaviseInputFixture " + PeripheralCatalog.NameKeywordsForDisplay()[0].ToLowerInvariant() + ".exe";
            if (id == "security") return "PaviseSecFixture.exe";
            if (id == "roster") return "PaviseRosterFixture.exe";
            if (id == "platform") return "steam.exe";
            if (id == "wegame") return "wegame.exe";
            return "PaviseWegameFixture.exe";
        }

        private static string SamplePath(string id)
        {
            if (id == "security") return "C:\\PaviseCatalogFixture\\Sec\\PaviseSecFixture.exe";
            return FixturePath(SampleName(id));
        }

        private static BuiltinProtectionGroup FindGroup(string id)
        {
            foreach (BuiltinProtectionGroup group in BuiltinProtectionCatalog.Groups)
            {
                if (group.Id == id) return group;
            }
            return null;
        }

        private static void CheckOrder()
        {
            List<string> ids = new List<string>();
            foreach (BuiltinProtectionGroup group in BuiltinProtectionCatalog.Groups) ids.Add(group.Id);
            string actual = string.Join(",", ids.ToArray());
            const string expected = "anticheat,platform,voice,streaming,overlay,peripheral,hardware,security,accelerator,roster,wegame";
            Check(actual == expected, "登记表顺序偏离原焦点优先级：" + actual);
        }

        private static void CheckCoverage()
        {
            HashSet<Type> covered = new HashSet<Type>();
            foreach (BuiltinProtectionGroup group in BuiltinProtectionCatalog.Groups)
            {
                if (group.Sources == null) continue;
                foreach (Type type in group.Sources) covered.Add(type);
            }
            List<string> missing = new List<string>();
            foreach (Type type in typeof(BuiltinProtectionCatalog).Assembly.GetTypes())
            {
                if (!type.Name.EndsWith("Catalog", StringComparison.Ordinal)) continue;
                MethodInfo[] methods = type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                bool hasDisplay = false;
                foreach (MethodInfo method in methods)
                {
                    if (method.Name.EndsWith("ForDisplay", StringComparison.Ordinal))
                    {
                        hasDisplay = true;
                        break;
                    }
                }
                if (hasDisplay && !covered.Contains(type)) missing.Add(type.FullName);
            }
            Check(missing.Count == 0, "以下目录类声明了展示接口但没有登记：" + string.Join(", ", missing.ToArray()));
            Check(covered.Contains(typeof(VoiceChatCatalog)) && covered.Contains(typeof(StreamingToolCatalog))
                && covered.Contains(typeof(NetAcceleratorCatalog)) && covered.Contains(typeof(PeripheralCatalog))
                && covered.Contains(typeof(HardwareControlCatalog)) && covered.Contains(typeof(AntiCheatCatalog)),
                "登记表丢了带展示接口的目录来源");
        }

        private static void CheckFocus()
        {
            // 期望值写死 不引用 group.FocusReason 否则改登记表不会失败
            Dictionary<string, string> expected = new Dictionary<string, string>();
            expected.Add("anticheat", "anticheat");
            expected.Add("platform", "platform");
            expected.Add("voice", "voice");
            expected.Add("streaming", "streaming");
            expected.Add("overlay", "overlay");
            expected.Add("peripheral", "peripheral");
            expected.Add("hardware", "peripheral");
            expected.Add("security", "security");
            expected.Add("accelerator", "accelerator");
            foreach (BuiltinProtectionGroup group in BuiltinProtectionCatalog.Groups)
            {
                string want;
                if (!expected.TryGetValue(group.Id, out want)) continue;
                Check(group.FocusReason == want,
                    group.Id + " 的登记原因不是 " + want + "，实际 " + (group.FocusReason == null ? "null" : group.FocusReason));
                string name = SampleName(group.Id);
                string path = SamplePath(group.Id);
                string actual = BuiltinProtectionCatalog.TryFocusReason(name, path);
                Check(actual == want, group.Id + " 的焦点原因不是 " + want + "，实际 " + actual);
            }
            Check(BuiltinProtectionCatalog.TryFocusReason("Discord.exe", FixturePath("Discord.exe")) == "voice",
                "Discord 应命中语音而不是覆盖层");
            Check(BuiltinProtectionCatalog.TryFocusReason("RTSS.exe", FixturePath("RTSS.exe")) == "overlay",
                "RTSS 应被覆盖层先命中");
            Check(BuiltinProtectionCatalog.TryFocusReason("PaviseUnknownFixture.exe", FixturePath("PaviseUnknownFixture.exe")) == null,
                "未知程序不应有焦点原因");
        }

        private static void CheckPlatformClients()
        {
            // 名单从基线 GameMode.BackgroundFocus 原样抄来 逐个验证仍然命中平台
            string[] names = new string[]
            {
                "EpicGamesLauncher", "EpicWebHelper", "EADesktop", "EABackgroundService", "EALauncher", "Origin",
                "UbisoftConnect", "UbisoftGameLauncher", "upc", "Battle.net", "Battle.net Helper", "BlizzardBrowser",
                "GalaxyClient", "GalaxyClient Helper", "RockstarGamesLauncher", "SocialClubHelper", "RiotClientServices",
                "RiotClientUx", "RiotClientUxRender", "XboxPcApp", "GamingApp", "HoYoPlay", "Playnite.DesktopApp",
                "Playnite.FullscreenApp", "Amazon Games", "AmazonGames", "itch", "Garena", "GarenaPlatform",
                "NexonLauncher", "NGM", "PURPLE", "DMMGamePlayer", "DMMGamePlayerFastLauncher", "NetEaseGameLauncher"
            };
            foreach (string name in names)
            {
                string actual = BuiltinProtectionCatalog.TryFocusReason(name, FixturePath(name));
                Check(actual == "platform", "平台启动器未命中 platform：" + name + "，实际 " + actual);
            }
        }

        // 改前 FamilyBoundary.CatalogProtected 的九个判定原样复制 用于钉住行为等价
        private static bool LegacyRuntimeProtected(string name, string path)
        {
            return AntiCheatCatalog.IsAntiCheatProcess(name, path)
                || WeGameRuntimeProtection.IsCriticalRuntime(name, path)
                || NetAcceleratorCatalog.IsAcceleratorLikeName(name)
                || NetAcceleratorCatalog.IsAcceleratorLikePath(path)
                || SecurityProductCatalog.IsSecurityProduct(path)
                || PeripheralCatalog.IsInputChainProcess(name, path)
                || HardwareControlCatalog.IsHardwareControlProcess(name)
                || StreamingToolCatalog.IsStreamingToolProcess(name, path)
                || VoiceChatCatalog.IsVoiceChatProcess(name, path);
        }

        private static void CheckRuntime()
        {
            string[] ids = new string[] { "anticheat", "voice", "streaming", "peripheral", "hardware", "security", "accelerator" };
            foreach (string id in ids)
            {
                string name = SampleName(id);
                Check(FamilyBoundary.CatalogProtected(0, 0, name, SamplePath(id)), id + " 的代表样本未进入运行期聚合");
            }
            Check(!FamilyBoundary.CatalogProtected(0, 0, "fraps.exe", FixturePath("fraps.exe")),
                "覆盖层不应进入运行期聚合");
            Check(!FamilyBoundary.CatalogProtected(0, 0, "steam.exe", FixturePath("steam.exe")),
                "平台客户端不应进入运行期聚合");
            string[] all = new string[] { "anticheat", "platform", "voice", "streaming", "overlay", "peripheral", "hardware", "security", "accelerator", "roster", "wegame" };
            foreach (string id in all)
            {
                string name = SampleName(id);
                string path = SamplePath(id);
                Check(BuiltinProtectionCatalog.IsRuntimeProtected(name, path) == LegacyRuntimeProtected(name, path),
                    "运行期聚合与改前表达式不一致：" + id);
            }
            Check(BuiltinProtectionCatalog.IsRuntimeProtected("PaviseUnknownFixture.exe", FixturePath("PaviseUnknownFixture.exe")) == false,
                "未知程序不应进入运行期聚合");
            // WeGame 受平台开关控制 默认关闭 样本命中不了 单独钉住登记项本身
            BuiltinProtectionGroup wegame = FindGroup("wegame");
            Check(wegame != null, "登记表缺少 wegame 组");
            if (wegame != null)
            {
                Check(wegame.RuntimeProtected, "wegame 组未进入运行期聚合");
                Check(wegame.FocusReason == null, "wegame 组不应参与焦点分类");
                Check(wegame.Match != null
                    && wegame.Match("wegame.exe", FixturePath("wegame.exe")) == WeGameRuntimeProtection.IsCriticalRuntime("wegame.exe", FixturePath("wegame.exe")),
                    "wegame 组判定与 IsCriticalRuntime 不一致");
            }
        }

        private static void CheckRoster()
        {
            BuiltinProtectionGroup roster = FindGroup("roster");
            Check(roster != null && roster.FocusReason == "whitelist", "roster 组的焦点原因不是 whitelist");
            Check(roster != null && !roster.RuntimeProtected, "roster 组不应进入运行期聚合");
            Check(SelfProtectedRoster.Mark("PaviseRosterFixture.exe"), "受限游戏名单标记失败");
            try
            {
                Check(BuiltinProtectionCatalog.TryFocusReason("PaviseRosterFixture.exe", FixturePath("PaviseRosterFixture.exe")) == "whitelist",
                    "受限游戏焦点原因不是 whitelist");
                Check(!FamilyBoundary.CatalogProtected(0, 0, "PaviseRosterFixture.exe", FixturePath("PaviseRosterFixture.exe")),
                    "受限游戏名单不应进入运行期聚合");
            }
            finally
            {
                SelfProtectedRoster.Clear();
            }
            Check(BuiltinProtectionCatalog.TryFocusReason("PaviseRosterFixture.exe", FixturePath("PaviseRosterFixture.exe")) == null,
                "清空受限游戏名单后焦点原因没有恢复");
        }

        private static void CheckLangKeys()
        {
            Lang.Cur = Lang.Chinese;
            foreach (BuiltinProtectionGroup group in BuiltinProtectionCatalog.Groups)
            {
                if (group.FocusReason == null) continue;
                string key = "background.focus.reason." + group.FocusReason;
                Check(Lang.T(key) != key, "焦点原因缺少词条：" + key);
            }
        }

        private static void CheckProtecting()
        {
            foreach (BuiltinProtectionGroup group in BuiltinProtectionCatalog.Groups)
            {
                string name = SampleName(group.Id);
                string path = SamplePath(group.Id);
                bool expected = group.Match != null && group.Match(name, path);
                Check(BuiltinProtectionCatalog.IsProtecting(group.Id, name, path) == expected, "IsProtecting 与 Match 不一致：" + group.Id);
            }
            Check(!BuiltinProtectionCatalog.IsProtecting("missing", "PaviseUnknownFixture.exe", FixturePath("PaviseUnknownFixture.exe")),
                "未知组 id 不应命中");
        }

        private static void CheckOverrides()
        {
            Lang.Cur = Lang.Chinese;
            Check(BuiltinProtectionCatalog.IsGroupEditable("voice"), "voice 应为可编辑组");
            Check(BuiltinProtectionCatalog.IsGroupEditable("streaming"), "streaming 应为可编辑组");
            Check(BuiltinProtectionCatalog.IsGroupEditable("accelerator"), "accelerator 应为可编辑组");
            Check(BuiltinProtectionCatalog.IsGroupEditable("overlay"), "overlay 应为可编辑组");
            Check(!BuiltinProtectionCatalog.IsGroupEditable("anticheat"), "anticheat 不应可编辑");
            Check(!BuiltinProtectionCatalog.IsGroupEditable("peripheral"), "peripheral 不应可编辑");
            Check(!BuiltinProtectionCatalog.IsGroupEditable("missing"), "未知组不应可编辑");

            Check(WhitelistOverrides.SetEnabled("voice", false), "停用 voice 写入失败");
            Check(WhitelistOverrides.IsDisabled("voice"), "停用 voice 后未生效");
            Check(Settings.LoadStr("WlGroupOff_voice", "") == "1", "停用值没有落盘");
            Check(!BuiltinProtectionCatalog.IsGroupEnabled("voice"), "IsGroupEnabled 仍为真");
            Check(!BuiltinProtectionCatalog.IsRuntimeProtected("mumble.exe", FixturePath("mumble.exe")), "停用语音后运行期仍受保护");
            Check(BuiltinProtectionCatalog.TryFocusReason("mumble.exe", FixturePath("mumble.exe")) == null, "停用语音后焦点原因仍存在");

            Check(WhitelistOverrides.SetEnabled("voice", true), "恢复 voice 失败");
            Check(!WhitelistOverrides.IsDisabled("voice"), "恢复 voice 后仍停用");
            Check(Settings.LoadStr("WlGroupOff_voice", "") == "", "恢复后值未删除");
            Check(BuiltinProtectionCatalog.IsRuntimeProtected("mumble.exe", FixturePath("mumble.exe")), "恢复后运行期未受保护");
            Check(BuiltinProtectionCatalog.TryFocusReason("mumble.exe", FixturePath("mumble.exe")) == "voice", "恢复后焦点原因不是 voice");

            Check(WhitelistOverrides.SetEnabled("overlay", false), "停用 overlay 失败");
            Check(!BuiltinProtectionCatalog.IsProtecting("overlay", "fraps.exe", FixturePath("fraps.exe")), "停用后覆盖层仍在保护");
            Check(BuiltinProtectionCatalog.TryFocusReason("fraps.exe", FixturePath("fraps.exe")) == null, "停用后覆盖层焦点原因仍在");
            Check(WhitelistOverrides.SetEnabled("overlay", true), "恢复 overlay 失败");
            Check(BuiltinProtectionCatalog.IsProtecting("overlay", "fraps.exe", FixturePath("fraps.exe")), "恢复后覆盖层未受保护");

            // 覆盖层名单与直播 语音重叠 停用所属组后不能借覆盖层继续保护
            Check(WhitelistOverrides.SetEnabled("streaming", false), "停用 streaming 失败");
            Check(!BuiltinProtectionCatalog.IsProtecting("overlay", "obs64.exe", FixturePath("obs64.exe")), "停用直播后 OBS 仍借覆盖层受保护");
            Check(WhitelistOverrides.SetEnabled("streaming", true), "恢复 streaming 失败");
            Check(BuiltinProtectionCatalog.IsProtecting("overlay", "obs64.exe", FixturePath("obs64.exe")), "恢复直播后 OBS 覆盖层保护未回来");
            Check(WhitelistOverrides.SetEnabled("voice", false), "停用 voice 失败");
            Check(!BuiltinProtectionCatalog.IsProtecting("overlay", "Discord.exe", FixturePath("Discord.exe")), "停用语音后 Discord 仍借覆盖层受保护");
            Check(WhitelistOverrides.SetEnabled("voice", true), "恢复 voice 失败");
            // 覆盖层组只管第三方覆盖层 Steam 覆盖层宿主跟 Steam 平台行
            Check(WhitelistOverrides.SetEnabled("overlay", false), "停用 overlay 失败");
            Check(BuiltinProtectionCatalog.IsProtecting("overlay", "steamwebhelper.exe", FixturePath("steamwebhelper.exe")) == PlatformRuntimePolicy.Enabled("steam"),
                "停用覆盖层组改变了 Steam 覆盖层宿主保护");
            Check(WhitelistOverrides.SetEnabled("overlay", true), "恢复 overlay 失败");
            // 家族判定缓存带停用位 切换后同一进程立即重判
            Check(FamilyBoundary.CatalogProtected(4242, 77, "mumble.exe", FixturePath("mumble.exe")), "语音样本未受保护");
            Check(WhitelistOverrides.SetEnabled("voice", false), "停用 voice 失败");
            Check(!FamilyBoundary.CatalogProtected(4242, 77, "mumble.exe", FixturePath("mumble.exe")), "停用语音后家族判定沿用了旧缓存");
            Check(WhitelistOverrides.SetEnabled("voice", true), "恢复 voice 失败");
            Check(FamilyBoundary.CatalogProtected(4242, 77, "mumble.exe", FixturePath("mumble.exe")), "恢复语音后家族判定沿用了旧缓存");

            Check(!WhitelistOverrides.SetEnabled("anticheat", false), "锁定组不应允许写入");
            Check(Settings.LoadStr("WlGroupOff_anticheat", "") == "", "锁定组写入留下了值");
            Check(BuiltinProtectionCatalog.IsGroupEnabled("anticheat"), "锁定组状态不应为停用");

            Check(WhitelistOverrides.SetEnabled("voice", false), "重复停用失败");
            Check(WhitelistOverrides.SetEnabled("streaming", false), "停用 streaming 失败");
            Check(WhitelistOverrides.DisabledIds().Length == 2, "DisabledIds 数量不对");
            WhitelistOverrides.ResetAll();
            Check(WhitelistOverrides.DisabledIds().Length == 0, "ResetAll 后仍有停用组");
            Check(Settings.LoadStr("WlGroupOff_voice", "") == "", "ResetAll 未删除 voice 值");

            Check(WhitelistOverrides.SetEnabled("voice", false), "为缓存测试停用失败");
            Check(WhitelistOverrides.IsDisabled("voice"), "缓存测试前未生效");
            Settings.Remove("WlGroupOff_voice");
            Check(!WhitelistOverrides.IsDisabled("voice"), "外部删除后缓存没有失效");

            Check(AppDataReset.IsUserPreference("WlGroupOff_voice"), "应用重置没有认领 WlGroupOff_ 前缀");
            Check(!AppDataReset.IsUserPreference("PresentProbeTraceV1"), "应用重置误认领了非偏好值");

            bool injected = false;
            Settings.BeforeStringWriteForTest = delegate(string name)
            {
                if (name == "WlGroupOff_voice" && !injected)
                {
                    injected = true;
                    throw new InvalidOperationException("test");
                }
            };
            bool saved;
            try
            {
                saved = WhitelistOverrides.SetEnabled("voice", false);
            }
            finally
            {
                Settings.BeforeStringWriteForTest = null;
            }
            Check(!saved, "写入失败时 SetEnabled 应返回 false");
            Check(!WhitelistOverrides.IsDisabled("voice"), "写入失败后不应留下停用状态");
            WhitelistOverrides.ResetAll();
            Lang.Cur = Lang.Chinese;
        }

        private static void CheckExemptLangKeys()
        {
            string[] keys = new string[]
            {
                "white.auto.overlay", "white.auto.overlay.list", "white.auto.details.overlay.note",
                "white.exempt.off", "white.exempt.locked",
                "white.exempt.savefailed", "white.exempt.reset", "white.exempt.reset.confirm"
            };
            Lang.Cur = Lang.Chinese;
            foreach (string key in keys)
            {
                Check(Lang.T(key) != key, "缺少中文词条：" + key);
            }
            Lang.Cur = Lang.English;
            string[] english = new string[keys.Length];
            for (int i = 0; i < keys.Length; i++) english[i] = Lang.T(keys[i]);
            Lang.Cur = Lang.Portuguese;
            for (int i = 0; i < keys.Length; i++)
            {
                string portuguese = Lang.T(keys[i]);
                Check(portuguese != keys[i], "缺少葡语词条：" + keys[i]);
                Check(portuguese != english[i], "葡语词条回退成英文：" + keys[i]);
            }
            Lang.Cur = Lang.Chinese;
        }

        private static string CompileTempPeripheralExe(string dir, string exeName, string company, string description)
        {
            string exePath = Path.Combine(dir, exeName);
            string code = string.Join(Environment.NewLine, new string[]
            {
                "using System.Reflection;",
                "[assembly: AssemblyCompany(\"" + company + "\")]",
                "[assembly: AssemblyDescription(\"" + description + "\")]",
                "namespace TempFixture { public static class Program { public static int Main() { return 0; } } }"
            });
            using (CSharpCodeProvider provider = new CSharpCodeProvider())
            {
                CompilerParameters cp = new CompilerParameters();
                cp.GenerateExecutable = true;
                cp.OutputAssembly = exePath;
                cp.IncludeDebugInformation = false;
                CompilerResults cr = provider.CompileAssemblyFromSource(cp, code);
                if (cr.Errors.HasErrors)
                {
                    throw new InvalidOperationException("编译外设测试夹具失败: " + cr.Errors[0].ErrorText);
                }
            }
            return exePath;
        }

        private static void CheckPeripheralMetadataAndUwpHsa()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "pavise_periph_check_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string genericExe = CompileTempPeripheralExe(tempDir, "devagent_helper.exe", "Logitech Inc.", "Wireless Input Device Service");
                Check(!PeripheralCatalog.IsInputAudioLike("devagent_helper.exe"),
                    "通用名外设进程不应仅靠文件名被 IsInputAudioLike 命中");
                Check(!PeripheralCatalog.IsInputChainProcess("devagent_helper.exe", ""),
                    "无路径的通用进程名不应被外设链保护误判");
                Check(PeripheralCatalog.IsInputChainProcess("devagent_helper.exe", genericExe),
                    "带外设厂商 FileVersionInfo 的通用进程应受 IsInputChainProcess(name, path) 保护");
                Check(BuiltinProtectionCatalog.IsProtecting("peripheral", "devagent_helper.exe", genericExe),
                    "BuiltinProtectionCatalog 应放行带外设厂商版本信息的通用进程");
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }

            string realtekUwp = "C:\\Program Files\\WindowsApps\\RealtekSemiconductorCorp.RealtekAudioControl_1.45.310.0_x64__dt26b99r8h8gj\\RtkUWP.exe";
            string dolbyUwp = "C:\\Program Files\\WindowsApps\\DolbyLaboratories.DolbyAccess_3.20.0.0_x64__rz1tebttyb220\\DolbyUWP.exe";
            string nahimicUwp = "D:\\WindowsApps\\A-Volute.Nahimic_1.9.0.0_x64__abc\\SvcHostApp.exe";
            string unrelatedGameUwp = "C:\\Program Files\\WindowsApps\\RandomPublisher.SomeGame_1.0.0.0_x64__xyz\\Game.exe";
            Check(PeripheralCatalog.IsAudioInputUwpHsaPath(realtekUwp) && PeripheralCatalog.IsInputChainProcess("RtkUWP.exe", realtekUwp),
                "WindowsApps Realtek Audio HSA 应被识别为外设/音频链路进程");
            Check(PeripheralCatalog.IsAudioInputUwpHsaPath(dolbyUwp) && PeripheralCatalog.IsInputChainProcess("DolbyUWP.exe", dolbyUwp),
                "WindowsApps Dolby Access HSA 应被识别为外设/音频链路进程");
            Check(PeripheralCatalog.IsAudioInputUwpHsaPath(nahimicUwp) && PeripheralCatalog.IsInputChainProcess("SvcHostApp.exe", nahimicUwp),
                "自定义盘符 WindowsApps Nahimic HSA 应受外设链保护");
            Check(!PeripheralCatalog.IsAudioInputUwpHsaPath(unrelatedGameUwp),
                "普通 WindowsApps 游戏不应误判为音频/输入 UWP HSA");

            Check(GameMode.IsTrustedPresetProcessPath("TextInputHost", "C:\\Program Files\\WindowsApps\\MicrosoftWindows.Client.Core_1.0_x64__cw5n1h2txyewy\\TextInputHost.exe"),
                "WindowsApps 下的 TextInputHost 应通过系统预置白名单路径校验");
            Check(GameMode.IsTrustedPresetProcessPath("RtkUWP", realtekUwp),
                "WindowsApps 下的音频 UWP HSA 应通过可信预置路径校验");
            Check(!GameMode.IsTrustedPresetProcessPath("svchost", "C:\\Program Files\\WindowsApps\\RandomPublisher.Bad_1.0_x64__xyz\\svchost.exe"),
                "未授权 WindowsApps 包下的 svchost 不应通过系统路径校验");

            Check(OverlayHostCatalog.IsOverlayHelperProcess("fraps", "C:\\Program Files\\Fraps\\fraps.exe"),
                "fraps 覆盖层助手应被 IsOverlayHelperProcess 识别");
            Check(OverlayHostCatalog.IsOverlayHelperProcess("RTSSHooksLoader64", "C:\\Program Files (x86)\\RivaTuner Statistics Server\\RTSSHooksLoader64.exe"),
                "RTSS hook 助手应被 IsOverlayHelperProcess 识别");
            Check(!OverlayHostCatalog.IsOverlayHelperProcess("notepad", "C:\\Windows\\System32\\notepad.exe"),
                "普通记事本进程不应被识别为覆盖层助手");

            foreach (string host in new string[] { "gamelaunchhelper", "EOSBootstrapper", "EADesktop", "Battle.net", "LeagueClient", "RiotClientServices" })
            {
                Check(FamilyBoundary.IsRequiredGameLaunchHost(host, ""), "启动器宿主未纳入保留集合：" + host);
                Check(FamilyBoundary.IsRequiredGameLaunchHost(host, "C:\\Launcher\\" + host + ".exe"), "启动器宿主带匹配路径校验失败：" + host);
                Check(!FamilyBoundary.IsRequiredGameLaunchHost(host, "C:\\Launcher\\Spoof.exe"), "启动器宿主路径不一致时不应匹配：" + host);
            }
        }

        private static string[] SeedSecurityRoots()
        {
            // 安全产品根目录由启动扫描封存 自检用夹具替换 避免在本机运行真实扫描
            FieldInfo field = typeof(SecurityProductCatalog).GetField("roots", BindingFlags.Static | BindingFlags.NonPublic);
            Check(field != null, "找不到安全产品根目录字段");
            string[] original = (string[])field.GetValue(null);
            field.SetValue(null, new string[] { "C:\\PaviseCatalogFixture\\Sec" });
            return original;
        }

        private static void RestoreSecurityRoots(string[] original)
        {
            FieldInfo field = typeof(SecurityProductCatalog).GetField("roots", BindingFlags.Static | BindingFlags.NonPublic);
            if (field != null) field.SetValue(null, original);
        }

        public static int Main()
        {
            try
            {
                Settings.UseTransientStoreForCurrentProcess();
                Lang.Cur = Lang.Chinese;
                CheckOrder();
                CheckCoverage();
                string[] securityRoots = SeedSecurityRoots();
                try
                {
                    CheckFocus();
                    CheckPlatformClients();
                    CheckRuntime();
                    CheckRoster();
                    CheckLangKeys();
                    CheckProtecting();
                    CheckOverrides();
                    CheckExemptLangKeys();
                    CheckPeripheralMetadataAndUwpHsa();
                }
                finally
                {
                    RestoreSecurityRoots(securityRoots);
                }
                Console.WriteLine("通过：内置保护登记表判定层，共 " + checks + " 项检查；未启动产品、未写真实设置。");
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }
    }
}
