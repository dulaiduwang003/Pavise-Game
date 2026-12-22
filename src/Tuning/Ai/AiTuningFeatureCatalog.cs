using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PaviseApp
{
    internal static class AiTuningFeatureCatalog
    {
        private sealed class Feature
        {
            internal readonly string Key, Title, Purpose, Scene;
            internal Feature(string key, string title, string purpose, string scene)
            { Key = key; Title = title; Purpose = purpose; Scene = scene; }
        }

        private static bool IsPortuguese { get { return Lang.Effective == Lang.Portuguese; } }

        private static string T(string chinese) { return Lang.TranslateChinese(chinese); }

        private static int CatalogLocale
        {
            get
            {
                int language = Lang.Effective;
                return language == Lang.Portuguese || language == Lang.TraditionalChinese ? language : Lang.Chinese;
            }
        }

        private static string CatalogText(string key) { return Lang.T(key, CatalogLocale); }

        // 英文界面仍用简体目录 运行状态与目录语言一致
        private static string CatalogLanguage(Func<string> text)
        {
            using (Lang.Override(CatalogLocale)) return text();
        }

        // 目录里全部功能的键 与 Describe 的条目一一对应 MCP 覆盖检查按它核对
        internal static List<string> Keys()
        {
            var keys = new List<string>();
            foreach (PolicyItem item in PolicyCatalog.All)
                if (!PerformancePolicy.IsRetired(item.Key)) keys.Add(item.Key);
            foreach (PerformanceAction action in PerformanceActionCatalog.All)
                if (action.Key != PerformanceActionCatalog.CpuMitigations && action.Key != PerformanceActionCatalog.AudioIdle
                    && action.Key != PerformanceActionCatalog.MultimediaProfile) keys.Add(action.Key);
            foreach (SystemEnhancementPart part in PerformanceTuning.SystemEnhancementParts) keys.Add(Lang.SystemEnhancementKey(part.ToString()));
            foreach (Feature feature in ExtraFeatures()) keys.Add(feature.Key);
            foreach (Feature feature in CheckupFeatures()) keys.Add(feature.Key);
            return keys;
        }

        internal static string Describe(GameMode mode)
        {
            var stringBuilder = new StringBuilder(12000);
            stringBuilder.AppendLine(T("条目非开关数；开关指独立开关；偏好非生效，—无单值。恢复仅撤回工具记录，非强制开启/出厂重置。会话退局恢复，持久项按重启提示。"));
            int count = 0;
            using (PolicyResolver.BeginReadScope())
            {
                foreach (PolicyItem item in PolicyCatalog.All)
                {
                    // 性能优先级和游戏线程提优是逐游戏开关 也写进目录 当前值见下文逐游戏部分
                    if (PerformancePolicy.IsRetired(item.Key)) continue;
                    Append(stringBuilder, ref count, PolicyFeature(item), Configuration(item.Key, mode));
                }
                foreach (PerformanceAction action in PerformanceActionCatalog.All)
                {
                    if (action.Key == PerformanceActionCatalog.CpuMitigations || action.Key == PerformanceActionCatalog.AudioIdle
                        || action.Key == PerformanceActionCatalog.MultimediaProfile) continue;
                    Append(stringBuilder, ref count, ActionFeature(action), Configuration(action.Key, mode));
                }
                AppendSystemEnhancements(stringBuilder, ref count);
                foreach (Feature feature in ExtraFeatures()) Append(stringBuilder, ref count, feature, Configuration(feature.Key, mode));
                foreach (Feature feature in CheckupFeatures()) Append(stringBuilder, ref count, feature, T("未复查"));
                AppendProfiles(stringBuilder, mode);
            }
            stringBuilder.AppendLine(T("功能条目：") + count.ToString(CultureInfo.InvariantCulture));
            stringBuilder.AppendLine(T("已下线不可开启：通用/手动LOL脱壳、文件过滤/计时修复/音效减负、全局ETW、网络旁路/统一限速、后台全冻结/工作集修剪、旧极限档、AMD Anti-Lag、桌面合成调度、游戏高性能显卡预选、游戏内存优先级、独立反作弊引擎/强度/弱核绑定、独立游戏线程提优开关、计时器恒定节拍、NTFS缓存池、实验室音频低缓冲、CPU空闲策略的禁止空闲档（实测或公开测试无可测收益）；缓存预热、限制Windows应用后台任务、Windows可变刷新率已整项删除，旧记录直接丢弃；旧ACE压制已删除，现为逐游戏「ACE压制」；其余3.x已下线功能的旧记录按归属恢复，1.x/2.x遗留及旧微软后台Job写入不再恢复；反作弊回执按原记录恢复。"));
            return stringBuilder.ToString();
        }

        private static void Append(StringBuilder text, ref int count, Feature feature, string configuration)
        {
            text.AppendLine((++count).ToString(CultureInfo.InvariantCulture) + "." + feature.Title + "[" + feature.Key + T("]：") + feature.Purpose
                + T("。用：") + feature.Scene + T("。操作：") + Operation(feature.Key) + T("。当前：") + configuration);
        }

        private static string Operation(string key)
        {
            if (key.StartsWith("env.enhance.", StringComparison.Ordinal)) return CatalogText("env.enhance.ai.operation");
            switch (key)
            {
                case "GmSuppress": return T("在顶部策略设置→游戏场景下方选择「后台治理」");
                case "GmAwake": return T("内置自动行为，无独立开关");
                case PolicyCatalog.KeyGameScheduling: return T("游戏卡片深度调优逐游戏开关，「调整」窗口选模式");
                case BoostScope.Key: return T("游戏卡片深度调优逐游戏选择");
                case "GmBoost": case ThreadBoostSelection.Key: return T("游戏卡片深度调优逐游戏开关，默认开");
                case PolicyCatalog.KeyStandbyCleaner: return T("环境页全局开关，「设置参数」调整阈值与轮询间隔");
                case GameMode.EnglishInputPreferenceKey: return Lang.T("v20.advanced.nav.system") + " · " + Lang.T("englishinput.title");
                case "GmPauseDl": case "GmPauseMaintenanceV1": return T("随「后台治理」，无独立开关");
                case "ModeSmart": case "ModeCompetitive": return T("模式行为说明，选运行模式");
                case "ManagedPower2223": case "ManagedPowerDynamic": return T("电源行为说明，选由软件调度");
                case "PerformancePreset": case "PowerPlanOn":
                case "LabCpuIdleStrategyV1":
                case "GameExitGrace": return T("选择项");
                case "GameFamilyBackground": return T("英雄联盟条目开关");
                case "GameDisableFullscreenOptimizationsV1": case PolicyCatalog.KeyGameControlFlowGuard: case PolicyCatalog.KeyGameCetShadowStack: case PolicyCatalog.KeyGameAceSuppression:
                case "GmAutoCoresV2": case "GameNvRebarV1": case PolicyCatalog.KeyGameNvMaxPerf: return T("逐游戏开关");
                case "GameCriticalThreadHardRuleV1": return T("逐游戏亲和性窗口，保存下局生效");
                case PolicyCatalog.KeyGameFrameGeneration: case PolicyCatalog.KeyGameFrameMultiplier: return T("游戏卡片深度调优「核显补帧」可开关补帧和选择倍率");
                case "GameForceTrigger": return T("游戏卡片菜单「强制接管」");
                case "GameCoreIsolation": return T("逐游戏核心计划选项");
                case "Whitelist": return T("名单管理（进程/EXE/服务）");
                case "GameLibrary": return T("自动入库开关+游戏管理");
                case "LolColumnEnabled": return T("专属模块说明，LOL卡片自动启用，子项独立");
                case "LolColumnCleanupEnabled": return T("开关+立即净化");
                case "LolColumnHeadlessEnabled": return T("开关+恢复界面");
                case "GpuSpoof": return Lang.T("env.gpu.spoof.ai.operation");
                case "TuningCheckpoint": return Lang.T("checkpoint.operation");
                case "ConfigurationPresets": return T("环境页选择预设，确认逐项变动和重启提示后应用，可撤销本次改动");
                case "LolAddonCleanup": case "ManualMemoryCleanup": case "Checkup":
                case "ShaderCleanup": case "SettingsReset":
                case "LogManagement": return T("刷新或清空日志、复制所选记录、导出完整诊断日志");
                case "McpServer": return T("开关+选择所用AI+复制给AI+重置连接密钥");
                case "SettingsLogsUninstall": case "SettingsAiTuning":
                case "SoftwareUpdate": return T("手动");
                case "OverviewTelemetry": case "AuditPlatform": case "AuditCpu":
                case "AuditMemory": case "AuditGraphics": case "AuditPower": case "AuditInput":
                case "AuditStorageNetwork": case "AuditResults": return T("只读检测");
                case "AuditGpuIrqRestore": return T("手动恢复");
                case "AuditMsi": case "AuditMemoryCompression": case "AuditNetworkThrottle":
                case "AuditLinkMetric": case "AuditFth": return T("手动修复/恢复");
                case "AuditFixAll": return T("手动执行当前可修复项");
                case "SettingsAppearance": return T("外观选项");
                default: return T("开关");
            }
        }

        private static Feature F(string key, string title, string purpose, string scene)
        { return new Feature(key, title, purpose, scene); }

        private static Feature PolicyFeature(PolicyItem item)
        {
            string key = item.Key;
            switch (key)
            {
                case "PerformancePreset": return F(key, T("运行模式"), T("选择智能/竞技，改变后台治理；托管参数相同"), T("按切屏需求和后台争用选择，不会自动打开所有功能"));
                case "GmSuppress": return F(key, T("后台治理"), CatalogText("background.governance.ai.purpose"), CatalogText("background.governance.ai.scene"));
                case PolicyCatalog.KeyGameScheduling: return F(key, T("渲染线程亲和性"), T("逐游戏开关，默认关。手动通过预留的系统采样会话完整识别渲染线程，名额被占用时等待预留恢复后重新采集，固定在所选的一到四个逻辑 CPU 上，拓扑变化后需重选。仅手动模式可开启整核避让。自动双核已移除：实测把渲染线程硬固定到两颗核会增加卡顿、拉低 0.1% low，不固定时由 Windows 调度。优先级由深度调优的独立开关管理。"), T("CPU瓶颈、1% low偏低时对照；整核避让可能拖慢极度依赖多线程的游戏；保存下局生效，关闭立即撤回，关闭/退局/程序退出恢复本方修改并保留外部后续改动；效果因游戏而异"));
                case "GameFamilyBackground": return F(key, CatalogText("lib.family.suppress"), T("仅在英雄联盟对局中生效。符合条件的关联后台和本局启动链纳入普通后台治理，不收核，退局恢复。游戏渲染进程及其子进程、白名单和 Steam 平台保护仍生效。"), T("推荐英雄联盟玩家开启，对局中把WeGame、客户端附属等关联后台压下去，退局自动恢复。游戏库入口须为 League of Legends.exe，且已观测渲染；开启前需确认，极少数情况下影响加载、聊天或大厅，遇到再关。"));
                case "GameDisableFullscreenOptimizationsV1": return F(key, T("逐游戏禁用全屏优化"), T("设置所选游戏的Windows全屏优化兼容标志"), T("排查显示或切屏问题；可能回退，下次启动游戏生效"));
                case PolicyCatalog.KeyGameControlFlowGuard: return F(key, T("逐游戏关闭CFG"), T("按完整路径为所选游戏关闭Windows控制流防护（CFG）"), T("CPU瓶颈时可能略降开销；降低该游戏的漏洞防护，部分反作弊可能拒绝启动；下次启动游戏生效"));
                case PolicyCatalog.KeyGameCetShadowStack: return F(key, CatalogText("lib.cet.ai.title"), CatalogText("lib.cet.ai.purpose"), CatalogText("lib.cet.ai.scene"));
                case PolicyCatalog.KeyGameAceSuppression: return F(key, CatalogText("lib.acesuppress.ai.title"), CatalogText("lib.acesuppress.ai.purpose"), CatalogText("lib.acesuppress.ai.scene"));
                case "GmAutoCoresV2": return F(key, T("逐游戏核心范围"), T("在选核页手动保存逻辑CPU范围，下次启动游戏生效；全选且不隔离视为不限制；隔离时后台避让并自动硬亲和性，范围外至少留两颗完整物理核；优先用Job锁定进程范围防止自行改绑，Job不可用且清理完成时回退进程硬亲和性，原因写入诊断日志；各系列CPU按Windows拓扑/CPU Sets及受支持的逐核CPUID确认性能核/能效核，不按型号、编号或SMT猜测，证据不足显示未确认"), T("减少跨缓存域/SMT争用；范围太窄会限并行；游戏已有自定义线程掩码或显式线程CPU Set ID、线程集合不稳定或读取不明时跳过整进程绑核且禁止亲和性回退；写入前锁占用或线程变动每进程最多试3次；权限拒绝或身份不符停止；退局先清Job限制再恢复原范围，Pavise异常退出后下次启动按回执恢复；不能保证还原游戏运行期自行改的线程分配"));
                case "GameNvRebarV1": return F(key, T("逐游戏NVIDIA ReBAR强开"), T("设置游戏驱动ReBAR偏好"), T("支持ReBAR的NVIDIA平台；可能掉帧，逐游戏测试，重启游戏；关闭或退局恢复"));
                case "GmBoost": return F(key, T("性能优先级"), T("逐游戏开关，默认开，没有全局开关。游戏进程 CPU 优先级固定为高，不提供实时。另请求磁盘I/O高、GPU调度类高，并锁定高性能QoS（不被节流到能效核，Win11计时器请求照常）") + T("提优范围为关键线程时不改进程CPU优先级，只请求磁盘、GPU调度与高性能QoS。"), T("游戏与后台争用CPU/磁盘/GPU；需权限与驱动支持并读回；改动下局生效，退局按归属恢复"));
                case BoostScope.Key: return F(key, CatalogText("boostscope.title"), T("两档：整个游戏/关键线程，全局默认整个游戏，可逐游戏改，下一局生效。整个游戏：进程提到高，画面提交线程提到TIME_CRITICAL，主逻辑线程高于正常一档；关键线程：同样提升画面提交线程和主逻辑线程，手动亲和性固定的线程提到TIME_CRITICAL，不改游戏进程CPU优先级。前台持续高负载时提前识别主逻辑线程。对两段采样中都反复排队拖慢提交的上游线程，最多将两条各从普通优先级提高一级。"), T("通常保持整个游戏；笔记本、中低端CPU或CPU吃满的游戏可改关键线程"));
                case ThreadBoostSelection.Key: return F(key, T("游戏线程提优"), T("逐游戏开关，默认开，没有全局开关。有游戏可用时启动预留一个系统采样会话。游戏在前台时轻量采样，识别画面提交线程并设为 TIME_CRITICAL，识别额度用尽改提最忙线程，不固定核心。") + T("两档的提交线程为TIME_CRITICAL，主逻辑线程高于正常一档（实测提到TIME_CRITICAL会在后台负载下拖慢游戏）；手动亲和性固定的线程提到TIME_CRITICAL，不叠加；整个游戏另把进程提到高。前台持续高负载时提前识别主逻辑线程。对两段采样中都反复排队拖慢提交的上游线程，最多将两条各从普通优先级提高一级。"), T("渲染线程排队等CPU时；与亲和性叠加时亲和性只决定在哪些核上跑；退局恢复"));
                case "PowerPlanOn": return F(key, T("对局电源计划"), T("选择不切换、由软件调度或指定已有计划，退局返回原计划；推荐托管：实测表现优秀；托管时新建Pavise自己的独立计划，参数按本机CPU匹配预置（台式机如Intel K系列，笔记本沿用旧策略）逐项写入与回读；系统卓越性能或高性能计划只作新建模板，托管计划不等于Windows卓越性能；模板均缺失时核验后复制原计划（可为平衡）作独立候选，不改原计划；组策略锁定项跳过并记录；隐藏模板按GUID核验，权限或系统拒绝则停止"), T("减轻省电约束；对局中电源计划守护监视计划存储，外部切走或改托管参数即写回，不设累计上限、不自动改成不切换，对方反复改回时放慢到最多15秒；首次应用失败每项最多3次；指定计划只切换不改参数；读取失败不视为核验成功"));
                case PolicyCatalog.KeyStandbyCleaner: return F(key, T("待机内存清理"), T("对局中仅在待机列表达到阈值且可用内存低于阈值时清理；可选默认/保守/激进/自定义"), T("特定内存压力；频繁清理会丢缓存并增加卡顿"));
                case "AutoTimerTick": return F(key, T("计时器恒定节拍"), T("写入启动配置useplatformclock=no、useplatformtick=no、disabledynamictick=yes并留快照，关闭按快照还原；与实验室计时修复互斥；故障后停止本阶段应用并按有限预算恢复"), T("计时敏感场景对照试验；需管理员，开关后需重启，可能增加待机功耗"));
                case "AutoGlobalTimer": return F(key, T("全局计时器分辨率"), T("对局按本机实测选档：先找略高于0.5ms的最细一档并读回、实测Sleep(1)；本机没有就实测0.5ms本身，不理想再往上找到1ms为止，避开正好0.5ms时多等一跳；系统精度不足时显示受限；故障后停止本阶段请求，有限次数恢复旧请求及自身豁免状态，耗尽保留恢复记录；全局配置重启后核验"), T("短等待敏感场景；Win10 2004至22H2只对自己请求精度的游戏生效，全局配置需build20348+并重启，运行故障不被环境就绪遮蔽；可能增耗"));
                case "GmPauseUpdate": return F(key, T("暂停Windows更新"), T("开局暂停可控制的Windows更新服务，智能切出时恢复，竞技切出时保持"), T("更新正在下载/安装占资源，退局恢复"));
                case PolicyCatalog.KeyGameFrameGeneration: return F(key, T("核显补帧（实验性）"), T("游戏窗口化或无边框运行时，用 Windows Graphics Capture 捕获画面，在核显上估计相邻两张原帧之间的运动并合成中间帧，经覆盖层提交；逐游戏开关，默认关，需开启守护；切走游戏时暂停，补帧跟不上原帧时自动恢复游戏原画"), T("原帧率偏低且显示器刷新率高于原帧率时；需等下一张原帧，会增加画面延迟，快速转镜和HUD可能重影；不支持独占全屏、HDR和受保护内容"));
                case PolicyCatalog.KeyGameFrameMultiplier: return F(key, CatalogText("lib.framegen.multiplier"), T("2× 在相邻原帧之间最多补 1 帧，3× 最多补 2 帧。倍率按游戏保存，运行中可切换。"), T("实际输出受核显性能和显示器刷新率限制。"));
                case PolicyCatalog.KeyGameNvMaxPerf: return F(key, T("逐游戏NVIDIA最高性能优先"), T("把所选游戏驱动配置的电源模式设为最高性能优先，不超频；一直保留到关闭，只作用于该游戏，退出后显卡照常降频"), T("低负载降频/唤醒波动；增加功耗和温度，驱动只在游戏启动时读取，下次启动生效"));
                default: return F(key, CatalogLocale == Lang.Chinese ? item.LangKey : Lang.Ui(item.LangKey, CatalogLocale), T("当前策略项，详细用途未核验"), T("先核对该版本实现再建议"));
            }
        }

        private static Feature ActionFeature(PerformanceAction action)
        {
            return F(action.Key, IsPortuguese ? action.Title : T(action.Zh),
                IsPortuguese ? action.Detail : T(action.DetailZh), T("以本机支持情况为准"));
        }

        private static void AppendSystemEnhancements(StringBuilder text, ref int count)
        {
            string restart = CatalogText("env.enhance.reboot.note");
            foreach (SystemEnhancementPart part in PerformanceTuning.SystemEnhancementParts)
            {
                string key = Lang.SystemEnhancementKey(part.ToString());
                string scene = restart;
                if (part == SystemEnhancementPart.CpuExpanded)
                    scene = CatalogText("env.enhance.ai.cpu-expanded") + " " + restart;
                else if (part == SystemEnhancementPart.GamesScheduling || part == SystemEnhancementPart.GamesGpuPriority
                    || part == SystemEnhancementPart.GamesIoPriority)
                    scene = CatalogText("env.enhance.ai.games") + " " + restart;
                string configuration;
                try
                {
                    configuration = CatalogText(PerformanceTuning.SystemEnhancementRequested(part)
                        ? "env.enhance.ai.requested" : "env.enhance.ai.not-requested");
                }
                catch { configuration = T("未知（读取失败）"); }
                string purpose = CatalogText(key + ".description").TrimEnd('.', '。');
                Append(text, ref count, F(key, CatalogText(key + ".title"), purpose, scene), configuration);
            }
        }

        private static Feature[] ExtraFeatures()
        {
            return new[] {
                F("GameModeOn", T("守护总开关"), T("启停游戏会话自动优化；概览激活时显示本局已压制进程/已暂停服务数量，去重且只计已确认执行项；智能切出时明确显示后台压制已释放或恢复中，服务数量独立核验"), T("需要自动优化时开启；失败/待确认不计入，退局或停守护收起；手动持久配置按各自设置处理")),
                F("GmAwake", T("对局保持唤醒"), T("守护开启且游戏前台时自动阻止显示器/系统休眠；切出、退局或停守护释放，不读取旧开关偏好"), T("防止黑屏/休眠，不是禁止CPU空闲，不阻止手动休眠")),
                F("GmPauseDl", T("传递优化下载让路"), T("后台治理开启后每局开局确认一次传递优化后台下载，仅确认后台下载活动时暂停（限带宽并停止DoSvc），未知/空闲/前台下载不触发，开局未检测到本局不再暂停，读取失败每局最多3次；智能切出恢复，竞技切出保留，停用或退局恢复"), T("DO争网或磁盘；仅处理此组件，不控制Steam等下载器")),
                F("GmPauseMaintenanceV1", T("对局阻止自动维护"), T("后台治理开启时对局中阻止新的Windows自动维护开始，智能切出时恢复，竞技切出时保持，退局恢复"), T("维护任务竞争资源；不中止已在运行的维护")),
                F("OverviewTelemetry", T("概览硬件/占用监控"), T("显示CPU/GPU/内存/显示器型号与CPU/GPU/内存占用；窗口前台且无对局每2秒刷新，对局中或失焦每10秒；GPU读取连续失败3次后本次运行暂停读取；隐藏或离页停止读取"), T("查看资源状态，不测游戏FPS，不采集游戏帧率")),
                F("TuningCheckpoint", Lang.T("checkpoint.title"), Lang.T("checkpoint.description"), Lang.T("checkpoint.operation")),
                F("ModeSmart", T("智能模式"), T("游戏前台期间完整范围治理（带窗口的应用也纳入）；切出释放并保护前台"), T("常切屏、兼顾浏览器/语音；切屏不全清优先级/绑核")),
                F("ModeCompetitive", T("竞技模式"), T("较广治理，切出保留，合格软件前台不豁免；保护游戏、白名单、必要依赖"), T("后台争用；用户会话范围回归2223，不普压Session0服务")),
                F("ManagedPower2223", T("托管电源"), T("核验台式机按CPU匹配新版预置，CPU/平台无法安全匹配保留原计划；笔记本、检测中或未知机型沿用3.1.1.0旧策略；不靠电池判机型，UPS不当笔记本；智能/竞技共用所选策略参数；无来源选择器，旧手选无效；复制标准模板，按AC/DC及架构规则逐项设置；对局中参数漂移原地写回，结构不符或被切走才重建，不设累计上限"), T("按厂商与设备型号自动识别掌机（含ROG Ally和GPD WIN系列）；掌机不切换，不创建/维护托管计划，指定已有计划也不接管，保留原选择偏好，交给系统和厂商软件管理；不把S0或带电池单独视为掌机；维护避开实验室持有参数，换计划先恢复实验室，退局还原；可能增耗增热")),
                F("ManagedPowerDynamic", T("托管电源动态参数"), T("交流AC与电池DC分别设置；旧策略采用原竞技基线，台式机新版按CPU匹配，智能/竞技共用；按CPU拓扑与供电特征调整处理器、停泊、EPP与睿频，沿用旧策略设备DC放宽规则；场景/升档/切出不改参数"), T("由软件调度时自动计算，无额外开关；不切换/指定已有计划优先，退局恢复；实验室覆盖按自身原值恢复")),
                F("AutoLaptopPerformanceV2", T("笔记本厂商性能模式"), T("在顶部策略设置→对局电源下方开启；仅在已核验支持的笔记本显示，检测中及台式机等不支持设备隐藏；联想 SmartFan 核验原档，ASUS 通过运行中的 G-Helper 前五个配置档切 Turbo，蓝天 (Clevo) 开启后才加载原厂 InsydeDCHU 驱动切性能档，退局恢复原档（档位读自厂商设置记录，无法直接从 EC 读回）"), T("默认关；交流供电、游戏会话且电源非不切换；ASUS DSTS 仅用于接口识别，保留已有自定义 Turbo/全速；外部改档让出，增热/噪声，不等于Windows电源计划")),
                F("GameDvrOff", T("关闭Game DVR与Xbox后台录制"), T("守护开启期间关闭Windows后台游戏录制，即时回放与录制热键不可用"), T("录制占编码/GPU/磁盘；关开关、停守护或退出还原；需要录屏时关闭")),
                F(GameMode.EnglishInputPreferenceKey, Lang.T("englishinput.title"), Lang.T("englishinput.detail"), Lang.T("englishinput.scene")),
                F("WindowedOptimizations", T("窗口化游戏优化"), T("开启/关闭窗口与无边框DX10/11游戏的翻转呈现优化；直接写Windows显卡设置，同一设置里的其他项不动"), T("Win11≥22H2；更改后重启游戏；退出保留，卸载或清除数据按记录还原")),
                F("ConfigurationPresets", T("一键配置"), T("预览并依次应用推荐或极限预设，逐项报告结果和跳过原因；撤销保留之后手动修改的设置"), T("两个预设都可能降低部分系统防护，部分改动需要重启")),
                F("LabCpuIdleStrategyV1", T("实验室·CPU空闲策略"), T("跟随当前计划基准/提高空闲门槛，在计划生效后覆盖当前计划，无需托管") + T("；禁止CPU空闲只适合手动超频、全核锁定固定频率的平台，原厂频率的CPU尤其笔记本会降低睿频和帧数"), T("交流对局唤醒瓶颈；关闭/切策略/换计划恢复该计划原值，退局恢复")),
                F("GpuOverclock", T("显卡超频"), T("显卡页手动超频：NVIDIA 调核心/显存频率偏移，AMD 调核心/显存最高频率；功耗上限（默认百分比）、温度上限（仅NVIDIA）、锁定核心频率、核心电压（NVIDIA为额外电压百分比，AMD为毫伏）、电压-频率曲线与降压（仅NVIDIA，用曲线时代替核心偏移）、风扇自动/固定/自定义曲线；5 套配置，可设启动时应用。Pavise 运行期间常驻，退出、关机时恢复原值"), T("显卡有余量想多拿帧数或压温降噪时；不稳定会导致游戏或驱动崩溃，检测到驱动重置或上次异常退出时自动恢复默认并暂停，需用户确认后再开")),
                F("GpuSpoof", Lang.T("env.gpu.spoof.toggle"),
                    string.Join(" ", Lang.T("env.gpu.spoof.ai.purpose"), Lang.T("env.gpu.spoof.platform.desktop"),
                        Lang.T("env.gpu.spoof.platform.mobile").TrimEnd('.', '。')), Lang.T("env.gpu.spoof.ai.scene")),
                F("Whitelist", T("白名单与依赖保护"), T("从运行进程/EXE/拖放添加路径/家族保护；可手动添加外设关键词（进程名/文件描述/产品名/公司名包含即按外设保护，至少2字）；运行列表含浏览器、聊天/开发工具及最小化/托盘应用，排除系统与反作弊；内置七类：Windows系统进程、网游加速器、显卡驱动与硬件功耗散热控制、反作弊与游戏保护组件（一律仅保护，不进普通后台治理）、输入音频与外设驱动链、直播与推流工具、语音通话软件（KOOK/YY/TeamSpeak/Mumble/Discord，进程名须与程序文件名一致）；可查看目录并按具体名称搜索；进程访问受限历史有记录时显示，可查看/清空；直播主程序及专用组件保护已核验子孙，父进程退出后仍保留存活成员，独立组件单独识别，开启「压制家族进程」时继续保护；来源筛选、移除、恢复平台保护、恢复预设（删除全部自定义）"), T("保护语音/外设/录屏/直播；过宽放过负载，无逐项限速")),
                F("GameLibrary", T("游戏库/自动入库/忽略名单"), T("添加程序/运行目标（含最小化/托盘游戏）、平台扫描/自动收录、搜索、重命名、换/还原封面、移除/撤销忽略；卡片深度调优含核心范围、渲染线程调度、ReBAR、全屏优化、CFG；英雄联盟卡片另有压制家族进程"), T("识别游戏；自动收录默认关闭，移除后防重复收录；入库仅待检测；入场须连续两窗有画面提交且GPU 3D≥3%，或≥10%且家族最高，无GPU数据不入场；强制接管除外，以前已确认渲染且文件未变的登记exe启动即入场，入场后低负载不退；已确认进程不被启动器改写；登记启动器仍切到渲染进程")),
                F("GameForceTrigger", T("逐游戏强制接管"), T("对有明确EXE的游戏开启（需确认），该EXE进程存在即保持游戏会话"), T("正常识别失败时使用；误用于普通程序会错误触发游戏策略")),
                F("GameCoreIsolation", T("逐游戏核心隔离/核心选择"), T("后台避让游戏整颗物理核；按全部/P核/E核/CCD(含缓存)/无SMT/补全SMT快捷选核；手动范围优先于游戏自设的线程分配，照常绑定并记录接管线程数；落核停止区分访问被拒、恢复未结清与读回不符，保留原始阶段和错误码，不凭权限失败断言反作弊拦截"), T("有备用核且拓扑/分配可靠；范围过小可能回退，不隔离中断")),
                F("GameCriticalThreadHardRuleV1", T("逐游戏亲和性模式"), T("窗口只提供手动选核，在 CPU 格子里选一到四个逻辑 CPU，仅手动模式可开启整核避让。没有有效的手动选核时不能开启。自动双核已移除，旧的自动双核、专核强化、旧自动模式和多核协同都按关闭处理。只调优先级的旧方案、对照和温和提优按关闭处理。"), T("选核遵守游戏核心范围；整核避让后其他线程至少留两颗物理核；编辑下局生效，关闭立即恢复")),
                F("LolColumnEnabled", T("英雄联盟专属卡片"), T("游戏库有LoL时卡片自动启用，提供借壳启动与对局真无头两个开关"), T("需核验LOL/客户端身份；受客户端版本影响")),
                F("LolColumnCleanupEnabled", T("LoL借壳启动"), T("正常登录后LCU确认大厅可用，精确结束WeGame、Cross及腾讯附加进程；不注入、不改内存、不碰游戏文件；立即净化可手动执行（需LCU就绪）"), T("平台附属持续占用；WeGame社交/助手暂不可用")),
                F("LolColumnHeadlessEnabled", T("LoL对局真无头"), T("进入对局后用LCU原生接口关闭大厅界面，对局结束由守护链拉起；大厅反复重生达上限本局熔断恢复；恢复界面可手动拉起"), T("大厅占CPU/GPU；需可靠客户端接口")),
                F("LolAddonCleanup", T("LOL插件检查/删除"), T("游戏卡片后台检查并提示可清理附加层，点击进入专属优化，用户确认后删除"), T("英雄联盟实打实的减负项：清掉AI教练、录制等附加层；须先完全退出LoL与WeGame，删除不可恢复，客户端更新或修复会重新下载")),
                F("ManualMemoryCleanup", T("手动极限清理"), T("概览内存卡手动执行，需管理员；游戏中仅回收Pavise自身内存；非游戏时合并页面、工作集、文件缓存、注册表缓存、修改页、待机列表"), T("手动释放内存；清空缓存可能增加后续重载/卡顿")),
                F("Checkup", T("体检"), T("约3秒快速只读采样，可取消/重新体检；按结果提供下列修复入口"), T("系统排障；不测FPS、1% low、帧时间或输入延迟")),
                F("SettingsStartup", T("开机启动"), T("管理Pavise管理员登录启动任务，后台启动进托盘"), T("需要自动守护")),
                F("AutoHideOnGame", T("入局自动隐藏"), T("检测到游戏10秒后收回托盘，每局一次，保留后台守护"), T("减少界面干扰/可见刷新")),
                F("GameExitGrace", T("退出宽限"), T("游戏证据暂失后等0/2/5/8/15/30秒（默认8）再恢复会话策略，后台压制先解除不受等待影响"), T("避免短暂重启导致反复切换；0秒可能把进程交接误判退局；会延迟退局恢复")),
                F("ShaderCleanup", T("着色器缓存清理"), T("手动删受支持的着色器缓存"), T("排查旧/坏缓存；重编译可能卡顿，不宜每局清")),
                F("SettingsReset", T("重置设置"), T("清空设置、游戏库、白名单、忽略记录和日志后重开，保护原值恢复记录；对局中拒绝"), T("错误配置排障；先恢复已拥有的系统修改，会丢相应偏好")),
                F("SettingsAppearance", T("视觉定制/窗口/托盘"), T("外观页顶部调整界面缩放（跟随Windows或100%–300%）；语言/明暗/背景图/背景浓度/模式配色；") + MotionCount() + T("款动效（") + (IsPortuguese ? CoreMotionCatalog.PortugueseChoices : T(CoreMotionCatalog.ChineseChoices)) + T("）用静态缩略图选择，两模式可同选，选中即应用/恢复默认；概览动效开合/旋转/蓄能脉冲，配色随主题，失焦/隐藏/离页/对局停播；拖动/最小化/托盘开关"), T("界面可读性，不增帧")),
                F("LogWritesEnabled", T("写入日志"), T("启停Pavise运行日志写入"), T("减少日志写入或保留排障证据；关闭后记录不完整")),
                F("LogManagement", T("诊断日志"), T("设置→维护→诊断日志。「异常」显示警告和错误，「普通信息」显示信息和成功记录。两个页签共用同一份诊断日志，清空会同时清除两页记录。可从任一页选择保存位置和文件名，导出完整原始日志。关闭写入后仍可导出已有记录。"), T("不重新采样或执行调度；记录不足不代表成功；清空不还原系统")),
                F("SettingsLogsUninstall", T("版本/说明/支持/卸载"), T("版本说明/官网/源码/捐赠；卸载先恢复"), T("版本核验；说明仅展示一次")),
                F("SoftwareUpdate", T("软件内更新/失败手动下载"), T("在设置→关于中检查更新；验签下载EXE，显示下载/校验/安装进度；检查和下载可取消，取消后可重新检查，不将旧版误报为新版；更新期间禁止退出、替换不可取消；安全退出后原位替换，新版启动确认后删除旧版并同步启动入口；失败同一弹窗转手动更新、解除关闭限制，提供夸克官网入口/GitHub"), T("退局/维护结束后联网管理员操作；保留个人数据/恢复资产；替换失败先回滚，不强杀活跃进程；备用下载按页说明更新")),
                F("SettingsAiTuning", T("AI调优提示词"), T("只读汇总硬件/全部功能/设置，补充目标、预览/复制"), T("供自选AI建议，不联网/应用")),
                F("McpServer", T("MCP服务"), T("设置→AI开启后只在本机127.0.0.1提供MCP接口，凭连接密钥让Claude/Cursor等AI客户端读取硬件、全部功能与当前设置并直接调整，含游戏库、逐游戏配置、白名单与体检修复；不开放重置设置/着色器缓存清理/LOL插件删除/卸载/安装更新"), T("让外部AI直接调优；默认关，选好所用AI点复制给AI即可连接，连接密钥可重置"))
            };
        }

        private static Feature[] CheckupFeatures()
        {
            return new[] {
                F("AuditGpuIrqRestore", T("体检·恢复显卡中断配置"), T("还原本工具拥有的旧版体检显卡IRQ放置；当前设备中断分配请用设备中断页；1.x/2.x留下的中断迁移与中断优先级不再恢复"), T("撤销本工具中断调整或处理残留；依记录恢复，按提示重启")),
                F("AuditMsi", T("体检·显卡MSI中断修复"), T("将当前显卡已有MSISupported=0修复为1，可恢复"), T("显卡MSI被明确关闭；不为所有设备强造设置，重启显卡驱动立即生效；与中断放置不同")),
                F("AuditMemoryCompression", T("体检·内存压缩修复"), T("读取内存压缩/页面合并，压缩关闭时可启用，并按记录恢复"), T("排查内存压力；本项不是关闭内存压缩")),
                F("AuditNetworkThrottle", T("体检·网络限流值修复"), T("异常NetworkThrottlingIndex修复到10；1–70和0xFFFFFFFF均有效，后者关闭网络节流，保留不改"), T("不因非默认而修复；旧版修复记录仍可恢复；联网异常应撤回")),
                F("AuditLinkMetric", T("体检·有线优先修复"), T("有可靠有线网关却默认走Wi-Fi时调整有线metric；撤销回自动metric"), T("路由选择异常且无歧义；不承诺保留任意原手动metric")),
                F("AuditFth", T("体检·容错堆FTH修复"), T("对命中程序登记FTH排除、移除已挂载兼容补丁引用并保留文件，可恢复"), T("FTH补丁确实介入；可能影响容错，不是全局关闭所有兼容机制")),
                F("AuditFixAll", T("体检·一键修复"), T("依次执行当前符合条件的体检修复，保留MSI/FTH等确认流程"), T("确诊后手动执行，非开启全部优化")),
                F("AuditPlatform", T("体检·平台能力检测"), T("检查显卡清单、NVIDIA接口、CPU Sets分区、EcoQoS、Windows版本、3D V-Cache驱动与Windows游戏模式"), T("能力不等于可由Pavise开关")),
                F("AuditCpu", T("体检·CPU/后台负载检测"), T("检查CPU拓扑、整机占用、近7天降频事件、后台占用前三和灯效常驻软件"), T("定位调度/功耗/后台争用线索")),
                F("AuditMemory", T("体检·内存检测"), T("检查内存容量/使用率/余量、页面文件、频率、条数/通道布局及压缩/页面合并"), T("发现内存压力或配置线索；不提供XMP/内存超频")),
                F("AuditGraphics", T("体检·显示/图形检测"), T("检查主屏/多屏刷新率、NVIDIA降频标记、ReBAR、HAGS、MPO、Game DVR"), T("发现呈现与驱动配置线索；异常可一键修复")),
                F("AuditPower", T("体检·电源/系统检测"), T("检查当前计划、节能模式、供电、核心停泊、无输入降级及Ryzen分支预测优化的系统版本线索"), T("定位电源策略/系统版本问题，不直接修改BIOS")),
                F("AuditInput", T("体检·输入链检测"), T("检查键鼠连接类型/蓝牙、筛选键、辅助功能热键拦截和第三方ThreadDpcEnable改动"), T("排查输入体验线索，不测真实端到端输入延迟")),
                F("AuditStorageNetwork", T("体检·存储/网络检测"), T("检查DirectStorage/BypassIO直通/阻塞原因、链路、默认路由、限流值"), T("定位存储过滤/网络配置，无网络内核旁路")),
                F("AuditResults", T("体检·结论/证据/恢复记录"), T("汇总问题线索、证据等级、操作入口、显卡中断恢复记录"), T("区分建议/检测/修复，不是增帧测试"))
            };
        }

        private static string MotionCount()
        {
            return CoreMotionCatalog.ChineseChoices.Split('/').Length.ToString(CultureInfo.InvariantCulture);
        }

        private static string Configuration(string key, GameMode mode)
        {
            try
            {
                PolicyItem item = PolicyCatalog.ItemOf(key);
                if (item != null)
                {
                    string value = PolicyResolver.RawGlobalValue(key);
                    if (key == "PerformancePreset") return value == "1" ? T("竞技") : T("智能");
                    if (key == "PowerPlanOn") return PowerConfiguration();
                    // 渲染线程调度的全局值只是总闸 逐游戏开关和方案见下文
                    if (key == PolicyCatalog.KeyGameScheduling) return value == "1" ? T("总闸开；逐游戏见下文") : T("总闸关（逐游戏开关不生效）");
                    if (key == "GmBoost" || key == ThreadBoostSelection.Key) return T("逐游戏见下文，默认开");
                    if (key == BoostScope.Key) return T("全局默认=") + CatalogLanguage(() => BoostScope.ChoiceLabel(value)) + T("；逐游戏见下文");
                    if (key == "GameFamilyBackground") return T("仅英雄联盟条目，默认关");
                    if (key == PolicyCatalog.KeyGameFrameGeneration) return T("逐游戏见下文，默认关");
                    if (key == PolicyCatalog.KeyGameFrameMultiplier) return T("逐游戏保存，默认2×");
                    if (key == "GmAutoCoresV2" || key == "GameNvRebarV1" || key == PolicyCatalog.KeyGameNvMaxPerf || key == "GameDisableFullscreenOptimizationsV1" || key == PolicyCatalog.KeyGameControlFlowGuard || key == PolicyCatalog.KeyGameCetShadowStack || key == PolicyCatalog.KeyGameAceSuppression) return T("逐游戏见下文，默认关");
                    if (item.Kind == PolicyValueKind.Bool) return OnOff(value == "1");
                    return value == "on" ? T("开启") : value == "off" ? T("关闭") : T("保存值未知");
                }
                switch (key)
                {
                    case "GmAwake": return T("自动随前台游戏执行");
                    case "GmPauseDl": return T("随后台治理") + OnOff(PolicyResolver.Global().SuppressBackground) + T("；任务活动未核验");
                    case "GmPauseMaintenanceV1": return T("随后台治理") + OnOff(PolicyResolver.Global().SuppressBackground);
                    case "ModeSmart": case "ModeCompetitive": return T("全局模式=") + (PolicyResolver.RawGlobalValue("PerformancePreset") == "1" ? T("竞技") : T("智能"));
                    case "GameModeOn": return BoolConfiguration(key, true);
                    case "LogWritesEnabled": return BoolConfiguration(key, true);
                    case "OverviewTelemetry": return T("运行时只读显示");
                    case "TuningCheckpoint": return Lang.T("checkpoint.operation");
                    case "SettingsAppearance": return T("智能动效=") + CoreMotionCatalog.Name(CoreMotionPreferences.Get(PerformancePreset.Standard)) + T("；电竞动效=") + CoreMotionCatalog.Name(CoreMotionPreferences.Get(PerformancePreset.Competitive));
                    case "GameForceTrigger": return T("逐游戏设置见下文");
                    case "ManagedPower2223": case "ManagedPowerDynamic": return PowerConfiguration();
                    case "AutoLaptopPerformanceV2": return BoolConfiguration(key, false) + T("；接口=")
                        + (mode == null || !mode.LaptopPerformance.SupportKnown ? T("未核验") : mode.LaptopPerformance.Supported ? T("已确认支持") : T("未确认兼容接口"));
                    case "GameDvrOff": return BoolConfiguration(key, true);
                    case GameMode.EnglishInputPreferenceKey: return BoolConfiguration(key, false);
                    case "WindowedOptimizations": return WindowedConfiguration();
                    case "LolColumnEnabled": case "LolColumnCleanupEnabled": case "LolColumnHeadlessEnabled": return BoolConfiguration(key, false);
                    case "GpuSpoof": return GpuSpoofConfiguration();
                    case "GpuOverclock": return GpuOverclockConfiguration();
                    case "LabCpuIdleStrategyV1": { string selected = LaboratorySelection.CanonicalIdle(Settings.LoadStr(key, "default")); return selected == "threshold" ? T("提高空闲门槛") : selected == "disabled" ? T("禁止CPU空闲") : T("跟随原策略"); }
                    case "GameLibrary": return BoolConfiguration("GmAutoAdd", false) + T("（自动入库）；逐游戏摘要见下文。");
                    case "GameExitGrace": return mode == null ? T("未取得会话对象，未读取宽限值。") : T("保存宽限=") + mode.ExitGraceSeconds.ToString(CultureInfo.InvariantCulture) + T("秒。");
                    case "AutoHideOnGame": return BoolConfiguration(key, true);
                    case "SettingsStartup": return T("启动任务未核验");
                    case "SoftwareUpdate": return SelfUpdateGate.IsBusy ? T("正在更新，退出已锁定") : T("未开始更新");
                    case "GameCoreIsolation": case "GameCriticalThreadHardRuleV1": return T("逐游戏设置见下文");
                    case "Whitelist": return T("保留预置及用户规则（不导出路径）");
                    default:
                        PerformanceAction action = PerformanceActionCatalog.Find(key);
                        if (action != null) return BoolConfiguration(key, false);
                        return "—";
                }
            }
            catch { return T("未知（读取失败）"); }
        }

        private static string PowerConfiguration()
        {
            if (PowerPlan.HandheldBypass) return T("掌机自动不切换（系统和厂商软件管理）");
            string choice = PowerPlan.EffectivePlanId;
            if (choice == "off") return T("不切换");
            if (choice == "managed") return T("由软件调度");
            return T("指定已有计划（名称/GUID省略）");
        }

        private static string BoolConfiguration(string key, bool fallback)
        {
            try
            {
                bool value;
                return Settings.TryLoadStoredBool(key, out value)
                    ? OnOff(value) : T("默认") + OnOff(fallback);
            }
            catch { return T("未核验（读取失败）"); }
        }

        private static string OnOff(bool value) { return value ? T("开") : T("关"); }

        // 按系统里的实际值报告 字段不存在时按系统默认
        private static string WindowedConfiguration()
        {
            WindowedOptimization windowed = WindowedOptimization.Current;
            bool on;
            if (!windowed.Supported) return T("本机不适用（需Win11 22H2+）");
            if (!windowed.TryReadState(out on)) return T("未知（读取失败）");
            return (on ? T("开启") : T("关闭")) + (windowed.HasResidue ? T("（Pavise改过，卸载或清除数据时还原）") : T("（系统设置）"));
        }

        // 按设备上的实际名称报告 不看开关记录
        private static string GpuOverclockConfiguration()
        {
            string paused = GpuOverclock.SuspendReason;
            string state = paused.Length > 0 && paused != "restore-pending" ? T("已暂停（异常退出或驱动重置后需确认）") : GpuOverclock.Status;
            return state + T("；启动时应用") + OnOff(GpuOverclock.ApplyAtStartup) + T("；当前配置 ") + GpuOverclock.Describe(GpuOverclock.Current);
        }

        private static string GpuSpoofConfiguration()
        {
            GpuSpoofSnapshot snapshot = GpuSpoof.Read();
            if (snapshot.Error.Length > 0) return snapshot.ReadErrorText;
            if (!snapshot.CanRestart) return Lang.T(snapshot.Uncertain ? "env.gpu.spoof.state.uncertain" : "env.gpu.spoof.state.none");
            string status;
            if (snapshot.Partial) status = "env.gpu.spoof.state.partial";
            else if (snapshot.On) status = snapshot.ReadbackMatches == true ? "env.gpu.spoof.state.active" : "env.gpu.spoof.state.pending";
            else if (snapshot.RecoveryRestartPending || snapshot.ReadbackMatches == false) status = "env.gpu.spoof.state.restorepending";
            else status = snapshot.CanRestore ? "env.gpu.spoof.state.recoverable" : "env.gpu.spoof.state.off";
            return Lang.T(status);
        }

        private static void AppendProfiles(StringBuilder text, GameMode mode)
        {
            text.AppendLine(); text.AppendLine(T("【逐游戏设置（不含路径）】"));
            if (mode == null) { text.AppendLine(T("未取得游戏会话对象，游戏库配置未核验。")); return; }
            try
            {
                List<GameProfile> profiles = mode.GetProfiles();
                if (profiles.Count == 0) text.AppendLine(T("当前没有已入库游戏。"));
                int number = 0;
                foreach (GameProfile profile in profiles)
                {
                    text.AppendLine(T("游戏") + (++number).ToString(CultureInfo.InvariantCulture) + T("：") + SafeName(profile.Name));
                    text.AppendLine(T("  [GameForceTrigger] 强制接管=") + OnOff(profile.ForceTrigger));
                    text.AppendLine(T("  [GmGameSchedulingV1] 渲染线程亲和性=") + GameSchedulingState(profile) + T("；是否实际已放置未核验。"));
                    PolicySnapshot game = PolicyResolver.For(profile);
                    text.AppendLine(T("  [GmBoost] 性能优先级=") + OnOff(game.BoostGame) + (profile.Overrides.ContainsKey("GmBoost") ? T("（逐游戏保存）") : T("（默认）")));
                    text.AppendLine(T("  [GmThreadBoostStrategyV1] 游戏线程提优=") + OnOff(game.ThreadBoostOn) + (profile.Overrides.ContainsKey(ThreadBoostSelection.Key) ? T("（逐游戏保存）") : T("（默认）")));
                    text.AppendLine(T("  [GmBoostScopeV1] 提优范围=") + CatalogLanguage(() => BoostScope.ChoiceLabel(BoostScope.Choice(profile))) + (BoostScope.HasGameChoice(profile.Id) ? T("（逐游戏保存）") : T("（默认）")));
                    text.AppendLine("  [" + FrameGenerationService.PreferenceKey + "] " + CatalogText("lib.framegen") + "=" + OnOff(FrameGenerationService.IsEnabled(profile)));
                    text.AppendLine("  [" + FrameGenerationService.MultiplierKey + "] " + CatalogText("lib.framegen.multiplier") + "=" + FrameGenerationService.MultiplierFor(profile) + "×");
                    if (FamilyBoundary.SupportsLolOptimization(profile.ExecutablePath))
                        text.AppendLine("  [GameFamilyBackground] " + CatalogText("lib.family.suppress") + T("：") + OnOff(profile.SuppressFamilyBackground));
                    foreach (string key in new[] { "GmAutoCoresV2", "GameNvRebarV1", PolicyCatalog.KeyGameNvMaxPerf, "GameDisableFullscreenOptimizationsV1", PolicyCatalog.KeyGameControlFlowGuard, PolicyCatalog.KeyGameCetShadowStack })
                    {
                        string value;
                        bool specified = profile.Overrides.TryGetValue(key, out value);
                        if (!specified) value = PolicyResolver.RawGlobalValue(key);
                        text.AppendLine("  [" + key + "] " + (specified ? T("逐游戏保存=") : T("未逐游戏设置，默认=")) + OnOff(value == "1" || value == "2") + (value == "2" ? " 1.5 GB" : ""));
                    }
                    // ACE 压制只在逐游戏保存过时列出 没列出的游戏就是默认关 省提示词篇幅
                    string ace;
                    if (profile.Overrides.TryGetValue(PolicyCatalog.KeyGameAceSuppression, out ace))
                        text.AppendLine("  [" + PolicyCatalog.KeyGameAceSuppression + "] " + T("逐游戏保存=") + OnOff(ace == "1"));
                    string coreRaw;
                    profile.Overrides.TryGetValue(ManualCorePlan.Key, out coreRaw);
                    ManualCorePlan plan = ManualCorePlan.Parse(coreRaw);
                    text.AppendLine("  [GmManualCorePlanV2] " + (plan == null ? T("未保存有效手动核心计划") : T("逻辑处理器掩码=0x") + plan.GameMask.ToString("X", CultureInfo.InvariantCulture) + T("；后台核心隔离=") + OnOff(plan.Isolation) + T("；硬亲和性=") + OnOff(plan.HardAffinity)) + T("；本机拓扑适用性未核验。"));
                }
                StandbyCleanerOptions cleaner = mode.StandbyCleaningOptions;
                if (cleaner != null) text.AppendLine(T("[GmStandbyCleanerOptionsV1] 保存阈值：待机列表=") + cleaner.ListMegabytes + T("MB，空闲内存=") + cleaner.FreeMegabytes + T("MB，轮询=") + cleaner.PollingMilliseconds + T("ms；是否实际已触发清理未核验。"));
            }
            catch { text.AppendLine(T("部分游戏配置读取失败，未核验；不能按无配置处理。")); }
        }

        // 逐游戏渲染线程亲和性 开关是否生效 加上要运行的模式（含整核避让）
        internal static string GameSchedulingState(GameProfile profile)
        {
            string raw = CriticalThreadRule.Raw(profile);
            CriticalThreadRule stored = PolicyResolver.StoredSchedulingRule(profile);
            bool on = PolicyResolver.For(profile).GameSchedulingOn;
            string strategy;
            if (stored == null) strategy = T("已保存模式无效");
            else if (raw == null) strategy = T("未保存模式");
            else if (stored.IsOff) strategy = T("模式为关闭");
            else strategy = T("已保存") + StrategyName(stored);
            return (on ? T("开") : T("关")) + T("；") + strategy;
        }

        // 中英文提示词沿用中文模式名 葡萄牙语提示词翻译为界面用语 旧方案先换算成运行模式
        private static string StrategyName(CriticalThreadRule rule)
        {
            CriticalThreadRule effective = CriticalThreadRule.ParseForRuntime(rule.Encode());
            if (effective == null || effective.IsOff) return T("关闭");
            if (effective.IsManualPin) return T("手动·CPU") + CpuTopology.DescribeRanges(effective.ManualMask) + (effective.ClearCore ? T("·整核避让") : "");
            return T("关闭");
        }

        private static string SafeName(string value)
        {
            string replaceResult = (value ?? T("未命名游戏")).Replace('\r', ' ').Replace('\n', ' ');
            if (Regex.IsMatch(replaceResult, @"[A-Za-z]:[\\/]|\\\\")) return T("名称含路径，已省略");
            return replaceResult;
        }

    }
}
