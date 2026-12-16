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
            public Line Ln;          // 刀尖折段刃线，从折角顶点 J 指向另一端，法线朝刀尖外轮廓（外侧）
            public float[] Ws;       // 沿红线各采样点到外轮廓的实际宽度
            public float WStep;      // 采样间距（子格）
            public float W;          // 参考宽度
            public float JoinWidth;  // 折角顶点处与主体共用外轮廓顶点时的宽度
        }

        public struct WidthRamp
        {
            public bool Valid;
            public float BaseW;
            public float JoinW;
            public float Len;
            public bool AtStart;   // 折角在刃线起点还是终点
            public float Hold;     // 折角附近保持共用宽度的长度
            public float BlendLen; // 过渡到主体原宽度的长度

            public float WidthAt(float t)
            {
                if (!Valid) return BaseW;
                float d = AtStart ? t : Len - t;
                if (d <= Hold) return JoinW;
                if (d >= Hold + BlendLen) return BaseW;
                float a = (d - Hold) / Math.Max(1e-5f, BlendLen);
                a = a * a * (3f - 2f * a);
                return JoinW * (1f - a) + BaseW * a;
            }
        }

        public struct EdgePlan
        {
            public bool Valid;
            public Line MainLn;      // 主体刃线；有刀尖折线时截断到折角顶点 J
            public float BaseWidth;  // 主体刃线原始宽度
            public WidthRamp MainWidth;
            public TipBevel Tip;

            public float MainWidthAt(float t)
            {
                return MainWidth.Valid ? MainWidth.WidthAt(t) : BaseWidth;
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

        public static EdgePlan BuildPlan(in Line baseLn, float baseWidth, float[] tipPts,
            SolidFn solid, float minX, float minZ, float maxX, float maxZ)
        {
            var plan = new EdgePlan { BaseWidth = baseWidth, MainLn = baseLn };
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

            // 折角外轮廓顶点 C：从 J 沿两段外法线角平分方向量到实际外轮廓。
            // 主体段和刀尖段的收零边界都经过 C，这样两段坡面共用同一条边界线和折角顶点。
            float nbx = baseLn.Nx + tipLn.Nx, nbz = baseLn.Nz + tipLn.Nz;
            float nbl = (float)Math.Sqrt(nbx * nbx + nbz * nbz);
            if (nbl < 1e-4f) { nbx = tipLn.Nx; nbz = tipLn.Nz; }
            else { nbx /= nbl; nbz /= nbl; }
            float dC = FindDMaxDir(jx, jz, nbx, nbz, solid);
            if (dC <= 0.05f) dC = FindDMax(baseLn, joinT, solid);
            if (dC <= 0.05f) return plan;
            float cx = jx + nbx * dC, cz = jz + nbz * dC;
            float wJmain = (cx - jx) * baseLn.Nx + (cz - jz) * baseLn.Nz;
            float wJtip = (cx - jx) * tipLn.Nx + (cz - jz) * tipLn.Nz;
            if (wJmain < 0.1f) wJmain = Math.Max(0.1f, FindDMax(baseLn, joinT, solid));
            if (wJtip < 0.1f) wJtip = Math.Max(0.1f, FindDMax(tipLn, 0f, solid));
            if (wJmain > 80f) wJmain = 80f;
            if (wJtip > 80f) wJtip = 80f;

            // 刀尖折段沿局部轮廓采样宽度
            const float step = 1f;
            int cnt = Math.Max(2, (int)Math.Ceiling(tlen / step) + 1);
            var ws = new float[cnt];
            int valid = 0;
            for (int i = 0; i < cnt; i++)
            {
                float t = (float)i / (cnt - 1) * tlen;
                float w = FindDMax(tipLn, t, solid);
                if (w > 0.05f)
                {
                    if (w > 80f) w = 80f;
                    ws[i] = w;
                    valid++;
                }
            }
            if (valid == 0) return plan;

            // 中间断样插值，外端轮廓零宽度保留
            int prev = -1;
            for (int i = 0; i < cnt; i++)
            {
                if (ws[i] > 0.05f)
                {
                    if (prev >= 0 && i - prev > 1)
                    {
                        float a = ws[prev], b = ws[i];
                        for (int j = prev + 1; j < i; j++)
                            ws[j] = a + (b - a) * ((float)(j - prev) / (i - prev));
                    }
                    prev = i;
                }
            }
            // 轻微平滑内部宽度，避免单点擦边跳变
            if (cnt >= 3)
            {
                var cp = (float[])ws.Clone();
                for (int i = 1; i < cnt - 1; i++)
                {
                    if (cp[i] <= 0.05f) continue;
                    int n = 1; float sum = cp[i];
                    if (cp[i - 1] > 0.05f) { sum += cp[i - 1]; n++; }
                    if (cp[i + 1] > 0.05f) { sum += cp[i + 1]; n++; }
                    ws[i] = sum / n;
                }
            }

            // 刀尖折段完全按局部外轮廓宽度走；起点宽度直接取折角处的局部轮廓宽度。
            // 不再用角平分线宽度硬拉，否则会把靠近刀尖这一段刃口整体削薄，还会在恢复原宽度处留下台阶。
            if (ws[0] <= 0.05f) ws[0] = Math.Max(0.1f, baseWidth);
            if (ws[cnt - 1] <= 0.05f) ws[cnt - 1] = ws[0];

            plan.Tip = new TipBevel
            {
                Valid = true,
                Ln = tipLn,
                Ws = ws,
                WStep = tlen / (cnt - 1),
                W = ws[0],
                JoinWidth = ws[0]
            };

            // 主体刃线保持原样：不截断、不改宽度，和 0.8.9 完全一致。
            plan.MainLn = baseLn;
            plan.MainWidth = new WidthRamp { Valid = false, BaseW = baseWidth };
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

        public static bool AddTipPlanes(in TipBevel tip,
            float x0, float y0, float z0, float x1, float y1, float z1,
            float scale, float yTop, float yBot, List<PlaneCut.Plane> planes)
        {
            if (!tip.Valid || scale <= 1e-9f || planes == null) return false;
            float cx = (x0 + x1) * 0.5f / scale;
            float cz = (z0 + z1) * 0.5f / scale;
            float t = (cx - tip.Ln.X0) * tip.Ln.Dx + (cz - tip.Ln.Z0) * tip.Ln.Dz;
            float f = tip.WStep > 1e-5f ? t / tip.WStep : 0f;
            float w;
            if (tip.Ws == null || tip.Ws.Length == 0) w = tip.W;
            else if (f <= 0f) w = tip.Ws[0];
            else if (f >= tip.Ws.Length - 1) w = tip.Ws[tip.Ws.Length - 1];
            else
            {
                int i = (int)f;
                float k = f - i;
                w = tip.Ws[i] * (1f - k) + tip.Ws[i + 1] * k;
            }
            if (w < 0.1f) w = 0.1f;
            return AddCellPlanes(tip.Ln, x0, y0, z0, x1, y1, z1,
                scale, yTop, yBot, w, planes, true);
        }

        public static bool AddPlanPlanes(in EdgePlan plan,
            float cxSub, float czSub,
            float x0, float y0, float z0, float x1, float y1, float z1,
            float scale, float yTop, float yBot, List<PlaneCut.Plane> planes)
        {
            if (!plan.Valid || scale <= 1e-9f || planes == null) return false;
            bool any = false;
            float tm = (cxSub - plan.MainLn.X0) * plan.MainLn.Dx + (czSub - plan.MainLn.Z0) * plan.MainLn.Dz;
            float wMain = plan.MainWidthAt(tm);
            if (AddCellPlanes(plan.MainLn, x0, y0, z0, x1, y1, z1,
                    scale, yTop, yBot, wMain, planes, false))
                any = true;
            if (plan.Tip.Valid && AddTipPlanes(plan.Tip, x0, y0, z0, x1, y1, z1,
                    scale, yTop, yBot, planes))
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
        /// scale = 渲染坐标每个子格的长度（预览=1；手持=1/64 方块）。
        /// yTop/yBot 是该渲染坐标里的整块胚料上下表面。
        /// 返回 true 表示这个盒子落在刃口带里，planes 里加入了平面。
        /// </summary>
        public static bool AddCellPlanes(in Line ln,
            float x0, float y0, float z0, float x1, float y1, float z1,
            float scale, float yTop, float yBot, float width,
            List<PlaneCut.Plane> planes, bool clampEnds = false)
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
            if (!clampEnds && (tMax < -0.01f || tMin > ln.Len + 0.01f)) return false;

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