using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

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
            const string expected = "anticheat,platform,voice,streaming,overlay,peripheral,hardware,security,accelerator,roster";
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

        // 按登记顺序取第一个命中的启用组 钉住名单重叠时的先后
        private static string FirstGroup(string name, string path)
        {
            foreach (BuiltinProtectionGroup group in BuiltinProtectionCatalog.Groups)
            {
                if (group.Match == null || !BuiltinProtectionCatalog.IsGroupEnabled(group.Id)) continue;
                if (group.Match(name, path)) return group.Id;
            }
            return null;
        }

        private static void CheckFirstMatch()
        {
            // 期望值写死 否则改登记表不会失败
            Dictionary<string, string> expected = new Dictionary<string, string>();
            expected.Add("anticheat", "anticheat");
            expected.Add("platform", "platform");
            expected.Add("voice", "voice");
            expected.Add("streaming", "streaming");
            expected.Add("overlay", "overlay");
            expected.Add("peripheral", "peripheral");
            expected.Add("hardware", "hardware");
            expected.Add("security", "security");
            expected.Add("accelerator", "accelerator");
            foreach (BuiltinProtectionGroup group in BuiltinProtectionCatalog.Groups)
            {
                string want;
                if (!expected.TryGetValue(group.Id, out want)) continue;
                string name = SampleName(group.Id);
                string path = SamplePath(group.Id);
                string actual = FirstGroup(name, path);
                Check(actual == want, group.Id + " 的样本先命中了 " + actual);
            }
            Check(FirstGroup("Discord.exe", FixturePath("Discord.exe")) == "voice",
                "Discord 应命中语音而不是覆盖层");
            Check(FirstGroup("RTSS.exe", FixturePath("RTSS.exe")) == "overlay",
                "RTSS 应被覆盖层先命中");
            Check(FirstGroup("PaviseUnknownFixture.exe", FixturePath("PaviseUnknownFixture.exe")) == null,
                "未知程序不应命中任何组");
        }

        private static void CheckPlatformClients()
        {
            // 平台启动器名单逐个验证仍然命中平台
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
                string actual = FirstGroup(name, FixturePath(name));
                Check(actual == "platform", "平台启动器未命中 platform：" + name + "，实际 " + actual);
            }
        }

        // 改前 FamilyBoundary.CatalogProtected 的九个判定原样复制 用于钉住行为等价
        private static bool LegacyRuntimeProtected(string name, string path)
        {
            return AntiCheatCatalog.IsAntiCheatProcess(name, path)
                || NetAcceleratorCatalog.IsAcceleratorLikeName(name)
                || NetAcceleratorCatalog.IsAcceleratorLikePath(path)
                || SecurityProductCatalog.IsSecurityProduct(path)
                || PeripheralCatalog.IsInputChainProcess(name, path)
                || HardwareControlCatalog.IsHardwareControlProcess(name)
                || StreamingToolCatalog.IsStreamingToolProcess(name, path)
                || VoiceChatCatalog.IsVoiceChatProcess(name, path);
        }

        // 国内外常见输入法的进程都认作输入链 名字里带 ime 的普通程序不能误认
        private static void CheckInputMethods()
        {
            string[] imes = new string[] {
                "SogouCloud.exe", "QQPYUserCenter.exe", "QQWubi.exe", "WeType.exe", "iFlyIME.exe", "BaiduPinyinService.exe", "BaiduIME.exe",
                "BingPinyin.exe", "2345PinyinSvc.exe", "GooglePinyin.exe", "unispim6.exe", "FreeIME.exe", "WeaselServer.exe",
                "GoogleIMEJaConverter.exe", "GoogleIMEJaRenderer.exe", "mozc_server.exe", "ATOK32TIP.exe", "keyman.exe", "UniKeyNT.exe", "OpenKey64.exe", "EVKey64.exe" };
            foreach (string name in imes)
                Check(PeripheralCatalog.IsInputAudioLike(name), "输入法未进入输入链：" + name);
            foreach (string name in new[] { "RuntimeBroker.exe", "Anime4K.exe", "TimeTracker.exe", "sogouexplorer.exe" })
                Check(!PeripheralCatalog.IsInputAudioLike(name), "不是输入法却被认作输入链：" + name);
        }

        // 笔记本控制中心管 Fn 热键和键盘灯 不能被当成普通后台压到空闲优先级
        private static void CheckLaptopControlCenters()
        {
            foreach (string name in new[] { "GCUService", "GCUBridge", "OSDTpDetect", "LenovoVantageService", "ImController", "AsusOptimization", "AsusOSD",
                "OmenCommandCenter", "AWCC", "PredatorSense", "MSICenter" })
                Check(HardwareControlCatalog.IsHardwareControlProcess(name) && BuiltinProtectionCatalog.IsRuntimeProtected(name, null), "笔记本控制中心未受保护：" + name);
            foreach (string name in new[] { "GCU", "OSD", "Widgets", "WidgetService", "TranslucentTB", "wallpaper32", "SystrayComponent" })
                Check(!HardwareControlCatalog.IsHardwareControlProcess(name), "不是控制中心却被认作硬件控制：" + name);
        }

        private static void CheckRuntime()
        {
            string[] ids = new string[] { "anticheat", "voice", "streaming", "peripheral", "hardware", "security", "accelerator" };
            foreach (string id in ids)
            {
                string name = SampleName(id);
                Check(FamilyBoundary.CatalogProtected(0, 0, name, SamplePath(id)), id + " 的代表样本未进入运行期聚合");
            }
            // ACE 和 BattlEye 一样只保护 每个进程名都进运行期聚合 普通后台治理不碰
            foreach (AcGroup group in AntiCheatCatalog.Groups)
            {
                if (group.Key != "ace" && group.Key != "battleye") continue;
                foreach (string name in group.Procs)
                    Check(AntiCheatCatalog.IsAntiCheatLikeName(name + ".exe") && FamilyBoundary.CatalogProtected(0, 0, name + ".exe", FixturePath(name)),
                        "反作弊进程未受保护：" + name);
            }
            Check(FamilyBoundary.CatalogProtected(0, 0, "PaviseAceFixture.exe", "C:\\Program Files\\AntiCheatExpert\\PaviseAceFixture.exe"),
                "AntiCheatExpert 目录下的进程未受保护");
            Check(!FamilyBoundary.CatalogProtected(0, 0, "fraps.exe", FixturePath("fraps.exe")),
                "覆盖层不应进入运行期聚合");
            Check(!FamilyBoundary.CatalogProtected(0, 0, "steam.exe", FixturePath("steam.exe")),
                "平台客户端不应进入运行期聚合");
            string[] all = new string[] { "anticheat", "platform", "voice", "streaming", "overlay", "peripheral", "hardware", "security", "accelerator", "roster" };
            foreach (string id in all)
            {
                string name = SampleName(id);
                string path = SamplePath(id);
                Check(BuiltinProtectionCatalog.IsRuntimeProtected(name, path) == LegacyRuntimeProtected(name, path),
                    "运行期聚合与改前表达式不一致：" + id);
            }
            Check(BuiltinProtectionCatalog.IsRuntimeProtected("PaviseUnknownFixture.exe", FixturePath("PaviseUnknownFixture.exe")) == false,
                "未知程序不应进入运行期聚合");
            // WeGame 没有内置保护 登记表里不能再出现 wegame 组
            Check(FindGroup("wegame") == null, "登记表又出现了 wegame 组");
        }

        private static void CheckRoster()
        {
            BuiltinProtectionGroup roster = FindGroup("roster");
            Check(roster != null, "登记表缺少 roster 组");
            Check(roster != null && !roster.RuntimeProtected, "roster 组不应进入运行期聚合");
            Check(SelfProtectedRoster.Mark("PaviseRosterFixture.exe"), "受限游戏名单标记失败");
            try
            {
                Check(FirstGroup("PaviseRosterFixture.exe", FixturePath("PaviseRosterFixture.exe")) == "roster",
                    "受限游戏没有命中 roster");
                Check(!FamilyBoundary.CatalogProtected(0, 0, "PaviseRosterFixture.exe", FixturePath("PaviseRosterFixture.exe")),
                    "受限游戏名单不应进入运行期聚合");
            }
            finally
            {
                SelfProtectedRoster.Clear();
            }
            Check(FirstGroup("PaviseRosterFixture.exe", FixturePath("PaviseRosterFixture.exe")) == null,
                "清空受限游戏名单后仍命中 roster");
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
            Check(FirstGroup("mumble.exe", FixturePath("mumble.exe")) == null, "停用语音后仍命中语音组");

            Check(WhitelistOverrides.SetEnabled("voice", true), "恢复 voice 失败");
            Check(!WhitelistOverrides.IsDisabled("voice"), "恢复 voice 后仍停用");
            Check(Settings.LoadStr("WlGroupOff_voice", "") == "", "恢复后值未删除");
            Check(BuiltinProtectionCatalog.IsRuntimeProtected("mumble.exe", FixturePath("mumble.exe")), "恢复后运行期未受保护");
            Check(FirstGroup("mumble.exe", FixturePath("mumble.exe")) == "voice", "恢复后没有命中语音组");

            Check(WhitelistOverrides.SetEnabled("overlay", false), "停用 overlay 失败");
            Check(!BuiltinProtectionCatalog.IsProtecting("overlay", "fraps.exe", FixturePath("fraps.exe")), "停用后覆盖层仍在保护");
            Check(FirstGroup("fraps.exe", FixturePath("fraps.exe")) == null, "停用后仍命中覆盖层组");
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

        private static string[] SeedSecurityRoots()
        {
            // 安全产品根目录由启动扫描封存 自检用夹具替换 避免在本机运行真实扫描
            FieldInfo field = typeof(SecurityProductCatalog).GetField("roots", BindingFlags.Static | BindingFlags.NonPublic);
            Check(field != null, "找不到安全产品根目录字段");
            string[] original = (string[])field.GetValue(null);
            field.SetValue(null, new string[] { "C:\\PaviseCatalogFixture\\Sec" });
            return original;
        }

        private static void CheckPackagedHelpers()
        {
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string store = Path.Combine(programFiles, "WindowsApps");
            string realtek = Path.Combine(store, "RealtekSemiconductorCorp.RealtekAudioControl_1.45.310.0_x64__dt26b99r8h8gj", "Worker.exe");
            const string nahimic = @"D:\WindowsApps\A-Volute.Nahimic_1.9.0.0_x64__w2gh52qy24etm\Service.exe";
            string textInput = Path.Combine(store, "MicrosoftWindows.Client.Core_1.0.0.0_x64__cw5n1h2txyewy", "TextInputHost.exe");
            foreach (string pad in new[] { "DSX", "JoyShockMapper", "GlosSITarget", "vJoyFeeder", "UCR", "Xpadder", "ControllerCompanion", "JoyCon-Driver", "MotionAssistant" })
                Check(PeripheralCatalog.IsInputAudioLike(pad), "手柄映射程序漏保护: " + pad);
            foreach (string other in new[] { "Lucrative", "adsxhost", "chrome" })
                Check(!PeripheralCatalog.IsInputAudioLike(other), "普通程序误判为手柄软件: " + other);
            Check(VoiceChatCatalog.IsVoiceChatProcess("XboxPartyChatHost", @"C:\Program Files\WindowsApps\Microsoft.GamingApp_1.0.0.0_x64__8wekyb3d8bbwe\XboxPartyChatHost.exe"), "Xbox 派对语音漏保护");
            Check(PeripheralCatalog.IsInputChainProcess("Worker", realtek), "Realtek 包内通用进程漏保护");
            Check(PeripheralCatalog.IsInputChainProcess("Service", nahimic), "副卷的 Nahimic 包漏保护");
            Check(!PeripheralCatalog.IsAudioInputPackage(nahimic.Replace("w2gh52qy24etm", "aaaaaaaaaaaaa")), "同名异发布者包获得豁免");
            Check(!PeripheralCatalog.IsAudioInputPackage(nahimic.Replace(@"D:\WindowsApps", @"D:\Downloads\WindowsApps")), "非安装根下仿冒包路径获得豁免");
            Check(GameMode.IsTrustedPresetProcessPath("textinputhost", textInput), "WindowsApps 输入宿主未通过预设路径");
            Check(!GameMode.IsTrustedPresetProcessPath("textinputhost", textInput.Replace("cw5n1h2txyewy", "aaaaaaaaaaaaa")), "预设放过异发布者包");
            Check(!GameMode.IsTrustedPresetProcessPath("textinputhost", textInput.Replace("TextInputHost", "Other")), "预设放过文件名不符的输入宿主");
            Check(SuppressionCore.AvoidBackgroundTimerSeal("EOSOverlayRenderer-Win64-Shipping", FixturePath("EOSOverlayRenderer-Win64-Shipping")),
                "未单独保护的覆盖层仍会封锁定时器");
            Check(!SuppressionCore.AvoidBackgroundTimerSeal("EOSOverlayRendererFake", FixturePath("EOSOverlayRendererFake")),
                "任意覆盖层前缀进程获得定时器豁免");
        }

        private static void CheckLaunchAncestry()
        {
            const int launcherPid = 71010, splashPid = 71011, gamePid = 71012;
            var launcher = new ProcEntry { Pid = launcherPid, Session = 1, Creation = 100, Name = "Launcher", Path = FixturePath("Launcher") };
            var game = new ProcEntry { Pid = gamePid, ParentPid = splashPid, Session = 1, Creation = 300, Name = "Game", Path = FixturePath("Game") };
            IntPtr payload = Marshal.AllocHGlobal(36);
            try
            {
                Marshal.WriteInt32(payload, 0, gamePid);
                Marshal.WriteInt64(payload, 4, 30L);
                Marshal.WriteInt64(payload, 12, 300L);
                Marshal.WriteInt32(payload, 20, splashPid);
                Marshal.WriteInt64(payload, 24, 20L);
                Marshal.WriteInt32(payload, 32, 1);
                ProcessStartAncestry.Start start;
                Check(!ProcessStartAncestry.TryRead(2, payload, 36, out start), "无序列号的旧布局用于回溯");
                Check(!ProcessStartAncestry.TryRead(3, payload, 35, out start), "接收了截断的 ETW 记录");
                Check(ProcessStartAncestry.TryRead(3, payload, 36, out start) && start.Pid == gamePid
                    && start.ParentPid == splashPid && start.Creation == 300 && start.ParentSequence == 20 && start.Session == 1,
                    "未读取 ETW 进程出生与父级身份");
                ProcessStartAncestry.Observe(start);
            }
            finally
            {
                Marshal.FreeHGlobal(payload);
            }
            var snapshot = new ProcessSnapshot(new[] { launcher, game });
            var games = new HashSet<int> { gamePid };
            Check(FamilyBoundary.CollectGameCreationHosts(snapshot, games, 0, 1).Count == 0, "缺少启动证据时跨越了空 PID");
            var splash = new ProcessStartAncestry.Start { Pid = splashPid, ParentPid = launcherPid, Creation = 200, Sequence = 20, ParentSequence = 10, Session = 1 };
            ProcessStartAncestry.Observe(splash);
            Check(FamilyBoundary.CollectGameCreationHosts(snapshot, games, 0, 1).Contains(launcherPid), "退出的闪屏未连回仍存活的启动器");
            var reused = new ProcEntry { Pid = splashPid, Session = 1, Creation = 400 };
            var reusedSnapshot = new ProcessSnapshot(new[] { launcher, game, reused });
            HashSet<int> hosts = FamilyBoundary.CollectGameCreationHosts(reusedSnapshot, games, 0, 1);
            Check(hosts.Contains(launcherPid) && !hosts.Contains(splashPid), "PID 复用后的进程获得原启动器豁免");
            splash.Creation = 400;
            splash.Sequence = 40;
            ProcessStartAncestry.Observe(splash);
            Check(FamilyBoundary.CollectGameCreationHosts(reusedSnapshot, games, 0, 1).Count == 0, "把旧游戏接到复用后的启动记录");
            game.Creation = 301;
            Check(FamilyBoundary.ResolveLiveParent(reusedSnapshot.Find, game, 0, 1, true) == null, "未匹配子进程出生时间");
        }

        private static void CheckGameManifests()
        {
            string fixture = Path.Combine(Environment.CurrentDirectory, "GameScanFixtures");
            string library = Path.Combine(fixture, "OtherXboxLib");
            string game = Path.Combine(library, "Title", "Content");
            Directory.CreateDirectory(game);
            string xboxRoot = Path.Combine(fixture, ".GamingRoot");
            WriteXboxRoot(xboxRoot, @"\OtherXboxLib");
            Check(GameScan.ReadXboxLibrary(fixture) == library, "自定义 Xbox 库未从 .GamingRoot 读出");
            WriteXboxRoot(xboxRoot, @"\..\OtherXboxLib");
            Check(GameScan.ReadXboxLibrary(fixture) == null, "Xbox 库路径越出根目录");
            WriteXboxRoot(xboxRoot, @"\.");
            Check(GameScan.ReadXboxLibrary(fixture) == null, "Xbox 库退化为扫描整个卷");

            CopyFixtureExe(game, "gamelaunchhelper.exe");
            CopyFixtureExe(game, "Campaign.exe");
            CopyFixtureExe(game, "Second & Game.exe");
            File.WriteAllText(Path.Combine(game, "MicrosoftGame.config"),
                "<Game><ShellVisuals DefaultDisplayName='Title &amp; Friends'/><ExecutableList><Executable Name='gamelaunchhelper.exe'/>"
                + "<Executable Name='Campaign.exe'/><Executable Name='Second &amp; Game.exe'/></ExecutableList></Game>");
            var hits = new List<ScanHit>();
            var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            GameScan.FromXboxLibrary(null, library, hits, roots, () => true);
            Check(hits.Count == 0, "取消后仍枚举 Xbox 游戏");
            GameScan.FromXboxLibrary(null, library, hits, roots, null);
            Check(hits.Count == 2 && hits.TrueForAll(hit => hit.NeedsChoice && hit.Name == "Title & Friends")
                && hits.Exists(hit => hit.Proc == "Second & Game"), "Xbox 没有保留全部真正的启动入口和解码后的标题");

            string store = Path.Combine(fixture, "ModifiableWindowsApps", "StoreTitle");
            Directory.CreateDirectory(store);
            CopyFixtureExe(store, "Play.exe");
            CopyFixtureExe(store, "Arcade.exe");
            File.WriteAllText(Path.Combine(store, "xboxservices.config"), "{}");
            File.WriteAllText(Path.Combine(store, "AppxManifest.xml"),
                "<Package xmlns='urn:fixture'><Applications><Application Executable='Play.exe'/><Application Executable='Arcade.exe'/></Applications></Package>");
            GameScan.AddStorePackage(null, store, "StoreTitle", hits, roots);
            Check(hits.FindAll(hit => hit.Root == store && hit.NeedsChoice).Count == 2, "商店可修改包未读出两个应用入口");

            string installData = Path.Combine(fixture, "InstallData");
            string ea = Path.Combine(fixture, "EaTitle");
            Directory.CreateDirectory(installData);
            Directory.CreateDirectory(ea);
            CopyFixtureExe(ea, "EaPlay.exe");
            File.WriteAllText(Path.Combine(installData, "installerdata.xml"), "<game><gameTitle locale='en_US'>EA Title</gameTitle>"
                + @"<filePath>[HKEY_LOCAL_MACHINE\SOFTWARE\EA Games\EaTitle\Install Dir]\EaPlay.exe</filePath></game>");
            GameScan.FromEaInstallData(null, installData, hits, roots, null,
                (key, name) => key == @"SOFTWARE\EA Games\EaTitle" && name == "Install Dir" ? ea : null);
            Check(hits.Exists(hit => hit.Root == ea && hit.Name == "EA Title" && hit.Proc == "EaPlay"), "EA 安装清单路径没有落到游戏 exe");
        }

        private static void WriteXboxRoot(string path, string relative)
        {
            using (var stream = File.Create(path))
            {
                byte[] header = { (byte)'R', (byte)'G', (byte)'B', (byte)'X', 1, 0, 0, 0 };
                stream.Write(header, 0, header.Length);
                byte[] name = Encoding.Unicode.GetBytes(relative + "\0");
                stream.Write(name, 0, name.Length);
            }
        }

        private static void CopyFixtureExe(string path, string name)
        {
            File.Copy(Assembly.GetExecutingAssembly().Location, Path.Combine(path, name));
        }

        private static void CheckHybridCachePreference()
        {
            CpuTopology.FavoredMask = 2;
            CpuTopology.InjectTopologyForTest(0x3f, new[] { 1UL, 2UL, 4UL, 8UL, 16UL, 32UL }, null, 0x0f, 0x30, 0x35, 0x0a, true, true);
            Check(CpuTopology.CriticalPlacementPreferredMask == 0x05, "混合拓扑的缓存偏好让能效核混入建议");
            CpuTopology.InjectTopologyForTest(0x3f, null, null, 0x0f, 0x30, 0x3f, 0x10, true, true);
            Check(CpuTopology.CriticalPlacementPreferredMask == 2, "缓存大小无法区分性能核时丢失系统首选核");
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
                    CheckFirstMatch();
                    CheckPlatformClients();
                    CheckRuntime();
                    CheckInputMethods();
                    CheckLaptopControlCenters();
                    CheckRoster();
                    CheckProtecting();
                    CheckOverrides();
                    CheckExemptLangKeys();
                    CheckPackagedHelpers();
                    CheckLaunchAncestry();
                    CheckGameManifests();
                    CheckHybridCachePreference();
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
