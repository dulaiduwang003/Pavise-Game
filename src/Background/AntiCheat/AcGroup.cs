namespace PaviseApp
{
    // 反作弊进程在普通后台治理里一律只保护 不压制
    internal class AcGroup
    {
        public readonly string Key;

        private readonly string nameKey;

        public readonly string[] Procs;

        public string Name
        {
            get
            {
                return Lang.T(nameKey);
            }
        }

        public AcGroup(string key, string name, string[] procs)
        {
            Key = key;
            nameKey = name;
            Procs = procs;
        }
    }
}
