using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace Freeforge
{
    /// <summary>
    /// 精修（磨除）：把俯视面板上画出的折线多边形，按"光标侧保留"变成真实的材料删除。
    ///
    /// 两层数据，各管一段精度：
    ///   - 体素（1/16 格）：只砍"整列全空"的列，负责统计、砧上显示、方块外观。
    ///   - 掩码（1/64 格）：保留完整轮廓，平滑网格建场时参与裁剪，轮廓因此能走到 0.25 体素台阶。
    ///
    /// 只允许胚料；成品阶段等锋利度系统一起做。
    /// 磨除总量不超过基线（第一次精修时的实心子格数）的 30%。
    /// </summary>
    public static class WeaponRefine
    {
        /// <summary>1/64 掩码：TreeAttribute{ v, w, h, b }。</summary>
        public const string MaskAttr = "ffMask";
        /// <summary>基线体积，按 1/64 子格计。</summary>
        public const string BaseSubAttr = "ffRefineBaseSub";
        /// <summary>折线（保留侧多边形），按"体素数组下标"坐标存，用于解析式建场。</summary>
        public const string StrokeAttr = "ffStrokes";

        private const int Sub = WeaponGeometry.SubDiv;

        public sealed class Outcome
        {
            public bool Ok;
            public string ErrorKey = "";
            public int GridW, GridH;
            public int BeforeVoxels, AfterVoxels;
            public int BeforeSub, AfterSub;   // 实心子格数
            public int RemovedSub;
            public int AllowanceSub;
            public int PercentRemain;         // 还能磨掉的百分比（相对基线体积）
        }

        /// <summary>把"还能磨多少子格"换算成相对基线的百分比（四舍五入）。</summary>
        public static int PercentRemain(int allowanceSub, int baselineSub)
        {
            if (baselineSub <= 0) return 0;
            int p = (int)Math.Round(allowanceSub * 100.0 / baselineSub);
            if (p < 0) p = 0;
            if (p > 100) p = 100;
            return p;
        }

        private static Outcome Fail(Outcome o, string key)
        {
            o.Ok = false;
            o.ErrorKey = key;
            return o;
        }

        // ---------------- 掩码读写 ----------------
        //
        // 掩码存在"原始体素坐标"里（dimX×dimZ 的 1/64 网格），不是存在打包坐标里。
        // 原因：打包坐标的起点跟着包围盒走，磨掉一端之后包围盒就变了，
        // 掩码按打包坐标存会整体错位（第一版就是这样，表现为轮廓又退回整格）。

        private static int Px(int x, int z, int minX, int maxX, int minZ, int maxZ, bool lengthZ, bool grip)
            => lengthZ ? (grip ? maxZ - z : z - minZ) : (grip ? maxX - x : x - minX);

        private static int Pz(int x, int z, int minX, int minZ, bool lengthZ)
            => lengthZ ? x - minX : z - minZ;

        // ---------------- 每一刀的曲线记录 ----------------
        //
        // 建场时轮廓如果能直接按"玩家画的曲线"算距离，弧线就是真正连续的，
        // 不会再被 1/64 的子格网格切成锯齿。所以每刀都把采样后的曲线按顺序存下来。

        public const string CutHistAttr = "ffCutHist";

        public sealed class CutRec
        {
            public int Side;
            public bool Extend;     // true = 端点外沿延长线切到料边
            public float MinX, MaxX;
            public float[] Pts;      // x/z 交替，打包坐标
        }

        private static void AppendCutHistory(ItemStack stack, float[] curve, int side, bool extend, int[] xs, int[] zs)
        {
            if (stack?.Attributes == null || curve == null || curve.Length < 4) return;

            var list = new List<float>();
            float[] old = (stack.Attributes[CutHistAttr] as FloatArrayAttribute)?.value;
            if (old != null) list.AddRange(old);

            int n = curve.Length / 2;
            list.Add(n);
            // ±2 = 这一刀一直切到料边；±1 = 端点锁死
            list.Add((side >= 0 ? 1 : -1) * (extend ? 2 : 1));
            list.Add(Math.Min(xs[0], xs[xs.Length - 1]));
            list.Add(Math.Max(xs[0], xs[xs.Length - 1]));
            list.AddRange(curve);

            stack.Attributes[CutHistAttr] = new FloatArrayAttribute(list.ToArray());
        }

        public static List<CutRec> LoadCuts(ItemStack stack)
        {
            var res = new List<CutRec>();
            float[] raw = (stack?.Attributes?[CutHistAttr] as FloatArrayAttribute)?.value;
            if (raw == null) return res;

            int i = 0;
            while (i + 4 <= raw.Length)
            {
                int n = (int)Math.Round(raw[i]);
                int side = raw[i + 1] >= 0 ? 1 : -1;
                bool extend = Math.Abs(raw[i + 1]) > 1.5f;
                float minX = raw[i + 2], maxX = raw[i + 3];
                i += 4;
                if (n <= 0 || i + n * 2 > raw.Length) break;

                var pts = new float[n * 2];
                Array.Copy(raw, i, pts, 0, n * 2);
                i += n * 2;

                res.Add(new CutRec { Side = side, Extend = extend, MinX = minX, MaxX = maxX, Pts = pts });
            }
            return res;
        }

        // ---------------- 孤立料：只留和主体相连的最大一块 ----------------

        /// <summary>
        /// 把不跟主体相连的碎块去掉，返回是否真的改了。
        /// 划线裁剪只按线判上下，端点外那片料有时会跟刀身断开，成了悬空的薄片。
        /// </summary>
        public static bool CullIslands(bool[] occ, int w, int h)
        {
            if (occ == null || w <= 0 || h <= 0) return false;

            int n = w * h;
            int[] label = new int[n];
            int[] stack = new int[n];
            int cur = 0, best = 0, bestSize = 0;

            for (int i = 0; i < n; i++)
            {
                if (!occ[i] || label[i] != 0) continue;

                cur++;
                int sp = 0, size = 0;
                stack[sp++] = i;
                label[i] = cur;

                while (sp > 0)
                {
                    int p = stack[--sp];
                    size++;
                    int x = p % w, z = p / w;

                    if (x > 0) { int q = p - 1; if (occ[q] && label[q] == 0) { label[q] = cur; stack[sp++] = q; } }
                    if (x < w - 1) { int q = p + 1; if (occ[q] && label[q] == 0) { label[q] = cur; stack[sp++] = q; } }
                    if (z > 0) { int q = p - w; if (occ[q] && label[q] == 0) { label[q] = cur; stack[sp++] = q; } }
                    if (z < h - 1) { int q = p + w; if (occ[q] && label[q] == 0) { label[q] = cur; stack[sp++] = q; } }
                }

                if (size > bestSize) { bestSize = size; best = cur; }
            }

            if (cur <= 1) return false;

            bool changed = false;
            for (int i = 0; i < n; i++)
                if (occ[i] && label[i] != best) { occ[i] = false; changed = true; }
            return changed;
        }

        /// <summary>
        /// 折线在某个横坐标处的 z（轮廓的高度）。区间内取跨越该 x 的线段，多段相交取平均。
        /// </summary>
        public static bool ZAtX(float[] pts, float x, out float z)
        {
            z = 0f;
            if (pts == null || pts.Length < 4) return false;

            int m = pts.Length / 2;
            float sum = 0f;
            int cnt = 0;

            for (int i = 0; i < m - 1; i++)
            {
                float ax = pts[i * 2], az = pts[i * 2 + 1];
                float bx = pts[(i + 1) * 2], bz = pts[(i + 1) * 2 + 1];
                float vx = bx - ax;

                if (Math.Abs(vx) < 1e-6f)
                {
                    if (Math.Abs(x - ax) > 1e-3f) continue;
                    sum += (az + bz) * 0.5f; cnt++;
                    continue;
                }

                float t = (x - ax) / vx;
                if (t < 0f || t > 1f) continue;
                sum += az + (bz - az) * t;
                cnt++;
            }

            if (cnt == 0) return false;
            z = sum / cnt;
            return true;
        }

        /// <summary>
        /// 折线在某个横坐标处的 z（轮廓的高度）。区间内取跨越该 x 的线段，
        /// 区间外沿首/末段的延长线外推——这样刀口会一直切到料边，剑尖才收得成一个尖，
        /// 不会在端点外留一块料。
        /// </summary>
        public static bool ZAtXExt(float[] pts, float x, out float z, out bool inside)
        {
            inside = true;
            if (ZAtX(pts, x, out z)) return true;

            inside = false;
            z = 0f;
            if (pts == null || pts.Length < 4) return false;

            int m = pts.Length / 2;
            float minX = float.MaxValue, maxX = float.MinValue;
            for (int i = 0; i < m; i++)
            {
                float px = pts[i * 2];
                if (px < minX) minX = px;
                if (px > maxX) maxX = px;
            }
            if (x > minX && x < maxX) return false;

            // 用最近的那个端点段做外推
            int seg = x <= minX ? 0 : m - 2;
            for (int i = 0; i < m - 1; i++)
            {
                int k = x <= minX ? i : (m - 2 - i);
                if (Math.Abs(pts[(k + 1) * 2] - pts[k * 2]) > 1e-6f) { seg = k; break; }
            }

            float ax = pts[seg * 2], az = pts[seg * 2 + 1];
            float bx = pts[(seg + 1) * 2], bz = pts[(seg + 1) * 2 + 1];
            float vx = bx - ax;
            if (Math.Abs(vx) < 1e-6f) { z = az; return true; }

            z = az + (bz - az) * ((x - ax) / vx);
            return true;
        }

        /// <summary>
        /// 某个点在"这一刀保留侧"上的有符号距离：保留侧为正，磨掉的一侧为负。
        /// 横坐标落在首末点之外的点不受这一刀约束（端点锁死，不越过你点的范围）。
        /// </summary>
        public static float CutSignedDist(CutRec c, float wx, float wz)
        {
            if (c?.Pts == null || c.Pts.Length < 4) return float.MaxValue;
            if (!c.Extend && (wx < c.MinX || wx > c.MaxX)) return float.MaxValue;

            float zc;
            bool inside;
            if (c.Extend)
            {
                if (!ZAtXExt(c.Pts, wx, out zc, out inside)) return float.MaxValue;
            }
            else
            {
                if (!ZAtX(c.Pts, wx, out zc)) return float.MaxValue;
            }

            float d = DistToCurve(c.Pts, wx, wz);

            // 面板上 z 越大越靠屏幕上方：Side>0（磨掉下方）保留的是 z 更大的那侧
            bool keepAbove = c.Side > 0;
            bool above = wz >= zc;
            bool kept = above == keepAbove;
            return kept ? d : -d;
        }

        public static WeaponGeometry.Mask2D LoadMask(ItemStack stack, byte[,,] voxels, WeaponGeometry.Packed p)
        {
            if (stack?.Attributes == null || voxels == null) return null;
            ITreeAttribute tree = stack.Attributes.GetTreeAttribute(MaskAttr);
            if (tree == null) return null;

            int dx = voxels.GetLength(0), dz = voxels.GetLength(2);
            if (tree.GetInt("dx") != dx || tree.GetInt("dz") != dz) return null;

            long[] bits = (tree["b"] as LongArrayAttribute)?.value;
            if (bits == null || bits.Length != (dx * dz * Sub * Sub + 63) >> 6) return null;

            var orig = new WeaponGeometry.Mask2D { W = dx * Sub, H = dz * Sub, Bits = bits };
            var m = new WeaponGeometry.Mask2D
            {
                W = p.Len * Sub,
                H = p.Wid * Sub,
                Bits = new long[(p.Len * Sub * p.Wid * Sub + 63) >> 6]
            };

            int[] b = WeaponGeometry.Bounds(voxels);
            int minX = b[0], maxX = b[1], minZ = b[4], maxZ = b[5];

            for (int x = 0; x < dx; x++)
            for (int z = 0; z < dz; z++)
            {
                int px = Px(x, z, minX, maxX, minZ, maxZ, p.LengthZ, p.GripAtMaxEnd);
                int pz = Pz(x, z, minX, minZ, p.LengthZ);
                if (px < 0 || px >= p.Len || pz < 0 || pz >= p.Wid) continue;

                for (int u = 0; u < Sub; u++)
                for (int v = 0; v < Sub; v++)
                {
                    int ox = p.LengthZ ? z * Sub + u : x * Sub + u;
                    int oz = p.LengthZ ? x * Sub + v : z * Sub + v;
                    if (orig.Get(ox, oz)) m.Set(px * Sub + u, pz * Sub + v, true);
                }
            }
            return m;
        }

        public static void SaveMask(ItemStack stack, byte[,,] voxels, WeaponGeometry.Packed p, WeaponGeometry.Mask2D mask)
        {
            if (stack?.Attributes == null || voxels == null || mask == null) return;

            int dx = voxels.GetLength(0), dz = voxels.GetLength(2);
            var orig = new WeaponGeometry.Mask2D
            {
                W = dx * Sub,
                H = dz * Sub,
                Bits = new long[(dx * dz * Sub * Sub + 63) >> 6]
            };

            int[] b = WeaponGeometry.Bounds(voxels);
            int minX = b[0], maxX = b[1], minZ = b[4], maxZ = b[5];

            for (int x = 0; x < dx; x++)
            for (int z = 0; z < dz; z++)
            {
                int px = Px(x, z, minX, maxX, minZ, maxZ, p.LengthZ, p.GripAtMaxEnd);
                int pz = Pz(x, z, minX, minZ, p.LengthZ);
                if (px < 0 || px >= p.Len || pz < 0 || pz >= p.Wid) continue;

                for (int u = 0; u < Sub; u++)
                for (int v = 0; v < Sub; v++)
                {
                    if (!mask.Get(px * Sub + u, pz * Sub + v)) continue;
                    int ox = p.LengthZ ? z * Sub + u : x * Sub + u;
                    int oz = p.LengthZ ? x * Sub + v : z * Sub + v;
                    orig.Set(ox, oz, true);
                }
            }

            var tree = new TreeAttribute();
            tree.SetInt("v", 1);
            tree.SetInt("dx", dx);
            tree.SetInt("dz", dz);
            tree.SetBool("lz", p.LengthZ);
            tree.SetBool("grip", p.GripAtMaxEnd);
            tree["b"] = new LongArrayAttribute((long[])orig.Bits.Clone());
            stack.Attributes[MaskAttr] = tree;
        }

        public static void ClearMask(ItemStack stack)
        {
            stack?.Attributes?.RemoveAttribute(MaskAttr);
            stack?.Attributes?.RemoveAttribute(StrokeAttr);
        }

        // ---------------- 折线读写 ----------------
        //
        // 掩码是二值的，1/64 栅格化的斜线本身就是一级级小台阶，建场出来边缘一定是"毛毛"的。
        // 所以另外存一份折线（保留侧多边形），建场时按解析距离算覆盖率：
        // 直线就是直线，等值面插值能落在格子中间，不受栅格量化影响。
        //
        // 坐标用"体素数组下标"（voxels[x,y,z] 的 x / z），而不是包围盒相对坐标。
        // 磨掉一端会让包围盒变，数组下标不变，所以这份折线不会跟着错位。

        private static void SaveStroke(ItemStack stack, WeaponGeometry.Packed p,
            int[] xs, int[] zs, int minX, int maxX, int minZ, int maxZ, int keepX, int keepZ, bool closed)
        {
            if (stack?.Attributes == null || xs == null || zs == null || xs.Length < 2) return;

            TreeAttribute root = stack.Attributes.GetTreeAttribute(StrokeAttr) as TreeAttribute;
            if (root == null)
            {
                root = new TreeAttribute();
                stack.Attributes[StrokeAttr] = root;
            }

            var pts = new float[xs.Length * 2];
            for (int i = 0; i < xs.Length; i++)
            {
                MapXZ(p, xs[i], zs[i], minX, maxX, minZ, maxZ, out float mx, out float mz);
                pts[i * 2] = mx;
                pts[i * 2 + 1] = mz;
            }
            MapXZ(p, keepX, keepZ, minX, maxX, minZ, maxZ, out float kx, out float kz);

            // 保留侧：闭合轮廓按"光标在圈内还是圈外"，开口折线按光标在最长段的哪一侧
            int keepSide;
            if (closed)
            {
                keepSide = PointInPoly(pts, kx, kz) ? 1 : -1;
            }
            else
            {
                LongestSeg(xs, zs, out int sxa, out int sza, out int sxb, out int szb);
                keepSide = LineSide(sxa, sza, sxb, szb, keepX + 0.5f, keepZ + 0.5f);
            }

            int n = root.GetInt("n", 0);
            root["s" + n] = new FloatArrayAttribute(pts);
            root.SetInt("k" + n, keepSide);
            root.SetInt("c" + n, closed ? 1 : 0);
            root.SetInt("n", n + 1);
        }

        /// <summary>子格下标 → 存盘用的原始体素坐标（和 LoadStrokes 里的换算互逆）。</summary>
        private static void MapXZ(WeaponGeometry.Packed p, int sx, int sz,
            int minX, int maxX, int minZ, int maxZ, out float ox, out float oz)
        {
            float pxv = (float)sx / Sub, pzv = (float)sz / Sub;
            if (p.LengthZ)
            {
                ox = minX + pzv;
                oz = p.GripAtMaxEnd ? maxZ - pxv : minZ + pxv;
            }
            else
            {
                ox = p.GripAtMaxEnd ? maxX - pxv : minX + pxv;
                oz = minZ + pzv;
            }
        }

        /// <summary>折线上最长的一段（单位：子格下标），用来定"这一刀"的方向。</summary>
        private static void LongestSeg(int[] xs, int[] zs, out int ax0, out int az0, out int ax1, out int az1)
        {
            ax0 = xs[0]; az0 = zs[0]; ax1 = xs[1]; az1 = zs[1];
            float best = -1f;
            for (int i = 0; i < xs.Length - 1; i++)
            {
                float dx = xs[i + 1] - xs[i], dz = zs[i + 1] - zs[i];
                float l2 = dx * dx + dz * dz;
                if (l2 <= best) continue;
                best = l2;
                ax0 = xs[i]; az0 = zs[i]; ax1 = xs[i + 1]; az1 = zs[i + 1];
            }
        }

        /// <summary>点在有向线段所在直线的哪一侧：+1 / -1，0 = 在线上。</summary>
        private static int LineSide(int ax, int az, int bx, int bz, float px, float pz)
        {
            float cr = (bx - ax) * (pz - az) - (bz - az) * (px - ax);
            if (cr > 1e-6f) return 1;
            if (cr < -1e-6f) return -1;
            return 0;
        }

        /// <summary>
        /// 从 (ax,az) 沿着背离 (bx,bz) 的方向外延 len 个单位。
        /// 折线是"一刀"，两端必须伸出胚料之外，否则线尾会让刀口停在半路。
        /// </summary>
        private static void Extend(int ax, int az, int bx, int bz, int len, out int rx, out int rz)
        {
            float dx = ax - bx, dz = az - bz;
            float l = (float)Math.Sqrt(dx * dx + dz * dz);
            if (l < 1e-3f) { rx = ax; rz = az; return; }
            rx = ax + (int)Math.Round(dx / l * len);
            rz = az + (int)Math.Round(dz / l * len);
        }

        /// <summary>
        /// 点落在折线的哪一侧：+1 / -1（0 = 正好在线上）。
        /// 取最近一段的方向做叉积，多段折线也按最近的段判断。
        /// </summary>
        public static int SideSign(int[] xs, int[] zs, float px, float pz)
        {
            float best = float.MaxValue;
            int sign = 0;
            for (int i = 0; i < xs.Length - 1; i++)
            {
                float ax = xs[i] + 0.5f, az = zs[i] + 0.5f;
                float bx = xs[i + 1] + 0.5f, bz = zs[i + 1] + 0.5f;
                float vx = bx - ax, vz = bz - az;
                float len2 = vx * vx + vz * vz;
                float t = len2 <= 1e-6f ? 0f : ((px - ax) * vx + (pz - az) * vz) / len2;
                if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
                float dx = px - (ax + vx * t), dz = pz - (az + vz * t);
                float d = (float)Math.Sqrt(dx * dx + dz * dz);
                if (d >= best) continue;
                best = d;
                float cr = vx * (pz - az) - vz * (px - ax);
                if (cr > 1e-6f) sign = 1;
                else if (cr < -1e-6f) sign = -1;
                else sign = 0;
            }
            return sign;
        }

        /// <summary>点是否落在闭合折线（子格下标）内部。</summary>
        private static bool PointInPolySub(int[] xs, int[] zs, float px, float pz)
        {
            bool inside = false;
            int m = xs.Length;
            for (int i = 0, j = m - 1; i < m; j = i++)
            {
                float xi = xs[i], zi = zs[i];
                float xj = xs[j], zj = zs[j];
                if ((zi > pz) != (zj > pz))
                {
                    float x = xi + (pz - zi) / (zj - zi) * (xj - xi);
                    if (px < x) inside = !inside;
                }
            }
            return inside;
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

        /// <summary>一条折线：顶点（当前打包坐标，1/64 格）+ 保留侧方向（+1 / -1）。</summary>
        public sealed class Stroke
        {
            public float[] Pts;
            /// <summary>闭合轮廓时：+1 = 保留多边形内部，-1 = 保留外部；开口折线时为直线两侧。</summary>
            public int KeepSide;
            /// <summary>true = 闭合轮廓（面板画的），false = 老的一条直线（命令打的）。</summary>
            public bool Closed;
        }

        /// <summary>读回所有折线，换算到当前打包坐标（单位 1/64 格，x/z 交替）。</summary>
        public static List<Stroke> LoadStrokes(ItemStack stack, byte[,,] voxels, WeaponGeometry.Packed p)
        {
            var list = new List<Stroke>();
            if (stack?.Attributes == null || voxels == null) return list;

            ITreeAttribute tree = stack.Attributes.GetTreeAttribute(StrokeAttr);
            if (tree == null) return list;

            int[] b = WeaponGeometry.Bounds(voxels);
            if (b[1] < 0) return list;
            int minX = b[0], maxX = b[1], minZ = b[4], maxZ = b[5];

            int n = tree.GetInt("n", 0);
            for (int s = 0; s < n; s++)
            {
                // 早期存下来的折线没有方向记录（或记的是旧的多边形内外），建场会保留反，
                // 直接当作没有折线，退回掩码路径。
                int k = tree.GetInt("k" + s, 0);
                if (k != 1 && k != -1) return list;
                bool closed = tree.GetInt("c" + s, 0) != 0;

                float[] pts = (tree["s" + s] as FloatArrayAttribute)?.value;
                if (pts == null || pts.Length < 6) continue;

                var outPts = new float[pts.Length];
                for (int i = 0; i + 1 < pts.Length; i += 2)
                {
                    float ox = pts[i], oz = pts[i + 1];
                    if (p.LengthZ)
                    {
                        outPts[i] = Sub * (p.GripAtMaxEnd ? maxZ - oz : oz - minZ);
                        outPts[i + 1] = Sub * (ox - minX);
                    }
                    else
                    {
                        outPts[i] = Sub * (p.GripAtMaxEnd ? maxX - ox : ox - minX);
                        outPts[i + 1] = Sub * (oz - minZ);
                    }
                }
                list.Add(new Stroke { Pts = outPts, KeepSide = k, Closed = closed });
            }
            return list;
        }

        /// <summary>还能磨掉多少子格（按基线算）。</summary>
        public static int Allowance(ItemStack stack, int currentSub)
        {
            int baseline = stack?.Attributes?.GetInt(BaseSubAttr, 0) ?? 0;
            if (baseline <= 0) baseline = currentSub;
            float frac = WeaponBalance.Cfg?.refine?.maxRemovedFraction ?? 0.30f;
            int allowed = (int)Math.Floor(baseline * frac);
            return Math.Max(0, allowed - (baseline - currentSub));
        }

        // ---------------- 提交 ----------------

        /// <summary>只读度量：网格尺寸、体素数、实心子格数、基线、剩余可磨量。</summary>
        public static Outcome Measure(ItemStack stack)
        {
            var o = new Outcome();
            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            if (voxels == null) return Fail(o, "err-refine-novoxels");

            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), WeaponMeshBuilder.SizeFor(stack));
            if (!p.Valid) return Fail(o, "err-refine-novoxels");

            int w = p.Len * Sub, h = p.Wid * Sub;
            WeaponGeometry.Mask2D solid = WeaponGeometry.Mask2D.FromPacked(p);
            WeaponGeometry.Mask2D old = LoadMask(stack, voxels, p);
            if (old != null)
            {
                for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                    if (!old.Get(x, z)) solid.Set(x, z, false);
            }

            o.Ok = true;
            o.GridW = w;
            o.GridH = h;
            o.BeforeVoxels = p.VoxelCount;
            o.BeforeSub = solid.Count;
            o.AfterSub = solid.Count;
            o.AllowanceSub = Allowance(stack, solid.Count);
            return o;
        }

        public static Outcome Apply(ItemStack stack, int[] xs, int[] zs, int keepX, int keepZ, bool closed = false)
        {
            var o = new Outcome();

            if (!WeaponMeshBuilder.IsBillet(stack)) return Fail(o, "err-refine-billet");
            if (ForgeDemo.GetStage(stack) > ForgeDemo.StageShaped) return Fail(o, "err-refine-stage");
            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            if (voxels == null) return Fail(o, "err-refine-novoxels");

            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), WeaponMeshBuilder.SizeFor(stack));
            if (!p.Valid) return Fail(o, "err-refine-novoxels");

            int w = p.Len * Sub, h = p.Wid * Sub;
            o.GridW = w;
            o.GridH = h;
            o.BeforeVoxels = p.VoxelCount;

            // 现有实心轮廓：体素自带掩码与上次留下的掩码取交
            WeaponGeometry.Mask2D solid = WeaponGeometry.Mask2D.FromPacked(p);
            WeaponGeometry.Mask2D old = LoadMask(stack, voxels, p);
            if (old != null)
            {
                for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                    if (!old.Get(x, z)) solid.Set(x, z, false);
            }
            o.BeforeSub = solid.Count;
            o.AllowanceSub = Allowance(stack, solid.Count);

            if (xs == null || zs == null || xs.Length < 2 || xs.Length != zs.Length) return Fail(o, "err-refine-points");
            if (keepX < 0 || keepX >= w || keepZ < 0 || keepZ >= h) return Fail(o, "err-refine-keep");

            int keepX0 = keepX, keepZ0 = keepZ;
            int[] cx, cz;
            bool keepInside = false;

            if (closed)
            {
                // 闭合轮廓：就是鼠标画的那个圈，不做外延，保留圈内还是圈外由光标位置决定。
                if (xs.Length < 3) return Fail(o, "err-refine-points");
                cx = xs; cz = zs;
                keepInside = PointInPolySub(xs, zs, keepX0 + 0.5f, keepZ0 + 0.5f);
            }
            else
            {
                // 折线两端沿自身方向外延，让这一刀真正贯穿整块料。
                int extLen = w + h;
                int np = xs.Length;
                cx = new int[np + 2];
                cz = new int[np + 2];
                Extend(xs[0], zs[0], xs[1], zs[1], extLen, out cx[0], out cz[0]);
                for (int i = 0; i < np; i++) { cx[i + 1] = xs[i]; cz[i + 1] = zs[i]; }
                cx[np + 1] = xs[np - 1]; cz[np + 1] = zs[np - 1];
                Extend(xs[np - 1], zs[np - 1], xs[np - 2], zs[np - 2], extLen, out cx[np + 1], out cz[np + 1]);
            }

            int ax0 = 0, az0 = 0, ax1 = 0, az1 = 0;
            int cursorSide = 0;
            if (!closed)
            {
                // 折线是"一刀"：用最长的那一段定方向，当成贯穿整块料的一条直线，
                // 光标在哪一侧就留哪一侧。
                LongestSeg(cx, cz, out ax0, out az0, out ax1, out az1);
                cursorSide = LineSide(ax0, az0, ax1, az1, keepX0 + 0.5f, keepZ0 + 0.5f);
                if (cursorSide == 0) return Fail(o, "err-refine-keep");
            }

            // 新掩码 = 保留侧 ∩ 原本有料
            var next = new WeaponGeometry.Mask2D { W = w, H = h, Bits = new long[(w * h + 63) >> 6] };
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                if (!solid.Get(x, z)) continue;
                bool keep;
                if (closed)
                {
                    keep = PointInPolySub(cx, cz, x + 0.5f, z + 0.5f) == keepInside;
                }
                else
                {
                    int side = LineSide(ax0, az0, ax1, az1, x + 0.5f, z + 0.5f);
                    keep = side == 0 || side == cursorSide;
                }
                if (keep) next.Set(x, z, true);
            }

            o.AfterSub = next.Count;
            o.RemovedSub = o.BeforeSub - o.AfterSub;
            if (o.AfterSub <= 0) return Fail(o, "err-refine-empty");

            // 4) 上限：累计磨掉的子格不能超过基线的允许比例
            int baseline = stack.Attributes.GetInt(BaseSubAttr, 0);
            if (baseline <= 0) baseline = solid.Count;
            float frac = WeaponBalance.Cfg?.refine?.maxRemovedFraction ?? 0.30f;
            int allowed = (int)Math.Floor(baseline * frac);
            if (baseline - o.AfterSub > allowed)
            {
                o.AllowanceSub = Math.Max(0, allowed - (baseline - solid.Count));
                return Fail(o, "err-refine-limit");
            }

            // 5) 体素只砍"整列全空"的列
            int[] b = WeaponGeometry.Bounds(voxels);
            int minX = b[0], maxX = b[1], minZ = b[4], maxZ = b[5];

            byte[,,] result = CullVoxels(voxels, next, p, out int afterVoxels);
            o.AfterVoxels = afterVoxels;

            // 6) 写回：体素 + 掩码 + 基线 + 修订号（四处网格自动重建）
            stack.Attributes.SetBytes("voxels", BlockEntityAnvil.serializeVoxels(result));
            SaveMask(stack, voxels, p, next);
            SaveStroke(stack, p, cx, cz, minX, maxX, minZ, maxZ, keepX0, keepZ0, closed);
            int strokeCount = 0;
            ITreeAttribute st = stack.Attributes.GetTreeAttribute(StrokeAttr);
            if (st != null) strokeCount = st.GetInt("n", 0);
            ForgeDemo.ServerApi?.Logger?.Notification("[freeforge] 折线已写入：共 {0} 条", strokeCount);
            stack.Attributes.SetInt(BaseSubAttr, baseline);
            WeaponMeshBuilder.BumpGeometryRevision(stack);

            // 至少修过一刀就算"已修型"，后面才能对着砂轮开刃
            if (ForgeDemo.GetStage(stack) < ForgeDemo.StageShaped)
                ForgeDemo.SetStage(stack, ForgeDemo.StageShaped);

            o.Ok = true;
            o.AllowanceSub = Math.Max(0, allowed - (baseline - o.AfterSub));
            return o;
        }

        // ---------------- 两点一刀 ----------------

        public const string CutPtsAttr = "ffCutPts";

        /// <summary>
        /// 把玩家点的几个点采样成一条线：两个点就是直线，三个点以上就是穿过这些点的平滑曲线
        /// （Catmull-Rom，两端重复端点，不会越过首尾点）。
        /// 返回 x/z 交替的坐标，单位是 1/64 子格。
        /// </summary>
        public static float[] SampleCurve(int[] xs, int[] zs)
        {
            int m = xs.Length;
            if (m < 2) return null;

            if (m == 2)
            {
                var line = new float[4];
                line[0] = xs[0]; line[1] = zs[0];
                line[2] = xs[1]; line[3] = zs[1];
                return line;
            }

            if (m == 3)
            {
                // 三个点就当成"给定弧上三点"，直接过这三点画一段真正的圆弧
                float[] arc = SampleCircleArc(xs, zs);
                if (arc != null) return arc;
                // 三点共线才退回下面的折线/样条
            }


            var list = new List<float>();
            list.Add(xs[0]);
            list.Add(zs[0]);

            for (int i = 0; i < m - 1; i++)
            {
                int i0 = Math.Max(i - 1, 0);
                int i1 = i, i2 = i + 1;
                int i3 = Math.Min(i + 2, m - 1);

                float x0 = xs[i0], z0 = zs[i0];
                float x1 = xs[i1], z1 = zs[i1];
                float x2 = xs[i2], z2 = zs[i2];
                float x3 = xs[i3], z3 = zs[i3];

                float segLen = (float)Math.Sqrt((x2 - x1) * (x2 - x1) + (z2 - z1) * (z2 - z1));
                int steps = Math.Max(2, (int)Math.Ceiling(segLen * 8f));

                for (int s = 1; s <= steps; s++)
                {
                    float t = (float)s / steps;
                    list.Add(CatmullRom(x0, x1, x2, x3, t));
                    list.Add(CatmullRom(z0, z1, z2, z3, t));
                }
            }
            return list.ToArray();
        }

        private static float CatmullRom(float p0, float p1, float p2, float p3, float t)
        {
            float t2 = t * t, t3 = t2 * t;
            return 0.5f * ((2f * p1)
                + (-p0 + p2) * t
                + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2
                + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
        }

        private static float Wrap2Pi(float a)
        {
            const float TAU = (float)(Math.PI * 2.0);
            while (a < 0f) a += TAU;
            while (a >= TAU) a -= TAU;
            return a;
        }

        /// <summary>过三个点画一段真正的圆弧（三点共线返回 null）。</summary>
        private static float[] SampleCircleArc(int[] xs, int[] zs)
        {
            float ax = xs[0], az = zs[0];
            float bx = xs[1], bz = zs[1];
            float cx = xs[2], cz = zs[2];

            float d = 2f * (ax * (bz - cz) + bx * (cz - az) + cx * (az - bz));
            if (Math.Abs(d) < 1e-3f) return null;

            float a2 = ax * ax + az * az;
            float b2 = bx * bx + bz * bz;
            float c2 = cx * cx + cz * cz;

            float ux = (a2 * (bz - cz) + b2 * (cz - az) + c2 * (az - bz)) / d;
            float uz = (a2 * (cx - bx) + b2 * (ax - cx) + c2 * (bx - ax)) / d;
            float r = (float)Math.Sqrt((ax - ux) * (ax - ux) + (az - uz) * (az - uz));
            if (r < 1e-3f || float.IsNaN(r) || float.IsInfinity(r)) return null;

            float a0 = (float)Math.Atan2(az - uz, ax - ux);
            float a1 = (float)Math.Atan2(bz - uz, bx - ux);
            float a2a = (float)Math.Atan2(cz - uz, cx - ux);

            float sweepCcw = Wrap2Pi(a2a - a0);
            float midCcw = Wrap2Pi(a1 - a0);
            bool ccw = midCcw <= sweepCcw;
            float sweep = ccw ? sweepCcw : sweepCcw - (float)(Math.PI * 2.0);

            int steps = Math.Max(10, (int)Math.Ceiling(Math.Abs(sweep) * r * 8f));
            if (steps > 4096) steps = 4096;

            var list = new List<float>(steps * 2 + 2);
            for (int s = 0; s <= steps; s++)
            {
                float a = a0 + sweep * ((float)s / steps);
                list.Add(ux + r * (float)Math.Cos(a));
                list.Add(uz + r * (float)Math.Sin(a));
            }
            return list.ToArray();
        }

        /// <summary>
        /// 沿玩家画的线（直线或平滑曲线）磨一刀。
        /// 语义：线就是最终的刃口边缘，线所在一侧（side=+1 屏幕下方 / -1 屏幕上方）
        /// 在首末点横坐标范围内的料整片磨掉，线本身那半格也算磨掉；
        /// 保留的另一侧会做连通性裁剪，不留悬空碎块。
        /// 线的范围严格限定在首尾两点之间，不外延。
        /// 面板的红色预览用的是同一套判定（ComputeCut）。
        /// </summary>
        public static Outcome ApplyCut(ItemStack stack, int[] xs, int[] zs, int side, bool extend = false)
        {
            var o = new Outcome();

            if (!WeaponMeshBuilder.IsBillet(stack)) return Fail(o, "err-refine-billet");
            if (ForgeDemo.GetStage(stack) > ForgeDemo.StageShaped) return Fail(o, "err-refine-stage");
            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            if (voxels == null) return Fail(o, "err-refine-novoxels");

            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), WeaponMeshBuilder.SizeFor(stack));
            if (!p.Valid) return Fail(o, "err-refine-novoxels");

            int w = p.Len * Sub, h = p.Wid * Sub;
            o.GridW = w;
            o.GridH = h;
            o.BeforeVoxels = p.VoxelCount;

            WeaponGeometry.Mask2D solid = WeaponGeometry.Mask2D.FromPacked(p);
            WeaponGeometry.Mask2D old = LoadMask(stack, voxels, p);
            if (old != null)
            {
                for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                    if (!old.Get(x, z)) solid.Set(x, z, false);
            }
            o.BeforeSub = solid.Count;
            o.AllowanceSub = Allowance(stack, solid.Count);

            float[] curve = SampleCurve(xs, zs);
            if (curve == null || curve.Length < 4) return Fail(o, "err-refine-line");
            if (xs[0] == xs[xs.Length - 1] && zs[0] == zs[zs.Length - 1]) return Fail(o, "err-refine-line");

            bool[] solidArr = new bool[w * h];
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
                solidArr[z * w + x] = solid.Get(x, z);

            bool[] cut = ComputeCut(solidArr, w, h, curve, xs, zs, side, extend);

            // 划线裁剪：不动体素，只把"线外侧"记下来。区域是否保留由所有刀口的矢量轮廓一起判。
            int removed = 0;
            for (int ci = 0; ci < cut.Length; ci++)
                if (cut[ci]) removed++;
            if (removed <= 0) return Fail(o, "err-refine-empty-paint");

            List<CutRec> hist = LoadCuts(stack);

            int keptBefore = 0, keptCount = 0;
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                if (!solid.Get(x, z)) continue;

                bool keepAll = true;
                for (int k = 0; k < hist.Count; k++)
                {
                    if (CutSignedDist(hist[k], x + 0.5f, z + 0.5f) <= 0f) { keepAll = false; break; }
                }
                if (!keepAll) continue;

                keptBefore++;
                if (!cut[z * w + x]) keptCount++;
            }

            o.AfterSub = keptCount;
            o.RemovedSub = keptBefore - o.AfterSub;
            if (o.RemovedSub <= 0) return Fail(o, "err-refine-empty-paint");
            if (o.AfterSub <= 0) return Fail(o, "err-refine-empty");

            int baseline = stack.Attributes.GetInt(BaseSubAttr, 0);
            if (baseline <= 0) baseline = keptBefore;
            float frac = WeaponBalance.Cfg?.refine?.maxRemovedFraction ?? 0.30f;
            int allowed = (int)Math.Floor(baseline * frac);
            int usedBefore = baseline - keptBefore;
            if (baseline - o.AfterSub > allowed)
            {
                o.AllowanceSub = Math.Max(0, allowed - usedBefore);
                o.PercentRemain = PercentRemain(o.AllowanceSub, baseline);
                return Fail(o, "err-refine-limit");
            }

            o.AfterVoxels = o.BeforeVoxels;

            // 体素保持原样（不擦除），掩码写成完整轮廓，外形完全由矢量刀口决定
            var full = new WeaponGeometry.Mask2D { W = w, H = h, Bits = new long[(w * h + 63) >> 6] };
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
                if (solid.Get(x, z)) full.Set(x, z, true);
            SaveMask(stack, voxels, p, full);

            stack.Attributes.RemoveAttribute(StrokeAttr);
            stack.Attributes[CutPtsAttr] = new FloatArrayAttribute(curve);
            AppendCutHistory(stack, curve, side, extend, xs, zs);
            stack.Attributes.SetInt(BaseSubAttr, baseline);
            WeaponMeshBuilder.BumpGeometryRevision(stack);

            // 至少修过一刀就算"已修型"，后面才能对着砂轮开刃
            if (ForgeDemo.GetStage(stack) < ForgeDemo.StageShaped)
                ForgeDemo.SetStage(stack, ForgeDemo.StageShaped);

            o.Ok = true;
            o.BeforeSub = keptBefore;
            o.RemovedSub = keptBefore - o.AfterSub;
            o.AllowanceSub = Math.Max(0, allowed - (baseline - o.AfterSub));
            o.PercentRemain = PercentRemain(o.AllowanceSub, baseline);
            return o;
        }

        /// <summary>
        /// 一刀的磨除区域（服务端与面板预览共用同一套判定）。
        /// 规则：线就是最终轮廓；在首末点横坐标区间内，按每一列的轮廓高度 z(x) 判上下，
        /// 线所在的那半格连同它选中的那一侧整片磨掉。首末点以外的横坐标不动。
        /// side: +1=磨掉屏幕下方（z 更小的那侧）/-1=磨掉屏幕上方。
        /// </summary>
        public static bool[] ComputeCut(bool[] solid, int w, int h, float[] curve, int[] xs, int[] zs, int side, bool extend = false)
        {
            bool[] rem = new bool[w * h];
            if (solid == null || curve == null || curve.Length < 4) return rem;
            if (side == 0) side = 1;

            // 每一列只算一次轮廓高度，后面所有格子都用它判上下。
            // 默认端点锁死；勾了"切到料边"就沿端点切线延长，一直切到料边（收尖、清边缘用这个）。
            int minX = Math.Min(xs[0], xs[xs.Length - 1]);
            int maxX = Math.Max(xs[0], xs[xs.Length - 1]);

            float[] colZ = new float[w];
            bool[] colOk = new bool[w];

            for (int x = 0; x < w; x++)
                colOk[x] = extend
                    ? ZAtXExt(curve, x + 0.5f, out colZ[x], out _)
                    : ZAtX(curve, x + 0.5f, out colZ[x]);

            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                int ci = z * w + x;
                if (!solid[ci]) continue;

                if (!extend && (x < minX || x > maxX)) continue;
                if (!colOk[x]) continue;

                float cz = z + 0.5f;
                float d = cz - colZ[x];

                // 线穿过的那半格也磨掉，刃口才贴着线
                if (Math.Abs(d) <= 0.5f) { rem[ci] = true; continue; }

                bool below = d < 0f;
                if ((side > 0 && below) || (side < 0 && !below)) rem[ci] = true;
            }

            return rem;
        }

        /// <summary>点到线段（不是无限直线）的距离。</summary>
        private static float SegDistCell(float px, float pz, float ax, float az, float bx, float bz)
        {
            float vx = bx - ax, vz = bz - az;
            float len2 = vx * vx + vz * vz;
            float t = len2 <= 1e-6f ? 0f : ((px - ax) * vx + (pz - az) * vz) / len2;
            if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
            float dx = px - (ax + vx * t), dz = pz - (az + vz * t);
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>点到点的距离（子格）。</summary>
        public static float DistPoint(float ax, float az, float bx, float bz)
            => (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));

        /// <summary>点到整条采样线（各段折线）的最近距离，单位子格。</summary>
        private static float DistToCurve(float[] c, float px, float pz)
        {
            int m = c.Length / 2;
            float best = float.MaxValue;
            for (int i = 0; i < m - 1; i++)
            {
                float d = SegDistCell(px, pz, c[i * 2], c[i * 2 + 1], c[(i + 1) * 2], c[(i + 1) * 2 + 1]);
                if (d < best) best = d;
            }
            return best;
        }

        /// <summary>上一刀的两个端点（子格坐标，x/z 交替），用来让切口与轮廓相接的角保持尖锐。</summary>
        public static float[] LoadCutEnds(ItemStack stack)
        {
            if (stack?.Attributes == null) return null;
            float[] pts = (stack.Attributes[CutPtsAttr] as FloatArrayAttribute)?.value;
            if (pts == null || pts.Length < 4) return null;
            var ends = new float[4];
            ends[0] = pts[0];
            ends[1] = pts[1];
            ends[2] = pts[pts.Length - 2];
            ends[3] = pts[pts.Length - 1];
            return ends;
        }

        /// <summary>只保留跟主体（面积最大的连通块）相连的格子，其余置空。</summary>
        private static void KeepMainBody(WeaponGeometry.Mask2D mask)
        {
            int w = mask.W, h = mask.H, n = w * h;
            var label = new int[n];
            for (int i = 0; i < n; i++) label[i] = -1;

            var queue = new int[n];
            int best = -1, bestCount = 0, tag = 0;

            for (int start = 0; start < n; start++)
            {
                int sx = start % w, sz = start / w;
                if (label[start] >= 0 || !mask.Get(sx, sz)) continue;

                int head = 0, tail = 0, count = 0;
                queue[tail++] = start;
                label[start] = tag;
                while (head < tail)
                {
                    int cur = queue[head++];
                    count++;
                    int x = cur % w, z = cur / w;
                    for (int d = 0; d < 4; d++)
                    {
                        int nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0);
                        int nz = z + (d == 2 ? 1 : d == 3 ? -1 : 0);
                        if (nx < 0 || nx >= w || nz < 0 || nz >= h) continue;
                        int ni = nz * w + nx;
                        if (label[ni] >= 0 || !mask.Get(nx, nz)) continue;
                        label[ni] = tag;
                        queue[tail++] = ni;
                    }
                }
                if (count > bestCount) { bestCount = count; best = tag; }
                tag++;
            }

            if (best < 0) return;
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
                if (mask.Get(x, z) && label[z * w + x] != best) mask.Set(x, z, false);
        }

        // ---------------- 刷子：直接磨掉涂掉的格子 ----------------

        /// <summary>
        /// 面板刷子：Xs/Zs 是 1/64 子格坐标，每一对就是"磨掉这一格"。
        /// 没有"保留侧"这回事，涂到哪磨到哪，边缘那一圈也能直接刮掉。
        /// </summary>
        public static Outcome ApplyBrush(ItemStack stack, int[] xs, int[] zs)
        {
            var o = new Outcome();

            if (!WeaponMeshBuilder.IsBillet(stack)) return Fail(o, "err-refine-billet");
            if (ForgeDemo.GetStage(stack) > ForgeDemo.StageShaped) return Fail(o, "err-refine-stage");
            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            if (voxels == null) return Fail(o, "err-refine-novoxels");

            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), WeaponMeshBuilder.SizeFor(stack));
            if (!p.Valid) return Fail(o, "err-refine-novoxels");

            int w = p.Len * Sub, h = p.Wid * Sub;
            o.GridW = w;
            o.GridH = h;
            o.BeforeVoxels = p.VoxelCount;

            WeaponGeometry.Mask2D solid = WeaponGeometry.Mask2D.FromPacked(p);
            WeaponGeometry.Mask2D old = LoadMask(stack, voxels, p);
            if (old != null)
            {
                for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                    if (!old.Get(x, z)) solid.Set(x, z, false);
            }
            o.BeforeSub = solid.Count;
            o.AllowanceSub = Allowance(stack, solid.Count);

            if (xs == null || zs == null || xs.Length == 0 || xs.Length != zs.Length)
                return Fail(o, "err-refine-empty-paint");

            var next = new WeaponGeometry.Mask2D { W = w, H = h, Bits = new long[(w * h + 63) >> 6] };
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
                if (solid.Get(x, z)) next.Set(x, z, true);

            for (int i = 0; i < xs.Length; i++)
            {
                if (xs[i] < 0 || xs[i] >= w || zs[i] < 0 || zs[i] >= h) continue;
                next.Set(xs[i], zs[i], false);
            }

            o.AfterSub = next.Count;
            o.RemovedSub = o.BeforeSub - o.AfterSub;
            if (o.RemovedSub <= 0)
            {
                o.AllowanceSub = Allowance(stack, solid.Count);
                return Fail(o, "err-refine-empty-paint");
            }
            if (o.AfterSub <= 0) return Fail(o, "err-refine-empty");

            int baseline = stack.Attributes.GetInt(BaseSubAttr, 0);
            if (baseline <= 0) baseline = solid.Count;
            float frac = WeaponBalance.Cfg?.refine?.maxRemovedFraction ?? 0.30f;
            int allowed = (int)Math.Floor(baseline * frac);
            if (baseline - o.AfterSub > allowed)
            {
                o.AllowanceSub = Math.Max(0, allowed - (baseline - solid.Count));
                return Fail(o, "err-refine-limit");
            }

            byte[,,] result = CullVoxels(voxels, next, p, out int afterVoxels);
            o.AfterVoxels = afterVoxels;

            stack.Attributes.SetBytes("voxels", BlockEntityAnvil.serializeVoxels(result));
            SaveMask(stack, voxels, p, next);
            // 刷子不看折线；留着旧折线会让建场按旧轮廓走，这里直接清掉
            stack.Attributes.RemoveAttribute(StrokeAttr);
            stack.Attributes.SetInt(BaseSubAttr, baseline);
            WeaponMeshBuilder.BumpGeometryRevision(stack);

            // 至少修过一刀就算"已修型"，后面才能对着砂轮开刃
            if (ForgeDemo.GetStage(stack) < ForgeDemo.StageShaped)
                ForgeDemo.SetStage(stack, ForgeDemo.StageShaped);

            o.Ok = true;
            o.AllowanceSub = Math.Max(0, allowed - (baseline - o.AfterSub));
            return o;
        }

        /// <summary>体素只砍"整列全空"的列（部分保留的列留着，轮廓交给掩码）。</summary>
        private static byte[,,] CullVoxels(byte[,,] voxels, WeaponGeometry.Mask2D next,
            WeaponGeometry.Packed p, out int afterVoxels)
        {
            int[] b = WeaponGeometry.Bounds(voxels);
            int minX = b[0], maxX = b[1], minZ = b[4], maxZ = b[5];
            bool lengthZ = p.LengthZ, grip = p.GripAtMaxEnd;

            byte[,,] result = new byte[voxels.GetLength(0), voxels.GetLength(1), voxels.GetLength(2)];
            afterVoxels = 0;
            for (int x = 0; x < voxels.GetLength(0); x++)
            for (int y = 0; y < voxels.GetLength(1); y++)
            for (int z = 0; z < voxels.GetLength(2); z++)
            {
                if (voxels[x, y, z] == 0) continue;

                int px = lengthZ
                    ? (grip ? maxZ - z : z - minZ)
                    : (grip ? maxX - x : x - minX);
                int pz = lengthZ ? x - minX : z - minZ;

                if (px < 0 || px >= p.Len || pz < 0 || pz >= p.Wid) continue;

                bool any = false;
                for (int u = 0; u < Sub && !any; u++)
                for (int v = 0; v < Sub && !any; v++)
                    if (next.Get(px * Sub + u, pz * Sub + v)) any = true;
                if (!any) continue;

                result[x, y, z] = voxels[x, y, z];
                afterVoxels++;
            }
            return result;
        }

        // ---------------- 栅格化 ----------------

        private static void RasterLine(bool[,] g, int x0, int z0, int x1, int z1)
        {
            int w = g.GetLength(0), h = g.GetLength(1);
            int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
            int dz = -Math.Abs(z1 - z0), sz = z0 < z1 ? 1 : -1;
            int err = dx + dz;

            while (true)
            {
                if (x0 >= 0 && x0 < w && z0 >= 0 && z0 < h) g[x0, z0] = true;
                if (x0 == x1 && z0 == z1) break;
                int e2 = 2 * err;
                if (e2 >= dz) { err += dz; x0 += sx; }
                if (e2 <= dx) { err += dx; z0 += sz; }
            }
        }

        /// <summary>四邻域洪泛，边界格与网格外都不可穿。</summary>
        private static bool[,] Flood(bool[,] edge, int w, int h, int sx, int sz)
        {
            bool[,] keep = new bool[w, h];
            var queue = new Queue<int>();
            keep[sx, sz] = true;
            queue.Enqueue(sz * w + sx);

            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                int x = cur % w, z = cur / w;
                foreach (int[] d in new[] { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } })
                {
                    int nx = x + d[0], nz = z + d[1];
                    if (nx < 0 || nx >= w || nz < 0 || nz >= h) continue;
                    if (edge[nx, nz] || keep[nx, nz]) continue;
                    keep[nx, nz] = true;
                    queue.Enqueue(nz * w + nx);
                }
            }
            return keep;
        }
    }
}
