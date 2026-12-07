using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private MotionAppearancePanel motionAppearance;
        private void BuildMotionAppearance(Control parent)
        {
            motionAppearance=new MotionAppearancePanel(gameMode.ActivePreset);
            motionAppearance.Applied+=delegate{if(paviseCore!=null&&!paviseCore.IsDisposed)paviseCore.RefreshVisual();};
            parent.Controls.Add(motionAppearance);
        }
        // 外观页之外选用动效时走同一面板 面板未建时直接保存
        private bool ApplyCoreMotion(PerformancePreset mode,int id)
        {
            if(motionAppearance!=null&&!motionAppearance.IsDisposed)return motionAppearance.ApplyMotion(mode,id);
            if(!CoreMotionPreferences.TrySave(mode,id))return false;
            if(paviseCore!=null&&!paviseCore.IsDisposed)paviseCore.RefreshVisual();
            return true;
        }
    }
}
