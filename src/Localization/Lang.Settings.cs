using System.Collections.Generic;

namespace PaviseApp
{
    internal static partial class Lang
    {
        private static void AddSettingsMessages(Dictionary<string, string[]> messages)
        {
            messages.Add("set.apppref", new string[2] { "应用显卡偏好", "Application GPU preferences" });
            messages.Add("notes.title", new string[3] { "更新说明  {0}    {1}", "Release Notes  {0}    {1}", "更新履歴  {0}    {1}" });
            messages.Add("notes.open", new string[3] { "更新说明", "Release notes", "更新履歴" });
            messages.Add("notes.close", new string[2] { "关闭", "Close" });
            messages.Add("set.reset.desc", new string[2] { "清空设置、游戏库、白名单、忽略记录和日志后重新打开。保留程序、自启选择、系统环境开关与恢复记录。", "Clear preferences, library, whitelist, ignored games and logs, then reopen. Keep the app, startup choice, environment switches and recovery records." });
            messages.Add("set.uninstall.desc", new string[2] { "尝试还原 Pavise 的改动，清理自启与数据，退出后删除当前程序和托管启动副本。", "Attempt to restore Pavise changes, clear startup and data, then delete this executable and managed startup copies after exit." });
            messages.Add("wipe.confirm", new string[2] { "重置软件？\r\n\r\n游戏库、白名单、忽略记录、设置和日志将清空，完成后自动重新打开。\r\n\r\n保留程序、自启选择、系统环境开关和恢复记录。", "Reset the app?\r\n\r\nClear the library, whitelist, ignored games, preferences and logs, then reopen automatically.\r\n\r\nKeep the app, startup choice, environment switches and recovery records." });
            messages.Add("wipe.ingame", new string[2] { "对局进行中，请先退出游戏再重置软件。", "A match is in progress. Exit the game before resetting the app." });
            messages.Add("wipe.failed", new string[2] { "重置未全部完成：{0}\r\n\r\n未能清理的项目已跳过，恢复记录保留。后台已停止时会重新打开，可关闭占用程序后再试。", "Reset was incomplete: {0}\r\n\r\nUnavailable items were skipped; recovery records are retained. The app reopens once its background tasks have stopped. Close programs holding the files and retry." });
            messages.Add("wipe.progress.stop", new string[2] { "正在停止后台并完成运行收尾", "Stopping background tasks and finishing pending work" });
            messages.Add("wipe.restartfail", new string[2] { "重置已处理，但重新打开失败，请手动启动 Pavise。", "Reset has finished, but reopening failed. Start Pavise manually." });
            messages.Add("data.operation.title", new string[2] { "正在处理", "Processing" });
            messages.Add("data.operation.note", new string[2] { "正在显示实际处理阶段，请稍候。", "The current processing phase is shown above. Please wait." });
            messages.Add("wipe.stopfail", new string[2] { "停止阶段：后台任务尚未确认退出，未开始清理，恢复记录已保留。", "Stop phase: background tasks have not confirmed exit. Cleanup was not started; recovery records are retained." });
            messages.Add("wipe.pathfail", new string[2] { "数据阶段：数据目录无效，未开始清理。", "Data phase: invalid data directory; cleanup was not started." });
            messages.Add("wipe.cleanupfail", new string[2] { "清理阶段发生异常，未完成重置；请保留剩余配置。", "Cleanup encountered an error. Reset is incomplete; keep remaining configuration." });
            messages.Add("uninstall.confirm", new string[2] { "卸载 Pavise？\r\n\r\n尝试还原记录中的系统改动，清理自启、游戏库、设置和日志。退出后自动删除当前程序与托管启动副本。\r\n\r\n失败项目跳过，未完成的恢复记录保留。", "Uninstall Pavise?\r\n\r\nAttempt to restore recorded system changes and clear startup, library, preferences and logs. After exit, delete this executable and managed startup copies automatically.\r\n\r\nSkip failed items and retain pending recovery records." });
            messages.Add("uninstall.ingame", new string[2] { "对局进行中 请先退出游戏再卸载", "A match is in progress. Exit the game before uninstalling." });
            messages.Add("uninstall.done", new string[2] { "还原与数据清理已完成。", "Restoration and data cleanup are complete." });
            messages.Add("uninstall.partial", new string[2] { "已完成可执行的卸载清理，跳过 {0} 个未完成项目。未完成的恢复记录已保留。", "Available uninstall work is complete; {0} unfinished items were skipped. Pending recovery records are retained." });
            messages.Add("uninstall.selfdelete", new string[2] { "关闭此提示后退出，本体与托管启动副本将自动删除。", "Close this message to exit. This executable and managed startup copies will be deleted automatically." });
            messages.Add("uninstall.keepexe", new string[2] { "系统改动或开机启动还没全部清理，程序已保留。请重新打开 Pavise 再卸载一次，会按保留的记录重试还原。", "Some system changes or the startup registration were not cleaned up, so the app was kept. Open Pavise and uninstall again to retry with the retained records." });
            messages.Add("uninstall.manualdelete", new string[2] { "未能安排本体删除，请退出后手动删除程序。原因：{0}", "Executable deletion could not be scheduled. Delete the app manually after exit. Reason: {0}" });
            messages.Add("uninstall.failed", new string[2] { "卸载未开始清理：{0}\r\n\r\n后台尚未确认停止，数据和恢复记录保留。程序将退出。", "Uninstall cleanup did not start: {0}\r\n\r\nBackground shutdown was not confirmed. Data and recovery records are retained. The app will exit." });
            messages.Add("uninstall.taskfail", new string[2] { "开机任务未能删除或确认：{0}", "Could not remove or verify the startup task: {0}" });
            messages.Add("startup.redirected", new[] { "自启文件夹路径中有指向其他位置的链接，出于安全已停止。这不是权限问题。链接位置：{0}",
                "The startup folder path contains a link to another location, so setup stopped for safety. This is not a permission problem. Link: {0}", null,
                "O caminho da pasta de inicialização contém um link para outro local; a configuração foi interrompida por segurança. Não é um problema de permissão. Link: {0}",
                "自啟資料夾路徑中有指向其他位置的連結，出於安全已停止。這不是權限問題。連結位置：{0}" });
            messages.Add("cfg.back", new string[2] { "返回游戏库", "Back to game library" });
            messages.Add("cfg.group.mode", new string[2] { "模式", "Mode" });
            messages.Add("cfg.group.bg", new string[2] { "后台压制", "Background suppression" });
            messages.Add("cfg.group.mempower", new string[2] { "内存与电源", "Memory & power" });
            messages.Add("cfg.group.env", new string[2] { "系统环境", "System environment" });
            messages.Add("cfg.group.gpu", new string[2] { "显卡", "GPU" });
            messages.Add("cfg.mode", new string[2] { "运行模式", "Run mode" });
            messages.Add("set.memcompress", new string[2] { "内存压缩设置", "Memory compression settings" });
            messages.Add("set.light", new string[2] { "亮色模式", "Light mode" });
            messages.Add("set.light.n", new string[2] { "切换为浅色界面，立即生效，默认为暗色。", "Switches to the light UI. Takes effect immediately; dark is the default." });
            messages.Add("set.scale", new string[2] { "界面缩放", "Interface scale" });
            messages.Add("set.scale.n", new string[2] { "默认跟随 Windows 显示缩放；也可选择 100%–300%，每档 25%。屏幕空间不足时会自动适配。", "Follows Windows display scaling by default; choose 100%–300% in 25% steps. The app fits the available screen space when needed." });
            messages.Add("set.scale.windows", new string[2] { "跟随 Windows", "Follow Windows" });
            messages.Add("set.scale.fail", new string[2] { "界面缩放保存失败，已保留原设置。", "Could not save interface scaling. The previous setting was retained." });
            messages.Add("backdrop.title", new string[2] { "背景封面", "Backdrop image" });
            messages.Add("backdrop.dim", new string[2] { "封面浓度", "Backdrop strength" });
            messages.Add("backdrop.dim.off", new string[2] { "关闭", "Off" });
            messages.Add("backdrop.dim.1", new string[2] { "淡", "Light" });
            messages.Add("backdrop.dim.2", new string[2] { "中", "Medium" });
            messages.Add("backdrop.dim.3", new string[2] { "浓", "Heavy" });
            messages.Add("backdrop.status.on", new string[2] { "已启用 · 当前浓度：{0}", "Enabled · Current strength: {0}" });
            messages.Add("backdrop.status.off", new string[2] { "未设置背景图片，界面使用默认纯色背景。", "No image selected; the default solid background is in use." });
            messages.Add("backdrop.preview.empty", new string[2] { "暂无封面", "NO BACKDROP" });
            messages.Add("backdrop.pick", new string[2] { "选择背景封面", "Choose a backdrop image" });
            messages.Add("backdrop.filter", new string[2] { "图片文件", "Image files" });
            messages.Add("theme.hint", new string[2] { "为各模式设置强调色；「默认」恢复内置配色。", "Set an accent color per mode; Default restores the built-in palette." });
            messages.Add("set.nvmax", new string[2] { "NVIDIA 电源模式 最高性能优先", "NVIDIA power mode: prefer maximum performance" });
            messages.Add("set.nvmax.n", new string[2] { "保持 GPU 高性能状态；功耗、温度上升，散热不足可能降频。", "Keeps the GPU in its high-performance state. Raises power and heat; weak cooling may throttle." });
            messages.Add("site.entry", new string[3] { "访问官网", "Visit website", "公式サイト" });
            messages.Add("site.update.available", new string[3] { "v{0} · 查看更新", "v{0} · What's new", "v{0} · 更新内容" });
            messages.Add("site.download", new string[3] { "官网下载", "Website download", "公式サイトで入手" });
            messages.Add("site.about.source", new string[3] { "更新来源", "UPDATE SOURCE", "更新元" });
            messages.Add("site.about.wait", new string[3] { "尚未检查", "Not checked yet", "未確認" });
            messages.Add("site.about.latest", new string[3] { "已是最新版本", "Up to date", "最新バージョン" });
            messages.Add("site.about.found", new string[3] { "发现 v{0}", "v{0} available", "v{0} を利用可能" });
            messages.Add("donate.entry", new string[3] { "捐赠", "Donate", "寄付" });
            messages.Add("donate.loading", new string[3] { "二维码加载中…", "Loading QR code…", "QR コードを読み込み中…" });
            messages.Add("donate.title", new string[3] { "请作者喝一杯奶茶", "Buy the author a milk tea", "作者にミルクティーを一杯" });
            messages.Add("donate.body", new string[3] { "Pavise 免费使用。愿意支持作者，可用微信扫码捐赠，金额随意。", "Pavise is free. To support the author, scan with WeChat and donate any amount.", "Pavise は無料で、料金は一切いただきません。気に入ったら WeChat でスキャンして作者にミルクティーを一杯。金額は自由で、寄付しなくても同じように使えます。" });
            messages.Add("donate.hint", new string[3] { "微信扫一扫", "Scan with WeChat", "WeChat でスキャン" });
            messages.Add("donate.failed", new string[3] { "二维码加载失败，请检查网络后重试。", "Could not load the QR code. Check your connection and try again.", "QR コードを読み込めませんでした。ネットワークを確認して再試行してください。" });
            messages.Add("set.nvrebar", new string[2] { "ReBAR 强制开启", "Force ReBAR on" });
            messages.Add("set.nvrebar.n", new string[2] { "强制 ReBAR。可能增帧、掉帧或花屏；需 BIOS 开启，逐游戏测试。", "Forces ReBAR. It may help, hurt, or glitch; BIOS support is required. Test per game." });
            messages.Add("set.dvr", new string[2] { "关闭 Game DVR 与 Xbox 后台录制", "Disable Game DVR and Xbox background recording" });
            messages.Add("set.logwrites", new string[3] { "记录运行日志", "Write the run log", "実行ログを記録" });
            messages.Add("set.autostart", new string[2] { "开机自启", "Launch at startup" });
            messages.Add("set.autostart.n", new string[3] { "管理员任务后台启动，不弹界面；原 EXE 改名不影响自启。", "Starts silently via an admin task; renaming the original EXE keeps autostart working.", "管理者タスクで画面を表示せず起動。元の EXE を改名しても自動起動できます。" });
            messages.Add("set.autohide", new string[2] { "检测到游戏后自动收起窗口", "Auto-hide window when a game is detected" });
            messages.Add("set.updateoff", new string[2] { "关闭更新检查", "Turn off update checks" });
            messages.Add("set.showoc", new string[2] { "显示超频页", "Show Overclock page" });
            messages.Add("set.showoc.n", new string[2] { "在底栏显示「超频」页。默认隐藏；隐藏不会停止已应用的超频守护和异常恢复。", "Shows the Overclock page in the navigation bar. Hidden by default; hiding it does not stop applied overclock protection or recovery." });
            messages.Add("set.showoc.summary", new string[2] { "默认隐藏 · 立即生效", "Hidden by default · Applies immediately" });
            messages.Add("set.showirq", new string[2] { "显示设备中断页", "Show Device Interrupts page" });
            messages.Add("set.showirq.n", new string[2] { "在底栏显示「设备中断」页。默认隐藏；隐藏不会撤销已做的中断分配，恢复照常进行。", "Shows the Device Interrupts page in the navigation bar. Hidden by default; hiding it keeps existing interrupt assignments and recovery running." });
            messages.Add("set.showirq.summary", new string[2] { "默认隐藏 · 立即生效", "Hidden by default · Applies immediately" });
            messages.Add("set.updateoff.n", new string[2] { "不再自动检查新版本，也不显示任何更新提示；需要时可在关于页手动检查与更新。", "Stops automatic version checks and hides all update prompts. You can still check and update manually on the About page." });
            messages.Add("set.autohide.n", new string[2] { "检测到游戏 10 秒后收回托盘；每局仅一次。", "Hides to tray 10 seconds after game detection, once per match." });
            messages.Add("contact.title", new string[2] { "反馈与交流", "Feedback & Community" });
            messages.Add("contact.sub", new string[2] { "反馈问题、提出建议或交流使用。", "Report issues, suggest features or discuss usage." });
            messages.Add("contact.qq", new string[2] { "QQ 一群 已满", "QQ Group 1 full" });
            messages.Add("contact.qq2", new string[2] { "QQ 二群 已满", "QQ Group 2 full" });
            messages.Add("contact.qq3", new string[2] { "QQ 三群 已满", "QQ Group 3 full" });
            messages.Add("contact.qq4", new string[2] { "QQ 四群", "QQ Group 4" });
            messages.Add("contact.qq5", new string[2] { "QQ 五群", "QQ Group 5" });
            messages.Add("contact.douyin", new string[2] { "作者抖音号 功能需求和 BUG 反馈", "Author's Douyin, for feature requests and bug reports" });
            messages.Add("contact.open", new string[2] { "打开", "Open" });
            messages.Add("contact.update", new string[2] { "版本更新", "Updates" });
            messages.Add("contact.copy", new string[2] { "复制", "Copy" });
            messages.Add("contact.copied", new string[2] { "已复制", "Copied" });
            messages.Add("contact.copyfail", new string[2] { "复制失败", "Copy failed" });
            messages.Add("contact.free.n", new string[3] { "GPLv3 允许商用及再分发。官方版本在官网免费提供，捐赠自愿。", "GPLv3 permits commercial use and redistribution. Official downloads are free; donations are optional.", "GPLv3 に基づく商用利用・再配布が可能です。公式版は無料、寄付は任意です。" });
            messages.Add("contact.close", new string[2] { "关闭", "Close" });
            messages.Add("set.timertick", new string[2] { "计时器恒定节拍", "Constant timer tick" });
            messages.Add("set.gtimer", new string[2] { "全局计时器分辨率", "Global timer resolution" });
            messages.Add("set.shader.n", new string[2] { "只在驱动更新后花屏或卡顿时清理，不要随便清理。之后各游戏要重新编译着色器，第一局、第二局会明显卡顿。", "Clear only after driver-update corruption or stutter, never casually. Games then recompile shaders, so the first and second matches stutter noticeably." });
            messages.Add("about.desc", new string[3] { "开源 Windows 游戏运行时资源编排器", "Open-source Windows game runtime orchestrator", "オープンソースの Windows ゲーム実行時リソース管理ツール" });
            messages.Add("about.author", new string[2] { "作者", "Author" });
            messages.Add("about.douyin", new string[2] { "抖音", "Douyin" });
            messages.Add("about.repo", new string[3] { "开源仓库地址", "Source repository", "ソースリポジトリ" });
            messages.Add("about.lic", new string[2] { "许可协议", "License" });
            messages.Add("about.lic.value", new string[3] { "GPL-3.0-only ↗", "GPL-3.0-only ↗", "GPL-3.0-only ↗" });
            messages.Add("about.free", new string[3] { "永久免费", "Free forever", "永久無料" });
            messages.Add("about.refund.hint", new string[3] { "Pavise 永久免费。如您通过任何渠道付费购买本软件，请向卖家或交易平台申请退款。", "Pavise is free forever. If you paid for it through any channel, request a refund from the seller or purchase platform.", "Pavise は永久無料です。有料で購入された場合は、販売者または購入先のプラットフォームに返金を申請してください。" });
            messages.Add("about.contact.hint", new string[2] { "Bug、建议和使用问题可通过抖音私信反馈。", "Report bugs, suggestions, or usage issues via Douyin direct message." });
            messages.Add("set.amdalag", new string[2] { "AMD Anti-Lag 低延迟", "AMD Anti-Lag low latency" });
            messages.Add("set.rsr", new string[2] { "RSR 驱动级升格", "RSR driver-level upscaling" });
            messages.Add("set.rsr.n", new string[2] { "游戏内降低分辨率，由驱动放大回原生分辨率，以画质换帧率。1080p 屏幕模糊更明显；对局开启，退局恢复。", "Lower the in-game resolution for driver upscaling to native, trading image quality for FPS. Blur is more noticeable at 1080p. Enabled during play; restores at game end." });
            messages.Add("set.lang", new string[2] { "界面语言", "Language" });
            messages.Add("set.exitgrace", new string[2] { "退局确认等待时间", "Game exit confirmation delay" });
            messages.Add("set.exitgrace.seconds", new string[2] { "{0} 秒", "{0} s" });
            messages.Add("set.exitgrace.n", new string[2] { "默认 8 秒，修改立即生效。0 秒即刻退局，可能误判进程交接；后台压制先解除，不受等待时间影响。", "Default: 8 s; applies immediately. 0 s ends the session at once and may misread process handoffs. Background suppression is released before the wait." });
            messages.Add("set.exitgrace.fail", new string[2] { "退局等待时间保存失败，已保留原设置。", "Could not save the exit delay. The previous setting was retained." });
            messages.Add("set.lang.n", new[] { "选择语言后立即生效。繁体中文和葡萄牙语沿用简体中文诊断日志格式。", "The language applies immediately. Traditional Chinese and Brazilian Portuguese keep the Simplified Chinese diagnostic log format.", null, "O idioma muda imediatamente. O chinês tradicional e o português do Brasil mantêm o formato dos registros de diagnóstico em chinês simplificado.", "語言會立即套用。繁體中文與巴西葡萄牙文沿用簡體中文的診斷日誌格式。" });
            messages.Add("set.lang.summary", new[] { "切换界面语言", "Change the UI language", null, "Alterar o idioma da interface", "切換介面語言" });
            messages.Add("lang.zh-hans", new[] { "简体中文", "简体中文", null, "简体中文", "简体中文" });
            messages.Add("lang.zh-hant", new[] { "繁體中文", "繁體中文", null, "繁體中文", "繁體中文" });
            messages.Add("lang.zh", new string[2] { "中文", "中文" });
            messages.Add("lang.en", new string[2] { "English", "English" });
        }
    }
}
