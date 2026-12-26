using System;
using System.Collections.Generic;
using Vintagestory.API.Common;

namespace Freeforge
{
    /// <summary>
    /// 淬火后折线开刃（刃面）的高度场 / 显式多边形渲染：
    ///   紫线 R = 玩家画的刃线（原折线顶点原样保留，厚度满厚 t=1）；
    ///   黄线 E = 从紫线每个站点沿外法线打到工件外轮廓的刃口线（厚度 0，落在厚度中面）；
    ///   两条线按同一个站点参数 t 逐点配对，相邻站点之间的四边形拆成两片三角形，
    ///   每片三角形上厚度 t(x,z) 是仿射函数（坡面是平面）。
    /// 每列（4×4 子格方格）直接按这些三角形的边做平面分解（竖条 + 按 z 排序的梯形），
    /// 每个梯形里取覆盖它的三角形（多片重叠取厚度最小）→ 解析算出顶/底高度 → 出凸多边形棱柱。
    /// 相邻单元在公共边上算的是同一个函数 → 天然无缝、无齿；不再对体素盒做无限平面求交。
    /// 坐标：x/z 为打包子格（1 体素 = 4 子格 = 1/16 方块），ysub 为子格高度，方块 y = 0.625 + ysub/64。
    /// </summary>
    internal static class EdgeTerrain
    {
        private const float StepSub = 0.25f;
        private const float MaxRay = 240f;
        private const float Eps = 1e-3f;
        private const int BodyClass = int.MaxValue;

        public sealed class Ribbon
        {
            public float[] R;       // 紫线站点 x,z 交替（t=1，满厚）
            public float[] E;       // 黄线站点 x,z 交替（t=0，厚度 0）
            public int N;           // 站点数
            public bool Degraded;   // true = 没有修型轮廓，黄线退回体素外轮廓（带台阶）
            public float WMin, WMax;
            public float[] RW;      // 每站紫线厚度权重（缺省 1=满厚；刃尖收束段从 1 线性收到 0=尖点）
            public float[] Cap;     // 刃尖背面收口三角形（可选）：[Tx,Tz, R0x,R0z, B0x,B0z]，t(T)=0、t(R0)=t(B0)=1
        }

        public struct Tri
        {
            public float Ax, Az, Bx, Bz, Cx, Cz;
            public float Tx, Tz, Tc;    // t(x,z) = Tx*x + Tz*z + Tc（三角形内仿射，三个顶点上精确等于 1/0）
            public bool Valid;
            public bool EEdge;          // true = 这片三角形带一段完整的刃口边（黄线，两端 t≈0）
            public float Ex0, Ez0, Ex1, Ez1;   // 刃口边两端（黄线弦）
        }

        private struct Seg
        {
            public float Ax, Az, Bx, Bz;   // 已裁到列方格内
        }

        private struct RefEdge
        {
            public float Ax, Az, Bx, Bz;
        }

        // ===================== 1. 紫线 / 黄线 站点 =====================

        private static float RayExit(EdgeBevel.SolidFn solid, float x, float z, float nx, float nz)
        {
            if (solid == null || !solid(x, z)) return 0f;
            float last = 0f;
            for (float d = StepSub; d <= MaxRay; d += StepSub)
            {
                if (solid(x + nx * d, z + nz * d)) { last = d; continue; }
                float lo = last, hi = d;
                for (int it = 0; it < 14; it++)
                {
                    float mid = (lo + hi) * 0.5f;
                    if (solid(x + nx * mid, z + nz * mid)) lo = mid; else hi = mid;
                }
                return (lo + hi) * 0.5f;
            }
            return last;
        }

        private static float BackEntry(EdgeBevel.SolidFn solid, float x, float z, float nx, float nz)
        {
            if (solid == null) return -1f;
            float prev = 0f;
            for (float d = StepSub; d <= MaxRay; d += StepSub)
            {
                if (!solid(x - nx * d, z - nz * d)) { prev = d; continue; }
                float lo = prev, hi = d;
                for (int it = 0; it < 14; it++)
                {
                    float mid = (lo + hi) * 0.5f;
                    if (solid(x - nx * mid, z - nz * mid)) hi = mid; else lo = mid;
                }
                return (lo + hi) * 0.5f;
            }
            return -1f;
        }

        /// <summary>
        /// 刃线端点贴在工件外轮廓上（只差一点点没踩进料里，常见于刃尖：紫线端点正好踩在工件边缘）：
        /// 沿 +N 找最近的"料外→料内"交界并二分细化，返回外轮廓点。
        /// </summary>
        private static bool SnapOutline(EdgeBevel.SolidFn solid, float x, float z, float nx, float nz, float maxD,
            out float bx, out float bz)
        {
            bx = x; bz = z;
            if (solid == null) return false;
            const float ds = 0.02f;
            float prev = 0f;
            for (float d = ds; d <= maxD; d += ds)
            {
                if (!solid(x + nx * d, z + nz * d)) { prev = d; continue; }
                float lo = prev, hi = d;
                for (int it = 0; it < 12; it++)
                {
                    float mid = (lo + hi) * 0.5f;
                    if (solid(x + nx * mid, z + nz * mid)) hi = mid; else lo = mid;
                }
                float t = (lo + hi) * 0.5f;
                bx = x + nx * t; bz = z + nz * t;
                return true;
            }
            return false;
        }

        /// <summary>从锚点沿角度 ang 打到轮廓的出口点，在行进方向 d 上的投影；打空返回极小值。</summary>
        private static float ProjAt(EdgeBevel.SolidFn solid, float ax, float az, float ang, float dx, float dz)
        {
            float c = (float)Math.Cos(ang), s = (float)Math.Sin(ang);
            float r = RayExit(solid, ax, az, c, s);
            if (r <= 0.05f) return float.MinValue / 4f;
            return c * r * dx + s * r * dz;
        }

/// <summary>
        /// 轮廓拐角扫描：从料内锚点 (px,pz) 在夹角区间（ang = angA + da*t，t∈[0,1]）打一圈扇形射线
        /// 拿到这段外轮廓，返回：
        ///   dev = 外轮廓离黄线弦 (e0→e1) 的最大偏离（弦与轮廓不重合的量；轮廓就是直边弦时 ≈ 0）；
        ///   (cx,cz) = 折得最狠的拐点（粗扫后局部细扫，取拐点前后两条直边延长线的交点，弦贴边、零薄片），
        ///   bestTurn = 拐点偏折量（1−cos）。
        /// 扇形出口对不上弦的两个端点（说明这条弦不是贴在这段轮廓上）时返回 false。
        /// </summary>
        private static bool ScanOutlineCorner(EdgeBevel.SolidFn solid, float px, float pz,
            float angA, float da, float e0x, float e0z, float e1x, float e1z,
            out float cx, out float cz, out float bestTurn, out float dev)
        {
            cx = 0f; cz = 0f; bestTurn = 0f; dev = 0f;
            const int S = 48;
            float sl = (float)Math.Sqrt((e1x - e0x) * (e1x - e0x) + (e1z - e0z) * (e1z - e0z));
            if (sl < 1e-4f) return false;
            float lo = 0f, hi = 1f;
            bool have = false;
            for (int stage = 0; stage < 2; stage++)
            {
                var qx = new float[S + 1]; var qz = new float[S + 1];
                for (int k = 0; k <= S; k++)
                {
                    float t = lo + (hi - lo) * k / S;
                    float ang = angA + da * t;
                    float c = (float)Math.Cos(ang), sn = (float)Math.Sin(ang);
                    float r = RayExit(solid, px, pz, c, sn);
                    if (r <= 0.05f) return false;
                    qx[k] = px + c * r; qz[k] = pz + sn * r;
                }
                if (stage == 0)
                {
                    float d0x = qx[0] - e0x, d0z = qz[0] - e0z, d1x = qx[S] - e1x, d1z = qz[S] - e1z;
                    if (d0x * d0x + d0z * d0z > 0.0625f || d1x * d1x + d1z * d1z > 0.0625f) return false;
                }
                int best = -1; float thr = 0.002f;      // 约 > 3.6° 的偏折才算拐角（浅拐角也会切出满厚薄片）
                for (int k = 1; k < S - 1; k++)
                {
                    float ux = qx[k] - qx[k - 1], uz = qz[k] - qz[k - 1];
                    float vx = qx[k + 2] - qx[k + 1], vz = qz[k + 2] - qz[k + 1];
                    float l0 = (float)Math.Sqrt(ux * ux + uz * uz), l1 = (float)Math.Sqrt(vx * vx + vz * vz);
                    if (l0 < 1e-6f || l1 < 1e-6f) continue;
                    float cs = (ux * vx + uz * vz) / (l0 * l1);
                    float turn = 1f - cs;
                    if (turn > thr) { thr = turn; best = k; }
                }
                if (best < 0) return have;
                // 拐点前直边 (q[best-1], q[best]) × 后直边 (q[best+1], q[best+2]) 的交点
                float p1x = qx[best - 1], p1z = qz[best - 1], d1x2 = qx[best] - p1x, d1z2 = qz[best] - p1z;
                float p2x = qx[best + 1], p2z = qz[best + 1], d2x = qx[best + 2] - p2x, d2z = qz[best + 2] - p2z;
                float den = d1x2 * d2z - d1z2 * d2x;
                bool okI = false;
                if (Math.Abs(den) > 1e-9f)
                {
                    float tt = ((p2x - p1x) * d2z - (p2z - p1z) * d2x) / den;
                    float ix = p1x + d1x2 * tt, iz = p1z + d1z2 * tt;
                    float ddx = (float)Math.Sqrt((ix - qx[best]) * (ix - qx[best]) + (iz - qz[best]) * (iz - qz[best]));
                    if (ddx < 0.8f) { cx = ix; cz = iz; okI = true; }
                }
                if (!okI) { cx = qx[best]; cz = qz[best]; }
                bestTurn = thr;
                have = true;
                if (stage == 0)
                {
                    // 偏离：采样点 + 拐角交点到弦所在直线的最大距离
                    float nx = -(e1z - e0z) / sl, nz = (e1x - e0x) / sl;
                    float maxd = Math.Abs((cx - e0x) * nx + (cz - e0z) * nz);
                    for (int k = 0; k <= S; k++)
                    {
                        float dd = Math.Abs((qx[k] - e0x) * nx + (qz[k] - e0z) * nz);
                        if (dd > maxd) maxd = dd;
                    }
                    dev = maxd;
                    float stepT = (hi - lo) / S;
                    float nlo = lo + (hi - lo) * (best - 1) / S;
                    float nhi = lo + (hi - lo) * (best + 2) / S;
                    if (nhi - nlo > 4f * stepT) nhi = nlo + 4f * stepT;
                    lo = nlo; hi = nhi;
                }
            }
            return have;
        }

