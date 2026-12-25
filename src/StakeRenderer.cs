using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace Freeforge
{
    /// <summary>
    /// 钢桩砧上的工件渲染 + 折线框选线框（复用原版线框立方体网格）。
    /// 工件网格直接复用 WeaponMeshBuilder.GetRenderRef（和手持/铁砧上同一套网格链），
    /// 弯折由 WeaponSections 分区变换在出网格时生效，这里只负责按工件朝向 / 滑动量摆矩阵。
    /// </summary>
    public class StakeRenderer : IRenderer
    {
        private readonly ICoreClientAPI capi;

        public StakeRenderer(ICoreClientAPI capi)
        {
            this.capi = capi;
        }

        public double RenderOrder => 0.5;
        public int RenderRange => 48;

        private readonly struct PosKey : IEquatable<PosKey>
        {
            public readonly int X, Y, Z;
            public PosKey(int x, int y, int z) { X = x; Y = y; Z = z; }
            public bool Equals(PosKey o) => X == o.X && Y == o.Y && Z == o.Z;
            public override bool Equals(object obj) => obj is PosKey o && Equals(o);
            public override int GetHashCode() => unchecked((X * 73856093) ^ (Y * 19349663) ^ (Z * 83492791));
        }

        private static readonly ConcurrentDictionary<PosKey, byte> tracked = new ConcurrentDictionary<PosKey, byte>();

        public static void Track(BlockPos pos)
        {
            if (pos == null) return;
            tracked[new PosKey(pos.X, pos.Y, pos.Z)] = 1;
        }

        public static void Untrack(BlockPos pos)
        {
            if (pos == null) return;
            tracked.TryRemove(new PosKey(pos.X, pos.Y, pos.Z), out _);
        }

        public static void Clear() => tracked.Clear();

        public void Dispose() { }

        private bool warned;

        // 折线框选线框：复用原版 AnvilWorkItemRenderer 的 LineMeshUtil.GetCube 立方体网格，
        // 沿折线画一片覆盖整宽整厚的薄线框，让"这一刀折在哪"一目了然；按折线/尺寸缓存。
        private MeshRef creaseBoxRef;
        private float cbX0, cbY0, cbZ0, cbX1, cbY1, cbZ1;

        /// <summary>折线处的一片薄片线框（模型本地坐标：x 沿长度 / y 底面 0.625 / z 沿宽）。</summary>
        private MeshRef GetCreaseBox(float x0, float y0, float z0, float x1, float y1, float z1)
        {
            if (creaseBoxRef != null && cbX0 == x0 && cbY0 == y0 && cbZ0 == z0 && cbX1 == x1 && cbY1 == y1 && cbZ1 == z1)
                return creaseBoxRef;

            creaseBoxRef?.Dispose();
            creaseBoxRef = null;

            // 复用原版 AnvilWorkItemRenderer 的线框立方体网格：单位立方体 -1..1，按目标薄片缩放平移
            int color = capi.ColorPreset.GetColor("anvilColorGreen");
            MeshData cube = LineMeshUtil.GetCube(color);
            float cx = (x0 + x1) * 0.5f, sx = (x1 - x0) * 0.5f;
            float cy = (y0 + y1) * 0.5f, sy = (y1 - y0) * 0.5f;
            float cz = (z0 + z1) * 0.5f, sz = (z1 - z0) * 0.5f;
            for (int i = 0; i < cube.xyz.Length; i += 3)
            {
                cube.xyz[i] = cx + cube.xyz[i] * sx;
                cube.xyz[i + 1] = cy + cube.xyz[i + 1] * sy;
                cube.xyz[i + 2] = cz + cube.xyz[i + 2] * sz;
            }
            creaseBoxRef = capi.Render.UploadMesh(cube);
            cbX0 = x0; cbY0 = y0; cbZ0 = z0; cbX1 = x1; cbY1 = y1; cbZ1 = z1;
            return creaseBoxRef;
        }

        public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
        {
            if (stage != EnumRenderStage.Opaque) return;
            if (tracked.IsEmpty) return;
            try
            {
                IPlayer plr = capi.World?.Player;
                if (plr?.Entity == null) return;
                Vec3d camPos = plr.Entity.CameraPos;
                double rangeSq = (double)RenderRange * RenderRange;

                List<PosKey> dead = null;
                foreach (var kv in tracked)
                {
                    PosKey k = kv.Key;
                    double dx = k.X + 0.5 - camPos.X;
                    double dy = k.Y + 0.5 - camPos.Y;
                    double dz = k.Z + 0.5 - camPos.Z;
                    if (dx * dx + dy * dy + dz * dz > rangeSq) continue;

                    BlockPos pos = new BlockPos(k.X, k.Y, k.Z);
                    BlockEntity be = capi.World.BlockAccessor.GetBlockEntity(pos);
                    if (!(be is BlockEntityForgeStake sb))
                    {
                        (dead ??= new List<PosKey>()).Add(k);
                        continue;
                    }

                    if (sb.HasWorkItem) RenderWorkpiece(sb, pos, camPos);
                }

                if (dead != null)
                    foreach (PosKey k in dead) tracked.TryRemove(k, out _);
            }
            catch (Exception e)
            {
                if (!warned)
                {
                    warned = true;
                    capi.Logger.Warning("[freeforge] 钢桩砧渲染出错: " + e.Message);
                }
            }
        }

        // ---------------- 框选（折线）线框 ----------------

        private bool ShouldShowFrame(BlockEntityForgeStake sb, BlockPos pos)
        {
            IPlayer plr = capi.World?.Player;
            ItemSlot hand = plr?.InventoryManager?.ActiveHotbarSlot;
            BlockSelection sel = plr?.CurrentBlockSelection;
            return StakeAnvil.IsHammer(hand?.Itemstack)
                && sel?.Position != null && sel.Position.X == pos.X && sel.Position.Y == pos.Y && sel.Position.Z == pos.Z;
        }

        private void DrawCreaseBox(MeshRef box, BlockPos pos, Matrixf world)
        {
            if (box == null) return;
            IRenderAPI render = capi.Render;
            IShaderProgram shader = render.GetEngineShader(EnumShaderProgram.Wireframe);
            if (shader == null) return;

            // 引擎线框 shader 用 modelViewMatrix：相机朝向 × 工件模型矩阵
            Matrixf mv = new Matrixf().Set(render.CameraMatrixOriginf).Mul(world);

            render.LineWidth = 2f * capi.Settings.Float["wireframethickness"];
            render.GLEnableDepthTest();
            render.GlToggleBlend(true, EnumBlendMode.Standard);

            shader.Use();
            shader.Uniform("origin", new Vec3f(0f, 0f, 0f));
            shader.UniformMatrix("projectionMatrix", render.CurrentProjectionMatrix);
            shader.UniformMatrix("modelViewMatrix", mv.Values);
            shader.Uniform("colorIn", new Vec4f(1f, 1f, 1f, 1f));
            render.RenderMesh(box);
            shader.Stop();

            render.LineWidth = 1.6f;
            if ((int)RuntimeEnv.OS == 1)
            {
                render.GLDisableDepthTest();
                render.GlToggleBlend(false, EnumBlendMode.Standard);
            }
        }

        // ---------------- 工件 ----------------

        private void RenderWorkpiece(BlockEntityForgeStake sb, BlockPos pos, Vec3d camPos)
        {
            ItemStack stack = sb.WorkItemStack;
            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            if (voxels == null) return;

            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), 1f, false);
            if (!p.Valid) return;

            // 砧上专用网格：长度永远沿本地 X、底面 y=0.625、宽度沿 Z（不受原始体素轴向影响）
            MultiTextureMeshRef meshRef = WeaponMeshBuilder.GetStakeRenderRef(capi, stack, voxels);
            if (meshRef == null) return;

            // 几何中心（网格包围盒中心）+ 半尺寸：旋转必须绕工件自身中心转，不能绕砧心
            float cx = p.Len / 32f;
            float cy = 0.625f + (p.MinY + p.MaxY + 1) / 32f;
            float cz = p.Wid / 32f;
            float hx = p.Len / 32f;
            float hy = (p.MaxY + 1 - p.MinY) / 32f;
            float hz = p.Wid / 32f;

            float slide = sb.Slide;
            float slideZ = sb.SlideZ;
            int up = sb.Up;
            int yaw = sb.Yaw;

            StakeAnvil.LocalDir(up, yaw, 1f, 0f, 0f, out float r00, out float r10, out float r20);
            StakeAnvil.LocalDir(up, yaw, 0f, 1f, 0f, out float r01, out float r11, out float r21);
            StakeAnvil.LocalDir(up, yaw, 0f, 0f, 1f, out float r02, out float r12, out float r22);
            StakeAnvil.LocalDir(up, yaw, cx, cy, cz, out float rcx, out float rcy, out float rcz);

            // 旋转后包围盒最低点相对中心的抬高量：让工件不管转到哪一面都"贴"在砧梁顶面上
            float drop = Math.Abs(r10) * hx + Math.Abs(r11) * hy + Math.Abs(r12) * hz;

            // 工件中心锚定在（砧心 + 四向滑动量, 顶面 + drop, 砧心 Z + Z 向滑动量）
            float ax = 0.5f + slide, ay = StakeAnvil.SurfaceY + drop, az = 0.5f + slideZ;
            float tx = ax - rcx, ty = ay - rcy, tz = az - rcz;

            // OpenTK 列主序 4x4
            var m = new float[16];
            m[0] = r00; m[1] = r10; m[2] = r20; m[3] = 0f;
            m[4] = r01; m[5] = r11; m[6] = r21; m[7] = 0f;
            m[8] = r02; m[9] = r12; m[10] = r22; m[11] = 0f;
            m[12] = tx; m[13] = ty; m[14] = tz; m[15] = 1f;

            // 先平移方块到相机原点，再乘工件自身的旋转+锚点矩阵（顺序不能反：
// 反过来会把"方块-相机"位移也乘进旋转里，一转工件就跟着镜头满世界跑）
            Matrixf world = new Matrixf().Identity()
                .Translate(pos.X - camPos.X, pos.Y - camPos.Y, pos.Z - camPos.Z)
                .Mul(new Matrixf().Set(m));
            Draw(meshRef, sb, pos, world);

            // 折线框选：拿锤子瞄准时，在折线处画一片覆盖整宽整厚的薄线框（复用原版线框立方体网格）
            if (ShouldShowFrame(sb, pos))
            {
                float creaseVox = StakeAnvil.CreaseVox(sb, p.Len);
                float thick = (p.MaxY + 1 - p.MinY) / 16f;
                float half = 1f / 32f; // 半个体素厚
                float xc = creaseVox / 16f;
                MeshRef box = GetCreaseBox(xc - half, 0.625f, 0f, xc + half, 0.625f + thick, p.Wid / 16f);
                DrawCreaseBox(box, pos, world);
            }
        }

        private void Draw(MultiTextureMeshRef meshRef, BlockEntityForgeStake sb, BlockPos pos, Matrixf world)
        {
            IRenderAPI render = capi.Render;
            IStandardShaderProgram shader = render.PreparedStandardShader(pos.X, pos.Y, pos.Z, null);
            shader.ViewMatrix = render.CameraMatrixOriginf;
            shader.ProjectionMatrix = render.CurrentProjectionMatrix;
            shader.ModelMatrix = world.Values;

            shader.RgbaLightIn = capi.World.BlockAccessor.GetLightRGBs(pos.X, pos.Y, pos.Z);

            // 烧红发光：逐字照抄原版 AnvilWorkItemRenderer 的三步
            //   num2 = clamp((temp-550)/2, 0, 255)  → ExtraGlow
            //   rgbaGlowIn = (白炽色 rgb, num2/255)  → TempGlowMode = 0（standard.fsh 走 mix 分支：
            //                outColor.rgb = mix(outColor, rgbaGlow.rgb, glowLevel * rgbaGlow.a)，即把颜色推向白炽色）
            //   注意不能用 TempGlowMode = 1：那是"乘算提亮"分支（物体本身颜色 × 白炽色），浅色的钢铁纹理只会被提成一片惨白
            ItemStack stack = sb?.WorkItemStack;
            int temp = stack?.Collectible != null ? (int)stack.Collectible.GetTemperature(capi.World, stack) : 0;
            int extraGlow = GameMath.Clamp((temp - 550) / 2, 0, 255);
            float[] inc = ColorUtil.GetIncandescenceColorAsColor4f(temp);
            shader.RgbaGlowIn = new Vec4f(inc[0], inc[1], inc[2], extraGlow / 255f);
            shader.ExtraGlow = extraGlow;
            shader.TempGlowMode = 0;
            render.RenderMultiTextureMesh(meshRef, "tex", 0);
            shader.Stop();
            render.GlToggleBlend(false, EnumBlendMode.Standard);
            render.GlEnableCullFace();
        }
    }
}