<div align="center">

<a href="https://pavise.club/en/">
  <img src="docs/icon.png" width="88" height="88" alt="Pavise logo">
</a>

# PAVISE

**English** · [简体中文](README.zh-CN.md) · [Guia em português](README.pt-BR.md)

### Keep resources for your game.

**A free, open-source runtime resource orchestrator for Windows games.**<br>
Intelligent background suppression during play helps your existing hardware devote more of its performance to the current game.

**Source version 3.3.2.1 · Intelligent background suppression · Per-game configuration · Diagnostic logs**

[![License: GPL-3.0-only](https://img.shields.io/badge/license-GPL--3.0-d6b451?style=flat-square&labelColor=171a21)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/dulaiduwang003/Pavise-Game?style=flat-square&labelColor=171a21&color=d6b451)](https://github.com/dulaiduwang003/Pavise-Game/releases/latest)
[![GitHub downloads](https://img.shields.io/github/downloads/dulaiduwang003/Pavise-Game/total?style=flat-square&labelColor=171a21&color=d6b451)](https://github.com/dulaiduwang003/Pavise-Game/releases)
[![GitHub stars](https://img.shields.io/github/stars/dulaiduwang003/Pavise-Game?style=flat-square&labelColor=171a21&color=d6b451)](https://github.com/dulaiduwang003/Pavise-Game)

**[Website](https://pavise.club/en/) · [Download and updates](https://github.com/dulaiduwang003/Pavise-Game/releases/latest) · [User guide](https://pavise.club/en/docs/v3/) · [Report an issue](https://github.com/dulaiduwang003/Pavise-Game/issues)**

**QQ group 6** · `1103525768` · [All QQ groups](https://pavise.club/en/about/)

</div>

> This repository provides **Pavise source code, build instructions, and runnable regression tests**. The current source version is 3.3.2.1. Available downloads and published release notes are listed on the [releases page](https://github.com/dulaiduwang003/Pavise-Game/releases/latest).

## Why runtime resource orchestration?

Pavise is a free, open-source **runtime resource orchestrator for Windows games**. Built around intelligent background suppression during play, it coordinates CPU placement, critical threads, performance priorities, and power policies for the current game.

**Pavise focuses on how resources are allocated and used while a game is running.** Game-thread placement, CPU selection, power states, and competing workloads all shape the gaming experience. Per-game configuration, execution checks, and restoration after play give players control over runtime scheduling and help them get more from the hardware they already own.

Our goal is to make **professional Windows gaming resource management freely available to every player, for a smoother and more consistent gaming experience.** Players should not need expensive optimization software to make good use of their own hardware. That is why Pavise remains free and open source: its implementation can be read, its behavior can be checked, and its tools are available to everyone.

## At its core: intelligent background suppression

**Pavise reduces competition from background activity during play, leaving more of your hardware's existing performance available to the game.** Browsers, launchers, updaters, and other background applications share CPU, disk, and GPU resources with your game. Pavise manages eligible background workloads according to the selected mode and current load.

Once the guard is enabled and a game is detected, Pavise can, according to your settings:

- **Make eligible background work yield** by setting CPU priority to Idle and suppressing timer requests on the first pass. Keep efficiency mode, disk I/O priority 0 and memory-page priority 1 in effect.
- **Adjust to the situation:** Both modes apply the full scope while the game is in the foreground, including apps with windows; Smart mode releases governance when you switch away, while Competitive mode keeps it.
- **Protect applications you need:** ordinary background governance protects the game, essential dependencies, and allowlisted applications. Add voice chat, streaming tools, and other applications that need their resources to the whitelist.
- **Restore owned changes after play.** The diagnostic log records suppression and restoration results.

CPU scheduling, thread coordination, power, and graphics settings can work alongside background suppression. Choose each module according to your PC and the needs of each game.

## Before you start

**Most features apply only during a game session and restore their changes afterward. Features that do not restore on game exit are marked separately.** Persistent settings have their own disable or restore actions, and some require a restart. Deleted files and cleared caches are not reversible setting changes.

**Avoid running Pavise alongside other tools that manage process priorities or CPU affinity**, as they may repeatedly overwrite each other's settings.

**Security software and allowlisting:** depending on the features you select, Pavise changes process scheduling, services, power settings, and registry values; some actions use PowerShell. Security software may detect, block, or flag these operations. Download from an official source and verify its origin before adding Pavise to your security software's allowlist. **If you have concerns about these operations, review the public source code or build it yourself before deciding whether to run it with administrator privileges.**

Results depend on the game, hardware, drivers, and background load. Compare smoothness, stutter, and responsiveness in a repeatable scene.

## Download and get started

Requirements: **Windows 10 version 2004 (build 19041) or later, .NET Framework 4.7.2 or later, and administrator privileges.** Features are available according to the capabilities of your PC.

| Download option | Link |
| --- | --- |
| Website | [Download and updates](https://pavise.club/en/changelog/#latest) |
| GitHub | [Releases and downloads](https://github.com/dulaiduwang003/Pavise-Game/releases/latest) |
| Quark cloud drive | [Alternative download; check the version](https://pan.quark.cn/s/3c8c986b3ea4) |

1. Download to a permanent folder. If using the complete ZIP, extract all accompanying files together.
2. Run as administrator, add the actual game EXE, and review the whitelist and per-game settings.
3. Select the features you want, choose Smart or Competitive mode and the background governance level, then enable the guard and start your game.
4. After leaving the game, check the restoration status. For troubleshooting, export the complete diagnostic log from **Settings → General → Diagnostic log**.

Before upgrading, exit the game and close the old version normally. In-app updates are under **About → Check for updates** and preserve your personal data.

## Build from source

Use the .NET Framework C# compiler and Windows PowerShell included with Windows, plus `link.exe`, `lib.exe` and `rc.exe` from Visual Studio Build Tools (MSVC x64 tools and a Windows SDK). The build script finds these tools with vswhere, or you can point `PAVISE_MSVC_ENV` at your own environment script. The ETW and CPUID object files are precompiled with Zig and stored in `src/Interop/NativeEtwImage.cs` and `src/Interop/NativeCpuImage.cs`. The standard build links them into `Pavise.exe` without requiring Zig. The [source guide](docs/SOURCE-GUIDE.md) maps the current directories and build entry points.

```bat
build.cmd -b prod
```

The output is `build\Pavise.exe`. It imports only KERNEL32 and mscoree and needs no VC runtime; the build checks the implementation and version identity. `build.cmd -b dev <output> --il-only` builds a pure IL twin from the same sources for tests and release checks that load the program as an assembly; it is not for release.

## Tests and benchmarks

This repository includes runnable regression tests for the current source, covering intelligent background governance, configuration reads, session and configuration identity, bounded retries, restoration ownership, timers, and security software detection. Run the published suites with:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools/Run-PublicTests.ps1
```

Tests use in-memory settings, controlled interfaces, or their own processes. Test windows stay hidden, and the Pavise application entry point is not started. The independent CPU and memory benchmark also provides capability probes, measurement checks, and controlled background CPU-placement experiments. See the [test documentation](tests/README.md) for requirements, isolation boundaries, and measurement limits.

Development experiments on Microsoft background governance, Job limits, recovery, CPU topology, runtime overhead, and independent benchmarks are collected in [Experiments and validation](https://github.com/dulaiduwang003/Pavise-Game/blob/pavise3x/docs/experiments/README.md). Each topic includes methods, data, and test conditions. The linked records cover measurements from November 7–10, 2026 on the 3.3.0.8 development snapshot.

## Complete feature list

The following lists the features and sub-capabilities in the current 3.3.2.1 source. Availability depends on Windows, hardware, drivers, and the game. See the [user guide](https://pavise.club/en/docs/v3/) for instructions.

<details>
<summary>View the complete feature list</summary>

| Group | Features |
| --- | --- |
| **Guard and overview** | Guard switch, Smart and Competitive modes, game and guard status, hardware and utilization monitoring, live CPU, GPU, and memory readings, and session counters for suppressed processes and paused services. |
| **Intelligent background suppression (core)** | Background governance switch, dynamic scope expansion under load, focused suppression, background CPU, disk I/O and memory-page priority reduction, efficiency mode (EcoQoS), timer request suppression, Delivery Optimization download yielding, automatic maintenance limits during play, game and essential dependency protection, and restoration after play. |
| **Game library and detection** | Game executable detection; adding an EXE or a running game; selecting minimized or tray games; Steam and WeGame scanning; automatic library additions; ignore list and undo; search; renaming games; replacing or restoring covers; removing games. |
| **Per-game tuning** | Per-game configuration; forced optimization trigger; disabling fullscreen optimizations; disabling CFG per game; NVIDIA ReBAR; NVIDIA low latency; advanced tuning grouped into CPU and Other with saved values shown inline; game core range and isolation; a separate render-thread affinity switch with Auto dual core and Manual modes and optional whole-core avoidance; per-game opt-out of Performance priority and Game thread boost. |
| **Suppress family processes (LoL)** | Add League of Legends.exe to the library and enter a match so Pavise can observe rendering. Once enabled, eligible related apps and launchers follow ordinary background rules during matches and are restored afterward. Game, whitelist, and platform protection still apply. |
| **CPU placement and isolation** | All-core, P-core, E-core, CCD, and cache-domain selection; manual logical processor selection; keeping one thread per core or including SMT siblings; whole-core background avoidance; draft CPU selections with Save and Reload saved; CPU-range restoration. |
| **Performance priority, thread boost, and render thread affinity** | Advanced tuning offers two per-game switches that are on by default. Performance priority raises the game's process, disk and GPU priorities and locks high-performance QoS. Game thread boost uses lightweight presentation sampling to raise the frame-submitting thread, with a busiest-thread fallback when the identification budget is exhausted. Auto dual core pins the render thread to the two best physical cores, and Manual pins it to chosen CPUs. Changes apply next session and owned changes are restored when it is turned off, the game ends, or the app exits. Game memory priority adjustment and its legacy recovery path have been removed. |
| **In-game power** | No-switch, managed, or existing power plans; managed power and dynamic parameters; separate AC and DC settings; CPU-topology matching; core parking, EPP, and boost coordination; plan and parameter verification; an in-game power-plan guard; original-plan restoration; laptop vendor performance modes; Lenovo SmartFan and ASUS G-Helper integration; original vendor-mode restoration; handheld compatibility; keeping the system awake during play. |
| **Timers** | Global timer resolution; high-resolution timer requests during play; timer readback and post-restart verification; timer-state restoration. |
| **Memory and caches** | Turn Standby memory cleanup on or off in Environment. Open Parameters to choose Default, Conservative, Aggressive, or Custom and adjust the standby-list size threshold, available-memory threshold, and polling interval. Other features include manual deep cleanup, reclaiming Pavise's own memory during play, and a display of changes in available physical memory. |
| **Graphics and presentation** | NVIDIA maximum-performance preference and shader-cache size; disabling background game recording. |
| **System performance** | System enhancements opens an Adjust dialog with 11 individual switches: VBS, memory integrity, hypervisor launch, basic and extended CPU software mitigations, keeping audio awake on AC power, and five multimedia scheduling items. Extended mitigations are available only on supported processors. Upgrading preserves existing choices. Enabling it reduces protection and can affect Hyper-V and WSL2. Restart Windows after applying or restoring these settings. Windows Update services can be paused separately when a match begins and are restored when the session ends. |
| **Audio** | Keeping audio awake on AC power; original audio setting restoration. |
| **Performance laboratory** | EPP power yielding, maximum GPU clock requests (raise the clock floor on supported AMD GPUs or request a clock lock on NVIDIA), maximum power limits on supported AMD and NVIDIA discrete GPUs, CPU idle policy (original policy or higher idle threshold), and laboratory-state checks and restoration. |
| **GPU spoofing** | In Environment, choose a GPU model from the list to change the names of eligible discrete PCI GPUs in Windows. The model names depend on the GPU vendor and device type. Intel discrete GPUs use NVIDIA names. Laptops and handhelds use laptop names. Desktops and unknown device types use desktop names. The card shows the original and visible names for each GPU. All apps can see the new names. Confirm to restart the graphics drivers when switching models or choosing No spoofing to restore the original names. The selection is disabled while a game is preparing or running. Pending changes offer Retry unless Windows requires a PC restart. A driver update may restore the original names. |
| **Anti-cheat suppression and protection** | The per-game ACE suppression switch in the Library is off by default. It applies to eligible ACE processes during matches, using a Job to lock Idle priority and one logical processor, and restores settings when the match ends. EasyAntiCheat, BattlEye, Vanguard and game-bundled components receive protection only. Other anti-cheat software is protected or recorded. Anti-cheat software stays outside ordinary background governance. |
| **Whitelist and dependency protection** | Adding running processes, services, EXEs, or files by drag and drop; path and family protection; name search; scope inspection; removal; restoring platform and preset lists; protection for Windows system processes, gaming network accelerators, GPU drivers, hardware power and cooling tools, anti-cheat and game-protection components (marked protection only or record only), input/audio/peripheral driver chains, and streaming tools; viewing and clearing the process access restriction history. View detected keyboards, mice, and headsets with their connection state. Verified peripheral background programs are exempt during games. |
| **League of Legends and WeGame** | Dedicated LoL enhancements; auxiliary-process cleanup and restoration; immediate cleanup or restore; headless LoL client; lobby restoration; LoL add-on inspection and removal; overlay-cleanup notices; login and update dependency protection. |
| **System checkup** | Sampling; cancellation and rerun; findings, evidence levels, and action links; restoration records; one-click repair. |
| **Checkup: platform and CPU** | Platform capabilities; GPU inventory; NVIDIA interfaces; CPU Sets partitioning; EcoQoS; Windows version; 3D V-Cache driver; Windows Game Mode; CPU and background load; CPU topology; throttling events from the last seven days; top three background consumers; resident RGB software detection. |
| **Checkup: memory** | Capacity, usage, and remaining memory; page file; memory speed; module count and channel layout; memory compression; page combining. |
| **Checkup: display and graphics** | Primary and multiple-display refresh rates; NVIDIA throttle flags; ReBAR; HAGS; MPO; Game DVR. |
| **Checkup: power and system** | Current power plan; energy-saving mode; AC or battery status; core parking; input-idle demotion; Windows-version guidance for Ryzen branch-prediction improvements; foreground time-slice inspection and restoring records left by Pavise. |
| **Checkup: input chain** | Keyboard and mouse connection types, including Bluetooth; Filter Keys; accessibility hotkey interception; third-party ThreadDpcEnable changes. |
| **Checkup: storage and network** | DirectStorage and BypassIO; reasons passthrough is blocked; network links; default route; network throttling settings. |
| **Checkup: GPU interrupts and drivers** | GPU interrupt inspection; ISR/DPC placement and P99 sampling; interrupt placement; post-restart verification; rollback on regression; original GPU interrupt configuration restoration; separate GPU MSI repair and restoration; driver latency diagnosis; maximum duration, P99, and device clues. |
| **Checkup: repair and restoration** | Memory compression; network throttling; wired-network preference; Fault Tolerant Heap (FTH); separate repair and restore actions. |
| **General and maintenance** | Startup at sign-in; automatic hiding when a game begins; exit grace period (0, 2, 5, 8, 15, or 30 seconds); shader-cache cleanup; settings reset; restoration-record protection; automatic restoration on the next start after an abnormal exit. |
| **Window and appearance** | Adjust UI scale at the top of Appearance. Choose the language, light or dark theme, separate Smart and Competitive colors, and background intensity. Drag or minimize the window, or open, hide, or exit from the tray. |
| **5 interface animations** | Choose a static thumbnail for each mode in Appearance to apply it immediately, or restore the default. Choices include Original Smart, Original Esports, Original Extreme, Astral Whale, and Event Horizon. |
| **Logs and AI tuning** | In the diagnostic log, **Issues** shows warnings and errors. **Information** shows informational and success entries. Refresh or clear the log, copy selected entries, or choose a location and filename to export the complete raw log from either tab. Entries cover scheduling role identification, actual CPU placement, priority verification, and restoration. Log writing can be switched off. The AI tuning prompt summarizes this PC's hardware, features, and current settings. You can enter a tuning goal, preview the prompt, and copy it. |
| **Updates, about, and support** | Version information and release notes; website and source links; voluntary donations; in-app update checks; signature verification; download, verification, and installation progress; cancelling checks or downloads; rollback on failure; manual updates; GitHub and Quark alternatives; preserving personal data during upgrades; restore and uninstall. |

</details>

**Performance priority** and **Game thread boost** are two per-game switches in Library → Advanced tuning, on by default for every game; there is no global switch. Turn either off for a game that does not need it; the change applies next session.

- **Performance priority** requests the game’s selected CPU priority class, High by default or Realtime. Realtime can delay mouse and keyboard input. Both settings raise disk I/O and GPU scheduling priority and enable high-performance QoS. Pavise checks each result and restores its changes when the feature is turned off or the game ends, preserving later changes by other programs.
- **Game thread boost** samples frame presentations for about 1.6 seconds once the renderer has run for about 120 seconds and the game is in the foreground. It sets the identified frame-submitting thread to TIME_CRITICAL. Pavise reserves one Windows trace session at startup for this feature. Switching away discards a capture in progress. A retry starts after the game has been back in the foreground for 5 seconds. After at most 5 unsuccessful captures per phase, a fallback raises the busiest thread two levels. Pavise rechecks the presenting thread 30 seconds after the boost and then every 120 seconds. When the first recheck confirms the same presenter, it runs one fuller capture of about 1.6 seconds per session, including thread scheduling events, and raises the main thread that most often wakes the presenter by one level; if the capture exceeds its budget or finds no stable main thread, it is not retried in that session. Boosted threads are checked every 5 seconds: if the game changes their priority, Pavise releases its settings and stops repeat boosting for that process; if a boosted thread exits, for example when the engine recreates its render thread on a map change, Pavise releases and identifies again. Other apps such as voice, streaming, or recording may slow down when the CPU is saturated.

**Render thread affinity** in Library → Advanced tuning is a per-game switch, off by default, with a warning that results vary by game and hardware. It only decides which cores threads run on and never changes thread or process priority. The dialog offers two modes. Enabling affinity uses the saved mode. If there is no supported saved mode, it defaults to Auto dual core.

| Mode | What it does |
| --- | --- |
| **Auto dual core** | Pins the identified render thread to the two most suitable physical cores (four logical CPUs with SMT), with optional whole-core avoidance. Nothing is pinned with fewer than three usable physical cores. It does not depend on load, so it also pins in GPU-bound games. |
| **Manual** | Choose one to four logical CPUs in the core grid; the render thread runs only on them, with optional whole-core avoidance. Choose again after changing the processor or the game's CPU range. |

Auto dual core and Manual identify the render thread by lightly sampling frame presentation events. Auto dual core prioritizes performance cores on hybrid CPUs, then cores preferred by Windows (the 3D V-Cache CCD on X3D CPUs). Among otherwise equal cores, it avoids CPU 0 and picks the lowest-numbered cores, two in total. Whole-core avoidance only constrains covered game threads and leaves at least two physical cores for them; system tasks can still use those cores, so it is not system-wide exclusivity. New game threads are checked every 3 seconds, with a rescan 2 seconds later (at most twice in a row) when coverage is incomplete.

Strategies that only adjusted priority (Game priority, Render priority, Dependency coordination) are now handled by the two per-game switches and their saved rules run as off. Rules saved under either name, Automatic or Multicore coordination, are treated as off. Dedicated rendering runs as Auto dual core, and Enhanced dedicated rendering also enables whole-core avoidance. Changes apply next session; turning it off revokes write eligibility at once and restores owned changes. Real frame-time gains must be judged by comparing 1% lows in a fixed scene, not inferred from setting readback.

Auto dual core and Manual capture for about 1.6 seconds at a time. If the first capture at game startup sees frames from one source but too few presentations to identify the render thread, Pavise retries once after 5 seconds. If that retry or another identification attempt fails, it retries every 30 seconds. Captures run only while the game is in the foreground, and a capture interrupted by switching away does not count as a failure. When system capture slots are taken, Pavise waits for a free slot. Leaving the match or disabling affinity cancels pending retries. When a critical role exits, Pavise restores the original plan, including any avoidance limits on other threads, and then identifies the replacement role.

## Background governance

Turn **Background governance** on or off in Strategy settings. Smart and Competitive determine when and how broadly it applies. Ordinary background governance protects games, manually allowlisted applications, and essential dependencies.

| Mode | Behavior |
| --- | --- |
| **Smart** | Adjusts governance scope according to load while the game is in the foreground, expands it under sustained high load, and contracts it as load falls. Switching away releases background governance while retaining the session's power plan and affinity. |
| **Competitive** | Keeps wider governance active throughout the session. Bringing an eligible application to the foreground does not exempt it. Switching away retains background governance, the power plan, affinity and thread scheduling. Any active Windows Update pause, automatic maintenance block and background download pause also continue. |

Ordinary governance verifies and reapplies EcoQoS, I/O priority 0 and memory page priority 1 per process, with no CPU or disk rate caps. It sets Idle CPU priority and suppresses timer resolution requests on the first pass per process each game. If an app later moves its CPU priority back to below normal, normal or above normal while still using more than 5% of a core, Idle is applied again; high or realtime is treated as intentional and kept. Later timer-setting changes are kept. Processes started by services or scheduled tasks, such as updaters, are governed as soon as they appear instead of waiting out the 2-second grace for new processes. Returning in Smart reapplies only the settings restored when switching away.

**Focused suppression** in Process rules starts empty and applies when background governance is on. It matches selected programs by process name and executable path, including new instances after restart. Grouped processes share a Job with a hard cap of 0.01% of total system CPU time and locked Idle priority. Pavise requests a 10 MiB/s disk cap per Job. Processes that cannot join get the same limits individually, and the entry shows Per-process limits. The same cap applies on PCs with one or two logical cores. These limits also apply if you manually add a game or one of its descendants. The whitelist, platform-client protection, and other independent protections still apply. They prevent a protected program from being added and mark an existing entry inactive if it later qualifies for protection. Removing an entry, turning governance off, leaving the game or switching away in Smart clears the Job limits. Music players and similar apps may stutter after being added.

Background governance leaves system services and system components in the Windows folder alone: session 0 processes that host services such as diagnostics and search indexing are not governed, and the full scope only adds apps with visible windows, never the Windows folder.

Advanced tuning in the Library offers a per-game ACE suppression switch, off by default. During matches it applies only to eligible ACE services and their verified clients installed in the standard location under Program Files\AntiCheatExpert. It uses the lowest CPU and I/O priorities, memory priority 1, efficiency mode, and ignores timer resolution requests. A separate Job for each process locks Idle priority and the last available logical processor, with per-process settings as fallback when Job assignment fails. The feature runs without CPU or disk caps and keeps processes running. Settings are restored when the match ends, the game exits or the switch is turned off, and at the next start after an abnormal exit. EasyAntiCheat, BattlEye, Vanguard, game-bundled components and components with unreadable paths receive protection only. Anti-cheat software stays outside ordinary background governance. The WeGame main process follows ordinary background governance even when it launches League of Legends.

Clear core reclaims a normal game thread's record only after verifying its exit and the updated restoration ledger. New threads can use the released capacity without refilling failure budgets. Live threads, unknown identities, and records with pending restoration are retained. Capacity limits and scan intervals can still leave coverage gaps.

Game CPU selections and isolation remain drafts until Save is clicked. Their separate enable switch is in Advanced tuning. Leaving the editing page or switching games does not save the draft. Refreshes, theme changes, and scaling preserve it; a failed save keeps it, and Reload saved loads the stored configuration. Selecting all logical CPUs without isolation adds no extra game CPU-range constraint, avoiding the corresponding Job, guardian, and periodic audit. Existing game ranges and pending restoration obligations remain respected, including checks for render placement and clear core.

Render placement and whole-core avoidance stay within the game's allowed CPU range and avoid physical cores reserved by other features. With game core range disabled, Pavise adds no selection limit but still respects the game's existing process range. Ordinary strategy saves and CPU-range changes apply in the next session; explicit enable follows the discovery-phase rules above. Disabling immediately stops correction and restores owned changes. Pinning a thread is not whole-core exclusivity; system interrupts and protected processes remain under Windows control.

## Power

Smart and Competitive share power parameters. With managed power, laptops retain the previous policy and desktops use CPU-matched presets. If a high-performance template is missing, the original plan can be checked and copied as a candidate. Supported handhelds leave power management to Windows and vendor software.

While a game session owns a power plan, the guard keeps verifying the active plan and managed parameters and writes back external changes. Repeated external edits do not change the user's choice to No switching. Checks and writes are serial; repeated conflicts slow the response interval to at most 15 seconds, with rate-limited logs. Initial acquisition, plan creation, write failures, monitor-registration failures, and restoration retain finite retry budgets. Restoration preserves later external changes. Reselect the power plan if an older version changed it to No switching.

## 3.3.2.1 release notes

When Windows grants only High instead of Realtime priority, Pavise now shows High as the effective level and stops retrying. Games set to Realtime no longer get thread boosting on top, so input, audio and system threads are not starved.

Thread boosting now starts after the game has run for 120 seconds, skipping the loading phase. Pavise no longer re-identifies the render thread periodically during a match; if a boosted thread exits, for example on a map change, it is still re-identified immediately.

Fixed the laboratory processor idle strategy and power plan recovery repeatedly switching the power scheme during a match when the Pavise power plan is off, which added system overhead.

Pavise uses less CPU itself: fewer repeated background process scans and idle process priority queries, and dialogs such as release notes stop repainting after you switch to the game.

In the Whitelist, the voice, streaming, overlay and accelerator built-in exemptions can now be turned off and restored individually; turned-off groups follow normal background rules. System, anti-cheat and security protection stay locked. The whitelist list has a new row layout, and manually added rules show the program icon.

Laptop vendor performance mode now supports Clevo-based laptops: the OEM InsydeDCHU driver is loaded only after you turn the feature on, switches the performance mode during matches and restores the original mode afterwards.

Fixed several recovery issues: the original setting is restored exactly after turning off CFG, uninstalling also clears leftover NVIDIA driver settings, removing power plans no longer always fails in handheld mode, and energy readings use the correct channel.

Fixed memory cleanup treating a background program with the same name as a game, but outside the game folder, as a running game and cleaning only Pavise's own memory; games are now matched by full path, the same as on the main screen. Fixed the "automatic update failed" notice appearing at every startup, even after a manual update, when an automatic update had stopped before replacing the program.

## 3.3.2.0 release notes

In Library, open Advanced tuning to choose High or Realtime CPU priority for each game. High is the default. Pavise checks the actual priority next session and shows whether it took effect, is awaiting verification, or was denied.

Integrated GPU frame generation now offers 2x and 3x. Choose the multiplier for each game in Advanced tuning.

Pavise now identifies threads sooner for render affinity and thread priority, using frame presentation events by default. If the first sample contains too few frames at startup, Pavise can retry after 5 seconds. Manual mode then uses the selected cores. Automatic dual-core mode with whole-core avoidance off measures the thread's CPU use for 10 seconds before deciding whether to pin it. Pavise periodically checks for a change of presenting thread.

Settings adds a Credits tab listing the author, code contributors and supporters. The list updates from the website.

Settings adds Turn off update checks. When on, Pavise stops checking for new versions and shows no update prompts. You can still check and update manually on the About page.

The Maintenance tab is merged into General.

Render thread pinning and ordinary thread core clearing are now handled separately, fixing pinning that stopped working in long matches.

Core clearing now records and restores threads in batches with fewer disk writes, and new threads are picked up every 3 seconds.

Focused suppression now uses a hard CPU cap of 0.01% of total system CPU time on every PC.

The ReBAR size limit is written as the driver's 64-bit value, older 32-bit values are still read, and 1 GB or 1.5 GB can be selected.

Virtualization items in System enhancements show the actual system state and say when a policy or UEFI blocks them. When applying fails, you can switch the item off or click the status text to retry.

If the Library fails to save, Pavise restores it and exits instead of clearing data. If the file cannot be read, Pavise asks first and, once you agree, backs up the old library before creating a new one.

League of Legends background threads now start only when needed.

Overview GPU usage read failures and unsuccessful thread identification are now logged as normal entries instead of warnings.

Fixed timer resolution not being raised on Windows versions that cannot query the power throttling exemption.

## 3.3.1.7 release notes

> **Pavise is free and open source, is available only for Windows, and you can keep using whichever version you like. The only official website is https://pavise.club/. Fake sites such as pavise.com.cn are distributing pirated copies bundled with malware. Do not download from them, and beware of the Silver Fox trojan. If CPU usage stays at 100% while Pavise is running, run a full antivirus scan immediately.**

- Background governance now has a single switch. Ordinary background processes have no CPU or disk rate caps. Focused suppression works while background governance is enabled.
- Auto dual core and manual render affinity identify the render thread with full capture again. When system capture slots are taken, the feature reports it and retries once a slot frees up.
- Render thread affinity replaces Single render core with Auto dual core, which pins the render thread to the two most suitable physical cores. Saved settings carry over.
- Render threads in Vulkan and OpenGL games can now be identified.
- Switching away from the game during sampling discards that sample and samples again after you return.
- Render thread affinity retries identification every 30 seconds until it succeeds, and switching away no longer uses up thread boost identification attempts.
- Game thread boost uses lightweight frame-presentation sampling. After an interruption it retries once the game has been back in the foreground for 5 seconds.
- ACE suppression again places ACE on two physical cores.
- Core Scheduling marks the logical processors used by ACE and the render thread with gray ACE and green REN labels.
- Advanced tuning in the Library shows the failure reason on the affected row.
- System enhancements now opens an Adjust dialog with 11 individual switches and no risk confirmation.
- System enhancements that failed to apply in an earlier version show Click to retry and apply again with one click.
- The League of Legends card's dedicated option is now Suppress family processes, next to Headless match.
- DLL loading paths are hardened.
- Fixed Control Flow Guard reporting a failure when another program has a per-program Windows Security setting.
- Fixed the Exclusive cores thread note being labeled as a failure.
- Fixed several recovery stability issues when a game session ends or Pavise exits.
- Fixed several restore issues in the rescue script.
- Cleaned up the log and reduced repeated or meaningless warnings and errors.

## 3.3.1.6 release notes

- Please be civil when reporting issues. Pavise is free and open source, and I don't owe anyone anything.
- After updating, background governance resets to Normal.
- Removed the Insane level; background governance keeps Normal and Aggressive.
- Normal uses per-process settings without CPU or disk caps.
- Both levels keep checking efficiency mode, I/O priority 0 and memory priority 1.
- Ordinary background CPU priority and timer request suppression are set on the first pass each game. Returning in Smart reapplies only settings restored when switching away.
- Ordinary background apps keep Windows dynamic priority boosts and their existing CPU placement.
- Aggressive caps each ordinary background process at three logical cores and 10 MiB/s of disk. PCs with up to four logical cores get only the disk cap.
- The whitelist page adds focused suppression. On Aggressive, each group shares one logical core and 10 MiB/s and is locked at Idle. Processes that cannot join the group get separate limits. PCs with up to two logical cores get only the disk cap and Idle lock.
- Game child processes stay protected after their parent exits.
- Peripheral drivers are matched by process and program keywords instead of HID device connections.
- Peripheral protection adds keywords for Incott, GearLink, ATK Hub, Attack Shark, G-Wolves, Endgame Gear, INZONE, 3Dconnexion and others.
- Narrowed peripheral and accelerator keywords so fewer ordinary apps are exempted by mistake.
- Add process on the whitelist page lists windowless background processes, with governed ones first.
- Added GPU spoofing to Environment to display discrete GPU names as entry-level, high-end, or flagship models.
- Added a per-game NVIDIA low latency option in Advanced tuning. It is off by default.
- Advanced tuning in the Library uses a two-column layout.
- Anti-cheat suppression applies only to ACE and now uses Jobs to lock priority and CPU affinity.
- System enhancement now includes multimedia scheduling, which needs a PC restart.
- Confirmations with a countdown can be canceled at any time.
- Fixed the process start fast path that never triggered.
- Removed Automatic mode from render thread affinity. Single render core and Manual remain.
- Single render core now uses lightweight sampling so it can identify the render thread even when system trace sessions are scarce.
- Game thread boost reserves a system trace session to reduce identification failures when sessions are scarce.
- Reduced wasted sampling during matches, after switching out and in the interface.
- Fixed an inaccurate count of processes using the League of Legends add-on layer.
- Recovery records are retried when the file is in use.
- Post-game records include the ReBAR restore result.

## 3.3.1.5 release notes

- Please be civil when reporting issues. Pavise is free and open source, and I don't owe anyone anything.
- After updating, background governance is reset to Normal.
- Insane is hidden by default; turn on Insane background governance in Settings to use it. Its warning stays up for 10 seconds.
- No governance level moves background apps to other cores.
- Normal allows Windows priority boosts for background apps.
- Aggressive: 0.5 of a core and 10 MiB/s of disk per background app.
- Insane: 0.01% of the CPU and 1 MiB/s of disk per background app.
- With Suppress family processes on, the whitelist and Steam platform protection still exempt their programs.
- Accelerator protection now covers Steam++.
- Added a per-game Disable CFG option in Advanced tuning. It is off by default.
- Peripheral drivers are now identified natively, fixing keyboard and mouse drivers being limited on Aggressive.
- Background sweeps during matches now use less CPU and memory.

## 3.3.1.3 release notes

- Added an optional per-game setting for ACE, EasyAntiCheat and BattlEye suppression. It is off by default.
- Background limits now exclude system services and components in the Windows folder. Removed the service whitelist.
- Background limits now spare the 64-bit Steam overlay, Edge Game Assist, the NetEase UU launcher and Oopz.
- Peripheral protection now covers Flydigi and other brands and can identify drivers by device connection or custom keywords.
- Aggressive mode keeps the preferred core available for games and favors its CCD on dual-CCD processors.
- Background limits restore previously lowered GPU priorities and retain CPU caps and Idle priority if disk limits fail.
- Fixed helper processes in apps such as WeChat staying at low priority after a match.
- Pavise now restores settings on the next launch after a crash, without a separate guard process.
- Global timer resolution is now selected by testing the available settings on the PC, including on Windows 10.
- Removed one-click setup, cache warm-up and several graphics and system tuning options. Their existing settings are preserved.
- Old timer-tick and NTFS tweaks are restored automatically. Checkup can restore foreground scheduling changes made by Pavise.
- Match tracing and CPU core-type detection are now built into Pavise.exe.
- Renamed Tuning to Environment in the main navigation.
- Environment now groups system enhancements under one switch and includes standby memory cleanup and its settings.
- UI scale moved to the top of Appearance. Removed 12 animations and replaced live previews with thumbnails.

## 3.3.1.2 release notes

- New per-game switches in advanced tuning: Performance priority and Game thread boost, on by default.
- Render thread scheduling is now Render thread affinity: core placement only, with Automatic, Single render core and Manual modes.
- The separate anti-cheat engine is gone; ACE is governed as ordinary background and other anti-cheat software is only protected.
- Microsoft background services and the WeGame main process join ordinary background governance.
- The whitelist adds built-in voice chat apps and a service whitelist.
- The AI tuning prompt is back, and Multimedia scheduling is a separate switch again.
- Changes left by 1.x/2.x builds and by the old anti-cheat and Microsoft background governance are no longer restored.
- Fixed a case where exiting a game reported restoration as incomplete and the next game ignored the manual core range.
- Critical-thread measurement pre-filters events in a built-in native component and uses less CPU.
- Critical-thread identification and Game thread boost start after the game has run for two minutes; games unsuitable for reserved cores are not measured again for 7 days or until they update.
- Fixed the ACE main process (SGuard64) not being moved to background cores.
- Per-game family governance now keeps only the game itself; its launch chain, such as the launcher, is governed as ordinary background.
- Games already confirmed are taken over as soon as they start, without waiting for the loading screen.
- The core shows a "Motion paused" hint while its animation is paused during a match.
- Fixed the render thread affinity dialog flickering when clicking cores in Manual mode.
- Fixed the Automatic mode recommended badge not showing in the English UI at high scaling.
- Lower runtime overhead and better UI scaling.

## 3.3.1.1 release notes

- Fixed anti-cheat per-thread checks raising Pavise's own CPU use during matches: thread enumeration for checks and thread admission now uses a single system query, falls back to the previous method when the query is unavailable, and keeps the same decisions.
- A Microsoft background target that exits on its own after a scan is no longer logged as a failure or warning and uses no retry attempt; read failures keep their bounded retries.
- Clarified logs: thread-placement refusals no longer read "Unknown reason"; newly admitted anti-cheat threads are no longer logged as drift; an unused game CPU range states that it is off; sessions without any boost no longer read "Game priorities in effect".
- Identical renderer-probe results are no longer repeated line by line and are logged at once when they change; present-probe event loss now logs diagnostic readings in the warning, and the sample is still treated as invalid.
- The main navigation item Performance is renamed Tuning.
- Limit maintenance triggers during matches now runs automatically with background governance and stays off when governance is off; Multimedia scheduling runs automatically while protection is on. Neither has its own switch any more; how they apply and restore is unchanged.
- The Anti-cheat page has been removed from the bottom navigation. Anti-cheat suppression is now enabled per game, with its strength, in Library advanced tuning, supports only games with ACE anti-cheat, and applies only during that game's matches, restoring on exit. EasyAntiCheat and BattlEye are now protected and never suppressed. The anti-cheat protection scope and the process access restriction history moved to the Whitelist page. A previously enabled global ACE setting remains the default for games without their own setting.
- Microsoft background governance is now a one-time operation: limits are applied and read back once at match start, are no longer re-verified every cycle, and no longer start a separate guardian process per target (previously 5 to 7 per match at about 25 MB each, staying resident after the match). Pavise itself restores them after the match. If Pavise exits abnormally, the limits remain until the affected service or the PC restarts, and the next start logs a notice.
- Desktop compositor scheduling has been removed. Measurements showed it raised the compositor threads to real-time priority most of the time but dropped them below game threads for part of every period, which can delay composition under full CPU load; no benefit was established. The old switch is cleared automatically, and the request only lived as long as the Pavise process, so nothing is left in the system.

## 3.3.1.0 full release notes

These notes cover the complete update from the published 3.3.0.8 release to 3.3.1.0.

I never expected so many players to take an interest in Pavise and use it. Pavise is a game runtime resource orchestrator. Its core job is to coordinate resource use between games and background tasks during play; it isn't a traditional one-click optimizer. I started this project because I didn't want players who had already paid for their hardware to have to buy performance optimization software just to make better use of their own PCs. Those who can contribute code or share their experience can help improve it, and everyone else can use those contributions for free. Thank you for using Pavise, sharing it and sending feedback. I'll keep maintaining Pavise, keep it open source and free, and work on compatibility, stability and the gaming experience.

### New game-thread scheduling

- Introduced a complete per-game render-thread scheduling system with six strategies: Game priority, Render priority, Dedicated rendering, Multicore coordination, Dependency coordination, and Enhanced dedicated rendering. It is off by default for each game, with a notice that performance may drop or stutter and results need your own comparison. Game priority is the default without a saved valid strategy; existing selections are kept.
- Game priority raises game-process CPU priority and pins and prioritizes the identified render thread. Whole-process boosting is specific to this strategy and independent of the GPU/disk resource switch; an existing Realtime process class is preserved.
- Clear core can be enabled separately for the five strategies other than Dependency coordination, moving covered game threads away from critical physical cores. Placement respects the game's valid CPU range; incomplete coverage is not reported as exclusivity.
- Multicore coordination uses total thread load, observed capacity by core type, and task relationships to place critical roles and workers. Eligible threads in High-priority processes can be boosted, with each setting verified separately.
- Acquired thread settings are continually verified and corrected. Temporary read failures back off, while unknown identity or ranges pause writes. Critical-role exits restore the old plan before bounded re-evaluation using the remaining budget. Without reserved main/secondary cores, one ordinary boosted member exiting leaves the others active.

### Per-game settings and CPU ranges

- Game CPU ranges now require Save after selecting cores and isolation, with an option to restore the saved selection. Deep tuning retains a separate enable switch. Selecting all CPUs without isolation avoids extra constraints and audits while retaining existing ranges and restoration ownership.
- GPU and disk I/O resource priority move into the render-scheduling dialog and are saved with the strategy for the next session. Saving does not change the enable switch; disabling immediately restores owned changes. Game memory-page priority and high-performance GPU preselection are removed; existing Windows GPU preferences remain editable in system Graphics settings.
- Deep tuning is reorganized into Scheduling and priority / Other, with inline CPU-range, isolation, and strategy summaries. Help buttons are no longer covered by the row-wide toggle.
- Author and Extreme presets no longer change scheduling, core selection, or resource priority in game cards. Bulk presets and per-game choices are maintained separately.

### Background governance and anti-cheat

- Added built-in governance for verified Microsoft diagnostic services, search indexing, Widgets, and their WebView2 processes. Normal gives each built-in target a 0.01% Job CPU quota and at most two background physical cores. Aggressive uses the same quota, at most one core, and lower CPU/I/O priority. Manual allowlists and family protection remain effective.
- Simplified ordinary background CPU-range handling to reduce per-process guardian overhead. Background placement avoids verified critical game cores; when spare cores run out, owned affinity limits are released while resource governance remains. Suppression counts and restoration status are corrected.
- Protected verified AMD Noise Suppression components and restored earlier background restrictions from their records.
- Updated ACE suppression and ongoing correction of acquired settings for ACE, EAC, and BattlEye. Failures back off and logs are rate-limited; initial acquisition, new threads, and restoration retain bounded budgets.
- Fixed SGuard64 placement when Job assignment is refused by using direct affinity with recorded restoration ownership. Anti-cheat placement prefers cores outside the game range, including parked cores when needed; render placement leaves nonconflicting anti-cheat ranges unchanged.

### Game detection and capture

- Automatic session entry now requires stable rendering evidence. Adding a game to the library or bringing its window forward no longer starts a session by itself; per-game forced triggering remains available.
- Improved launcher-to-game handover so confirmed games are not replaced by launchers. Better browser, chat, and creative-app recognition reduces false library entries; entry source is diagnostic only.
- Fixed 0% GPU readings in some DX12 games by including Graphics/Compute rendering load in game detection.
- Improved channel coordination and event handling between render detection and thread-relationship capture. Original capture errors and unfinished-cleanup recovery records are retained.
- Bounded repeated League of Legends client credential lookups while preserving established sessions and restoration records when further lookup is unavailable.

### Session power and original-value restoration

- Added a session power-plan guard that continually verifies the active plan and managed parameters and corrects external changes. Persistent conflicts slow responses to at most a 15-second interval instead of switching the preference to No switching. Reselect a plan if an older version changed that preference.
- Improved independent recovery guardian startup under Job constraints and on Modern Standby devices by verifying WMI origin and cross-session identity without requiring the desktop shell in the same Job. Startup-failure retries remain bounded.
- Fixed game and background GPU priority restoration. Readback failures keep recovery records, and later external writes are preserved during restoration.
- Supported original NTFS QWORD values, preserving their type, full value, and later external changes during restoration.
- Fixed service-restoration waits, transitional start/stop states, and failure-budget handling. Unfinished restoration retains its records and ownership, and unverified states are not reported as successful.

### Interface and feature changes

- Combined performance and background settings, grouped controls by whether a PC restart is required, and simplified descriptions and status messages.
- Removed AI tuning suggestions and prompt generation. Removed the Steam/WeGame platform filter from the game library while retaining game search and platform scanning.
- Reworked several interface animations and added Original Extreme, bringing the selection to 17 while preserving saved choices.
- Updated the anti-cheat page with monochrome brand marks for ACE, Easy Anti-Cheat, and BattlEye.

### Logging and runtime overhead

- Consolidated repeated thread diagnostics while retaining state changes, field evidence, and restoration results. Fixed truncated paths/CPU ranges, false pending-timer failures, and successful corrections logged as warnings. Added failure stages and error codes for thread restoration, anti-cheat, NVIDIA, and independent recovery guardians.
- The scheduling dialog now shows and logs pre-placement queueing, CPU use, and migration readings from the latest session. These are for comparison only and remain until the app exits.
- Stopped continuous main-window redraws while unfocused in the background. Failed overview GPU queries retain backoff across pages, and confirmed launchers reduce repeated probes to 30, 60, and 120-second intervals.
- Reduced thread and background-range query access and verified process, thread, and GPU permissions separately. Service enumeration is skipped without anti-cheat targets. Unowned handles are released promptly, while acquired objects retain handles and ownership until restoration completes.

## Software architecture

The main application handles configuration, game detection, and session coordination. CPU, background, power, and system modules act when their conditions are met. After an abnormal exit, applied changes are restored from the restoration records on the next start. Configuration, restoration records, and logs are stored locally and separately.

## Game optimization execution flow

Detect the game → establish a session and configuration snapshot → apply eligible actions → verify and log → restore after play. Each feature follows its own switch and capability requirements.

Initial discovery, acquisition, write failures, and restoration retries have execution limits. Acquired fields and the in-game power-plan guard follow their ongoing verification rules; uncertain identity or legal ranges pause the affected writes. Once a recovery budget is exhausted, active attempts stop while restoration records and held resources are retained. Logs report the actual restoration state.

## Feedback and support

The chat groups are currently full. You can also find me on Douyin by searching for ID **44601770838** to report problems or share your experience.

Include **the Pavise version, Windows version, CPU and GPU, game name, relevant settings, and reproduction steps** in a report. To include the events surrounding a warning or error, export the complete diagnostic log from **Settings → General → Diagnostic log**.

For frame drops, stutter, or latency, compare the same scene with and without Pavise, and mention recent Windows, game, or driver updates.

[Report an issue](https://github.com/dulaiduwang003/Pavise-Game/issues) · [User guide](https://pavise.club/en/docs/v3/) · [Changelog](https://pavise.club/en/changelog/)

Created and maintained by **[bdth](https://github.com/dulaiduwang003)**. Pavise remains free, and donations are entirely voluntary. Bug reports and constructive discussion are welcome.

Brazilian Portuguese localization was contributed by **Psyducks2**. [GitHub profile](https://github.com/Psyducks2) · [PR #35](https://github.com/dulaiduwang003/Pavise-Game/pull/35)

[Support development](https://pavise.club/en/support/) · [Author's profile](https://github.com/dulaiduwang003)

<p align="center">
  <img src="docs/wechat.png" width="220" alt="Optional WeChat donation QR code">
  <img src="docs/alipay.png" width="220" alt="Optional Alipay donation QR code">
</p>

Licensed under [GNU GPL v3 only](LICENSE) (`GPL-3.0-only`). See [NOTICE](NOTICE) for distribution and copyright information.
