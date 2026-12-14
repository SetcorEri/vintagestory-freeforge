/// <summary>
/// 数学平面切割：用平面裁掉模型的一侧，保留另一侧。
/// 平面统一约定：n·p + d >= 0 为保留侧，< 0 为删除侧；法线已归一化。
/// 切割面就是该平面本身，不做任何平滑、羽化、倒角或凹凸处理。
/// </summary>

using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace Freeforge;

public static class PlaneCut
{
	public struct Plane
	{
		public float Nx;

		public float Ny;

		public float Nz;

		public float D;

		public float Signed(float x, float y, float z)
		{
			return Nx * x + Ny * y + Nz * z + D;
		}

		public Plane Flipped()
		{
			Plane result = this;
			result.Nx = 0f - Nx;
			result.Ny = 0f - Ny;
			result.Nz = 0f - Nz;
			result.D = 0f - D;
			return result;
		}

		public bool Normalize()
		{
			float num = (float)Math.Sqrt(Nx * Nx + Ny * Ny + Nz * Nz);
			if (num < 1E-06f || float.IsNaN(num) || float.IsInfinity(num))
			{
				return false;
			}
			Nx /= num;
			Ny /= num;
			Nz /= num;
			D /= num;
			return true;
		}

		public float[] ToArray()
		{
			return new float[4] { Nx, Ny, Nz, D };
		}
	}

	/// <summary>由两个模型空间点和当前视线方向确定平面（法线 = (P2-P1) × 视线）。</summary>
	public static bool TryPlaneFromPoints(float p1x, float p1y, float p1z, float p2x, float p2y, float p2z, float vx, float vy, float vz, out Plane plane)
	{
		plane = default(Plane);
		float ax = p2x - p1x;
		float ay = p2y - p1y;
		float az = p2z - p1z;
		float nx = ay * vz - az * vy;
		float ny = az * vx - ax * vz;
		float nz = ax * vy - ay * vx;
		float len = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
		if (len < 1E-06f || float.IsNaN(len) || float.IsInfinity(len))
		{
			return false;
		}
		nx /= len;
		ny /= len;
		nz /= len;
		plane = new Plane
		{
			Nx = nx,
			Ny = ny,
			Nz = nz,
			D = 0f - (nx * p1x + ny * p1y + nz * p1z)
		};
		return true;
	}

	/// <summary>把点 p 朝向的一侧设为删除侧，返回删侧为负、保留侧为正的平面。</summary>
	public static Plane OrientRemovedSide(Plane plane, float px, float py, float pz)
	{
		if (plane.Signed(px, py, pz) > 0f)
		{
			return plane.Flipped();
		}
		return plane;
	}

	/// <summary>模型空间平面转预览坐标（预览坐标 = 模型坐标 × 64，y 轴加上 0.625 与 MinLo 偏移）。</summary>
	public static Plane ToPreview(Plane plane, int minLo)
	{
		return new Plane
		{
			Nx = plane.Nx,
			Ny = plane.Ny,
			Nz = plane.Nz,
			D = plane.Ny * (40f + 4f * minLo) + 64f * plane.D
		};
	}

	/// <summary>模型平面在 Z 镜像后的平面。镜像：z' = Wid/8 - z。</summary>
	public static Plane MirrorZ(Plane plane, int wid)
	{
		return new Plane
		{
			Nx = plane.Nx,
			Ny = plane.Ny,
			Nz = 0f - plane.Nz,
			D = plane.D + plane.Nz * ((float)wid / 8f)
		};
	}

	/// <summary>平面数组校验、归一化。</summary>
	public static bool TryRead(float[] a, out Plane plane)
	{
		plane = default(Plane);
		if (a == null || a.Length < 4)
		{
			return false;
		}
		plane = new Plane
		{
			Nx = a[0],
			Ny = a[1],
			Nz = a[2],
			D = a[3]
		};
		return plane.Normalize();
	}

	/// <summary>1/64 子格中心在模型空间的位置（y 取厚度中线）。</summary>
	public static float CellCenterX(int subX)
	{
		return ((float)subX + 0.5f) / 64f;
	}

	public static float CellCenterZ(int subZ)
	{
		return ((float)subZ + 0.5f) / 64f;
	}

