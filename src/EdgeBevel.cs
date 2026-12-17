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
            public Line TipLn;       // 刀尖刃线：从折角 J 指向刀尖另一端
            public bool HasTip;
            public float Width;      // 统一刃面宽度（子格）：刃线到刃边缘线的垂直距离
            public float MainTMin, MainTMax;   // 主体段纵向生效范围
            public float TipTMin, TipTMax;     // 刀尖段纵向生效范围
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
            SolidFn solid, float minX, float minZ, float maxX, float maxZ)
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

            // 折角在折线内侧共用同一片坡面：两段各用自己的刃线 + 平移同样宽度的刃边缘线，
            // 折角一侧不设纵向限制、让两张平面自然在角平分线处相交成一条棱（不留缝、不多出三角面）；
            // 只限制两段各自的远端，平面不会越过刀尖端点或刃线另一端去切刀背。
            plan.MainTMin = 0f; plan.MainTMax = baseLn.Len;
            if (joinT <= baseLn.Len * 0.5f) plan.MainTMin = float.NegativeInfinity;  // 折角在起点一侧
            else plan.MainTMax = float.PositiveInfinity;                            // 折角在终点一侧
            plan.TipLn = tipLn;
            plan.TipTMin = float.NegativeInfinity;
            plan.TipTMax = tlen;
            plan.HasTip = true;
            return plan;
        }

        public static List<EdgePlan> PlansFromStack(ItemStack stack,
            byte[,,] voxels, WeaponGeometry.Packed p, SolidFn solid,
            float minX, float minZ, float maxX, float maxZ)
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

            for (int i = 0; i < edges.Count; i++)
            {
                int side = WeaponRefine.EdgeSideAt(stack, i);
                if (side == 0) continue;
                Line ln = MakeLine(edges[i], side);
                if (!ln.Valid) continue;
                float width = ComputeWidth(ln, solid);
                if (width <= 0.05f) continue;
                // 刀尖过渡线只挂在第一条主体刃线上，其余刃线各自做自己的斜面
                EdgePlan plan = BuildPlan(ln, width, i == 0 ? tipPts : null,
                    solid, minX, minZ, maxX, maxZ);
                if (plan.Valid) plans.Add(plan);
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

        public static bool AddPlanPlanes(in EdgePlan plan,
            float x0, float y0, float z0, float x1, float y1, float z1,
            float scale, float yTop, float yBot, List<PlaneCut.Plane> planes)
        {
            if (!plan.Valid || scale <= 1e-9f || planes == null) return false;
            bool any = false;
            // 主体段与刀尖段共用同一个宽度，各自由自己的刃线 + 平移后的刃边缘线定坡面
            if (AddCellPlanes(plan.MainLn, x0, y0, z0, x1, y1, z1,
                    scale, yTop, yBot, plan.Width, plan.MainTMin, plan.MainTMax, planes))
                any = true;
            if (plan.HasTip && AddCellPlanes(plan.TipLn, x0, y0, z0, x1, y1, z1,
                    scale, yTop, yBot, plan.Width, plan.TipTMin, plan.TipTMax, planes))
                any = true;
            return any;
        }

        private static float DistToLineSegment(in Line ln, float x, float z)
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

            float half = (yTop - yBot) * 0.5f;
            if (half <= 1e-5f) return false;
            float yMid = (yTop + yBot) * 0.5f;

            // 刃边缘线（最薄处）：刃线沿外法线平移 width，落在厚度中心面
            Line thinLn = OffsetLine(ln, width);

            // 上斜面：刃线在 yTop，刃边缘线在中心面；下斜面：刃线在 yBot，刃边缘线在中心面
            if (!TryPlaneFromTwoLines(ln, yTop, thinLn, yMid, out PlaneCut.Plane top)) return false;
            if (!TryPlaneFromTwoLines(ln, yBot, thinLn, yMid, out PlaneCut.Plane bot)) return false;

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