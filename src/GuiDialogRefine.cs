using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace Freeforge
{
    /// <summary>面板的工作方式：划线裁剪 / 单格擦除 / 画刃线 / 分区形变，以及"没选"（None）。</summary>
    public enum RefineMode { Cut = 0, Erase = 1, Edge = 2, Section = 3, Tip = 4, None = 5 }

    /// <summary>
    /// 精修面板。
    ///
    /// 版面：
    ///   上 = 整个模型的三维预览（体素厚度也读进来），操作也全在这块模型上；
    ///   下 = 四个模式页签 + 状态行 + 操作提示。
    ///
    /// 鼠标：左键 = 当前模式的动作；右键拖动 = 转模型；中键拖动 = 平移视角；滚轮 = 缩放；
    ///       右键单击（没拖）= 复位视角。
    ///
    /// 选中反馈：页签选中时由 <see cref="GuiElementRefineOverlay"/> 按按钮自己的 Bounds 压暗；
    /// 再点一次同一个页签就取消选中（回到"没选"状态，模型上左键不做事）。
    /// </summary>
    public class GuiDialogRefine : GuiDialog
    {
        public override string ToggleKeyCombinationCode => null;

        // ---------------- 版面（GUI 像素） ----------------
        private const int TopY = 30;                 // 标题栏下沿
        private const int PanelH = 396;              // 三维面板高
        private const int CanvasX = 0;               // 平面网格已删除，三维面板吃满整行
        private const int TotalW = 936;
        private const int TabsY = TopY + PanelH + 10;
        private const int TabH = 30;
        private const int TabW = 124;
        private const int TabGap = 4;
        private const int UndoX = 650, ClearX = 746, ApplyX = 842, ActW = 90;
        private const int StatY = TabsY + TabH + 10;
        private const int HintY = StatY + 24;

        private readonly ItemStack stack;
        private readonly long hash;
        private readonly bool shapeLocked;

        // 修型（划线切割）已改为世界里的切割台沉浸式流程，面板不再提供修型页签
        private RefineMode mode = RefineMode.None;
        private static RefineMode lastMode = RefineMode.None;   // 面板重开后回到的模式
        private GuiElementRefineCanvas canvas;
        private GuiElementRefinePreview preview;
        private GuiElementRefineOverlay overlay;
        private GuiComposer compo;
        private GuiElementDynamicText statText, hintText, viewText;

        private GuiElementTextButton btnErase, btnEdge, btnSection, btnTip, btnClear, btnSubmit, btnUndo;
        private string lblCut, lblErase, lblEdge, lblSection, lblTip;
        private string lastEraseText, lastEdgeText, lastSectionText, lastTipText;

        public GuiDialogRefine(ICoreClientAPI capi, ItemStack stack) : base(capi)
        {
            this.stack = stack;
            shapeLocked = ForgeDemo.GetStage(stack) >= ForgeDemo.StageSharp;
            if (shapeLocked) mode = RefineMode.Edge;
            // 面板关掉再打开（比如切完一刀自动重开）要回到原来那个模式，不要每次重新点页签
            else if (lastMode != RefineMode.None) mode = lastMode;

            GuiElementRefineCanvas.BindOwner(stack);

            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            int flip = stack.Attributes != null ? stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0) : 0;
            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels, flip, WeaponMeshBuilder.SizeFor(stack));
            if (!p.Valid) throw new InvalidOperationException(Loc.L("err-refine-novoxels"));

            int gridW = p.Len * WeaponGeometry.SubDiv;
            int gridH = p.Wid * WeaponGeometry.SubDiv;

            // ---- 每列厚度：三维预览就是靠这张表把"一整个模型"立起来的 ----
            int voxGw = p.Len, voxGh = p.Wid;
            int[] colLo = new int[voxGw * voxGh];
            int[] colHi = new int[voxGw * voxGh];
            int minLo = int.MaxValue, maxHi = -1;
            for (int vz = 0; vz < voxGh; vz++)
            for (int vx = 0; vx < voxGw; vx++)
            {
                int lo = -1, hi = -1;
                for (int vy = 0; vy < p.DimY; vy++)
                    if (p.Voxels[vx, vy, vz] != 0) { if (lo < 0) lo = vy; hi = vy; }

                colLo[vz * voxGw + vx] = lo;
                colHi[vz * voxGw + vx] = hi;
                if (lo >= 0)
                {
                    if (lo < minLo) minLo = lo;
                    if (hi > maxHi) maxHi = hi;
                }
            }
            if (minLo == int.MaxValue) { minLo = 0; maxHi = 0; }
            int thkSub = Math.Max(1, (maxHi - minLo + 1) * WeaponGeometry.SubDiv);

            var solid = new bool[gridW * gridH];
            WeaponGeometry.Mask2D mask = WeaponGeometry.Mask2D.FromPacked(p);
            WeaponGeometry.Mask2D refined = WeaponRefine.LoadMask(stack, voxels, p);
            if (refined != null)
            {
                for (int z = 0; z < gridH; z++)
                for (int x = 0; x < gridW; x++)
                    if (!refined.Get(x, z)) mask.Set(x, z, false);
            }
            for (int z = 0; z < gridH; z++)
            for (int x = 0; x < gridW; x++)
                solid[z * gridW + x] = mask.Get(x, z);

            // 三维预览的底稿：没被刀口按格子削过的轮廓（刀口交给平面裁，切边才是直边）。
// 当前形状掩码（mask）已经按刀口削成台阶了，直接拿它裁会带着台阶，所以单独取底稿。
bool[] raw = new bool[solid.Length];
WeaponGeometry.Mask2D uncut = WeaponRefine.LoadCutBaseMask(stack, voxels, p);
if (uncut != null)
{
    for (int z = 0; z < gridH; z++)
    for (int x = 0; x < gridW; x++)
        raw[z * gridW + x] = uncut.Get(x, z);
}
else
{
    Array.Copy(solid, raw, solid.Length);
}

            // 之前的每一刀都是矢量刀口（体素没被擦除），这里按刀口削一遍，
            // 否则再次打开面板看到的还是一整块新料。
            List<WeaponRefine.CutRec> cuts = WeaponRefine.LoadCuts(stack);
            if (cuts != null && cuts.Count > 0)
            {
                for (int z = 0; z < gridH; z++)
                for (int x = 0; x < gridW; x++)
                {
                    int ci = z * gridW + x;
                    if (!solid[ci]) continue;
                    for (int k = 0; k < cuts.Count; k++)
                    {
                        if (WeaponRefine.CutSignedDist(cuts[k], x + 0.5f, z + 0.5f) <= 0f)
                        {
                            solid[ci] = false;
                            break;
                        }
                    }
                }

                // 切完跟主体断开的那些悬空碎块直接不算料（和实物建场时的判定一致）
                WeaponRefine.CullIslands(solid, gridW, gridH);
            }

            hash = WeaponMeshBuilder.Hash(voxels);

            CairoFont smallFont = CairoFont.WhiteSmallText();

            // 平面网格已经撤掉：这个对象只当数据层用（点线、涂格、分区、厚度表都在它身上），
            // 不再加进合成器，所以既不绘制也不吃鼠标。
            List<float[]> loadedEdges = WeaponRefine.LoadEdges(stack, voxels, p);
            List<int> loadedEdgeSides = WeaponRefine.LoadEdgeSidesRaw(stack);
            canvas = new GuiElementRefineCanvas(capi, ElementBounds.Fixed(0, TopY, TotalW, PanelH),
                gridW, gridH, raw, solid, cuts,
                loadedEdges,
                WeaponBends.PanelSections(stack),
                colLo, colHi, voxGw, voxGh, minLo, thkSub,
                WeaponGeometry.ThinTargetOf(stack), WeaponRefine.LoadEdgeSide(stack), loadedEdgeSides);
            canvas.TipLine = WeaponRefine.LoadEdgeTip(stack, voxels, p);

            preview = new GuiElementRefinePreview(capi, ElementBounds.Fixed(0, TopY, TotalW, PanelH), canvas);

            statText = new GuiElementDynamicText(capi, " ", smallFont,
                ElementBounds.Fixed(0, StatY, TotalW, 22));
            hintText = new GuiElementDynamicText(capi, " ", smallFont,
                ElementBounds.Fixed(0, HintY, TotalW, 22));
            viewText = new GuiElementDynamicText(capi, Loc.L("ui-refine-hint-view"), smallFont,
                ElementBounds.Fixed(0, HintY + 22, TotalW, 22));

            lblCut = Loc.L("ui-refine-mode-line");
            lblErase = Loc.L("ui-refine-mode-erase");
            lblEdge = Loc.L("ui-refine-mode-edge");
            lblSection = Loc.L("ui-refine-mode-section");
            lblTip = Loc.L("ui-refine-mode-tip");

            overlay = new GuiElementRefineOverlay(capi, ElementBounds.Fixed(0, TabsY, TotalW, TabH), 5);

            ElementBounds bg = ElementStdBounds.DialogBackground()
                .WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);

            compo = capi.Gui.CreateCompo("refineui",
                    ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
                .AddShadedDialogBG(bg, true, 5, 0.75f)
                .AddDialogTitleBar(Loc.L("ui-refine-title"), OnTitleBarClose)
                .BeginChildElements(bg)
                .AddInteractiveElement(preview, "preview")
                .AddInteractiveElement(statText, "statText")
                .AddInteractiveElement(hintText, "hintText")
                .AddInteractiveElement(viewText, "viewText")
                .AddSmallButton(lblEdge, () => SetMode(RefineMode.Edge),
                    ElementBounds.Fixed(0, TabsY, TabW, TabH), EnumButtonStyle.Normal, "btnEdge")
                .AddSmallButton(lblSection, () => SetMode(RefineMode.Section),
                    ElementBounds.Fixed(TabW + TabGap, TabsY, TabW, TabH), EnumButtonStyle.Normal, "btnSection")
                .AddSmallButton(lblTip, () => SetMode(RefineMode.Tip),
                    ElementBounds.Fixed((TabW + TabGap) * 2, TabsY, TabW, TabH), EnumButtonStyle.Normal, "btnTip")
                .AddSmallButton(lblErase, () => SetMode(RefineMode.Erase),
                    ElementBounds.Fixed((TabW + TabGap) * 3, TabsY, TabW, TabH), EnumButtonStyle.Normal, "btnErase")
                .AddSmallButton(Loc.L("ui-refine-undo"), OnUndoButton,
                    ElementBounds.Fixed(UndoX, TabsY, ActW, TabH), EnumButtonStyle.Normal, "btnUndo")
                .AddSmallButton(Loc.L("ui-refine-clear"), OnClearCurrent,
                    ElementBounds.Fixed(ClearX, TabsY, ActW, TabH), EnumButtonStyle.Normal, "btnClear")
                .AddSmallButton(Loc.L("ui-refine-apply"), OnApplyButton,
                    ElementBounds.Fixed(ApplyX, TabsY, ActW, TabH), EnumButtonStyle.Normal, "btnSubmit")
                .AddInteractiveElement(overlay, "overlay")
                .EndChildElements()
                .Compose();

            // 取控件引用：个别版本的元素键不同也不至于把面板带崩
            try
            {
                btnErase = compo.GetElement("btnErase") as GuiElementTextButton;
                btnEdge = compo.GetElement("btnEdge") as GuiElementTextButton;
                btnSection = compo.GetElement("btnSection") as GuiElementTextButton;
                btnTip = compo.GetElement("btnTip") as GuiElementTextButton;
                btnClear = compo.GetElement("btnClear") as GuiElementTextButton;
                btnUndo = compo.GetElement("btnUndo") as GuiElementTextButton;
                btnSubmit = compo.GetElement("btnSubmit") as GuiElementTextButton;

                overlay.Tabs = new[] { btnEdge, btnSection, btnTip, btnErase };
            }
            catch (Exception e)
            {
                capi.Logger.Warning("[freeforge] 面板按钮引用失败（选中反馈改为纯绘制，不影响使用）: " + e.Message);
            }

            SingleComposer = compo;

            // 动态文本要先有一份纹理再进渲染循环，否则第一帧会读到空纹理
            try
            {
                statText.SetNewText(" ");
                hintText.SetNewText(" ");
                viewText.SetNewText(Loc.L("ui-refine-hint-view"));
            }
            catch (Exception e) { capi.Logger.Debug("[freeforge] 状态文本初始化: " + e.Message); }

            canvas.OnSubmit = Submit;
            if (preview != null) preview.OnSubmit = Submit;
            canvas.OnPreviewChanged = () =>
            {
                UpdateStat();
                if (preview != null) preview.Invalidate();
            };

            canvas.Mode = mode;
            preview.Mode = mode;
            RefreshModeUi();

            int solidCount = 0;
            for (int i = 0; i < solid.Length; i++) if (solid[i]) solidCount++;
            canvas.AllowanceSub = WeaponRefine.Allowance(stack, solidCount);
            canvas.BaselineSub = stack.Attributes.GetInt(WeaponRefine.BaseSubAttr, 0);
            if (canvas.BaselineSub <= 0) canvas.BaselineSub = solidCount;
        }

        /// <summary>打开后再刷一次状态行：动态文本要在合成、挂到界面上之后才能安全改字。</summary>
        public void RefreshStat()
        {
            try { UpdateStat(); }
            catch (Exception e) { capi.Logger.Warning("[freeforge] 面板状态行刷新失败: " + e.Message); }
        }

        /// <summary>页签选中下标（Tabs = { 刃线, 弯折, 刀尖线, 精细占位 }）。</summary>
        private static int TabIndex(RefineMode m)
        {
            if (m == RefineMode.Edge) return 0;
            if (m == RefineMode.Section) return 1;
            if (m == RefineMode.Tip) return 2;
            if (m == RefineMode.Erase) return 3;
            return -1;
        }

        /// <summary>模式名（标题和状态行都用它）。</summary>
        private string ModeName()
            => mode == RefineMode.None || mode == RefineMode.Cut ? Loc.L("ui-refine-mode-none")
             : mode == RefineMode.Edge ? lblEdge
             : mode == RefineMode.Erase ? lblErase
             : mode == RefineMode.Section ? lblSection
             : mode == RefineMode.Tip ? lblTip
             : lblCut;

        /// <summary>
        /// 选中反馈：选中的页签整块压暗（由 overlay 按按钮自己的 Bounds 画），
        /// 状态行开头再写一遍模式名，两处对照着看不会搞错。
        /// </summary>
        private void RefreshModeUi()
        {
            try
            {
                if (overlay != null)
                {
                    overlay.Selected = TabIndex(mode);
                    overlay.Disabled[0] = false;   // 刃线
                    overlay.Disabled[1] = shapeLocked; // 弯折
                    overlay.Disabled[2] = false;   // 刀尖线
                    overlay.Disabled[3] = false;   // 精细占位（常灰，不画斜杠）
                }

                // 页签本身永远可点（未选状态也要能点回来），只有修型打磨后锁住外形类
                SetTabText(ref btnErase, ref lastEraseText, lblErase, false, false);   // 占位按钮：常灰、不可点
                SetTabText(ref btnEdge, ref lastEdgeText, lblEdge, false, true);
                SetTabText(ref btnSection, ref lastSectionText, lblSection, false, !shapeLocked);
                SetTabText(ref btnTip, ref lastTipText, lblTip, false, true);

                if (btnClear != null)
                {
                    bool on = mode == RefineMode.None ? false
                            : mode == RefineMode.Edge ? (canvas.EdgeCount > 0 || canvas.EdgePaintCount > 0)
                            : mode == RefineMode.Tip ? (canvas.TipLine != null || canvas.HasLine)
                            : mode == RefineMode.Section ? (canvas.SectionCount > 0 || WeaponBends.PendingCount(stack) > 0)
                            : mode == RefineMode.Erase ? canvas.EraseCount > 0
                            : canvas.HasLine;
                    btnClear.Enabled = on;
                }
                if (btnSubmit != null)
                {
                    btnSubmit.Enabled = mode != RefineMode.None;
                    btnSubmit.Text = mode == RefineMode.Section ? Loc.L("ui-refine-record") : Loc.L("ui-refine-apply");
                }
                // 撤销：现在所有动作都能退（划线、涂抹、选区），有得退就亮
                if (btnUndo != null) btnUndo.Enabled = canvas.CanUndoNow;
            }
            catch (Exception e)
            {
                capi.Logger.Debug("[freeforge] 模式按钮刷新: " + e.Message);
            }
        }

        private static void SetTabText(ref GuiElementTextButton btn, ref string last, string label, bool on, bool enabled)
        {
            if (btn == null) return;
            btn.Enabled = enabled;

            string want = (on ? "● " : "") + label;
            if (want == last) return;
            last = want;
            btn.Text = want;
        }

        /// <summary>点页签：同一个再点一次就是取消选中（回到"没选"，模型上左键不做事）。</summary>
        private bool SetMode(RefineMode m)
        {
            // 修型页签已下线（改为切割台沉浸式修型）；精细（擦除）也早已下线只留占位
            if (m == RefineMode.Erase || m == RefineMode.Cut) return true;

            // 已经开过刃就不能再改外形了，只能改刃线
            if (shapeLocked && m != RefineMode.Edge && m != RefineMode.Tip)
            {
                capi.TriggerIngameError(this, "err-refine-stage", Loc.L("err-refine-stage"));
                return true;
            }

            if (mode == m) m = RefineMode.None;

            mode = m;
            lastMode = m;
            canvas.Mode = m;
            preview.Mode = m;
            if (m != RefineMode.Section) canvas.Select(null);

            canvas.ClearPoints();          // 换功能就丢掉没提交的点线
            canvas.ClearEdgePaint();       // 涂抹的刃口也一起丢掉（没提交的不算数）
            RefreshModeUi();
            UpdateStat();
            return true;
        }

        private bool OnApplyButton()
        {
            Submit();
            return true;
        }

        /// <summary>撤销一步分区操作（选区太容易点错，必须能退）。</summary>
        private bool OnUndoButton()
        {
            canvas.UndoSection();
            RefreshModeUi();
            UpdateStat();
            return true;
        }

        /// <summary>清除当前模式下的东西：划线清点、精细清涂格、刃口清刃线、分区清分区。</summary>
        private bool OnClearCurrent()
        {
            if (mode == RefineMode.None) return true;
            if (mode == RefineMode.Edge) return OnClearEdge();
            if (mode == RefineMode.Tip) return OnClearTip();
            if (mode == RefineMode.Section) return OnClearSection();
            if (mode == RefineMode.Erase)
            {
                canvas.PushUndo();
                canvas.ClearErase();
                RefreshModeUi();
                UpdateStat();
                return true;
            }

            canvas.PushUndo();
            canvas.ClearPoints();
            RefreshModeUi();
            UpdateStat();
            return true;
        }

        private bool OnClearEdge()
        {
            capi.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(new RefineStrokeMessage
            {
                Xs = new int[0],
                Zs = new int[0],
                ExpectHash = hash,
                ClearEdge = true
            });

            canvas.ClearEdges();
            canvas.ClearEdgePaint();
            RefreshModeUi();
            UpdateStat();
            return true;
        }

        private bool OnClearTip()
        {
            capi.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(new RefineStrokeMessage
            {
                Xs = new int[0],
                Zs = new int[0],
                ExpectHash = hash,
                ClearTip = true
            });

            canvas.TipLine = null;
            canvas.ClearPoints();
            RefreshModeUi();
            UpdateStat();
            return true;
        }

        private bool OnClearSection()
        {
            // 只清掉还没锻打的弯折记录；已经锤击生效的分区保持原样，面板回到生效后的形状
            canvas.ReplaceSections(WeaponSections.Load(stack));
            canvas.ClearHistory();
            capi.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(new WeaponSectionMessage
            {
                ClearPending = true
            });
            RefreshModeUi();
            UpdateStat();
            return true;
        }

        private void UpdateStat()
        {
            try
            {
                if (statText == null || !IsOpened()) return;
                string s;
                int b = Math.Max(1, canvas.BaselineSub);

                if (mode == RefineMode.None)
                {
                    s = Loc.L("ui-refine-stat-nomode");
                }
                else if (mode == RefineMode.Section)
                {
                    WeaponSections.Sec sel = canvas.SelectedSection;
                    int pending = WeaponBends.PendingCount(stack);
                    s = sel != null
                        ? Loc.L("ui-refine-stat-section-sel", canvas.SectionCount, (int)Math.Round(sel.Angle), pending)
                        : Loc.L("ui-refine-stat-section", canvas.SectionCount, canvas.SectionMaxAngle(), pending);
                    if (!string.IsNullOrEmpty(canvas.DragInfo)) s = s + "    " + canvas.DragInfo;
                }
                else if (mode == RefineMode.Tip)
                {
                    s = Loc.L("ui-refine-stat-tip", canvas.TipLine != null ? 1 : 0);
                }
                else if (mode == RefineMode.Edge)
                {
                    s = canvas.EdgePaintCount > 0
                        ? Loc.L("ui-refine-stat-edge-paint", canvas.EdgePaintCount, canvas.EdgeCount,
                            (canvas.EdgeLenTotalSub / WeaponGeometry.SubDiv).ToString("0.#"))
                        : Loc.L("ui-refine-stat-edge", canvas.EdgeCount,
                            (canvas.EdgeLenTotalSub / WeaponGeometry.SubDiv).ToString("0.#"));
                }
                else if (mode == RefineMode.Erase)
                    s = Loc.L("ui-refine-stat-erase",
                        WeaponRefine.PercentRemain(canvas.EraseCount, b),
                        WeaponRefine.PercentRemain(canvas.AllowanceSub, b));
                else if (!canvas.HasLine)
                    s = Loc.L("ui-refine-stat-none", canvas.SideName());
                else if (canvas.RemovedCount > canvas.AllowanceSub)
                    s = Loc.L("ui-refine-stat-over",
                        WeaponRefine.PercentRemain(canvas.RemovedCount, b),
                        WeaponRefine.PercentRemain(canvas.AllowanceSub, b),
                        canvas.SideName());
                else
                    s = Loc.L("ui-refine-stat",
                        WeaponRefine.PercentRemain(canvas.RemovedCount, b),
                        WeaponRefine.PercentRemain(canvas.AllowanceSub, b),
                        canvas.SideName());

                // 模式名放在最前面：光看这一行也知道自己在哪个功能里
                statText.SetNewText(Loc.L("ui-refine-stat-head", ModeName(), s));

                if (hintText != null)
                {
                    string hint = mode == RefineMode.None ? Loc.L("ui-refine-hint-none")
                        : mode == RefineMode.Edge ? Loc.L("ui-refine-hint-edge")
                        : mode == RefineMode.Erase ? Loc.L("ui-refine-hint-erase")
                        : mode == RefineMode.Section ? Loc.L("ui-refine-hint-section", WeaponBends.HitsPerBend)
                        : mode == RefineMode.Tip ? Loc.L("ui-refine-hint-tip")
                        : Loc.L("ui-refine-hint-cut");
                    hintText.SetNewText(hint);
                }
                if (viewText != null) viewText.SetNewText(Loc.L("ui-refine-hint-view"));
            }
            catch (Exception e)
            {
                capi.Logger.Debug("[freeforge] 状态行: " + e.Message);
            }
        }

        private void Submit()
        {
            if (mode == RefineMode.None) return;

            // 弯折模式：把这次新增的每个选区各记成一段弯折；实际渲染要等烧热后在武器砧上逐段锤满次数才生效
            if (mode == RefineMode.Section)
            {
                List<WeaponSections.Sec[]> snapshots = canvas.NewBendSnapshots();
                if (snapshots.Count == 0)
                {
                    capi.ShowChatMessage(Loc.L("err-bend-none"));
                    return;
                }

                capi.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(new WeaponSectionMessage
                {
                    Data = canvas.SectionData(),
                    QueueData = WeaponBends.EncodeQueue(snapshots)
                });

                // 这一笔已经报给服务端排队；清掉本地撤销栈，防止撤销后下一次记录和队列顺序对不上
                canvas.MarkRecorded(canvas.SectionData());
                canvas.ClearHistory();
                RefreshModeUi();
                UpdateStat();
                if (preview != null) preview.Invalidate();
                return;
            }

            // 刀尖过渡线独立成一个模式：点两下自动提交，不影响画多条刃线
            if (mode == RefineMode.Tip)
            {
                int[] txs = canvas.PointXs();
                int[] tzs = canvas.PointZs();
                if (txs.Length < 2)
                {
                    capi.ShowChatMessage(Loc.L("err-refine-line"));
                    return;
                }
                capi.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(new RefineStrokeMessage
                {
                    Xs = new[] { txs[0], txs[1] },
                    Zs = new[] { tzs[0], tzs[1] },
                    ExpectHash = hash,
                    Tip = true
                });
                canvas.ClearPoints();
                TryClose();
                return;
            }

            // 开刃：每次两下点两端、第三下选开刃侧；可以重复画多条刃线（双刃两侧各画一条）
            if (mode == RefineMode.Edge)
            {
                int[] exs = canvas.PointXs();
                int[] ezs = canvas.PointZs();
                if (exs.Length < 2)
                {
                    capi.ShowChatMessage(Loc.L("err-refine-empty-edge"));
                    return;
                }
                int eside = canvas.EdgeChoice;
                if (eside == 0)
                {
                    capi.ShowChatMessage(Loc.L("err-refine-line"));
                    return;
                }

                capi.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(new RefineStrokeMessage
                {
                    Xs = exs,
                    Zs = ezs,
                    ExpectHash = hash,
                    Edge = true,
                    Brush = false,
                    Side = eside
                });

                canvas.ClearPoints();
                TryClose();
                return;
            }

            if (shapeLocked)
            {
                capi.TriggerIngameError(this, "err-refine-stage", Loc.L("err-refine-stage"));
                return;
            }

            if (mode == RefineMode.Erase)
            {
                int[] cis = canvas.EraseCis();
                if (cis.Length == 0)
                {
                    capi.ShowChatMessage(Loc.L("err-refine-empty-paint"));
                    return;
                }

                int[] exs = new int[cis.Length];
                int[] ezs = new int[cis.Length];
                for (int i = 0; i < cis.Length; i++)
                {
                    exs[i] = cis[i] % canvas.Gw;
                    ezs[i] = cis[i] / canvas.Gw;
                }

                capi.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(new RefineStrokeMessage
                {
                    Xs = exs,
                    Zs = ezs,
                    ExpectHash = hash,
                    Brush = true,
                    Line = false,
                    Side = canvas.Side
                });

                TryClose();
                return;
            }

            if (!canvas.HasLine)
            {
                capi.ShowChatMessage(Loc.L("err-refine-line"));
                return;
            }

            // 本地先拦一次超上限：直接弹屏幕正中的红字，不等服务端回话
            if (canvas.RemovedCount > canvas.AllowanceSub)
            {
                capi.TriggerIngameError(this, "err-refine-limit", Loc.L("err-refine-limit",
                    WeaponRefine.PercentRemain(canvas.AllowanceSub, Math.Max(1, canvas.BaselineSub))));
                return;
            }

            int[] xs = canvas.PointXs();
            int[] zs = canvas.PointZs();

            capi.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(new RefineStrokeMessage
            {
                Xs = xs,
                Zs = zs,
                KeepX = 0,
                KeepZ = 0,
                ExpectHash = hash,
                Closed = false,
                Brush = false,
                Line = true,
                Side = canvas.Side,
                Extend = GuiElementRefineCanvas.CutExtendToEdge
            });

            // 本地也照着切一刀（和服务端同一套 ApplyCut、同一份数据、同一套参数）。
            // 以前完全等服务端把属性推回来，那条链一断就是"面板切掉了、手上一点没变"；
            // 现在手上那把当场就换网格，服务端那份是权威存档，两边算出来是一样的。
            try
            {
                WeaponRefine.Outcome lo = WeaponRefine.ApplyCut(stack, xs, zs, canvas.Side,
                    GuiElementRefineCanvas.CutExtendToEdge);
                if (lo.Ok)
                {
                    capi.World?.Player?.InventoryManager?.ActiveHotbarSlot?.MarkDirty();
                    capi.World?.Player?.Entity?.RightHandItemSlot?.MarkDirty();
                }
            }
            catch (Exception e)
            {
                capi.Logger.Warning("[freeforge] 本地裁切失败（等服务端同步）: " + e.Message);
            }

            // 切完面板不关：本地先记下这一刀（预览当场削掉、点清空），
            // 面板就停在原地继续修，撤销历史也不会跟着面板没。
            canvas.CommitCutLocal(canvas.Side);
            preview?.TryAddRenderPlane(xs, zs, canvas.Side);
            UpdateStat();
            if (preview != null) preview.Invalidate();
        }

        public override void OnKeyDown(KeyEvent args)
        {
            base.OnKeyDown(args);
            if (args.KeyCode == (int)GlKeys.Back)   // 退格键：删掉最后一个点（没有了就清空）
            {
                canvas.RemoveLastPoint();
                args.Handled = true;
            }
            else if (args.KeyCode == (int)GlKeys.Z && CtrlHeld())
            {
                canvas.UndoSection();
                RefreshModeUi();
                UpdateStat();
                args.Handled = true;
            }
            else if (args.KeyCode == (int)GlKeys.Y && CtrlHeld())
            {
                canvas.RedoSection();
                RefreshModeUi();
                UpdateStat();
                args.Handled = true;
            }
            else if (args.KeyCode == (int)GlKeys.Escape)
            {
                TryClose();
                args.Handled = true;
            }
        }

        private bool CtrlHeld()
        {
            try
            {
                bool[] k = capi.Input.KeyboardKeyState;
                return k[(int)GlKeys.ControlLeft] || k[(int)GlKeys.ControlRight];
            }
            catch { return false; }
        }

        private void OnTitleBarClose()
        {
            TryClose();
        }
    }

    /// <summary>
    /// 面板画布：1/64 网格 + 点线裁剪 / 涂格擦除 / 刃线 / 分区形变。
    /// 全部用 RenderRectangle 直接画，不建 Cairo 纹理，改一笔也不用重建大图。
    /// </summary>
    public class GuiElementRefineCanvas : GuiElement
    {
        public Action OnSubmit;
        public Action OnPreviewChanged;

        private readonly int gw, gh;
        private readonly bool[] solid;      // 面板打开时的料（已有刀口按格子削过；逻辑统计 / 拾取用）
        private readonly bool[] logicSolid;// 逻辑上的料：本会话新切的刀按格子削在这里（统计 / 下一刀预览用）
        private readonly bool[] raw;        // 没被刀口削过的料（三维预览交给平面裁剪画，切边才是直边）
        private readonly bool[] remove;     // 统计 / 2D 面板：这一刀(或擦除)会磨掉的格子
        private readonly bool[] eraseMark;  // 三维预览：这次面板里单格擦除掉的料（刀口不再往这里削，交给平面裁）
        private readonly List<WeaponRefine.CutRec> cuts;   // 之前的刀口
        private readonly List<int> px = new List<int>();
        private readonly List<int> pz = new List<int>();
        private float[] curve;              // 采样后的线（子格坐标，x/z 交替）
        private int curX, curZ;

        private int side = 1;               // +1 = 屏幕下方（刃口侧），-1 = 屏幕上方（刀背侧）

        private readonly List<int> eraseCells = new List<int>();
        private readonly List<int> edgeCells = new List<int>();   // 刃口模式涂抹的格子（一格 = 1/4 体素）
        private readonly List<float[]> edges;   // 已经存下来的刃线（1/64 子格，x/z 交替）
        private readonly List<int> edgeSides;  // 每条刃线各自的开刃侧
        public int EdgeSide { get; private set; }   // 老存档全局开刃侧（+1/-1）
        public int EdgeChoice { get; set; }        // 第三下选的刃线哪一侧开刃（+1/-1）
        public float[] TipLine { get; set; }       // 刀尖过渡红线两端点（1/64 子格 x0,z0,x1,z1）

        // ---------------- 三维预览要读的东西 ----------------

        /// <summary>每体素列的厚度占位（体素下标，-1 = 空列）。</summary>
        public readonly int[] ColLo, ColHi;
        public readonly int VoxGw, VoxGh, MinLo, ThkSub;
        public int Gw => gw;
        public int Gh => gh;
        public List<WeaponSections.Sec> Sections => sections;
        public List<float[]> Edges => edges;
        public List<WeaponRefine.CutRec> Cuts => cuts;

        public float[] Curve => curve;

        /// <summary>
        /// 三维预览用：从还没被刀口按格子削过的料起算（只扣这次面板里涂掉/要磨掉的），
        /// 切边全部交给裁剪平面裁出来，不带按格子挖出来的台阶。
        /// </summary>
        public bool RawSolidAt(int i) => raw[i] && !eraseMark[i];

        /// <summary>当前工作方式。Erase = 单格擦除，Edge = 画刃线，Cut = 划线裁剪，Section = 分区。</summary>
        public RefineMode Mode { get; set; }

        public bool EraseMode => Mode == RefineMode.Erase;

        public bool EdgeMode => Mode == RefineMode.Edge;

        public int EraseCount => eraseCells.Count;

        /// <summary>刃口模式涂抹了几格（还没提交的部分）。</summary>
        public int EdgePaintCount => edgeCells.Count;

        public int EdgeCount => edges.Count;

        /// <summary>第 i 条刃线自己的开刃侧；缺省退回全局刃侧。</summary>
        public int EdgeSideAt(int i)
        {
            if (i >= 0 && i < edgeSides.Count && edgeSides[i] != 0) return edgeSides[i];
            return EdgeSide;
        }

        /// <summary>已保存的刃线总长（1/64 子格）。</summary>
        public float EdgeLenTotalSub => WeaponRefine.EdgeLengthSub(edges);

        /// <summary>当前正在画的那一段长度（1/64 子格）。</summary>
        public float EdgeLenSub
        {
            get
            {
                if (curve == null || curve.Length < 4) return 0f;
                float sum = 0f;
                for (int i = 0; i + 3 < curve.Length; i += 2)
                    sum += WeaponRefine.DistPoint(curve[i], curve[i + 1], curve[i + 2], curve[i + 3]);
                return sum;
            }
        }

        public void ClearErase()
        {
            eraseCells.Clear();
            BuildPreview();
        }

        public void ClearEdgePaint()
        {
            edgeCells.Clear();
            BuildPreview();
        }

        public void ClearPoints()
        {
            px.Clear();
            pz.Clear();
            curve = null;
            EdgeChoice = 0;
            BuildPreview();
        }

        public void ClearEdges()
        {
            edges.Clear();
            TipLine = null;
            BuildPreview();
        }

        public int[] EraseCis() => eraseCells.ToArray();

        public float[] CurvePts => curve;

        /// <summary>
        /// 这一刀已经发出去了：本地先把它记成一刀（削掉那半边、清掉点），
        /// 面板就这么开着继续修，不用关了再开。
        /// </summary>
        public void CommitCutLocal(int cutSide)
        {
            if (curve != null && curve.Length >= 4)
            {
                float minX = Math.Min(curve[0], curve[curve.Length - 2]);
                float maxX = Math.Max(curve[0], curve[curve.Length - 2]);
                cuts.Add(new WeaponRefine.CutRec
                {
                    Side = cutSide >= 0 ? 1 : -1,
                    Extend = CutExtendToEdge,
                    MinX = minX,
                    MaxX = maxX,
                    Pts = curve
                });

                // 本会话新切的刀交给平面裁剪画（切面是平整的一条线），
                // 不再往渲染用的 solid 里按格子挖台阶——挖了再裁就会在切面上留下锯齿缺口。
                // 只削逻辑料：统计、下一刀的预览用。
                for (int z = 0; z < gh; z++)
                for (int x = 0; x < gw; x++)
                {
                    int ci = z * gw + x;
                    if (!logicSolid[ci]) continue;
                    if (WeaponRefine.CutSignedDist(cuts[cuts.Count - 1], x + 0.5f, z + 0.5f) <= 0f)
                        logicSolid[ci] = false;
                }

                // 这一刀切完可能留下跟主体断开的碎块：一并算掉，别让它悬在刀尖上
                WeaponRefine.CullIslands(logicSolid, gw, gh);
            }

            px.Clear();
            pz.Clear();
            curve = null;
            BuildPreview();
        }

        public int[] EdgePaintCis() => edgeCells.ToArray();

        private const int MaxPoints = 16;

        /// <summary>
        /// 划线裁剪一律"切到料边"：端点外沿切线延长，鼠标停在哪一侧就整片切掉哪一侧。
        /// 预览（BuildPreview）、本地先切（CommitCutLocal）、提交给服务端必须同一个值。
        /// </summary>
        public const bool CutExtendToEdge = true;

        public int RemovedCount { get; private set; }
        public int AllowanceSub { get; set; }
        public int BaselineSub { get; set; } = 1;

        public int Side
        {
            get { return side; }
            set { side = value >= 0 ? 1 : -1; }
        }

        public string SideName() => Loc.L(side >= 0 ? "ui-refine-side-down" : "ui-refine-side-up");

        public GuiElementRefineCanvas(ICoreClientAPI capi, ElementBounds bounds,
            int gw, int gh, bool[] raw, bool[] solid, List<WeaponRefine.CutRec> cuts,
            List<float[]> edges, List<WeaponSections.Sec> sections,
            int[] colLo, int[] colHi, int voxGw, int voxGh, int minLo, int thkSub, float thinY = 1f, int edgeSide = 0,
            List<int> edgeSides = null) : base(capi, bounds)
        {
            EdgeSide = edgeSide > 0 ? 1 : (edgeSide < 0 ? -1 : 0);
            this.gw = gw;
            this.thin = thinY > 0.01f ? thinY : 1f;
            this.gh = gh;
            this.raw = raw;
            this.solid = solid;
            this.logicSolid = solid != null ? (bool[])solid.Clone() : null;
            this.cuts = cuts;
            this.edges = edges ?? new List<float[]>();
            this.edgeSides = edgeSides != null ? new List<int>(edgeSides) : new List<int>();
            this.sections = sections ?? new List<WeaponSections.Sec>();
            // 分区沿长度取一段、宽度方向永远整条覆盖：老存档里宽度没框满的一律补齐，
            // 不然同一段料会被切成"选中的半条跟着转、剩下的半条原地留"的碎条
            for (int i = 0; i < this.sections.Count; i++)
            {
                WeaponSections.Sec s = this.sections[i];
                if (s == null) continue;
                s.Z0 = 0;
                s.Z1 = gh;
            }
            RebuildSpaces();
            MarkRecorded(SectionData());
            ColLo = colLo ?? new int[1] { -1 };
            ColHi = colHi ?? new int[1] { -1 };
            VoxGw = voxGw;
            VoxGh = voxGh;
            MinLo = minLo;
            ThkSub = thkSub;
            remove = new bool[gw * gh];
            eraseMark = new bool[gw * gh];
            curX = gw / 2;
            curZ = gh / 2;
        }

        // ---------------- 分区形变 ----------------

        /// <summary>模型这个位置上料的顶面高度（子格单位）。空列返回顶面平面，用来让框线贴着料走。</summary>
        public float TopAt(float x, float z)
        {
            int vx = (int)Math.Floor(x / 4f), vz = (int)Math.Floor(z / 4f);
            if (vx < 0 || vz < 0 || vx >= VoxGw || vz >= VoxGh) return ThkSub;
            int hi = ColHi[vz * VoxGw + vx];
            if (hi < 0) return CompressY(ThkSub);
            return CompressY((hi - MinLo + 1) * 4f);
        }

        /// <summary>模型厚度坐标 → 预览厚度坐标（和手持网格一样按 thin 压扁）。</summary>
        private float CompressY(float y)
        {
            if (thin >= 0.999f) return y;
            return ThkSub * 0.5f + (y - ThkSub * 0.5f) * thin;
        }

        private readonly List<WeaponSections.Sec> sections;
        private readonly float thin = 1f;
        private float[] lastRecordedData;
        private int lastRecordedCount;
        public float ThinScale => thin;
        private bool selDragging, rotDragging;
        private int selX0, selZ0, selX1, selZ1;
        private int selSpace = -1;
        private WeaponSections.Sec rotTarget;
        private float rotStartAngle, rotGrabAngle;

        // 每一层的"回模型坐标"变换，按创建顺序算
        private SecXform[] spaces = new SecXform[0];

        public SecXform[] Spaces() => spaces;

        public void RebuildSpaces()
        {
            spaces = SecTree.Spaces(sections);
            if (SelectedSection != null && !sections.Contains(SelectedSection)) SelectedSection = null;
        }

        /// <summary>某一块所在那一层（就是它自己转完之后）的变换。</summary>
        public SecXform SpaceOf(WeaponSections.Sec s)
        {
            if (s == null) return SecXform.Ident;
            for (int i = 0; i < sections.Count && i < spaces.Length; i++)
                if (ReferenceEquals(sections[i], s)) return spaces[i];
            return SecXform.Of(s);
        }

        public SecXform SpaceAt(int i)
        {
            return i >= 0 && i < spaces.Length ? spaces[i] : SecXform.Ident;
        }

        /// <summary>框选是在哪一层里画的。</summary>
        public int SelSpace => selSpace;

        // 每一块在屏幕（缓冲坐标）上的框，画的时候顺手存一份：
        // 用来判断"这次点下去是在哪一层框选"，以及"点到了哪一块"
        public readonly List<float[]> SecQuads = new List<float[]>();

        public void ClearQuads() { SecQuads.Clear(); }

        public void SetQuad(int i, float[] xs, float[] ys)
        {
            while (SecQuads.Count <= i) SecQuads.Add(new float[8]);
            float[] q = SecQuads[i];
            for (int k = 0; k < 4; k++)
            {
                q[k * 2] = xs[k];
                q[k * 2 + 1] = ys[k];
            }
        }

        /// <summary>鼠标落在哪一层的框里（越靠后越深）。-1 = 原始模型。</summary>
        public int SpaceAtScreen(float mx, float my)
        {
            int best = -1;
            int n = Math.Min(SecQuads.Count, sections.Count);
            for (int i = 0; i < n; i++)
                if (InQuad(SecQuads[i], mx, my)) best = i;
            return best;
        }

        private static bool InQuad(float[] q, float x, float y)
        {
            bool neg = false, pos = false;
            for (int k = 0; k < 4; k++)
            {
                int j = (k + 1) & 3;
                float ax = q[k * 2], ay = q[k * 2 + 1];
                float bx = q[j * 2], by = q[j * 2 + 1];
                float cr = (bx - ax) * (y - ay) - (by - ay) * (x - ax);
                if (cr < 0f) neg = true; else if (cr > 0f) pos = true;
                if (neg && pos) return false;
            }
            return true;
        }

        /// <summary>某一块的父层变换（它在哪一层里被框出来的）——给"原位灰框"用。</summary>
        public SecXform ParentSpaceOf(WeaponSections.Sec s)
        {
            if (s == null || s.Parent < 0 || s.Parent >= spaces.Length) return SecXform.Ident;
            return spaces[s.Parent];
        }

        /// <summary>分区最大转角：超过 45° 就会自己打结，硬限住。</summary>
        public const float SectionMaxDeg = 15f;

        public int SectionCount => sections.Count;

        public float SectionMaxAngle()
        {
            float m = 0f;
            for (int i = 0; i < sections.Count; i++)
                if (Math.Abs(sections[i].Angle) > Math.Abs(m)) m = sections[i].Angle;
            return m;
        }

        /// <summary>交给服务端解析的全部分区（每块 8 个数：框 4 + 角度 + 位移 2 + 父层）。</summary>
        public float[] SectionData()
        {
            return SectionDataOf(sections.Count);
        }

        private float[] SectionDataOf(int count)
        {
            int n = Math.Max(0, Math.Min(count, sections.Count));
            var raw2 = new float[n * 8];
            for (int i = 0; i < n; i++)
            {
                WeaponSections.Sec s = sections[i];
                raw2[i * 8] = s.X0;
                raw2[i * 8 + 1] = s.X1;
                raw2[i * 8 + 2] = s.Z0;
                raw2[i * 8 + 3] = s.Z1;
                raw2[i * 8 + 4] = s.Angle;
                raw2[i * 8 + 5] = s.OffX;
                raw2[i * 8 + 6] = s.OffZ;
                raw2[i * 8 + 7] = s.Parent;
            }
            return raw2;
        }

        private static bool SameData(float[] a, float[] b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (Math.Abs(a[i] - b[i]) > 0.0001f) return false;
            return true;
        }

        /// <summary>
        /// 这一次点击「记录」要入队的弯折列表：每新框选一段就各自生成一份累计快照，
        /// 顺序就是框选顺序；只改了已有选区时则记录一份最终形状。
        /// </summary>
        public List<WeaponSections.Sec[]> NewBendSnapshots()
        {
            var res = new List<WeaponSections.Sec[]>();
            if (sections.Count == 0) return res;

            float[] prev = lastRecordedData;
            if (sections.Count > lastRecordedCount)
            {
                for (int n = lastRecordedCount + 1; n <= sections.Count; n++)
                {
                    float[] data = SectionDataOf(n);
                    if (SameData(data, prev)) continue;
                    res.Add(WeaponBends.SnapshotOf(sections.GetRange(0, n)));
                    prev = data;
                }
            }

            if (res.Count == 0)
            {
                float[] cur = SectionData();
                if (!SameData(cur, lastRecordedData))
                    res.Add(WeaponBends.SnapshotOf(sections));
            }
            return res;
        }

        public void ClearSections()
        {
            if (sections.Count == 0) return;
            PushUndo();
            sections.Clear();
            SelectedSection = null;
            RebuildSpaces();
            OnPreviewChanged?.Invoke();
        }

        /// <summary>把当前区域换成给定分区（清除待锻打记录后回到已生效的形状）。</summary>
        public void ReplaceSections(List<WeaponSections.Sec> src)
        {
            sections.Clear();
            if (src != null)
            {
                for (int i = 0; i < src.Count; i++)
                {
                    WeaponSections.Sec s = src[i];
                    if (s == null) continue;
                    sections.Add(new WeaponSections.Sec
                    {
                        X0 = s.X0,
                        X1 = s.X1,
                        Z0 = 0,
                        Z1 = gh,
                        Angle = s.Angle,
                        OffX = s.OffX,
                        OffZ = s.OffZ,
                        Parent = s.Parent
                    });
                }
            }
            SelectedSection = null;
            moveTarget = null;
            rotTarget = null;
            selDragging = false;
            DragInfo = null;
            RebuildSpaces();
            MarkRecorded(SectionData());
            OnPreviewChanged?.Invoke();
        }

        /// <summary>这一次「记录」已经发给服务端排队，记下当时的快照防止重复提交。</summary>
        public void MarkRecorded(float[] data)
        {
            lastRecordedData = data == null ? new float[0] : (float[])data.Clone();
            lastRecordedCount = sections.Count;
        }

        /// <summary>记录完一段弯折后清掉本地撤销/重做，避免撤销到已经排进服务端队列的状态。</summary>
        public void ClearHistory()
        {
            undoStack.Clear();
            redoStack.Clear();
            pendingUndo = null;
        }

        // ---------------- 撤销 / 重做（选区很容易点错，必须能退一步） ----------------

        // 撤销栈放进静态：做完一刀面板会关掉再自动打开，历史不能跟着面板一起没
        private static readonly List<float[]> undoStack = new List<float[]>();
        private static readonly List<float[]> redoStack = new List<float[]>();
        private static ItemStack undoOwner;
        private float[] pendingUndo;

        /// <summary>换了另一件胚料就清空历史；同一件（面板关了再开）继续用。</summary>
        public static void BindOwner(ItemStack stack)
        {
            if (ReferenceEquals(undoOwner, stack)) return;
            undoOwner = stack;
            undoStack.Clear();
            redoStack.Clear();
        }

        public bool CanUndo => undoStack.Count > 0;
        public bool CanRedo => redoStack.Count > 0;

        /// <summary>把当前所有分区、划线的点、涂着的刃口格打一份快照（撤销要一把退干净）。</summary>
        private float[] Snapshot()
        {
            int n = sections.Count;
            int np = px.Count;
            int ne = edgeCells.Count;
            var a = new float[2 + n * 8 + 1 + np * 2 + 1 + ne];
            int k = 0;
            a[k++] = n;
            a[k++] = SelectedSection == null ? -1 : sections.IndexOf(SelectedSection);
            for (int i = 0; i < n; i++)
            {
                WeaponSections.Sec s = sections[i];
                a[k++] = s.X0;
                a[k++] = s.X1;
                a[k++] = s.Z0;
                a[k++] = s.Z1;
                a[k++] = s.Angle;
                a[k++] = s.OffX;
                a[k++] = s.OffZ;
                a[k++] = s.Parent;
            }
            a[k++] = np;
            for (int i = 0; i < np; i++) { a[k++] = px[i]; a[k++] = pz[i]; }
            a[k++] = ne;
            for (int i = 0; i < ne; i++) a[k++] = edgeCells[i];
            return a;
        }

        private void Restore(float[] a)
        {
            if (a == null || a.Length < 2) return;

            sections.Clear();
            edgeCells.Clear();
            px.Clear();
            pz.Clear();

            int k = 0;
            int n = (int)a[k++];
            int sel = (int)a[k++];
            for (int i = 0; i < n && k + 7 < a.Length; i++)
            {
                var s = new WeaponSections.Sec
                {
                    X0 = (int)a[k + 0],
                    X1 = (int)a[k + 1],
                    Z0 = (int)a[k + 2],
                    Z1 = (int)a[k + 3],
                    Angle = a[k + 4],
                    OffX = a[k + 5],
                    OffZ = a[k + 6],
                    Parent = (int)a[k + 7]
                };
                k += 8;
                sections.Add(s);
            }

            if (k < a.Length)
            {
                int np = (int)a[k++];
                for (int i = 0; i < np && k + 1 < a.Length; i++)
                {
                    px.Add((int)a[k]);
                    pz.Add((int)a[k + 1]);
                    k += 2;
                }
            }
            if (k < a.Length)
            {
                int ne = (int)a[k++];
                for (int i = 0; i < ne && k < a.Length; i++) edgeCells.Add((int)a[k++]);
            }

            RebuildSpaces();
            SelectedSection = sel >= 0 && sel < sections.Count ? sections[sel] : null;
            curve = HasLine ? WeaponRefine.SampleCurve(px.ToArray(), pz.ToArray()) : null;
            BuildPreview();
            OnPreviewChanged?.Invoke();
        }

        /// <summary>改之前先存一份（改一步就能退一步）。</summary>
        public void PushUndo()
        {
            undoStack.Add(Snapshot());
            if (undoStack.Count > 60) undoStack.RemoveAt(0);
            redoStack.Clear();
        }

        /// <summary>拖动类操作：真的动了才记一步，点了没拖不算。</summary>
        private void CommitPendingUndo()
        {
            if (pendingUndo == null) return;
            undoStack.Add(pendingUndo);
            if (undoStack.Count > 60) undoStack.RemoveAt(0);
            redoStack.Clear();
            pendingUndo = null;
        }

        private void BeginPendingUndo()
        {
            pendingUndo = Snapshot();
        }

        private void DropPendingUndo()
        {
            pendingUndo = null;
        }

        /// <summary>一次拖动（一次涂抹）开始时记一步：松手才算数，中间不会塞满撤销栈。</summary>
        public void BeginStrokeUndo()
        {
            BeginPendingUndo();
        }

        public void EndStrokeUndo(bool changed)
        {
            if (changed) CommitPendingUndo();
            else DropPendingUndo();
        }

        public bool CanUndoNow => pendingUndo != null || undoStack.Count > 0;

        public void UndoSection()
        {
            if (undoStack.Count == 0) return;
            redoStack.Add(Snapshot());
            float[] a = undoStack[undoStack.Count - 1];
            undoStack.RemoveAt(undoStack.Count - 1);
            pendingUndo = null;
            Restore(a);
        }

        public void RedoSection()
        {
            if (redoStack.Count == 0) return;
            undoStack.Add(Snapshot());
            float[] a = redoStack[redoStack.Count - 1];
            redoStack.RemoveAt(redoStack.Count - 1);
            pendingUndo = null;
            Restore(a);
        }

        private static float AngleDeg(float pvx, float pvz, float x, float z)
            => (float)(Math.Atan2(z - pvz, x - pvx) * 180.0 / Math.PI);

        /// <summary>把分区旋到鼠标方向：抓住的那一条跟着指针走，最大 ±45°。</summary>
        private void DragSection(int cx, int cz)
        {
            if (rotTarget == null) return;

            // 手贴在转轴上时角度没有意义，直接不动，免得一下甩到 ±45°
            float hx = cx + 0.5f, hz = cz + 0.5f;
            float ddx = hx - rotTarget.PivotX, ddz = hz - rotTarget.PivotZ;
            if (ddx * ddx + ddz * ddz < 9f) return;

            float cur = AngleDeg(rotTarget.PivotX, rotTarget.PivotZ, hx, hz);
            float d = cur - rotGrabAngle;
            while (d > 180f) d -= 360f;
            while (d < -180f) d += 360f;

            float deg = rotStartAngle + d;
            if (deg > SectionMaxDeg) deg = SectionMaxDeg;
            if (deg < -SectionMaxDeg) deg = -SectionMaxDeg;

            if (Math.Abs(deg - rotTarget.Angle) > 0.01f)
            {
                CommitPendingUndo();
                rotTarget.Angle = deg;
                OnPreviewChanged?.Invoke();
            }
        }

        /// <summary>把一块分区的四角按旋转算到屏幕坐标。</summary>
        private void SectionCorners(WeaponSections.Sec s, double ox, double oy, double cw, float[] sx, float[] sy)
        {
            float rad = s.Angle * (float)Math.PI / 180f;
            float ca = (float)Math.Cos(rad), sa = (float)Math.Sin(rad);
            float pvx = s.PivotX, pvz = s.PivotZ;
            float[] gx = { s.X0, s.X1, s.X1, s.X0 };
            float[] gz = { s.Z0, s.Z0, s.Z1, s.Z1 };

            for (int i = 0; i < 4; i++)
            {
                float dx = gx[i] - pvx, dz = gz[i] - pvz;
                float rx = pvx + dx * ca - dz * sa;
                float rz = pvz + dx * sa + dz * ca;
                sx[i] = (float)(ox + rx * cw);
                sy[i] = (float)(oy + (gh - rz) * cw);
            }
        }

        private void DrawScreenSeg(float x0, float y0, float x1, float y1, float z, int color, float thick)
        {
            float dx = x1 - x0, dy = y1 - y0;
            int steps = (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy))) + 1;
            if (steps < 1) steps = 1;
            if (steps > 3000) steps = 3000;

            for (int s = 0; s < steps; s++)
            {
                float t = steps <= 1 ? 0f : (float)s / (steps - 1);
                api.Render.RenderRectangle(x0 + dx * t, y0 + dy * t, z, thick, thick, color);
            }
        }

        /// <summary>分区：整块画成旋转后的半透明四边形（按行扫描填充，边缘是直的，不再是格子堆）。</summary>
        private void DrawSections(double ox, double oy, double cw)
        {
            float[] sx = new float[4];
            float[] sy = new float[4];

            for (int i = 0; i < sections.Count; i++)
            {
                WeaponSections.Sec s = sections[i];
                SectionCorners(s, ox, oy, cw, sx, sy);

                bool rotated = Math.Abs(s.Angle) > 0.01f;
                int fill = rotated ? unchecked((int)0x46E39A3C) : unchecked((int)0x3C4BC8FF);
                int line = rotated ? unchecked((int)0xFFF0AC55) : unchecked((int)0xFF6FD3FF);

                FillPoly4(sx, sy, 61.4f, fill, ox, oy, gw * cw, gh * cw);

                for (int k = 0; k < 4; k++)
                {
                    int j = (k + 1) & 3;
                    DrawScreenSeg(sx[k], sy[k], sx[j], sy[j], 61.8f, line, 2f);
                }

                // 转轴点（绕它旋转的那一端）
                double pvxp = ox + s.PivotX * cw;
                double pvyp = oy + (gh - s.PivotZ) * cw;
                api.Render.RenderRectangle((float)(pvxp - 3), (float)(pvyp - 3), 62f, 6f, 6f, line);
            }

            if (selDragging)
            {
                int x0 = Math.Min(selX0, selX1), x1 = Math.Max(selX0, selX1);
                int z0 = Math.Min(selZ0, selZ1), z1 = Math.Max(selZ0, selZ1);
                float px0 = (float)(ox + x0 * cw);
                float py0 = (float)(oy + (gh - z1 - 1) * cw);
                float pw = (float)((x1 - x0 + 1) * cw);
                float ph = (float)((z1 - z0 + 1) * cw);

                api.Render.RenderRectangle(px0, py0, 61.4f, pw, ph, unchecked((int)0x3448D6FF));
                DrawScreenSeg(px0, py0, px0 + pw, py0, 61.9f, unchecked((int)0xFF8FE0FF), 2f);
                DrawScreenSeg(px0, py0 + ph, px0 + pw, py0 + ph, 61.9f, unchecked((int)0xFF8FE0FF), 2f);
                DrawScreenSeg(px0, py0, px0, py0 + ph, 61.9f, unchecked((int)0xFF8FE0FF), 2f);
                DrawScreenSeg(px0 + pw, py0, px0 + pw, py0 + ph, 61.9f, unchecked((int)0xFF8FE0FF), 2f);
            }
        }

        /// <summary>凸四边形按行扫描填充（每行一条 1px 横条），裁到网格区域内。</summary>
        private void FillPoly4(float[] sx, float[] sy, float z, int color,
            double ox, double oy, double areaW, double areaH)
        {
            float minY = float.MaxValue, maxY = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                if (sy[i] < minY) minY = sy[i];
                if (sy[i] > maxY) maxY = sy[i];
            }

            int y0 = (int)Math.Floor(minY);
            int y1 = (int)Math.Ceiling(maxY);
            int clampTop = (int)oy;
            int clampBot = (int)(oy + areaH);

            if (y0 < clampTop) y0 = clampTop;
            if (y1 > clampBot) y1 = clampBot;

            float clampL = (float)ox;
            float clampR = (float)(ox + areaW);

            for (int y = y0; y < y1; y++)
            {
                float fy = y + 0.5f;
                float lo = float.MaxValue, hi = float.MinValue;

                for (int i = 0; i < 4; i++)
                {
                    int j = (i + 1) & 3;
                    float ay = sy[i], by = sy[j];
                    if ((fy < ay && fy < by) || (fy >= ay && fy >= by)) continue;

                    float t = (fy - ay) / (by - ay);
                    float x = sx[i] + (sx[j] - sx[i]) * t;
                    if (x < lo) lo = x;
                    if (x > hi) hi = x;
                }

                if (hi <= lo) continue;
                if (lo < clampL) lo = clampL;
                if (hi > clampR) hi = clampR;
                if (hi <= lo) continue;

                api.Render.RenderRectangle(lo, y, z, hi - lo, 1f, color);
            }
        }

        public bool HasLine => px.Count >= 2;

        public int[] PointXs() => px.ToArray();
        public int[] PointZs() => pz.ToArray();

        public void RemoveLastPoint()
        {
            if (px.Count > 0)
            {
                PushUndo();
                px.RemoveAt(px.Count - 1);
                pz.RemoveAt(pz.Count - 1);
            }
            RebuildCurve();
        }

        private void RebuildCurve()
        {
            curve = HasLine ? WeaponRefine.SampleCurve(px.ToArray(), pz.ToArray()) : null;
            BuildPreview();
        }

        public void RebuildPreviewPublic()
        {
            BuildPreview();
        }

        // ---------------- 三维模型上的操作入口 ----------------
        // 三维预览只负责"打到哪个格子"，真正的改状态都留在这一层，两个视图共用一套数据。

        public bool IsSolidCell(int gx, int gz)
            => gx >= 0 && gx < gw && gz >= 0 && gz < gh && solid[gz * gw + gx];

        /// <summary>这一格的 r 格范围内有没有料（刃线允许贴着轮廓外侧一格走）。</summary>
        public bool NearSolid(int gx, int gz, int r)
        {
            for (int dz2 = -r; dz2 <= r; dz2++)
            for (int dx2 = -r; dx2 <= r; dx2++)
                if (IsSolidCell(gx + dx2, gz + dz2)) return true;
            return false;
        }

        /// <summary>在模型上点一个点（划线）。两点成线：已经有起止两点了，这一下当成新的起点。</summary>
        public bool AddPointAt(int gx, int gz)
        {
            // 点哪就是哪：料外、空气里照样落点，不吸格也不贴轮廓
            if (gx < -32) gx = -32; else if (gx > gw - 1 + 32) gx = gw - 1 + 32;
            if (gz < -32) gz = -32; else if (gz > gh - 1 + 32) gz = gh - 1 + 32;
            if (gw <= 0 || gh <= 0) return false;

            PushUndo();
            if (px.Count >= 2)
            {
                px.Clear();
                pz.Clear();
            }
            px.Add(gx);
            pz.Add(gz);
            RebuildCurve();
            return true;
        }

        /// <summary>划线已经点了几个点（1 = 起点，2 = 起点+终点，第 3 下确认裁切）。</summary>
        public int PointCount => px.Count;

        public bool IsEraseCell(int gx, int gz)
        {
            if (gx < 0 || gx >= gw || gz < 0 || gz >= gh) return false;
            return eraseCells.Contains(gz * gw + gx);
        }

        /// <summary>涂 / 擦一格（模型上拖笔用）。</summary>
        public bool SetEraseCell(int gx, int gz, bool on)
        {
            if (!IsSolidCell(gx, gz)) return false;
            int ci = gz * gw + gx;
            int at = eraseCells.IndexOf(ci);
            if (on)
            {
                if (at >= 0) return false;
                eraseCells.Add(ci);
            }
            else
            {
                if (at < 0) return false;
                eraseCells.RemoveAt(at);
            }
            BuildPreview();
            return true;
        }

        /// <summary>涂 / 擦一格刃口（刃口模式拖笔用）。</summary>
        public bool SetEdgeCell(int gx, int gz, bool on)
        {
            // 刃线是沿着外轮廓走的，斜边上一格一格是错开的：
            // 拖笔中间补的那几格常常正好落在轮廓外面一点点。
            // 只认"实心格"的话，斜边中段整段补不上，看起来就是中间断一块。
            // 这里放宽到"离料 1 格以内都算"，离料很远的空气照样涂不上。
            if (!NearSolid(gx, gz, 1)) return false;
            int ci = gz * gw + gx;
            int at = edgeCells.IndexOf(ci);
            if (on)
            {
                if (at >= 0) return false;
                edgeCells.Add(ci);
            }
            else
            {
                if (at < 0) return false;
                edgeCells.RemoveAt(at);
            }
            BuildPreview();
            return true;
        }

        public bool IsEdgeCell(int gx, int gz)        {
            if (gx < 0 || gx >= gw || gz < 0 || gz >= gh) return false;
            return edgeCells.Contains(gz * gw + gx);
        }

        /// <summary>点中的分区：按"哪一层把它框住"逐层判，最里面那层优先。</summary>
        public WeaponSections.Sec HitSectionAt(float x, float z)
        {
            return SecTree.Deepest(sections, spaces, x, z);
        }

        /// <summary>当前选中的分区（预览里按它洗色、画手柄）。</summary>
        public WeaponSections.Sec SelectedSection;

        public void Select(WeaponSections.Sec s)
        {
            if (ReferenceEquals(SelectedSection, s)) return;
            SelectedSection = s;
            OnPreviewChanged?.Invoke();
        }

        /// <summary>整体平移：把这一块里的料（连同它的框）一起按整数格挪，不能挪出锻造面。</summary>
        public void BeginMove(WeaponSections.Sec s, float x, float z)
        {
            moveTarget = s;
            BeginPendingUndo();
            moveStartOffX = s.OffX;
            moveStartOffZ = s.OffZ;
            moveOffX = x;
            moveOffZ = z;
        }

        /// <summary>按"从按下那点开始的位移"挪（单位：子格，4 子格 = 1 体素）。永远从起始位置重算，不累积误差。</summary>
        public void MoveByCells(float dx, float dz, bool snap)
        {
            if (moveTarget == null) return;

            // 拖动的增量是在模型坐标里量的，先转回"它所在那一层"（嵌套的分区是斜的，直接加会跑偏）
            // 位移是向量，只能转方向，不能减平移量
            ParentSpaceOf(moveTarget).InvVec(dx, dz, out float lx, out float lz);
            dx = lx; dz = lz;

            float stepX = (float)Math.Round(dx);
            float stepZ = (float)Math.Round(dz);
            if (snap)                       // 按住 Ctrl：对齐到整格体素
            {
                stepX = (float)Math.Round(dx / 4f) * 4f;
                stepZ = (float)Math.Round(dz / 4f) * 4f;
            }
            ApplyMove(moveStartOffX + stepX, moveStartOffZ + stepZ);
        }

        private void ApplyMove(float offX, float offZ)
        {
            WeaponSections.Sec s = moveTarget;
            if (s == null) return;

            // 允许块一部分挪出锻造面（折弯时刀尖本来就会甩出去），只要别整块跑没影
            float lim = Math.Max(gw, gh);
            if (offX > lim) offX = lim;
            if (offX < -lim) offX = -lim;
            if (offZ > lim) offZ = lim;
            if (offZ < -lim) offZ = -lim;

            if (Math.Abs(offX - s.OffX) < 0.001f && Math.Abs(offZ - s.OffZ) < 0.001f) return;

            CommitPendingUndo();
            s.OffX = offX;
            s.OffZ = offZ;
            RebuildSpaces();
            // 状态行上的实时位移读数（单位：体素），拖的时候一眼看得出挪了多少
            DragInfo = "Δ " + (offX / 4f).ToString("+0.##;-0.##;0")
                     + ", " + (offZ / 4f).ToString("+0.##;-0.##;0");
            OnPreviewChanged?.Invoke();
        }

        /// <summary>拖动中的实时读数（状态行显示），松开就清掉。</summary>
        public string DragInfo;

        public void EndMove()
        {
            if (moveTarget == null) return;
            moveTarget = null;
            DragInfo = null;
            OnPreviewChanged?.Invoke();
        }

        public bool IsMoving => moveTarget != null;

        private WeaponSections.Sec moveTarget;
        private float moveStartOffX, moveStartOffZ;
        private float moveOffX, moveOffZ;

        public void BeginRotate(WeaponSections.Sec s, float x, float z)
        {
            rotTarget = s;
            BeginPendingUndo();
            rotStartAngle = s.Angle;
            // 抓角度的中心是屏幕上看到的那个转轴（连父层一起算过）
            SpaceOf(s).Apply(s.PivotX, s.PivotZ, out float pvx, out float pvz);
            rotGrabAngle = AngleDeg(pvx, pvz, x, z);
        }

        public void DragRotate(float x, float z, bool snap)
        {
            if (rotTarget == null) return;

            SpaceOf(rotTarget).Apply(rotTarget.PivotX, rotTarget.PivotZ, out float pvx, out float pvz);
            float ddx = x - pvx, ddz = z - pvz;
            if (ddx * ddx + ddz * ddz < 9f) return;

            float cur = AngleDeg(pvx, pvz, x, z);
            float d = cur - rotGrabAngle;
            while (d > 180f) d -= 360f;
            while (d < -180f) d += 360f;

            float deg = rotStartAngle + d;
            if (snap) deg = (float)Math.Round(deg / 5f) * 5f;   // 按住 Ctrl：每 5° 一跳
            if (deg > SectionMaxDeg) deg = SectionMaxDeg;
            if (deg < -SectionMaxDeg) deg = -SectionMaxDeg;
            if (Math.Abs(deg - rotTarget.Angle) < 0.05f) return;

            rotTarget.Angle = deg;
            RebuildSpaces();
            DragInfo = "∠ " + deg.ToString("0.0") + "°";
            OnPreviewChanged?.Invoke();
        }

        public void EndRotate()
        {
            if (rotTarget == null) return;
            rotTarget = null;
            DragInfo = null;
            OnPreviewChanged?.Invoke();
        }

        public void BeginSel(int space, int gx, int gz)
        {
            selSpace = space;
            selX0 = selX1 = gx;
            selZ0 = selZ1 = gz;
            selDragging = true;
        }

        /// <summary>框选吸附到整格体素（1 体素 = 4 细格），不然框会越框越歪、越难对齐。</summary>
        public static int SnapVox(float v)
        {
            return (int)Math.Round(v / (float)WeaponGeometry.SubDiv) * WeaponGeometry.SubDiv;
        }

        public void DragSel(int gx, int gz)
        {
            if (!selDragging) return;
            selX1 = gx;
            selZ1 = gz;
        }

        public void EndSel()
        {
            if (!selDragging) return;
            selDragging = false;

            int x0 = Math.Min(selX0, selX1), x1 = Math.Max(selX0, selX1);
            int z0 = Math.Min(selZ0, selZ1), z1 = Math.Max(selZ0, selZ1);

            // 框到胚料外面去没什么意义，收回到胚料范围里（旋转过的料仍然按它自己那层的范围算）
            if (x0 < 0) x0 = 0;
            if (z0 < 0) z0 = 0;
            if (x1 > gw) x1 = gw;
            if (z1 > gh) z1 = gh;
            if (x1 - x0 < 1 || z1 - z0 < 1) return;
            // 手一抖拉出个一格的小框就多一块分区，几块套起来整把刀会缩成一团；太小的当误触丢掉
            if (x1 - x0 < 8 && z1 - z0 < 8) return;

            // 兜底：起框时没认出层（在空白平面上拉起来的），按框中心落在哪一块里补上父层。
            // 少了这一步，新块就是"最外层"的，它盖住的料会按没转过的位置摆回去——看着就是跳回起始位置。
            if (selSpace < 0 && sections.Count > 0)
            {
                int d = SecTree.DeepestIndex(sections, SecTree.Spaces(sections),
                    (x0 + x1) * 0.5f, (z0 + z1) * 0.5f);
                if (d >= 0 && d < sections.Count) selSpace = d;
            }

            PushUndo();
            // 框选沿长度取一段，宽度方向整条覆盖（分区本来就是"整段截面一起转"）
            sections.Add(new WeaponSections.Sec
            {
                X0 = x0,
                X1 = x1 + 1,
                Z0 = 0,
                Z1 = gh,
                Angle = 0f,
                // 框在哪一层里：这才是"折第二道弯"的根
                Parent = selSpace
            });
            RebuildSpaces();
            // 新建的这块直接选中，接着就能拖身子 / 拧手柄
            SelectedSection = sections[sections.Count - 1];
            OnPreviewChanged?.Invoke();
        }

        /// <summary>正在框选时的矩形（格坐标），给三维预览描边用。</summary>
        public bool GetSelRect(out int x0, out int z0, out int x1, out int z1)
        {
            x0 = Math.Min(selX0, selX1);
            x1 = Math.Max(selX0, selX1);
            z0 = Math.Min(selZ0, selZ1);
            z1 = Math.Max(selZ0, selZ1);
            return selDragging;
        }

        public bool IsRotating => rotTarget != null;

        public override void RenderInteractiveElements(float deltaTime)
        {
            double rx = Bounds.renderX, ry = Bounds.renderY;
            ToGrid(out double ox, out double oy, out double cw);

            api.Render.RenderRectangle((float)rx, (float)ry, 60f,
                (float)Bounds.OuterWidth, (float)Bounds.OuterHeight, unchecked((int)0xFF20242A));
            api.Render.RenderRectangle((float)ox, (float)oy, 60.5f, (float)(cw * gw), (float)(cw * gh),
                unchecked((int)0xFF101214));

            // 按弧线裁显示：每一列算出"留下的上界/下界"，用连续高度画，
            // 不再是一格一格的台阶；同时把跟主体不相连的孤立料一起去掉。
            bool[] empty = new bool[gw];
            double[] zTopArr = new double[gw], zBotArr = new double[gw];
            bool haveStroke = curve != null && px.Count >= 2 && curve.Length >= 4;
            float strokeMinX = 0f, strokeMaxX = 0f;
            if (px.Count >= 2)
            {
                strokeMinX = Math.Min(px[0], px[px.Count - 1]);
                strokeMaxX = Math.Max(px[0], px[px.Count - 1]);
            }

            for (int x = 0; x < gw; x++)
            {
                int lo = -1, hi = -1;
                for (int z = 0; z < gh; z++)
                    if (raw[z * gw + x]) { if (lo < 0) lo = z; hi = z; }

                if (lo < 0) { empty[x] = true; continue; }

                double zTop = hi + 1.0, zBot = lo;
                float zc;

                for (int k = 0; k < cuts.Count; k++)
                {
                    WeaponRefine.CutRec c = cuts[k];
                    if (!c.Extend && (x + 0.5f < c.MinX || x + 0.5f > c.MaxX)) continue;
                    bool ok = c.Extend
                        ? WeaponRefine.ZAtXExt(c.Pts, x + 0.5f, out zc, out _)
                        : WeaponRefine.ZAtX(c.Pts, x + 0.5f, out zc);
                    if (!ok) continue;
                    // 只切两点之间的刀口：这一列的切点落在端点以外就不参与轮廓
                    if (c.Bounded && !WeaponRefine.InsideSpan(c.Pts, x + 0.5f, zc)) continue;
                    if (c.Side > 0) { if (zc > zBot) zBot = zc; }
                    else { if (zc < zTop) zTop = zc; }
                }

                if (haveStroke)
                {
                    float zs2 = 0f;
                    bool ok = x + 0.5f >= strokeMinX && x + 0.5f <= strokeMaxX
                              && WeaponRefine.ZAtX(curve, x + 0.5f, out zs2);

                    if (ok)
                    {
                        if (side > 0) { if (zs2 > zBot) zBot = zs2; }
                        else { if (zs2 < zTop) zTop = zs2; }
                    }
                }

                if (zTop <= zBot) { empty[x] = true; continue; }
                zTopArr[x] = zTop;
                zBotArr[x] = zBot;
            }

            // 孤立料：按格子把量程填成占位，取和主体相连的最大一块，其余当作不存在
            {
                bool[] occ = new bool[gw * gh];
                for (int x = 0; x < gw; x++)
                {
                    if (empty[x]) continue;
                    int z0 = (int)Math.Floor(zBotArr[x]), z1 = (int)Math.Ceiling(zTopArr[x]);
                    if (z0 < 0) z0 = 0;
                    if (z1 > gh) z1 = gh;
                    for (int z = z0; z < z1; z++)
                        if (raw[z * gw + x]) occ[z * gw + x] = true;
                }

                if (WeaponRefine.CullIslands(occ, gw, gh))
                {
                    for (int x = 0; x < gw; x++)
                    {
                        if (empty[x]) continue;
                        int lo = -1, hi = -1;
                        for (int z = 0; z < gh; z++)
                            if (occ[z * gw + x]) { if (lo < 0) lo = z; hi = z; }
                        if (lo < 0) { empty[x] = true; continue; }
                        if (zTopArr[x] > hi + 1) zTopArr[x] = hi + 1;
                        if (zBotArr[x] < lo) zBotArr[x] = lo;
                        if (zTopArr[x] <= zBotArr[x]) empty[x] = true;
                    }
                }
            }

            for (int x = 0; x < gw; x++)
            {
                if (empty[x]) continue;
                double pxx = ox + x * cw;
                double yTop = oy + (gh - zTopArr[x]) * cw;
                double yBot = oy + (gh - zBotArr[x]) * cw;
                int col = ((x / 4) % 2 == 0) ? unchecked((int)0xFF9A9A96) : unchecked((int)0xFF8C8C88);
                api.Render.RenderRectangle((float)pxx, (float)yTop, 61f,
                    (float)Math.Ceiling(cw) + 1f, (float)(yBot - yTop), col);
            }

            // 单格擦除选中的格子：直接挖成背景色，看起来就是已经没了
            for (int z = 0; z < gh; z++)
            for (int x = 0; x < gw; x++)
            {
                if (!remove[z * gw + x]) continue;
                double pxx = ox + x * cw, pyy = oy + (gh - z - 1) * cw;
                api.Render.RenderRectangle((float)pxx, (float)pyy, 61.3f,
                    (float)Math.Ceiling(cw) + 1f, (float)Math.Ceiling(cw) + 1f,
                    unchecked((int)0xFF101214));
            }

            // 淡网格：竖线整幅画，横线只画在料上，用来对齐格子
            {
                int colLine = unchecked((int)0x55202428);
                for (int x = 0; x <= gw; x++)
                    api.Render.RenderRectangle((float)(ox + x * cw), (float)oy, 61.5f, 1f,
                        (float)(gh * cw), colLine);
                for (int z = 0; z <= gh; z++)
                    api.Render.RenderRectangle((float)ox, (float)(oy + z * cw), 61.5f,
                        (float)(gw * cw), 1f, colLine);
            }

            // 正中间的加粗十字线：画对称轮廓时对着它下点（画在料面之上、点之下）
            {
                double mx = ox + gw * cw * 0.5;
                double my = oy + gh * cw * 0.5;
                float thick = (float)Math.Max(2.0, cw * 0.6);
                int colCross = unchecked((int)0x9C8FD3FF);
                api.Render.RenderRectangle((float)(mx - thick * 0.5), (float)oy, 61.5f,
                    thick, (float)(gh * cw), colCross);
                api.Render.RenderRectangle((float)ox, (float)(my - thick * 0.5), 61.5f,
                    (float)(gw * cw), thick, colCross);
            }

            // 分区形变：旋转后的整块四边形（角度越大颜色越暖）
            DrawSections(ox, oy, cw);

            // 已经存下来的刃线：画在料面上，方便接着补另一段或看清哪段已经开过刃
            for (int s = 0; s < edges.Count; s++)
            {
                float[] e = edges[s];
                if (e == null) continue;
                for (int i = 0; i + 3 < e.Length; i += 2)
                    DrawSeg(e[i], e[i + 1], e[i + 2], e[i + 3], ox, oy, cw, unchecked((int)0xFFFF8A3C), 0.55f);
            }

            for (int i = 0; i < px.Count; i++)
                Dot(ox, oy, cw, px[i], pz[i]);

            if (curve != null)
            {
                int m = curve.Length / 2;
                for (int i = 0; i < m - 1; i++)
                    DrawSeg(curve[i * 2], curve[i * 2 + 1], curve[(i + 1) * 2], curve[(i + 1) * 2 + 1], ox, oy, cw);
            }

            if (!(Mode == RefineMode.Section && (rotDragging || selDragging)))
            {
                double cxp = ox + curX * cw, cyp = oy + (gh - curZ - 1) * cw;
                api.Render.RenderRectangle((float)cxp, (float)cyp, 63f, (float)cw, (float)cw,
                    unchecked((int)0x8052C7FF));
            }
        }

        private void Dot(double ox, double oy, double cw, int x, int z)
        {
            double px2 = ox + x * cw, py2 = oy + (gh - z - 1) * cw;
            api.Render.RenderRectangle((float)px2, (float)py2, 62f, (float)cw, (float)cw,
                unchecked((int)0xFFFFD24A));
        }

        private void DrawSeg(float x0, float z0, float x1, float z1, double ox, double oy, double cw,
            int color = unchecked((int)0xFFFFD24A), float thick = 0.3f)
        {
            int steps = (int)Math.Ceiling(Math.Max(Math.Abs(x1 - x0), Math.Abs(z1 - z0)) * 2f) + 1;
            for (int s = 0; s < steps; s++)
            {
                float t = (float)s / Math.Max(1, steps - 1);
                float x = x0 + (x1 - x0) * t, z = z0 + (z1 - z0) * t;
                double px2 = ox + x * cw, py2 = oy + (gh - z - 1) * cw;
                api.Render.RenderRectangle((float)px2, (float)py2, 62f,
                    (float)Math.Ceiling(cw * thick), (float)Math.Ceiling(cw * thick), color);
            }
        }

        private void ToGrid(out double ox, out double oy, out double cw)
        {
            double w = Bounds.OuterWidth, h = Bounds.OuterHeight;
            cw = Math.Min(w / gw, h / gh);
            ox = Bounds.renderX + (w - cw * gw) * 0.5;
            oy = Bounds.renderY + (h - cw * gh) * 0.5;
        }

        private bool ToCell(int mouseX, int mouseY, out int cx, out int cz)
        {
            ToGrid(out double ox, out double oy, out double cw);
            double lx = mouseX - ox;
            double ly = mouseY - oy;
            cx = (int)Math.Floor(lx / cw);
            cz = gh - 1 - (int)Math.Floor(ly / cw);
            if (cx < 0) cx = 0; if (cx >= gw) cx = gw - 1;
            if (cz < 0) cz = 0; if (cz >= gh) cz = gh - 1;
            return lx >= 0 && lx <= cw * gw && ly >= 0 && ly <= cw * gh;
        }

        public override void OnMouseMove(ICoreClientAPI api, MouseEvent args)
        {
            bool inside = ToCell(args.X, args.Y, out int cx, out int cz);
            curX = cx;
            curZ = cz;

            if (Mode == RefineMode.Section)
            {
                // 拖着转动时，鼠标跑到网格外面也要继续跟手
                if (rotDragging) DragSection(cx, cz);
                else if (selDragging) { selX1 = cx; selZ1 = cz; }
                return;
            }

            if (!inside) return;

            // 磨哪一侧跟着鼠标走：鼠标落在线的哪边，就磨掉哪边（刃口模式没有"磨掉侧"）
            if (Mode == RefineMode.Cut && curve != null && curve.Length >= 4 && px.Count >= 2)
            {
                float zc;
                if (cx >= Math.Min(px[0], px[px.Count - 1]) && cx <= Math.Max(px[0], px[px.Count - 1])
                    && WeaponRefine.ZAtX(curve, cx + 0.5f, out zc))
                {
                    int want = (cz + 0.5f) < zc ? 1 : -1;
                    if (want != side)
                    {
                        side = want;
                        BuildPreview();
                    }
                }
            }
        }

        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
        {
            if (!ToCell(args.X, args.Y, out int cx, out int cz)) return;

            if (Mode == RefineMode.Section)
            {
                if (args.Button == EnumMouseButton.Left)
                {
                    WeaponSections.Sec hit = SecTree.Deepest(sections, spaces, cx + 0.5f, cz + 0.5f);
                    if (hit != null)
                    {
                        rotDragging = true;
                        rotTarget = hit;
                        rotStartAngle = hit.Angle;
                        rotGrabAngle = AngleDeg(hit.PivotX, hit.PivotZ, cx + 0.5f, cz + 0.5f);
                    }
                    else
                    {
                        selDragging = true;
                        selX0 = selX1 = cx;
                        selZ0 = selZ1 = cz;
                    }
                }
                else if (args.Button == EnumMouseButton.Right)
                {
                    OnSubmit?.Invoke();
                }
                args.Handled = true;
                return;
            }

            if (args.Button == EnumMouseButton.Left)
            {
                if (EraseMode)
                {
                    int ci = cz * gw + cx;
                    if (solid[ci])
                    {
                        // 同一格再点一次就是取消
                        int at = eraseCells.FindIndex(i => i == ci);
                        if (at >= 0) eraseCells.RemoveAt(at);
                        else eraseCells.Add(ci);
                        BuildPreview();
                    }
                }
                else
                {
                    AddPointAt(cx, cz);
                }
                args.Handled = true;
            }
            else if (args.Button == EnumMouseButton.Right)
            {
                OnSubmit?.Invoke();
                args.Handled = true;
            }
        }

        public override void OnMouseUp(ICoreClientAPI api, MouseEvent args)
        {
            if (Mode == RefineMode.Section)
            {
                if (rotDragging)
                {
                    rotDragging = false;
                    rotTarget = null;
                    OnPreviewChanged?.Invoke();
                }
                else if (selDragging)
                {
                    selDragging = false;
                    int x0 = Math.Min(selX0, selX1), x1 = Math.Max(selX0, selX1);
                    int z0 = Math.Min(selZ0, selZ1), z1 = Math.Max(selZ0, selZ1);
                    if (x1 - x0 >= 1 && z1 - z0 >= 1)
                    {
                        sections.Add(new WeaponSections.Sec
                        {
                            X0 = x0,
                            X1 = x1 + 1,
                            Z0 = 0,
                            Z1 = gh,
                            Angle = 0f
                        });
                        OnPreviewChanged?.Invoke();
                    }
                }
                args.Handled = true;
                return;
            }

            base.OnMouseUp(api, args);
        }

        /// <summary>
        /// 预览：线所在的那一侧整片磨掉（左右止于首末点），保留侧再做一次连通裁剪。
        /// 判定完全复用服务端 WeaponRefine.ComputeCut，所以红格就是提交后真正会被磨掉的格子。
        /// </summary>
        private void BuildPreview()
        {
            Array.Clear(remove, 0, remove.Length);
            Array.Clear(eraseMark, 0, eraseMark.Length);
            RemovedCount = 0;

            if (Mode == RefineMode.Erase)
            {
                for (int i = 0; i < eraseCells.Count; i++)
                {
                    remove[eraseCells[i]] = true;
                    eraseMark[eraseCells[i]] = true;
                }
                RemovedCount = eraseCells.Count;
                OnPreviewChanged?.Invoke();
                return;
            }

            // 刃口 / 分区模式不磨料：没有红格，也不参与磨除额度统计
            if (Mode == RefineMode.Edge || Mode == RefineMode.Section || Mode == RefineMode.Tip)
            {
                OnPreviewChanged?.Invoke();
                return;
            }

            if (curve != null && curve.Length >= 4 && px.Count >= 2)
            {
                // 端点之外沿切线延长，一直切到料边：鼠标停在哪一侧就整片切掉哪一侧，
                // 不是只在两个端点之间啃一口（0.7.02 只啃端点之间，切完料的另一边还挂着）
                bool[] cut = WeaponRefine.ComputeCut(logicSolid, gw, gh, curve,
                    px.ToArray(), pz.ToArray(), side, CutExtendToEdge);

                var kept = new bool[gw * gh];
                for (int i = 0; i < kept.Length; i++)
                    if (logicSolid[i] && !cut[i]) kept[i] = true;

                KeepMainBody(kept, out bool[] mainBody);

                for (int i = 0; i < remove.Length; i++)
                    if (logicSolid[i] && !mainBody[i]) remove[i] = true;

                for (int i = 0; i < remove.Length; i++)
                    if (remove[i]) RemovedCount++;
            }

            OnPreviewChanged?.Invoke();
        }

        private static float DistToCurve(float[] c, float px2, float pz2)
        {
            int m = c.Length / 2;
            float best = float.MaxValue;
            for (int i = 0; i < m - 1; i++)
            {
                float d = SegDist(px2, pz2, c[i * 2], c[i * 2 + 1], c[(i + 1) * 2], c[(i + 1) * 2 + 1]);
                if (d < best) best = d;
            }
            return best;
        }

        private static float SegDist(float px2, float pz2, float ax, float az, float bx, float bz)
        {
            float vx = bx - ax, vz = bz - az;
            float len2 = vx * vx + vz * vz;
            float t = len2 <= 1e-6f ? 0f : ((px2 - ax) * vx + (pz2 - az) * vz) / len2;
            if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
            float dx = px2 - (ax + vx * t), dz = pz2 - (az + vz * t);
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        private void KeepMainBody(bool[] kept, out bool[] mainBody)
        {
            mainBody = new bool[gw * gh];
            var label = new int[gw * gh];
            for (int i = 0; i < label.Length; i++) label[i] = -1;

            int best = -1, bestCount = 0, wave = 0;
            var queue = new int[gw * gh];
            for (int i = 0; i < kept.Length; i++)
            {
                if (!kept[i] || label[i] >= 0) continue;
                int head = 0, tail = 0, count = 0;
                queue[tail++] = i;
                label[i] = wave;
                while (head < tail)
                {
                    int cur = queue[head++];
                    count++;
                    int x = cur % gw, z = cur / gw;
                    if (x > 0) Try(cur - 1, wave, label, kept, queue, ref tail);
                    if (x + 1 < gw) Try(cur + 1, wave, label, kept, queue, ref tail);
                    if (z > 0) Try(cur - gw, wave, label, kept, queue, ref tail);
                    if (z + 1 < gh) Try(cur + gw, wave, label, kept, queue, ref tail);
                }
                if (count > bestCount) { bestCount = count; best = wave; }
                wave++;
            }

            if (best < 0) return;
            for (int i = 0; i < kept.Length; i++)
                if (kept[i] && label[i] == best) mainBody[i] = true;
        }

        private void Try(int i, int tag, int[] label, bool[] kept, int[] queue, ref int tail)
        {
            if (!kept[i] || label[i] >= 0) return;
            label[i] = tag;
            queue[tail++] = i;
        }
    }

    /// <summary>
    /// 整个模型的三维预览。
    ///
    /// 不走 OpenGL 立体渲染：直接按 1/64 掩码 + 每体素列的厚度搭出小方块，
    /// 自己做正交投影 → z-buffer 光栅化 → 降采样成一张图，再用 2D 纹理贴上去。
    /// 好处是完全不碰 GUI 的着色器/矩阵状态，画出来的东西一定和面板里看到的一致：
    ///   料（会显示当前这一刀之后的样子）、分区转动、还没提交的刃线，全部实时跟着更新。
    ///
    /// 操作也在这块模型上：左键 = 当前模式的动作（点点 / 涂擦 / 框选拧转），
    /// 右键或中键拖动 = 转视角，滚轮 = 缩放，右键单击（没拖动）= 复位视角。
    /// 拾取是把屏幕点反推回模型空间、与显示方块求交，所以点到哪就是哪，没有视角偏移。
    /// </summary>
    public class GuiElementRefinePreview : GuiElement
    {
        private readonly GuiElementRefineCanvas src;

        /// <summary>直接提交（划线裁切第三下 = 确认）。</summary>
        public Action OnSubmit;

        // 缓冲按面板的宽扁比例来（936×396），不然模型会被拉变形
        private const int SS = 2;               // 超采样倍数
        private const int BW = 1248;            // 超采样缓冲宽
        private const int BH = 530;             // 超采样缓冲高（≈ 1248 × 396 / 936）
        private const int OutW = BW / SS;       // 输出像素宽
        private const int OutH = BH / SS;

        private readonly int[] pix = new int[OutW * OutH];
        private readonly int[] big = new int[BW * BH];
        private readonly float[] zbuf = new float[BW * BH];
        private LoadedTexture tex;
        private bool dirty = true;

        private float yaw = -36f, pitch = 38f, zoom = 1f;
        private float panX, panY;               // 平移视角（缓冲像素），中键拖动改它
        private int lastX, lastY;
        private int downX, downY;               // 按下时的位置（判"点一下"还是"拖"）

        // 交互
        public RefineMode Mode = RefineMode.Cut;
        private bool orbiting;                  // 右键拖动转模型
        private bool panning;                   // 中键拖动平移
        private bool orbitMoved;
        private bool opDragging;                // 左键在模型上操作中
        private Giz opGiz;                      // 这次拖动抓的是哪个把手
        private bool opMoved;                   // 这一下拖动真的动过（没动就是纯点击=选中）
        private bool opSel;                     // 这次拖动是框选
        private bool eraseOn = true;            // 拖笔时是涂还是擦
        private bool edgePaintOn = true;        // 刃口涂抹：拖笔时是涂上还是擦掉
        private bool paintLastOk;               // 上一次涂到哪一格（拖快了要补中间，不然断断续续）
        private int paintLastX, paintLastZ;
        private bool strokeChanged;             // 这一笔有没有涂到东西（决定撤销记不记这一步）

        // 分区把手：几何、配色、抓取规则照 VSDirector（MIT，HansJack / HanosThePlacid）
        // 的 DirectorEditorHandles 搬的——尺寸按屏幕像素恒定，跟缩放/俯仰无关；
        // 抓取按"面块 → 线段就近"的顺序判定，悬停时变青色。
        private enum Giz { None, Body, MoveX, MoveZ, MovePlane, Rotate }
        private const float BufPerPx = BW / 936f;      // 面板宽 936 GUI 像素
        private const float GizLen = 92f * BufPerPx;   // 箭头长度
        private const float GizRing = 62f * BufPerPx;  // 旋转圆半径（屏幕上）
        private const float GizPick = 13f * BufPerPx;  // 线/环的抓取半径
        private const float GizConeL = 24f * BufPerPx; // 箭头锥长
        private const float GizConeR = 11f * BufPerPx; // 箭头锥半径
        private bool opRotating => opGiz == Giz.Rotate;

        // 拖动时的起点（模型坐标 / 沿轴参数），一切按"起点 + 位移"算，不累积误差
        private float grabX, grabZ;            // 按下时的平面点
        private float axisT0;                  // 按下时沿轴的位置
        private float axisBaseX, axisBaseZ;    // 轴基点（分区中心）
        private Giz hoverGiz = Giz.None;       // 悬停中的把手（高亮用）
        private float hoverPx, hoverPy;
        private bool hoverOk;
        private bool hoverCellOk;          // 刃口涂抹：鼠标现在压着哪一格
        private int hoverGx, hoverGz;

        // 划线裁切：第一点落下后，鼠标当前的落点（模型坐标），用来画"画图"那种动态直线
        private bool cutHoverOk;
        private float cutHoverX, cutHoverZ;

        // 相机
        private float cosY, sinY, cosP, sinP, pscale, mcx, mcy, mcz;

        // 顶点缓存（8 个角）
        private readonly float[] vx2 = new float[64];
        private readonly float[] vy2 = new float[64];
        private readonly float[] vz2 = new float[64];
        /// <summary>预览要裁掉的平面（预览坐标系，保留侧为正）。切面走多边形裁剪，出平整斜面。</summary>
        private readonly System.Collections.Generic.List<PlaneCut.Plane> renderPlanes
            = new System.Collections.Generic.List<PlaneCut.Plane>();

        /// <summary>正在画、还没确认的那一刀对应的裁剪平面（实时预览用）。</summary>
        private PlaneCut.Plane livePlane;
        private bool hasLivePlane;

        /// <summary>最近一次选侧时的视线方向。</summary>
        private float lastRayX, lastRayY = -1f, lastRayZ;
        private readonly bool[] cov = new bool[16];
        private readonly bool[] used = new bool[16];

        /// <summary>显示出来的方块（模型空间坐标 + 该块的旋转），拾取靠它。</summary>
        private readonly List<float[]> boxes = new List<float[]>();

        /// <summary>当前这一批方块要不要洗色（选中的分区）。</summary>
        private int boxTint;
        private float boxTintK;
        private int curSec = -1;
        private bool pressOnSection;

        public GuiElementRefinePreview(ICoreClientAPI capi, ElementBounds bounds, GuiElementRefineCanvas src)
            : base(capi, bounds)
        {
            this.src = src;
        }

        /// <summary>造型或视角变了就把图重画一次（不是每帧都算）。</summary>
        public void Invalidate()
        {
            dirty = true;
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            float x = (float)Bounds.renderX, y = (float)Bounds.renderY;
            float w = (float)Bounds.OuterWidth, h = (float)Bounds.OuterHeight;

            api.Render.RenderRectangle(x, y, 51f, w, h, unchecked((int)0xFF15181C));

            if (dirty)
            {
                dirty = false;
                try { Rebuild(); }
                catch (Exception e) { api.Logger.Warning("[freeforge] 三维预览重建失败: " + e.Message); }
            }

            if (tex != null && tex.TextureId > 0)
                api.Render.Render2DTexture(tex.TextureId, x + 3f, y + 3f, w - 6f, h - 6f, 51.5f,
                    new Vec4f(1f, 1f, 1f, 1f));

            // 悬停十字：只在模型上才画，画在贴图之上、不进纹理（所以不触发重绘）
            if (hoverOk && !orbiting && !panning && Mode != RefineMode.None)
            {
                BufToScreen(hoverPx, hoverPy, x, y, w, h, out float hx2, out float hy2);
                int c = Mode == RefineMode.Erase ? unchecked((int)0xFFFF7A6B)
                      : Mode == RefineMode.Section ? unchecked((int)0xFF8FE0FF)
                      : unchecked((int)0xFFFFD24A);
                api.Render.RenderRectangle(hx2 - 6f, hy2 - 1f, 53f, 12f, 2f, c);
                api.Render.RenderRectangle(hx2 - 1f, hy2 - 6f, 53f, 2f, 12f, c);
                api.Render.RenderRectangle(hx2 - 2f, hy2 - 2f, 53.5f, 4f, 4f, unchecked((int)0xFFFFFFFF));
            }

            // 框选中的矩形：一格一格顺着料的顶面画，凸起的地方跟着抬——框始终贴着工件，不悬在空里
            if (opSel && src.GetSelRect(out int sx0, out int sz0, out int sx1, out int sz1))
            {
                int lc = unchecked((int)0xFF8FE0FF);
                SecXform sxq = src.SpaceAt(src.SelSpace);
                var lxs = new System.Collections.Generic.List<float>();
                var lys = new System.Collections.Generic.List<float>();
                EdgeBuf(sxq, sx0, sz0, sx1 + 1, sz0, lxs, lys);
                EdgeBuf(sxq, sx1 + 1, sz0, sx1 + 1, sz1 + 1, lxs, lys);
                EdgeBuf(sxq, sx1 + 1, sz1 + 1, sx0, sz1 + 1, lxs, lys);
                EdgeBuf(sxq, sx0, sz1 + 1, sx0, sz0, lxs, lys);

                for (int i = 0; i + 1 < lxs.Count; i++)
                {
                    BufToScreen(lxs[i], lys[i], x, y, w, h, out float ax2, out float ay2);
                    BufToScreen(lxs[i + 1], lys[i + 1], x, y, w, h, out float bx2, out float by2);
                    DrawLine2D(ax2, ay2, bx2, by2, 53f, lc, 2f);
                }
            }

            // 选中分区的旋转手柄：左端一个小方块 + 十字，拖它就是拧角度
            if (Mode == RefineMode.Section && src.SelectedSection != null && opRotating)
            {
                HandleScreen(src.SelectedSection, out float hxs, out float hys);
                api.Render.RenderRectangle(hxs + 14f, hys - 8f, 55f, 8f, 16f, unchecked((int)0xFFFFD24A));
            }

            // 刃口涂抹的悬停预览：鼠标压着的那一格先亮起来，按住才真的涂
            if (Mode == RefineMode.Edge && hoverCellOk && !orbiting && !panning
                && IsPositionInside((int)api.Input.MouseX, (int)api.Input.MouseY))
            {
                CellScreen(hoverGx, hoverGz, out float ccx, out float ccy);
                float hd = 7f;
                api.Render.RenderRectangle(ccx - hd, ccy - hd, 53.2f, hd * 2, hd * 2,
                    unchecked((int)0x55FFC24A));
                int oc = unchecked((int)0xE0FFC24A);
                api.Render.RenderRectangle(ccx - hd, ccy - hd, 53.3f, hd * 2, 2f, oc);
                api.Render.RenderRectangle(ccx - hd, ccy + hd - 2f, 53.3f, hd * 2, 2f, oc);
                api.Render.RenderRectangle(ccx - hd, ccy - hd, 53.3f, 2f, hd * 2, oc);
                api.Render.RenderRectangle(ccx + hd - 2f, ccy - hd, 53.3f, 2f, hd * 2, oc);
            }

            // 划线裁切的点：标出来，不然不知道起点终点定在哪
            if (Mode == RefineMode.Cut && src.PointCount > 0)
            {
                int[] pxs = src.PointXs(), pzs = src.PointZs();
                for (int i = 0; i < pxs.Length && i < 2; i++)
                {
                    CellScreen(pxs[i], pzs[i], out float psx, out float psy);
                    int col = i == 0 ? unchecked((int)0xFFFFD24A) : unchecked((int)0xFF7FE08A);
                    api.Render.RenderRectangle(psx - 8f, psy - 8f, 53.4f, 16f, 16f,
                        unchecked((int)0xB014181C));
                    api.Render.RenderRectangle(psx - 6f, psy - 6f, 53.5f, 12f, 12f, col);
                    api.Render.RenderRectangle(psx - 2f, psy - 2f, 53.6f, 4f, 4f,
                        unchecked((int)0xFFFFFFFF));
                }
            }

            // 第一点落下后，像"画图"的直线工具：实时显示起点到当前鼠标的直线
            if ((Mode == RefineMode.Cut || Mode == RefineMode.Edge || Mode == RefineMode.Tip) && src.PointCount == 1 && cutHoverOk)
            {
                int[] lpx = src.PointXs(), lpz = src.PointZs();
                CellScreen(lpx[0], lpz[0], out float lsx, out float lsy);
                float hy = src.TopAt(cutHoverX, cutHoverZ) + 0.8f;
                Project(cutHoverX, hy, cutHoverZ, out float hbx, out float hby, out _);
                BufToScreen(hbx, hby, (float)Bounds.renderX, (float)Bounds.renderY,
                    (float)Bounds.OuterWidth, (float)Bounds.OuterHeight, out float hsx, out float hsy);
                DrawLine2D(lsx, lsy, hsx, hsy, 53.45f, unchecked((int)0xB0FFD24A), 2f);
                api.Render.RenderRectangle(hsx - 5f, hsy - 5f, 53.5f, 10f, 10f, unchecked((int)0xE0FFD24A));
            }

            // 边框
            int bc = unchecked((int)0xFF3C454E);
            api.Render.RenderRectangle(x, y, 52f, w, 2f, bc);
            api.Render.RenderRectangle(x, y + h - 2f, 52f, w, 2f, bc);
            api.Render.RenderRectangle(x, y, 52f, 2f, h, bc);
            api.Render.RenderRectangle(x + w - 2f, y, 52f, 2f, h, bc);

            // 转视角时给个角上的小色块
            if (orbiting)
                api.Render.RenderRectangle(x + w - 26f, y + 8f, 52.5f, 18f, 18f, unchecked((int)0x80FFB347));
        }

        /// <summary>某一格的格子中心 → 屏幕坐标（按它所在那一层摆、贴着料顶面）。</summary>
        private void CellScreen(int gx, int gz, out float sx, out float sy)
        {
            float mx2 = gx + 0.5f, mz2 = gz + 0.5f;
            float h = src.TopAt(mx2, mz2);

            if (src.Sections != null && src.Sections.Count > 0)
            {
                SecXform[] sp = src.Spaces();
                int di = SecTree.DeepestIndex(src.Sections, sp, mx2, mz2);
                if (di >= 0 && di < sp.Length) sp[di].Apply(mx2, mz2, out mx2, out mz2);
            }

            Project(mx2, h + 0.8f, mz2, out float bx, out float by, out _);
            BufToScreen(bx, by, (float)Bounds.renderX, (float)Bounds.renderY,
                (float)Bounds.OuterWidth, (float)Bounds.OuterHeight, out sx, out sy);
        }

        /// <summary>缓冲像素坐标 → 屏幕坐标。</summary>
        private void BufToScreen(float bx, float by, float x, float y, float w, float h,
            out float sx, out float sy)
        {
            sx = x + 3f + bx / BW * (w - 6f);
            sy = y + 3f + by / BH * (h - 6f);
        }

        private void DrawLine2D(float x0, float y0, float x1, float y1, float z, int color, float thick)
        {
            float dx = x1 - x0, dy = y1 - y0;
            int steps = (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy))) + 1;
            if (steps < 1) steps = 1;
            if (steps > 2000) steps = 2000;
            for (int s = 0; s < steps; s++)
            {
                float t = steps <= 1 ? 0f : (float)s / (steps - 1);
                api.Render.RenderRectangle(x0 + dx * t, y0 + dy * t, z, thick, thick, color);
            }
        }

        // ---------------- 光栅化 ----------------

        private void Rebuild()
        {
            // 平面与已记账的刀保持同步：撤销/清空后多出来的裁掉，免得预览还缺一块
            int wantPlanes = (src.Cuts != null) ? src.Cuts.Count : 0;
            while (renderPlanes.Count > wantPlanes)
            {
                renderPlanes.RemoveAt(renderPlanes.Count - 1);
            }
            // 面板重开时，之前切好的刀口没有记着平面：按刀口首尾点补出竖直平面
            // （算法和 WeaponMeshBuilder.ApplyPlaneCuts 一致），切边才和刚切完一样是平直一条线。
            while (renderPlanes.Count < wantPlanes)
            {
                renderPlanes.Add(PlaneFromCut(src.Cuts[renderPlanes.Count]));
            }

            // 正在画还没确认的这一刀：同样按竖直平面实时裁，预览才是一条直边，
            // 不会因为按格子削而出现 1/4 体素的台阶
            livePlane = default;
            hasLivePlane = false;
            float[] cv = src.Curve;
            if (src.Mode == RefineMode.Cut && cv != null && cv.Length >= 4 && src.PointCount >= 2)
            {
                int last = cv.Length - 2;
                hasLivePlane = TryMakePlane(cv[0], cv[1], cv[last], cv[last + 1], src.Side, out livePlane);
            }

            float rad = yaw * (float)Math.PI / 180f;
            cosY = (float)Math.Cos(rad);
            sinY = (float)Math.Sin(rad);
            rad = pitch * (float)Math.PI / 180f;
            cosP = (float)Math.Cos(rad);
            sinP = (float)Math.Sin(rad);

            mcx = src.Gw * 0.5f;
            mcz = src.Gh * 0.5f;
            mcy = src.ThkSub * 0.5f;

            // 按投影后的包围盒自适应：长条刀身也能把面板填满，细长的也不会缩成一条缝
            float hx = src.Gw * 0.5f, hy = src.ThkSub * 0.5f, hz = src.Gh * 0.5f;
            float extX = Math.Abs(cosY) * hx + Math.Abs(sinY) * hz;
            float extZ = Math.Abs(sinY) * hx + Math.Abs(cosY) * hz;
            float extY = Math.Abs(cosP) * hy + Math.Abs(sinP) * extZ;
            if (extX < 1f) extX = 1f;
            if (extY < 1f) extY = 1f;
            pscale = Math.Min((BW - 56f) * 0.5f / extX, (BH - 56f) * 0.5f / extY) * zoom;

            // 背景：上暗下亮的竖向渐变
            for (int y = 0; y < BH; y++)
            {
                int c = LerpColor(unchecked((int)0xFF181C21), unchecked((int)0xFF2B3138), (float)y / BH);
                int row = y * BW;
                for (int x = 0; x < BW; x++)
                {
                    big[row + x] = c;
                    zbuf[row + x] = float.MaxValue;
                }
            }

            // 底面的辅助格：1 体素一格，每 4 体素加亮一条，量尺寸 / 对位置的时候有参照
            GridPass();

            boxes.Clear();
            BuildBoxes();
            DrawMarks();
            if (Mode == RefineMode.Section) DrawSections();
            // 降采样（2×2 平均），顺带把超采样的锯齿抹平
            for (int y = 0; y < OutH; y++)
            for (int x = 0; x < OutW; x++)
            {
                int rr = 0, gg = 0, bb = 0;
                for (int sy = 0; sy < SS; sy++)
                for (int sx = 0; sx < SS; sx++)
                {
                    int c = big[(y * SS + sy) * BW + (x * SS + sx)];
                    bb += c & 0xFF;
                    gg += (c >> 8) & 0xFF;
                    rr += (c >> 16) & 0xFF;
                }
                int n = SS * SS;
                pix[y * OutW + x] = unchecked((int)0xFF000000)
                    | ((rr / n) << 16) | ((gg / n) << 8) | (bb / n);
            }

            if (tex == null)
            {
                tex = new LoadedTexture(api);
                tex.Width = OutW;
                tex.Height = OutH;
            }
            api.Render.LoadOrUpdateTextureFromBgra(pix, true, 1, ref tex);
        }

        /// <summary>两个 0xAARRGGBB 颜色之间插值（别把通道顺序搞反，反了整块背景会变纯蓝）。</summary>
        private static int LerpColor(int a, int b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            int aa = (a >> 24) & 0xFF, ar = (a >> 16) & 0xFF, ag = (a >> 8) & 0xFF, ab = a & 0xFF;
            int ba = (b >> 24) & 0xFF, br = (b >> 16) & 0xFF, bg = (b >> 8) & 0xFF, bb = b & 0xFF;
            int ca = (int)(aa + (ba - aa) * t);
            int cr = (int)(ar + (br - ar) * t);
            int cg = (int)(ag + (bg - ag) * t);
            int cb = (int)(ab + (bb - ab) * t);
            return unchecked((ca << 24) | (cr << 16) | (cg << 8) | cb);
        }

        private void Project(float x, float y, float z, out float sx, out float sy, out float d)
        {
            // 厚度方向按和手持网格同一个压扁系数收，预览才不会比手上胖一圈、侧壁露一大堆柱子
            if (src.ThinScale < 0.999f) y = src.ThkSub * 0.5f + (y - src.ThkSub * 0.5f) * src.ThinScale;
            RawProject(x, y, z, out sx, out sy, out d);
        }

        private void RawProject(float x, float y, float z, out float sx, out float sy, out float d)
        {
            float dx = x - mcx, dy = y - mcy, dz = z - mcz;
            float rrx = dx * cosY - dz * sinY;
            float rrz = dx * sinY + dz * cosY;
            // pitch 是镜头高度角（正值从上方看），屏幕纵轴 = cosP·y + sinP·z，深度沿视线往后为正
            float rry = dy * cosP + rrz * sinP;
            float ddz = -dy * sinP + rrz * cosP;

            sx = BW * 0.5f + rrx * pscale + panX;
            sy = BH * 0.5f - rry * pscale + panY;
            d = ddz;
        }

        private SecXform curXf = SecXform.Ident;   // 当前正在发射的那个方块的变换

        /// <summary>
        /// 底面的辅助格线。1 体素一格（4 子格），每 4 体素一条亮的。
        /// 带深度测试：料挡住的格线不画，所以看起来是"铺在地上"而不是浮在模型上。
        /// </summary>
        private void GridPass()
        {            int gw = src.Gw, gh = src.Gh;
            if (gw <= 0 || gh <= 0) return;

            const int minor = unchecked((int)0xFF7C93A5);
            const int major = unchecked((int)0xFFB7CBD9);

            for (int x = 0; x <= gw; x += 4)
            {
                bool big = (x % 16) == 0 || x == gw;
                GridLine(x, 0f, x, gh, big ? major : minor, big ? 0.42f : 0.20f);
            }
            for (int z = 0; z <= gh; z += 4)
            {
                bool big = (z % 16) == 0 || z == gh;
                GridLine(0f, z, gw, z, big ? major : minor, big ? 0.42f : 0.20f);
            }
        }

        private void GridLine(float x0, float z0, float x1, float z1, int color, float a)
        {
            float dx = x1 - x0, dz = z1 - z0;
            int steps = (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dz)));
            if (steps < 1) steps = 1;
            if (steps > 2048) steps = 2048;

            for (int k = 0; k <= steps; k++)
            {
                float t = (float)k / steps;
                Project(x0 + dx * t, 0f, z0 + dz * t, out float sx, out float sy, out float d);
                PlotDepth(sx, sy, d, color, a);
            }
        }

        /// <summary>带深度测试的点：比已有的更近才画（用来把格线压在料下面）。</summary>
        private void PlotDepth(float x, float y, float d, int color, float a)
        {
            int px0 = (int)x, py0 = (int)y;
            for (int yy = py0; yy <= py0 + 1; yy++)
            {
                if (yy < 0 || yy >= BH) continue;
                int row = yy * BW;
                for (int xx = px0; xx <= px0 + 1; xx++)
                {
                    if (xx < 0 || xx >= BW) continue;
                    int i = row + xx;
                    if (d > zbuf[i]) continue;
                    BlendPx(i, color, a);
                    zbuf[i] = d;
                }
            }
        }

        private void BuildBoxes()
        {
            int gw = src.Gw;
            int gh = src.Gh;
            int vgw = src.VoxGw, vgh = src.VoxGh;
            SecXform[] sp = null;
            if (src.Sections != null && src.Sections.Count > 0) sp = src.Spaces();

            // 按分区把体素柱分组：同一分区的料焊成一整张网格，旋转/位移整网只套一次矩阵
            var groups = new System.Collections.Generic.SortedDictionary<int, System.Collections.Generic.List<RegionCell>>();

            for (int vz = 0; vz < vgh; vz++)
            for (int vx = 0; vx < vgw; vx++)
            {
                int ci = vz * vgw + vx;
                int lo = src.ColLo[ci], hi = src.ColHi[ci];
                if (lo < 0) continue;

                int cnt = 0;
                for (int dz = 0; dz < 4; dz++)
                for (int dx = 0; dx < 4; dx++)
                {
                    int ci2 = (vz * 4 + dz) * gw + vx * 4 + dx;
                    // 用没被刀口按格子削过的料，切边全部交给裁剪平面裁
                    bool s = src.RawSolidAt(ci2);
                    cov[dz * 4 + dx] = s;
                    used[dz * 4 + dx] = false;
                    if (s) cnt++;
                }
                if (cnt == 0) continue;

                float y0 = (lo - src.MinLo) * 4f;
                float y1 = (hi - src.MinLo + 1) * 4f;

                // 逐层判断：哪一层把它框住，就用哪一层的变换（块里套块 = 折弯）
                WeaponSections.Sec hit = null;
                curXf = SecXform.Ident;
                curSec = -1;
                if (sp != null)
                {
                    int di = SecTree.DeepestIndex(src.Sections, sp, (vx + 0.5f) * 4f, (vz + 0.5f) * 4f);
                    if (di >= 0 && di < sp.Length)
                    {
                        hit = src.Sections[di];
                        // 层变换直接吃原始坐标：预览和锻造管线必须用同一个，不然料和框会分家
                        curXf = sp[di];
                        curSec = di;
                    }
                }

                // 拾取用的盒子：模型空间的轴对齐盒子 + 这一块的变换 + 所属分区（鼠标框选/分区工具靠它）
                for (int dz = 0; dz < 4; dz++)
                for (int dx = 0; dx < 4; dx++)
                {
                    int k = dz * 4 + dx;
                    if (!cov[k] || used[k]) continue;

                    int dzEnd = dz;
                    while (dzEnd + 1 < 4 && cov[(dzEnd + 1) * 4 + dx] && !used[(dzEnd + 1) * 4 + dx]) dzEnd++;

                    int dxEnd = dx;
                    while (dxEnd + 1 < 4 && RunFree(dxEnd + 1, dz, dzEnd)) dxEnd++;

                    for (int zz = dz; zz <= dzEnd; zz++)
                    for (int xx = dx; xx <= dxEnd; xx++) used[zz * 4 + xx] = true;

                    boxes.Add(new float[] { vx * 4 + dx, y0, vz * 4 + dz, vx * 4 + dxEnd + 1, y1, vz * 4 + dzEnd + 1,
                        curXf.C, curXf.S, curXf.Tx, curXf.Tz, curSec });
                }

                if (!groups.TryGetValue(curSec, out var list))
                {
                    list = new System.Collections.Generic.List<RegionCell>();
                    groups[curSec] = list;
                }
                for (int dz = 0; dz < 4; dz++)
                for (int dx = 0; dx < 4; dx++)
                {
                    if (!cov[dz * 4 + dx]) continue;
                    list.Add(new RegionCell
                    {
                        X = vx * 4 + dx,
                        Z = vz * 4 + dz,
                        Y0 = y0,
                        Y1 = y1
                    });
                }
            }

            EdgeBevel.SolidFn psolid = (xs, zs) =>
            {
                int ix = (int)Math.Floor(xs), iz = (int)Math.Floor(zs);
                if (ix < 0 || iz < 0 || ix >= gw || iz >= gh) return false;
                if (!src.RawSolidAt(iz * gw + ix)) return false;
                for (int pi = 0; pi < renderPlanes.Count; pi++)
                    if (renderPlanes[pi].AppliesAt(xs, zs) && renderPlanes[pi].Signed(xs, 0f, zs) < -1e-4f) return false;
                if (hasLivePlane && livePlane.AppliesAt(xs, zs) && livePlane.Signed(xs, 0f, zs) < -1e-4f) return false;
                return true;
            };
            // 开刃：支持多条刃线（每条用各自的开刃侧）；刀尖过渡线挂到离它最近的那条有效刃线上，
            // 不能写死第 0 条（第 0 条可能宽度为 0 被丢掉，刀尖那段就整段没了）—— 与手持网格 EdgeBevel.PlansFromStack 保持一致
            var edgePlans = new System.Collections.Generic.List<EdgeBevel.EdgePlan>();
            List<float[]> edgeList = src.Edges;
            var rawSides = new System.Collections.Generic.List<int>(edgeList.Count);
            for (int i = 0; i < edgeList.Count; i++) rawSides.Add(src.EdgeSideAt(i));
            // 上一版存过的多点折线展开成多条两段刃线，和手持网格走同一套（预览才不会和实物不一样）
            EdgeBevel.ExpandPairs(edgeList, rawSides,
                out System.Collections.Generic.List<float[]> edgePairs,
                out System.Collections.Generic.List<int> edgeSides);
            edgeList = edgePairs;
            var edgeLines = new System.Collections.Generic.List<EdgeBevel.Line>(edgeList.Count);
            var edgeWidths = new System.Collections.Generic.List<float>(edgeList.Count);
            for (int i = 0; i < edgeList.Count; i++)
            {
                int es = i < edgeSides.Count ? edgeSides[i] : 0;
                EdgeBevel.Line el = es != 0 ? EdgeBevel.MakeLine(edgeList[i], es) : default;
                float ew = el.Valid ? EdgeBevel.ComputeWidth(el, psolid) : 0f;
                edgeLines.Add(el);
                edgeWidths.Add(ew);
            }
            int tipAt = -1;
            float[] tipPts = src.TipLine;
            if (tipPts != null && tipPts.Length >= 4)
            {
                float bestTip = float.MaxValue;
                for (int i = 0; i < edgeLines.Count; i++)
                {
                    if (!edgeLines[i].Valid || edgeWidths[i] <= 0.05f) continue;
                    float d = Math.Min(EdgeBevel.DistToLineSegment(edgeLines[i], tipPts[0], tipPts[1]),
                                       EdgeBevel.DistToLineSegment(edgeLines[i], tipPts[2], tipPts[3]));
                    if (d < bestTip) { bestTip = d; tipAt = i; }
                }
                if (bestTip > 36f) tipAt = -1;
            }
            var previewCuts = new System.Collections.Generic.List<PlaneCut.Plane>(renderPlanes.Count + 1);
            previewCuts.AddRange(renderPlanes);
            if (hasLivePlane) previewCuts.Add(livePlane);
            for (int i = 0; i < edgeLines.Count; i++)
            {
                if (!edgeLines[i].Valid || edgeWidths[i] <= 0.05f) continue;
                EdgeBevel.EdgePlan eplan = EdgeBevel.BuildPlan(edgeLines[i], edgeWidths[i],
                    i == tipAt ? tipPts : null, psolid, 0f, 0f, gw, gh, previewCuts);
                if (eplan.Valid) edgePlans.Add(eplan);
            }
            float yBotSub = 0f, yTopSub = src.ThkSub;

            // 逐分区、逐体素柱按自己的平面裁成凸多面体 → 再整块套一次分区旋转/位移 → 一起画
            foreach (var kv in groups)
            {
                int key = kv.Key;
                VoxelRegionMesh mesh = VoxelRegionMesh.BuildClipped(kv.Value, cell =>
                {
                    List<PlaneCut.Plane> pls = null;
                    if (edgePlans.Count > 0)
                    {
                        var ep = new System.Collections.Generic.List<PlaneCut.Plane>(4);
                        bool anyPlane = false;
                        for (int epi = 0; epi < edgePlans.Count; epi++)
                        {
                            if (EdgeBevel.AddPlanPlanes(edgePlans[epi],
                                    cell.X, yBotSub, cell.Z, cell.X + 1f, yTopSub, cell.Z + 1f,
                                    1f, yTopSub, yBotSub, ep))
                                anyPlane = true;
                        }
                        if (anyPlane) pls = ep;
                    }
                    float bx0 = cell.X, bx1 = cell.X + 1f, bz0 = cell.Z, bz1 = cell.Z + 1f;
                    for (int pi = 0; pi < renderPlanes.Count; pi++)
                    {
                        PlaneCut.Plane pl = renderPlanes[pi];
                        // 只切两点之间的那一刀：这一格不在这刀的跨度里就整格不裁
                        if (!pl.AppliesAt(bx0 + 0.5f, bz0 + 0.5f)) continue;
                        float minS = float.MaxValue;
                        for (int a = 0; a < 2; a++)
                        for (int b = 0; b < 2; b++)
                        {
                            float s = pl.Signed(a == 0 ? bx0 : bx1, 0f, b == 0 ? bz0 : bz1);
                            if (s < minS) minS = s;
                        }
                        if (minS < 1e-4f)
                        {
                            if (pls == null) pls = new System.Collections.Generic.List<PlaneCut.Plane>(2);
                            pls.Add(pl);
                        }
                    }
                    if (hasLivePlane && livePlane.AppliesAt(bx0 + 0.5f, bz0 + 0.5f))
                    {
                        PlaneCut.Plane pl = livePlane;
                        float minS = float.MaxValue;
                        for (int a = 0; a < 2; a++)
                        for (int b = 0; b < 2; b++)
                        {
                            float s = pl.Signed(a == 0 ? bx0 : bx1, 0f, b == 0 ? bz0 : bz1);
                            if (s < minS) minS = s;
                        }
                        if (minS < 1e-4f)
                        {
                            if (pls == null) pls = new System.Collections.Generic.List<PlaneCut.Plane>(2);
                            pls.Add(pl);
                        }
                    }
                    return pls;
                });
                if (mesh.IsEmpty) continue;

                curSec = key;
                curXf = (key >= 0 && sp != null && key < sp.Length) ? sp[key] : SecXform.Ident;

                // 分区着色：选中的暖橙、没选中的淡蓝，一眼看出哪块料被切过分区
                boxTint = 0;
                boxTintK = 0f;
                if (Mode == RefineMode.Section && key >= 0 && key < src.Sections.Count)
                {
                    WeaponSections.Sec hit = src.Sections[key];
                    if (ReferenceEquals(hit, src.SelectedSection))
                    {
                        boxTint = unchecked((int)0xFFFFA23A);
                        boxTintK = 0.14f;
                    }
                    else
                    {
                        boxTint = unchecked((int)0xFF7FB6FF);
                        boxTintK = 0.05f;
                    }
                }

                mesh.ApplyXform(curXf);
                mesh.Emit(PaintPoly);
            }
            boxTint = 0;
            boxTintK = 0f;
        }

        private bool RunFree(int dx, int dz, int dzEnd)
        {
            for (int z = dz; z <= dzEnd; z++)
            {
                int k = z * 4 + dx;
                if (!cov[k] || used[k]) return false;
            }
            return true;
        }

        /// <summary>
        /// 带平面裁剪的盒子绘制：8 个角点 → 6 个面 → 逐平面裁 → 画剩下的面（含补出来的切面）。
        /// 裁剪在盒子自己的坐标（套分区变换之前）里做：刀口平面定的是模型坐标里的轮廓，
        /// 先在模型坐标里把形状裁好，再整块按分区位姿刚体旋转过去——选中的块整体转、不变形。
        /// 裁完再把剩下的面和补出来的切面按分区变换摆回去。
        /// </summary>
        private void EmitBoxClipped(float x0, float y0, float z0, float x1, float y1, float z1)
        {
            V3[] c = new V3[8];
            c[0] = new V3(x0, y0, z0);
            c[1] = new V3(x1, y0, z0);
            c[2] = new V3(x1, y1, z0);
            c[3] = new V3(x0, y1, z0);
            c[4] = new V3(x0, y0, z1);
            c[5] = new V3(x1, y0, z1);
            c[6] = new V3(x1, y1, z1);
            c[7] = new V3(x0, y1, z1);

            var faces = new System.Collections.Generic.List<FacePoly>(6);
            AddBoxFace(faces, c, 3, 7, 6, 2, 0f, 1f, 0f);
            AddBoxFace(faces, c, 0, 1, 5, 4, 0f, -1f, 0f);
            AddBoxFace(faces, c, 0, 4, 7, 3, -1f, 0f, 0f);
            AddBoxFace(faces, c, 1, 2, 6, 5, 1f, 0f, 0f);
            AddBoxFace(faces, c, 0, 3, 2, 1, 0f, 0f, -1f);
            AddBoxFace(faces, c, 4, 5, 6, 7, 0f, 0f, 1f);

            float boxCx = (x0 + x1) * 0.5f, boxCz = (z0 + z1) * 0.5f;
            for (int pi = 0; pi < renderPlanes.Count && faces.Count > 0; pi++)
            {
                // 只切两点之间的那一刀：这个盒子不在这刀跨度里就整块不裁
                if (!renderPlanes[pi].AppliesAt(boxCx, boxCz)) continue;
                faces = PlaneClip.ClipPolyhedron(faces, renderPlanes[pi]);
            }
            if (hasLivePlane && faces.Count > 0 && livePlane.AppliesAt(boxCx, boxCz))
            {
                faces = PlaneClip.ClipPolyhedron(faces, livePlane);
            }
            for (int fi = 0; fi < faces.Count; fi++)
            {
                TransformFace(faces[fi]);
                PaintPoly(faces[fi]);
            }
        }

        /// <summary>把一个裁好的面按当前分区变换摆到预览坐标里（只转 x/z，法线一起转）。</summary>
        private void TransformFace(FacePoly f)
        {
            if (curXf.IsIdent) return;
            for (int i = 0; i < f.Verts.Count; i++)
            {
                V3 v = f.Verts[i];
                curXf.Apply(v.X, v.Z, out float ox, out float oz);
                v.X = ox;
                v.Z = oz;
            }
            float nx = f.Nx, nz = f.Nz;
            f.Nx = curXf.C * nx - curXf.S * nz;
            f.Nz = curXf.S * nx + curXf.C * nz;
        }

        /// <summary>给多面体加一个面（盒子自己坐标里的法线，分区变换在裁完后统一做）。</summary>
        private void AddBoxFace(System.Collections.Generic.List<FacePoly> faces, V3[] c,
            int a, int b, int cc, int d, float nx, float ny, float nz)
        {
            faces.Add(new FacePoly
            {
                Verts = new System.Collections.Generic.List<V3>(4) { c[a], c[b], c[cc], c[d] },
                Nx = nx,
                Ny = ny,
                Nz = nz
            });
        }

        /// <summary>画一个任意凸多边形面（切面），明暗与背面剔除规则跟 Face 一致。</summary>
        private void PaintPoly(FacePoly poly)
        {
            float nx = poly.Nx;
            float ny = poly.Ny;
            float nz = poly.Nz;
            float num = nx * cosY - nz * sinY;
            float num2 = nx * sinY + nz * cosY;
            float num3 = ny * cosP + num2 * sinP;
            float num4 = (0f - ny) * sinP + num2 * cosP;
            if (!poly.IsCap && num4 >= 0f)
            {
                return;
            }

            float lx = -0.42f;
            float ly = 0.76f;
            float lz = -0.5f;
            float ll = (float)Math.Sqrt(lx * lx + ly * ly + lz * lz);
            lx /= ll;
            ly /= ll;
            lz /= ll;
            float lam = num * lx + num3 * ly + num4 * lz;
            if (lam < 0f)
            {
                lam = 0f;
            }
            float k = poly.IsCap ? 0.95f : (0.4f + 0.6f * lam);
            int color = Shade(-3552060, k);
            if (ny > 0.5f)
            {
                color = Shade(-2565166, Math.Min(1.15f, k + 0.06f));
            }
            if (boxTint != 0)
            {
                color = BlendTo(color, boxTint, boxTintK);
            }

            int n = poly.Verts.Count;
            if (n < 3 || n > 64)
            {
                return;
            }
            for (int i = 0; i < n; i++)
            {
                V3 p = poly.Verts[i];
                Project(p.X, p.Y, p.Z, out vx2[i], out vy2[i], out vz2[i]);
            }
            for (int j = 1; j + 1 < n; j++)
            {
                Tri(0, j, j + 1, color);
            }
        }

        private void EmitBox(float x0, float y0, float z0, float x1, float y1, float z1)
        {
            // 拾取用：模型空间的轴对齐盒子 + 这一块的变换（C,S,Tx,Tz）+ 它属于哪一层分区
            boxes.Add(new float[] { x0, y0, z0, x1, y1, z1,
                curXf.C, curXf.S, curXf.Tx, curXf.Tz, curSec });

            // 统一走多边形裁剪：切面是平整的斜面，不是一格格的台阶
            EmitBoxClipped(x0, y0, z0, x1, y1, z1);
        }

        /// <summary>把盒子的一角换到预览坐标系（带上当前分区变换）。</summary>
        private static int BlendTo(int a, int b, float t)
        {
            int ar = (a >> 16) & 0xFF, ag = (a >> 8) & 0xFF, ab = a & 0xFF;
            int br = (b >> 16) & 0xFF, bg = (b >> 8) & 0xFF, bb = b & 0xFF;
            int r = (int)(ar + (br - ar) * t);
            int g = (int)(ag + (bg - ag) * t);
            int bl = (int)(ab + (bb - ab) * t);
            return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | bl;
        }

        private static int Shade(int rgb, float k)
        {
            int r = (int)(((rgb >> 16) & 0xFF) * k);
            int g = (int)(((rgb >> 8) & 0xFF) * k);
            int b = (int)((rgb & 0xFF) * k);
            if (r > 255) r = 255;
            if (g > 255) g = 255;
            if (b > 255) b = 255;
            return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
        }

        private void Tri(int ia, int ib, int ic, int color)
        {
            float ax = vx2[ia], ay = vy2[ia], az = vz2[ia];
            float bx = vx2[ib], by = vy2[ib], bz = vz2[ib];
            float cx = vx2[ic], cy = vy2[ic], cz = vz2[ic];

            float area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
            if (Math.Abs(area) < 1e-5f) return;

            int minX = (int)Math.Floor(Math.Min(ax, Math.Min(bx, cx)));
            int maxX = (int)Math.Ceiling(Math.Max(ax, Math.Max(bx, cx)));
            int minY = (int)Math.Floor(Math.Min(ay, Math.Min(by, cy)));
            int maxY = (int)Math.Ceiling(Math.Max(ay, Math.Max(by, cy)));

            if (maxX < 0 || maxY < 0 || minX >= BW || minY >= BH) return;
            if (minX < 0) minX = 0;
            if (minY < 0) minY = 0;
            if (maxX > BW - 1) maxX = BW - 1;
            if (maxY > BH - 1) maxY = BH - 1;

            float inv = 1f / area;

            for (int y = minY; y <= maxY; y++)
            {
                float py = y + 0.5f;
                int row = y * BW;

                for (int x = minX; x <= maxX; x++)
                {
                    float px = x + 0.5f;

                    float e0 = (cx - bx) * (py - by) - (cy - by) * (px - bx);
                    float e1 = (ax - cx) * (py - cy) - (ay - cy) * (px - cx);
                    float e2 = (bx - ax) * (py - ay) - (by - ay) * (px - ax);

                    float l0 = e0 * inv, l1 = e1 * inv, l2 = e2 * inv;
                    if (l0 < -0.0001f || l1 < -0.0001f || l2 < -0.0001f) continue;

                    float z = l0 * az + l1 * bz + l2 * cz;
                    if (z >= zbuf[row + x]) continue;

                    zbuf[row + x] = z;
                    big[row + x] = color;
                }
            }
        }

        // ---------------- 刃线 / 未提交的点线 ----------------

        private void DrawMarks()
        {
            List<float[]> edges = src.Edges;
            for (int i = 0; i < edges.Count; i++)
                MarkPolyline(edges[i], unchecked((int)0xFFB4611F));   // 已经存下的刃线画暗一档
            if (src.TipLine != null && src.TipLine.Length >= 4)
                MarkPolyline(src.TipLine, unchecked((int)0xFFD24A4A));   // 已存下的刀尖过渡线（红线）

            // 刃口模式：涂到哪就亮到哪
            if (src.Mode == RefineMode.Edge)
            {
                int[] paint = src.EdgePaintCis();
                for (int i = 0; i < paint.Length; i++)
                    MarkEdgeCell(paint[i] % src.Gw, paint[i] / src.Gw, unchecked((int)0xFFFFC24A));
            }

            if (src.Curve != null && src.Mode != RefineMode.Erase)
                MarkPolyline(src.Curve, unchecked((int)0xFFFFD24A));
        }

        /// <summary>刃口涂抹的一格：按它自己那一层摆位置、贴着料顶面画一个小方块。</summary>
        private void MarkEdgeCell(int gx, int gz, int color)
        {
            float x = gx + 0.5f, z = gz + 0.5f;
            float h = src.TopAt(x, z);

            if (src.Sections != null && src.Sections.Count > 0)
            {
                SecXform[] sp = src.Spaces();
                int di = SecTree.DeepestIndex(src.Sections, sp, x, z);
                if (di >= 0 && di < sp.Length) sp[di].Apply(x, z, out x, out z);
            }

            Project(x, h + 0.8f, z, out float sx, out float sy, out _);

            int half = SS;
            int px0 = (int)sx - half, py0 = (int)sy - half;
            for (int yy = py0; yy <= py0 + 2 * half; yy++)
            {
                if (yy < 0 || yy >= BH) continue;
                int row = yy * BW;
                for (int xx = px0; xx <= px0 + 2 * half; xx++)
                {
                    if (xx < 0 || xx >= BW) continue;
                    big[row + xx] = color;
                }
            }
        }

        private void MarkPolyline(float[] pts, int color)
        {
            if (pts == null || pts.Length < 4) return;

            for (int i = 0; i + 3 < pts.Length; i += 2)
            {
                float x0 = pts[i], z0 = pts[i + 1], x1 = pts[i + 2], z1 = pts[i + 3];
                int steps = (int)Math.Ceiling(Math.Max(Math.Abs(x1 - x0), Math.Abs(z1 - z0)) * 3f) + 1;
                if (steps > 512) steps = 512;

                for (int s = 0; s < steps; s++)
                {
                    float t = (float)s / Math.Max(1, steps - 1);
                    MarkPoint(x0 + (x1 - x0) * t, z0 + (z1 - z0) * t, color);
                }
            }
        }

        private void MarkPoint(float x, float z, int color)
        {
            int vx = (int)Math.Floor(x / 4f);
            int vz = (int)Math.Floor(z / 4f);
            if (vx < 0 || vz < 0 || vx >= src.VoxGw || vz >= src.VoxGh) return;

            int ci = vz * src.VoxGw + vx;
            int hi = src.ColHi[ci];
            if (hi < 0) return;

            // 分区里画下的刃线要跟着那一块一起转、一起挪（嵌套的层也一起算）
            if (src.Sections != null && src.Sections.Count > 0)
            {
                SecXform[] sp = src.Spaces();
                int di = SecTree.DeepestIndex(src.Sections, sp, x, z);
                if (di >= 0 && di < sp.Length) sp[di].Apply(x, z, out x, out z);
            }

            float y = (hi - src.MinLo + 1) * 4f + 0.35f;
            Project(x, y, z, out float sx, out float sy, out _);

            int half = SS + 1;
            int px0 = (int)sx - half, py0 = (int)sy - half;
            for (int yy = py0; yy <= py0 + 2 * half; yy++)
            {
                if (yy < 0 || yy >= BH) continue;
                int row = yy * BW;
                for (int xx = px0; xx <= px0 + 2 * half; xx++)
                {
                    if (xx < 0 || xx >= BW) continue;
                    big[row + xx] = color;   // 标记不参与深度测试：始终看得见
                }
            }
        }

        // ---------------- 拾取 ----------------

        /// <summary>屏幕点反推成模型空间的射线（正交投影，方向恒定）。</summary>
        private void ScreenRay(int mx, int my, out float ox, out float oy, out float oz,
            out float dx, out float dy, out float dz)
        {
            float x = (float)Bounds.renderX, y = (float)Bounds.renderY;
            float w = (float)Bounds.OuterWidth, h = (float)Bounds.OuterHeight;
            float bx = (mx - (x + 3f)) / (w - 6f) * BW;
            float by = (my - (y + 3f)) / (h - 6f) * BH;

            float ps = pscale < 1e-4f ? 1e-4f : pscale;
            float vx = (bx - BW * 0.5f - panX) / ps;
            float vy = (BH * 0.5f - by + panY) / ps;

            // 视图空间：从很远的地方往回看（模型跨在深度 0 两侧，起点必须放在模型前面），方向 +z
            const float Back = -4096f;
            float mox = vx;
            float moy = vy * cosP - Back * sinP;
            float moz = vy * sinP + Back * cosP;
            float mdx = 0f;
            float mdy = -sinP;
            float mdz = cosP;

            ox = mox * cosY + moz * sinY + mcx;
            oy = moy + mcy;
            oz = -mox * sinY + moz * cosY + mcz;
            dx = mdx * cosY + mdz * sinY;
            dy = mdy;
            dz = -mdx * sinY + mdz * cosY;
        }

        /// <summary>射线与显示方块求交，返回最近的命中点（模型空间）。</summary>
        private bool RayModel(float rx0, float ry0, float rz0, float dx, float dy, float dz,
            out float hx, out float hy, out float hz)
        {
            return RayModel(rx0, ry0, rz0, dx, dy, dz, out hx, out hy, out hz, out _);
        }

        private bool RayModel(float rx0, float ry0, float rz0, float dx, float dy, float dz,
            out float hx, out float hy, out float hz, out int hitBox)
        {
            hx = hy = hz = 0f;
            hitBox = -1;
            float best = float.MaxValue;
            bool any = false;

            for (int i = 0; i < boxes.Count; i++)
            {
                float[] b = boxes[i];
                float lox = rx0, loz = rz0;
                float ldx = dx, ldz = dz;

                // 反解这一块的变换：先把射线挪回原坐标系
                if (!(Math.Abs(b[6] - 1f) < 1e-5f && Math.Abs(b[7]) < 1e-5f
                      && Math.Abs(b[8]) < 1e-4f && Math.Abs(b[9]) < 1e-4f))
                {
                    float c = b[6], s = b[7], tx = b[8], tz = b[9];
                    float qx = lox - tx, qz = loz - tz;
                    lox = c * qx + s * qz;
                    loz = -s * qx + c * qz;
                    float sx2 = ldx, sz2 = ldz;
                    ldx = c * sx2 + s * sz2;
                    ldz = -s * sx2 + c * sz2;
                }

                float tmin = 0f, tmax = 1e9f;
                if (!Slab(lox, b[0], b[3], ldx, ref tmin, ref tmax)) continue;
                if (!Slab(ry0, b[1], b[4], dy, ref tmin, ref tmax)) continue;
                if (!Slab(loz, b[2], b[5], ldz, ref tmin, ref tmax)) continue;

                if (tmin < best)
                {
                    best = tmin;
                    any = true;
                    hitBox = i;
                }
            }

            if (!any) return false;
            hx = rx0 + dx * best;
            hy = ry0 + dy * best;
            hz = rz0 + dz * best;
            return true;
        }

        private static bool Slab(float ox, float lo, float hi, float d, ref float tmin, ref float tmax)
        {
            if (Math.Abs(d) < 1e-6f) return ox >= lo && ox <= hi;

            float t1 = (lo - ox) / d, t2 = (hi - ox) / d;
            if (t1 > t2) { float tt = t1; t1 = t2; t2 = tt; }
            if (t1 > tmin) tmin = t1;
            if (t2 < tmax) tmax = t2;
            return tmin <= tmax;
        }

        /// <summary>射线打到某个水平面上（分区拧转 / 框选用，永远不会打空）。</summary>
        private bool RayPlane(int mx, int my, float planeY, out float px, out float pz)
        {
            px = pz = 0f;
            ScreenRay(mx, my, out float ox, out float oy, out float oz,
                out float dx, out float dy, out float dz);
            if (Math.Abs(dy) < 1e-4f) return false;

            float t = (planeY - oy) / dy;
            if (t < 0f) return false;
            px = ox + dx * t;
            pz = oz + dz * t;
            return true;
        }

        // ---------------- 分区选区与把手（直接画进缓冲，和模型一起降采样） ----------------

        /// <summary>把每个分区的覆盖范围画在模型顶面上：别人是暗蓝细框，选中的是琥珀粗框+淡色填充。</summary>
        private void DrawSections()
        {
            if (src.Sections == null) return;

            src.ClearQuads();
            float y = src.ThkSub + 0.5f;

            // 框线太多会把模型糊住：只画选中的那块和它的父层链，其余靠颜色区分
            bool[] showFrame = new bool[src.Sections.Count];
            {
                WeaponSections.Sec cur = src.SelectedSection;
                int guard = 0;
                while (cur != null && guard++ < 64)
                {
                    int idx = src.Sections.IndexOf(cur);
                    if (idx < 0) break;
                    showFrame[idx] = true;
                    int up = cur.Parent;
                    cur = up >= 0 && up < src.Sections.Count ? src.Sections[up] : null;
                }
                if (src.SelectedSection == null)
                    for (int i = 0; i < showFrame.Length; i++) showFrame[i] = true;
            }

            for (int i = 0; i < src.Sections.Count; i++)
            {
                WeaponSections.Sec s = src.Sections[i];
                if (s == null) continue;

                bool sel = ReferenceEquals(s, src.SelectedSection);
                float[] xs = new float[4], ys = new float[4];
                SecCornerBuf(s, s.X0, s.Z0, y, 0, xs, ys);
                SecCornerBuf(s, s.X1, s.Z0, y, 1, xs, ys);
                SecCornerBuf(s, s.X1, s.Z1, y, 2, xs, ys);
                SecCornerBuf(s, s.X0, s.Z1, y, 3, xs, ys);
                src.SetQuad(i, xs, ys);

                // 被挪过的块：原位留一个暗框，一眼看出料是从哪儿搬过来的
                if (sel && (Math.Abs(s.OffX) > 0.01f || Math.Abs(s.OffZ) > 0.01f))
                {
                    // 原位 = 只用父层变换（不含它自己这次位移）
                    float[] gx2 = new float[4], gy2 = new float[4];
                    SecXform par = src.ParentSpaceOf(s);
                    float[] rxx = { s.X0, s.X1, s.X1, s.X0 };
                    float[] rzz = { s.Z0, s.Z0, s.Z1, s.Z1 };
                    for (int k = 0; k < 4; k++)
                    {
                        par.Apply(rxx[k], rzz[k], out float gwx, out float gwz);
                        Project(gwx, y, gwz, out gx2[k], out gy2[k], out _);
                    }
                    for (int k = 0; k < 4; k++)
                    {
                        int j = (k + 1) & 3;
                        LineBuf(gx2[k], gy2[k], gx2[j], gy2[j], unchecked((int)0xFF8A8F96), 0.75f, 1);
                    }
                }

                if (sel || showFrame[i])
                {
                    int col = sel ? unchecked((int)0xFFF5A623) : unchecked((int)0xFF7FB6FF);
                    float al = sel ? 1f : 0.35f;
                    int th = sel ? 3 : 1;
                    // 框线贴着料面走
                    SecXform xf2 = src.SpaceOf(s);
                    var bxs = new System.Collections.Generic.List<float>();
                    var bys = new System.Collections.Generic.List<float>();
                    EdgeBuf(xf2, s.X0, s.Z0, s.X1, s.Z0, bxs, bys);
                    EdgeBuf(xf2, s.X1, s.Z0, s.X1, s.Z1, bxs, bys);
                    EdgeBuf(xf2, s.X1, s.Z1, s.X0, s.Z1, bxs, bys);
                    EdgeBuf(xf2, s.X0, s.Z1, s.X0, s.Z0, bxs, bys);
                    for (int k = 0; k + 1 < bxs.Count; k++)
                        LineBuf(bxs[k], bys[k], bxs[k + 1], bys[k + 1], col, al, th);
                }
            }

            if (src.SelectedSection != null) DrawGizmo(src.SelectedSection);
        }

        private void SecCornerBuf(WeaponSections.Sec s, float lx, float lz, float y, int i,
            float[] xs, float[] ys)
        {
            SecWorld(s, lx, lz, out float wx, out float wz);
            Project(wx, y, wz, out xs[i], out ys[i], out _);
        }

        /// <summary>
        /// 一段框线按 1 体素切开，每一小段用该处料的顶高：框就顺着料面走，
        /// 凸起的地方跟着抬起来，看起来是"贴着工件"而不是悬在上方一个平面上。
        /// </summary>
        private void EdgeBuf(SecXform xf, float ax, float az, float bx, float bz,
            System.Collections.Generic.List<float> xs, System.Collections.Generic.List<float> ys)
        {
            float len = Math.Max(Math.Abs(bx - ax), Math.Abs(bz - az));
            int n = (int)Math.Ceiling(len / 4f);          // 4 子格 = 1 体素
            if (n < 1) n = 1;
            if (n > 512) n = 512;
            float lastH = src.ThkSub;
            for (int i = 0; i <= n; i++)
            {
                float t = (float)i / n;
                float lx = ax + (bx - ax) * t;
                float lz = az + (bz - az) * t;
                xf.Apply(lx, lz, out float wx, out float wz);
                // 高度必须按"这一层自己的坐标"去查：料转过之后世界坐标已经不在原来的格子上，
                // 拿世界坐标查会查空、退回到顶面平面，框就又飘起来了
                float h = src.TopAt(lx, lz);
                if (Math.Abs(h - src.ThkSub) < 0.01f) h = lastH;   // 空处不塌，接着上一段走
                else lastH = h;
                Project(wx, h + 0.6f, wz, out float px, out float py, out _);
                xs.Add(px);
                ys.Add(py);
            }
        }

        /// <summary>
        /// 选中分区的把手。配色和形状照 VSDirector：X 红、Z 橙、平面块绿、旋转环橙，
        /// 悬停/拖动中的把手变青色；环画在水平面上，所以会随俯仰压成椭圆。
        /// </summary>
        private void DrawGizmo(WeaponSections.Sec s)
        {
            GizmoBasis(s, out float cx, out float cy, out float xux, out float xuy,
                out float zux, out float zuy, out float ox, out float oy);

            int colX = GizColor(Giz.MoveX, unchecked((int)0xFFEE6666));
            int colZ = GizColor(Giz.MoveZ, unchecked((int)0xFFEDAA62));
            int colR = GizColor(Giz.Rotate, unchecked((int)0xFFFF9A42));
            int colP = GizColor(Giz.MovePlane, unchecked((int)0xFF77CF75));

            float y = RingY;
            src.SpaceOf(s).Apply(s.PivotX, s.PivotZ, out float pvx, out float pvz);  // 转轴在屏幕上看到的实际位置
            Project(pvx, y, pvz, out _, out _, out float pd);
            float rw = GizRing / Math.Max(1e-4f, pscale);

            // 整圈，前面亮后面暗（和 mod 的前后两层同意思）
            const int seg = 96;
            bool has = false;
            float q0x = 0f, q0y = 0f;
            for (int k = 0; k <= seg; k++)
            {
                float a = (float)(k * Math.PI * 2 / seg);
                Project(pvx + (float)Math.Cos(a) * rw, y, pvz + (float)Math.Sin(a) * rw,
                    out float qx, out float qy, out float qd);
                if (has)
                {
                    bool front = qd < pd;
                    LineBuf(q0x, q0y, qx, qy, colR, front ? 0.95f : 0.35f, front ? 4 : 2);
                }
                q0x = qx; q0y = qy; has = true;
            }

            // 已经转过去的那一段，加亮加粗 + 末端圆点
            float aw = s.Angle * (float)Math.PI / 180f;
            int asteps = Math.Max(2, (int)(Math.Abs(s.Angle) / 1.5f) + 2);
            bool ah = false;
            float a0x = 0f, a0y = 0f;
            for (int k = 0; k <= asteps; k++)
            {
                float a = aw * k / asteps;
                Project(pvx + (float)Math.Cos(a) * rw, y, pvz + (float)Math.Sin(a) * rw,
                    out float qx, out float qy, out _);
                if (ah) LineBuf(a0x, a0y, qx, qy, colR, 1f, 6);
                a0x = qx; a0y = qy; ah = true;
            }

            Project(pvx + (float)Math.Cos(aw) * rw, y, pvz + (float)Math.Sin(aw) * rw,
                out float kx, out float ky, out _);
            PlotBuf(kx, ky, unchecked((int)0xFF14181C), 1f, 1);
            DiscBuf(kx, ky, 13f * BufPerPx, unchecked((int)0xFF14181C), 1f);
            DiscBuf(kx, ky, 9f * BufPerPx, colR, 1f);

            // 平面块：X/Z 一起动
            float[] pxs = new float[4], pys = new float[4];
            if (PlaneQuadBuf(s, pxs, pys))
            {
                FillQuadBuf(pxs, pys, colP, 0.30f);
                for (int k = 0; k < 4; k++)
                {
                    int j = (k + 1) & 3;
                    LineBuf(pxs[k], pys[k], pxs[j], pys[j], colP, 1f, 4);
                }
            }

            // 两个轴箭头
            ArrowBuf(cx, cy, xux, xuy, GizLen, colX);
            ArrowBuf(cx, cy, zux, zuy, GizLen, colZ);

            // 中心点
            DiscBuf(cx, cy, 6.5f * BufPerPx, unchecked((int)0xFF14181C), 1f);
            DiscBuf(cx, cy, 4.5f * BufPerPx, unchecked((int)0xFF55D9FF), 1f);
        }

        /// <summary>实心圆（把手端头用，方形看着太糙）。</summary>
        private void DiscBuf(float cx, float cy, float r, int color, float a)
        {
            int x0 = Math.Max(0, (int)(cx - r)), x1 = Math.Min(BW - 1, (int)(cx + r) + 1);
            int y0 = Math.Max(0, (int)(cy - r)), y1 = Math.Min(BH - 1, (int)(cy + r) + 1);
            float r2 = r * r;
            for (int y = y0; y <= y1; y++)
            {
                float dy = y + 0.5f - cy;
                int row = y * BW;
                for (int x = x0; x <= x1; x++)
                {
                    float dx = x + 0.5f - cx;
                    if (dx * dx + dy * dy > r2) continue;
                    BlendPx(row + x, color, a);
                }
            }
        }

        private int GizColor(Giz g, int baseColor)
        {
            bool on = opGiz == g || (opGiz == Giz.None && hoverGiz == g);
            return on ? unchecked((int)0xFF55D9FF) : baseColor;
        }

        /// <summary>平面块（自由平移）：在 XZ 平面上从中心往外一个方块。</summary>
        private bool PlaneQuadBuf(WeaponSections.Sec s, float[] xs, float[] ys)
        {
            float y = RingY;
            float lw = GizLen / Math.Max(1e-4f, pscale);
            float a = 0.34f * lw, b = 0.62f * lw;
            float ccx = (s.X0 + s.X1) * 0.5f, ccz = (s.Z0 + s.Z1) * 0.5f;
            SecXform sp = src.SpaceOf(s);

            // 方块放在它自己那一层的 X/Z 之间，块转了多少、套了几层都跟着走
            float[] ox = { a, b, b, a }, oz = { a, a, b, b };
            for (int i = 0; i < 4; i++)
            {
                sp.Apply(ccx + ox[i], ccz + oz[i], out float wx, out float wz);
                Project(wx, y, wz, out xs[i], out ys[i], out _);
                if (float.IsNaN(xs[i]) || float.IsNaN(ys[i])) return false;
            }
            return true;
        }

        /// <summary>箭头：杆 + 实心锥头（拿两个三角形拼，跟 mod 的锥体一个意思）。</summary>
        private void ArrowBuf(float cx, float cy, float ux, float uy, float len, int color)
        {
            float px = -uy, py = ux;
            float bx = cx + ux * (len - GizConeL), by = cy + uy * (len - GizConeL);
            float tx = cx + ux * len, ty = cy + uy * len;

            LineBuf(cx, cy, bx, by, unchecked((int)0xFF14181C), 0.9f, (int)(9f * BufPerPx));
            LineBuf(cx, cy, bx, by, color, 1f, (int)(5f * BufPerPx));

            // 深色描边 + 亮锥
            TriBuf(tx + ux * 2f, ty + uy * 2f,
                   bx + px * (GizConeR + 2f), by + py * (GizConeR + 2f),
                   bx - px * (GizConeR + 2f), by - py * (GizConeR + 2f),
                   unchecked((int)0xFF14181C), 1f);
            TriBuf(tx, ty, bx + px * GizConeR, by + py * GizConeR,
                   bx - px * GizConeR, by - py * GizConeR, color, 1f);
        }

        /// <summary>缓冲里的实心三角形（重心坐标填充）。</summary>
        private void TriBuf(float ax, float ay, float bx, float by, float cx, float cy,
            int color, float a)
        {
            float minX = Math.Min(ax, Math.Min(bx, cx)), maxX = Math.Max(ax, Math.Max(bx, cx));
            float minY = Math.Min(ay, Math.Min(by, cy)), maxY = Math.Max(ay, Math.Max(by, cy));
            int x0 = Math.Max(0, (int)minX), x1 = Math.Min(BW - 1, (int)maxX + 1);
            int y0 = Math.Max(0, (int)minY), y1 = Math.Min(BH - 1, (int)maxY + 1);

            float d = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy);
            if (Math.Abs(d) < 1e-6f) return;

            for (int y = y0; y <= y1; y++)
            {
                float sy = y + 0.5f;
                int row = y * BW;
                for (int x = x0; x <= x1; x++)
                {
                    float sx = x + 0.5f;
                    float w0 = ((by - cy) * (sx - cx) + (cx - bx) * (sy - cy)) / d;
                    float w1 = ((cy - ay) * (sx - cx) + (ax - cx) * (sy - cy)) / d;
                    float w2 = 1f - w0 - w1;
                    if (w0 < 0f || w1 < 0f || w2 < 0f) continue;
                    BlendPx(row + x, color, a);
                }
            }
        }

        /// <summary>点是不是落在平面块里（屏幕空间凸四边形）。</summary>
        private static bool PointInQuad(float[] xs, float[] ys, float mx, float my)
        {
            bool pos = false, neg = false;
            for (int k = 0; k < 4; k++)
            {
                int j = (k + 1) & 3;
                float cr = (xs[j] - xs[k]) * (my - ys[k]) - (ys[j] - ys[k]) * (mx - xs[k]);
                if (cr > 0.01f) pos = true;
                else if (cr < -0.01f) neg = true;
                if (pos && neg) return false;
            }
            return true;
        }

        private void BlendPx(int i, int color, float a)
        {
            int d = big[i];
            int dr = (d >> 16) & 0xFF, dg = (d >> 8) & 0xFF, db = d & 0xFF;
            int sr = (color >> 16) & 0xFF, sg = (color >> 8) & 0xFF, sb = color & 0xFF;
            dr = (int)(dr + (sr - dr) * a);
            dg = (int)(dg + (sg - dg) * a);
            db = (int)(db + (sb - db) * a);
            big[i] = unchecked((int)0xFF000000) | (dr << 16) | (dg << 8) | db;
        }

        private void PlotBuf(float x, float y, int color, float a, int th)
        {
            if (th < 1) th = 1;
            int x0 = (int)x - th / 2, y0 = (int)y - th / 2;
            for (int yy = y0; yy < y0 + th; yy++)
            {
                if (yy < 0 || yy >= BH) continue;
                int row = yy * BW;
                for (int xx = x0; xx < x0 + th; xx++)
                {
                    if (xx < 0 || xx >= BW) continue;
                    BlendPx(row + xx, color, a);
                }
            }
        }

        private void LineBuf(float x0, float y0, float x1, float y1, int color, float a, int th)
        {
            float dx = x1 - x0, dy = y1 - y0;
            int steps = (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy))) + 1;
            if (steps < 1) steps = 1;
            if (steps > 4000) steps = 4000;
            for (int k = 0; k <= steps; k++)
            {
                float t = (float)k / steps;
                PlotBuf(x0 + dx * t, y0 + dy * t, color, a, th);
            }
        }

        /// <summary>凸四边形填充（四个点已经是缓冲坐标），按行找交线填。</summary>
        private void FillQuadBuf(float[] xs, float[] ys, int color, float a)
        {
            float minY = float.MaxValue, maxY = float.MinValue;
            for (int k = 0; k < 4; k++)
            {
                if (ys[k] < minY) minY = ys[k];
                if (ys[k] > maxY) maxY = ys[k];
            }
            int y0 = Math.Max(0, (int)minY), y1 = Math.Min(BH - 1, (int)(maxY) + 1);
            if (y1 < y0) return;

            float[] ix = new float[4];
            for (int yy = y0; yy <= y1; yy++)
            {
                float sy = yy + 0.5f;
                int n = 0;
                for (int k = 0; k < 4; k++)
                {
                    int j = (k + 1) & 3;
                    float ya = ys[k], yb = ys[j];
                    if ((sy >= ya && sy < yb) || (sy >= yb && sy < ya))
                    {
                        float t = (sy - ya) / (yb - ya);
                        ix[n++] = xs[k] + (xs[j] - xs[k]) * t;
                        if (n >= 4) break;
                    }
                }
                if (n < 2) continue;

                for (int k = 0; k < n - 1; k++)
                for (int j = 0; j < n - 1 - k; j++)
                    if (ix[j] > ix[j + 1]) { float tt = ix[j]; ix[j] = ix[j + 1]; ix[j + 1] = tt; }

                for (int k = 0; k + 1 < n; k += 2)
                {
                    int xa = Math.Max(0, (int)ix[k]), xb = Math.Min(BW - 1, (int)ix[k + 1]);
                    int row = yy * BW;
                    for (int xx = xa; xx <= xb; xx++) BlendPx(row + xx, color, a);
                }
            }
        }

        /// <summary>把命中点落到一个实心格子上（偏一点就找最近的实心格）。</summary>
        private bool SnapCell(float x, float z, out int gx, out int gz)
        {
            gx = (int)Math.Floor(x);
            gz = (int)Math.Floor(z);
            if (src.IsSolidCell(gx, gz)) return true;

            float bx = 1e9f;
            int fx = -1, fz = -1;
            for (int dz2 = -2; dz2 <= 2; dz2++)
            for (int dx2 = -2; dx2 <= 2; dx2++)
            {
                int cx2 = gx + dx2, cz2 = gz + dz2;
                if (!src.IsSolidCell(cx2, cz2)) continue;
                float ex = cx2 + 0.5f - x, ez = cz2 + 0.5f - z;
                float d2 = ex * ex + ez * ez;
                if (d2 < bx) { bx = d2; fx = cx2; fz = cz2; }
            }

            if (fx < 0) return false;
            gx = fx;
            gz = fz;
            return true;
        }

        private void HandleScreen(WeaponSections.Sec s, out float sx, out float sy)
        {
            src.SpaceOf(s).Apply(s.PivotX, s.PivotZ, out float hx0, out float hz0);
            Project(hx0, src.ThkSub, hz0, out float bx, out float by, out _);
            BufToScreen(bx, by, (float)Bounds.renderX, (float)Bounds.renderY,
                (float)Bounds.OuterWidth, (float)Bounds.OuterHeight, out sx, out sy);
        }

        /// <summary>屏幕坐标 → 缓冲坐标（和 BufToScreen 同一套换算）。</summary>
        private void ScreenToBuf(int mx, int my, out float bx, out float by)
        {
            float x = (float)Bounds.renderX, y = (float)Bounds.renderY;
            float w = (float)Bounds.OuterWidth, h = (float)Bounds.OuterHeight;
            bx = (mx - (x + 3f)) / (w - 6f) * BW;
            by = (my - (y + 3f)) / (h - 6f) * BH;
        }

        /// <summary>分区局部坐标 → 模型坐标（连父层的旋转/位移一起算）。</summary>
        private void SecWorld(WeaponSections.Sec s, float lx, float lz, out float wx, out float wz)
        {
            src.SpaceOf(s).Apply(lx, lz, out wx, out wz);
        }

        /// <summary>
        /// 选中分区的那套把手，全部在缓冲坐标系里算：
        /// 中心点、X/Z 两个平移箭头方向、转轴（分区左端）和它的屏幕方向。
        /// </summary>
        /// <summary>把手所在的高度：模型顶面再高一点点。</summary>
        private float RingY => src.ThkSub + 0.5f;

        /// <summary>把手用的屏幕基：分区中心、X/Z 轴的屏幕方向、转轴（分区左端）位置。</summary>
        private void GizmoBasis(WeaponSections.Sec s,
            out float cx, out float cy,
            out float xux, out float xuy,
            out float zux, out float zuy,
            out float ox, out float oy)
        {
            float y = RingY;
            float lcx = (s.X0 + s.X1) * 0.5f, lcz = (s.Z0 + s.Z1) * 0.5f;
            SecWorld(s, lcx, lcz, out float wcx, out float wcz);
            Project(wcx, y, wcz, out cx, out cy, out _);

            // 轴方向取"它所在那一层"的轴，嵌套、旋转过的块箭头才和料对齐
            src.SpaceOf(s).Vec(1f, 0f, out float ax, out float az);
            Project(wcx + ax, y, wcz + az, out float sx2, out float sy2, out _);
            float vx = sx2 - cx, vy = sy2 - cy;
            float len = (float)Math.Sqrt(vx * vx + vy * vy);
            if (len < 1e-4f) { vx = 1f; vy = 0f; len = 1f; }
            xux = vx / len; xuy = vy / len;

            src.SpaceOf(s).Vec(0f, 1f, out ax, out az);
            Project(wcx + ax, y, wcz + az, out sx2, out sy2, out _);
            vx = sx2 - cx; vy = sy2 - cy;
            len = (float)Math.Sqrt(vx * vx + vy * vy);
            if (len < 1e-4f) { vx = 0f; vy = 1f; len = 1f; }
            zux = vx / len; zuy = vy / len;

            // 转轴在分区左端
            SecWorld(s, s.PivotX, s.PivotZ, out float wx, out float wz);
            Project(wx, y, wz, out ox, out oy, out _);
        }

        /// <summary>
        /// 鼠标（缓冲坐标）压在哪个把手上。照 mod 的判定：先看面块，再按"谁离得近"取线/环。
        /// </summary>
        private Giz HitGizmo(WeaponSections.Sec s, float mx, float my)
        {
            GizmoBasis(s, out float cx, out float cy, out float xux, out float xuy,
                out float zux, out float zuy, out float ox, out float oy);

            // 面块优先（它是"面"，比线好点）
            float[] pxs = new float[4], pys = new float[4];
            if (PlaneQuadBuf(s, pxs, pys) && PointInQuad(pxs, pys, mx, my)) return Giz.MovePlane;

            float best = GizPick;
            Giz pick = Giz.None;

            // 旋转环（水平面圆的投影，所以按点采样比距离）
            float y = RingY;
            float rw = GizRing / Math.Max(1e-4f, pscale);
            src.SpaceOf(s).Apply(s.PivotX, s.PivotZ, out float pvx, out float pvz);

            // 环上那个把手圆点单独给个大一点的热区，转的时候最好抓
            float aw = s.Angle * (float)Math.PI / 180f;
            Project(pvx + (float)Math.Cos(aw) * rw, y, pvz + (float)Math.Sin(aw) * rw,
                out float kx, out float ky, out _);
            if (Dist(mx, my, kx, ky) < 15f * BufPerPx) return Giz.Rotate;

            const int seg = 48;
            float prevX = 0f, prevY = 0f;
            bool has = false;
            for (int k = 0; k <= seg; k++)
            {
                float a = (float)(k * Math.PI * 2 / seg);
                Project(pvx + (float)Math.Cos(a) * rw, y, pvz + (float)Math.Sin(a) * rw,
                    out float qx, out float qy, out _);
                if (has)
                {
                    float d = DistToSeg(mx, my, prevX, prevY, qx, qy);
                    if (d < best) { best = d; pick = Giz.Rotate; }
                }
                prevX = qx; prevY = qy; has = true;
            }

            float da = DistToSeg(mx, my, cx, cy, cx + xux * GizLen, cy + xuy * GizLen);
            if (da < best) { best = da; pick = Giz.MoveX; }

            da = DistToSeg(mx, my, cx, cy, cx + zux * GizLen, cy + zuy * GizLen);
            if (da < best) { best = da; pick = Giz.MoveZ; }

            return pick;
        }

        private static float Dist(float ax, float ay, float bx, float by)
        {
            float dx = ax - bx, dy = ay - by;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private static float Dist2(float ax, float ay, float bx, float by)
        {
            float dx = ax - bx, dy = ay - by;
            return dx * dx + dy * dy;
        }

        private static float DistToSeg(float px, float py, float ax, float ay, float bx, float by)
        {
            float vx = bx - ax, vy = by - ay;
            float len2 = vx * vx + vy * vy;
            float t = len2 < 1e-6f ? 0f : ((px - ax) * vx + (py - ay) * vy) / len2;
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return Dist(px, py, ax + vx * t, ay + vy * t);
        }

        private void UpdateHover(int mx, int my)
        {            hoverOk = false;
            hoverCellOk = false;
            if (!IsPositionInside(mx, my)) return;

            ScreenRay(mx, my, out float ox, out float oy, out float oz,
                out float dx, out float dy, out float dz);

            // 射线打不中料（光标压在轮廓外侧一点点、或是斜边那种缝隙里）时，
            // 以前这里直接 return，刃口模式的取格压根轮不到执行 —— 表现就是"这一段就是不亮"。
            if (RayModel(ox, oy, oz, dx, dy, dz, out float hx, out float hy, out float hz))
            {
                Project(hx, hy, hz, out float bx, out float by, out _);
                hoverPx = bx;
                hoverPy = by;
                hoverOk = true;
            }

            // 刃口涂抹要把"这一下会涂到哪一格"先亮出来
            if (Mode == RefineMode.Edge && CursorCellEdge(mx, my, out int gx, out int gz))
            {
                hoverCellOk = true;
                hoverGx = gx;
                hoverGz = gz;
            }
        }

        // ---------------- 交互 ----------------

        /// <summary>
        /// 鼠标指到的那颗体素：返回它在**原始模型**里的位置，以及它属于哪一层。
        /// 转过、搬过的料会甩出原来的框，光靠"点在框里"判断会掉回没转的那一层，所以直接认料。
        /// 返回 false = 这一下没指到料（指到空白平面上）。
        /// </summary>
        private bool CursorSource(int mx, int my, out float sx, out float sz, out int space)
        {
            sx = sz = 0f;
            space = -1;

            ScreenRay(mx, my, out float ox, out float oy, out float oz,
                out float dx, out float dy, out float dz);
            if (!RayModel(ox, oy, oz, dx, dy, dz, out float hx, out float hy, out float hz, out int bi))
                return false;
            if (bi < 0 || bi >= boxes.Count) return false;

            // 把命中点反解回"这块料原本长在哪"——这一步是框选跟手的关键
            float[] b = boxes[bi];
            sx = hx;
            sz = hz;
            if (!(Math.Abs(b[6] - 1f) < 1e-5f && Math.Abs(b[7]) < 1e-5f
                  && Math.Abs(b[8]) < 1e-4f && Math.Abs(b[9]) < 1e-4f))
            {
                float c = b[6], s = b[7], tx = b[8], tz = b[9];
                float qx = sx - tx, qz = sz - tz;
                sx = c * qx + s * qz;
                sz = -s * qx + c * qz;
            }

            // 层号直接问"这块料是谁画的"：转过、搬过的料会甩出原来的框，
            // 靠"点在不在框里"猜会把层认错，框就画到没转过的老位置上去了
            space = b.Length > 10 ? (int)b[10] : -1;
            return true;
        }

        /// <summary>
        /// 涂一格，并且把"上一次涂到的格 → 这一格"中间漏掉的一起补上。
        /// 拖得快的时候鼠标事件是跳的，只涂当前格会涂成一串断续的点。
        /// </summary>
        /// <summary>
        /// 涂一格，并且把"上一次涂到的格 → 这一格"中间漏掉的一起补上。
        /// 拖得快的时候鼠标事件是跳的，只涂当前格会涂成一串断续的点。
        /// 返回 true = 真的有格子变了（撤销按"一次涂抹一步"记）。
        /// </summary>
        private bool PaintLine(int gx, int gz, bool on)
        {
            bool changed = false;

            if (!paintLastOk)
            {
                if (Mode == RefineMode.Edge) changed = src.SetEdgeCell(gx, gz, on);
                else changed = src.SetEraseCell(gx, gz, on);
                return changed;
            }

            int x0 = paintLastX, z0 = paintLastZ;
            int dx = Math.Abs(gx - x0), dz = Math.Abs(gz - z0);
            int sx = x0 < gx ? 1 : -1, sz = z0 < gz ? 1 : -1;
            int err = dx - dz;

            while (true)
            {
                if (Mode == RefineMode.Edge) { if (src.SetEdgeCell(x0, z0, on)) changed = true; }
                else { if (src.SetEraseCell(x0, z0, on)) changed = true; }

                if (x0 == gx && z0 == gz) break;
                int e2 = 2 * err;
                if (e2 > -dz) { err -= dz; x0 += sx; }
                if (e2 < dx) { err += dx; z0 += sz; }
            }
            return changed;
        }

        /// <summary>
        /// 鼠标指到的那一格（已经换算回这一层自己的坐标）。
        /// 指不到料才退回"顶面平面投影"，这样空白处也能落点、不会整块面板失灵。
        /// </summary>
        private bool CursorCell(int mx, int my, out int gx, out int gz)
        {
            gx = gz = 0;
            if (!CursorRaw(mx, my, out float sx, out float sz)) return false;
            return SnapCell(sx, sz, out gx, out gz);
        }

        /// <summary>
        /// 刃口涂抹专用的取格：比 CursorCell 宽松。
        /// 刀身斜边、转过/折过的位置，命中点反解回来常常落在实心格外面一点点，
        /// 原来只搜 ±2 格就整段涂不上；这里搜到 ±6 格，还不行就按指针位置夹一格。
        /// </summary>
        private bool CursorCellEdge(int mx, int my, out int gx, out int gz)
        {
            if (CursorCell(mx, my, out gx, out gz) && IsOutlineCell(gx, gz)) return true;

            if (CursorRaw(mx, my, out float sx, out float sz))
            {
                if (SnapCellWide(sx, sz, 6, out gx, out gz) && IsOutlineCell(gx, gz)) return true;
                if (SnapOutline(sx, sz, 6, out gx, out gz)) return true;
            }

            if (!CursorCellLoose(mx, my, out gx, out gz))
                return EdgeCellByScreen(mx, my, out gx, out gz);

            // 兜底：按指针在模型上的落点找最近的"轮廓格"（有空格邻居的料格），
            // 刃口本来就该涂在轮廓上；以前兜底找的是最近的实心格，
            // 会挑到料内部那种根本看不见的格子，表现就是"点了没反应"
            if (SnapOutline(gx + 0.5f, gz + 0.5f, Math.Max(src.Gw, src.Gh), out int ox2, out int oz2))
            {
                gx = ox2;
                gz = oz2;
                return true;
            }
            return SnapCellWide(gx + 0.5f, gz + 0.5f, Math.Max(src.Gw, src.Gh), out gx, out gz);
        }

        /// <summary>
        /// 最后一道兜底：射线压根没打中料（光标停在轮廓外侧一点点、视角又很平的时候，
        /// 连顶面平面都交不上）就按**屏幕距离**找最近的轮廓格。
        /// 只要光标贴在刀身边上，就一定能拿到一格。
        /// </summary>
        private bool EdgeCellByScreen(int mx, int my, out int gx, out int gz)
        {
            gx = gz = 0;
            int gw = src.Gw, gh = src.Gh;
            if (gw <= 0 || gh <= 0) return false;

            SecXform[] sp = src.Sections != null && src.Sections.Count > 0 ? src.Spaces() : null;
            float best = 1e9f;
            int fx = -1, fz = -1;

            for (int z = 0; z < gh; z++)
            for (int x = 0; x < gw; x++)
            {
                if (!IsOutlineCell(x, z)) continue;

                float wx = x + 0.5f, wz = z + 0.5f;
                float h = src.TopAt(wx, wz);
                if (sp != null)
                {
                    int di = SecTree.DeepestIndex(src.Sections, sp, wx, wz);
                    if (di >= 0 && di < sp.Length) sp[di].Apply(wx, wz, out wx, out wz);
                }

                Project(wx, h + 0.8f, wz, out float bx, out float by, out _);
                BufToScreen(bx, by, (float)Bounds.renderX, (float)Bounds.renderY,
                    (float)Bounds.OuterWidth, (float)Bounds.OuterHeight, out float sx, out float sy);

                float dx = sx - mx, dy = sy - my;
                float d2 = dx * dx + dy * dy;
                if (d2 < best) { best = d2; fx = x; fz = z; }
            }

            if (fx < 0) return false;

            // 太远就不认（避免在面板空白处随手一点就涂到刀上）
            if (best > 60f * 60f) return false;
            gx = fx;
            gz = fz;
            return true;
        }

        /// <summary>这一格是不是轮廓（有一侧是空的）。</summary>
        private bool IsOutlineCell(int gx, int gz)
        {
            if (!src.IsSolidCell(gx, gz)) return false;
            return !src.IsSolidCell(gx + 1, gz) || !src.IsSolidCell(gx - 1, gz)
                || !src.IsSolidCell(gx, gz + 1) || !src.IsSolidCell(gx, gz - 1);
        }

        /// <summary>在半径内找离 (x,z) 最近的轮廓格。</summary>
        private bool SnapOutline(float x, float z, int radius, out int gx, out int gz)
        {
            gx = gz = 0;
            int cx0 = (int)Math.Floor(x), cz0 = (int)Math.Floor(z);
            float best = 1e9f;
            int fx = -1, fz = -1;
            for (int dz2 = -radius; dz2 <= radius; dz2++)
            for (int dx2 = -radius; dx2 <= radius; dx2++)
            {
                int cx2 = cx0 + dx2, cz2 = cz0 + dz2;
                if (!IsOutlineCell(cx2, cz2)) continue;
                float ex = cx2 + 0.5f - x, ez = cz2 + 0.5f - z;
                float d2 = ex * ex + ez * ez;
                if (d2 < best) { best = d2; fx = cx2; fz = cz2; }
            }
            if (fx < 0) return false;
            gx = fx;
            gz = fz;
            return true;
        }

        /// <summary>在给定半径内找最近的实心格。</summary>
        private bool SnapCellWide(float x, float z, int radius, out int gx, out int gz)
        {
            gx = (int)Math.Floor(x);
            gz = (int)Math.Floor(z);

            float best = 1e9f;
            int fx = -1, fz = -1;
            for (int dz2 = -radius; dz2 <= radius; dz2++)
            for (int dx2 = -radius; dx2 <= radius; dx2++)
            {
                int cx2 = gx + dx2, cz2 = gz + dz2;
                if (!src.IsSolidCell(cx2, cz2)) continue;
                float ex = cx2 + 0.5f - x, ez = cz2 + 0.5f - z;
                float d2 = ex * ex + ez * ez;
                if (d2 < best) { best = d2; fx = cx2; fz = cz2; }
            }

            if (fx < 0) return false;
            gx = fx;
            gz = fz;
            return true;
        }

        /// <summary>鼠标指到的位置（这一层自己的坐标，不吸格）。划线定哪一侧要用它。</summary>
        private bool CursorRaw(int mx, int my, out float sx, out float sz)
        {
            if (CursorSource(mx, my, out sx, out sz, out _)) return true;
            if (!RayPlane(mx, my, src.ThkSub, out sx, out sz)) return false;
            return true;
        }

        /// <summary>鼠标指到的格子（宽松版）：点到料外面也照样给一格，只按网格范围夹一下。</summary>
        private bool CursorCellLoose(int mx, int my, out int gx, out int gz)
        {
            gx = gz = 0;
            if (!CursorRaw(mx, my, out float sx, out float sz)) return false;
            if (SnapCell(sx, sz, out gx, out gz)) return true;

            // 料外的点也认，而且允许落到网格外面一小圈：
            // 修弧形刃尖时线头本来就要从料外起、在料外收，夹死在网格边上会把线拉变形。
            gx = ClampLoose((int)Math.Floor(sx), src.Gw);
            gz = ClampLoose((int)Math.Floor(sz), src.Gh);
            return src.Gw > 0 && src.Gh > 0;
        }

        /// <summary>
        /// 划线用的落点：**点在哪就是哪**。
        /// 不去吸最近的料格、也不往轮廓上贴——端点被挪了，线就歪，切出来就是一截台阶。
        /// 只把网格外超过一大截的位置夹回来（防止点出天际）。
        /// </summary>
        private bool CursorCellPoint(int mx, int my, out int gx, out int gz)
        {
            gx = gz = 0;
            if (!CursorRaw(mx, my, out float sx, out float sz)) return false;
            gx = ClampLoose((int)Math.Round(sx), src.Gw);
            gz = ClampLoose((int)Math.Round(sz), src.Gh);
            return src.Gw > 0 && src.Gh > 0;
        }

        /// <summary>网格外允许伸出去的距离（子格，= 48 个体素）：端点要能落在离料很远的空气里。</summary>
        public const int LooseMargin = 192;

        private static int ClampLoose(int v, int n)
        {
            if (v < -LooseMargin) v = -LooseMargin;
            else if (v > n - 1 + LooseMargin) v = n - 1 + LooseMargin;
            return v;
        }

        /// <summary>按鼠标停的那一侧定"切掉哪边"：SideSign 给的是鼠标侧，裁切要的是磨除侧，符号反一下。</summary>
        private void ApplyCutSide(int mx, int my)
        {
            if (src.PointCount < 2) return;
            if (!CursorRaw(mx, my, out float rx, out float rz)) return;

            // 记下当前视线方向：确认时用它和两点连线定平面（切面才是平的）
            ScreenRay(mx, my, out float _rox, out float _roy, out float _roz,
                out lastRayX, out lastRayY, out lastRayZ);

            if (CursorCutSide(rx, rz, out int cutSide)) src.Side = cutSide;
        }

        /// <summary>
        /// 把刚确认的这一刀同时记成预览裁剪平面：两点 + 当前视线 → 平面。
        /// 预览里的切面因此能画成平整斜面，而不是一格格的台阶。
        /// </summary>
        internal void TryAddRenderPlane(int[] xs, int[] zs, int keepSide)
        {
            if (src == null || xs == null || zs == null || xs.Length < 2) return;
            if (TryMakePlane(xs[0], zs[0], xs[xs.Length - 1], zs[zs.Length - 1], keepSide, out PlaneCut.Plane pl))
                renderPlanes.Add(pl);
        }

        /// <summary>
        /// 两点（细格坐标）+ 保留侧 → 竖直裁剪平面。
        /// 跟 WeaponMeshBuilder.ApplyPlaneCuts 是同一个面；符号约定同 WeaponRefine：
        /// cross = dx*(z-z0) - dz*(x-x0)，keepSide > 0 保留 cross >= 0 那侧，< 0 反过来。
        /// 两点重合 / 坐标无效时返回 false。
        /// </summary>
        private static bool TryMakePlane(float x0, float z0, float x1, float z1, int keepSide, out PlaneCut.Plane pl)
        {
            pl = default;
            float dx = x1 - x0, dz = z1 - z0;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-6f || float.IsNaN(len) || float.IsInfinity(len)) return false;
            float nx = -dz / len, nz = dx / len;
            float d = -(nx * x0 + nz * z0);
            if (keepSide < 0)
            {
                nx = -nx; nz = -nz; d = -d;
            }
            if (float.IsNaN(d) || float.IsInfinity(d)) return false;
            // 修型的一刀只切在这两个点之间：端点以外整片保留，不会顺着延长线把两头削掉
            pl = new PlaneCut.Plane { Nx = nx, Ny = 0f, Nz = nz, D = d }.BoundedTo(x0, z0, x1, z1);
            return true;
        }

        /// <summary>
        /// 从已存下的刀口（细格坐标）还原预览裁剪平面：首尾两点定走向、竖直面。
        /// 刀口数据无效时返回一个空平面（不裁任何东西，也不加切面）。
        /// </summary>
        private static PlaneCut.Plane PlaneFromCut(WeaponRefine.CutRec c)
        {
            if (c?.Pts != null && c.Pts.Length >= 4)
            {
                int last = c.Pts.Length - 2;
                if (TryMakePlane(c.Pts[0], c.Pts[1], c.Pts[last], c.Pts[last + 1], c.Side, out PlaneCut.Plane pl))
                {
                    // 老刀口（没带 Bounded 标记）当年就是一直切到料边的，预览也得照样无限延长，
                    // 否则老武器一开面板外形就跟手持的不一样
                    if (!c.Bounded)
                    {
                        pl.HasBound = false;
                        pl.Bx = pl.Bz = pl.Ex = pl.Ez = 0f;
                    }
                    return pl;
                }
            }
            return new PlaneCut.Plane { Nx = 0f, Ny = 0f, Nz = 0f, D = 1f };
        }

        /// <summary>
        /// 鼠标停在哪一侧就切哪一侧：拿鼠标点和刀口折线算叉积定侧，
        /// 跟线的斜率、画的方向都无关（以前横着切一刀时只有几列生效，就是因为按 z 高低比）。
        /// 返回的 Side 是"保留侧"：鼠标那侧是要磨掉的，所以取反。
        /// </summary>
        private bool CursorCutSide(float rx, float rz, out int cutSide)
        {
            cutSide = 0;

            float[] c = src.CurvePts;
            int sgn;
            if (c != null && c.Length >= 4) sgn = WeaponRefine.PolySide(c, rx, rz);
            else if (src.PointCount >= 2) sgn = WeaponRefine.SideSign(src.PointXs(), src.PointZs(), rx, rz);
            else return false;

            if (sgn == 0) return false;
            cutSide = -sgn;
            return true;
        }

        /// <summary>
        /// 框选的落点：优先钉在鼠标指到的体素上（吸体素格也最准），
        /// 指不到料才退回"顶面平面投影"，这样起点永远压在你看见的那颗体素上。
        /// space &lt; 0 表示由这里自己决定落在哪一层，否则统一换算到指定层（拖动中要固定层）。
        /// </summary>
        private int CursorLocal(int mx, int my, float mbx, float mby, float plx, float plz, int space,
            out float lx, out float lz)
        {
            SecXform[] sp = src.Spaces();
            if (CursorSource(mx, my, out float sx, out float sz, out int own))
            {
                int use = space < 0 ? own : space;
                // 上面已经把命中点反解成"原始模型坐标"了，框本身存的也是原始坐标，
                // 这里再套一次反解 = 把落点推回没转过的老位置（框选起点乱跑就是这么来的）
                lx = sx;
                lz = sz;
                return use;
            }

            int fb = space < 0 ? src.SpaceAtScreen(mbx, mby) : space;
            SecTree.FromModel(src.Sections, sp, fb, plx, plz, out lx, out lz);
            return fb;
        }

        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
        {
            // 合成器对部分事件不做位置过滤，这里再兜一层
            if (!IsPositionInside(args.X, args.Y)) return;

            if (args.Button == EnumMouseButton.Middle)
            {
                panning = true;
                orbiting = false;
                lastX = args.X;
                lastY = args.Y;
                opDragging = false;
                args.Handled = true;
                return;
            }

            if (args.Button == EnumMouseButton.Right)
            {
                orbiting = true;
                panning = false;
                orbitMoved = false;
                lastX = args.X;
                lastY = args.Y;
                opDragging = false;
                args.Handled = true;
                return;
            }

            if (args.Button != EnumMouseButton.Left) return;
            if (src == null) return;

            // 没选功能：左键什么也不做（只能转视角、平移）
            if (Mode == RefineMode.None) { args.Handled = true; return; }

            lastX = args.X;
            lastY = args.Y;
            downX = args.X;
            downY = args.Y;

            if (Mode == RefineMode.Section)
            {
                // 分区：全在顶面这个平面上算位置，抓不到料也能继续
                float planeY = src.ThkSub;
                if (!RayPlane(args.X, args.Y, planeY, out float px, out float pz)) return;
                ScreenToBuf(args.X, args.Y, out float mbx, out float mby);

                opDragging = true;
                opMoved = false;
                opSel = false;
                opGiz = Giz.None;

                // 先认把手：旋转环就压在折痕上，环的一半盖着父层的料。
                // 要是先认料，一按环就变成"选中父层那一块"，环永远抓不住。
                WeaponSections.Sec sel = src.SelectedSection;
                if (sel != null)
                {
                    Giz g = HitGizmo(sel, mbx, mby);
                    if (g != Giz.None)
                    {
                        opGiz = g;
                        if (g == Giz.Rotate)
                        {
                            src.BeginRotate(sel, px, pz);
                        }
                        else
                        {
                            src.BeginMove(sel, px, pz);
                            grabX = px;
                            grabZ = pz;
                            if (g == Giz.MoveX || g == Giz.MoveZ)
                            {
                                // 轴拖：按射线在这个轴上的位置变化算，和 mod 的 Dot(offset, direction) 一个意思
                                SecWorld(sel, (sel.X0 + sel.X1) * 0.5f, (sel.Z0 + sel.Z1) * 0.5f,
                                    out axisBaseX, out axisBaseZ);
                                ScreenRay(args.X, args.Y, out float rox, out float roy, out float roz,
                                    out float rdx, out float rdy, out float rdz);
                                // 轴方向跟着它所在的那一层走（嵌套过的块是斜的）
                                src.SpaceOf(sel).Vec(g == Giz.MoveX ? 1f : 0f, g == Giz.MoveX ? 0f : 1f,
                                    out float axv, out float azv);
                                if (!RayAxisT(rox, roy, roz, rdx, rdy, rdz, axisBaseX, RingY, axisBaseZ,
                                        axv, 0f, azv, out axisT0))
                                    axisT0 = 0f;
                            }
                        }
                        args.Handled = true;
                        return;
                    }
                }

                // 再认料：鼠标指到哪颗体素，就选中它属于哪一块，并且"就在这一块里面"起新框。
                // 转过的那块，它原来的框早就跟着转走了，光按屏幕平面算会把新框挂到最外层，
                // 一松手料就跳回没转过的位置——这就是"第二次选区跳回起始位置"的根。
                WeaponSections.Sec under = null;
                int underSp = -1;
                if (CursorSource(args.X, args.Y, out float hux, out float huz, out int husp))
                {
                    underSp = husp;
                    if (husp >= 0 && husp < src.Sections.Count) under = src.Sections[husp];
                }
                if (under == null)
                {
                    // 没指到料，只指到了框（在淡蓝色框里、料外面的地方按下）。
                    // px/pz 是顶面上的"显示坐标"，直接拿去比原始矩形会落空——转过的那块料
                    // 在原始坐标里根本不在那个位置，于是父层丢了，一松手整段跳回去。
                    // 所以先按屏幕上的框认（投影过的斜框也认得出），再逐块反解回它自己的坐标比。
                    underSp = src.SpaceAtScreen(mbx, mby);
                    if (underSp < 0 || underSp >= src.Sections.Count)
                    {
                        SecXform[] spx = src.Spaces();
                        for (int i = src.Sections.Count - 1; i >= 0; i--)
                        {
                            SecTree.FromModel(src.Sections, spx, i, px, pz, out float rx, out float rz);
                            if (src.Sections[i].Contains(rx, rz)) { underSp = i; break; }
                        }
                    }
                    if (underSp >= 0 && underSp < src.Sections.Count) under = src.Sections[underSp];
                }
                if (under != null)
                {
                    src.Select(under);
                    pressOnSection = true;
                }
                else
                {
                    pressOnSection = false;
                }

                // 一下没拉就只是一次选中；拉着走就是在这块里面再框一折
                int par = CursorLocal(args.X, args.Y, mbx, mby, px, pz, underSp,
                    out float lxs, out float lzs);
                opSel = true;
                src.BeginSel(par, GuiElementRefineCanvas.SnapVox(lxs), GuiElementRefineCanvas.SnapVox(lzs));
                args.Handled = true;
                return;
            }

            // 刀尖线模式：点两下画刀尖过渡线（任意走向、不吸坐标轴），第二下自动提交。
            if (Mode == RefineMode.Tip)
            {
                if (CursorCellPoint(args.X, args.Y, out int tgx, out int tgz))
                {
                    src.AddPointAt(tgx, tgz);
                    if (src.PointCount >= 2) OnSubmit?.Invoke();
                }
                args.Handled = true;
                return;
            }

            // 开刃模式：每次前两下点一条新刃线的两端、第三下选这条刃线的开刃侧；
            // 多条刃线会依次追加（双刃两侧各画一条），不会再被当成刀尖过渡线。
            if (Mode == RefineMode.Edge)
            {
                if (src.PointCount >= 2)
                {
                    if (CursorRaw(args.X, args.Y, out float erx, out float erz))
                    {
                        float[] ec = src.CurvePts;
                        int sgn = ec != null && ec.Length >= 4
                            ? WeaponRefine.PolySide(ec, erx, erz)
                            : WeaponRefine.SideSign(src.PointXs(), src.PointZs(), erx, erz);
                        if (sgn != 0)
                        {
                            src.EdgeChoice = sgn;
                            OnSubmit?.Invoke();
                        }
                    }
                }
                else if (CursorCellPoint(args.X, args.Y, out int egx, out int egz))
                {
                    if (src.PointCount == 1)
                    {
                        int[] qx = src.PointXs(), qz = src.PointZs();
                        if (qx.Length > 0 && qz.Length > 0)
                        {
                            int ddx = egx - qx[0], ddz = egz - qz[0];
                            if (Math.Abs(ddx) >= Math.Abs(ddz)) egz = qz[0];
                            else egx = qx[0];
                        }
                    }
                    src.AddPointAt(egx, egz);
                }
                args.Handled = true;
                return;
            }

            // 其余模式打在看到的表面上。
            // 注意：转过、搬过的料在原始坐标里已经不在那儿了，所以先按"鼠标指到的那颗料"
            // 反解回它自己那一层的坐标，再吸格；直接拿显示坐标去吸会落到空处（划线/刃口点不动料）。
            if (!CursorCell(args.X, args.Y, out int cx2, out int cz2)) return;

            if (Mode == RefineMode.Erase)
            {
                // 一次按住=一次涂抹：撤销一步就把这一笔整个退掉
                src.BeginStrokeUndo();
                eraseOn = !src.IsEraseCell(cx2, cz2);
                strokeChanged = src.SetEraseCell(cx2, cz2, eraseOn);
                opDragging = true;
                paintLastOk = true;
                paintLastX = cx2;
                paintLastZ = cz2;
                opSel = false;
                opGiz = Giz.None;
            }
            else if (Mode == RefineMode.Edge)
            {
                // 涂抹：按下去涂上，同一格再按一下擦掉；按住拖动连着涂
                src.BeginStrokeUndo();
                edgePaintOn = !src.IsEdgeCell(cx2, cz2);
                strokeChanged = src.SetEdgeCell(cx2, cz2, edgePaintOn);
                opDragging = true;
                paintLastOk = true;
                paintLastX = cx2;
                paintLastZ = cz2;
                opSel = false;
                opGiz = Giz.None;
            }
            else
            {
                // 划线裁切：第一下起点、第二下终点、第三下确认（鼠标停在哪一侧就切哪一侧）
                if (Mode == RefineMode.Cut && src.PointCount >= 2)
                {
                    ApplyCutSide(args.X, args.Y);
                    OnSubmit?.Invoke();
                }
                else if (Mode == RefineMode.Cut)
                {
                    // 点哪就是哪：料外、空气里照样落点，不吸格也不贴轮廓
                    if (CursorCellPoint(args.X, args.Y, out int gx3, out int gz3)) src.AddPointAt(gx3, gz3);
                }
                else
                {
                    src.AddPointAt(cx2, cz2);
                }
            }

            args.Handled = true;
        }

        public override void OnMouseMove(ICoreClientAPI api, MouseEvent args)
        {
            if (panning)
            {
                int ddx = args.X - lastX, ddy = args.Y - lastY;
                lastX = args.X;
                lastY = args.Y;
                if (ddx == 0 && ddy == 0) return;

                float w = (float)Bounds.OuterWidth - 6f, h = (float)Bounds.OuterHeight - 6f;
                if (w < 8f) w = 8f;
                if (h < 8f) h = 8f;
                panX += ddx * BW / w;
                panY += ddy * BH / h;

                dirty = true;
                args.Handled = true;
                return;
            }

            if (orbiting)
            {
                int dx = args.X - lastX;
                int dy = args.Y - lastY;
                lastX = args.X;
                lastY = args.Y;
                if (dx != 0 || dy != 0) orbitMoved = true;
                if (dx == 0 && dy == 0) return;

                yaw += dx * 0.55f;
                pitch += dy * 0.45f;
                if (pitch > 82f) pitch = 82f;
                if (pitch < -16f) pitch = -16f;
                if (yaw > 360f) yaw -= 360f;
                if (yaw < -360f) yaw += 360f;

                dirty = true;
                args.Handled = true;
                return;
            }

            if (opDragging && src != null)
            {
                // 只是点一下选中：手抖几个像素不算拖动，免得一选就挪走一格
                if (Mode == RefineMode.Section && opGiz == Giz.Body && !opMoved
                    && Dist(args.X, args.Y, downX, downY) < 4f)
                {
                    args.Handled = true;
                    return;
                }

                opMoved = true;
                if (Mode == RefineMode.Section)
                {
                    if (!RayPlane(args.X, args.Y, src.ThkSub, out float px, out float pz)) return;

                    if (opGiz == Giz.Rotate)
                    {
                        src.DragRotate(px, pz, CtrlDown());
                    }
                    else if (opGiz == Giz.MoveX || opGiz == Giz.MoveZ)
                    {
                        // 沿轴：射线与轴线的最近点差多少，就挪多少（不会因为视角斜而跑偏）
                        ScreenRay(args.X, args.Y, out float rox, out float roy, out float roz,
                            out float rdx, out float rdy, out float rdz);
                        if (RayAxisT(rox, roy, roz, rdx, rdy, rdz, axisBaseX, RingY, axisBaseZ,
                                opGiz == Giz.MoveX ? 1f : 0f, 0f, opGiz == Giz.MoveX ? 0f : 1f, out float t))
                        {
                            float d = t - axisT0;
                            if (opGiz == Giz.MoveX) src.MoveByCells(d, 0f, CtrlDown());
                            else src.MoveByCells(0f, d, CtrlDown());
                        }
                    }
                    else if (opGiz == Giz.MovePlane)
                    {
                        src.MoveByCells(px - grabX, pz - grabZ, CtrlDown());
                    }
                    else if (opSel)
                    {
                        // 端点也钉在体素上，并且统一换算到"起框那一层"，斜着的层才不会画歪
                        ScreenToBuf(args.X, args.Y, out float mbx2, out float mby2);
                        CursorLocal(args.X, args.Y, mbx2, mby2, px, pz, src.SelSpace,
                            out float lxd, out float lzd);
                        src.DragSel(GuiElementRefineCanvas.SnapVox(lxd), GuiElementRefineCanvas.SnapVox(lzd));
                    }
                }
                else if (Mode == RefineMode.Erase)
                {
                    if (CursorCell(args.X, args.Y, out int gx, out int gz))
                    {
                        if (PaintLine(gx, gz, eraseOn)) strokeChanged = true;
                        paintLastX = gx;
                        paintLastZ = gz;
                        paintLastOk = true;
                    }
                }
                else if (Mode == RefineMode.Edge)
                {
                    if (CursorCellEdge(args.X, args.Y, out int gx, out int gz))
                    {
                        if (PaintLine(gx, gz, edgePaintOn)) strokeChanged = true;
                        paintLastX = gx;
                        paintLastZ = gz;
                        paintLastOk = true;
                    }
                }

                UpdateHover(args.X, args.Y);
                args.Handled = true;
                return;
            }

            UpdateHover(args.X, args.Y);

            // 划线/刃线/刀尖线：第一个点落下后，跟着鼠标实时更新终点（空气里也照样算得到）
            if ((Mode == RefineMode.Cut || Mode == RefineMode.Edge || Mode == RefineMode.Tip)
                && src != null && src.PointCount == 1)
            {
                cutHoverOk = CursorRaw(args.X, args.Y, out cutHoverX, out cutHoverZ);
                if (cutHoverOk && Mode == RefineMode.Edge)
                {
                    int[] qx = src.PointXs(), qz = src.PointZs();
                    if (qx.Length > 0 && qz.Length > 0)
                    {
                        int ddx = (int)Math.Round(cutHoverX) - qx[0];
                        int ddz = (int)Math.Round(cutHoverZ) - qz[0];
                        if (Math.Abs(ddx) >= Math.Abs(ddz)) cutHoverZ = qz[0];
                        else cutHoverX = qx[0];
                    }
                }
                dirty = true;
            }
            else if (cutHoverOk)
            {
                cutHoverOk = false;
            }

            // 划线裁切：两点定完以后，鼠标停在哪一侧就把哪一侧先抹成红格，
            // 第三下左键只是"确认"，看到的就是会掉的那一块
            if (Mode == RefineMode.Cut && !orbiting && !panning && !opDragging
                && src.PointCount >= 2 && IsPositionInside(args.X, args.Y))
            {
                if (CursorRaw(args.X, args.Y, out float rxs, out float rzs))
                {
                    if (CursorCutSide(rxs, rzs, out int cutSide) && cutSide != src.Side)
                    {
                        src.Side = cutSide;
                        src.RebuildPreviewPublic();
                    }
                }
            }

            // 悬停在把手上要变色（只在选中分区、没在拖的时候算）
            if (Mode == RefineMode.Section && !opDragging && !orbiting && !panning
                && src.SelectedSection != null && IsPositionInside(args.X, args.Y))
            {
                ScreenToBuf(args.X, args.Y, out float hbx, out float hby);
                Giz hg = HitGizmo(src.SelectedSection, hbx, hby);
                if (hg != hoverGiz)
                {
                    hoverGiz = hg;
                    dirty = true;            // 变色要重画一次
                }
            }
            else if (hoverGiz != Giz.None)
            {
                hoverGiz = Giz.None;
                dirty = true;
            }
        }

        /// <summary>按住 Ctrl（吸附用）。</summary>
        private bool CtrlDown()
        {
            bool[] k = api.Input.KeyboardKeyState;
            if (k == null) return false;
            int a = (int)GlKeys.ControlLeft, b = (int)GlKeys.ControlRight;
            return (a >= 0 && a < k.Length && k[a]) || (b >= 0 && b < k.Length && k[b]);
        }

        /// <summary>
        /// 射线与一条过 p、方向 dir 的直线的最近点在直线上离 p 的距离。
        /// 和 VSDirector 里沿轴拖动用的是同一套解（只在轴向偏移上取值，所以视角斜也不会飘）。
        /// </summary>
        private static bool RayAxisT(float ox, float oy, float oz, float dx, float dy, float dz,
            float px, float py, float pz, float ax, float ay, float az, out float t)
        {
            t = 0f;
            float wx = ox - px, wy = oy - py, wz = oz - pz;   // p → ray 起点
            float b1 = dx * ax + dy * ay + dz * az;
            float denom = 1f - b1 * b1;                       // 两条都是单位方向
            if (denom < 1e-4f) return false;                  // 视线几乎和轴平行

            float d1 = dx * wx + dy * wy + dz * wz;
            float e1 = ax * wx + ay * wy + az * wz;
            t = (e1 - b1 * d1) / denom;
            return true;
        }

        public override void OnMouseUp(ICoreClientAPI api, MouseEvent args)
        {
            if (panning)
            {
                panning = false;
                args.Handled = true;
                base.OnMouseUp(api, args);
                return;
            }

            if (orbiting)
            {
                orbiting = false;
                // 右键单击（没拖动）= 复位视角
                if (!orbitMoved && args.Button == EnumMouseButton.Right)
                {
                    yaw = -36f;
                    pitch = 38f;
                    zoom = 1f;
                    panX = 0f;
                    panY = 0f;
                    dirty = true;
                }
                args.Handled = true;
                base.OnMouseUp(api, args);
                return;
            }

            if (opDragging && src != null)
            {
                opDragging = false;
                if (Mode == RefineMode.Section)
                {
                    if (opGiz == Giz.Rotate) src.EndRotate();
                    else if (opGiz == Giz.Body || opGiz == Giz.MoveX || opGiz == Giz.MoveZ
                             || opGiz == Giz.MovePlane) src.EndMove();
                    else if (opSel)
                    {
                        // 没拖动的空点 = 取消选中；拖出来的框才拿来建新分区
                        if (opMoved) src.EndSel();
                        else
                        {
                            src.EndSel();
                            if (!pressOnSection) src.Select(null);   // 按在料上就别把刚选中的块丢了
                        }
                    }
                }
                opGiz = Giz.None;
                opSel = false;
                opMoved = false;
                paintLastOk = false;
                src.EndStrokeUndo(strokeChanged);   // 松手才记一步；没涂到东西就不记
                strokeChanged = false;
                args.Handled = true;
            }

            UpdateHover(args.X, args.Y);
            base.OnMouseUp(api, args);
        }

        public override void OnMouseWheel(ICoreClientAPI api, MouseWheelEventArgs args)
        {
            // 合成器会把滚轮事件发给所有交互元素（不论鼠标在哪），必须自己判定位置
            if (!IsPositionInside(api.Input.MouseX, api.Input.MouseY)) return;

            float d = args.DeltaY;
            if (d == 0f) return;

            zoom *= d > 0f ? 1.1f : 0.9f;
            if (zoom < 0.55f) zoom = 0.55f;
            if (zoom > 2.8f) zoom = 2.8f;

            dirty = true;
            args.SetHandled();
        }

        public override void Dispose()
        {
            try
            {
                if (tex != null)
                {
                    tex.Dispose();
                    tex = null;
                }
            }
            catch (Exception e) { Diag.Log("refine-preview-dispose", "预览截图纹理释放失败（不影响关闭）：" + e.Message); }

            base.Dispose();
        }
    }

    /// <summary>
    /// 页签选中反馈层。加在最后、画在最上面：
    /// 选中的那个按钮整块压暗（就像被按下去），锁定的页签画一道灰斜杠。
    /// 位置直接取按钮自己的 Bounds，所以图形一定和按钮对齐，不会像以前那样错位。
    /// </summary>
    public class GuiElementRefineOverlay : GuiElement
    {
        public int Selected = -1;
        public readonly bool[] Disabled;

        /// <summary>由对话框在合成之后塞进来（那时才拿得到按钮对象）。</summary>
        public GuiElementTextButton[] Tabs = new GuiElementTextButton[0];

        /// <summary>只负责画：永远不参与鼠标命中，绝不抢按钮的点击。</summary>
        public override bool IsPositionInside(int posX, int posY) => false;

        public GuiElementRefineOverlay(ICoreClientAPI capi, ElementBounds bounds, int count)
            : base(capi, bounds)
        {
            Disabled = new bool[count];
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            GuiElementTextButton[] tabs = Tabs;
            if (tabs == null) return;

            for (int i = 0; i < tabs.Length; i++)
            {
                GuiElementTextButton b = tabs[i];
                if (b == null) continue;

                float x = (float)b.Bounds.renderX;
                float y = (float)b.Bounds.renderY;
                float w = (float)b.Bounds.OuterWidth;
                float h = (float)b.Bounds.OuterHeight;
                if (w < 4f || h < 4f) continue;

                if (i == Selected)
                {
                    // 发暗 + 一圈微亮边：看起来就是被按下去的状态
                    api.Render.RenderRectangle(x, y, 66f, w, h, unchecked((int)0x8C000000));
                    api.Render.RenderRectangle(x, y, 66.5f, w, 2f, unchecked((int)0x30FFFFFF));
                }
                else if (i < Disabled.Length && Disabled[i])
                {
                    DrawDiag(x, y, w, h);
                }
            }
        }

        private void DrawDiag(float x, float y, float w, float h)
        {
            float steps = Math.Max(w, h);
            int n = (int)(steps / 6f) + 1;
            for (int s = 0; s < n; s++)
            {
                float t = (float)s / Math.Max(1, n - 1);
                api.Render.RenderRectangle(x + w * t - 3f, y + h * t - 3f, 66f, 6f, 6f,
                    unchecked((int)0x66C0504A));
            }
        }
    }
}
