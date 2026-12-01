using System;
using System.Collections.Generic;
using System.Reflection;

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
