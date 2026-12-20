using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private string gpuOcSlotNote;
        // An incompatible slot can be removed without changing the loaded draft.
        private int gpuOcRejectedSlot;
        private sealed class GpuUndoButton : PillButton
        {
            internal GpuUndoButton() : base("") { }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Theme.Card);
                GpuGlyph.Draw(e.Graphics,10,Rectangle.Inflate(ClientRectangle,-Theme.S(6),-Theme.S(6)),
                    Enabled ? Theme.Accent : Theme.Faint);
                if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle);
            }
        }

        private ValueSlider MakeNodeInput(bool temp)
        {
            var control = new ValueSlider
            {
                Name = temp ? "GpuOcNodeTemp" : "GpuOcNodeSpeed", Bg = Theme.Card, NumberOnly = true, WithSteps = true,
                AccessibleName = temp ? AutoText("节点温度","Point temperature") : AutoText("目标转速","Target speed"),
                Format = temp ? (Func<int,string>)GpuOcCelsius : GpuOcPercent
            };
            control.ValueChanged += delegate
            {
                if (gpuOcSyncing || gpuOcCurve.SelectedIndex < 0) return;
                gpuOcCurve.EditSelected(gpuOcNodeTemp.Value, gpuOcNodeSpeed.Value);
                SyncNodeInputs();
            };
            gpuOcFanCard.Controls.Add(control);
            return control;
        }

        private void SyncNodeInputs()
        {
            if (gpuOcNodeTemp == null || gpuOcNodeSpeed == null) return;
            int index = gpuOcCurve.SelectedIndex;
            gpuOcNodeTemp.Enabled = gpuOcNodeSpeed.Enabled = gpuOcCurve.Enabled && index >= 0;
            if (index < 0 || gpuOcCaps == null) return;
            var points = gpuOcCurve.Points;
            gpuOcNodeTemp.SetRange(index == 0 ? FanCurveEditor.TempLow : points[index-1].TempC+1,
                index == points.Count-1 ? FanCurveEditor.TempHigh : points[index+1].TempC-1, points[index].TempC);
            gpuOcNodeTemp.SetSilently(points[index].TempC);
            gpuOcNodeSpeed.SetRange(gpuOcCaps.FanMin, gpuOcCaps.FanMax > 0 ? gpuOcCaps.FanMax : 100,points[index].Percent);
            gpuOcNodeSpeed.SetSilently(points[index].Percent);
        }

        private void BuildGpuOcProfiles()
        {
            gpuOcPick = new PillButton(AutoText("配置档","Profiles")) { Name="GpuOcPick", Bg=Theme.Card };
            gpuOcPick.AccessibleName = AutoText("选择配置档","Select profile");
            gpuOcPick.Click += delegate { ToggleGpuOcMenu(); };
            gpuOcNew = new PillButton("+") { Name="GpuOcNew", Font=Theme.UI(15f, false), Bg=Theme.Card, AccessibleName=AutoText("新建配置档","New profile") };
            gpuOcNew.Click += delegate { NameGpuOcSlot(true); };
            gpuOcUndo = new PillButton(AutoText("撤销修改","Undo")) { Name="GpuOcUndo", Bg=Theme.Card };
            gpuOcUndo.Click += delegate { UndoGpuOcDraft(); };
            gpuOcBar.Controls.AddRange(new Control[] { gpuOcPick,gpuOcNew,gpuOcUndo });
            gpuOcMessage.Cursor = Cursors.Hand;
            gpuOcMessage.Click += delegate
            {
                string info = string.Join(Environment.NewLine,gpuOcChanges.ToArray());
                if (!string.IsNullOrEmpty(gpuOcResult)) info=gpuOcResult + Environment.NewLine + info;
                if (info.Length > 0) PaviseDialog.Info(this,AutoText("显卡设置","GPU settings"),info);
            };

            gpuOcProfileCard = MakeConsolePanel(pageGraphics,0,0,390,420,false);
            gpuOcProfileCard.Name = "GpuOcProfiles";
            gpuOcProfileCard.Visible = false;
            gpuOcProfileCard.Border = Theme.StrokeHi;
            gpuOcProfileTitle = CardLabel(gpuOcProfileCard,AutoText("配置档","Profiles"),14,8,210,24,10f,true,Theme.Fg);
            gpuOcSlots = new ProfileSlotBar { Name="GpuOcSlots", Bg=Theme.Card, AccessibleName=gpuOcProfileTitle.Text, Names=gpuOcNames };
            gpuOcSlots.SlotInvoked += OnGpuOcSlot;
            gpuOcProfileCard.Controls.Add(gpuOcSlots);
            gpuOcSave = new PillButton(AutoText("保存","Save")) { Name="GpuOcSaveSlot", Bg=Theme.Card };
            gpuOcSave.Click += delegate { SaveGpuOcSelection(); };
            gpuOcRename = new PillButton(AutoText("重命名","Rename")) { Name="GpuOcRename", Bg=Theme.Card };
            gpuOcRename.Click += delegate { NameGpuOcSlot(false); };
            gpuOcClear = new PillButton(AutoText("删除","Delete")) { Name="GpuOcClearSlot", Bg=Theme.Card };
            gpuOcClear.Click += delegate { RemoveGpuOcSelection(); };
            gpuOcProfileCard.Controls.AddRange(new Control[]{gpuOcSave,gpuOcRename,gpuOcClear});
            gpuOcSlotHint = CardLabel(gpuOcProfileCard,"",0,0,350,36,8.5f,false,Theme.Dim);
            gpuOcSlotHint.Name = "GpuOcSlotHint";
            gpuOcStartupTitle = CardLabel(gpuOcProfileCard, AutoText("启动时应用超频", "Apply overclock at startup"), 18, 0, 400, 20, 9f, true, Theme.Fg);
            gpuOcStartupDesc = CardLabel(gpuOcProfileCard, AutoText("Pavise 启动时沿用上次生效的设置，异常退出后暂停。要随 Windows 启动，请在设置中打开「开机自启」。",
                "Pavise reapplies the last active settings on launch unless it exited abnormally. To start with Windows, turn on Launch at startup in Settings."), 18, 0, 400, 34, 8.5f, false, Theme.Dim);
            gpuOcStartupDesc.AutoEllipsis = false;
            gpuOcStartup = MakeSwitch(false, null);
            gpuOcStartup.Name = "GpuOcApplyAtStartup";
            gpuOcStartup.Compact = true;
            gpuOcStartup.AccessibleName = gpuOcStartupTitle.Text;
            gpuOcStartup.AccessibleDescription = gpuOcStartupDesc.Text;
            gpuOcStartup.CheckedChanged += delegate
            {
                if (gpuOcSyncing) return;
                bool requested = gpuOcStartup.Checked;
                GpuOverclock.ApplyAtStartup = requested;
                gpuOcSnapshot.Startup = GpuOverclock.ApplyAtStartup;
                if (gpuOcSnapshot.Startup != requested)
                {
                    gpuOcStartup.SetSilently(gpuOcSnapshot.Startup);
                    PaviseDialog.Warn(this, gpuOcStartupTitle.Text, Lang.T("env.performance.savefail"));
                }
            };
            gpuOcProfileCard.Controls.Add(gpuOcStartup);
            gpuOcSafety = CardLabel(gpuOcProfileCard, AutoText("超频可能导致游戏或显卡驱动崩溃。Pavise 退出、关机、异常退出后再启动或检测到显卡驱动重置时，会把显卡恢复为默认设置。",
                "Overclocking can crash games or the graphics driver. Pavise restores the GPU's defaults when it exits, when Windows shuts down, on the next start after an abnormal exit, and when a graphics driver reset is detected."),
                18, 0, 400, 40, 8f, false, Theme.Faint);
            gpuOcSafety.Name = "GpuOcSafetyNote";
            gpuOcSafety.AutoEllipsis = false;
            gpuOcProfileCard.Leave += delegate
            {
                if (!IsHandleCreated || IsDisposed) return;
                PostGpuOc(delegate
                {
                    if (!gpuOcProfileCard.ContainsFocus && !gpuOcPick.Focused) gpuOcProfileCard.Visible = false;
                });
            };
        }

        private void LayoutGpuOcActions(int width,int height)
        {
            bool compact = height > 75;
            int y = compact ? 6 : (height-36)/2;
            int pick = Math.Min(205,Math.Max(152,width/4));
            int apply = Math.Max(111,GpuOcButtonWidth(gpuOcApply,111));
            int undo = GpuOcButtonWidth(gpuOcUndo,94);
            GpuOcBounds(gpuOcPick,14,y,pick,36);
            GpuOcBounds(gpuOcNew,22+pick,y,37,36);
            GpuOcBounds(gpuOcApply,width-apply-14,y-1,apply,38);
            GpuOcBounds(gpuOcUndo,width-apply-undo-24,y,undo,36);
            int msgX=compact ? 14 : pick+66;
            GpuOcBounds(gpuOcMessage,msgX,compact ? 45 : y-5,compact ? width-28 : width-apply-undo-34-msgX,45);
        }

        private int LayoutGpuOcProfileCard(int w)
        {
            int inner=w-28;
            GpuOcBounds(gpuOcProfileTitle,14,9,inner,23);
            GpuOcBounds(gpuOcSlots,14,38,inner,182);
            int col=(inner-14)/3;
            GpuOcBounds(gpuOcSave,14,227,col,31);
            GpuOcBounds(gpuOcRename,21+col,227,col,31);
            GpuOcBounds(gpuOcClear,28+2*col,227,col,31);
            GpuOcBounds(gpuOcSlotHint,14,263,inner,36);
            GpuOcBounds(gpuOcStartupTitle,14,305,inner-58,22);
            int desc=Math.Max(20,GpuOcTextHeight(gpuOcStartupDesc,inner-60));
            GpuOcBounds(gpuOcStartupDesc,14,329,inner-60,desc);
            GpuOcBounds(gpuOcStartup,w-59,312,44,24);
            int safety=GpuOcTextHeight(gpuOcSafety,inner);
            GpuOcBounds(gpuOcSafety,14,339+desc,inner,safety);
            return 352+desc+safety;
        }

        private void PositionGpuOcMenu()
        {
            int w=Math.Min(423,Dpi.U(gpuOcBar.Width)-12);
            int h=LayoutGpuOcProfileCard(w);
            int y=Math.Max(1,Dpi.U(gpuOcBar.Top)-h-3);
            int height=Math.Max(120,Math.Min(Dpi.U(pageGraphics.ClientSize.Height)-y-2,h));
            gpuOcProfileCard.AutoScroll=height<h;
            if (height<h) LayoutGpuOcProfileCard(w-22);
            GpuOcBounds(gpuOcProfileCard,Dpi.U(gpuOcBar.Left)+10,y,w,height);
        }

        private void ToggleGpuOcMenu()
        {
            if (gpuOcProfileCard.Visible) { gpuOcProfileCard.Hide(); return; }
            if (gpuOcCaps == null || gpuOcBusy) return;
            gpuOcSlotNote=null;
            gpuOcRejectedSlot=0;
            gpuOcSnapshot=ReadGpuOcSnapshotQuick(gpuOcSnapshot);
            for (int i=0;i<gpuOcNames.Length;i++) gpuOcNames[i]=SlotName(i+1);
            RefreshGpuOcState();
            PositionGpuOcMenu();
            gpuOcProfileCard.BringToFront();
            gpuOcProfileCard.Show();
            gpuOcSlots.Focus();
        }

        private static string SlotName(int slot)
        {
            return GpuOverclock.SlotName(slot);
        }

        private void NameGpuOcSlot(bool add)
        {
            if (gpuOcCaps==null || gpuOcBusy) return;
            int slot=gpuOcSelectedSlot;
            if (add)
            {
                slot=GpuOverclock.FirstFreeSlot();
                if(slot==0)
                {
                    PaviseDialog.Info(this,gpuOcProfileTitle.Text, AutoText("已存满 5 个配置档。请先删除一个配置档，或使用保存覆盖选中档位。",
                        "All five slots are full. Delete one or save over a selected profile."));
                    return;
                }
            }
            if (slot<=0) return;
            string title=add?gpuOcNew.AccessibleName:gpuOcRename.Text;
            string text=PaviseDialog.Prompt(this,title,AutoText("配置名称（最多 16 个字符）","Profile name (up to 16 characters)"), SlotName(slot));
            if (text==null) return;
            text=GpuOverclock.NormalizeSlotName(text);
            if (text==null)
            {
                PaviseDialog.Warn(this,title,AutoText("请填写 1 到 16 个字符的名称。","Use 1 to 16 characters.")); return;
            }
            if (add)
            {
                SaveGpuOcSlot(slot,false,text);
                return;
            }
            if (!GpuOverclock.RenameSlot(slot,text))
                PaviseDialog.Warn(this,title,AutoText("保存失败","Could not save"));
            gpuOcNames[slot-1]=SlotName(slot);
            RefreshGpuOcState();
        }

        private void SaveGpuOcSelection()
        {
            if (gpuOcSelectedSlot<=0) { NameGpuOcSlot(true); return; }
            SaveGpuOcSlot(gpuOcSelectedSlot,true);
        }

        private bool SaveGpuOcSlot(int slot,bool overwrite,string name = null)
        {
            if (gpuOcCaps==null || gpuOcBusy || slot<1 || slot>GpuOverclock.SlotCount) return false;
            bool occupied;
            GpuOcProfile old = GpuOverclock.ReadSlot(slot, out occupied);
            if (occupied && old == null) return false;
            if (old!=null && (!overwrite || !PaviseDialog.Confirm(this,SlotName(slot),
                AutoText("用当前参数覆盖这个配置档？","Overwrite this profile with the current settings?"),DlgKind.Warn))) return false;
            if (!GpuOverclock.SaveSlot(slot, ExpectedGpuOc(ReadGpuOcControls()), !occupied, name))
            {
                PaviseDialog.Warn(this,gpuOcSave.Text,AutoText("保存失败","Could not save")); return false;
            }
            gpuOcSelectedSlot=slot;
            gpuOcRejectedSlot=0;
            gpuOcSlotNote=AutoText("已保存到配置档 ","Saved to profile ")+slot;
            gpuOcNames[slot-1]=SlotName(slot);
            gpuOcSnapshot=ReadGpuOcSnapshotQuick(gpuOcSnapshot);
            gpuOcProfileCard.Hide();
            RefreshGpuOcState();
            return true;
        }

        private void RemoveGpuOcSelection()
        {
            int slot = gpuOcRejectedSlot > 0 ? gpuOcRejectedSlot : gpuOcSelectedSlot;
            if (slot<=0 || gpuOcBusy || !PaviseDialog.Confirm(this,SlotName(slot),
                AutoText("删除此配置档？已应用的参数会保留。","Delete this profile? Applied settings will be kept."),DlgKind.Warn)) return;
            if (!GpuOverclock.ClearSlot(slot)) { PaviseDialog.Warn(this,gpuOcClear.Text,AutoText("清除失败","Could not clear")); return; }
            if (gpuOcSelectedSlot == slot) gpuOcSelectedSlot=0;
            gpuOcRejectedSlot=0;
            gpuOcNames[slot-1]=null;
            gpuOcSlotNote=null;
            gpuOcSnapshot=ReadGpuOcSnapshotQuick(gpuOcSnapshot);
            RefreshGpuOcState();
        }

        private void OnGpuOcSlot(int index)
        {
            if (gpuOcCaps == null || gpuOcBusy || index < 0 || index >= GpuOverclock.SlotCount) return;
            int slot = index + 1;
            bool occupied;
            GpuOcProfile stored = GpuOverclock.ReadSlot(slot, out occupied);
            gpuOcRejectedSlot = 0;
            if (stored == null && occupied)
                gpuOcSlotNote = AutoText("配置档无法读取，原数据已保留。", "Unreadable profile. Original data kept.");
            else if (stored == null)
            {
                gpuOcSlotNote = AutoText("空档位。点击 ＋ 新建配置档。","Empty slot. Use + to create a profile.");
            }
            else if (stored.Bound && !stored.Matches(gpuOcCaps))
                gpuOcSlotNote = AutoText("该配置档属于其他显卡，未读取", "This profile belongs to a different GPU and was not loaded.");
            else if (!gpuOcCaps.AcceptsPower(stored.PowerPercent))
                gpuOcSlotNote = GpuOcPowerProfileError();
            else
            {
                GpuOcProfile next = stored.ClampTo(gpuOcCaps);
                if (gpuOcDraftEdited && GpuOcDirty)
                {
                    var draft = ExpectedGpuOc(gpuOcDraft);
                    var saved = GpuOverclock.Slot(gpuOcSelectedSlot);
                    if (!draft.SameAs(next) && (saved == null || !draft.SameAs(saved)) &&
                        !PaviseDialog.Confirm(this, SlotName(slot),
                            AutoText("载入此配置档会替换未保存的修改。继续吗？", "Discard unsaved edits and load this profile?"), DlgKind.Warn))
                        return;
                }
                gpuOcSelectedSlot=slot;
                gpuOcDraft=next;
                gpuOcKeepLivePower=false;
                gpuOcDraftEdited=true;
                gpuOcResult=null;
                gpuOcSlotNote=null;
                LoadGpuOcDraft();
                gpuOcProfileCard.Hide();
            }
            if (gpuOcSlotNote != null) gpuOcRejectedSlot = slot;
            gpuOcSnapshot=ReadGpuOcSnapshotQuick(gpuOcSnapshot);
            RefreshGpuOcState();
        }

        private void UndoGpuOcDraft()
        {
            if (gpuOcCaps==null || gpuOcBusy) return;
            gpuOcProfileCard.Hide();
            gpuOcDraft=gpuOcSnapshot.Applied.ClampTo(gpuOcCaps);
            gpuOcDraftEdited=false;
            gpuOcKeepLivePower=gpuOcSnapshot.Active;
            gpuOcSelectedSlot=gpuOcSnapshot.ActiveSlot;
            gpuOcResult=gpuOcSlotNote=null;
            LoadGpuOcDraft();
            RefreshGpuOcState();
        }

        private static int? GpuParameter(GpuOcProfile p,int i)
        {
            switch(i)
            {
                case GpuOcRowCore: return p.Core;
                case GpuOcRowMem: return p.Mem;
                case GpuOcRowVolt: return p.Voltage;
                case GpuOcRowPower: return p.PowerPercent;
                case GpuOcRowTemp: return p.TempLimit;
                default: return p.LockedCore;
            }
        }

        private void UndoGpuOcRow(int index)
        {
            if (gpuOcBusy || gpuOcCaps==null || gpuOcDraft==null) return;
            var before=gpuOcSnapshot.Applied.ClampTo(gpuOcCaps);
            switch (index)
            {
                case GpuOcRowCore: gpuOcDraft.Core=before.Core; gpuOcDraft.VfCurve=before.VfCurve; break;
                case GpuOcRowMem: gpuOcDraft.Mem=before.Mem; break;
                case GpuOcRowPower: gpuOcDraft.PowerPercent=before.PowerPercent; gpuOcKeepLivePower=gpuOcSnapshot.Active; break;
                case GpuOcRowVolt: gpuOcDraft.Voltage=before.Voltage; break;
                case GpuOcRowTemp: gpuOcDraft.TempLimit=before.TempLimit; break;
            }
            gpuOcResult=null;
            LoadGpuOcDraft();
            gpuOcDraftEdited=GpuOcDirty;
            RefreshGpuOcState();
        }

        private static string FormatPowerWatts(double watts)
        {
            return watts.ToString("0.#", CultureInfo.InvariantCulture) + " W";
        }

        private string PowerWatts(int percent)
        {
            if (gpuOcCaps == null || !gpuOcCaps.PowerSupported || gpuOcCaps.Vendor != GpuOcVendor.Nvidia
                || gpuOcCaps.PowerDefaultRaw <= 0 || !gpuOcCaps.AcceptsPower(percent)) return "";
            long raw = gpuOcCaps.PowerRawFromPercent(percent);
            return FormatPowerWatts(raw / 1000.0);
        }

        private void RefreshGpuOcChanges(GpuOcSnapshot s)
        {
            gpuOcChanges.Clear();
            if (gpuOcCaps==null || gpuOcDraft==null) return;
            GpuOcProfile before=s.Applied.ClampTo(gpuOcCaps), after=ExpectedGpuOc(gpuOcDraft);
            bool[] unknown = {gpuOcCaps.CoreDefaultUnknown,gpuOcCaps.MemDefaultUnknown,gpuOcCaps.VoltageDefaultUnknown,false,false,true};
            string auto=AutoText("跟随驱动","Driver");
            for (int i=0;i<gpuOcRows.Length;i++)
            {
                var row=gpuOcRows[i];
                var slider=row.Slider;
                int? a=GpuParameter(before,i),b=GpuParameter(after,i);
                bool changed=a!=b;
                if (slider.Modified!=changed)
                {
                    slider.Modified=changed;
                    slider.Invalidate();
                    gpuOcClockPanels[i].Invalidate();
                }
                if (row.Undo!=null) row.Undo.Enabled=changed && slider.Enabled && !gpuOcBusy;
                bool badDefault=unknown[i] || (i==GpuOcRowPower && !gpuOcCaps.AcceptsPower(100));
                string first=!a.HasValue && badDefault ? auto : slider.Format(a ?? slider.Default);
                string last=b.HasValue ? slider.Format(b.Value) : auto;
                if(i==GpuOcRowPower)
                {
                    string watts=PowerWatts(a??100);
                    if (watts.Length>0) first+=" / "+watts;
                    string scale=PowerWatts(slider.Value);
                    if (slider.ScaleDetail!=scale) { slider.ScaleDetail=scale; slider.Invalidate(); }
                }
                bool curve=i==GpuOcRowCore && after.VfCurve!=null;
                bool applied=s.Active && (i!=GpuOcRowPower || a.HasValue);
                row.Hint.Text=row.Reason.Length>0 ? row.Reason : curve ? AutoText("使用电压曲线","Using V/F curve")
                    : (applied ? AutoText("已应用 ","Applied ") : AutoText("默认 ", "Default "))+(i==GpuOcRowCore && before.VfCurve!=null ? AutoText("曲线","Curve") : first);
                row.Hint.ForeColor=row.Reason.Length>0 ? Theme.Faint : Theme.Dim;
                if (changed && !curve) gpuOcChanges.Add(row.Title.Text+"    "+first+"   →   "+last);
            }
            var fan=before.Clone();
            fan.FanMode=after.FanMode;fan.FanFixed=after.FanFixed;fan.FanCurve=after.FanCurve;
            if(!before.SameAs(fan)) gpuOcChanges.Add(gpuOcFanTitle.Text+"    "+FanDescription(before)+"   →   "+FanDescription(after));
            var vf=before.Clone();
            vf.VfCurve=after.VfCurve;
            if (!before.SameAs(vf)) gpuOcChanges.Add(gpuOcVfTitle.Text+"    "+(after.VfCurve==null ? AutoText("关闭","Off") : AutoText("使用曲线","Use the curve")));
        }

        private string FanDescription(GpuOcProfile p)
        {
            return p.FanMode==GpuFanMode.Fixed ? GpuOcPercent(p.FanFixed) : gpuOcFanMode.Labels[(int)p.FanMode];
        }

        private void SyncGpuOcActions(GpuOcSnapshot s,bool dirty)
        {
            RefreshGpuOcChanges(s);
            if (dirty && gpuOcChanges.Count>0 && !gpuOcBusy && s.Suspend.Length==0 && string.IsNullOrEmpty(gpuOcResult))
                gpuOcMessage.Text=gpuOcChanges.Count+AutoText(" 项待应用  ›"," pending  ›");
            gpuOcMessage.AccessibleName=gpuOcMessage.Text;
            gpuOcMessage.AccessibleDescription=string.Join(Environment.NewLine,gpuOcChanges.ToArray());
            gpuOcUndo.Enabled=dirty && !gpuOcBusy;
            var summaries=new string[GpuOverclock.SlotCount];
            int filled=0;
            for(int i=0;i<summaries.Length;i++)
            {
                if (!s.Occupied[i]) continue;
                summaries[i] = s.Slots[i] == null ? AutoText("无法读取", "Unreadable") : GpuOcSummary(s.Slots[i]);
                if(gpuOcNames[i]==null) gpuOcNames[i]=SlotName(i+1);
                filled++;
            }
            if(gpuOcSelectedSlot==0 || s.Slots[gpuOcSelectedSlot-1]==null) gpuOcSelectedSlot=s.ActiveSlot;
            bool selected=gpuOcSelectedSlot>0 && s.Slots[gpuOcSelectedSlot-1]!=null;
            gpuOcProfileTitle.Text=AutoText("配置档","Profiles")+"     "+filled+" / "+GpuOverclock.SlotCount;
            gpuOcPick.Text=(selected ? gpuOcSelectedSlot.ToString("00",CultureInfo.InvariantCulture)+"   "+gpuOcNames[gpuOcSelectedSlot-1].Replace("&", "&&")
                : AutoText("配置档","Profiles"))+"    ▾";
            gpuOcSlots.Selected = (gpuOcRejectedSlot > 0 ? gpuOcRejectedSlot : gpuOcSelectedSlot) - 1;
            gpuOcSlots.SetSlots(summaries,s.ActiveSlot-1);
            gpuOcSave.Enabled = gpuOcRename.Enabled = selected && gpuOcRejectedSlot == 0 && !gpuOcBusy;
            gpuOcClear.Enabled = !gpuOcBusy && (gpuOcRejectedSlot > 0 ? s.Occupied[gpuOcRejectedSlot-1] : selected);
            gpuOcSlotHint.Text=gpuOcSlotNote ?? AutoText("选择配置档后，点击应用生效。","Select a profile, then click Apply.");
        }
    }
}