        /// <summary>
        /// 黄线弦间补轮廓拐角站：相邻两站黄线点的连线如果跟外轮廓不重合（轮廓在两者之间拐了弯），
        /// 弦与真实轮廓之间会留下一条坡面盖不到的满厚薄片（侧看像一根竖着戳出来的小刺）。
        /// 这里从坡面内侧锚点扇形扫出这段外轮廓、找到拐点补成站点：
        /// 黄线落在拐角上、紫线在相邻两站之间线性插值，坡面贴着轮廓拐过去，不留薄片。
        /// </summary>
        private static void InsertOutlineCorners(EdgeBevel.SolidFn solid, List<float> rxl, List<float> rzl,
            List<float> exl, List<float> ezl, List<float> rwl)
        {
            if (solid == null) return;
            for (int pass = 0; pass < 8; pass++)
            {
                bool added = false;
                int n = exl.Count;
                for (int i = 0; i + 1 < n; i++)
                {
                    float e0x = exl[i], e0z = ezl[i], e1x = exl[i + 1], e1z = ezl[i + 1];
                    float dx = e1x - e0x, dz = e1z - e0z;
                    float len = (float)Math.Sqrt(dx * dx + dz * dz);
                    if (len < 0.08f) continue;

                    // 锚点：紫线中点（在坡面内侧的料里），退而求其次用四边形重心 / 紫线端点
                    float r0x = rxl[i], r0z = rzl[i], r1x = rxl[i + 1], r1z = rzl[i + 1];
                    float px, pz;
                    if (solid((r0x + r1x) * 0.5f, (r0z + r1z) * 0.5f)) { px = (r0x + r1x) * 0.5f; pz = (r0z + r1z) * 0.5f; }
                    else if (solid((r0x + r1x + e0x + e1x) * 0.25f, (r0z + r1z + e0z + e1z) * 0.25f)) { px = (r0x + r1x + e0x + e1x) * 0.25f; pz = (r0z + r1z + e0z + e1z) * 0.25f; }
                    else if (solid(r0x, r0z)) { px = r0x; pz = r0z; }
                    else if (solid(r1x, r1z)) { px = r1x; pz = r1z; }
                    else continue;

                    float a0 = (float)Math.Atan2(e0z - pz, e0x - px);
                    float a1 = (float)Math.Atan2(e1z - pz, e1x - px);
                    float da = a1 - a0;
                    while (da > Math.PI) da -= 2f * (float)Math.PI;
                    while (da < -Math.PI) da += 2f * (float)Math.PI;
                    if (Math.Abs(da) < 0.02f) continue;
                    if (!ScanOutlineCorner(solid, px, pz, a0, da, e0x, e0z, e1x, e1z,
                            out float cxp, out float czp, out float turn, out float dev)) continue;
                    if (dev < 0.012f) continue;           // 轮廓就是这条直弦，不用补
                    // 拐角得贴着这条弦的中间（离两端都有点距离），否则是端头那边的别的拐点
                    float dc0 = (float)Math.Sqrt((cxp - e0x) * (cxp - e0x) + (czp - e0z) * (czp - e0z));
                    float dc1 = (float)Math.Sqrt((cxp - e1x) * (cxp - e1x) + (czp - e1z) * (czp - e1z));
                    if (dc0 < 0.05f || dc1 < 0.05f) continue;
                    if (dc0 > len + 1.5f || dc1 > len + 1.5f) continue;

                    // 新站点：黄线 = 拐角点；紫线 = 相邻两站之间线性插值；厚度权重 1
                    float rdx = r1x - r0x, rdz = r1z - r0z;
                    float rl2 = rdx * rdx + rdz * rdz;
                    float fR = rl2 > 1e-6f ? ((cxp - r0x) * rdx + (czp - r0z) * rdz) / rl2 : 0.5f;
                    if (fR < 0.03f) fR = 0.03f; else if (fR > 0.97f) fR = 0.97f;
                    int ins = i + 1;
                    rxl.Insert(ins, r0x + rdx * fR); rzl.Insert(ins, r0z + rdz * fR);
                    exl.Insert(ins, cxp); ezl.Insert(ins, czp);
                    if (rwl != null && ins <= rwl.Count) rwl.Insert(ins, rwl[ins - 1] + (rwl[ins] - rwl[ins - 1]) * fR);
                    added = true;
                    break;
                }
                if (!added) break;
            }
        }

/// <summary>
        /// 刃尖收束（三线共点）：刃线端头没画到真正的刀尖时，把坡面沿刃口轮廓继续补到刀尖 T——
        ///   黄线（对向平行刃线/刃口线）从端头顺着刃口轮廓绕到 T；
        ///   紫线（玩家刃线）从端头线性收到 T；
        ///   紫线端头、黄线端头、刃口轮廓三线在 T 汇成一点（宽度 0），坡面自然收尖，不再直角切断、也不绕角削平。
        /// T = 端头外侧沿行进方向看过去、刃口轮廓上最靠前的那个"尖端"点（严格局部最远点；平头截面不算）。
        /// 厚度同样收到尖点：收束段的紫线厚度权重从 1（端头满厚）逐站线性收到 0（T 处 0 厚）；
        /// 紫线背面那一侧（刃线没磨到的刀背）在 T 前用一块收口三角形（T 处 0、端头横截面处 1）跟着收薄，
        /// 否则刀背会以满厚一直顶到 T → 侧面看刀尖像被竖直切平。
        /// </summary>
        private static void ExtendTipStations(EdgeBevel.SolidFn solid, List<float> rxl, List<float> rzl,
            List<float> exl, List<float> ezl, List<float> rwl, List<float> capOut, bool atHead)
        {
            int n = rxl.Count;
            if (n < 3 || solid == null) return;
            if (rwl != null && rwl.Count != n) return;
            int iE = atHead ? 0 : n - 1;
            int i2 = atHead ? 1 : n - 2;
            float rx = rxl[iE], rz = rzl[iE], ex = exl[iE], ez = ezl[iE];
            float wEnd = (float)Math.Sqrt((ex - rx) * (ex - rx) + (ez - rz) * (ez - rz));
            if (wEnd < 0.35f) return;                     // 端头已经收成近乎 0 宽（三线已在刃尖汇合），不用补

            // 行进方向：从坡面内侧指向端头
            float dx = rx - rxl[i2], dz = rz - rzl[i2];
            float dl = (float)Math.Sqrt(dx * dx + dz * dz);
            if (dl < 1e-3f) return;
            dx /= dl; dz /= dl;

            // 锚点取在料内的紫线一侧（端头往里退 1 子格；不行就用相邻站紫线点）
            float ax = rx - dx * 1.0f, az = rz - dz * 1.0f;
            if (!solid(ax, az))
            {
                float mx = (rx + rxl[i2]) * 0.5f, mz = (rz + rzl[i2]) * 0.5f;
                if (solid(mx, mz)) { ax = mx; az = mz; }
                else
                {
                    ax = rxl[i2]; az = rzl[i2];
                    if (!solid(ax, az)) return;
                }
            }

            float aE = (float)Math.Atan2(ez - az, ex - ax);
            float aD = (float)Math.Atan2(dz, dx);
            float dED = aD - aE;
            while (dED > (float)Math.PI) dED -= (float)(Math.PI * 2);
            while (dED < -(float)Math.PI) dED += (float)(Math.PI * 2);
            float sigma = dED >= 0f ? 1f : -1f;

            // 从黄线端头方向起，朝行进方向扫刃口轮廓（最多 ~150°），取行进投影最大的轮廓点
            const int S = 96;
            const float maxSpan = 2.6f;
            const float angStep = maxSpan / S;
            float projE = (ex - ax) * dx + (ez - az) * dz;
            float bestProj = projE, bestAng = aE;
            for (int k = 1; k <= S; k++)
            {
                float ang = aE + sigma * angStep * k;
                float c = (float)Math.Cos(ang), sn = (float)Math.Sin(ang);
                float r = RayExit(solid, ax, az, c, sn);
                if (r <= 0.05f) continue;
                float proj = (ax + c * r - ax) * dx + (az + sn * r - az) * dz;
                // 要有实在的推进才算新最前（避免平头截面上因浮点噪声一路滑到角上）
                if (proj > bestProj + 0.05f) { bestProj = proj; bestAng = ang; }
            }
            if (bestProj < projE + 0.4f) return;          // 端头前面没有更靠前的尖 → 不收束

            // 在最前那格内三分细化，把 T 精确定到刃尖角点上
            {
                float lo = bestAng - angStep, hi = bestAng + angStep;
                for (int it = 0; it < 36; it++)
                {
                    float m1 = lo + (hi - lo) / 3f, m2 = hi - (hi - lo) / 3f;
                    float p1 = ProjAt(solid, ax, az, m1, dx, dz);
                    float p2 = ProjAt(solid, ax, az, m2, dx, dz);
                    if (p1 < p2) lo = m1; else hi = m2;
                }
                float aT = (lo + hi) * 0.5f;
                float pT = ProjAt(solid, ax, az, aT, dx, dz);
                if (pT > bestProj) { bestProj = pT; bestAng = aT; }
            }
            float ct0 = (float)Math.Cos(bestAng), st0 = (float)Math.Sin(bestAng);
            float rt0 = RayExit(solid, ax, az, ct0, st0);
            if (rt0 <= 0.05f) return;
            float tqx = ax + ct0 * rt0, tqz = az + st0 * rt0;

            // 严格尖：过了 T 之后轮廓要往回缩（平头截面 / 直边不算尖）
            float dropA = bestProj - ProjAt(solid, ax, az, bestAng + sigma * 0.175f, dx, dz);   // +10°
            float dropB = bestProj - ProjAt(solid, ax, az, bestAng + sigma * 0.35f, dx, dz);    // +20°
            if (dropA < 0.05f || dropB < 0.10f) return;

            // 尖角：T 处轮廓内夹角要够尖（工件的直角坯角 90° 不算刃尖）
            {
                float ra = RayExit(solid, ax, az, (float)Math.Cos(bestAng - sigma * 0.30f), (float)Math.Sin(bestAng - sigma * 0.30f));
                float rb = RayExit(solid, ax, az, (float)Math.Cos(bestAng + sigma * 0.30f), (float)Math.Sin(bestAng + sigma * 0.30f));
                if (ra > 0.05f && rb > 0.05f)
                {
                    float ux = ax + (float)Math.Cos(bestAng - sigma * 0.30f) * ra - tqx;
                    float uz = az + (float)Math.Sin(bestAng - sigma * 0.30f) * ra - tqz;
                    float vx = ax + (float)Math.Cos(bestAng + sigma * 0.30f) * rb - tqx;
                    float vz = az + (float)Math.Sin(bestAng + sigma * 0.30f) * rb - tqz;
                    float ul = (float)Math.Sqrt(ux * ux + uz * uz), vl = (float)Math.Sqrt(vx * vx + vz * vz);
                    if (ul > 1e-4f && vl > 1e-4f)
                    {
                        float cs = (ux * vx + uz * vz) / (ul * vl);
                        if (cs < 0.174f) return;          // 内夹角 > 80°（cos80°≈0.174）→ 不是刃尖
                    }
                }
            }

            // 从黄线端头沿轮廓走到 T，量弧长，按 ~0.75 子格等弧长铺站点（等角度会在端头挤成一团）
            float span = Math.Abs(bestAng - aE);
            const int A = 64;
            var cum = new float[A + 1];
            var qxs = new float[A + 1];
            var qzs = new float[A + 1];
            qxs[0] = ex; qzs[0] = ez;
            float arc = 0f, lx = ex, lz = ez;
            for (int k = 1; k <= A; k++)
            {
                float ang = aE + sigma * span * k / A;
                float c = (float)Math.Cos(ang), s = (float)Math.Sin(ang);
                float r = RayExit(solid, ax, az, c, s);
                if (r <= 0.05f) return;
                float qx = ax + c * r, qz = az + s * r;
                qxs[k] = qx; qzs[k] = qz;
                arc += (float)Math.Sqrt((qx - lx) * (qx - lx) + (qz - lz) * (qz - lz));
                cum[k] = arc;
                lx = qx; lz = qz;
            }
            if (arc < 0.5f || arc > 20f) return;          // 太短没意义；太长说明扫到别的臂上去了

            int m = (int)Math.Round(arc / 0.75f);
            if (m < 2) m = 2;
            if (m > 48) m = 48;
            // 站点目标弧长：等弧长细分 + 刃口轮廓上的拐角（折线拐点必须在站点上，否则黄线弦会切进料里，
            // 拐角外侧留下一条"料外/坡面外"的满厚薄片 → 侧视多出一块台阶）。
            // 拐角站点的黄线点取"拐角前两点连线 × 拐角后两点连线"的交点 → 弦正好贴在轮廓边上、零薄片。
            var raw = new List<(float t, bool keep, float x, float z)>(m + 8);     // keep=true：拐角 / 末端 T 优先保留
            for (int k = 1; k <= m; k++) raw.Add((arc * k / m, k == m, float.NaN, float.NaN));
            for (int k = 2; k < A - 1; k++)
            {
                float ux0 = qxs[k] - qxs[k - 1], uz0 = qzs[k] - qzs[k - 1];
                float ux1 = qxs[k + 1] - qxs[k], uz1 = qzs[k + 1] - qzs[k];
                float l0 = (float)Math.Sqrt(ux0 * ux0 + uz0 * uz0), l1 = (float)Math.Sqrt(ux1 * ux1 + uz1 * uz1);
                if (l0 < 1e-4f || l1 < 1e-4f) continue;
                float cs = (ux0 * ux1 + uz0 * uz1) / (l0 * l1);
                if (cs > 0.99f) continue;                 // 拐角 < ~8° 不算
                // 拐角前一条边（q[k-2]→q[k-1]）与后一条边（q[k+1]→q[k+2]）的交点
                float p1x = qxs[k - 2], p1z = qzs[k - 2], d1x = qxs[k - 1] - p1x, d1z = qzs[k - 1] - p1z;
                float p2x = qxs[k + 1], p2z = qzs[k + 1], d2x = qxs[k + 2] - p2x, d2z = qzs[k + 2] - p2z;
                float den = d1x * d2z - d1z * d2x;
                float cx = float.NaN, cz = float.NaN;
                if (Math.Abs(den) > 1e-9f)
                {
                    float tt = ((p2x - p1x) * d2z - (p2z - p1z) * d2x) / den;
                    cx = p1x + d1x * tt; cz = p1z + d1z * tt;
                    float dd = (float)Math.Sqrt((cx - qxs[k]) * (cx - qxs[k]) + (cz - qzs[k]) * (cz - qzs[k]));
                    if (dd > 0.5f) { cx = float.NaN; cz = float.NaN; }     // 交太远说明不是同一对直边，退回采样点
                }
                if (float.IsNaN(cx)) { cx = qxs[k]; cz = qzs[k]; }
                raw.Add((cum[k], true, cx, cz));
            }
            raw.Sort((p, q) => p.t.CompareTo(q.t));
            var targets = new List<(float t, float x, float z)>(raw.Count);
            for (int i = 0; i < raw.Count; i++)
            {
                float tv = raw[i].t;
                if (tv < 0.08f) continue;
                if (tv > arc - 0.08f && targets.Count > 0) continue;   // 离 T 太近：并到 T
                if (targets.Count > 0 && tv - targets[targets.Count - 1].t < 0.08f)
                {
                    if (raw[i].keep) targets[targets.Count - 1] = (tv, raw[i].x, raw[i].z);
                    continue;
                }
                targets.Add((tv, raw[i].x, raw[i].z));
            }
            if (targets.Count == 0 || targets[targets.Count - 1].t < arc - 0.08f) targets.Add((arc, tqx, tqz));
            else targets[targets.Count - 1] = (arc, tqx, tqz);
            var insRX = new List<float>();
            var insRZ = new List<float>();
            var insEX = new List<float>();
            var insEZ = new List<float>();
            var insW = new List<float>();
            int seg = 0;
            for (int ti = 0; ti < targets.Count; ti++)
            {
                bool last = ti == targets.Count - 1;
                float target = last ? arc : targets[ti].t;
                float f = target / arc;
                while (seg < A - 1 && cum[seg + 1] < target) seg++;
                float qx, qz;
                if (last) { qx = tqx; qz = tqz; }
                else if (!float.IsNaN(targets[ti].x)) { qx = targets[ti].x; qz = targets[ti].z; }   // 拐角：用精确交点
                else
                {
                    float segLen = cum[seg + 1] - cum[seg];
                    float local = segLen > 1e-6f ? (target - cum[seg]) / segLen : 0f;
                    if (local < 0f) local = 0f; else if (local > 1f) local = 1f;
                    float ang = aE + sigma * span * (seg + local) / A;
                    float c = (float)Math.Cos(ang), s = (float)Math.Sin(ang);
                    float r = RayExit(solid, ax, az, c, s);
                    qx = ax + c * r; qz = az + s * r;
                }
                insEX.Add(qx); insEZ.Add(qz);
                insRX.Add(rx + (tqx - rx) * f); insRZ.Add(rz + (tqz - rz) * f);
                insW.Add(1f - f);                     // 紫线厚度：端头满厚 1 → 尖点 T 处 0
            }
            if (insEX.Count == 0) return;
            if (atHead)
            {
                insRX.Reverse(); insRZ.Reverse(); insEX.Reverse(); insEZ.Reverse();   // T 放在最前
                insW.Reverse();
                rxl.InsertRange(0, insRX); rzl.InsertRange(0, insRZ);
                exl.InsertRange(0, insEX); ezl.InsertRange(0, insEZ);
                if (rwl != null) rwl.InsertRange(0, insW);
            }
            else
            {
                rxl.AddRange(insRX); rzl.AddRange(insRZ);
                exl.AddRange(insEX); ezl.AddRange(insEZ);
                if (rwl != null) rwl.AddRange(insW);
            }

            // 刃尖背面收口：紫线背面（刃线没磨到的那一侧）从端头 R0 沿 −N 打到刀背轮廓 B0，
            // 三角形 (T, R0, B0) 上 t 从 T 的 0 线性升到端头横截面的 1——刀背也跟着收薄到尖点。
            // 它与紫线收束段共用边 T–R0，t 在边上两边相等（1−k/m）→ 无缝。
            if (capOut != null)
            {
                float ndx = (ex - rx) / wEnd, ndz = (ez - rz) / wEnd;      // 紫线 → 黄线（刃口）方向
                float wb = RayExit(solid, rx, rz, -ndx, -ndz);             // 往背面打到刀背轮廓
                if (wb > 0.2f && wb < 16f)
                {
                    float bx = rx - ndx * wb, bz = rz - ndz * wb;
                    float gx = (tqx + rx + bx) / 3f, gz = (tqz + rz + bz) / 3f;
                    bool ok = solid(gx, gz)
                        && solid((gx + tqx) * 0.5f, (gz + tqz) * 0.5f)
                        && solid((gx + rx) * 0.5f, (gz + rz) * 0.5f)
                        && solid((gx + bx) * 0.5f, (gz + bz) * 0.5f);
                    if (ok)
                    {
                        capOut.Add(tqx); capOut.Add(tqz);
                        capOut.Add(rx); capOut.Add(rz);
                        capOut.Add(bx); capOut.Add(bz);
                    }
                }
            }
        }

