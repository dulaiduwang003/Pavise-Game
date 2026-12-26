using System.Collections.Generic;

namespace PaviseApp
{
    internal static partial class Lang
    {
        private static void AddSchedulingMessages(Dictionary<string, string[]> messages)
        {
            messages.Add("schedule.quick.all", new string[3] { "全选", "All cores", "すべて選択" });
            messages.Add("schedule.quick.perf", new string[3] { "只选大核", "P-cores only", "Pコアのみ" });
            messages.Add("schedule.quick.eff", new string[3] { "只选小核", "E-cores only", "Eコアのみ" });
            messages.Add("schedule.quick.nosmt", new string[3] { "去除超线程", "One thread per core", "各コア1スレッド" });
            messages.Add("schedule.quick.smt", new string[3] { "补全超线程", "Include sibling threads", "同一コアのスレッドを追加" });
            messages.Add("schedule.manual.required", new string[2] { "当前由系统调度。请选择核心并保存，右上角开关控制启停。", "Using system scheduling. Select cores and save; the top switch enables this range." });
            messages.Add("schedule.manual.pickgame", new string[2] { "请从游戏库打开某个游戏的「游戏核心范围」，按游戏保存手动配置。", "Open Game core range for a game in the library to save its manual configuration." });
            messages.Add("schedule.manual.mode", new string[3] { "手动", "Manual", "手動" });
            messages.Add("schedule.manual.selected", new string[3] { "已选", "Selected", "選択済み" });
            messages.Add("schedule.manual.select", new string[3] { "选择游戏核心", "Select game cores", "ゲームコアを選択" });
            messages.Add("schedule.manual.isolation", new string[3] { "核心隔离 · 为系统保留至少两个物理核心", "Core isolation · Leave at least two physical cores for the system", "コア分離 · システム用に物理コアを2つ以上残す" });
            messages.Add("schedule.manual.help", new string[3] { "点击数字选线程，点击 C 编号选整核。隔离包含同核线程，须在范围外留下两颗完整物理核心。方向键移动，空格选择。", "Click a number for a thread or C for a whole core. Isolation includes sibling threads and must leave two whole cores outside. Arrow keys move; Space selects.", "数字で論理CPU、C番号で物理コア全体を選択。分離は同一コアのスレッドを含み、対象外に物理コアを2つ残す必要があります。CPU 0のコアも選択できます。矢印キーで移動、スペースで選択。" });
            messages.Add("schedule.manual.sharedrange", new string[2] { "后台程序仍可使用游戏所选核心，后台繁忙时游戏可能变卡，可开启核心隔离。", "Background programs can still use the cores selected for the game; the game may stutter when the background is busy. Turn on core isolation to avoid this." });
            messages.Add("schedule.manual.save", new string[2] { "保存", "Save" });
            messages.Add("schedule.manual.reset", new string[2] { "恢复已保存", "Reload saved" });
            messages.Add("schedule.manual.draft", new string[2] { "修改未保存，离开会丢失；保存后下次启动游戏生效。", "Unsaved changes are lost when leaving. Save to apply on the next game launch." });
            messages.Add("schedule.manual.autosaved", new string[2] { "配置已保存，下次启动游戏使用此范围。", "Configuration saved. This range applies on the next game launch." });
            messages.Add("schedule.manual.savedoff", new string[2] { "配置已保存，游戏核心范围当前关闭，可在深度调优中开启。", "Configuration saved; game CPU range is off. Enable it in advanced tuning." });
            messages.Add("schedule.manual.unsaved", new string[2] { "选择未保存：{0} 离开会丢失修改。", "Unsaved selection: {0} Changes are lost when leaving." });
            messages.Add("schedule.manual.autofailed", new string[2] { "本次修改未保存：{0} 草案已保留。", "Changes were not saved: {0} Your draft is retained." });
            messages.Add("schedule.manual.topology", new string[3] { "CPU 拓扑已变化或无法确认，请重新选择核心。", "CPU topology changed or could not be verified. Select the cores again.", "CPU構成が変化したか確認できません。コアを再選択してください。" });
            messages.Add("schedule.manual.minimum", new string[3] { "至少选择一个有效的逻辑核心。", "Select at least one valid logical CPU.", "有効な論理CPUを1つ以上選択してください。" });
            messages.Add("schedule.manual.allocated", new string[3] { "系统已有其他核心保留。手动隔离需先释放已有保留；仅设置亲和性时请避开被占用的核心。", "Other cores are already reserved. Release existing reservations before manual isolation; for affinity only, avoid reserved cores.", "他のコア予約があります。手動分離の前に既存の予約を解除してください。アフィニティのみの場合は予約済みコアを避けてください。" });
            messages.Add("schedule.manual.spare", new string[3] { "隔离后须为系统留下至少两个可用物理核心，请减少选择。", "Leave at least two available physical cores outside isolation. Select fewer cores.", "分離の対象外に物理コアを2つ以上残してください。" });
            messages.Add("schedule.manual.savefailed", new string[3] { "配置保存失败，请重试。", "Could not save the configuration. Please retry.", "設定を保存できませんでした。再試行してください。" });
            messages.Add("schedule.manual.changed", new string[2] { "该游戏配置已被外部修改或移除。请恢复已保存配置后重新编辑。", "This game's configuration changed externally or was removed. Reload the saved configuration before editing again." });
            messages.Add("schedule.manual.rule", new string[3] { "手动配置在本局保持固定，不进行自动扩核或学习；退出游戏后恢复。", "Manual selection stays fixed for this session, with no automatic expansion or learning. Restored when the game exits.", "このセッション中は手動設定を固定し、自動拡張や学習は行いません。終了時に復元します。" });
            messages.Add("schedule.manual.plan", new string[3] { "手动游戏核心：{0}", "Manual game CPUs: {0}", "手動ゲームCPU：{0}" });
            messages.Add("schedule.manual.plan.unused", new string[2] { "手动游戏核心：{0}（已选全部核心，游戏核心范围本局未启用）", "Manual game CPUs: {0} (all CPUs selected; game core range is off this session)" });
            messages.Add("schedule.manual.plan.reference", new string[2] { "手动游戏核心：{0}（游戏核心范围本局未启用，不限制游戏进程，仅供后台选核避让参考）", "Manual game CPUs: {0} (game core range is off this session; the game is not restricted and the range only guides background placement)" });
            messages.Add("schedule.auto.unsupported", new string[2] { "当前处理器组或进程位数无法安全表示完整核心拓扑，本次不落核。", "The processor groups or process bitness cannot safely represent the complete topology; no placement applied." });
            messages.Add("schedule.auto.identity", new string[3] { "无法确认当前游戏进程身份，本局保持共享。", "The current game process identity could not be verified; cores stay shared for this session.", "現在のゲームプロセスの識別情報を確認できません。このセッションは共有を維持します。" });
            messages.Add("schedule.auto.capture", new string[3] { "无法保存落核前的状态，本局保持共享。", "The original placement state could not be saved; cores stay shared for this session.", "配置変更前の状態を保存できません。このセッションは共有を維持します。" });
            messages.Add("schedule.auto.processrights", new string[3] { "游戏拒绝调整核心范围，本局保持共享。", "The game refused core range changes; cores stay shared for this session.", "ゲームがコア範囲の変更を拒否しました。このセッションは共有を維持します。" });
            messages.Add("schedule.auto.placementunavailable", new string[3] { "游戏核心分配无法确认，本局停止落核尝试，保持共享。", "Game core placement could not be verified; placement attempts stop and cores stay shared for this session.", "ゲームのコア配置を確認できません。このセッションでは配置の試行を停止し共有を維持します。" });
            messages.Add("schedule.auto.failed", new string[3] { "系统隔离没有生效，已撤回，本局保持共享。", "System isolation did not take effect and was rolled back; cores stay shared for this session.", "システムの隔離が有効にならなかったため元に戻しました。このセッションは共有のままにします。" });
            messages.Add("schedule.auto.pending", new string[3] { "上一次隔离的还原还没确认，本局不再独占；请查看运行日志。", "Restoring the previous isolation is not confirmed yet, so no cores are dedicated this session. See the run log.", "前回の隔離の復元が未確認のため、このセッションは専有しません。実行ログを確認してください。" });
            messages.Add("schedule.auto.placement", new string[3] { "未能确认游戏亲和性，本局停止落核；具体阶段与错误码见运行日志。", "Game affinity could not be verified; placement stops for this session. See the run log for the stage and error code.", "ゲームのアフィニティを確認できません。実行ログで失敗した段階とエラーコードを確認してください。" });
            messages.Add("schedule.auto.threadmask", new string[3] { "检测到线程已有独立亲和性，为避免覆盖其原分配，本局停止落核。", "A thread already has its own affinity. Placement stops this session to preserve that assignment.", "独自のアフィニティを持つスレッドがあります。元の割り当てを保護するため、このセッションの配置を停止します。" });
            messages.Add("schedule.auto.threadcpusets", new string[3] { "检测到线程已有 CPU Sets 分配，为保留原设置，本局停止落核。", "A thread already has a CPU Sets assignment. Placement stops this session to preserve it.", "スレッドに既存の CPU Sets 割り当てがあります。元の設定を保護するため、このセッションの配置を停止します。" });
            messages.Add("schedule.auto.threadunstable", new string[3] { "有限次数核验后线程仍在变化，无法确认完整线程范围，本局停止落核。", "The thread set remained unstable after bounded checks. Placement stops this session because coverage is unconfirmed.", "回数を制限した確認後もスレッド構成が変化しています。全体を確認できないため、このセッションの配置を停止します。" });
            messages.Add("schedule.auto.threadaccess", new string[3] { "无法打开待核验线程，本局停止落核；原因未确认，不能仅据此判断为反作弊限制。", "A thread could not be opened for verification. Placement stops this session; this alone does not establish an anti-cheat restriction.", "確認対象のスレッドを開けないため、このセッションの配置を停止します。これだけではアンチチートによる制限と断定できません。" });
            messages.Add("schedule.auto.threadunconfirmed", new string[3] { "线程身份、亲和性或 CPU Sets 未能完整核验，本局停止落核；具体步骤见绑定证据。", "Thread identity, affinity or CPU Sets could not be fully verified. Placement stops this session; see binding evidence for the stage.", "スレッドの識別情報、アフィニティまたは CPU Sets を完全に確認できません。配置を停止します。段階はアフィニティの証拠を確認してください。" });
            messages.Add("schedule.auto.accessdenied", new string[3] { "游戏拒绝调整核心范围，本局保持共享。", "The game refused core range changes; cores stay shared for this session.", "ゲームがコア範囲の変更を拒否しました。このセッションは共有を維持します。" });
            messages.Add("schedule.auto.placementbusy", new string[3] { "线程放置协调锁正被占用，本次未进入写入阶段，本局停止落核。", "The thread-placement coordination lock was busy. This attempt did not enter the write stage; placement stops this session.", "スレッド配置の調整ロックが使用中です。今回は書き込みに進まず、このセッションの配置を停止します。" });
            messages.Add("schedule.auto.placementrecovery", new string[3] { "线程或 Job 的恢复与所有权尚未结清，本局停止新增落核并保留恢复记录。", "Thread or Job recovery and ownership remain unresolved. New placement stops this session and recovery records are retained.", "スレッドまたは Job の復元と所有権が未解決です。新たな配置を停止し、復元記録を保持します。" });
            messages.Add("schedule.auto.originalchanged", new string[3] { "写入前发现游戏亲和性与记录原值不同，保留当前设置，本局停止落核。", "Game affinity changed from the recorded original before the write. Current settings are preserved and placement stops this session.", "書き込み前にアフィニティが記録した元の値と異なりました。現在の設定を保持して配置を停止します。" });
            messages.Add("schedule.auto.placementmismatch", new string[3] { "亲和性或 Job 核验结果与目标不一致，本局停止落核；是否完成恢复以恢复记录为准。", "Affinity or Job verification did not match the target. Placement stops this session; consult recovery records for restoration status.", "アフィニティまたは Job の確認結果が目標と一致しません。配置を停止します。復元状態は復元記録を確認してください。" });
            messages.Add("schedule.auto.placementexception", new string[3] { "放置流程发生异常，本局停止落核；异常类型见绑定证据和运行日志。", "An exception occurred during placement. Placement stops this session; see binding evidence and the run log for its type.", "配置処理で例外が発生したため、このセッションの配置を停止します。例外の種類はアフィニティの証拠と実行ログを確認してください。" });
            messages.Add("schedule.auto.affinityrange", new string[3] { "候选核心超出游戏现有亲和性范围，未修改游戏设置。", "Candidate cores exceed the game's existing affinity; no placement was written.", "候補コアが既存のアフィニティ範囲外のため変更していません。" });
            messages.Add("schedule.auto.affinitywrite", new string[3] { "系统拒绝写入游戏亲和性；具体错误码见运行日志。", "The system rejected the game affinity write; see the run log for the error code.", "ゲームのアフィニティ書き込みが拒否されました。実行ログでエラーコードを確認してください。" });
            messages.Add("schedule.auto.affinityread", new string[3] { "无法读取游戏亲和性，尚不能确认落核状态；请查看运行日志。", "Game affinity could not be read; placement is unconfirmed. See the run log.", "アフィニティを読み取れず配置を確認できません。実行ログを確認してください。" });
            messages.Add("schedule.auto.restorehandle", new string[3] { "无法保留游戏恢复句柄，未写入亲和性。", "The restore handle could not be retained; no affinity was written.", "復元用ハンドルを保持できなかったためアフィニティを変更していません。" });
            messages.Add("schedule.auto.external", new string[3] { "游戏核心相关性被改写，本局硬绑定已停用。隔离按原记录恢复，保留外部修改。", "Game affinity was changed externally. Hard binding is stopped for this session; isolation restores from its records while preserving external changes.", "ゲームのアフィニティが外部で変更されたため、このセッションの固定を停止しました。外部変更を保持して分離を復元します。" });
            messages.Add("schedule.auto.state.blocked", new string[3] { "本局保持共享", "Shared for this session", "このセッションは共有" });
            messages.Add("schedule.auto.allow", new string[3] { "启用游戏核心范围", "Enable game core range", "コアスケジューリングを有効化" });
            messages.Add("schedule.auto.live.game", new string[3] { "当前游戏", "Game", "ゲーム" });
            messages.Add("schedule.auto.live.active", new string[2] { "活跃线程 / 可用核", "Busy threads / cores" });
            messages.Add("schedule.auto.live.load", new string[3] { "线程负载", "Thread load", "スレッド負荷" });
            messages.Add("schedule.auto.live.windows", new string[2] { "采样间隔", "Sample interval" });
            messages.Add("schedule.auto.live.releases", new string[2] { "后台避让进程", "Background moved" });
            messages.Add("schedule.auto.state.pending", new string[3] { "隔离还原未确认", "Isolation restore not confirmed", "隔離の復元が未確認" });
            messages.Add("schedule.auto.reserved.other", new string[3] { "{0} 已被系统或其他工具保留，不参与独占。", "{0} is reserved by the system or another tool and is left out of the exclusive cores.", "{0} はシステムまたは他のツールが予約しているため、専有の対象外です。" });
            messages.Add("log.autocore.unavailable", new string[3] { "自动核心独占 本局不用 {0}", "Auto exclusive cores not used this session: {0}", "自動コア専有はこのセッションで使用しません：{0}" });
            messages.Add("log.autocore.allocated", new string[3] { "已被保留的核心 {0} 不参与独占", "Already reserved cores {0} are left out of the exclusive cores", "予約済みのコア {0} は専有の対象外" });
            messages.Add("log.autocore.engaged", new string[3] { "核心独占已生效 {0} 游戏亲和性与系统隔离均已读回确认", "Exclusive cores in effect: {0}; game affinity and system isolation verified", "コア専有が有効：{0}。ゲームのアフィニティとシステムの隔離を確認済み" });
            messages.Add("log.autocore.released", new string[3] { "核心独占已还原 系统隔离与游戏亲和性已恢复", "Exclusive cores released; system isolation and game affinity restored", "コア専有を解除。システムの隔離とゲームのアフィニティを復元" });
            messages.Add("log.autocore.releasepending", new string[3] { "核心独占还原未完全确认 下次启动继续恢复", "Exclusive core release not fully confirmed; recovery continues at next launch", "コア専有の解除を完全には確認できません。次回起動時に復元を続行" });
            messages.Add("log.autocore.threadoverride", new string[3] { "核心独占 {0} 有 {1} 个线程自设了核心分配、{2} 个线程无法读取；按所选核心范围绑定，这些线程改由该范围调度", "Exclusive cores: {0} has {1} threads with their own placement and {2} unreadable threads; binding to the selected range, which now governs them", "コア専有：{0} は独自配置のスレッドが {1} 個、読み取れないスレッドが {2} 個あります。選択した範囲に固定し、以後はその範囲で管理します" });
            messages.Add("log.autocore.deferred", new string[3] { "核心独占 暂缓落核：第 {0}/{1} 次尝试未进入写入（步骤={2}），{3} 秒后重试", "Exclusive cores deferred: attempt {0}/{1} stopped before any write (stage={2}); retrying in {3} s", "コア専有を保留：{0}/{1} 回目は書き込み前に中断（段階={2}）。{3} 秒後に再試行します" });
            messages.Add("log.autocore.blocked", new string[3] { "核心独占 本局停用 {0}", "Exclusive cores stopped for this session: {0}", "コア専有をこのセッションで停止：{0}" });
            messages.Add("log.autocore.external", new string[3] { "其他程序改动了游戏亲和性 读回 0x{0} 已让出核心独占", "Another program changed the game's affinity (read back 0x{0}); exclusive cores withdrawn", "他のプログラムがゲームのアフィニティを変更（読み戻し 0x{0}）。コア専有を撤回" });
            messages.Add("log.placement.unreadable", new string[3] { "暂时无法读取实际核心分配，当前状态未知。", "Actual core placement could not be read; its current state is unknown.", "実際のコア配置を読み取れないため、現在の状態は不明です。" });
            messages.Add("log.placement.unconfirmed", new string[3] { "核心策略尚未完整确认。", "The core policy has not been fully verified.", "コアポリシーを完全には確認できていません。" });
            messages.Add("log.placement.stopped", new string[3] { " 本局停止自动重试。", " Automatic retries stopped for this session.", " このセッションの自動再試行を停止しました。" });
            messages.Add("schedule.isolation", new string[3] { "隔离范围", "Isolation range", "隔離範囲" });
            messages.Add("schedule.isolation.idle", new string[3] { "隔离状态：当前未启用。", "Isolation: currently inactive.", "隔離：現在は未有効です。" });
            messages.Add("schedule.isolation.active", new string[3] { "隔离状态：已生效，系统范围与游戏准入已读回确认。", "Isolation active; system range and game admission verified.", "隔離有効。システム範囲とゲームアクセスを確認済み。" });
            messages.Add("schedule.isolation.failed", new string[3] { "隔离状态：未生效，已撤回隔离改动；请查看运行日志。", "Isolation inactive; isolation changes rolled back. See the runtime log.", "隔離は未有効。変更を復元しました。実行ログを確認してください。" });
            messages.Add("schedule.isolation.pending", new string[3] { "隔离恢复尚未确认，请保留程序并查看日志；下次启动会继续恢复。", "Isolation restoration is unconfirmed. Keep the app and check the log; recovery retries at next launch.", "隔離の復元未確認。アプリを保持しログを確認。次回起動時に復元を再試行します。" });
            messages.Add("core.band.ccd", new string[3] { "CCD {0}", "CCD {0}", "CCD {0}" });
            messages.Add("core.band.ccd.cache", new string[3] { "CCD {0} · 3D 缓存", "CCD {0} · 3D Cache", "CCD {0} · 3D キャッシュ" });
            messages.Add("core.tag.cache", new string[3] { "缓存", "Cache", "キャッシュ" });
            messages.Add("core.band.perf", new string[3] { "性能核", "P-cores", "P コア" });
            messages.Add("core.band.eff", new string[3] { "能效核", "E-cores", "E コア" });
            messages.Add("core.band.all", new string[3] { "处理器核心", "CPU cores", "CPU コア" });
            messages.Add("core.band.meta.smt", new string[3] { "{0} 物理核 / {1} 线程 · 带超线程", "{0} physical cores / {1} threads, with Hyper-Threading", "物理コア {0} 個 / {1} スレッド · SMT あり" });
            messages.Add("core.band.meta.solo", new string[3] { "{0} 物理核 / {1} 线程", "{0} physical cores / {1} threads", "物理コア {0} 個 / {1} スレッド" });
            messages.Add("core.tag.exclusive", new string[3] { "独占", "Exclusive", "専有" });
            messages.Add("core.topo.unknown", new string[3] { "未知处理器", "Unknown processor", "不明なプロセッサ" });
            messages.Add("t.cputopology.1", new string[3] { "无", "None", "なし" });
            messages.Add("t.cputopology.2", new string[3] { " 个 核 ", " cores: ", " コア: " });
        }
    }
}
