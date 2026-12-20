namespace PaviseApp
{
    internal sealed class NvGamePlan
    {
        public bool MaxPerf;

        public bool Rebar;

        public bool RebarLarge;

        public string DlssMode;

        public bool Automatic;

        internal int AutomaticKey
        {
            get
            {
                return (MaxPerf ? 1 : 0) | (RebarLarge ? 8 : 0) | (Rebar ? 16 : 0);
            }
        }

        public bool Empty
        {
            get
            {
                if (!MaxPerf && !Rebar)
                {
                    if (DlssMode != null)
                    {
                        return DlssMode == "off";
                    }
                    return true;
                }
                return false;
            }
        }

        internal static NvGamePlan ForAutomatic(bool maxPerf, bool onAc, bool rebar = false, bool rebarLarge = false)
        {
            NvGamePlan nvGamePlan = new NvGamePlan();
            nvGamePlan.Automatic = true;
            nvGamePlan.MaxPerf = maxPerf && onAc;
            nvGamePlan.DlssMode = "off";
            nvGamePlan.Rebar = rebar;
            nvGamePlan.RebarLarge = rebar && rebarLarge;
            return nvGamePlan;
        }
    }
}
