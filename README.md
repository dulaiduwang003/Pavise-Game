<div align="center">

<a href="https://pavise.club/en/">
  <img src="docs/icon.png" width="88" height="88" alt="Pavise logo">
</a>

# PAVISE

**English** · [简体中文](README.zh-CN.md) · [繁體中文](README.zh-TW.md) · [Guia em português](README.pt-BR.md)

### Keep resources for your game.

**A free, open-source runtime resource orchestrator for Windows games.**<br>
Intelligent background suppression during play helps your existing hardware devote more of its performance to the current game.

**Intelligent background suppression · Per-game configuration · Diagnostic logs**

[![License: GPL-3.0-only](https://img.shields.io/badge/license-GPL--3.0-d6b451?style=flat-square&labelColor=171a21)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/dulaiduwang003/Pavise-Game?style=flat-square&labelColor=171a21&color=d6b451)](https://github.com/dulaiduwang003/Pavise-Game/releases/latest)
[![GitHub downloads](https://img.shields.io/github/downloads/dulaiduwang003/Pavise-Game/total?style=flat-square&labelColor=171a21&color=d6b451)](https://github.com/dulaiduwang003/Pavise-Game/releases)
[![GitHub stars](https://img.shields.io/github/stars/dulaiduwang003/Pavise-Game?style=flat-square&labelColor=171a21&color=d6b451)](https://github.com/dulaiduwang003/Pavise-Game)

**[Website](https://pavise.club/en/) · [Download and updates](https://github.com/dulaiduwang003/Pavise-Game/releases/latest) · [User guide](https://pavise.club/en/docs/v3/) · [Report an issue](https://github.com/dulaiduwang003/Pavise-Game/issues)**

**QQ group 6** · `1103525768` · [All QQ groups](https://pavise.club/en/about/)

</div>

> This repository provides **Pavise source code, build instructions, and runnable regression tests**. Downloads and the release notes for each version are on the [releases page](https://github.com/dulaiduwang003/Pavise-Game/releases/latest).

<p align="center">
  <img src="docs/screenshots/overview-en.png" width="900" alt="Pavise overview">
</p>

## What is Pavise?

Pavise is a free, open-source **runtime resource orchestrator for Windows games**. Built around intelligent background suppression during play, it coordinates CPU placement, critical threads, performance priorities, and power policies for the current game.

Our goal is to make **professional Windows gaming resource management freely available to every player, for a smoother and more consistent gaming experience.** Players should not need expensive optimization software to make good use of their own hardware. That is why Pavise remains free and open source: its implementation can be read, its behavior can be checked, and its tools are available to everyone.

## At its core: intelligent background suppression

**Pavise reduces competition from background activity during play, leaving more of your hardware's existing performance available to the game.** Browsers, launchers, updaters, and other background applications share CPU, disk, and GPU resources with your game. Pavise manages eligible background workloads according to the selected mode and current load.

Once the guard is enabled and a game is detected, Pavise can, according to your settings:

- **Make eligible background work yield** by setting CPU priority to Idle and suppressing timer requests on the first pass. Keep efficiency mode, disk I/O priority 0 and memory-page priority 1 in effect.
- **Adjust to the situation:** Both modes apply the full scope while the game is in the foreground, including apps with windows; Smart mode releases governance when you switch away, while Competitive mode keeps it.
- **Protect applications you need:** ordinary background governance protects the game, essential dependencies, and allowlisted applications. Add voice chat, streaming tools, and other applications that need their resources to the whitelist.
- **Restore owned changes after play.** The diagnostic log records suppression and restoration results.

CPU scheduling, thread coordination, power, and graphics settings can work alongside background suppression. Choose each module according to your PC and the needs of each game.

## Features

The following lists all Pavise features and sub-capabilities. Availability depends on Windows, hardware, drivers, and the game. See the [user guide](https://pavise.club/en/docs/v3/) for instructions.

| Group | Features |
| --- | --- |
| **Guard and overview** | Guard switch, Smart and Competitive modes, game and guard status, hardware and utilization monitoring, live CPU, GPU, and memory readings, and a session counter for suppressed processes. |
| **Intelligent background suppression (core)** | Background governance switch, dynamic scope expansion under load, focused suppression, background CPU, disk I/O and memory-page priority reduction, efficiency mode (EcoQoS), timer request suppression, Delivery Optimization download yielding, automatic maintenance limits during play, game and essential dependency protection, and restoration after play. |
| **Game library and detection** | Game executable detection; adding an EXE or a running game; selecting minimized or tray games; Steam and WeGame scanning; automatic library additions; ignore list and undo; search; renaming games; replacing or restoring covers; removing games. |
| **Per-game tuning** | Per-game configuration; forced optimization trigger; disabling fullscreen optimizations; NVIDIA ReBAR; advanced tuning grouped into CPU and Other with saved values shown inline; game core range and isolation; a separate render-thread affinity switch with Manual CPU selection and optional whole-core avoidance (Auto dual core was removed); per-game opt-out of Performance priority and Game thread boost. |
| **Suppress family processes (LoL)** | Add League of Legends.exe to the library and enter a match so Pavise can observe rendering. Once enabled, eligible related apps and launchers follow ordinary background rules during matches and are restored afterward. Game, whitelist, and platform protection still apply. |
| **CPU placement and isolation** | All-core, P-core, E-core, CCD, and cache-domain selection; manual logical processor selection; keeping one thread per core or including SMT siblings; whole-core background avoidance; draft CPU selections with Save and Reload saved; CPU-range restoration. |
| **Performance priority, thread boost, and render thread affinity** | Advanced tuning offers two per-game switches that are on by default. Performance priority raises the game's process, disk and GPU priorities and locks high-performance QoS. Game thread boost raises the priority of the presentation and main logic threads. During sustained foreground load, Pavise checks for the main logic thread earlier. It can also raise up to two workers from Normal to Above Normal without changing their affinity. Each worker must repeatedly keep both the main logic and presentation threads waiting for CPU time in both halves of the sample. Nothing is boosted if these threads cannot be identified or the game blocks priority changes. Manual mode pins the render thread to the selected CPUs. Auto dual core was removed because hard-pinning the render thread to two cores measurably added stutter and lowered 0.1% lows; without a manual selection, Windows schedules the thread. Changes apply next session and owned changes are restored when it is turned off, the game ends, or the app exits. Game memory priority adjustment and its legacy recovery path have been removed. |
| **In-game power** | No-switch, managed, or existing power plans; managed power and dynamic parameters; separate AC and DC settings; CPU-topology matching; core parking, EPP, and boost coordination; plan and parameter verification; an in-game power-plan guard; original-plan restoration; laptop vendor performance modes; Lenovo SmartFan, ASUS G-Helper, and Clevo InsydeDCHU integration; original vendor-mode restoration; handheld compatibility; keeping the system awake during play. |
| **Timers** | Global timer resolution; constant timer tick (a switch in Environment that writes three boot settings, needs a restart, and is undone by turning it off); high-resolution timer requests during play; timer readback and post-restart verification; timer-state restoration. |
| **Memory and caches** | Turn Standby memory cleanup on or off in Environment. Open Parameters to choose Default, Conservative, Aggressive, or Custom and adjust the standby-list size threshold, available-memory threshold, and polling interval. Other features include manual deep cleanup, reclaiming Pavise's own memory during play, and a display of changes in available physical memory. |
| **Graphics and presentation** | Per-game NVIDIA maximum performance (off by default; written to that game's driver profile, takes effect at the next launch, and stays after each match and after quitting Pavise; it is restored only when you turn it off, remove the game from the library, uninstall Pavise, or reset settings); NVIDIA OpenGL driver threaded optimization (built in and always on: once Pavise sees a game using NVIDIA OpenGL, it sets Threaded optimization to On in that game's driver profile when the match ends, effective from the next launch; it is restored only when you remove the game from the library, uninstall Pavise, or reset settings. On an i9-13900K, Xonotic under 20% background load went from about 690 fps to a steady 745 fps); NVIDIA shader-cache size; disabling background game recording. |
| **GPU overclocking** | The Overclock page is hidden by default; turn on Show Overclock page in Settings → Advanced. For NVIDIA and AMD discrete GPUs: core and memory clocks, core voltage, power limit, temperature limit, clock locking, and fan control (auto, fixed speed, or curve); NVIDIA GPUs also get a voltage-frequency curve editor and undervolting. Five named profiles switch in one click, the overclock can be applied when Pavise starts, and the page shows live clock, temperature, and power graphs. If other software changes the settings, Pavise sets them back. After a driver reset or an abnormal exit, Pavise restores defaults and pauses overclocking until you confirm the GPU is stable; quitting Pavise restores defaults. |
| **System performance** | System enhancements opens an Adjust dialog with 11 individual switches: VBS, memory integrity, hypervisor launch, basic and extended CPU software mitigations, keeping audio awake on AC power, and five multimedia scheduling items. Extended mitigations are available only on supported processors. Upgrading preserves existing choices. Enabling it reduces protection and can affect Hyper-V and WSL2. Restart Windows after applying or restoring these settings. Windows Update services can be paused separately when a match begins and are restored when the session ends. |
| **One-click setup** | In Environment, choose the Recommended or Extreme preset, review each setting and its trade-offs, then apply them together; the last setup can be undone. Both turn on background governance, performance priority, game thread boost, managed in-game power, windowed game optimizations, pausing Windows Update at match start, and every system enhancement, and turn off Game DVR background recording. Recommended uses Smart mode, the power plan's CPU idle behavior and the default timer tick. Extreme uses Competitive mode, a higher CPU idle threshold and the constant timer tick. Switching from Extreme back to Recommended reverts those items. Items that need a restart are marked. |
| **Game input method** | Turn on **Switch to the US keyboard at game entry** in Environment to use it from the next match. It is off by default. Pavise waits up to 15 seconds for the game window to come to the foreground, then asks it to switch to the English (United States) US keyboard once per match. On exit, it restores the previous input method if its US layout is still active. If the layout is missing, choose **Add US keyboard** in the same card. The diagnostic log records both results. |
| **Audio** | Keeping audio awake on AC power; original audio setting restoration. |
| **Performance laboratory** | Maximum GPU clock requests (raise the clock floor on supported AMD GPUs or request a clock lock on NVIDIA), maximum power limits on supported AMD and NVIDIA discrete GPUs, CPU idle policy (original policy or higher idle threshold), and laboratory-state checks and restoration. |
| **GPU spoofing** | **Purpose:** makes games see the GPU as the selected model. Some games, such as Delta Force, choose their shader tier from the GPU model. Spoof a lower-end model such as a GTX 1050 Ti and recompile shaders in the game, and it switches to lighter shaders; players have reported about 60 fps more, at some cost in visual detail. Whether it helps depends on how the game identifies the GPU. To return to the original shaders, choose No spoofing and recompile again. **How to use:** in Environment, choose a GPU model from the list to change the names of eligible discrete PCI GPUs in Windows. The model names depend on the GPU vendor and device type. Intel discrete GPUs use NVIDIA names. Laptops and handhelds use laptop names. Desktops and unknown device types use desktop names. The card shows the original and visible names for each GPU. All apps can see the new names. Confirm to restart the graphics drivers when switching models or choosing No spoofing to restore the original names. The selection is disabled while a game is preparing or running. Pending changes offer Retry unless Windows requires a PC restart. A driver update may restore the original names. |
| **Anti-cheat protection** | ACE, EasyAntiCheat, BattlEye, Vanguard and other anti-cheat software are protected only. Pavise does not suppress them or pin their cores, and they stay outside background governance. |
| **Whitelist and dependency protection** | Managed on the Process rules page. Adding running processes, services, EXEs, or files by drag and drop; path and family protection; name search; scope inspection; removal; restoring platform and preset lists; protection for Windows system processes, gaming network accelerators, GPU drivers, hardware power and cooling tools, anti-cheat and game-protection components (marked protection only or record only), input/audio/peripheral driver chains, and streaming tools; viewing and clearing the process access restriction history. View detected keyboards, mice, and headsets with their connection state. Verified peripheral background programs are exempt during games. |
| **League of Legends and WeGame** | Dedicated LoL enhancements; auxiliary-process cleanup and restoration; immediate cleanup or restore; headless LoL client; lobby restoration; LoL add-on inspection and removal; overlay-cleanup notices; login and update dependency protection. |
| **System checkup** | Sampling; cancellation and rerun; findings, evidence levels, and action links; restoration records; one-click repair. |
| **Checkup: platform and CPU** | Platform capabilities; GPU inventory; NVIDIA interfaces; CPU Sets partitioning; EcoQoS; Windows version; 3D V-Cache driver; Windows Game Mode; CPU and background load; CPU topology; throttling events from the last seven days; top three background consumers; resident RGB software detection. |
| **Checkup: memory** | Capacity, usage, and remaining memory; page file; memory speed; module count and channel layout; memory compression; page combining. |
| **Checkup: display and graphics** | Primary and multiple-display refresh rates; NVIDIA throttle flags; ReBAR; HAGS; MPO; Game DVR. |
| **Checkup: power and system** | Current power plan; energy-saving mode; AC or battery status; core parking; input-idle demotion; Windows-version guidance for Ryzen branch-prediction improvements. |
| **Checkup: input chain** | Keyboard and mouse connection types, including Bluetooth; Filter Keys; accessibility hotkey interception; third-party ThreadDpcEnable changes. |
| **Checkup: storage and network** | DirectStorage and BypassIO; reasons passthrough is blocked; network links; default route; network throttling settings. |
| **Checkup: GPU MSI and legacy interrupts** | Separate GPU MSI repair and restoration; restoration of legacy checkup GPU interrupt configurations (current device interrupt placement lives in Device Interrupts). |
| **Checkup: repair and restoration** | Memory compression; network throttling; wired-network preference; Fault Tolerant Heap (FTH); separate repair and restore actions. |
| **General and maintenance** | Startup at sign-in; automatic hiding when a game begins; exit grace period (0, 2, 5, 8, 15, or 30 seconds); shader-cache cleanup (asks for confirmation every time; games then recompile shaders, so the first and second matches stutter noticeably, so use it only after driver-update corruption or stutter); settings reset; restoration-record protection; automatic restoration on the next start after an abnormal exit. |
| **Window and appearance** | Adjust UI scale at the top of Appearance. Choose the language, light or dark theme, separate Smart and Competitive colors, and background intensity. Drag or minimize the window, or open, hide, or exit from the tray. |
| **5 interface animations** | Choose a static thumbnail for each mode in Appearance to apply it immediately, or restore the default. Choices include Original Smart, Original Esports, Original Extreme, Astral Whale, and Event Horizon. |
| **Logs and AI tuning** | In the diagnostic log, **Issues** shows warnings and errors. **Information** shows informational and success entries. Refresh or clear the log, copy selected entries, or choose a location and filename to export the complete raw log from either tab. Entries cover scheduling role identification, actual CPU placement, priority verification, and restoration. Log writing can be switched off. The AI tuning prompt summarizes this PC's hardware, features, and current settings. You can enter a tuning goal, preview the prompt, and copy it. |
| **MCP server** | Turn it on in Settings → AI. AI clients such as Claude and Cursor read this PC's hardware, every feature and the current settings through MCP and adjust them directly: guard and mode, policies, the game library and per-game settings, the whitelist, focused suppression and checkup repairs. Running processes can be listed so the AI picks the real renderer before adding a game. Listens only on 127.0.0.1, requires a connection key and is off by default; choose Agent (Claude Code, Codex, WorkBuddy and similar) or web AI and copy a ready-made prompt in one click. Every change can be rolled back by turning the option off. Settings reset, add-on deletion, uninstall and update installation are not exposed. |
| **Updates, about, and support** | Version information and release notes; website and source links; voluntary donations; in-app update checks; signature verification; download, verification, and installation progress; cancelling checks or downloads; rollback on failure; manual updates; GitHub and Quark alternatives; preserving personal data during upgrades; restore and uninstall. |

### Device Interrupts

The Device Interrupts page is hidden by default; turn on Show Device Interrupts page in Settings → Advanced. There, you choose the CPUs for a supported device manually. Pick the device and logical CPUs, then select Apply outside a game. Pavise writes and reads back the setting, then restarts that device so the new placement takes effect immediately. The device disconnects briefly: a GPU blacks out the screen for a few seconds, a network adapter drops the connection, and a USB controller can drop the keyboard and mouse for a moment. If the device cannot restart right away, Pavise restores the original settings automatically, so nothing is left waiting for a PC restart.

Manual CPU selection is available for eligible PCI/PCIe graphics and network adapters, USB host controllers, audio controllers and sound cards, video capture cards, and serial and parallel ports. Pavise checks the device class and the current Windows allocation. Each device must have a single exclusive interrupt and pass the other checks. Storage controllers, PCI bridges and root ports stay protected. The page explains why a device is read-only. If the new allocation falls outside the selected CPUs or cannot be verified, select Restore.

- Through MCP, `list_interrupt_devices` reports eligibility, current assignments and the reason for a read-only device (`read_only_reason`). After `preview_interrupt_assignment` and the user's approval in chat, `apply_interrupt_assignment` or `restore_interrupt_assignment` applies or restores the assignment without a local confirmation dialog.

## Before you start

**Most features apply only during a game session and restore their changes afterward. Features that do not restore on game exit are marked separately.** Persistent settings have their own disable or restore actions, and some require a restart. Deleted files and cleared caches are not reversible setting changes.

**Avoid running Pavise alongside other tools that manage process priorities or CPU affinity**, as they may repeatedly overwrite each other's settings.

**Security software and allowlisting:** depending on the features you select, Pavise changes process scheduling, services, power settings, and registry values; some actions use PowerShell. Security software may detect, block, or flag these operations. Download from an official source and verify its origin before adding Pavise to your security software's allowlist. **If you have concerns about these operations, review the public source code or build it yourself before deciding whether to run it with administrator privileges.**

Results depend on the game, hardware, drivers, and background load. Compare smoothness, stutter, and responsiveness in a repeatable scene.

## Download and get started

Requirements: **Windows 10 or later, .NET Framework 4.7.2 or later, and administrator privileges.** Features are available according to the capabilities of your PC; anything your system does not support is skipped.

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

## Tests

This repository includes runnable regression tests for the current source, covering intelligent background governance, configuration reads, session and configuration identity, bounded retries, restoration ownership, timers, and security software detection. Run the published suites with:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools/Run-PublicTests.ps1
```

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
