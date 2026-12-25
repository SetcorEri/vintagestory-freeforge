using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace Freeforge
{
    /// <summary>
    /// 切割台的渲染：
    ///   1. 桌上的工件（复用钢桩砧同一套打包网格 GetStakeRenderRef + 姿态矩阵）
    ///   2. 网格辅助线：铺满桌面的 1/16 格子线（跟原版铁砧/钢桩砧一样走 Wireframe shader 的线框）
    ///   3. 刻刀划线预览：已点出的折线（黄）+ 最后一点到鼠标的预览段（青）
    /// </summary>
    public class CuttingTableRenderer : IRenderer
    {
        private readonly ICoreClientAPI capi;

        public CuttingTableRenderer(ICoreClientAPI capi)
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

        public static List<BlockPos> GetTracked()
        {
            var list = new List<BlockPos>();
            foreach (var kv in tracked) list.Add(new BlockPos(kv.Key.X, kv.Key.Y, kv.Key.Z));
            return list;
        }

        public void Dispose()
        {
            gridRef?.Dispose();
            gridRef = null;
            lineRef?.Dispose();
            lineRef = null;
            Clear();
        }

        private bool warned;
        private MeshRef gridRef;
        private MeshRef lineRef;
        private string lineSig;

        // ---------------- 网格辅助线（铺满 1x1 桌面，y=0 本地平面） ----------------

        private MeshRef GetGridMesh()
        {
            if (gridRef != null) return gridRef;
            const int cells = 16;
            int lines = (cells + 1) * 2;
            int n = lines * 2;
            var md = new MeshData(n, n, false, false);
            md.SetMode(EnumDrawMode.Lines);
            int color = ColorUtil.ToRgba(120, 220, 222, 220);
            float inv = 1f / cells;
            for (int i = 0; i <= cells; i++)
            {
                float t = i * inv;
                md.AddVertexSkipTex(t, 0f, 0f, color);
                md.AddVertexSkipTex(t, 0f, 1f, color);
                md.AddVertexSkipTex(0f, 0f, t, color);
                md.AddVertexSkipTex(1f, 0f, t, color);
            }
            for (int i = 0; i < n; i++) md.AddIndex(i);
            gridRef = capi.Render.UploadMesh(md);
            return gridRef;
        }

        private void DrawLines(MeshRef mesh, Matrixf world, float lineWidth)
        {
            if (mesh == null) return;
            IRenderAPI render = capi.Render;
            IShaderProgram shader = render.GetEngineShader(EnumShaderProgram.Wireframe);
            if (shader == null) return;

            Matrixf mv = new Matrixf().Set(render.CameraMatrixOriginf).Mul(world);
            render.LineWidth = lineWidth;
            render.GLEnableDepthTest();
            render.GlToggleBlend(true, EnumBlendMode.Standard);

            shader.Use();
            shader.Uniform("origin", new Vec3f(0f, 0f, 0f));
            shader.UniformMatrix("projectionMatrix", render.CurrentProjectionMatrix);
            shader.UniformMatrix("modelViewMatrix", mv.Values);
            shader.Uniform("colorIn", new Vec4f(1f, 1f, 1f, 1f));
            render.RenderMesh(mesh);
            shader.Stop();

            render.LineWidth = 1.6f;
            if ((int)RuntimeEnv.OS == 1)
            {
                render.GLDisableDepthTest();
                render.GlToggleBlend(false, EnumBlendMode.Standard);
            }
        }

        // ---------------- 主循环 ----------------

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
                    if (!(be is BlockEntityCuttingTable tb))
                    {
                        (dead ??= new List<PosKey>()).Add(k);
                        continue;
                    }

                    if (tb.HasWorkItem) RenderTable(tb, pos, camPos, plr);
                }

                if (dead != null)
                    foreach (PosKey k in dead) tracked.TryRemove(k, out _);
            }
            catch (Exception e)
            {
                if (!warned)
                {
                    warned = true;
                    capi.Logger.Warning("[freeforge] 切割台渲染出错: " + e.Message);
                }
            }
        }

        private void RenderTable(BlockEntityCuttingTable tb, BlockPos pos, Vec3d camPos, IPlayer plr)
        {
            ItemStack stack = tb.WorkItemStack;
            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            if (voxels == null) return;
            if (!CuttingTable.BuildPose(tb, stack, out CuttingTable.PoseFrame pf)) return;

            // 1) 网格辅助线：铺满桌面
            {
                Matrixf gw = new Matrixf().Identity()
                    .Translate(pos.X - camPos.X, pos.Y - camPos.Y + CuttingTable.SurfaceY + 0.004f, pos.Z - camPos.Z);
                DrawLines(GetGridMesh(), gw, 1.2f * capi.Settings.Float["wireframethickness"]);
            }

            // 2) 工件本体
            MultiTextureMeshRef meshRef = WeaponMeshBuilder.GetStakeRenderRef(capi, stack, voxels);
            if (meshRef != null)
            {
                float tx = pf.Ax - (pf.R00 * pf.Cx + pf.R01 * pf.Cy + pf.R02 * pf.Cz);
                float ty = pf.Ay - (pf.R10 * pf.Cx + pf.R11 * pf.Cy + pf.R12 * pf.Cz);
                float tz = pf.Az - (pf.R20 * pf.Cx + pf.R21 * pf.Cy + pf.R22 * pf.Cz);

                var m = new float[16];
                m[0] = pf.R00; m[1] = pf.R10; m[2] = pf.R20; m[3] = 0f;
                m[4] = pf.R01; m[5] = pf.R11; m[6] = pf.R21; m[7] = 0f;
                m[8] = pf.R02; m[9] = pf.R12; m[10] = pf.R22; m[11] = 0f;
                m[12] = tx; m[13] = ty; m[14] = tz; m[15] = 1f;

                Matrixf world = new Matrixf().Identity()
                    .Translate(pos.X - camPos.X, pos.Y - camPos.Y, pos.Z - camPos.Z)
                    .Mul(new Matrixf().Set(m));
                DrawWorkpiece(meshRef, stack, pos, world);

                // 3) 刻刀划线预览
                DrawLinePreview(tb, pos, plr, meshRef, world, pf);
            }
        }

        private void DrawWorkpiece(MultiTextureMeshRef meshRef, ItemStack stack, BlockPos pos, Matrixf world)
        {
            IRenderAPI render = capi.Render;
            IStandardShaderProgram shader = render.PreparedStandardShader(pos.X, pos.Y, pos.Z, null);
            shader.ViewMatrix = render.CameraMatrixOriginf;
            shader.ProjectionMatrix = render.CurrentProjectionMatrix;
            shader.ModelMatrix = world.Values;
            shader.RgbaLightIn = capi.World.BlockAccessor.GetLightRGBs(pos.X, pos.Y, pos.Z);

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

        // ---------------- 划线预览 ----------------

        private void DrawLinePreview(BlockEntityCuttingTable tb, BlockPos pos, IPlayer plr, MultiTextureMeshRef meshRef,
            Matrixf world, CuttingTable.PoseFrame pf)
        {
            float[] pts = tb.Pts;
            bool hasPts = pts != null && pts.Length >= 2;
            ItemStack stack = tb.WorkItemStack;
            bool knife = CuttingTable.IsKnife(plr?.InventoryManager?.ActiveHotbarSlot?.Itemstack);

            // 已提交、还没磨掉的刀口：在工件表面留一条线，标明哪里划过线（磨完的刀口从列表里消失）
            List<float[]> pending = CollectPendingCuts(stack);

            float cursorX = 0f, cursorZ = 0f;
            bool hasCursor = false;
            if (knife && (tb.Up == 0 || tb.Up == 1) && plr?.Entity is EntityPlayer ep)
            {
                double reach = (plr.WorldData?.PickingRange ?? 4.5) + 0.6;
                if (CuttingTable.PickFromEntity(tb, pos, stack, ep, reach, out float sx, out float sz, CuttingTable.EdgePadVox))
                {
                    cursorX = sx; cursorZ = sz; hasCursor = true;
                }
            }
            if (!hasPts && !hasCursor && pending.Count == 0) return;

            // 线落在工件朝上那一面的本地坐标上（Up=0 是模型最高面，Up=1 是翻过来的最低面）
            float faceY = tb.Up == 0 ? pf.ModelYTop + 0.004f : pf.ModelYBottom - 0.004f;
            if (tb.Up != 0 && tb.Up != 1) faceY = pf.ModelYTop + 0.004f;

            string sig = LineSig(tb, pos, pts, hasCursor, cursorX, cursorZ, faceY, pending);
            if (sig != lineSig || lineRef == null)
            {
                lineRef?.Dispose();
                lineRef = null;
                lineSig = sig;
                lineRef = BuildLineMesh(pts, hasCursor, cursorX, cursorZ, faceY, pending);
            }
            if (lineRef == null) return;
            DrawLines(lineRef, world, 2.2f * capi.Settings.Float["wireframethickness"]);
        }

        /// <summary>取这把工件上"划过线但还没在砂轮上磨掉"的刀口折线（判定口径与 WeaponMeshBuilder.BuildPlaneList 一致）。</summary>
        private static List<float[]> CollectPendingCuts(ItemStack stack)
        {
            var res = new List<float[]>();
            if (stack?.Attributes == null) return res;
            List<WeaponRefine.CutRec> cuts = WeaponRefine.LoadCuts(stack);
            if (cuts == null || cuts.Count == 0) return res;
            float[] grind = WeaponRefine.LoadCutGrind(stack);
            bool trimVis = WeaponRefine.TrimVisible(stack);
            for (int i = 0; i < cuts.Count; i++)
            {
                WeaponRefine.CutRec c = cuts[i];
                if (c?.Pts == null || c.Pts.Length < 4) continue;
                bool done = (grind != null && 4 * i + 3 < grind.Length) ? grind[4 * i] >= 0.5f : trimVis;
                if (done) continue;
                res.Add(c.Pts);
            }
            return res;
        }

        private static string LineSig(BlockEntityCuttingTable tb, BlockPos pos, float[] pts, bool hasCursor, float cx, float cz, float y,
            List<float[]> pending)
        {
            var sb = new StringBuilder();
            sb.Append(pos.X).Append(',').Append(pos.Y).Append(',').Append(pos.Z).Append('|');
            sb.Append(tb.Up).Append(',').Append(tb.Yaw).Append('|');
            if (pts != null) for (int i = 0; i < pts.Length; i++) sb.Append((int)(pts[i] * 4f)).Append(',');
            sb.Append('|').Append(hasCursor ? 1 : 0).Append(',').Append((int)(cx * 4f)).Append(',').Append((int)(cz * 4f));
            sb.Append('|').Append((int)(y * 10000f)).Append('|');
            if (pending != null)
            {
                for (int k = 0; k < pending.Count; k++)
                {
                    float[] pp = pending[k];
                    sb.Append(k).Append(':');
                    for (int i = 0; i < pp.Length; i++) sb.Append((int)(pp[i] * 4f)).Append(',');
                    sb.Append(';');
                }
            }
            return sb.ToString();
        }

        private MeshRef BuildLineMesh(float[] pts, bool hasCursor, float cx, float cz, float faceY, List<float[]> pending = null)
        {
            var segs = new List<float>(); // 每条线 4 个 float：x0,z0,x1,z1
            var segCols = new List<int>();
            int colPending = ColorUtil.ToRgba(255, 255, 150, 60);
            int colChain = ColorUtil.ToRgba(255, 255, 220, 80);
            int colCursor = ColorUtil.ToRgba(230, 120, 235, 255);

            if (pending != null)
            {
                for (int k = 0; k < pending.Count; k++)
                {
                    float[] pp = pending[k];
                    if (pp == null || pp.Length < 4) continue;
                    for (int i = 0; i + 3 < pp.Length; i += 2)
                    {
                        segs.Add(pp[i]); segs.Add(pp[i + 1]);
                        segs.Add(pp[i + 2]); segs.Add(pp[i + 3]);
                        segCols.Add(colPending);
                    }
                }
            }

            int nPts = pts != null ? pts.Length / 2 : 0;
            if (nPts >= 2)
            {
                for (int i = 0; i + 1 < nPts; i++)
                {
                    segs.Add(pts[i * 2]); segs.Add(pts[i * 2 + 1]);
                    segs.Add(pts[i * 2 + 2]); segs.Add(pts[i * 2 + 3]);
                    segCols.Add(colChain);
                }
            }
            if (hasCursor && nPts >= 1)
            {
                segs.Add(pts[(nPts - 1) * 2]); segs.Add(pts[(nPts - 1) * 2 + 1]);
                segs.Add(cx); segs.Add(cz);
                segCols.Add(colCursor);
            }
            if (segs.Count == 0) return null;

            int n = segs.Count / 4 * 2;
            var md = new MeshData(n, n, false, false);
            md.SetMode(EnumDrawMode.Lines);
            for (int s = 0; s < segs.Count / 4; s++)
            {
                int col = segCols[s];
                float x0 = segs[s * 4] / 64f, z0 = segs[s * 4 + 1] / 64f;
                float x1 = segs[s * 4 + 2] / 64f, z1 = segs[s * 4 + 3] / 64f;
                md.AddVertexSkipTex(x0, faceY, z0, col);
                md.AddVertexSkipTex(x1, faceY, z1, col);
            }
            for (int i = 0; i < n; i++) md.AddIndex(i);
            return capi.Render.UploadMesh(md);
        }
    }
}