using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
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

        /// <summary>
        /// 整体敲薄的目标厚度（单位：体素）：0 = 没敲过，0.75 / 0.5 / 0.25 是砧上的三档。
        /// 存绝对值而不是倍率——料本来是 2 格还是 3 格厚，"敲到 0.5 格"都该是一个结果。
        /// </summary>
        public const string ThinAttr = "ffThinVox";

        /// <summary>这一件被敲到的目标厚度（体素），没敲过是 0。</summary>
        public static float ThinTargetOf(ItemStack stack)
        {
            float t = stack?.Attributes?.GetFloat(ThinAttr, 0f) ?? 0f;
            return t < 0f ? 0f : t;
        }

        /// <summary>
        /// 厚度倍率 = 目标厚度 / 料原本的厚度。只作用于平滑外观的厚度方向，
        /// 长度、宽度、落点都不动。
        /// </summary>
        public static float ThinRatio(ItemStack stack, Packed p)
        {
            float tgt = ThinTargetOf(stack);
            if (tgt <= 0f) return 1f;
            int orig = p.MaxY - p.MinY + 1;
            if (orig <= 0) return 1f;
            float r = tgt / orig;
            if (r > 1f) r = 1f;
            if (r < 0.03f) r = 0.03f;
            return r;
        }

        /// <summary>敲薄档位限制：太薄就没有实体感了，顺手挡住乱写的数。</summary>
        public static float ClampThinTarget(float t)
        {
            if (t > 8f) return 8f;
            if (t < 0.25f) return 0.25f;
            return t;
        }

        /// <summary>
        /// 刃口朝向的宽度轴镜像：-1 / 缺省 = 按已画刃线自动判断（刃口永远朝手持的下方），
        /// 0 / 1 = 玩家手动指定（/freeforge handflip 写这个属性）。
        /// </summary>
        public const string MirrorAttr = "ffMirrorZ";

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
            => Pack(voxels, flip, size, true);

        /// <param name="orient">
        /// 是否按"哪头轻哪头是握把"自动定朝向。成品武器要（刀柄端固定在 0），
        /// 砧上的胚料/工件绝对不能：胚料是毛坯，两头的体素数量随敲击随时变，
        /// 一旦凑巧变了，整块工件就被 180° 翻过来画 —— 玩家看到的就是"放上去被镜像了"，
        /// 而且撞出的位置和看到的呈镜像关系，敲起来像反方向。
        /// 给 false 时保持原网格轴向、不翻转。
        /// </param>
        public static Packed Pack(byte[,,] voxels, int flip, float size, bool orient)
        {
            var p = new Packed { Valid = false };
            if (voxels == null) return p;

            int dimY = voxels.GetLength(1);
            int dimX = voxels.GetLength(0);
            int dimZ = voxels.GetLength(2);

            int[] b = Bounds(voxels);
            int minX = b[0], maxX = b[1], minY = b[2], maxY = b[3], minZ = b[4], maxZ = b[5];
            if (maxX < 0 || maxZ < 0 || maxY < 0) return p;

            // 长宽相等时，胚料一律按"长度沿 x"（原版网格就是 x 轴），
            // 免得同一个工件在两次摆放之间被换成沿 z 打包、看着像转了 90°
            bool lengthZ = orient ? (maxZ - minZ) >= (maxX - minX) : (maxZ - minZ) > (maxX - minX);

            int wMin = EndWeight(voxels, lengthZ, false, minX, maxX, minZ, maxZ);
            int wMax = EndWeight(voxels, lengthZ, true, minX, maxX, minZ, maxZ);
            bool gripAtMaxEnd;
            if (!orient)
            {
                gripAtMaxEnd = flip != 0;
            }
            else
            {
                gripAtMaxEnd = wMax < wMin;
                if (wMin == wMax) gripAtMaxEnd = false;
                if (flip != 0) gripAtMaxEnd = !gripAtMaxEnd;
            }

            int pLen = lengthZ ? (maxZ - minZ + 1) : (maxX - minX + 1);
            int pWid = lengthZ ? (maxX - minX + 1) : (maxZ - minZ + 1);
            byte[,,] packed = new byte[pLen, dimY, pWid];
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
            p.Len = pLen;
            p.Wid = pWid;
            p.Thk = maxY - minY + 1;
            p.MinY = minY;
            p.MaxY = maxY;
            p.LengthZ = lengthZ;
            p.GripAtMaxEnd = gripAtMaxEnd;
            p.Size = size;
            p.DimX = pLen;
            p.DimY = dimY;
            p.DimZ = pWid;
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

            /// <summary>
            /// 2D 有符号距离（按列，1/4 体素一格）：保留区内为正、外为负，已经平滑过。
            /// 方块外观靠它的零等值线裁边：掩码边界是一格一格的台阶，平滑之后
            /// 那条 45° 台阶的零等值线正好落在斜线上，照着它裁出来的边才是直的。
            /// </summary>
            public float[] Pin;
            public int PinW, PinH;

            public float At(int i, int j, int k) => Data[i + j * W + k * W * H];

            /// <summary>
            /// 沿宽度轴镜像（k ↔ D-1-k）。用于"刃口朝下"：直接把形状翻过来，
            /// 位置、尺寸、包围盒都不变，所以不用碰任何手持变换，手上的落点不会有偏差。
            /// </summary>
            public void MirrorZ()
            {
                for (int k = 0; k < D / 2; k++)
                for (int j = 0; j < H; j++)
                for (int i = 0; i < W; i++)
                {
                    int a = i + j * W + k * W * H;
                    int b = i + j * W + (D - 1 - k) * W * H;
                    float t = Data[a];
                    Data[a] = Data[b];
                    Data[b] = t;
                }

                // 2D 距离图也得跟着翻，不然"刃口朝下"以后裁边会照老位置切
                if (Pin != null && PinW > 0 && PinH > 0)
                {
                    for (int z = 0; z < PinH / 2; z++)
                    for (int x = 0; x < PinW; x++)
                    {
                        int a = x + z * PinW;
                        int b = x + (PinH - 1 - z) * PinW;
                        float t = Pin[a];
                        Pin[a] = Pin[b];
                        Pin[b] = t;
                    }
                }
            }

            /// <param name="cutDist">
            /// 可选的 2D 距离图（子格单位，平方前）：到"被磨掉的格子"的距离。
            /// 有它时靠近切边的列会收薄，把 1/16 的等高楼梯变成连续斜面。
            /// </param>
            /// <param name="bevelSub">收薄过渡宽度（子格）。0 = 不收薄。</param>
            /// <param name="minHalfSub">收薄的下限半厚（子格）。</param>
            /// <param name="edgeTaper">每列的开刃强度（0~1）；null = 整圈都按完整楔形收薄（旧行为）。</param>
            public static Field3D Build(Packed p, Mask2D mask,
                float[] cutDist = null, float bevelSub = 0f, float minHalfSub = 0f, float[] edgeTaper = null)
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
                        // 整体敲薄：只压厚度，列中心不动，所以长度、宽度、落点都不变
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
                                float str = edgeTaper != null ? edgeTaper[sx + sz * lSub] : 1f;
                                // 整体敲薄之后 half 可能比收薄下限还小，先把下限压到半厚的一半，
                                // 否则这一列根本收不动，薄料看起来还是一条没有刃口的方条
                                float mh = minHalfSub > half * 0.5f ? half * 0.5f : minHalfSub;
                                float shrunk = half - (half - mh) * t * str;
                                if (shrunk < mh) shrunk = mh;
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
            public static Field3D BuildAnalytic(Packed p, List<WeaponRefine.Stroke> strokes,
                float[] edgeTaper = null)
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
                            hh = EdgeHalf(hh, pind, bevel, minHalf, edgeTaper, ci, wSub);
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
                List<WeaponRefine.CutRec> cuts, float[] edgeTaper = null, int pinSmooth = -1)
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
                float[] cutLin = new float[lSub * wSub];   // 只算"沿直线切到料边"的那种刀口
                for (int ci = 0; ci < cutBest.Length; ci++) { cutBest[ci] = float.MaxValue; cutLin[ci] = float.MaxValue; }
                if (useCuts)
                {
                    for (int z = 0; z < wSub; z++)
                    for (int x = 0; x < lSub; x++)
                    {
                        int ci = x + z * lSub;
                        float wx = x + 0.5f, wz = z + 0.5f;
                        float best = float.MaxValue;
                        float bestL = float.MaxValue;
                        for (int s = 0; s < cuts.Count; s++)
                        {
                            float d = WeaponRefine.CutSignedDist(cuts[s], wx, wz);
                            if (d < best) best = d;
                            if (cuts[s].Extend && d < bestL) bestL = d;
                        }
                        cutBest[ci] = best;
                        cutLin[ci] = bestL;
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

                // 贴着包围盒的那一圈也是轮廓：网格外的格子不在数组里，EDT 找不到"外部种子"，
                // pind 会一直是无穷大，刃口和收薄在刀身长边上就完全不生效（看起来"怎么磨都没刃"）。
                // 把贴着数组边缘的料格当成"离轮廓半格"，pind 才等于 0.5。
                for (int z = 0; z < wSub; z++)
                for (int x = 0; x < lSub; x++)
                {
                    if (!occ[x + z * lSub]) continue;
                    if (x == 0 || x == lSub - 1 || z == 0 || z == wSub - 1)
                        din[x + z * lSub] = 0.25f;
                }

                Edt2D(din, lSub, wSub);
                Edt2D(dout, lSub, wSub);

                float[] pin = new float[lSub * wSub];
                for (int ci = 0; ci < pin.Length; ci++)
                {
                    pin[ci] = occ[ci] ? (float)Math.Sqrt(din[ci]) : -(float)Math.Sqrt(dout[ci]);
                    if (useCuts && cutBest[ci] < pin[ci] && cutBest[ci] < 1.5f) pin[ci] = cutBest[ci];
                }

                // 轮廓圆化：体素掩码的边界是 90° 的格子台阶，直接拿它的距离当等值面，
                // 侧影就是一条楼梯（打磨出来也是一层层方块）。对这张有符号距离做几遍
                // 5x5 二项式平滑，凸角会外鼓、凹角会内收，楼梯变成连续弧线。
                // 体素形变模式传 pinSmooth=0：那边要的正是"长直边 + 单格台阶"的手绘体素轮廓。
                SmoothPin(pin, lSub, wSub, pinSmooth >= 0 ? pinSmooth : (rb?.outlineSmooth ?? 6));

                // 平滑会把刀口和料边相交的那个角磨圆，斜切边两头就跟着弯一下，看起来像折了一刀。
                // 只在紧贴轮廓的那一条带上（离轮廓 1.5 格以内）改回"到刀口那条线的精确距离"：切边就是一条纯直线，两头是干净的尖角。
                if (useCuts)
                {
                    for (int ci = 0; ci < pin.Length; ci++)
                        if (cutLin[ci] < 2.5f && Math.Abs(pin[ci]) < 1.5f) pin[ci] = cutLin[ci];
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
                            hh = EdgeHalf(hh, pind, bevel, minHalf, edgeTaper, ci, wSub);
                            float dy = Math.Abs(sy + 0.5f - colC[ci]);
                            v = Math.Min(pind, hh - dy);
                        }
                    }
                    f.Data[i + j * f.W + k * f.W * f.H] = v;
                }

                // 只在等值面附近做几轮轻平均：把 1/4 体素的台阶化成连续弧面，
                // 远处的场不动，所以方方正正的部位、接角的尖锐都不受影响。
                // 体素形变模式不做：那里要的是整格跳动的手绘轮廓，抹平就又变成均匀斜线了。
                if (pinSmooth != 0) BlurBand(f, 1, 1.5f);

                // 把这张 2D 距离图带出去：方块外观要照它的零等值线裁边（掩码的台阶就不再露出来）
                f.Pin = pin;
                f.PinW = lSub;
                f.PinH = wSub;

                return f;
            }

            /// <summary>
            /// 对 2D 有符号距离做几遍 5x5 的二项式平滑（相当于每遍一次 σ≈1 子格的模糊）。
            /// 体素边界的台阶是一个体素（4 子格）高，3 格以内的小核根本磨不平，
            /// 所以这里用宽一点的核、默认 6 遍，累积起来才有"楼梯变弧线"的效果。
            /// </summary>
            private static void SmoothPin(float[] pin, int w, int h, int passes)
            {
                if (pin == null || passes <= 0 || w < 5 || h < 5) return;
                float[] tmp = new float[pin.Length];
                int[] k = { 1, 4, 6, 4, 1 };

                for (int p = 0; p < passes; p++)
                {
                    Array.Copy(pin, tmp, pin.Length);
                    for (int z = 0; z < h; z++)
                    for (int x = 0; x < w; x++)
                    {
                        float sum = 0f, wsum = 0f;
                        for (int dz = -2; dz <= 2; dz++)
                        {
                            int nz = z + dz;
                            if (nz < 0 || nz >= h) continue;
                            int kz = k[dz + 2];
                            for (int dx = -2; dx <= 2; dx++)
                            {
                                int nx = x + dx;
                                if (nx < 0 || nx >= w) continue;
                                float wt = kz * k[dx + 2];
                                sum += tmp[nx + nz * w] * wt;
                                wsum += wt;
                            }
                        }
                        if (wsum > 0f) pin[x + z * w] = sum / wsum;
                    }
                }
            }

            /// <summary>
            /// 一列的半厚。分两种部位：
            ///   没画刃线（或在刃线影响范围外）：沿用旧的整圈圆弧收薄，再按 edgeBluntTaper 打折扣 —— 厚背。
            ///   画了刃线：在 edgeWedgeSub 的宽度内按直线收到 edgeApexSub —— 窄而直的刃面，侧看有明确的棱。
            /// 两种之间按 edgeTaper 连续混合，所以刃线首尾不会有台阶。
            /// edgeTaper = null 表示这把没有刃线数据，整圈按旧行为（与 0.6.48 外观一致）。
            /// </summary>
            private static float EdgeHalf(float hh, float pind, float bevel, float minHalf,
                float[] edgeTaper, int ci, float wSub)
            {
                if (pind <= 0f || hh <= 0f) return hh;

                // 敲薄过的料半厚可能比收薄下限还小：下限跟着一起降，不然刃口收不动
                if (minHalf > hh * 0.5f) minHalf = hh * 0.5f;

                // 1) 旧外观：圆弧刃口，half ∝ sqrt(1-(1-t)^2)，边界处薄、到 bevel 处与整厚相切
                float arcTgt = hh;
                if (bevel > 0f)
                {
                    float t = pind / bevel;
                    if (t > 1f) t = 1f;
                    float arc = (float)Math.Sqrt(1f - (1f - t) * (1f - t));
                    arcTgt = minHalf + (hh - minHalf) * arc;
                    if (arcTgt > hh) arcTgt = hh;
                }

                if (edgeTaper == null || ci < 0 || ci >= edgeTaper.Length) return arcTgt;

                RefineBalance rb = WeaponBalance.Cfg?.refine;
                float bm = rb?.edgeBluntTaper ?? 0.22f;
                if (bm < 0f) bm = 0f; else if (bm > 0.98f) bm = 0.98f;

                // 2) 没画到的部位：在旧圆弧基础上打折扣，留下厚度当刀背
                float unmarked = hh + (arcTgt - hh) * bm;

                float str = edgeTaper[ci];
                float s = (str - bm) / (1f - bm);
                if (s <= 0f) return unmarked;
                if (s > 1f) s = 1f;

                // 3) 画到的部位：窄、直的斜面，刃尖更薄
                float wid = rb?.edgeWedgeSub ?? 9f;
                if (wid < 1f) wid = 1f;
                // 斜面宽度不能超过料宽的一半：2 体素宽的窄条上，7 子格的斜面已经盖满整个截面，
                // 结果是整条边被削成零厚度、网格直接破洞（看着像"少了一截"）
                float wCap = wSub * 0.45f;
                if (wCap > 1f && wid > wCap) wid = wCap;
                float apex = rb?.edgeApexSub ?? 0.5f;
                // 1/64 的场在厚度上至少要留一个采样点：半厚 < 0.6 时这一列的采样值全为负，
                // 网格就会在整条边上缺口。0.6 子格 = 0.15 体素，视觉上已经是一条细亮线了。
                if (apex < 0.6f) apex = 0.6f;
                if (apex > hh) apex = hh;

                float t2 = pind / wid;
                if (t2 > 1f) t2 = 1f;
                // 指数 > 1 时刃口前段更薄：从刃线往里先几乎不收，到 wedge 末端才迅速回到整厚，
                // 侧看是一条很窄的亮线 + 一段陡坡，比线性斜面"利"得多
                float pw = rb?.edgeWedgePow ?? 1f;
                if (pw > 1.01f) t2 = (float)Math.Pow(t2, pw);
                float marked = apex + (hh - apex) * t2;

                float res = unmarked + (marked - unmarked) * s;
                return res < hh ? res : hh;
            }

            /// <summary>
            /// 开刃强度图：俯视每列 0~1。1 = 落在玩家画的刃线上，按完整楔形收薄；
            /// 0 = 离刃线远，按 edgeBluntTaper 只留一点倒角。
            /// 返回 null 表示这把没有刃线数据（沿用旧的整圈收薄）。
            /// </summary>
            public static float[] EdgeTaperMap(Packed p, List<float[]> edges)
            {
                if (edges == null || edges.Count == 0) return null;

                RefineBalance rb = WeaponBalance.Cfg?.refine;
                float feather = rb?.edgeFeatherSub ?? 12f;
                float blunt = rb?.edgeBluntTaper ?? 0.22f;
                if (feather < 1f) feather = 1f;
                if (blunt < 0f) blunt = 0f;
                if (blunt > 1f) blunt = 1f;

                int lSub = p.Len * SubDiv, wSub = p.Wid * SubDiv;
                // 刃线影响宽度不能超过料宽的一半：超了就是整条料都在收薄，
                // 两侧都画刃线时中间会撞成一张纸（看着像树叶/针，不再是刀）
                float halfW = wSub * 0.5f;
                if (feather > halfW) feather = halfW < 2f ? 2f : halfW;

                var map = new float[lSub * wSub];
                for (int z = 0; z < wSub; z++)
                for (int x = 0; x < lSub; x++)
                {
                    float wx = x + 0.5f, wz = z + 0.5f;
                    float best = float.MaxValue;
                    for (int s = 0; s < edges.Count; s++)
                    {
                        float d = PolyDist(edges[s], wx, wz, false);
                        if (d < best) best = d;
                    }

                    float t = 1f - best / feather;
                    if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
                    map[x + z * lSub] = blunt + (1f - blunt) * t;
                }
                return map;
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
            => Build(capi, stack, voxels, mode, SizeOf(stack), true);

        /// <summary>同上，但缩放由调用方给定（胚料不是按 forgeSize 缩放的，它一直是 1:1）。</summary>
        public static MeshData Build(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels, string mode, float size,
            bool clipHandle = true, bool orient = true)
        {
            var p = Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0),
                size, orient);
            if (!p.Valid) return null;

            if (mode == ModeSmooth)
            {
                MeshData smooth = null;
                bool cube = WeaponBalance.Cfg?.refine?.cubeRender ?? true;
                try { smooth = BuildSmooth(capi, stack, p, voxels, cube, clipHandle); }
                catch (Exception e) { capi?.Logger?.Warning("[freeforge] 平滑网格失败，退回方块：{0}", e.Message); }
                if (smooth != null) return smooth;
                // 平滑失败就退回方块，绝不让手上出现"没有模型"
            }
            return BuildVoxel(capi, stack, p, voxels);
        }

        /// <summary>方块网格：直接交给原版 GenMesh（长件由 AnvilLong 的补丁自动切片）。</summary>
        private static MeshData BuildVoxel(ICoreClientAPI capi, ItemStack stack, Packed p, byte[,,] origVoxels)
        {
            return ItemWorkItem.GenMesh(capi, stack, origVoxels ?? p.Voxels);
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
        /// <summary>
        /// 这一列刃口该不该镜像：属性里写了就按属性，没写就按刃线的 z 均值判断。
        /// 手持时模型 +z 朝下，所以让刃口落在 +z 一侧，拿在手里刃口就是朝下的。
        /// </summary>
        private static bool ShouldMirrorZ(ItemStack stack, Packed p, List<float[]> edges)
        {
            if (stack?.Attributes == null) return false;

            int manual = stack.Attributes.GetInt(MirrorAttr, -1);
            if (manual >= 0) return manual == 1;

            if (edges == null || edges.Count == 0) return false;

            double sum = 0;
            long n = 0;
            for (int s = 0; s < edges.Count; s++)
            {
                float[] e = edges[s];
                for (int i = 1; i < e.Length; i += 2) { sum += e[i]; n++; }
            }
            if (n == 0) return false;

            return (sum / n) < p.Wid * SubDiv * 0.5f;
        }

        /// <summary>这一把当前实际用的刃口镜像（属性优先，否则按刃线自动判断），命令用。</summary>
        public static bool EffectiveMirror(ItemStack stack)
        {
            if (stack?.Attributes == null) return false;

            int manual = stack.Attributes.GetInt(MirrorAttr, -1);
            if (manual >= 0) return manual == 1;

            try
            {
                byte[,,] voxels = ItemWorkItem.GetVoxels(stack);
                if (voxels == null) return false;
                Packed p = Pack(voxels, stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0),
                    WeaponMeshBuilder.SizeFor(stack));
                if (!p.Valid) return false;
                return ShouldMirrorZ(stack, p, WeaponRefine.LoadEdges(stack, voxels, p));
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 把 1/64 的轮廓掩码按整格（1/16）量化：一列 4x4 子格里过半有料就整列算有料。
        /// 目的只有一个——让侧影回到"手绘体素"的观感：直的地方是长直边，拐的地方是单格台阶，
        /// 而不是每 1/4 体素挪一下的那种均匀斜线。厚度方向仍然是细的（1/4 体素）。
        /// </summary>
        private static void QuantizeMaskToVoxels(Mask2D mask)
        {
            if (mask == null) return;
            int vw = mask.W / SubDiv, vh = mask.H / SubDiv;
            int halfSq = SubDiv * SubDiv / 2;

            for (int vz = 0; vz < vh; vz++)
            for (int vx = 0; vx < vw; vx++)
            {
                int c = 0;
                for (int dz = 0; dz < SubDiv; dz++)
                for (int dx = 0; dx < SubDiv; dx++)
                    if (mask.Get(vx * SubDiv + dx, vz * SubDiv + dz)) c++;
                if (c == 0 || c == SubDiv * SubDiv) continue;

                bool solid = c > halfSq;
                for (int dz = 0; dz < SubDiv; dz++)
                for (int dx = 0; dx < SubDiv; dx++)
                    mask.Set(vx * SubDiv + dx, vz * SubDiv + dz, solid);
            }
        }

        private static MeshData BuildSmooth(ICoreClientAPI capi, ItemStack stack, Packed p, byte[,,] source,
            bool cube = false, bool clipHandle = true)
        {
            Mask2D mask = Mask2D.FromPacked(p);

            // 整体敲薄的倍率：0.75 / 0.5 / 0.25 三档都在砧上敲出来，这里只管按倍率压厚度
            float thin = ThinRatio(stack, p);

            // 体素形变模式的"原版外观"：直接按存下来的体素出方块，不建距离场。
            // 距离场那套（刃口楔形、轮廓距离、收薄）会把只有 1 格宽的部位削没，
            // 锤出来的刀茎就是这么丢的；这里一个体素就是一个方块，形状不会再被改。
            //
            // 但一旦精修过（存了掩码或刀口）就不能再走这条路：它是拿原始体素出方块的，
            // 掩码和刀口一概不看——这就是"面板里切了半天、手上那把一点没变"的正主。
            // 有精修数据时改走下面的建场 + 逐格方块，形状照样是方块调子，但会跟着切。
            List<WeaponRefine.CutRec> cutsEarly = WeaponRefine.LoadCuts(stack);
            Mask2D refinedEarly = WeaponRefine.LoadMask(stack, source, p);
            bool anyRefine = refinedEarly != null || cutsEarly.Count > 0;
            // 方块外观：不再走平滑场。平滑场（Surface Nets）会沿轮廓倒角收薄，
            // 边缘被削成"中间宽两边刃口收窄"的体积感，切面也不平。
            // 切面统一交给网格裁剪（PlaneCut.ClipMesh）做平整，外观保持方块。
            return EmitVoxelBoxes(capi, stack, p, thin, clipHandle);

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

            // 体素形变模式：先把轮廓按整格（1/16）量化，弧线才会变成"长直边 + 单格跳台阶"，
            // 和原版弯刀 / 镰刀那种手绘体素轮廓一个调子；不量化的话每 1/4 体素就跳一下，看着全是斜线。
            // 有刀口时不量化：那会把切边重新凑成整格台阶，正好是要避免的锯齿。
            if (cube && cutsEarly.Count == 0) QuantizeMaskToVoxels(mask);

            Field3D field;
            List<WeaponRefine.Stroke> strokes = WeaponRefine.LoadStrokes(stack, source, p);

            // 刃线：只有玩家在"刃口模式"里画过的位置才收成真正的楔形，
            // 其余部位只留一点倒角（edgeBluntTaper），刀背才不会被磨成纸片。
            float[] edgeTaper = null;
            List<float[]> edges = null;
            try
            {
                edges = WeaponRefine.LoadEdges(stack, source, p);
                edgeTaper = Field3D.EdgeTaperMap(p, edges);
                if (edges.Count > 0)
                {
                    capi?.Logger?.Notification("[freeforge] 刃线参与建场：{0} 段、总长 {1:0.#} 体素",
                        edges.Count, WeaponRefine.EdgeLengthSub(edges) / SubDiv);
                }
            }
            catch (Exception e)
            {
                capi?.Logger?.Warning("[freeforge] 刃线读取失败，按旧外观建场：{0}", e.Message);
            }

            // 刃带标记：edgeTaper 够强的列就是被楔形收薄的那条带，
            // 渲染时这一带单独用更亮的刃口贴图，刃线和刀身当场分开。
            byte[] edgeBand = null;
            if (edgeTaper != null && edgeTaper.Length > 0)
            {
                float bandTh = WeaponBalance.Cfg?.refine?.edgeBandTaper ?? 0.55f;
                edgeBand = new byte[edgeTaper.Length];
                for (int ci = 0; ci < edgeTaper.Length; ci++)
                    edgeBand[ci] = edgeTaper[ci] >= bandTh ? (byte)1 : (byte)0;
            }

            // 刀口是最后一道工序：只要存过刀口，就一律按"掩码 + 刀口"建场。
            // 以前这里先看折线，只要还剩一条老折线就走进另一条分支、把刀口整个忽略——
            // 表现就是"面板里切掉了，手上那把一点没变"。
            List<WeaponRefine.CutRec> cutsS = cutsEarly;
            if (cutsS.Count > 0 || refined != null || edgeTaper != null)
            {
                field = Field3D.BuildAnalyticFromMask(p, mask, cutsS, edgeTaper, cube ? 0 : -1);
                capi?.Logger?.Notification("[freeforge] 建场：掩码+刀口（刀口 {0} 段、掩码 {1}、折线 {2} 条）",
                    cutsS.Count, refined != null ? "有" : "无", strokes.Count);
            }
            else if (strokes.Count > 0)
            {
                // 有折线就走解析式：边界是直线，等值面插值能落在格子中间，不再是 1/64 小台阶
                field = Field3D.BuildAnalytic(p, strokes, edgeTaper);
            }
            else
            {
                field = Field3D.Build(p, mask, cutDist, bevelSub, minHalfSub, null);
            }

            // 刃口朝向：默认让画在下侧（小 z）的刃口翻到手持的朝下那一面。
            // 镜像不改包围盒，所以落点、缩放、手持变换全都不用动。
            try
            {
                if (ShouldMirrorZ(stack, p, edges))
                {
                    field.MirrorZ();
                    if (smoothW != null)
                    {
                        var sw2 = new float[smoothW.Length];
                        for (int z = 0; z < swH; z++)
                            Array.Copy(smoothW, z * swW, sw2, (swH - 1 - z) * swW, swW);
                        smoothW = sw2;
                    }
                    if (edgeBand != null)
                    {
                        var eb2 = new byte[edgeBand.Length];
                        int lS = p.Len * SubDiv, wS = p.Wid * SubDiv;
                        for (int z = 0; z < wS; z++)
                            Array.Copy(edgeBand, z * lS, eb2, (wS - 1 - z) * lS, lS);
                        edgeBand = eb2;
                    }
                }
            }
            catch (Exception e)
            {
                capi?.Logger?.Warning("[freeforge] 刃口朝向镜像失败，按原样建场：{0}", e.Message);
            }

            // 体素形变模式：不建连续曲面，把 1/64 场直接体素化成一格格小方块。
            // 形状（刃口楔形、敲薄）全由场的值决定，渲染保留方块硬边和平光。
            if (cube) return EmitCubes(capi, stack, p, field, thin);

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

            // ---- 2.5 整体敲薄 ----
            // 在砧上把整块料压薄，就是在厚度轴上压一次：顶点照常按 1/64 建，然后绕料的
            // 中性层把 y 压到目标厚度。刃面的斜面、圆弧一起被压扁，侧看刃口自然更利；
            // 长度、宽度、落点、材质分区全都不动。压网格而不是压场，是因为 1/64 的场
            // 厚度低于半个体素就没有任何采样点落在料内，会直接开洞。
            if (thin < 0.999f)
            {
                float yc = 0.625f + (p.MinY + p.MaxY + 1) * 0.5f / 16f;
                for (int c0 = 0; c0 < cellCount; c0++)
                {
                    if (!has[c0]) continue;
                    vert[c0 * 3 + 1] = yc + (vert[c0 * 3 + 1] - yc) * thin;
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

            // 刃口贴图这条路还没打通：运行期往方块图集里插图会新增一张图集纹理，
            // 渲染器只绑定初始化时那两张，采样直接落到空白区（看上去整把刀糊成一片米色）。
            // 要真正分贴图，必须让贴图在开局合成图集时就被登记进去；在那之前先回到单贴图。
            float halfU = tex.x2 - tex.x1;

            int atlasW = capi.BlockTextureAtlas.Size.Width;
            int atlasH = capi.BlockTextureAtlas.Size.Height;
            float tileU = halfU;
            float tileV = tex.y2 - tex.y1;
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
                NormalAcc = normalAcc, ViCell = viCell,
                EdgeBand = edgeBand, EdgeLS = p.Len * SubDiv, EdgeWS = p.Wid * SubDiv,
                EdgeUOff = 0f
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

        /// <summary>
        /// 体素形变渲染：把 1/64 场当成体素数组，只在"实心格里挨着空格"处出一张方块面。
        /// 一格 = 1/4 体素，所以最细的台阶是四分之一体素；法线按面算，光是硬的，没有曲面过渡带。
        /// 刃口楔形、整体敲薄都靠场的值表达，压薄仍绕料的中性层做，所以"变薄"和"形变"能同时成立。
        /// 走这条路时贴图只有一张、UV 是平面投影，不会再有曲面网格的串号 / 碎面问题。
        /// </summary>
        /// <summary>
        /// 把这一件的俯视剖面打进日志（每件一次）：上面是体素本身有几格厚，
        /// 下面是 1/64 的场在对应 4x4 子格里实际有几格有料。
        /// 两段一比就知道"锤出来的形状是没进体素，还是进了体素却被场吃掉了"。
        /// </summary>
        private static void LogCubeProfile(ICoreClientAPI capi, ItemStack stack, Packed p, Field3D f)
        {
            if (capi == null || !p.Valid || f == null) return;

            var sb = new System.Text.StringBuilder();
            sb.AppendFormat("len={0} wid={1} thk={2} thin={3:0.##}", p.Len, p.Wid, p.Thk, ThinRatio(stack, p)).Append('\n');

            sb.Append("voxels:").Append('\n');
            for (int vz = p.Wid - 1; vz >= 0; vz--)
            {
                for (int vx = 0; vx < p.Len; vx++)
                {
                    int c = 0;
                    for (int vy = 0; vy < p.DimY; vy++) if (p.Voxels[vx, vy, vz] != 0) c++;
                    sb.Append(c <= 0 ? '.' : (char)('0' + Math.Min(c, 9)));
                }
                sb.Append('\n');
            }

            sb.Append("field:").Append('\n');
            for (int vz = p.Wid - 1; vz >= 0; vz--)
            {
                for (int vx = 0; vx < p.Len; vx++)
                {
                    int c = 0;
                    for (int dz = 0; dz < SubDiv; dz++)
                    for (int dx = 0; dx < SubDiv; dx++)
                        for (int j = 0; j < f.H; j++)
                            if (f.At(vx * SubDiv + dx + 1, j, vz * SubDiv + dz + 1) > 0f) c++;
                    sb.Append(c <= 0 ? '.' : (char)('0' + Math.Min(9, 1 + c / 4)));
                }
                sb.Append('\n');
            }

            Diag.Log(capi, "cube-prof-" + (stack?.Collectible?.Code?.Path ?? "?") + "-" + p.Len + "x" + p.Wid,
                "\n" + sb.ToString());
        }

        /// <summary>
        /// 体素形变渲染（原版外观）：一个体素 = 一个方块，只剔除看不见的面。
        /// 形状完全来自存下来的体素本身 —— 不建距离场、不做刃口收薄、不平滑轮廓，
        /// 所以锤出来的刀茎、宽窄台阶、只有 1 格宽的东西都原样保留。
        /// 敲薄（thin）与分区旋转只作用在整块上，不改形状。
        /// </summary>
        private struct FFEmitQuad
        {
            public float X0, Y0, Z0, X1, Y1, Z1, X2, Y2, Z2, X3, Y3, Z3;
            public float Nx, Ny, Nz;
            public byte Darken;
            public bool EdgeTex;
            public float[] VN;      // 可选：逐顶点法线（4×3），null = 4 个顶点都用 Nx/Ny/Nz
        }

        /// <summary>
        /// 手持网格：逐个体素按刃口上下斜面 + 刀口竖直平面裁成凸块再出网格。
        /// 不拆整网、不做跨轮廓封盖，切面天然贴在各自体素上，贴图沿用连续映射。
        /// 刃线/斜面都在模型坐标里裁，最后才套分区矩阵，所以分区转过的刃口会跟着转。
        /// </summary>
        /// <summary>
        /// 折线修型（折线当墙）：把真正穿过这一格体素（方块坐标 x0b..x1b / z0b..z1b）的
        /// 折线段、以及参考点连向两端点后向外延伸的"影子边界"，换成局部直刀面。
        /// 平面统一用方块单位（1 体素 = 4 子格 = 1/16 方块，即 1 子格 = 1/64 方块）：
        /// Signed(bx,bz) = Nx*bx + Nz*bz + D，Nx/Nz 是单位法线，D 也是方块单位。
        /// 法线朝保留侧，朝哪边由刀面中点两侧各探 0.6 子格的留/磨判定决定（和 CutSignedDist 同一套）。
        /// </summary>
        private static void AddRefCutPlanes(List<WeaponRefine.CutRec> cuts, float x0b, float x1b, float z0b, float z1b,
            List<PlaneCut.Plane> dst)
        {
            float x0 = x0b * 64f, x1 = x1b * 64f, z0 = z0b * 64f, z1 = z1b * 64f;
            const float eps = 0.05f;
            for (int k = 0; k < cuts.Count; k++)
            {
                WeaponRefine.CutRec c = cuts[k];
                if (c?.Pts == null || c.Pts.Length < 4) continue;
                float[] p = c.Pts;
                int m = p.Length / 2;
                bool segHit = false;
                for (int i = 0; i + 1 < m; i++)
                {
                    float ax = p[i * 2], az = p[i * 2 + 1];
                    float dx = p[i * 2 + 2] - ax, dz = p[i * 2 + 3] - az;
                    if (AddRefLinePlane(c, ax, az, dx, dz, 0f, 1f, x0 - eps, x1 + eps, z0 - eps, z1 + eps, dst))
                        segHit = true;
                }
                if (c.UseRef && !segHit)
                {
                    // 端点外沿的影子边界：参考点→端点这条线，只取过了端点之后（t>=0）的那半条。
                    // 只在折线段本身没穿过这一格、且射线在格子里有明显长度时才用（擦角的那种不算，
                    // 否则会把格子里保留的那大块一起当磨掉裁了）。
                    int e0 = 0, e1 = (m - 1) * 2;
                    float rx = c.RefX, rz = c.RefZ;
                    for (int side = 0; side < 2; side++)
                    {
                        int e = side == 0 ? e0 : e1;
                        float ax = p[e], az = p[e + 1];
                        float dx = ax - rx, dz = az - rz;
                        if (dx * dx + dz * dz < 1e-8f) continue;
                        if (!ClipLineParam(ax, az, dx, dz, 0f, float.MaxValue, x0 - eps, x1 + eps, z0 - eps, z1 + eps,
                                out float t0, out float t1)) continue;
                        if ((t1 - t0) * Math.Sqrt(dx * dx + dz * dz) < 1.2f) continue;
                        AddRefLinePlane(c, ax, az, dx, dz, 0f, float.MaxValue, x0 - eps, x1 + eps, z0 - eps, z1 + eps, dst);
                    }
                }
            }
        }

        // 直线 P(t)=a+t*d 在 t∈[tMin,tMax] 内与矩形相交的区间 [o0,o1]
        private static bool ClipLineParam(float ax, float az, float dx, float dz, float tMin, float tMax,
            float x0, float x1, float z0, float z1, out float o0, out float o1)
        {
            float lo = tMin, hi = tMax;
            for (int pass = 0; pass < 2; pass++)
            {
                float a = pass == 0 ? ax : az, d = pass == 0 ? dx : dz;
                float r0 = pass == 0 ? x0 : z0, r1 = pass == 0 ? x1 : z1;
                if (Math.Abs(d) < 1e-9f)
                {
                    if (a < r0 || a > r1) { o0 = o1 = 0f; return false; }
                    continue;
                }
                float ta = (r0 - a) / d, tb = (r1 - a) / d;
                if (ta > tb) { float tmp = ta; ta = tb; tb = tmp; }
                if (ta > lo) lo = ta;
                if (tb < hi) hi = tb;
                if (lo > hi) { o0 = o1 = 0f; return false; }
            }
            o0 = lo; o1 = hi;
            return true;
        }

        private static bool AddRefLinePlane(WeaponRefine.CutRec c, float ax, float az, float dx, float dz,
            float tMin, float tMax, float x0, float x1, float z0, float z1, List<PlaneCut.Plane> dst)
        {
            if (!ClipLineParam(ax, az, dx, dz, tMin, tMax, x0, x1, z0, z1, out float t0, out float t1)) return false;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-6f) return false;
            float nx = -dz / len, nz = dx / len;
            float tm = Math.Clamp((t0 + t1) * 0.5f, tMin, tMax < 1e6f ? tMax : tMin + 64f);
            float mx = ax + dx * tm, mz = az + dz * tm;
            const float probe = 0.6f;
            bool posKeep = WeaponRefine.CutSignedDist(c, mx + nx * probe, mz + nz * probe) > 0f;
            bool negKeep = WeaponRefine.CutSignedDist(c, mx - nx * probe, mz - nz * probe) > 0f;
            if (posKeep == negKeep) return false; // 两侧同为保留/同为磨掉：这里不是这条边界在起作用，不裁
            if (!posKeep) { nx = -nx; nz = -nz; }
            float d = -(nx * ax + nz * az);
            dst.Add(new PlaneCut.Plane { Nx = nx, Ny = 0f, Nz = nz, D = d / 64f });
            return true;
        }

        private struct RefEdge { public float Ax, Az, Bx, Bz; }

        // 折线修型的边界边 = 折线各段 + 收口边（末点→参考点、参考点→首点）。
        // 奇偶判定（CrossedFromRef）的"磨掉区"恰好是这条闭合折线围出来的区域，边界就是这些边。
        private static List<RefEdge> CollectRefEdges(List<WeaponRefine.CutRec> cuts)
        {
            var list = new List<RefEdge>(64);
            for (int k = 0; k < cuts.Count; k++)
            {
                WeaponRefine.CutRec c = cuts[k];
                if (c?.Pts == null || c.Pts.Length < 4) continue;
                float[] p = c.Pts;
                int m = p.Length / 2;
                for (int i = 0; i + 1 < m; i++)
                {
                    float ax = p[i * 2], az = p[i * 2 + 1], bx = p[i * 2 + 2], bz = p[i * 2 + 3];
                    float ddx = bx - ax, ddz = bz - az;
                    if (ddx * ddx + ddz * ddz < 1e-10f) continue;
                    list.Add(new RefEdge { Ax = ax, Az = az, Bx = bx, Bz = bz });
                }
                if (c.UseRef)
                {
                    float rx = c.RefX, rz = c.RefZ;
                    int e = (m - 1) * 2;
                    list.Add(new RefEdge { Ax = p[e], Az = p[e + 1], Bx = rx, Bz = rz });
                    list.Add(new RefEdge { Ax = rx, Az = rz, Bx = p[0], Bz = p[1] });
                }
            }
            return list;
        }

        private static bool RefBoundaryCrosses(List<WeaponRefine.CutRec> cuts, float X0, float Z0, float X1, float Z1)
        {
            List<RefEdge> edges = CollectRefEdges(cuts);
            for (int i = 0; i < edges.Count; i++)
            {
                RefEdge e = edges[i];
                if (ClipLineParam(e.Ax, e.Az, e.Bx - e.Ax, e.Bz - e.Az, 0f, 1f,
                        X0 + 1e-3f, X1 - 1e-3f, Z0 + 1e-3f, Z1 - 1e-3f, out _, out _)) return true;
            }
            return false;
        }

        /// <summary>
        /// 折线修型边界体素的精确足印：方格（子格坐标，1 体素 = 4 子格）减去折线圈出的磨掉区。
        /// 按折线在格里的拐点/交点把方格切成竖条；每条里折线都是互不相交的直线段，
        /// 相邻两条线之间整块保留或整块磨掉（用 CutSignedDist 同一套判定取样），
        /// 保留的就出一块梯形足印（顶/底盖 + 侧壁）。切边就是折线本身、跨格是同一个交点，
        /// 所以拐弯处不会多削、相邻格也不会错位。本格没有折线边界穿过时返回 null。
        /// </summary>
        private static List<FacePoly> BuildRefFootprintFaces(List<WeaponRefine.CutRec> cuts,
            float x0b, float y0, float z0b, float x1b, float y1, float z1b)
        {
            float X0 = x0b * 64f, X1 = x1b * 64f, Z0 = z0b * 64f, Z1 = z1b * 64f;
            const float eps = 1e-3f;
            List<RefEdge> edges = CollectRefEdges(cuts);
            var xsList = new List<float> { X0, X1 };
            bool any = false;
            for (int i = 0; i < edges.Count; i++)
            {
                RefEdge e = edges[i];
                float dx = e.Bx - e.Ax, dz = e.Bz - e.Az;
                if (!ClipLineParam(e.Ax, e.Az, dx, dz, 0f, 1f, X0, X1, Z0, Z1, out _, out _)) continue;
                if (ClipLineParam(e.Ax, e.Az, dx, dz, 0f, 1f, X0 + eps, X1 - eps, Z0 + eps, Z1 - eps, out _, out _)) any = true;
                if (Math.Abs(dx) > 1e-6f)
                {
                    if (e.Ax > X0 + eps && e.Ax < X1 - eps) xsList.Add(e.Ax);
                    if (e.Bx > X0 + eps && e.Bx < X1 - eps) xsList.Add(e.Bx);
                }
                if (Math.Abs(dz) > 1e-6f)
                {
                    for (int zc = 0; zc < 2; zc++)
                    {
                        float zl = zc == 0 ? Z0 : Z1;
                        float t = (zl - e.Az) / dz;
                        if (t <= 0f || t >= 1f) continue;
                        float xi = e.Ax + t * dx;
                        if (xi > X0 + eps && xi < X1 - eps) xsList.Add(xi);
                    }
                }
            }
            if (!any) return null;
            xsList.Sort();
            var xs = new List<float>(xsList.Count);
            for (int i = 0; i < xsList.Count; i++)
                if (xs.Count == 0 || xsList[i] - xs[xs.Count - 1] > eps) xs.Add(xsList[i]);

            var faces = new List<FacePoly>(16);
            var zs = new List<(float z, int e)>(8);
            for (int si = 0; si + 1 < xs.Count; si++)
            {
                float xa = xs[si], xb = xs[si + 1];
                if (xb - xa < eps) continue;
                float xm = (xa + xb) * 0.5f;
                zs.Clear();
                for (int i = 0; i < edges.Count; i++)
                {
                    RefEdge e = edges[i];
                    float dx = e.Bx - e.Ax;
                    if (Math.Abs(dx) < 1e-6f) continue;
                    float t = (xm - e.Ax) / dx;
                    if (t <= 0f || t >= 1f) continue;
                    float z = e.Az + (xm - e.Ax) * (e.Bz - e.Az) / dx;
                    if (z <= Z0 + eps || z >= Z1 - eps) continue;
                    zs.Add((z, i));
                }
                zs.Sort((p, q) => p.z.CompareTo(q.z));
                float prevZ = Z0;
                int prevE = -1;                       // -1 = 方格底边 Z0，-2 = 方格顶边 Z1
                for (int bi = 0; bi <= zs.Count; bi++)
                {
                    float hiZ = bi < zs.Count ? zs[bi].z : Z1;
                    int hiE = bi < zs.Count ? zs[bi].e : -2;
                    if (hiZ - prevZ > eps)
                    {
                        float zm = (prevZ + hiZ) * 0.5f;
                        bool kept = true;
                        for (int k = 0; k < cuts.Count; k++)
                            if (WeaponRefine.CutSignedDist(cuts[k], xm, zm) <= 0f) { kept = false; break; }
                        if (kept)
                        {
                            float loA = FootLineZ(edges, prevE, xa, Z0, Z1);
                            float loB = FootLineZ(edges, prevE, xb, Z0, Z1);
                            float hiA = FootLineZ(edges, hiE, xa, Z0, Z1);
                            float hiB = FootLineZ(edges, hiE, xb, Z0, Z1);
                            if (loA > hiA) loA = hiA;
                            if (loB > hiB) loB = hiB;
                            float ax = xa / 64f, bx = xb / 64f;
                            float laz = loA / 64f, lbz = loB / 64f, haz = hiA / 64f, hbz = hiB / 64f;
                            // 顶/底盖
                            FootAddQuad(faces, ax, y1, laz, bx, y1, lbz, bx, y1, hbz, ax, y1, haz, 0f, 1f, 0f, true);
                            FootAddQuad(faces, ax, y0, laz, bx, y0, lbz, bx, y0, hbz, ax, y0, haz, 0f, -1f, 0f, true);
                            // 下边界（-z 侧）
                            float lnx = 0f, lnz = -1f;
                            if (prevE >= 0) EdgePerp(edges[prevE], -1f, out lnx, out lnz);
                            FootAddQuad(faces, ax, y0, laz, bx, y0, lbz, bx, y1, lbz, ax, y1, laz, lnx, 0f, lnz, false);
                            // 上边界（+z 侧）
                            float hnx = 0f, hnz = 1f;
                            if (hiE >= 0) EdgePerp(edges[hiE], 1f, out hnx, out hnz);
                            FootAddQuad(faces, ax, y0, haz, bx, y0, hbz, bx, y1, hbz, ax, y1, haz, hnx, 0f, hnz, false);
                            // 竖条贴到方格左右边时才出侧面
                            if (Math.Abs(xa - X0) < 1e-4f)
                                FootAddQuad(faces, ax, y0, laz, ax, y0, haz, ax, y1, haz, ax, y1, laz, -1f, 0f, 0f, false);
                            if (Math.Abs(xb - X1) < 1e-4f)
                                FootAddQuad(faces, bx, y0, lbz, bx, y0, hbz, bx, y1, hbz, bx, y1, lbz, 1f, 0f, 0f, false);
                        }
                    }
                    prevZ = hiZ; prevE = hiE;
                }
            }
            return faces;
        }

        private static float FootLineZ(List<RefEdge> edges, int ei, float x, float Z0, float Z1)
        {
            if (ei == -1) return Z0;
            if (ei == -2) return Z1;
            RefEdge e = edges[ei];
            float z = e.Az + (x - e.Ax) * (e.Bz - e.Az) / (e.Bx - e.Ax);
            if (z < Z0) z = Z0; else if (z > Z1) z = Z1;
            return z;
        }

        // 边界边的外法线：wantNz 的符号指定朝哪边（下边界 -1、上边界 +1）
        private static void EdgePerp(RefEdge e, float wantNz, out float nx, out float nz)
        {
            float dx = e.Bx - e.Ax, dz = e.Bz - e.Az;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            nx = -dz / len; nz = dx / len;
            if (nz * wantNz < 0f) { nx = -nx; nz = -nz; }
        }

        private static void FootAddQuad(List<FacePoly> dst,
            float ax, float ay, float az, float bx, float by, float bz,
            float cx, float cy, float cz, float dx, float dy, float dz,
            float nx, float ny, float nz, bool isCap)
        {
            var pts = new List<V3>(4);
            void Try(float x, float y, float z)
            {
                if (pts.Count > 0)
                {
                    V3 l = pts[pts.Count - 1];
                    float ex = l.X - x, ey = l.Y - y, ez = l.Z - z;
                    if (ex * ex + ey * ey + ez * ez < 1e-10f) return;
                }
                pts.Add(new V3(x, y, z));
            }
            Try(ax, ay, az); Try(bx, by, bz); Try(cx, cy, cz); Try(dx, dy, dz);
            while (pts.Count > 1)
            {
                V3 f = pts[0], l = pts[pts.Count - 1];
                float ex = f.X - l.X, ey = f.Y - l.Y, ez = f.Z - l.Z;
                if (ex * ex + ey * ey + ez * ez < 1e-10f) pts.RemoveAt(pts.Count - 1); else break;
            }
            if (pts.Count < 3) return;
            float area = 0f;
            for (int i = 1; i + 1 < pts.Count; i++)
            {
                float ux = pts[i].X - pts[0].X, uy = pts[i].Y - pts[0].Y, uz = pts[i].Z - pts[0].Z;
                float vx = pts[i + 1].X - pts[0].X, vy = pts[i + 1].Y - pts[0].Y, vz = pts[i + 1].Z - pts[0].Z;
                float kx = uy * vz - uz * vy, ky = uz * vx - ux * vz, kz = ux * vy - uy * vx;
                area += 0.5f * (kx * nx + ky * ny + kz * nz);
            }
            if (Math.Abs(area) < 1e-9f) return;
            dst.Add(new FacePoly { Verts = pts, Nx = nx, Ny = ny, Nz = nz, IsCap = isCap });
        }

        private static MeshData EmitVoxelBoxes(ICoreClientAPI capi, ItemStack stack, Packed p, float thin,
            bool clipHandle = true)
        {
            TextureAtlasPosition tex = AtlasPosition(capi, stack);
            if (tex == null) return null;

            TextureAtlasPosition edgeTex = EdgeAtlasPosition(capi, stack, tex);

            int atlasW = capi.BlockTextureAtlas.Size.Width;
            int atlasH = capi.BlockTextureAtlas.Size.Height;
            float flipU = 2f / atlasW;
            float flipV = 2f / atlasH;

            int dx = p.DimX, dy = p.DimY, dz = p.DimZ;
            const float cell = 1f / 16f;
            float yc = 0.625f + p.Thk * cell * 0.5f;

            bool Vox(int x, int y, int z)
                => x >= 0 && y >= 0 && z >= 0 && x < dx && y < dy && z < dz && p.Voxels[x, y, z] != 0;

            List<WeaponSections.Sec> secs = null;
            try { secs = WeaponSections.Load(stack); }
            catch { secs = null; }
            if (secs != null && secs.Count == 0) secs = null;
            if (secs != null)
            {
                for (int i = 0; i < secs.Count; i++)
                {
                    if (secs[i] == null) continue;
                    secs[i].Z0 = 0; secs[i].Z1 = p.Wid * 4;
                }
            }
            SecXform[] secSp = secs != null ? SecTree.Spaces(secs) : null;

            List<PlaneCut.Plane> cutPlanes = null;
            try { cutPlanes = WeaponMeshBuilder.BuildPlaneList(stack); }
            catch { cutPlanes = null; }
            if (cutPlanes != null && cutPlanes.Count == 0) cutPlanes = null;
            int refineCutCount = cutPlanes?.Count ?? 0;

            // 修型折线（折线当墙，点哪块留哪块）：不能拆成无限半平面裁（多段/绕圈会横切整把刀）。
            // refState：每列 0 = 整列磨掉，1 = 整列保留，2 = 边界（部分保留）。
            // refCross：折线边界（含收口到参考点的两条边）是否穿过这一列。
            // 边界那一圈体素不再用"半平面求交"裁（拐弯处会把保留侧多削一块、邻格接缝还会错位），
            // 改成直接算足印多边形：方格 \ 折线圈出的磨掉区，切边严格落在折线上（见 BuildRefFootprintFaces）。
            List<WeaponRefine.CutRec> refCuts = null;
            try { refCuts = WeaponMeshBuilder.ActiveRefCuts(stack); }
            catch { refCuts = null; }
            if (refCuts != null && refCuts.Count == 0) refCuts = null;
            byte[] refState = null;
            byte[] refCross = null;
            bool refFootprint = false;
            if (refCuts != null)
            {
                refFootprint = true;
                for (int k = 0; k < refCuts.Count; k++)
                    if (refCuts[k] == null || !refCuts[k].UseRef || refCuts[k].Pts == null || refCuts[k].Pts.Length < 4)
                        refFootprint = false;
                refState = new byte[dx * dz];
                refCross = new byte[dx * dz];
                for (int vx = 0; vx < dx; vx++)
                for (int vz = 0; vz < dz; vz++)
                {
                    bool any = false;
                    for (int vy = 0; vy < dy; vy++) if (p.Voxels[vx, vy, vz] != 0) { any = true; break; }
                    if (!any) continue;
                    int keep = 0;
                    for (int sz2 = 0; sz2 < 4; sz2++)
                    for (int sx2 = 0; sx2 < 4; sx2++)
                    {
                        float px = vx * 4 + sx2 + 0.5f, pz = vz * 4 + sz2 + 0.5f;
                        bool kept = true;
                        for (int k = 0; k < refCuts.Count; k++)
                            if (WeaponRefine.CutSignedDist(refCuts[k], px, pz) <= 0f) { kept = false; break; }
                        if (kept) keep++;
                    }
                    int ridx = vx + vz * dx;
                    refState[ridx] = (byte)(keep == 16 ? 1 : (keep == 0 ? 0 : 2));
                    if (RefBoundaryCrosses(refCuts, vx * 4f, vz * 4f, vx * 4f + 4f, vz * 4f + 4f)) refCross[ridx] = 1;
                }
            }

            // 装柄后：把被刀柄套住的那段刀身当成切除区，沿刀柄口平面去掉（刀尖一侧保留），
            // 走现有"按平面裁体素"的同一套流程，出的网格结构和没装柄时完全一样，
            // 不再对成品网格做二次裁剪（那样会破坏图集映射和摆放/工具架的网格化）。
            if (clipHandle && stack != null && HandleGeometry.HasHandle(stack))
            {
                HandleGeometry.HXform hx = HandleGeometry.Of(stack, p);
                HandleGeometry.RotateDir(hx, 1f, 0f, 0f, out float hnx, out float hny, out float hnz);
                float ycV = p.Thk * 0.5f, zcV = p.Wid * 0.5f;
                float px0 = hx.X / 16f;
                float py0 = 0.625f + (ycV + hx.Y) / 16f;
                float pz0 = (zcV + hx.Z) / 16f;
                if (cutPlanes == null) cutPlanes = new List<PlaneCut.Plane>();
                cutPlanes.Add(new PlaneCut.Plane
                {
                    Nx = hnx, Ny = hny, Nz = hnz,
                    D = -(hnx * px0 + hny * py0 + hnz * pz0)
                });
            }

            EdgeBevel.SolidFn solidFn = (xs, zs) =>
            {
                int vx = (int)Math.Floor(xs / 4f);
                int vz = (int)Math.Floor(zs / 4f);
                if (vx < 0 || vz < 0 || vx >= dx || vz >= dz) return false;
                bool any = false;
                for (int vy = 0; vy < dy; vy++) if (p.Voxels[vx, vy, vz] != 0) { any = true; break; }
                if (!any) return false;
                if (cutPlanes != null)
                {
                    float bx = xs / 64f, bz = zs / 64f;
                    for (int k = 0; k < cutPlanes.Count; k++)
                        if (cutPlanes[k].AppliesAt(bx, bz) && cutPlanes[k].Signed(bx, 0.625f, bz) < -1e-4f) return false;
                }
                if (refCuts != null)
                {
                    for (int k = 0; k < refCuts.Count; k++)
                        if (WeaponRefine.CutSignedDist(refCuts[k], xs, zs) <= 0f) return false;
                }
                return true;
            };

            // 淬火后折线开刃（刃面）：紫线（玩家刃线，满厚）←→ 黄线（工件外轮廓刃口线，厚 0）
            // 按同参数 t 铺成三角坡面（每片三角形上厚度仿射），被坡面压到的列改走高度场多边形棱柱，
            // 不再对体素盒做无限平面求交。
            List<EdgeTerrain.Tri> edgeTris = null;
            var bevelCol = new bool[dx * dz];
            int bevelColCount = 0, bevelCells = 0;
            bool edgeOn = false;
            string edgeDiag = "none";
            if (WeaponRefine.EdgeVisible(stack))
            {
                bool hasRefineOutline = refineCutCount > 0 || refCuts != null;
                List<EdgeTerrain.Ribbon> ribs = EdgeTerrain.BuildRibbons(stack, p, solidFn, hasRefineOutline);
                edgeTris = EdgeTerrain.BuildTris(ribs);
                edgeOn = edgeTris.Count > 0;
                if (edgeOn)
                {
                    var dsum = new System.Text.StringBuilder();
                    dsum.Append("ribs=").Append(ribs.Count);
                    for (int ri = 0; ri < ribs.Count; ri++)
                    {
                        EdgeTerrain.Ribbon rb = ribs[ri];
                        dsum.Append(" [n=").Append(rb.N)
                            .Append(rb.Degraded ? " DEGRADED-voxel-outline" : " refine-outline")
                            .Append(string.Format(" w={0:0.0}..{1:0.0}]", rb.WMin, rb.WMax));
                    }
                    dsum.Append(" tris=").Append(edgeTris.Count);
                    for (int vx = 0; vx < dx; vx++)
                    for (int vz = 0; vz < dz; vz++)
                    {
                        bool any = false;
                        for (int vy = 0; vy < dy; vy++) if (p.Voxels[vx, vy, vz] != 0) { any = true; break; }
                        if (!any) continue;
                        if (!EdgeTerrain.ColHasTri(edgeTris, vx, vz)) continue;
                        bevelCol[vx + vz * dx] = true;
                        bevelColCount++;
                    }
                    edgeDiag = dsum.Append(" cols=").Append(bevelColCount).ToString();
                }
                else edgeDiag = "ribs=" + ribs.Count + " tris=0";
            }

            int nVox = dx * dy * dz;
            var removed = new bool[nVox];
            var touched = new bool[nVox];
            var occupied = new bool[nVox];
            int Idx(int x, int y, int z) => (y * dx + x) * dz + z;

            for (int vx = 0; vx < dx; vx++)
            for (int vy = 0; vy < dy; vy++)
            for (int vz = 0; vz < dz; vz++)
            {
                if (p.Voxels[vx, vy, vz] == 0) continue;
                int id = Idx(vx, vy, vz);
                occupied[id] = true;
                bool edgeCol = bevelCol[vx + vz * dx];
                if (edgeCol) touched[id] = true;

                if (refState != null)
                {
                    int ridx = vx + vz * dx;
                    byte rs = refState[ridx];
                    bool cr = refCross[ridx] != 0;
                    if (rs == 0 && !cr) { removed[id] = true; touched[id] = true; continue; }
                    if (rs == 2 || cr) touched[id] = true;
                }

                if (cutPlanes != null)
                {
                    float x0 = vx * cell, x1 = x0 + cell;
                    float y0 = 0.625f + (vy - p.MinY) * cell, y1 = y0 + cell;
                    float z0 = vz * cell, z1 = z0 + cell;
                    for (int k = 0; k < cutPlanes.Count; k++)
                    {
                        PlaneCut.Plane pl = cutPlanes[k];
                        // 只切两点之间的那一刀：这一格不在跨度里就不受影响
                        if (!pl.AppliesAt((x0 + x1) * 0.5f, (z0 + z1) * 0.5f)) continue;
                        float minS = float.MaxValue, maxS = float.MinValue;
                        for (int cx = 0; cx < 2; cx++)
                        for (int cy = 0; cy < 2; cy++)
                        for (int cz = 0; cz < 2; cz++)
                        {
                            float s = pl.Signed(cx == 0 ? x0 : x1, cy == 0 ? y0 : y1, cz == 0 ? z0 : z1);
                            if (s < minS) minS = s;
                            if (s > maxS) maxS = s;
                        }
                        if (maxS < -1e-4f) { removed[id] = true; touched[id] = true; break; }
                        if (minS < 1e-4f) touched[id] = true;
                    }
                }
            }
            var open = new bool[nVox];
            for (int vx = 0; vx < dx; vx++)
            for (int vy = 0; vy < dy; vy++)
            for (int vz = 0; vz < dz; vz++)
            {
                int id = Idx(vx, vy, vz);
                if (!occupied[id] || removed[id]) continue;
                if (touched[id]) { open[id] = true; continue; }
                for (int d = 0; d < 6 && !open[id]; d++)
                {
                    int nx = vx + (d == 0 ? -1 : d == 1 ? 1 : 0);
                    int ny = vy + (d == 2 ? -1 : d == 3 ? 1 : 0);
                    int nz = vz + (d == 4 ? -1 : d == 5 ? 1 : 0);
                    if (nx < 0 || ny < 0 || nz < 0 || nx >= dx || ny >= dy || nz >= dz) continue;
                    int nid = Idx(nx, ny, nz);
                    if (occupied[nid] && touched[nid]) open[id] = true;
                }
            }

            var quads = new List<FFEmitQuad>(1024);
            var boxFaces = new List<PlaneCut.Plane>(8);

            void AddPoly(List<V3> vs, float nx, float ny, float nz, byte darken, bool edgeTexFace = false, float[] vn = null)
            {
                if (vs == null || vs.Count < 3) return;
                if (vn != null && vn.Length != vs.Count * 3) vn = null;
                // 顶点顺序纠正成和法线同向
                float e1x = vs[1].X - vs[0].X, e1y = vs[1].Y - vs[0].Y, e1z = vs[1].Z - vs[0].Z;
                float e2x = vs[2].X - vs[0].X, e2y = vs[2].Y - vs[0].Y, e2z = vs[2].Z - vs[0].Z;
                float cx = e1y * e2z - e1z * e2y;
                float cy = e1z * e2x - e1x * e2z;
                float cz = e1x * e2y - e1y * e2x;
                if (cx * nx + cy * ny + cz * nz < 0f)
                {
                    vs.Reverse();
                    if (vn != null)
                    {
                        var rv = new float[vn.Length];
                        for (int k = 0; k < vs.Count; k++)
                        {
                            int src = (vs.Count - 1 - k) * 3;
                            rv[k * 3] = vn[src]; rv[k * 3 + 1] = vn[src + 1]; rv[k * 3 + 2] = vn[src + 2];
                        }
                        vn = rv;
                    }
                }

                if (vs.Count == 4)
                {
                    quads.Add(new FFEmitQuad
                    {
                        X0 = vs[0].X, Y0 = vs[0].Y, Z0 = vs[0].Z,
                        X1 = vs[1].X, Y1 = vs[1].Y, Z1 = vs[1].Z,
                        X2 = vs[2].X, Y2 = vs[2].Y, Z2 = vs[2].Z,
                        X3 = vs[3].X, Y3 = vs[3].Y, Z3 = vs[3].Z,
                        Nx = nx, Ny = ny, Nz = nz, Darken = darken, EdgeTex = edgeTexFace, VN = vn
                    });
                    return;
                }
                for (int i = 1; i + 1 < vs.Count; i++)
                {
                    V3 a = vs[0], b = vs[i], c = vs[i + 1];
                    float[] tvn = null;
                    if (vn != null)
                    {
                        tvn = new float[12]
                        {
                            vn[0], vn[1], vn[2],
                            vn[i * 3], vn[i * 3 + 1], vn[i * 3 + 2],
                            vn[(i + 1) * 3], vn[(i + 1) * 3 + 1], vn[(i + 1) * 3 + 2],
                            vn[(i + 1) * 3], vn[(i + 1) * 3 + 1], vn[(i + 1) * 3 + 2]
                        };
                    }
                    quads.Add(new FFEmitQuad
                    {
                        X0 = a.X, Y0 = a.Y, Z0 = a.Z,
                        X1 = b.X, Y1 = b.Y, Z1 = b.Z,
                        X2 = c.X, Y2 = c.Y, Z2 = c.Z,
                        X3 = c.X, Y3 = c.Y, Z3 = c.Z,
                        Nx = nx, Ny = ny, Nz = nz, Darken = darken, EdgeTex = edgeTexFace, VN = tvn
                    });
                }
            }

            var cs = new float[12];
            for (int vx = 0; vx < dx; vx++)
            for (int vy = 0; vy < dy; vy++)
            for (int vz = 0; vz < dz; vz++)
            {
                int id = Idx(vx, vy, vz);
                if (!occupied[id] || removed[id]) continue;
                // 开刃列整列改走高度场多边形棱柱（下面单独出），这里不再逐个体素盒出
                if (bevelCol[vx + vz * dx]) continue;
                byte mat = p.Voxels[vx, vy, vz];
                float cy = 0.625f + ((vy - p.MinY) + 0.5f) * cell;
                float cxC = (vx + 0.5f) * cell;
                float czC = (vz + 0.5f) * cell;
                byte darken = 0;
                if (mat != 1)
                    darken = (byte)GameMath.Clamp(10 * (Math.Abs(vx - 8) + Math.Abs(vz - 8) + Math.Abs(vy - 2)), 100, 250);

                float bx0 = vx * cell, bx1 = (vx + 1) * cell;
                float by0 = 0.625f + (vy - p.MinY) * cell, by1 = by0 + cell;
                float bz0 = vz * cell, bz1 = (vz + 1) * cell;

                if (open[id])
                {
                    boxFaces.Clear();
                    if (cutPlanes != null)
                    {
                        for (int k = 0; k < cutPlanes.Count; k++)
                        {
                            PlaneCut.Plane pl = cutPlanes[k];
                            // 只切两点之间的那一刀：这一格不在跨度里就不裁
                            if (!pl.AppliesAt((bx0 + bx1) * 0.5f, (bz0 + bz1) * 0.5f)) continue;
                            float minS = float.MaxValue;
                            for (int cx = 0; cx < 2; cx++)
                            for (int cy2 = 0; cy2 < 2; cy2++)
                            for (int cz = 0; cz < 2; cz++)
                            {
                                float s = pl.Signed(cx == 0 ? bx0 : bx1, cy2 == 0 ? by0 : by1,
                                    cz == 0 ? bz0 : bz1);
                                if (s < minS) minS = s;
                            }
                            if (minS < 1e-4f) boxFaces.Add(pl);
                        }
                    }
                    if (refFootprint && boxFaces.Count == 0)
                    {
                        // 折线修型边界体素：直接按足印多边形出网格（切边严格落在画的折线上）
                        List<FacePoly> rfs = BuildRefFootprintFaces(refCuts, bx0, by0, bz0, bx1, by1, bz1);
                        if (rfs != null)
                        {
                            for (int fi = 0; fi < rfs.Count; fi++)
                                AddPoly(rfs[fi].Verts, rfs[fi].Nx, rfs[fi].Ny, rfs[fi].Nz, darken, false);
                            continue;
                        }
                    }
                    if (refCuts != null && (!refFootprint || boxFaces.Count > 0))
                    {
                        // 老折线刀、或本格还叠着别的刀面（开刃斜面 / 老平面刀）时：退回局部刀面近似裁直边
                        AddRefCutPlanes(refCuts, bx0, bx1, bz0, bz1, boxFaces);
                    }
                    List<FacePoly> fs = EdgeBevel.ClipBox(bx0, by0, bz0, bx1, by1, bz1, boxFaces);
                    for (int fi = 0; fi < fs.Count; fi++)
                        AddPoly(fs[fi].Verts, fs[fi].Nx, fs[fi].Ny, fs[fi].Nz, darken, false);
                    continue;
                }

                // 普通体素：只出露在外面的 6 个方向
                for (int d = 0; d < 6; d++)
                {
                    if (Vox(vx + (d == 0 ? -1 : d == 1 ? 1 : 0),
                            vy + (d == 2 ? -1 : d == 3 ? 1 : 0),
                            vz + (d == 4 ? -1 : d == 5 ? 1 : 0))) continue;
                    int axis = d < 2 ? AxisX : d < 4 ? AxisY : AxisZ;
                    float sgn = (d & 1) == 0 ? -1f : 1f;
                    int au = axis == AxisX ? 2 : 0;
                    int av = axis == AxisY ? 2 : 1;
                    float half = cell * 0.5f;
                    for (int n = 0; n < 4; n++)
                    {
                        float su = (n == 1 || n == 2) ? half : -half;
                        float sv = n >= 2 ? half : -half;
                        float px = cxC, py = cy, pz = czC;
                        if (axis == AxisX) px += sgn * half;
                        else if (axis == AxisY) py += sgn * half;
                        else pz += sgn * half;
                        if (au == 0) px += su; else if (au == 1) py += su; else pz += su;
                        if (av == 0) px += sv; else if (av == 1) py += sv; else pz += sv;
                        cs[n * 3] = px; cs[n * 3 + 1] = py; cs[n * 3 + 2] = pz;
                    }
                    float e1x = cs[3] - cs[0], e1y = cs[4] - cs[1], e1z = cs[5] - cs[2];
                    float e2x = cs[6] - cs[0], e2y = cs[7] - cs[1], e2z = cs[8] - cs[2];
                    float nx = e1y * e2z - e1z * e2y;
                    float ny = e1z * e2x - e1x * e2z;
                    float nz = e1x * e2y - e1y * e2x;
                    float ox = axis == AxisX ? sgn : 0f, oy = axis == AxisY ? sgn : 0f, oz = axis == AxisZ ? sgn : 0f;
                    if (nx * ox + ny * oy + nz * oz < 0f)
                    {
                        for (int t = 0; t < 3; t++)
                        {
                            float tmp = cs[3 + t]; cs[3 + t] = cs[9 + t]; cs[9 + t] = tmp;
                        }
                        // 绕序翻成朝外后，法线也得跟着翻：否则存进去的是朝内的法线/面别，
                        // 普通体素面按反的面光照明，和裁切出来的切面（法线朝外）明暗对不上。
                        nx = ox; ny = oy; nz = oz;
                    }
                    quads.Add(new FFEmitQuad
                    {
                        X0 = cs[0], Y0 = cs[1], Z0 = cs[2],
                        X1 = cs[3], Y1 = cs[4], Z1 = cs[5],
                        X2 = cs[6], Y2 = cs[7], Z2 = cs[8],
                        X3 = cs[9], Y3 = cs[10], Z3 = cs[11],
                        Nx = nx, Ny = ny, Nz = nz, Darken = darken
                    });
                }
            }

            // 开刃列：高度场多边形棱柱（顶/底坡面 + 只在列方格边界/修型折线边界上的侧壁）
            if (edgeOn)
            {
                for (int vx = 0; vx < dx; vx++)
                for (int vz = 0; vz < dz; vz++)
                {
                    if (!bevelCol[vx + vz * dx]) continue;
                    int vyLow = -1, vyHigh = -1;
                    for (int vy = 0; vy < dy; vy++)
                    {
                        if (p.Voxels[vx, vy, vz] == 0) continue;
                        if (vyLow < 0) vyLow = vy;
                        vyHigh = vy;
                    }
                    if (vyLow < 0) continue;
                    float hBotMin = (vyLow - p.MinY) * 4f;
                    float hTopMax = (vyHigh - p.MinY + 1) * 4f;
                    byte matB = p.Voxels[vx, vyHigh, vz];
                    byte darkenB = 0;
                    if (matB != 1)
                        darkenB = (byte)GameMath.Clamp(10 * (Math.Abs(vx - 8) + Math.Abs(vz - 8) + Math.Abs(vyHigh - 2)), 100, 250);
                    List<FacePoly> tfs = EdgeTerrain.ColumnFaces(edgeTris, vx, vz, p.Thk * 4f, hBotMin, hTopMax,
                        refCuts, cutPlanes, out int tcells);
                    bevelCells += tcells;
                    if (tfs == null) continue;
                    for (int fi = 0; fi < tfs.Count; fi++)
                    {
                        FacePoly fp = tfs[fi];
                        AddPoly(fp.Verts, fp.Nx, fp.Ny, fp.Nz, darkenB, fp.IsCap, fp.VN);
                    }
                }
            }

            int qCount = quads.Count;
            if (qCount == 0) return null;

            Diag.Log(capi, "vox-prof-" + (stack?.Collectible?.Code?.Path ?? "?") + "-" + p.Len + "x" + p.Wid,
                string.Format("len={0} wid={1} thk={2} thin={3:0.##} faces={4} edge={5} bevel[{6}] cells={7}",
                    p.Len, p.Wid, p.Thk, thin, qCount, edgeOn ? "on" : "off", edgeDiag, bevelCells));

            MeshData mesh = new MeshData(4 * qCount, 6 * qCount, false, true, true, true);
            mesh.XyzFaces = new byte[qCount];
            mesh.XyzFacesCount = qCount;
            mesh.CustomBytes = new CustomMeshDataPartByte
            {
                Conversion = DataConversion.NormalizedFloat,
                Count = 4 * qCount,
                InterleaveSizes = new[] { 1 },
                InterleaveOffsets = new[] { 0 },
                InterleaveStride = 1,
                Values = new byte[4 * qCount]
            };
            int vOut = 0, iOut = 0, qOut = 0;

            for (int qi = 0; qi < qCount; qi++)
            {
                FFEmitQuad q = quads[qi];
                float ax = Math.Abs(q.Nx), ay = Math.Abs(q.Ny), az = Math.Abs(q.Nz);
                int au, av;
                byte facing;
                if (ay >= ax && ay >= az)
                {
                    au = 0; av = 2;
                    facing = (byte)(q.Ny >= 0f ? BlockFacing.UP : BlockFacing.DOWN).MeshDataIndex;
                }
                else if (ax >= az)
                {
                    au = 2; av = 1;
                    facing = (byte)(q.Nx >= 0f ? BlockFacing.EAST : BlockFacing.WEST).MeshDataIndex;
                }
                else
                {
                    au = 0; av = 1;
                    facing = (byte)(q.Nz >= 0f ? BlockFacing.SOUTH : BlockFacing.NORTH).MeshDataIndex;
                }

                float[] px = { q.X0, q.X1, q.X2, q.X3 };
                float[] py = { q.Y0, q.Y1, q.Y2, q.Y3 };
                float[] pz = { q.Z0, q.Z1, q.Z2, q.Z3 };
                // 用未 thin 的位置算 UV，贴图像素密度不受敲薄影响
                float[] pos = new float[12];
                for (int n = 0; n < 4; n++) { pos[n * 3] = px[n]; pos[n * 3 + 1] = py[n]; pos[n * 3 + 2] = pz[n]; }

                float minU = float.MaxValue, minV = float.MaxValue;
                for (int n = 0; n < 4; n++)
                {
                    float cu = pos[n * 3 + au], cv = pos[n * 3 + av];
                    if (cu < minU) minU = cu;
                    if (cv < minV) minV = cv;
                }
                float baseU = (float)Math.Floor(minU / UvPeriodCube) * UvPeriodCube;
                float baseV = (float)Math.Floor(minV / UvPeriodCube) * UvPeriodCube;

                TextureAtlasPosition qTex = q.EdgeTex ? edgeTex : tex;
                float tileU = qTex.x2 - qTex.x1;
                float tileV = qTex.y2 - qTex.y1;

                int b0 = vOut;
                for (int n = 0; n < 4; n++)
                {
                    int vi = vOut + n;
                    float vx2 = pos[n * 3], vy2 = pos[n * 3 + 1], vz2 = pos[n * 3 + 2];
                    float fu = (pos[n * 3 + au] - baseU) / UvPeriodCube;
                    float fv = (pos[n * 3 + av] - baseV) / UvPeriodCube;
                    if (fu < 0f) fu = 0f; else if (fu > 1f) fu = 1f;
                    if (fv < 0f) fv = 0f; else if (fv > 1f) fv = 1f;
                    float uPix = qTex.x1 + 0.5f * flipU + fu * (tileU - flipU);
                    float vPix = qTex.y1 + 0.5f * flipV + fv * (tileV - flipV);
                    if (thin < 0.999f) vy2 = yc + (vy2 - yc) * thin;

                    mesh.xyz[vi * 3] = vx2;
                    mesh.xyz[vi * 3 + 1] = vy2;
                    mesh.xyz[vi * 3 + 2] = vz2;
                    if (q.VN != null)
                        mesh.Flags[vi] = VertexFlags.PackNormal(q.VN[n * 3], q.VN[n * 3 + 1], q.VN[n * 3 + 2]);
                    else
                        mesh.Flags[vi] = VertexFlags.PackNormal(q.Nx, q.Ny, q.Nz);
                    mesh.Uv[vi * 2] = uPix;
                    mesh.Uv[vi * 2 + 1] = vPix;
                    mesh.CustomBytes.Values[vi] = q.Darken;
                    mesh.Rgba[vi * 4] = 255;
                    mesh.Rgba[vi * 4 + 1] = 255;
                    mesh.Rgba[vi * 4 + 2] = 255;
                    mesh.Rgba[vi * 4 + 3] = 255;
                }

                mesh.AddTextureId(qTex.atlasTextureId);
                mesh.XyzFaces[qOut++] = facing;
                mesh.Indices[iOut++] = b0;
                mesh.Indices[iOut++] = b0 + 1;
                mesh.Indices[iOut++] = b0 + 2;
                mesh.Indices[iOut++] = b0;
                mesh.Indices[iOut++] = b0 + 2;
                mesh.Indices[iOut++] = b0 + 3;
                vOut += 4;
            }
            mesh.VerticesCount = vOut;
            mesh.IndicesCount = iOut;

            if (secs != null && secSp != null)
            {
                for (int vi = 0; vi < mesh.VerticesCount; vi++)
                {
                    float px = mesh.xyz[vi * 3];
                    float py = mesh.xyz[vi * 3 + 1];
                    float pz = mesh.xyz[vi * 3 + 2];
                    int di = SecTree.DeepestIndex(secs, secSp, px * 64f, pz * 64f);
                    if (di < 0) continue;
                    SecXform xfB = secSp[di].Scaled(1f / 64f);
                    if (xfB.IsIdent) continue;
                    // 分区坐标的 y 以模型底面（方块 y=0.625）为 0，和 x/z 一样是 1/64 方块单位
                    xfB.Apply3(px, py - 0.625f, pz, out float ox2, out float oy2, out float oz2);
                    mesh.xyz[vi * 3] = ox2;
                    mesh.xyz[vi * 3 + 1] = 0.625f + oy2;
                    mesh.xyz[vi * 3 + 2] = oz2;
                }
            }
            return mesh;
        }

        private static MeshData EmitVoxelBoxesOld(ICoreClientAPI capi, ItemStack stack, Packed p, float thin)
        {
            TextureAtlasPosition tex = AtlasPosition(capi, stack);
            if (tex == null) return null;

            int atlasW = capi.BlockTextureAtlas.Size.Width;
            int atlasH = capi.BlockTextureAtlas.Size.Height;
            float tileU = tex.x2 - tex.x1;
            float tileV = tex.y2 - tex.y1;
            float flipU = 2f / atlasW;
            float flipV = 2f / atlasH;

            int dx = p.DimX, dy = p.DimY, dz = p.DimZ;
            const float cell = 1f / 16f;
            const float half = cell * 0.5f;
            float yc = 0.625f + (p.MinY + p.MaxY + 1) * 0.5f / 16f;

            bool Vox(int x, int y, int z)
                => x >= 0 && y >= 0 && z >= 0 && x < dx && y < dy && z < dz && p.Voxels[x, y, z] != 0;

            // 分区必须在"数面数"之前拿到：只有没被刀口挡住的时候才原样出。先数出没分区的面数。
            List<WeaponSections.Sec> secs = null;
            try { secs = WeaponSections.Load(stack); }
            catch { secs = null; }
            if (secs != null && secs.Count == 0) secs = null;
            // 分区宽度方向永远整条覆盖（老存档没框满的也补齐），选中的一段料才是完整一块
            if (secs != null)
            {
                for (int i = 0; i < secs.Count; i++)
                {
                    if (secs[i] == null) continue;
                    secs[i].Z0 = 0;
                    secs[i].Z1 = p.Wid * 4;
                }
            }
            SecXform[] secSp = secs != null ? SecTree.Spaces(secs) : null;

            // 刀口平面（模型坐标）：先在模型坐标里把面裁好、封好切面，再整块按分区位姿刚体旋转。
            // 这样选中的分区整体转、不变形，跟预览的"先裁后转"完全一致。
            List<PlaneCut.Plane> cutPlanes = null;
            try { cutPlanes = WeaponMeshBuilder.BuildPlaneList(stack); }
            catch { cutPlanes = null; }
            if (cutPlanes != null && cutPlanes.Count == 0) cutPlanes = null;

            int faces = 0;
            for (int vx = 0; vx < dx; vx++)
            for (int vy = 0; vy < dy; vy++)
            for (int vz = 0; vz < dz; vz++)
            {
                if (p.Voxels[vx, vy, vz] == 0) continue;
                int fc = 0;
                for (int d = 0; d < 6; d++)
                {
                    if (!Vox(vx + (d == 0 ? -1 : d == 1 ? 1 : 0),
                             vy + (d == 2 ? -1 : d == 3 ? 1 : 0),
                             vz + (d == 4 ? -1 : d == 5 ? 1 : 0))) fc++;
                }
                faces += fc;
            }
            if (faces == 0) return null;

            // 每件记一次剖面，方便核对"存下来的形状"和"画出来的网格"是同一份
            try
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendFormat("len={0} wid={1} thk={2} thin={3:0.##} faces={4}", p.Len, p.Wid, p.Thk, thin, faces).Append('\n');
                for (int vz = dz - 1; vz >= 0; vz--)
                {
                    for (int vx = 0; vx < dx; vx++)
                    {
                        int c = 0;
                        for (int vy = 0; vy < dy; vy++) if (p.Voxels[vx, vy, vz] != 0) c++;
                        sb.Append(c <= 0 ? '.' : (char)('0' + Math.Min(c, 9)));
                    }
                    sb.Append('\n');
                }
                Diag.Log(capi, "vox-prof-" + (stack?.Collectible?.Code?.Path ?? "?") + "-" + p.Len + "x" + p.Wid,
                    "\n" + sb.ToString());
            }
            catch (Exception e) { Diag.Log(capi, "vox-prof-dump-fail", "体素剖面诊断打印失败（只影响诊断输出）：" + e.Message); }

            MeshData mesh = new MeshData(4 * faces, 6 * faces, false, true, true, true);
            mesh.XyzFaces = new byte[faces];
            mesh.XyzFacesCount = faces;
            mesh.CustomBytes = new CustomMeshDataPartByte
            {
                Conversion = DataConversion.NormalizedFloat,
                Count = 4 * faces,
                InterleaveSizes = new[] { 1 },
                InterleaveOffsets = new[] { 0 },
                InterleaveStride = 1,
                Values = new byte[4 * faces]
            };
            int vOut = 0, iOut = 0, qOut = 0;
            var cs = new float[12];

            // 先出一整张模型坐标的网格（不套分区），整张裁完刀口再按分区位姿摆过去
            for (int vx = 0; vx < dx; vx++)
            for (int vy = 0; vy < dy; vy++)
            for (int vz = 0; vz < dz; vz++)
            {
                byte mat = p.Voxels[vx, vy, vz];
                if (mat == 0) continue;

                float cy = 0.625f + ((vy - p.MinY) + 0.5f) * cell;
                float cx = (vx + 0.5f) * cell;
                float cz = (vz + 0.5f) * cell;

                // 渣（体素值 2 及以上）压暗，和其它路径一致
                byte darken = 0;
                if (mat != 1)
                    darken = (byte)GameMath.Clamp(10 * (Math.Abs(vx - 8) + Math.Abs(vz - 8) + Math.Abs(vy - 2)), 100, 250);

                for (int d = 0; d < 6; d++)
                {
                    if (Vox(vx + (d == 0 ? -1 : d == 1 ? 1 : 0),
                            vy + (d == 2 ? -1 : d == 3 ? 1 : 0),
                            vz + (d == 4 ? -1 : d == 5 ? 1 : 0))) continue;

                    int axis = d < 2 ? AxisX : d < 4 ? AxisY : AxisZ;
                    float sgn = (d & 1) == 0 ? -1f : 1f;
                    int au = axis == AxisX ? 2 : 0;
                    int av = axis == AxisY ? 2 : 1;

                    for (int n = 0; n < 4; n++)
                    {
                        float su = (n == 1 || n == 2) ? half : -half;
                        float sv = n >= 2 ? half : -half;
                        float px = cx, py = cy, pz = cz;
                        if (axis == AxisX) px += sgn * half;
                        else if (axis == AxisY) py += sgn * half;
                        else pz += sgn * half;
                        if (au == 0) px += su; else if (au == 1) py += su; else pz += su;
                        if (av == 0) px += sv; else if (av == 1) py += sv; else pz += sv;
                        cs[n * 3] = px; cs[n * 3 + 1] = py; cs[n * 3 + 2] = pz;
                    }

                    float e1x = cs[3] - cs[0], e1y = cs[4] - cs[1], e1z = cs[5] - cs[2];
                    float e2x = cs[6] - cs[0], e2y = cs[7] - cs[1], e2z = cs[8] - cs[2];
                    float nx = e1y * e2z - e1z * e2y;
                    float ny = e1z * e2x - e1x * e2z;
                    float nz = e1x * e2y - e1y * e2x;
                    float ox = axis == AxisX ? sgn : 0f, oy = axis == AxisY ? sgn : 0f, oz = axis == AxisZ ? sgn : 0f;
                    if (nx * ox + ny * oy + nz * oz < 0f)
                    {
                        for (int t = 0; t < 3; t++)
                        {
                            float tmp = cs[3 + t]; cs[3 + t] = cs[9 + t]; cs[9 + t] = tmp;
                        }
                    }

                    int b0 = vOut;

						// 每个角按自己的位置算 UV（连续贴图），跟切面（PlaneCut 封盖）完全同一套映射：
						// u/v = 世界坐标 / UvPeriodCube，图块原点都从 0 起，贴图从胚料表面连续铺到切面，像素大小一致。
						// 单个面只有 1/16 方块、跨不满一个周期：按面内最小坐标取整周期当原点，四角都落在同一张图块里。
						float minU = float.MaxValue, minV = float.MaxValue;
						for (int n = 0; n < 4; n++)
						{
							float cu = cs[n * 3 + au], cv = cs[n * 3 + av];
							if (cu < minU) minU = cu;
							if (cv < minV) minV = cv;
						}
						float baseU = (float)Math.Floor(minU / UvPeriodCube) * UvPeriodCube;
						float baseV = (float)Math.Floor(minV / UvPeriodCube) * UvPeriodCube;

						for (int n = 0; n < 4; n++)
						{
							int vi = vOut + n;
							float px = cs[n * 3], py = cs[n * 3 + 1], pz = cs[n * 3 + 2];

							float fu = (cs[n * 3 + au] - baseU) / UvPeriodCube;
							float fv = (cs[n * 3 + av] - baseV) / UvPeriodCube;
							if (fu < 0f) fu = 0f; else if (fu > 1f) fu = 1f;
							if (fv < 0f) fv = 0f; else if (fv > 1f) fv = 1f;
							float uPix = tex.x1 + 0.5f * flipU + fu * (tileU - flipU);
							float vPix = tex.y1 + 0.5f * flipV + fv * (tileV - flipV);

							if (thin < 0.999f) py = yc + (py - yc) * thin;

							mesh.xyz[vi * 3] = px;
							mesh.xyz[vi * 3 + 1] = py;
							mesh.xyz[vi * 3 + 2] = pz;
							mesh.Flags[vi] = VertexFlags.PackNormal(ox, oy, oz);

							mesh.Uv[vi * 2] = uPix;
							mesh.Uv[vi * 2 + 1] = vPix;
                        mesh.CustomBytes.Values[vi] = darken;
                        mesh.Rgba[vi * 4] = 255;
                        mesh.Rgba[vi * 4 + 1] = 255;
                        mesh.Rgba[vi * 4 + 2] = 255;
                        mesh.Rgba[vi * 4 + 3] = 255;
                    }

                    mesh.AddTextureId(tex.atlasTextureId);
                    mesh.XyzFaces[qOut++] = axis == AxisX
                        ? (byte)(sgn > 0 ? BlockFacing.EAST : BlockFacing.WEST).MeshDataIndex
                        : axis == AxisY
                            ? (byte)(sgn > 0 ? BlockFacing.UP : BlockFacing.DOWN).MeshDataIndex
                            : (byte)(sgn > 0 ? BlockFacing.SOUTH : BlockFacing.NORTH).MeshDataIndex;

                    mesh.Indices[iOut++] = b0;
                    mesh.Indices[iOut++] = b0 + 1;
                    mesh.Indices[iOut++] = b0 + 2;
                    mesh.Indices[iOut++] = b0;
                    mesh.Indices[iOut++] = b0 + 2;
                    mesh.Indices[iOut++] = b0 + 3;
                    vOut += 4;
                }
            }

            mesh.VerticesCount = vOut;
            mesh.IndicesCount = iOut;

            // 模型坐标里按刀口平面裁掉多余的料，切面封平并贴金属贴图（与预览同一套平面）
            if (cutPlanes != null)
            {
                float capU0 = tex.x1 + 0.5f * flipU;
                float capV0 = tex.y1 + 0.5f * flipV;
                float capU1 = tex.x2 - 0.5f * flipU;
                float capV1 = tex.y2 - 0.5f * flipV;
                MeshData clipped = PlaneCut.ClipMesh(mesh, cutPlanes, tex.atlasTextureId,
                    capU0, capV0, capU1, capV1, UvPeriodCube);
                if (clipped != null) mesh = clipped;
            }

            // 裁完之后再按分区位姿整块刚体摆过去：每个顶点按它所在的模型位置查属于哪一层分区。
            // 先裁后转 = 选中的分区带着切好的轮廓整体旋转，切边不会被模型坐标的平面再削一刀。
            if (secs != null && secSp != null)
            {
                for (int vi = 0; vi < mesh.VerticesCount; vi++)
                {
                    float px = mesh.xyz[vi * 3];
                    float py = mesh.xyz[vi * 3 + 1];
                    float pz = mesh.xyz[vi * 3 + 2];
                    int di = SecTree.DeepestIndex(secs, secSp, px * 64f, pz * 64f);
                    if (di < 0) continue;
                    SecXform xfB = secSp[di].Scaled(1f / 64f);
                    if (xfB.IsIdent) continue;
                    // 往地面方向折的分区会同时改 y，这里连 y 一起按 3D 分区矩阵摆过去
                    xfB.Apply3(px, py - 0.625f, pz, out float ox2, out float oy2, out float oz2);
                    mesh.xyz[vi * 3] = ox2;
                    mesh.xyz[vi * 3 + 1] = 0.625f + oy2;
                    mesh.xyz[vi * 3 + 2] = oz2;
                }
            }
            return mesh;
        }

        private static MeshData EmitCubes(ICoreClientAPI capi, ItemStack stack, Packed p, Field3D f, float thin)
        {
            LogCubeProfile(capi, stack, p, f);

            TextureAtlasPosition tex = AtlasPosition(capi, stack);
            if (tex == null) return null;

            int atlasW = capi.BlockTextureAtlas.Size.Width;
            int atlasH = capi.BlockTextureAtlas.Size.Height;
            float tileU = tex.x2 - tex.x1;
            float tileV = tex.y2 - tex.y1;
            float flipU = 2f / atlasW;
            float flipV = 2f / atlasH;

            int W = f.W, H = f.H, D = f.D;
            const float cell = 1f / 64f;
            const float half = cell * 0.5f;
            float yc = 0.625f + (p.MinY + p.MaxY + 1) * 0.5f / 16f;

            // 刀口（模型坐标，单位 1/4 体素格）：切边上的顶点按它贴线
            List<WeaponRefine.CutRec> cutsSnap = WeaponRefine.LoadCuts(stack);

            // 分区必须在"数面数"之前拿到：折缝那一列要多出一遍，数组得留够。
            // 留不够就会越界抛异常，外面兜底退回方块网格——表现就是"应用完又变回原版外观"。
            List<WeaponSections.Sec> secs = null;
            try { secs = WeaponSections.Load(stack); }
            catch { secs = null; }
            if (secs != null && secs.Count == 0) secs = null;
            SecXform[] secSp = secs != null ? SecTree.Spaces(secs) : null;

            // 走"按形状自己的零等值线裁边"这条路。以前是拿存的刀口线去裁，
            // 可实物形状是掩码栅格出来的，两者经常对不上（老刀口、角度变了都对不上），
            // 结果就是刀口那一侧根本没被裁到、台阶原样留着。
            // 现在只看形状自己：掩码的台阶 → 距离场 → 平滑后的零等值线 → 就地裁每一格。
            if (cutsSnap.Count > 0 && f.Pin != null)
            {
                Diag.Log(capi, "cutbranch", string.Format("走等值线裁边：{0} 刀，分区={1}",
                    cutsSnap.Count, secSp != null ? "有" : "无"));

                MeshData cutMesh = EmitCubesCut(capi, stack, p, f, thin, cutsSnap, secs, secSp);
                if (cutMesh != null) return cutMesh;
            }

            int faces = 0;
            for (int i = 0; i < W; i++)
            for (int j = 0; j < H; j++)
            for (int k = 0; k < D; k++)
            {
                if (f.At(i, j, k) <= 0f) continue;
                int c = 0;
                if (i <= 0 || f.At(i - 1, j, k) <= 0f) c++;
                if (i >= W - 1 || f.At(i + 1, j, k) <= 0f) c++;
                if (j <= 0 || f.At(i, j - 1, k) <= 0f) c++;
                if (j >= H - 1 || f.At(i, j + 1, k) <= 0f) c++;
                if (k <= 0 || f.At(i, j, k - 1) <= 0f) c++;
                if (k >= D - 1 || f.At(i, j, k + 1) <= 0f) c++;
                faces += c;

                if (secSp != null)
                {
                    float qx = i - 0.5f;
                    int di = SecTree.DeepestIndex(secs, secSp, qx, k - 0.5f);
                    if (di >= 0 && SecTree.SeamBand(secs, di, qx)) faces += c;
                }
            }
            if (faces == 0) return null;

            MeshData mesh = new MeshData(4 * faces, 6 * faces, false, true, true, true);
            mesh.XyzFaces = new byte[faces];
            mesh.XyzFacesCount = faces;
            mesh.CustomBytes = new CustomMeshDataPartByte
            {
                Conversion = DataConversion.NormalizedFloat,
                Count = 4 * faces,
                InterleaveSizes = new[] { 1 },
                InterleaveOffsets = new[] { 0 },
                InterleaveStride = 1,
                Values = new byte[4 * faces]
            };

            int vOut = 0, iOut = 0, qOut = 0;
            var cs = new float[24];   // 裁面后最多 8 个角

            // 分区形变：每块沿长度的一段，绕它左端、宽的中间做刚体旋转。
            // 块内保持笔直，块与块之间允许轻微台阶 / 重叠 —— 这就是"用几段直料拼弧线"的做法。
            // （secs / secSp 在上面数面数时已经取过，这里不再重复取）

            // 同上：第二遍只补折缝那一列
            for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < W; i++)
            for (int j = 0; j < H; j++)
            for (int k = 0; k < D; k++)
            {
                if (f.At(i, j, k) <= 0f) continue;

                float cy = 0.625f + (p.MinY * SubDiv + j - 0.5f) * cell;
                float sx0 = i - 0.5f, sz0 = k - 0.5f;
                SecXform xf = SecXform.Ident;
                if (secSp != null)
                {
                    int di = SecTree.DeepestIndex(secs, secSp, sx0, sz0);
                    if (di >= 0)
                    {
                        if (pass == 1)
                        {
                            if (SecTree.SeamBand(secs, di, sx0)) xf = secSp[secs[di].Parent];
                            else continue;
                        }
                        else xf = secSp[di];
                    }
                    else if (pass == 1) continue;
                }
                else if (pass == 1) continue;
                SecXform xfB = xf.Scaled(cell);
                float cx = (i - 0.5f) * cell;
                float cz = (k - 0.5f) * cell;

                // 渣（体素值 2 及以上）压暗，规则和曲面路径一致
                int ivx = Clamp((int)Math.Floor(cx * 16f), 0, Math.Max(0, p.Len - 1));
                int ivz = Clamp((int)Math.Floor(cz * 16f), 0, Math.Max(0, p.Wid - 1));
                int ivy = Clamp((int)Math.Floor((cy - 0.625f) * 16f) - p.MinY, 0, Math.Max(0, p.Thk - 1));
                byte mat = VoxelAt(p, ivx, ivy, ivz);
                byte darken = 0;
                if (mat != 0 && mat != 1)
                    darken = (byte)GameMath.Clamp(10 * (Math.Abs(ivx - 8) + Math.Abs(ivz - 8) + Math.Abs(ivy - 2)), 100, 250);

                for (int d = 0; d < 6; d++)
                {
                    int ni = i + (d == 0 ? -1 : d == 1 ? 1 : 0);
                    int nj = j + (d == 2 ? -1 : d == 3 ? 1 : 0);
                    int nk = k + (d == 4 ? -1 : d == 5 ? 1 : 0);
                    bool outside = ni < 0 || nj < 0 || nk < 0 || ni >= W || nj >= H || nk >= D
                        || f.At(ni, nj, nk) <= 0f;
                    if (!outside) continue;

                    int axis = d < 2 ? AxisX : d < 4 ? AxisY : AxisZ;
                    float sgn = (d & 1) == 0 ? -1f : 1f;
                    int au = axis == AxisX ? 2 : 0;   // u 轴
                    int av = axis == AxisY ? 2 : 1;   // v 轴

                    for (int n = 0; n < 4; n++)
                    {
                        float su = (n == 1 || n == 2) ? half : -half;
                        float sv = n >= 2 ? half : -half;
                        float px = cx, py = cy, pz = cz;
                        if (axis == AxisX) px += sgn * half;
                        else if (axis == AxisY) py += sgn * half;
                        else pz += sgn * half;
                        if (au == 0) px += su; else if (au == 1) py += su; else pz += su;
                        if (av == 0) px += sv; else if (av == 1) py += sv; else pz += sv;

                        cs[n * 3] = px; cs[n * 3 + 1] = py; cs[n * 3 + 2] = pz;
                    }

                    // 绕序：让 (c1-c0)×(c2-c0) 指向外
                    if (!xfB.IsIdent)
                    {
                        for (int n = 0; n < 4; n++)
                        {
                            float ox2, oy2, oz2;
                            xfB.Apply3(cs[n * 3], cs[n * 3 + 1] - 0.625f, cs[n * 3 + 2], out ox2, out oy2, out oz2);
                            cs[n * 3] = ox2;
                            cs[n * 3 + 1] = 0.625f + oy2;
                            cs[n * 3 + 2] = oz2;
                        }
                    }
                    float e1x = cs[3] - cs[0], e1y = cs[4] - cs[1], e1z = cs[5] - cs[2];
                    float e2x = cs[6] - cs[0], e2y = cs[7] - cs[1], e2z = cs[8] - cs[2];
                    float nx = e1y * e2z - e1z * e2y;
                    float ny = e1z * e2x - e1x * e2z;
                    float nz = e1x * e2y - e1y * e2x;
                    float ox = axis == AxisX ? sgn : 0f, oy = axis == AxisY ? sgn : 0f, oz = axis == AxisZ ? sgn : 0f;
                    if (nx * ox + ny * oy + nz * oz < 0f)
                    {
                        for (int t = 0; t < 3; t++)
                        {
                            float tmp = cs[3 + t]; cs[3 + t] = cs[9 + t]; cs[9 + t] = tmp;
                        }
                    }
                    // 法线也跟分区一起转（下折后朝上的面要朝前了）
                    if (!xfB.IsIdent)
                    {
                        xfB.Vec3(ox, oy, oz, out float onx, out float ony, out float onz);
                        ox = onx; oy = ony; oz = onz;
                    }

                    // 0.7.02 的画法：刀口上的顶点贴到线上（一格以内），整面按四角画
                    if (cutsSnap.Count > 0)
                    {
                        for (int n = 0; n < 4; n++)
                        {
                            float wx = cs[n * 3], wz = cs[n * 3 + 2];
                            WeaponRefine.SnapToCut(cutsSnap, ref wx, ref wz);
                            cs[n * 3] = wx; cs[n * 3 + 2] = wz;
                        }
                    }

                    int b0 = vOut;

                    // 这一面在贴图上的落点：按整面中心取"贴图周期的整数倍"当原点
                    float uCentre = 0f, vCentre = 0f;
                    for (int n = 0; n < 4; n++)
                    {
                        uCentre += au == 0 ? cs[n * 3] : au == 1 ? cs[n * 3 + 1] : cs[n * 3 + 2];
                        vCentre += av == 0 ? cs[n * 3] : av == 1 ? cs[n * 3 + 1] : cs[n * 3 + 2];
                    }
                    uCentre *= 0.25f;
                    vCentre *= 0.25f;

                    // 整面共用一个贴图点（按面中心取样）：四角 UV 一致 = 纯色块，
                    // 不会被双线性插值糊成一片，也不存在跨贴图周期的斜向接缝
                    float u01 = Frac(uCentre / UvPeriodCube);
                    float v01 = Frac(vCentre / UvPeriodCube);
                    float uPix = tex.x1 + 0.5f * flipU + u01 * (tileU - flipU);
                    float vPix = tex.y1 + 0.5f * flipV + v01 * (tileV - flipV);

                    for (int n = 0; n < 4; n++)
                    {
                        int vi = b0 + n;
                        float px = cs[n * 3], py = cs[n * 3 + 1], pz = cs[n * 3 + 2];
                        if (thin < 0.999f) py = yc + (py - yc) * thin;

                        mesh.xyz[vi * 3] = px;
                        mesh.xyz[vi * 3 + 1] = py;
                        mesh.xyz[vi * 3 + 2] = pz;
                        mesh.Flags[vi] = VertexFlags.PackNormal(ox, oy, oz);

                        mesh.Uv[vi * 2] = uPix;
                        mesh.Uv[vi * 2 + 1] = vPix;

                        mesh.CustomBytes.Values[vi] = darken;
                        mesh.Rgba[vi * 4] = 255;
                        mesh.Rgba[vi * 4 + 1] = 255;
                        mesh.Rgba[vi * 4 + 2] = 255;
                        mesh.Rgba[vi * 4 + 3] = 255;
                    }

                    mesh.AddTextureId(tex.atlasTextureId);
                    mesh.XyzFaces[qOut++] = axis == AxisX
                        ? (byte)(sgn > 0 ? BlockFacing.EAST : BlockFacing.WEST).MeshDataIndex
                        : axis == AxisY
                            ? (byte)(sgn > 0 ? BlockFacing.UP : BlockFacing.DOWN).MeshDataIndex
                            : (byte)(sgn > 0 ? BlockFacing.SOUTH : BlockFacing.NORTH).MeshDataIndex;

                    mesh.Indices[iOut++] = b0;
                    mesh.Indices[iOut++] = b0 + 1;
                    mesh.Indices[iOut++] = b0 + 2;
                    mesh.Indices[iOut++] = b0;
                    mesh.Indices[iOut++] = b0 + 2;
                    mesh.Indices[iOut++] = b0 + 3;
                    vOut += 4;
                }
            }

            mesh.VerticesCount = vOut;
            mesh.IndicesCount = iOut;
            mesh.XyzFacesCount = qOut;
            return mesh;
        }

        // ---------------- 方块外观：按形状自己的零等值线裁边（0.7.15 起） ----------------
        //
        // 以前试过两条路，都不行：
        //   1) 把离刀口一格以内的顶点拉到线上 —— 拉得到的上线，拉不到的还在栅格上，永远留台阶；
        //   2) 拿"存下来的刀口线"当半平面裁每一格 —— 可实物形状是掩码栅格出来的，
        //      存的那条线跟掩码边界经常对不上（老刀口、被锤短过、角度变了都对不上），
        //      于是刀口那一侧压根没被裁到，台阶原样留着。
        //
        // 现在只认形状自己：掩码（1/4 体素）→ 2D 有符号距离 pin → 平滑 → 零等值线。
        // 一条 45° 的台阶被平滑之后，它的零等值线正好落在那条斜线上；
        // 每格再把 pin 在格心做一阶近似（就是一条局部直线），照这条线把足印切掉。
        // 于是：切边是一条直线、弧线是连续弧线、擦出来的形状也是同一条边界，
        // 而且不依赖任何存下来的刀口数据，切多少刀都是同一条线。
        //
        // 面还是方块那套：顶/底盖 = 裁完的凸多边形（角多时扇形+边中点补成四边形），
        // 格子自己的四条边照旧按邻居发，轮廓边当直墙发。

        private static MeshData EmitCubesCut(ICoreClientAPI capi, ItemStack stack, Packed p, Field3D f, float thin,
                                             List<WeaponRefine.CutRec> cuts,
                                             List<WeaponSections.Sec> secs, SecXform[] secSp)
        {
            TextureAtlasPosition tex = AtlasPosition(capi, stack);
            if (tex == null) return null;

            int atlasW = capi.BlockTextureAtlas.Size.Width;
            int atlasH = capi.BlockTextureAtlas.Size.Height;
            float tileU = tex.x2 - tex.x1;
            float tileV = tex.y2 - tex.y1;
            float flipU = 2f / atlasW;
            float flipV = 2f / atlasH;

            int W = f.W, H = f.H, D = f.D;
            const float cell = 1f / 64f;
            const float half = cell * 0.5f;
            float yc = 0.625f + (p.MinY + p.MaxY + 1) * 0.5f / 16f;

            // 格子状态：0 = 空，1 = 实心，2 = 补格。
            // 补格是"中心已经判成磨掉了、但刀口正好从这一格里穿过、还压着一条料"的格子。
            // 不补它，刀口边上就是半格台阶——中心判定的量化误差全在这。
            byte[] st = new byte[W * H * D];
            for (int i = 0; i < W; i++)
            for (int j = 0; j < H; j++)
            for (int k = 0; k < D; k++)
                if (f.At(i, j, k) > 0f) st[i + j * W + k * W * H] = 1;

            // 裁边用形状自己的 2D 距离图（按列，已平滑）。掩码是一格一格的台阶，
            // 但它的零等值线是连续的那条线 —— 45° 台阶平滑之后正好落在斜线上。
            float[] pinA = f.Pin;
            int pinW = f.PinW, pinH = f.PinH;
            bool useIso = pinA != null && pinW > 0 && pinH > 0;

            float PinAt(int x, int z)
            {
                if (x < 0) x = 0; else if (x >= pinW) x = pinW - 1;
                if (z < 0) z = 0; else if (z >= pinH) z = pinH - 1;
                return pinA[x + z * pinW];
            }

            // 补格：格心离轮廓不到 1.2 格、旁边同一层有料的，都补上再裁。
            // 不补的话，格心判在轮廓外的那整格不发，边界上就缺一格 —— 那就是锯齿。
            float[] cellPin = new float[W * D];
            if (useIso)
            {
                for (int i = 0; i < W; i++)
                for (int k = 0; k < D; k++)
                    cellPin[i + k * W] = PinAt(i - 1, k - 1);

                for (int j = 0; j < H; j++)
                for (int i = 0; i < W; i++)
                for (int k = 0; k < D; k++)
                {
                    int idx = i + j * W + k * W * H;
                    if (st[idx] != 0) continue;
                    if (Math.Abs(cellPin[i + k * W]) > 1.2f) continue;
                    if (!((i > 0 && st[idx - 1] == 1) || (i < W - 1 && st[idx + 1] == 1)
                       || (k > 0 && st[idx - W * H] == 1) || (k < D - 1 && st[idx + W * H] == 1))) continue;
                    st[idx] = 2;
                }
            }

            // 刀口那几条线才是唯一的标准：线是直线，切出来就必须是这条直线。
            // 每格先算"到刀口线的有符号距离"（保留侧为正），刀口两侧的格子按它补齐，
            // 最后每一格再用这几条线精确裁一刀 —— 裁出来的边严格落在线上，不会有弧度、缺口或突出。
            float[] cellCut = null;
            List<WeaponRefine.CutRec> cutsEff = cuts;
            bool useCut = false;
            if (cuts != null && cuts.Count > 0)
            {
                cellCut = new float[W * D];
                int pos = 0, neg = 0;
                for (int k = 0; k < D; k++)
                for (int i = 0; i < W; i++)
                {
                    float d = float.MaxValue;
                    for (int c2 = 0; c2 < cuts.Count; c2++)
                    {
                        if (cuts[c2]?.Pts == null || cuts[c2].Pts.Length < 4) continue;
                        float dd = WeaponRefine.CutPlaneDist(cuts[c2], i - 0.5f, k - 0.5f);
                        if (dd < d) d = dd;
                    }
                    cellCut[i + k * W] = d;
                    if (d > 1e8f) continue;
                    for (int j = 0; j < H; j++)
                    {
                        if (st[i + j * W + k * W * H] != 1) continue;
                        if (d >= 0f) pos++; else neg++;
                        break;
                    }
                }

                // 刃口翻面之后料是镜像过的，线的左右会反过来：按"料在哪一侧多"核对一次
                if (neg > pos)
                {
                    cutsEff = new List<WeaponRefine.CutRec>();
                    for (int c2 = 0; c2 < cuts.Count; c2++)
                        cutsEff.Add(new WeaponRefine.CutRec { Side = -cuts[c2].Side, Extend = cuts[c2].Extend, Bounded = cuts[c2].Bounded, MinX = cuts[c2].MinX, MaxX = cuts[c2].MaxX, Pts = cuts[c2].Pts, UseRef = cuts[c2].UseRef, RefX = cuts[c2].RefX, RefZ = cuts[c2].RefZ });
                    for (int q = 0; q < cellCut.Length; q++)
                        if (cellCut[q] < 1e8f) cellCut[q] = -cellCut[q];
                }
                useCut = pos + neg > 0;

                // 刀口保留侧 1.5 格内的空格，只要同一层旁边有料就补上 —— 线上不留缺口、不留孤条
                for (int j = 0; j < H; j++)
                for (int i = 0; i < W; i++)
                for (int k = 0; k < D; k++)
                {
                    int idx = i + j * W + k * W * H;
                    if (st[idx] != 0) continue;
                    float d = cellCut[i + k * W];
                    if (d < 0f || d >= 1.5f) continue;
                    if (!((i > 0 && st[idx - 1] == 1) || (i < W - 1 && st[idx + 1] == 1)
                       || (k > 0 && st[idx - W * H] == 1) || (k < D - 1 && st[idx + W * H] == 1))) continue;
                    st[idx] = 2;
                }
            }
            var vUv = new List<float>();
            var vFlg = new List<int>();
            var vRgba = new List<byte>();
            var vCust = new List<byte>();
            var vIdx = new List<int>();
            var vFace = new List<byte>();

            var vXyz = new List<float>();
            var px = new float[24];            var py = new float[24];
            var pz = new float[24];
            var fx = new float[24];
            var fz = new float[24];
            var txA = new float[8];
            var tzA = new float[8];
            var sd8 = new float[8];

            // 诊断：把所有刀口面的实际线段记下来，日志里能直接看出切边直不直
            var sbWall = new System.Text.StringBuilder();
            int wallSeg = 0;
            bool[] hasWall = new bool[W * D];

            // 判"有没有邻居挡着"只认真正的实心格。补格是边缘上额外补出来的，
            // 有些会被等值线整格切光、最后根本没发出去，拿它挡邻居会在侧面留洞。
            bool Sol(int i, int j, int k)
            {
                if (i < 0 || j < 0 || k < 0 || i >= W || j >= H || k >= D) return false;
                return st[i + j * W + k * W * H] == 1;
            }

            SecXform xfB = SecXform.Ident;   // 当前这一格的分区变换（平移已按 cell 缩放过）

            int AddVert(float x, float y, float z, float nx, float ny, float nz, byte dk, float u0, float v0)
            {
                int vi = vXyz.Count / 3;
                if (!xfB.IsIdent)
                {
                    float ox2, oy2, oz2, onx, ony, onz;
                    xfB.Apply3(x, y - 0.625f, z, out ox2, out oy2, out oz2);
                    xfB.Vec3(nx, ny, nz, out onx, out ony, out onz);
                    x = ox2; y = 0.625f + oy2; z = oz2;
                    nx = onx; ny = ony; nz = onz;
                }
                if (thin < 0.999f) y = yc + (y - yc) * thin;
                vXyz.Add(x); vXyz.Add(y); vXyz.Add(z);
                vFlg.Add(VertexFlags.PackNormal(nx, ny, nz));
                vUv.Add(u0); vUv.Add(v0);
                vCust.Add(dk);
                vRgba.Add(255); vRgba.Add(255); vRgba.Add(255); vRgba.Add(255);
                return vi;
            }

            byte FacingByte(int axis, float nx, float ny, float nz)
            {
                if (axis == AxisX) return (byte)(nx > 0 ? BlockFacing.EAST : BlockFacing.WEST).MeshDataIndex;
                if (axis == AxisY) return (byte)(ny > 0 ? BlockFacing.UP : BlockFacing.DOWN).MeshDataIndex;
                return (byte)(nz > 0 ? BlockFacing.SOUTH : BlockFacing.NORTH).MeshDataIndex;
            }

            void Emit4(int axis, byte dk, float nx, float ny, float nz, float u0, float v0,
                       float ax, float ay, float az, float bx, float by, float bz,
                       float qx, float qy, float qz, float dx, float dy, float dz)
            {
                float e1x = bx - ax, e1y = by - ay, e1z = bz - az;
                float e2x = qx - ax, e2y = qy - ay, e2z = qz - az;
                float gx = e1y * e2z - e1z * e2y;
                float gy = e1z * e2x - e1x * e2z;
                float gz = e1x * e2y - e1y * e2x;
                if (gx * nx + gy * ny + gz * nz < 0f)
                {
                    // 反着画：交换第 2、4 个角（换 2、3 会变成蝴蝶结）
                    float tx = bx, ty = by, tz = bz;
                    bx = dx; by = dy; bz = dz;
                    dx = tx; dy = ty; dz = tz;
                }

                int b0 = AddVert(ax, ay, az, nx, ny, nz, dk, u0, v0);
                AddVert(bx, by, bz, nx, ny, nz, dk, u0, v0);
                AddVert(qx, qy, qz, nx, ny, nz, dk, u0, v0);
                AddVert(dx, dy, dz, nx, ny, nz, dk, u0, v0);

                vIdx.Add(b0); vIdx.Add(b0 + 1); vIdx.Add(b0 + 2);
                vIdx.Add(b0); vIdx.Add(b0 + 2); vIdx.Add(b0 + 3);
                vFace.Add(FacingByte(axis, nx, ny, nz));
            }

            // 凸多边形：四个角直接一面；角更多的用扇形三角形，第四点取边中点补成四边形
            void EmitPoly(int axis, byte dk, float nx, float ny, float nz, int n)
            {
                int au = axis == AxisX ? 2 : 0;
                int av = axis == AxisY ? 2 : 1;
                float uc = 0f, vc = 0f;
                for (int i = 0; i < n; i++)
                {
                    uc += au == 0 ? px[i] : au == 1 ? py[i] : pz[i];
                    vc += av == 0 ? px[i] : av == 1 ? py[i] : pz[i];
                }
                uc /= n; vc /= n;
                float u0 = tex.x1 + 0.5f * flipU + Frac(uc / UvPeriodCube) * (tileU - flipU);
                float v0 = tex.y1 + 0.5f * flipV + Frac(vc / UvPeriodCube) * (tileV - flipV);

                if (n == 4)
                {
                    Emit4(axis, dk, nx, ny, nz, u0, v0,
                          px[0], py[0], pz[0], px[1], py[1], pz[1],
                          px[2], py[2], pz[2], px[3], py[3], pz[3]);
                    return;
                }

                for (int t = 1; t + 1 < n; t++)
                {
                    float mx = (px[t] + px[t + 1]) * 0.5f;
                    float my = (py[t] + py[t + 1]) * 0.5f;
                    float mz = (pz[t] + pz[t + 1]) * 0.5f;
                    Emit4(axis, dk, nx, ny, nz, u0, v0,
                          px[0], py[0], pz[0], px[t], py[t], pz[t],
                          px[t + 1], py[t + 1], pz[t + 1], mx, my, mz);
                }
            }

            for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < W; i++)
            for (int j = 0; j < H; j++)
            for (int k = 0; k < D; k++)
            {
                if (st[i + j * W + k * W * H] == 0) continue;

                // 分区形变：和方块外观那套完全一致（折缝那一列按父层的位姿再画一遍，不然会开缝）
                SecXform xf = SecXform.Ident;
                if (secSp != null)
                {
                    float qx = i - 0.5f, qz = k - 0.5f;
                    int di = SecTree.DeepestIndex(secs, secSp, qx, qz);
                    if (di >= 0)
                    {
                        if (pass == 1)
                        {
                            if (SecTree.SeamBand(secs, di, qx)) xf = secSp[secs[di].Parent];
                            else continue;
                        }
                        else xf = secSp[di];
                    }
                    else if (pass == 1) continue;
                }
                else if (pass == 1) continue;
                xfB = xf.Scaled(cell);

                // 这一格的足印按"形状自己的零等值线"裁一遍。角上的值相邻两格共用，
                // 所以共用边上的切点是同一个，格与格之间不开缝、不翘片。
                float fcx = i - 0.5f, fcz = k - 0.5f;
                float fp0 = useIso ? cellPin[i + k * W] : 1f;
                float fgx = 0f, fgz = 0f;
                if (useIso)
                {
                    fgx = (PinAt(i, k - 1) - PinAt(i - 2, k - 1)) * 0.5f;
                    fgz = (PinAt(i - 1, k) - PinAt(i - 1, k - 2)) * 0.5f;
                }

                int n = 4;
                fx[0] = i - 1f; fz[0] = k - 1f;
                fx[1] = i;      fz[1] = k - 1f;
                fx[2] = i;      fz[2] = k;
                fx[3] = i - 1f; fz[3] = k;

                // 刀口线两侧 2 格内只认刀口线，不再按料的轮廓先筛一遍 ——
                // 那一遍会把刀口和料边相交处的格子整格丢掉，切边头上就缺一格。
                bool cutBand = useCut && Math.Abs(cellCut[i + k * W]) < 2f;
                if (useIso && !cutBand)
                {
                    // 四个角各算一个值。角是相邻几格共用的，四张采样取平均，
                    // 左边那格和右边那格算出来是同一个数 —— 共用边上的切点才对得齐，
                    // 不会一格切多一点、一格切少一点，留出缝或者翘出一条薄片。
                    for (int q = 0; q < 4; q++)
                        sd8[q] = 0.25f * (PinAt((int)fx[q] - 1, (int)fz[q] - 1) + PinAt((int)fx[q], (int)fz[q] - 1)
                                        + PinAt((int)fx[q] - 1, (int)fz[q]) + PinAt((int)fx[q], (int)fz[q]));

                    bool isoIn = sd8[0] >= 0f || sd8[1] >= 0f || sd8[2] >= 0f || sd8[3] >= 0f;
                    bool isoOut = sd8[0] < 0f || sd8[1] < 0f || sd8[2] < 0f || sd8[3] < 0f;
                    if (!isoIn) continue;              // 整格都在轮廓外
                    if (isoOut)
                    {
                        // 对角两个角在里面：轮廓在这一格里分叉了。按格子中心归到一侧，保证裁出来是个凸形
                        if (sd8[0] >= 0f && sd8[2] >= 0f && sd8[1] < 0f && sd8[3] < 0f)
                        {
                            if (Math.Abs(sd8[0]) < Math.Abs(sd8[2])) sd8[0] = -1e-5f; else sd8[2] = -1e-5f;
                        }
                        else if (sd8[1] >= 0f && sd8[3] >= 0f && sd8[0] < 0f && sd8[2] < 0f)
                        {
                            if (Math.Abs(sd8[1]) < Math.Abs(sd8[3])) sd8[1] = -1e-5f; else sd8[3] = -1e-5f;
                        }

                        int m = 0;
                        for (int q = 0; q < 4; q++)
                        {
                            int q2 = (q + 1) & 3;
                            bool qIn = sd8[q] >= 0f, q2In = sd8[q2] >= 0f;
                            if (qIn) { txA[m] = fx[q]; tzA[m] = fz[q]; m++; }
                            if (qIn != q2In)
                            {
                                // 切点：两个角的值线性插值。相邻两格用的是同样两个角，切点重合
                                float t = sd8[q] / (sd8[q] - sd8[q2]);
                                txA[m] = fx[q] + (fx[q2] - fx[q]) * t;
                                tzA[m] = fz[q] + (fz[q2] - fz[q]) * t;
                                m++;
                            }
                        }
                        if (m < 3) continue;
                        n = m;
                        for (int q = 0; q < n; q++) { fx[q] = txA[q]; fz[q] = tzA[q]; }
                    }
                }

                // 最后按刀口线精确裁一刀：切边严格落在直线上
                if (useCut && n > 0)
                {
                    n = WeaponRefine.ClipPolyPlane(cutsEff, fx, fz, n);
                    if (n < 3) continue;
                }

                float cy = 0.625f + (p.MinY * SubDiv + j - 0.5f) * cell;
                float y0 = cy - half, y1 = cy + half;
                float cwx = (i - 0.5f) * cell, cwz = (k - 0.5f) * cell;

                // 渣（体素值 2 及以上）压暗，规则和原来一致
                int ivx = Clamp((int)Math.Floor(cwx * 16f), 0, Math.Max(0, p.Len - 1));
                int ivz = Clamp((int)Math.Floor(cwz * 16f), 0, Math.Max(0, p.Wid - 1));
                int ivy = Clamp((int)Math.Floor((cy - 0.625f) * 16f) - p.MinY, 0, Math.Max(0, p.Thk - 1));
                byte mat = VoxelAt(p, ivx, ivy, ivz);
                byte darken = 0;
                if (mat != 0 && mat != 1)
                    darken = (byte)GameMath.Clamp(10 * (Math.Abs(ivx - 8) + Math.Abs(ivz - 8) + Math.Abs(ivy - 2)), 100, 250);

                // 顶 / 底盖：用裁完的足印，边就直接压在刀口线上
                bool topOpen = !Sol(i, j + 1, k);
                bool botOpen = !Sol(i, j - 1, k);
                if (topOpen || botOpen)
                {
                    for (int t = 0; t < n; t++)
                    {
                        px[t] = fx[t] * cell;
                        pz[t] = fz[t] * cell;
                        py[t] = y1;
                    }
                    if (topOpen) EmitPoly(AxisY, darken, 0f, 1f, 0f, n);
                    for (int t = 0; t < n; t++) py[t] = y0;
                    if (botOpen) EmitPoly(AxisY, darken, 0f, -1f, 0f, n);
                }

                // 侧壁：多边形每条边是一堵墙
                for (int t = 0; t < n; t++)
                {
                    int u = (t + 1) % n;
                    float xa = fx[t], za = fz[t];
                    float xb = fx[u], zb = fz[u];

                    float nx = 0f, nz = 0f;
                    bool emit;
                    int axis;
                    const float eps = 1e-4f;

                    // 还压在格子自己四条边上的，按邻居空不空发；剩下的都是轮廓边
                    if (Math.Abs(xa - (i - 1f)) < eps && Math.Abs(xb - (i - 1f)) < eps) { nx = -1f; emit = !Sol(i - 1, j, k); }
                    else if (Math.Abs(xa - i) < eps && Math.Abs(xb - i) < eps) { nx = 1f; emit = !Sol(i + 1, j, k); }
                    else if (Math.Abs(za - (k - 1f)) < eps && Math.Abs(zb - (k - 1f)) < eps) { nz = -1f; emit = !Sol(i, j, k - 1); }
                    else if (Math.Abs(za - k) < eps && Math.Abs(zb - k) < eps) { nz = 1f; emit = !Sol(i, j, k + 1); }
                    else
                    {
                        // 轮廓边：法线朝轮廓外（探一格出去，还在里面就反过来）
                        nx = -(zb - za);
                        nz = xb - xa;
                        float len = (float)Math.Sqrt(nx * nx + nz * nz);
                        if (len < 1e-6f) continue;
                        nx /= len; nz /= len;

                        float mpx = (xa + xb) * 0.5f + nx * 0.05f;
                        float mpz = (za + zb) * 0.5f + nz * 0.05f;
                        if (fp0 + fgx * (mpx - fcx) + fgz * (mpz - fcz) > 0f) { nx = -nx; nz = -nz; }
                        emit = true;

                        hasWall[i + k * W] = true;
                        wallSeg++;
                        if (wallSeg <= 120)
                            sbWall.AppendFormat("{0:0.00},{1:0.00}->{2:0.00},{3:0.00} j={4}\n", xa, za, xb, zb, j);
                    }
                    if (!emit) continue;

                    axis = Math.Abs(nx) >= Math.Abs(nz) ? AxisX : AxisZ;

                    px[0] = xa * cell; py[0] = y1; pz[0] = za * cell;
                    px[1] = xb * cell; py[1] = y1; pz[1] = zb * cell;
                    px[2] = xb * cell; py[2] = y0; pz[2] = zb * cell;
                    px[3] = xa * cell; py[3] = y0; pz[3] = za * cell;
                    EmitPoly(axis, darken, nx, 0f, nz, 4);
                }
            }

            int faces = vFace.Count;
            if (faces == 0) return null;

            if (capi != null)
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendFormat("刀口={0} 面={1} cell={2}x{3}x{4}，轮廓面段数={5}",
                    cuts.Count, faces, W, H, D, wallSeg);
                sb.Append('\n');
                sb.Append("平面图（# = 有刀口面，. = 有料没刀口面，空 = 没料）：\n");
                for (int k = D - 1; k >= 0; k--)
                {
                    for (int i = 0; i < W; i++)
                    {
                        bool any = false;
                        for (int j = 0; j < H; j++)
                            if (st[i + j * W + k * W * H] != 0) { any = true; break; }
                        sb.Append(!any ? ' ' : hasWall[i + k * W] ? '#' : '.');
                    }
                    sb.Append('\n');
                }
                sb.Append("有几格厚（1..9，0 = 没料）：\n");
                for (int k = D - 1; k >= 0; k--)
                {
                    for (int i = 0; i < W; i++)
                    {
                        int cnt = 0;
                        for (int j = 0; j < H; j++)
                            if (st[i + j * W + k * W * H] != 0) cnt++;
                        sb.Append(cnt == 0 ? '.' : (char)('0' + Math.Min(9, cnt)));
                    }
                    sb.Append('\n');
                }
                sb.Append("轮廓面线段（前 120 条，1/4 体素坐标）：\n").Append(sbWall);
                Diag.Log(capi, "cutmesh", sb.ToString());
            }

            MeshData mesh = new MeshData(4 * faces, 6 * faces, false, true, true, true);
            mesh.xyz = vXyz.ToArray();
            mesh.Uv = vUv.ToArray();
            mesh.Flags = vFlg.ToArray();
            mesh.Rgba = vRgba.ToArray();
            mesh.Indices = vIdx.ToArray();
            mesh.XyzFaces = vFace.ToArray();
            mesh.XyzFacesCount = faces;
            mesh.CustomBytes = new CustomMeshDataPartByte
            {
                Conversion = DataConversion.NormalizedFloat,
                Count = 4 * faces,
                InterleaveSizes = new[] { 1 },
                InterleaveOffsets = new[] { 0 },
                InterleaveStride = 1,
                Values = vCust.ToArray()
            };
            for (int t = 0; t < faces; t++) mesh.AddTextureId(tex.atlasTextureId);

            mesh.VerticesCount = 4 * faces;
            mesh.IndicesCount = 6 * faces;
            return mesh;
        }

        private const int AxisX = 0, AxisY = 1, AxisZ = 2;

        /// <summary>平滑网格的 UV 密度：每 4 个体素铺满一张贴图。</summary>
        private const float UvPeriod = 0.25f;

        /// <summary>
        /// 方块外观的 UV 密度：一张贴图铺满半个方块（8 体素）——原先铺满 1 个方块，密度调成两倍。
        /// 切面（PlaneCut 封盖）也用同一个周期平铺，两边贴图大小一致。
        /// </summary>
        internal const float UvPeriodCube = 0.5f;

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
            /// <summary>刃带标记（每列一个，1 = 这一列属于刃口楔形带）。</summary>
            public byte[] EdgeBand;
            public int EdgeLS, EdgeWS;
            /// <summary>刃口那张图在 U 方向的偏移（合成图右半边）；0 = 没有刃口图，整把用刀身。</summary>
            public float EdgeUOff;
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
        /// <summary>
        /// 这个四边形是不是落在刃带里：四个 cell 对应的那一列有任意一个是刃带就算。
        /// cell 序号拆成 (i,j,k) 后，掩码列坐标是 (i-1, k-1)。
        /// </summary>
        private static bool OnEdgeBand(QuadCtx q, int c0, int c1, int c2, int c3)
        {
            if (q.EdgeBand == null || q.EdgeLS <= 0 || q.EdgeWS <= 0) return false;
            return BandAt(q, c0) || BandAt(q, c1) || BandAt(q, c2) || BandAt(q, c3);
        }

        private static bool BandAt(QuadCtx q, int cell)
        {
            int i = cell % q.CX;
            int rest = cell / q.CX;
            int k = rest / q.CY;
            int sx = i - 1, sz = k - 1;
            if (sx < 0 || sz < 0 || sx >= q.EdgeLS || sz >= q.EdgeWS) return false;
            return q.EdgeBand[sx + sz * q.EdgeLS] != 0;
        }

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

            // 这一格面在不在刃带上：在就把 UV 挪到合成图的右半边（提亮的刃口那张）
            float uOff = q.EdgeUOff > 0f && OnEdgeBand(q, c0, c1, c2, c3) ? q.EdgeUOff : 0f;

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

                m.Uv[vi * 2] = q.Tex.x1 + uOff + 0.5f * q.FlipU + u01 * (q.TileU - q.FlipU);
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

        private static string MetalOf(ItemStack stack)
        {
            string metal = null;
            var variant = stack?.Collectible?.Variant;
            if (variant != null) variant.TryGetValue("metal", out metal);
            if (string.IsNullOrEmpty(metal)) metal = "iron";
            return metal;
        }

        internal static TextureAtlasPosition AtlasPosition(ICoreClientAPI capi, ItemStack stack)
        {
            string metal = MetalOf(stack);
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

        /// <summary>
        /// 刃口斜面贴图：走开局就登记进方块图集的隐藏方块 edgeproxy，
        /// 和原版 ingotpile 一样在 textures 里逐个金属列好，确保开局合成图集时就入册。
        /// 运行期再往图集插图会新增渲染器没绑定的页，不能那样做。
        /// 取不到或落到未知贴图就退回刀身贴图，至少不影响刀正常显示。
        /// </summary>
        internal static TextureAtlasPosition EdgeAtlasPosition(ICoreClientAPI capi, ItemStack stack,
            TextureAtlasPosition fallback)
        {
            string metal = MetalOf(stack);
            try
            {
                Block proxy = capi.World.GetBlock(new AssetLocation("freeforge:edgeproxy"));
                if (proxy != null)
                {
                    TextureAtlasPosition p = capi.BlockTextureAtlas.GetPosition(proxy, metal, true);
                    TextureAtlasPosition unknown = capi.BlockTextureAtlas.UnknownTexturePosition;
                    bool isUnknown = unknown != null && p != null
                        && p.atlasTextureId == unknown.atlasTextureId
                        && Math.Abs(p.x1 - unknown.x1) < 1e-6f
                        && Math.Abs(p.y1 - unknown.y1) < 1e-6f;
                    if (p != null && !isUnknown) return p;
                }
            }
            catch
            {
                // 缺贴图/方块时退回刀身贴图
            }
            return fallback;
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