	public static float CellCenterY(int minLo, int thkSub)
	{
		return 0.625f + ((float)minLo * 4f + (float)thkSub * 0.5f) / 64f;
	}

	private struct V
	{
		public float X;

		public float Y;

		public float Z;

		public float U;

		public float Vv;

		public int Flags;

		public byte R;

		public byte G;

		public byte B;

		public byte A;

		public byte Custom;
	}

	private sealed class Tri
	{
		public V[] Pts;

		public int Tex;

		public byte Face;
	}

	private struct Seg
	{
		public V A;

		public V B;
	}

	/// <summary>
	/// 用一串平面裁剪渲染网格：逐平面裁掉负侧，并在切面上生成平直封盖。
	/// 输入/输出都是每四边形 4 顶点 + 6 索引的布局（Surface Nets / EmitCubes 同款）。
	/// 封盖顶点使用材质图集贴图，UV 固定取图集块中心，法线严格等于切面法线。
	/// </summary>
	public static MeshData ClipMesh(MeshData src, List<float[]> planes, int capTextureId, float capU, float capV)
	{
		if (src == null || planes == null || planes.Count == 0)
		{
			return src;
		}
		List<Plane> list = new List<Plane>();
		for (int i = 0; i < planes.Count; i++)
		{
			if (TryRead(planes[i], out var plane))
			{
				list.Add(plane);
			}
		}
		if (list.Count == 0)
		{
			return src;
		}
		return ClipMesh(src, list, capTextureId, capU, capV);
	}

	public static MeshData ClipMesh(MeshData src, List<Plane> planes, int capTextureId, float capU, float capV)
	{
		if (src == null || planes == null || planes.Count == 0)
		{
			return src;
		}
		int quadCount = src.VerticesCount / 4;
		List<Tri> tris = new List<Tri>(quadCount * 2);
		for (int q = 0; q < quadCount; q++)
		{
			int v0 = q * 4;
			V[] arr = new V[4];
			for (int k = 0; k < 4; k++)
			{
				arr[k] = ReadVertex(src, v0 + k);
			}
			int tex = ((src.TextureIds != null && src.TextureIds.Length != 0) ? ((q < src.TextureIds.Length) ? src.TextureIds[q] : src.TextureIds[0]) : capTextureId);
			byte face = ((src.XyzFaces != null && q < src.XyzFaces.Length) ? src.XyzFaces[q] : ((byte)0));
			AddTriangleIfValid(tris, new V[3] { arr[0], arr[1], arr[2] }, tex, face);
			AddTriangleIfValid(tris, new V[3] { arr[0], arr[2], arr[3] }, tex, face);
		}
		for (int pi = 0; pi < planes.Count; pi++)
		{
			Plane plane = planes[pi];
			List<Tri> next = new List<Tri>(tris.Count + 16);
			List<Seg> segs = new List<Seg>();
			for (int i = 0; i < tris.Count; i++)
			{
				Tri tri = tris[i];
				List<V> poly = new List<V>(tri.Pts);
				List<V> clipped = ClipOne(poly, plane, segs);
				if (clipped != null && clipped.Count >= 3)
				{
					Tri nt = new Tri
					{
						Pts = clipped.ToArray(),
						Tex = tri.Tex,
						Face = tri.Face
					};
					if (!IsDegenerate(nt.Pts))
					{
						next.Add(nt);
					}
				}
			}
			AddCaps(next, segs, plane, capTextureId, capU, capV);
			tris = next;
			segs.Clear();
		}
		int outQuads = 0;
		for (int i = 0; i < tris.Count; i++)
		{
			if (tris[i].Pts.Length >= 3 && !IsDegenerate(tris[i].Pts))
			{
				outQuads += tris[i].Pts.Length - 2;
			}
		}
		if (outQuads == 0)
		{
			return null;
		}
		int totalVerts = outQuads * 4;
		int totalIndices = outQuads * 6;
		MeshData outMesh = new MeshData(totalVerts, totalIndices, false, true, true, true);
		outMesh.XyzFaces = new byte[outQuads];
		outMesh.XyzFacesCount = outQuads;
		CustomMeshDataPartByte cb = new CustomMeshDataPartByte();
		cb.Conversion = (DataConversion)1;
		cb.Count = totalVerts;
		cb.InterleaveSizes = new int[1] { 1 };
		cb.InterleaveOffsets = new int[1];
		cb.InterleaveStride = 1;
		cb.Values = new byte[totalVerts];
		outMesh.CustomBytes = cb;
		int vOut = 0;
		int iOut = 0;
		int qOut = 0;
		for (int t = 0; t < tris.Count; t++)
		{
			Tri tri = tris[t];
			if (tri.Pts.Length < 3 || IsDegenerate(tri.Pts))
			{
				continue;
			}
			for (int k = 1; k + 1 < tri.Pts.Length; k++)
			{
				WriteOutVertex(outMesh, vOut, tri.Pts[0]);
				WriteOutVertex(outMesh, vOut + 1, tri.Pts[k]);
				WriteOutVertex(outMesh, vOut + 2, tri.Pts[k + 1]);
				WriteOutVertex(outMesh, vOut + 3, tri.Pts[k + 1]);
				outMesh.Indices[iOut++] = vOut;
				outMesh.Indices[iOut++] = vOut + 1;
				outMesh.Indices[iOut++] = vOut + 2;
				outMesh.Indices[iOut++] = vOut;
				outMesh.Indices[iOut++] = vOut + 2;
				outMesh.Indices[iOut++] = vOut + 3;
				outMesh.XyzFaces[qOut] = tri.Face;
				outMesh.AddTextureId(tri.Tex);
				vOut += 4;
				qOut++;
			}
		}
		outMesh.VerticesCount = vOut;
		outMesh.IndicesCount = iOut;
		return outMesh;
	}

