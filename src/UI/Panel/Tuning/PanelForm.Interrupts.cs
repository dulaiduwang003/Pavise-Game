using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private IrqInventory irqInventory;
        private IrqObservation irqObservation;
        private IrqBench irqBench;
#if PAVISE_IRQ_CHECKS
        internal IrqBench IrqBenchForChecks;
#endif
        private IrqPlan irqPreview;
        private volatile bool irqCancel;
        private Thread irqWorker;
        private bool irqReading, irqObserving, irqConfirming, irqDrivers;
        private long irqJob;
        private string irqMessage, irqReadWarning, irqOverview;
        private Label irqStatus, irqTitle, irqIdentity, irqEvidence, irqHint, irqSelection, irqBadge;
        private ToolTip irqSelectionTip;
        private PillButton irqStart, irqReload, irqApply, irqRestore, irqSuggest;
        private TechListBox irqList;
        private TechListScrollHost irqHost;
        private IrqCoreGrid irqCores;
        private RoundPanel irqLeft, irqRight;
        private string irqSelectedId;
        private bool irqBinding;
        private int irqRecommended = -1;
        private string irqBenchState;
        private int irqBenchSegment, irqBenchSegments;

        private bool IrqWritable()
        {
            return !irqObserving && !irqReading && !IsDisposed && !Disposing && !RealExit && !runtimeShutdownBusy
                && auditBusy == 0 && wipeBusy == 0 && gameMode != null && gameMode.GameSessionToken >= 0;
        }

        private void ConfirmIrqPlan(IrqPlan plan, Func<bool> current)
        {
            if (irqConfirming) throw new InvalidOperationException("Confirmation pending");
            long token = gameMode.GameSessionToken;
            irqConfirming = true;
            irqPreview = null;
            try
            {
                IrqPolicy.Execute(plan, () => current() && IrqWritable() && token == gameMode.GameSessionToken, message =>
                    PaviseDialog.Confirm(this, Lang.T("nav.irq"), message, DlgKind.Warn));
                irqMessage = AutoText("配置回读一致。请手动重启，再观测实际中断落点。",
                    "Configuration read back. Restart manually and capture again to verify placement.");
                irqObservation = null;
                irqBench = null;
                irqBenchState = null;
            }
            finally
            {
                irqConfirming = false;
                RefreshIrqInventory();
            }
        }

        private void IrqChange(bool restore)
        {
            try
            {
                var device = irqList.SelectedItem as IrqEndpoint;
                if (device == null) return;
                ulong mask = restore ? 0 : IrqPolicy.Mask(irqCores.Selection(), CpuTopology.AllMask);
                ConfirmIrqPlan(IrqPolicy.Preview(device, mask, restore), () => true);
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { PaviseDialog.Warn(this, Lang.T("nav.irq"), error.Message); }
        }

        private void OnIrqActive(bool active)
        {
            if (!active) return;
            if (irqObserving) UpdateIrqState();
            else RefreshIrqInventory();
        }

        private void RefreshIrqInventory()
        {
            if (irqReading || irqObserving || IsDisposed || Disposing) return;
            irqReading = true;
            UpdateIrqState();
            ThreadPool.QueueUserWorkItem(delegate
            {
                IrqInventory inventory = null;
                string failure = null;
                try
                {
                    inventory = IrqInventory.Read();
                    foreach (var id in IrqPolicy.Store.PendingIds())
                        if (inventory.Find(id) == null)
                        {
                            failure = AutoText("设备离线，已保留备份。请重新连接后恢复 ", "Device offline. Reconnect to restore ") + id;
                            break;
                        }
                }
                catch (Exception e) { failure = e.Message; }
                PostIrq(delegate
                {
                    irqReading = false;
                    irqInventory = inventory;
                    irqReadWarning = failure;
                    BindIrqList();
                });
            });
        }

        private void PostIrq(Action work)
        {
            try
            {
                if (IsHandleCreated && !IsDisposed && !Disposing)
                    BeginInvoke((Action)delegate { if (!IsDisposed && !Disposing) work(); });
            }
            catch (InvalidOperationException) { }
        }

        private void StartIrqObservation(int seconds, IrqBench bench = null, bool fromMcp = false)
        {
            if (irqReading || irqObserving || irqConfirming || runtimeShutdownBusy || !IsHandleCreated)
                throw new InvalidOperationException(AutoText("请等待当前操作完成", "Wait for the current operation"));
            if (IrqBench.GameOpen) throw new InvalidOperationException(IrqBench.CloseGameFirst);
            if (!Native.IsElevated()) throw new InvalidOperationException(Lang.T("irqcheck.needadmin"));
            if (!IrqWritable())
                throw new InvalidOperationException(AutoText("请先结束对局或其他操作", "Finish the game or current operation first"));
            long session = gameMode.GameSessionToken;
            if (session < 0) throw new InvalidOperationException(AutoText("请先结束对局或其他操作", "Finish the game or current operation first"));
#if PAVISE_IRQ_CHECKS
            if (bench != null && IrqBenchForChecks != null)
                bench = IrqBenchForChecks;
#endif
            irqPreview = null;
            irqObservation = null;
            irqBench = null;
            irqBenchState = bench == null ? null : "starting";
            irqBenchSegment = 0;
            irqBenchSegments = bench == null ? 0 : bench.SegmentCount;
            irqCancel = false;
            irqObserving = true;
            long job = ++irqJob;
            irqMessage = bench == null ? IrqCollecting(seconds) : IrqBench.Title;
            BindIrqList();
            Func<bool> cancelled = () => irqCancel || session != gameMode.GameSessionToken;
            var worker = new Thread(() =>
            {
                IrqObservation result = null;
                string failure = null;
                bool stopped = false;
                try
                {
                    if (bench == null) result = IrqObservation.Capture(seconds, cancelled);
                    else
                    {
                        bench.Run(cancelled, (n, total) => PostIrq(delegate
                        {
                            if (job != irqJob || !irqObserving || irqCancel) return;
                            irqBenchState = "running";
                            irqBenchSegment = n;
                            irqMessage = IrqBench.Title + "  ·  DPC   " + n + " / " + total;
                            UpdateIrqState();
                        }));
                        result = bench.Latest;
                    }
                }
                catch (OperationCanceledException) { stopped = true; }
                catch (Exception e) { failure = e.Message; }
                PostIrq(delegate
                {
                    if (job != irqJob) return;
                    irqObserving = false;
                    if (stopped || cancelled())
                    {
                        stopped = true;
                        result = null;
                        failure = session != gameMode.GameSessionToken
                            ? AutoText("检测到游戏会话变化，测试已取消", "Game session changed. Test cancelled.")
                            : AutoText("观测已取消", "Cancelled");
                    }
                    if (bench != null && result == null)
                    {
                        if (string.IsNullOrEmpty(failure)) failure = Lang.Text("中断测试数据不完整", "Incomplete benchmark data");
                        if (irqBenchSegment > 0)
                            failure = Lang.Format("第 {0}/{1} 轮未完成 · {2}", "Run {0}/{1} did not finish · {2}",
                                irqBenchSegment, irqBenchSegments, failure);
                        if (stopped) Logger.Info(IrqBench.Title + " " + failure);
                        else Logger.Warn(IrqBench.Title + " " + failure);
                    }
                    irqObservation = result;
                    irqBench = result == null ? null : bench;
                    if (bench != null) irqBenchState = stopped ? "cancelled" : result == null ? "failed" : "completed";
                    if (irqBench != null) irqDrivers = true;
                    if (result != null) irqInventory = result.Inventory;
                    irqMessage = failure ?? (result == null ? "" : result.Problem);
                    if (irqBench != null && result.Complete) irqMessage = IrqBench.Title + " · " + AutoText("测试报告","Test report");
                    BindIrqList();
                    if (!fromMcp && bench != null && !RealExit && !runtimeShutdownBusy && Visible && curPage == pageIrq)
                    {
                        if (irqBench != null) PaviseDialog.Info(this, IrqBench.Title, irqBench.Summary());
                        else if (!stopped) PaviseDialog.Warn(this, IrqBench.Title, failure);
                    }
                });
            }) { IsBackground = true, Name = "Pavise.IRQ", Priority = ThreadPriority.Lowest };
            try { irqWorker = worker; worker.Start(); }
            catch (Exception e)
            {
                irqObserving = false;
                if (bench != null) irqBenchState = "failed";
                irqMessage = e.Message;
                UpdateIrqState();
                throw;
            }
        }

        private void StopIrqOnShutdown()
        {
            irqCancel = true;
            var worker = irqWorker;
            if (worker != null && worker.IsAlive && worker != Thread.CurrentThread)
                worker.Join(1500);
        }

        private string IrqCollecting(int seconds)
        {
            return AutoText("正在观测全机中断 · ", "Capturing system interrupts · ") + seconds + " s";
        }

        private void ShowIrqGuide()
        {
            string title = PanelText("中断测试教程", "Interrupt benchmark guide", "Guia do teste de interrupções");
            string body = PanelText(
                "先跑一轮\r\n退出游戏后点「中断测试」，约两分钟。保持全屏前台，Esc 可取消。完成后选择设备，查看核心负载和实测 ISR。DPC 按驱动统计，同一个驱动可能服务多个设备。\r\n\r\n"
                + "怎样选核\r\n设备运行正常时优先使用 Windows 默认策略。「采用建议」会选中本轮测试中较空闲的逻辑核。手动选核时避开持续忙碌的核心，以及游戏主线程和渲染线程使用的物理核心。数据不足或设备只读时，保持原设置。\r\n\r\n"
                + "怎样核验\r\n每次只改一台设备。点「预览分配」核对设备和 CPU，确认后手动重启，再用相同场景复测。有退步就点「恢复原值」，然后重启。",
                "Run a baseline\r\nClose your game and select Test IRQs. Keep the fullscreen test in the foreground for about two minutes. Press Esc to cancel. Then select a device and check CPU load and measured ISR activity. DPC activity is grouped by driver, and one driver may serve several devices.\r\n\r\n"
                + "Choose CPUs\r\nPrefer the Windows default policy when the device works normally. Use suggestion selects a quieter logical CPU from this run. For manual selection, avoid persistently busy cores and physical cores used by the game's main and render threads. Keep the current settings when evidence is insufficient or the device is read-only.\r\n\r\n"
                + "Verify the result\r\nChange one device at a time. Open Preview and verify the device and CPUs. Confirm, restart manually, then repeat the same workload. If performance gets worse, restore the original settings and restart.",
                "Meça primeiro\r\nFeche o jogo e selecione Testar IRQs. Mantenha o teste em tela cheia e em primeiro plano por cerca de dois minutos. Esc cancela. Depois selecione um dispositivo e confira a carga da CPU e a atividade ISR medida. A atividade DPC é agrupada por driver, e um driver pode atender vários dispositivos.\r\n\r\n"
                + "Escolha as CPUs\r\nPrefira a política padrão do Windows quando o dispositivo funcionar normalmente. Usar sugestão seleciona uma CPU lógica menos ocupada neste teste. Na seleção manual, evite núcleos com carga alta constante e os núcleos físicos usados pelas threads principal e de renderização do jogo. Mantenha a configuração atual se faltarem dados ou se o dispositivo for somente leitura.\r\n\r\n"
                + "Verifique o resultado\r\nAltere um dispositivo por vez. Abra Revisar e confira o dispositivo e as CPUs. Confirme, reinicie manualmente e repita a mesma carga de trabalho. Se o desempenho piorar, restaure os valores originais e reinicie.");
            PaviseDialog.Show(this, title, body, null, 560);
        }

        private void IrqObserveClick()
        {
            if (irqObserving) { irqCancel = true; return; }
            if (irqConfirming) return;
            try
            {
                bool confirmed;
                irqConfirming = true;
                try
                {
                    confirmed = PaviseDialog.Confirm(this, IrqBench.Title, AutoText(
                        "共 4 轮，约 2 分钟。每轮结束后测试窗口会关闭并自动进入下一轮，完成后显示报告。\r\n\r\n测试会在高负载下对比开关采集时的帧率和延迟，不会更改设备设置。请保持全屏前台，不要点击或按键。按 Esc 可取消。",
                        "Four runs take about two minutes. The window closes between runs and a report appears at the end.\r\n\r\nThe test compares frame rate and latency with capture off and on under high CPU and GPU load. Device settings stay unchanged. Keep it in the foreground without clicking or typing. Esc cancels."),
                        DlgKind.Warn, AutoText("开始", "Start"), Lang.T("dlg.cancel"));
                }
                finally { irqConfirming = false; }
                if (confirmed) StartIrqObservation(20, new IrqBench());
            }
            catch (Exception e) { irqMessage = e.Message; UpdateIrqState(); }
        }

        private void RememberIrqSelection()
        {
            var device=irqList.SelectedItem as IrqEndpoint;
            if (device!=null) irqSelectedId=device.Id;
            else if (irqList.SelectedItem is string) irqSelectedModule=(string)irqList.SelectedItem;
        }

        private static bool IrqMatches(string value, string filter)
        {
            return string.IsNullOrEmpty(filter) || (value!=null && value.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0);
        }

        private void BindIrqList()
        {
            var before=irqList.SelectedItem as IrqEndpoint;
            ulong pending=irqCores.Editable ? irqCores.Mask : 0;
            if (irqObservation==null || irqObservation.Grid.Drivers.Count==0) irqDrivers=false;
            irqBinding=true;
            irqList.BeginUpdate();
            try
            {
                // A device filter must never hide the driver's results after a test.
                if (irqSources.Index!=(irqDrivers ? 1 : 0) || irqObserving) irqSearch.Clear();
                irqSources.Index=irqDrivers ? 1 : 0;
                string filter=irqSearch.Text.Trim();
                irqList.Items.Clear();
                if (irqDrivers)
                {
                    var names=new List<string>(irqObservation.Grid.Drivers.Keys);
                    names.Sort((a,b)=>DriverCost(b).CompareTo(DriverCost(a)));
                    foreach (string name in names)
                        if (IrqMatches(name,filter))
                        {
                            int index=irqList.Items.Add(name);
                            if (name==irqSelectedModule) irqList.SelectedIndex=index;
                        }
                }
                else if (irqInventory!=null)
                {
                    var devices=new List<IrqEndpoint>(irqInventory.Devices);
                    devices.Sort((a,b)=>IrqRank(b).CompareTo(IrqRank(a)));
                    foreach (var d in devices)
                        if (IrqMatches(d.Description,filter) || IrqMatches(d.Image,filter) ||
                            IrqMatches(d.Device.Service,filter) || IrqMatches(d.Id,filter))
                        {
                            int index=irqList.Items.Add(d);
                            if (d.Id==irqSelectedId) irqList.SelectedIndex=index;
                        }
                }
                if (irqList.Items.Count>0 && irqList.SelectedIndex<0) irqList.SelectedIndex=0;
                RememberIrqSelection();
            }
            finally { irqList.EndUpdate(); irqBinding=false; }
            irqHost.SyncViewport();
            // Retain an unsaved mask only while filtering the very same inventory entry.
            UpdateIrqState(before!=null && ReferenceEquals(before,irqList.SelectedItem) ? pending : 0);
        }

        private long DriverCost(string name)
        {
            var counts = IrqCounts.Sum(irqObservation.Grid.Drivers[name]);
            return irqBench == null ? counts.IsrTicks + counts.DpcTicks : counts.DpcTicks;
        }

        private long IrqRank(IrqEndpoint device)
        {
            var r = irqObservation == null ? null : irqObservation.Evidence(device);
            return (device.Device.IsPinned ? 100000000L : 0) + (r == null ? 0 : r.Totals.Isr)
                + (IrqPolicy.CanManuallyAssign(device) ? 1 : 0);
        }

        private void UpdateIrqState(ulong pending=0)
        {
            string text = irqObserving || irqBenchState == "failed" || irqBenchState == "cancelled"
                ? irqMessage : irqReadWarning ?? irqMessage;
            if (irqReading) text = AutoText("正在读取设备…", "Reading devices…");
            if (string.IsNullOrEmpty(text) && irqObservation != null)
            {
                var counts = IrqCounts.Sum(irqObservation.Grid.Total);
                text = (irqObservation.FromBenchmark ? IrqBench.Title : AutoText("全机", "System")) +
                    "  " + irqObservation.FinishedUtc.ToLocalTime().ToString("HH:mm:ss") + " · " + irqObservation.Seconds.ToString("F1")
                    + " s    ISR " + counts.Isr.ToString("N0") + "    DPC " + counts.Dpc.ToString("N0") +
                    AutoText("    ·    设备行 DPC* 仅表示驱动关联", "    ·    DPC* is a driver association only");
            }
            if (string.IsNullOrEmpty(text)) text = IrqPolicyStore.Pending
                ? AutoText("有待核对的中断备份。重启后请观测实际落点，或选择设备恢复。", "Saved assignments. Capture after restart or select a device to restore.")
                : AutoText("支持的设备可直接手动选核。运行中断测试可查看分布和选核建议。",
                    "Pick CPUs directly for supported devices. Test IRQs to view activity and CPU suggestions.");
            irqOverview = text;
            irqEmpty.Visible = !irqReading && irqList.Items.Count==0;
            irqSources.Enabled = irqObservation!=null && irqObservation.Grid.Drivers.Count>0;
            irqSources.Invalidate();
            irqSearch.Enabled = !irqReading && !irqObserving;
            irqReport.Visible = irqBench!=null;
            irqMetrics.Enabled = irqObservation!=null;
            if (!irqMetrics.Enabled) irqMetrics.Index=0;
            irqMetrics.Invalidate();
            irqReload.Enabled = !irqObserving && !irqReading && !irqConfirming;
            irqStart.Enabled = !irqReading && !irqConfirming;
            irqStart.Text = irqObserving ? AutoText("取消观测", "Cancel") : AutoText("中断测试", "Test IRQs");
            LayoutIrq();
            UpdateIrqDetail(pending);
        }

        private void UpdateIrqDetail(ulong pending=0)
        {
            var device = irqList.SelectedItem as IrqEndpoint;
            var evidence = irqObservation == null ? null : irqObservation.Evidence(device);
            IrqCounts[] cells = evidence == null ? null : evidence.Cores;
            bool driver = irqDrivers && irqObservation != null && irqList.SelectedItem != null;
            if (driver) cells = irqObservation.Grid.Drivers[(string)irqList.SelectedItem];
            irqIdentity.Text = device == null ? driver ? (string)irqList.SelectedItem : Lang.T("nav.irq") : device.Description;
            irqEvidence.Text = device == null ? "" : string.IsNullOrEmpty(device.Image) ? device.Device.DriverVersion
                : string.IsNullOrEmpty(device.Device.DriverVersion) ? device.Image : device.Image + "   ·   " + device.Device.DriverVersion;
            irqBadge.Text = irqObserving ? AutoText("观测中", "Observing") : irqReading ? AutoText("读取中", "Reading")
                : irqObservation == null ? AutoText("未观测", "No capture")
                : !irqObservation.Complete ? AutoText("数据不完整", "Incomplete")
                : driver ? AutoText("驱动分布", "Driver") : irqObservation.FromBenchmark ? AutoText("台架实测", "Benchmark") : AutoText("全机观测", "System");
            irqBadge.ForeColor = irqObservation == null ? Theme.Dim : irqObservation.Complete ? Theme.Accent : Theme.Warning;
            irqHint.ForeColor = Theme.Dim;
            irqHint.Text = driver ? AutoText("驱动可能服务多个设备，不能凭驱动名确定中断来源。", "A module may serve more than one device.")
                : device == null ? AutoText("选择设备查看中断分布", "Select a device to see interrupt activity")
                : irqObservation != null ? AutoText("设备信息有变化，请重新观测。", "Device details changed. Capture again.")
                : AutoText("无需观测即可手动选核。请在对局外预览并确认。", "Pick CPUs without a capture. Preview and confirm outside a game.");
            bool isrKnown = cells!=null && (driver || evidence.Seen!=0);
            bool dpcKnown = cells!=null && (driver || evidence.DpcLinked);
            irqSymbol = IrqArt.Symbol(device);
            irqChip.Invalidate();
            irqStrip.Bind(cells,isrKnown,dpcKnown,driver,irqObservation==null ? 0 : irqObservation.Seconds);
            bool alert=!irqReading && !irqObserving && (!string.IsNullOrEmpty(irqReadWarning) ||
                (irqBench==null && !string.IsNullOrEmpty(irqMessage)) || (irqObservation!=null && !irqObservation.Complete));
            irqStrip.ShowChart=(isrKnown || dpcKnown) && !irqReading && !irqObserving && !alert;
            irqStatus.Text = irqOverview;
            if (!isrKnown && !dpcKnown && irqObservation!=null && !irqReading && !irqObserving && !alert)
                irqStatus.Text = device==null && !driver ? AutoText("选择设备查看中断分布","Select a device to see interrupt activity")
                    : AutoText("无法准确归属到此设备","Cannot attribute events to this device");
            irqStatus.ForeColor=alert ? Theme.Warning : Theme.Dim;
            irqStatus.Visible=!irqStrip.ShowChart;
            if (cells!=null)
            {
                var sums=IrqCounts.Sum(cells);
                if (!driver) irqHint.Text = evidence.Limitation ?? (isrKnown ?
                    AutoText("实测 ISR 核 ", "Observed ISR CPUs ") + InterruptCpuSet.FormatMask(evidence.Seen)
                    : AutoText("无法准确归属到此设备","Cannot attribute events to this device"));
                else
                {
                    irqEvidence.Text=AutoText("驱动视图仅供查看","Read-only driver view");
                    if (sums.Dpc>0) irqHint.Text="Max DPC "+(1000*IrqCounts.Milliseconds(sums.MaxDpcTicks)).ToString("F1")+
                        " μs    ≥ 500 μs   "+sums.LongDpc+"    ·    "+AutoText("驱动可能服务多个设备。","A module may serve multiple devices.");
                }
            }
            bool controlled = false, readable = true, editable = false;
            if (device != null)
            {
                try
                {
                    var backup = IrqPolicy.Store.Backup(device.Id);
                    controlled = backup != null;
                    if (controlled) irqHint.Text = irqObservation == null
                        ? AutoText("存在原配置备份。请在重启后观测核验，或恢复原值。", "Backup available. Verify after restart or restore.")
                        : irqObservation.Verify(device, backup);
                    else if (device.Device.IsPinned) irqHint.Text = AutoText("只读 · 设备已有外部分配策略。", "Read-only · a policy is already configured outside Pavise.") + (evidence == null ? "" : evidence.Limitation);
                    else if (!IrqPolicy.CanManuallyAssign(device)) irqHint.Text = AutoText("只读 · 多队列、受保护设备或资源信息不足。", "Read-only · multi-queue, protected or incomplete resources. ") +
                        (evidence == null ? "" : evidence.Limitation);
                    else if (GpuIrqCheck.OwnsOrUnknown(device.Id)) irqHint.Text =
                        AutoText("只读 · GPU 中断策略已接管该设备，或策略状态未知。", "Read-only · GPU interrupt policy controls this device or its status is unknown.");
                    else editable = true;
                }
                catch (Exception ex) { irqHint.Text = ex.Message; readable = false; }
            }
            if ((device != null && !editable) || (evidence != null && !string.IsNullOrEmpty(evidence.Limitation))) irqHint.ForeColor = Theme.Warning;
            if (irqReading || irqObserving) irqHint.Text = irqStatus.Text;
            irqRecommended = irqObservation==null ? -1 : irqObservation.Suggest(evidence);
            bool canEdit=editable && !irqObserving && !irqReading && !irqConfirming;
            irqCores.Bind(irqObservation==null ? null : irqObservation.Load,cells,isrKnown,dpcKnown,canEdit,
                device!=null && device.Device.IsPinned ? device.Device.Mask : canEdit ? pending : 0,driver,0,irqRecommended);
            irqRestore.Enabled = readable && controlled && !irqObserving && !irqReading && !irqConfirming;
            irqActionTitle.Text = irqRecommended>=0 ? AutoText("建议 CPU ","Suggested CPU ")+irqRecommended
                : irqCores.Editable ? AutoText("手动选核","Select CPUs") : driver ? AutoText("驱动视图仅供查看","Read-only driver view")
                : irqReading || irqObserving ? irqBadge.Text : AutoText("仅查看中断分布","Read-only interrupt view");
            irqActionTitle.ForeColor=irqRecommended>=0 ? Theme.Accent : Theme.Fg;
            irqActionDetail.Text = irqRecommended>=0 ? IrqSuggestionText()
                : irqCores.Editable ? AutoText("点击逻辑核可多选","Click one or more logical CPUs")
                : controlled ? AutoText("存在原配置备份","Original settings saved")
                : driver ? AutoText("切回设备以分配中断","Switch to Devices to assign CPUs") : irqHint.Text;
            string handlers=evidence==null ? "" : string.Join(", ",evidence.Handlers.ToArray());
            LayoutIrqEvidence();
            irqSelectionTip.SetToolTip(irqIdentity,irqIdentity.Text);
            irqSelectionTip.SetToolTip(irqEvidence,irqEvidence.Text);
            irqSelectionTip.SetToolTip(irqHint,irqHint.Text);
            irqSelectionTip.SetToolTip(irqBadge,irqOverview);
            irqSelectionTip.SetToolTip(irqStrip,irqStrip.AccessibleName+(handlers.Length>0 ? Environment.NewLine+handlers : ""));
            irqLegend.Invalidate();
            UpdateIrqSelection();
        }

        private void UpdateIrqSelection()
        {
            ulong mask=irqCores.Mask;
            irqApply.Enabled = irqCores.Editable && mask!=0 && mask!=CpuTopology.AllMask;
            irqApply.Kind = irqApply.Enabled ? BtnKind.Primary : BtnKind.Normal;
            irqClear.Visible = mask!=0 && irqCores.Editable;
            bool offer=irqCores.Editable && irqRecommended>=0 && mask!=(1UL<<irqRecommended);
            irqSuggest.Visible = offer;
            irqSuggest.Enabled = irqCores.Editable && irqRecommended>=0;
            int right=irqClear.Left-Theme.S(3);
            int room=right-irqSuggest.Right-Theme.S(3);
            int width=offer ? room : Theme.S(180);
            irqSelection.SetBounds(right-width,irqSelection.Top,width,irqSelection.Height);
            irqSelection.ForeColor = mask==0 ? Theme.Dim : mask==CpuTopology.AllMask ? Theme.Warning : Theme.Accent;
            string prefix = irqCores.Editable ? AutoText("已选  ", "Selected  ") : AutoText("已配置  ", "Configured  ");
            string text = mask==0 ? "" : prefix+"CPU "+InterruptCpuSet.FormatMask(mask);
            if (irqCores.Editable && mask != 0 && mask == CpuTopology.AllMask)
                text = AutoText("请选择部分逻辑核", "Select fewer than all CPUs");
            // Keep long, non-contiguous CPU sets intact for hover and screen readers.
            bool compact = mask != 0 && TextRenderer.MeasureText(text, irqSelection.Font, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width > irqSelection.ClientSize.Width;
            string summary=prefix+"CPU × "+CpuTopology.CountSetBits(mask);
            if (compact && TextRenderer.MeasureText(summary,irqSelection.Font).Width>irqSelection.Width)
                summary="CPU × "+CpuTopology.CountSetBits(mask);
            irqSelection.Text = compact ? summary : text;
            irqSelection.AccessibleDescription = compact ? text : null;
            irqLegend.Invalidate();
            irqSelectionTip.SetToolTip(irqSelection, compact ? text : null);
        }
    }
}
