namespace PaviseApp
{
    // 要添加的程序和游戏库里已有的一张卡同一个安装目录 由界面问用户换程序 仍然添加还是不加
    internal sealed class FamilyConflict
    {
        internal ScanHit Hit;
        internal string OwnerId;
        internal string OwnerName;
        internal string OwnerExecutable;
        internal string Message;
    }
}
