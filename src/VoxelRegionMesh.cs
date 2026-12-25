using System;
using System.Collections.Generic;

namespace Freeforge;

/// <summary>预览里的一根体素柱（平面 x/z 占一格，上下为 y0..y1）。</summary>
internal struct RegionCell
{
    public int X;
    public int Z;
    public float Y0;
    public float Y1;
}

/// <summary>
/// 预览用选区实体网格：把一组体素柱焊成一整个封闭多面体（内部贴面剔除、顶点按坐标焊接），
/// 裁剪平面整网作用一次，最后整网按分区矩阵变换一次——边和边始终连在一起，不会被拆成一个个盒子。
/// </summary>
internal sealed class VoxelRegionMesh
{
    private const float Eps = 1E-04f;

    private sealed class Face
    {
        public int[] Idx;
        public float Nx, Ny, Nz;
        public bool IsCap;
    }

    public List<V3> Verts = new List<V3>();
    private readonly List<Face> faces = new List<Face>();
    private readonly Dictionary<long, int> weld = new Dictionary<long, int>();

    public bool IsEmpty => faces.Count == 0;

    private static long Key(float x, float y, float z)
    {
        long ix = (long)Math.Round(x * 1024f);
        long iy = (long)Math.Round(y * 1024f);
        long iz = (long)Math.Round(z * 1024f);
        return ((ix & 0x1FFFFF) << 42) | ((iy & 0x1FFFFF) << 21) | (iz & 0x1FFFFF);
    }

    private int Vert(float x, float y, float z)
    {
        long k = Key(x, y, z);
        if (weld.TryGetValue(k, out int id)) return id;
        id = Verts.Count;
        Verts.Add(new V3(x, y, z));
        weld[k] = id;
        return id;
    }

    private void Quad(float x0, float y0, float z0, float x1, float y1, float z1,
        int a, int b, int c, int d, float nx, float ny, float nz)
    {
        // a..d 用盒子角点编号：0(x0,y0,z0) 1(x1,y0,z0) 2(x1,y1,z0) 3(x0,y1,z0)
        // 4(x0,y0,z1) 5(x1,y0,z1) 6(x1,y1,z1) 7(x0,y1,z1)
        float[] px = { x0, x1, x1, x0, x0, x1, x1, x0 };
        float[] py = { y0, y0, y1, y1, y0, y0, y1, y1 };
        float[] pz = { z0, z0, z0, z0, z1, z1, z1, z1 };
        faces.Add(new Face
        {
            Idx = new[] { Vert(px[a], py[a], pz[a]), Vert(px[b], py[b], pz[b]),
                Vert(px[c], py[c], pz[c]), Vert(px[d], py[d], pz[d]) },
            Nx = nx, Ny = ny, Nz = nz, IsCap = false
        });
    }

    /// <summary>按体素柱集合建一个封闭实体：顶底全留，侧面只留和同组相邻柱高差露出的那一截。</summary>
    public static VoxelRegionMesh Build(List<RegionCell> cells)
    {
        var m = new VoxelRegionMesh();
        var map = new Dictionary<long, int>();
        for (int i = 0; i < cells.Count; i++)
        {
            RegionCell c = cells[i];
            map[((long)c.X << 32) ^ (uint)c.Z] = i;
        }

        for (int i = 0; i < cells.Count; i++)
        {
            RegionCell c = cells[i];
            float x0 = c.X, x1 = c.X + 1;
            float z0 = c.Z, z1 = c.Z + 1;
            float y0 = c.Y0, y1 = c.Y1;
            if (y1 <= y0 + 1e-5f) continue;

            // 顶 / 底
            m.Quad(x0, y0, z0, x1, y1, z1, 3, 7, 6, 2, 0f, 1f, 0f);
            m.Quad(x0, y0, z0, x1, y1, z1, 0, 1, 5, 4, 0f, -1f, 0f);

            // 四个侧面：邻居同组就扣掉被它挡住的高度段
            Side(m, map, cells, c, 1, 0, x1, true, y0, y1);
            Side(m, map, cells, c, -1, 0, x0, true, y0, y1);
            Side(m, map, cells, c, 0, 1, z1, false, y0, y1);
            Side(m, map, cells, c, 0, -1, z0, false, y0, y1);
        }
        return m;
    }