        /// <summary>
        /// 一条玩家刃线记录 → 一份直纹坡面站点表：
        ///   紫线点 = 原折线顶点 + 每段按约 1 子格加密（顶点原样保留）；
        ///   黄线点 = 从同一站点沿外法线打到工件外轮廓的点（同参数 t 逐点配对，即"对向平行的刃线"，作厚度基线）；
        ///   站点在料外时刃口线优先：沿 −N 回找外轮廓点作黄线，紫线仍是原站点；
        ///   附近完全没有料 → 丢掉该站点；
        ///   刃尖 = 刃线端头落在刃口轮廓上的那一点（紫线端头 / 对向平行刃线端头 / 刃口三线重合）：
        ///   端头站点贴着轮廓（容差 TipTol 子格、内侧外侧都算）时，该站紫线 = 黄线 = 轮廓上的重合点，宽度 0 自然收束。
        ///   不沿轮廓另外找尖。
        /// </summary>
        public static bool BuildRibbon(float[] pts, int side, EdgeBevel.SolidFn solid,
            out float[] ribR, out float[] ribE, out int ribN)
        {
            return BuildRibbonEx(pts, side, solid, out ribR, out ribE, out ribN, out _, out _);
        }

        /// <summary>同 BuildRibbon，另带出每站紫线厚度权重 RW 与刃尖背面收口三角形 Cap（见 ExtendTipStations）。</summary>
        public static bool BuildRibbonEx(float[] pts, int side, EdgeBevel.SolidFn solid,
            out float[] ribR, out float[] ribE, out int ribN, out float[] ribRW, out float[] ribCap)
        {
            ribR = null; ribE = null; ribN = 0; ribRW = null; ribCap = null;
            if (pts == null || pts.Length < 4 || solid == null || side == 0) return false;
            var vx = new List<float>();
            var vz = new List<float>();
            for (int i = 0; i + 1 < pts.Length; i += 2)
            {
                float x = pts[i], z = pts[i + 1];
                if (float.IsNaN(x) || float.IsNaN(z) || float.IsInfinity(x) || float.IsInfinity(z)) continue;
                if (vx.Count > 0 && Math.Abs(vx[vx.Count - 1] - x) < 0.05f && Math.Abs(vz[vz.Count - 1] - z) < 0.05f) continue;
                vx.Add(x); vz.Add(z);
            }
            int np = vx.Count;
            if (np < 2) return false;
            int m = np - 1;
            var snx = new float[m];
            var snz = new float[m];
            for (int i = 0; i < m; i++)
            {
                float dx = vx[i + 1] - vx[i], dz = vz[i + 1] - vz[i];
                float len = (float)Math.Sqrt(dx * dx + dz * dz);
                if (len < 1e-3f) { dx = 1f; dz = 0f; } else { dx /= len; dz /= len; }
                if (side > 0) { snx[i] = -dz; snz[i] = dx; }
                else { snx[i] = dz; snz[i] = -dx; }
            }

            var rxl = new List<float>();
            var rzl = new List<float>();
            var rwl = new List<float>();
            var exl = new List<float>();
            var ezl = new List<float>();
            for (int i = 0; i < m; i++)
            {
                float x0 = vx[i], z0 = vz[i], x1 = vx[i + 1], z1 = vz[i + 1];
                float len = (float)Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0));
                int k = Math.Max(1, (int)Math.Round(len));
                if (k > 600) k = 600;
                for (int s = 0; s <= k; s++)
                {
                    if (i > 0 && s == 0) continue;            // 顶点已作为上一段的末端加过
                    float u = (float)s / k;
                    float px = x0 + (x1 - x0) * u, pz = z0 + (z1 - z0) * u;
                    float nx, nz;
                    if (s == 0) { nx = snx[i]; nz = snz[i]; }
                    else if (s == k)
                    {
                        if (i < m - 1)
                        {
                            nx = snx[i] + snx[i + 1]; nz = snz[i] + snz[i + 1];
                            float nl = (float)Math.Sqrt(nx * nx + nz * nz);
                            if (nl < 1e-3f) { nx = snx[i]; nz = snz[i]; } else { nx /= nl; nz /= nl; }
                        }
                        else { nx = snx[i]; nz = snz[i]; }
                    }
                    else { nx = snx[i]; nz = snz[i]; }

                    if (solid(px, pz))
                    {
                        float w = RayExit(solid, px, pz, nx, nz);
                        rxl.Add(px); rzl.Add(pz); rwl.Add(1f);
                        if (w > 0.05f)
                        {
                            exl.Add(px + nx * w); ezl.Add(pz + nz * w);
                        }
                        else
                        {
                            // 刃线点就贴在外轮廓上：两线在此会合（刃尖），黄线点 = 该点本身
                            exl.Add(px); ezl.Add(pz);
                        }
                    }
                    else
                    {
                        // 刃线点在料外：刃口线优先，沿 −N 回找外轮廓上的刃口线点
                        float hit = BackEntry(solid, px, pz, nx, nz);
                        if (hit < 0f) continue;               // 附近没有料 → 丢掉站点
                        rxl.Add(px); rzl.Add(pz); rwl.Add(1f);
                        exl.Add(px - nx * hit); ezl.Add(pz - nz * hit);
                    }
                }
            }
            // 刃尖收束：端头没画到刀尖的，沿刃口轮廓把坡面补到刀尖（紫线/黄线/刃口三线共点，宽 0）
            var cap = new List<float>(12);
            if (exl.Count >= 3)
            {
                ExtendTipStations(solid, rxl, rzl, exl, ezl, rwl, cap, true);
                ExtendTipStations(solid, rxl, rzl, exl, ezl, rwl, cap, false);
            }
            // 黄线弦间补轮廓拐角站：外轮廓在相邻两站之间拐弯时，弦会切进料里留下一根满厚薄片（小竖刺）。
            // 放在刃尖收束之后：收束段沿轮廓铺的黄线站点之间同样会跨过轮廓拐角。
            if (exl.Count >= 2) InsertOutlineCorners(solid, rxl, rzl, exl, ezl, rwl);
            int n = exl.Count;
            if (n < 2) return false;
            ribN = n;
            ribR = new float[n * 2];
            ribE = new float[n * 2];
            ribRW = new float[n];
            for (int i = 0; i < n; i++)
            {
                ribR[i * 2] = rxl[i]; ribR[i * 2 + 1] = rzl[i];
                ribE[i * 2] = exl[i]; ribE[i * 2 + 1] = ezl[i];
                ribRW[i] = i < rwl.Count ? rwl[i] : 1f;
            }
            if (cap.Count >= 6) ribCap = cap.ToArray();
            return true;
        }

        public static List<Ribbon> BuildRibbons(ItemStack stack, WeaponGeometry.Packed p,
            EdgeBevel.SolidFn solid, bool hasRefineOutline)
        {
            var list = new List<Ribbon>();
            if (stack?.Attributes == null || !p.Valid || solid == null) return list;
            if (!WeaponRefine.EdgeVisible(stack)) return list;
            byte[,,] raw = WeaponMeshBuilder.VoxelsOf(stack);
            if (raw == null) return list;
            List<float[]> edges = WeaponRefine.LoadEdges(stack, raw, p);
            for (int s = 0; s < edges.Count; s++)
            {
                float[] e = edges[s];
                if (e == null || e.Length < 4) continue;
                int side = WeaponRefine.EdgeSideAt(stack, s);
                if (side == 0) continue;
                if (!BuildRibbonEx(e, side, solid, out float[] rr, out float[] re, out int rn, out float[] rw, out float[] capA)) continue;
                var rib = new Ribbon { R = rr, E = re, N = rn, Degraded = !hasRefineOutline, RW = rw, Cap = capA };
                float wmin = float.MaxValue, wmax = 0f;
                for (int i = 0; i < rn; i++)
                {
                    float ddx = re[i * 2] - rr[i * 2], ddz = re[i * 2 + 1] - rr[i * 2 + 1];
                    float w = (float)Math.Sqrt(ddx * ddx + ddz * ddz);
                    if (w < wmin) wmin = w;
                    if (w > wmax) wmax = w;
                }
                rib.WMin = wmin == float.MaxValue ? 0f : wmin;
                rib.WMax = wmax;
                list.Add(rib);
            }
            return list;
        }

        // ===================== 2. 三角坡面 =====================

        private static float Area2(float ax, float az, float bx, float bz, float cx, float cz)
        {
            return Math.Abs((bx - ax) * (cz - az) - (bz - az) * (cx - ax));
        }

        private static void TryAddTri(List<Tri> tris, float ax, float az, float at,
            float bx, float bz, float bt, float cx, float cz, float ct)
        {
            float den = (bx - ax) * (cz - az) - (bz - az) * (cx - ax);
            if (Math.Abs(den) < 1e-4f) return;   // 退化三角形
            float tx = ((bt - at) * (cz - az) - (ct - at) * (bz - az)) / den;
            float tz = ((bx - ax) * (ct - at) - (cx - ax) * (bt - at)) / den;
            float tc = at - tx * ax - tz * az;
            if (float.IsNaN(tx) || float.IsNaN(tz) || float.IsNaN(tc)) return;
            bool eEdge = false;
            float ex0 = 0f, ez0 = 0f, ex1 = 0f, ez1 = 0f;
            // 刃口边 = 两顶点 t≈0 的那条边（每段四边形拆出的两片里恰有一片带完整黄线边：另一片的对边是紫线—黄线辐条）
            if (at <= 0.02f && bt <= 0.02f && ct > 0.02f) { eEdge = true; ex0 = ax; ez0 = az; ex1 = bx; ez1 = bz; }
            else if (bt <= 0.02f && ct <= 0.02f && at > 0.02f) { eEdge = true; ex0 = bx; ez0 = bz; ex1 = cx; ez1 = cz; }
            else if (ct <= 0.02f && at <= 0.02f && bt > 0.02f) { eEdge = true; ex0 = cx; ez0 = cz; ex1 = ax; ez1 = az; }
            tris.Add(new Tri { Ax = ax, Az = az, Bx = bx, Bz = bz, Cx = cx, Cz = cz, Tx = tx, Tz = tz, Tc = tc, Valid = true,
                EEdge = eEdge, Ex0 = ex0, Ez0 = ez0, Ex1 = ex1, Ez1 = ez1 });
        }

        private static float DistSegSq(float x, float z, float ax, float az, float bx, float bz)
        {
            float dx = bx - ax, dz = bz - az;
            float l2 = dx * dx + dz * dz;
            float t = l2 > 1e-10f ? ((x - ax) * dx + (z - az) * dz) / l2 : 0f;
            if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
            float qx = x - (ax + dx * t), qz = z - (az + dz * t);
            return qx * qx + qz * qz;
        }

        public static List<Tri> BuildTris(List<Ribbon> ribs)
        {
            var tris = new List<Tri>(256);
            if (ribs == null) return tris;
            for (int ri = 0; ri < ribs.Count; ri++)
            {
                Ribbon rb = ribs[ri];
                if (rb?.R == null || rb.E == null || rb.N < 2) continue;
                float[] R = rb.R, E = rb.E;
                float[] RW = rb.RW != null && rb.RW.Length >= rb.N ? rb.RW : null;
                for (int i = 0; i + 1 < rb.N; i++)
                {
                    float r0x = R[i * 2], r0z = R[i * 2 + 1], r1x = R[i * 2 + 2], r1z = R[i * 2 + 3];
                    float e0x = E[i * 2], e0z = E[i * 2 + 1], e1x = E[i * 2 + 2], e1z = E[i * 2 + 3];
                    float w0 = RW != null ? RW[i] : 1f, w1 = RW != null ? RW[i + 1] : 1f;   // 紫线站厚度（刃尖收束段 1→0）
                    // 两条对角线各拆两片；选最小片更大的那种拆法（扭结的四边形的另一种拆法会自交）
                    float a1 = Area2(r0x, r0z, r1x, r1z, e0x, e0z);
                    float a2 = Area2(r1x, r1z, e1x, e1z, e0x, e0z);
                    float b1 = Area2(r0x, r0z, r1x, r1z, e1x, e1z);
                    float b2 = Area2(r0x, r0z, e1x, e1z, e0x, e0z);
                    float minA = Math.Min(a1, a2), minB = Math.Min(b1, b2);
                    if (minA >= minB)
                    {
                        // 对角 R_{i+1} — E_i
                        TryAddTri(tris, r0x, r0z, w0, r1x, r1z, w1, e0x, e0z, 0f);
                        TryAddTri(tris, r1x, r1z, w1, e1x, e1z, 0f, e0x, e0z, 0f);
                    }
                    else
                    {
                        // 对角 R_i — E_{i+1}
                        TryAddTri(tris, r0x, r0z, w0, r1x, r1z, w1, e1x, e1z, 0f);
                        TryAddTri(tris, r0x, r0z, w0, e1x, e1z, 0f, e0x, e0z, 0f);
                    }
                }
                // 刃尖背面收口三角形：T 处 0 厚，端头横截面处满厚（刀背跟着收到尖点）
                if (rb.Cap != null && rb.Cap.Length >= 6)
                    TryAddTri(tris, rb.Cap[0], rb.Cap[1], 0f, rb.Cap[2], rb.Cap[3], 1f, rb.Cap[4], rb.Cap[5], 1f);
            }
            return tris;
        }

        private static bool TriOverlapsRect(in Tri t, float rx0, float rx1, float rz0, float rz1)
        {
            float tminx = Math.Min(t.Ax, Math.Min(t.Bx, t.Cx)), tmaxx = Math.Max(t.Ax, Math.Max(t.Bx, t.Cx));
            float tminz = Math.Min(t.Az, Math.Min(t.Bz, t.Cz)), tmaxz = Math.Max(t.Az, Math.Max(t.Bz, t.Cz));
            if (tmaxx < rx0 || tminx > rx1 || tmaxz < rz0 || tminz > rz1) return false;
            if (tmaxx - tminx < 1e-5f && tmaxz - tminz < 1e-5f) return false;
            if (!AxisSep(t.Bx - t.Ax, t.Bz - t.Az, in t, rx0, rx1, rz0, rz1)) return false;
            if (!AxisSep(t.Cx - t.Bx, t.Cz - t.Bz, in t, rx0, rx1, rz0, rz1)) return false;
            if (!AxisSep(t.Ax - t.Cx, t.Az - t.Cz, in t, rx0, rx1, rz0, rz1)) return false;
            return true;
        }

        private static bool AxisSep(float ex, float ez, in Tri t, float rx0, float rx1, float rz0, float rz1)
        {
            float ax = -ez, az = ex;
            if (ax * ax + az * az < 1e-12f) return true;
            float p1 = t.Ax * ax + t.Az * az, p2 = t.Bx * ax + t.Bz * az, p3 = t.Cx * ax + t.Cz * az;
            float tmin = Math.Min(p1, Math.Min(p2, p3)), tmax = Math.Max(p1, Math.Max(p2, p3));
            float q00 = rx0 * ax + rz0 * az, q10 = rx1 * ax + rz0 * az;
            float q01 = rx0 * ax + rz1 * az, q11 = rx1 * ax + rz1 * az;
            float r0 = Math.Min(Math.Min(q00, q10), Math.Min(q01, q11));
            float r1 = Math.Max(Math.Max(q00, q10), Math.Max(q01, q11));
            return tmax >= r0 - 0.01f && tmin <= r1 + 0.01f;
        }

        // ===================== 3. 折线修型边界（当墙用） =====================

        private static List<RefEdge> CollectRefEdges(List<WeaponRefine.CutRec> cuts)
        {
            var list = new List<RefEdge>(64);
            if (cuts == null) return list;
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

        private static bool KeptRef(List<WeaponRefine.CutRec> cuts, float x, float z)
        {
            if (cuts == null) return true;
            for (int k = 0; k < cuts.Count; k++)
                if (WeaponRefine.CutSignedDist(cuts[k], x, z) <= 0f) return false;
            return true;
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

        // ===================== 4. 列 → 凸多边形棱柱 =====================

        private sealed class Ctx
        {
            public List<Tri> Tris;
            public List<int> Cand;
            public List<WeaponRefine.CutRec> RefCuts;
            public List<RefEdge> RefEdges;
            public List<PlaneCut.Plane> CutPlanes;
            public List<FacePoly> Out;
            public float Thk4, Mid, Half, HBotMin, HTopMax;
            public float X0, X1, Z0, Z1;
        }

        private static float ZAt(in Seg s, float x)
        {
            float dx = s.Bx - s.Ax;
            if (Math.Abs(dx) < 1e-7f) return s.Az;
            return s.Az + (x - s.Ax) * (s.Bz - s.Az) / dx;
        }

        private static bool OnRefEdge(List<RefEdge> edges, float ax, float az, float bx, float bz)
        {
            float mx = (ax + bx) * 0.5f, mz = (az + bz) * 0.5f;
            for (int i = 0; i < edges.Count; i++)
            {
                RefEdge e = edges[i];
                float ex = e.Bx - e.Ax, ez = e.Bz - e.Az;
                float L2 = ex * ex + ez * ez;
                if (L2 < 1e-10f) continue;
                float ex1 = bx - ax, ez1 = bz - az;
                float l1 = (float)Math.Sqrt(ex1 * ex1 + ez1 * ez1);
                if (l1 < 1e-5f) continue;
                // 平行
                if (Math.Abs(ex * ez1 - ez * ex1) / (float)Math.Sqrt(L2) / l1 > 0.01f) continue;
                // 共线
                if (Math.Abs((mx - e.Ax) * ez - (mz - e.Az) * ex) / (float)Math.Sqrt(L2) > 2e-3f) continue;
                // 投影有重叠
                float t0 = ((ax - e.Ax) * ex + (az - e.Az) * ez) / L2;
                float t1 = ((bx - e.Ax) * ex + (bz - e.Az) * ez) / L2;
                float lo = Math.Min(t0, t1), hi = Math.Max(t0, t1);
                if (hi < -0.01f || lo > 1.01f || hi - lo < 1e-4f) continue;
                return true;
            }
            return false;
        }

        private static void PushPt(List<(float x, float z)> list, float x, float z)
        {
            if (list.Count > 0)
            {
                var l = list[list.Count - 1];
                float dx = l.x - x, dz = l.z - z;
                if (dx * dx + dz * dz < 1e-9f) return;
            }
            list.Add((x, z));
        }

        private static List<(float x, float z)> CleanPoly(List<(float x, float z)> poly)
        {
            // 去掉相邻重复 & 共线中间点
            var outp = new List<(float x, float z)>(poly.Count);
            for (int i = 0; i < poly.Count; i++) PushPt(outp, poly[i].x, poly[i].z);
            while (outp.Count > 1)
            {
                var f = outp[0]; var l = outp[outp.Count - 1];
                if ((f.x - l.x) * (f.x - l.x) + (f.z - l.z) * (f.z - l.z) < 1e-9f) outp.RemoveAt(outp.Count - 1);
                else break;
            }
            int guard = 0;
            while (outp.Count >= 3 && guard++ < 16)
            {
                bool removed = false;
                for (int i = 0; i < outp.Count && outp.Count >= 3; i++)
                {
                    var a = outp[(i + outp.Count - 1) % outp.Count];
                    var b = outp[i];
                    var c = outp[(i + 1) % outp.Count];
                    float ux = b.x - a.x, uz = b.z - a.z, wx = c.x - b.x, wz = c.z - b.z;
                    float cr = ux * wz - uz * wx;
                    float la = (float)Math.Sqrt(ux * ux + uz * uz), lb = (float)Math.Sqrt(wx * wx + wz * wz);
                    if (la < 1e-6f || lb < 1e-6f || (Math.Abs(cr) < 1e-5f * la * lb && ux * wx + uz * wz > 0f))
                    {
                        outp.RemoveAt(i);
                        removed = true;
                        break;
                    }
                }
                if (!removed) break;
            }
            return outp;
        }

        private static List<(float x, float z)> ClipPolyT(List<(float x, float z)> poly,
            float ta, float tz, float tc, float v, bool keepGreater)
        {
            var res = new List<(float x, float z)>(poly.Count + 2);
            int n = poly.Count;
            for (int i = 0; i < n; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % n];
                float sa = ta * a.x + tz * a.z + tc - v;
                float sb = ta * b.x + tz * b.z + tc - v;
                if (!keepGreater) { sa = -sa; sb = -sb; }
                bool ina = sa >= -1e-6f, inb = sb >= -1e-6f;
                if (ina) PushPt(res, a.x, a.z);
                if (ina != inb)
                {
                    float den = sa - sb;
                    if (Math.Abs(den) < 1e-12f) continue;
                    float u = sa / den;
                    if (u < 0f) u = 0f; else if (u > 1f) u = 1f;
                    PushPt(res, a.x + (b.x - a.x) * u, a.z + (b.z - a.z) * u);
                }
            }
            return CleanPoly(res);
        }

        private static bool PointInTri(in Tri t, float x, float z, out float tv)
        {
            float den = (t.Bx - t.Ax) * (t.Cz - t.Az) - (t.Bz - t.Az) * (t.Cx - t.Ax);
            float wB = ((x - t.Ax) * (t.Cz - t.Az) - (z - t.Az) * (t.Cx - t.Ax)) / den;
            float wC = ((t.Bx - t.Ax) * (z - t.Az) - (t.Bz - t.Az) * (x - t.Ax)) / den;
            float wA = 1f - wB - wC;
            if (wA < -1e-3f || wB < -1e-3f || wC < -1e-3f) { tv = 0f; return false; }
            tv = t.Tx * x + t.Tz * z + t.Tc;
            return true;
        }

        /// <summary>体素列（vx,vz）是否被任何坡面三角形压到（判定口径与 ColumnFaces 里的候选筛选完全一致）。</summary>
        public static bool ColHasTri(List<Tri> tris, int vx, int vz)
        {
            if (tris == null) return false;
            float X0 = vx * 4f, X1 = X0 + 4f, Z0 = vz * 4f, Z1 = Z0 + 4f;
            for (int i = 0; i < tris.Count; i++)
            {
                Tri t = tris[i];
                if (TriOverlapsRect(in t, X0 - 1e-2f, X1 + 1e-2f, Z0 - 1e-2f, Z1 + 1e-2f)) return true;
            }
            return false;
        }

        /// <summary>方格（vx,vz 体素列）内生成全部开刃多边形面（方块坐标）。</summary>
        public static List<FacePoly> ColumnFaces(List<Tri> tris, int vx, int vz, float thk4,
            float hBotMin, float hTopMax, List<WeaponRefine.CutRec> refCuts, List<PlaneCut.Plane> cutPlanes,
            out int cells)
        {
            cells = 0;
            var outp = new List<FacePoly>(64);
            if (tris == null || tris.Count == 0) return outp;
            float X0 = vx * 4f, X1 = X0 + 4f, Z0 = vz * 4f, Z1 = Z0 + 4f;

            var cand = new List<int>(16);
            for (int i = 0; i < tris.Count; i++)
            {
                Tri tt = tris[i];
                if (TriOverlapsRect(in tt, X0 - 1e-2f, X1 + 1e-2f, Z0 - 1e-2f, Z1 + 1e-2f)) cand.Add(i);
            }
            if (cand.Count == 0) return outp;

            var ctx = new Ctx
            {
                Tris = tris, Cand = cand, RefCuts = refCuts,
                RefEdges = CollectRefEdges(refCuts), CutPlanes = cutPlanes, Out = outp,
                Thk4 = thk4, Mid = thk4 * 0.5f, Half = thk4 * 0.5f,
                HBotMin = hBotMin, HTopMax = hTopMax, X0 = X0, X1 = X1, Z0 = Z0, Z1 = Z1
            };

            // 1) 断开点：三角形边 + 修型折线（裁到列方格内）
            var segs = new List<Seg>(64);
            for (int ci = 0; ci < cand.Count; ci++)
            {
                Tri t = tris[cand[ci]];
                AddClippedSeg(segs, t.Ax, t.Az, t.Bx, t.Bz, X0, X1, Z0, Z1);
                AddClippedSeg(segs, t.Bx, t.Bz, t.Cx, t.Cz, X0, X1, Z0, Z1);
                AddClippedSeg(segs, t.Cx, t.Cz, t.Ax, t.Az, X0, X1, Z0, Z1);
            }
            for (int i = 0; i < ctx.RefEdges.Count; i++)
            {
                RefEdge e = ctx.RefEdges[i];
                AddClippedSeg(segs, e.Ax, e.Az, e.Bx, e.Bz, X0, X1, Z0, Z1);
            }
            // 1b) 多片坡面重叠（两条刃线交叉/靠拢处、刃尖附近）：把"厚度相等 t_a = t_b"的直线也当断开线。
            //     重叠区取厚度最小（磨得最深）的那片；分界若不落在 t 相等的线上，相邻面片高度会错开一小阶 → 锯齿。
            for (int a = 0; a < cand.Count; a++)
            for (int b = a + 1; b < cand.Count; b++)
            {
                Tri pa = tris[cand[a]], pb = tris[cand[b]];
                float lx = pa.Tx - pb.Tx, lz = pa.Tz - pb.Tz, lc = pa.Tc - pb.Tc;
                float l2 = lx * lx + lz * lz;
                if (l2 < 1e-8f) continue;
                float p0x = -lc * lx / l2, p0z = -lc * lz / l2;
                float l1 = (float)Math.Sqrt(l2);
                float dirx = -lz / l1, dirz = lx / l1;
                if (!ClipLineParam(p0x, p0z, dirx, dirz, -200f, 200f, X0, X1, Z0, Z1, out float q0, out float q1)) continue;
                // 只留两片三角形真正重叠的那一段（避免无关的长分界线把整列切碎）
                if (!ClipSegToTri(p0x, p0z, dirx, dirz, in pa, ref q0, ref q1)) continue;
                if (!ClipSegToTri(p0x, p0z, dirx, dirz, in pb, ref q0, ref q1)) continue;
                if (q1 - q0 < 1e-3f) continue;
                AddClippedSeg(segs, p0x + dirx * q0, p0z + dirz * q0, p0x + dirx * q1, p0z + dirz * q1, X0, X1, Z0, Z1);
            }
            if (segs.Count == 0) return outp;

            // 2) x 断开点：片段端点 + 片段两两交点
            var xs = new List<float>(64) { X0, X1 };
            for (int i = 0; i < segs.Count; i++)
            {
                Seg s = segs[i];
                if (s.Ax > X0 + Eps && s.Ax < X1 - Eps) xs.Add(s.Ax);
                if (s.Bx > X0 + Eps && s.Bx < X1 - Eps) xs.Add(s.Bx);
            }
            for (int i = 0; i < segs.Count; i++)
            for (int j = i + 1; j < segs.Count; j++)
            {
                Seg a = segs[i], b = segs[j];
                float dax = a.Bx - a.Ax, daz = a.Bz - a.Az, dbx = b.Bx - b.Ax, dbz = b.Bz - b.Az;
                float den = dax * dbz - daz * dbx;
                if (Math.Abs(den) < 1e-8f) continue;
                float t = ((b.Ax - a.Ax) * dbz - (b.Az - a.Az) * dbx) / den;
                float u = ((b.Ax - a.Ax) * daz - (b.Az - a.Az) * dax) / den;
                if (t <= 1e-4f || t >= 1f - 1e-4f || u <= 1e-4f || u >= 1f - 1e-4f) continue;
                float xi = a.Ax + dax * t;
                if (xi > X0 + Eps && xi < X1 - Eps) xs.Add(xi);
            }
            xs.Sort();
            var xv = new List<float>(xs.Count);
            for (int i = 0; i < xs.Count; i++)
                if (xv.Count == 0 || xs[i] - xv[xv.Count - 1] > 2e-3f) xv.Add(xs[i]);
            if (xv.Count < 2) return outp;

            // 3) 逐竖条：按竖线中点处曲线的 z 排序 → 带 → 按覆盖三角形合并成梯形 → 交给 ProcessCell
            var curves = new List<(float z, int si)>(32);
            for (int si = 0; si + 1 < xv.Count; si++)
            {
                float xa = xv[si], xb = xv[si + 1];
                if (xb - xa < Eps) continue;
                float xm = (xa + xb) * 0.5f;
                curves.Clear();
                for (int i = 0; i < segs.Count; i++)
                {
                    Seg s = segs[i];
                    float mn = Math.Min(s.Ax, s.Bx), mx = Math.Max(s.Ax, s.Bx);
                    if (xm < mn - 1e-4f || xm > mx + 1e-4f) continue;
                    if (Math.Abs(s.Bx - s.Ax) < 1e-7f) continue;   // 竖直线段：它的 x 已是断开点
                    float z = ZAt(in s, xm);
                    if (z <= Z0 + Eps || z >= Z1 - Eps) continue;
                    curves.Add((z, i));
                }
                curves.Sort((p, q) => p.z.CompareTo(q.z));

                int runCls = -2;          // -2 = 还没有 run；-1 = 整带被磨掉
                int runLow = -1;          // 下边界：-1 = Z0；否则 curves 下标
                int runUp = -1;           // 上边界：-1 表示 Z1 前的占位；用 runUpEdge: -1=Z0, m=Z1, 其他=curves 下标
                int m = curves.Count;
                for (int bi = 0; bi <= m; bi++)
                {
                    float zlo = bi == 0 ? Z0 : curves[bi - 1].z;
                    float zhi = bi < m ? curves[bi].z : Z1;
                    if (zhi - zlo <= Eps)
                    {
                        // 零宽带：仍然要把它当作分类切换（两条重合线之间没有面积）
                        continue;
                    }
                    float zm = (zlo + zhi) * 0.5f;
                    int cls = Classify(ctx, xm, zm);
                    // 下边界：-1=Z0，否则 curves[bi-1].si；上边界：-1=Z1，否则 curves[bi].si
                    if (runCls == -2)
                    {
                        runCls = cls; runLow = bi == 0 ? -1 : curves[bi - 1].si; runUp = bi < m ? curves[bi].si : -1;
                    }
                    else if (cls == runCls)
                    {
                        runUp = bi < m ? curves[bi].si : -1;
                    }
                    else
                    {
                        if (runCls >= 0) FlushRun(ctx, segs, xa, xb, runLow, runUp, runCls, ref cells);
                        runCls = cls; runLow = bi == 0 ? -1 : curves[bi - 1].si; runUp = bi < m ? curves[bi].si : -1;
                    }
                }
                if (runCls >= 0) FlushRun(ctx, segs, xa, xb, runLow, runUp, runCls, ref cells);
            }
            return outp;
        }

        // 直线 P(t)=p+d*t 裁到三角形内部（凸裁剪），保留 [t0,t1]
        private static bool ClipSegToTri(float px, float pz, float dx, float dz, in Tri t, ref float t0, ref float t1)
        {
            float orient = (t.Bx - t.Ax) * (t.Cz - t.Az) - (t.Bz - t.Az) * (t.Cx - t.Ax);
            if (Math.Abs(orient) < 1e-9f) return false;
            float sgn = orient > 0f ? 1f : -1f;
            for (int e = 0; e < 3; e++)
            {
                float ex = e == 0 ? t.Ax : e == 1 ? t.Bx : t.Cx;
                float ez = e == 0 ? t.Az : e == 1 ? t.Bz : t.Cz;
                float fx = e == 0 ? t.Bx : e == 1 ? t.Cx : t.Ax;
                float fz = e == 0 ? t.Bz : e == 1 ? t.Cz : t.Az;
                float vx = fx - ex, vz = fz - ez;
                float c0 = sgn * (vx * (pz - ez) - vz * (px - ex));
                float cd = sgn * (vx * dz - vz * dx);
                if (Math.Abs(cd) < 1e-12f) { if (c0 < 1e-5f) return false; continue; }
                float tc = -c0 / cd;
                if (cd > 0f) { if (tc > t0) t0 = tc; }
                else { if (tc < t1) t1 = tc; }
                if (t0 > t1) return false;
            }
            return true;
        }

        private static void AddClippedSeg(List<Seg> segs,
            float ax, float az, float bx, float bz, float X0, float X1, float Z0, float Z1)
        {
            float dx = bx - ax, dz = bz - az;
            if (dx * dx + dz * dz < 1e-8f) return;
            if (!ClipLineParam(ax, az, dx, dz, 0f, 1f, X0, X1, Z0, Z1, out float t0, out float t1)) return;
            if (t1 - t0 < 1e-5f) return;
            float p0x = ax + dx * t0, p0z = az + dz * t0;
            float p1x = ax + dx * t1, p1z = az + dz * t1;
            if (p0x > p1x || (p0x == p1x && p0z > p1z))
            {
                float tx = p0x; p0x = p1x; p1x = tx;
                float tz = p0z; p0z = p1z; p1z = tz;
            }
            // 端点去重（相邻三角形共用边、同一条折线重复段）
            for (int i = 0; i < segs.Count; i++)
            {
                Seg o = segs[i];
                if (Math.Abs(o.Ax - p0x) < 1e-3f && Math.Abs(o.Az - p0z) < 1e-3f
                    && Math.Abs(o.Bx - p1x) < 1e-3f && Math.Abs(o.Bz - p1z) < 1e-3f) return;
            }
            segs.Add(new Seg { Ax = p0x, Az = p0z, Bx = p1x, Bz = p1z });
        }

        private static int Classify(Ctx ctx, float x, float z)
        {
            if (!KeptRef(ctx.RefCuts, x, z)) return -1;
            int best = BodyClass;
            float bestT = 2f;
            for (int ci = 0; ci < ctx.Cand.Count; ci++)
            {
                Tri t = ctx.Tris[ctx.Cand[ci]];
                if (!PointInTri(in t, x, z, out float tv)) continue;
                if (tv < bestT) { bestT = tv; best = ci; }
            }
            if (best == BodyClass)
            {
                // 料内、不在任何坡面三角形里：如果它紧贴某片坡面的刃口边（黄线）外侧，且按那片坡面外推厚度 t<0，
                // 那它就是黄线弦跟真实外轮廓之间剩下的薄片（弦切进料里留下的满厚窄条，侧看是一根竖着戳出来的刺）。
                // 归给这片坡面处理（外推 t<0 的部分在 ProcessCell 里会丢掉），不能按满厚出竖壁。
                float bestD2 = 0.5625f;      // 0.75 子格以内（再远就是跟这条刃口边无关的料）
                int pick = -1;
                for (int ci = 0; ci < ctx.Cand.Count; ci++)
                {
                    Tri t = ctx.Tris[ctx.Cand[ci]];
                    if (!t.EEdge) continue;
                    if (t.Tx * x + t.Tz * z + t.Tc >= 0f) continue;
                    float d2 = DistSegSq(x, z, t.Ex0, t.Ez0, t.Ex1, t.Ez1);
                    if (d2 < bestD2) { bestD2 = d2; pick = ci; }
                }
                if (pick >= 0) return pick;
            }
            return best;
        }

        private static void FlushRun(Ctx ctx, List<Seg> segs, float xa, float xb, int lowSeg, int upSeg, int cls, ref int cells)
        {
            // 梯形：下边界 lowSeg（-1=Z0）、上边界 upSeg（-1=Z1）；边界都是直线 → 在 [xa,xb] 上线性
            float loA = ctx.Z0, loB = ctx.Z0, hiA = ctx.Z1, hiB = ctx.Z1;
            if (lowSeg >= 0) { Seg s = segs[lowSeg]; loA = ZAt(in s, xa); loB = ZAt(in s, xb); }
            if (upSeg >= 0) { Seg s2 = segs[upSeg]; hiA = ZAt(in s2, xa); hiB = ZAt(in s2, xb); }
            if (loA < ctx.Z0) loA = ctx.Z0; if (loB < ctx.Z0) loB = ctx.Z0;
            if (loA > ctx.Z1) loA = ctx.Z1; if (loB > ctx.Z1) loB = ctx.Z1;
            if (hiA < ctx.Z0) hiA = ctx.Z0; if (hiB < ctx.Z0) hiB = ctx.Z0;
            if (hiA > ctx.Z1) hiA = ctx.Z1; if (hiB > ctx.Z1) hiB = ctx.Z1;
            if (loA > hiA) loA = hiA;
            if (loB > hiB) loB = hiB;
            if ((hiA - loA) <= Eps && (hiB - loB) <= Eps) return;
            var poly = new List<(float x, float z)>(4)
            {
                (xa, loA), (xb, loB), (xb, hiB), (xa, hiA)
            };
            ProcessCell(ctx, poly, cls, ref cells);
        }

        private static void ProcessCell(Ctx ctx, List<(float x, float z)> poly, int cls, ref int cells)
        {
            float ta, tz, tc;
            if (cls == BodyClass) { ta = 0f; tz = 0f; tc = 1f; }
            else
            {
                Tri tr = ctx.Tris[ctx.Cand[cls]];
                ta = tr.Tx; tz = tr.Tz; tc = tr.Tc;
            }
            float grad = (float)Math.Sqrt(ta * ta + tz * tz);
            float minT = float.MaxValue, maxT = float.MinValue;
            for (int i = 0; i < poly.Count; i++)
            {
                float tv = ta * poly[i].x + tz * poly[i].z + tc;
                if (tv < minT) minT = tv;
                if (tv > maxT) maxT = tv;
            }
            if (maxT < minT) return;
            float tCap = ctx.Half > 1e-5f ? (ctx.HTopMax - ctx.Mid) / ctx.Half : 2f;
            float tBot = ctx.Half > 1e-5f ? (ctx.Mid - ctx.HBotMin) / ctx.Half : 2f;
            float tZ1 = ctx.Half > 1e-5f ? (ctx.HBotMin - ctx.Mid) / ctx.Half : -2f;
            float tZ2 = ctx.Half > 1e-5f ? (ctx.Mid - ctx.HTopMax) / ctx.Half : -2f;

            if (maxT - minT < 1e-5f)
            {
                EmitPiece(ctx, poly, ta, tz, tc, grad, minT, ref cells);
                return;
            }
            var cuts = new List<float>(8) { minT, maxT };
            AddCut(cuts, 0f, minT, maxT);
            AddCut(cuts, tCap, minT, maxT);
            AddCut(cuts, tBot, minT, maxT);
            AddCut(cuts, tZ1, minT, maxT);
            AddCut(cuts, tZ2, minT, maxT);
            cuts.Sort();
            for (int i = 0; i + 1 < cuts.Count; i++)
            {
                float lo = cuts[i], hi = cuts[i + 1];
                if (hi - lo < 1e-5f) continue;
                var p2 = ClipPolyT(poly, ta, tz, tc, lo, true);
                if (p2.Count < 3) continue;
                p2 = ClipPolyT(p2, ta, tz, tc, hi, false);
                if (p2.Count < 3) continue;
                EmitPiece(ctx, p2, ta, tz, tc, grad, (lo + hi) * 0.5f, ref cells);
            }
        }

        private static void AddCut(List<float> cuts, float v, float minT, float maxT)
        {
            if (v > minT + 1e-5f && v < maxT - 1e-5f) cuts.Add(v);
        }

        private static void EmitPiece(Ctx ctx, List<(float x, float z)> p2, float ta, float tz, float tc,
            float grad, float tMid, ref int cells)
        {
            if (p2.Count < 3) return;
            float cx = 0f, cz = 0f;
            for (int i = 0; i < p2.Count; i++) { cx += p2[i].x; cz += p2[i].z; }
            cx /= p2.Count; cz /= p2.Count;
            float tC = ta * cx + tz * cz + tc;
            bool topRaw = ctx.Mid + ctx.Half * tC < ctx.HTopMax - 1e-4f;
            bool botRaw = ctx.Mid - ctx.Half * tC > ctx.HBotMin + 1e-4f;
            bool edgeTop = topRaw && grad > 1e-4f;
            bool edgeBot = botRaw && grad > 1e-4f;

            int n = p2.Count;
            var top = new float[n];
            var bot = new float[n];
            float maxThk = 0f;
            for (int i = 0; i < n; i++)
            {
                float tv = ta * p2[i].x + tz * p2[i].z + tc;
                float tvTop = ctx.Mid + ctx.Half * tv;
                float tvBot = ctx.Mid - ctx.Half * tv;
                if (tvTop > ctx.HTopMax) tvTop = ctx.HTopMax;
                if (tvBot < ctx.HBotMin) tvBot = ctx.HBotMin;
                top[i] = tvTop; bot[i] = tvBot;
                float d = tvTop - tvBot;
                if (d > maxThk) maxThk = d;
            }
            if (maxThk <= 1e-4f) return;

            const float inv = 1f / 64f;
            var faces = new List<FacePoly>(6);

            // 顶面 / 底面
            List<V3> topVs = null, botVs = null;
            float topNx = 0f, topNy = 1f, topNz = 0f, botNx = 0f, botNy = -1f, botNz = 0f;
            if (maxThk > 1e-4f)
            {
                topVs = new List<V3>(n);
                botVs = new List<V3>(n);
                for (int i = 0; i < n; i++)
                {
                    topVs.Add(new V3(p2[i].x * inv, 0.625f + top[i] * inv, p2[i].z * inv));
                    botVs.Add(new V3(p2[i].x * inv, 0.625f + bot[i] * inv, p2[i].z * inv));
                }
                Normal3(topVs, 1f, out topNx, out topNy, out topNz);
                Normal3(botVs, -1f, out botNx, out botNy, out botNz);
                // 逐顶点平滑法线（Gouraud）：坡面在站点之间 / 四边形对角线上的折痕不再一格一格地跳明暗
                var topVn = new float[n * 3];
                var botVn = new float[n * 3];
                for (int i = 0; i < n; i++)
                {
                    float tOwn = ta * p2[i].x + tz * p2[i].z + tc;
                    SmoothNormal(ctx.Tris, ctx.Half, p2[i].x, p2[i].z, true, tOwn, ta, tz, out float snx, out float sny, out float snz);
                    topVn[i * 3] = snx; topVn[i * 3 + 1] = sny; topVn[i * 3 + 2] = snz;
                    SmoothNormal(ctx.Tris, ctx.Half, p2[i].x, p2[i].z, false, tOwn, ta, tz, out float bnx, out float bny, out float bnz);
                    botVn[i * 3] = bnx; botVn[i * 3 + 1] = bny; botVn[i * 3 + 2] = bnz;
                }
                if (topNy > 1e-3f || Math.Abs(topNy) > 1e-4f)
                    faces.Add(new FacePoly { Verts = topVs, Nx = topNx, Ny = topNy, Nz = topNz, IsCap = edgeTop, VN = topVn });
                if (Math.Abs(botNy) > 1e-4f)
                    faces.Add(new FacePoly { Verts = botVs, Nx = botNx, Ny = botNy, Nz = botNz, IsCap = edgeBot, VN = botVn });
            }

            // 侧壁：只在列方格边界、或修型折线边界（邻居被磨掉）上出
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                float ax = p2[i].x, az = p2[i].z, bx = p2[j].x, bz = p2[j].z;
                float dx = bx - ax, dz = bz - az;
                float L = (float)Math.Sqrt(dx * dx + dz * dz);
                if (L < 1e-4f) continue;
                float mx = (ax + bx) * 0.5f, mz = (az + bz) * 0.5f;
                bool onSq = (Math.Abs(ax - ctx.X0) < 2e-3f && Math.Abs(bx - ctx.X0) < 2e-3f)
                         || (Math.Abs(ax - ctx.X1) < 2e-3f && Math.Abs(bx - ctx.X1) < 2e-3f)
                         || (Math.Abs(az - ctx.Z0) < 2e-3f && Math.Abs(bz - ctx.Z0) < 2e-3f)
                         || (Math.Abs(az - ctx.Z1) < 2e-3f && Math.Abs(bz - ctx.Z1) < 2e-3f);
                // 外法线（朝多边形外侧）
                float nx0 = dz / L, nz0 = -dx / L;
                if ((mx - cx) * nx0 + (mz - cz) * nz0 < 0f) { nx0 = -nx0; nz0 = -nz0; }
                if (!onSq)
                {
                    if (ctx.RefEdges.Count == 0) continue;
                    if (!OnRefEdge(ctx.RefEdges, ax, az, bx, bz)) continue;
                    if (KeptRef(ctx.RefCuts, mx + nx0 * 0.08f, mz + nz0 * 0.08f)) continue;
                }
                if (top[i] - bot[i] < 1e-4f && top[j] - bot[j] < 1e-4f) continue;   // 两端都收成 0 厚
                var wv = new List<V3>(4)
                {
                    new V3(ax * inv, 0.625f + bot[i] * inv, az * inv),
                    new V3(bx * inv, 0.625f + bot[j] * inv, bz * inv),
                    new V3(bx * inv, 0.625f + top[j] * inv, bz * inv),
                    new V3(ax * inv, 0.625f + top[i] * inv, az * inv)
                };
                var wf = new FacePoly { Verts = wv, Nx = nx0, Ny = 0f, Nz = nz0, IsCap = false };
                faces.Add(wf);
            }
            if (faces.Count == 0) return;
            cells++;

            // 裁切平面（精修单段刀 / 修型线处理后的竖向切面 / 刀柄口平面）
            float cbx = cx * inv, cbz = cz * inv;
            if (ctx.CutPlanes != null)
            {
                for (int k = 0; k < ctx.CutPlanes.Count; k++)
                {
                    PlaneCut.Plane pl = ctx.CutPlanes[k];
                    if (!pl.AppliesAt(cbx, cbz)) continue;
                    faces = PlaneClip.ClipPolyhedron(faces, pl);
                    if (faces == null || faces.Count == 0) return;
                }
            }

            for (int fi = 0; fi < faces.Count; fi++)
            {
                FacePoly f = faces[fi];
                if (f.Verts == null || f.Verts.Count < 3) continue;
                float fl = (float)Math.Sqrt(f.Nx * f.Nx + f.Ny * f.Ny + f.Nz * f.Nz);
                if (fl < 1e-6f) continue;
                float fnx = f.Nx / fl, fny = f.Ny / fl, fnz = f.Nz / fl;
                bool edge = false;
                if (edgeTop && fny > 0f && fnx * topNx + fny * topNy + fnz * topNz > 0.999f) edge = true;
                else if (edgeBot && fny < 0f && fnx * botNx + fny * botNy + fnz * botNz > 0.999f) edge = true;
                f.Nx = fnx; f.Ny = fny; f.Nz = fnz;
                f.IsCap = edge;   // 复用 IsCap 字段标记“这是刃面（用刃口贴图）”
                ctx.Out.Add(f);
            }
        }

        /// <summary>
        /// 坡面在 (x,z) 处的平滑法线：只把「厚度几乎相等（同一位置、同一高度）」的相邻坡面片法线平均——
        ///   同一个坡面片内部（或相邻站点共享边）两边拿到同一法线，明暗连续过渡，消除逐段折面的台阶感；
        ///   明显更厚/更薄的面片（重叠区的另一条刃线坡面）不参与，脊线保持清楚。
        ///   坡面高度 y_sub = Mid ± Half·t，方块坐标 x_block = x_sub/64 → dy/dx_block = ±Half·tx。
        ///   顶面法线 (−Half·tx, 1, −Half·tz)，底面 (−Half·tx, −1, −Half·tz)。
        /// </summary>
        private const float SmoothTolT = 0.02f;   // 厚度差容差（t 单位）
        private const float SmoothMinDot = 0.94f; // 只平均坡度接近的邻片（约 ±20°），脊线两侧大角度折面保持清楚、不互相污染   // 厚度差容差（t 单位）

        private static void SmoothNormal(List<Tri> tris, float half, float x, float z, bool top,
            float tOwn, float ownTx, float ownTz, out float nx, out float ny, out float nz)
        {
            float ay0 = top ? 1f : -1f;
            float ox = -half * ownTx, oz = -half * ownTz;
            float oLen = (float)Math.Sqrt(ox * ox + 1f + oz * oz);
            float odx = ox / oLen, ody = ay0 / oLen, odz = oz / oLen;   // 本面片自己的单位法线
            float ax = 0f, ay = 0f, az = 0f;
            bool any = false;
            if (tris != null)
            {
                for (int i = 0; i < tris.Count; i++)
                {
                    Tri t = tris[i];
                    if (!PointInTri(in t, x, z, out float tv)) continue;
                    if (Math.Abs(tv - tOwn) > SmoothTolT) continue;
                    float tx = -half * t.Tx, tz = -half * t.Tz;
                    float tl = (float)Math.Sqrt(tx * tx + 1f + tz * tz);
                    float dot = (tx * odx + ay0 * ody + tz * odz) / tl;
                    if (dot < SmoothMinDot) continue;   // 折角太大的邻片（另一条刃线/尖端扇形）不参与
                    ax += tx; ay += ay0; az += tz;
                    any = true;
                }
            }
            if (!any) { nx = odx; ny = ody; nz = odz; return; }
            float len = (float)Math.Sqrt(ax * ax + ay * ay + az * az);
            if (len < 1e-6f || float.IsNaN(len)) { nx = odx; ny = ody; nz = odz; return; }
            nx = ax / len; ny = ay / len; nz = az / len;
        }
        /// <summary>包络厚度场：所有覆盖 (x,z) 的坡面三角形里最小的 t；都不覆盖时返回 fallback。</summary>
        private static float FieldAt(List<Tri> tris, float x, float z, float fallback)
        {
            float best = float.PositiveInfinity;
            if (tris != null)
            {
                for (int i = 0; i < tris.Count; i++)
                {
                    Tri t = tris[i];
                    if (!PointInTri(in t, x, z, out float tv)) continue;
                    if (tv < best) best = tv;
                }
            }
            return float.IsInfinity(best) ? fallback : best;
        }
        private static void Normal3(List<V3> vs, float wantY, out float nx, out float ny, out float nz)
        {
            // Newell 法求多边形法线（对非严格平面/共线点更稳）
            nx = 0f; ny = 0f; nz = 0f;
            int n = vs.Count;
            for (int i = 0; i < n; i++)
            {
                V3 a = vs[i], b = vs[(i + 1) % n];
                nx += (a.Y - b.Y) * (a.Z + b.Z);
                ny += (a.Z - b.Z) * (a.X + b.X);
                nz += (a.X - b.X) * (a.Y + b.Y);
            }
            float len = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len < 1e-9f) { nx = 0f; ny = wantY; nz = 0f; return; }
            nx /= len; ny /= len; nz /= len;
            if (ny * wantY < 0f) { nx = -nx; ny = -ny; nz = -nz; }
        }
    }
}