	private static void AddTriangleIfValid(List<Tri> tris, V[] pts, int tex, byte face)
	{
		if (IsDegenerate(pts))
		{
			return;
		}
		tris.Add(new Tri
		{
			Pts = pts,
			Tex = tex,
			Face = face
		});
	}

	private static V ReadVertex(MeshData src, int vi)
	{
		bool hasUv = src.Uv != null && src.Uv.Length >= (vi + 1) * 2;
		bool hasFlags = src.Flags != null && src.Flags.Length > vi;
		bool hasRgba = src.Rgba != null && src.Rgba.Length >= (vi + 1) * 4;
		byte[] custom = ((src.CustomBytes != null && src.CustomBytes.Values != null && src.CustomBytes.Values.Length > vi) ? src.CustomBytes.Values : null);
		return new V
		{
			X = src.xyz[vi * 3],
			Y = src.xyz[vi * 3 + 1],
			Z = src.xyz[vi * 3 + 2],
			U = (hasUv ? src.Uv[vi * 2] : 0f),
			Vv = (hasUv ? src.Uv[vi * 2 + 1] : 0f),
			Flags = (hasFlags ? src.Flags[vi] : 0),
			R = (hasRgba ? src.Rgba[vi * 4] : byte.MaxValue),
			G = (hasRgba ? src.Rgba[vi * 4 + 1] : byte.MaxValue),
			B = (hasRgba ? src.Rgba[vi * 4 + 2] : byte.MaxValue),
			A = (hasRgba ? src.Rgba[vi * 4 + 3] : byte.MaxValue),
			Custom = ((custom != null) ? custom[vi] : ((byte)0))
		};
	}

	private static void WriteOutVertex(MeshData mesh, int vi, V v)
	{
		mesh.xyz[vi * 3] = v.X;
		mesh.xyz[vi * 3 + 1] = v.Y;
		mesh.xyz[vi * 3 + 2] = v.Z;
		mesh.Uv[vi * 2] = v.U;
		mesh.Uv[vi * 2 + 1] = v.Vv;
		mesh.Flags[vi] = v.Flags;
		mesh.Rgba[vi * 4] = v.R;
		mesh.Rgba[vi * 4 + 1] = v.G;
		mesh.Rgba[vi * 4 + 2] = v.B;
		mesh.Rgba[vi * 4 + 3] = v.A;
		mesh.CustomBytes.Values[vi] = v.Custom;
	}

