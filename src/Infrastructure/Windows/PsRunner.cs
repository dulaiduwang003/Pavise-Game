using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace PaviseApp
{
    internal static class PsRunner
    {
        public static bool Run(string script, string label, int timeoutMs, out string stdout)
        {
            return Run(script, label, timeoutMs, null, out stdout);
        }

        public static bool Run(string script, string label, int timeoutMs, IDictionary<string, string> args, out string stdout)
        {
            string failure;
            bool runCoreSucceeded = RunCore(script, label, timeoutMs, args, out stdout, out failure);
            if (!runCoreSucceeded)
            {
                Logger.Info(failure);
            }
            return runCoreSucceeded;
        }

        internal static bool RunWithFailure(string script, string label, int timeoutMs, out string stdout, out string failure)
        {
            return RunCore(script, label, timeoutMs, null, out stdout, out failure);
        }

        private const int JobObjectExtendedLimitInformation = 9;
        private const uint JobObjectLimitKillOnJobClose = 0x2000u;

        [StructLayout(LayoutKind.Sequential)]
        private struct BasicLimits
        {
            internal long ProcessTime, JobTime;
            internal uint Flags;
            internal UIntPtr MinimumWorkingSet, MaximumWorkingSet;
            internal uint ActiveProcesses;
            internal UIntPtr Affinity;
            internal uint Priority, Scheduling;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ExtendedLimits
        {
            internal BasicLimits Basic;
            internal ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
            internal UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr security, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref ExtendedLimits info, uint length);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateJobObject(IntPtr job, uint exitCode);

        private static readonly object ownerGate = new object();
        private sealed class ScriptOwner
        {
            internal Process Process;
            internal IntPtr Job;
            internal readonly PipeCapture Output = new PipeCapture(), Error = new PipeCapture();
        }
        internal const int OutputCaptureLimit = 65536;
        private sealed class PipeCapture
        {
            internal readonly object Gate = new object();
            internal readonly StringBuilder Text = new StringBuilder();
            internal int Ended, Failed, Overflow;
            internal bool Capture = true;
            internal void StopCapture() { lock (Gate) { Capture = false; Text.Clear(); } }
        }
        private static void StartDrain(StreamReader reader, PipeCapture state)
        {
            Task.Factory.StartNew(delegate
            {
                // 使用有界缓冲区将继承管道读取到 EOF 超时后也继续排空
                char[] chunk = new char[4096];
                try
                {
                    int length;
                    while ((length = reader.Read(chunk, 0, chunk.Length)) != 0)
                    {
                        lock (state.Gate)
                        {
                            if (!state.Capture) continue;
                            int take = Math.Min(length, OutputCaptureLimit - state.Text.Length);
                            if (take > 0) state.Text.Append(chunk, 0, take);
                            if (take != length) { state.Overflow = 1; state.Capture = false; }
                        }
                    }
                    Interlocked.Exchange(ref state.Ended, 1);
                }
                catch { Interlocked.Exchange(ref state.Failed, 1); }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        private static ScriptOwner ownedProcess;
        private static bool runnerBusy;

        private static IntPtr CreateKillOnCloseJob()
        {
            IntPtr job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero) return IntPtr.Zero;
            var limits = new ExtendedLimits();
            limits.Basic.Flags = JobObjectLimitKillOnJobClose;
            if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf(typeof(ExtendedLimits))))
            {
                Native.CloseHandle(job);
                return IntPtr.Zero;
            }
            return job;
        }

        private static bool DrainDone(ScriptOwner owner)
        {
            bool outputDone = Volatile.Read(ref owner.Output.Ended) != 0 || Volatile.Read(ref owner.Output.Failed) != 0;
            bool errorDone = Volatile.Read(ref owner.Error.Ended) != 0 || Volatile.Read(ref owner.Error.Failed) != 0;
            return outputDone && errorDone;
        }

        private static void TerminateAndDrain(ScriptOwner owner)
        {
            if (owner == null) return;
            owner.Output.StopCapture();
            owner.Error.StopCapture();
            IntPtr job = owner.Job;
            owner.Job = IntPtr.Zero;
            if (job != IntPtr.Zero)
            {
                try { TerminateJobObject(job, 1u); } catch { }
                try { Native.CloseHandle(job); } catch { }
            }
            if (owner.Process != null)
            {
                try { if (!owner.Process.HasExited) owner.Process.Kill(); } catch { }
                try { owner.Process.WaitForExit(3000); } catch { }
            }
            SpinWait.SpinUntil(() => DrainDone(owner), 3000);
        }

        private static bool ReleaseExitedOwnerLocked()
        {
            if (ownedProcess == null) return true;
            try { if (!ownedProcess.Process.HasExited) return false; }
            catch { return false; }
            // 继承管道可能比父进程存活更久 两个读取者都完成读取后才释放运行器
            if (!DrainDone(ownedProcess)) return false;
            IntPtr job = ownedProcess.Job;
            ownedProcess.Job = IntPtr.Zero;
            if (job != IntPtr.Zero) { try { Native.CloseHandle(job); } catch { } }
            Process exited = ownedProcess.Process;
            ownedProcess = null;
            try { exited.Dispose(); } catch { }
            return true;
        }

        private static bool RunCore(string script, string label, int timeoutMs, IDictionary<string, string> args, out string stdout, out string failure)
        {
            stdout = "";
            failure = "";
            lock (ownerGate)
            {
                if (runnerBusy || !ReleaseExitedOwnerLocked())
                {
                    failure = label + ": previous PowerShell operation still owns the runner";
                    return false;
                }
                runnerBusy = true;
            }
            try { return RunOwned(script, label, timeoutMs, args, out stdout, out failure); }
            finally
            {
                lock (ownerGate)
                {
                    // 超时不能证明恢复完成 保留所有权直到进程退出
                    ReleaseExitedOwnerLocked();
                    runnerBusy = false;
                }
            }
        }

        private static bool RunOwned(string script, string label, int timeoutMs, IDictionary<string, string> args, out string stdout, out string failure)
        {
            stdout = "";
            failure = "";
            ScriptOwner owner = null;
            try
            {
                string command = "[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)\r\n$OutputEncoding = [Console]::OutputEncoding\r\n$ProgressPreference = 'SilentlyContinue'\r\n" + (script ?? "") + "\r\nif (!$?) { exit 1 }\r\n";
                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(command));
                ProcessStartInfo start = new ProcessStartInfo();
                // 按名字启动会先搜程序目录 模块也会从用户文档目录自动加载 管理员进程只用系统路径
                string system = Environment.SystemDirectory;
                start.FileName = Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe");
                start.WorkingDirectory = system;
                string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                start.EnvironmentVariables["PSModulePath"] = Path.Combine(system, "WindowsPowerShell", "v1.0", "Modules")
                    + (string.IsNullOrEmpty(programFiles) ? "" : ";" + Path.Combine(programFiles, "WindowsPowerShell", "Modules"));
                start.Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -OutputFormat Text -Command \"& ([ScriptBlock]::Create([Text.Encoding]::Unicode.GetString([Convert]::FromBase64String('" + encoded + "'))))\"";
                start.UseShellExecute = false;
                start.RedirectStandardOutput = true;
                start.RedirectStandardError = true;
                start.CreateNoWindow = true;
                start.WindowStyle = ProcessWindowStyle.Hidden;
                start.StandardOutputEncoding = new UTF8Encoding(false);
                start.StandardErrorEncoding = new UTF8Encoding(false);
                if (args != null)
                    foreach (KeyValuePair<string, string> arg in args)
                        start.EnvironmentVariables[arg.Key] = arg.Value ?? "";
                IntPtr job = CreateKillOnCloseJob();
                Process process = Process.Start(start);
                if (process == null)
                {
                    if (job != IntPtr.Zero) { try { Native.CloseHandle(job); } catch { } }
                    failure = label + ": PowerShell process was not created";
                    return false;
                }
                if (job != IntPtr.Zero && !AssignProcessToJobObject(job, process.Handle))
                {
                    try { Native.CloseHandle(job); } catch { }
                    job = IntPtr.Zero;
                }
                owner = new ScriptOwner { Process = process, Job = job };
                lock (ownerGate) ownedProcess = owner;
                StartDrain(process.StandardOutput, owner.Output);
                StartDrain(process.StandardError, owner.Error);
                if (!process.WaitForExit(timeoutMs))
                {
                    TerminateAndDrain(owner);
                    failure = label + Lang.T("log.psrunner.1") + timeoutMs + "ms; process terminated";
                    return false;
                }
                // 父进程退出后 WaitForExit() 仍可能等待继承管道而阻塞 避免使用会排空管道的重载
                if (!SpinWait.SpinUntil(() => DrainDone(owner), 3000))
                {
                    TerminateAndDrain(owner);
                    failure = label + ": PowerShell output did not complete after exit";
                    return false;
                }
                if (Volatile.Read(ref owner.Output.Failed) != 0 || Volatile.Read(ref owner.Error.Failed) != 0)
                { failure = label + ": PowerShell output reader failed"; return false; }
                if (Volatile.Read(ref owner.Output.Overflow) != 0 || Volatile.Read(ref owner.Error.Overflow) != 0)
                { failure = label + ": PowerShell output exceeded capture limit"; return false; }
                lock (owner.Output.Gate) stdout = owner.Output.Text.ToString();
                if (process.ExitCode != 0)
                {
                    string error;
                    lock (owner.Error.Gate) error = owner.Error.Text.ToString().Trim();
                    failure = label + Lang.T("log.psrunner.2") + process.ExitCode + " " + NormalizeError(error);
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                TerminateAndDrain(owner);
                failure = label + Lang.T("log.psrunner.3") + NormalizeError(ex.Message);
                return false;
            }
            finally
            {
                if (owner != null)
                {
                    owner.Output.StopCapture();
                    owner.Error.StopCapture();
                    IntPtr job = owner.Job;
                    owner.Job = IntPtr.Zero;
                    if (job != IntPtr.Zero) { try { Native.CloseHandle(job); } catch { } }
                }
            }
        }
        internal static string NormalizeError(string text)
        {
            text = (text ?? "").Replace("#< CLIXML", "").Trim();
            int matchIndex = text.IndexOf("<Objs", StringComparison.Ordinal);
            if (matchIndex >= 0)
            {
                int matchIndex2 = text.IndexOf("</Objs>", matchIndex, StringComparison.Ordinal);
                if (matchIndex2 < 0)
                {
                    return "Unrecognized PowerShell error output";
                }
                try
                {
                    XmlReaderSettings xmlReaderSettings = new XmlReaderSettings();
                    xmlReaderSettings.DtdProcessing = DtdProcessing.Prohibit;
                    xmlReaderSettings.XmlResolver = null;
                    XmlReaderSettings settings = xmlReaderSettings;
                    XmlDocument xmlDocument = new XmlDocument();
                    xmlDocument.XmlResolver = null;
                    XmlDocument xmlDocument2 = xmlDocument;
                    using (StringReader input = new StringReader(text.Substring(matchIndex, matchIndex2 + 7 - matchIndex)))
                    {
                        using (XmlReader reader = XmlReader.Create(input, settings))
                        {
                            xmlDocument2.Load(reader);
                        }
                    }
                    StringBuilder stringBuilder = new StringBuilder(text.Substring(0, matchIndex));
                    foreach (XmlNode item in xmlDocument2.GetElementsByTagName("S"))
                    {
                        XmlAttribute xmlAttribute = ((item.Attributes == null) ? null : item.Attributes["S"]);
                        if (xmlAttribute != null && (xmlAttribute.Value == "Error" || xmlAttribute.Value == "Warning"))
                        {
                            stringBuilder.Append(' ').Append(Regex.Replace(item.InnerText, "_x([0-9a-fA-F]{4})_", (Match match) => ((char)Convert.ToInt32(match.Groups[1].Value, 16)).ToString()));
                        }
                    }
                    stringBuilder.Append(' ').Append(text.Substring(matchIndex2 + 7));
                    text = stringBuilder.ToString();
                }
                catch (XmlException)
                {
                    return "Unrecognized PowerShell error output";
                }
            }
            text = Regex.Replace(text, "\\s+", " ").Trim();
            if (text.Length > 2000)
            {
                return text.Substring(0, 2000) + "…";
            }
            return text;
        }
    }
}
