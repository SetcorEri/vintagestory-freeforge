using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Freeforge
{
    /// <summary>
    /// 武器网格的唯一入口。
    ///
    /// 以前手持/图标（OnBeforeRender）和摆放（GenMesh）各走一遍"体素 → 网格 → 上传/烘焙"，
    /// 同一个造型建两遍、缓存键也各写一份。这里收敛成一条链：
    ///
    ///   体素 → Key（含几何修订号）→ BuildRaw（几何层出网格 + 缩放/平移）
    ///        ├→ GetRenderRef  手持/图标：上传成 GPU 网格，按 Key 缓存
    ///        └→ BuildContained 工具架/地面/书架：克隆 + 补图集号 + 补逐顶点数组 + 烘姿态
    ///
    /// 以后精修改了体素或掩码，只要 <see cref="BumpGeometryRevision"/> 一下，四处显示全部自动重建。
    /// </summary>
    public static class WeaponMeshBuilder
    {
        /// <summary>几何修订号：精修/回炉/包钢改了几何就加一，缓存键跟着变。</summary>
        public const string RevAttr = "ffGeomRev";

        // 网格在物品坐标系里的落点：刀柄端在 x = -0.5（握点），厚度/宽度居中
        private const float TargetXMin = -0.5f;        // 刀柄端（握点，长度从这里往 +X 长）
        private const float TargetYMin = -0.046875f;
        private const float TargetYMax = 0.115625f;
        private const float TargetZMin = -0.09375f;
        private const float TargetZMax = 0.34375f;
        private const float TargetYC = (TargetYMin + TargetYMax) * 0.5f;
        private const float TargetZC = (TargetZMin + TargetZMax) * 0.5f;

        // ---------------- 取值 ----------------

        /// <summary>
        /// 取这一把的体素。现在直接读物品属性；
        /// 精修接入后这里改成"L1 体素 + L2 掩码"的合成结果，上层不用动。
        /// </summary>
        public static byte[,,] VoxelsOf(ItemStack stack)
            => stack == null ? null : ItemWorkItem.GetVoxels(stack);

        /// <summary>这一把当前的渲染模式：物品属性优先，其次全局配置。</summary>
        public static string ModeOf(ItemStack stack)
        {
            return stack?.Attributes?.GetString(WeaponGeometry.RenderModeAttr, null)
                ?? WeaponBalance.Cfg?.geometry?.renderMode
                ?? WeaponGeometry.ModeVoxel;
        }

        public static int RevOf(ItemStack stack)
            => stack?.Attributes?.GetInt(RevAttr, 0) ?? 0;

        /// <summary>这把武器的体素长度（按打包后的长度轴算），用来决定摆放用哪一套默认姿态。</summary>
        public static int LengthOf(ItemStack stack, byte[,,] voxels)
        {
            if (stack == null || voxels == null) return 0;
            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), SizeFor(stack));
            return p.Valid ? p.Len : 0;
        }

        /// <summary>几何改了就加一，并让客户端立刻刷新这一把的网格。</summary>
        public static void BumpGeometryRevision(ItemStack stack, ItemSlot slot = null)
        {
            if (stack?.Attributes == null) return;
            stack.Attributes.SetInt(RevAttr, RevOf(stack) + 1);
            slot?.MarkDirty();
        }

        // ---------------- 键 ----------------

        /// <summary>胚料的固定缩放：胚料一直是 1:1 的真实体素大小，没有 forgeSize 那套放大。</summary>
        public const float BilletSize = 1f;

        /// <summary>是不是我们自己的胚料（`rawweapon-*` / `workitem-billet-*`）。</summary>
        public static bool IsBillet(ItemStack stack)
        {
            if (stack?.Collectible?.Code == null) return false;
            if (stack.Collectible.Code.Domain != "freeforge") return false;
            string path = stack.Collectible.Code.Path;
            return path != null && (path.StartsWith("rawweapon") || path.StartsWith("workitem-billet"));
        }

        /// <summary>是不是吃这一套几何的物品（胚料 + 成品武器）。</summary>
        public static bool IsForgeItem(ItemStack stack)
            => stack?.Collectible is ItemForgedWeapon || IsBillet(stack);

        /// <summary>
        /// 这一件现在是不是"被钳子夹着"：副手持隔热工具（钳子）+ 手上这件烧到烫手。
        /// 原版 EntityPlayerShapeRenderer 正是按这两个条件走 onTongTransform 那条渲染分支：
        /// 渲染点改成左手附着点、变换改用物品属性里的 onTongTransform（渲染器直接在
        /// OnBeforeRender 之后覆盖 renderinfo.Transform），所以这条路上我们必须用
        /// "原版物品坐标"的网格，并且不能自己塞手持变换。
        /// </summary>
        public static bool IsTonged(ICoreClientAPI capi, ItemStack stack)
        {
            try
            {
                if (capi == null || stack?.Collectible == null) return false;
                IPlayer player = capi.World?.Player;
                if (player == null) return false;

                ItemStack off = player.InventoryManager?.OffhandHotbarSlot?.Itemstack;
                if (off == null) return false;
                if (!(off.ItemAttributes?.IsTrue("heatResistant") ?? false)) return false;

                return stack.Collectible.GetTemperature(capi.World, stack) > GlobalConstants.TooHotToTouchTemperature;
            }
            catch (Exception e)
            {
                if (!tongWarned)
                {
                    tongWarned = true;
                    capi?.Logger?.Warning("[freeforge] 钳子判定失败，按普通手持处理: " + e.Message);
                }
                return false;
            }
        }

        private static bool tongWarned;

        /// <summary>这个物品该用多大的缩放：胚料 1:1，武器读 forgeSize。</summary>
        public static float SizeFor(ItemStack stack)
            => IsBillet(stack) ? BilletSize : WeaponGeometry.SizeOf(stack);

        /// <summary>
        /// 网格缓存键：物品 + 金属 + 体素哈希 + 翻转 + 缩放 + 渲染模式 + 几何修订号。
        /// 少任何一项都会出现"改了看不出变化"或者"两把刀共用一份网格"；
        /// 物品代码也必须带上，否则同金属的胚料和成品在体素一样时会撞键。
        /// </summary>
        public static string Key(ItemStack stack, byte[,,] voxels)
            => Key(stack, voxels, SizeFor(stack), true);

        /// <summary>
        /// 锚点必须进键：同一个物品、同一个尺寸，手持（锚到握点）和图标（原版坐标）算出来的是两份
        /// 完全不同的网格，共用一份缓存就会让手上那把用上图标的坐标，表现就是"胚料飘在手外面"。
        /// </summary>
        public static string Key(ItemStack stack, byte[,,] voxels, float size, bool anchorToHand = true)
        {
            if (stack == null || voxels == null) return null;
            string code = stack.Collectible?.Code?.Path ?? "item";
            string metal = stack.Collectible?.Variant?["metal"] ?? "unknown";
            int flip = stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0);
            int mirror = stack.Attributes.GetInt(WeaponGeometry.MirrorAttr, -1);
            // 刀柄（是否有 + 位置/偏移/旋转）也要进键：换位置后网格必须重建
            string handleSig = HandleGeometry.HasHandle(stack) ? HandleGeometry.RawSigOf(stack) : "n";
            return string.Format("ffmesh-{0}-{1}-{2}-f{3}-s{4:0.###}-{5}-r{6}-{7}-{8}-m{9}-t{11:0.###}-a{10}-c{12}-h{13}-k{14}-b{15}",
                code, metal, Hash(voxels), flip, size, ModeOf(stack), RevOf(stack), StrokeSig(stack), EdgeSig(stack), mirror,
                anchorToHand ? 1 : 0, WeaponGeometry.ThinTargetOf(stack),
                WeaponBalance.Cfg?.refine?.cubeRender == false ? 0 : 1, handleSig, CutSig(stack), SecSig(stack));
        }

        /// <summary>
        /// 切割台划线/刀口磨除/掩码签名：刀口和掩码只存在物品属性里、不改体素，
        /// 光靠体素哈希 + 几何修订号会撞键——复制出来的同款胚料（修订号相同）会拿到另一件带刀口的缓存网格，
        /// 表现为"没划过线的胚料也显示被切过 / 弯折后还是那块切过的形状"。每次划完刀按属性内容换键。
        /// </summary>
        private static string CutSig(ItemStack stack)
        {
            ITreeAttribute a = stack?.Attributes;
            if (a == null) return "cut0";
            long h = 1469598103934665603L;
            bool any = false;

            void MixF(string key)
            {
                float[] fa = (a[key] as FloatArrayAttribute)?.value;
                if (fa == null || fa.Length == 0) return;
                any = true;
                for (int i = 0; i < fa.Length; i++)
                {
                    h ^= (uint)BitConverter.SingleToInt32Bits(fa[i]);
                    h *= 1099511628211L;
                }
            }
            void MixMask(string key)
            {
                ITreeAttribute t = a.GetTreeAttribute(key);
                if (t == null) return;
                any = true;
                h ^= t.GetInt("v", 0); h *= 1099511628211L;
                h ^= t.GetInt("dx", 0) * 31 + t.GetInt("dz", 0); h *= 1099511628211L;
                h ^= (t.GetBool("lz", false) ? 1 : 0) | (t.GetBool("grip", false) ? 2 : 0); h *= 1099511628211L;
                long[] la = (t["b"] as LongArrayAttribute)?.value;
                if (la != null)
                    for (int i = 0; i < la.Length; i++) { h ^= la[i]; h *= 1099511628211L; }
            }

            MixF(WeaponRefine.CutHistAttr);
            MixF(WeaponRefine.CutGrindAttr);
            MixF(WeaponRefine.CutPtsAttr);
            MixMask(WeaponRefine.MaskAttr);
            MixMask(WeaponRefine.CutBaseAttr);
            string[] ints = { WeaponRefine.TrimGrindDoneAttr, WeaponRefine.BaseSubAttr };
            for (int i = 0; i < ints.Length; i++)
            {
                if (!a.HasAttribute(ints[i])) continue;
                any = true;
                h ^= (uint)a.GetInt(ints[i], 0); h *= 1099511628211L;
            }
            return any ? h.ToString("x16") : "cut0";
        }

        /// <summary>弯折/精修分区（ffSections）签名：分区同样只存属性不改体素，必须进缓存键。</summary>
        private static string SecSig(ItemStack stack)
        {
            ITreeAttribute a = stack?.Attributes;
            if (a == null) return "sec0";
            float[] raw = (a[WeaponSections.Attr] as FloatArrayAttribute)?.value;
            if (raw == null || raw.Length == 0) return "sec0";
            long h = 1469598103934665603L;
            h ^= a.GetInt(WeaponSections.AttrVer, 0); h *= 1099511628211L;
            for (int i = 0; i < raw.Length; i++)
            {
                h ^= (uint)BitConverter.SingleToInt32Bits(raw[i]);
                h *= 1099511628211L;
            }
            return h.ToString("x16");
        }

        /// <summary>
        /// 刃线签名。刃线只存属性、不改体素，光靠体素哈希 + 修订号在一些克隆路径上会撞键；
        /// 画完刃口必须换键，否则手上那把永远还是钝的。
        /// </summary>
        private static string EdgeSig(ItemStack stack)
        {
            float[] raw = (stack?.Attributes?[WeaponRefine.EdgeAttr] as FloatArrayAttribute)?.value;
            if (raw == null || raw.Length == 0) return "ed0";

            long h = 1469598103934665603L;
            for (int i = 0; i < raw.Length; i++)
            {
                h ^= (long)Math.Round(raw[i] * 1000.0);
                h *= 1099511628211L;
            }
            return "ed" + (raw.Length / 2) + "-" + h + "-s" + WeaponRefine.LoadEdgeSide(stack);
        }

        /// <summary>
        /// 精修折线签名。光靠体素哈希 + 修订号会撞键：两块不同的胚料磨一刀之后
        /// 体素可能完全一致、修订号都是 r1，缓存就命中旧网格，永远不重建。折线必须进键。
        /// </summary>
        private static string StrokeSig(ItemStack stack)
        {
            ITreeAttribute t = stack?.Attributes?.GetTreeAttribute(WeaponRefine.StrokeAttr);
            if (t == null) return "st0";

            int n = t.GetInt("n", 0);
            if (n <= 0) return "st0";

            long h = 1469598103934665603L;
            for (int s = 0; s < n; s++)
            {
                int k = t.GetInt("k" + s, -1);
                if (k < 0) return "st0";   // 没记方向的老折线，建场也不会用，键里同样不计
                h ^= k; h *= 1099511628211L;

                float[] pts = (t["s" + s] as FloatArrayAttribute)?.value;
                if (pts == null || pts.Length == 0) return "st0";
                for (int i = 0; i < pts.Length; i++)
                {
                    h ^= (long)Math.Round(pts[i] * 1000.0);
                    h *= 1099511628211L;
                }
            }
            return "st" + n + "-" + h;
        }

        /// <summary>摆放缓存键：同键的刀姿态可能不同，必须再带上姿态数值。</summary>
        public static string ContainedKey(ItemStack stack, byte[,,] voxels)
            => Key(stack, voxels) is string k ? k + "-" + PoseKey(stack) : null;

        public static long Hash(byte[,,] voxels)
        {
            long hash = 1469598103934665603L;
            for (int x = 0; x < voxels.GetLength(0); x++)
            for (int y = 0; y < voxels.GetLength(1); y++)
            for (int z = 0; z < voxels.GetLength(2); z++)
            {
                hash ^= voxels[x, y, z];
                hash *= 1099511628211L;
            }
            return hash;
        }

        /// <summary>姿态数值签名（工具架/书架/地面的位移、缩放、转角）。</summary>
        public static string PoseKey(ItemStack stack)
        {
            if (stack == null) return "nopose";
            return string.Format("r{0:0.###},{1:0.###},{2:0.###},{3:0.###}-s{4:0.###},{5:0.###},{6:0.###}-g{7:0.###},{8:0.###},{9:0.###},{10:0.###}-gr{11:0.###},{12:0.###},{13:0.###}",
                stack.Attributes.GetFloat(ItemForgedWeapon.RackXAttr, WeaponPose.Cfg.RackX),
                stack.Attributes.GetFloat(ItemForgedWeapon.RackYAttr, WeaponPose.Cfg.RackY),
                stack.Attributes.GetFloat(ItemForgedWeapon.RackZAttr, WeaponPose.Cfg.RackZ),
                stack.Attributes.GetFloat(ItemForgedWeapon.RackScaleAttr, WeaponPose.Cfg.RackScale),
                stack.Attributes.GetFloat(ItemForgedWeapon.ShelfXAttr, WeaponPose.Cfg.ShelfX),
                stack.Attributes.GetFloat(ItemForgedWeapon.ShelfYAttr, WeaponPose.Cfg.ShelfY),
                stack.Attributes.GetFloat(ItemForgedWeapon.ShelfZAttr, WeaponPose.Cfg.ShelfZ),
                stack.Attributes.GetFloat(ItemForgedWeapon.GroundXAttr, WeaponPose.Cfg.GroundX),
                stack.Attributes.GetFloat(ItemForgedWeapon.GroundYAttr, WeaponPose.Cfg.GroundY),
                stack.Attributes.GetFloat(ItemForgedWeapon.GroundZAttr, WeaponPose.Cfg.GroundZ),
                stack.Attributes.GetFloat(ItemForgedWeapon.GroundOriginAttr, WeaponPose.Cfg.GroundOriginX),
                stack.Attributes.GetFloat(ItemForgedWeapon.GroundRotXAttr, WeaponPose.Cfg.GroundRotX),
                stack.Attributes.GetFloat(ItemForgedWeapon.GroundRotYAttr, WeaponPose.Cfg.GroundRotY),
                stack.Attributes.GetFloat(ItemForgedWeapon.GroundRotZAttr, WeaponPose.Cfg.GroundRotZ));
        }

        // ---------------- 构建 ----------------

        /// <summary>
        /// 出网格：几何层给原始网格，这里补上"刀柄端落在握点、厚度宽度居中"的缩放与平移。
        /// 返回的是可直接上传 / 克隆的原始网格，不带姿态。
        /// </summary>
        public static MeshData BuildRaw(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels)
            => BuildRaw(capi, stack, voxels, SizeFor(stack), true);

        /// <param name="size">缩放（武器读 forgeSize，胚料固定 1）。</param>
        /// <param name="anchorToHand">是否把刀柄端挪到握点；胚料保持原版坐标，挪了手上会偏。</param>
        public static MeshData BuildRaw(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels, float size, bool anchorToHand)
        {
            if (capi == null || stack == null || voxels == null) return null;

            // 胚料/砧上工件不自动定朝向：它的两头体素数量随敲击随时变，一按"哪头轻"翻转，
            // 整件就会被 180° 翻过来画（玩家看到的就是"被镜像了"），锤击位置也会跟着镜像错位。
            // 成品武器仍然按刀柄端定向。
            bool orient = !IsBillet(stack);
            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), size, orient);
            if (!p.Valid) return null;

            // 刀柄：和刀身同一坐标系的独立网格，整体缩放/平移之前并进来
            // （被刀柄套住的那段刀身在出网格时按刀柄口平面裁掉，见 WeaponGeometry.EmitVoxelBoxes）
            bool hasHandle = HandleGeometry.HasHandle(stack);
            HandleGeometry.HXform hx = default;

            MeshData mesh = BuildBlade(capi, stack, voxels, p, true, orient);
            if (mesh == null) return null;

            if (hasHandle)
            {
                hx = HandleGeometry.Of(stack, p);
                MeshData handleMesh = HandleGeometry.BuildMesh(capi, stack, p, hx);
                if (handleMesh != null) mesh.AddMeshData(handleMesh);
            }

            // ItemWorkItem.GenMesh 的坐标约定是死的：每个体素占 1/16 格，
            //   x 从 0 起、z 从 0 起、y 从 0.625 起（y 是厚度方向）
            // 所以不量包围盒，直接按体素下标算源范围。
            float srcLen = p.Len / 16f;
            if (srcLen <= 0.0001f) return null;

            float s = size;
            // Scale(f,f,f) 是绕网格 BlockCenter(0.5,0.5,0.5) 缩放的，必须显式指定绕原点缩放
            mesh.Scale(new Vec3f(0f, 0f, 0f), s, s, s);
            if (!anchorToHand)
            {
                // 胚料：坐标必须和原版体素格 1:1。原版网格是"哪个体素画在哪"的直译，
                // 所以只补"打包时被挪到 0"的那段。
                if (p.LengthZ)
                {
                    // 长度沿 z 的工件：打包把长度轴换到了 x，不转回来的话画出来是镜像
                    // （转置是镜像变换，坐标对调的同时必须把四边形绕序反过来，否则面朝里）
                    SwapXZReverseWinding(mesh);
                }
                int[] b = WeaponGeometry.Bounds(voxels);
                mesh.Translate(b[0] / 16f * s, 0f, b[4] / 16f * s);
                return mesh;
            }

            float sy0 = 0.625f + p.MinY / 16f;
            float sy1 = 0.625f + (p.MaxY + 1) / 16f;
            float sz0 = 0f;
            float sz1 = p.Wid / 16f;

            // 有刀柄时握点挪到刀柄中点（按刀柄当前的偏移/旋转一起算）：
            // 刀柄套得越深、挪到哪，刀身相对手就跟着让位，手永远握在刀柄中点上
            float xAnchor = TargetXMin;
            float yAnchor = TargetYC - (sy0 + sy1) * 0.5f * s;
            float zAnchor = TargetZC - (sz0 + sz1) * 0.5f * s;
            if (hasHandle)
            {
                HandleGeometry.GripWorldVox(HandleGeometry.DefOf(stack), hx, p.Thk * 0.5f, p.Wid * 0.5f,
                    out float gx, out float gy, out float gz);
                xAnchor = TargetXMin - gx / 16f * s;
                yAnchor = TargetYC - (0.625f + gy / 16f) * s;
                zAnchor = TargetZC - gz / 16f * s;
            }

            mesh.Translate(xAnchor, yAnchor, zAnchor);

            return mesh;
        }

        /// <summary>
        /// 把网格里每个顶点的 x 与 z 对调（转置），并把每个四边形的绕序反过来。
        /// 用于"长度沿 z"的工件：打包阶段把长度轴换到了 x，这里换回原版坐标系，
        /// 不换就是镜像；换了不反绕序，面就会朝里（看不见）。
        /// </summary>
        private static void SwapXZReverseWinding(MeshData mesh)
        {
            if (mesh?.xyz == null) return;
            int verts = mesh.VerticesCount;
            float[] xyz = mesh.xyz;
            for (int i = 0; i < verts; i++)
            {
                int o = i * 3;
                float t = xyz[o];
                xyz[o] = xyz[o + 2];
                xyz[o + 2] = t;
            }

            int[] idx = mesh.Indices;
            if (idx == null) return;
            int quads = mesh.IndicesCount / 6;
            for (int q = 0; q < quads; q++)
            {
                int o = q * 6;
                int v0 = idx[o], v1 = idx[o + 1], v2 = idx[o + 2], v3 = idx[o + 5];
                idx[o] = v0;
                idx[o + 1] = v3;
                idx[o + 2] = v2;
                idx[o + 3] = v0;
                idx[o + 4] = v2;
                idx[o + 5] = v1;
            }
        }

        /// <summary>
        /// 刀身本体网格（原始打包坐标，未缩放未平移、不含刀柄）：平滑/方块、精修裁切、
        /// 分区旋转、开刃斜面、敲薄全在这一步里生效。手持网格与 3D 预览共用这一份，
        /// 预览看到的就是手上和摆放时真正的样子。
        /// </summary>
        private static MeshData BuildBlade(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels,
            WeaponGeometry.Packed p, bool clipUnderHandle = true, bool orient = true)
        {
            MeshData mesh = WeaponGeometry.Build(capi, stack, voxels, ModeOf(stack), SizeFor(stack), clipUnderHandle, orient);
            if (mesh == null) return null;

            // 平面切割：方块外观（smooth）那条路在 EmitVoxelBoxes 里已经"先裁后转"处理过了，
            // 这里不能再按模型坐标裁一遍（转过角度的分区会被再切一刀，看着像形变）
            if (ModeOf(stack) != WeaponGeometry.ModeSmooth)
                mesh = ApplyPlaneCuts(capi, stack, mesh);
            return mesh;
        }

        /// <summary>
        /// 给装柄 3D 预览用：刀身最终外观（含旋转/裁切/开刃），原始打包坐标，
        /// 单位方块（x 从 0 起、y 从 0.625 起、z 从 0 起，1 体素 = 1/16 格）。
        /// 预览里刀身不预裁：由预览光栅化按当前拖动的刀柄口实时裁掉重叠段。
        /// </summary>
        public static MeshData BuildBladePreview(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels)
        {
            if (capi == null || stack == null || voxels == null) return null;
            float size = SizeFor(stack);
            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), size);
            if (!p.Valid) return null;
            return BuildBlade(capi, stack, voxels, p, false);
        }

        /// <summary>
        /// 把手上的刀口历史换算成竖直裁剪平面（模型坐标，单位 = 方块：1 体素 = 1/16 格，除以 64 得到细格→方块）。
        /// 预览和手持网格共用同一套符号约定。
        /// </summary>
        /// <summary>
        /// 当前生效的多段修型折线（已磨完的那几刀）。这类刀不能拆成每段一张无限半平面去裁
        /// （绕圈/折回的折线会被每段的延长线横切整把刀），形状由 EmitVoxelBoxes 按 1/4 体素逐格判。
        /// 单段两点的一刀仍走平面裁剪（BuildPlaneList）。
        /// </summary>
        internal static List<WeaponRefine.CutRec> ActiveRefCuts(ItemStack stack)
        {
            var res = new List<WeaponRefine.CutRec>();
            if (stack?.Attributes == null) return res;
            float[] grind = WeaponRefine.LoadCutGrind(stack);
            if (grind == null && !WeaponRefine.TrimVisible(stack)) return res;
            List<WeaponRefine.CutRec> cuts = WeaponRefine.LoadCuts(stack);
            if (cuts == null) return res;
            for (int i = 0; i < cuts.Count; i++)
            {
                WeaponRefine.CutRec c = cuts[i];
                if (c?.Pts == null || !IsPolyCut(c)) continue;
                if (grind != null && 4 * i + 3 < grind.Length && grind[4 * i] < 0.5f) continue;
                res.Add(c);
            }
            return res;
        }

        /// <summary>多段修型折线：带端点限定的折线刀（不论新格式 ±4 还是老格式 ±3）。</summary>
        internal static bool IsPolyCut(WeaponRefine.CutRec c)
            => c?.Pts != null && c.Pts.Length >= 6 && c.Extend && c.Bounded;

        internal static List<PlaneCut.Plane> BuildPlaneList(ItemStack stack)
        {
            var planes = new List<PlaneCut.Plane>();
            if (stack?.Attributes == null) return planes;
            // 逐刀打磨记录：每一刀只有磨完了才生效（旧档没有这份记录时退回 ffTrimGrindDone 的整件判定）
            float[] grind = WeaponRefine.LoadCutGrind(stack);
            // 修型提交后先只是记录，淬火前在砂轮上打磨过才会渲染裁剪后的模型
            if (grind == null && !WeaponRefine.TrimVisible(stack)) return planes;

            List<WeaponRefine.CutRec> cuts = WeaponRefine.LoadCuts(stack);
            if (cuts == null || cuts.Count == 0) return planes;

            for (int i = 0; i < cuts.Count; i++)
            {
                WeaponRefine.CutRec c = cuts[i];
                if (c?.Pts == null || c.Pts.Length < 4) continue;
                if (grind != null && 4 * i + 3 < grind.Length && grind[4 * i] < 0.5f) continue;
                // 多段修型折线不能拆成一串无限半平面：绕圈/折回时每段的延长线会横切整把刀
                // （老格式 ±3 的折线刀同样是这个毛病）。它由 EmitVoxelBoxes 按同一套判定逐格裁，这里不出平面。
                if (IsPolyCut(c)) continue;

                // 刀口可能是一条多段折线（柳叶刀式划线）：逐段各出一个竖直刀面，
                // 每段的裁剪范围都按"整条折线的首尾两点"来限（不按各自线段投影限），
                // 这样拐角处相邻两段刀面能接上（外凸弧=各段延长线包络），不会在拐点多切/少切一块。
                int last = c.Pts.Length - 2;
                float gx0 = c.Pts[0] / 64f, gz0 = c.Pts[1] / 64f;
                float gx1 = c.Pts[last] / 64f, gz1 = c.Pts[last + 1] / 64f;
                for (int si = 0; si + 3 < c.Pts.Length; si += 2)
                {
                    float x0 = c.Pts[si] / 64f, z0 = c.Pts[si + 1] / 64f;
                    float x1 = c.Pts[si + 2] / 64f, z1 = c.Pts[si + 3] / 64f;
                    float dx = x1 - x0, dz = z1 - z0;
                    float len = (float)Math.Sqrt(dx * dx + dz * dz);
                    if (len < 1e-6f || float.IsNaN(len) || float.IsInfinity(len)) continue;

                    // 跟 WeaponRefine 同一套侧别：cross = dx*(z-z0) - dz*(x-x0)，side>0 保留 cross>=0
                    float nx = -dz / len, nz = dx / len;
                    float d = -(nx * x0 + nz * z0);
                    if (c.Side < 0)
                    {
                        nx = -nx; nz = -nz; d = -d;
                    }
                    var pl = new PlaneCut.Plane { Nx = nx, Ny = 0f, Nz = nz, D = d };
                    // 修型的一刀只切首尾两点之间（0.9.24 起存的刀口带 Bounded 标记）；
                    // 老刀口（Extend=true 但没标记）继续按无限平面切到料边，免得已经收过形的武器被改样
                    if (c.Bounded) pl = pl.BoundedTo(gx0, gz0, gx1, gz1);
                    planes.Add(pl);
                }
            }
            return planes;
        }

        private static bool planeDiagDone;

        /// <summary>
        /// 平面切割：按刀口历史把手上的网格逐平面裁掉，并在切面上封平。
        /// 平面是竖直的（法线水平），y 方向的偏移不影响判断。
        /// 刀口坐标是细格（1 体素 = 4 细格），网格是 1 体素 = 1/16 格，所以除以 64。
        /// </summary>
        private static MeshData ApplyPlaneCuts(ICoreClientAPI capi, ItemStack stack, MeshData mesh)
        {
            if (stack?.Attributes == null || mesh == null) return mesh;

            List<WeaponRefine.CutRec> cuts = WeaponRefine.LoadCuts(stack);
            if (cuts == null || cuts.Count == 0) return mesh;

            var planes = BuildPlaneList(stack);
            if (planes.Count == 0) return mesh;

            int capTex = (mesh.TextureIds != null && mesh.TextureIds.Length > 0) ? mesh.TextureIds[0] : 0;
            // 切面贴图 = 这把武器对应的金属贴图块（跟方块面同一张图集块），整块铺在切面上
            float capU0 = 0.5f, capV0 = 0.5f, capU1 = 0.5f, capV1 = 0.5f;
            try
            {
                TextureAtlasPosition mt = WeaponGeometry.AtlasPosition(capi, stack);
                if (mt != null)
                {
                    float flipU = 2f / capi.BlockTextureAtlas.Size.Width;
                    float flipV = 2f / capi.BlockTextureAtlas.Size.Height;
                    capU0 = mt.x1 + 0.5f * flipU;
                    capV0 = mt.y1 + 0.5f * flipV;
                    capU1 = mt.x2 - 0.5f * flipU;
                    capV1 = mt.y2 - 0.5f * flipV;
                    capTex = mt.atlasTextureId;
                }
            }
            catch (Exception ex) { Diag.Log(capi, "cap-uv", "裁切面取贴图 UV 失败，capTex 保持原值：" + ex.Message); }

            MeshData clipped = PlaneCut.ClipMesh(mesh, planes, capTex, capU0, capV0, capU1, capV1, WeaponGeometry.UvPeriodCube);
            if (!planeDiagDone)
            {
                planeDiagDone = true;
                PlaneCut.Plane p0 = planes[0];
                capi?.Logger?.Notification(
                    "[ff] 平面裁剪 cuts={0} planes={1} verts={2}->{3} n0=({4:0.###},{5:0.###},{6:0.###}) D0={7:0.###} tex={8}",
                    cuts.Count, planes.Count, mesh.VerticesCount,
                    (clipped != null) ? clipped.VerticesCount : -1, p0.Nx, p0.Ny, p0.Nz, p0.D, capTex);
            }
            // 裁空了（数据异常）就退回原网格，别让手上空着
            return clipped ?? mesh;
        }

        /// <summary>手持/图标用：按 Key 缓存"未烘焙原始网格"，避免同造型重复算几何。</summary>
        public static MeshData GetRaw(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels)
            => GetRaw(capi, stack, voxels, SizeFor(stack), true);

        public static MeshData GetRaw(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels, float size, bool anchorToHand)
        {
            string key = Key(stack, voxels, size, anchorToHand);
            if (key == null) return null;
            return ObjectCacheUtil.GetOrCreate(capi, key + "-data",
                () => BuildRaw(capi, stack, voxels, size, anchorToHand));
        }

        /// <summary>手持/图标用：上传成 GPU 网格并按 Key 缓存。</summary>
        public static MultiTextureMeshRef GetRenderRef(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels)
            => GetRenderRef(capi, stack, voxels, SizeFor(stack), true);

        public static MultiTextureMeshRef GetRenderRef(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels, float size, bool anchorToHand)
        {
            string key = Key(stack, voxels, size, anchorToHand);
            if (key == null)
            {
                // 键都建不出来 = 体素/打包无效，上层一定退回原版长方体，这里必须留痕
                Diag.Log(capi, "mesh-nokey-" + (stack?.Collectible?.Code?.Path ?? "?"),
                    "算不出网格键（体素无效），退回原版");
                return null;
            }
            return ObjectCacheUtil.GetOrCreate(capi, key + "-ref", () =>
            {
                MeshData data = BuildRaw(capi, stack, voxels, size, anchorToHand);
                Diag.Log(capi, "mesh-" + (data == null ? "fail" : "ok") + "-" + (stack?.Collectible?.Code?.Path ?? "?"),
                    key + " verts=" + (data?.VerticesCount ?? 0));
                return data == null ? null : capi.Render.UploadMultiTextureMesh(data);
            });
        }

        /// <summary>
        /// 钢桩砧上工件用的网格：统一成"打包坐标"——长度永远沿本地 X（0..Len/16）、
        /// 底面从 y=0.625 起、宽度沿 Z（0..Wid/16）。不按原始体素轴转回去，也不做包围盒平移，
        /// 这样不管胚料原来是沿 X 还是沿 Z 长的，砧上的朝向/中心/弯折折线都按同一套本地坐标算。
        /// </summary>
        public static MeshData BuildStakeRaw(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels)
        {
            if (capi == null || stack == null || voxels == null) return null;
            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), 1f, false);
            if (!p.Valid) return null;
            return BuildBlade(capi, stack, voxels, p, true, false);
        }

        /// <summary>钢桩砧渲染用：上传成 GPU 网格并按 Key（+stake 后缀）缓存。</summary>
        public static MultiTextureMeshRef GetStakeRenderRef(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels)
        {
            string key = Key(stack, voxels, 1f, false);
            if (key == null) return null;
            return ObjectCacheUtil.GetOrCreate(capi, key + "-stake", () =>
            {
                MeshData data = BuildStakeRaw(capi, stack, voxels);
                return data == null ? null : capi.Render.UploadMultiTextureMesh(data);
            });
        }

        /// <summary>
        /// 工具架 / 地面 / 书架里交给原版网格化流程的"隐形占位网格"：
        /// 只有一个零面积四边形，画不出任何像素，但结构完整（原版的 Clone/变换/入池都不会炸）。
        /// 真正的武器网格由 <see cref="PlacedWeaponRenderer"/> 用和手持同一份 GPU 网格直接画。
        /// </summary>
        public static MeshData BuildInvisiblePlaceholder(ICoreClientAPI capi, ItemStack stack)
        {
            MeshData m = new MeshData(4, 6, false, true, true, true);
            m.XyzFaces = new byte[1];
            m.XyzFacesCount = 1;
            m.ClimateColorMapIds = new byte[4];
            m.SeasonColorMapIds = new byte[4];
            m.FrostableBits = new bool[4];
            m.RenderPassesAndExtraBits = new short[4];

            m.VerticesCount = 4;
            m.IndicesCount = 6;
            m.Indices[0] = 0; m.Indices[1] = 1; m.Indices[2] = 2;
            m.Indices[3] = 0; m.Indices[4] = 2; m.Indices[5] = 3;
            for (int i = 0; i < 4; i++)
            {
                m.xyz[i * 3] = 0f; m.xyz[i * 3 + 1] = 0f; m.xyz[i * 3 + 2] = 0f;
                m.Flags[i] = VertexFlags.PackNormal(0f, 1f, 0f);
                m.Rgba[i * 4] = 255; m.Rgba[i * 4 + 1] = 255; m.Rgba[i * 4 + 2] = 255; m.Rgba[i * 4 + 3] = 255;
            }

            int texId = 0;
            try
            {
                TextureAtlasPosition tp = WeaponGeometry.AtlasPosition(capi, stack);
                if (tp != null) texId = tp.atlasTextureId;
            }
            catch (Exception ex)
            {
                // 取不到图集坐标就交出一份没有贴图的占位网格（画不出像素），以前这里完全无声
                Diag.Log(capi, "placeholder-atlas", "占位网格取图集坐标失败：" + ex.Message);
            }

            if (texId <= 0) return m;

            m.TextureIds = new[] { texId };
            m.TextureIndices = new byte[1];
            m.TextureIndices[0] = 0;
            m.TextureIndicesCount = 1;
            return m;
        }

        /// <summary>
        /// 工具架 / 地面 / 书架用：克隆原始网格，补齐地形网格化需要的逐顶点数组，
        /// 再按所在方块实体烘焙摆放姿态。
        /// </summary>
        public static MeshData BuildContained(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels,
            ITextureAtlasAPI targetAtlas, BlockPos atBlockPos)
        {
            if (capi == null || stack == null || voxels == null) return null;

            MeshData cached = GetRaw(capi, stack, voxels);
            if (cached == null) return null;

            MeshData m = cached.Clone();

            // 工具架 / 地面走的是地形网格化（JsonTesselator），它按面查 TextureIds[TextureIndices[面号]]；
            // 胚料网格只塞了 TextureIds、没有逐面索引，必须补齐，而且用目标图集重新取一次贴图号
            try
            {
                int id = -1;
                string metal = stack.Collectible?.Variant?["metal"] ?? "iron";
                TextureAtlasPosition tp = targetAtlas?[new AssetLocation("game:block/metal/ingot/" + metal)];
                if (tp != null) id = tp.atlasTextureId;
                else if (m.TextureIds != null && m.TextureIds.Length > 0) id = m.TextureIds[0];

                if (id >= 0)
                {
                    int faceCount = (m.XyzFaces != null && m.XyzFacesCount > 0) ? m.XyzFacesCount : m.VerticesCount / 4;
                    // 刀身和刃面在方块图集的不同页里，逐面索引（TextureIndices）必须原样保留，
                    // 之前这里按"长度 < VerticesCount"判断，把每面 1 字节的索引误当成不够长而清零，
                    // 结果刃面全被指到刀身那一页，摆放时刃面贴图就花了。
                    if (m.TextureIds == null || m.TextureIds.Length == 0)
                    {
                        m.TextureIds = new[] { id };
                        m.TextureIndices = new byte[faceCount];
                        m.TextureIndicesCount = faceCount;
                    }
                    else if (m.TextureIndices == null || m.TextureIndices.Length < faceCount)
                    {
                        var idx = new byte[faceCount];
                        if (m.TextureIndices != null)
                            Array.Copy(m.TextureIndices, idx, Math.Min(m.TextureIndices.Length, faceCount));
                        m.TextureIndices = idx;
                        m.TextureIndicesCount = faceCount;
                    }
                    else if (m.TextureIndicesCount < faceCount)
                    {
                        m.TextureIndicesCount = faceCount;
                    }
                }

                // 地形网格化后面还要按面读这些逐顶点数组，胚料网格里没有，全部补齐
                int n = m.VerticesCount;
                if (m.ClimateColorMapIds == null || m.ClimateColorMapIds.Length < n) m.ClimateColorMapIds = new byte[n];
                if (m.SeasonColorMapIds == null || m.SeasonColorMapIds.Length < n) m.SeasonColorMapIds = new byte[n];
                if (m.FrostableBits == null || m.FrostableBits.Length < n) m.FrostableBits = new bool[n];
                if (m.RenderPassesAndExtraBits == null || m.RenderPassesAndExtraBits.Length < n) m.RenderPassesAndExtraBits = new short[n];
                if (m.Flags == null || m.Flags.Length < n) m.Flags = new int[n];
                if (m.Rgba == null || m.Rgba.Length < n * 4) { m.Rgba = new byte[n * 4]; for (int i = 0; i < m.Rgba.Length; i++) m.Rgba[i] = 255; }

                // 摆放姿态由我们自己烘进网格：物品模板上的四个变换键已经全部写成单位变换，
                // 这样每把刀可以有自己的姿态，互不干扰，也不会碰到原版物品
                WeaponPoseKind kind = ItemForgedWeapon.KindAt(capi.World, atBlockPos);
                int len = LengthOf(stack, voxels);
                m.ModelTransform(ItemForgedWeapon.PoseTransform(stack, kind, len));
            }
            catch (Exception e)
            {
                capi.Logger.Warning("[freeforge] 摆放网格补齐失败: " + e);
            }
            return m;
        }
    }
}
