using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Freeforge
{
    /// <summary>
    /// 工具架 / 地面 / 书架上的成品武器渲染。
    ///
    /// 之前这些摆放走原版地形网格化（JsonTesselator）：把我们的平滑网格重新拆面、
    /// 逐面查图集池、再拼进区块网格，结果刃口和刃尖到处是裂缝和炸开的碎片。
    /// 手持那条路完全正常，因为它就是一份 GPU 多贴图网格（MultiTextureMeshRef）直接画。
    ///
    /// 这里干脆让摆放也用同一份 GPU 网格（WeaponMeshBuilder.GetRenderRef）：
    ///   - 原版地形那条路上，GenMesh 只返回一个零面积占位网格（画不出东西，但结构完整不会报错）；
    ///   - 这个渲染器在 Opaque 阶段，按原版摆放变换（工具架 loadToolMeshes 的同一套矩阵、
    ///     地面/书架 BlockEntityDisplay 自己算好的 tfMatrices）逐把画出来。
    /// </summary>
    public class PlacedWeaponRenderer : IRenderer
    {
        private readonly ICoreClientAPI capi;

        public PlacedWeaponRenderer(ICoreClientAPI capi)
        {
            this.capi = capi;
        }

        public double RenderOrder => 0.5;
        public int RenderRange => 60;

        // ---------------- 摆放位置登记 ----------------

        private readonly struct PosKey : IEquatable<PosKey>
        {
            public readonly int X, Y, Z;
            public PosKey(int x, int y, int z) { X = x; Y = y; Z = z; }
            public bool Equals(PosKey o) => X == o.X && Y == o.Y && Z == o.Z;
            public override bool Equals(object obj) => obj is PosKey o && Equals(o);
            public override int GetHashCode() => unchecked((X * 73856093) ^ (Y * 19349663) ^ (Z * 83492791));
        }

        // GenMesh / OnTesselation 可能在镶嵌线程里调，主线程每帧读，所以用并发字典
        private static readonly ConcurrentDictionary<PosKey, byte> placed = new ConcurrentDictionary<PosKey, byte>();

        public static void Track(BlockPos pos)
        {
            if (pos == null) return;
            placed[new PosKey(pos.X, pos.Y, pos.Z)] = 1;
        }

        public static void Clear()
        {
            placed.Clear();
        }

        // BlockEntityDisplay.tfMatrices：原版算好的每个槽位的摆放矩阵（地面/书架布局）
        private static readonly FieldInfo TfMatricesField =
            typeof(BlockEntityDisplay).GetField("tfMatrices", BindingFlags.Instance | BindingFlags.NonPublic);

        public void Dispose() { }

        // ---------------- 每帧渲染 ----------------

        private bool warned;

        public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
        {
            try
            {
                if (stage != EnumRenderStage.Opaque) return;
                if (placed.IsEmpty) return;

                IPlayer plr = capi.World?.Player;
                if (plr?.Entity == null) return;
                Vec3d camPos = plr.Entity.CameraPos;

                double range = RenderRange;
                double rangeSq = range * range;

                List<PosKey> dead = null;
                foreach (var kv in placed)
                {
                    PosKey k = kv.Key;
                    double dx = k.X + 0.5 - camPos.X;
                    double dy = k.Y + 0.5 - camPos.Y;
                    double dz = k.Z + 0.5 - camPos.Z;
                    if (dx * dx + dy * dy + dz * dz > rangeSq) continue;

                    BlockPos pos = new BlockPos(k.X, k.Y, k.Z);
                    BlockEntity be = capi.World.BlockAccessor.GetBlockEntity(pos);
                    if (be is BlockEntityToolrack tr)
                    {
                        RenderToolrack(tr, pos, camPos);
                    }
                    else if (be is BlockEntityDisplay disp)
                    {
                        RenderDisplay(disp, be, pos, camPos);
                    }
                    else
                    {
                        (dead ??= new List<PosKey>()).Add(k);
                    }
                }

                if (dead != null)
                {
                    foreach (PosKey k in dead) placed.TryRemove(k, out _);
                }
            }
            catch (Exception e)
            {
                if (!warned)
                {
                    warned = true;
                    capi.Logger.Warning("[freeforge] 摆放武器渲染出错: " + e);
                }
            }
        }

        // ---------------- 工具架：复刻原版 loadToolMeshes 的同一套变换 ----------------

        private void RenderToolrack(BlockEntityToolrack tr, BlockPos pos, Vec3d camPos)
        {
            InventoryBase inv = tr.inventory;
            if (inv == null) return;

            // 原版 getFacing()：从方块代码最后一段取朝向，取不到按 NORTH
            Block blk = capi.World.BlockAccessor.GetBlock(pos);
            BlockFacing facing = BlockFacing.FromCode(blk?.LastCodePart(0)) ?? BlockFacing.NORTH;
            BlockFacing cCW = facing?.GetCCW();
            if (cCW == null) return;

            int count = Math.Min(inv.Count, 4);
            for (int i = 0; i < count; i++)
            {
                ItemStack stack = inv[i]?.Itemstack;
                if (!(stack?.Collectible is ItemForgedWeapon)) continue;
                MultiTextureMeshRef meshRef = GetMeshRef(stack);
                if (meshRef == null) continue;

                float num = ((i > 1) ? (-0.1125f) : 0f);
                float num2 = ((i > 1) ? (-0.2f) : 0.3f);
                float num3 = ((i % 2 == 0) ? 0.23f : (-0.2f)) * (((int)cCW.Axis == 0) ? 1f : (-1f));
                float yaw = cCW.HorizontalAngleIndex * 90f * (float)(Math.PI / 180.0);

                // 顺序跟原版一致：Scale(0.6) → Translate → Rotate(0,yaw,π/2) → Rotate(0,π/2,0)
                // （MeshData 的 Scale/Rotate 都绕方块中心 (0.5,0.5,0.5)）
                Matrixf local = new Matrixf().Identity()
                    .Translate(0.5f, 0.5f, 0.5f).Rotate(0f, (float)Math.PI / 2f, 0f).Translate(-0.5f, -0.5f, -0.5f)
                    .Translate(0.5f, 0.5f, 0.5f).Rotate(0f, yaw, (float)Math.PI / 2f).Translate(-0.5f, -0.5f, -0.5f)
                    .Translate(num2, 0.433f + num, num3)
                    .Translate(0.5f, 0.5f, 0.5f).Scale(0.6f, 0.6f, 0.6f).Translate(-0.5f, -0.5f, -0.5f);
                local.Mul(PoseMatrix(stack, WeaponPoseKind.Rack));

                Draw(meshRef, pos, camPos, local);
            }
        }

        // ---------------- 地面 / 书架：用原版 BlockEntityDisplay 算好的 tfMatrices ----------------

        private void RenderDisplay(BlockEntityDisplay disp, BlockEntity be, BlockPos pos, Vec3d camPos)
        {
            InventoryBase inv;
            WeaponPoseKind kind;
            if (be is BlockEntityGroundStorage gs)
            {
                inv = gs.Inventory;
                kind = WeaponPoseKind.Ground;
            }
            else if (be is BlockEntityBookshelf bs)
            {
                inv = bs.Inventory;
                kind = WeaponPoseKind.Shelf;
            }
            else
            {
                // 原版其他展示类方块实体（壁架 / 展示柜等，都继承 BlockEntityDisplay）也兜住
                inv = disp.Inventory;
                kind = WeaponPoseKind.Shelf;
            }

            if (inv == null || TfMatricesField == null) return;
            float[][] tf = TfMatricesField.GetValue(disp) as float[][];
            if (tf == null || tf.Length == 0) return;

            int count = Math.Min(inv.Count, tf.Length);
            for (int i = 0; i < count; i++)
            {
                if (tf[i] == null) continue;
                ItemStack stack = inv[i]?.Itemstack;
                if (!(stack?.Collectible is ItemForgedWeapon)) continue;
                MultiTextureMeshRef meshRef = GetMeshRef(stack);
                if (meshRef == null) continue;

                Matrixf local = new Matrixf().Identity().Mul(tf[i]);
                local.Mul(PoseMatrix(stack, kind));
                if (kind == WeaponPoseKind.Ground) local = FitGround(stack, WeaponMeshBuilder.VoxelsOf(stack), local);

                Draw(meshRef, pos, camPos, local);
            }
        }

        // ---------------- 公共辅助 ----------------

        private MultiTextureMeshRef GetMeshRef(ItemStack stack)
        {
            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            if (voxels == null) return null;
            return WeaponMeshBuilder.GetRenderRef(capi, stack, voxels);
        }

        // 贴地偏移缓存：键里已含体素/刀柄/尺寸/姿态，同键同一份网格算一次就够
        private static readonly ConcurrentDictionary<string, float> groundFit = new ConcurrentDictionary<string, float>();

        /// <summary>
        /// 地面摆放自动贴地：量出这份网格在当前姿态下的最低点，把整把抬到最低点正好落在地面。
        ///
        /// 地面存储方块的底面就是地面（原版 tfMatrices 把物品模型坐标 y=0 对到方块底面），
        /// 所以最低点要落在 y=0。固定写法下长柄武器下端会穿进地里，是因为位移是给短刀定的常数；
        /// 这里改成按这把刀的实际网格高度算，长短都贴地。
        ///
        /// 手动调过这把的地面姿态（写了地面位移属性）就完全按玩家的来，不再自动抬。
        /// </summary>
        private Matrixf FitGround(ItemStack stack, byte[,,] voxels, Matrixf local)
        {
            WeaponPoseConfig cfg = WeaponPose.Cfg;
            if (cfg != null && !cfg.GroundAutoFit) return local;
            if (voxels == null) return local;

            ITreeAttribute attrs = stack?.Attributes;
            if (attrs == null) return local;
            if (attrs.HasAttribute(ItemForgedWeapon.GroundXAttr)
                || attrs.HasAttribute(ItemForgedWeapon.GroundYAttr)
                || attrs.HasAttribute(ItemForgedWeapon.GroundZAttr)) return local;

            string key = WeaponMeshBuilder.ContainedKey(stack, voxels);
            if (key == null) return local;

            if (!groundFit.TryGetValue(key, out float dy))
            {
                dy = 0f;
                try
                {
                    MeshData md = WeaponMeshBuilder.GetRaw(capi, stack, voxels, WeaponMeshBuilder.SizeFor(stack), true);
                    int vc = md?.VerticesCount ?? 0;
                    if (vc > 0)
                    {
                        float minY = float.MaxValue;
                        for (int i = 0; i < vc; i++)
                        {
                            Vec4f p = local.TransformVector(new Vec4f(md.xyz[i * 3], md.xyz[i * 3 + 1], md.xyz[i * 3 + 2], 1f));
                            if (p.Y < minY) minY = p.Y;
                        }
                        if (minY < float.MaxValue) dy = -minY;
                    }
                }
                catch (Exception e)
                {
                    Diag.Log(capi, "ground-fit-err", "贴地偏移算不出来，按原姿态摆放：" + e.Message);
                }
                groundFit[key] = dy;
            }

            if (Math.Abs(dy) < 1e-3f) return local;
            // 在方块空间里抬：先乘平移再乘整套矩阵，避免姿态本身有转角时把偏移方向带歪
            return new Matrixf().Identity().Translate(0f, dy, 0f).Mul(local);
        }

        /// <summary>和 ModelTransform / MeshData.ModelTransform 完全等价：T(t+o)·R(deg)·S·T(-o)。</summary>
        private static Matrixf PoseMatrix(ItemStack stack, WeaponPoseKind kind)
        {
            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            int len = WeaponMeshBuilder.LengthOf(stack, voxels);
            ModelTransform t = ItemForgedWeapon.PoseTransform(stack, kind, len);

            const float deg = (float)(Math.PI / 180.0);
            return new Matrixf().Identity()
                .Translate(t.Translation.X + t.Origin.X, t.Translation.Y + t.Origin.Y, t.Translation.Z + t.Origin.Z)
                .Rotate(t.Rotation.X * deg, t.Rotation.Y * deg, t.Rotation.Z * deg)
                .Scale(t.ScaleXYZ.X, t.ScaleXYZ.Y, t.ScaleXYZ.Z)
                .Translate(-t.Origin.X, -t.Origin.Y, -t.Origin.Z);
        }

        private void Draw(MultiTextureMeshRef meshRef, BlockPos pos, Vec3d camPos, Matrixf local)
        {
            IRenderAPI render = capi.Render;
            IStandardShaderProgram shader = render.PreparedStandardShader(pos.X, pos.Y, pos.Z, null);

            shader.ViewMatrix = render.CameraMatrixOriginf;
            shader.ProjectionMatrix = render.CurrentProjectionMatrix;

            Matrixf world = new Matrixf().Identity()
                .Translate(pos.X - camPos.X, pos.Y - camPos.Y, pos.Z - camPos.Z)
                .Mul(local);
            shader.ModelMatrix = world.Values;

            shader.RgbaLightIn = capi.World.BlockAccessor.GetLightRGBs(pos.X, pos.Y, pos.Z);
            shader.RgbaGlowIn = new Vec4f(0f, 0f, 0f, 0f);
            shader.TempGlowMode = 0;
            shader.ExtraGlow = 0;

            render.GlDisableCullFace();
            render.GlToggleBlend(true, EnumBlendMode.Standard);
            render.RenderMultiTextureMesh(meshRef, "tex", 0);
            shader.Stop();
            render.GlToggleBlend(false, EnumBlendMode.Standard);
            render.GlEnableCullFace();
        }
    }

    /// <summary>工具架地块镶嵌时登记位置（即使网格缓存命中、GenMesh 没被调用也能登记）。</summary>
    [HarmonyPatch(typeof(BlockEntityToolrack), "OnTesselation")]
    public static class PatchTrackToolrackTesselation
    {
        static void Prefix(BlockEntityToolrack __instance)
        {
            try { PlacedWeaponRenderer.Track(__instance?.Pos); }
            catch (Exception e) { Diag.Log(__instance?.Api, "track-rack", "登记工具架位置失败，这块上的武器不会自绘：" + e.Message); }
        }
    }

    /// <summary>地面 / 书架等 BlockEntityDisplay 镶嵌时登记位置。</summary>
    [HarmonyPatch(typeof(BlockEntityDisplay), "OnTesselation")]
    public static class PatchTrackDisplayTesselation
    {
        static void Prefix(BlockEntityDisplay __instance)
        {
            try { PlacedWeaponRenderer.Track(__instance?.Pos); }
            catch (Exception e) { Diag.Log(__instance?.Api, "track-display", "登记展示方块位置失败，这块上的武器不会自绘：" + e.Message); }
        }
    }

    /// <summary>地面摆放的热物品分支不走 base.OnTesselation，这里单独登记。</summary>
    [HarmonyPatch(typeof(BlockEntityGroundStorage), "OnTesselation")]
    public static class PatchTrackGroundStorageTesselation
    {
        static void Prefix(BlockEntityGroundStorage __instance)
        {
            try { PlacedWeaponRenderer.Track(__instance?.Pos); }
            catch (Exception e) { Diag.Log(__instance?.Api, "track-ground", "登记地面摆放位置失败，这块上的武器不会自绘：" + e.Message); }
        }
    }
}
