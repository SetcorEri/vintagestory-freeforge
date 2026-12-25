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
    /// 磨除总量不设上限（0.10.0 起取消基线的 30% 上限）。
    /// </summary>
    public static class WeaponRefine
    {
        /// <summary>1/64 掩码：TreeAttribute{ v, w, h, b }。</summary>
        public const string MaskAttr = "ffMask";
        /// <summary>没被刀口按格子削过的底稿掩码（只含体素轮廓 + 刷子/折线修型）：三维预览按刀口平面裁它。</summary>
        public const string CutBaseAttr = "ffCutBase";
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
            public bool Bounded;    // true = 只切首尾两端点之间，端点以外整片保留
            public float MinX, MaxX;
            public float[] Pts;      // x/z 交替，打包坐标
            // 新修型刀（±4）：折线当墙，玩家点在哪一块就保留哪一块（保留块 = 与 Ref 点连线不穿过折线的格子）
            public bool UseRef;
            public float RefX, RefZ;
        }

        private static void AppendCutHistory(ItemStack stack, float[] curve, int side, bool extend, int[] xs, int[] zs,
            bool bounded = false, bool useRef = false, float refX = 0f, float refZ = 0f)
        {
            if (stack?.Attributes == null || curve == null || curve.Length < 4) return;

            var list = new List<float>();
            float[] old = (stack.Attributes[CutHistAttr] as FloatArrayAttribute)?.value;
            if (old != null) list.AddRange(old);

            int n = curve.Length / 2;
            list.Add(n);
            // ±4 = 折线当墙按点击点所在块保留（后面紧跟 refX,refZ 两个数）；±3 = 只切两端点之间；
            // ±2 = 这一刀一直切到料边；±1 = 老版按列比 z 的算法
            int mag = useRef ? 4 : (bounded ? 3 : (extend ? 2 : 1));
            list.Add((side >= 0 ? 1 : -1) * mag);
            list.Add(Math.Min(xs[0], xs[xs.Length - 1]));
            list.Add(Math.Max(xs[0], xs[xs.Length - 1]));
            if (useRef) { list.Add(refX); list.Add(refZ); }
            list.AddRange(curve);

            stack.Attributes[CutHistAttr] = new FloatArrayAttribute(list.ToArray());
        }

        // ---------------- 逐刀打磨进度（划线 → 砂轮按住右键按体积计时磨掉） ----------------
        //
        // ffCutGrind 与 ffCutHist 的刀口一一对应，每刀 4 个数：[done(0/1), 进度秒, 总秒, 面别]
        //   总秒 = 这一刀磨掉的体积（子格数）× refine.grindSecondsPerSubcell
        //   面别：+1 俯视上面划线、-1 翻面划线、0 老数据未知。同一格体素不允许两面都划（防渲染 bug）
        // 老存档没有这个属性：整件是否生效看 ffTrimGrindDone（老逻辑），第一次需要逐刀记录时补齐。

        public const string CutGrindAttr = "ffCutGrind";
        public const int FaceAny = 0;
        public const int FaceTop = 1;
        public const int FaceBottom = -1;

        public static float[] LoadCutGrind(ItemStack stack)
            => (stack?.Attributes?[CutGrindAttr] as FloatArrayAttribute)?.value;

        public static void SaveCutGrind(ItemStack stack, float[] g)
        {
            if (stack?.Attributes == null) return;
            if (g == null || g.Length == 0) stack.Attributes.RemoveAttribute(CutGrindAttr);
            else stack.Attributes[CutGrindAttr] = new FloatArrayAttribute(g);
        }

        private static float GrindSecPerSub()
        {
            float s = WeaponBalance.Cfg?.refine?.grindSecondsPerSubcell ?? 0.03f;
            return s > 0f ? s : 0.03f;
        }

        /// <summary>把"逐刀打磨记录"补齐到 cutCount 刀。老存档（没有 ffCutGrind）按 ffTrimGrindDone 决定已磨/未磨。</summary>
        public static float[] EnsureCutGrind(ItemStack stack, int cutCount)
        {
            float[] g = LoadCutGrind(stack);
            int need = Math.Max(0, cutCount) * 4;
            var arr = new List<float>(Math.Max(need, g?.Length ?? 0) + 4);
            if (g != null)
            {
                arr.AddRange(g);
            }
            else
            {
                bool visible = TrimVisible(stack);
                for (int i = 0; i < cutCount; i++)
                {
                    arr.Add(visible ? 1f : 0f);
                    arr.Add(0f);
                    arr.Add(visible ? 0f : 1.5f);
                    arr.Add(FaceAny);
                }
            }
            while (arr.Count < need)
            {
                // 缺记录的按已磨完处理，不让老刀口永远卡在待打磨
                arr.Add(1f); arr.Add(0f); arr.Add(0f); arr.Add(FaceAny);
            }
            return arr.ToArray();
        }

        /// <summary>在 cutIndex 位置写入一刀的新打磨记录（未磨，进度 0）。</summary>
        public static void SetGrindEntry(ItemStack stack, int cutIndex, float totalSec, int face)
        {
            if (stack?.Attributes == null || cutIndex < 0) return;
            if (totalSec < 0.05f) totalSec = 0.05f;
            float[] g = EnsureCutGrind(stack, cutIndex);
            var arr = new List<float>(g);
            while (arr.Count < cutIndex * 4) { arr.Add(1f); arr.Add(0f); arr.Add(0f); arr.Add(FaceAny); }
            if (arr.Count == cutIndex * 4)
            {
                arr.Add(0f);
                arr.Add(0f);
                arr.Add(totalSec);
                arr.Add(face);
            }
            else
            {
                arr[cutIndex * 4] = 0f;
                arr[cutIndex * 4 + 1] = 0f;
                arr[cutIndex * 4 + 2] = totalSec;
                arr[cutIndex * 4 + 3] = face;
            }
            SaveCutGrind(stack, arr.ToArray());
        }

        /// <summary>这件工件上还有没有"划过线但没在砂轮上磨掉"的刀口。</summary>
        public static bool HasPendingTrim(ItemStack stack)
        {
            if (stack?.Attributes == null) return false;
            int n = LoadCuts(stack).Count;
            if (n <= 0) return false;
            float[] g = LoadCutGrind(stack);
            if (g == null) return !TrimVisible(stack);
            for (int i = 0; i < n; i++)
                if (4 * i + 3 < g.Length && g[4 * i] < 0.5f) return true;
            return false;
        }

        /// <summary>待打磨的刀数与剩余秒数（给提示文本用）。</summary>
        public static void PendingTrimSummary(ItemStack stack, out int pendingCuts, out float remainSec, out int totalCuts)
        {
            pendingCuts = 0; remainSec = 0f; totalCuts = 0;
            if (stack?.Attributes == null) return;
            List<CutRec> cuts = LoadCuts(stack);
            totalCuts = cuts.Count;
            if (totalCuts <= 0) return;
            float[] g = LoadCutGrind(stack);
            if (g == null)
            {
                if (!TrimVisible(stack)) { pendingCuts = totalCuts; remainSec = totalCuts * 1.5f; }
                return;
            }
            for (int i = 0; i < totalCuts && 4 * i + 3 < g.Length; i++)
            {
                if (g[4 * i] >= 0.5f) continue;
                pendingCuts++;
                remainSec += Math.Max(0f, g[4 * i + 2] - g[4 * i + 1]);
            }
        }

        /// <summary>
        /// 砂轮按住右键打磨：把 seconds 秒的打磨时间按顺序灌进待磨的刀口，
        /// 磨完一刀才轮到下一刀。返回是否刚好磨完了一刀 / 是否全部磨完。
        /// </summary>
        public static bool GrindTrimStep(ItemStack stack, float seconds, out bool anyCompleted, out bool allDone)
        {
            anyCompleted = false; allDone = false;
            if (stack?.Attributes == null || seconds <= 0f) { allDone = !HasPendingTrim(stack); return false; }
            int n = LoadCuts(stack).Count;
            if (n <= 0) { allDone = true; return false; }

            float[] g = EnsureCutGrind(stack, n);
            float rem = seconds;
            for (int i = 0; i < n && rem > 0f; i++)
            {
                if (g[4 * i] >= 0.5f) continue;
                float total = Math.Max(0.05f, g[4 * i + 2]);
                float prog = g[4 * i + 1] + rem;
                if (prog >= total)
                {
                    rem = prog - total;
                    g[4 * i] = 1f;
                    g[4 * i + 1] = total;
                    anyCompleted = true;
                }
                else
                {
                    g[4 * i + 1] = prog;
                    rem = 0f;
                }
            }
            SaveCutGrind(stack, g);

            allDone = true;
            for (int i = 0; i < n; i++)
                if (g[4 * i] < 0.5f) { allDone = false; break; }

            stack.Attributes.SetInt(TrimGrindDoneAttr, allDone ? 1 : 0);
            return anyCompleted;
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
                int mag = (int)Math.Round(Math.Abs(raw[i + 1]));
                bool useRef = mag >= 4;
                bool bounded = mag >= 3;
                bool extend = mag >= 2;
                float minX = raw[i + 2], maxX = raw[i + 3];
                i += 4;
                float refX = 0f, refZ = 0f;
                if (useRef)
                {
                    if (i + 2 > raw.Length) break;
                    refX = raw[i]; refZ = raw[i + 1];
                    i += 2;
                }
                if (n <= 0 || i + n * 2 > raw.Length) break;

                var pts = new float[n * 2];
                Array.Copy(raw, i, pts, 0, n * 2);
                i += n * 2;

                res.Add(new CutRec { Side = side, Extend = extend, Bounded = bounded, MinX = minX, MaxX = maxX,
                    Pts = pts, UseRef = useRef, RefX = refX, RefZ = refZ });
            }
            return res;
        }

        // ---------------- 刃口：玩家指定的开刃位置 ----------------
        //
        // 精修决定"外形边界在哪"，刃口决定"哪一段边界要磨成楔形"。
        // 存的是俯视 1/64 子格上的一条条折线（打磨后的曲线采样点，x/z 交替），
        // 建场时按"每列到刃线的距离"给收薄强度：线上是完整楔形，线外只留倒角。
        //
        // 一条折线一段刃，双面开刃就存两条；都不会动体素，只影响网格。

        public const string EdgeAttr = "ffEdge";
        public const string EdgeSideAttr = "ffEdgeSide";
        public const string EdgeSidesAttr = "ffEdgeSides";
        public const string EdgeTipAttr = "ffEdgeTip";
        /// <summary>刃侧口径版本：>=2 表示刃侧已换算到手持（orient=true）口径。没标记的老折线刃口按切割台口径补换算一次。</summary>
        public const string EdgeSideVerAttr = "ffEdgeSideVer";
        public const int EdgeSideVer = 2;

        /// <summary>修型（划线切掉的部分）是否已经在淬火前的砂轮上打磨生效。</summary>
        public const string TrimGrindDoneAttr = "ffTrimGrindDone";
        /// <summary>开刃（刃线斜面）是否已经在淬火后的砂轮上打磨生效。</summary>
        public const string EdgeGrindDoneAttr = "ffEdgeGrindDone";

        /// <summary>没写过标记的老存档按已经生效处理，只有新提交还没打磨的才是 0。</summary>
        public static bool TrimVisible(ItemStack stack)
            => stack?.Attributes == null || stack.Attributes.GetInt(TrimGrindDoneAttr, 1) > 0;

        public static bool EdgeVisible(ItemStack stack)
            => stack?.Attributes == null || stack.Attributes.GetInt(EdgeGrindDoneAttr, 1) > 0;

        /// <summary>
        /// 读回所有刃线，**不做坐标换算**（存的是原始体素坐标，和包裹盒无关）。
        /// 只用来数段数、量长度——长度在轴向重排下不变。
        /// </summary>
        public static List<float[]> LoadEdgesRaw(ItemStack stack)
        {
            var res = new List<float[]>();
            float[] raw = (stack?.Attributes?[EdgeAttr] as FloatArrayAttribute)?.value;
            if (raw == null) return res;

            int i = 0;
            while (i < raw.Length)
            {
                int n = (int)Math.Round(raw[i]);
                i++;
                if (n < 2 || i + n * 2 > raw.Length) break;

                var pts = new float[n * 2];
                Array.Copy(raw, i, pts, 0, n * 2);
                i += n * 2;
                res.Add(pts);
            }
            return res;
        }

        public static List<int> LoadEdgeSidesRaw(ItemStack stack)
        {
            var res = new List<int>();
            float[] raw = (stack?.Attributes?[EdgeSidesAttr] as FloatArrayAttribute)?.value;
            if (raw == null) return res;
            for (int i = 0; i < raw.Length; i++)
                res.Add(raw[i] >= 0f ? 1 : -1);
            return res;
        }

        /// <summary>老折线刃口（每段都是两点）在修复前是按切割台口径存的刃侧；多点的是老单线/涂抹刃口，本来就是手持口径。</summary>
        private static bool AllPairs(ItemStack stack)
        {
            float[] raw = (stack?.Attributes?[EdgeAttr] as FloatArrayAttribute)?.value;
            if (raw == null || raw.Length == 0) return false;
            int i = 0;
            while (i < raw.Length)
            {
                int n = (int)Math.Round(raw[i]);
                i++;
                if (n != 2 || i + 4 > raw.Length) return false;
                i += 4;
            }
            return true;
        }

        /// <summary>切割台（orient=false）打包和手持（orient=true）打包之间刃侧会不会翻面的系数，通常是 +1。</summary>
        public static int SideFrameFactor(ItemStack stack, byte[,,] voxels)
        {
            if (voxels == null || stack?.Attributes == null) return 1;
            int[] bb = WeaponGeometry.Bounds(voxels);
            if (bb[1] < 0) return 1;
            int flip = stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0);
            WeaponGeometry.Packed pc = WeaponGeometry.Pack(voxels, flip, 1f, false);
            if (!pc.Valid) return 1;
            int detCut = (pc.LengthZ == pc.GripAtMaxEnd) ? 1 : -1;

            bool lenZTrue = (bb[5] - bb[4]) >= (bb[1] - bb[0]);
            int wMinW = WeaponGeometry.EndWeight(voxels, lenZTrue, false, bb[0], bb[1], bb[4], bb[5]);
            int wMaxW = WeaponGeometry.EndWeight(voxels, lenZTrue, true, bb[0], bb[1], bb[4], bb[5]);
            bool gripTrue = wMaxW < wMinW;
            if (wMinW == wMaxW) gripTrue = false;
            if (flip != 0) gripTrue = !gripTrue;
            int detTrue = (lenZTrue == gripTrue) ? 1 : -1;
            return detCut * detTrue;
        }

        /// <summary>老存档里按切割台口径存的刃侧要乘的系数；已换算过（带标记）或不是折线刃口时返回 +1。</summary>
        public static int StackSideFrame(ItemStack stack, byte[,,] voxels)
        {
            if (stack?.Attributes == null) return 1;
            if (stack.Attributes.GetInt(EdgeSideVerAttr, 0) >= EdgeSideVer) return 1;
            if (!AllPairs(stack)) return 1;
            return SideFrameFactor(stack, voxels);
        }

        /// <summary>第 index 条刃线自己的开刃侧；老存档没有逐条记录就退回全局刃侧。</summary>
        public static int EdgeSideAt(ItemStack stack, int index)
        {
            List<int> sides = LoadEdgeSidesRaw(stack);
            int f = StackSideFrame(stack, WeaponMeshBuilder.VoxelsOf(stack));
            if (index >= 0 && index < sides.Count) return sides[index] * f;
            return LoadEdgeSide(stack);
        }

        public static void SaveEdgeSides(ItemStack stack, List<int> sides)
        {
            if (stack?.Attributes == null) return;
            if (sides == null || sides.Count == 0)
            {
                stack.Attributes.RemoveAttribute(EdgeSidesAttr);
                return;
            }
            var raw = new float[sides.Count];
            for (int i = 0; i < sides.Count; i++) raw[i] = sides[i] >= 0 ? 1f : -1f;
            stack.Attributes[EdgeSidesAttr] = new FloatArrayAttribute(raw);
        }

        /// <summary>读回所有刃线，换算到当前打包坐标（1/64 子格，x/z 交替），建场直接用。</summary>
        /// 存原始体素坐标的原因和折线一样：磨掉一端会让包围盒变，按打包坐标存会整体错位。
        /// </summary>
        public static List<float[]> LoadEdges(ItemStack stack, byte[,,] voxels, WeaponGeometry.Packed p)
        {
            var list = new List<float[]>();
            List<float[]> raw = LoadEdgesRaw(stack);
            if (raw.Count == 0 || voxels == null || !p.Valid) return list;

            int[] b = WeaponGeometry.Bounds(voxels);
            if (b[1] < 0) return list;
            int minX = b[0], maxX = b[1], minZ = b[4], maxZ = b[5];

            for (int s = 0; s < raw.Count; s++)
            {
                float[] src = raw[s];
                var dst = new float[src.Length];
                for (int i = 0; i + 1 < src.Length; i += 2)
                {
                    float ox = src[i], oz = src[i + 1];
                    if (p.LengthZ)
                    {
                        dst[i] = Sub * (p.GripAtMaxEnd ? maxZ - oz : oz - minZ);
                        dst[i + 1] = Sub * (ox - minX);
                    }
                    else
                    {
                        dst[i] = Sub * (p.GripAtMaxEnd ? maxX - ox : ox - minX);
                        dst[i + 1] = Sub * (oz - minZ);
                    }
                }
                list.Add(dst);
            }
            return list;
        }

        public static void SaveEdges(ItemStack stack, List<float[]> edges)
        {
            if (stack?.Attributes == null) return;
            if (edges == null || edges.Count == 0)
            {
                stack.Attributes.RemoveAttribute(EdgeAttr);
                return;
            }

            var list = new List<float>();
            for (int s = 0; s < edges.Count; s++)
            {
                float[] pts = edges[s];
                if (pts == null || pts.Length < 4) continue;
                list.Add(pts.Length / 2);
                list.AddRange(pts);
            }
            stack.Attributes[EdgeAttr] = new FloatArrayAttribute(list.ToArray());
        }

        /// <summary>打包子格坐标 → 原始体素坐标（和 LoadEdges 里的换算互逆）。</summary>
        private static void PackedToOrig(WeaponGeometry.Packed p, float sx, float sz,
            int minX, int maxX, int minZ, int maxZ, out float ox, out float oz)
        {
            float pxv = sx / Sub, pzv = sz / Sub;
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

        /// <summary>刃线总长（1/64 子格）。</summary>
        public static float EdgeLengthSub(List<float[]> edges)
        {
            float sum = 0f;
            if (edges == null) return sum;
            for (int s = 0; s < edges.Count; s++)
            {
                float[] pts = edges[s];
                if (pts == null) continue;
                for (int i = 0; i + 3 < pts.Length; i += 2)
                    sum += DistPoint(pts[i], pts[i + 1], pts[i + 2], pts[i + 3]);
            }
            return sum;
        }

        /// <summary>
        /// 提交一段刃线。不磨料、不动体素，只记录"这一段边界要开刃"。
        /// 线必须贴着已有轮廓（最近轮廓格在 edgeFeatherSub 之内），否则提示离得太远。
        /// </summary>
        public static Outcome ApplyEdge(ItemStack stack, int[] xs, int[] zs, int side)
        {
            var o = new Outcome();

            if (!WeaponMeshBuilder.IsBillet(stack)) return Fail(o, "err-refine-billet");
            // 外形开刃之后不能再改，但刃口本身允许在开刃后补画/改写（不动物料）
            if (ForgeDemo.GetStage(stack) > ForgeDemo.StageSharp) return Fail(o, "err-refine-stage");

            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            if (voxels == null) return Fail(o, "err-refine-novoxels");

            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), WeaponMeshBuilder.SizeFor(stack));
            if (!p.Valid) return Fail(o, "err-refine-novoxels");

            int w = p.Len * Sub, h = p.Wid * Sub;
            o.GridW = w;
            o.GridH = h;

            if (xs == null || zs == null || xs.Length < 2 || xs.Length != zs.Length)
                return Fail(o, "err-refine-line");
            if (side == 0) return Fail(o, "err-refine-line");

            // 刃线只取两个端点；方向吸附到最近的模型坐标轴。
            // 旋转过的分区是在模型坐标上套分区矩阵，所以模型坐标轴方向就是分区边方向。
            xs = (int[])xs.Clone();
            zs = (int[])zs.Clone();
            if (xs.Length > 2) { xs = new[] { xs[0], xs[xs.Length - 1] }; zs = new[] { zs[0], zs[zs.Length - 1] }; }
            int ddx = xs[1] - xs[0], ddz = zs[1] - zs[0];
            if (Math.Abs(ddx) >= Math.Abs(ddz)) zs[1] = zs[0];
            else xs[1] = xs[0];
            if (Math.Abs(xs[1] - xs[0]) < 2 && Math.Abs(zs[1] - zs[0]) < 2)
                return Fail(o, "err-refine-line");

            float[] curve = SampleCurve(xs, zs);
            if (curve == null || curve.Length < 4) return Fail(o, "err-refine-line");

            // 当前轮廓 = 体素 ∧ 掩码 ∧ 已有矢量刀口
            WeaponGeometry.Mask2D solid = WeaponGeometry.Mask2D.FromPacked(p);
            WeaponGeometry.Mask2D old = LoadMask(stack, voxels, p);
            if (old != null)
            {
                for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                    if (!old.Get(x, z)) solid.Set(x, z, false);
            }
            List<CutRec> cuts = LoadCuts(stack);

            bool[] occ = new bool[w * h];
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                if (!solid.Get(x, z)) continue;
                bool keep = true;
                for (int k = 0; k < cuts.Count; k++)
                {
                    if (CutSignedDist(cuts[k], x + 0.5f, z + 0.5f) <= 0f) { keep = false; break; }
                }
                occ[z * w + x] = keep;
            }

            // 刃线要贴着轮廓：最近的一圈轮廓格离开线不能超过影响宽度
            float feather = WeaponBalance.Cfg?.refine?.edgeFeatherSub ?? 12f;
            if (feather < 1f) feather = 1f;
            float near = float.MaxValue;
            bool hit = false;
            for (int z = 0; z < h && !hit; z++)
            for (int x = 0; x < w && !hit; x++)
            {
                int ci = z * w + x;
                if (!occ[ci]) continue;

                bool border =
                    (x == 0 || !occ[ci - 1]) || (x == w - 1 || !occ[ci + 1]) ||
                    (z == 0 || !occ[ci - w]) || (z == h - 1 || !occ[ci + w]);
                if (!border) continue;

                float d = DistToCurve(curve, x + 0.5f, z + 0.5f);
                if (d < near) near = d;
                if (near <= feather) hit = true;
            }
            if (!hit) return Fail(o, "err-edge-far");

            // 存成原始体素坐标，之后用刷子磨掉料、包围盒变了也不会错位
            int[] bnd = WeaponGeometry.Bounds(voxels);
            var orig = new float[curve.Length];
            for (int i = 0; i + 1 < curve.Length; i += 2)
            {
                PackedToOrig(p, curve[i], curve[i + 1], bnd[0], bnd[1], bnd[4], bnd[5],
                    out float ox, out float oz);
                orig[i] = ox;
                orig[i + 1] = oz;
            }

            // 多条刃线：追加到已有刃线后面，每条刃线分别记录自己的开刃侧（双刃两侧各一条）
            List<float[]> edgeList = LoadEdgesRaw(stack);
            int oldFrame = StackSideFrame(stack, voxels);
            List<int> edgeSides = ConvertSides(LoadEdgeSidesRaw(stack), oldFrame);
            int oldGlobal = RawEdgeSide(stack) * oldFrame;
            while (edgeSides.Count < edgeList.Count)
                edgeSides.Add(oldGlobal != 0 ? oldGlobal : 1);
            edgeList.Add(orig);
            edgeSides.Add(side > 0 ? 1 : -1);
            SaveEdges(stack, edgeList);
            SaveEdgeSides(stack, edgeSides);
            stack.Attributes.SetInt(EdgeSideAttr, side > 0 ? 1 : -1);
            stack.Attributes.SetInt(EdgeSideVerAttr, EdgeSideVer);
            stack.Attributes.SetInt(EdgeGrindDoneAttr, 0);

            // 方块外观下看不到楔形，第一次画刃线顺手切到平滑；玩家可用 /freeforge geom voxel 切回
            if (!string.Equals(WeaponMeshBuilder.ModeOf(stack), WeaponGeometry.ModeSmooth,
                    StringComparison.OrdinalIgnoreCase))
            {
                stack.Attributes.SetString(WeaponGeometry.RenderModeAttr, WeaponGeometry.ModeSmooth);
            }

            WeaponMeshBuilder.BumpGeometryRevision(stack);

            o.Ok = true;
            o.BeforeSub = solid.Count;
            o.AfterSub = solid.Count;
            o.RemovedSub = 0;
            return o;
        }

        /// <summary>
        /// 淬火后在切割台上用刻刀画的柳叶刀折线开刃。
        /// 整条多点折线作为一条刃线记录追加（不吸附、不改玩家画的线），渲染端 EdgeBevel 按相邻两点拆段：
        /// 同一条折线共用统一刃面宽度、拐角用斜接衔接（坡面在角平分面相交），不会出现阶梯；
        /// 每段都带同一个开刃侧，建场/渲染仍走 EdgeBevel（统一等宽直坡面 + 圆弧过渡），刃面与刃尖衔接逻辑一律不动。
        /// pts 是打包子格坐标（1/64，和切割台 BuildPose / PickOnTop 同一套 orient=false、size=1 打包）。
        /// </summary>
        public static Outcome ApplyEdgePoly(ItemStack stack, float[] pts, int side)
        {
            var o = new Outcome();
            if (!WeaponMeshBuilder.IsBillet(stack)) return Fail(o, "err-refine-billet");
            // 淬火后才画刃线（淬火前是修型线）；装柄/命名成武器之后不再改刃线
            int stage = ForgeDemo.GetStage(stack);
            if (stage < ForgeDemo.StageQuenched || stage >= ForgeDemo.StageDone)
                return Fail(o, "err-refine-stage");

            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            if (voxels == null) return Fail(o, "err-refine-novoxels");
            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), 1f, false);
            if (!p.Valid) return Fail(o, "err-refine-novoxels");

            int w = p.Len * Sub, h = p.Wid * Sub;
            o.GridW = w;
            o.GridH = h;
            if (side == 0) return Fail(o, "err-refine-line");

            // 去连续重复点
            var clean = new List<float>();
            if (pts != null)
            {
                for (int i = 0; i + 1 < pts.Length; i += 2)
                {
                    float x = pts[i], z = pts[i + 1];
                    if (clean.Count >= 2 && Math.Abs(clean[clean.Count - 2] - x) < 0.01f
                        && Math.Abs(clean[clean.Count - 1] - z) < 0.01f) continue;
                    clean.Add(x);
                    clean.Add(z);
                }
            }
            int segs = clean.Count / 2 - 1;
            if (segs < 1) return Fail(o, "err-refine-line");

            float[] curve = clean.ToArray();

            // 当前轮廓 = 体素 ∧ 掩码 ∧ 已有刀口（修型切掉的不算轮廓）
            WeaponGeometry.Mask2D solid = WeaponGeometry.Mask2D.FromPacked(p);
            WeaponGeometry.Mask2D old = LoadMask(stack, voxels, p);
            if (old != null)
            {
                for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                    if (!old.Get(x, z)) solid.Set(x, z, false);
            }
            List<CutRec> cuts = LoadCuts(stack);

            var occ = new bool[w * h];
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                if (!solid.Get(x, z)) continue;
                bool keep = true;
                for (int k = 0; k < cuts.Count; k++)
                {
                    if (CutSignedDist(cuts[k], x + 0.5f, z + 0.5f) <= 0f) { keep = false; break; }
                }
                occ[z * w + x] = keep;
            }

            // 刃线要贴着轮廓（feather 之内），不能画在料中间
            float feather = WeaponBalance.Cfg?.refine?.edgeFeatherSub ?? 12f;
            if (feather < 1f) feather = 1f;
            float near = float.MaxValue;
            bool hit = false;
            for (int z = 0; z < h && !hit; z++)
            for (int x = 0; x < w && !hit; x++)
            {
                int ci = z * w + x;
                if (!occ[ci]) continue;
                bool border =
                    (x == 0 || !occ[ci - 1]) || (x == w - 1 || !occ[ci + 1]) ||
                    (z == 0 || !occ[ci - w]) || (z == h - 1 || !occ[ci + w]);
                if (!border) continue;
                float d = DistToCurve(curve, x + 0.5f, z + 0.5f);
                if (d < near) near = d;
                if (near <= feather) hit = true;
            }
            if (!hit) return Fail(o, "err-edge-far");

            // 整条折线转原始体素坐标存成一条多点记录（不吸附）：渲染端按相邻两点拆段，同一条折线统一宽度、拐角斜接
            int[] bnd = WeaponGeometry.Bounds(voxels);

            // 切割台（orient=false）和手持（orient=true）的打包可能镜像/轴互换，开刃侧 side 会跟着翻面。
            // 这里把 side 统一换算到"手持 orient=true 坐标"的侧，和旧 ApplyEdge 存的口径一致，
            // 否则手持坡面会开在反面。切割台这边不显示坡面（只画待磨线），不受影响。
            int sideOri = side * SideFrameFactor(stack, voxels);

            // 老折线刃口可能是修复前按切割台口径存的，追加前先把旧的也换算到手持口径
            int oldFrame = StackSideFrame(stack, voxels);
            List<float[]> edgeList = LoadEdgesRaw(stack);
            List<int> edgeSides = ConvertSides(LoadEdgeSidesRaw(stack), oldFrame);
            int oldGlobal = RawEdgeSide(stack) * oldFrame;
            while (edgeSides.Count < edgeList.Count) edgeSides.Add(oldGlobal != 0 ? oldGlobal : 1);

            // 去掉挨得太近的点（1.5 子格以内算同一个折点，末点强制保留），避免生成近乎零长度的段
            var keepPts = new List<float>();
            for (int i = 0; i + 1 < clean.Count; i += 2)
            {
                float x = clean[i], z = clean[i + 1];
                if (keepPts.Count >= 2)
                {
                    float ddx = x - keepPts[keepPts.Count - 2], ddz = z - keepPts[keepPts.Count - 1];
                    if (ddx * ddx + ddz * ddz < 2.25f)
                    {
                        if (i + 3 < clean.Count) continue;
                        keepPts[keepPts.Count - 2] = x;
                        keepPts[keepPts.Count - 1] = z;
                        continue;
                    }
                }
                keepPts.Add(x);
                keepPts.Add(z);
            }
            int pn = keepPts.Count / 2;
            if (pn < 2) return Fail(o, "err-refine-line");
            var orig = new float[pn * 2];
            for (int i = 0; i < pn; i++)
            {
                PackedToOrig(p, keepPts[i * 2], keepPts[i * 2 + 1], bnd[0], bnd[1], bnd[4], bnd[5],
                    out orig[i * 2], out orig[i * 2 + 1]);
            }
            edgeList.Add(orig);
            edgeSides.Add(sideOri > 0 ? 1 : -1);

            SaveEdges(stack, edgeList);
            SaveEdgeSides(stack, edgeSides);
            stack.Attributes.SetInt(EdgeSideAttr, sideOri > 0 ? 1 : -1);
            stack.Attributes.SetInt(EdgeSideVerAttr, EdgeSideVer);
            stack.Attributes.SetInt(EdgeGrindDoneAttr, 0);

            if (!string.Equals(WeaponMeshBuilder.ModeOf(stack), WeaponGeometry.ModeSmooth,
                    StringComparison.OrdinalIgnoreCase))
            {
                stack.Attributes.SetString(WeaponGeometry.RenderModeAttr, WeaponGeometry.ModeSmooth);
            }

            WeaponMeshBuilder.BumpGeometryRevision(stack);
            o.Ok = true;
            o.BeforeSub = solid.Count;
            o.AfterSub = solid.Count;
            o.RemovedSub = 0;
            return o;
        }

        /// <summary>
        /// 涂抹开刃：Xs/Zs 每一对是一格（1/4 体素），涂到哪就哪一段收成楔形。
        /// 涂在料中间会自动吸到最近的那圈轮廓上（刃口总归在边上），然后按行串成折线存起来，
        /// 建场 / 渲染仍然走同一套刃线，所以画完立刻就能看到楔形。
        /// </summary>
        public static Outcome ApplyEdgeBrush(ItemStack stack, int[] xs, int[] zs)
        {
            var o = new Outcome();

            if (!WeaponMeshBuilder.IsBillet(stack)) return Fail(o, "err-refine-billet");
            if (ForgeDemo.GetStage(stack) > ForgeDemo.StageSharp) return Fail(o, "err-refine-stage");

            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            if (voxels == null) return Fail(o, "err-refine-novoxels");

            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), WeaponMeshBuilder.SizeFor(stack));
            if (!p.Valid) return Fail(o, "err-refine-novoxels");

            int w = p.Len * Sub, h = p.Wid * Sub;
            o.GridW = w;
            o.GridH = h;

            if (xs == null || zs == null || xs.Length == 0 || xs.Length != zs.Length)
                return Fail(o, "err-refine-empty-paint");

            // 当前轮廓 = 体素 ∧ 掩码 ∧ 已切掉的部分
            WeaponGeometry.Mask2D solid = WeaponGeometry.Mask2D.FromPacked(p);
            WeaponGeometry.Mask2D old = LoadMask(stack, voxels, p);
            if (old != null)
            {
                for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                    if (!old.Get(x, z)) solid.Set(x, z, false);
            }
            List<CutRec> cuts = LoadCuts(stack);

            var occ = new bool[w * h];
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                if (!solid.Get(x, z)) continue;
                bool keep = true;
                for (int k = 0; k < cuts.Count; k++)
                {
                    if (CutSignedDist(cuts[k], x + 0.5f, z + 0.5f) <= 0f) { keep = false; break; }
                }
                occ[z * w + x] = keep;
            }

            // 轮廓上的一圈格（四面里有空的就是边）
            var rim = new bool[w * h];
            int rimCount = 0;
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                int ci = z * w + x;
                if (!occ[ci]) continue;
                bool border =
                    (x == 0 || !occ[ci - 1]) || (x == w - 1 || !occ[ci + 1]) ||
                    (z == 0 || !occ[ci - w]) || (z == h - 1 || !occ[ci + w]);
                if (!border) continue;
                rim[ci] = true;
                rimCount++;
            }
            if (rimCount == 0) return Fail(o, "err-refine-empty-paint");

            var paint = new bool[w * h];
            int n = 0;
            const int snap = 6;   // 最多吸 1.5 个体素，太远就当涂空了
            for (int i = 0; i < xs.Length; i++)
            {
                int x = xs[i], z = zs[i];
                if (x < 0 || z < 0 || x >= w || z >= h) continue;
                if (!occ[z * w + x]) continue;

                if (rim[z * w + x])
                {
                    if (!paint[z * w + x]) { paint[z * w + x] = true; n++; }
                    continue;
                }

                int bestD = int.MaxValue, bx = -1, bz = -1;
                for (int dz = -snap; dz <= snap; dz++)
                for (int dx = -snap; dx <= snap; dx++)
                {
                    int cx = x + dx, cz = z + dz;
                    if (cx < 0 || cz < 0 || cx >= w || cz >= h) continue;
                    if (!rim[cz * w + cx]) continue;
                    int d2 = dx * dx + dz * dz;
                    if (d2 < bestD) { bestD = d2; bx = cx; bz = cz; }
                }
                if (bx < 0) continue;
                if (!paint[bz * w + bx]) { paint[bz * w + bx] = true; n++; }
            }
            if (n == 0) return Fail(o, "err-refine-empty-paint");

            // 按行把连着的格子串成折线（一格太密，串起来数据小、长度也对）
            int[] bnd = WeaponGeometry.Bounds(voxels);
            List<float[]> edges = LoadEdgesRaw(stack);
            int oldFrame = StackSideFrame(stack, voxels);
            List<int> brushSides = ConvertSides(LoadEdgeSidesRaw(stack), oldFrame);
            int brushGlobal = RawEdgeSide(stack) * oldFrame;
            while (brushSides.Count < edges.Count)
                brushSides.Add(brushGlobal != 0 ? brushGlobal : 1);
            for (int z = 0; z < h; z++)
            {
                int x = 0;
                while (x < w)
                {
                    if (!paint[z * w + x]) { x++; continue; }
                    int x0 = x;
                    while (x < w && paint[z * w + x]) x++;
                    int x1 = x - 1;

                    float ax = x0 + 0.5f, bx2 = x1 + 0.5f;
                    if (x0 == x1) { ax = x0 + 0.25f; bx2 = x0 + 0.75f; }   // 单格给一小段，别存成退化点
                    float az = z + 0.5f;

                    var orig = new float[4];
                    PackedToOrig(p, ax, az, bnd[0], bnd[1], bnd[4], bnd[5], out orig[0], out orig[1]);
                    PackedToOrig(p, bx2, az, bnd[0], bnd[1], bnd[4], bnd[5], out orig[2], out orig[3]);
                    edges.Add(orig);
                    brushSides.Add(brushGlobal != 0 ? brushGlobal : 1);
                }
            }

            SaveEdges(stack, edges);
            SaveEdgeSides(stack, brushSides);
            stack.Attributes.SetInt(EdgeSideVerAttr, EdgeSideVer);
            stack.Attributes.SetInt(EdgeGrindDoneAttr, 0);
            o.RemovedSub = 0;
            o.BeforeSub = solid.Count;
            o.AfterSub = solid.Count;

            if (!string.Equals(WeaponMeshBuilder.ModeOf(stack), WeaponGeometry.ModeSmooth,
                    StringComparison.OrdinalIgnoreCase))
            {
                stack.Attributes.SetString(WeaponGeometry.RenderModeAttr, WeaponGeometry.ModeSmooth);
            }

            WeaponMeshBuilder.BumpGeometryRevision(stack);
            o.Ok = true;
            return o;
        }

        /// <summary>清掉所有刃线：外形回到"整圈自动收薄"的旧外观。</summary>
        public static void ClearEdges(ItemStack stack)
        {
            if (stack?.Attributes == null) return;
            stack.Attributes.RemoveAttribute(EdgeAttr);
            stack.Attributes.RemoveAttribute(EdgeSideAttr);
            stack.Attributes.RemoveAttribute(EdgeSidesAttr);
            stack.Attributes.RemoveAttribute(EdgeSideVerAttr);
            stack.Attributes.RemoveAttribute(EdgeTipAttr);
            stack.Attributes.RemoveAttribute(EdgeGrindDoneAttr);
            WeaponMeshBuilder.BumpGeometryRevision(stack);
        }

        /// <summary>
        /// 擦线器用：清掉这件工件上画好但还没磨掉的修型折线（待磨刀口）。
        /// 已经磨完的刀口保持不动（那是当前外形的一部分）；掩码按剩下的刀口重算，
        /// 保证以后划线用的还是同一份轮廓。返回清掉了几条。
        /// </summary>
        public static int ClearPendingCuts(ItemStack stack)
        {
            if (stack?.Attributes == null) return 0;
            List<CutRec> cuts = LoadCuts(stack);
            if (cuts.Count == 0) return 0;
            float[] grind = LoadCutGrind(stack);
            bool legacyVisible = TrimVisible(stack);

            var kept = new List<CutRec>();
            var keptGrind = new List<float[]>();
            int dropped = 0;
            for (int i = 0; i < cuts.Count; i++)
            {
                CutRec c = cuts[i];
                float[] g4 = null;
                if (grind != null && 4 * i + 3 < grind.Length)
                    g4 = new[] { grind[4 * i], grind[4 * i + 1], grind[4 * i + 2], grind[4 * i + 3] };
                bool done = g4 != null ? g4[0] >= 0.5f : legacyVisible;
                if (done) { kept.Add(c); keptGrind.Add(g4); }
                else dropped++;
            }
            if (dropped == 0) return 0;

            if (kept.Count == 0)
            {
                stack.Attributes.RemoveAttribute(CutHistAttr);
                stack.Attributes.RemoveAttribute(CutGrindAttr);
                stack.Attributes.RemoveAttribute(CutPtsAttr);
                stack.Attributes.RemoveAttribute(TrimGrindDoneAttr);
                stack.Attributes.RemoveAttribute(BaseSubAttr);
                ClearMask(stack);
                WeaponMeshBuilder.BumpGeometryRevision(stack);
                return dropped;
            }

            // 重写刀口历史，保留每条原来的格式标记（±4 带点击点 / ±3 限端点 / ±2 切到料边 / ±1 老算法）
            var hist = new List<float>();
            var g = new List<float>();
            for (int k = 0; k < kept.Count; k++)
            {
                CutRec c = kept[k];
                if (c?.Pts == null || c.Pts.Length < 4) continue;
                int n = c.Pts.Length / 2;
                int mag = c.UseRef ? 4 : (c.Bounded ? 3 : (c.Extend ? 2 : 1));
                hist.Add(n);
                hist.Add((c.Side >= 0 ? 1 : -1) * mag);
                hist.Add(c.MinX);
                hist.Add(c.MaxX);
                if (c.UseRef) { hist.Add(c.RefX); hist.Add(c.RefZ); }
                hist.AddRange(c.Pts);

                float[] g4 = keptGrind[k];
                float face = g4 != null && Math.Abs(g4[3]) >= 0.5f ? g4[3] : FaceAny;
                float total = g4 != null && g4[2] > 0.05f ? g4[2] : 0.05f;
                float prog = g4 != null && g4[1] > 0f ? g4[1] : total;
                g.Add(1f); g.Add(prog); g.Add(total); g.Add(face);
            }
            if (hist.Count == 0)
            {
                stack.Attributes.RemoveAttribute(CutHistAttr);
                stack.Attributes.RemoveAttribute(CutGrindAttr);
            }
            else
            {
                stack.Attributes[CutHistAttr] = new FloatArrayAttribute(hist.ToArray());
                stack.Attributes[CutGrindAttr] = new FloatArrayAttribute(g.ToArray());
                CutRec lastCut = kept[kept.Count - 1];
                stack.Attributes[CutPtsAttr] = new FloatArrayAttribute((float[])lastCut.Pts.Clone());
            }
            stack.Attributes.SetInt(TrimGrindDoneAttr, 1);

            // 掩码按剩下的（已磨完的）刀口重算
            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            if (voxels != null)
            {
                WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                    stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), 1f, false);
                if (p.Valid)
                {
                    int w = p.Len * Sub, h = p.Wid * Sub;
                    WeaponGeometry.Mask2D baseMask = LoadCutBaseMask(stack, voxels, p);
                    WeaponGeometry.Mask2D packedMask = WeaponGeometry.Mask2D.FromPacked(p);
                    var occ = new bool[w * h];
                    for (int z = 0; z < h; z++)
                    for (int x = 0; x < w; x++)
                        occ[z * w + x] = baseMask != null ? baseMask.Get(x, z) : packedMask.Get(x, z);
                    for (int k = 0; k < kept.Count; k++)
                    {
                        CutRec c = kept[k];
                        if (c?.Pts == null || c.Pts.Length < 4) continue;
                        for (int z = 0; z < h; z++)
                        for (int x = 0; x < w; x++)
                        {
                            int ci = z * w + x;
                            if (occ[ci] && CutSignedDist(c, x + 0.5f, z + 0.5f) <= 0f) occ[ci] = false;
                        }
                    }
                    CullIslands(occ, w, h);
                    var keepMask = new WeaponGeometry.Mask2D { W = w, H = h, Bits = new long[(w * h + 63) >> 6] };
                    for (int z = 0; z < h; z++)
                    for (int x = 0; x < w; x++)
                        if (occ[z * w + x]) keepMask.Set(x, z, true);
                    if (baseMask != null) SaveMaskNamed(stack, voxels, p, baseMask, CutBaseAttr);
                    SaveMask(stack, voxels, p, keepMask);
                }
            }

            WeaponMeshBuilder.BumpGeometryRevision(stack);
            return dropped;
        }

        /// <summary>只清掉刀尖过渡线，主体刃线保留。</summary>
        public static void ClearEdgeTip(ItemStack stack)
        {
            if (stack?.Attributes == null) return;
            stack.Attributes.RemoveAttribute(EdgeTipAttr);
            stack.Attributes.SetInt(EdgeGrindDoneAttr, 0);
            WeaponMeshBuilder.BumpGeometryRevision(stack);
        }

        /// <summary>读回刀尖过渡线两端点（换算到当前打包 1/64 子格坐标），没有则返回 null。</summary>
        public static float[] LoadEdgeTip(ItemStack stack, byte[,,] voxels, WeaponGeometry.Packed p)
        {
            float[] raw = (stack?.Attributes?[EdgeTipAttr] as FloatArrayAttribute)?.value;
            if (raw == null || raw.Length < 4 || voxels == null || !p.Valid) return null;
            int[] b = WeaponGeometry.Bounds(voxels);
            if (b[1] < 0) return null;
            int minX = b[0], maxX = b[1], minZ = b[4], maxZ = b[5];
            var dst = new float[4];
            for (int i = 0; i + 1 < 4; i += 2)
            {
                float ox = raw[i], oz = raw[i + 1];
                if (p.LengthZ)
                {
                    dst[i] = Sub * (p.GripAtMaxEnd ? maxZ - oz : oz - minZ);
                    dst[i + 1] = Sub * (ox - minX);
                }
                else
                {
                    dst[i] = Sub * (p.GripAtMaxEnd ? maxX - ox : ox - minX);
                    dst[i + 1] = Sub * (oz - minZ);
                }
            }
            return dst;
        }

        /// <summary>
        /// 记录刀尖过渡线：保留主体刃线和主体斜面，只保存玩家画的两点红线；
        /// 红线到刀尖外轮廓之间的过渡坡面由 EdgeBevel 按实际轮廓生成。
        /// </summary>
        public static Outcome ApplyEdgeTip(ItemStack stack, int x0, int z0, int x1, int z1)
        {
            var o = new Outcome();
            if (!WeaponMeshBuilder.IsBillet(stack)) return Fail(o, "err-refine-billet");
            if (ForgeDemo.GetStage(stack) > ForgeDemo.StageSharp) return Fail(o, "err-refine-stage");

            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            if (voxels == null) return Fail(o, "err-refine-novoxels");
            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), WeaponMeshBuilder.SizeFor(stack));
            if (!p.Valid) return Fail(o, "err-refine-novoxels");

            if (LoadEdgesRaw(stack).Count == 0 || LoadEdgeSide(stack) == 0)
                return Fail(o, "err-edge-tip-need-edge");

            int w = p.Len * Sub, h = p.Wid * Sub;
            if (x0 < 0 || z0 < 0 || x0 >= w || z0 >= h || x1 < 0 || z1 < 0 || x1 >= w || z1 >= h)
                return Fail(o, "err-edge-far");
            float ddx = x1 - x0, ddz = z1 - z0;
            if (ddx * ddx + ddz * ddz < 4f) return Fail(o, "err-refine-line");

            int[] bnd = WeaponGeometry.Bounds(voxels);
            PackedToOrig(p, x0, z0, bnd[0], bnd[1], bnd[4], bnd[5], out float ox0, out float oz0);
            PackedToOrig(p, x1, z1, bnd[0], bnd[1], bnd[4], bnd[5], out float ox1, out float oz1);
            stack.Attributes[EdgeTipAttr] = new FloatArrayAttribute(new[] { ox0, oz0, ox1, oz1 });
            stack.Attributes.SetInt(EdgeGrindDoneAttr, 0);

            if (!string.Equals(WeaponMeshBuilder.ModeOf(stack), WeaponGeometry.ModeSmooth,
                    StringComparison.OrdinalIgnoreCase))
            {
                stack.Attributes.SetString(WeaponGeometry.RenderModeAttr, WeaponGeometry.ModeSmooth);
            }

            WeaponMeshBuilder.BumpGeometryRevision(stack);
            o.Ok = true;
            return o;
        }

        /// <summary>刃线选中的开刃侧：+1/-1，和 PolySide 同号。</summary>
        public static int LoadEdgeSide(ItemStack stack)
        {
            if (stack?.Attributes == null) return 0;
            int s = stack.Attributes.GetInt(EdgeSideAttr, 0);
            s = s > 0 ? 1 : (s < 0 ? -1 : 0);
            if (s == 0) return 0;
            return s * StackSideFrame(stack, WeaponMeshBuilder.VoxelsOf(stack));
        }

        /// <summary>读原始存着的全局刃侧（不换算），写刃线时用来和旧的逐条 side 对齐口径。</summary>
        private static int RawEdgeSide(ItemStack stack)
        {
            if (stack?.Attributes == null) return 0;
            int s = stack.Attributes.GetInt(EdgeSideAttr, 0);
            return s > 0 ? 1 : (s < 0 ? -1 : 0);
        }

        private static List<int> ConvertSides(List<int> sides, int factor)
        {
            if (sides == null || factor > 0) return sides;
            for (int i = 0; i < sides.Count; i++) sides[i] = -sides[i];
            return sides;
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
        /// 离刀口线不到一格的点，拉到刀口线上。
        /// 方块外观是 1/4 体素一格拼的，切边天然是一级级台阶：
        /// 只拉"磨掉那侧"的顶点不够——保留那侧凸出来的半格照样留在外面，还是一条楼梯。
        /// 所以线两侧一格以内一起贴，切边才是笔直一条。
        /// </summary>
        private const float SnapMaxDist = 0.9f;

        /// <summary>
        /// 用刀口把一个凸多边形（足印，x/z 平面）裁一遍，磨掉的那侧直接切掉。
        /// 贴顶点只能把角拉近线，永远留半格毛刺；真要一条直边就得按线切多边形。
        /// 返回裁剪后的顶点数（&lt; 3 = 整块都在磨掉那侧）。
        /// </summary>
        /// <summary>这个料上位置是否已经被刀口裁掉（落在某一刀的裁掉侧、且在这一刀的作用范围内）。</summary>
        public static bool HiddenByCut(List<CutRec> cuts, float wx, float wz)
        {
            if (cuts == null) return false;

            for (int c = 0; c < cuts.Count; c++)
            {
                CutRec cut = cuts[c];
                if (cut?.Pts == null || cut.Pts.Length < 4) continue;

                float d = CutSignedDist(cut, wx, wz);
                if (d > 1e8f) continue;    // 超出这一刀的范围，不管
                if (d < 0f) return true;   // 裁掉那侧
            }

            return false;
        }

        public static int ClipPoly(List<CutRec> cuts, float[] xs, float[] zs, int n, float[] ys = null)
        {
            if (cuts == null || cuts.Count == 0 || n < 3) return n;

            float[] tx = new float[16], tz = new float[16];
            float[] ty = ys != null ? new float[16] : null;
            float[] d = new float[16];
            // 输出不得超过调用方给的数组长度（一面被一条线切过最多 5 个角）
            int cap = Math.Min(15, xs.Length);

            for (int c = 0; c < cuts.Count; c++)
            {
                CutRec cut = cuts[c];
                if (cut?.Pts == null || cut.Pts.Length < 4) continue;

                bool anyIn = false, anyOut = false;
                for (int i = 0; i < n; i++)
                {
                    float di = CutSignedDist(cut, xs[i], zs[i]);
                    // 落在这一刀端点以外的点不受它约束：当"很靠里"，别拿无穷大去插值
                    if (di > 1e8f) di = 50f;
                    d[i] = di;
                    if (di > 0f) anyIn = true; else anyOut = true;
                }
                if (!anyOut) continue;
                if (!anyIn) return 0;

                int m = 0;
                for (int i = 0; i < n && m + 1 < cap; i++)
                {
                    int j = (i + 1) % n;
                    bool iIn = d[i] > 0f, jIn = d[j] > 0f;

                    if (iIn)
                    {
                        tx[m] = xs[i]; tz[m] = zs[i];
                        if (ty != null) ty[m] = ys[i];
                        m++;
                    }
                    if (iIn != jIn)
                    {
                        float t = d[i] / (d[i] - d[j]);
                        tx[m] = xs[i] + (xs[j] - xs[i]) * t;
                        tz[m] = zs[i] + (zs[j] - zs[i]) * t;
                        if (ty != null) ty[m] = ys[i] + (ys[j] - ys[i]) * t;
                        m++;
                    }
                }
                if (m < 3) return 0;

                Array.Copy(tx, xs, m);
                Array.Copy(tz, zs, m);
                if (ty != null) Array.Copy(ty, ys, m);
                n = m;
            }
            return n;
        }

        public static void SnapToCut(List<CutRec> cuts, ref float wx, ref float wz)
        {
            if (cuts == null || cuts.Count == 0) return;

            // 用"到线段本身的距离"来找该贴哪条线，不按有符号距离：
            // 有符号距离在端点以外直接返回无穷大，刀口两端那一截就永远贴不上，
            // 第一条线切完是直的、第二条一接上去就在接缝处留一圈台阶，就是这里。
            float bx = wx, bz = wz, bestLen = SnapMaxDist * SnapMaxDist;

            for (int c2 = 0; c2 < cuts.Count; c2++)
            {
                float[] pts = cuts[c2]?.Pts;
                if (pts == null || pts.Length < 4) continue;

                for (int i = 0; i + 3 < pts.Length; i += 2)
                {
                    float ax = pts[i], az = pts[i + 1], cx = pts[i + 2], cz = pts[i + 3];
                    float vx = cx - ax, vz = cz - az;
                    float len2 = vx * vx + vz * vz;
                    float t = len2 <= 1e-6f ? 0f : ((wx - ax) * vx + (wz - az) * vz) / len2;
                    if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
                    float qx = ax + vx * t, qz = az + vz * t;
                    float ddx = wx - qx, ddz = wz - qz;
                    float len = ddx * ddx + ddz * ddz;
                    if (len <= bestLen) { bestLen = len; bx = qx; bz = qz; }
                }
            }

            wx = bx;
            wz = bz;
        }

        /// <summary>
        /// 某个点在"这一刀保留侧"上的有符号距离：保留侧为正，磨掉的一侧为负。
        ///
        /// 侧别按最近那一段刀口的叉积定，**不再按 z 高低比**：
        /// 以前是"每一列算一个轮廓高度 z(x)，再比上下"，横着切的一刀（x 跨度只有几格）
        /// 就只有那几列被切到，其余列的 z(x) 早已顺着切线跑到料外，于是"线画在料下面，
        /// 上方那块却只磨掉一小条"。叉积判定跟线的方向、斜率无关，横切/竖切/斜切都对：
        /// 叉积 > 0 = 点在刀口方向的左侧（z 更大那侧），Side>0 保留的正是左侧。
        /// 端点以外按端点所在那一段的延长线判，等于把线无限延长切到料边。
        /// </summary>
        public static float CutSignedDist(CutRec c, float wx, float wz)
        {
            if (c?.Pts == null || c.Pts.Length < 4) return float.MaxValue;

            // 老刀口（Extend=false，0.7.02 及以前存下来的）继续走原来按列比 z 的算法：
            // 那些刀的掩码早就定形了，这里只负责把边缘修直，换算法会把老武器啃掉一块。
            if (!c.Extend) return ColumnSignedDist(c, wx, wz);

            // 新修型刀（折线当墙，按点击点所在块保留）：不依赖折线的走向、拐弯和延长线
            if (c.UseRef) return RefSideSignedDist(c.Pts, c.RefX, c.RefZ, wx, wz);

            return HalfPlaneSignedDist(c.Pts, c.Side, wx, wz, c.Bounded);
        }

        /// <summary>
        /// 折线当一堵墙：点 Q 与参考点（玩家点击的保留位置）的连线穿过折线奇数次 → 不在同一块（磨掉侧，负），
        /// 偶数次 → 同一块（保留侧，正）。折线怎么拐弯、折回、甚至圈出一块，都只看"点的是哪一块"，
        /// 不依赖折线的走向或首尾延长线（折线一折回，延长线会穿过自己圈出的区域把判定搅乱）。
        /// </summary>
        private static bool CrossedFromRef(float[] p, float rx, float rz, float qx, float qz)
        {
            int m = p.Length / 2;
            float dx = qx - rx, dz = qz - rz;
            float len2 = dx * dx + dz * dz;
            if (len2 < 1e-12f) return false;

            float nx = -dz, nz = dx;                     // 参考连线 (Ref→Q) 的垂直方向
            int cnt = 0;
            float prev = (p[0] - rx) * nx + (p[1] - rz) * nz;
            float prevU = (p[0] - rx) * dx + (p[1] - rz) * dz;
            for (int i = 1; i < m; i++)
            {
                float ax = p[i * 2], az = p[i * 2 + 1];
                float cur = (ax - rx) * nx + (az - rz) * nz;
                float curU = (ax - rx) * dx + (az - rz) * dz;
                if ((prev > 0f) != (cur > 0f))
                {
                    float t = prev / (prev - cur);
                    float cu = prevU + t * (curU - prevU);   // 交点沿 Ref→Q 方向的位置（Q 处 = len2）
                    if (cu > 0f && cu < len2) cnt++;
                }
                prev = cur; prevU = curU;
            }
            return (cnt & 1) == 1;
        }

        private static float RefSideSignedDist(float[] p, float rx, float rz, float wx, float wz)
        {
            float best = NearestOnPoly(p, wx, wz, out _, out _);
            float dist = (float)Math.Sqrt(best);
            if (dist < 1e-4f) return 0f;
            return CrossedFromRef(p, rx, rz, wx, wz) ? -dist : dist;
        }

        /// <summary>
        /// 半平面有符号距离：点在保留侧为正、磨掉侧为负。
        /// 侧别按**整条折线**的绕数定（带拐角/折回的多段线也只有一个一致的两侧划分，
        /// 和 PolySide 点击选保留侧用同一套判定）；以前按"最近那一段的叉积"定，
        /// 折线一拐弯，拐角两侧的段方向相反，同一片料会被判到两边去，切出斜缺口。
        /// bounded = true 时只切折线首尾之间：越过两端点（沿首尾段切线方向）就一律当"保留"。
        /// </summary>
        private static float HalfPlaneSignedDist(float[] p, int side, float wx, float wz, bool bounded = false)
        {
            int m = p.Length / 2;
            if (m < 2) return float.MaxValue;

            float best = NearestOnPoly(p, wx, wz, out int bi, out float bt);
            float dist = (float)Math.Sqrt(best);
            if (bounded && BeyondPolyEnds(p, bi, bt, wx, wz)) return dist;

            bool onLeft = OnPolyLeft(p, wx, wz);
            bool kept = side > 0 ? onLeft : !onLeft;
            return kept ? dist : -dist;
        }

        /// <summary>到折线（各段线段）的最近距离平方；输出最近段序号与段内参数 t∈[0,1]。</summary>
        private static float NearestOnPoly(float[] p, float wx, float wz, out int bi, out float bt)
        {
            int m = p.Length / 2;
            float best = float.MaxValue;
            bi = 0; bt = 0f;
            for (int i = 0; i + 1 < m; i++)
            {
                float ax = p[i * 2], az = p[i * 2 + 1];
                float bx = p[i * 2 + 2], bz = p[i * 2 + 3];
                float vx = bx - ax, vz = bz - az;
                float len2 = vx * vx + vz * vz;
                float t = len2 <= 1e-6f ? 0f : ((wx - ax) * vx + (wz - az) * vz) / len2;
                if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
                float qx = ax + vx * t, qz = az + vz * t;
                float ddx = wx - qx, ddz = wz - qz;
                float d2 = ddx * ddx + ddz * ddz;
                if (d2 < best) { best = d2; bi = i; bt = t; }
            }
            return best;
        }

        /// <summary>
        /// 点是否越过折线的首/尾端点（最近点落在端点，且沿首段/尾段切线方向在折线之外）。
        /// 多段折线不能用"首尾连线投影"当范围：折线一折，投影框覆盖不到线旁边该切的料。
        /// </summary>
        private static bool BeyondPolyEnds(float[] p, int bi, float bt, float wx, float wz)
        {
            int m = p.Length / 2;
            if (bi == 0 && bt <= 0f)
            {
                float ux = p[2] - p[0], uz = p[3] - p[1];
                return ux * (wx - p[0]) + uz * (wz - p[1]) < 0f;
            }
            if (bi == m - 2 && bt >= 1f)
            {
                int e = (m - 1) * 2;
                float ux = p[e] - p[e - 2], uz = p[e + 1] - p[e - 1];
                return ux * (wx - p[e]) + uz * (wz - p[e + 1]) > 0f;
            }
            return false;
        }

        /// <summary>
        /// 整条折线的绕数：把折线首尾沿各自切线方向延长到很远，成一条无限长曲线，
        /// 再用固定方向的射线穿越计数判点落在曲线哪一侧。
        /// 简单折线（不自交）无论拐几个弯，两侧的绕数值各是一个常数，跨过折线才改变。
        /// 哪边是"左"（叉积正侧）由 PolyLeftWinding 在折线上取点校准。
        /// </summary>
        private static int PolyWinding(float[] p, float wx, float wz)
        {
            int m = p.Length / 2;
            const float BIG = 8192f;
            const float ang = 0.3719f;                       // 射线方向，避开与常见切线平行
            float rx = (float)Math.Cos(ang), rz = (float)Math.Sin(ang);
            float lx = -rz, lz = rx;                         // 射线左侧垂直方向
            float qu = wx * rx + wz * rz, qv = wx * lx + wz * lz;
            int w = 0;

            void Piece(float ax, float az, float bx, float bz)
            {
                float au = ax * rx + az * rz, av = ax * lx + az * lz;
                float bu = bx * rx + bz * rz, bv = bx * lx + bz * lz;
                if ((av > qv) == (bv > qv)) return;
                float tu = au + (qv - av) * (bu - au) / (bv - av);
                if (tu > qu) w += bv > av ? 1 : -1;
            }

            float hx = p[2] - p[0], hz = p[3] - p[1];
            float hl = (float)Math.Sqrt(hx * hx + hz * hz);
            if (hl > 1e-6f)
            {
                hx /= hl; hz /= hl;
                Piece(p[0] - hx * BIG, p[1] - hz * BIG, p[0], p[1]);
            }
            for (int i = 0; i + 1 < m; i++) Piece(p[i * 2], p[i * 2 + 1], p[i * 2 + 2], p[i * 2 + 3]);
            int e = (m - 1) * 2;
            float tx = p[e] - p[e - 2], tz = p[e + 1] - p[e - 1];
            float tl = (float)Math.Sqrt(tx * tx + tz * tz);
            if (tl > 1e-6f)
            {
                tx /= tl; tz /= tl;
                Piece(p[e], p[e + 1], p[e] + tx * BIG, p[e + 1] + tz * BIG);
            }
            return w;
        }

        /// <summary>折线"左侧"（叉积正侧）对应的绕数值：取第一段中点往左偏一点校准。</summary>
        private static int PolyLeftWinding(float[] p)
        {
            float dx = p[2] - p[0], dz = p[3] - p[1];
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-6f) return PolyWinding(p, p[0] - 1f, p[1] - 1f);
            float mx = (p[0] + p[2]) * 0.5f, mz = (p[1] + p[3]) * 0.5f;
            return PolyWinding(p, mx - dz / len * 0.05f, mz + dx / len * 0.05f);
        }

        /// <summary>点是否在整条折线的叉积正侧（左）——侧别跟折线的走向、拐弯无关。</summary>
        private static bool OnPolyLeft(float[] p, float wx, float wz)
            => PolyWinding(p, wx, wz) == PolyLeftWinding(p);

        /// <summary>
        /// 点是否落在"首尾两点"这段跨度之内（按首尾连线投影算）。
        /// 修型的一刀只允许在两点之间生效，端点以外整片保留。
        /// </summary>
        public static bool InsideSpan(float[] p, float wx, float wz)
        {
            if (p == null || p.Length < 4) return false;
            int last = p.Length - 2;
            float ax = p[0], az = p[1];
            float tx = p[last] - ax, tz = p[last + 1] - az;
            float len2 = tx * tx + tz * tz;
            if (len2 < 1e-6f) return false;
            float u = ((wx - ax) * tx + (wz - az) * tz) / len2;
            return u >= 0f && u <= 1f;
        }

        /// <summary>
        /// 到"刀口面"的线性有符号距离（保留侧为正，零点就是那条直线）。
        /// 和 CutSignedDist 的区别：这里用的是最近那一段所在的**无限直线**的垂直距离，
        /// 端点以外也照样线性延长。
        /// 裁多边形必须用这个：点到线段的距离在端点外会退化成"到端点的距离"，
        /// 拿它插出来的交点就不在直线上，接缝处又会歪一格。
        /// </summary>
        public static float CutPlaneDist(CutRec c, float wx, float wz)
        {
            if (c?.Pts == null || c.Pts.Length < 4) return float.MaxValue;
            float[] p = c.Pts;
            int m = p.Length / 2;
            if (m < 2) return float.MaxValue;

            float best = NearestOnPoly(p, wx, wz, out int bi, out float bt);
            float x0 = p[bi * 2], z0 = p[bi * 2 + 1];
            float x1 = p[bi * 2 + 2], z1 = p[bi * 2 + 3];
            float dx = x1 - x0, dz = z1 - z0;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-6f) return float.MaxValue;

            // 距离幅值 = 到最近那一段所在直线的垂直距离（裁多边形交点才严格落在线上）；
            // 符号 = 保留/磨掉侧（新修型刀用点击点所在块判定，老刀用整条折线绕数）
            float cross = dx * (wz - z0) - dz * (wx - x0);
            float sd = Math.Abs(cross) / len;
            if (c.UseRef) return CrossedFromRef(p, c.RefX, c.RefZ, wx, wz) ? -sd : sd;
            if (c.Bounded && BeyondPolyEnds(p, bi, bt, wx, wz)) return sd;
            bool onLeft = OnPolyLeft(p, wx, wz);
            bool kept = c.Side > 0 ? onLeft : !onLeft;
            return kept ? sd : -sd;
        }

        /// <summary>
        /// 一个矩形足印是否被某条刀口面横穿（有角在保留侧、有角在磨掉侧）。
        /// 用来说明"这一格中心虽然被判掉了，但还压着一条料"，得补上再裁。
        /// </summary>
        public static bool CrossesCut(List<CutRec> cuts, float x0, float z0, float x1, float z1)
        {
            if (cuts == null) return false;
            for (int c = 0; c < cuts.Count; c++)
            {
                CutRec cut = cuts[c];
                if (cut?.Pts == null || cut.Pts.Length < 4) continue;

                bool pos = false, neg = false;
                for (int t = 0; t < 4; t++)
                {
                    float x = (t == 1 || t == 2) ? x1 : x0;
                    float z = t >= 2 ? z1 : z0;
                    float d = CutPlaneDist(cut, x, z);
                    if (d > 1e-4f) pos = true;
                    else if (d < -1e-4f) neg = true;
                }
                if (pos && neg) return true;
            }
            return false;
        }

        /// <summary>这个点是不是已经落在某一刀的磨掉侧（用来定刀口面的朝向）。</summary>
        public static bool OnCutAwaySide(List<CutRec> cuts, float wx, float wz)
        {
            if (cuts == null) return false;
            for (int c = 0; c < cuts.Count; c++)
            {
                CutRec cut = cuts[c];
                if (cut?.Pts == null || cut.Pts.Length < 4) continue;
                if (CutPlaneDist(cut, wx, wz) < 0f) return true;
            }
            return false;
        }

        /// <summary>
        /// 用刀口面把一个凸多边形（刀口坐标系，1/4 体素格）裁一遍，留下保留侧。
        /// 和 ClipPoly 的区别：距离用 CutPlaneDist（到无限直线的垂直距离），
        /// 交点严格落在直线上，裁完的那条边就是那条直线，一刀接一刀也不会歪。
        /// </summary>
        public static int ClipPolyPlane(List<CutRec> cuts, float[] xs, float[] zs, int n)
        {
            if (cuts == null || cuts.Count == 0 || n < 3) return n;

            float[] tx = new float[24], tz = new float[24], d = new float[24];
            int cap = Math.Min(23, xs.Length);

            for (int c = 0; c < cuts.Count; c++)
            {
                CutRec cut = cuts[c];
                if (cut?.Pts == null || cut.Pts.Length < 4) continue;

                bool anyIn = false, anyOut = false;
                for (int i = 0; i < n; i++)
                {
                    float di = CutPlaneDist(cut, xs[i], zs[i]);
                    if (di > 1e8f) di = 50f;
                    d[i] = di;
                    if (di > 0f) anyIn = true;
                    else if (di < 0f) anyOut = true;
                }
                if (!anyOut) continue;
                if (!anyIn) return 0;

                int m = 0;
                for (int i = 0; i < n && m + 1 < cap; i++)
                {
                    int j = (i + 1) % n;
                    bool iIn = d[i] >= 0f, jIn = d[j] >= 0f;

                    if (iIn) { tx[m] = xs[i]; tz[m] = zs[i]; m++; }
                    if (iIn != jIn)
                    {
                        float t = d[i] / (d[i] - d[j]);
                        tx[m] = xs[i] + (xs[j] - xs[i]) * t;
                        tz[m] = zs[i] + (zs[j] - zs[i]) * t;
                        m++;
                    }
                }
                if (m < 3) return 0;

                Array.Copy(tx, xs, m);
                Array.Copy(tz, zs, m);
                n = m;
            }
            return n;
        }

        /// <summary>
        /// 把"折线当墙"的修型折线在 (wx,wz) 附近换成一个局部直刀面：取最近那一段所在的直线，
        /// 法线朝保留侧（和 CutSignedDist 同一套判定）。坐标、D 都是 1/64 子格单位。
        /// 网格里只拿来裁紧贴折线那一格体素，不能当整条无限半平面用。
        /// </summary>
        public static bool LocalCutPlane(CutRec c, float wx, float wz, out float nx, out float nz, out float d)
        {
            nx = nz = d = 0f;
            if (c?.Pts == null || c.Pts.Length < 4) return false;
            float[] p = c.Pts;
            NearestOnPoly(p, wx, wz, out int bi, out _);
            float x0 = p[bi * 2], z0 = p[bi * 2 + 1];
            float x1 = p[bi * 2 + 2], z1 = p[bi * 2 + 3];
            float dx = x1 - x0, dz = z1 - z0;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-6f) return false;
            nx = -dz / len; nz = dx / len;
            d = -(nx * x0 + nz * z0);
            bool keep = CutSignedDist(c, wx, wz) > 0f;
            bool posSide = nx * wx + nz * wz + d > 0f;
            if (keep != posSide) { nx = -nx; nz = -nz; d = -d; }
            return true;
        }

        /// <summary>老算法（0.7.02 及以前）：端点锁死、按每一列的轮廓高度 z(x) 比上下。只给老刀口用。</summary>
        private static float ColumnSignedDist(CutRec c, float wx, float wz)
        {
            if (wx < c.MinX || wx > c.MaxX) return float.MaxValue;

            float zc;
            bool inside;
            if (!ZAtXExt(c.Pts, wx, out zc, out inside)) return float.MaxValue;

            float d = DistToCurve(c.Pts, wx, wz);
            bool keepAbove = c.Side > 0;
            bool above = wz >= zc;
            bool kept = above == keepAbove;
            return kept ? d : -d;
        }

        /// <summary>
        /// 点在有向折线的哪一侧：+1 = 叉积正侧（沿折线方向的左侧，z 更大那侧），
        /// -1 = 另一侧，0 = 压在线上。鼠标侧判定和 CutSignedDist 用的是同一个算法。
        /// </summary>
        public static int PolySide(float[] pts, float px, float pz)
        {
            if (pts == null || pts.Length < 4) return 0;
            int m = pts.Length / 2;
            if (m < 2) return 0;

            // 整条折线的侧别（和切割判定同一套绕数法）：点在叉积正侧返回 +1，另一侧 -1
            float best = NearestOnPoly(pts, px, pz, out _, out _);
            if (best < 1e-8f) return 0;
            return OnPolyLeft(pts, px, pz) ? 1 : -1;
        }

        public static WeaponGeometry.Mask2D LoadMask(ItemStack stack, byte[,,] voxels, WeaponGeometry.Packed p)
            => LoadMaskNamed(stack, voxels, p, MaskAttr);

        private static WeaponGeometry.Mask2D LoadMaskNamed(ItemStack stack, byte[,,] voxels, WeaponGeometry.Packed p, string attr)
        {
            if (stack?.Attributes == null || voxels == null) return null;
            ITreeAttribute tree = stack.Attributes.GetTreeAttribute(attr);
            if (tree == null) return null;

            int dx = voxels.GetLength(0), dz = voxels.GetLength(2);
            // 旧版（v1）在长度沿 Z 轴时把掩码坐标按打包轴写错了，读出来会缺大半，直接作废重来
            if (tree.GetInt("v", 1) < 2 && p.LengthZ) return null;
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
                    // 掩码统一按原始体素坐标（x 横、z 纵）存，读出来再映射到打包坐标
                    if (orig.Get(x * Sub + u, z * Sub + v)) m.Set(px * Sub + u, pz * Sub + v, true);
                }
            }
            return m;
        }

        public static void SaveMask(ItemStack stack, byte[,,] voxels, WeaponGeometry.Packed p, WeaponGeometry.Mask2D mask)
            => SaveMaskNamed(stack, voxels, p, mask, MaskAttr);

        private static void SaveMaskNamed(ItemStack stack, byte[,,] voxels, WeaponGeometry.Packed p, WeaponGeometry.Mask2D mask, string attr)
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
                    orig.Set(x * Sub + u, z * Sub + v, true);
                }
            }

            var tree = new TreeAttribute();
            tree.SetInt("v", 2);
            tree.SetInt("dx", dx);
            tree.SetInt("dz", dz);
            tree.SetBool("lz", p.LengthZ);
            tree.SetBool("grip", p.GripAtMaxEnd);
            tree["b"] = new LongArrayAttribute((long[])orig.Bits.Clone());
            stack.Attributes[attr] = tree;
        }

        /// <summary>
        /// 底稿掩码：没被刀口按格子削过的轮廓（体素自带轮廓 + 刷子 / 折线修型；没有刀口）。
        /// 老存档没存过底稿时，用"原始体素轮廓 ∪ 当前掩码"还原：
        /// 被刀口提前按格子挖掉的格子，在原始体素轮廓里本来就有料，并回来就是没切过的样子。
        /// </summary>
        public static WeaponGeometry.Mask2D LoadCutBaseMask(ItemStack stack, byte[,,] voxels, WeaponGeometry.Packed p)
        {
            if (stack?.Attributes == null || voxels == null || !p.Valid) return null;
            WeaponGeometry.Mask2D b = LoadMaskNamed(stack, voxels, p, CutBaseAttr);
            if (b != null)
            {
                // 早期版本的底稿还原写反了，存进去的是"被刀口按格子削过的台阶形状"。
                // 每次读出来都把刀口磨掉那侧、原始体素轮廓里本来就有的格子补回底稿，
                // 让底稿始终是没切过的完整轮廓（没被污染的底稿这里一格都不用补）。
                RepairCutBase(b, p, LoadCuts(stack));
                return b;
            }

            WeaponGeometry.Mask2D baseMask = WeaponGeometry.Mask2D.FromPacked(p);
            WeaponGeometry.Mask2D cur = LoadMask(stack, voxels, p);
            if (cur != null)
            {
                int w = Math.Min(baseMask.W, cur.W), h = Math.Min(baseMask.H, cur.H);
                for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                    if (cur.Get(x, z)) baseMask.Set(x, z, true);
            }
            return baseMask;
        }

        /// <summary>
        /// 把底稿里被刀口削掉的格子补回来：只要原始体素轮廓里有料、且那一格落在任意一条刀口的磨掉侧，
        /// 它在没切过的底稿里就该是实心的。这样老存档里被写坏的台阶底稿也能修回完整轮廓。
        /// </summary>
        private static void RepairCutBase(WeaponGeometry.Mask2D b, WeaponGeometry.Packed p, List<CutRec> hist)
        {
            if (b == null || hist == null || hist.Count == 0) return;
            WeaponGeometry.Mask2D packed = WeaponGeometry.Mask2D.FromPacked(p);
            int w = Math.Min(b.W, packed.W), h = Math.Min(b.H, packed.H);
            int fixedCells = 0;
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                if (!packed.Get(x, z) || b.Get(x, z)) continue;
                for (int k = 0; k < hist.Count; k++)
                {
                    if (CutSignedDist(hist[k], x + 0.5f, z + 0.5f) <= 0f)
                    {
                        b.Set(x, z, true);
                        fixedCells++;
                        break;
                    }
                }
            }
            if (fixedCells > 0)
                ForgeDemo.ServerApi?.Logger?.Notification("[freeforge] 底稿补回刀口格：{0}", fixedCells);
        }

        public static void ClearMask(ItemStack stack)
        {
            stack?.Attributes?.RemoveAttribute(MaskAttr);
            stack?.Attributes?.RemoveAttribute(CutBaseAttr);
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
            // 折线修型的底稿也跟着削掉这次去掉的格子
            WeaponGeometry.Mask2D baseMask = LoadCutBaseMask(stack, voxels, p);
            if (baseMask != null)
            {
                for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                    if (baseMask.Get(x, z) && !next.Get(x, z)) baseMask.Set(x, z, false);
                SaveMaskNamed(stack, voxels, p, baseMask, CutBaseAttr);
            }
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

            // 体素保持原样（不擦除），但掩码要如实写成"这一刀之后还留着的料"：
            // 以前这里写的是完整轮廓、外形全押在矢量刀口上，只要刀口那份数据没读到
            // （换存档、客户端那份没同步、建场走别的分支），料就还是整块，看不出切过。
            // 现在掩码自己就是切过的形状，刀口只负责把切边修成直线。
            bool[] keepB = new bool[w * h];
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                int ci = z * w + x;
                keepB[ci] = solid.Get(x, z) && !cut[ci];
                for (int k = 0; k < hist.Count && keepB[ci]; k++)
                    if (CutSignedDist(hist[k], x + 0.5f, z + 0.5f) <= 0f) keepB[ci] = false;
            }
            // 切完跟主体断开的悬空碎块一并从掩码里去掉
            CullIslands(keepB, w, h);

            var keepMask = new WeaponGeometry.Mask2D { W = w, H = h, Bits = new long[(w * h + 63) >> 6] };
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
                if (keepB[z * w + x]) keepMask.Set(x, z, true);
            // 刀口只改"当前形状掩码"；另存一份没被刀口削过的底稿，
            // 重开面板时三维预览才能拿底稿 + 刀口平面裁出直边，而不是一格格的台阶
            WeaponGeometry.Mask2D baseMask = LoadCutBaseMask(stack, voxels, p);
            if (baseMask != null) SaveMaskNamed(stack, voxels, p, baseMask, CutBaseAttr);
            SaveMask(stack, voxels, p, keepMask);

            stack.Attributes.RemoveAttribute(StrokeAttr);
            stack.Attributes[CutPtsAttr] = new FloatArrayAttribute(curve);
            AppendCutHistory(stack, curve, side, extend, xs, zs, true);
            SetGrindEntry(stack, LoadCuts(stack).Count - 1, Math.Max(o.RemovedSub, 1) * GrindSecPerSub(), FaceAny);
            stack.Attributes.SetInt(TrimGrindDoneAttr, 0);
            stack.Attributes.SetInt(BaseSubAttr, baseline);

            // 切边是解析式算的（一条连续直线），只有平滑管线用得上；
            // 停在方块外观会让刀口变成一格一格的台阶
            if (!string.Equals(WeaponMeshBuilder.ModeOf(stack), WeaponGeometry.ModeSmooth,
                    StringComparison.OrdinalIgnoreCase))
            {
                stack.Attributes.SetString(WeaponGeometry.RenderModeAttr, WeaponGeometry.ModeSmooth);
            }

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
        /// 切割台上用刻刀划的「柳叶刀式」折线切型：pts = 依次点击的点（打包子格坐标 x/z 交替），
        /// 每相邻两点连一条线段，每条线段单独存成一条 Bounded 刀口（渲染面/掩码/额度共用同一套判定）。
        /// side: 保留侧（+1 = 折线方向左侧，-1 = 右侧）；face: 在哪一面划的（FaceTop / FaceBottom）。
        /// 同一格体素不允许两面都划：新刀要磨掉的格子若已有另一面的刀口 → 拒绝。
        /// 研磨时间按每段磨掉的子格数换算，划线完成后还要在砂轮上按住右键逐段磨掉才生效。
        /// </summary>
        public static Outcome ApplyPolyCut(ItemStack stack, float[] pts, int side, int face, float refX = 0f, float refZ = 0f)
        {
            var o = new Outcome();
            if (!WeaponMeshBuilder.IsBillet(stack)) return Fail(o, "err-refine-billet");
            // 修型完成（已磨完）仍可继续划线修型，只有淬火之后才锁外形
            if (ForgeDemo.GetStage(stack) >= ForgeDemo.StageQuenched) return Fail(o, "err-refine-stage");
            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            if (voxels == null) return Fail(o, "err-refine-novoxels");

            // 必须和切割台姿态/拾取/砧上渲染同一套打包参数（orient=false、size=1），
            // 否则子格坐标在"哪头是刀头"不同的胚料上会和划线点镜像错位。
            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), 1f, false);
            if (!p.Valid) return Fail(o, "err-refine-novoxels");

            int w = p.Len * Sub, h = p.Wid * Sub;
            o.GridW = w;
            o.GridH = h;
            o.BeforeVoxels = p.VoxelCount;
            if (side == 0) side = 1;

            // 去掉连续重复点
            var clean = new List<float>();
            if (pts != null)
            {
                for (int i = 0; i + 1 < pts.Length; i += 2)
                {
                    float x = pts[i], z = pts[i + 1];
                    if (clean.Count >= 2 && Math.Abs(clean[clean.Count - 2] - x) < 0.01f && Math.Abs(clean[clean.Count - 1] - z) < 0.01f) continue;
                    clean.Add(x);
                    clean.Add(z);
                }
            }
            int segs = clean.Count / 2 - 1;
            if (segs < 1) return Fail(o, "err-refine-line");

            WeaponGeometry.Mask2D packedMask = WeaponGeometry.Mask2D.FromPacked(p);
            bool[] baseCells = new bool[w * h];
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
                baseCells[z * w + x] = packedMask.Get(x, z);

            bool[] occ = new bool[w * h];
            Array.Copy(baseCells, occ, occ.Length);
            WeaponGeometry.Mask2D old = LoadMask(stack, voxels, p);
            if (old != null)
            {
                for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                    if (!old.Get(x, z)) occ[z * w + x] = false;
            }

            int keptBefore = 0;
            for (int ci = 0; ci < occ.Length; ci++) if (occ[ci]) keptBefore++;
            o.BeforeSub = keptBefore;
            o.AllowanceSub = Allowance(stack, keptBefore);
            if (keptBefore <= 0) return Fail(o, "err-refine-novoxels");

            // 整条折线只存一条 CutRec（多段折线共享同一条"最近段 + 首尾跨度"判定）：
            // 不能拆成每段一条独立 Bounded 刀口——那样每段的边界线垂直于自己那一段，
            // 拐角处会错位多切/少切，外形就和画的线对不上了。
            float[] curve = clean.ToArray();
            float cminX = float.MaxValue, cmaxX = float.MinValue;
            for (int i = 0; i + 1 < curve.Length; i += 2)
            {
                float cx = curve[i];
                if (cx < cminX) cminX = cx;
                if (cx > cmaxX) cmaxX = cx;
            }
            // 折线当墙，玩家点在哪一块就保留哪一块：参考点 = 玩家点击的保留位置（refX/refZ）
            var polyRec = new CutRec { Side = side, Extend = true, Bounded = true, MinX = cminX, MaxX = cmaxX, Pts = curve,
                UseRef = true, RefX = refX, RefZ = refZ };

            bool[] newRemoved = new bool[w * h];
            int removedTotal = 0;
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                int ci = z * w + x;
                if (!occ[ci]) continue;
                if (CutSignedDist(polyRec, x + 0.5f, z + 0.5f) <= 0f)
                {
                    occ[ci] = false;
                    newRemoved[ci] = true;
                    removedTotal++;
                }
            }

            if (removedTotal <= 0) return Fail(o, "err-refine-empty-paint");
            int keepCount = keptBefore - removedTotal;
            if (keepCount <= 0) return Fail(o, "err-refine-empty");

            // 每格体素只允许一面画线：重放老刀口，按面别标出已被哪一面磨掉的格子
            List<CutRec> hist = LoadCuts(stack);
            if (hist.Count > 0 && face != FaceAny)
            {
                float[] g0 = LoadCutGrind(stack);
                bool[] occ0 = new bool[w * h];
                Array.Copy(baseCells, occ0, occ0.Length);
                var faceOf = new sbyte[w * h];
                for (int k = 0; k < hist.Count && 4 * k + 3 < (g0?.Length ?? 0); k++)
                {
                    int fk = (int)Math.Round(g0[4 * k + 3]);
                    CutRec rec = hist[k];
                    if (rec?.Pts == null || rec.Pts.Length < 4) continue;
                    for (int z = 0; z < h; z++)
                    for (int x = 0; x < w; x++)
                    {
                        int ci = z * w + x;
                        if (!occ0[ci]) continue;
                        if (CutSignedDist(rec, x + 0.5f, z + 0.5f) <= 0f)
                        {
                            occ0[ci] = false;
                            if (fk != FaceAny) faceOf[ci] = (sbyte)fk;
                        }
                    }
                }
                for (int ci = 0; ci < newRemoved.Length; ci++)
                {
                    if (newRemoved[ci] && faceOf[ci] != 0 && faceOf[ci] != face)
                        return Fail(o, "err-refine-face-used");
                }
            }

            // 额度：切割台划线不设 30% 上限（玩家要求取消），这里只把剩余可磨量换算出来给提示文本用
            int baseline = stack.Attributes.GetInt(BaseSubAttr, 0);
            if (baseline <= 0) baseline = keptBefore;
            float frac = WeaponBalance.Cfg?.refine?.maxRemovedFraction ?? 0.30f;
            int allowed = (int)Math.Floor(baseline * frac);

            o.AfterVoxels = o.BeforeVoxels;
            o.AfterSub = keepCount;
            o.RemovedSub = removedTotal;
            o.AllowanceSub = Math.Max(0, allowed - (baseline - keepCount));
            o.PercentRemain = PercentRemain(o.AllowanceSub, baseline);

            // 掩码 = 当前实心 - 新折线各段磨掉的格子，再去掉悬空碎块
            bool[] keepB = occ;
            CullIslands(keepB, w, h);
            var keepMask = new WeaponGeometry.Mask2D { W = w, H = h, Bits = new long[(w * h + 63) >> 6] };
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
                if (keepB[z * w + x]) keepMask.Set(x, z, true);

            WeaponGeometry.Mask2D baseMask = LoadCutBaseMask(stack, voxels, p);
            if (baseMask != null) SaveMaskNamed(stack, voxels, p, baseMask, CutBaseAttr);
            SaveMask(stack, voxels, p, keepMask);

            stack.Attributes.RemoveAttribute(StrokeAttr);
            stack.Attributes[CutPtsAttr] = new FloatArrayAttribute(clean.ToArray());
            int idx = hist.Count;
            float secPerSub = GrindSecPerSub();
            int[] xsAll = new int[clean.Count / 2];
            int[] zsAll = new int[clean.Count / 2];
            for (int i = 0; i < xsAll.Length; i++)
            {
                xsAll[i] = (int)Math.Round(clean[i * 2]);
                zsAll[i] = (int)Math.Round(clean[i * 2 + 1]);
            }
            AppendCutHistory(stack, curve, side, true, xsAll, zsAll, true, true, refX, refZ);
            SetGrindEntry(stack, idx, removedTotal * secPerSub, face);
            stack.Attributes.SetInt(TrimGrindDoneAttr, 0);
            stack.Attributes.SetInt(BaseSubAttr, baseline);

            if (!string.Equals(WeaponMeshBuilder.ModeOf(stack), WeaponGeometry.ModeSmooth,
                    StringComparison.OrdinalIgnoreCase))
            {
                stack.Attributes.SetString(WeaponGeometry.RenderModeAttr, WeaponGeometry.ModeSmooth);
            }

            WeaponMeshBuilder.BumpGeometryRevision(stack);

            if (ForgeDemo.GetStage(stack) < ForgeDemo.StageShaped)
                ForgeDemo.SetStage(stack, ForgeDemo.StageShaped);

            o.Ok = true;
            return o;
        }

        /// <summary>
        /// 一刀的磨除区域（服务端、本地、面板预览共用同一套判定）。
        /// 一刀 = 沿这两个端点之间的那段线切开的区域：只在两点之间的跨度里生效，
        /// 端点以外（延长线上）的料整片保留。side: +1 = 保留叉积正侧（z 更大那侧）、磨掉另一侧；-1 = 反过来。
        /// </summary>
        public static bool[] ComputeCut(bool[] solid, int w, int h, float[] curve, int[] xs, int[] zs, int side, bool extend = false)
        {
            bool[] rem = new bool[w * h];
            if (solid == null || curve == null || curve.Length < 4) return rem;
            if (side == 0) side = 1;

            // 以前按"每一列的轮廓高度 z(x)"比上下，横切的线（x 跨度只有几格）只影响那一小段，
            // 端点以外的列顺着切线跑到料外，于是"线画在料下面、上方那块却只磨掉一小条"。
            // 现在整条线当一个半平面：跟线在哪个方向、多斜都没关系。
            // 但半平面必须收在两点之间（Bounded），否则延长线会顺着刀口把两头也削掉。
            float minX = float.MaxValue, maxX = float.MinValue;
            int m = curve.Length / 2;
            for (int i = 0; i < m; i++)
            {
                float cx = curve[i * 2];
                if (cx < minX) minX = cx;
                if (cx > maxX) maxX = cx;
            }

            var rec = new CutRec { Side = side, Extend = true, Bounded = true, MinX = minX, MaxX = maxX, Pts = curve };

            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                int ci = z * w + x;
                if (!solid[ci]) continue;
                if (CutSignedDist(rec, x + 0.5f, z + 0.5f) <= 0f) rem[ci] = true;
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
            // 刷子磨掉的格子底稿里也要跟着去掉，不然重开面板它们又冒出来
            WeaponGeometry.Mask2D baseMask = LoadCutBaseMask(stack, voxels, p);
            if (baseMask != null)
            {
                for (int i = 0; i < xs.Length; i++)
                {
                    if (xs[i] < 0 || xs[i] >= w || zs[i] < 0 || zs[i] >= h) continue;
                    baseMask.Set(xs[i], zs[i], false);
                }
                SaveMaskNamed(stack, voxels, p, baseMask, CutBaseAttr);
            }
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