    /// <summary>
    /// 和 Build 一样生成焊接整网，但每个小体素柱可以按自己的平面先裁成凸多面体。
    /// 只裁真正被平面碰到（或落在刃口窄带里）的柱子；它们和紧挨着的柱子保留全部面，
    /// 避免削掉一部分后露出漏面。没有平面的柱子仍走原来的内部面剔除。
    /// </summary>
    public static VoxelRegionMesh BuildClipped(List<RegionCell> cells,
        System.Func<RegionCell, List<PlaneCut.Plane>> planesFor)
    {
        var m = new VoxelRegionMesh();
        var map = new Dictionary<long, int>();
        for (int i = 0; i < cells.Count; i++)
        {
            RegionCell c = cells[i];
            map[((long)c.X << 32) ^ (uint)c.Z] = i;
        }

        int n = cells.Count;
        var touched = new bool[n];
        var clipFaces = new List<FacePoly>[n];
        for (int i = 0; i < n; i++)
        {
            RegionCell c = cells[i];
            if (c.Y1 <= c.Y0 + 1e-5f) continue;
            List<PlaneCut.Plane> pls = planesFor != null ? planesFor(c) : null;
            if (pls == null || pls.Count == 0) continue;
            touched[i] = true;
            clipFaces[i] = EdgeBevel.ClipBox(c.X, c.Y0, c.Z, c.X + 1f, c.Y1, c.Z + 1f, pls);
        }

        var full = new bool[n];
        for (int i = 0; i < n; i++)
        {
            if (!touched[i]) continue;
            RegionCell c = cells[i];
            full[i] = true;
            int[] ddx = { 1, -1, 0, 0 };
            int[] ddz = { 0, 0, 1, -1 };
            for (int k = 0; k < 4; k++)
            {
                long key = ((long)(c.X + ddx[k]) << 32) ^ (uint)(c.Z + ddz[k]);
                if (map.TryGetValue(key, out int ni)) full[ni] = true;
            }
        }

        for (int i = 0; i < n; i++)
        {
            RegionCell c = cells[i];
            if (c.Y1 <= c.Y0 + 1e-5f) continue;
            float x0 = c.X, x1 = c.X + 1;
            float z0 = c.Z, z1 = c.Z + 1;
            float y0 = c.Y0, y1 = c.Y1;

            if (touched[i])
            {
                List<FacePoly> fs = clipFaces[i];
                if (fs == null) continue;
                for (int fi = 0; fi < fs.Count; fi++)
                {
                    FacePoly fp = fs[fi];
                    if (fp?.Verts == null || fp.Verts.Count < 3) continue;
                    var idx = new int[fp.Verts.Count];
                    for (int j = 0; j < fp.Verts.Count; j++)
                    {
                        V3 v = fp.Verts[j];
                        idx[j] = m.Vert(v.X, v.Y, v.Z);
                    }
                    m.faces.Add(new Face
                    {
                        Idx = idx, Nx = fp.Nx, Ny = fp.Ny, Nz = fp.Nz, IsCap = fp.IsCap
                    });
                }
                continue;
            }

            if (full[i])
            {
                m.Quad(x0, y0, z0, x1, y1, z1, 3, 7, 6, 2, 0f, 1f, 0f);
                m.Quad(x0, y0, z0, x1, y1, z1, 0, 1, 5, 4, 0f, -1f, 0f);
                m.Quad(x0, y0, z0, x1, y1, z1, 1, 2, 6, 5, 1f, 0f, 0f);
                m.Quad(x0, y0, z0, x1, y1, z1, 0, 4, 7, 3, -1f, 0f, 0f);
                m.Quad(x0, y0, z0, x1, y1, z1, 4, 5, 6, 7, 0f, 0f, 1f);
                m.Quad(x0, y0, z0, x1, y1, z1, 0, 3, 2, 1, 0f, 0f, -1f);
                continue;
            }

            m.Quad(x0, y0, z0, x1, y1, z1, 3, 7, 6, 2, 0f, 1f, 0f);
            m.Quad(x0, y0, z0, x1, y1, z1, 0, 1, 5, 4, 0f, -1f, 0f);
            Side(m, map, cells, c, 1, 0, x1, true, y0, y1);
            Side(m, map, cells, c, -1, 0, x0, true, y0, y1);
            Side(m, map, cells, c, 0, 1, z1, false, y0, y1);
            Side(m, map, cells, c, 0, -1, z0, false, y0, y1);
        }
        return m;
    }

