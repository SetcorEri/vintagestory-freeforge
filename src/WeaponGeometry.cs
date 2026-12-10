using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Freeforge
{
    /// <summary>
    /// 几何层：体素 → 打包 → 1/64 掩码 → 距离场 → 网格。
    /// 纯计算，不往存档里写任何东西。
    /// 坐标约定与 <see cref="ItemWorkItem.GenMesh"/> 保持一致：
    ///   x 从 0 起（长度轴）、z 从 0 起（宽度轴）、y 从 0.625 起（厚度轴），每体素 1/16 格。
    /// 缩放与对齐仍由 <see cref="ItemForgedWeapon"/> 负责，这一层只管"长什么样"。
    /// </summary>
    public static class WeaponGeometry
    {
        /// <summary>渲染模式：方块（现状） / 平滑等值面。</summary>
        public const string ModeVoxel = "voxel";
        public const string ModeSmooth = "smooth";

        /// <summary>单把武器的渲染模式覆盖（/freeforge geom 写这个属性做 A/B）。</summary>
        public const string RenderModeAttr = "ffRenderMode";

        /// <summary>1 体素切成 4 个子格，即 1/64 格分辨率。</summary>
        public const int SubDiv = 4;

        /// <summary>平滑迭代次数（0 = 直接用等值面顶点）。</summary>
        public static int SmoothIterations = 1;
        /// <summary>精修过的胚料多用几轮平滑，把 1/64 的台阶磨成连续弧面。</summary>
        public static int SmoothIterationsRefined = 2;

        /// <summary>打包后的体素与尺寸信息。</summary>
        public struct Packed
        {
            public bool Valid;
            public byte[,,] Voxels;     // 已重排：长度→x（刀柄端在 0）、宽度→z、厚度→y
            public int Len;             // 长度轴上的体素数
            public int Wid;             // 宽度轴上的体素数
            public int Thk;             // 厚度轴上的体素数
            public int MinY, MaxY;      // 厚度方向实际占用的范围（打包后的 y 下标）
            public bool LengthZ;        // 原始体素里长度是不是 z 轴
            public bool GripAtMaxEnd;   // 刀柄端原本在长度轴的最大端
            public float Size;          // 整体倍率
            public int DimX, DimY, DimZ;// 打包数组的维度
            public int VoxelCount;      // 非空体素数
        }

        // ---------------- 打包 ----------------

        /// <summary>
        /// 把体素重排成"长度沿 x、刀柄端在 0、宽度沿 z、厚度沿 y"。
        /// 长度轴判定、刀柄端判定、翻转处理全部沿用原有规则，
        /// 保证同一把刀在新旧两条渲染路径下列位一致。
        /// </summary>
        public static Packed Pack(byte[,,] voxels, int flip, float size)
        {
            var p = new Packed { Valid = false };
            if (voxels == null) return p;

            int dimY = voxels.GetLength(1);
            int dimX = voxels.GetLength(0);
            int dimZ = voxels.GetLength(2);

            int[] b = Bounds(voxels);
            int minX = b[0], maxX = b[1], minY = b[2], maxY = b[3], minZ = b[4], maxZ = b[5];
            if (maxX < 0 || maxZ < 0 || maxY < 0) return p;

            bool lengthZ = (maxZ - minZ) >= (maxX - minX);

            int wMin = EndWeight(voxels, lengthZ, false, minX, maxX, minZ, maxZ);
            int wMax = EndWeight(voxels, lengthZ, true, minX, maxX, minZ, maxZ);
            bool gripAtMaxEnd = wMax < wMin;
            if (wMin == wMax) gripAtMaxEnd = false;
            if (flip != 0) gripAtMaxEnd = !gripAtMaxEnd;

            byte[,,] packed = new byte[dimX, dimY, dimZ];
            int count = 0;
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
                count++;
            }
            if (count == 0) return p;

            p.Valid = true;
            p.Voxels = packed;
            p.Len = lengthZ ? (maxZ - minZ + 1) : (maxX - minX + 1);
            p.Wid = lengthZ ? (maxX - minX + 1) : (maxZ - minZ + 1);
            p.Thk = maxY - minY + 1;
            p.MinY = minY;
            p.MaxY = maxY;
            p.LengthZ = lengthZ;
            p.GripAtMaxEnd = gripAtMaxEnd;
            p.Size = size;
            p.DimX = dimX;
            p.DimY = dimY;
            p.DimZ = dimZ;
            p.VoxelCount = count;
            return p;
        }

        public static int[] Bounds(byte[,,] v)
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
        public static int EndWeight(byte[,,] v, bool lengthZ, bool atMaxEnd, int minX, int maxX, int minZ, int maxZ)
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

        public static float SizeOf(ItemStack stack)
        {
            float size = stack.Attributes.GetFloat(ItemForgedWeapon.SizeAttr, ItemForgedWeapon.DefaultSizeFactor);
            if (size < 0.3f) size = 0.3f;
            if (size > 3f) size = 3f;
            return size;
        }

        // ---------------- 1/64 掩码（俯视） ----------------

        /// <summary>
        /// 俯视 1/64 掩码：每格表示"这一列（整条厚度）有没有料"。
        /// 0.4 的精修就是往这个掩码上删格，因此它按子格存，不按体素存。
        /// 尺寸：Len×4 × Wid×4（32×16 体素 → 128×64，约 1KB）。
        /// </summary>
        public sealed class Mask2D
        {
            public int W, H;
            public long[] Bits;
            public int Count;

            public static Mask2D FromPacked(Packed p)
            {
                var m = new Mask2D { W = p.Len * SubDiv, H = p.Wid * SubDiv };
                m.Bits = new long[(m.W * m.H + 63) >> 6];

                for (int vx = 0; vx < p.Len; vx++)
                for (int vz = 0; vz < p.Wid; vz++)
                {
                    bool any = false;
                    for (int vy = p.MinY; vy <= p.MaxY && !any; vy++)
                    {
                        if (vy >= 0 && vy < p.DimY && p.Voxels[vx, vy, vz] != 0) any = true;
                    }
                    if (!any) continue;

                    for (int dx = 0; dx < SubDiv; dx++)
                    for (int dz = 0; dz < SubDiv; dz++)
                        m.Set(vx * SubDiv + dx, vz * SubDiv + dz, true);
                }
                return m;
            }

            public bool Get(int x, int z)
            {
                if (x < 0 || z < 0 || x >= W || z >= H) return false;
                int i = z * W + x;
                return (Bits[i >> 6] & (1L << (i & 63))) != 0;
            }

            public void Set(int x, int z, bool v)
            {
                if (x < 0 || z < 0 || x >= W || z >= H) return;
                int i = z * W + x;
                long mask = 1L << (i & 63);
                bool cur = (Bits[i >> 6] & mask) != 0;
                if (cur == v) return;
                if (v) { Bits[i >> 6] |= mask; Count++; }
                else { Bits[i >> 6] &= ~mask; Count--; }
            }
        }

        // ---------------- 有符号距离场 ----------------

        /// <summary>
        /// 1/64 有符号距离场。负数 = 料内，正数 = 料外，单位是子格（1/64 格）。
        /// 采样点在子格中心，四周各留一格空样本，保证最外层的面也能被提出。
        /// </summary>
        public sealed class Field3D
        {
            public int W, H, D;
            public float[] Data;

            public float At(int i, int j, int k) => Data[i + j * W + k * W * H];

            /// <param name="cutDist">
            /// 可选的 2D 距离图（子格单位，平方前）：到"被磨掉的格子"的距离。
            /// 有它时靠近切边的列会收薄，把 1/16 的等高楼梯变成连续斜面。
            /// </param>
            /// <param name="bevelSub">收薄过渡宽度（子格）。0 = 不收薄。</param>
            /// <param name="minHalfSub">收薄的下限半厚（子格）。</param>
            public static Field3D Build(Packed p, Mask2D mask,
                float[] cutDist = null, float bevelSub = 0f, float minHalfSub = 0f)
            {
                var f = new Field3D
                {
                    W = p.Len * SubDiv + 2,
                    H = p.Thk * SubDiv + 2,
                    D = p.Wid * SubDiv + 2
                };
                int n = f.W * f.H * f.D;
                f.Data = new float[n];
                float[] inside = new float[n];
                const float INF = 1e9f;

                // 每一列（子格）的厚度中心与半厚：体素只能整格给厚度，
                // 收薄就是在这个整格台阶上再按到切边的距离做线性内插。
                int lSub = p.Len * SubDiv, wSub = p.Wid * SubDiv;
                float[] colC = new float[lSub * wSub];
                float[] colHalf = new float[lSub * wSub];
                bool useBevel = cutDist != null && bevelSub > 0f;
                for (int vz = 0; vz < p.Wid; vz++)
                for (int vx = 0; vx < p.Len; vx++)
                {
                    int lo = -1, hi = -1;
                    for (int vy = 0; vy < p.DimY; vy++)
                        if (p.Voxels[vx, vy, vz] != 0) { if (lo < 0) lo = vy; hi = vy; }
                    if (lo < 0) continue;
                    float c = (lo + hi + 1 - 2 * p.MinY) * 0.5f * SubDiv;
                    float h = (hi - lo + 1) * SubDiv * 0.5f;
                    for (int dz = 0; dz < SubDiv; dz++)
                    for (int dx = 0; dx < SubDiv; dx++)
                    {
                        int sx = vx * SubDiv + dx, sz = vz * SubDiv + dz;
                        int ci = sx + sz * lSub;
                        colC[ci] = c;
                        colHalf[ci] = h;
                    }
                }

                // 占用：XZ 看掩码，Y 看体素（并在切边附近收薄）；越界一律算空
                for (int i = 0; i < f.W; i++)
                for (int j = 0; j < f.H; j++)
                for (int k = 0; k < f.D; k++)
                {
                    bool occ = false;
                    int sx = i - 1, sy = j - 1, sz = k - 1;
                    if (sx >= 0 && sy >= 0 && sz >= 0
                        && sx < p.Len * SubDiv && sz < p.Wid * SubDiv && sy < p.Thk * SubDiv)
                    {
                        int vx = sx / SubDiv, vz = sz / SubDiv;
                        int vy = p.MinY + sy / SubDiv;
                        float half = colHalf[sx + sz * lSub];
                        if (useBevel && half > 0f)
                        {
                            float d = (float)Math.Sqrt(cutDist[sx + sz * lSub]);
                            if (d < bevelSub)
                            {
                                float t = (bevelSub - d) / bevelSub;
                                float shrunk = half - (half - minHalfSub) * t;
                                if (shrunk < minHalfSub) shrunk = minHalfSub;
                                if (shrunk < half) half = shrunk;
                            }
                        }
                        occ = mask.Get(sx, sz)
                            && Math.Abs(sy + 0.5f - colC[sx + sz * lSub]) <= half
                            && vy >= 0 && vy < p.DimY && p.Voxels[vx, vy, vz] != 0;
                    }
                    int idx = i + j * f.W + k * f.W * f.H;
                    f.Data[idx] = occ ? 0f : INF;
                    inside[idx] = occ ? INF : 0f;
                }

                // 外距离：每个空样本到最近料；内距离：每个料样本到最近空
                Edt3D(f.Data, f.W, f.H, f.D);
                Edt3D(inside, f.W, f.H, f.D);

                for (int i = 0; i < n; i++)
                {
                    float outD = f.Data[i];
                    float inD = inside[i];
                    f.Data[i] = outD > 0.0001f ? (float)Math.Sqrt(outD) : -(float)Math.Sqrt(inD);
                }

                return f;
            }

            /// <summary>
            /// 解析式建场：轮廓由折线（保留侧多边形）给出，厚度按到折线的距离收薄。
            /// 折线的贡献是连续值而不是二值占位，所以斜边不会退化成 1/64 的楼梯。
            /// </summary>
            public static Field3D BuildAnalytic(Packed p, List<WeaponRefine.Stroke> strokes)
            {
                var f = new Field3D
                {
                    W = p.Len * SubDiv + 2,
                    H = p.Thk * SubDiv + 2,
                    D = p.Wid * SubDiv + 2
                };
                int n = f.W * f.H * f.D;
                f.Data = new float[n];

                RefineBalance rb = WeaponBalance.Cfg?.refine;
                float bevel = rb?.edgeBevelSub ?? 0f;
                float minHalf = rb?.edgeMinHalfSub ?? 1f;

                int lSub = p.Len * SubDiv, wSub = p.Wid * SubDiv;
                float[] colC = new float[lSub * wSub];
                float[] colH = new float[lSub * wSub];
                for (int vz = 0; vz < p.Wid; vz++)
                for (int vx = 0; vx < p.Len; vx++)
                {
                    int lo = -1, hi = -1;
                    for (int vy = 0; vy < p.DimY; vy++)
                        if (p.Voxels[vx, vy, vz] != 0) { if (lo < 0) lo = vy; hi = vy; }
                    if (lo < 0) continue;
                    float c = (lo + hi + 1 - 2 * p.MinY) * 0.5f * SubDiv;
                    float hh = (hi - lo + 1) * SubDiv * 0.5f;
                    for (int dz = 0; dz < SubDiv; dz++)
                    for (int dx = 0; dx < SubDiv; dx++)
                    {
                        int ci = (vx * SubDiv + dx) + (vz * SubDiv + dz) * lSub;
                        colC[ci] = c;
                        colH[ci] = hh;
                    }
                }

                // 每个子格中心的"到保留区边界的有符号距离"（内正外负），取所有折线里最紧的那个
                float[] pin = new float[lSub * wSub];
                for (int z = 0; z < wSub; z++)
                for (int x = 0; x < lSub; x++)
                {
                    float wx = x + 0.5f, wz = z + 0.5f;
                    float best = float.MaxValue;
                    for (int s = 0; s < strokes.Count; s++)
                    {
                        float[] pts = strokes[s].Pts;
                        bool closed = strokes[s].Closed;
                        float dseg = PolyDist(pts, wx, wz, closed);

                        bool kept;
                        if (closed)
                        {
                            // 闭合轮廓：光标点在圈内 → 留圈内；点在圈外 → 留圈外
                            kept = PointInPoly(pts, wx, wz) == (strokes[s].KeepSide > 0);
                        }
                        else
                        {
                            // 老的一条直线：方向取最长的那一段，贯穿整块料判侧
                            AxisSeg(pts, out float ax, out float az, out float bx, out float bz);
                            float cr = (bx - ax) * (wz - az) - (bz - az) * (wx - ax);
                            int side = cr > 1e-6f ? 1 : (cr < -1e-6f ? -1 : 0);
                            kept = side == 0 || side == strokes[s].KeepSide;
                        }

                        float sd = kept ? dseg : -dseg;
                        if (sd < best) best = sd;
                    }
                    pin[z * lSub + x] = best;
                }

                // 体素给的厚度是 1/16 的台阶，直接拿来当半厚会在顶面/底面留下阶梯。
                // 这里在子格层做一次很轻的模糊，把台阶抹成连续的过渡（只动厚度，不动俯视轮廓）。
                SmoothThickness(colC, colH, lSub, wSub);

                for (int k = 0; k < f.D; k++)
                for (int j = 0; j < f.H; j++)
                for (int i = 0; i < f.W; i++)
                {
                    int sx = i - 1, sy = j - 1, sz = k - 1;
                    float v = -1f;
                    if (sx >= 0 && sy >= 0 && sz >= 0
                        && sx < lSub && sz < wSub && sy < p.Thk * SubDiv)
                    {
                        int ci = sx + sz * lSub;
                        float hh = colH[ci];
                        // 只用"这一列有没有料" + 连续厚度判占位，不再要求某个 1/16 体素存在：
                        // 体素是 1/16 的方块，一拿它当门，轮廓就一定退化成 1/16 的毛边。
                        if (hh > 0f)
                        {
                            float pind = pin[ci];
                            if (bevel > 0f && pind > 0f)
                            {
                                // 刃口斜面：半厚从边界处的 minHalf 线性长到 pin=bevel 处的整厚，
                                // 是连续函数，所以从侧视图看是一条平的斜边，不是 1/16 的台阶。
                                float t = pind / bevel;
                                if (t > 1f) t = 1f;
                                // 圆弧刃口：half ∝ sqrt(1-(1-t)^2)，边界处薄、到 bevel 处与整厚相切，
                                // 斜率连续变化，所以出来是一条弧线，不是一块平面。
                                float arc = (float)Math.Sqrt(1f - (1f - t) * (1f - t));
                                float tgt = minHalf + (hh - minHalf) * arc;
                                if (tgt < hh) hh = tgt;
                            }
                            float dy = Math.Abs(sy + 0.5f - colC[ci]);
                            v = Math.Min(pind, hh - dy);
                        }
                    }
                    f.Data[i + j * f.W + k * f.W * f.H] = v;
                }

                return f;
            }

            /// <summary>
            /// 由掩码解析建场（刷子精修用）：轮廓就是掩码的边界，
            /// 到边界的距离是连续值，刃口按同一套斜面收薄，所以边缘也是平的一层，不是方块台阶。
            /// </summary>
            public static Field3D BuildAnalyticFromMask(Packed p, Mask2D mask,
                List<WeaponRefine.CutRec> cuts)
            {
                var f = new Field3D
                {
                    W = p.Len * SubDiv + 2,
                    H = p.Thk * SubDiv + 2,
                    D = p.Wid * SubDiv + 2
                };
                int n = f.W * f.H * f.D;
                f.Data = new float[n];

                RefineBalance rb = WeaponBalance.Cfg?.refine;
                float bevel = rb?.edgeBevelSub ?? 0f;
                float minHalf = rb?.edgeMinHalfSub ?? 1f;

                int lSub = p.Len * SubDiv, wSub = p.Wid * SubDiv;
                float[] colC = new float[lSub * wSub];
                float[] colH = new float[lSub * wSub];
                for (int vz = 0; vz < p.Wid; vz++)
                for (int vx = 0; vx < p.Len; vx++)
                {
                    int lo = -1, hi = -1;
                    for (int vy = 0; vy < p.DimY; vy++)
                        if (p.Voxels[vx, vy, vz] != 0) { if (lo < 0) lo = vy; hi = vy; }
                    if (lo < 0) continue;
                    float c = (lo + hi + 1 - 2 * p.MinY) * 0.5f * SubDiv;
                    float hh = (hi - lo + 1) * SubDiv * 0.5f;
                    for (int dz = 0; dz < SubDiv; dz++)
                    for (int dx = 0; dx < SubDiv; dx++)
                    {
                        int ci = (vx * SubDiv + dx) + (vz * SubDiv + dz) * lSub;
                        colC[ci] = c;
                        colH[ci] = hh;
                    }
                }
                SmoothThickness(colC, colH, lSub, wSub);

                // 有符号距离：保留区内为正、到边界多近；磨掉的那边为负。
                // 有切口曲线时，切边直接按"到玩家画的曲线"的连续距离算，
                // 弧线因此是真连续的，不会被 1/4 体素的子格网格切成锯齿。
                const float INF = 1e9f;
                float[] din = new float[lSub * wSub];
                float[] dout = new float[lSub * wSub];
                bool[] kept = new bool[lSub * wSub];
                bool useCuts = cuts != null && cuts.Count > 0;
                for (int z = 0; z < wSub; z++)
                for (int x = 0; x < lSub; x++)
                {
                    int ci = x + z * lSub;
                    // 体素不再擦除，空白轮廓由掩码给出；磨除量完全来自矢量刀口
                    kept[ci] = x < mask.W && z < mask.H && mask.Get(x, z) && colH[ci] > 0f;
                }

                float[] cutBest = new float[lSub * wSub];
                for (int ci = 0; ci < cutBest.Length; ci++) cutBest[ci] = float.MaxValue;
                if (useCuts)
                {
                    for (int z = 0; z < wSub; z++)
                    for (int x = 0; x < lSub; x++)
                    {
                        int ci = x + z * lSub;
                        float wx = x + 0.5f, wz = z + 0.5f;
                        float best = float.MaxValue;
                        for (int s = 0; s < cuts.Count; s++)
                        {
                            float d = WeaponRefine.CutSignedDist(cuts[s], wx, wz);
                            if (d < best) best = d;
                        }
                        cutBest[ci] = best;
                    }
                }

                // 合成占位：掩码 + 刀口。端点外那片料有时会跟刀身断开，先按主体剔除
                bool[] occ = new bool[lSub * wSub];
                for (int ci = 0; ci < occ.Length; ci++)
                    occ[ci] = kept[ci] && (!useCuts || cutBest[ci] > 0f);
                WeaponRefine.CullIslands(occ, lSub, wSub);

                for (int ci = 0; ci < occ.Length; ci++)
                {
                    din[ci] = occ[ci] ? INF : 0f;
                    dout[ci] = occ[ci] ? 0f : INF;
                }
                Edt2D(din, lSub, wSub);
                Edt2D(dout, lSub, wSub);

                float[] pin = new float[lSub * wSub];
                for (int ci = 0; ci < pin.Length; ci++)
                {
                    pin[ci] = occ[ci] ? (float)Math.Sqrt(din[ci]) : -(float)Math.Sqrt(dout[ci]);
                    if (useCuts && cutBest[ci] < pin[ci]) pin[ci] = cutBest[ci];
                }

                for (int k = 0; k < f.D; k++)
                for (int j = 0; j < f.H; j++)
                for (int i = 0; i < f.W; i++)
                {
                    int sx = i - 1, sy = j - 1, sz = k - 1;
                    float v = -1f;
                    if (sx >= 0 && sy >= 0 && sz >= 0
                        && sx < lSub && sz < wSub && sy < p.Thk * SubDiv)
                    {
                        int ci = sx + sz * lSub;
                        float hh = colH[ci];
                        if (hh > 0f)
                        {
                            float pind = pin[ci];
                            if (bevel > 0f && pind > 0f)
                            {
                                float t = pind / bevel;
                                if (t > 1f) t = 1f;
                                // 圆弧刃口：half ∝ sqrt(1-(1-t)^2)，边界处薄、到 bevel 处与整厚相切，
                                // 斜率连续变化，所以出来是一条弧线，不是一块平面。
                                float arc = (float)Math.Sqrt(1f - (1f - t) * (1f - t));
                                float tgt = minHalf + (hh - minHalf) * arc;
                                if (tgt < hh) hh = tgt;
                            }
                            float dy = Math.Abs(sy + 0.5f - colC[ci]);
                            v = Math.Min(pind, hh - dy);
                        }
                    }
                    f.Data[i + j * f.W + k * f.W * f.H] = v;
                }

                // 只在等值面附近做几轮轻平均：把 1/4 体素的台阶化成连续弧面，
                // 远处的场不动，所以方方正正的部位、接角的尖锐都不受影响。
                BlurBand(f, 1, 1.5f);

                return f;
            }

            /// <summary>带内模糊：只对 |v| ≤ band 的样本做 6 邻域平均，让等值面变光滑而不改动整体形状。</summary>
            public static void BlurBand(Field3D f, int passes, float band)
            {
                if (passes <= 0) return;
                int W = f.W, H = f.H, D = f.D;
                float[] src = new float[f.Data.Length];
                float[] dst = new float[f.Data.Length];
                Array.Copy(f.Data, src, src.Length);

                for (int pass = 0; pass < passes; pass++)
                {
                    for (int k = 0; k < D; k++)
                    for (int j = 0; j < H; j++)
                    for (int i = 0; i < W; i++)
                    {
                        int idx = i + j * W + k * W * H;
                        float v = src[idx];
                        if (Math.Abs(v) > band) { dst[idx] = v; continue; }

                        float sum = v;
                        int cnt = 1;
                        if (i > 0) { float t = src[idx - 1]; if (Math.Abs(t) <= band + 1f) { sum += t; cnt++; } }
                        if (i + 1 < W) { float t = src[idx + 1]; if (Math.Abs(t) <= band + 1f) { sum += t; cnt++; } }
                        if (j > 0) { float t = src[idx - W]; if (Math.Abs(t) <= band + 1f) { sum += t; cnt++; } }
                        if (j + 1 < H) { float t = src[idx + W]; if (Math.Abs(t) <= band + 1f) { sum += t; cnt++; } }
                        if (k > 0) { float t = src[idx - W * H]; if (Math.Abs(t) <= band + 1f) { sum += t; cnt++; } }
                        if (k + 1 < D) { float t = src[idx + W * H]; if (Math.Abs(t) <= band + 1f) { sum += t; cnt++; } }
                        dst[idx] = sum / cnt;
                    }
                    Array.Copy(dst, src, src.Length);
                }

                Array.Copy(src, f.Data, src.Length);
            }

            private static float SegDist(float px, float pz, float ax, float az, float bx, float bz)
            {
                float vx = bx - ax, vz = bz - az;
                float len2 = vx * vx + vz * vz;
                float t = len2 <= 1e-6f ? 0f : ((px - ax) * vx + (pz - az) * vz) / len2;
                if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
                float dx = px - (ax + vx * t), dz = pz - (az + vz * t);
                return (float)Math.Sqrt(dx * dx + dz * dz);
            }

            /// <summary>到整条折线（各段）的最近距离；closed 时补上最后一段闭合边。</summary>
            private static float PolyDist(float[] pts, float px, float pz, bool closed = false)
            {
                int m = pts.Length / 2;
                float best = float.MaxValue;
                for (int i = 0; i < m - 1; i++)
                {
                    float d = SegDist(px, pz, pts[i * 2], pts[i * 2 + 1], pts[(i + 1) * 2], pts[(i + 1) * 2 + 1]);
                    if (d < best) best = d;
                }
                if (closed && m > 2)
                {
                    float d = SegDist(px, pz, pts[(m - 1) * 2], pts[(m - 1) * 2 + 1], pts[0], pts[1]);
                    if (d < best) best = d;
                }
                return best;
            }

            /// <summary>把每列厚度做一次轻模糊，消掉 1/16 台阶（只平滑有料的地方）。</summary>
            private static void SmoothThickness(float[] colC, float[] colH, int W, int H)
            {
                var c = new float[W * H];
                var h = new float[W * H];
                Array.Copy(colC, c, colC.Length);
                Array.Copy(colH, h, colH.Length);

                for (int z = 0; z < H; z++)
                for (int x = 0; x < W; x++)
                {
                    int i = x + z * W;
                    if (colH[i] <= 0f) continue;

                    float sumH = 0f, sumC = 0f, wsum = 0f;
                    for (int dz = -2; dz <= 2; dz++)
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int nx = x + dx, nz = z + dz;
                        if (nx < 0 || nx >= W || nz < 0 || nz >= H) continue;
                        int ni = nx + nz * W;
                        if (colH[ni] <= 0f) continue;
                        float wgt = (dx == 0 && dz == 0) ? 2f : 1f;
                        sumH += colH[ni] * wgt;
                        sumC += colC[ni] * wgt;
                        wsum += wgt;
                    }
                    if (wsum <= 0f) continue;
                    c[i] = sumC / wsum;
                    h[i] = sumH / wsum;
                }

                Array.Copy(c, colC, colC.Length);
                Array.Copy(h, colH, colH.Length);
            }

            /// <summary>折线上最长的一段，代表"这一刀"的切线方向。</summary>
            private static void AxisSeg(float[] pts, out float ax, out float az, out float bx, out float bz)
            {
                int m = pts.Length / 2;
                ax = pts[0]; az = pts[1];
                bx = pts[2]; bz = pts[3];
                float best = -1f;
                for (int i = 0; i < m - 1; i++)
                {
                    float vx = pts[(i + 1) * 2] - pts[i * 2], vz = pts[(i + 1) * 2 + 1] - pts[i * 2 + 1];
                    float l2 = vx * vx + vz * vz;
                    if (l2 <= best) continue;
                    best = l2;
                    ax = pts[i * 2]; az = pts[i * 2 + 1];
                    bx = pts[(i + 1) * 2]; bz = pts[(i + 1) * 2 + 1];
                }
            }

            private static bool PointInPoly(float[] pts, float px, float pz)
            {
                bool inside = false;
                int m = pts.Length / 2;
                for (int i = 0, j = m - 1; i < m; j = i++)
                {
                    float xi = pts[i * 2], zi = pts[i * 2 + 1];
                    float xj = pts[j * 2], zj = pts[j * 2 + 1];
                    if ((zi > pz) != (zj > pz))
                    {
                        float x = xi + (pz - zi) / (zj - zi) * (xj - xi);
                        if (px < x) inside = !inside;
                    }
                }
                return inside;
            }
        }

        /// <summary>可分离的 2D 平方欧氏距离变换（原地写入）。</summary>
        private static void Edt2D(float[] f, int W, int H)
        {
            int maxN = Math.Max(W, H);
            float[] line = new float[maxN];
            float[] res = new float[maxN];
            int[] v = new int[maxN];
            float[] z = new float[maxN + 1];

            for (int y = 0; y < H; y++)
            {
                int b0 = y * W;
                for (int x = 0; x < W; x++) line[x] = f[b0 + x];
                Edt1D(line, W, res, v, z);
                for (int x = 0; x < W; x++) f[b0 + x] = res[x];
            }

            for (int x = 0; x < W; x++)
            {
                for (int y = 0; y < H; y++) line[y] = f[x + y * W];
                Edt1D(line, H, res, v, z);
                for (int y = 0; y < H; y++) f[x + y * W] = res[y];
            }
        }

        /// <summary>可分离的平方欧氏距离变换（Felzenszwalb 抛物线下包），原地写入结果。</summary>
        private static void Edt3D(float[] f, int W, int H, int D)
        {
            int maxN = Math.Max(W, Math.Max(H, D));
            float[] line = new float[maxN];
            float[] res = new float[maxN];
            int[] v = new int[maxN];
            float[] z = new float[maxN + 1];

            for (int k = 0; k < D; k++)
            for (int j = 0; j < H; j++)
            {
                int b0 = j * W + k * W * H;
                for (int i = 0; i < W; i++) line[i] = f[b0 + i];
                Edt1D(line, W, res, v, z);
                for (int i = 0; i < W; i++) f[b0 + i] = res[i];
            }

            for (int k = 0; k < D; k++)
            for (int i = 0; i < W; i++)
            {
                for (int j = 0; j < H; j++) line[j] = f[i + j * W + k * W * H];
                Edt1D(line, H, res, v, z);
                for (int j = 0; j < H; j++) f[i + j * W + k * W * H] = res[j];
            }

            for (int j = 0; j < H; j++)
            for (int i = 0; i < W; i++)
            {
                for (int k = 0; k < D; k++) line[k] = f[i + j * W + k * W * H];
                Edt1D(line, D, res, v, z);
                for (int k = 0; k < D; k++) f[i + j * W + k * W * H] = res[k];
            }
        }

        private static void Edt1D(float[] f, int n, float[] d, int[] v, float[] z)
        {
            int k = 0;
            v[0] = 0;
            z[0] = float.NegativeInfinity;
            z[1] = float.PositiveInfinity;

            for (int q = 1; q < n; q++)
            {
                float denom = 2f * q - 2f * v[k];
                float s = denom == 0f ? float.PositiveInfinity
                    : ((f[q] + q * q) - (f[v[k]] + v[k] * v[k])) / denom;
                while (s <= z[k])
                {
                    k--;
                    denom = 2f * q - 2f * v[k];
                    s = denom == 0f ? float.PositiveInfinity
                        : ((f[q] + q * q) - (f[v[k]] + v[k] * v[k])) / denom;
                }
                k++;
                v[k] = q;
                z[k] = s;
                z[k + 1] = float.PositiveInfinity;
            }

            k = 0;
            for (int q = 0; q < n; q++)
            {
                while (z[k + 1] < q) k++;
                float dq = q - v[k];
                d[q] = dq * dq + f[v[k]];
            }
        }

        // ---------------- 入口 ----------------

        /// <summary>按当前渲染模式给出网格（原始坐标，未缩放未平移）。</summary>
        public static MeshData Build(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels, string mode)
            => Build(capi, stack, voxels, mode, SizeOf(stack));

        /// <summary>同上，但缩放由调用方给定（胚料不是按 forgeSize 缩放的，它一直是 1:1）。</summary>
        public static MeshData Build(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels, string mode, float size)
        {
            var p = Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0),
                size);
            if (!p.Valid) return null;

            if (mode == ModeSmooth)
            {
                MeshData smooth = null;
                try { smooth = BuildSmooth(capi, stack, p, voxels); }
                catch (Exception e) { capi?.Logger?.Warning("[freeforge] 平滑网格失败，退回方块：{0}", e.Message); }
                if (smooth != null) return smooth;
                // 平滑失败就退回方块，绝不让手上出现"没有模型"
            }
            return BuildVoxel(capi, stack, p);
        }

        /// <summary>方块网格：直接交给原版 GenMesh（长件由 AnvilLong 的补丁自动切片）。</summary>
        private static MeshData BuildVoxel(ICoreClientAPI capi, ItemStack stack, Packed p)
        {
            return ItemWorkItem.GenMesh(capi, stack, p.Voxels);
        }

        private static readonly int[,] EdgeCorner =
        {
            { 0, 1 }, { 2, 3 }, { 4, 5 }, { 6, 7 },   // 沿 x
            { 0, 2 }, { 1, 3 }, { 4, 6 }, { 5, 7 },   // 沿 y
            { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 }    // 沿 z
        };

        private static readonly Vec3f[] CornerOffset =
        {
            new Vec3f(0, 0, 0), new Vec3f(1, 0, 0), new Vec3f(0, 1, 0), new Vec3f(1, 1, 0),
            new Vec3f(0, 0, 1), new Vec3f(1, 0, 1), new Vec3f(0, 1, 1), new Vec3f(1, 1, 1)
        };

        /// <summary>
        /// Surface Nets 提面。
        /// MeshData 是"每 4 个顶点一个四边形、每四边形一个贴图号"的布局，
        /// 所以这里按四边形展开顶点（不共享），索引固定走 0,1,2 / 0,2,3。
        /// </summary>
        private static MeshData BuildSmooth(ICoreClientAPI capi, ItemStack stack, Packed p, byte[,,] source)
        {
            Mask2D mask = Mask2D.FromPacked(p);

            // 精修留下的 1/64 掩码在这里参与建场：体素只能表达整格，
            // 掩码才能把轮廓裁到 1/64（0.25 体素台阶）。没有掩码就是纯体素轮廓。
            Mask2D refined = WeaponRefine.LoadMask(stack, source, p);
            float[] cutDist = null;
            float bevelSub = 0f, minHalfSub = 1f;
            float[] smoothW = null;      // 每列的局部平滑权重（0 = 保持方块棱角）
            int swW = 0, swH = 0;
            float smoothBand = 16f;
            if (refined != null)
            {
                int before = mask.Count;
                for (int z = 0; z < mask.H; z++)
                for (int x = 0; x < mask.W; x++)
                    if (!refined.Get(x, z)) mask.Set(x, z, false);
                capi?.Logger?.Notification("[freeforge] 精修掩码参与建场：{0} → {1} 子格（{2}×{3}）",
                    before, mask.Count, mask.W, mask.H);

                // 被磨掉的那些子格当作"刃口源点"，按到它们的距离给厚度收薄
                RefineBalance rb = WeaponBalance.Cfg?.refine;
                bevelSub = rb?.edgeBevelSub ?? 0f;
                minHalfSub = rb?.edgeMinHalfSub ?? 1f;
                {
                    Mask2D voxelMask = Mask2D.FromPacked(p);
                    int mw = mask.W, mh = mask.H;
                    cutDist = new float[mw * mh];
                    const float INF = 1e9f;
                    int cut = 0;
                    for (int z = 0; z < mh; z++)
                    for (int x = 0; x < mw; x++)
                    {
                        bool c = voxelMask.Get(x, z) && !refined.Get(x, z);
                        cutDist[z * mw + x] = c ? 0f : INF;
                        if (c) cut++;
                    }
                    if (cut > 0) Edt2D(cutDist, mw, mh); else cutDist = null;

                    // 局部平滑权重：离切口越近越平滑，远处保持方块棱角
                    float band = rb?.smoothBandSub ?? 16f;
                    if (band > 0.5f)
                    {
                        smoothBand = band;
                        smoothW = new float[mw * mh];
                        swW = mw;
                        swH = mh;
                        if (cutDist != null)
                        {
                            // 切口两端跟原轮廓相接的角要保留锐利，别被平滑抹圆
                            float[] ends = WeaponRefine.LoadCutEnds(stack);
                            float capSharp = rb?.sharpCapSub ?? 3f;
                            float capFade = rb?.sharpFadeSub ?? 8f;
                            for (int ci = 0; ci < smoothW.Length; ci++)
                            {
                                float d = (float)Math.Sqrt(cutDist[ci]);
                                float w = 1f - d / band;
                                if (w <= 0f) { smoothW[ci] = 0f; continue; }
                                if (ends != null)
                                {
                                    int x = ci % mw, z = ci / mw;
                                    float ex = Math.Min(
                                        WeaponRefine.DistPoint(ends[0], ends[1], x + 0.5f, z + 0.5f),
                                        WeaponRefine.DistPoint(ends[2], ends[3], x + 0.5f, z + 0.5f));
                                    float cap = (ex - capSharp) / Math.Max(1f, capFade);
                                    if (cap < 0f) cap = 0f; else if (cap > 1f) cap = 1f;
                                    w *= cap;
                                }
                                if (w > 1f) w = 1f;
                                smoothW[ci] = w;
                            }
                        }
                    }
                }
            }

            Field3D field;
            List<WeaponRefine.Stroke> strokes = WeaponRefine.LoadStrokes(stack, source, p);
            if (strokes.Count > 0)
            {
                // 有折线就走解析式：边界是直线，等值面插值能落在格子中间，不再是 1/64 小台阶
                field = Field3D.BuildAnalytic(p, strokes);
            }
            else if (refined != null)
            {
                // 轮廓按玩家画的切口曲线建场；没有曲线记录时退回掩码边界
                var cuts = WeaponRefine.LoadCuts(stack);
                field = Field3D.BuildAnalyticFromMask(p, mask, cuts);
            }
            else
            {
                field = Field3D.Build(p, mask, cutDist, bevelSub, minHalfSub);
            }

            // 精修件不再全场模糊：只对切口附近做局部平滑，方方正正的位置保持原样
            int W = field.W, H = field.H, D = field.D;
            int CX = W - 1, CY = H - 1, CZ = D - 1;
            int cellCount = CX * CY * CZ;

            float[] vert = new float[cellCount * 3];
            float[] normals = new float[cellCount * 3];
            bool[] has = new bool[cellCount];
            float[] corners = new float[8];

            // ---- 1. 每个 cell 一个顶点：所有穿越点的加权平均 ----
            for (int i = 0; i < CX; i++)
            for (int j = 0; j < CY; j++)
            for (int k = 0; k < CZ; k++)
            {
                GetCorners(field, i, j, k, corners);
                int crossings = 0;
                float px = 0, py = 0, pz = 0;

                for (int e = 0; e < 12; e++)
                {
                    int a = EdgeCorner[e, 0], b = EdgeCorner[e, 1];
                    float fa = corners[a], fb = corners[b];
                    if ((fa < 0f) == (fb < 0f)) continue;

                    float t = fa / (fa - fb);
                    Vec3f ca = CornerOffset[a];
                    Vec3f cb = CornerOffset[b];
                    px += ca.X + t * (cb.X - ca.X);
                    py += ca.Y + t * (cb.Y - ca.Y);
                    pz += ca.Z + t * (cb.Z - ca.Z);
                    crossings++;
                }
                if (crossings == 0) continue;

                px /= crossings; py /= crossings; pz /= crossings;

                int ci = CellIndex(i, j, k, CX, CY);
                vert[ci * 3] = (i - 0.5f + px) / 64f;
                vert[ci * 3 + 1] = 0.625f + (p.MinY * 4 + j - 0.5f + py) / 64f;
                vert[ci * 3 + 2] = (k - 0.5f + pz) / 64f;
                has[ci] = true;

                NormalAt(field, i, j, k, ci, normals);
            }

            // ---- 2. 拉普拉斯平滑（长度两端钉住，免得刀尖/柄尾被磨短）----
            int iterations = Math.Max(0, refined != null ? SmoothIterationsRefined : SmoothIterations);

            // 局部平滑权重：0 = 这块保持方块棱角，1 = 完全是磨顺的曲面
            float ColumnWeight(int i, int k)
            {
                if (smoothW == null) return 0f;
                int sx = i, sz = k;
                if (sx < 0) sx = 0; if (sx >= swW) sx = swW - 1;
                if (sz < 0) sz = 0; if (sz >= swH) sz = swH - 1;
                return smoothW[sz * swW + sx];
            }
            if (iterations > 0)
            {
                float[] sum = new float[cellCount * 3];
                int[] deg = new int[cellCount];
                for (int it = 0; it < iterations; it++)
                {
                    Array.Copy(vert, sum, vert.Length);
                    Array.Clear(deg, 0, deg.Length);

                    for (int i = 0; i < CX; i++)
                    for (int j = 0; j < CY; j++)
                    for (int k = 0; k < CZ; k++)
                    {
                        int ci = CellIndex(i, j, k, CX, CY);
                        if (!has[ci]) continue;

                        if (i > 0) Link(ci, CellIndex(i - 1, j, k, CX, CY), sum, deg, vert, has);
                        if (i < CX - 1) Link(ci, CellIndex(i + 1, j, k, CX, CY), sum, deg, vert, has);
                        if (j > 0) Link(ci, CellIndex(i, j - 1, k, CX, CY), sum, deg, vert, has);
                        if (j < CY - 1) Link(ci, CellIndex(i, j + 1, k, CX, CY), sum, deg, vert, has);
                        if (k > 0) Link(ci, CellIndex(i, j, k - 1, CX, CY), sum, deg, vert, has);
                        if (k < CZ - 1) Link(ci, CellIndex(i, j, k + 1, CX, CY), sum, deg, vert, has);
                    }

                    for (int i = 0; i < CX; i++)
                    for (int j = 0; j < CY; j++)
                    for (int k = 0; k < CZ; k++)
                    {
                        int ci = CellIndex(i, j, k, CX, CY);
                        if (!has[ci] || deg[ci] == 0) continue;
                        if (i == 0 || i == CX - 1) continue; // 两端钉住

                        float wv = ColumnWeight(i, k);
                        if (wv <= 0.001f) continue;

                        float w = deg[ci] + 1;
                        float blend = wv * 0.5f;
                        vert[ci * 3] = vert[ci * 3] * (1f - blend) + (sum[ci * 3] / w) * blend;
                        vert[ci * 3 + 1] = vert[ci * 3 + 1] * (1f - blend) + (sum[ci * 3 + 1] / w) * blend;
                        vert[ci * 3 + 2] = vert[ci * 3 + 2] * (1f - blend) + (sum[ci * 3 + 2] / w) * blend;
                    }
                }
            }

            // ---- 3. 数四边形 ----
            int quads = 0;
            for (int i = 0; i < CX; i++)
            for (int j = 1; j < CY; j++)
            for (int k = 1; k < CZ; k++)
                if (SignChange(field, i, j, k, 1, 0, 0)) quads++;

            for (int i = 1; i < CX; i++)
            for (int j = 0; j < CY; j++)
            for (int k = 1; k < CZ; k++)
                if (SignChange(field, i, j, k, 0, 1, 0)) quads++;

            for (int i = 1; i < CX; i++)
            for (int j = 1; j < CY; j++)
            for (int k = 0; k < CZ; k++)
                if (SignChange(field, i, j, k, 0, 0, 1)) quads++;

            if (quads == 0) return null;

            // ---- 4. 贴图位置 ----
            TextureAtlasPosition tex = AtlasPosition(capi, stack);
            if (tex == null) return null;

            int atlasW = capi.BlockTextureAtlas.Size.Width;
            int atlasH = capi.BlockTextureAtlas.Size.Height;
            float tileU = 32f / atlasW;
            float tileV = 32f / atlasH;
            float flipU = 2f / atlasW;
            float flipV = 2f / atlasH;

            MeshData mesh = new MeshData(4 * quads, 6 * quads, false, true, true, true);

            // 地形网格化（工具架 / 地面 / 书架）按 VerticesCount/4 读 XyzFaces 定顶点光照，
            // 缺这一项就会被整块跳过、看不见。方块网格由 GenMesh 自带，平滑网格得自己补。
            mesh.XyzFaces = new byte[quads];
            mesh.XyzFacesCount = quads;
            var custom = new CustomMeshDataPartByte
            {
                Conversion = DataConversion.NormalizedFloat,
                Count = 4 * quads,
                InterleaveSizes = new[] { 1 },
                InterleaveOffsets = new[] { 0 },
                InterleaveStride = 1,
                Values = new byte[4 * quads]
            };
            mesh.CustomBytes = custom;

            int vOut = 0, iOut = 0;
            var normalAcc = new float[cellCount * 3];
            var viCell = new int[4 * quads];

            var quad = new QuadCtx
            {
                Mesh = mesh, Vert = vert, Has = has, Normals = normals,
                Packed = p, Tex = tex, TileU = tileU, TileV = tileV, FlipU = flipU, FlipV = flipV,
                CX = CX, CY = CY, CZ = CZ,
                SmoothW = smoothW, SW = swW, SH = swH,
                NormalAcc = normalAcc, ViCell = viCell
            };

            // X 方向棱：相邻 4 个 cell 在 (j,k) 平面上绕它一圈
            for (int i = 0; i < CX; i++)
            for (int j = 1; j < CY; j++)
            for (int k = 1; k < CZ; k++)
            {
                if (!SignChange(field, i, j, k, 1, 0, 0)) continue;
                EmitQuad(ref quad, ref vOut, ref iOut,
                    CellIndex(i, j - 1, k - 1, CX, CY),
                    CellIndex(i, j, k - 1, CX, CY),
                    CellIndex(i, j, k, CX, CY),
                    CellIndex(i, j - 1, k, CX, CY),
                    AxisX, field.At(i, j, k), field.At(i + 1, j, k));
            }

            // Y
            for (int i = 1; i < CX; i++)
            for (int j = 0; j < CY; j++)
            for (int k = 1; k < CZ; k++)
            {
                if (!SignChange(field, i, j, k, 0, 1, 0)) continue;
                EmitQuad(ref quad, ref vOut, ref iOut,
                    CellIndex(i - 1, j, k - 1, CX, CY),
                    CellIndex(i, j, k - 1, CX, CY),
                    CellIndex(i, j, k, CX, CY),
                    CellIndex(i - 1, j, k, CX, CY),
                    AxisY, field.At(i, j, k), field.At(i, j + 1, k));
            }

            // Z
            for (int i = 1; i < CX; i++)
            for (int j = 1; j < CY; j++)
            for (int k = 0; k < CZ; k++)
            {
                if (!SignChange(field, i, j, k, 0, 0, 1)) continue;
                EmitQuad(ref quad, ref vOut, ref iOut,
                    CellIndex(i - 1, j - 1, k, CX, CY),
                    CellIndex(i, j - 1, k, CX, CY),
                    CellIndex(i, j, k, CX, CY),
                    CellIndex(i - 1, j, k, CX, CY),
                    AxisZ, field.At(i, j, k), field.At(i, j, k + 1));
            }

            mesh.VerticesCount = vOut;
            mesh.IndicesCount = iOut;

            // 法线回填：用面片累加出来的平均法线替掉建场时的格点梯度。
            // 顶点已经做过平滑，法线如果还停在原来的格点上，表面就会一块块折光，
            // 看着像"没磨顺"。这一步是纯数组运算，不增加常驻内存。
            for (int c = 0; c < cellCount; c++)
            {
                float ax2 = normalAcc[c * 3], ay2 = normalAcc[c * 3 + 1], az2 = normalAcc[c * 3 + 2];
                float len2 = (float)Math.Sqrt(ax2 * ax2 + ay2 * ay2 + az2 * az2);
                if (len2 < 1e-6f) continue;
                normalAcc[c * 3] = ax2 / len2;
                normalAcc[c * 3 + 1] = ay2 / len2;
                normalAcc[c * 3 + 2] = az2 / len2;
            }
            for (int vi = 0; vi < vOut; vi++)
            {
                int c = viCell[vi];
                mesh.Flags[vi] = VertexFlags.PackNormal(normalAcc[c * 3], normalAcc[c * 3 + 1], normalAcc[c * 3 + 2]);
            }

            return mesh;
        }

        private const int AxisX = 0, AxisY = 1, AxisZ = 2;

        /// <summary>平滑网格的 UV 密度：每 4 个体素铺满一张贴图。</summary>
        private const float UvPeriod = 0.25f;

        private static float Frac(float v) => v - (float)Math.Floor(v);

        private sealed class QuadCtx
        {
            public MeshData Mesh;
            public float[] Vert, Normals;
            public bool[] Has;
            public Packed Packed;
            public TextureAtlasPosition Tex;
            public float TileU, TileV, FlipU, FlipV;
            public int CX, CY, CZ;
            public int QuadIndex;
            /// <summary>局部平滑权重（每列一个），0 = 这块保持方块棱角。</summary>
            public float[] SmoothW;
            public int SW, SH;
            /// <summary>按面片累加的法线（每个 cell 一个），用来替换建场时的量化梯度法线。</summary>
            public float[] NormalAcc;
            /// <summary>输出的每个顶点对应哪个 cell，方便最后回填法线。</summary>
            public int[] ViCell;
        }

        private static int CellIndex(int i, int j, int k, int CX, int CY)
            => i + j * CX + k * CX * CY;

        private static bool SignChange(Field3D f, int i, int j, int k, int dx, int dy, int dz)
            => (f.At(i, j, k) < 0f) != (f.At(i + dx, j + dy, k + dz) < 0f);

        private static void GetCorners(Field3D f, int i, int j, int k, float[] outp)
        {
            outp[0] = f.At(i, j, k);
            outp[1] = f.At(i + 1, j, k);
            outp[2] = f.At(i, j + 1, k);
            outp[3] = f.At(i + 1, j + 1, k);
            outp[4] = f.At(i, j, k + 1);
            outp[5] = f.At(i + 1, j, k + 1);
            outp[6] = f.At(i, j + 1, k + 1);
            outp[7] = f.At(i + 1, j + 1, k + 1);
        }

        /// <summary>顶点法线 = 距离场梯度（负号省掉：料外为正，梯度自然朝外）。</summary>
        private static void NormalAt(Field3D f, int i, int j, int k, int ci, float[] outp)
        {
            float gx = f.At(i + 1, j, k) - f.At(i, j, k);
            float gy = f.At(i, j + 1, k) - f.At(i, j, k);
            float gz = f.At(i, j, k + 1) - f.At(i, j, k);
            float len = (float)Math.Sqrt(gx * gx + gy * gy + gz * gz);
            if (len < 1e-6f) { gx = 0f; gy = 1f; gz = 0f; len = 1f; }
            outp[ci * 3] = gx / len;
            outp[ci * 3 + 1] = gy / len;
            outp[ci * 3 + 2] = gz / len;
        }

        private static float QuadWeight(QuadCtx q, int c0, int c1, int c2, int c3)
        {
            if (q.SmoothW == null || q.SW <= 0) return 0f;
            int[] cells = { c0, c1, c2, c3 };
            float w = 0f;
            int plane = q.CX * q.CY;
            for (int i = 0; i < 4; i++)
            {
                int x = cells[i] % q.CX;
                int z = cells[i] / plane;
                if (x < 0) x = 0; if (x >= q.SW) x = q.SW - 1;
                if (z < 0) z = 0; if (z >= q.SH) z = q.SH - 1;
                float v = q.SmoothW[z * q.SW + x];
                if (v > w) w = v;
            }
            return w;
        }

        /// <summary>往 MeshData 里塞一个四边形（4 个独立顶点 + 6 个索引）。</summary>
        private static void EmitQuad(ref QuadCtx q, ref int vOut, ref int iOut,
            int c0, int c1, int c2, int c3,
            int axis, float fa, float fb)
        {
            if (!q.Has[c0] || !q.Has[c1] || !q.Has[c2] || !q.Has[c3]) return;

            // 外方向 = 从料内指向料外
            float outX = axis == AxisX ? Math.Sign(fb - fa) : 0f;
            float outY = axis == AxisY ? Math.Sign(fb - fa) : 0f;
            float outZ = axis == AxisZ ? Math.Sign(fb - fa) : 0f;

            float e1x = q.Vert[c1 * 3] - q.Vert[c0 * 3];
            float e1y = q.Vert[c1 * 3 + 1] - q.Vert[c0 * 3 + 1];
            float e1z = q.Vert[c1 * 3 + 2] - q.Vert[c0 * 3 + 2];
            float e2x = q.Vert[c2 * 3] - q.Vert[c0 * 3];
            float e2y = q.Vert[c2 * 3 + 1] - q.Vert[c0 * 3 + 1];
            float e2z = q.Vert[c2 * 3 + 2] - q.Vert[c0 * 3 + 2];
            float nx = e1y * e2z - e1z * e2y;
            float ny = e1z * e2x - e1x * e2z;
            float nz = e1x * e2y - e1y * e2x;
            if (nx * outX + ny * outY + nz * outZ < 0)
            {
                int t = c1; c1 = c3; c3 = t;
                nx = -nx; ny = -ny; nz = -nz;
            }

            // 每个面的法线按面积加权累加到它那 4 个 cell 上，最后取一次平均，
            // 顶点用相邻面的平均法线着色，棱角就不会硬邦邦地折一下。
            q.NormalAcc[c0 * 3] += nx; q.NormalAcc[c0 * 3 + 1] += ny; q.NormalAcc[c0 * 3 + 2] += nz;
            q.NormalAcc[c1 * 3] += nx; q.NormalAcc[c1 * 3 + 1] += ny; q.NormalAcc[c1 * 3 + 2] += nz;
            q.NormalAcc[c2 * 3] += nx; q.NormalAcc[c2 * 3 + 1] += ny; q.NormalAcc[c2 * 3 + 2] += nz;
            q.NormalAcc[c3 * 3] += nx; q.NormalAcc[c3 * 3 + 1] += ny; q.NormalAcc[c3 * 3 + 2] += nz;

            int b0 = vOut;
            int[] order = { c0, c1, c2, c3 };

            // 投影主轴：面积最大的那个法线分量，决定用哪两个轴去查贴图
            float ax = Math.Abs(nx), ay = Math.Abs(ny), az = Math.Abs(nz);
            int proj = (ax >= ay && ax >= az) ? AxisX : (ay >= az ? AxisY : AxisZ);

            // 面所在位置的局部平滑权重：低权重的地方用平面法线，棱角保持锐利
            float wq = QuadWeight(q, c0, c1, c2, c3);

            for (int n = 0; n < 4; n++)
            {
                int c = order[n];
                int vi = vOut + n;
                MeshData m = q.Mesh;

                float vx3 = q.Vert[c * 3], vy3 = q.Vert[c * 3 + 1], vz3 = q.Vert[c * 3 + 2];
                m.xyz[vi * 3] = vx3;
                m.xyz[vi * 3 + 1] = vy3;
                m.xyz[vi * 3 + 2] = vz3;

                if (wq < 0.15f)
                    m.Flags[vi] = VertexFlags.PackNormal(nx, ny, nz);   // 平面法线：方块棱角
                else
                    m.Flags[vi] = VertexFlags.PackNormal(q.Normals[c * 3], q.Normals[c * 3 + 1], q.Normals[c * 3 + 2]);
                if (q.ViCell != null) q.ViCell[vi] = c;

                // UV：按投影主轴做平面映射，固定每 UvPeriod 格一张贴图。
                // 不用原版"每体素随机窗口"的写法，因为顶点是连续插值的，
                // 随机窗口会被插值抹平，出来的整片颜色发死。
                float s = proj == AxisX ? vz3 : vx3;
                float t = proj == AxisY ? vz3 : vy3;
                float u01 = Frac(s / UvPeriod);
                float v01 = Frac(t / UvPeriod);

                m.Uv[vi * 2] = q.Tex.x1 + 0.5f * q.FlipU + u01 * (q.TileU - q.FlipU);
                m.Uv[vi * 2 + 1] = q.Tex.y1 + 0.5f * q.FlipV + v01 * (q.TileV - q.FlipV);

                // 渣（体素值 2 及以上）按原版规则压暗，金属记 0
                int ivx = Clamp((int)Math.Floor(vx3 * 16f), 0, q.Packed.Len - 1);
                int ivz = Clamp((int)Math.Floor(vz3 * 16f), 0, q.Packed.Wid - 1);
                int ivy = Clamp((int)Math.Floor((vy3 - 0.625f) * 16f) - q.Packed.MinY, 0, q.Packed.Thk - 1);
                byte mat = VoxelAt(q.Packed, ivx, ivy, ivz);
                byte darken = 0;
                if (mat != 0 && mat != 1)
                    darken = (byte)GameMath.Clamp(10 * (Math.Abs(ivx - 8) + Math.Abs(ivz - 8) + Math.Abs(ivy - 2)), 100, 250);

                m.CustomBytes.Values[vi] = darken;
                m.Rgba[vi * 4] = 255;
                m.Rgba[vi * 4 + 1] = 255;
                m.Rgba[vi * 4 + 2] = 255;
                m.Rgba[vi * 4 + 3] = 255;
            }

            q.Mesh.AddTextureId(q.Tex.atlasTextureId);

            // 每个四边形一个面标记（1..6），供地形网格化算顶点光照明暗。
            // MeshDataIndex 本身已经是 index+1（1..6），不能再加一，否则会越界。
            byte faceId = axis == AxisX
                ? (byte)(outX > 0 ? BlockFacing.EAST : BlockFacing.WEST).MeshDataIndex
                : axis == AxisY
                    ? (byte)(outY > 0 ? BlockFacing.UP : BlockFacing.DOWN).MeshDataIndex
                    : (byte)(outZ > 0 ? BlockFacing.SOUTH : BlockFacing.NORTH).MeshDataIndex;
            q.Mesh.XyzFaces[q.QuadIndex++] = faceId;

            q.Mesh.Indices[iOut++] = b0;
            q.Mesh.Indices[iOut++] = b0 + 1;
            q.Mesh.Indices[iOut++] = b0 + 2;
            q.Mesh.Indices[iOut++] = b0;
            q.Mesh.Indices[iOut++] = b0 + 2;
            q.Mesh.Indices[iOut++] = b0 + 3;

            vOut += 4;
        }

        private static byte VoxelAt(Packed p, int vx, int vy, int vz)
        {
            int y = p.MinY + vy;
            if (vx < 0 || vz < 0 || y < 0 || vx >= p.DimX || y >= p.DimY || vz >= p.DimZ) return 0;
            return p.Voxels[vx, y, vz];
        }

        private static int Clamp(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);

        private static TextureAtlasPosition AtlasPosition(ICoreClientAPI capi, ItemStack stack)
        {
            string metal = null;
            var variant = stack.Collectible?.Variant;
            if (variant != null) variant.TryGetValue("metal", out metal);
            if (string.IsNullOrEmpty(metal)) metal = "iron";
            try
            {
                Block ingot = capi.World.GetBlock(new AssetLocation("ingotpile"));
                if (ingot == null) return null;
                return capi.BlockTextureAtlas.GetPosition(ingot, metal, false);
            }
            catch
            {
                return null;
            }
        }

        private static void Link(int from, int to, float[] sum, int[] deg, float[] vert, bool[] has)
        {
            if (to < 0 || to >= has.Length || !has[to]) return;
            sum[from * 3] += vert[to * 3];
            sum[from * 3 + 1] += vert[to * 3 + 1];
            sum[from * 3 + 2] += vert[to * 3 + 2];
            deg[from]++;
        }

        // ---------------- 哈希 ----------------

        /// <summary>
        /// 几何哈希：同形状、同材质、同模式、同倍率 → 同一份网格。
        /// 用 FNV-1a 走一遍打包后的体素，比逐字节比较便宜得多。
        /// </summary>
        public static string Hash(Packed p, string mode)
        {
            uint h = 2166136261;
            byte[,,] v = p.Voxels;
            int lx = v.GetLength(0), ly = v.GetLength(1), lz = v.GetLength(2);
            for (int x = 0; x < lx; x++)
            for (int y = 0; y < ly; y++)
            for (int z = 0; z < lz; z++)
            {
                h = (h ^ v[x, y, z]) * 16777619u;
            }
            h = (h ^ (uint)p.Len) * 16777619u;
            h = (h ^ (uint)p.Wid) * 16777619u;
            h = (h ^ (uint)p.Thk) * 16777619u;
            h = (h ^ (uint)Math.Round(p.Size * 1000f)) * 16777619u;
            h = (h ^ (uint)(mode == ModeSmooth ? 7 : 1)) * 16777619u;
            return h.ToString("x8");
        }
    }
}
