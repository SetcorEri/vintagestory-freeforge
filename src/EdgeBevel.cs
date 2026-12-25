using System;
using System.Collections.Generic;
using Vintagestory.API.Common;

namespace Freeforge
{
    /// <summary>
    /// 刃口斜面：玩家两点的刃线 + 刀尖过渡线 + 刃侧。
    /// 刃线（最厚处）沿外法线平移同一个宽度得到与它平行的刃边缘线（最薄处），
    /// 两条平行线确定上下两张坡面平面，交给 PlaneCut / PlaneClip 裁掉多余体素。
    /// 所有坐标都是打包后的 1/4 体素子格（1 格 = 1/64 方块）。
    /// </summary>
    public static class EdgeBevel
    {
        public const float StepSub = 0.25f;
        public const float MaxWidthSub = 240f;

        public struct Line
        {
            public bool Valid;
            public float X0, Z0, Dx, Dz, Len;
            public float Nx, Nz;       // 选中侧的外法线（子格坐标，单位向量）
        }

        public delegate bool SolidFn(float xSub, float zSub);

        public static Line MakeLine(float[] pts, int side)
        {
            var ln = new Line();
            if (pts == null || pts.Length < 4 || side == 0) return ln;
            float x0 = pts[0], z0 = pts[1], x1 = pts[2], z1 = pts[3];
            float dx = x1 - x0, dz = z1 - z0;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-3f || float.IsNaN(len) || float.IsInfinity(len)) return ln;
            dx /= len; dz /= len;
            ln.Valid = true;
            ln.X0 = x0; ln.Z0 = z0;
            ln.Dx = dx; ln.Dz = dz;
            ln.Len = len;
            // PolySide = dx*(z-z0) - dz*(x-x0) = dot((-dz,dx), p-p0)
            if (side > 0) { ln.Nx = -dz; ln.Nz = dx; }
            else { ln.Nx = dz; ln.Nz = -dx; }
            return ln;
        }

        public struct EdgePlan
        {
            public bool Valid;
            public Line MainLn;      // 主体刃线
            public Line TipLn;       // 刀尖刃线：过渡线（刀尖新轮廓）向内平行偏移一个刃面宽度
            public Line TipEdge;     // 刀尖过渡线本身（刀尖新轮廓 / 刃口，外法线朝外）
            public bool HasTip;
            public float Width;      // 统一刃面宽度（子格）：刃线到刃边缘线的垂直距离
            public float MainTMin, MainTMax;   // 主体段纵向生效范围
            public float TipTMin, TipTMax;     // 刀尖段纵向生效范围（没有轮廓裁切时的回退：直接用画出来的过渡线）
            public float[] TipSegs;            // 刀尖刃口真实外轮廓（多条裁切拼出来的折线弧）：每 6 个数 x0,z0,x1,z1 + 外法线 nx,nz
            public float[][] TipFans;          // 每段衔接处（主体刃边缘线→第一段、相邻两段之间）的圆弧小平面：
                                               // 每组 [圆心x, 圆心z, 门限半径, 然后每 6 个数一条弦 x0,z0,x1,z1,外法线nx,nz]
            // 多条折线衔接（同一条折线拆出来的各段共用统一宽度 w）：
            public bool HasThin;                           // 刃口线（最薄处）起点由外部按拐角斜接算好
            public float ThinX0, ThinZ0, ThinX1, ThinZ1;   // 本段刃口线两端点（子格）
            public bool HasMiterLo, HasMiterHi;            // 起点/终点拐角的斜接分界（半平面约束）
            public float MLx, MLz, MLgx, MLgz;             // (p - ML)·g >= 0 才属于本段
            public float MHx, MHz, MHgx, MHgz;             // (p - MH)·g <= 0 才属于本段
        }

        public static Line MakeSegment(float x0, float z0, float x1, float z1, int side)
        {
            return MakeLine(new[] { x0, z0, x1, z1 }, side);
        }

        public static Line FromStack(ItemStack stack,
            byte[,,] voxels, WeaponGeometry.Packed p)
        {
            if (stack?.Attributes == null || !p.Valid) return default;
            // 开刃提交后先只是记录，淬火后在砂轮上打磨过才会显示开刃模型
            if (!WeaponRefine.EdgeVisible(stack)) return default;
            int side = WeaponRefine.LoadEdgeSide(stack);
            if (side == 0) return default;
            // 刃线是按原始体素包围盒存的，必须拿原始体素读，不能用打包数组
            byte[,,] raw = WeaponMeshBuilder.VoxelsOf(stack);
            if (raw == null) return default;
            List<float[]> edges = WeaponRefine.LoadEdges(stack, raw, p);
            for (int i = 0; i < edges.Count; i++)
            {
                Line ln = MakeLine(edges[i], side);
                if (ln.Valid) return ln;
            }
            return default;
        }

        /// <summary>沿刃线法线方向量出该纵向位置到外轮廓的距离（子格）。</summary>
        public static float FindDMax(in Line ln, float t, SolidFn solid)
        {
            if (!ln.Valid || solid == null) return 0f;
            if (t < 0f) t = 0f; else if (t > ln.Len) t = ln.Len;
            float bx = ln.X0 + ln.Dx * t;
            float bz = ln.Z0 + ln.Dz * t;
            // 起点不在料里（画到轮廓外）时不能去远处找料，否则会把别处料算成这里的宽度
            if (!solid(bx, bz)) return 0f;
            float last = -1f;
            bool any = false;
            for (float d = 0f; d <= MaxWidthSub; d += StepSub)
            {
                bool s = solid(bx + ln.Nx * d, bz + ln.Nz * d);
                if (s) { any = true; last = d; }
                else if (any && d > last + 1.0f) break;
            }
            return any ? last + StepSub * 0.5f : 0f;
        }

        /// <summary>从某点沿任意方向量到外轮廓的局部距离（子格）。</summary>
        public static float FindDMaxDir(float x0, float z0, float nx, float nz, SolidFn solid)
        {
            if (solid == null) return 0f;
            if (!solid(x0, z0)) return 0f;
            float last = -1f;
            bool any = false;
            for (float d = 0f; d <= MaxWidthSub; d += StepSub)
            {
                bool s = solid(x0 + nx * d, z0 + nz * d);
                if (s) { any = true; last = d; }
                else if (any && d > last + 1.0f) break;
            }
            return any ? last + StepSub * 0.5f : 0f;
        }

