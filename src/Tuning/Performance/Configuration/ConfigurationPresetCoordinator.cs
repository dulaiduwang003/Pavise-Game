using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal enum ConfigurationPresetItemStatus { Change, Applied, Unchanged, Skipped, Failed }

    internal sealed class ConfigurationPresetItem
    {
        internal readonly ConfigurationPresetEntry Entry;
        internal readonly string GameId, GameName;
        internal readonly string CurrentValue, TargetValue, Detail, Ownership, CurrentValueLabel;
        internal readonly ConfigurationPresetItemStatus Status;
        internal readonly int Revision;

        internal ConfigurationPresetItem(ConfigurationPresetEntry entry, string gameId, string gameName, string current,
            string target, ConfigurationPresetItemStatus status, string detail, int revision, string ownership = null,
            string currentValueLabel = null)
        {
            Entry = entry;
            GameId = gameId;
            GameName = gameName;
            CurrentValue = current;
            TargetValue = target;
            Status = status;
            Detail = detail;
            Revision = revision;
            Ownership = ownership;
            CurrentValueLabel = currentValueLabel;
        }

        internal string Title { get { return GameName == null ? Entry.Title : GameName + " · " + Entry.Title; } }

        internal ConfigurationPresetItem WithResult(ConfigurationPresetItemStatus status, string detail = null)
        {
            return new ConfigurationPresetItem(Entry, GameId, GameName, CurrentValue, TargetValue, status, detail, Revision,
                Ownership, CurrentValueLabel);
        }
    }

    internal sealed class ConfigurationPresetPreview
    {
        internal readonly ConfigurationPresetKind Preset;
        internal readonly IList<ConfigurationPresetItem> Items;
        internal readonly ConfigurationPresetCoordinator Owner;

        internal ConfigurationPresetPreview(ConfigurationPresetCoordinator owner, ConfigurationPresetKind preset, List<ConfigurationPresetItem> items)
        {
            Owner = owner;
            Preset = preset;
            Items = items.AsReadOnly();
        }
    }

    internal sealed class ConfigurationPresetResult
    {
        internal readonly ConfigurationPresetKind Preset;
        internal readonly IList<ConfigurationPresetItem> Items;

        internal ConfigurationPresetResult(ConfigurationPresetKind preset, List<ConfigurationPresetItem> items)
        {
            Preset = preset;
            Items = items.AsReadOnly();
        }
    }

    internal interface IConfigurationPresetBackend
    {
        IEnumerable<ConfigurationPresetItem> Preview(ConfigurationPresetEntry entry, string target);
        ConfigurationPresetItem Read(ConfigurationPresetEntry entry, string gameId, string gameName, string target);
        void Write(ConfigurationPresetItem item, Action<string> completed);
    }

    internal interface IConfigurationPresetGuideBackend
    {
        IConfigurationPresetGuideRead BeginGuideRead();
    }

    internal interface IConfigurationPresetGuideRead : IDisposable
    {
        IEnumerable<ConfigurationPresetItem> Preview(ConfigurationPresetEntry entry, string target);
    }

    internal sealed class ConfigurationPresetChange
    {
        internal readonly ConfigurationPresetItem Original, Applied;

        internal ConfigurationPresetChange(ConfigurationPresetItem original, ConfigurationPresetItem applied)
        {
            Original = original;
            Applied = applied;
        }
    }

    internal interface IConfigurationPresetUndoBackend
    {
        List<ConfigurationPresetChange> LoadUndo(out ConfigurationPresetKind preset);
        bool ClearUndo();
        void SaveUndo(ConfigurationPresetKind preset, IList<ConfigurationPresetChange> changes);
    }

    // 写入由界面线程进入 上一项结束后才继续
    internal sealed class ConfigurationPresetCoordinator
    {
        private sealed class Batch
        {
            internal ConfigurationPresetKind Preset;
            internal bool Undo, DiskCleared;
            internal int Index;
            internal IList<ConfigurationPresetItem> Preview;
            internal Action<ConfigurationPresetResult> Completed;
            internal readonly List<ConfigurationPresetItem> Results = new List<ConfigurationPresetItem>();
            internal readonly List<ConfigurationPresetChange> Changes = new List<ConfigurationPresetChange>();
        }

        private readonly IConfigurationPresetBackend backend;
        private readonly IConfigurationPresetUndoBackend undoBackend;
        private List<ConfigurationPresetChange> owned = new List<ConfigurationPresetChange>();
        private ConfigurationPresetKind lastPreset;

        internal ConfigurationPresetCoordinator(IConfigurationPresetBackend backend)
        {
            this.backend = backend;
            undoBackend = backend as IConfigurationPresetUndoBackend;
            if (undoBackend != null) owned = undoBackend.LoadUndo(out lastPreset);
        }

        internal bool IsBusy { get; private set; }
        internal bool CanUndo { get { return !IsBusy && owned.Count != 0; } }

        internal ConfigurationPresetPreview Preview(ConfigurationPresetKind preset)
        {
            var items = new List<ConfigurationPresetItem>();
            foreach (ConfigurationPresetEntry entry in ConfigurationPresetCatalog.Shown(preset))
                items.AddRange(backend.Preview(entry, entry.Value(preset)));
            return new ConfigurationPresetPreview(this, preset, items);
        }

        internal ConfigurationPresetPreview[] PreviewGuide()
        {
            var previews = new List<ConfigurationPresetPreview>();
            var cache = new Dictionary<Tuple<ConfigurationPresetEntry, string>, List<ConfigurationPresetItem>>();
            var guideBackend = backend as IConfigurationPresetGuideBackend;
            using (var read = guideBackend == null ? null : guideBackend.BeginGuideRead())
            {
                foreach (ConfigurationPresetKind preset in ConfigurationPresetCatalog.Presets)
                {
                    var items = new List<ConfigurationPresetItem>();
                    foreach (ConfigurationPresetEntry entry in ConfigurationPresetCatalog.Shown(preset))
                    {
                        string target = entry.Value(preset);
                        var key = Tuple.Create(entry, target);
                        List<ConfigurationPresetItem> observed;
                        if (!cache.TryGetValue(key, out observed))
                        {
                            observed = new List<ConfigurationPresetItem>(read == null ? backend.Preview(entry, target) : read.Preview(entry, target));
                            cache.Add(key, observed);
                        }
                        items.AddRange(observed);
                    }
                    previews.Add(new ConfigurationPresetPreview(this, preset, items));
                }
            }
            return previews.ToArray();
        }

        internal bool Apply(ConfigurationPresetPreview preview, Action<ConfigurationPresetResult> completed)
        {
            if (IsBusy || preview == null || preview.Owner != this) return false;
            IsBusy = true;
            Advance(new Batch { Preset = preview.Preset, Preview = preview.Items, Completed = completed });
            return true;
        }

        internal bool Undo(Action<ConfigurationPresetResult> completed)
        {
            if (!CanUndo) return false;
            IsBusy = true;
            Advance(new Batch { Preset = lastPreset, Undo = true, Completed = completed });
            return true;
        }

        private void Advance(Batch batch)
        {
            int count = batch.Undo ? owned.Count : batch.Preview.Count;
            while (batch.Index < count)
            {
                ConfigurationPresetChange change = batch.Undo ? owned[count - 1 - batch.Index] : null;
                ConfigurationPresetItem old = batch.Undo ? change.Applied : batch.Preview[batch.Index];
                batch.Index++;
                if (!batch.Undo && old.Status != ConfigurationPresetItemStatus.Change)
                {
                    batch.Results.Add(old);
                    continue;
                }

                string target = batch.Undo ? change.Original.CurrentValue : old.TargetValue;
                ConfigurationPresetItem current = Read(old, target);
                if ((current.Revision >= 0 && current.Revision != old.Revision)
                    || (current.CurrentValue != null && current.CurrentValue != old.CurrentValue))
                {
                    batch.Results.Add(current.WithResult(ConfigurationPresetItemStatus.Skipped,
                        batch.Undo ? ConfigurationPresetText.ManualEdit : ConfigurationPresetText.PreviewChanged));
                    continue;
                }
                if (current.Status != ConfigurationPresetItemStatus.Change)
                {
                    batch.Results.Add(current);
                    if (batch.Undo) batch.Changes.Add(change);
                    continue;
                }

                // 新批次先作废旧回执 以免存储失败后下次启动仍按旧批次撤销
                if (!batch.Undo && !batch.DiskCleared && undoBackend != null)
                {
                    batch.DiskCleared = undoBackend.ClearUndo();
                    if (!batch.DiskCleared)
                    {
                        batch.Results.Add(current.WithResult(ConfigurationPresetItemStatus.Skipped, ConfigurationPresetText.UndoStoreUnavailable));
                        continue;
                    }
                }

                bool returned = false, finished = false;
                Action<string> onWritten = detail =>
                {
                    CompleteWrite(batch, change, current, detail);
                    finished = true;
                    if (returned) Advance(batch);
                };
                try { backend.Write(current, onWritten); }
                catch (Exception)
                {
                    if (!finished) onWritten(ConfigurationPresetText.WriteFailed);
                }
                returned = true;
                if (!finished) return;
            }

            if (batch.Undo)
            {
                batch.Changes.Reverse();
                owned = batch.Changes;
            }
            else if (batch.Changes.Count != 0)
            {
                lastPreset = batch.Preset;
                owned = batch.Changes;
            }
            if (undoBackend != null && (batch.Undo || batch.DiskCleared)) undoBackend.SaveUndo(lastPreset, owned);
            IsBusy = false;
            batch.Completed(new ConfigurationPresetResult(batch.Preset, batch.Results));
        }

        private void CompleteWrite(Batch batch, ConfigurationPresetChange change, ConfigurationPresetItem before, string detail)
        {
            ConfigurationPresetItem after = Read(before, before.TargetValue);
            bool changed = after.CurrentValue == before.TargetValue;
            var status = changed && detail == null ? ConfigurationPresetItemStatus.Applied : ConfigurationPresetItemStatus.Failed;
            batch.Results.Add(before.WithResult(status, detail ?? (changed ? after.Detail : ConfigurationPresetText.ReadbackFailed)));

            if (batch.Undo)
            {
                if (!changed) batch.Changes.Add(change);
            }
            else if (changed && before.CurrentValue != before.TargetValue)
            {
                // 写入未完全生效但保存值已变 仍可还原这次改过的偏好
                batch.Changes.Add(new ConfigurationPresetChange(before, after));
                if (undoBackend != null) undoBackend.SaveUndo(batch.Preset, batch.Changes);
            }
        }

        private ConfigurationPresetItem Read(ConfigurationPresetItem item, string target)
        {
            try { return backend.Read(item.Entry, item.GameId, item.GameName, target); }
            catch (Exception)
            {
                return new ConfigurationPresetItem(item.Entry, item.GameId, item.GameName, null, target,
                    ConfigurationPresetItemStatus.Skipped, ConfigurationPresetText.ReadFailed, -1);
            }
        }
    }

    internal static class ConfigurationPresetText
    {
        internal static string Text(string chinese, string english, string portuguese)
        {
            return Lang.Effective == Lang.Portuguese ? portuguese : Lang.Text(chinese, english);
        }

        internal static string ReadFailed { get { return Text("无法读取当前值", "Current value unavailable", "Valor atual indisponível"); } }
        internal static string WriteFailed { get { return Text("保存设置失败", "Could not save the setting", "Não foi possível salvar a configuração"); } }
        internal static string ReadbackFailed { get { return Text("无法确认新值", "Could not verify the new value", "Não foi possível verificar o novo valor"); } }
        internal static string RetryFailed { get { return Text("上次没有成功，将重试", "The last attempt failed and will be retried", "A última tentativa falhou e será repetida"); } }
        internal static string ManualEdit { get { return Text("应用后已被改动", "Changed since applying the preset", "Alterado após aplicar a predefinição"); } }
        internal static string PreviewChanged { get { return Text("预览后已被改动", "Changed since the preview", "Alterado após a prévia"); } }
        internal static string UndoStoreUnavailable { get { return Text("无法清除上次撤销记录", "Could not clear the previous undo record", "Não foi possível limpar o registro anterior de reversão"); } }
    }
}