	private static bool IsDegenerate(V[] pts)
	{
		if (pts.Length < 3)
		{
			return true;
		}
		double ax = pts[0].X;
		double ay = pts[0].Y;
		double az = pts[0].Z;
		double area = 0.0;
		for (int i = 1; i + 1 < pts.Length; i++)
		{
			double bx = pts[i].X - ax;
			double by = pts[i].Y - ay;
			double bz = pts[i].Z - az;
			double cx = pts[i + 1].X - ax;
			double cy = pts[i + 1].Y - ay;
			double cz = pts[i + 1].Z - az;
			double nx = by * cz - bz * cy;
			double ny = bz * cx - bx * cz;
			double nz = bx * cy - by * cx;
			area += Math.Sqrt(nx * nx + ny * ny + nz * nz);
		}
		return area < 1E-10;
	}

	private static List<V> ClipOne(List<V> poly, Plane plane, List<Seg> segs)
	{
		int n = poly.Count;
		float[] s = new float[n];
		int inside = 0;
		int onCount = 0;
		for (int i = 0; i < n; i++)
		{
			s[i] = plane.Signed(poly[i].X, poly[i].Y, poly[i].Z);
			if (s[i] >= -1E-06f)
			{
				inside++;
			}
			if (Math.Abs(s[i]) <= 1E-05f)
			{
				onCount++;
			}
		}
		if (inside == 0)
		{
			return null;
		}
		if (inside == n)
		{
			// 贴着平面共面的三角形不重复封盖。
			if (onCount < n)
			{
				for (int i = 0; i < n; i++)
				{
					V a = poly[i];
					V b = poly[(i + 1) % n];
					if (Math.Abs(s[i]) <= 1E-05f && Math.Abs(s[(i + 1) % n]) <= 1E-05f && Dist2(a, b) > 1E-14f)
					{
						segs.Add(new Seg { A = a, B = b });
					}
				}
			}
			return poly;
		}
		List<V> result = new List<V>(n + 2);
		for (int i = 0; i < n; i++)
		{
			int j = (i + 1) % n;
			bool inA = s[i] >= -1E-06f;
			bool inB = s[j] >= -1E-06f;
			if (inA)
			{
				result.Add(poly[i]);
			}
			if (inA != inB)
			{
				float denom = s[i] - s[j];
				float t = (Math.Abs(denom) < 1E-12f) ? 0.5f : (s[i] / denom);
				if (t < 0f)
				{
					t = 0f;
				}
				else if (t > 1f)
				{
					t = 1f;
				}
				result.Add(Lerp(poly[i], poly[j], t));
			}
		}
		// 去掉相邻重复点。
		List<V> clean = new List<V>(result.Count);
		for (int i = 0; i < result.Count; i++)
		{
			if (clean.Count == 0 || Dist2(clean[clean.Count - 1], result[i]) > 1E-14f)
			{
				clean.Add(result[i]);
			}
		}
		if (clean.Count > 1 && Dist2(clean[0], clean[clean.Count - 1]) <= 1E-14f)
		{
			clean.RemoveAt(clean.Count - 1);
		}
		if (clean.Count < 3)
		{
			return null;
		}
		for (int i = 0; i < clean.Count; i++)
		{
			V a = clean[i];
			V b = clean[(i + 1) % clean.Count];
			if (Math.Abs(plane.Signed(a.X, a.Y, a.Z)) <= 1E-05f && Math.Abs(plane.Signed(b.X, b.Y, b.Z)) <= 1E-05f && Dist2(a, b) > 1E-14f)
			{
				segs.Add(new Seg { A = a, B = b });
			}
		}
		return clean;
	}

	private static V Lerp(V a, V b, float t)
	{
		return new V
		{
			X = a.X + (b.X - a.X) * t,
			Y = a.Y + (b.Y - a.Y) * t,
			Z = a.Z + (b.Z - a.Z) * t,
			U = a.U + (b.U - a.U) * t,
			Vv = a.Vv + (b.Vv - a.Vv) * t,
			Flags = ((t < 0.5f) ? a.Flags : b.Flags),
			R = ((t < 0.5f) ? a.R : b.R),
			G = ((t < 0.5f) ? a.G : b.G),
			B = ((t < 0.5f) ? a.B : b.B),
			A = ((t < 0.5f) ? a.A : b.A),
			Custom = ((t < 0.5f) ? a.Custom : b.Custom)
		};
	}

