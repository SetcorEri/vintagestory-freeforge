using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace Freeforge
{
    /// <summary>
    /// 精修面板：俯视图放大到 1/64 子格。
    ///   左键依次点出刃口：两点直线，三点过三点的圆弧，四点以上平滑曲线；
    ///   面板实时把"会被磨掉"的格子刷成红色，右键提交。
    ///
    /// 判定规则（服务端算同一套 WeaponRefine.ComputeCut）：
    ///   线就是最终的刃口边缘；线所在的那一侧整片磨掉（可在面板上选磨下方还是上方），
    ///   磨除范围左右止于首末点，不会越过玩家点的端点。
    /// </summary>
    public class GuiDialogRefine : GuiDialog
    {
        public override string ToggleKeyCombinationCode => null;

        private readonly ItemStack stack;
        private readonly int gridW, gridH;
        private readonly bool[] solid;
        private readonly long hash;
        private GuiElementRefineCanvas canvas;
        private GuiComposer compo;
        private GuiElementDynamicText statText;

        public GuiDialogRefine(ICoreClientAPI capi, ItemStack stack) : base(capi)
        {
            this.stack = stack;
            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            int flip = stack.Attributes != null ? stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0) : 0;
            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels, flip, WeaponMeshBuilder.SizeFor(stack));

            gridW = p.Len * WeaponGeometry.SubDiv;
            gridH = p.Wid * WeaponGeometry.SubDiv;
            solid = new bool[gridW * gridH];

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

            bool[] raw = new bool[solid.Length];
            Array.Copy(solid, raw, solid.Length);

            // 之前的每一刀都是矢量刀口（体素没被擦除），这里要按刀口削一遍，
            // 否则再次打开面板看到的还是一整块新料。
            System.Collections.Generic.List<WeaponRefine.CutRec> cuts = WeaponRefine.LoadCuts(stack);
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
            }

            hash = WeaponMeshBuilder.Hash(voxels);

            // 画布按料的长宽比自适应：长条胚料也能看清单格，不会被压成一条缝
            int canvasW = Math.Min(1000, Math.Max(320, gridW * 10));
            int canvasH = Math.Min(640, Math.Max(200, gridH * 10));

            ElementBounds bg = ElementStdBounds.DialogBackground()
                .WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);
            ElementBounds drawBounds = ElementBounds.Fixed(0, 30, canvasW, canvasH);
            CairoFont smallFont = CairoFont.WhiteSmallText();

            statText = new GuiElementDynamicText(capi, " ", smallFont,
                ElementBounds.Fixed(0, 30 + canvasH + 4, canvasW, 24));

            int halfW = (canvasW - 10) / 2;

            compo = capi.Gui.CreateCompo("refineui",
                    ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
                .AddShadedDialogBG(bg, true, 5, 0.75f)
                .AddDialogTitleBar(Loc.L("ui-refine-title"), OnTitleBarClose)
                .BeginChildElements(bg)
                .AddInteractiveElement(canvas = new GuiElementRefineCanvas(capi, drawBounds,
                    gridW, gridH, raw, solid, cuts), "canvas")
                .AddStaticElement(statText)
                .AddSmallButton(Loc.L("ui-refine-mode-erase"), OnToggleErase,
                    ElementBounds.Fixed((canvasW - 240) / 2, 30 + canvasH + 32, 240, 26),
                    EnumButtonStyle.Normal, "modeBtn")
                .AddStaticText(Loc.L("ui-refine-hint"), smallFont,
                    ElementBounds.Fixed(0, 30 + canvasH + 64, canvasW, 40))
                .EndChildElements()
                .Compose();

            SingleComposer = compo;
            canvas.OnSubmit = Submit;
            canvas.OnPreviewChanged = UpdateStat;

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

        private void OnSideToggled(int index)
        {
            canvas.Side = index == 1 ? -1 : 1;
            canvas.RebuildPreviewPublic();
            UpdateStat();
        }

        private bool OnToggleErase()
        {
            canvas.EraseMode = !canvas.EraseMode;
            canvas.RebuildPreviewPublic();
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
                if (canvas.EraseMode)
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
                statText.SetNewText(s);
            }
            catch (Exception e)
            {
                capi.Logger.Debug("[freeforge] 状态行: " + e.Message);
            }
        }

        private void Submit()
        {
            if (canvas.EraseMode)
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
                    exs[i] = cis[i] % gridW;
                    ezs[i] = cis[i] / gridW;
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
                Side = canvas.Side
            });

            TryClose();
        }

        public override void OnKeyDown(KeyEvent args)
        {
            base.OnKeyDown(args);
            if (args.KeyCode == (int)GlKeys.Back)   // 退格键：删掉最后一个点（没有了就清空）
            {
                canvas.RemoveLastPoint();
                args.Handled = true;
            }
            else if (args.KeyCode == (int)GlKeys.Escape)
            {
                TryClose();
                args.Handled = true;
            }
        }

        private void OnTitleBarClose()
        {
            TryClose();
        }
    }

    /// <summary>
    /// 面板画布：点出的点连成直线或平滑曲线，实时把会被磨掉的一侧标红。
    /// 不用 Cairo 纹理，避免每改一笔都重建一张大图。
    /// </summary>
    public class GuiElementRefineCanvas : GuiElement
    {
        public Action OnSubmit;
        public Action OnPreviewChanged;

        private readonly int gw, gh;
        private readonly bool[] solid;      // 按已有刀口削过的料（统计用）
        private readonly bool[] raw;        // 原始轮廓（按弧线连续裁剪显示用）
        private readonly bool[] remove;     // 预览：会被磨掉的格子
        private readonly List<WeaponRefine.CutRec> cuts;   // 之前的刀口（用来按弧线裁显示）
        private readonly List<int> px = new List<int>();
        private readonly List<int> pz = new List<int>();
        private float[] curve;              // 采样后的线（子格坐标，x/z 交替）
        private int curX, curZ;

        private int side = 1;               // +1 = 屏幕下方（刃口侧），-1 = 屏幕上方（刀背侧）

        private readonly List<int> eraseCells = new List<int>();

        /// <summary>true = 单格擦除（点哪格去掉哪格），false = 划线裁剪。</summary>
        public bool EraseMode { get; set; }

        public int EraseCount => eraseCells.Count;

        public void ClearErase() { eraseCells.Clear(); BuildPreview(); }

        public int[] EraseCis() => eraseCells.ToArray();

        private const int MaxPoints = 16;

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
            int gw, int gh, bool[] raw, bool[] solid, List<WeaponRefine.CutRec> cuts) : base(capi, bounds)
        {
            this.gw = gw;
            this.gh = gh;
            this.raw = raw;
            this.solid = solid;
            this.cuts = cuts;
            remove = new bool[gw * gh];
            curX = gw / 2;
            curZ = gh / 2;
        }

        public bool HasLine => px.Count >= 2;

        public int[] PointXs() => px.ToArray();
        public int[] PointZs() => pz.ToArray();

        public void RemoveLastPoint()
        {
            if (px.Count > 0)
            {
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

            for (int i = 0; i < px.Count; i++)
                Dot(ox, oy, cw, px[i], pz[i]);

            if (curve != null)
            {
                int m = curve.Length / 2;
                for (int i = 0; i < m - 1; i++)
                    DrawSeg(curve[i * 2], curve[i * 2 + 1], curve[(i + 1) * 2], curve[(i + 1) * 2 + 1], ox, oy, cw);
            }

            double cxp = ox + curX * cw, cyp = oy + (gh - curZ - 1) * cw;
            api.Render.RenderRectangle((float)cxp, (float)cyp, 63f, (float)cw, (float)cw,
                unchecked((int)0x8052C7FF));
        }

        private void Dot(double ox, double oy, double cw, int x, int z)
        {
            double px2 = ox + x * cw, py2 = oy + (gh - z - 1) * cw;
            api.Render.RenderRectangle((float)px2, (float)py2, 62f, (float)cw, (float)cw,
                unchecked((int)0xFFFFD24A));
        }

        private void DrawSeg(float x0, float z0, float x1, float z1, double ox, double oy, double cw)
        {
            int steps = (int)Math.Ceiling(Math.Max(Math.Abs(x1 - x0), Math.Abs(z1 - z0)) * 2f) + 1;
            for (int s = 0; s < steps; s++)
            {
                float t = (float)s / Math.Max(1, steps - 1);
                float x = x0 + (x1 - x0) * t, z = z0 + (z1 - z0) * t;
                double px2 = ox + x * cw, py2 = oy + (gh - z - 1) * cw;
                api.Render.RenderRectangle((float)px2, (float)py2, 62f,
                    (float)Math.Ceiling(cw * 0.3), (float)Math.Ceiling(cw * 0.3),
                    unchecked((int)0xFFFFD24A));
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
            if (!ToCell(args.X, args.Y, out int cx, out int cz)) return;
            curX = cx;
            curZ = cz;

            // 磨哪一侧跟着鼠标走：鼠标落在线的哪边，就磨掉哪边
            if (!EraseMode && curve != null && curve.Length >= 4 && px.Count >= 2)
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
                else if (px.Count < MaxPoints)
                {
                    px.Add(cx);
                    pz.Add(cz);
                    RebuildCurve();
                }
                args.Handled = true;
            }
            else if (args.Button == EnumMouseButton.Right)
            {
                OnSubmit?.Invoke();
                args.Handled = true;
            }
        }

        /// <summary>
        /// 预览：线所在的那一侧整片磨掉（左右止于首末点），保留侧再做一次连通裁剪。
        /// 判定完全复用服务端 WeaponRefine.ComputeCut，所以红格就是提交后真正会被磨掉的格子。
        /// </summary>
        private void BuildPreview()
        {
            Array.Clear(remove, 0, remove.Length);
            RemovedCount = 0;

            if (EraseMode)
            {
                for (int i = 0; i < eraseCells.Count; i++) remove[eraseCells[i]] = true;
                RemovedCount = eraseCells.Count;
                OnPreviewChanged?.Invoke();
                return;
            }

            if (curve != null && curve.Length >= 4 && px.Count >= 2)
            {
                bool[] cut = WeaponRefine.ComputeCut(solid, gw, gh, curve,
                    px.ToArray(), pz.ToArray(), side, false);

                var kept = new bool[gw * gh];
                for (int i = 0; i < kept.Length; i++)
                    if (solid[i] && !cut[i]) kept[i] = true;

                KeepMainBody(kept, out bool[] mainBody);

                for (int i = 0; i < remove.Length; i++)
                    if (solid[i] && !mainBody[i]) remove[i] = true;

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
}
