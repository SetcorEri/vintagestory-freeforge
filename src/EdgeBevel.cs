using System;
using System.Collections.Generic;
using Vintagestory.API.Common;

namespace Freeforge
{
    /// <summary>
    /// 刃口斜面：玩家两点的刃线 + 第三下选的刃侧。
    /// 只在选中侧的刃口窄带内，从刃线处的原厚度收到厚度中心面，
    /// 用上下两张斜面把多余体素裁掉。所有坐标都是打包后的 1/4 体素子格（1 格 = 1/64 方块）。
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

        public struct TipBevel
        {
            public bool Valid;
            public Line Ln;          // 玩家画的刀尖内侧红线，法线朝刀尖外轮廓（外侧）
            public float[] Ws;       // 沿红线各采样点到外轮廓的实际宽度
            public float WStep;      // 采样间距（子格）
            public float W;          // 参考宽度

            public float WidthAt(float t)
            {
                if (Ws == null || Ws.Length == 0) return W;
                if (Ws.Length == 1 || WStep <= 1e-5f) return Ws[0];
                float f = t / WStep;
                if (f <= 0f) return Ws[0];
                int i = (int)f;
                if (i >= Ws.Length - 1) return Ws[Ws.Length - 1];
                float k = f - i;
                return Ws[i] * (1f - k) + Ws[i + 1] * k;
            }
        }

        public static Line MakeSegment(float x0, float z0, float x1, float z1, int side)
        {
            return MakeLine(new[] { x0, z0, x1, z1 }, side);
        }

        public static Line FromStack(ItemStack stack,
            byte[,,] voxels, WeaponGeometry.Packed p)
        {
            if (stack?.Attributes == null || !p.Valid) return default;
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
            float last = -1f;
            bool any = false;
            for (float d = 0f; d <= MaxWidthSub; d += StepSub)
            {
                float px = bx + ln.Nx * d;
                float pz = bz + ln.Nz * d;
                bool s = solid(px, pz);
                if (s) { any = true; last = d; }
                else if (any && d > last + 1.0f) break;
            }
            return any ? last + StepSub * 0.5f : 0f;
        }

        /// <summary>
        /// 整条刃线只用同一个刃口宽度：斜率一致的平面才是真正的“斜面平面”。
        /// 逐列各自量宽度会让不同列斜率不同，手持网格就会碎成一排锯齿台阶。
        /// 取沿刃线各处到外轮廓距离的中位数，忽略刃线伸出料外的两端。
        /// </summary>
        public static float ComputeWidth(in Line ln, SolidFn solid)
        {
            if (!ln.Valid || solid == null) return 0f;
            int n = (int)Math.Ceiling(ln.Len);
            if (n < 8) n = 8;
            if (n > 256) n = 256;
            var vals = new List<float>(n);
            for (int i = 0; i < n; i++)
            {
                float t = (i + 0.5f) / n * ln.Len;
                float w = FindDMax(ln, t, solid);
                if (w > 0.25f) vals.Add(w);
            }
            if (vals.Count == 0) return 0f;
            vals.Sort();
            return vals[vals.Count / 2];
        }

        /// <summary>
        /// 刀尖过渡坡面：保留主体刃线，玩家再画一根红线作为内侧边线；
        /// 红线到实际外轮廓（绿线）之间按局部距离生成上下坡面，
        /// 外轮廓处厚度收到 0，红线处保持全厚并与主体刃线衔接。
        /// </summary>
        public static TipBevel MakeTipBevel(float x0, float z0, float x1, float z1,
            in Line baseLn, SolidFn solid, float minX, float minZ, float maxX, float maxZ)
        {
            var tip = new TipBevel();
            if (!baseLn.Valid || solid == null) return tip;
            float dx = x1 - x0, dz = z1 - z0;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 1f || float.IsNaN(len) || float.IsInfinity(len)) return tip;
            dx /= len; dz /= len;