    private static void Side(VoxelRegionMesh m, Dictionary<long, int> map, List<RegionCell> cells,
        RegionCell c, int dx, int dz, float plane, bool isX, float y0, float y1)
    {
        int nx = c.X + dx, nz = c.Z + dz;
        float ny0 = 0f, ny1 = 0f;
        bool has = map.TryGetValue(((long)nx << 32) ^ (uint)nz, out int ni);
        if (has)
        {
            RegionCell n = cells[ni];
            ny0 = n.Y0;
            ny1 = n.Y1;
        }

        // 露在外面的高度段
        if (!has)
        {
            EmitSide(m, c, plane, isX, dx, dz, y0, y1);
            return;
        }
        if (y0 < ny0 - 1e-5f)
        {
            EmitSide(m, c, plane, isX, dx, dz, y0, Math.Min(y1, ny0));
        }
        if (y1 > ny1 + 1e-5f)
        {
            EmitSide(m, c, plane, isX, dx, dz, Math.Max(y0, ny1), y1);
        }
    }

    private static void EmitSide(VoxelRegionMesh m, RegionCell c, float plane, bool isX,
        int dx, int dz, float ya, float yb)
    {
        if (yb <= ya + 1e-5f) return;
        float x0 = c.X, x1 = c.X + 1;
        float z0 = c.Z, z1 = c.Z + 1;
        if (isX)
        {
            if (dx > 0)
                m.Quad(x0, ya, z0, x1, yb, z1, 1, 2, 6, 5, 1f, 0f, 0f);
            else
                m.Quad(x0, ya, z0, x1, yb, z1, 0, 4, 7, 3, -1f, 0f, 0f);
        }
        else
        {
            if (dz > 0)
                m.Quad(x0, ya, z0, x1, yb, z1, 4, 5, 6, 7, 0f, 0f, 1f);
            else
                m.Quad(x0, ya, z0, x1, yb, z1, 0, 3, 2, 1, 0f, 0f, -1f);
        }
    }

    /// <summary>整张网格按平面裁一次：所有面共用切出来的交点，切面按轮廓补成三角面。</summary>
    public void Clip(PlaneCut.Plane p)
    {
        if (faces.Count == 0) return;

        float minS = float.MaxValue, maxS = float.MinValue;
        for (int fi = 0; fi < faces.Count; fi++)
        {
            int[] idx = faces[fi].Idx;
            for (int j = 0; j < idx.Length; j++)
            {
                V3 v = Verts[idx[j]];
                float s = p.Signed(v.X, v.Y, v.Z);
                if (s < minS) minS = s;
                if (s > maxS) maxS = s;
            }
        }
        if (maxS <= Eps)
        {
            faces.Clear();
            return;
        }
        if (minS >= -Eps) return;

        var edgeInter = new Dictionary<long, int>();
        var newFaces = new List<Face>(faces.Count + 8);
        var cutEdges = new List<int[]>();

        for (int fi = 0; fi < faces.Count; fi++)
        {
            Face f = faces[fi];
            int[] idx = f.Idx;
            int n = idx.Length;
            var res = new List<int>(n + 2);
            for (int j = 0; j < n; j++)
            {
                int a = idx[j], b = idx[(j + 1) % n];
                V3 va = Verts[a], vb = Verts[b];
                float sa = p.Signed(va.X, va.Y, va.Z);
                float sb = p.Signed(vb.X, vb.Y, vb.Z);
                bool ina = sa >= -Eps;
                bool inb = sb >= -Eps;
                if (ina) AddRes(res, a);
                if (ina != inb)
                {
                    long ek = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    if (!edgeInter.TryGetValue(ek, out int vi))
                    {
                        float denom = sa - sb;
                        float t = Math.Abs(denom) < 1e-12f ? 0.5f : sa / denom;
                        if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
                        vi = Verts.Count;
                        Verts.Add(new V3(va.X + (vb.X - va.X) * t,
                            va.Y + (vb.Y - va.Y) * t, va.Z + (vb.Z - va.Z) * t));
                        edgeInter[ek] = vi;
                    }
                    AddRes(res, vi);
                }
            }
            if (res.Count > 1 && SamePos(res[0], res[res.Count - 1])) res.RemoveAt(res.Count - 1);
            if (res.Count < 3) continue;

            newFaces.Add(new Face { Idx = res.ToArray(), Nx = f.Nx, Ny = f.Ny, Nz = f.Nz, IsCap = f.IsCap });

            int rn = res.Count;
            for (int j = 0; j < rn; j++)
            {
                int a = res[j], b = res[(j + 1) % rn];
                if (a == b) continue;
                V3 va = Verts[a], vb = Verts[b];
                if (Math.Abs(p.Signed(va.X, va.Y, va.Z)) <= Eps * 4f
                    && Math.Abs(p.Signed(vb.X, vb.Y, vb.Z)) <= Eps * 4f)
                {
                    cutEdges.Add(new[] { a, b });
                }
            }
        }

        faces.Clear();
        faces.AddRange(newFaces);

        // 切口轮廓：把所有落在平面上的边串成闭环，再逐个面补上
        if (cutEdges.Count >= 3) AddCaps(p, cutEdges);
    }

