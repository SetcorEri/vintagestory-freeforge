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
    /// 玩家用建模软件式把手（三轴箭头 / 平面块 / 旋转环）自由摆放刀柄，确认后才发给服务端装柄。
    /// </summary>
    public class GuiDialogHandle : GuiDialog
    {
        public override string ToggleKeyCombinationCode => null;

        private const int TopY = 30;
        private const int TotalW = 760;
        private const int PanelH = 340;
        private const int StatY = TopY + PanelH + 8;
        private const int HintY = StatY + 24;
        private const int BtnY1 = HintY + 48;

        private readonly Action<HandleGeometry.HXform> onConfirm;
        private readonly int packedLen;
        private GuiElementHandlePreview preview;
        private GuiElementDynamicText statText;

        public GuiDialogHandle(ICoreClientAPI capi, ItemStack stack, ItemStack handleStack,
            Action<HandleGeometry.HXform> onConfirm) : base(capi)
        {
            this.onConfirm = onConfirm;

            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            int flip = stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0);
            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels, flip, WeaponMeshBuilder.SizeFor(stack));
            if (!p.Valid) throw new InvalidOperationException(Loc.L("err-refine-novoxels"));
            packedLen = p.Len;

            // 柄种类：已经装过柄的看武器上记的柄，还没装的看副手这把柄；都没有按日本刀柄
            HandleGeometry.HandleDef def = HandleGeometry.DefOf(
                stack.Attributes.HasAttribute(HandleBonusApi.ItemAttr) ? stack : (handleStack ?? stack));

            // 已经装过柄的用存下来的变换，第一次装则从默认口位开始
            HandleGeometry.HXform initial = stack.Attributes.HasAttribute(HandleGeometry.Attr)
                ? HandleGeometry.Of(stack, p)
                : HandleGeometry.DefaultOf(def, p);

            CairoFont smallFont = CairoFont.WhiteSmallText();
            preview = new GuiElementHandlePreview(capi, ElementBounds.Fixed(0, TopY, TotalW, PanelH), stack, p, initial, def);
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
                .AddStaticText(Loc.L("ui-handle-hint"), smallFont, ElementBounds.Fixed(0, HintY, TotalW, 44))
                .AddSmallButton(Loc.L("ui-handle-btn-mirror"), OnMirror, ElementBounds.Fixed(0, BtnY1, 120, 30), EnumButtonStyle.Normal, "btnHandleMirror")
                .AddSmallButton(Loc.L("ui-handle-btn-ok"), OnConfirm, ElementBounds.Fixed(536, BtnY1, 120, 30), EnumButtonStyle.Normal, "btnHandleOk")
                .AddSmallButton(Loc.L("btn-cancel"), OnCancel, ElementBounds.Fixed(662, BtnY1, 98, 30), EnumButtonStyle.Normal, "btnHandleCancel")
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
                statText.SetNewText(Loc.L("ui-handle-stat", t.X, pct, t.Y, t.Z, t.RX, t.RY, t.RZ,
                    Loc.L(t.Flip != 0 ? "ui-handle-mirror-yes" : "ui-handle-mirror-no")));
            }
            catch (Exception e)
            {
                capi.Logger.Debug("[freeforge] 装柄状态行: " + e.Message);
            }
        }

        private bool OnMirror()
        {
            preview?.ToggleMirror();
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
    /// 软件光栅化到贴图，再叠上可自由变换的刀柄。刀柄口枢轴上画建模软件式把手（与精修面板的弯折把手同风格）：
    ///   轴向箭头 = 沿该轴平移（红 X 长度 / 绿 Y 上下 / 橙 Z 前后）；平面块 = 在对应平面内双轴移动；
    ///   旋转环 = 绕该轴旋转刀柄；悬停/拖动时把手变青；
    ///   另保留：左键拖刀柄整体在视角平面移动、点击/拖过刀身定套入深度、右键拖动转视角 / 单击复位、滚轮缩放。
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
        private int bladeFaceCount;

        // 当前帧刀身裁剪平面（预览坐标 = 体素）：刀柄口平面，刀柄局部 +x 一侧保留
        private bool clipBlade;
        private float clipNx, clipNy, clipNz, clipD;
        private readonly float[] triWx = new float[4];
        private readonly float[] triWy = new float[4];
        private readonly float[] triWz = new float[4];

        private LoadedTexture tex;
        private bool dirty = true;

        private HandleGeometry.HXform xf;
        public HandleGeometry.HXform Xf => xf;

        /// <summary>这一把装的是哪种柄（长柄/日本刀柄），几何、总长、外廓都从这里取。</summary>
        private readonly HandleGeometry.HandleDef def;

        /// <summary>预览里画不画裹柄那层：副手拿的是裸柄就不画，和装上去之后一致。</summary>
        private readonly bool showWrap;

        // 相机
        private float yaw = DefaultYaw, pitch = DefaultPitch, zoom = 1f;
        private float cosY, sinY, cosP, sinP, pscale, mcx, mcy, mcz;
        /// <summary>
        /// 平移视角（缓冲像素），中键拖动改它。和精修面板用同一套写法：
        /// Project 里加、ScreenRay 里减，两边口径一致，以后合并预览内核时是同一份实现。
        /// </summary>
        private float panX, panY;

        // 交互
        private int lastX, lastY, downX, downY;
        private bool orbiting, orbitMoved;
        private bool leftDown, leftOnHandle, leftMoved;
        private bool panning;
        private HandleGeometry.HXform grabXf;
        private float grabPX, grabPY, grabPZ, grabNx, grabNy, grabNz;

        // 把手交互：hoverGiz / dragGiz：0..2 = X/Y/Z 轴箭头，3..5 = XY/XZ/YZ 平面块，6..8 = 绕 X/Y/Z 旋转环，-1 = 无
        private int hoverGiz = -1, dragGiz = -1;
        private bool gizValid;
        private float dragT0, dragA0, dragPX, dragPY, dragPZ;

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
            ItemStack stack, WeaponGeometry.Packed p, HandleGeometry.HXform initial,
            HandleGeometry.HandleDef def) : base(capi, bounds)
        {
            this.def = def ?? HandleGeometry.Katana;
            len = p.Len;
            wid = p.Wid;
            thk = p.Thk;
            yc = thk * 0.5f;
            zc = wid * 0.5f;
            xf = HandleGeometry.Clamp(p, initial);

            ItemStack offHandle = capi?.World?.Player?.InventoryManager?.OffhandHotbarSlot?.Itemstack;
            showWrap = !WeaponHandleItems.IsUnwrappedHandle(offHandle);

            BuildBladeFaces(capi, stack, p);
            // 刀身面数量：光栅化时这一部分要按当前刀柄口平面裁掉（刀柄盖住的那段刀身不显示）
            bladeFaceCount = bladeFaces.Count;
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
            catch (Exception e) { Diag.Log(capi, "handle-preview-atlas", "刀柄预览取图集坐标失败，贴图回退：" + e.Message); }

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
                && Math.Abs(t.RX - xf.RX) < 1e-4f && Math.Abs(t.RY - xf.RY) < 1e-4f && Math.Abs(t.RZ - xf.RZ) < 1e-4f
                && t.Flip == xf.Flip)
                return;
            xf = t;
            dirty = true;
            OnChanged?.Invoke();
        }

        /// <summary>上下镜像翻转刀柄（沿刀柄厚度 Y 翻转，正面/背面缠带对调）。</summary>
        public void ToggleMirror()
        {
            HandleGeometry.HXform t = xf;
            t.Flip = t.Flip != 0 ? 0 : 1;
            SetXform(t);
        }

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
            mcx = (len - def.Length) * 0.5f;
            mcy = yc;
            mcz = zc;

            float hx = (len + def.Length) * 0.5f + 3f;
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
            DrawGizmo();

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
            HandleGeometry.HBox[] boxes = def.Boxes;
            int bodyCount = boxes.Length;
            HandleGeometry.HBox[] bare = showWrap ? null : def.BareBoxes;
            int total = bodyCount + (bare?.Length ?? 0);
            for (int bi = 0; bi < total; bi++)
            {
                HandleGeometry.HBox b = bi < bodyCount ? boxes[bi] : bare[bi - bodyCount];
                if (!showWrap && b.Wrap) continue;
                for (int ci = 0; ci < 8; ci++)
                    HandleGeometry.BoxCorner(def, b, xf, yc, zc, ci, out boxX[ci], out boxY[ci], out boxZ[ci]);

                int rgb = b.Wrap ? def.WrapRgb : def.BodyRgb;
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

            // 与刀柄重叠的刀身不画：裁剪平面过刀柄口，法线沿刀柄指向刀尖一侧，平面外侧保留
            clipBlade = bladeFaceCount > 0;
            if (clipBlade)
            {
                HandleGeometry.RotateDir(xf, 1f, 0f, 0f, out clipNx, out clipNy, out clipNz);
                float mx = xf.X, my = yc + xf.Y, mz = zc + xf.Z;
                clipD = -(clipNx * mx + clipNy * my + clipNz * mz);
            }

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
                triWx[0] = q.X0; triWy[0] = q.Y0; triWz[0] = q.Z0;
                triWx[1] = q.X1; triWy[1] = q.Y1; triWz[1] = q.Z1;
                triWx[2] = q.X2; triWy[2] = q.Y2; triWz[2] = q.Z2;
                triWx[3] = q.X3; triWy[3] = q.Y3; triWz[3] = q.Z3;
                bool clip = clipBlade && fi < bladeFaceCount;
                Tri(0, 1, 2, color, clip);
                Tri(0, 2, 3, color, clip);
            }
        }

        /// <summary>刀柄口所在位置画一圈金色框，看得清刀柄口到底套在哪。</summary>
        private void DrawMouthMarker()
        {
            float hy = def.MouthHalfY;
            float hz = def.MouthHalfZ;
            float cz = def.MouthCenterZ;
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
            sx = BW * 0.5f + rrx * pscale + panX;
            sy = BH * 0.5f - rry * pscale + panY;
            d = ddz;
        }

        private void Tri(int ia, int ib, int ic, int color, bool clip)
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

                    if (clip)
                    {
                        float wpX = l0 * triWx[ia] + l1 * triWx[ib] + l2 * triWx[ic];
                        float wpY = l0 * triWy[ia] + l1 * triWy[ib] + l2 * triWy[ic];
                        float wpZ = l0 * triWz[ia] + l1 * triWz[ib] + l2 * triWz[ic];
                        if (clipNx * wpX + clipNy * wpY + clipNz * wpZ + clipD < 0f) continue;
                    }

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

        // ---------------- 建模软件式把手（多方向平移 + 双轴平面块 + 旋转环） ----------------

        private const float GizScale = BW / 754f;      // 屏幕像素 → 缓冲像素（预览显示宽 = 760 - 2*3）
        // 箭头要够长：以前 50px，旋转环半径 34px，箭头几乎整根埋在环里，长短柄都很难点中
        private const float GizLenPx = 78f;            // 箭头长（屏幕像素）
        private const float GizRingPx = 42f;           // 旋转环半径（屏幕像素）
        private const float GizPickPx = 10f;           // 抓取热区半径（屏幕像素）
        private const float GizConePx = 20f;           // 箭头锥头长（屏幕像素）
        private const float GizConeRadPx = 7f;       // 箭头锥头半宽（屏幕像素）
        private const int GizHoverCol = unchecked((int)0xFF55D9FF); // 悬停/拖动高亮青
        private const int GizDarkCol = unchecked((int)0xFF14181C);  // 深色描边
        private static readonly int[] GizAxisCol =
        {
            unchecked((int)0xFFEE6666), unchecked((int)0xFF77CF75), unchecked((int)0xFFEDAA62)
        }; // X 红 / Y 绿 / Z 橙

        private static void AxisVec(int a, out float x, out float y, out float z)
        {
            x = a == 0 ? 1f : 0f;
            y = a == 1 ? 1f : 0f;
            z = a == 2 ? 1f : 0f;
        }

        /// <summary>平面把手编号：0=XY（法线 Z） 1=XZ（法线 Y） 2=YZ（法线 X）。</summary>
        private static void PlaneAxes(int pl, out int pa, out int pb, out int pn)
        {
            if (pl == 0) { pa = 0; pb = 1; pn = 2; }
            else if (pl == 1) { pa = 0; pb = 2; pn = 1; }
            else { pa = 1; pb = 2; pn = 0; }
        }

        /// <summary>绕某轴旋转环的基向量：u → v 为正角方向，与 HandleGeometry.RotateDir 的 RX→RY→RZ 一致。</summary>
        private static void RingBasis(int axis,
            out float ux, out float uy, out float uz, out float vx, out float vy, out float vz)
        {
            if (axis == 0) { ux = 0f; uy = 1f; uz = 0f; vx = 0f; vy = 0f; vz = 1f; }
            else if (axis == 1) { ux = 0f; uy = 0f; uz = 1f; vx = 1f; vy = 0f; vz = 0f; }
            else { ux = 1f; uy = 0f; uz = 0f; vx = 0f; vy = 1f; vz = 0f; }
        }

        private void BlendAt(int x, int y, int color, float a)
        {
            if (x < 0 || y < 0 || x >= BW || y >= BH || a <= 0f) return;
            if (a > 1f) a = 1f;
            int i = y * BW + x;
            if (a >= 0.999f) { big[i] = color; return; }
            big[i] = BlendTo(big[i], color, a);
        }

        private void ThickLine(float x0, float y0, float x1, float y1, int color, float a, float thick)
        {
            float r = thick * 0.5f;
            int minX = (int)Math.Floor(Math.Min(x0, x1) - r - 1f);
            int maxX = (int)Math.Ceiling(Math.Max(x0, x1) + r + 1f);
            int minY = (int)Math.Floor(Math.Min(y0, y1) - r - 1f);
            int maxY = (int)Math.Ceiling(Math.Max(y0, y1) + r + 1f);
            if (minX < 0) minX = 0;
            if (minY < 0) minY = 0;
            if (maxX > BW - 1) maxX = BW - 1;
            if (maxY > BH - 1) maxY = BH - 1;
            float dx = x1 - x0, dy = y1 - y0;
            float len2 = dx * dx + dy * dy;
            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                float pxx = x + 0.5f - x0, pyy = y + 0.5f - y0;
                float t = len2 > 1e-6f ? (pxx * dx + pyy * dy) / len2 : 0f;
                if (t < 0f) t = 0f;
                if (t > 1f) t = 1f;
                float ddx = pxx - dx * t, ddy = pyy - dy * t;
                float dist = (float)Math.Sqrt(ddx * ddx + ddy * ddy);
                float cov = r + 0.5f - dist;
                if (cov <= 0f) continue;
                if (cov > 1f) cov = 1f;
                BlendAt(x, y, color, a * cov);
            }
        }

        private void DiscBuf(float cx, float cy, float r, int color, float a)
        {
            int minX = (int)Math.Floor(cx - r - 1f);
            int maxX = (int)Math.Ceiling(cx + r + 1f);
            int minY = (int)Math.Floor(cy - r - 1f);
            int maxY = (int)Math.Ceiling(cy + r + 1f);
            if (minX < 0) minX = 0;
            if (minY < 0) minY = 0;
            if (maxX > BW - 1) maxX = BW - 1;
            if (maxY > BH - 1) maxY = BH - 1;
            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                float ddx = x + 0.5f - cx, ddy = y + 0.5f - cy;
                float dist = (float)Math.Sqrt(ddx * ddx + ddy * ddy);
                float cov = r + 0.5f - dist;
                if (cov <= 0f) continue;
                if (cov > 1f) cov = 1f;
                BlendAt(x, y, color, a * cov);
            }
        }

        private void TriBuf(float ax, float ay, float bx, float by, float cx, float cy, int color, float a)
        {
            float area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
            if (Math.Abs(area) < 1e-4f) return;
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
            for (int x = minX; x <= maxX; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                float e0 = (cx - bx) * (py - by) - (cy - by) * (px - bx);
                float e1 = (ax - cx) * (py - cy) - (ay - cy) * (px - cx);
                float e2 = (bx - ax) * (py - ay) - (by - ay) * (px - ax);
                if (e0 * inv < -0.001f || e1 * inv < -0.001f || e2 * inv < -0.001f) continue;
                BlendAt(x, y, color, a);
            }
        }

        private void QuadBuf(float ax, float ay, float bx, float by, float cx, float cy, float dx, float dy,
            int color, float a)
        {
            TriBuf(ax, ay, bx, by, cx, cy, color, a);
            TriBuf(ax, ay, cx, cy, dx, dy, color, a);
        }

        private void DrawGizmo()
        {
            if (pscale < 1e-4f) return;
            float px = xf.X, py = yc + xf.Y, pz = zc + xf.Z;
            Project(px, py, pz, out float cx, out float cy, out _);
            float lw = GizLenPx * GizScale / pscale;
            float rw = GizRingPx * GizScale / pscale;

            // 平面块：贴近枢轴的半透明小方块，颜色跟它法线那根轴一致
            float a0 = 0.22f * lw, b0 = 0.50f * lw;
            float[] offA = { a0, b0, b0, a0 };
            float[] offB = { a0, a0, b0, b0 };
            float[] qx = new float[4], qy = new float[4];
            for (int pl = 0; pl < 3; pl++)
            {
                PlaneAxes(pl, out int aa, out int ab, out int an);
                int gid = 3 + pl;
                bool hov = hoverGiz == gid || dragGiz == gid;
                int col = hov ? GizHoverCol : GizAxisCol[an];
                AxisVec(aa, out float ax, out float ay, out float az);
                AxisVec(ab, out float bx, out float by, out float bz);
                for (int k = 0; k < 4; k++)
                    Project(px + ax * offA[k] + bx * offB[k], py + ay * offA[k] + by * offB[k],
                        pz + az * offA[k] + bz * offB[k], out qx[k], out qy[k], out _);
                QuadBuf(qx[0], qy[0], qx[1], qy[1], qx[2], qy[2], qx[3], qy[3], col, hov ? 0.8f : 0.45f);
                float lt = (hov ? 2.4f : 1.6f) * GizScale;
                for (int k = 0; k < 4; k++)
                    ThickLine(qx[k], qy[k], qx[(k + 1) & 3], qy[(k + 1) & 3], GizDarkCol, 0.85f, lt + 1.6f * GizScale);
                for (int k = 0; k < 4; k++)
                    ThickLine(qx[k], qy[k], qx[(k + 1) & 3], qy[(k + 1) & 3], col, hov ? 1f : 0.9f, lt);
            }

            // 旋转环：绕 X/Y/Z 的 3D 圆投影成椭圆，抓取点在 θ=0
            const int Segs = 64;
            for (int axis = 0; axis < 3; axis++)
            {
                int gid = 6 + axis;
                bool hov = hoverGiz == gid || dragGiz == gid;
                int col = hov ? GizHoverCol : GizAxisCol[axis];
                RingBasis(axis, out float ux, out float uy, out float uz, out float vx, out float vy, out float vz);
                float thick = (hov ? 3.0f : 1.9f) * GizScale;
                float halo = thick + 1.8f * GizScale;
                float prevX = 0f, prevY = 0f;
                for (int s = 0; s <= Segs; s++)
                {
                    float th = (float)(s % Segs) / Segs * (float)Math.PI * 2f;
                    float c = (float)Math.Cos(th), sn = (float)Math.Sin(th);
                    Project(px + (ux * c + vx * sn) * rw, py + (uy * c + vy * sn) * rw,
                        pz + (uz * c + vz * sn) * rw, out float sx, out float sy, out _);
                    if (s > 0)
                    {
                        ThickLine(prevX, prevY, sx, sy, GizDarkCol, 0.7f, halo);
                        ThickLine(prevX, prevY, sx, sy, col, hov ? 1f : 0.85f, thick);
                    }
                    prevX = sx;
                    prevY = sy;
                }
                Project(px + ux * rw, py + uy * rw, pz + uz * rw, out float kx, out float ky, out _);
                float kr = (hov ? 5.4f : 4.2f) * GizScale;
                DiscBuf(kx, ky, kr + 2.2f * GizScale, GizDarkCol, 0.85f);
                DiscBuf(kx, ky, kr, col, 1f);
            }

            // 三轴箭头
            float coneLw = GizConePx * GizScale / pscale;
            for (int axis = 0; axis < 3; axis++)
            {
                bool hov = hoverGiz == axis || dragGiz == axis;
                int col = hov ? GizHoverCol : GizAxisCol[axis];
                AxisVec(axis, out float dx, out float dy, out float dz);
                Project(px, py, pz, out float sx0, out float sy0, out _);
                Project(px + dx * (lw - coneLw), py + dy * (lw - coneLw), pz + dz * (lw - coneLw),
                    out float sx1, out float sy1, out _);
                Project(px + dx * lw, py + dy * lw, pz + dz * lw, out float sx2, out float sy2, out _);
                float vx2 = sx2 - sx1, vy2 = sy2 - sy1;
                float vl = (float)Math.Sqrt(vx2 * vx2 + vy2 * vy2);
                if (vl < 1.5f) { vx2 = 0f; vy2 = -1f; vl = 1f; }
                vx2 /= vl; vy2 /= vl;
                float perpX = -vy2, perpY = vx2;
                float cr = GizConeRadPx * GizScale;
                float thick = (hov ? 3.2f : 2.3f) * GizScale;
                ThickLine(sx0, sy0, sx1, sy1, GizDarkCol, 0.8f, thick + 1.8f * GizScale);
                ThickLine(sx0, sy0, sx1, sy1, col, 1f, thick);
                float crd = cr + 1.6f * GizScale;
                TriBuf(sx2, sy2, sx1 + perpX * crd, sy1 + perpY * crd, sx1 - perpX * crd, sy1 - perpY * crd, GizDarkCol, 0.9f);
                TriBuf(sx2, sy2, sx1 + perpX * cr, sy1 + perpY * cr, sx1 - perpX * cr, sy1 - perpY * cr, col, 1f);
            }

            // 枢轴中心点
            DiscBuf(cx, cy, 3.8f * GizScale, GizDarkCol, 0.9f);
            DiscBuf(cx, cy, 2.5f * GizScale, unchecked((int)0xFFEDEDED), 0.95f);
        }

        private static bool PointInQuad(float px, float py, float[] qx, float[] qy)
        {
            bool pos = false, neg = false;
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) & 3;
                float cr = (qx[j] - qx[i]) * (py - qy[i]) - (qy[j] - qy[i]) * (px - qx[i]);
                if (cr > 1e-4f) pos = true;
                else if (cr < -1e-4f) neg = true;
            }
            return !(pos && neg);
        }

        private static float DistToSeg(float px, float py, float ax, float ay, float bx, float by)
        {
            float dx = bx - ax, dy = by - ay;
            float l2 = dx * dx + dy * dy;
            float t = l2 > 1e-6f ? ((px - ax) * dx + (py - ay) * dy) / l2 : 0f;
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            float qx = ax + dx * t, qy = ay + dy * t;
            float ex = px - qx, ey = py - qy;
            return (float)Math.Sqrt(ex * ex + ey * ey);
        }

        private static float DistF(float x0, float y0, float x1, float y1)
        {
            float dx = x1 - x0, dy = y1 - y0;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private static bool RayAxisT(float ox, float oy, float oz, float dx, float dy, float dz,
            float px, float py, float pz, float ax, float ay, float az, out float t)
        {
            t = 0f;
            float wx = ox - px, wy = oy - py, wz = oz - pz;
            float b1 = dx * ax + dy * ay + dz * az;
            float denom = 1f - b1 * b1;
            if (denom < 1e-4f) return false;
            float d1 = dx * wx + dy * wy + dz * wz;
            float e1 = ax * wx + ay * wy + az * wz;
            t = (e1 - b1 * d1) / denom;
            return true;
        }

        private int HitGizmo(float bx, float by)
        {
            if (pscale < 1e-4f) return -1;
            float px = xf.X, py = yc + xf.Y, pz = zc + xf.Z;
            Project(px, py, pz, out float cx, out float cy, out _);
            float lw = GizLenPx * GizScale / pscale;
            float rw = GizRingPx * GizScale / pscale;
            float pick = GizPickPx * GizScale;

            // 0) 锥头优先：箭头尖端现在伸到旋转环外面，点它就该是拖这根轴，
            //    不再让"穿过那里的旋转环"把命中抢走（这是之前点不中箭头的主因）
            for (int axis = 0; axis < 3; axis++)
            {
                AxisVec(axis, out float cdx, out float cdy, out float cdz);
                Project(px + cdx * lw, py + cdy * lw, pz + cdz * lw, out float tipX, out float tipY, out _);
                if (DistF(bx, by, tipX, tipY) < (GizConeRadPx + 5f) * GizScale) return axis;
            }

            // 1) 平面块：点在方块内直接命中
            float a0 = 0.22f * lw, b0 = 0.50f * lw;
            float[] offA = { a0, b0, b0, a0 };
            float[] offB = { a0, a0, b0, b0 };
            float[] qx = new float[4], qy = new float[4];
            for (int pl = 2; pl >= 0; pl--)
            {
                PlaneAxes(pl, out int aa, out int ab, out _);
                AxisVec(aa, out float ax, out float ay, out float az);
                AxisVec(ab, out float bxv, out float byv, out float bzv);
                for (int k = 0; k < 4; k++)
                    Project(px + ax * offA[k] + bxv * offB[k], py + ay * offA[k] + byv * offB[k],
                        pz + az * offA[k] + bzv * offB[k], out qx[k], out qy[k], out _);
                if (PointInQuad(bx, by, qx, qy)) return 3 + pl;
            }

            int best = -1;
            float bestD = pick;

            // 2) 旋转环抓取点（直接命中）+ 环线
            for (int axis = 0; axis < 3; axis++)
            {
                RingBasis(axis, out float ux, out float uy, out float uz, out float vx, out float vy, out float vz);
                Project(px + ux * rw, py + uy * rw, pz + uz * rw, out float kx, out float ky, out _);
                if (DistF(bx, by, kx, ky) < 9f * GizScale) return 6 + axis;

                const int Segs = 48;
                float prevX = 0f, prevY = 0f, minD = float.MaxValue;
                for (int s = 0; s <= Segs; s++)
                {
                    float th = (float)(s % Segs) / Segs * (float)Math.PI * 2f;
                    float c = (float)Math.Cos(th), sn = (float)Math.Sin(th);
                    Project(px + (ux * c + vx * sn) * rw, py + (uy * c + vy * sn) * rw,
                        pz + (uz * c + vz * sn) * rw, out float sx, out float sy, out _);
                    if (s > 0)
                    {
                        float d = DistToSeg(bx, by, prevX, prevY, sx, sy);
                        if (d < minD) minD = d;
                    }
                    prevX = sx;
                    prevY = sy;
                }
                if (minD < bestD) { bestD = minD; best = 6 + axis; }
            }

            // 3) 轴箭头（枢轴 → 尖端），略偏向箭头一点
            for (int axis = 0; axis < 3; axis++)
            {
                AxisVec(axis, out float dx, out float dy, out float dz);
                Project(px + dx * lw, py + dy * lw, pz + dz * lw, out float tx, out float ty, out _);
                float d = DistToSeg(bx, by, cx, cy, tx, ty) * 0.8f;
                if (d < bestD) { bestD = d; best = axis; }
            }
            return best;
        }

        // ---------------- 交互 ----------------

        private void BeginGizDrag(int mx, int my, int gid)
        {
            gizValid = false;
            ScreenRay(mx, my, out float ox, out float oy, out float oz, out float dx, out float dy, out float dz);
            float px = grabXf.X, py = yc + grabXf.Y, pz = zc + grabXf.Z;

            if (gid <= 2)
            {
                AxisVec(gid, out float ax, out float ay, out float az);
                gizValid = RayAxisT(ox, oy, oz, dx, dy, dz, px, py, pz, ax, ay, az, out dragT0);
            }
            else if (gid <= 5)
            {
                PlaneAxes(gid - 3, out _, out _, out int pn);
                AxisVec(pn, out float nx, out float ny, out float nz);
                float denom = dx * nx + dy * ny + dz * nz;
                if (Math.Abs(denom) < 1e-4f) return;
                float s = ((px - ox) * nx + (py - oy) * ny + (pz - oz) * nz) / denom;
                dragPX = ox + dx * s;
                dragPY = oy + dy * s;
                dragPZ = oz + dz * s;
                gizValid = true;
            }
            else
            {
                int axis = gid - 6;
                AxisVec(axis, out float nx, out float ny, out float nz);
                float denom = dx * nx + dy * ny + dz * nz;
                if (Math.Abs(denom) < 0.03f) return;   // 环几乎侧对镜头，抓不稳就不启动
                float s = ((px - ox) * nx + (py - oy) * ny + (pz - oz) * nz) / denom;
                RingBasis(axis, out float ux, out float uy, out float uz, out float vx, out float vy, out float vz);
                float qx = ox + dx * s - px, qy = oy + dy * s - py, qz = oz + dz * s - pz;
                dragA0 = (float)Math.Atan2(qx * vx + qy * vy + qz * vz, qx * ux + qy * uy + qz * uz);
                gizValid = true;
            }
        }

        private void DragGizmo(int mx, int my)
        {
            if (dragGiz < 0 || !gizValid) return;
            ScreenRay(mx, my, out float ox, out float oy, out float oz, out float dx, out float dy, out float dz);
            float px = grabXf.X, py = yc + grabXf.Y, pz = zc + grabXf.Z;
            HandleGeometry.HXform t = grabXf;

            if (dragGiz <= 2)
            {
                AxisVec(dragGiz, out float ax, out float ay, out float az);
                if (!RayAxisT(ox, oy, oz, dx, dy, dz, px, py, pz, ax, ay, az, out float t1)) return;
                float delta = t1 - dragT0;
                if (dragGiz == 0) t.X += delta;
                else if (dragGiz == 1) t.Y += delta;
                else t.Z += delta;
            }
            else if (dragGiz <= 5)
            {
                PlaneAxes(dragGiz - 3, out int pa, out int pb, out int pn);
                AxisVec(pn, out float nx, out float ny, out float nz);
                float denom = dx * nx + dy * ny + dz * nz;
                if (Math.Abs(denom) < 1e-4f) return;
                float s = ((px - ox) * nx + (py - oy) * ny + (pz - oz) * nz) / denom;
                float qx = ox + dx * s - dragPX, qy = oy + dy * s - dragPY, qz = oz + dz * s - dragPZ;
                AxisVec(pa, out float ax, out float ay, out float az);
                AxisVec(pb, out float bx, out float by, out float bz);
                float da = qx * ax + qy * ay + qz * az;
                float db = qx * bx + qy * by + qz * bz;
                if (pa == 0) t.X += da; else if (pa == 1) t.Y += da; else t.Z += da;
                if (pb == 0) t.X += db; else if (pb == 1) t.Y += db; else t.Z += db;
            }
            else
            {
                int axis = dragGiz - 6;
                AxisVec(axis, out float nx, out float ny, out float nz);
                float denom = dx * nx + dy * ny + dz * nz;
                if (Math.Abs(denom) < 0.03f) return;
                float s = ((px - ox) * nx + (py - oy) * ny + (pz - oz) * nz) / denom;
                RingBasis(axis, out float ux, out float uy, out float uz, out float vx, out float vy, out float vz);
                float qx = ox + dx * s - px, qy = oy + dy * s - py, qz = oz + dz * s - pz;
                float ang = (float)Math.Atan2(qx * vx + qy * vy + qz * vz, qx * ux + qy * uy + qz * uz);
                float delta = (ang - dragA0) * 180f / (float)Math.PI;
                while (delta > 180f) delta -= 360f;
                while (delta < -180f) delta += 360f;
                if (axis == 0) t.RX += delta;
                else if (axis == 1) t.RY += delta;
                else t.RZ += delta;
            }
            SetXform(t);
        }

        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
        {
            if (!IsPositionInside(args.X, args.Y)) return;

            if (args.Button == EnumMouseButton.Middle)
            {
                // 中键拖动 = 平移视图：胚料太长、要看刀柄那一头的时候靠它把目标拖到中间
                panning = true;
                orbiting = false;
                leftDown = false;
                dragGiz = -1;
                lastX = args.X;
                lastY = args.Y;
                args.Handled = true;
                return;
            }

            if (args.Button == EnumMouseButton.Right)
            {
                orbiting = true;
                panning = false;
                orbitMoved = false;
                leftDown = false;
                dragGiz = -1;
                lastX = args.X;
                lastY = args.Y;
                args.Handled = true;
                return;
            }

            if (args.Button != EnumMouseButton.Left) return;

            leftDown = true;
            leftMoved = false;
            leftOnHandle = false;
            dragGiz = -1;
            gizValid = false;
            downX = args.X;
            downY = args.Y;
            lastX = args.X;
            lastY = args.Y;
            args.Handled = true;

            ScreenToBuf(args.X, args.Y, out float bx, out float by);

            // 先抓把手：轴箭头 / 平面块 / 旋转环
            int hit = HitGizmo(bx, by);
            if (hit >= 0)
            {
                hoverGiz = hit;
                grabXf = xf;
                BeginGizDrag(args.X, args.Y, hit);
                if (gizValid) { dragGiz = hit; dirty = true; }
                else
                {
                    // 把手当前几乎侧对镜头抓不稳：这一下不算拖动，避免误触成拖刀身
                    leftDown = false;
                    args.Handled = false;
                }
                return;
            }

            if (HitHandleRect(bx, by))
            {
                leftOnHandle = true;
                grabXf = xf;
                ScreenRay(args.X, args.Y, out float ox, out float oy, out float oz,
                    out float dx, out float dy, out float dz);
                // 过刀柄口枢轴、朝向相机的平面：整体拖动的起始命中点
                float pivX = xf.X, pivY = yc + xf.Y, pivZ = zc + xf.Z;
                float s = (pivX - ox) * dx + (pivY - oy) * dy + (pivZ - oz) * dz;
                grabPX = ox + dx * s;
                grabPY = oy + dy * s;
                grabPZ = oz + dz * s;
                grabNx = dx;
                grabNy = dy;
                grabNz = dz;
                return;
            }

            // 点刀身：把刀柄口搬到点击位置
            PickXFromCursor(args.X, args.Y, true);
        }

        public override void OnMouseMove(ICoreClientAPI api, MouseEvent args)
        {
            if (panning)
            {
                int ddx = args.X - lastX, ddy = args.Y - lastY;
                lastX = args.X;
                lastY = args.Y;
                if (ddx == 0 && ddy == 0) return;

                // 和精修面板逐字同一套：屏幕位移按显示尺寸换算成缓冲像素，直接加在投影偏移上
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

                if (dragGiz >= 0)
                {
                    DragGizmo(args.X, args.Y);
                    args.Handled = true;
                    return;
                }

                if (leftOnHandle)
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
                else if (leftMoved)
                {
                    // 按着拖动：指针划过哪一段刀身，刀柄口就跟着到哪
                    PickXFromCursor(args.X, args.Y, false);
                }

                args.Handled = true;
                return;
            }

            // 悬停高亮把手
            if (IsPositionInside(api.Input.MouseX, api.Input.MouseY))
            {
                ScreenToBuf(api.Input.MouseX, api.Input.MouseY, out float bx, out float by);
                int h = HitGizmo(bx, by);
                if (h != hoverGiz) { hoverGiz = h; dirty = true; }
            }
            else if (hoverGiz != -1)
            {
                hoverGiz = -1;
                dirty = true;
            }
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
                    yaw = DefaultYaw;
                    pitch = DefaultPitch;
                    zoom = 1f;
                    panX = panY = 0f;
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
                dragGiz = -1;
                gizValid = false;
                if (hoverGiz >= 0) dirty = true;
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
            // 和精修面板同一档：整段本来就已经按取景算进 pscale，缩放只是微调，
            // 长胚料看细节靠中键平移，不靠缩得更小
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
            float[] lxs = { -def.Length, 0f };
            float[] lys = { -def.HalfY, def.HalfY };
            float[] lzs = { -def.HalfZ, def.HalfZ };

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
            float vx = (bx - BW * 0.5f - panX) / ps;
            float vy = (BH * 0.5f - by + panY) / ps;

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
            catch (Exception e) { Diag.Log("handle-preview-dispose", "预览截图纹理释放失败（不影响关闭）：" + e.Message); }

            base.Dispose();
        }
    }
}