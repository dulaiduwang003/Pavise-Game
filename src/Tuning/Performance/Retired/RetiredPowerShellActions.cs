using System;
using System.Text.RegularExpressions;

namespace PaviseApp
{
    // 要走 PowerShell 或 fsutil 的已下架功能 都放到后台线程恢复
    internal abstract class RetiredScriptAction : RetiredAction
    {
        protected RetiredScriptAction(string id, string chineseName, string englishName) : base(id, chineseName, englishName) { }

        internal override bool Slow
        {
            get { return true; }
        }

        protected static string Quote(string value)
        {
            return "'" + (value ?? "").Replace("'", "''") + "'";
        }

        protected static string Script(string script)
        {
#if PAVISE_SELFTEST
            throw new InvalidOperationException("Unmocked retired action script");
#else
            string stdout, failure;
            if (!PsRunner.RunWithFailure("$ErrorActionPreference='Stop'; " + script, "RetiredRestore", 10000, out stdout, out failure))
                throw new RetiredActionUnavailable(failure);
            return stdout.Trim();
#endif
        }

        protected static void RequireDefender()
        {
#if !PAVISE_SELFTEST
            if (SvcState.Query("WinDefend") != 4) throw new RetiredActionUnavailable("Defender is not running");
#endif
        }
    }

    // 旧版游戏资源扫描排除 目标是排除路径 1 表示在排除列表里 恢复只会移除 Pavise 加的排除
    internal sealed class RetiredDefenderExclusion : RetiredScriptAction
    {
        internal RetiredDefenderExclusion() : base("AutoDefenderResourcesV1", "游戏资源扫描排除", "Game resource scan exclusions") { }

        internal override string Read(string target)
        {
            RequireDefender();
            return Script("$p=Get-MpPreference; if(@($p.ExclusionPath)-contains " + Quote(target) + "){Write-Output '1'}else{Write-Output '0'}");
        }

        internal override bool Write(string target, string value)
        {
            if (value != "0") return false;
            RequireDefender();
            Script("Remove-MpPreference -ExclusionPath " + Quote(target) + " -ErrorAction Stop");
            return true;
        }
    }

    // 3.1.0.0 至 3.1.0.4 对局中关过 Defender 实时扫描与行为监控 值是“实时,行为”两个是否关闭
    internal sealed class RetiredDefenderSession : RetiredScriptAction
    {
        internal RetiredDefenderSession() : base("AutoDefenderSessionV1", "对局 Defender 调整", "Match Defender change") { }

        internal override string Read(string target)
        {
            RequireDefender();
            return Script("$p=Get-MpPreference; Write-Output ($p.DisableRealtimeMonitoring.ToString()+','+$p.DisableBehaviorMonitoring.ToString())");
        }

        // 只会重新打开被关掉的防护 不会替用户关闭
        internal override bool Write(string target, string value)
        {
            string[] parts = (value ?? "").Split(',');
            bool realtimeOff, behaviorOff;
            if (parts.Length != 2 || !bool.TryParse(parts[0], out realtimeOff) || !bool.TryParse(parts[1], out behaviorOff)) return false;
            if (realtimeOff && behaviorOff) return true;
            RequireDefender();
            Script("Set-MpPreference" + (realtimeOff ? "" : " -DisableRealtimeMonitoring $false") + (behaviorOff ? "" : " -DisableBehaviorMonitoring $false") + " -ErrorAction Stop");
            return true;
        }
    }

    // 旧版游戏盘短文件名减负 用 fsutil 改卷的 8.3 短文件名设置 目标是卷
    internal sealed class RetiredShortNames : RetiredScriptAction
    {
        internal RetiredShortNames() : base("AutoNtfsShortNamesV1", "游戏盘短文件名减负", "Game-volume short-name reduction") { }

        internal override bool AcceptsTarget(string target)
        {
            return target != null && Regex.IsMatch(target, @"^[A-Za-z]:\\?$");
        }

        internal override string Read(string target)
        {
            return Script("$v=& $env:SystemRoot\\System32\\fsutil.exe 8dot3name query " + Quote(target) + "; if($LASTEXITCODE-ne0){throw 'Volume query failed'}; $m=[regex]::Match(($v -join \"`n\"),'[：:]\\s*([01])\\s*(?:\\(|$)'); if(!$m.Success){throw 'Unknown volume state'}; Write-Output $m.Groups[1].Value");
        }

        internal override bool Write(string target, string value)
        {
            if (value != "0" && value != "1") return false;
            Script("& $env:SystemRoot\\System32\\fsutil.exe 8dot3name set " + Quote(target) + " " + value + "; if($LASTEXITCODE-ne0){throw 'Volume configuration failed'}");
            return true;
        }
    }
}