    private void AddRes(List<int> res, int id)
    {
        if (res.Count > 0 && SamePos(res[res.Count - 1], id)) return;
        res.Add(id);
    }

    private bool SamePos(int a, int b)
    {
        if (a == b) return true;
        V3 va = Verts[a], vb = Verts[b];
        float dx = va.X - vb.X, dy = va.Y - vb.Y, dz = va.Z - vb.Z;
        return dx * dx + dy * dy + dz * dz < 1E-10f;
    }

    private void AddCaps(PlaneCut.Plane p, List<int[]> cutEdges)
    {
        // 去重边
        var uniq = new Dictionary<long, int[]>();
        for (int i = 0; i < cutEdges.Count; i++)
        {
            int a = cutEdges[i][0], b = cutEdges[i][1];
            long k = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
            if (!uniq.ContainsKey(k)) uniq[k] = new[] { a, b };
        }
        var edges = new List<int[]>(uniq.Values);
        var adj = new Dictionary<int, List<int>>();
        for (int i = 0; i < edges.Count; i++)
        {
            int a = edges[i][0], b = edges[i][1];
            if (!adj.TryGetValue(a, out var la)) adj[a] = la = new List<int>();
            if (!adj.TryGetValue(b, out var lb)) adj[b] = lb = new List<int>();
            la.Add(i); lb.Add(i);
        }
        var used = new bool[edges.Count];

        float nx = -p.Nx, ny = -p.Ny, nz = -p.Nz;
        for (int i = 0; i < edges.Count; i++)
        {
            if (used[i]) continue;
            // 沿未用边串一圈
            var loop = new List<int>();
            int startA = edges[i][0], startB = edges[i][1];
            used[i] = true;
            loop.Add(startA); loop.Add(startB);
            int cur = startB;
            while (true)
            {
                int nextEdge = -1;
                if (adj.TryGetValue(cur, out var lst))
                {
                    for (int j = 0; j < lst.Count; j++)
                    {
                        int ei = lst[j];
                        if (!used[ei]) { nextEdge = ei; break; }
                    }
                }
                if (nextEdge < 0) break;
                used[nextEdge] = true;
                int na = edges[nextEdge][0], nb = edges[nextEdge][1];
                int nxt = na == cur ? nb : na;
                if (nxt == loop[0]) break;
                loop.Add(nxt);
                cur = nxt;
                if (loop.Count > 4096) break;
            }
            if (loop.Count >= 3) AddCapLoop(loop, nx, ny, nz);
        }
    }

