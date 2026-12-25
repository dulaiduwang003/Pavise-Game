using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private async void ExportLogFile(object sender, EventArgs e)
        {
            Control button = sender as Control;
            string title = Lang.Ui("log.export.diagnostics.title");
            try
            {
                string destination;
                using (var dialog = new SaveFileDialog())
                {
                    dialog.Title = title;
                    dialog.Filter = Lang.Ui("log.export.filter");
                    dialog.DefaultExt = "log";
                    dialog.AddExtension = true;
                    dialog.OverwritePrompt = true;
                    dialog.CheckPathExists = true;
                    dialog.RestoreDirectory = true;
                    dialog.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                    dialog.FileName = LogExportFileName(DateTime.Now);
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    destination = dialog.FileName;
                }
                if (button != null) button.Enabled = false;
                await Task.Run(delegate { HardwareLog.Write(); Logger.ExportTo(destination); });
                if (!IsDisposed && !Disposing)
                    PaviseDialog.Info(this, title, Lang.Ui("log.export.diagnostics.saved") + "\r\n" + destination);
            }
            catch (Exception error)
            {
                if (!IsDisposed && !Disposing)
                    PaviseDialog.Warn(this, title, Lang.Ui("log.export.failed") + "\r\n" + error.Message);
            }
            finally
            {
                if (button != null && !button.IsDisposed) button.Enabled = true;
            }
        }

        private static string LogExportFileName(DateTime time)
        {
            return "Pavise-Diagnostics-" + time.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".log";
        }
    }
}
