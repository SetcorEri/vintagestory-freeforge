using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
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
        /// <summary>
        /// 整体大小。1 体素 = 1/16 格，锻多少格就多长，size 只是整体倍率。
        /// 默认 1.5：满格（16 体素）锻出来的刀约 1.5 格，和原版短剑 1.53 格基本一致；
        /// 锻得短的刀自然就短，不再被归一化拉成同一个长度。
        /// </summary>
        public const float DefaultSizeFactor = 1.5f;

        /// <summary>手持时额外的手部偏移（在手上空间里的位移），/freeforge hand 调。</summary>
        public const string HandXAttr = "handX";
        public const string HandYAttr = "handY";
        public const string HandZAttr = "handZ";

        /// <summary>手持姿态的额外旋转（度），叠加在固定的 90° 基础倾角上，/freeforge handrot 或姿态面板调。</summary>
        public const string HandRotXAttr = "handRotX";
        public const string HandRotYAttr = "handRotY";
        public const string HandRotZAttr = "handRotZ";

        /// <summary>手持镜像：左右（沿 X 轴翻转）、上下（沿 Y 轴翻转），只存在这一把武器自己的属性里。</summary>
        public const string HandFlipXAttr = "handFlipX";
        public const string HandFlipYAttr = "handFlipY";

        // 摆放姿态：只存在这一把武器自己的属性里，绝不动物品模板，所以不会影响别的武器
        public const string RackXAttr = "rackX";
        public const string RackYAttr = "rackY";
        public const string RackZAttr = "rackZ";
        public const string RackScaleAttr = "rackScale";
        /// <summary>工具架上的旋转角（度）：以前是写死的 0/180/1，现在跟位移一样可调。</summary>
        public const string RackRotXAttr = "rackRotX";
        public const string RackRotYAttr = "rackRotY";
        public const string RackRotZAttr = "rackRotZ";

        public const string ShelfXAttr = "shelfX";
        public const string ShelfYAttr = "shelfY";
        public const string ShelfZAttr = "shelfZ";
        /// <summary>书架上的旋转角（度）：同上，可调。</summary>
        public const string ShelfRotXAttr = "shelfRotX";
        public const string ShelfRotYAttr = "shelfRotY";
        public const string ShelfRotZAttr = "shelfRotZ";

        public const string GroundXAttr = "groundX";
        public const string GroundYAttr = "groundY";
        public const string GroundZAttr = "groundZ";
        public const string GroundOriginAttr = "groundOx";

        /// <summary>地面摆放的倾斜角（度），UI 里调，每把武器各自记。</summary>
        public const string GroundRotXAttr = "groundRotX";
        public const string GroundRotYAttr = "groundRotY";
        public const string GroundRotZAttr = "groundRotZ";

        /// <summary>实测调好的手持偏移，作为新武器的默认值（在 /freeforge hand 基础上等于默认 0）。</summary>
        public const float DefaultHandX = -0.5f;
        public const float DefaultHandY = -1.1f;
        public const float DefaultHandZ = -0.04f;

        /// <summary>旋转枢轴（网格坐标），把枢轴放到刀柄端，挥砍就会绕握点转，/freeforge pivot 调。</summary>
        public const string PivotXAttr = "pivotX";
        public const string PivotYAttr = "pivotY";
        public const string PivotZAttr = "pivotZ";

        // 原版短剑 arming.json 的包围盒（单位：格，像素坐标 /16）
        private const float TargetXMin = -0.5f;       // 刀柄端（握点，长度从这里往 +X 长）
        private const float TargetYMin = -0.046875f;
        private const float TargetYMax = 0.115625f;
        private const float TargetZMin = -0.09375f;
        private const float TargetZMax = 0.34375f;
        private const float TargetYC = (TargetYMin + TargetYMax) * 0.5f;
        private const float TargetZC = (TargetZMin + TargetZMax) * 0.5f;

        /// <summary>客户端 API，供 IContainedMeshSource 使用（由 ForgeDemoClient 赋值）。</summary>
        public static ICoreClientAPI ClientApi;

        /// <summary>
        /// 弯折自检：把"数据里到底弯没弯"和"待锻打队列剩几段"打一行日志。
        /// 手上看着弯、但这里 lab=0 且 pending=0，说明网格是旧缓存，不是数据弯。
        /// </summary>
        private static void LogBendState(ICoreClientAPI capi, ItemStack stack)
        {
            try
            {
                System.Collections.Generic.List<WeaponSections.Sec> secs = WeaponSections.Load(stack);
                int bent = 0;
                float maxAbs = 0f;
                for (int i = 0; i < secs.Count; i++)
                {
                    float a = Math.Abs(secs[i].Angle);
                    if (a > 0.01f) bent++;
                    if (a > maxAbs) maxAbs = a;
                }
                int pending = WeaponBends.PendingCount(stack);
                int hits = stack.Attributes.GetInt(WeaponBends.HitsAttr, 0);
                string wood = stack.Attributes.GetString(HandleBonusApi.WoodAttr, null);
                string wrap = HandleBonusApi.WrapColorOf(stack);
                string key = "weapon-bend-" + secs.Count + "-" + bent + "-" + pending + "-" + hits
                             + "-" + (wood ?? "-") + "-" + (wrap ?? "-");
                Diag.Log(capi, key,
                    "生效分区 " + secs.Count + " 段（带角度 " + bent + "，最大 " + maxAbs.ToString("0.#")
                    + "°），待锻打 " + pending + " 段（已敲 " + hits + "），柄木 "
                    + (wood ?? "无记录") + "，裹布 " + (wrap ?? "无记录"));
            }
            catch (System.Exception e)
            {
                capi?.Logger?.Debug("[freeforge] 弯折自检失败：" + e.Message);
            }
        }

        public override void OnBeforeRender(ICoreClientAPI capi, ItemStack itemstack, EnumItemRenderTarget target, ref ItemRenderInfo renderinfo)
        {
            try
            {
                if (target == EnumItemRenderTarget.HandTp)
                {
                    Diag.Log(capi, "weapon-hand", "成品武器手持首帧");
                    LogBendState(capi, itemstack);
                    // 被钳子夹着（副手钳子 + 这件烧红）：变换由原版渲染器用 onTongTransform 覆盖，
                    // 这边只能保证网格是"原版物品坐标"那一份，塞手持变换等于白改
                    if (WeaponPose.Cfg.TongPose && WeaponMeshBuilder.IsTonged(capi, itemstack))
                    {
                        byte[,,] tv = WeaponMeshBuilder.VoxelsOf(itemstack);
                        if (tv != null)
                        {
                            MultiTextureMeshRef tongRef = WeaponMeshBuilder.GetRenderRef(capi, itemstack, tv,
                                WeaponMeshBuilder.BilletSize, false);
                            if (tongRef != null) renderinfo.ModelRef = tongRef;
                        }
                        base.OnBeforeRender(capi, itemstack, target, ref renderinfo);
                        return;
                    }

                    // 手持姿态读这把武器自己的属性，没调过就用 WeaponPose 里的默认值
                    renderinfo.Transform = HandTransform(itemstack);
                }
                else if (target == EnumItemRenderTarget.Gui)
                {
                    // 物品栏图标：在原版 gui 变换上叠加 /freeforge gui 调的位移和缩放，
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

                byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(itemstack);
                if (voxels != null)
                {
                    MultiTextureMeshRef meshRef = WeaponMeshBuilder.GetRenderRef(capi, itemstack, voxels);
                    if (meshRef != null) renderinfo.ModelRef = meshRef;
                }
            }
            catch (Exception e)
            {
                capi.Logger.Warning("[freeforge] 成品武器网格生成失败: " + e);
            }

            base.OnBeforeRender(capi, itemstack, target, ref renderinfo);

            if (target == EnumItemRenderTarget.HandTp && HandFlipped(itemstack))
            {
                // 镜像用负缩放实现，三角形绕序会翻转；关掉背面剔除免得模型缺面发虚
                renderinfo.CullFaces = false;
            }
        }

        #region IContainedMeshSource（工具架 / 地面摆放）

        // ---- 手持镜像：属性优先，没有属性就取全局默认（存为默认时一起存进配置） ----

        public static bool HandFlipXOf(ItemStack stack)
            => FlipOf(stack, HandFlipXAttr, WeaponPose.Cfg != null ? WeaponPose.Cfg.HandFlipX : WeaponPose.HandFlipXDefault);

        public static bool HandFlipYOf(ItemStack stack)
            => FlipOf(stack, HandFlipYAttr, WeaponPose.Cfg != null ? WeaponPose.Cfg.HandFlipY : WeaponPose.HandFlipYDefault);

        public static bool HandFlipped(ItemStack stack)
            => stack != null && (HandFlipXOf(stack) || HandFlipYOf(stack));

        private static bool FlipOf(ItemStack stack, string attr, float fallback)
        {
            if (stack?.Attributes == null) return fallback > 0.5f;
            return stack.Attributes.GetFloat(attr, fallback) > 0.5f;
        }

        /// <summary>手持变换：读这把武器自己的 handX/Y/Z 与 handRotX/Y/Z，没有就用默认值。</summary>
        public static ModelTransform HandTransform(ItemStack stack)
        {
            float hx = stack.Attributes.GetFloat(HandXAttr, WeaponPose.Cfg.HandX);
            float hy = stack.Attributes.GetFloat(HandYAttr, WeaponPose.Cfg.HandY);
            float hz = stack.Attributes.GetFloat(HandZAttr, WeaponPose.Cfg.HandZ);

            float rx = stack.Attributes.GetFloat(HandRotXAttr, WeaponPose.Cfg.HandRotX);
            float ry = stack.Attributes.GetFloat(HandRotYAttr, WeaponPose.Cfg.HandRotY);
            float rz = stack.Attributes.GetFloat(HandRotZAttr, WeaponPose.Cfg.HandRotZ);

            bool flipX = HandFlipXOf(stack);
            bool flipY = HandFlipYOf(stack);

            float tx = -0.93f + hx;
            float ty = 0.03f + hy;
            float tz = -0.5f + hz;

            if (flipX || flipY)
            {
                // 手持矩阵链：T(Origin)·S·T(t)·R·T(−Origin)。缩放排在旋转和位移之前生效，
                // 直接给 ScaleXYZ 取负会把整把刀甩到别处；这里以握点（模型坐标，网格已经把
                // 刀柄中点锚在 TargetXMin/YC/ZC）镜像后的位置为轴心补偿平移，手仍握在原位。
                const float ox = 0.5f, oy = 0f, oz = 0.5f;
                float k = (float)Math.PI / 180f;
                Matrixf rot = new Matrixf().Rotate((90f + rx) * k, ry * k, rz * k);
                Vec4f d = rot.TransformVector(new Vec4f(TargetXMin - ox, TargetYC - oy, TargetZC - oz, 0f));
                if (flipX) tx = -tx - 2f * d.X;
                if (flipY) ty = -ty - 2f * d.Y;
            }

            ModelTransform t = new ModelTransform().EnsureDefaultValues();
            t.Translation.Set(tx, ty, tz);
            // 90° 是刀身躺平的基准角；玩家的调整量加在它上面，不动刀柄落点
            t.Rotation.Set(90f + rx, ry, rz);
            t.Origin.Set(0.5f, 0f, 0.5f);
            t.ScaleXYZ.Set(flipX ? -1f : 1f, flipY ? -1f : 1f, 1f);
            return t;
        }

        /// <summary>
        /// 摆放变换：每把武器自己的属性优先，没有就回到全局默认值。
        /// <paramref name="lenVoxels"/> 是这把刀的体素长度：超过分界的按"长武器"那一套默认，
        /// 长刀摆地上要靠倾斜躲穿模，短刀用同一套会斜得不自然。
        /// </summary>
        public static ModelTransform PoseTransform(ItemStack stack, WeaponPoseKind kind, int lenVoxels = 0)
        {
            ModelTransform t = new ModelTransform().EnsureDefaultValues();
            WeaponPoseConfig cfg = WeaponPose.Cfg;
            bool isLong = lenVoxels > (cfg.LongLengthThreshold > 0 ? cfg.LongLengthThreshold : WeaponPose.LongLengthThresholdDefault);
            float scale = cfg.RackScale;

            switch (kind)
            {
                case WeaponPoseKind.Rack:
                    t.Translation.Set(
                        stack.Attributes.GetFloat(RackXAttr, isLong ? cfg.RackLongX : cfg.RackX),
                        stack.Attributes.GetFloat(RackYAttr, isLong ? cfg.RackLongY : cfg.RackY),
                        stack.Attributes.GetFloat(RackZAttr, isLong ? cfg.RackLongZ : cfg.RackZ));
                    t.Rotation.Set(
                        stack.Attributes.GetFloat(RackRotXAttr, cfg.RackRotX),
                        stack.Attributes.GetFloat(RackRotYAttr, cfg.RackRotY),
                        stack.Attributes.GetFloat(RackRotZAttr, cfg.RackRotZ));
                    scale = stack.Attributes.GetFloat(RackScaleAttr, isLong ? cfg.RackLongScale : cfg.RackScale);
                    t.ScaleXYZ.Set(scale, scale, scale);
                    t.Origin.Set(0.5f, 0.5f, 0.5f);
                    break;

                case WeaponPoseKind.Shelf:
                    // 长武器以前借的是工具架那套 RackLong*，两套数值一分开调就会互相带偏，
                    // 现在书架有自己的一档 ShelfLong*（默认值与书架短武器相同）。
                    t.Translation.Set(
                        stack.Attributes.GetFloat(ShelfXAttr, isLong ? cfg.ShelfLongX : cfg.ShelfX),
                        stack.Attributes.GetFloat(ShelfYAttr, isLong ? cfg.ShelfLongY : cfg.ShelfY),
                        stack.Attributes.GetFloat(ShelfZAttr, isLong ? cfg.ShelfLongZ : cfg.ShelfZ));
                    t.Rotation.Set(
                        stack.Attributes.GetFloat(ShelfRotXAttr, cfg.ShelfRotX),
                        stack.Attributes.GetFloat(ShelfRotYAttr, cfg.ShelfRotY),
                        stack.Attributes.GetFloat(ShelfRotZAttr, cfg.ShelfRotZ));
                    if (isLong) scale = cfg.ShelfLongScale;
                    t.ScaleXYZ.Set(scale, scale, scale);
                    t.Origin.Set(0.5f, 0.5f, 0.5f);
                    break;

                default:
                    t.Translation.Set(
                        stack.Attributes.GetFloat(GroundXAttr, isLong ? cfg.GroundLongX : cfg.GroundX),
                        stack.Attributes.GetFloat(GroundYAttr, isLong ? cfg.GroundLongY : cfg.GroundY),
                        stack.Attributes.GetFloat(GroundZAttr, isLong ? cfg.GroundLongZ : cfg.GroundZ));
                    t.Rotation.Set(
                        stack.Attributes.GetFloat(GroundRotXAttr, isLong ? cfg.GroundLongRotX : cfg.GroundRotX),
                        stack.Attributes.GetFloat(GroundRotYAttr, isLong ? cfg.GroundLongRotY : cfg.GroundRotY),
                        stack.Attributes.GetFloat(GroundRotZAttr, isLong ? cfg.GroundLongRotZ : cfg.GroundRotZ));
                    t.Origin.Set(stack.Attributes.GetFloat(GroundOriginAttr, isLong ? cfg.GroundLongOriginX : cfg.GroundOriginX), 0f, 0.5f);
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

        private static bool debugErrLogged;

        private static bool DebugOn()
        {
            try { return WeaponPose.Cfg != null && WeaponPose.Cfg.Debug; }
            catch (Exception e)
            {
                // 读不到就按"调试开着"处理，只留一次痕：这个方法每帧都会问
                if (!debugErrLogged)
                {
                    debugErrLogged = true;
                    LogWarn("[freeforge] 读取调试开关失败（后续不再提示）: {0}", e.Message);
                }
                return true;
            }
        }

        public MeshData GenMesh(ItemSlot slot, ITextureAtlasAPI targetAtlas, BlockPos atBlockPos)
        {
            ICoreClientAPI capi = ClientApi;
            if (capi == null || slot?.Itemstack == null) return null;

            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(slot.Itemstack);
            if (voxels == null) return null;

            // 摆放的武器不再走原版地形网格化（会把平滑网格重新拆面，刃口裂、刃尖炸）。
            // 这里只登记位置并返回零面积占位网格，真正的模型由 PlacedWeaponRenderer
            // 用和手持完全相同的 GPU 网格（WeaponMeshBuilder.GetRenderRef）来画。
            PlacedWeaponRenderer.Track(atBlockPos);
            return WeaponMeshBuilder.BuildInvisiblePlaceholder(capi, slot.Itemstack);
        }

        public string GetMeshCacheKey(ItemSlot slot)
        {
            if (slot?.Itemstack == null) return null;
            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(slot.Itemstack);
            if (voxels == null) return null;
            return WeaponMeshBuilder.ContainedKey(slot.Itemstack, voxels);
        }

        #endregion

        /// <summary>命令用：从物品属性里取体素（双端都能调）。</summary>
        public static byte[,,] GetVoxelsForCommand(ItemStack stack)
            => stack == null ? null : ItemWorkItem.GetVoxels(stack);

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


        #region 数值属性（淬火时写入，读取时兼容老存档）

        /// <summary>基础伤害，淬火时算好写进这一把自己的属性。</summary>
        public const string AtkPowerAttr = "ffAtkPower";

        /// <summary>攻击范围（格）。</summary>
        public const string AtkRangeAttr = "ffAtkRange";

        /// <summary>动画播放倍率，1.0 = 原版节奏。</summary>
        public const string AnimSpeedAttr = "ffAnimSpeed";

        /// <summary>长度（体素），只用于 /freeforge stats 核对，不参与战斗。</summary>
        public const string BodyLenAttr = "ffLength";

        /// <summary>体积（实心格数），同上。</summary>
        public const string BodyVolAttr = "ffSolid";

        private static string MetalOf(ItemStack stack)
        {
            return stack?.Collectible?.Variant?["metal"] ?? "iron";
        }

        /// <summary>
        /// 从体素重算三个数值并写进这一把自己的属性。
        /// 淬火生成成品时调一次；以后精修、包钢、回炉改了几何，也要再调一次。
        /// </summary>
        public static void RecomputeStats(ItemStack stack)
        {
            if (stack?.Attributes == null) return;

            byte[,,] voxels = ItemWorkItem.GetVoxels(stack);
            WeaponShape shape = WeaponFormulas.Measure(voxels);
            if (shape.SolidVoxels <= 0f) return;

            string metal = MetalOf(stack);

            stack.Attributes.SetInt(BodyLenAttr, shape.LengthVoxels);
            stack.Attributes.SetFloat(BodyVolAttr, shape.SolidVoxels);
            stack.Attributes.SetFloat(AtkPowerAttr, WeaponFormulas.BaseDamage(metal, shape.SolidVoxels));
            stack.Attributes.SetFloat(AtkRangeAttr, WeaponFormulas.AttackRange(shape.LengthVoxels));
            stack.Attributes.SetFloat(AnimSpeedAttr,
                WeaponFormulas.AnimationSpeed(metal, shape.SolidVoxels, shape.LengthVoxels));
        }

        /// <summary>
        /// 取三个数值。属性里有就直接读（淬火时写好的）；
        /// 没有（0.2.0 及更早做的刀）就按当前体素现算，但不落盘。
        /// 返回 false 表示连体素都没有，调用方应该退回原版行为。
        /// </summary>
        public static bool Stats(ItemStack stack, out float power, out float range, out float animSpeed)
        {
            power = 0f;
            range = 0f;
            animSpeed = 1f;

            ITreeAttribute attrs = stack?.Attributes;
            if (attrs != null && attrs.HasAttribute(AtkPowerAttr))
            {
                power = attrs.GetFloat(AtkPowerAttr);
                range = attrs.GetFloat(AtkRangeAttr);
                animSpeed = attrs.GetFloat(AnimSpeedAttr, 1f);
                return true;
            }

            WeaponShape shape = WeaponFormulas.Measure(ItemWorkItem.GetVoxels(stack));
            if (shape.SolidVoxels <= 0f) return false;

            string metal = MetalOf(stack);
            power = WeaponFormulas.BaseDamage(metal, shape.SolidVoxels);
            range = WeaponFormulas.AttackRange(shape.LengthVoxels);
            animSpeed = WeaponFormulas.AnimationSpeed(metal, shape.SolidVoxels, shape.LengthVoxels);
            return true;
        }

        /// <summary>
        /// 刀身基础数值 + 刀柄/配件增益（HandleBonusApi 结算的那份）。
        /// 战斗和面板都读这个，基础值仍然是淬火时写进属性的那一套。
        /// </summary>
        public static bool StatsTotal(ItemStack stack, out float power, out float range, out float animSpeed)
        {
            if (!Stats(stack, out power, out range, out animSpeed)) return false;

            HandleBonus bonus = HandleBonusApi.Of(stack);
            power = Math.Max(0f, power * bonus.PowerMul);
            range = Math.Max(0.5f, range + bonus.RangeAdd);
            animSpeed = Math.Max(0.1f, animSpeed * bonus.AnimMul);
            return true;
        }

        /// <summary>玩家自定义描述用的属性键。写这个键，物品面板就会多一行；不写就不显示。</summary>
        public const string DescAttr = "ffDesc";

        /// <summary>
        /// 物品面板：原版那几行（耐久 / 攻击力 / 等级 / 范围）之后补一条攻击速度。
        /// 描述不再写死在语言文件里，改读物品上的 ffDesc 属性，
        /// 这样以后做"自定义描述"的界面或命令时，只写属性就行，不用动代码。
        /// </summary>
        public override void GetHeldItemInfo(ItemSlot inSlot, System.Text.StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);

            if (StatsTotal(inSlot?.Itemstack, out _, out _, out float anim))
            {
                string mul = anim.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                dsc.AppendLine(Loc.L("info-attackspeed", mul));
            }

            string handle = HandleBonusApi.Describe(inSlot?.Itemstack);
            if (!string.IsNullOrEmpty(handle)) dsc.AppendLine(Loc.L("info-handle", handle));

            string swing = SwingAnimationSets.CurrentName(inSlot?.Itemstack);
            if (!string.IsNullOrEmpty(swing)) dsc.AppendLine(Loc.L("info-swingset", swing));

            string custom = inSlot?.Itemstack?.Attributes?.GetString(DescAttr, null);
            if (!string.IsNullOrEmpty(custom)) dsc.AppendLine(custom);
        }

        /// <summary>伤害：按这一把的几何算，不再用 itemtype 里的固定 attackpower。</summary>
        public override float GetAttackPower(ItemStack itemstack)
        {
            return StatsTotal(itemstack, out float power, out _, out _) ? power : base.GetAttackPower(itemstack);
        }

        /// <summary>攻击范围：同样按这一把的长度算。</summary>
        public override float GetAttackRange(IItemStack withItemStack)
        {
            if (withItemStack is ItemStack stack && StatsTotal(stack, out _, out float range, out _))
            {
                return range;
            }
            return base.GetAttackRange(withItemStack);
        }

        /// <summary>
        /// 攻速靠动画播放倍率实现：原版没有攻速字段，挥砍节奏由动画片段长度决定。
        /// 实测：原版在 OnHeldAttackStart 里并不起挥砍动画（差分永远是 0 条），
        /// 动画要到后续帧才进 ActiveAnimationsByAnimCode，
        /// 所以改为在 OnHeldAttackStep 里用"起手快照"做差分，抓到新起的动画再改速度。
        /// 赋值而不是累乘：同一份元数据会被复用，累乘会一路放大。
        /// </summary>
        private sealed class SwingState
        {
            /// <summary>起手那一刻已经在播的动画（走路、待机等），这些不能动。</summary>
            public HashSet<string> Before;

            /// <summary>本次挥砍抓到的、已经被我们改过速度的动画代码。</summary>
            public readonly List<string> Owned = new List<string>();

            /// <summary>每条动画"原版自己带的速度"。实测挥砍是 2.00，不是 1.0，必须记下来做乘法基准。</summary>
            public readonly Dictionary<string, float> BaseSpeed = new Dictionary<string, float>();
        }

        /// <summary>挥砍状态挂在实体上的一条记录。</summary>
        private sealed class SwingEntry
        {
            /// <summary>对实体的弱引用：实体回收后条目能被扫掉，不会把整个实体吊在内存里。</summary>
            public readonly WeakReference<EntityAgent> Owner;

            public readonly SwingState State = new SwingState();

            public SwingEntry(EntityAgent owner)
            {
                Owner = new WeakReference<EntityAgent>(owner);
            }
        }

        /// <summary>
        /// 按 EntityId 存，取用时比对实体对象本身，Id 被复用就重建（修 P1-1 的串状态）。
        /// 条目里对实体只持弱引用，并定期扫掉实体已回收的条目（修只增不减的泄漏）。
        /// </summary>
        private static readonly Dictionary<long, SwingEntry> swings = new Dictionary<long, SwingEntry>();

        /// <summary>清扫节流计数，避免每次挥砍都遍历字典。</summary>
        private static int swingsSweepTick;

        /// <summary>
        /// 连段诊断开关：默认关闭（正式包里不刷日志）。
        /// 以后再排查攻速/冻结问题，把它改成 40 左右，进游戏攻几刀，日志里就有每刀的记录。
        /// </summary>
        private static int diagLeft;

        /// <summary>第几次起手，用来把日志和"第几刀"对上。</summary>
        private static int swingSeq;

        private static string Join(List<string> list)
        {
            if (list == null || list.Count == 0) return "-";
            return string.Join(",", list);
        }
        /// <summary>取这个实体的挥砍状态；Id 被复用时（实体不是同一个对象）直接重建。</summary>
        private static SwingState StateOf(EntityAgent byEntity)
        {
            long id = byEntity.EntityId;
            if (swings.TryGetValue(id, out SwingEntry entry)
                && entry.Owner.TryGetTarget(out EntityAgent owner)
                && ReferenceEquals(owner, byEntity))
            {
                return entry.State;
            }

            if (++swingsSweepTick >= 256) SweepDeadSwings();

            if (diagLeft > 0)
            {
                diagLeft--;
                LogWarn("[freeforge] 诊断·状态重建 id={0} 旧条目={1}", id, entry == null ? "无" : "实体已换");
            }

            SwingEntry fresh = new SwingEntry(byEntity);
            swings[id] = fresh;
            return fresh.State;
        }

        /// <summary>扫掉实体已被回收的条目，解决原来字典只增不减的泄漏。</summary>
        private static void SweepDeadSwings()
        {
            swingsSweepTick = 0;
            if (swings.Count <= 32) return;

            List<long> dead = null;
            foreach (KeyValuePair<long, SwingEntry> kv in swings)
            {
                if (kv.Value.Owner.TryGetTarget(out _)) continue;
                if (dead == null) dead = new List<long>();
                dead.Add(kv.Key);
            }

            if (dead == null) return;
            for (int i = 0; i < dead.Count; i++) swings.Remove(dead[i]);
        }

        /// <summary>异常留痕：只在出错时走 Warning，不是常规日志。</summary>
        private static void LogWarn(string fmt, params object[] args)
        {
            ICoreAPI api = WeaponBalance.Api;
            if (api != null) api.Logger.Warning(fmt, args);
            else ClientApi?.Logger.Warning(fmt, args);
        }

        /// <summary>原版动画行为里的命中冻结字段（CollectibleBehaviorAnimationAuthoritative.HitFreezeMs，public int）。</summary>
        private static System.Reflection.FieldInfo hitFreezeField;

        /// <summary>
        /// 每个 behavior 实例各自的冻结原值。实例是模板级单例（同 code 全服共用），
        /// 之前用单个静态字段当基准，两种原值不同的武器会互相把对方的值当"原值"记下来。
        /// 实例数量等于物品模板数，强引用字典不会涨。
        /// </summary>
        private static readonly Dictionary<CollectibleBehavior, int> hitFreezeBase =
            new Dictionary<CollectibleBehavior, int>();

        /// <summary>
        /// 攻击动画的原版播放速度，按"元代码"记一份。
        /// 只在第一次见到时拍快照，之后永远用这个原值乘倍率。
        /// </summary>
        private static readonly Dictionary<string, float> hitAnimBase =
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        /// <summary>明显不是挥砍的动画前缀，抓到了也不改，免得把飞行/走路/待机搞乱。</summary>
        private static readonly string[] skipAnims =
        {
            "creative", "idle", "walk", "run", "sprint", "sneak", "swim", "climb", "sit", "sleep", "eat", "sleep"
        };

        private static bool IsSwingAnim(string code, ItemStack stack)
        {
            if (string.IsNullOrEmpty(code)) return false;

            // 选过动作组：只认这套组里的片段（带 -fp 后缀也算），不再靠白名单猜
            if (SwingAnimationSets.Get(stack) != null) return SwingAnimationSets.IsSwingAnim(stack, code);

            // 没选：沿用原来的白名单排除，保持老存档手感
            string lower = code.ToLowerInvariant();
            for (int i = 0; i < skipAnims.Length; i++)
            {
                if (lower.StartsWith(skipAnims[i], StringComparison.Ordinal)) return false;
            }
            return true;
        }

        public override void OnHeldAttackStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel,
            EntitySelection entitySel, ref EnumHandHandling handling)
        {
            IAnimationManager manager = byEntity?.AnimManager;

            if (byEntity != null)
            {
                // 状态按实体复用：BaseSpeed 里记的是"原版自带速度"，跨挥砍保留，
                // 否则第二刀会把已经被改过的值当成原值，越乘越离谱。
                SwingState state = StateOf(byEntity);

                if (manager?.ActiveAnimationsByAnimCode != null)
                {
                    state.Before = new HashSet<string>(manager.ActiveAnimationsByAnimCode.Keys);
                }

                // 上一刀残留的挥砍动画不能被当成"本来就在播"，否则连点时第二刀永远抓不到
                if (state.Before != null)
                {
                    for (int i = 0; i < state.Owned.Count; i++) state.Before.Remove(state.Owned[i]);
                }

                swingSeq++;
                if (diagLeft > 0)
                {
                    diagLeft--;
                    LogWarn("[freeforge] 诊断·起手 #{0} 快照=[{1}] 已抓=[{2}]",
                        swingSeq, Join(new List<string>(state.Before ?? new HashSet<string>())), Join(state.Owned));
                }
            }

            base.OnHeldAttackStart(slot, byEntity, blockSel, entitySel, ref handling);

            if (manager?.ActiveAnimationsByAnimCode == null) return;
            if (!StatsTotal(slot?.Itemstack, out _, out _, out float mul)) return;

            ScaleHitFreeze(mul);

            // 起手这一步原版已经把攻击动画起起来了，立刻按倍率改一次，
            // 第一刀就能用到正确速度（以前第一刀往往是靠待命姿势的加速凑出手感的）。
            ScaleRunningHitAnim(byEntity, mul, swingSeq);
        }

        public override bool OnHeldAttackStep(float secondsUsed, ItemSlot slot, EntityAgent byEntity,
            BlockSelection blockSel, EntitySelection entitySel)
        {
            bool keep = base.OnHeldAttackStep(secondsUsed, slot, byEntity, blockSel, entitySel);

            ItemStack stack = slot?.Itemstack;
            if (stack == null || !StatsTotal(stack, out _, out _, out float mul)) return keep;

            // 旧方案从 ActiveAnimationsByAnimCode 里猜挥砍动画，实测抓到的是待命姿势，
            // 既没加速到刀刃上，还会跟新方案抢同一个 AnimationSpeed，先停用。
            // ApplySwingSpeed(stack, byEntity, mul);

            // 连段第二、三刀不会走 OnHeldAttackStart，攻击动画每步按当前这把刀的倍率重算。
            ScaleRunningHitAnim(byEntity, mul, swingSeq);

            // 连段的第二、三刀不会再走 OnHeldAttackStart，冻结时长必须每步跟着当前这把刀重算。
            // 之前是在收招时写回原值，结果第二刀起冻结回到原版 150ms，把连攻速硬拖慢。
            ScaleHitFreeze(mul);

            return keep;
        }

        public override void OnHeldAttackStop(float secondsUsed, ItemSlot slot, EntityAgent byEntity,
            BlockSelection blockSel, EntitySelection entitySel)
        {
            // 不清空 Owned：下一次起手要用它把"上一刀残留的挥砍动画"从快照里排除掉。
            // 也不把 HitFreezeMs 写回原值：原版只在连段第一刀调 OnHeldAttackStart，
            // 收招写回会让第二、三刀的冻结回到原版 150ms，连攻速明显变慢。
            base.OnHeldAttackStop(secondsUsed, slot, byEntity, blockSel, entitySel);
        }

        /// <summary>找 behavior 上的命中冻结字段，按类型缓存，避免每次挥砍重复反射。</summary>
        private static System.Reflection.FieldInfo HitFreezeFieldOf(CollectibleBehavior behavior)
        {
            Type t = behavior.GetType();
            if (hitFreezeField != null && hitFreezeField.DeclaringType == t) return hitFreezeField;

            hitFreezeField = t.GetField("HitFreezeMs",
                System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance);
            return hitFreezeField;
        }

        /// <summary>
        /// 原版命中冻结（HitFreezeMs）是按真实时间算的，跟动画倍率无关。
        /// 快刀一刀本身只有 0.1~0.2 秒，150ms 的冻结会把间隔硬拉回去；
        /// 这里按倍率缩放冻结时长，下限 30ms，保留打击感。攻击步每步重算，不做收招写回。
        /// </summary>
        private void ScaleHitFreeze(float mul)
        {
            try
            {
                if (CollectibleBehaviors == null) return;

                foreach (CollectibleBehavior behavior in CollectibleBehaviors)
                {
                    if (behavior == null) continue;

                    System.Reflection.FieldInfo field = HitFreezeFieldOf(behavior);
                    if (field == null || field.FieldType != typeof(int)) continue;

                    int cur = (int)field.GetValue(behavior);

                    // 原值按实例记：同 code 的武器共用这一个 behavior 实例，
                    // 全局单值基准会让不同倍率的武器把对方的改后值当成"原值"，越改越小。
                    if (!hitFreezeBase.TryGetValue(behavior, out int @base))
                    {
                        @base = cur <= 0 ? 150 : cur;
                        hitFreezeBase[behavior] = @base;
                    }

                    int want = (int)Math.Round(@base / Math.Max(1f, mul));
                    if (want < 30) want = 30;
                    if (cur != want) field.SetValue(behavior, want);

                    if (diagLeft > 0)
                    {
                        diagLeft--;
                        LogWarn("[freeforge] 诊断·命中冻结 原值={0} 倍率={1:0.###} 写入={2} 写入前={3} 行为={4}",
                            @base, mul, want, cur, behavior.GetType().Name);
                    }
                    return;
                }
            }
            catch (Exception e)
            {
                LogWarn("[freeforge] 命中冻结缩放失败：{0}", e.Message);
            }
        }

        /// <summary>
        /// 真正管用的挥砍提速：原版玩家动画管理器里有专门记录"当前正在跑的攻击动画"的字段
        /// （PlayerAnimationManager.lastRunningHeldHitAnimation），原版自己的
        /// ApplyHeldHitAnimationSpeedMultiplier 也是顺着它去找 AnimationMetaData 的。
        /// 之前我们从 ActiveAnimationsByAnimCode 里猜哪条是挥砍，实测抓到的只有
        /// weaponready-fp（持械待命姿势），攻击动画一次都没被提速过——这才是"第二刀起变慢"的病灶。
        /// 这里直接按元代码定位攻击动画的 AnimationMetaData，按原值×倍率写速度。
        /// </summary>
        private static void ScaleRunningHitAnim(EntityAgent byEntity, float mul, int seq)
        {
            try
            {
                PlayerAnimationManager pam = byEntity?.AnimManager as PlayerAnimationManager;
                if (pam == null) return;

                string hit = pam.lastRunningHeldHitAnimation;
                if (string.IsNullOrEmpty(hit)) return;
                if (pam.ActiveAnimationsByAnimCode == null) return;

                IDictionary<string, AnimationMetaData> metaByCode = byEntity.Properties?.Client?.AnimationsByMetaCode;
                if (metaByCode == null) return;

                // 原版优先找 "xxx-fp"（第一人称变体），找不到再退回本体码
                AnimationMetaData meta;
                if (!metaByCode.TryGetValue(hit + "-fp", out meta)) metaByCode.TryGetValue(hit, out meta);
                if (meta == null || string.IsNullOrEmpty(meta.Animation)) return;

                AnimationMetaData running;
                if (!pam.ActiveAnimationsByAnimCode.TryGetValue(meta.Animation, out running) || running == null) return;

                float baseSpeed;
                if (!hitAnimBase.TryGetValue(hit, out baseSpeed) || baseSpeed <= 0f)
                {
                    baseSpeed = running.AnimationSpeed;
                    if (baseSpeed <= 0f) baseSpeed = 1f;
                    hitAnimBase[hit] = baseSpeed;
                }

                float want = baseSpeed * mul;
                bool changed = Math.Abs(running.AnimationSpeed - want) > 0.001f;
                if (changed) running.AnimationSpeed = want;

                if (diagLeft > 0)
                {
                    diagLeft--;
                    LogWarn("[freeforge] 诊断·攻击动画 #{0} 码={1} 片段={2} 原值={3:0.###} 倍率={4:0.###} 写入={5:0.###} 回读={6:0.###} 改={7}",
                        seq, hit, meta.Animation, baseSpeed, mul, want, running.AnimationSpeed, changed);
                }
            }
            catch (Exception e)
            {
                LogWarn("[freeforge] 攻击动画提速失败：{0}", e.Message);
            }
        }

        /// <summary>
        /// 攻击步里给挥砍动画提速。倍率由调用方算好传入，避免每帧重复解析属性树。
        /// </summary>
        private static void ApplySwingSpeed(ItemStack stack, EntityAgent byEntity, float mul)
        {
            if (byEntity == null) return;

            IAnimationManager manager = byEntity.AnimManager;
            if (manager?.ActiveAnimationsByAnimCode == null) return;

            SwingState state = StateOf(byEntity);

            // 起手那会儿拿不到 AnimManager 的情况下没有快照：这里补一张，
            // 只记不碰，避免把走路/待机动画也一并加速。
            if (state.Before == null)
            {
                state.Before = new HashSet<string>(manager.ActiveAnimationsByAnimCode.Keys);
                if (diagLeft > 0)
                {
                    diagLeft--;
                    LogWarn("[freeforge] 诊断·补快照 #{0} 快照={1}", swingSeq, Join(new List<string>(state.Before)));
                }
                return;
            }

            List<string> skipped = null;
            List<string> caught = null;

            foreach (KeyValuePair<string, AnimationMetaData> kv in manager.ActiveAnimationsByAnimCode)
            {
                if (kv.Value == null) continue;
                if (!IsSwingAnim(kv.Key, stack)) continue;

                // 待命动画不是挥砍片段，别让它占掉诊断预算
                bool ready = kv.Key.IndexOf("ready", StringComparison.OrdinalIgnoreCase) >= 0;

                if (state.Before.Contains(kv.Key))
                {
                    if (!ready && skipped == null) skipped = new List<string>();
                    if (!ready) skipped.Add(kv.Key + "@" + kv.Value.AnimationSpeed.ToString("0.###"));
                    continue;
                }
                if (ready) continue;

                // 第一次见到这条动画时记下原版自带的播放速度，之后永远拿它当乘法基准
                if (!state.BaseSpeed.TryGetValue(kv.Key, out float baseSpeed) || baseSpeed <= 0f)
                {
                    baseSpeed = kv.Value.AnimationSpeed;
                    if (baseSpeed <= 0f) baseSpeed = 1f;
                    state.BaseSpeed[kv.Key] = baseSpeed;
                }

                if (!state.Owned.Contains(kv.Key)) state.Owned.Add(kv.Key);

                // 只在值不对时才写：每帧无脑赋值会和动画系统抢同一个字段，快刀上会看出卡顿
                float want = baseSpeed * mul;
                if (Math.Abs(kv.Value.AnimationSpeed - want) > 0.001f) kv.Value.AnimationSpeed = want;

                if (caught == null) caught = new List<string>();
                caught.Add(kv.Key + " 基准=" + baseSpeed.ToString("0.###")
                           + " 写入=" + want.ToString("0.###")
                           + " 回读=" + kv.Value.AnimationSpeed.ToString("0.###"));
            }

            if (diagLeft > 0 && (caught != null || skipped != null))
            {
                diagLeft--;
                LogWarn("[freeforge] 诊断·挥砍 #{0} 倍率={1:0.###} 抓到=[{2}] 被快照挡=[{3}] 快照={4}",
                    swingSeq, mul, Join(caught), Join(skipped), state.Before.Count);
            }
        }

        /// <summary>
        /// 命中前清掉目标的受击无敌帧。
        /// 原版 EntityBehaviorHealth 每次受伤都会给生物挂 500ms 的 "invulnerable"，
        /// 这期间 ReceiveDamage 直接 return false（连伤害数字都不出）；
        /// 本方法在 ReceiveDamage 之前被调用，正好用来把这段窗口关掉。
        /// 只对本 mod 的武器生效，普通原版武器不受影响。
        /// </summary>
        public override float GetDamageToEntity(float baseDamage, Entity entity, ItemStack itemStack, ref bool isCriticalHit)
        {
            float damage = base.GetDamageToEntity(baseDamage, entity, itemStack, ref isCriticalHit);

            if (entity != null && WeaponBalance.Cfg?.combat != null && WeaponBalance.Cfg.combat.ignoreInvFrames)
            {
                try
                {
                    entity.SetActivityRunning("invulnerable", 0);
                }
                catch (Exception e)
                {
                    LogWarn("[freeforge] 清除无敌帧失败：{0}", e.Message);
                }
            }

            return damage;
        }

        /// <summary>给 /freeforge stats 用的一行摘要。</summary>
        public static string Describe(ItemStack stack)
        {
            WeaponShape shape = WeaponFormulas.Measure(ItemWorkItem.GetVoxels(stack));

            if (!StatsTotal(stack, out float power, out float range, out float anim))
            {
                return Loc.L("err-hold-weapon");
            }

            bool cached = stack?.Attributes?.HasAttribute(AtkPowerAttr) == true;

            return Loc.L("msg-stats", shape.LengthVoxels, shape.SolidVoxels, MetalOf(stack), range, power, anim,
                    shape.WidthVoxels, shape.ThicknessVoxels)
                + " " + Loc.L(cached ? "msg-stats-cached" : "msg-stats-live");
        }

        #endregion
    }
}

