using System;

namespace PaviseApp
{
    internal sealed class HardThreadIdentity
    {
        internal readonly int Tid;

        internal readonly long Creation;

        private readonly string key;

        internal string Key
        {
            get { return key; }
        }

        internal HardThreadIdentity(int tid, long creation)
        {
            if (tid <= 0 || creation <= 0)
            {
                throw new ArgumentException("thread creation identity");
            }
            Tid = tid;
            Creation = creation;
            key = tid.ToString() + ":" + creation.ToString();
        }
    }
}
