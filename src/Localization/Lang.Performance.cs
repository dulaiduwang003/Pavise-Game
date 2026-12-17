using System.Collections.Generic;

namespace PaviseApp
{
    internal static partial class Lang
    {
        internal static string SystemEnhancementKey(string partName)
        {
            return "env.enhance." + char.ToLowerInvariant(partName[0]) + partName.Substring(1);
        }

        private static void AddPerformanceMessages(Dictionary<string, string[]> messages)
        {
            messages.Add("retired.restore.title", new[] { "已还原旧版设置", "Legacy settings restored", null, "Configurações antigas restauradas", "已還原舊版設定" });
            messages.Add("retired.restore.intro", new[] {
                "以下设置曾被 Pavise 旧版功能改动，现已还原。这些功能已下架。",
                "Pavise restored the settings below. They were changed by features that have since been removed.",
                null,
                "O Pavise restaurou as configurações abaixo. Elas haviam sido alteradas por recursos que foram removidos.",
                "以下設定曾由 Pavise 舊版功能變更，目前已還原。這些功能已下架。"
            });
            messages.Add("retired.restore.item", new[] { "{0}（{1}）", "{0} ({1})", null, "{0} ({1})", "{0}（{1}）" });
            messages.Add("retired.restore.afterRestart", new[] { "重启后生效", "takes effect after restart", null, "entra em vigor após reiniciar", "重新啟動後生效" });
            messages.Add("retired.restore.applied", new[] { "已生效", "in effect", null, "em vigor", "已生效" });
            messages.Add("retired.restore.noRestart", new[] { "无需重启", "no restart needed", null, "não precisa reiniciar", "無需重新啟動" });
            messages.Add("retired.restore.recommend", new[] {
                "建议重启电脑，让所有改动生效。",
                "We recommend restarting your computer so all changes take effect.",
                null,
                "Recomendamos reiniciar o computador para que todas as alterações entrem em vigor.",
                "建議重新啟動電腦，讓所有變更生效。"
            });
            messages.Add("retired.restore.restart", new[] { "立即重启", "Restart now", null, "Reiniciar agora", "立即重新啟動" });
            messages.Add("retired.restore.later", new[] { "稍后", "Later", null, "Mais tarde", "稍後" });
            messages.Add("retired.restore.confirmTitle", new[] { "重启电脑", "Restart computer", null, "Reiniciar o computador", "重新啟動電腦" });
            messages.Add("retired.restore.confirmBody", new[] {
                "确定现在重启电脑吗？请先保存正在处理的文件。",
                "Restart the computer now? Save any open work first.",
                null,
                "Reiniciar o computador agora? Salve seu trabalho antes de continuar.",
                "確定現在重新啟動電腦嗎？請先儲存處理中的檔案。"
            });
            messages.Add("retired.restore.restartFailed", new[] {
                "Pavise 无法重启电脑，请从 Windows 开始菜单手动重启。",
                "Pavise could not restart the computer. Restart it from the Windows Start menu.",
                null,
                "O Pavise não conseguiu reiniciar o computador. Reinicie pelo menu Iniciar do Windows.",
                "Pavise 無法重新啟動電腦，請從 Windows 開始功能表手動重新啟動。"
            });
            messages.Add("retired.restore.EnvQuantumProfileV1", new[] { "前台时间片", "Foreground app time slice", null, "Fatia de tempo dos aplicativos em primeiro plano", "前景程式的時間片" });
            messages.Add("retired.restore.EnvNtfsLastAccessV1", new[] { "NTFS 最后访问时间", "NTFS last access time", null, "Hora do último acesso no NTFS", "NTFS 上次存取時間" });
            messages.Add("retired.restore.MatchVisualEffectsV1", new[] { "Windows 视觉效果", "Windows visual effects", null, "Efeitos visuais do Windows", "Windows 視覺效果" });
            messages.Add("retired.restore.AutoBackgroundFpsV1", new[] { "NVIDIA 后台帧率限制", "NVIDIA background frame rate limit", null, "Limite de FPS em segundo plano da NVIDIA", "NVIDIA 背景畫面更新率上限" });
            messages.Add("retired.restore.AutoDefenderResourcesV1", new[] { "Defender 游戏资源扫描排除", "Defender scan exclusions for game files", null, "Exclusões de verificação do Defender para arquivos de jogos", "Defender 遊戲檔案掃描排除項目" });
            messages.Add("retired.restore.AutoDefenderSessionV1", new[] { "Defender 对局中暂停扫描", "Defender scan pauses during matches", null, "Pausa na verificação do Defender durante partidas", "Defender 對戰期間暫停掃描" });
            messages.Add("retired.restore.AutoNtfsShortNamesV1", new[] { "NTFS 8.3 短文件名", "NTFS 8.3 short file names", null, "Nomes de arquivos curtos (8.3) do NTFS", "NTFS 8.3 短檔名" });

            messages.Add("tuning.intro.title", new string[2] { "环境设置使用提示", "About Environment settings" });
            messages.Add("tuning.intro.body", new string[2] {
                "不熟悉这里的选项？保持默认即可，不调整也没关系。\n\nPavise 的核心功能会在游戏调度中按配置自动运行，包括对局中的资源编排与后台治理，无需在这里逐项设置。\n\n这里只是苍蝇再小也是肉，按需选择即可。",
                "Not sure what these options do? Leave the defaults as they are. There is no need to adjust them.\n\nPavise's core features run automatically during game scheduling according to your configuration, including resource orchestration and background governance during matches. You do not need to configure them one by one here.\n\nThese are just small extras; every little bit counts. Choose what suits you."
            });
            messages.Add("tuning.intro.accept", new string[2] { "知道了", "Got it" });
            messages.Add("tuning.intro.countdown", new string[2] { "知道了（{0} 秒）", "Got it ({0}s)" });
            messages.Add("v15.about.identity", new string[2] { "Windows 性能守护", "Windows performance guardian" });
            messages.Add("v20.about.system", new string[2] { "PAVISE // SYSTEM IDENTITY", "PAVISE // SYSTEM IDENTITY" });
            messages.Add("v20.about.build", new string[2] { "当前构建", "CURRENT BUILD" });
            messages.Add("v20.about.platform", new string[2] { "目标平台", "TARGET PLATFORM" });
            messages.Add("v20.about.state", new string[2] { "运行状态", "SYSTEM STATE" });
            messages.Add("v20.about.ready", new string[2] { "已就绪", "READY" });
            messages.Add("v20.about.versionstatus", new string[2] { "版本状态", "VERSION STATUS" });
            messages.Add("v20.about.online", new string[2] { "在线", "ONLINE" });
            messages.Add("v20.about.privacy", new string[2] { "隐私边界", "PRIVACY BOUNDARY" });
            messages.Add("v20.about.privacy.value", new string[2] { "0 项设备数据上传", "0 DEVICE DATA UPLOADS" });
            messages.Add("log.memcompress.1", new string[2] { "读取内存压缩状态失败 未改动", "Reading memory compression state failed; nothing changed" });
            messages.Add("log.memcompress.2", new string[2] { "内存压缩快照写入失败 未改动", "Writing the memory compression snapshot failed; nothing changed" });
            messages.Add("log.memcompress.5", new string[2] { "还原内存压缩未通过校验 记录保留", "Restoring memory compression failed verification; the record is kept" });
            messages.Add("log.memcompress.6", new string[2] { "内存压缩设置已按记录还原", "Memory compression settings restored from the record" });
            messages.Add("v20.nav.report", new string[2] { "体检", "Checkup" });
            messages.Add("v20.advanced.title", new string[2] { "高级", "Advanced" });
            messages.Add("v20.admin.ready", new string[2] { "已就绪", "Ready" });
            messages.Add("v20.log.sub", new string[3] { "查看当前或最近一局的诊断记录", "View diagnostics for the current or latest game session", "現在または直近の対局の診断記録を表示" });
            messages.Add("v20.log.refresh", new string[3] { "立即刷新", "Refresh now", "今すぐ更新" });
            messages.Add("v20.log.system", new string[2] { "系统", "SYSTEM" });
            messages.Add("v20.advanced.back", new string[2] { "返回主界面", "Back to Main" });
            messages.Add("v20.advanced.nav.policy", new string[2] { "优化策略", "Policies" });
            messages.Add("v20.advanced.nav.anticheat", new string[2] { "反作弊", "Anti-cheat" });
            messages.Add("v20.advanced.nav.system", new string[2] { "环境", "Environment" });
            messages.Add("v20.advanced.nav.irq", new string[2] { "设备中断", "Interrupts" });
            messages.Add("v15.library.add", new string[2] { "添加游戏", "Add Game" });
            messages.Add("v15.library.drop", new string[2] { "支持 EXE、LNK、Steam 快捷方式和拖入。所有游戏使用顶部模式。", "Supports EXE, LNK, Steam shortcuts and drag-and-drop. All games use the mode in the title bar." });
            messages.Add("v15.library.running", new string[2] { "运行中", "Running" });
            messages.Add("v15.library.ready", new string[2] { "已就绪", "Ready" });
            messages.Add("v15.library.force", new string[2] { "强制接管", "Forced takeover" });
            messages.Add("v15.library.force.on", new string[2] { "强制接管 已开", "Forced takeover on" });
            messages.Add("v15.library.forced.tag", new string[2] { "强制", "Forced" });
            messages.Add("v15.library.force.confirm", new string[2] { "强制接管 {0}？\r\n\r\n进程存在即保持游戏模式。仅用于手动启停的程序，勿选常驻进程。", "Force takeover for {0}?\r\n\r\nGame mode stays active while it runs. Use only for manually controlled programs, never resident ones." });
            messages.Add("v15.library.force.noexe", new string[2] { "缺少明确的 EXE，无法强制接管。请删除条目并重新选择 EXE。", "Forced takeover needs a specific EXE. Delete the entry and add the EXE again." });
            messages.Add("v15.library.autoadd", new string[2] { "自动入库", "Auto add" });
            messages.Add("v15.library.autoadd.settings", new string[3] { "自动入库设置", "Auto-add settings", "自動登録の設定" });
            messages.Add("v15.library.autoadd.desc", new string[3] { "自动入库要求前台窗口覆盖整个显示器，且 GPU 图形活动达标。窗口化游戏或使用共享运行时的游戏可手动添加。", "Auto add requires the foreground window to cover the entire display and GPU graphics activity to reach the threshold. You can manually add windowed games and games that use a shared runtime.", "自動登録には、最前面のウィンドウが画面全体を覆い、GPU の描画負荷が基準に達している必要があります。ウィンドウモードのゲームや共有ランタイムを使うゲームは手動で追加できます。" });
            messages.Add("log.appgpuabandon.1", new string[2] { "重置 应用显卡偏好 ", "Reset: app GPU preference for " });
            messages.Add("log.appgpuabandon.2", new string[2] { " 的记录无法确认归属 按仅移除记录处理 保留当前系统值", " cannot be claimed; treated as forget-record-only, current system value kept" });
            messages.Add("v14.master", new string[2] { "Pavise 智能守护", "Pavise Smart Guardian" });
            messages.Add("v14.boost.disabled", new string[2] { "游戏提优已关闭", "Game boost is off" });
            messages.Add("v14.boost.wait", new string[2] { "等待游戏画面输出", "Waiting for game frame output" });
            messages.Add("v14.boost.no.renderer", new string[2] { "已识别启动器，等待游戏本体", "Launcher detected, waiting for the game itself" });
            messages.Add("v14.boost.applying", new string[2] { "正在提速 {0}", "Boosting {0}" });
            messages.Add("v14.boost.verified", new string[2] { "已生效 {0}\r\n系统回读已确认", "Active {0}\r\nConfirmed by system read-back" });
            messages.Add("v14.boost.protected", new string[2] { "{0} 的资源调整未确认，原因见诊断日志；线程调度单独核验。", "Resource changes for {0} are unconfirmed; see diagnostic logs. Thread scheduling is checked separately." });
            messages.Add("v14.bg.master", new string[2] { "后台压制 总开关", "Background suppression master switch" });
            messages.Add("v211.link.failed", new string[2] { "打不开浏览器，请手动复制链接访问。", "Could not open a browser; please copy the link and open it manually." });
            messages.Add("v16.device.hags.on", new string[2] { "已开启", "On" });
            messages.Add("t.linkmetric.name", new string[2] { "有线与无线并存时的默认路由", "Default route with wired and wireless both up" });
            messages.Add("t.linkmetric.good", new string[2] { "走有线", "Wired" });
            messages.Add("t.linkmetric.bad", new string[2] { "走无线", "Wireless" });
            messages.Add("linkmetric.ok", new string[2] { "默认路由已在有线口", "The default route is already on the wired adapter" });
            messages.Add("linkmetric.wireless", new string[2] { "有线已连通且带网关，但默认路由走无线。修复将有线跃点设为 5，优先走有线。", "Wired is connected with a gateway, but the default route uses Wi-Fi. Repair sets the wired metric to 5 to prefer wired." });
            messages.Add("linkmetric.repaired", new string[2] { "已由 Pavise 把有线口跃点设为 5，撤销即恢复自动跃点", "Pavise set the wired metric to 5; reverting restores the automatic metric" });
            messages.Add("linkmetric.nowired", new string[2] { "没有带网关的有线口", "No wired adapter with a gateway" });
            messages.Add("linkmetric.ambiguous", new string[2] { "多张有线口都带网关，不猜出口，不修", "More than one wired adapter has a gateway; the exit is not guessed, so nothing is repaired" });
            messages.Add("log.linkmetric.1", new string[2] { "有线跃点写入失败", "Wired metric write failed" });
            messages.Add("log.linkmetric.2", new string[2] { "有线口跃点已设为 5 默认路由改走有线", "Wired metric set to 5; the default route now prefers wired" });
            messages.Add("log.linkmetric.3", new string[2] { "有线跃点恢复失败 记录保留待重试", "Wired metric restore failed; the record is kept for retry" });
            messages.Add("log.linkmetric.4", new string[2] { "有线口已恢复自动跃点", "Wired adapter back on the automatic metric" });
            messages.Add("netthrottle.ok", new string[2] { "当前值 {0} 在正常范围内，无需校正", "Current value {0} is within the normal range; no correction needed" });
            messages.Add("netthrottle.broken", new string[2] { "当前值 {0} 不属于有效配置（1–70 或 0xFFFFFFFF），可修复到系统默认值 10；如网络异常可撤回", "Current value {0} is not valid (1–70 or 0xFFFFFFFF); it can be restored to the system default of 10. Revert if network issues occur" });
            messages.Add("netthrottle.disabled", new string[2] { "当前值 0xFFFFFFFF 表示已关闭网络节流，属于有效配置，保留现状，无需修复", "Current value 0xFFFFFFFF disables network throttling; this is valid and will be preserved, with no repair needed" });
            messages.Add("netthrottle.invalid", new string[2] { "配置值无效", "Invalid setting" });
            messages.Add("netthrottle.absent", new string[2] { "当前未设置该值，即为系统默认，无需校正", "The value is not set, which is the system default; no correction needed" });
            messages.Add("fth.off", new string[2] { "本机容错堆功能已关闭，系统不会给任何程序挂堆垫片。", "The fault tolerant heap is disabled on this machine, so the system will not attach a heap shim to any program." });
            messages.Add("fth.clean", new string[2] { "未发现被挂堆垫片的程序，无需处理。", "No program was found carrying a heap shim; no action required." });
            messages.Add("fth.cleared", new string[2] { "已由 Pavise 解除，垫片文件保留在原处未删除，可随时还原。", "Already removed by Pavise. The shim file is left in place and untouched, so this can be reverted at any time." });
            messages.Add("fth.hit", new string[2] { "系统已给 {0} 挂上容错堆垫片。", "The system has attached a fault-tolerant-heap shim to {0}." });
            messages.Add("fth.hit.why", new string[2] { "{0} 在 {1} 分钟内崩溃 {2} 次，已挂载 FTH 垫片。", "{0} crashed {2} times within {1} minutes, so an FTH shim was attached." });
            messages.Add("gs.noff", new string[2] { "未开启", "Not enabled" });
            messages.Add("env.dvr.waiting", new string[2] { "已开启 · 等待守护启动", "On; waiting for the guard" });
            messages.Add("env.dvr.active", new string[2] { "系统游戏录制已关闭", "Game recording disabled" });
            messages.Add("env.dvr.restored", new string[2] { "原录制设置已恢复", "Recording settings restored" });
            messages.Add("v20.log.paused", new string[3] { "日志记录已关闭 下方为关闭前的记录", "Log writing is off; the entries below predate it", "ログの記録は停止中です。停止前の記録を表示しています" });
            messages.Add("gfx.tab.common", new string[2] { "通用", "General" });
            messages.Add("env.graphics.unknown", new string[2] { "暂时无法读取系统状态", "System state unavailable" });
            messages.Add("env.graphics.off", new string[2] { "当前未开启", "Currently off" });
            messages.Add("lock.external", new string[2] { "系统已开启", "Already on in Windows" });
            messages.Add("env.windowed", new string[2] { "窗口化游戏优化", "Optimizations for windowed games" });
            messages.Add("env.windowed.desc", new string[2] { "让 Win11 22H2+ 上的 DX10/11 窗口与无边框游戏改走翻转呈现，延迟更低，并可用可变刷新率和自动 HDR。更改后重启游戏。直接写入 Windows 显卡设置，退出 Pavise 后保留，同一设置里的其他项不动；卸载或清除数据时还原为改动前的值。", "Lets DX10/11 windowed and borderless games on Windows 11 22H2+ use flip presentation for lower latency, variable refresh rate and Auto HDR. Restart the game after changes. Written straight to the Windows graphics settings and kept after Pavise exits; other entries in the same setting stay untouched. Uninstalling or clearing data restores the value from before the change." });
            messages.Add("env.windowed.owned.on", new string[2] { "已由 Pavise 开启", "Enabled by Pavise" });
            messages.Add("env.windowed.owned.off", new string[2] { "已由 Pavise 关闭", "Disabled by Pavise" });
            messages.Add("env.windowed.failed", new string[2] { "窗口化游戏优化没有改成，系统设置保持原样。", "Windowed game optimizations could not be changed; the Windows setting was left as it was." });
            messages.Add("env.niclowlat", new string[2] { "网卡低延迟模式", "Low-latency network adapter mode" });
            messages.Add("env.niclowlat.summary", new string[2] { "调整默认网卡的 TCP 与驱动设置。重载时网络可能短暂断开。", "Adjust TCP and driver settings. Reloading the adapter may interrupt the connection." });
            messages.Add("env.niclowlat.desc", new string[2] { "调整当前默认物理网卡的 TCP 确认、TCP/UDP 包合并（含 URO）、中断节流和节能选项。实际效果取决于驱动和游戏协议。退出 Pavise 后保留，关闭时按记录恢复。", "Adjust TCP acknowledgments, TCP/UDP packet coalescing (including URO), interrupt moderation and power saving on the default physical adapter. Results depend on the driver and game protocol. Changes persist after exit. Turn off to restore recorded values." });
            messages.Add("env.niclowlat.state.on", new string[2] { "已由 Pavise 开启", "Enabled by Pavise" });
            messages.Add("env.niclowlat.pending", new string[2] { "需关闭重试恢复", "Turn off to retry restore" });
            messages.Add("env.niclowlat.failed", new string[2] { "操作未完成，请检查网卡状态。若仍有恢复记录，请在对局外再次关闭该功能。", "The operation did not finish. Check the adapter. If a restore record remains, turn the feature off again outside a match." });
            messages.Add("env.niclowlat.confirm", new string[2] { "此操作将更改或恢复物理网卡设置。对局外可能重载网卡并短暂断网，对局内只写设置，可能需要稍后手动重载。是否继续？", "This will change or restore physical adapter settings. Reloading outside a match may briefly disconnect the network. During a match, a manual reload may be needed later. Continue?" });
            messages.Add("env.niclowlat.ai.purpose", new string[2] { "为当前活跃物理默认网关网卡设置TcpAckFrequency=1与TCPNoDelay=1，关闭Windows全局UDP接收段合并(URO)，并按驱动已声明项关闭中断节流、RSC/LSO/包合并与EEE节能", "Sets TcpAckFrequency=1 and TCPNoDelay=1 on the active physical default-gateway NIC, disables Windows global UDP Receive Segment Coalescing Offload (URO), and disables declared driver interrupt moderation, RSC/LSO/coalescing, and EEE" });
            messages.Add("env.niclowlat.ai.scene", new string[2] { "适合尝试降低网络抖动。需要用户明确确认。对局外可能重载网卡导致短暂断网，对局内只写设置，可能需手动重载后生效。", "Intended for network jitter. Explicit confirmation is required. The connection may drop briefly when the adapter reloads outside a match. During a match, settings may require a later reload." });
            messages.Add("env.niclowlat.ai.operation", new string[2] { "环境页独立开关", "Environment page switch" });
            messages.Add("env.enhance.title", new string[3] { "系统增强", "System enhancements", "システム強化" });
            messages.Add("env.enhance.adjust", new string[3] { "调整", "Adjust", "調整" });
            messages.Add("env.enhance.close", new string[3] { "关闭", "Close", "閉じる" });
            messages.Add("env.enhance.summary", new string[2] { "已开 {0}/{1}", "{0}/{1} enabled" });
            messages.Add("env.enhance.summary.reboot", new string[2] { "已开 {0}/{1} · 需重启", "{0}/{1} enabled · Restart required" });
            messages.Add("env.enhance.reboot.note", new string[3] { "应用或恢复后需重启电脑", "Restart your PC after applying or restoring", "適用または復元後に PC を再起動してください" });
            messages.Add("env.enhance.group.vbs", new string[3] { "虚拟化安全", "Virtualization security", "仮想化セキュリティ" });
            messages.Add("env.enhance.group.cpu", new string[3] { "CPU 软件缓解", "CPU software mitigations", "CPU のソフトウェア緩和策" });
            messages.Add("env.enhance.group.audio", new string[3] { "音频", "Audio", "オーディオ" });
            messages.Add("env.enhance.group.multimedia", new string[3] { "多媒体调度", "Multimedia scheduling", "マルチメディア スケジューリング" });
            messages.Add("env.enhance.group.kernel", new string[2] { "内核追踪", "Kernel tracing" });
            messages.Add("env.enhance.memoryIntegrity.title", new string[3] { "关闭内存完整性", "Disable Memory Integrity", "メモリ整合性を無効にする" });
            messages.Add("env.enhance.memoryIntegrity.description", new string[3] { "关闭 Windows 的 HVCI 内核代码保护。", "Turns off Windows kernel code protection (HVCI).", "Windows のカーネル コード保護（HVCI）を無効にします。" });
            messages.Add("env.enhance.virtualizationSecurity.title", new string[3] { "关闭基于虚拟化的安全", "Disable virtualization-based security", "仮想化ベースのセキュリティを無効にする" });
            messages.Add("env.enhance.virtualizationSecurity.description", new string[3] { "关闭 VBS 后，内存完整性也会失效。", "Disabling VBS also disables Memory Integrity.", "VBS を無効にすると、メモリ整合性も無効になります。" });
            messages.Add("env.enhance.hypervisor.title", new string[3] { "关闭 Hypervisor 启动", "Disable hypervisor startup", "ハイパーバイザーの起動を無効にする" });
            messages.Add("env.enhance.hypervisor.description", new string[3] { "阻止 Hypervisor 随 Windows 启动，影响 WSL2、Hyper-V 和部分反作弊。", "Prevents the hypervisor from starting with Windows, affecting WSL2, Hyper-V, and some anti-cheat software.", "Windows 起動時にハイパーバイザーを起動しないため、WSL2、Hyper-V、一部のチート対策に影響します。" });
            messages.Add("env.enhance.cpuBasic.title", new string[3] { "关闭基础缓解", "Disable basic mitigations", "基本の緩和策を無効にする" });
            messages.Add("env.enhance.cpuBasic.description", new string[3] { "关闭 Spectre V2 和 Meltdown 的软件缓解，降低漏洞防护。", "Turns off software mitigations for Spectre V2 and Meltdown, reducing protection.", "Spectre V2 と Meltdown のソフトウェア緩和策を無効にし、保護を弱めます。" });
            messages.Add("env.enhance.cpuExpanded.title", new string[3] { "关闭扩展缓解", "Disable expanded mitigations", "拡張緩和策を無効にする" });
            messages.Add("env.enhance.cpuExpanded.description", new string[3] { "取消 SSBD、AMD BTI 等显式缓解策略，同时开启基础开关。", "Cancels explicit settings for mitigations such as SSBD and AMD BTI and turns on the basic switch.", "SSBD や AMD BTI などの明示的な緩和設定を解除し、基本のスイッチもオンにします。" });
            messages.Add("env.enhance.audioIdle.title", new string[3] { "交流供电下音频保持唤醒", "Keep AC-powered audio awake", "AC 電源時にオーディオのスリープを防ぐ" });
            messages.Add("env.enhance.audioIdle.description", new string[3] { "关闭 PortCls 交流空闲省电，减少空闲后首次出声的唤醒延迟。", "Turns off PortCls idle power saving on AC to reduce the delay before the first sound after idling.", "AC 電源時の PortCls アイドル省電力を無効にし、無音状態からの再生遅延を減らします。" });
            messages.Add("env.enhance.networkThrottling.title", new string[3] { "关闭网络节流", "Disable network throttling", "ネットワーク スロットリングを無効にする" });
            messages.Add("env.enhance.networkThrottling.description", new string[3] { "将 MMCSS 的 NetworkThrottlingIndex 设为 0xFFFFFFFF。", "Sets the MMCSS NetworkThrottlingIndex to 0xFFFFFFFF.", "MMCSS の NetworkThrottlingIndex を 0xFFFFFFFF に設定します。" });
            messages.Add("env.enhance.backgroundCpuReserve.title", new string[3] { "后台 CPU 预留 10%", "Reserve 10% CPU for background tasks", "バックグラウンド用に CPU の 10% を確保する" });
            messages.Add("env.enhance.backgroundCpuReserve.description", new string[3] { "将 MMCSS 的 SystemResponsiveness 设为 10。", "Sets the MMCSS SystemResponsiveness to 10.", "MMCSS の SystemResponsiveness を 10 に設定します。" });
            messages.Add("env.enhance.gamesScheduling.title", new string[3] { "Games 调度类别与优先级", "Games scheduling category and priority", "Games のスケジューリング カテゴリと優先度" });
            messages.Add("env.enhance.gamesScheduling.description", new string[3] { "将 Games 任务的调度类别设为 High，优先级设为 6（High 下忽略优先级值）。", "Sets the Games task to category High and priority 6 (the High category ignores the priority value).", "Games タスクを High カテゴリ、優先度 6 に設定します（High では優先度の値は無視されます）。" });
            messages.Add("env.enhance.gamesGpuPriority.title", new string[3] { "Games GPU 优先级", "Games GPU priority", "Games の GPU 優先度" });
            messages.Add("env.enhance.gamesGpuPriority.description", new string[3] { "将 Games 任务的 GPU Priority 设为 8。", "Sets the Games task GPU Priority to 8.", "Games タスクの GPU Priority を 8 に設定します。" });
            messages.Add("env.enhance.gamesIoPriority.title", new string[3] { "Games 磁盘 I/O 优先级", "Games disk I/O priority", "Games のディスク I/O 優先度" });
            messages.Add("env.enhance.gamesIoPriority.description", new string[3] { "将 Games 任务的 SFIO Priority 设为 High。", "Sets the Games task SFIO Priority to High.", "Games タスクの SFIO Priority を High に設定します。" });
            messages.Add("env.enhance.kernelAutologgers.title", new string[2] { "内核常驻追踪瘦身", "Slim kernel Autologger traces" });
            messages.Add("env.enhance.kernelAutologgers.description", new string[2] { "关闭 9 项已启用的诊断、电源研究与 SSD 冗余开机追踪会话，不动系统事件日志、网络追踪与 Pavise 自身采集。", "Disables up to 9 active diagnostic, power-study, and redundant SSD boot Autologger sessions without touching System Event Logs, network traces, or Pavise telemetry." });
            messages.Add("env.enhance.loading", new string[3] { "正在读取状态", "Reading settings", "設定を読み込み中" });
            messages.Add("env.enhance.state.off", new string[3] { "已关闭", "Off", "オフ" });
            messages.Add("env.enhance.state.working", new string[3] { "正在应用", "Applying", "適用中" });
            messages.Add("env.enhance.state.restoring", new string[3] { "恢复中", "Restoring", "復元中" });
            messages.Add("env.enhance.state.pending-reboot", new string[3] { "待重启", "Restart required", "再起動が必要" });
            messages.Add("env.enhance.state.restore-pending-reboot", new string[3] { "已恢复 · 待重启", "Restored · Restart required", "復元済み · 再起動が必要" });
            messages.Add("env.enhance.state.ready", new string[3] { "已生效", "Active", "適用済み" });
            messages.Add("env.enhance.state.restored", new string[3] { "已恢复", "Restored", "復元済み" });
            messages.Add("env.enhance.state.unverified", new string[3] { "重启状态待确认", "Restart status unverified", "再起動の状態は未確認" });
            messages.Add("env.enhance.state.external", new string[3] { "系统已配置", "Configured by Windows", "Windows で設定済み" });
            messages.Add("env.enhance.state.unsupported", new string[3] { "不支持", "Unsupported", "未対応" });
            messages.Add("env.enhance.state.policy-forced", new string[3] { "组策略强制开启", "Forced on by policy", "ポリシーで強制オン" });
            messages.Add("env.enhance.state.uefi-locked", new string[3] { "UEFI 锁定", "Locked by UEFI", "UEFI でロック" });
            messages.Add("env.enhance.state.failed", new string[3] { "应用失败", "Apply failed", "適用失敗" });
            messages.Add("env.enhance.state.retry", new string[3] { "应用失败 · 点此重试", "Apply failed · Click here to retry", "適用失敗 · ここをクリックで再試行" });
            messages.Add("env.enhance.state.stopped", new string[3] { "应用失败 · 已停止", "Apply failed · Stopped", "適用失敗 · 停止済み" });
            messages.Add("env.enhance.state.not-effective", new string[3] { "重启后未生效", "Not active after restart", "再起動後も未適用" });
            messages.Add("env.enhance.state.restore-failed", new string[3] { "恢复失败", "Restore failed", "復元失敗" });
            messages.Add("env.enhance.ai.operation", new string[3] { "环境页 → 系统增强 → 调整 → 独立开关", "Environment → System enhancements → Adjust → individual switch", "環境 → システム強化 → 調整 → 個別スイッチ" });
            messages.Add("env.enhance.ai.requested", new string[3] { "请求应用", "Application requested", "適用を要求済み" });
            messages.Add("env.enhance.ai.not-requested", new string[3] { "未请求应用", "Application not requested", "適用の要求なし" });
            messages.Add("env.enhance.ai.cpu-expanded", new string[3] { "仅支持扩展缓解的设备可用，关闭基础开关会同时关闭扩展。", "Available on devices that support expanded mitigations. Turning the basic switch off also turns this off.", "拡張緩和策に対応する機器で使用できます。基本のスイッチをオフにすると、このスイッチもオフになります。" });
            messages.Add("env.enhance.ai.games", new string[3] { "适用于登记到 MMCSS Games 任务的线程。", "Applies to threads registered for the MMCSS Games task.", "MMCSS の Games タスクに登録したスレッドが対象です。" });
            messages.Add("env.performance.needadmin", new string[3] { "修改系统设置需要管理员权限。", "Administrator rights are required to change system settings.", "システム設定を変更するには管理者権限が必要です。" });
            messages.Add("env.gtimer.manual", new string[2] { "对局中按本机实测选档，退局释放：先找略高于 0.5 ms 的最细一档；本机没有就实测 0.5 ms 本身，不理想再往上找到 1 ms 为止。正好 0.5 ms 时 Sleep(1) 常会多等一跳，约 1.5 ms。实际精度由系统决定，可能增加功耗。全局配置从 Windows 11 起支持，配置或还原后需重启电脑。", "During matches, picks a step by measuring this PC and releases it afterwards: first the finest step just above 0.5 ms; if there is none, it measures 0.5 ms itself and, if that is slow, looks further up to 1 ms. At exactly 0.5 ms, Sleep(1) often waits an extra tick and takes about 1.5 ms. Windows determines the actual resolution; power use may rise. The global configuration needs Windows 11 or later and a restart after configuring or restoring." });
            messages.Add("env.performance.savefail", new string[2] { "设置未能保存，已保留原来的选择。", "Could not save the setting; your previous choice was preserved." });
            messages.Add("env.performance.off", new string[2] { "已关闭", "Off" });
            messages.Add("env.performance.pending", new string[2] { "已开启 · 等待应用", "On; awaiting application" });
            messages.Add("env.performance.reboot", new string[2] { "已配置 · 待重启", "Restart required" });
            messages.Add("env.performance.restore.reboot", new string[2] { "已恢复 · 待重启", "Restored; restart required" });
            messages.Add("env.performance.failed", new string[2] { "执行受限 · 查看日志", "Could not apply or restore; see logs" });
            messages.Add("env.performance.requested", new string[2] { "对局计时请求已执行", "Match timer request active" });
            messages.Add("env.performance.ready", new string[2] { "配置已就绪", "Configuration ready" });
            messages.Add("shader.busy", new string[2] { "正在清理", "Cleaning" });
            messages.Add("shader.confirm", new string[2] { "清空 NVIDIA、AMD、Intel、DirectX 着色器缓存？\r\n\r\n先退出游戏；首次启动会重新编译并更卡。", "Clear NVIDIA, AMD, Intel, and DirectX shader caches?\r\n\r\nExit games first; first launches will recompile and stutter more." });
            messages.Add("shader.freed", new string[2] { "已清理着色器缓存，释放 {0}", "Shader caches cleared, freed {0}" });
            messages.Add("shader.ingame", new string[2] { "游戏正在运行，清理会立即造成卡顿；请退出游戏后重试。", "A game is running; cleaning would cause immediate stutter. Exit the game first." });
            messages.Add("shader.skip", new string[2] { "{0} 个项目未能清理，已跳过（可能被占用、权限不足或包含目录链接）。", "{0} items could not be cleaned and were skipped (in use, access denied or linked paths)." });
            messages.Add("shader.note", new string[2] { "每个游戏下次启动都可能重新编译着色器，首次运行可能额外卡顿。", "Each game may recompile shaders on its next launch; the first run may stutter extra." });
            messages.Add("tm.autostart", new string[2] { "开机自启", "Launch at startup" });
            messages.Add("log.fthtweak.1", new string[2] { "容错堆排除名单写入失败 未摘任何垫片指针 系统保持原样", "Failed to write the fault-tolerant-heap exclusion list; no shim pointer was removed and the system is unchanged" });
            messages.Add("log.fthtweak.2", new string[2] { "容错堆垫片指针摘除失败 ", "Failed to remove the fault-tolerant-heap shim pointer " });
            messages.Add("log.fthtweak.3", new string[2] { "容错堆垫片已解除 {0} 项 已加入排除名单 {1} 垫片文件保留未删除", "Removed {0} fault-tolerant-heap shim(s) and added {1} to the exclusion list; the shim files were kept, not deleted" });
            messages.Add("log.fthtweak.4", new string[2] { "容错堆改动已全部还原 垫片指针与排除名单回到原值", "All fault-tolerant-heap changes were restored; the shim pointers and exclusion list are back to their original values" });
            messages.Add("log.fthtweak.5", new string[2] { "容错堆改动还原不完整 请查看上方逐项结果", "The fault-tolerant-heap changes were not fully restored; see the per-item results above" });
            messages.Add("log.fthtweak.6", new string[2] { "容错堆排除名单类型异常 已被改成 MULTI_SZ 以外的类型 不做改动免得丢掉原值 当前类型 ", "The fault-tolerant-heap exclusion list has an unexpected type — it was changed to something other than MULTI_SZ. Leaving it alone so the original value is not lost. Current type: " });
            messages.Add("t.gputhrottleprobe.5", new string[3] { " 次）", " samples)", " 回）" });
            messages.Add("t.gputhrottleprobe.6", new string[3] { "未报告降频标记", "No performance-decrease flag reported", "性能低下フラグの報告なし" });
            messages.Add("t.gputhrottleprobe.7", new string[3] { "温度保护标记", "Thermal protection flag", "温度保護フラグ" });
            messages.Add("t.gputhrottleprobe.8", new string[3] { "功耗或供电标记", "Power control or supply flag", "電力制御または供給フラグ" });
            messages.Add("t.gputhrottleprobe.9", new string[3] { "AC/BATT 电源策略标记", "AC/BATT power policy flag", "AC/BATT 電源ポリシーフラグ" });
            messages.Add("t.gputhrottleprobe.10", new string[3] { "软件触发标记", "API-triggered flag", "API 起因フラグ" });
            messages.Add("t.gputhrottleprobe.11", new string[3] { "其他驱动标记 0x", "Other driver flags 0x", "その他のドライバーフラグ 0x" });
            messages.Add("log.dotweak.1", new string[3] { "DoSvc 暂停记录未能确认，已中止本轮服务暂停；未完成的恢复记录会保留", "The DoSvc pause record could not be verified. This pause attempt was aborted; pending recovery records are retained.", "DoSvc の一時停止記録を確認できなかったため、今回の停止処理を中断しました。未完了の復元記録は保持します。" });
            messages.Add("log.dotweak.2", new string[2] { "后台下载已暂停 ", "Background downloads paused " });
            messages.Add("log.dotweak.3", new string[2] { "传递优化带宽 1 KB/s", "Delivery Optimization bandwidth 1 KB/s" });
            messages.Add("log.dotweak.4", new string[2] { "带宽策略写入失败", "Bandwidth policy write failed" });
            messages.Add("log.dotweak.5", new string[2] { " DoSvc 已停止", " DoSvc stopped" });
            messages.Add("log.dotweak.6", new string[2] { "后台下载策略写入失败且 DoSvc 未停止 本轮未启用", "Background download policy write failed and DoSvc not stopped; not enabled this round" });
            messages.Add("log.dotweak.7", new string[3] { "DoSvc 恢复尚未确认，恢复记录已保留，请核实服务状态", "DoSvc recovery is not yet confirmed. Recovery records are retained; check the service state.", "DoSvc の復元をまだ確認できません。復元記録を保持しているため、サービスの状態を確認してください。" });
            messages.Add("log.dotweak.8", new string[2] { "后台下载已还原", "Background downloads restored" });
            messages.Add("log.dotweak.9", new string[2] { "本机已加域 传递优化策略键归组策略管理 跳过写入 仅暂停 DoSvc 服务", "This machine is domain-joined; the Delivery Optimization policy key is managed by Group Policy. Write skipped, only the DoSvc service is paused" });
            messages.Add("log.gamedvr.1", new string[2] { "Game DVR 后台录制与捕获已关闭", "Game DVR background recording and capture disabled" });
            messages.Add("log.gamedvr.2", new string[2] { "Game DVR 已关闭 后台捕获项写入失败 下轮重试", "Game DVR disabled; background capture entry write failed, will retry next round" });
            messages.Add("log.gamedvr.3", new string[2] { "Game DVR 写入或回读失败 本轮未关闭", "Game DVR write or read-back failed; not disabled this round" });
            messages.Add("log.gamedvr.4", new string[2] { "Game DVR 设置已还原", "Game DVR settings restored" });
            messages.Add("log.adlxapi.1", new string[2] { "ADLX 初始化失败 (ADLX_RESULT ", "ADLX initialization failed (ADLX_RESULT " });
            messages.Add("log.adlxapi.2", new string[2] { ")，AMD 调优不可用", "), AMD tuning unavailable" });
            messages.Add("log.adlxtweaks.11", new string[2] { "AMD 流体运动帧：本机驱动或 GPU 不支持", "AMD Fluid Motion Frames: not supported by this machine's driver or GPU" });
            messages.Add("log.adlxtweaks.12", new string[2] { "AMD 流体运动帧：快照无法持久化，本轮未启用", "AMD Fluid Motion Frames: snapshot cannot be persisted, not enabled this round" });
            messages.Add("log.adlxtweaks.13", new string[2] { "AMD 流体运动帧：写入失败", "AMD Fluid Motion Frames: write failed" });
            messages.Add("log.adlxtweaks.14", new string[2] { "AMD 流体运动帧：已开启（驱动级插帧，退出恢复）", "AMD Fluid Motion Frames: enabled (driver-level frame generation, restored on exit)" });
            messages.Add("log.adlxtweaks.15", new string[2] { "AMD 流体运动帧：写入报成功但回读不符", "AMD Fluid Motion Frames: write reported success but read-back mismatched" });
            messages.Add("log.adlxtweaks.16", new string[2] { "AMD 流体运动帧还原失败，快照保留，下次启动继续尝试", "AMD Fluid Motion Frames restore failed; snapshot kept, will retry on next launch" });
            messages.Add("log.adlxtweaks.17", new string[2] { "AMD 流体运动帧已还原", "AMD Fluid Motion Frames restored" });
            messages.Add("log.adlxtweaks.18", new string[2] { "RSR 驱动级升格：本机驱动或 GPU 不支持", "RSR driver-level upscaling: not supported by this machine's driver or GPU" });
            messages.Add("log.adlxtweaks.19", new string[2] { "RSR 驱动级升格：快照无法持久化，本轮未启用", "RSR driver-level upscaling: snapshot cannot be persisted, not enabled this round" });
            messages.Add("log.adlxtweaks.20", new string[2] { "RSR 驱动级升格：写入失败", "RSR driver-level upscaling: write failed" });
            messages.Add("log.adlxtweaks.21", new string[2] { "RSR 驱动级升格：已开启（需游戏内选低一档分辨率才生效，退出还原）", "RSR driver-level upscaling: enabled (only takes effect when a one-step-lower resolution is selected in game, restored on exit)" });
            messages.Add("log.adlxtweaks.22", new string[2] { "RSR 驱动级升格还原失败，快照保留，下次启动继续尝试", "RSR driver-level upscaling restore failed; snapshot kept, will retry on next launch" });
            messages.Add("log.adlxtweaks.23", new string[2] { "RSR 驱动级升格已还原", "RSR driver-level upscaling restored" });
            messages.Add("log.adlxtweaks.33", new string[2] { "检测到上次未还原的 AMD 驱动设置，已恢复", "Detected AMD driver settings not restored last time; recovered" });
            messages.Add("log.adlxtweaks.34", new string[2] { "AMD 运行时暂不可用但显卡仍在本机，快照保留，本次清除中止", "AMD runtime temporarily unavailable but the GPU is still in this machine; snapshot kept, cleanup aborted this time" });
            messages.Add("log.adlxtweaks.35", new string[2] { "AMD 运行时不可用，快照对应的驱动设置已无从访问，丢弃残留快照", "AMD runtime unavailable and the snapshotted driver settings are no longer reachable; discarding the stale snapshot" });
            messages.Add("log.adlxtweaks.36", new string[2] { "AMD 对局功能跳过 游戏由其他厂商独显渲染 写 AMD 核显无效果", "AMD in-session features skipped: the game renders on another vendor's discrete GPU, writing to the AMD iGPU has no effect" });
            messages.Add("log.gpupowermax.7", new string[2] { " 原 ", " was " });
            messages.Add("log.inputmythtweak.11", new string[2] { "键鼠队列长度 已还原原值", "Keyboard/mouse queue length: original values restored" });
            messages.Add("log.inputmythtweak.12", new string[2] { "键鼠队列长度 还原失败 快照保留待下次重试", "Keyboard/mouse queue length: restore failed, snapshot kept for next retry" });
            messages.Add("log.mpotweak.1", new string[2] { "多平面叠加 MPO 设置已恢复 重启或重新登录后生效", "Multi-plane overlay MPO settings restored, takes effect after a reboot or re-login" });
            messages.Add("log.msimodetweak.1", new string[2] { "MSI 修复 本机显卡的消息信号中断均未被关闭 无需改动", "MSI fix: message-signaled interrupts on this machine's GPUs are not disabled, no changes needed" });
            messages.Add("log.msimodetweak.2", new string[2] { "MSI 修复 写入失败 ", "MSI fix: write failed " });
            messages.Add("log.msimodetweak.3", new string[2] { "MSI 修复 清单无法持久化 已全部还原", "MSI fix: list cannot be persisted, all reverted" });
            messages.Add("log.msimodetweak.4", new string[2] { "MSI 修复 已为 ", "MSI fix: for " });
            messages.Add("log.msimodetweak.5", new string[2] { " 个显卡设备写回 MSISupported=1 重启后生效", " GPU device(s) wrote back MSISupported=1, takes effect after reboot" });
            messages.Add("log.nettweak.1", new string[2] { "网络限流校正 当前值正常 无需改动", "Network throttling fix: current value is normal, no changes needed" });
            messages.Add("log.nettweak.2", new string[2] { "网络限流校正 写入或回读失败 未改动", "Network throttling fix: write or read-back failed, unchanged" });
            messages.Add("log.nettweak.3", new string[2] { "网络限流校正 已改回系统默认 ", "Network throttling fix: changed back to the system default " });
            messages.Add("log.nettweak.4", new string[2] { " 重启后生效", " takes effect after reboot" });
            messages.Add("log.nettweak.5", new string[2] { "网络限流校正 已还原为改动前的值", "Network throttling fix: restored to the pre-change value" });
            messages.Add("log.nvdrstweaks.4", new string[2] { " 该项跳过", " — item skipped" });
            messages.Add("log.nvdrstweaks.5", new string[2] { "DLSS 覆写 本机显卡不是 RTX 卡 没有 DLSS 超分能力 该项跳过", "DLSS override: this machine's GPU is not an RTX card and has no DLSS upscaling capability; item skipped" });
            messages.Add("log.nvdrstweaks.6", new string[2] { "DLSS 覆写 需要 566.14 及以上驱动 本机 ", "DLSS override requires driver 566.14 or newer; this machine has " });
            messages.Add("t.nvdrstweaks.7", new string[2] { "未知版本", "unknown version" });
            messages.Add("log.timerticktweak.5", new string[2] { "计时器节拍 已还原 重启后生效", "Timer tick: restored, takes effect after reboot" });
            messages.Add("log.timerticktweak.6", new string[2] { "计时器节拍 部分项未能还原 快照保留可重试", "Timer tick: some values could not be restored; snapshot kept for retry" });
            messages.Add("log.gtimer.1", new string[2] { "全局计时器 注册表写入失败 未做改动", "Global timer: registry write failed, nothing changed" });
            messages.Add("log.gtimer.2", new string[2] { "全局计时器 已写入 重启后生效 对局中将代为请求高精度计时", "Global timer: written, takes effect after reboot; high-precision timing will be requested during matches" });
            messages.Add("log.gtimer.3", new string[2] { "全局计时器 还原失败 快照保留可重试", "Global timer: restore failed; snapshot kept for retry" });
            messages.Add("log.gtimer.4", new string[2] { "全局计时器 已还原 重启后生效", "Global timer: restored, takes effect after reboot" });
            messages.Add("log.presenceqos.1", new string[2] { "无输入降级已关闭", "No-input throttling disabled" });
            messages.Add("log.presenceqos.2", new string[2] { "无输入降级开关写入或回读失败 本轮未启用", "No-input throttling switch write or read-back failed, not enabled this round" });
            messages.Add("log.presenceqos.3", new string[2] { "无输入降级开关已还原", "No-input throttling switch restored" });
            messages.Add("log.reversiblereg.1", new string[2] { " 原值类型异常 ", " original value has unexpected type " });
            messages.Add("log.reversiblereg.2", new string[2] { " 跳过此项调整", " skipping this adjustment" });
            messages.Add("log.reversiblereg.3", new string[2] { "无法持久化 ", "Could not persist " });
            messages.Add("log.reversiblereg.4", new string[2] { " 原值快照 已取消写入", " original-value snapshot, write cancelled" });
            messages.Add("log.reversiblereg.5", new string[2] { "注册表快照损坏 放弃还原 ", "Registry snapshot corrupted, restore abandoned " });
            messages.Add("log.reversiblereg.6", new string[2] { " 二进制快照格式不符", " binary snapshot format mismatch" });
            messages.Add("log.reversiblereg.7", new string[2] { " 二进制快照解码失败", " binary snapshot decode failed" });
            messages.Add("log.reversiblereg.8", new string[2] { " 记录值 \"", " recorded value \"" });
            messages.Add("log.reversiblereg.9", new string[2] { " 当前值已被其它程序改过 尊重现值 跳过还原并清除快照", " current value was changed by another program, respecting it, skipping restore and clearing the snapshot" });
            messages.Add("log.reversiblereg.10", new string[2] { " 后回读不一致 快照保留待下次重试", " read-back mismatch afterwards, snapshot kept for next retry" });
            messages.Add("log.reversiblereg.12", new string[2] { " 写入后回读不一致", " read-back mismatch after writing" });
            messages.Add("log.reversiblereg.13", new string[2] { " 写入失败 ", " write failed " });
            messages.Add("log.reversiblereg.11", new string[2] { " 失败 通常是权限不足 快照保留待下次重试", " failed, most likely insufficient permissions, snapshot kept for next retry" });
            messages.Add("log.updatepause.1", new string[3] { "更新服务暂停记录未能确认，已中止本轮服务暂停；未完成的恢复记录会保留", "The update service pause record could not be verified. This pause attempt was aborted; pending recovery records are retained.", "更新サービスの一時停止記録を確認できなかったため、今回の停止処理を中断しました。未完了の復元記録は保持します。" });
            messages.Add("log.updatepause.2", new string[2] { "已暂停 Windows 更新服务 ", "Paused Windows Update services " });
            messages.Add("log.updatepause.3", new string[2] { "Windows 更新服务已恢复", "Windows Update services resumed" });
            messages.Add("log.updatepause.4", new string[3] { "部分更新服务恢复尚未确认：", "Recovery is not yet confirmed for some update services: ", "一部の更新サービスの復元をまだ確認できません：" });
            messages.Add("log.vbstweak.1", new string[2] { "无法读取 hypervisorlaunchtype 原状态 已取消修改", "Could not read the original hypervisorlaunchtype state, change cancelled" });
            messages.Add("log.vbstweak.3", new string[2] { "停用 hypervisor 失败 bcdedit rc ", "Disabling hypervisor failed, bcdedit rc " });
            messages.Add("log.vbstweak.13", new string[2] { "还原 VBS 和 hypervisor 失败 ", "Restoring VBS and hypervisor failed " });
            messages.Add("log.vbstweak.15", new string[2] { "VBS 原状态记录读写失败 已取消修改", "Reading or saving the original VBS state failed, change cancelled" });
            messages.Add("log.vbstweak.14", new string[2] { "bcdedit 超过 15 秒未返回 已终止 ", "bcdedit did not return within 15 seconds, terminated " });
            messages.Add("log.fso.1", new string[2] { "已禁用全屏优化", "Fullscreen optimizations disabled for" });
            messages.Add("log.fso.2", new string[2] { "已恢复全屏优化", "Fullscreen optimizations restored for" });
            messages.Add("log.fso.3", new string[2] { "全屏优化设置回读核验失败", "Fullscreen optimizations write verification failed for" });
            messages.Add("log.cfg.disabled", new string[2] { "已为下次启动关闭 CFG", "CFG disabled for the next launch of" });
            messages.Add("log.cfg.restored", new string[2] { "已恢复 CFG", "CFG restored for" });
            messages.Add("log.cfg.failed", new string[2] { "CFG 设置写入或核验失败", "CFG setting failed for" });
            messages.Add("log.cfg.foreign", new string[2] { "该程序在 Windows 安全中心已有逐程序设置，CFG 保持原样", "This program already has its own exploit protection settings; CFG left unchanged for" });
            messages.Add("t.gpuinventory.1", new string[2] { "核显", "iGPU" });
            messages.Add("t.gpuinventory.2", new string[2] { "独显", "dGPU" });
            messages.Add("log.gpuinventory.6", new string[2] { "显卡枚举 DXCore 未报告核显独显属性 退回总线号与显存启发式判断 首个受影响适配器 ", "GPU enumeration: DXCore did not report integrated/discrete, falling back to bus-number and VRAM heuristics; first affected adapter " });
            messages.Add("log.dxcoregpuprobe.1", new string[2] { "DXCore 显卡探测超时 放弃驱动报告 使用备用判定", "DXCore GPU probe timed out, dropping the driver report and using the fallback heuristic" });
            messages.Add("env.performance.unverified", new string[2] { "配置已记录 · 重启状态待验证", "Configuration recorded; restart status unverified" });
            messages.Add("env.gtimer.readback", new string[2] { "请求 {0} ms · 当前 {1} ms · 系统最细 {2} ms", "Requested {0} ms · Current {1} ms · System finest {2} ms" });
            messages.Add("env.gtimer.boundary.clear", new string[2] { "已避开 0.5 ms 边界", "Clear of the 0.5 ms boundary" });
            messages.Add("env.gtimer.boundary.stuck", new string[2] { "当前卡在 0.5 ms，Sleep(1) 可能约 1.5 ms；多为其他程序持有 0.5 ms，或本机往上到 1 ms 都没有更好的档位", "Held at 0.5 ms, where Sleep(1) may take about 1.5 ms; usually another program holds 0.5 ms, or this PC has no better step up to 1 ms" });
            messages.Add("env.gtimer.measured", new string[2] { "实测 Sleep(1) 约 {0} ms", "Measured Sleep(1) about {0} ms" });
            messages.Add("env.gtimer.scope.requesting", new string[2] { "只对自己请求计时精度的游戏生效（大多数游戏会请求）", "Applies only to games that request a timer resolution themselves, which most games do" });
            messages.Add("env.gtimer.query-unverified", new string[2] { "计时器请求已持有，暂时无法读取实际精度", "Timer request is held; actual resolution cannot currently be read" });
            messages.Add("env.gtimer.state.ready", new string[2] { "配置已生效，等待进入对局；目前未持有精度请求。", "Configuration is ready. Waiting for a match; no timer request is currently held." });
            messages.Add("env.gtimer.state.locked", new string[2] { "已持有精度请求，最近一次读回已达标；表示当前精度，不代表永久锁定。", "A timer request is held and the latest reading meets the target. This is a current reading, not a permanent lock." });
            messages.Add("env.gtimer.state.limited", new string[2] { "已持有精度请求，但当前读回值未达标；“系统最细”表示系统支持的最小计时间隔。", "A timer request is held, but the current reading misses the target. System finest is the smallest interval supported by Windows." });
            messages.Add("env.gtimer.state.query-unverified", new string[2] { "已发出请求，但无法验证实际精度；暂时不能确认已达标。", "A request is held, but the actual resolution cannot be verified, so the target is not confirmed." });
            messages.Add("env.gtimer.state.pending-reboot", new string[2] { "全局配置已写入，等待重启电脑；重启前，对局中的精度请求只对自己请求精度的游戏生效。", "The global configuration was written and needs a Windows restart. Until then, match requests apply only to games that request a timer resolution themselves." });
            messages.Add("env.gtimer.state.restore-pending-reboot", new string[2] { "原配置已还原，等待重启电脑生效；不会再为对局申请计时器精度。", "The original configuration was restored and needs a Windows restart. No new match timer requests will be made." });
            messages.Add("env.gtimer.state.unverified", new string[2] { "暂时无法确认配置是否已经过重启生效；此状态不代表已达到 0.5 ms。", "Cannot yet confirm whether the configuration took effect after a restart. This does not confirm 0.5 ms." });
            messages.Add("env.gtimer.state.failed", new string[2] { "配置、精度申请或释放未完成，可能仍有请求或设置待恢复；请查看日志。", "Configuration, request or release did not complete. A request or setting may still need recovery; check the log." });
            messages.Add("env.gtimer.state.stopped", new string[2] { "本阶段执行已停止，恢复记录已保留；请查看日志。", "Execution stopped for this phase. Recovery records are retained; check the log." });
            messages.Add("env.gtimer.state.restore-failed", new string[2] { "原配置尚未完全还原，恢复记录已保留供重试；请查看日志。", "The original configuration was not fully restored. Recovery records are retained for retry; check the log." });
            messages.Add("env.gtimer.state.restored", new string[2] { "Pavise 的配置已恢复，当前未持有请求；其他程序仍可能维持较高精度。", "Pavise's configuration is restored and no request is held. Other applications may still keep a finer resolution." });
            messages.Add("env.gtimer.state.unsupported", new string[2] { "本系统不支持全局计时配置；对局中仍会请求计时器精度，只对自己请求精度的游戏生效（大多数游戏会请求）。", "This Windows version does not support the global timer configuration. Match requests still apply to games that request a timer resolution themselves, which most games do." });
            messages.Add("env.gtimer.state.requested", new string[2] { "已执行对局精度请求，仍需实际读回才能确认是否达标。", "A match timer request was made. An actual reading is still needed to confirm the target." });
            messages.Add("env.gtimer.state.pending", new string[2] { "已选择开启，正在等待配置确认；尚未确认生效。", "Enabled in settings and awaiting configuration confirmation. Not yet confirmed." });
            messages.Add("env.gtimer.state.off", new string[2] { "功能已关闭，Pavise 当前未持有请求；其他程序仍可能维持较高精度。", "The feature is off and Pavise holds no timer request. Other applications may still keep a finer resolution." });
            messages.Add("env.gtimer.state.release-pending", new string[2] { "关闭已提交，但当前精度请求尚未释放。", "Turning off was requested, but the timer request has not yet been released." });
        }
    }
}
