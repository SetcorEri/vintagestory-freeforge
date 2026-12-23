using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace Freeforge
{
    /// <summary>
    /// 刀柄组装对话框：3D 预览直接把"刀身最终外观"（旋转/裁切/开刃后的真实网格）和刀柄画在一起，
    /// 玩家可自由拖动刀柄（多方向平移 + 旋转）决定怎么套在刀身上，确认后才发给服务端装柄。
    /// </summary>
    public class GuiDialogHandle : GuiDialog
    {
        public override string ToggleKeyCombinationCode => null;

        private const int TopY = 30;
        private const int TotalW = 760;
        private const int PanelH = 340;
        private const int StatY = TopY + PanelH + 8;
        private const int HintY = StatY + 24;
        private const int BtnY1 = HintY + 28;
        private const int BtnY2 = BtnY1 + 36;

        private readonly Action<HandleGeometry.HXform> onConfirm;
        private readonly int packedLen;
        private GuiElementHandlePreview preview;
        private GuiElementDynamicText statText;

        public GuiDialogHandle(ICoreClientAPI capi, ItemStack stack, Action<HandleGeometry.HXform> onConfirm) : base(capi)
        {
            this.onConfirm = onConfirm;

            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            int flip = stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0);
            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels, flip, WeaponMeshBuilder.SizeFor(stack));
            if (!p.Valid) throw new InvalidOperationException(Loc.L("err-refine-novoxels"));
            packedLen = p.Len;

            // 已经装过柄的用存下来的变换，第一次装则从默认口位开始
            HandleGeometry.HXform initial = stack.Attributes.HasAttribute(HandleGeometry.Attr)
                ? HandleGeometry.Of(stack, p)
                : HandleGeometry.DefaultOf(p);

            CairoFont smallFont = CairoFont.WhiteSmallText();
            preview = new GuiElementHandlePreview(capi, ElementBounds.Fixed(0, TopY, TotalW, PanelH), stack, p, initial);
            preview.OnChanged = RefreshStat;
            statText = new GuiElementDynamicText(capi, " ", smallFont, ElementBounds.Fixed(0, StatY, TotalW, 22));

            ElementBounds bg = ElementStdBounds.DialogBackground()
                .WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);

            SingleComposer = capi.Gui.CreateCompo("handleui", ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
                .AddShadedDialogBG(bg, true, 5, 0.75f)
                .AddDialogTitleBar(Loc.L("ui-handle-title"), OnTitleBarClose)
                .BeginChildElements(bg)
                .AddInteractiveElement(preview, "handlePreview")
                .AddInteractiveElement(statText, "handleStat")
                .AddStaticText(Loc.L("ui-handle-hint"), smallFont, ElementBounds.Fixed(0, HintY, TotalW, 22))
                // 第一排：复位 + 位置微调 + 确认/取消
                .AddSmallButton(Loc.L("ui-handle-btn-reset"), OnReset, ElementBounds.Fixed(0, BtnY1, 96, 30), EnumButtonStyle.Normal, "btnHandleReset")
                .AddSmallButton(Loc.L("ui-handle-btn-xm"), () => OnNudge(-1, 0, 0), ElementBounds.Fixed(102, BtnY1, 44, 30), EnumButtonStyle.Normal, "btnHandleXm")
                .AddSmallButton(Loc.L("ui-handle-btn-xp"), () => OnNudge(1, 0, 0), ElementBounds.Fixed(148, BtnY1, 44, 30), EnumButtonStyle.Normal, "btnHandleXp")
                .AddSmallButton(Loc.L("ui-handle-btn-ym"), () => OnNudge(0, -1, 0), ElementBounds.Fixed(200, BtnY1, 44, 30), EnumButtonStyle.Normal, "btnHandleYm")
                .AddSmallButton(Loc.L("ui-handle-btn-yp"), () => OnNudge(0, 1, 0), ElementBounds.Fixed(246, BtnY1, 44, 30), EnumButtonStyle.Normal, "btnHandleYp")
                .AddSmallButton(Loc.L("ui-handle-btn-zm"), () => OnNudge(0, 0, -1), ElementBounds.Fixed(298, BtnY1, 44, 30), EnumButtonStyle.Normal, "btnHandleZm")
                .AddSmallButton(Loc.L("ui-handle-btn-zp"), () => OnNudge(0, 0, 1), ElementBounds.Fixed(344, BtnY1, 44, 30), EnumButtonStyle.Normal, "btnHandleZp")
                .AddSmallButton(Loc.L("ui-handle-btn-ok"), OnConfirm, ElementBounds.Fixed(534, BtnY1, 120, 30), EnumButtonStyle.Normal, "btnHandleOk")
                .AddSmallButton(Loc.L("btn-cancel"), OnCancel, ElementBounds.Fixed(662, BtnY1, 98, 30), EnumButtonStyle.Normal, "btnHandleCancel")
                // 第二排：绕三个轴旋转
                .AddSmallButton(Loc.L("ui-handle-btn-rxm"), () => OnRotate(0, -1), ElementBounds.Fixed(0, BtnY2, 78, 28), EnumButtonStyle.Normal, "btnHandleRxm")
                .AddSmallButton(Loc.L("ui-handle-btn-rxp"), () => OnRotate(0, 1), ElementBounds.Fixed(82, BtnY2, 78, 28), EnumButtonStyle.Normal, "btnHandleRxp")
                .AddSmallButton(Loc.L("ui-handle-btn-rym"), () => OnRotate(1, -1), ElementBounds.Fixed(166, BtnY2, 78, 28), EnumButtonStyle.Normal, "btnHandleRym")
                .AddSmallButton(Loc.L("ui-handle-btn-ryp"), () => OnRotate(1, 1), ElementBounds.Fixed(248, BtnY2, 78, 28), EnumButtonStyle.Normal, "btnHandleRyp")
                .AddSmallButton(Loc.L("ui-handle-btn-rzm"), () => OnRotate(2, -1), ElementBounds.Fixed(332, BtnY2, 78, 28), EnumButtonStyle.Normal, "btnHandleRzm")
                .AddSmallButton(Loc.L("ui-handle-btn-rzp"), () => OnRotate(2, 1), ElementBounds.Fixed(414, BtnY2, 78, 28), EnumButtonStyle.Normal, "btnHandleRzp")
                .EndChildElements()
                .Compose();

            RefreshStat();
        }

        private void RefreshStat()
        {
            try
            {
                if (statText == null || preview == null) return;
                HandleGeometry.HXform t = preview.Xf;
                float pct = packedLen > 0 ? t.X / packedLen * 100f : 0f;
                statText.SetNewText(Loc.L("ui-handle-stat", t.X, pct, t.Y, t.Z, t.RX, t.RY, t.RZ));
            }
            catch (Exception e)
            {
                capi.Logger.Debug("[freeforge] 装柄状态行: " + e.Message);
            }
        }

        private bool OnReset()
        {
            preview?.ResetAll();
            return true;
        }

        private bool OnNudge(int ix, int iy, int iz)
        {
            preview?.Nudge(ix * HandleGeometry.ShiftStep, iy * HandleGeometry.ShiftStep, iz * HandleGeometry.ShiftStep);
            return true;
        }

        private bool OnRotate(int axis, int dir)
        {
            preview?.RotateAxis(axis, dir * HandleGeometry.AngleStep);
            return true;
        }

        private bool OnConfirm()
        {
            HandleGeometry.HXform t = preview != null ? preview.Xf : default;
            onConfirm?.Invoke(t);
            TryClose();
            return true;
        }

        private bool OnCancel()
        {
            TryClose();
            return true;
        }

        private void OnTitleBarClose()
        {
            TryClose();
        }
    }

    /// <summary>
    /// 装柄 3D 预览控件：刀身直接用游戏里的最终网格（平滑/方块、精修裁切、分区旋转、开刃斜面、敲薄）
    /// 软件光栅化到贴图，再叠上可自由变换的刀柄：
    ///   左键拖动刀柄 = 在视角平面里自由移动（长度/上下/前后一起跟手）；
    ///   Ctrl+左键拖动刀柄 = 旋转（左右偏摆/上下俯仰；再按住 Shift 为绕长度轴滚转）；
    ///   点击刀身 = 把刀柄口移到该处；右键拖动 = 转视角，右键单击 = 复位视角；滚轮 = 缩放。
    /// </summary>
    public class GuiElementHandlePreview : GuiElement
    {
        /// <summary>变换变了通知对话框刷新状态行。</summary>
        public Action OnChanged;

        private const int SS = 2;
        private const int BW = 1280;
        private const int BH = 572;
        private const int OutW = BW / SS;
        private const int OutH = BH / SS;

        private const float DefaultYaw = -34f;
        private const float DefaultPitch = 30f;

        private const int BladeRgb = 0xC9C2AE;
        private const int EdgeRgb = 0xE4DFC8;
        private const int MouthRgb = unchecked((int)0xFFE8A63C);

        private readonly int len, wid, thk;
        private readonly float yc, zc;      // 刀身厚度 / 宽度中点（预览坐标：体素）

        private readonly int[] pix = new int[OutW * OutH];
        private readonly int[] big = new int[BW * BH];
        private readonly float[] zbuf = new float[BW * BH];
        private readonly float[] vx2 = new float[8];
        private readonly float[] vy2 = new float[8];
        private readonly float[] vz2 = new float[8];
        private readonly float[] boxX = new float[8];
        private readonly float[] boxY = new float[8];
        private readonly float[] boxZ = new float[8];
        private readonly List<Face> bladeFaces = new List<Face>();
        private readonly List<Face> faces = new List<Face>();

        private LoadedTexture tex;
        private bool dirty = true;

        private HandleGeometry.HXform xf;
        public HandleGeometry.HXform Xf => xf;

        // 相机
        private float yaw = DefaultYaw, pitch = DefaultPitch, zoom = 1f;
        private float cosY, sinY, cosP, sinP, pscale, mcx, mcy, mcz;

        // 交互
        private int lastX, lastY, downX, downY;
        private bool orbiting, orbitMoved;
        private bool leftDown, leftOnHandle, leftMoved;
        private int dragMode;           // 0 = 平移，1 = 旋转
        private bool dragRoll;          // 旋转时按住 Shift = 绕长度轴滚转
        private HandleGeometry.HXform grabXf;
        private float grabPX, grabPY, grabPZ, grabNx, grabNy, grabNz;

        private struct Face
        {
            public float X0, Y0, Z0, X1, Y1, Z1, X2, Y2, Z2, X3, Y3, Z3;
            public float Nx, Ny, Nz;
            public int Rgb;
        }

        private static readonly int[][] FaceVerts =
        {
            new[] { 1, 3, 7, 5 },   // +X
            new[] { 0, 4, 6, 2 },   // -X
            new[] { 2, 6, 7, 3 },   // +Y
            new[] { 0, 1, 5, 4 },   // -Y
            new[] { 4, 5, 7, 6 },   // +Z
            new[] { 0, 2, 3, 1 },   // -Z
        };

        private static readonly float[][] FaceNormals =
        {
            new[] { 1f, 0f, 0f },
            new[] { -1f, 0f, 0f },
            new[] { 0f, 1f, 0f },
            new[] { 0f, -1f, 0f },
            new[] { 0f, 0f, 1f },
            new[] { 0f, 0f, -1f },
        };

        public GuiElementHandlePreview(ICoreClientAPI capi, ElementBounds bounds,
            ItemStack stack, WeaponGeometry.Packed p, HandleGeometry.HXform initial) : base(capi, bounds)
        {
            len = p.Len;
            wid = p.Wid;
            thk = p.Thk;
            yc = thk * 0.5f;
            zc = wid * 0.5f;
            xf = HandleGeometry.Clamp(p, initial);

            BuildBladeFaces(capi, stack, p);
        }

        // ---------------- 刀身几何：直接取游戏里那把武器最终的网格 ----------------

        private void BuildBladeFaces(ICoreClientAPI capi, ItemStack stack, WeaponGeometry.Packed p)
        {
            MeshData mesh = null;
            try { mesh = WeaponMeshBuilder.BuildBladePreview(capi, stack, WeaponMeshBuilder.VoxelsOf(stack)); }
            catch (Exception e) { api.Logger.Warning("[freeforge] 装柄预览刀身网格失败: " + e.Message); }

            TextureAtlasPosition baseTex = null, edgeTex = null;
            try
            {
                baseTex = WeaponGeometry.AtlasPosition(capi, stack);
                if (baseTex != null) edgeTex = WeaponGeometry.EdgeAtlasPosition(capi, stack, baseTex);
            }
            catch { }

            if (mesh != null && mesh.xyz != null && mesh.VerticesCount >= 4)
            {
                int quadCount = mesh.XyzFacesCount > 0 ? mesh.XyzFacesCount : mesh.VerticesCount / 4;
                if (quadCount * 4 > mesh.VerticesCount) quadCount = mesh.VerticesCount / 4;

                bool edgeDiffers = edgeTex != null && baseTex != null
                    && (Math.Abs(edgeTex.x1 - baseTex.x1) > 1e-5f || Math.Abs(edgeTex.y1 - baseTex.y1) > 1e-5f
                        || Math.Abs(edgeTex.x2 - baseTex.x2) > 1e-5f || Math.Abs(edgeTex.y2 - baseTex.y2) > 1e-5f);

                for (int qi = 0; qi < quadCount; qi++)
                {
                    int v0 = qi * 4;
                    // 原始网格 → 预览坐标（体素）：x 从 0 起、y 从 0.625 起、z 从 0 起
                    float px0 = mesh.xyz[v0 * 3] * 16f, py0 = mesh.xyz[v0 * 3 + 1] * 16f - 10f, pz0 = mesh.xyz[v0 * 3 + 2] * 16f;
                    float px1 = mesh.xyz[(v0 + 1) * 3] * 16f, py1 = mesh.xyz[(v0 + 1) * 3 + 1] * 16f - 10f, pz1 = mesh.xyz[(v0 + 1) * 3 + 2] * 16f;
                    float px2 = mesh.xyz[(v0 + 2) * 3] * 16f, py2 = mesh.xyz[(v0 + 2) * 3 + 1] * 16f - 10f, pz2 = mesh.xyz[(v0 + 2) * 3 + 2] * 16f;
                    float px3 = mesh.xyz[(v0 + 3) * 3] * 16f, py3 = mesh.xyz[(v0 + 3) * 3 + 1] * 16f - 10f, pz3 = mesh.xyz[(v0 + 3) * 3 + 2] * 16f;

                    float ux = px1 - px0, uy = py1 - py0, uz = pz1 - pz0;
                    float wx = px2 - px0, wy = py2 - py0, wz = pz2 - pz0;
                    float nx = uy * wz - uz * wy;
                    float ny = uz * wx - ux * wz;
                    float nz = ux * wy - uy * wx;
                    float nl = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    if (nl < 1e-8f) continue;
                    nx /= nl; ny /= nl; nz /= nl;

                    bool isEdge = false;
                    if (edgeDiffers && mesh.Uv != null)
                    {
                        float u = 0f, v = 0f;
                        for (int n = 0; n < 4; n++) { u += mesh.Uv[(v0 + n) * 2]; v += mesh.Uv[(v0 + n) * 2 + 1]; }
                        u *= 0.25f; v *= 0.25f;
                        const float eps = 1.5e-4f;
                        isEdge = u >= edgeTex.x1 - eps && u <= edgeTex.x2 + eps && v >= edgeTex.y1 - eps && v <= edgeTex.y2 + eps;
                    }

                    int rgb = isEdge ? EdgeRgb : BladeRgb;
                    // 一个四边形拆成两个独立三角面（第四点重复第三点，光栅化时退化三角自动跳过）
                    bladeFaces.Add(new Face
                    {
                        X0 = px0, Y0 = py0, Z0 = pz0, X1 = px1, Y1 = py1, Z1 = pz1,
                        X2 = px2, Y2 = py2, Z2 = pz2, X3 = px2, Y3 = py2, Z3 = pz2,
                        Nx = nx, Ny = ny, Nz = nz, Rgb = rgb
                    });
                    bladeFaces.Add(new Face
                    {
                        X0 = px0, Y0 = py0, Z0 = pz0, X1 = px2, Y1 = py2, Z1 = pz2,
                        X2 = px3, Y2 = py3, Z2 = pz3, X3 = px3, Y3 = py3, Z3 = pz3,
                        Nx = nx, Ny = ny, Nz = nz, Rgb = rgb
                    });
                }
            }

            if (bladeFaces.Count == 0) BuildFallbackBlade(stack, p);
        }

        /// <summary>网格拿不到时的兜底：按体素列 + 精修掩码画成平盒子。</summary>
        private void BuildFallbackBlade(ItemStack stack, WeaponGeometry.Packed p)
        {
            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            WeaponGeometry.Mask2D refined = null;
            try { refined = WeaponRefine.LoadMask(stack, voxels, p); }
            catch { refined = null; }

            float halfT = thk * 0.5f;
            int sub = WeaponGeometry.SubDiv;
            for (int vx = 0; vx < len; vx++)
            {
                int vz = 0;
                while (vz < wid)
                {
                    bool any = false;
                    for (int vy = 0; vy < p.DimY && !any; vy++) if (p.Voxels[vx, vy, vz] != 0) any = true;
                    if (any && refined != null) any = refined.Get(vx * sub + sub / 2, vz * sub + sub / 2);
                    if (!any) { vz++; continue; }
                    int z0 = vz;
                    while (vz < wid)
                    {
                        bool any2 = false;
                        for (int vy = 0; vy < p.DimY && !any2; vy++) if (p.Voxels[vx, vy, vz] != 0) any2 = true;
                        if (any2 && refined != null) any2 = refined.Get(vx * sub + sub / 2, vz * sub + sub / 2);
                        if (!any2) break;
                        vz++;
                    }
                    AddAxisBox(vx, vx + 1, yc - halfT, yc + halfT, z0, vz, BladeRgb);
                }
            }
        }

        private void AddAxisBox(float x0, float x1, float y0, float y1, float z0, float z1, int rgb)
        {
            float[] cx = { x0, x1 };
            float[] cy = { y0, y1 };
            float[] cz = { z0, z1 };
            for (int ci = 0; ci < 8; ci++)
            {
                boxX[ci] = cx[ci & 1];
                boxY[ci] = cy[(ci >> 1) & 1];
                boxZ[ci] = cz[(ci >> 2) & 1];
            }
            for (int f = 0; f < 6; f++)
            {
                int[] fv = FaceVerts[f];
                bladeFaces.Add(new Face
                {
                    X0 = boxX[fv[0]], Y0 = boxY[fv[0]], Z0 = boxZ[fv[0]],
                    X1 = boxX[fv[1]], Y1 = boxY[fv[1]], Z1 = boxZ[fv[1]],
                    X2 = boxX[fv[2]], Y2 = boxY[fv[2]], Z2 = boxZ[fv[2]],
                    X3 = boxX[fv[3]], Y3 = boxY[fv[3]], Z3 = boxZ[fv[3]],
                    Nx = FaceNormals[f][0], Ny = FaceNormals[f][1], Nz = FaceNormals[f][2],
                    Rgb = rgb
                });
            }
        }

        // ---------------- 变换 ----------------

        public void SetXform(HandleGeometry.HXform t)
        {
            t = HandleGeometry.Clamp(len, t);
            if (Math.Abs(t.X - xf.X) < 1e-4f && Math.Abs(t.Y - xf.Y) < 1e-4f && Math.Abs(t.Z - xf.Z) < 1e-4f
                && Math.Abs(t.RX - xf.RX) < 1e-4f && Math.Abs(t.RY - xf.RY) < 1e-4f && Math.Abs(t.RZ - xf.RZ) < 1e-4f)
                return;
            xf = t;
            dirty = true;
            OnChanged?.Invoke();
        }

        public void Nudge(float dx, float dy, float dz)
        {
            HandleGeometry.HXform t = xf;
            t.X += dx; t.Y += dy; t.Z += dz;
            SetXform(t);
        }

        public void RotateAxis(int axis, float deg)
        {
            HandleGeometry.HXform t = xf;
            if (axis == 0) t.RX += deg;
            else if (axis == 1) t.RY += deg;
            else t.RZ += deg;
            SetXform(t);
        }

        public void ResetAll() => SetXform(default);

        // ---------------- 绘制 ----------------

        public override void RenderInteractiveElements(float deltaTime)
        {
            float x = (float)Bounds.renderX, y = (float)Bounds.renderY;
            float w = (float)Bounds.OuterWidth, h = (float)Bounds.OuterHeight;

            api.Render.RenderRectangle(x, y, 51f, w, h, unchecked((int)0xFF15181C));

            if (dirty)
            {
                dirty = false;
                try { Rebuild(); }
                catch (Exception e) { api.Logger.Warning("[freeforge] 装柄预览重建失败: " + e.Message); }
            }

            if (tex != null && tex.TextureId > 0)
                api.Render.Render2DTexture(tex.TextureId, x + 3f, y + 3f, w - 6f, h - 6f, 51.5f,
                    new Vec4f(1f, 1f, 1f, 1f));
        }

        private void Rebuild()
        {
            float rad = yaw * (float)Math.PI / 180f;
            cosY = (float)Math.Cos(rad);
            sinY = (float)Math.Sin(rad);
            rad = pitch * (float)Math.PI / 180f;
            cosP = (float)Math.Cos(rad);
            sinP = (float)Math.Sin(rad);

            // 相机固定看向整段可用范围 [-4, len]，拖刀柄时画面不跟着晃；四周多留余量给偏移/旋转
            mcx = (len - HandleGeometry.Length) * 0.5f;
            mcy = yc;
            mcz = zc;

            float hx = (len + HandleGeometry.Length) * 0.5f + 3f;
            float hy = Math.Max(yc, 0.8f) + 3.5f;
            float hz = Math.Max(zc, 0.5f) + 3.5f;
            float extX = Math.Abs(cosY) * hx + Math.Abs(sinY) * hz;
            float extZ = Math.Abs(sinY) * hx + Math.Abs(cosY) * hz;
            float extY = Math.Abs(cosP) * hy + Math.Abs(sinP) * extZ;
            if (extX < 1f) extX = 1f;
            if (extY < 1f) extY = 1f;
            pscale = Math.Min((BW - 72f) * 0.5f / extX, (BH - 72f) * 0.5f / extY) * zoom;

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

            faces.Clear();
            for (int i = 0; i < bladeFaces.Count; i++) faces.Add(bladeFaces[i]);
            BuildHandleFaces();
            Rasterize();
            DrawMouthMarker();

            // 降采样（2×2 平均）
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

        private void BuildHandleFaces()
        {
            HandleGeometry.HBox[] boxes = HandleGeometry.Boxes;
            for (int bi = 0; bi < boxes.Length; bi++)
            {
                HandleGeometry.HBox b = boxes[bi];
                for (int ci = 0; ci < 8; ci++)
                    HandleGeometry.BoxCorner(b, xf, yc, zc, ci, out boxX[ci], out boxY[ci], out boxZ[ci]);

                int rgb = b.Wrap ? HandleGeometry.WrapRgb : HandleGeometry.BodyRgb;
                for (int f = 0; f < 6; f++)
                {
                    HandleGeometry.BoxNormal(b, xf, FaceNormals[f][0], FaceNormals[f][1], FaceNormals[f][2],
                        out float nx, out float ny, out float nz);
                    int[] fv = FaceVerts[f];
                    faces.Add(new Face
                    {
                        X0 = boxX[fv[0]], Y0 = boxY[fv[0]], Z0 = boxZ[fv[0]],
                        X1 = boxX[fv[1]], Y1 = boxY[fv[1]], Z1 = boxZ[fv[1]],
                        X2 = boxX[fv[2]], Y2 = boxY[fv[2]], Z2 = boxZ[fv[2]],
                        X3 = boxX[fv[3]], Y3 = boxY[fv[3]], Z3 = boxZ[fv[3]],
                        Nx = nx, Ny = ny, Nz = nz,
                        Rgb = rgb
                    });
                }
            }
        }

        private void Rasterize()
        {
            // 和精修预览同一套相机相对光源，转到哪一面都有明暗层次
            const float lx = -0.42f, ly = 0.76f, lz = -0.5f;
            float ll = (float)Math.Sqrt(lx * lx + ly * ly + lz * lz);
            float Lx = lx / ll, Ly = ly / ll, Lz = lz / ll;

            for (int fi = 0; fi < faces.Count; fi++)
            {
                Face q = faces[fi];
                float nx = q.Nx * cosY - q.Nz * sinY;
                float nz0 = q.Nx * sinY + q.Nz * cosY;
                float ny = q.Ny * cosP + nz0 * sinP;
                float nz = (0f - q.Ny) * sinP + nz0 * cosP;
                // 双面：法线翻到朝向观察者的一侧（刀身网格顶点绕序不统一也不会出现背面全黑/消失）
                if (nz > 0f) { nx = -nx; ny = -ny; nz = -nz; }

                float lam = nx * Lx + ny * Ly + nz * Lz;
                if (lam < 0f) lam = 0f;
                float k = 0.5f + 0.5f * lam;
                if (q.Ny > 0.5f) k = Math.Min(1.12f, k + 0.06f);
                int color = Shade(q.Rgb, k);

                Project(q.X0, q.Y0, q.Z0, out vx2[0], out vy2[0], out vz2[0]);
                Project(q.X1, q.Y1, q.Z1, out vx2[1], out vy2[1], out vz2[1]);
                Project(q.X2, q.Y2, q.Z2, out vx2[2], out vy2[2], out vz2[2]);
                Project(q.X3, q.Y3, q.Z3, out vx2[3], out vy2[3], out vz2[3]);
                Tri(0, 1, 2, color);
                Tri(0, 2, 3, color);
            }
        }

        /// <summary>刀柄口所在位置画一圈金色框，看得清刀柄口到底套在哪。</summary>
        private void DrawMouthMarker()
        {
            float hy = HandleGeometry.MouthHalfY;
            float hz = HandleGeometry.MouthHalfZ;
            float cz = HandleGeometry.MouthCenterZ;
            HandleGeometry.TransformPoint(xf, yc, zc, 0f, hy, cz + hz, out float ax, out float ay, out float az);
            HandleGeometry.TransformPoint(xf, yc, zc, 0f, hy, cz - hz, out float bx, out float by, out float bz);
            HandleGeometry.TransformPoint(xf, yc, zc, 0f, -hy, cz - hz, out float cx, out float cy, out float cz2);
            HandleGeometry.TransformPoint(xf, yc, zc, 0f, -hy, cz + hz, out float dx, out float dy, out float dz);
            DrawLine3D(ax, ay, az, bx, by, bz, MouthRgb);
            DrawLine3D(bx, by, bz, cx, cy, cz2, MouthRgb);
            DrawLine3D(cx, cy, cz2, dx, dy, dz, MouthRgb);
            DrawLine3D(dx, dy, dz, ax, ay, az, MouthRgb);
        }

        private void DrawLine3D(float ax, float ay, float az, float bx, float by, float bz, int color)
        {
            Project(ax, ay, az, out float sxa, out float sya, out float da);
            Project(bx, by, bz, out float sxb, out float syb, out float db);
            float ddx = sxb - sxa, ddy = syb - sya;
            float dist = (float)Math.Sqrt(ddx * ddx + ddy * ddy);
            int steps = (int)Math.Ceiling(dist);
            if (steps < 1) steps = 1;
            if (steps > 512) steps = 512;
            for (int s = 0; s <= steps; s++)
            {
                float t = (float)s / steps;
                PlotDepth(sxa + ddx * t, sya + ddy * t, da + (db - da) * t, color, 0.9f);
            }
        }

        private void Project(float x, float y, float z, out float sx, out float sy, out float d)
        {
            float dx = x - mcx, dy = y - mcy, dz = z - mcz;
            float rrx = dx * cosY - dz * sinY;
            float rrz = dx * sinY + dz * cosY;
            float rry = dy * cosP + rrz * sinP;
            float ddz = -dy * sinP + rrz * cosP;
            sx = BW * 0.5f + rrx * pscale;
            sy = BH * 0.5f - rry * pscale;
            d = ddz;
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
                    big[i] = BlendTo(big[i], color, a);
                    zbuf[i] = d;
                }
            }
        }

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

        // ---------------- 交互 ----------------

        private bool CtrlHeld()
        {
            bool[] k = api.Input.KeyboardKeyState;
            return k[(int)GlKeys.ControlLeft] || k[(int)GlKeys.ControlRight];
        }

        private bool ShiftHeld()
        {
            bool[] k = api.Input.KeyboardKeyState;
            return k[(int)GlKeys.ShiftLeft] || k[(int)GlKeys.ShiftRight];
        }

        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
        {
            if (!IsPositionInside(args.X, args.Y)) return;

            if (args.Button == EnumMouseButton.Right)
            {
                orbiting = true;
                orbitMoved = false;
                leftDown = false;
                lastX = args.X;
                lastY = args.Y;
                args.Handled = true;
                return;
            }

            if (args.Button != EnumMouseButton.Left) return;

            leftDown = true;
            leftMoved = false;
            leftOnHandle = false;
            downX = args.X;
            downY = args.Y;
            lastX = args.X;
            lastY = args.Y;
            args.Handled = true;

            ScreenToBuf(args.X, args.Y, out float bx, out float by);
            if (HitHandleRect(bx, by))
            {
                leftOnHandle = true;
                grabXf = xf;
                bool ctrl = CtrlHeld();
                dragMode = ctrl ? 1 : 0;
                dragRoll = ctrl && ShiftHeld();

                if (dragMode == 0)
                {
                    ScreenRay(args.X, args.Y, out float ox, out float oy, out float oz,
                        out float dx, out float dy, out float dz);
                    // 过刀柄口枢轴、朝向相机的平面：自由拖动的起始命中点
                    float pivX = xf.X, pivY = yc + xf.Y, pivZ = zc + xf.Z;
                    float s = (pivX - ox) * dx + (pivY - oy) * dy + (pivZ - oz) * dz;
                    grabPX = ox + dx * s;
                    grabPY = oy + dy * s;
                    grabPZ = oz + dz * s;
                    grabNx = dx;
                    grabNy = dy;
                    grabNz = dz;
                }
                return;
            }

            // 点刀身：把刀柄口搬到点击位置（吸附 1/4 体素）
            PickXFromCursor(args.X, args.Y, true);
        }

        public override void OnMouseMove(ICoreClientAPI api, MouseEvent args)
        {
            if (orbiting)
            {
                int dx = args.X - lastX, dy = args.Y - lastY;
                lastX = args.X;
                lastY = args.Y;
                if (dx != 0 || dy != 0) orbitMoved = true;
                if (dx == 0 && dy == 0) return;

                yaw += dx * 0.55f;
                pitch += dy * 0.45f;
                if (pitch > 78f) pitch = 78f;
                if (pitch < -55f) pitch = -55f;
                if (yaw > 360f) yaw -= 360f;
                if (yaw < -360f) yaw += 360f;

                dirty = true;
                args.Handled = true;
                return;
            }

            if (leftDown)
            {
                if (Dist(args.X, args.Y, downX, downY) >= 3f) leftMoved = true;

                if (leftOnHandle)
                {
                    if (dragMode == 0)
                    {
                        ScreenRay(args.X, args.Y, out float ox, out float oy, out float oz,
                            out float dx, out float dy, out float dz);
                        float denom = grabNx * dx + grabNy * dy + grabNz * dz;
                        if (Math.Abs(denom) > 1e-5f)
                        {
                            float s = ((grabPX - ox) * grabNx + (grabPY - oy) * grabNy + (grabPZ - oz) * grabNz) / denom;
                            HandleGeometry.HXform t = grabXf;
                            t.X += ox + dx * s - grabPX;
                            t.Y += oy + dy * s - grabPY;
                            t.Z += oz + dz * s - grabPZ;
                            SetXform(t);
                        }
                    }
                    else
                    {
                        int ddx = args.X - downX, ddy = args.Y - downY;
                        HandleGeometry.HXform t = grabXf;
                        if (dragRoll)
                        {
                            t.RX += ddx * 0.5f;
                        }
                        else
                        {
                            t.RY += ddx * 0.5f;
                            t.RZ += ddy * 0.5f;
                        }
                        SetXform(t);
                    }
                }
                else if (leftMoved)
                {
                    // 按着拖动：指针划过哪一段刀身，刀柄口就跟着到哪
                    PickXFromCursor(args.X, args.Y, false);
                }

                args.Handled = true;
            }
        }

        public override void OnMouseUp(ICoreClientAPI api, MouseEvent args)
        {
            if (orbiting)
            {
                orbiting = false;
                // 右键单击（没拖动）= 复位视角
                if (!orbitMoved && args.Button == EnumMouseButton.Right)
                {
                    yaw = DefaultYaw;
                    pitch = DefaultPitch;
                    zoom = 1f;
                    dirty = true;
                }
                args.Handled = true;
                base.OnMouseUp(api, args);
                return;
            }

            if (leftDown)
            {
                leftDown = false;
                leftOnHandle = false;
                leftMoved = false;
                args.Handled = true;
            }
            base.OnMouseUp(api, args);
        }

        public override void OnMouseWheel(ICoreClientAPI api, MouseWheelEventArgs args)
        {
            if (!IsPositionInside(api.Input.MouseX, api.Input.MouseY)) return;

            float d = args.DeltaY;
            if (d == 0f) return;

            zoom *= d > 0f ? 1.1f : 0.9f;
            if (zoom < 0.55f) zoom = 0.55f;
            if (zoom > 2.8f) zoom = 2.8f;

            dirty = true;
            args.SetHandled();
        }

        private bool PickXFromCursor(int mx, int my, bool needHit)
        {
            ScreenRay(mx, my, out float ox, out float oy, out float oz,
                out float dx, out float dy, out float dz);
            if (Math.Abs(dy) < 1e-4f) return false;

            // 与刀身厚度中面求交
            float t = (yc - oy) / dy;
            if (t < 0f) return false;
            float px = ox + dx * t;
            float pz = oz + dz * t;
            if (needHit && (px < -0.2f || px > len + 0.2f || pz < -0.4f || pz > wid + 0.4f)) return false;

            HandleGeometry.HXform n = xf;
            n.X = px;
            SetXform(n);
            return true;
        }

        private bool HitHandleRect(float bx, float by)
        {
            if (pscale < 1e-4f) return false;
            float[] lxs = { -HandleGeometry.Length, 0f };
            float[] lys = { -HandleGeometry.HalfY, HandleGeometry.HalfY };
            float[] lzs = { -HandleGeometry.HalfZ, HandleGeometry.HalfZ };

            float minSx = float.MaxValue, maxSx = float.MinValue;
            float minSy = float.MaxValue, maxSy = float.MinValue;
            for (int ci = 0; ci < 8; ci++)
            {
                HandleGeometry.TransformPoint(xf, yc, zc,
                    lxs[ci & 1], lys[(ci >> 1) & 1], lzs[(ci >> 2) & 1],
                    out float px, out float py, out float pz);
                Project(px, py, pz, out float sx, out float sy, out _);
                if (sx < minSx) minSx = sx;
                if (sx > maxSx) maxSx = sx;
                if (sy < minSy) minSy = sy;
                if (sy > maxSy) maxSy = sy;
            }

            const float Pad = 14f;
            return bx >= minSx - Pad && bx <= maxSx + Pad && by >= minSy - Pad && by <= maxSy + Pad;
        }

        private void ScreenToBuf(int mx, int my, out float bx, out float by)
        {
            float x = (float)Bounds.renderX, y = (float)Bounds.renderY;
            float w = (float)Bounds.OuterWidth, h = (float)Bounds.OuterHeight;
            bx = (mx - (x + 3f)) / (w - 6f) * BW;
            by = (my - (y + 3f)) / (h - 6f) * BH;
        }

        private void ScreenRay(int mx, int my, out float ox, out float oy, out float oz,
            out float dx, out float dy, out float dz)
        {
            ScreenToBuf(mx, my, out float bx, out float by);
            float ps = pscale < 1e-4f ? 1e-4f : pscale;
            float vx = (bx - BW * 0.5f) / ps;
            float vy = (BH * 0.5f - by) / ps;

            const float Back = -4096f;
            float mox = vx;
            float moy = vy * cosP - Back * sinP;
            float moz = vy * sinP + Back * cosP;

            ox = mox * cosY + moz * sinY + mcx;
            oy = moy + mcy;
            oz = -mox * sinY + moz * cosY + mcz;
            dx = cosP * sinY;
            dy = -sinP;
            dz = cosP * cosY;
        }

        private static float Dist(int x0, int y0, int x1, int y1)
        {
            float dx = x1 - x0, dy = y1 - y0;
            return (float)Math.Sqrt(dx * dx + dy * dy);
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
            catch { }

            base.Dispose();
        }
    }
}