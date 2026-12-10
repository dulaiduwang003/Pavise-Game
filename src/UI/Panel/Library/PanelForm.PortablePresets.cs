using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private void ExportGamePreset(Form owner, string profileId)
        {
            GameProfile profile = FindLibraryProfile(profileId);
            if (profile == null) return;
            string title = Lang.T("lib.portable.export");
            using (var dialog = new SaveFileDialog
            {
                Title = title,
                Filter = Lang.T("lib.portable.filter"),
                DefaultExt = "json",
                FileName = PresetFileName(profile.Name),
                AddExtension = true,
                OverwritePrompt = true
            })
            {
                if (dialog.ShowDialog(owner) != DialogResult.OK) return;
                try
                {
                    File.WriteAllText(dialog.FileName, PortableGamePreset.Export(profile), new UTF8Encoding(false));
                }
                catch (IOException) { PaviseDialog.Warn(owner, title, Lang.T("lib.portable.writeFailed")); }
                catch (UnauthorizedAccessException) { PaviseDialog.Warn(owner, title, Lang.T("lib.portable.writeFailed")); }
            }
        }

        private async void ImportGamePreset(Form owner, string profileId)
        {
            string title = Lang.T("lib.portable.import");
            if (!PreferenceEditsAllowed)
            {
                PaviseDialog.Warn(owner, title, Lang.T("lib.portable.busy"));
                return;
            }
            string filename;
            using (var dialog = new OpenFileDialog { Title = title, Filter = Lang.T("lib.portable.filter"), CheckFileExists = true })
            {
                if (dialog.ShowDialog(owner) != DialogResult.OK) return;
                filename = dialog.FileName;
            }
            PortableGamePreset preset;
            PortablePresetHardware hardware;
            try
            {
                string json = await Task.Run(() => ReadGamePresetFile(filename));
                string parseError;
                if (owner.IsDisposed || owner.Disposing) return;
                if (!PortableGamePreset.TryParse(json, out preset, out parseError))
                {
                    PaviseDialog.Warn(owner, title, Lang.T(parseError));
                    return;
                }
                hardware = await Task.Run(() => PortablePresetHardware.Probe(preset));
            }
            catch (Exception error)
            {
                if (!(error is IOException) && !(error is UnauthorizedAccessException) && !(error is DecoderFallbackException))
                    Logger.LogFailure(title, error);
                if (!owner.IsDisposed && !owner.Disposing) PaviseDialog.Warn(owner, title, Lang.T("lib.portable.invalid"));
                return;
            }
            if (owner.IsDisposed || owner.Disposing) return;
            PortablePresetPlan plan = gameMode.PreviewPortablePreset(profileId, preset, hardware);
            if (plan == null)
            {
                PaviseDialog.Warn(owner, title, Lang.T("lib.portable.changed"));
                return;
            }
            string preview = RenderPresetPreview(plan);
            if (plan.ChangeCount == 0)
            {
                PaviseDialog.Info(owner, title, Lang.T("lib.portable.noChanges") + (preview.Length == 0 ? "" : "\r\n\r\n" + preview));
                return;
            }
            using (TextBox details = Theme.MakeTextBox(0, 0, Theme.S(540)))
            {
                details.Multiline = true;
                details.ReadOnly = true;
                details.ScrollBars = ScrollBars.Vertical;
                details.Height = Theme.S(144);
                details.Text = preview;
                if (!PaviseDialog.Confirm(owner, title, Lang.F("lib.portable.preview", plan.Baseline.Name, plan.ChangeCount),
                    DlgKind.Info, details, 600)) return;
            }
            int changed = 0;
            string failure = PreferenceEditsAllowed ? gameMode.ApplyPortablePreset(plan, hardware, out changed) : "lib.portable.busy";
            if (failure != null) PaviseDialog.Warn(owner, title, Lang.T(failure));
            else if (changed > 0) RefreshGames();
        }

        private static string ReadGamePresetFile(string path)
        {
            int maximum = PortableGamePreset.MaximumCharacters;
            using (var stream = File.OpenRead(path))
            {
                if (stream.Length > maximum * 4L + 4) throw new InvalidDataException();
                using (var reader = new StreamReader(stream, new UTF8Encoding(false, true), true))
                {
                    var chars = new char[maximum + 1];
                    int length = reader.ReadBlock(chars, 0, chars.Length);
                    if (length > maximum) throw new InvalidDataException();
                    return new string(chars, 0, length);
                }
            }
        }

        private static string PresetFileName(string name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            var clean = new StringBuilder();
            foreach (char character in name ?? "")
            {
                if (clean.Length == 72) break;
                clean.Append(Array.IndexOf(invalid, character) >= 0 ? '_' : character);
            }
            string result = clean.ToString().Trim().TrimEnd('.');
            return (result.Length == 0 ? "Pavise" : result) + ".preset.json";
        }

        private static string RenderPresetPreview(PortablePresetPlan plan)
        {
            var preview = new StringBuilder();
            foreach (PortablePresetChange row in plan.Rows)
            {
                PolicyItem policy = PolicyCatalog.ItemOf(row.Key);
                string label = row.Key == CriticalThreadRule.Key ? Lang.T("lib.portable.affinity")
                    : policy == null ? Lang.T("lib.portable.unknown") : Lang.T(policy.LangKey);
                if (row.Reason != null)
                    preview.AppendLine(Lang.F("lib.portable.skipped", label, Lang.T(row.Reason)));
                else
                    preview.AppendLine(Lang.F("lib.portable.row", label, GamePresetValueLabel(row.Key, row.Before), GamePresetValueLabel(row.Key, row.After)));
            }
            return preview.ToString().TrimEnd();
        }

        private static string GamePresetValueLabel(string key, string value)
        {
            if (value == null) return Lang.T("lib.portable.default");
            if (key == CriticalThreadRule.Key)
            {
                CriticalThreadRule rule = CriticalThreadRule.Parse(value);
                if (rule == null || rule.IsOff) return Lang.T("lib.portable.off");
                return Lang.T(rule.ClearCore ? "lib.portable.autoAvoid" : "lib.portable.auto");
            }
            if (key == PolicyCatalog.KeyGameRebar)
            {
                if (value == "1") return "1 GB";
                if (value == "2") return "1.5 GB";
            }
            if (value == "0" || value == ThreadBoostSelection.Off) return Lang.T("lib.portable.off");
            if (value == "1" || value == ThreadBoostSelection.On) return Lang.T("lib.portable.on");
            return value;
        }
    }
}
