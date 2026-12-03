using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private void ShowFrameGenerationOptions(GameLibraryItem item)
        {
            if (item == null || item.Profile == null) return;
            GameProfile profile = FindLibraryProfile(item.Profile.Id);
            if (profile == null) return;
            if (FrameGenerationOptionsDialog.Show(LibraryDialogOwner, profile,
                level => gameMode.SetFrameGenerationLevel(profile.Id, level)) == DialogResult.OK)
            {
                RefreshGames();
                SelectProfile(profile.Id);
            }
        }
    }
}