            // 有一头靠近主体刃线时自动搭到主体刃线上，保证与主体斜面接上
            float d0 = DistToLineSegment(baseLn, x0, z0);
            float d1 = DistToLineSegment(baseLn, x1, z1);
            const float snapTol = 6f; // 约 1.5 体素
            bool snap0 = d0 <= snapTol * snapTol;
            bool snap1 = d1 <= snapTol * snapTol;
            if (snap0) ClosestOnSegment(baseLn, x0, z0, out x0, out z0);
            if (snap1) ClosestOnSegment(baseLn, x1, z1, out x1, out z1);
            dx = x1 - x0; dz = z1 - z0;
            len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 1f) return tip;
            dx /= len; dz /= len;

            // 外法线：红线的法线取远离刀身质心的一侧（朝刀尖外轮廓），
            // 不能只比较两侧到轮廓的厚度，斜切刀尖的内侧可能很快碰到刀背。
            float nxA = -dz, nzA = dx;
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
                float mx = (x0 + x1) * 0.5f, mz = (z0 + z1) * 0.5f;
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

            // 两头各伸出去一点：接主体刃线的一头重叠进主体斜面，刀尖一头包过转角不留残料
            const float ext = 3f;
            float sx0 = x0 - dx * ext, sz0 = z0 - dz * ext;
            float sx1 = x1 + dx * ext, sz1 = z1 + dz * ext;
            Line ln = MakeSegment(sx0, sz0, sx1, sz1, plusSide ? 1 : -1);
            if (!ln.Valid) return tip;

            // 沿红线采样每一处到外轮廓的实际宽度，外轮廓处正好收到 0
            const float step = 1f;
            int cnt = Math.Max(2, (int)Math.Ceiling(ln.Len / step) + 1);
            var ws = new float[cnt];
            int valid = 0;
            for (int i = 0; i < cnt; i++)
            {
                float t = (float)i / (cnt - 1) * ln.Len;
                float w = FindDMax(ln, t, solid);
                if (w > 0.05f)
                {
                    if (w > 80f) w = 80f;
                    ws[i] = w;
                    valid++;
                }
            }
            if (valid == 0) return tip;

            // 线头落在料外等无效采样，用最近的有效宽度补齐
            int last = -1;
            for (int i = 0; i < cnt; i++)
            {
                if (ws[i] > 0.05f) { last = i; continue; }
                if (last >= 0) ws[i] = ws[last];
            }
            int next = -1;
            for (int i = cnt - 1; i >= 0; i--)
            {
                if (ws[i] > 0.05f) { next = i; continue; }
                if (next >= 0) ws[i] = ws[next];
            }

            var sorted = new List<float>(ws);
            sorted.Sort();
            tip.W = sorted[sorted.Count / 2];
            if (tip.W <= 0.05f) return tip;
            tip.Ln = ln;
            tip.Ws = ws;
            tip.WStep = ln.Len / (cnt - 1);
            tip.Valid = true;
            return tip;
        }

        public static TipBevel TipFromStack(ItemStack stack, byte[,,] voxels,
            WeaponGeometry.Packed p, in Line baseLn, SolidFn solid)
        {
            if (stack?.Attributes == null || !p.Valid || !baseLn.Valid) return new TipBevel();
            byte[,,] raw = WeaponMeshBuilder.VoxelsOf(stack);
            if (raw == null) return new TipBevel();
            float[] pts = WeaponRefine.LoadEdgeTip(stack, raw, p);
            if (pts == null || pts.Length < 4) return new TipBevel();
            return MakeTipBevel(pts[0], pts[1], pts[2], pts[3], baseLn, solid,
                0f, 0f, p.Len * 4, p.Wid * 4);
        }

        public static bool AddTipPlanes(in TipBevel tip,
            float x0, float y0, float z0, float x1, float y1, float z1,
            float scale, float yTop, float yBot, List<PlaneCut.Plane> planes)
        {
            if (!tip.Valid || scale <= 1e-9f || planes == null) return false;
            // 用这一列在红线上的局部宽度，外轮廓处才会准确收到 0
            float cx = (x0 + x1) * 0.5f / scale;
            float cz = (z0 + z1) * 0.5f / scale;
            float t = (cx - tip.Ln.X0) * tip.Ln.Dx + (cz - tip.Ln.Z0) * tip.Ln.Dz;
            float w = tip.WidthAt(t);
            if (w <= 0.05f) w = tip.W;
            return AddCellPlanes(tip.Ln, x0, y0, z0, x1, y1, z1,
                scale, yTop, yBot, w, planes);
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
        /// scale = 渲染坐标每个子格的长度（预览=1；手持=1/64 方块）。
        /// yTop/yBot 是该渲染坐标里的整块胚料上下表面。
        /// 返回 true 表示这个盒子落在刃口带里，planes 里加入了平面。
        /// </summary>
        public static bool AddCellPlanes(in Line ln,
            float x0, float y0, float z0, float x1, float y1, float z1,
            float scale, float yTop, float yBot, float width,
            List<PlaneCut.Plane> planes)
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
            if (tMax < -0.01f || tMin > ln.Len + 0.01f) return false;

            float d0 = (sx0 - ln.X0) * ln.Nx + (sz0 - ln.Z0) * ln.Nz;
            float d1 = (sx1 - ln.X0) * ln.Nx + (sz1 - ln.Z0) * ln.Nz;
            float d2 = (sx0 - ln.X0) * ln.Nx + (sz1 - ln.Z0) * ln.Nz;
            float d3 = (sx1 - ln.X0) * ln.Nx + (sz0 - ln.Z0) * ln.Nz;
            float dMax = Math.Max(Math.Max(d0, d1), Math.Max(d2, d3));
            if (dMax <= 0f) return false;
            if (width <= 0.05f) return false;

            float half = (yTop - yBot) * 0.5f;
            if (half <= 1e-5f) return false;
            // 子格距离 -> 渲染坐标距离的换算：dSub = (Nx*x + Nz*z)/scale - dot0
            float k = half / width;              // 每子格距离高度降多少（渲染 y 单位）
            float dot0 = ln.Nx * ln.X0 + ln.Nz * ln.Z0;

            // 上斜面：保留 y <= yTop - k * dSub
            var top = new PlaneCut.Plane
            {
                Nx = -k * ln.Nx / scale,
                Ny = -1f,
                Nz = -k * ln.Nz / scale,
                D = yTop + k * dot0
            };
            if (!top.Normalize()) return false;

            // 下斜面：保留 y >= yBot + k * dSub
            // 注意：dSub = (Nx*x + Nz*z)/scale - dot0，代入后 x/z 系数都是负号。
            var bot = new PlaneCut.Plane
            {
                Nx = -k * ln.Nx / scale,
                Ny = 1f,
                Nz = -k * ln.Nz / scale,
                D = -yBot + k * dot0
            };
            if (!bot.Normalize()) return false;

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