        /// <summary>
        /// 整条刃线只用一个统一刃口宽度：刃边缘线取刃线的平行线，刃面才是均匀的直坡面。
        /// 取沿刃线各处到外轮廓距离的最小值，保证刃边缘线整条都落在料内，
        /// 研磨平面能把超出这条线的轮廓余料切干净，亮出的刃面边缘就是一条与刃线平行的直线。
        /// 两端各留一小段不参与取值，避免刃线端点刚好压在轮廓上把整条刃口压没。
        /// </summary>
        public static float ComputeWidth(in Line ln, SolidFn solid)
        {
            if (!ln.Valid || solid == null) return 0f;
            float margin = Math.Min(6f, ln.Len * 0.08f);
            float span = ln.Len - margin * 2f;
            if (span < 1f) { margin = 0f; span = ln.Len; }
            int n = (int)Math.Ceiling(span * 2f);
            if (n < 8) n = 8;
            if (n > 512) n = 512;
            float min = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                float t = margin + (i + 0.5f) / n * span;
                float w = FindDMax(ln, t, solid);
                if (w <= 0.5f) continue;   // 不在料里或贴边擦过的采样不算
                if (w < min) min = w;
            }
            return min < float.MaxValue ? min : 0f;
        }

        public static EdgePlan BuildPlan(in Line baseLn, float baseWidth, float[] tipPts,
            SolidFn solid, float minX, float minZ, float maxX, float maxZ,
            List<PlaneCut.Plane> cutPlanes = null)
        {
            var plan = new EdgePlan
            {
                MainLn = baseLn,
                MainTMin = 0f,
                MainTMax = baseLn.Len,
                TipTMin = 0f,
                TipTMax = 0f,
                Width = baseWidth
            };
            if (!baseLn.Valid || baseWidth <= 0.05f || solid == null) return plan;
            plan.Valid = true;
            if (tipPts == null || tipPts.Length < 4) return plan;

            float x0 = tipPts[0], z0 = tipPts[1], x1 = tipPts[2], z1 = tipPts[3];
            float dx = x1 - x0, dz = z1 - z0;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 1f || float.IsNaN(len) || float.IsInfinity(len)) return plan;

            // 有一端靠近主体刃线时吸收到主体刃线上，作为折角顶点 J
            float d0 = DistToLineSegment(baseLn, x0, z0);
            float d1 = DistToLineSegment(baseLn, x1, z1);
            const float snapTol = 6f;
            bool snap0 = d0 <= snapTol * snapTol;
            bool snap1 = d1 <= snapTol * snapTol;
            float jx, jz, fx, fz;
            if (snap0)
            {
                ClosestOnSegment(baseLn, x0, z0, out jx, out jz);
                fx = x1; fz = z1;
            }
            else if (snap1)
            {
                ClosestOnSegment(baseLn, x1, z1, out jx, out jz);
                fx = x0; fz = z0;
            }
            else return plan;

            float tdx = fx - jx, tdz = fz - jz;
            float tlen = (float)Math.Sqrt(tdx * tdx + tdz * tdz);
            if (tlen < 1f) return plan;
            tdx /= tlen; tdz /= tlen;

            // 折线外法线：取远离刀身质心的一侧
            float nxA = -tdz, nzA = tdx;
            bool plusSide;
            float ccx = 0f, ccz = 0f;
            int cn = 0;
            for (float z = minZ + 0.5f; z < maxZ; z += 1f)
            for (float x = minX + 0.5f; x < maxX; x += 1f)
            {
                if (!solid(x, z)) continue;
                ccx += x; ccz += z; cn++;
            }
            if (cn > 1)
            {
                float mx = (jx + fx) * 0.5f, mz = (jz + fz) * 0.5f;
                float vx = mx - ccx / cn, vz = mz - ccz / cn;
                float vl = (float)Math.Sqrt(vx * vx + vz * vz);
                if (vl > 1e-3f)
                {
                    vx /= vl; vz /= vl;
                    plusSide = vx * nxA + vz * nzA > 0f;
                }
                else plusSide = true;
            }
            else plusSide = true;

            Line tipLn = MakeSegment(jx, jz, fx, fz, plusSide ? 1 : -1);
            if (!tipLn.Valid) return plan;

            float joinT = (jx - baseLn.X0) * baseLn.Dx + (jz - baseLn.Z0) * baseLn.Dz;
            if (joinT < 0f) joinT = 0f; else if (joinT > baseLn.Len) joinT = baseLn.Len;

            // 刀尖过渡线画的是刀尖这段的刃口（刃面外缘 / 刀尖轮廓）：
            // 刀尖就收在这条线上，刃面边缘与刃线平行（同一刃面宽度的平行线），
            // 所以刀尖段的刃线要从这条线沿内法线缩进一个刃面宽度，刃面是两条平行线之间的等宽带；
            // 不能拿过渡线本身当刃线再往外扩——那样会把整个刀尖角一刀切平成一大块斜面，刃尖就没了。
            float iw = Math.Max(0.1f, baseWidth);
            Line tipCrease = tipLn;
            tipCrease.X0 = tipLn.X0 - tipLn.Nx * iw;
            tipCrease.Z0 = tipLn.Z0 - tipLn.Nz * iw;
            if (!tipCrease.Valid) return plan;

            // 刀尖外轮廓可能不是一刀切出来的：为了近似圆弧，玩家会用好几刀拼出折线弧（ffCutHist 里有多条裁切），
            // 所以不能拿玩家画的那一条过渡线当刃口——它和真实外形对不上。
            // 这里用「料坯矩形 ∩ 各个竖直裁切平面」把刀尖附近真实外轮廓精确求成凸多边形，
            // 挑出刃口那一侧的轮廓段，逐段按同一套「刃口线 + 向内平移一个刃面宽度」生成解析坡面，
            // 段与段之间（以及主体刃边缘线到第一段之间）的折角用一小圈圆弧弦磨圆，不会有硬棱和多出来的几何面；
            // 本来就没有轮廓裁切（或裁切和体素对不上）时，回退到画出来的那条过渡线。
            plan.MainTMin = 0f; plan.MainTMax = baseLn.Len;
            if (joinT <= baseLn.Len * 0.5f) plan.MainTMin = float.NegativeInfinity;  // 折角在起点一侧
            else plan.MainTMax = float.PositiveInfinity;                            // 折角在终点一侧
            plan.TipLn = tipCrease;
            plan.TipEdge = tipLn;
            plan.TipTMin = float.NegativeInfinity;
            plan.TipTMax = tlen;
            plan.HasTip = true;

            // 整块料坯矩形 ∩ 各个裁切平面 = 外轮廓凸多边形。
            // 料坯如果是整矩形、刀尖圆弧靠多刀裁切拼出来的，这里得到的就是精确外形；
            // 只在刀尖附近（画出来的过渡线周围）验证轮廓边是否和实体一致，别处（比如刀身/柄部体素本来就不是矩形）不参与。
            float reach = Math.Max(14f, plan.Width * 4f + 4f);
            float vx0 = Math.Min(x0, x1) - reach, vz0 = Math.Min(z0, z1) - reach;
            float vx1 = Math.Max(x0, x1) + reach, vz1 = Math.Max(z0, z1) + reach;
            List<Line> outline = null;
            if (cutPlanes != null && cutPlanes.Count > 0)
                outline = OutlineFromPlanes(solid, minX, minZ, maxX, maxZ, cutPlanes, vx0, vz0, vx1, vz1);
            if (outline != null && outline.Count >= 3)
            {
                // 主体刃口（与主体刃线平行的那条外轮廓）一侧往前数、连续的几段就是刀尖的刃口（从折角数向刀尖）
                int n = outline.Count;
                int mainIdx = -1;
                float bestDot = 0.9f;
                for (int i = 0; i < n; i++)
                {
                    float d = outline[i].Nx * baseLn.Nx + outline[i].Nz * baseLn.Nz;
                    if (d > bestDot) { bestDot = d; mainIdx = i; }
                }
                var chosen = new List<Line>();
                if (mainIdx >= 0)
                {
                    for (int k = 1; k < n; k++)
                    {
                        Line e = outline[(mainIdx - k + n * 2) % n];
                        float d = e.Nx * baseLn.Nx + e.Nz * baseLn.Nz;
                        bool bevelSide = d > 0.45f && d < 0.9995f && e.Len > 0.4f;
                        if (bevelSide) chosen.Add(e);
                        else if (chosen.Count > 0) break;
                    }
                }
                if (chosen.Count > 0)
                {
                    plan.TipSegs = new float[chosen.Count * 6];
                    for (int i = 0; i < chosen.Count; i++)
                    {
                        Line e = chosen[i];
                        plan.TipSegs[i * 6] = e.X0;
                        plan.TipSegs[i * 6 + 1] = e.Z0;
                        plan.TipSegs[i * 6 + 2] = e.X0 + e.Dx * e.Len;
                        plan.TipSegs[i * 6 + 3] = e.Z0 + e.Dz * e.Len;
                        plan.TipSegs[i * 6 + 4] = e.Nx;
                        plan.TipSegs[i * 6 + 5] = e.Nz;
                    }
                    // 折角圆弧：半径取刃面宽度，弦数按转角大小取（每 6° 一条弦）
                    float rc = plan.Width;
                    var fans = new List<float[]>();
                    Line mainThin = OffsetLine(baseLn, plan.Width);
                    AddFan(fans, mainThin, chosen[0], rc);
                    for (int i = 1; i < chosen.Count; i++) AddFan(fans, chosen[i - 1], chosen[i], rc);
                    if (fans.Count > 0) plan.TipFans = fans.ToArray();
                }
            }
            return plan;
        }

