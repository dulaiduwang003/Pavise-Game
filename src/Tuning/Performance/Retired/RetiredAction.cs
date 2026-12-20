using System;

namespace PaviseApp
{
    // 已下架功能的恢复方式 每个功能一个子类 只负责读写自己改过的那一处系统设置
    // 恢复流程（核对记录 写回原值 复核 清记录 重试）统一在 RetiredActionRestore 里 子类不用管
    // 新下架一个功能：写一个子类 加进 RetiredActionCatalog.All
    internal abstract class RetiredAction
    {
        internal readonly string Id;
        internal readonly string ChineseName;
        internal readonly string EnglishName;

        protected RetiredAction(string id, string chineseName, string englishName)
        {
            Id = id;
            ChineseName = chineseName;
            EnglishName = englishName;
        }

        internal string Name
        {
            get { return Logger.Text(ChineseName, EnglishName); }
        }

        // 要启动 PowerShell 之类的慢操作 放到后台线程恢复 不拖慢启动
        internal virtual bool Slow
        {
            get { return false; }
        }

        internal virtual bool RequiresRestart
        {
            get { return false; }
        }

        // 恢复前先确认记录里的目标是这个功能当年会改的地方 防止被篡改的记录借恢复写别处
        internal virtual bool AcceptsTarget(string target)
        {
            return !string.IsNullOrEmpty(target);
        }

        // 暂时做不了（服务没运行 驱动接口不可用）时抛 RetiredActionUnavailable 记录留到下次启动
        internal abstract string Read(string target);

        internal abstract bool Write(string target, string value);

        // 恢复记录已经丢了时 当前值仍是本功能写过的值就改回 Windows 默认 不适用的返回 null
        internal virtual RetiredDefault Default
        {
            get { return null; }
        }

        internal virtual bool HasOwnRecord
        {
            get { return false; }
        }

        internal virtual RetiredActionRestore.Outcome RestoreOwnRecord(out string reason)
        {
            reason = null;
            return RetiredActionRestore.Outcome.RecordCleared;
        }

        internal virtual bool DiscardOwnRecord()
        {
            return true;
        }
    }

    // 只清记录不改系统 用于很早就下架、旧版每次启动都已丢弃记录的功能
    internal sealed class RetiredRecordOnly : RetiredAction
    {
        internal RetiredRecordOnly(string id) : base(id, id, id) { }

        internal override string Read(string target)
        {
            throw new NotSupportedException("record-only retired action");
        }

        internal override bool Write(string target, string value)
        {
            throw new NotSupportedException("record-only retired action");
        }
    }

    internal sealed class RetiredDefault
    {
        internal readonly string Target;
        internal readonly Func<string, bool> WrittenByPavise;
        internal readonly string WindowsDefault;

        internal RetiredDefault(string target, Func<string, bool> writtenByPavise, string windowsDefault)
        {
            Target = target;
            WrittenByPavise = writtenByPavise;
            WindowsDefault = windowsDefault;
        }
    }

    internal sealed class RetiredActionUnavailable : Exception
    {
        internal RetiredActionUnavailable(string message) : base(message) { }
    }
}