    private void AddCapLoop(List<int> loop, float nx, float ny, float nz)
    {
        // 平面内正交基
        float hx = Math.Abs(ny) < 0.9f ? 0f : 1f;
        float hy = Math.Abs(ny) < 0.9f ? 1f : 0f;
        float hz = 0f;
        float ux = hy * nz - hz * ny, uy = hz * nx - hx * nz, uz = hx * ny - hy * nx;
        float ul = (float)Math.Sqrt(ux * ux + uy * uy + uz * uz);
        if (ul < 1e-6f) return;
        ux /= ul; uy /= ul; uz /= ul;
        float vx = ny * uz - nz * uy, vy = nz * ux - nx * uz, vz = nx * uy - ny * ux;

        float cx = 0f, cy = 0f, cz = 0f;
        for (int i = 0; i < loop.Count; i++)
        {
            V3 v = Verts[loop[i]];
            cx += v.X; cy += v.Y; cz += v.Z;
        }
        cx /= loop.Count; cy /= loop.Count; cz /= loop.Count;

        var px = new float[loop.Count];
        var py = new float[loop.Count];
        for (int i = 0; i < loop.Count; i++)
        {
            V3 v = Verts[loop[i]];
            float dx = v.X - cx, dy = v.Y - cy, dz = v.Z - cz;
            px[i] = dx * ux + dy * uy + dz * uz;
            py[i] = dx * vx + dy * vy + dz * vz;
        }
        float area = 0f;
        for (int i = 0; i < loop.Count; i++)
        {
            int j = (i + 1) % loop.Count;
            area += px[i] * py[j] - px[j] * py[i];
        }
        if (Math.Abs(area) < 1e-6f) return;
        if (area < 0f)
        {
            loop.Reverse();
            Array.Reverse(px); Array.Reverse(py);
        }

        // 耳切三角化（凹切口也正确）
        var rem = new List<int>(loop.Count);
        for (int i = 0; i < loop.Count; i++) rem.Add(i);
        int guard = 0;
        while (rem.Count > 3 && guard++ < 4096)
        {
            bool clipped = false;
            for (int i = 0; i < rem.Count; i++)
            {
                int ia = rem[(i + rem.Count - 1) % rem.Count];
                int ib = rem[i];
                int ic = rem[(i + 1) % rem.Count];
                float cr = (px[ib] - px[ia]) * (py[ic] - py[ib]) - (py[ib] - py[ia]) * (px[ic] - px[ib]);
                if (cr <= 1e-7f) continue;
                bool contains = false;
                for (int j = 0; j < rem.Count; j++)
                {
                    int ip = rem[j];
                    if (ip == ia || ip == ib || ip == ic) continue;
                    if (PointInTri(px[ip], py[ip], px[ia], py[ia], px[ib], py[ib], px[ic], py[ic]))
                    {
                        contains = true;
                        break;
                    }
                }
                if (contains) continue;
                AddTri(loop[ia], loop[ib], loop[ic], nx, ny, nz);
                rem.RemoveAt(i);
                clipped = true;
                break;
            }
            if (!clipped) break;
        }
        if (rem.Count == 3) AddTri(loop[rem[0]], loop[rem[1]], loop[rem[2]], nx, ny, nz);
        else if (rem.Count > 3)
        {
            for (int i = 1; i + 1 < rem.Count; i++)
                AddTri(loop[rem[0]], loop[rem[i]], loop[rem[i + 1]], nx, ny, nz);
        }
    }

    private void AddTri(int a, int b, int c, float nx, float ny, float nz)
    {
        faces.Add(new Face { Idx = new[] { a, b, c }, Nx = nx, Ny = ny, Nz = nz, IsCap = true });
    }

    private static bool PointInTri(float px, float py, float ax, float ay, float bx, float by, float cx, float cy)
    {
        float d1 = (px - bx) * (ay - by) - (ax - bx) * (py - by);
        float d2 = (px - cx) * (by - cy) - (bx - cx) * (py - cy);
        float d3 = (px - ax) * (cy - ay) - (cx - ax) * (py - ay);
        bool neg = d1 < 0f || d2 < 0f || d3 < 0f;
        bool pos = d1 > 0f || d2 > 0f || d3 > 0f;
        return !(neg && pos);
    }

    /// <summary>整网套一次刚体变换：所有顶点共用这一个矩阵（含 Y/向下折），相对位置和形状不变。</summary>
    public void ApplyXform(SecXform xf)
    {
        if (xf.IsIdent) return;
        for (int i = 0; i < Verts.Count; i++)
        {
            V3 v = Verts[i];
            xf.Apply3(v.X, v.Y, v.Z, out float ox, out float oy, out float oz);
            v.X = ox;
            v.Y = oy;
            v.Z = oz;
        }
        for (int i = 0; i < faces.Count; i++)
        {
            Face f = faces[i];
            xf.Vec3(f.Nx, f.Ny, f.Nz, out float onx, out float ony, out float onz);
            f.Nx = onx;
            f.Ny = ony;
            f.Nz = onz;
        }
    }

    /// <summary>取出面多边形给预览绘制（顶点是同一份网格对象）。</summary>
    public void Emit(Action<FacePoly> paint)
    {
        for (int i = 0; i < faces.Count; i++)
        {
            Face f = faces[i];
            var poly = new FacePoly
            {
                Verts = new List<V3>(f.Idx.Length),
                Nx = f.Nx,
                Ny = f.Ny,
                Nz = f.Nz,
                IsCap = f.IsCap
            };
            for (int j = 0; j < f.Idx.Length; j++) poly.Verts.Add(Verts[f.Idx[j]]);
            paint(poly);
        }
    }
}