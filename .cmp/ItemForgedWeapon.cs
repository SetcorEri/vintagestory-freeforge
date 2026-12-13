using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Freeforge
{
    /// <summary>
    /// 成品武器：外观用锻造出的体素重建，但按原版短剑 (blade-arming) 的坐标约定摆放：
    /// 刀柄在 X 负端、剑身沿 X 轴、宽度沿 Z、厚度沿 Y，整体长度对到原版包围盒，
    /// 这样原版的手持 / 地面 / 工具架变换、OBB 挥砍判定都能直接套用。
    /// 同时实现 IContainedMeshSource，让工具架和地面摆放也用同一份体素网格
    /// （原版这两条路径会先查这个接口，查不到才回退到 shape 模型）。
    /// </summary>
    public class ItemForgedWeapon : Item, IContainedMeshSource
    {
        /// <summary>刀柄端判反时用 /freeforge flip 就地翻转，不用重编译。</summary>
        public const string FlipAttr = "forgeFlip";

        /// <summary>整体大小，用 /freeforge size 0.8 这类命令就地调，不用重编译。</summary>
        public const string SizeAttr = "forgeSize";
        public const float DefaultSizeFactor = 0.6f;

        /// <summary>手持时额外的手部偏移（在手上空间里的位移），/freeforge hand 调。</summary>
        public const string HandXAttr = "handX";
        public const string HandYAttr = "handY";
        public const string HandZAttr = "handZ";

        // 摆放姿态：只存在这一把武器自己的属性里，绝不动物品模板，所以不会影响别的武器
        public const string RackXAttr = "rackX";
        public const string RackYAttr = "rackY";
        public const string RackZAttr = "rackZ";
        public const string RackScaleAttr = "rackScale";

        public const string ShelfXAttr = "shelfX";
        public const string ShelfYAttr = "shelfY";
        public const string ShelfZAttr = "shelfZ";

        public const string GroundXAttr = "groundX";
        public const string GroundYAttr = "groundY";
        public const string GroundZAttr = "groundZ";
        public const string GroundOriginAttr = "groundOx";

        /// <summary>实测调好的手持偏移，作为新武器的默认值（在 /freeforge hand 基础上等于默认 0）。</summary>
        public const float DefaultHandX = -0.5f;
        public const float DefaultHandY = 0.3f;
        public const float DefaultHandZ = -0.04f;

        /// <summary>旋转枢轴（网格坐标），把枢轴放到刀柄端，挥砍就会绕握点转，/freeforge pivot 调。</summary>
        public const string PivotXAttr = "pivotX";
        public const string PivotYAttr = "pivotY";
        public const string PivotZAttr = "pivotZ";

        // 原版短剑 arming.json 的包围盒（单位：格，像素坐标 /16）
        private const float TargetXMin = -0.5f;       // 刀柄端
        private const float TargetXMax = 1.03125f;    // 刀尖
        private const float TargetYMin = -0.046875f;
        private const float TargetYMax = 0.115625f;
        private const float TargetZMin = -0.09375f;
        private const float TargetZMax = 0.34375f;
        private const float TargetLen = TargetXMax - TargetXMin;
        private const float TargetYC = (TargetYMin + TargetYMax) * 0.5f;
        private const float TargetZC = (TargetZMin + TargetZMax) * 0.5f;

        /// <summary>客户端 API，供 IContainedMeshSource 使用（由 ForgeDemoClient 赋值）。</summary>
        public static ICoreClientAPI ClientApi;

        private static readonly HashSet<string> loggedTargets = new HashSet<string>();

        public override void OnBeforeRender(ICoreClientAPI capi, ItemStack itemstack, EnumItemRenderTarget target, ref ItemRenderInfo renderinfo)
        {
            try
            {
                LogTransformOnce(capi, itemstack, target, renderinfo);

                if (target == EnumItemRenderTarget.HandTp)
                {
                    // 手持姿态读这把武器自己的属性，没调过就用 WeaponPose 里的默认值
                    renderinfo.Transform = HandTransform(itemstack);
                }
                else if (target == EnumItemRenderTarget.Gui)
                {
                    // 物品标图标：在原版 gui 变换上叠加 /freeforge gui 调的位移和缩放，
                    // 让整把武器在格子里居中（锻造网格比原版短剑短，原版数值会偏下）
                    ModelTransform g = renderinfo.Transform;
                    if (g != null)
                    {
                        ModelTransform o = new ModelTransform();
                        o.Translation.Set(g.Translation.X + WeaponPose.Cfg.GuiX,
                            g.Translation.Y + WeaponPose.Cfg.GuiY,
                            g.Translation.Z + WeaponPose.Cfg.GuiZ);
                        o.Rotation.Set(g.Rotation.X, g.Rotation.Y, g.Rotation.Z);
                        o.Origin.Set(g.Origin.X, g.Origin.Y, g.Origin.Z);
                        o.ScaleXYZ.Set(g.ScaleXYZ.X * WeaponPose.Cfg.GuiScale,
                            g.ScaleXYZ.Y * WeaponPose.Cfg.GuiScale,
                            g.ScaleXYZ.Z * WeaponPose.Cfg.GuiScale);
                        renderinfo.Transform = o;
                    }
                }

                byte[,,] voxels = ItemWorkItem.GetVoxels(itemstack);
                if (voxels != null)
                {
                    string key = MeshKey(itemstack, voxels);
                    MultiTextureMeshRef meshRef = ObjectCacheUtil.GetOrCreate(capi, key + "-ref", () =>
                    {
                        MeshData data = BuildMesh(capi, itemstack, voxels);
                        return data == null ? null : capi.Render.UploadMultiTextureMesh(data);
                    });
                    if (meshRef != null) renderinfo.ModelRef = meshRef;
                }
            }
            catch (Exception e)
            {
                capi.Logger.Warning("[freeforge] 成品武器网格生成失败: " + e);
            }

            base.OnBeforeRender(capi, itemstack, target, ref renderinfo);
        }

        #region IContainedMeshSource（工具架 / 地面摆放）

        /// <summary>手持变换：读这把武器自己的 handX/Y/Z，没有就用默认值。</summary>
        public static ModelTransform HandTransform(ItemStack stack)
        {
            float hx = stack.Attributes.GetFloat(HandXAttr, WeaponPose.Cfg.HandX);
            float hy = stack.Attributes.GetFloat(HandYAttr, WeaponPose.Cfg.HandY);
            float hz = stack.Attributes.GetFloat(HandZAttr, WeaponPose.Cfg.HandZ);

            ModelTransform t = new ModelTransform().EnsureDefaultValues();
            t.Translation.Set(-0.93f + hx, 0.03f + hy, -0.5f + hz);
            t.Rotation.Set(90f, 0f, 0f);
            t.Origin.Set(0.5f, 0f, 0.5f);
            t.ScaleXYZ.Set(1f, 1f, 1f);
            return t;
        }

        /// <summary>摆放变换：每把武器自己的属性优先，没有就回到全局默认值。</summary>
        public static ModelTransform PoseTransform(ItemStack stack, WeaponPoseKind kind)
        {
            ModelTransform t = new ModelTransform().EnsureDefaultValues();
            float scale = WeaponPose.Cfg.RackScale;

            switch (kind)
            {
                case WeaponPoseKind.Rack:
                    t.Translation.Set(
                        stack.Attributes.GetFloat(RackXAttr, WeaponPose.Cfg.RackX),
                        stack.Attributes.GetFloat(RackYAttr, WeaponPose.Cfg.RackY),
                        stack.Attributes.GetFloat(RackZAttr, WeaponPose.Cfg.RackZ));
                    t.Rotation.Set(0f, 180f, 1f);
                    scale = stack.Attributes.GetFloat(RackScaleAttr, WeaponPose.Cfg.RackScale);
                    t.ScaleXYZ.Set(scale, scale, scale);
                    t.Origin.Set(0.5f, 0.5f, 0.5f);
                    break;

                case WeaponPoseKind.Shelf:
                    t.Translation.Set(
                        stack.Attributes.GetFloat(ShelfXAttr, WeaponPose.Cfg.ShelfX),
                        stack.Attributes.GetFloat(ShelfYAttr, WeaponPose.Cfg.ShelfY),
                        stack.Attributes.GetFloat(ShelfZAttr, WeaponPose.Cfg.ShelfZ));
                    t.Rotation.Set(0f, 180f, 1f);
                    t.ScaleXYZ.Set(scale, scale, scale);
                    t.Origin.Set(0.5f, 0.5f, 0.5f);
                    break;

                default:
                    t.Translation.Set(
                        stack.Attributes.GetFloat(GroundXAttr, WeaponPose.Cfg.GroundX),
                        stack.Attributes.GetFloat(GroundYAttr, WeaponPose.Cfg.GroundY),
                        stack.Attributes.GetFloat(GroundZAttr, WeaponPose.Cfg.GroundZ));
                    t.Rotation.Set(41f, 90f, -87f);
                    t.Origin.Set(stack.Attributes.GetFloat(GroundOriginAttr, WeaponPose.Cfg.GroundOriginX), 0f, 0.5f);
                    t.ScaleXYZ.Set(1f, 1f, 1f);
                    break;
            }

            return t;
        }

        /// <summary>看这个坐标上是什么方块实体，决定该用哪一套摆放姿态。</summary>
        public static WeaponPoseKind KindAt(IClientWorldAccessor world, BlockPos pos)
        {
            if (pos == null || world?.BlockAccessor == null) return WeaponPoseKind.Ground;
            BlockEntity be = world.BlockAccessor.GetBlockEntity(pos);
            if (be is BlockEntityToolrack) return WeaponPoseKind.Rack;
            if (be is BlockEntityBookshelf) return WeaponPoseKind.Shelf;
            return WeaponPoseKind.Ground;
        }

        private static bool DebugOn()
        {
            try { return WeaponPose.Cfg != null && WeaponPose.Cfg.Debug; }
            catch { return true; }
        }

        public MeshData GenMesh(ItemSlot slot, ITextureAtlasAPI targetAtlas, BlockPos atBlockPos)
        {
            ICoreClientAPI capi = ClientApi;
            if (capi == null || slot?.Itemstack == null) return null;

            byte[,,] voxels = ItemWorkItem.GetVoxels(slot.Itemstack);
            if (voxels == null) return null;

            string key = MeshKey(slot.Itemstack, voxels);
            MeshData cached = ObjectCacheUtil.GetOrCreate(capi, key + "-data", () => BuildMesh(capi, slot.Itemstack, voxels));
            if (cached == null) return null;

            MeshData m = cached.Clone();
            // 工具架 / 地面走的是地形网格化（JsonTesselator），它按面查 TextureIds[TextureIndices[面号]]；
            // 胚料网格只塞了 TextureIds、没有逐面索引，必须补齐，而且用目标图集重新取一次贴图号
            try
            {
                int id = -1;
                string metal = slot.Itemstack.Collectible.Variant?["metal"] ?? "iron";
                TextureAtlasPosition tp = targetAtlas?[new AssetLocation("game:block/metal/ingot/" + metal)];
                if (tp != null) id = tp.atlasTextureId;
                else if (m.TextureIds != null && m.TextureIds.Length > 0) id = m.TextureIds[0];

                if (id >= 0)
                {
                    m.TextureIds = new[] { id };
                    m.TextureIndices = new byte[m.VerticesCount];
                    m.TextureIndicesCount = m.VerticesCount;
                }

                // 地形网格化后面还要按面读这些逐顶点数组，胚料网格里没有，全部补齐
                int n = m.VerticesCount;
                if (m.ClimateColorMapIds == null || m.ClimateColorMapIds.Length < n) m.ClimateColorMapIds = new byte[n];
                if (m.SeasonColorMapIds == null || m.SeasonColorMapIds.Length < n) m.SeasonColorMapIds = new byte[n];
                if (m.FrostableBits == null || m.FrostableBits.Length < n) m.FrostableBits = new bool[n];
                if (m.RenderPassesAndExtraBits == null || m.RenderPassesAndExtraBits.Length < n) m.RenderPassesAndExtraBits = new short[n];
                if (m.Flags == null || m.Flags.Length < n) m.Flags = new int[n];
                if (m.Rgba == null || m.Rgba.Length < n * 4) { m.Rgba = new byte[n * 4]; for (int i = 0; i < m.Rgba.Length; i++) m.Rgba[i] = 255; }

                if (loggedTargets.Add("contained-" + key))
                {
                    ClientApi?.Logger.Debug("[freeforge] 摆放网格 {0} 顶点={1} 贴图号={2} 索引数组={3} 面数据={4} 气候色={5} 季节色={6} 霜={7}",
                        key, m.VerticesCount, id, m.TextureIndices?.Length ?? -1, m.XyzFacesCount,
                        m.ClimateColorMapIds?.Length ?? -1, m.SeasonColorMapIds?.Length ?? -1, m.FrostableBits?.Length ?? -1);
                }

                // 摆放姿态由我们自己烘进网格：物品模板上的四个变换键已经全部写成单位变换，
                // 这样每把刀可以有自己的姿态，互不干扰，也不会碰到原版物品
                WeaponPoseKind kind = KindAt(capi.World, atBlockPos);
                if (DebugOn())
                {
                    string beName = "(无)";
                    try
                    {
                        if (atBlockPos != null)
                        {
                            BlockEntity be = capi.World?.BlockAccessor?.GetBlockEntity(atBlockPos);
                            beName = be == null ? "(空)" : be.GetType().Name;
                        }
                    }
                    catch { }
                    ClientApi?.Logger.Debug("[freeforge] 摆放网格 kind={0} pos={1} 方块实体={2}", kind, atBlockPos, beName);
                }
                m.ModelTransform(PoseTransform(slot.Itemstack, kind));
            }
            catch (Exception e)
            {
                ClientApi?.Logger.Warning("[freeforge] 工具架/地面贴图索引补齐失败: " + e.Message);
            }
            return m;
        }

        public string GetMeshCacheKey(ItemSlot slot)
        {
            if (slot?.Itemstack == null) return null;
            byte[,,] voxels = ItemWorkItem.GetVoxels(slot.Itemstack);
            if (voxels == null) return null;
            // 每把武器的姿态可能不一样，缓存键必须带上姿态数值，否则同一种金属的两把刀会共用一份网格
            return MeshKey(slot.Itemstack, voxels) + "-" + PoseSig(slot.Itemstack);
        }

        private static string PoseSig(ItemStack stack)
        {
            return string.Format("r{0:0.###},{1:0.###},{2:0.###},{3:0.###}-s{4:0.###},{5:0.###},{6:0.###}-g{7:0.###},{8:0.###},{9:0.###},{10:0.###}",
                stack.Attributes.GetFloat(RackXAttr, WeaponPose.Cfg.RackX),
                stack.Attributes.GetFloat(RackYAttr, WeaponPose.Cfg.RackY),
                stack.Attributes.GetFloat(RackZAttr, WeaponPose.Cfg.RackZ),
                stack.Attributes.GetFloat(RackScaleAttr, WeaponPose.Cfg.RackScale),
                stack.Attributes.GetFloat(ShelfXAttr, WeaponPose.Cfg.ShelfX),
                stack.Attributes.GetFloat(ShelfYAttr, WeaponPose.Cfg.ShelfY),
                stack.Attributes.GetFloat(ShelfZAttr, WeaponPose.Cfg.ShelfZ),
                stack.Attributes.GetFloat(GroundXAttr, WeaponPose.Cfg.GroundX),
                stack.Attributes.GetFloat(GroundYAttr, WeaponPose.Cfg.GroundY),
                stack.Attributes.GetFloat(GroundZAttr, WeaponPose.Cfg.GroundZ),
                stack.Attributes.GetFloat(GroundOriginAttr, WeaponPose.Cfg.GroundOriginX));
        }

        #endregion

        private static string MeshKey(ItemStack stack, byte[,,] voxels)
        {
            string metal = stack.Collectible.Variant?["metal"] ?? "unknown";
            int flip = stack.Attributes.GetInt(FlipAttr, 0);
            float size = stack.Attributes.GetFloat(SizeAttr, DefaultSizeFactor);
            return string.Format("freeforgeforgedblade-{0}-{1}-f{2}-s{3:0.###}", metal, VoxelHash(voxels), flip, size);
        }

        private static void LogTransformOnce(ICoreClientAPI capi, ItemStack stack, EnumItemRenderTarget target, ItemRenderInfo ri)
        {
            string tag = (stack.Collectible.Code?.ToString() ?? "?") + "-" + target;
            if (!loggedTargets.Add(tag)) return;

            ModelTransform t = ri.Transform;
            if (t == null) { capi.Logger.Debug("[freeforge] {0} transform=null", tag); return; }
            capi.Logger.Debug("[freeforge] {0} transform t={1},{2},{3} r={4},{5},{6} o={7},{8},{9} s={10}",
                tag,
                t.Translation.X, t.Translation.Y, t.Translation.Z,
                t.Rotation.X, t.Rotation.Y, t.Rotation.Z,
                t.Origin.X, t.Origin.Y, t.Origin.Z,
                t.ScaleXYZ.X);
        }

        private static int[] Bounds(byte[,,] v)
        {
            int dimX = v.GetLength(0), dimY = v.GetLength(1), dimZ = v.GetLength(2);
            int minX = dimX, maxX = -1, minY = dimY, maxY = -1, minZ = dimZ, maxZ = -1;
            for (int x = 0; x < dimX; x++)
            for (int y = 0; y < dimY; y++)
            for (int z = 0; z < dimZ; z++)
            {
                if (v[x, y, z] == 0) continue;
                if (x < minX) minX = x; if (x > maxX) maxX = x;
                if (y < minY) minY = y; if (y > maxY) maxY = y;
                if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
            }
            return new[] { minX, maxX, minY, maxY, minZ, maxZ };
        }

        /// <summary>沿长度轴统计两端两层的实体体素数量，用来判断哪一端是刀柄。</summary>
        private static int EndWeight(byte[,,] v, bool lengthZ, bool atMaxEnd, int minX, int maxX, int minZ, int maxZ)
        {
            int count = 0;
            int dimY = v.GetLength(1);
            if (lengthZ)
            {
                int from = atMaxEnd ? Math.Max(minZ, maxZ - 1) : minZ;
                int to = atMaxEnd ? maxZ : Math.Min(maxZ, minZ + 1);
                for (int z = from; z <= to; z++)
                for (int x = minX; x <= maxX; x++)
                for (int y = 0; y < dimY; y++)
                    if (v[x, y, z] != 0) count++;
            }
            else
            {
                int from = atMaxEnd ? Math.Max(minX, maxX - 1) : minX;
                int to = atMaxEnd ? maxX : Math.Min(maxX, minX + 1);
                for (int x = from; x <= to; x++)
                for (int z = minZ; z <= maxZ; z++)
                for (int y = 0; y < dimY; y++)
                    if (v[x, y, z] != 0) count++;
            }
            return count;
        }

        private static MeshData BuildMesh(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels)
        {
            int[] b = Bounds(voxels);
            int minX = b[0], maxX = b[1], minY = b[2], maxY = b[3], minZ = b[4], maxZ = b[5];
            if (maxX < 0 || maxZ < 0 || maxY < 0) return null;

            int dimY = voxels.GetLength(1);
            int dimX = voxels.GetLength(0);
            int dimZ = voxels.GetLength(2);

            // 长度轴：x / z 谁更长就用谁
            bool lengthZ = (maxZ - minZ) >= (maxX - minX);

            // 刀柄端：刀尖那头敲得薄，所以端面体素少的那头当刀柄
            int wMin = EndWeight(voxels, lengthZ, false, minX, maxX, minZ, maxZ);
            int wMax = EndWeight(voxels, lengthZ, true, minX, maxX, minZ, maxZ);
            bool gripAtMaxEnd = wMax < wMin;
            if (wMin == wMax) gripAtMaxEnd = false;
            if (stack.Attributes.GetInt(FlipAttr, 0) != 0) gripAtMaxEnd = !gripAtMaxEnd;

            // 重排体素：长度 -> x'（刀柄端落在 0），宽度 -> z'，厚度保持 y
            byte[,,] packed = new byte[dimX, dimY, dimZ];
            for (int x = 0; x < dimX; x++)
            for (int y = 0; y < dimY; y++)
            for (int z = 0; z < dimZ; z++)
            {
                if (voxels[x, y, z] == 0) continue;
                if (lengthZ)
                {
                    packed[gripAtMaxEnd ? (maxZ - z) : (z - minZ), y, x - minX] = voxels[x, y, z];
                }
                else
                {
                    packed[gripAtMaxEnd ? (maxX - x) : (x - minX), y, z - minZ] = voxels[x, y, z];
                }
            }

            int len = lengthZ ? (maxZ - minZ + 1) : (maxX - minX + 1);
            int wid = lengthZ ? (maxX - minX + 1) : (maxZ - minZ + 1);
            int thk = maxY - minY + 1;

            MeshData mesh = ItemWorkItem.GenMesh(capi, stack, packed);
            if (mesh == null) return null;

            // ItemWorkItem.GenMesh 的坐标约定是死的：每个体素占 1/16 格，
            //   x 从 0 起、z 从 0 起、y 从 0.625 起（y 是厚度方向）
            // 所以这里不量包围盒，直接按体素下标算源范围。
            // 之前靠 GetXyz() 量包围盒，网格里混着构造时预分配的 (0,0,0) 顶点，
            // 量出来的 y 最小值是 0（不是 0.625），"111" 这种厚坯就被顶偏了半格多，
            // 手持/地面/工具架三态一起错位，挂工具架上还会被塞进方块里看不见。
            float srcLen = len / 16f;
            if (srcLen <= 0.0001f) return null;

            float s = TargetLen / srcLen;
            float size = stack.Attributes.GetFloat(SizeAttr, DefaultSizeFactor);
            if (size < 0.3f) size = 0.3f;
            if (size > 1.5f) size = 1.5f;
            s *= size;
            // Scale(f,f,f) 是绕网格 BlockCenter(0.5,0.5,0.5) 缩放的，必须显式指定绕原点缩放
            mesh.Scale(new Vec3f(0f, 0f, 0f), s, s, s);

            float sy0 = 0.625f + minY / 16f;
            float sy1 = 0.625f + (maxY + 1) / 16f;
            float sz0 = 0f;
            float sz1 = wid / 16f;

            mesh.Translate(
                TargetXMin,
                TargetYC - (sy0 + sy1) * 0.5f * s,
                TargetZC - (sz0 + sz1) * 0.5f * s);

            LogBounds(capi, string.Format("len={0} wid={1} thk={2} axis={3} gripAtMax={4} scale={5:0.###} 源=x[0,{6:0.###}] y[{7:0.###},{8:0.###}] z[0,{9:0.###}]",
                len, wid, thk, lengthZ ? "z" : "x", gripAtMaxEnd, s, len / 16f, sy0, sy1, wid / 16f), mesh);
            return mesh;
        }

        private static float[] BoundsOf(MeshData mesh)
        {
            try
            {
                float[] xyz = mesh.GetXyz();
                if (xyz == null || xyz.Length < 3) return null;
                float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
                for (int i = 0; i + 2 < xyz.Length; i += 3)
                {
                    if (xyz[i] < x0) x0 = xyz[i]; if (xyz[i] > x1) x1 = xyz[i];
                    if (xyz[i + 1] < y0) y0 = xyz[i + 1]; if (xyz[i + 1] > y1) y1 = xyz[i + 1];
                    if (xyz[i + 2] < z0) z0 = xyz[i + 2]; if (xyz[i + 2] > z1) z1 = xyz[i + 2];
                }
                return new[] { x0, x1, y0, y1, z0, z1 };
            }
            catch
            {
                return null;
            }
        }

        private static void LogBounds(ICoreClientAPI capi, string tag, MeshData mesh)
        {
            try
            {
                float[] xyz = mesh.GetXyz();
                if (xyz == null || xyz.Length < 3) return;
                float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
                for (int i = 0; i + 2 < xyz.Length; i += 3)
                {
                    if (xyz[i] < x0) x0 = xyz[i]; if (xyz[i] > x1) x1 = xyz[i];
                    if (xyz[i + 1] < y0) y0 = xyz[i + 1]; if (xyz[i + 1] > y1) y1 = xyz[i + 1];
                    if (xyz[i + 2] < z0) z0 = xyz[i + 2]; if (xyz[i + 2] > z1) z1 = xyz[i + 2];
                }
                capi.Logger.Debug("[freeforge] forged blade mesh {0} => x[{1:0.###},{2:0.###}] y[{3:0.###},{4:0.###}] z[{5:0.###},{6:0.###}]",
                    tag, x0, x1, y0, y1, z0, z1);
            }
            catch (Exception e)
            {
                capi.Logger.Warning("[freeforge] 记录网格包围盒失败: " + e.Message);
            }
        }

        private static long VoxelHash(byte[,,] voxels)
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
    }
}
