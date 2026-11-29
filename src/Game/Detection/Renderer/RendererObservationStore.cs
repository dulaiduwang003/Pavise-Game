using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace PaviseApp
{
    internal sealed class RendererObservationStore
    {
        private sealed class Record
        {
            internal string Id;

            internal string Exe;

            internal RendererFileStamp Stamp;

            internal long ObservedTicks;

            internal bool Validated;
            internal bool PresentProof;

            internal long CheckedTicks;
        }

        internal const string FileName = "Pavise.renderer-observations.dat";

        private const string Header = "PAVISE_RENDER_ACTIVITY_V1";

        private const int MaxRecords = 2048;

        private readonly object gate = new object();

        private bool closed;

        private readonly string path;

        private readonly Dictionary<string, Record> records = new Dictionary<string, Record>(StringComparer.OrdinalIgnoreCase);

        // 路径纠正时被取代的 exe 只当入口 不再作为这张卡片的渲染候选 旧版读取器按未知行跳过
        private readonly Dictionary<string, List<string>> entryOnly = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        private const int EntryOnlyPerProfile = 8;

        internal bool IsEntryOnly(string profileId, string executablePath)
        {
            lock (gate)
            {
                List<string> paths;
                if (profileId == null || string.IsNullOrEmpty(executablePath) || !entryOnly.TryGetValue(profileId, out paths)) return false;
                foreach (string known in paths) if (SamePath(known, executablePath)) return true;
                return false;
            }
        }

        // 新路径同时移出名单 名单满时丢最早的一条
        internal bool MarkEntryOnly(string profileId, string supersededPath, string rendererPath)
        {
            lock (gate)
            {
                if (closed || string.IsNullOrEmpty(profileId) || string.IsNullOrEmpty(supersededPath) || !Path.IsPathRooted(supersededPath)) return false;
                List<string> paths;
                if (!entryOnly.TryGetValue(profileId, out paths)) entryOnly[profileId] = paths = new List<string>();
                paths.RemoveAll(known => SamePath(known, supersededPath) || SamePath(known, rendererPath));
                paths.Add(supersededPath);
                while (paths.Count > EntryOnlyPerProfile) paths.RemoveAt(0);
                return Save(records);
            }
        }

        internal RendererObservationStore(string directory)
        {
            path = Path.Combine(directory, "Pavise.renderer-observations.dat");
            Load();
        }

        internal bool Close(int timeoutMs)
        {
            if (timeoutMs < 0 || Monitor.IsEntered(gate) || !Monitor.TryEnter(gate, timeoutMs))
            {
                return false;
            }
            try
            {
                closed = true;
                return true;
            }
            finally
            {
                Monitor.Exit(gate);
            }
        }

        internal bool Has(string profileId, string executablePath)
        { return HasEvidence(profileId, executablePath, true, false); }

        internal bool HasPresentProof(string profileId, string executablePath)
        { return HasEvidence(profileId, executablePath, true, true); }

        private bool HasEvidence(string profileId, string executablePath, bool mustBeValidated, bool mustHavePresentProof)
        {
            lock (gate)
            {
                Record value;
                return profileId != null && records.TryGetValue(profileId, out value) && SamePath(value.Exe, executablePath)
                    && (!mustBeValidated || value.Validated) && (!mustHavePresentProof || value.PresentProof);
            }
        }

        // 文件更新仅使核验标记失效 保留其历史渲染身份 文件消失后移除记录
        internal bool Knows(string profileId, string executablePath)
        { return HasEvidence(profileId, executablePath, false, false); }

        internal bool KnowsPresentProof(string profileId, string executablePath)
        { return HasEvidence(profileId, executablePath, false, true); }

        // 快速入场只认画面提交加 GPU 取证过的记录 驱动预写也接受旧的 GPU 记录 都当场核对文件戳 不等启动后的周期校验
        internal bool HasUnchangedPresentProof(string profileId, string executablePath)
        { return HasUnchanged(profileId, executablePath, true); }

        internal bool HasUnchangedRecord(string profileId, string executablePath)
        { return HasUnchanged(profileId, executablePath, false); }

        private bool HasUnchanged(string profileId, string executablePath, bool presentProof)
        {
            Record value;
            lock (gate)
            {
                if (closed || profileId == null || !records.TryGetValue(profileId, out value) || presentProof && !value.PresentProof
                    || !SamePath(value.Exe, executablePath))
                {
                    return false;
                }
            }
            RendererFileStamp current = RendererFileStamp.Read(executablePath);
            return current != null && value.Stamp.Same(current);
        }

        internal bool NeedsValidation(string profileId, string executablePath, long nowTicks)
        {
            lock (gate)
            {
                Record value;
                return !closed && profileId != null && records.TryGetValue(profileId, out value) && SamePath(value.Exe, executablePath) && (value.CheckedTicks == 0 || nowTicks < value.CheckedTicks || nowTicks - value.CheckedTicks >= TimeSpan.FromSeconds(5.0).Ticks);
            }
        }

        internal bool Validate(string profileId, string executablePath)
        {
            Record value;
            lock (gate)
            {
                if (closed || profileId == null || !records.TryGetValue(profileId, out value) || !SamePath(value.Exe, executablePath))
                {
                    return false;
                }
            }
            RendererFileStamp rendererFileStamp = RendererFileStamp.Read(executablePath);
            lock (gate)
            {
                Record value2;
                if (closed || !records.TryGetValue(profileId, out value2) || !object.ReferenceEquals(value, value2))
                {
                    return false;
                }
                bool validatedValue = rendererFileStamp != null && value.Stamp.Same(rendererFileStamp);
                bool validationChanged = value.Validated != validatedValue;
                value.Validated = validatedValue;
                value.CheckedTicks = DateTime.UtcNow.Ticks;
                // 文件仍在但内容已更新时保留记录 只是不再显示为已核验 确认文件消失才移除 盘符离线或目录暂时读不到时保留
                bool removed = rendererFileStamp == null && FileConfirmedGone(executablePath);
                if (removed)
                {
                    records.Remove(profileId);
                }
                return validationChanged || removed;
            }
        }

        // 盘符或共享根目录能访问而文件不在 才算真的删了 整个游戏目录被卸载也算
        private static bool FileConfirmedGone(string executablePath)
        {
            try
            {
                string root = Path.GetPathRoot(executablePath);
                return !string.IsNullOrEmpty(root) && Directory.Exists(root) && !File.Exists(executablePath);
            }
            catch
            {
                return false;
            }
        }

        internal bool RecordActivity(string profileId, string executablePath, RendererObservationEvidence evidence, double utilization, RendererFileStamp before)
        {
            return RecordActivityWithResult(profileId, executablePath, evidence, utilization, before) == RendererObservationWriteResult.Recorded;
        }

        internal RendererObservationWriteResult RecordActivityWithResult(string profileId, string executablePath, RendererObservationEvidence evidence, double utilization, RendererFileStamp before)
        {
            bool presentProof = evidence == RendererObservationEvidence.PresentAndGpu;
            double minimumGpu = presentProof ? RendererHandoffTracker.MinPresentGpu : 10.0;
            if (string.IsNullOrEmpty(profileId) || string.IsNullOrEmpty(executablePath)
                || (!presentProof && evidence != RendererObservationEvidence.Gpu3D)
                || double.IsNaN(utilization) || double.IsInfinity(utilization) || utilization < minimumGpu || before == null)
            {
                return RendererObservationWriteResult.InvalidEvidence;
            }
            lock (gate)
            {
                if (closed)
                {
                    return RendererObservationWriteResult.Closed;
                }
            }
            RendererFileStamp rendererFileStamp = RendererFileStamp.Read(executablePath);
            if (!before.Same(rendererFileStamp))
            {
                return RendererObservationWriteResult.FileChanged;
            }
            lock (gate)
            {
                if (closed)
                {
                    return RendererObservationWriteResult.Closed;
                }
                Record value;
                if (records.TryGetValue(profileId, out value) && SamePath(value.Exe, executablePath) && value.Stamp.Same(rendererFileStamp)
                    && (value.PresentProof || !presentProof))
                {
                    value.Validated = true;
                    value.CheckedTicks = DateTime.UtcNow.Ticks;
                    return RendererObservationWriteResult.Recorded;
                }
                Record record = new Record();
                record.Id = profileId;
                record.Exe = Path.GetFullPath(executablePath);
                record.Stamp = rendererFileStamp;
                record.ObservedTicks = DateTime.UtcNow.Ticks;
                record.Validated = true;
                record.PresentProof = presentProof;
                record.CheckedTicks = DateTime.UtcNow.Ticks;
                Record value2 = record;
                Dictionary<string, Record> dictionary = new Dictionary<string, Record>(records, StringComparer.OrdinalIgnoreCase);
                dictionary[profileId] = value2;
                if (dictionary.Count > 2048)
                {
                    Record record2 = null;
                    foreach (Record value3 in dictionary.Values)
                    {
                        if (record2 == null || value3.ObservedTicks < record2.ObservedTicks)
                        {
                            record2 = value3;
                        }
                    }
                    if (record2 != null)
                    {
                        dictionary.Remove(record2.Id);
                    }
                }
                if (!Save(dictionary))
                {
                    return RendererObservationWriteResult.SaveFailed;
                }
                records.Clear();
                foreach (KeyValuePair<string, Record> item in dictionary)
                {
                    records.Add(item.Key, item.Value);
                }
                return RendererObservationWriteResult.Recorded;
            }
        }

        internal void Forget(string profileId)
        {
            lock (gate)
            {
                if (!closed && profileId != null)
                {
                    records.Remove(profileId);
                }
            }
        }

        internal void Persist()
        {
            lock (gate)
            {
                Save(records);
            }
        }

        private bool Save(IDictionary<string, Record> values)
        {
            if (closed)
            {
                return false;
            }
            string sourceFileName = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (FileStream fileStream = new FileStream(sourceFileName, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    using (StreamWriter streamWriter = new StreamWriter(fileStream, new UTF8Encoding(false)))
                    {
                        streamWriter.WriteLine("PAVISE_RENDER_ACTIVITY_V1");
                        // 入口行写在前面 读取到记录上限停下时它们已经读完
                        foreach (KeyValuePair<string, List<string>> pair in entryOnly)
                            foreach (string entry in pair.Value)
                                streamWriter.WriteLine(B64(pair.Key) + "|" + B64(entry) + "|entry");
                        foreach (Record value in values.Values)
                        {
                            streamWriter.WriteLine(B64(value.Id) + "|" + B64(value.Exe) + "|" + value.Stamp.Length.ToString(CultureInfo.InvariantCulture) + "|" + value.Stamp.WriteTicks.ToString(CultureInfo.InvariantCulture) + "|" + value.ObservedTicks.ToString(CultureInfo.InvariantCulture)
                                + (value.PresentProof ? "|present+gpu3d" : "|gpu3d"));
                        }
                        streamWriter.Flush();
                        fileStream.Flush(true);
                    }
                }
                if (File.Exists(path))
                {
                    File.Replace(sourceFileName, path, null);
                }
                else
                {
                    File.Move(sourceFileName, path);
                }
                return true;
            }
            catch (Exception error)
            {
                Logger.LogFailure(Lang.T("lib.render.observation.failed"), error);
                return false;
            }
            finally
            {
                try
                {
                    if (File.Exists(sourceFileName))
                    {
                        File.Delete(sourceFileName);
                    }
                }
                catch
                {
                }
            }
        }

        private void Load()
        {
            try
            {
                FileInfo fileInfo = new FileInfo(path);
                if (!fileInfo.Exists || fileInfo.Length > 2097152)
                {
                    return;
                }
                using (StreamReader streamReader = new StreamReader(path, new UTF8Encoding(false, true)))
                {
                    if (streamReader.ReadLine() != "PAVISE_RENDER_ACTIVITY_V1")
                    {
                        return;
                    }
                    string line;
                    while ((line = streamReader.ReadLine()) != null && records.Count < 2048 && line.Length <= 32768)
                    {
                        string[] lineParts = line.Split('|');
                        if (lineParts.Length == 3 && lineParts[2] == "entry")
                        {
                            string profileId = Un64(lineParts[0]), entry = Un64(lineParts[1]);
                            if (string.IsNullOrWhiteSpace(profileId) || string.IsNullOrWhiteSpace(entry) || !Path.IsPathRooted(entry)) continue;
                            List<string> paths;
                            if (!entryOnly.TryGetValue(profileId, out paths)) entryOnly[profileId] = paths = new List<string>();
                            if (paths.Count < EntryOnlyPerProfile && !paths.Exists(known => SamePath(known, entry))) paths.Add(entry);
                            continue;
                        }
                        long result;
                        long result2;
                        long result3;
                        if (lineParts.Length == 6 && (lineParts[5] == "gpu3d" || lineParts[5] == "present+gpu3d")
                            && long.TryParse(lineParts[2], out result) && result > 0 && long.TryParse(lineParts[3], out result2) && result2 > 0 && long.TryParse(lineParts[4], out result3) && result3 > 0)
                        {
                            string executablePath = Un64(lineParts[0]);
                            string un64Result2 = Un64(lineParts[1]);
                            if (!string.IsNullOrWhiteSpace(executablePath) && !string.IsNullOrWhiteSpace(un64Result2) && Path.IsPathRooted(un64Result2) && SamePath(Path.GetFullPath(un64Result2), un64Result2))
                            {
                                records[executablePath] = new Record
                                {
                                    Id = executablePath,
                                    Exe = un64Result2,
                                    Stamp = new RendererFileStamp
                                    {
                                        Length = result,
                                        WriteTicks = result2
                                    },
                                    ObservedTicks = result3,
                                    PresentProof = lineParts[5] == "present+gpu3d"
                                };
                            }
                        }
                    }
                }
            }
            catch
            {
                records.Clear();
            }
        }

        private static string B64(string value)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
        }

        private static string Un64(string value)
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(value));
        }

        private static bool SamePath(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }
}