/// <summary>
        /// 由料坯矩形 + 若干竖直裁切平面（刀口历史）精确求出刀尖附近的外轮廓凸多边形（逆时针），每条边给出外法线。
        /// 求完拿实体函数验证一遍（每条边内侧在料里、外侧不在料里），对不上就返回 null 走回退逻辑。
        /// </summary>
        private static List<Line> OutlineFromPlanes(SolidFn solid, float minX, float minZ, float maxX, float maxZ,
            List<PlaneCut.Plane> planes, float vx0, float vz0, float vx1, float vz1)
        {
            float rx0 = minX, rz0 = minZ, rx1 = maxX, rz1 = maxZ;
            if (rx1 - rx0 < 1f || rz1 - rz0 < 1f) return null;
            var poly = new List<float[]>
            {
                new float[] { rx0, rz0 }, new float[] { rx1, rz0 },
                new float[] { rx1, rz1 }, new float[] { rx0, rz1 }
            };
            for (int pi = 0; pi < planes.Count && poly.Count > 0; pi++)
                poly = ClipPoly(poly, planes[pi]);
            if (poly.Count < 3) return null;
            // 去重 + 定朝向（逆时针，面积 > 0）
            var pts = new List<float[]>();
            for (int i = 0; i < poly.Count; i++)
            {
                float[] p = poly[i];
                if (pts.Count > 0)
                {
                    float[] q = pts[pts.Count - 1];
                    if (Math.Abs(p[0] - q[0]) < 0.02f && Math.Abs(p[1] - q[1]) < 0.02f) continue;
                }
                pts.Add(p);
            }
            if (pts.Count > 1)
            {
                float[] f = pts[0], l = pts[pts.Count - 1];
                if (Math.Abs(f[0] - l[0]) < 0.02f && Math.Abs(f[1] - l[1]) < 0.02f) pts.RemoveAt(pts.Count - 1);
            }
            int pn = pts.Count;
            if (pn < 3) return null;
            double area = 0;
            for (int i = 0; i < pn; i++)
            {
                float[] a = pts[i], b = pts[(i + 1) % pn];
                area += (double)a[0] * b[1] - (double)b[0] * a[1];
            }
            if (area < 0) { pts.Reverse(); area = -area; }
            if (area < 4.0) return null;

            var result = new List<Line>(pn);
            for (int i = 0; i < pn; i++)
            {
                float[] a = pts[i], b = pts[(i + 1) % pn];
                float ex = b[0] - a[0], ez = b[1] - a[1];
                float el = (float)Math.Sqrt(ex * ex + ez * ez);
                if (el < 0.05f) continue;
                float dx = ex / el, dz = ez / el;
                float nx = dz, nz = -dx;   // 逆时针多边形：外法线 = (dz, -dx)
                if (el > 0.3f)
                {
                    float mx = (a[0] + b[0]) * 0.5f, mz = (a[1] + b[1]) * 0.5f;
                    bool inWindow = mx >= vx0 && mx <= vx1 && mz >= vz0 && mz <= vz1;
                    if (solid != null && inWindow)
                    {
                        if (!solid(mx - nx * 0.35f, mz - nz * 0.35f)) return null;
                        if (solid(mx + nx * 0.35f, mz + nz * 0.35f)) return null;
                    }
                }
                result.Add(new Line
                {
                    Valid = true,
                    X0 = a[0], Z0 = a[1], Dx = dx, Dz = dz, Len = el,
                    Nx = nx, Nz = nz
                });
            }
            return result;
        }

        /// <summary>凸多边形按竖直平面裁切（保留 Signed >= 0 一侧，Sutherland-Hodgman）。</summary>
        private static List<float[]> ClipPoly(List<float[]> poly, PlaneCut.Plane pl)
        {
            var outp = new List<float[]>();
            int n = poly.Count;
            for (int i = 0; i < n; i++)
            {
                float[] a = poly[i], b = poly[(i + 1) % n];
                float sa = pl.Signed(a[0], 0f, a[1]);
                float sb = pl.Signed(b[0], 0f, b[1]);
                bool ina = sa >= -1e-4f, inb = sb >= -1e-4f;
                if (ina) outp.Add(a);
                if (ina != inb)
                {
                    float den = sa - sb;
                    if (Math.Abs(den) < 1e-9f) continue;
                    float t = sa / den;
                    outp.Add(new float[] { a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t });
                }
            }
            return outp;
        }


        /// <summary>
        /// 两条相邻刃边缘线（thin 线）交接处的圆弧化：圆心对两条线距离都是 rc，圆弧拆成若干弦平面
        /// （每 6° 一条弦），这样刃面宽度处处相等、刃面朝向连续变化，不会留下硬棱/三角面。
        /// </summary>
        private static void AddFan(List<float[]> fans, in Line la, in Line lb, float rc)
        {
            if (fans == null || !la.Valid || !lb.Valid || rc <= 0.05f) return;
            double dv = (double)la.Dx * lb.Dz - (double)la.Dz * lb.Dx;
            if (Math.Abs(dv) < 1e-4) return;
            double t = ((lb.X0 - la.X0) * (double)lb.Dz - (lb.Z0 - la.Z0) * (double)lb.Dx) / dv;
            float vx = la.X0 + la.Dx * (float)t, vz = la.Z0 + la.Dz * (float)t;
            float dot = la.Nx * lb.Nx + la.Nz * lb.Nz;
            if (dot < 0.5f) return;   // 转角超过 60° 的尖角不磨圆（刀尖本身要尖）
            float bx = la.Nx + lb.Nx, bz = la.Nz + lb.Nz;
            float bl = (float)Math.Sqrt(bx * bx + bz * bz);
            if (bl < 1e-4f) return;
            bx /= bl; bz /= bl;
            float cosHalf = la.Nx * bx + la.Nz * bz;
            if (cosHalf < 0.2f) return;
            float cx = vx - bx * (rc / cosHalf), cz = vz - bz * (rc / cosHalf);
            float a0 = (float)Math.Atan2(la.Nz, la.Nx);
            float a1 = (float)Math.Atan2(lb.Nz, lb.Nx);
            float dd = a1 - a0;
            while (dd > Math.PI) dd -= (float)(Math.PI * 2.0);
            while (dd < -Math.PI) dd += (float)(Math.PI * 2.0);
            if (Math.Abs(dd) < 0.005f) return;
            int K = (int)Math.Ceiling(Math.Abs(dd) / 0.10472f);   // 每 6° 一条弦
            if (K < 2) K = 2;
            if (K > 14) K = 14;
            var grp = new float[3 + K * 6];
            grp[0] = cx; grp[1] = cz; grp[2] = rc + 0.5f;
            for (int k = 0; k < K; k++)
            {
                float t0 = a0 + dd * k / K, t1 = a0 + dd * (k + 1) / K, tm = (t0 + t1) * 0.5f;
                int o = 3 + k * 6;
                grp[o] = cx + rc * (float)Math.Cos(t0);
                grp[o + 1] = cz + rc * (float)Math.Sin(t0);
                grp[o + 2] = cx + rc * (float)Math.Cos(t1);
                grp[o + 3] = cz + rc * (float)Math.Sin(t1);
                grp[o + 4] = (float)Math.Cos(tm);
                grp[o + 5] = (float)Math.Sin(tm);
            }
            fans.Add(grp);
        }

        /// <summary>
        /// 老数据兼容：有一次改成"一条刃线存整条折线"（4 个 float 以上），
        /// 而建场只认"一条刃线两个点"，直接读会被当成一条畸形的线（切出薄片/尖刺）。
        /// 这里把多点刃线按"相邻两点一段"展开成多条两段刃线，开刃侧跟着复制。
        /// </summary>
        public static void ExpandPairs(List<float[]> edges, List<int> sides,
            out List<float[]> outEdges, out List<int> outSides)
        {
            outEdges = new List<float[]>(edges?.Count ?? 0);
            outSides = new List<int>(edges?.Count ?? 0);
            if (edges == null) return;

            for (int i = 0; i < edges.Count; i++)
            {
                float[] e = edges[i];
                int sd = sides != null && i < sides.Count ? sides[i] : 0;
                if (e == null || e.Length < 4) continue;

                if (e.Length == 4)
                {
                    outEdges.Add(e);
                    outSides.Add(sd);
                    continue;
                }

                for (int k = 0; k + 3 < e.Length; k += 2)
                {
                    if (Math.Abs(e[k] - e[k + 2]) < 0.01f && Math.Abs(e[k + 1] - e[k + 3]) < 0.01f) continue;
                    outEdges.Add(new[] { e[k], e[k + 1], e[k + 2], e[k + 3] });
                    outSides.Add(sd);
                }
            }
        }

        public static List<EdgePlan> PlansFromStack(ItemStack stack,
            byte[,,] voxels, WeaponGeometry.Packed p, SolidFn solid,
            float minX, float minZ, float maxX, float maxZ,
            List<PlaneCut.Plane> cutPlanes = null)
        {
            var plans = new List<EdgePlan>();
            if (stack?.Attributes == null || !p.Valid || solid == null) return plans;
            // 开刃提交后先只是记录，淬火后在砂轮上打磨过才会显示开刃模型
            if (!WeaponRefine.EdgeVisible(stack)) return plans;
            byte[,,] raw = WeaponMeshBuilder.VoxelsOf(stack);
            if (raw == null) return plans;

            List<float[]> edges = WeaponRefine.LoadEdges(stack, raw, p);
            if (edges.Count == 0) return plans;
            float[] tipPts = WeaponRefine.LoadEdgeTip(stack, raw, p);

            // 每条刃线记录（一次画出来的多点折线）按相邻两点拆段，但同一条折线内各段：
            // 1) 共用一个刃面宽度（取各段沿法线到轮廓的最小距离里的最小值）→ 坡度统一、刃口线连成一条等距折线；
            // 2) 拐角斜接：刃口折线的拐点落在两段法线的角平分线上（到两边法线距离都等于 w），
            //    相邻两段坡面共用这个斜接点、在角平分面处相接 → 拐角干净过渡，不会一格一格错开成阶梯。
            var lines = new List<Line>();
            var widths = new List<float>();
            var segThin = new List<float[]>();
            var segMiter = new List<float[]>();

            for (int s = 0; s < edges.Count; s++)
            {
                float[] e = edges[s];
                if (e == null || e.Length < 4) continue;
                int side = WeaponRefine.EdgeSideAt(stack, s);
                if (side == 0) continue;

                var pts = new List<float>();
                for (int k = 0; k + 1 < e.Length; k += 2)
                {
                    float x = e[k], z = e[k + 1];
                    if (pts.Count >= 2 && Math.Abs(pts[pts.Count - 2] - x) < 0.01f
                        && Math.Abs(pts[pts.Count - 1] - z) < 0.01f) continue;
                    pts.Add(x);
                    pts.Add(z);
                }
                int np = pts.Count / 2;
                if (np < 2) continue;

                var segLines = new List<Line>();
                var segList = new List<float[]>();
                for (int i = 0; i + 1 < np; i++)
                {
                    Line ln = MakeSegment(pts[i * 2], pts[i * 2 + 1], pts[i * 2 + 2], pts[i * 2 + 3], side);
                    if (!ln.Valid) continue;
                    segLines.Add(ln);
                    segList.Add(new[] { pts[i * 2], pts[i * 2 + 1], pts[i * 2 + 2], pts[i * 2 + 3] });
                }
                int k2 = segLines.Count;
                if (k2 == 0) continue;

                float w = float.MaxValue;
                for (int i = 0; i < k2; i++)
                {
                    float wi = ComputeWidth(segLines[i], solid);
                    if (wi > 0.05f && wi < w) w = wi;
                }
                if (w == float.MaxValue || w <= 0.05f) continue;

                // 刃口（最薄处）折点：两端沿本段法线偏移 w；中间拐点按两段法线的角平分线斜接
                var thin = new float[(k2 + 1) * 2];
                for (int j = 0; j <= k2; j++)
                {
                    float px, pz, ox, oz;
                    if (j == 0)
                    {
                        px = segList[0][0]; pz = segList[0][1];
                        ox = segLines[0].Nx * w; oz = segLines[0].Nz * w;
                    }
                    else if (j == k2)
                    {
                        px = segList[k2 - 1][2]; pz = segList[k2 - 1][3];
                        ox = segLines[k2 - 1].Nx * w; oz = segLines[k2 - 1].Nz * w;
                    }
                    else
                    {
                        px = segList[j][0]; pz = segList[j][1];
                        float n1x = segLines[j - 1].Nx, n1z = segLines[j - 1].Nz;
                        float n2x = segLines[j].Nx, n2z = segLines[j].Nz;
                        float den = 1f + n1x * n2x + n1z * n2z;
                        if (den < 0.25f) { ox = n1x * w; oz = n1z * w; }
                        else { ox = (n1x + n2x) * w / den; oz = (n1z + n2z) * w / den; }
                    }
                    thin[j * 2] = px + ox;
                    thin[j * 2 + 1] = pz + oz;
                }

                for (int i = 0; i < k2; i++)
                {
                    lines.Add(segLines[i]);
                    widths.Add(w);
                    segThin.Add(new[] { thin[i * 2], thin[i * 2 + 1], thin[(i + 1) * 2], thin[(i + 1) * 2 + 1] });
                    bool hasLo = false, hasHi = false;
                    float loX = 0f, loZ = 0f, loGx = 0f, loGz = 0f, hiX = 0f, hiZ = 0f, hiGx = 0f, hiGz = 0f;
                    if (i > 0)
                    {
                        float gx = segLines[i - 1].Dx + segLines[i].Dx, gz = segLines[i - 1].Dz + segLines[i].Dz;
                        float gl = (float)Math.Sqrt(gx * gx + gz * gz);
                        if (gl > 0.1f)
                        {
                            hasLo = true; loX = segLines[i].X0; loZ = segLines[i].Z0; loGx = gx / gl; loGz = gz / gl;
                        }
                    }
                    if (i + 1 < k2)
                    {
                        float gx = segLines[i].Dx + segLines[i + 1].Dx, gz = segLines[i].Dz + segLines[i + 1].Dz;
                        float gl = (float)Math.Sqrt(gx * gx + gz * gz);
                        if (gl > 0.1f)
                        {
                            hasHi = true;
                            hiX = segLines[i].X0 + segLines[i].Dx * segLines[i].Len;
                            hiZ = segLines[i].Z0 + segLines[i].Dz * segLines[i].Len;
                            hiGx = gx / gl; hiGz = gz / gl;
                        }
                    }
                    segMiter.Add(new[] { hasLo ? 1f : 0f, loX, loZ, loGx, loGz, hasHi ? 1f : 0f, hiX, hiZ, hiGx, hiGz });
                }
            }
            if (lines.Count == 0) return plans;

            int tipAt = -1;
            if (tipPts != null && tipPts.Length >= 4)
            {
                float best = float.MaxValue;
                for (int i = 0; i < lines.Count; i++)
                {
                    if (!lines[i].Valid || widths[i] <= 0.05f) continue;
                    float d = Math.Min(DistToLineSegment(lines[i], tipPts[0], tipPts[1]),
                                       DistToLineSegment(lines[i], tipPts[2], tipPts[3]));
                    if (d < best) { best = d; tipAt = i; }
                }
                // 最近的刃线也超出吸附范围（6 子格）时就不挂，避免切到不相干的刃线
                if (best > 36f) tipAt = -1;
            }
            for (int i = 0; i < lines.Count; i++)
            {
                if (!lines[i].Valid || widths[i] <= 0.05f) continue;
                EdgePlan plan = BuildPlan(lines[i], widths[i], i == tipAt ? tipPts : null,
                    solid, minX, minZ, maxX, maxZ, cutPlanes);
                if (!plan.Valid) continue;
                if (!plan.HasTip)
                {
                    float[] th = segThin[i];
                    float[] mt = segMiter[i];
                    plan.HasThin = true;
                    plan.ThinX0 = th[0]; plan.ThinZ0 = th[1]; plan.ThinX1 = th[2]; plan.ThinZ1 = th[3];
                    plan.HasMiterLo = mt[0] > 0.5f; plan.MLx = mt[1]; plan.MLz = mt[2]; plan.MLgx = mt[3]; plan.MLgz = mt[4];
                    plan.HasMiterHi = mt[5] > 0.5f; plan.MHx = mt[6]; plan.MHz = mt[7]; plan.MHgx = mt[8]; plan.MHgz = mt[9];
                    // 有斜接约束的一端坡面纵向放开（由角平分面截止）；折线两端仍按本段长度收口
                    if (plan.HasMiterLo) plan.MainTMin = float.NegativeInfinity;
                    if (plan.HasMiterHi) plan.MainTMax = float.PositiveInfinity;
                }
                plans.Add(plan);
            }
            return plans;
        }

        public static EdgePlan PlanFromStack(ItemStack stack, byte[,,] voxels,
            WeaponGeometry.Packed p, in Line baseLn, float baseWidth, SolidFn solid)
        {
            if (stack?.Attributes == null || !p.Valid || !baseLn.Valid) return default;
            byte[,,] raw = WeaponMeshBuilder.VoxelsOf(stack);
            float[] pts = raw != null ? WeaponRefine.LoadEdgeTip(stack, raw, p) : null;
            return BuildPlan(baseLn, baseWidth, pts, solid,
                0f, 0f, p.Len * 4, p.Wid * 4);
        }

        /// <summary>刃边缘线：刃线沿外法线平移 width 后的平行线（最薄处）。</summary>
        public static Line OffsetLine(in Line ln, float width)
        {
            Line o = ln;
            o.X0 = ln.X0 + ln.Nx * width;
            o.Z0 = ln.Z0 + ln.Nz * width;
            return o;
        }

        /// <summary>
        /// 由刃线（最厚处，高度 yEdge）与刃边缘线（最薄处，高度 yThin）两条平行线确定一张坡面平面。
        /// 平面法线取两线方向与连线的叉积，保留侧是刃线内侧（实体侧）。
        /// 得到的平面直接交给 PlaneCut / PlaneClip 裁切，不另写裁切算法。
        /// </summary>
        public static bool TryPlaneFromTwoLines(in Line edgeLn, float yEdge,
            in Line thinLn, float yThin, out PlaneCut.Plane plane)
        {
            plane = default;
            if (!edgeLn.Valid || !thinLn.Valid) return false;
            // 刃线上的两点 A、B 与刃边缘线上一点 C 定平面
            float ax = edgeLn.X0, ay = yEdge, az = edgeLn.Z0;
            float bx = ax + edgeLn.Dx, by = ay, bz = az + edgeLn.Dz;
            float cx = thinLn.X0, cy = yThin, cz = thinLn.Z0;
            float ux = bx - ax, uy = by - ay, uz = bz - az;
            float vx = cx - ax, vy = cy - ay, vz = cz - az;
            float nx = uy * vz - uz * vy;
            float ny = uz * vx - ux * vz;
            float nz = ux * vy - uy * vx;
            float len = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len < 1e-9f || float.IsNaN(len) || float.IsInfinity(len)) return false;
            nx /= len; ny /= len; nz /= len;
            float d = -(nx * ax + ny * ay + nz * az);
            // 刃线上、两条线高度正中间的点一定在实体侧
            float tx = ax, ty = (yEdge + yThin) * 0.5f, tz = az;
            if (nx * tx + ny * ty + nz * tz + d < 0f)
            {
                nx = -nx; ny = -ny; nz = -nz; d = -d;
            }
            plane = new PlaneCut.Plane { Nx = nx, Ny = ny, Nz = nz, D = d };
            return true;
        }

        /// <summary>
        /// 主体段坡面平面：与 AddCellPlanes 同样的“刃线(最厚) → 刃口线(最薄)”解析平面，
        /// 但刃口线起点可用折线斜接算好的点（plan.HasThin），并受拐角角平分面约束（plan.HasMiterLo/Hi），
        /// 让同一条折线的相邻两段在拐角处共用一个斜接点、坡面在角平分面相接，没有台阶。
        /// </summary>
        private static bool AddMainPlanes(in EdgePlan plan, float x0, float y0, float z0, float x1, float y1, float z1,
            float scale, float yTop, float yBot, List<PlaneCut.Plane> planes)
        {
            Line ln = plan.MainLn;
            if (!ln.Valid || scale <= 1e-9f || planes == null) return false;
            float sx0 = x0 / scale, sx1 = x1 / scale, sz0 = z0 / scale, sz1 = z1 / scale;

            float t0 = (sx0 - ln.X0) * ln.Dx + (sz0 - ln.Z0) * ln.Dz;
            float t1 = (sx1 - ln.X0) * ln.Dx + (sz1 - ln.Z0) * ln.Dz;
            float t2 = (sx0 - ln.X0) * ln.Dx + (sz1 - ln.Z0) * ln.Dz;
            float t3 = (sx1 - ln.X0) * ln.Dx + (sz0 - ln.Z0) * ln.Dz;
            float tMin = Math.Min(Math.Min(t0, t1), Math.Min(t2, t3));
            float tMax = Math.Max(Math.Max(t0, t1), Math.Max(t2, t3));
            if (tMax < plan.MainTMin - 0.01f || tMin > plan.MainTMax + 0.01f) return false;

            if (plan.HasMiterLo)
            {
                float a0 = (sx0 - plan.MLx) * plan.MLgx + (sz0 - plan.MLz) * plan.MLgz;
                float a1 = (sx1 - plan.MLx) * plan.MLgx + (sz0 - plan.MLz) * plan.MLgz;
                float a2 = (sx0 - plan.MLx) * plan.MLgx + (sz1 - plan.MLz) * plan.MLgz;
                float a3 = (sx1 - plan.MLx) * plan.MLgx + (sz1 - plan.MLz) * plan.MLgz;
                float amax = Math.Max(Math.Max(a0, a1), Math.Max(a2, a3));
                if (amax < -0.02f) return false;
            }
            if (plan.HasMiterHi)
            {
                float a0 = (sx0 - plan.MHx) * plan.MHgx + (sz0 - plan.MHz) * plan.MHgz;
                float a1 = (sx1 - plan.MHx) * plan.MHgx + (sz0 - plan.MHz) * plan.MHgz;
                float a2 = (sx0 - plan.MHx) * plan.MHgx + (sz1 - plan.MHz) * plan.MHgz;
                float a3 = (sx1 - plan.MHx) * plan.MHgx + (sz1 - plan.MHz) * plan.MHgz;
                float amin = Math.Min(Math.Min(a0, a1), Math.Min(a2, a3));
                if (amin > 0.02f) return false;
            }

            float d0 = (sx0 - ln.X0) * ln.Nx + (sz0 - ln.Z0) * ln.Nz;
            float d1 = (sx1 - ln.X0) * ln.Nx + (sz1 - ln.Z0) * ln.Nz;
            float d2 = (sx0 - ln.X0) * ln.Nx + (sz1 - ln.Z0) * ln.Nz;
            float d3 = (sx1 - ln.X0) * ln.Nx + (sz0 - ln.Z0) * ln.Nz;
            float dMax = Math.Max(Math.Max(d0, d1), Math.Max(d2, d3));
            if (dMax <= 0f) return false;
            if (plan.Width <= 0.05f) return false;

            float yTopS = yTop / scale;
            float yBotS = yBot / scale;
            float half = (yTopS - yBotS) * 0.5f;
            if (half <= 1e-5f) return false;
            float yMid = (yTopS + yBotS) * 0.5f;

            Line thin = OffsetLine(ln, plan.Width);
            if (plan.HasThin)
            {
                thin.X0 = plan.ThinX0;
                thin.Z0 = plan.ThinZ0;
            }
            if (!TryPlaneFromTwoLines(ln, yTopS, thin, yMid, out PlaneCut.Plane top)) return false;
            if (!TryPlaneFromTwoLines(ln, yBotS, thin, yMid, out PlaneCut.Plane bot)) return false;
            top.D *= scale;
            bot.D *= scale;
            planes.Add(top);
            planes.Add(bot);
            return true;
        }

        public static bool AddPlanPlanes(in EdgePlan plan,
            float x0, float y0, float z0, float x1, float y1, float z1,
            float scale, float yTop, float yBot, List<PlaneCut.Plane> planes)
        {
            if (!plan.Valid || scale <= 1e-9f || planes == null) return false;
            bool any = false;
            // 主体段是沿主体刃线的等宽直坡面；刀尖段按真实外轮廓（多刀裁切拼出的折线弧）逐段生成同样的坡面，
            // 段与段之间用圆弧弦过渡。平面都是解析的，不按体素采样切面，所以不会有阶梯和凸起。
            if (AddMainPlanes(plan, x0, y0, z0, x1, y1, z1, scale, yTop, yBot, planes))
                any = true;
            if (plan.HasTip)
            {
                if (plan.TipSegs != null && plan.TipSegs.Length >= 6)
                {
                    for (int si = 0; si + 5 < plan.TipSegs.Length; si += 6)
                    {
                        float ex = plan.TipSegs[si + 2] - plan.TipSegs[si];
                        float ez = plan.TipSegs[si + 3] - plan.TipSegs[si + 1];
                        float el = (float)Math.Sqrt(ex * ex + ez * ez);
                        if (el < 0.05f) continue;
                        float enx = plan.TipSegs[si + 4], enz = plan.TipSegs[si + 5];
                        // 轮廓段本身就是刃边缘线（最薄处），向内平移一个刃面宽度得到刃线（最厚处）
                        Line ridge = new Line
                        {
                            Valid = true,
                            X0 = plan.TipSegs[si] - enx * plan.Width,
                            Z0 = plan.TipSegs[si + 1] - enz * plan.Width,
                            Dx = ex / el, Dz = ez / el, Len = el,
                            Nx = enx, Nz = enz
                        };
                        if (AddCellPlanes(ridge, x0, y0, z0, x1, y1, z1,
                                scale, yTop, yBot, plan.Width, -0.4f, el + 0.4f, planes))
                            any = true;
                    }
                }
                else if (AddCellPlanes(plan.TipLn, x0, y0, z0, x1, y1, z1,
                        scale, yTop, yBot, plan.Width, plan.TipTMin, plan.TipTMax, planes))
                    any = true;
            }
            // 折角圆弧：每个轮廓折角绕自己的圆心用一圈小平面（弦）磨圆，刃面朝向连续转向，
            // 不在折角处留三角面/硬棱，也不会有阶梯
            if (plan.HasTip && plan.TipFans != null && plan.TipFans.Length > 0)
            {
                float cx = (x0 + x1) * 0.5f / scale, cz = (z0 + z1) * 0.5f / scale;
                float hx = (x1 - x0) * 0.5f / scale, hz = (z1 - z0) * 0.5f / scale;
                float halfDiag = (float)Math.Sqrt(hx * hx + hz * hz);
                var seg = new float[4];
                for (int fi = 0; fi < plan.TipFans.Length; fi++)
                {
                    float[] fan = plan.TipFans[fi];
                    if (fan == null || fan.Length < 3 + 6) continue;
                    float fcx = fan[0], fcz = fan[1], gate = fan[2] + halfDiag;
                    float ddx = cx - fcx, ddz = cz - fcz;
                    if (ddx * ddx + ddz * ddz > gate * gate) continue;
                    for (int ci = 3; ci + 5 < fan.Length; ci += 6)
                    {
                        float px0 = fan[ci], pz0 = fan[ci + 1], px1 = fan[ci + 2], pz1 = fan[ci + 3];
                        float nmx = fan[ci + 4], nmz = fan[ci + 5];
                        // 弦向内偏移 Width 得到这条小面的刃线（最厚处），弦本身就是刃边缘线（最薄处）
                        seg[0] = px0 - nmx * plan.Width; seg[1] = pz0 - nmz * plan.Width;
                        seg[2] = px1 - nmx * plan.Width; seg[3] = pz1 - nmz * plan.Width;
                        Line ridge = MakeLine(seg, 1);
                        if (!ridge.Valid) continue;
                        ridge.Nx = nmx; ridge.Nz = nmz;
                        if (AddCellPlanes(ridge, x0, y0, z0, x1, y1, z1,
                                scale, yTop, yBot, plan.Width,
                                float.NegativeInfinity, float.PositiveInfinity, planes))
                            any = true;
                    }
                }
            }
            return any;
        }

        /// <summary>点到线段的距离平方（子格²）。</summary>
        public static float DistToLineSegment(in Line ln, float x, float z)
        {
            ClosestOnSegment(ln, x, z, out float qx, out float qz);
            float ddx = x - qx, ddz = z - qz;
            return ddx * ddx + ddz * ddz;
        }

        private static void ClosestOnSegment(in Line ln, float x, float z, out float qx, out float qz)
        {
            float t = (x - ln.X0) * ln.Dx + (z - ln.Z0) * ln.Dz;
            if (t < 0f) t = 0f; else if (t > ln.Len) t = ln.Len;
            qx = ln.X0 + ln.Dx * t;
            qz = ln.Z0 + ln.Dz * t;
        }

        /// <summary>
        /// 给一个轴对齐小盒子生成刃口上下两张裁切平面（保留侧为正）。
        /// 平面由刃线（最厚处，上下表面）与刃边缘线（最薄处，厚度中心面）两条平行线确定。
        /// 只在纵向范围 [tLo, tHi] 内生效（折角一侧传 ±∞ 让相邻两段自然相交），
        /// 越过刀尖端点或刃线远端的料不会再被平面延伸切到。
        /// scale = 渲染坐标每个子格的长度（预览=1；手持=1/64 方块）。
        /// yTop/yBot 是该渲染坐标里的整块胚料上下表面。
        /// 返回 true 表示这个盒子落在刃口带里，planes 里加入了平面。
        /// </summary>
        public static bool AddCellPlanes(in Line ln,
            float x0, float y0, float z0, float x1, float y1, float z1,
            float scale, float yTop, float yBot, float width,
            float tLo, float tHi, List<PlaneCut.Plane> planes)
        {
            if (!ln.Valid || scale <= 1e-9f || planes == null) return false;

            float sx0 = x0 / scale, sx1 = x1 / scale;
            float sz0 = z0 / scale, sz1 = z1 / scale;

            float t0 = (sx0 - ln.X0) * ln.Dx + (sz0 - ln.Z0) * ln.Dz;
            float t1 = (sx1 - ln.X0) * ln.Dx + (sz1 - ln.Z0) * ln.Dz;
            float t2 = (sx0 - ln.X0) * ln.Dx + (sz1 - ln.Z0) * ln.Dz;
            float t3 = (sx1 - ln.X0) * ln.Dx + (sz0 - ln.Z0) * ln.Dz;
            float tMin = Math.Min(Math.Min(t0, t1), Math.Min(t2, t3));
            float tMax = Math.Max(Math.Max(t0, t1), Math.Max(t2, t3));
            if (tMax < tLo - 0.01f || tMin > tHi + 0.01f) return false;

            float d0 = (sx0 - ln.X0) * ln.Nx + (sz0 - ln.Z0) * ln.Nz;
            float d1 = (sx1 - ln.X0) * ln.Nx + (sz1 - ln.Z0) * ln.Nz;
            float d2 = (sx0 - ln.X0) * ln.Nx + (sz1 - ln.Z0) * ln.Nz;
            float d3 = (sx1 - ln.X0) * ln.Nx + (sz0 - ln.Z0) * ln.Nz;
            float dMax = Math.Max(Math.Max(d0, d1), Math.Max(d2, d3));
            if (dMax <= 0f) return false;
            if (width <= 0.05f) return false;

            // 刃线坐标全是子格单位，厚度方向也必须换算成同一套子格单位再定平面，
            // 否则手持（scale = 1/64 方块）时 x/z 是子格、y 是方块，坡面会整个歪掉。
            float yTopS = yTop / scale;
            float yBotS = yBot / scale;
            float half = (yTopS - yBotS) * 0.5f;
            if (half <= 1e-5f) return false;
            float yMid = (yTopS + yBotS) * 0.5f;

            // 刃边缘线（最薄处）：刃线沿外法线平移 width，落在厚度中心面
            Line thinLn = OffsetLine(ln, width);

            // 上斜面：刃线在 yTop，刃边缘线在中心面；下斜面：刃线在 yBot，刃边缘线在中心面
            if (!TryPlaneFromTwoLines(ln, yTopS, thinLn, yMid, out PlaneCut.Plane top)) return false;
            if (!TryPlaneFromTwoLines(ln, yBotS, thinLn, yMid, out PlaneCut.Plane bot)) return false;

            // 平面在子格空间里定出来（法线单位长度、D 是子格单位），
            // 换回渲染坐标（方块）：p_s = p_r / scale → n·p_r + D * scale = 0
            top.D *= scale;
            bot.D *= scale;

            planes.Add(top);
            planes.Add(bot);
            return true;
        }

        /// <summary>把一个轴对齐盒子按平面裁成凸多面体（每个面都带外法线，切面自动补上）。</summary>
        internal static List<FacePoly> ClipBox(float x0, float y0, float z0,
            float x1, float y1, float z1, List<PlaneCut.Plane> planes)
        {
            var faces = NewBoxFaces(x0, y0, z0, x1, y1, z1);
            if (planes == null) return faces;
            for (int i = 0; i < planes.Count && faces.Count > 0; i++)
                faces = PlaneClip.ClipPolyhedron(faces, planes[i]);
            return faces;
        }

        internal static List<FacePoly> NewBoxFaces(float x0, float y0, float z0,
            float x1, float y1, float z1)
        {
            var faces = new List<FacePoly>(6);
            AddQuad(faces, x0, y1, z0, x1, y1, z0, x1, y1, z1, x0, y1, z1, 0, 1, 0);
            AddQuad(faces, x0, y0, z0, x0, y0, z1, x1, y0, z1, x1, y0, z0, 0, -1, 0);
            AddQuad(faces, x0, y0, z0, x1, y0, z0, x1, y1, z0, x0, y1, z0, 0, 0, -1);
            AddQuad(faces, x1, y0, z1, x0, y0, z1, x0, y1, z1, x1, y1, z1, 0, 0, 1);
            AddQuad(faces, x0, y0, z1, x0, y0, z0, x0, y1, z0, x0, y1, z1, -1, 0, 0);
            AddQuad(faces, x1, y0, z0, x1, y0, z1, x1, y1, z1, x1, y1, z0, 1, 0, 0);
            return faces;
        }

        private static void AddQuad(List<FacePoly> faces,
            float ax, float ay, float az, float bx, float by, float bz,
            float cx, float cy, float cz, float dx, float dy, float dz,
            float nx, float ny, float nz)
        {
            faces.Add(new FacePoly
            {
                Verts = new List<V3>(4)
                {
                    new V3(ax, ay, az), new V3(bx, by, bz),
                    new V3(cx, cy, cz), new V3(dx, dy, dz)
                },
                Nx = nx, Ny = ny, Nz = nz, IsCap = false
            });
        }
    }
}
