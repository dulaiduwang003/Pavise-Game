using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private IrqInventory irqInventory;
        private IrqPlan irqPreview;
        private bool irqReading, irqConfirming, irqRestarting;
        // 写入后重启设备的进度 restarting restarted not-applied restore-deferred 给 MCP 查询
        private string irqRestartState;
        private string irqMessage, irqReadWarning, irqOverview;
        private Label irqStatus, irqTitle, irqIdentity, irqEvidence, irqHint, irqSelection, irqBadge;
        private ToolTip irqSelectionTip;
        private PillButton irqReload, irqApply, irqRestore;
        private TechListBox irqList;
        private TechListScrollHost irqHost;
        private IrqCoreGrid irqCores;
        private RoundPanel irqLeft, irqRight;
        private string irqSelectedId;
        private bool irqBinding;

        private bool IrqWritable()
        {
            return !irqReading && !irqRestarting && !IsDisposed && !Disposing && !RealExit && !runtimeShutdownBusy
                && auditBusy == 0 && wipeBusy == 0 && gameMode != null && gameMode.GameSessionToken >= 0;
        }

        // 点「应用分配」或 MCP 调用即执行 设备重启说明在教程和 MCP 预览里
        private void ApplyIrqPlan(IrqPlan plan, Func<bool> current)
        {
            if (irqConfirming || irqRestarting) throw new InvalidOperationException("Apply pending");
            long token = gameMode.GameSessionToken;
            irqConfirming = true;
            irqPreview = null;
            try
            {
                IrqPolicy.Execute(plan, () => current() && IrqWritable() && token == gameMode.GameSessionToken, message => true);
                RestartIrqDevice(plan);
            }
            finally
            {
                irqConfirming = false;
                if (!irqRestarting) RefreshIrqInventory();
            }
        }

        // 写入已回读一致 重启这台设备让新分配立即生效
        // 设备无法立即重启时自动恢复原值 不留待重启生效的改动 也不要求用户重启电脑
        private void RestartIrqDevice(IrqPlan plan)
        {
            string id = plan.Endpoint.Id, name = plan.Endpoint.Description;
            bool restore = plan.Restore;
            IrqBackup backup = plan.Backup;
            string boot = BootSessionIdentity.Read();
            IrqDeviceRestart.Forget(id);
            irqRestarting = true;
            irqRestartState = "restarting";
            irqMessage = AutoText("配置回读一致，正在重启设备…", "Configuration read back. Restarting the device…");
            UpdateIrqState();
            var worker = new Thread(() =>
            {
                string detail;
                IrqRestartResult result;
                try { result = IrqDeviceRestart.Restart(id, out detail); }
                catch (Exception e) { result = IrqRestartResult.Failed; detail = e.Message; }
                bool applied = result == IrqRestartResult.Restarted;
                string rollback = null;
                if (applied && !restore && boot == BootSessionIdentity.Read())
                    IrqDeviceRestart.MarkApplied(backup, boot);
                else if (!applied && !restore)
                {
                    // 新分配没能立即生效 改回原值 设备继续按原配置运行
                    try { IrqPolicy.Exclusive(delegate { IrqPolicy.Store.Change(backup, true); return true; }); }
                    catch (Exception e) { rollback = e.Message; }
                }
                if (applied)
                    Logger.Info(Logger.Format("设备中断 {0} | 设备已重启，正在刷新中断资源", "IRQ {0} | Device restarted, refreshing interrupt resources", name));
                else
                    Logger.Warn(Logger.Format("设备中断 {0} | 设备无法立即重启 {1} {2}，{3}", "IRQ {0} | Device could not restart now {1} {2}; {3}", name, result, detail,
                        restore ? Logger.Text("原值已写回，设备下次启动时生效", "original values written back for the next device start")
                        : rollback == null ? Logger.Text("已自动恢复原值", "original values restored automatically")
                        : Logger.Text("自动恢复原值失败 ", "automatic restore failed ") + rollback));
                PostIrq(delegate
                {
                    irqRestarting = false;
                    irqRestartState = applied ? "restarted" : restore ? "restore-deferred" : "not-applied";
                    if (applied && !restore)
                        irqMessage = AutoText("设备已重启。请查看当前的中断分配。", "Device restarted. Check its current interrupt assignment.");
                    else if (applied)
                        irqMessage = AutoText("已恢复原值并立即生效。", "Original settings restored and active.");
                    else if (restore)
                        irqMessage = AutoText("已恢复原值。设备暂时无法重新启动，原分配会在它下次启动时生效。",
                            "Original settings restored. The device could not restart now, so they apply the next time it starts.");
                    else if (rollback == null)
                        irqMessage = AutoText("这台设备当前无法立即应用新分配，已自动恢复原值，没有做任何更改。",
                            "This device cannot apply a new assignment right now. The original settings were restored automatically and nothing changed.");
                    else
                        irqMessage = AutoText("新分配没能立即生效，自动恢复原值也未完成，请点「恢复原值」。",
                            "The new assignment did not take effect and the automatic restore did not finish. Select Restore.") + "  " + rollback;
                    RefreshIrqInventory();
                });
            }) { IsBackground = true, Name = "Pavise.IRQ.Restart" };
            try { worker.Start(); }
            catch
            {
                irqRestarting = false;
                irqRestartState = "failed";
                throw;
            }
        }

        // 已有备份的设备按注册表回读说明当前状态
        internal static string IrqAssignmentState(IrqEndpoint device, IrqBackup backup)
        {
            if (device == null || backup == null) return null;
            if (!backup.Matches(device)) return "device-changed";
            if (!IrqPolicyValues.Pin(backup.Target).Same(IrqPolicy.Store.Read(device.Id))) return "external-change";
            string boot = BootSessionIdentity.Read();
            var reboot = BootSessionIdentity.Compare(backup.Boot, boot);
            if (reboot == IrqRebootState.Unknown) return "unknown-boot";
            if (reboot == IrqRebootState.AwaitingReboot && !IrqDeviceRestart.Applied(backup, boot)) return "not-active";
            bool network = device.Device.Kind == IrqDeviceKind.Network;
            if (!device.Exclusive || device.Lines != 1 || device.MultiMessageRisk || device.Assigned == 0)
                return network ? "network-unverified" : "resource-unverified";
            if ((device.Assigned & ~backup.Target) != 0) return network ? "network-mismatch" : "resource-mismatch";
            return "active";
        }

        private static string IrqAssignmentText(string state, ulong target)
        {
            switch (state)
            {
                case "active": return AutoText("已分配 · 中断资源在所选范围内 · CPU ", "Assigned · interrupt within selection · CPU ") + InterruptCpuSet.FormatMask(target);
                case "not-active": return AutoText("已写入，尚未生效", "Written, not active yet");
                case "network-unverified":
                case "resource-unverified": return AutoText("无法核实设备仍独占单条中断，可恢复原值。", "Single exclusive interrupt unverified. You can restore the original settings.");
                case "network-mismatch":
                case "resource-mismatch": return AutoText("设备的中断分配超出所选 CPU 范围，可恢复原值。", "Interrupts extend beyond the selected CPUs. You can restore the original settings.");
                case "external-change": return AutoText("配置已由外部更改，可恢复原值", "Changed outside Pavise. You can restore the original settings.");
                case "unknown-boot": return AutoText("启动标识未知，可恢复原值", "Unknown boot identity. You can restore the original settings.");
                default: return AutoText("配置或驱动变化，可恢复原值", "Configuration or driver changed. You can restore the original settings.");
            }
        }

        private void IrqChange(bool restore)
        {
            try
            {
                var device = irqList.SelectedItem as IrqEndpoint;
                if (device == null) return;
                ulong mask = restore ? 0 : IrqPolicy.Mask(irqCores.Selection(), CpuTopology.AllMask);
                ApplyIrqPlan(IrqPolicy.Preview(device, mask, restore), () => true);
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { PaviseDialog.Warn(this, Lang.T("nav.irq"), error.Message); }
        }

        private void OnIrqActive(bool active)
        {
            if (active) RefreshIrqInventory();
        }

        private void RefreshIrqInventory()
        {
            if (irqReading || irqRestarting || IsDisposed || Disposing) return;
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

        private void ShowIrqGuide()
        {
            string title = PanelText("设备中断教程", "Device interrupts guide", "Guia de interrupções de dispositivos");
            string body = PanelText(
                "怎样选核\r\n设备运行正常时优先使用 Windows 默认策略。手动选核时避开持续忙碌的核心，以及游戏主线程和渲染线程使用的物理核心。支持的 PCI/PCIe 显卡、网卡、USB 主控、声卡、音频控制器、视频采集卡和串并口须独占单条中断。设备名称下方会显示只读原因。\r\n\r\n"
                + "怎样分配\r\n在对局外操作，每次只改一台设备。选择逻辑核后点「应用分配」，Pavise 会写入并回读配置，再重启这台设备。网卡会短暂断网，显卡会黑屏几秒，USB 控制器可能短暂失去键鼠。设备无法立即重启时会自动恢复原值。\r\n\r\n"
                + "怎样撤回\r\n分配超出所选范围、无法核实或设备异常时，选择这台设备点「恢复原值」。",
                "Choose CPUs\r\nPrefer the Windows default policy when the device works normally. Avoid busy cores and physical cores used by the game's main and render threads. Supported PCI/PCIe graphics and network adapters, USB hosts, audio devices, video capture cards and serial or parallel ports require a single exclusive interrupt. The reason for read-only status appears below the device name.\r\n\r\n"
                + "Assign\r\nOutside games, change one device at a time. Select CPUs and select Apply. Pavise writes and reads back the settings, then restarts that device. A network adapter briefly disconnects, a GPU blanks the screen for a few seconds and a USB controller may briefly disconnect the keyboard and mouse. If the device cannot restart right away, the original settings are restored automatically.\r\n\r\n"
                + "Undo\r\nSelect Restore if the assignment falls outside the chosen CPUs, cannot be verified or causes problems.",
                "Escolha as CPUs\r\nPrefira a política padrão do Windows quando o dispositivo funcionar normalmente. Evite núcleos ocupados e os núcleos físicos usados pelas threads principal e de renderização do jogo. Dispositivos PCI/PCIe compatíveis exigem uma única interrupção exclusiva. Isso inclui placas de vídeo, rede, som e captura de vídeo, controladores de áudio e de host USB e portas seriais e paralelas. O motivo do modo somente leitura aparece abaixo do nome do dispositivo.\r\n\r\n"
                + "Atribua\r\nFora dos jogos, altere um dispositivo por vez. Selecione as CPUs e toque em Aplicar. O Pavise grava e confere a configuração e reinicia o dispositivo. A placa de rede perde a conexão por instantes, a GPU deixa a tela preta por alguns segundos e o controlador USB pode desconectar o teclado e o mouse por um momento. Se o dispositivo não puder reiniciar na hora, os valores originais são restaurados automaticamente.\r\n\r\n"
                + "Desfaça\r\nToque em Restaurar se a atribuição ficar fora das CPUs escolhidas, não puder ser confirmada ou causar problemas.");
            PaviseDialog.Show(this, title, body, null, 560);
        }

        private void RememberIrqSelection()
        {
            var device=irqList.SelectedItem as IrqEndpoint;
            if (device!=null) irqSelectedId=device.Id;
        }

        private static bool IrqMatches(string value, string filter)
        {
            return string.IsNullOrEmpty(filter) || (value!=null && value.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0);
        }

        private void BindIrqList()
        {
            var before=irqList.SelectedItem as IrqEndpoint;
            ulong pending=irqCores.Editable ? irqCores.Mask : 0;
            irqBinding=true;
            irqList.BeginUpdate();
            try
            {
                string filter=irqSearch.Text.Trim();
                irqList.Items.Clear();
                if (irqInventory!=null)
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

        private static int IrqRank(IrqEndpoint device)
        {
            return (device.Device.IsPinned ? 2 : 0) + (IrqPolicy.CanManuallyAssign(device) ? 1 : 0);
        }

        private void UpdateIrqState(ulong pending=0)
        {
            string text = irqReadWarning ?? irqMessage;
            if (irqReading) text = AutoText("正在读取设备…", "Reading devices…");
            if (string.IsNullOrEmpty(text)) text = IrqPolicyStore.Pending
                ? AutoText("Pavise 已为部分设备保存原配置。仅这些设备可以恢复原值。", "Only devices with settings saved by Pavise can be restored.")
                : AutoText("请在对局外操作。点击「应用分配」会立即重启所选设备。", "Use outside games. Apply immediately restarts the selected device.");
            irqOverview = text;
            irqEmpty.Visible = !irqReading && irqList.Items.Count==0;
            irqSearch.Enabled = !irqReading;
            irqReload.Enabled = !irqReading && !irqConfirming && !irqRestarting;
            LayoutIrq();
            UpdateIrqDetail(pending);
        }

        private void UpdateIrqDetail(ulong pending=0)
        {
            var device = irqList.SelectedItem as IrqEndpoint;
            irqIdentity.Text = device == null ? Lang.T("nav.irq") : device.Description;
            irqEvidence.Text = device == null ? "" : string.IsNullOrEmpty(device.Image) ? device.Device.DriverVersion
                : string.IsNullOrEmpty(device.Device.DriverVersion) ? device.Image : device.Image + "   ·   " + device.Device.DriverVersion;
            irqHint.ForeColor = Theme.Dim;
            irqHint.Text = device == null ? AutoText("选择设备查看中断分配", "Select a device to see its interrupt assignment")
                : AutoText("选择逻辑核后点「应用分配」。请在对局外操作。", "Pick CPUs, then select Apply. Use it outside games.");
            irqSymbol = IrqArt.Symbol(device);
            irqChip.Invalidate();
            bool alert = !irqReading && (!string.IsNullOrEmpty(irqReadWarning) ||
                (!string.IsNullOrEmpty(irqMessage) && irqRestartState != "restarted"));
            irqStatus.Text = irqOverview;
            irqStatus.ForeColor = alert ? Theme.Warning : Theme.Dim;
            bool controlled = false, readable = true, editable = false;
            string state = null;
            if (device != null)
            {
                try
                {
                    var backup = IrqPolicy.Store.Backup(device.Id);
                    controlled = backup != null;
                    if (controlled)
                    {
                        state = IrqAssignmentState(device, backup);
                        irqHint.Text = IrqAssignmentText(state, backup.Target);
                    }
                    else
                    {
                        var block = IrqPolicy.ManualBlock(device);
                        editable = block == IrqAssignmentBlock.None;
                        if (!editable) irqHint.Text = IrqPolicy.BlockText(block, device);
                        else if (device.Device.Kind == IrqDeviceKind.Network)
                            irqHint.Text = AutoText("请选择逻辑核。应用分配会重启网卡，网络将短暂断开。",
                                "Select CPUs. Applying restarts the adapter and briefly disconnects the network.");
                    }
                }
                catch (Exception ex) { irqHint.Text = ex.Message; readable = false; }
            }
            if (state == "active") irqHint.ForeColor = Theme.Accent;
            else if (device != null && !editable) irqHint.ForeColor = Theme.Warning;
            irqBadge.Text = irqReading ? AutoText("读取中", "Reading") : irqRestarting ? AutoText("重启中", "Restarting")
                : device == null ? "" : controlled ? AutoText("已分配", "Assigned") : device.Device.IsPinned ? AutoText("外部策略", "External")
                : editable ? AutoText("默认", "Default") : AutoText("只读", "Read-only");
            irqBadge.ForeColor = state == "active" ? Theme.Accent : controlled || (device != null && !editable) ? Theme.Warning : Theme.Dim;
            if (irqReading || irqRestarting) irqHint.Text = irqStatus.Text;
            bool canEdit=editable && !irqReading && !irqConfirming && !irqRestarting;
            irqCores.Bind(IrqProcessorTimes.Count(),canEdit,
                device!=null && device.Device.IsPinned ? device.Device.Mask : canEdit ? pending : 0);
            irqRestore.Enabled = readable && controlled && !irqReading && !irqConfirming && !irqRestarting;
            irqActionTitle.Text = irqCores.Editable ? AutoText("手动选核","Select CPUs")
                : irqReading || irqRestarting ? irqBadge.Text : AutoText("当前分配","Current assignment");
            irqActionTitle.ForeColor=Theme.Fg;
            bool canChange = device != null && (irqCores.Editable || irqRestore.Enabled);
            irqActionDetail.Text = canChange ? IrqPolicy.RestartEffect(device.Device.Kind, irqRestore.Enabled)
                : controlled ? AutoText("存在原配置备份","Original settings saved") : irqHint.Text;
            irqActionDetail.ForeColor = canChange ? Theme.Warning : Theme.Dim;
            LayoutIrqEvidence();
            irqSelectionTip.SetToolTip(irqIdentity,irqIdentity.Text);
            irqSelectionTip.SetToolTip(irqEvidence,irqEvidence.Text);
            irqSelectionTip.SetToolTip(irqHint,irqHint.Text);
            irqSelectionTip.SetToolTip(irqActionDetail,irqActionDetail.Text);
            irqSelectionTip.SetToolTip(irqBadge,irqOverview);
            irqSelectionTip.SetToolTip(irqStatus,irqStatus.Text);
            UpdateIrqSelection();
        }

        private void UpdateIrqSelection()
        {
            ulong mask=irqCores.Mask;
            irqApply.Enabled = irqCores.Editable && mask!=0 && mask!=CpuTopology.AllMask;
            irqApply.Kind = irqApply.Enabled ? BtnKind.Primary : BtnKind.Normal;
            irqClear.Visible = mask!=0 && irqCores.Editable;
            int right=irqClear.Left-Theme.S(3);
            int width=Theme.S(180);
            irqSelection.SetBounds(right-width,irqSelection.Top,width,irqSelection.Height);
            irqSelection.Visible = mask != 0;
            irqActionDetail.Width = (mask == 0 ? irqRestore.Left : irqSelection.Left) - irqActionDetail.Left - Theme.S(8);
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
            irqSelectionTip.SetToolTip(irqSelection, compact ? text : null);
        }
    }
}
