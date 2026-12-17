using System;
using System.Collections.Generic;

namespace PaviseApp
{
    // 功能目录与 MCP 工具的对照表 目录里每个键必须在这里出现一次 要么对应工具 要么写明不开放的原因
    // 新增功能时在这里补一行 McpCoverageChecks 会核对目录 工具名和这张表是否一致
    internal static class McpCoverage
    {
        internal static readonly Dictionary<string, string[]> Exposed = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            // 策略目录
            { "PerformancePreset", new[] { "set_scene_mode" } },
            { "GmSuppress", new[] { "set_background_governance", "set_global_policy" } },
            { "GmThreadBoostStrategyV1", new[] { "set_game_setting" } },
            { BoostScope.Key, new[] { "set_game_setting", "set_global_policy" } },
            { PolicyCatalog.KeyGameScheduling, new[] { "set_game_setting", "set_game_render_affinity" } },
            { "GameFamilyBackground", new[] { "set_game_setting" } },
            { "GameDisableFullscreenOptimizationsV1", new[] { "set_game_setting" } },
            { PolicyCatalog.KeyGameControlFlowGuard, new[] { "set_game_setting" } },
            { PolicyCatalog.KeyGameCetShadowStack, new[] { "set_game_setting" } },
            { "GmAutoCoresV2", new[] { "set_game_setting", "set_game_core_range" } },
            { "GameNvRebarV1", new[] { "set_game_setting" } },
            { PolicyCatalog.KeyGameLowLatency, new[] { "set_game_setting" } },
            { PolicyCatalog.KeyGameFrameGeneration, new[] { "set_game_setting" } },
            { PolicyCatalog.KeyGameFrameMultiplier, new[] { "set_game_setting" } },
            { "GmBoost", new[] { "set_game_setting" } },
            { "PowerPlanOn", new[] { "set_power_plan" } },
            { "GmStandbyCleanerV2", new[] { "set_standby_cleaner", "set_global_policy" } },
            { "AutoGlobalTimer", new[] { "set_global_policy" } },
            { "GmPauseUpdate", new[] { "set_global_policy" } },
            { "NvMaxPerf", new[] { "set_global_policy" } },
            { "NvShaderCache", new[] { "set_global_policy" } },
            // 系统增强
            { "env.enhance.memoryIntegrity", new[] { "set_system_enhancement" } },
            { "env.enhance.virtualizationSecurity", new[] { "set_system_enhancement" } },
            { "env.enhance.hypervisor", new[] { "set_system_enhancement" } },
            { "env.enhance.cpuBasic", new[] { "set_system_enhancement" } },
            { "env.enhance.cpuExpanded", new[] { "set_system_enhancement" } },
            { "env.enhance.audioIdle", new[] { "set_system_enhancement" } },
            { "env.enhance.networkThrottling", new[] { "set_system_enhancement" } },
            { "env.enhance.backgroundCpuReserve", new[] { "set_system_enhancement" } },
            { "env.enhance.gamesScheduling", new[] { "set_system_enhancement" } },
            { "env.enhance.gamesGpuPriority", new[] { "set_system_enhancement" } },
            { "env.enhance.gamesIoPriority", new[] { "set_system_enhancement" } },
            { "env.enhance.kernelAutologgers", new[] { "set_system_enhancement" } },
            // 守护 电源 实验室 显卡
            { "GameModeOn", new[] { "set_guard" } },
            { "GmAwake", new[] { "get_tuning_context" } },
            { "GmPauseDl", new[] { "set_background_governance" } },
            { "GmPauseMaintenanceV1", new[] { "set_background_governance" } },
            { "OverviewTelemetry", new[] { "get_hardware_telemetry" } },
            { "TuningCheckpoint", new[] { "create_tuning_checkpoint", "rollback_tuning_checkpoint" } },
            { "ModeSmart", new[] { "set_scene_mode" } },
            { "ModeCompetitive", new[] { "set_scene_mode" } },
            { "ManagedPower2223", new[] { "set_power_plan" } },
            { "ManagedPowerDynamic", new[] { "set_power_plan" } },
            { "AutoLaptopPerformanceV2", new[] { "set_laptop_performance" } },
            { "GameDvrOff", new[] { "set_game_dvr_off" } },
            { "WindowedOptimizations", new[] { "set_windowed_optimizations" } },
            { NicLowLatencyTweak.PreferenceKey, new[] { "set_nic_low_latency" } },
            { "ConfigurationPresets", new[] { "list_configuration_presets", "preview_configuration_preset", "apply_configuration_preset", "undo_configuration_preset" } },
            { "LabEppYieldV1", new[] { "set_laboratory" } },
            { "LabCpuIdleStrategyV1", new[] { "set_laboratory" } },
            { "GpuSpoof", new[] { "get_gpu_spoof", "set_gpu_spoof" } },
            { "GpuOverclock", new[] { "get_gpu_overclock", "gpu_overclock_draft", "set_gpu_overclock", "reset_gpu_overclock", "set_gpu_overclock_options", "gpu_overclock_profile" } },
            // 白名单 游戏库
            { "Whitelist", new[] { "list_whitelist", "add_whitelist_program", "add_whitelist_keyword", "remove_whitelist_rule", "set_builtin_protection_group" } },
            { "GameLibrary", new[] { "list_games", "list_running_processes", "add_game", "set_game_executable", "remove_game", "rename_game", "set_game_cover", "set_auto_add", "unignore_game", "export_game_preset", "import_game_preset", "get_game_display_policy", "set_game_display_policy" } },
            { "GameForceTrigger", new[] { "set_force_takeover" } },
            { "GameCoreIsolation", new[] { "get_cpu_layout", "set_game_core_range" } },
            { "GameCriticalThreadHardRuleV1", new[] { "set_game_render_affinity" } },
            { "LolColumnEnabled", new[] { "get_lol_status" } },
            { "LolColumnCleanupEnabled", new[] { "set_lol_option", "run_lol_action" } },
            { "LolColumnHeadlessEnabled", new[] { "set_lol_option", "run_lol_action" } },
            // 内存 体检 常规 外观 日志
            { "ManualMemoryCleanup", new[] { "run_memory_cleanup" } },
            { "Checkup", new[] { "start_checkup", "get_checkup_status", "cancel_checkup" } },
            { "SettingsStartup", new[] { "set_general_setting" } },
            { "AutoHideOnGame", new[] { "set_general_setting" } },
            { "GameExitGrace", new[] { "set_general_setting" } },
            { "SettingsAppearance", new[] { "set_appearance" } },
            { "LogWritesEnabled", new[] { "set_general_setting" } },
            { "LogManagement", new[] { "read_log", "clear_diagnostic_log" } },
            { "SettingsLogsUninstall", new[] { "get_status" } },
            { "SettingsAiTuning", new[] { "get_tuning_context" } },
            { "AuditGpuIrqRestore", new[] { "run_checkup_fix" } },
            { "AuditMsi", new[] { "run_checkup_fix" } },
            { "AuditMemoryCompression", new[] { "run_checkup_fix" } },
            { "AuditNetworkThrottle", new[] { "run_checkup_fix" } },
            { "AuditLinkMetric", new[] { "run_checkup_fix" } },
            { "AuditFth", new[] { "run_checkup_fix" } },
            { "AuditFixAll", new[] { "run_checkup_fix_all" } },
            { "AuditPlatform", new[] { "get_checkup_results" } },
            { "AuditCpu", new[] { "get_checkup_results" } },
            { "AuditMemory", new[] { "get_checkup_results" } },
            { "AuditGraphics", new[] { "get_checkup_results" } },
            { "AuditPower", new[] { "get_checkup_results" } },
            { "AuditInput", new[] { "get_checkup_results" } },
            { "AuditStorageNetwork", new[] { "get_checkup_results" } },
            { "AuditResults", new[] { "get_checkup_results" } }
        };

        internal static readonly Dictionary<string, string> Excluded = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "LolAddonCleanup", "删除文件 按作者决定不开放" },
            { "ShaderCleanup", "删除缓存文件 按作者决定不开放" },
            { "SettingsReset", "清空全部数据 按作者决定不开放" },
            { "SoftwareUpdate", "安装更新 按作者决定不开放 检查更新开关在 set_general_setting" },
            { "McpServer", "MCP 服务自身的开关和口令只能在界面上改" }
        };
    }
}