	private static float Dist2(V a, V b)
	{
		float dx = a.X - b.X;
		float dy = a.Y - b.Y;
		float dz = a.Z - b.Z;
		return dx * dx + dy * dy + dz * dz;
	}

	private static (int, int, int) Key(V v)
	{
		return ((int)Math.Round((double)v.X * 4096.0), (int)Math.Round((double)v.Y * 4096.0), (int)Math.Round((double)v.Z * 4096.0));
	}

	private static void AddCaps(List<Tri> outTris, List<Seg> segs, Plane plane, int capTextureId, float capU, float capV)
	{
		if (segs.Count < 3)
		{
			return;
		}
		Dictionary<(int, int, int), List<int>> map = new Dictionary<(int, int, int), List<int>>();
		for (int i = 0; i < segs.Count; i++)
		{
			var ka = Key(segs[i].A);
			var kb = Key(segs[i].B);
			if (ka.Equals(kb))
			{
				continue;
			}
			if (!map.TryGetValue(ka, out var la))
			{
				la = new List<int>();
				map[ka] = la;
			}
			la.Add(i);
			if (!map.TryGetValue(kb, out var lb))
			{
				lb = new List<int>();
				map[kb] = lb;
			}
			lb.Add(i);
		}
		bool[] used = new bool[segs.Count];
		for (int i = 0; i < segs.Count; i++)
		{
			if (used[i])
			{
				continue;
			}
			used[i] = true;
			var startKey = Key(segs[i].A);
			var curKey = Key(segs[i].B);
			List<V> loop = new List<V>();
			loop.Add(segs[i].A);
			loop.Add(segs[i].B);
			bool closed = curKey.Equals(startKey);
			int guard = 0;
			while (!closed && guard++ < segs.Count + 2)
			{
				if (!map.TryGetValue(curKey, out var list))
				{
					break;
				}
				int nextIdx = -1;
				for (int j = 0; j < list.Count; j++)
				{
					if (!used[list[j]])
					{
						nextIdx = list[j];
						break;
					}
				}
				if (nextIdx < 0)
				{
					break;
				}
				used[nextIdx] = true;
				Seg seg = segs[nextIdx];
				V other = Key(seg.A).Equals(curKey) ? seg.B : seg.A;
				var otherKey = Key(other);
				if (otherKey.Equals(startKey))
				{
					closed = true;
				}
				else
				{
					loop.Add(other);
					curKey = otherKey;
				}
			}
			if (!closed || loop.Count < 3)
			{
				continue;
			}
			TriangulateCap(outTris, loop, plane, capTextureId, capU, capV);
		}
	}

