using System;
using System.Collections.Generic;

namespace Freeforge;

/// <summary>预览空间点。</summary>
internal sealed class V3
{
    public float X;
    public float Y;
    public float Z;

    public V3(float x, float y, float z)
    {
        X = x;
        Y = y;
        Z = z;
    }
}

/// <summary>一个凸多边形面（预览几何），带外法线。</summary>
internal sealed class FacePoly
{
    public List<V3> Verts;
    public float Nx;
    public float Ny;
    public float Nz;
		public bool IsCap;
    /// <summary>可选：逐顶点法线（每个顶点 3 个 float，与 Verts 同序）；null = 整面用面法线。</summary>
    public float[] VN;
}

/// <summary>
/// 凸多面体按平面裁剪。纯几何计算，不涉及渲染，供精修预览把体素盒切出平整切面用。
/// </summary>
internal static class PlaneClip
{
    public const float Eps = 1E-05f;

    public static void AddUniquePoint(List<V3> list, V3 p)
    {
        for (int i = 0; i < list.Count; i++)
        {
            float dx = list[i].X - p.X;
            float dy = list[i].Y - p.Y;
            float dz = list[i].Z - p.Z;
            if (dx * dx + dy * dy + dz * dz < 1E-08f)
            {
                return;
            }
        }
        list.Add(p);
    }

    public static List<V3> ClipPolyVerts(List<V3> poly, PlaneCut.Plane plane)
    {
        List<V3> result = new List<V3>(poly.Count + 1);
        int n = poly.Count;
        for (int i = 0; i < n; i++)
        {
            V3 a = poly[i];
            V3 b = poly[(i + 1) % n];
            float sa = plane.Signed(a.X, a.Y, a.Z);
            float sb = plane.Signed(b.X, b.Y, b.Z);
            bool inA = sa >= -Eps;
            bool inB = sb >= -Eps;
            if (inA)
            {
                result.Add(a);
            }
            if (inA != inB)
            {
                float denom = sa - sb;
                float t = ((Math.Abs(denom) < 1E-12f) ? 0.5f : (sa / denom));
                if (t < 0f)
                {
                    t = 0f;
                }
                else if (t > 1f)
                {
                    t = 1f;
                }
                result.Add(new V3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t));
            }
        }
        List<V3> clean = new List<V3>(result.Count);
        for (int i = 0; i < result.Count; i++)
        {
            if (clean.Count == 0)
            {
                clean.Add(result[i]);
                continue;
            }
            V3 last = clean[clean.Count - 1];
            float dx = last.X - result[i].X;
            float dy = last.Y - result[i].Y;
            float dz = last.Z - result[i].Z;
            if (dx * dx + dy * dy + dz * dz > 1E-10f)
            {
                clean.Add(result[i]);
            }
        }
        if (clean.Count > 1)
        {
            V3 first = clean[0];
            V3 last2 = clean[clean.Count - 1];
            float dx2 = first.X - last2.X;
            float dy2 = first.Y - last2.Y;
            float dz2 = first.Z - last2.Z;
            if (dx2 * dx2 + dy2 * dy2 + dz2 * dz2 <= 1E-10f)
            {
                clean.RemoveAt(clean.Count - 1);
            }
        }
        return clean;
    }

    /// <summary>裁剪一个凸多面体（若干面），保留平面正侧，并把切口补成一个面。</summary>
    public static List<FacePoly> ClipPolyhedron(List<FacePoly> faces, PlaneCut.Plane plane)
    {
        float minS = float.MaxValue;
        float maxS = float.MinValue;
        for (int i = 0; i < faces.Count; i++)
        {
            List<V3> vs = faces[i].Verts;
            for (int j = 0; j < vs.Count; j++)
            {
                float s = plane.Signed(vs[j].X, vs[j].Y, vs[j].Z);
                if (s < minS)
                {
                    minS = s;
                }
                if (s > maxS)
                {
                    maxS = s;
                }
            }
        }
        if (maxS <= Eps)
        {
            return new List<FacePoly>();
        }
        if (minS >= -Eps)
        {
            return faces;
        }
        List<FacePoly> result = new List<FacePoly>(faces.Count + 1);
        List<V3> sect = new List<V3>();
        for (int i = 0; i < faces.Count; i++)
        {
            List<V3> vs = faces[i].Verts;
            int n = vs.Count;
            for (int j = 0; j < n; j++)
            {
                V3 a = vs[j];
                V3 b = vs[(j + 1) % n];
                float sa = plane.Signed(a.X, a.Y, a.Z);
                float sb = plane.Signed(b.X, b.Y, b.Z);
                if (Math.Abs(sa) <= Eps)
                {
                    AddUniquePoint(sect, a);
                }
                if ((sa > Eps && sb < -Eps) || (sa < -Eps && sb > Eps))
                {
                    float t = sa / (sa - sb);
                    AddUniquePoint(sect, new V3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t));
                }
            }
            List<V3> clipped = ClipPolyVerts(vs, plane);
            if (clipped.Count >= 3)
            {
                result.Add(new FacePoly
                {
                    Verts = clipped,
                    Nx = faces[i].Nx,
                    Ny = faces[i].Ny,
                    Nz = faces[i].Nz,
                    IsCap = faces[i].IsCap
                });
            }
        }
        if (sect.Count >= 3)
        {
            float nx = 0f - plane.Nx;
            float ny = 0f - plane.Ny;
            float nz = 0f - plane.Nz;
            float rx = ((Math.Abs(ny) < 0.9f) ? 0f : 1f);
            float ry = ((Math.Abs(ny) < 0.9f) ? 1f : 0f);
            float rz = 0f;
            float ux = ry * nz - rz * ny;
            float uy = rz * nx - rx * nz;
            float uz = rx * ny - ry * nx;
            float ul = (float)Math.Sqrt(ux * ux + uy * uy + uz * uz);
            if (ul > 1E-06f)
            {
                ux /= ul;
                uy /= ul;
                uz /= ul;
                float vx = ny * uz - nz * uy;
                float vy = nz * ux - nx * uz;
                float vz = nx * uy - ny * ux;
                float cx = 0f;
                float cy = 0f;
                float cz = 0f;
                for (int i = 0; i < sect.Count; i++)
                {
                    cx += sect[i].X;
                    cy += sect[i].Y;
                    cz += sect[i].Z;
                }
                cx /= (float)sect.Count;
                cy /= (float)sect.Count;
                cz /= (float)sect.Count;
                List<KeyValuePair<float, V3>> sorted = new List<KeyValuePair<float, V3>>(sect.Count);
                for (int i = 0; i < sect.Count; i++)
                {
                    float dx = sect[i].X - cx;
                    float dy = sect[i].Y - cy;
                    float dz = sect[i].Z - cz;
                    float ang = (float)Math.Atan2(dx * vx + dy * vy + dz * vz, dx * ux + dy * uy + dz * uz);
                    sorted.Add(new KeyValuePair<float, V3>(ang, sect[i]));
                }
                sorted.Sort((KeyValuePair<float, V3> a, KeyValuePair<float, V3> b) => a.Key.CompareTo(b.Key));
                List<V3> cap = new List<V3>(sorted.Count);
                for (int i = 0; i < sorted.Count; i++)
                {
                    cap.Add(sorted[i].Value);
                }
                result.Add(new FacePoly
                {
                    Verts = cap,
                    Nx = nx,
				IsCap = true,
                    Ny = ny,
                    Nz = nz
                });
            }
        }
        return result;
    }
}