	private static void TriangulateCap(List<Tri> outTris, List<V> loop, Plane plane, int capTextureId, float capU, float capV)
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
		if (ul < 1E-06f)
		{
			return;
		}
		ux /= ul;
		uy /= ul;
		uz /= ul;
		float vx = ny * uz - nz * uy;
		float vy = nz * ux - nx * uz;
		float vz = nx * uy - ny * ux;
		int n = loop.Count;
		float[] px = new float[n];
		float[] py = new float[n];
		double area = 0.0;
		for (int i = 0; i < n; i++)
		{
			px[i] = loop[i].X * ux + loop[i].Y * uy + loop[i].Z * uz;
			py[i] = loop[i].X * vx + loop[i].Y * vy + loop[i].Z * vz;
		}
		for (int i = 0; i < n; i++)
		{
			int j = (i + 1) % n;
			area += (double)px[i] * py[j] - (double)px[j] * py[i];
		}
		List<int> idx = new List<int>(n);
		for (int i = 0; i < n; i++)
		{
			idx.Add((area >= 0.0) ? i : (n - 1 - i));
		}
		int flags = VertexFlags.PackNormal((double)nx, (double)ny, (double)nz);
		byte face = FaceOfNormal(nx, ny, nz);
		int guard = 0;
		while (idx.Count > 3 && guard++ < n * n + 10)
		{
			bool clipped = false;
			for (int i = 0; i < idx.Count; i++)
			{
				int ia = idx[(i + idx.Count - 1) % idx.Count];
				int ib = idx[i];
				int ic = idx[(i + 1) % idx.Count];
				float ax = px[ia];
				float ay = py[ia];
				float bx = px[ib];
				float by = py[ib];
				float cx = px[ic];
				float cy = py[ic];
				float cross = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
				if (cross <= 1E-12f)
				{
					continue;
				}
				bool anyInside = false;
				for (int k = 0; k < idx.Count; k++)
				{
					int kk = idx[k];
					if (kk == ia || kk == ib || kk == ic)
					{
						continue;
					}
					float ppx = px[kk];
					float ppy = py[kk];
					float c1 = (bx - ax) * (ppy - ay) - (by - ay) * (ppx - ax);
					float c2 = (cx - bx) * (ppy - by) - (cy - by) * (ppx - bx);
					float c3 = (ax - cx) * (ppy - cy) - (ay - cy) * (ppx - cx);
					if (c1 > 1E-9f && c2 > 1E-9f && c3 > 1E-9f)
					{
						anyInside = true;
						break;
					}
				}
				if (anyInside)
				{
					continue;
				}
				outTris.Add(new Tri
				{
					Pts = new V[3] { CapVertex(loop[ia], flags, capU, capV), CapVertex(loop[ib], flags, capU, capV), CapVertex(loop[ic], flags, capU, capV) },
					Tex = capTextureId,
					Face = face
				});
				idx.RemoveAt(i);
				clipped = true;
				break;
			}
			if (!clipped)
			{
				break;
			}
		}
		if (idx.Count == 3)
		{
			int ia = idx[0];
			int ib = idx[1];
			int ic = idx[2];
			float cross = (px[ib] - px[ia]) * (py[ic] - py[ia]) - (py[ib] - py[ia]) * (px[ic] - px[ia]);
			if (Math.Abs(cross) > 1E-12f)
			{
				V[] pts = new V[3]
				{
					CapVertex(loop[ia], flags, capU, capV),
					CapVertex(loop[ib], flags, capU, capV),
					CapVertex(loop[ic], flags, capU, capV)
				};
				if (cross < 0f)
				{
					V tmp = pts[1];
					pts[1] = pts[2];
					pts[2] = tmp;
				}
				outTris.Add(new Tri { Pts = pts, Tex = capTextureId, Face = face });
			}
		}
		if (idx.Count > 3)
		{
			// 退化多边形兜底：以 0 号点扇形三角化。
			for (int i = 1; i + 1 < idx.Count; i++)
			{
				int ia = idx[0];
				int ib = idx[i];
				int ic = idx[i + 1];
				float cross = (px[ib] - px[ia]) * (py[ic] - py[ia]) - (py[ib] - py[ia]) * (px[ic] - px[ia]);
				if (Math.Abs(cross) > 1E-12f)
				{
					V[] pts = new V[3]
					{
						CapVertex(loop[ia], flags, capU, capV),
						CapVertex(loop[ib], flags, capU, capV),
						CapVertex(loop[ic], flags, capU, capV)
					};
					if (cross < 0f)
					{
						V tmp = pts[1];
						pts[1] = pts[2];
						pts[2] = tmp;
					}
					outTris.Add(new Tri { Pts = pts, Tex = capTextureId, Face = face });
				}
			}
		}
	}

	private static V CapVertex(V src, int flags, float capU, float capV)
	{
		return new V
		{
			X = src.X,
			Y = src.Y,
			Z = src.Z,
			U = capU,
			Vv = capV,
			Flags = flags,
			R = byte.MaxValue,
			G = byte.MaxValue,
			B = byte.MaxValue,
			A = byte.MaxValue,
			Custom = 0
		};
	}

	private static byte FaceOfNormal(float nx, float ny, float nz)
	{
		float ax = Math.Abs(nx);
		float ay = Math.Abs(ny);
		float az = Math.Abs(nz);
		if (ax >= ay && ax >= az)
		{
			return ((nx > 0f) ? BlockFacing.EAST : BlockFacing.WEST).MeshDataIndex;
		}
		if (ay >= az)
		{
			return ((ny > 0f) ? BlockFacing.UP : BlockFacing.DOWN).MeshDataIndex;
		}
		return ((nz > 0f) ? BlockFacing.SOUTH : BlockFacing.NORTH).MeshDataIndex;
	}
}
