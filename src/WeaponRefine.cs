using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Freeforge;

public static class WeaponRefine
{
	/// <summary>一次精修的结果：成功与否、失败原因、磨掉了多少子格、还能磨多少。</summary>
	public sealed class Outcome
	{
		public bool Ok;

		public string ErrorKey = "";

		public int GridW;

		public int GridH;

		public int BeforeVoxels;

		public int AfterVoxels;

		public int BeforeSub;

		public int AfterSub;

		public int RemovedSub;

		public int AllowanceSub;

		public int PercentRemain;
	}

	/// <summary>存下来的一刀：Pts 是折线（1/4 体素坐标），Side 是保留侧，Extend 表示线要延长到料边。</summary>
	public sealed class CutRec
	{
		public int Side;

		public bool Extend;

		public float MinX;

		public float MaxX;

		public float[] Pts;
	}

	/// <summary>一条折线：顶点（当前打包坐标，1/64 格）+ 保留侧方向（+1 / -1）。</summary>
	public sealed class Stroke
	{
		public float[] Pts;

		public int KeepSide;

		public bool Closed;
	}

	/// <summary>1/64 掩码：TreeAttribute{ v, w, h, b }。</summary>
	public const string MaskAttr = "ffMask";

	/// <summary>基线体积，按 1/64 子格计。</summary>
	public const string BaseSubAttr = "ffRefineBaseSub";

	/// <summary>折线（保留侧多边形），按"体素数组下标"坐标存，用于解析式建场。</summary>
	public const string StrokeAttr = "ffStrokes";

	/// <summary>1 体素切 4 个子格，即 1/64 格。</summary>
	private const int Sub = 4;

	/// <summary>刀口历史（每一刀的折线和侧别）存在这个属性里。</summary>
	public const string CutHistAttr = "ffCutHist";

	/// <summary>画的刃线（开刃用）存在这个属性里。</summary>
	public const string EdgeAttr = "ffEdge";

	/// <summary>刀口折线（面板里画的那条线本身的点）存在这个属性里。</summary>
	public const string CutPtsAttr = "ffCutPts";

	/// <summary>数学平面切割记录：每刀 4 个 float（Nx, Ny, Nz, D），保留侧 n·p+d >= 0。</summary>
	public const string PlaneAttr = "ffPlanes";

	/// <summary>读回已保存的切割平面（模型空间，保留侧为正）。</summary>
	public static List<PlaneCut.Plane> LoadPlanes(ItemStack stack)
	{
		List<PlaneCut.Plane> list = new List<PlaneCut.Plane>();
		IAttribute val = ((stack != null) ? stack.Attributes : null)?["ffPlanes"];
		float[] array = ((ArrayAttribute<float>)(object)((val is FloatArrayAttribute) ? val : null))?.value;
		if (array == null)
		{
			return list;
		}
		for (int i = 0; i + 3 < array.Length; i += 4)
		{
			float[] a = new float[4]
			{
				array[i],
				array[i + 1],
				array[i + 2],
				array[i + 3]
			};
			if (PlaneCut.TryRead(a, out var plane))
			{
				list.Add(plane);
			}
		}
		return list;
	}

	/// <summary>把所有切割平面写回存档。</summary>
	public static void SavePlanes(ItemStack stack, List<PlaneCut.Plane> planes)
	{
		if (stack == null || stack.Attributes == null)
		{
			return;
		}
		if (planes == null || planes.Count == 0)
		{
			stack.Attributes.RemoveAttribute("ffPlanes");
			return;
		}
		float[] array = new float[planes.Count * 4];
		for (int i = 0; i < planes.Count; i++)
		{
			array[i * 4] = planes[i].Nx;
			array[i * 4 + 1] = planes[i].Ny;
			array[i * 4 + 2] = planes[i].Nz;
			array[i * 4 + 3] = planes[i].D;
		}
		stack.Attributes["ffPlanes"] = (IAttribute)new FloatArrayAttribute(array);
	}

	/// <summary>把"还能磨多少子格"换算成相对基线的百分比（四舍五入）。</summary>
	public static int PercentRemain(int allowanceSub, int baselineSub)
	{
		if (baselineSub <= 0)
		{
			return 0;
		}
		int num = (int)Math.Round((double)allowanceSub * 100.0 / (double)baselineSub);
		if (num < 0)
		{
			num = 0;
		}
		if (num > 100)
		{
			num = 100;
		}
		return num;
	}

	/// <summary>造一个失败结果，带上给玩家看的原因键。</summary>
	private static Outcome Fail(Outcome o, string key)
	{
		o.Ok = false;
		o.ErrorKey = key;
		return o;
	}

	/// <summary>把体素坐标换算成刀口坐标系（1/4 体素）的 x，处理长度轴方向和刀柄端。</summary>
	private static int Px(int x, int z, int minX, int maxX, int minZ, int maxZ, bool lengthZ, bool grip)
	{
		if (!lengthZ)
		{
			if (!grip)
			{
				return x - minX;
			}
			return maxX - x;
		}
		if (!grip)
		{
			return z - minZ;
		}
		return maxZ - z;
	}

	/// <summary>同上，换算 z（宽度轴）。</summary>
	private static int Pz(int x, int z, int minX, int minZ, bool lengthZ)
	{
		if (!lengthZ)
		{
			return z - minZ;
		}
		return x - minX;
	}

	/// <summary>把这一刀追加进刀口历史：折线、保留侧、是否延长、影响范围。</summary>
	private static void AppendCutHistory(ItemStack stack, float[] curve, int side, bool extend, int[] xs, int[] zs)
	{
		//IL_00b9: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c3: Expected Obj, but got Unknown
		if (((stack != null) ? stack.Attributes : null) != null && curve != null && curve.Length >= 4)
		{
			List<float> list = new List<float>();
			IAttribute val = stack.Attributes["ffCutHist"];
			float[] array = ((ArrayAttribute<float>)(object)((val is FloatArrayAttribute) ? val : null))?.value;
			if (array != null)
			{
				list.AddRange(array);
			}
			int num = curve.Length / 2;
			list.Add(num);
			list.Add(((side >= 0) ? 1 : (-1)) * ((!extend) ? 1 : 2));
			list.Add(Math.Min(xs[0], xs[^1]));
			list.Add(Math.Max(xs[0], xs[^1]));
			list.AddRange(curve);
			stack.Attributes["ffCutHist"] = (IAttribute)new FloatArrayAttribute(list.ToArray());
		}
	}

	/// <summary>从存档里读回所有刀口（老格式按列比 z 的、新格式按半平面的都在这里）。</summary>
	public static List<CutRec> LoadCuts(ItemStack stack)
	{
		List<CutRec> list = new List<CutRec>();
		object obj;
		if (stack == null)
		{
			obj = null;
		}
		else
		{
			ITreeAttribute attributes = stack.Attributes;
			obj = ((attributes != null) ? attributes["ffCutHist"] : null);
		}
		float[] array = ((ArrayAttribute<float>)((obj is FloatArrayAttribute) ? obj : null))?.value;
		if (array == null)
		{
			return list;
		}
		int num = 0;
		while (num + 4 <= array.Length)
		{
			int num2 = (int)Math.Round(array[num]);
			int side = ((array[num + 1] >= 0f) ? 1 : (-1));
			bool extend = Math.Abs(array[num + 1]) > 1.5f;
			float minX = array[num + 2];
			float maxX = array[num + 3];
			num += 4;
			if (num2 <= 0 || num + num2 * 2 > array.Length)
			{
				break;
			}
			float[] array2 = new float[num2 * 2];
			Array.Copy(array, num, array2, 0, num2 * 2);
			num += num2 * 2;
			list.Add(new CutRec
			{
				Side = side,
				Extend = extend,
				MinX = minX,
				MaxX = maxX,
				Pts = array2
			});
		}
		return list;
	}

	/// <summary>
	/// 读回所有刃线，**不做坐标换算**（存的是原始体素坐标，和包裹盒无关）。
	/// 只用来数段数、量长度——长度在轴向重排下不变。
	/// </summary>
	public static List<float[]> LoadEdgesRaw(ItemStack stack)
	{
		List<float[]> list = new List<float[]>();
		object obj;
		if (stack == null)
		{
			obj = null;
		}
		else
		{
			ITreeAttribute attributes = stack.Attributes;
			obj = ((attributes != null) ? attributes["ffEdge"] : null);
		}
		float[] array = ((ArrayAttribute<float>)((obj is FloatArrayAttribute) ? obj : null))?.value;
		if (array == null)
		{
			return list;
		}
		int num = 0;
		while (num < array.Length)
		{
			int num2 = (int)Math.Round(array[num]);
			num++;
			if (num2 < 2 || num + num2 * 2 > array.Length)
			{
				break;
			}
			float[] array2 = new float[num2 * 2];
			Array.Copy(array, num, array2, 0, num2 * 2);
			num += num2 * 2;
			list.Add(array2);
		}
		return list;
	}

	/// <summary>
	/// 读回所有刃线，换算到当前打包坐标（1/64 子格，x/z 交替），建场直接用。
	/// 存原始体素坐标的原因和折线一样：磨掉一端会让包围盒变，按打包坐标存会整体错位。
	/// </summary>
	public static List<float[]> LoadEdges(ItemStack stack, byte[,,] voxels, WeaponGeometry.Packed p)
	{
		List<float[]> list = new List<float[]>();
		List<float[]> list2 = LoadEdgesRaw(stack);
		if (list2.Count == 0 || voxels == null || !p.Valid)
		{
			return list;
		}
		int[] array = WeaponGeometry.Bounds(voxels);
		if (array[1] < 0)
		{
			return list;
		}
		int num = array[0];
		int num2 = array[1];
		int num3 = array[4];
		int num4 = array[5];
		for (int i = 0; i < list2.Count; i++)
		{
			float[] array2 = list2[i];
			float[] array3 = new float[array2.Length];
			for (int j = 0; j + 1 < array2.Length; j += 2)
			{
				float num5 = array2[j];
				float num6 = array2[j + 1];
				if (p.LengthZ)
				{
					array3[j] = 4f * (p.GripAtMaxEnd ? ((float)num4 - num6) : (num6 - (float)num3));
					array3[j + 1] = 4f * (num5 - (float)num);
				}
				else
				{
					array3[j] = 4f * (p.GripAtMaxEnd ? ((float)num2 - num5) : (num5 - (float)num));
					array3[j + 1] = 4f * (num6 - (float)num3);
				}
			}
			list.Add(array3);
		}
		return list;
	}

	/// <summary>把刃线写进存档（开刃强度和刃口朝向都靠它）。</summary>
	public static void SaveEdges(ItemStack stack, List<float[]> edges)
	{
		//IL_0077: Unknown result type (might be due to invalid IL or missing references)
		//IL_0081: Expected Obj, but got Unknown
		if (((stack != null) ? stack.Attributes : null) == null)
		{
			return;
		}
		if (edges == null || edges.Count == 0)
		{
			stack.Attributes.RemoveAttribute("ffEdge");
			return;
		}
		List<float> list = new List<float>();
		for (int i = 0; i < edges.Count; i++)
		{
			float[] array = edges[i];
			if (array != null && array.Length >= 4)
			{
				list.Add(array.Length / 2);
				list.AddRange(array);
			}
		}
		stack.Attributes["ffEdge"] = (IAttribute)new FloatArrayAttribute(list.ToArray());
	}

	/// <summary>打包子格坐标 → 原始体素坐标（和 LoadEdges 里的换算互逆）。</summary>
	private static void PackedToOrig(WeaponGeometry.Packed p, float sx, float sz, int minX, int maxX, int minZ, int maxZ, out float ox, out float oz)
	{
		float num = sx / 4f;
		float num2 = sz / 4f;
		if (p.LengthZ)
		{
			ox = (float)minX + num2;
			oz = (p.GripAtMaxEnd ? ((float)maxZ - num) : ((float)minZ + num));
		}
		else
		{
			ox = (p.GripAtMaxEnd ? ((float)maxX - num) : ((float)minX + num));
			oz = (float)minZ + num2;
		}
	}

	/// <summary>刃线总长（1/64 子格）。</summary>
	public static float EdgeLengthSub(List<float[]> edges)
	{
		float num = 0f;
		if (edges == null)
		{
			return num;
		}
		for (int i = 0; i < edges.Count; i++)
		{
			float[] array = edges[i];
			if (array != null)
			{
				for (int j = 0; j + 3 < array.Length; j += 2)
				{
					num += DistPoint(array[j], array[j + 1], array[j + 2], array[j + 3]);
				}
			}
		}
		return num;
	}

	/// <summary>
	/// 提交一段刃线。不磨料、不动体素，只记录"这一段边界要开刃"。
	/// 线必须贴着已有轮廓（最近轮廓格在 edgeFeatherSub 之内），否则提示离得太远。
	/// </summary>
	public static Outcome ApplyEdge(ItemStack stack, int[] xs, int[] zs)
	{
		Outcome outcome = new Outcome();
		if (!WeaponMeshBuilder.IsBillet(stack))
		{
			return Fail(outcome, "err-refine-billet");
		}
		if (ForgeDemo.GetStage(stack) > 2)
		{
			return Fail(outcome, "err-refine-stage");
		}
		byte[,,] array = WeaponMeshBuilder.VoxelsOf(stack);
		if (array == null)
		{
			return Fail(outcome, "err-refine-novoxels");
		}
		WeaponGeometry.Packed p = WeaponGeometry.Pack(array, stack.Attributes.GetInt("forgeFlip", 0), WeaponMeshBuilder.SizeFor(stack));
		if (!p.Valid)
		{
			return Fail(outcome, "err-refine-novoxels");
		}
		int num = p.Len * 4;
		int num2 = p.Wid * 4;
		outcome.GridW = num;
		outcome.GridH = num2;
		if (xs == null || zs == null || xs.Length < 2 || xs.Length != zs.Length)
		{
			return Fail(outcome, "err-refine-line");
		}
		float[] array2 = SampleCurve(xs, zs);
		if (array2 == null || array2.Length < 4)
		{
			return Fail(outcome, "err-refine-line");
		}
		WeaponGeometry.Mask2D mask2D = WeaponGeometry.Mask2D.FromPacked(p);
		WeaponGeometry.Mask2D mask2D2 = LoadMask(stack, array, p);
		if (mask2D2 != null)
		{
			for (int i = 0; i < num2; i++)
			{
				for (int j = 0; j < num; j++)
				{
					if (!mask2D2.Get(j, i))
					{
						mask2D.Set(j, i, v: false);
					}
				}
			}
		}
		List<CutRec> list = LoadCuts(stack);
		bool[] array3 = new bool[num * num2];
		for (int k = 0; k < num2; k++)
		{
			for (int l = 0; l < num; l++)
			{
				if (!mask2D.Get(l, k))
				{
					continue;
				}
				bool flag = true;
				for (int m = 0; m < list.Count; m++)
				{
					if (CutSignedDist(list[m], (float)l + 0.5f, (float)k + 0.5f) <= 0f)
					{
						flag = false;
						break;
					}
				}
				array3[k * num + l] = flag;
			}
		}
		float num3 = WeaponBalance.Cfg?.refine?.edgeFeatherSub ?? 12f;
		if (num3 < 1f)
		{
			num3 = 1f;
		}
		float num4 = float.MaxValue;
		bool flag2 = false;
		for (int n = 0; n < num2; n++)
		{
			if (flag2)
			{
				break;
			}
			for (int num5 = 0; num5 < num; num5++)
			{
				if (flag2)
				{
					break;
				}
				int num6 = n * num + num5;
				if (array3[num6] && (num5 == 0 || !array3[num6 - 1] || num5 == num - 1 || !array3[num6 + 1] || n == 0 || !array3[num6 - num] || n == num2 - 1 || !array3[num6 + num]))
				{
					float num7 = DistToCurve(array2, (float)num5 + 0.5f, (float)n + 0.5f);
					if (num7 < num4)
					{
						num4 = num7;
					}
					if (num4 <= num3)
					{
						flag2 = true;
					}
				}
			}
		}
		if (!flag2)
		{
			return Fail(outcome, "err-edge-far");
		}
		int[] array4 = WeaponGeometry.Bounds(array);
		float[] array5 = new float[array2.Length];
		for (int num8 = 0; num8 + 1 < array2.Length; num8 += 2)
		{
			PackedToOrig(p, array2[num8], array2[num8 + 1], array4[0], array4[1], array4[4], array4[5], out var ox, out var oz);
			array5[num8] = ox;
			array5[num8 + 1] = oz;
		}
		List<float[]> list2 = LoadEdgesRaw(stack);
		list2.Add(array5);
		SaveEdges(stack, list2);
		if (!string.Equals(WeaponMeshBuilder.ModeOf(stack), "smooth", StringComparison.OrdinalIgnoreCase))
		{
			stack.Attributes.SetString("ffRenderMode", "smooth");
		}
		WeaponMeshBuilder.BumpGeometryRevision(stack);
		outcome.Ok = true;
		outcome.BeforeSub = mask2D.Count;
		outcome.AfterSub = mask2D.Count;
		outcome.RemovedSub = 0;
		return outcome;
	}

	/// <summary>
	/// 涂抹开刃：Xs/Zs 每一对是一格（1/4 体素），涂到哪就哪一段收成楔形。
	/// 涂在料中间会自动吸到最近的那圈轮廓上（刃口总归在边上），然后按行串成折线存起来，
	/// 建场 / 渲染仍然走同一套刃线，所以画完立刻就能看到楔形。
	/// </summary>
	public static Outcome ApplyEdgeBrush(ItemStack stack, int[] xs, int[] zs)
	{
		Outcome outcome = new Outcome();
		if (!WeaponMeshBuilder.IsBillet(stack))
		{
			return Fail(outcome, "err-refine-billet");
		}
		if (ForgeDemo.GetStage(stack) > 2)
		{
			return Fail(outcome, "err-refine-stage");
		}
		byte[,,] array = WeaponMeshBuilder.VoxelsOf(stack);
		if (array == null)
		{
			return Fail(outcome, "err-refine-novoxels");
		}
		WeaponGeometry.Packed p = WeaponGeometry.Pack(array, stack.Attributes.GetInt("forgeFlip", 0), WeaponMeshBuilder.SizeFor(stack));
		if (!p.Valid)
		{
			return Fail(outcome, "err-refine-novoxels");
		}
		int num = p.Len * 4;
		int num2 = p.Wid * 4;
		outcome.GridW = num;
		outcome.GridH = num2;
		if (xs == null || zs == null || xs.Length == 0 || xs.Length != zs.Length)
		{
			return Fail(outcome, "err-refine-empty-paint");
		}
		WeaponGeometry.Mask2D mask2D = WeaponGeometry.Mask2D.FromPacked(p);
		WeaponGeometry.Mask2D mask2D2 = LoadMask(stack, array, p);
		if (mask2D2 != null)
		{
			for (int i = 0; i < num2; i++)
			{
				for (int j = 0; j < num; j++)
				{
					if (!mask2D2.Get(j, i))
					{
						mask2D.Set(j, i, v: false);
					}
				}
			}
		}
		List<CutRec> list = LoadCuts(stack);
		bool[] array2 = new bool[num * num2];
		for (int k = 0; k < num2; k++)
		{
			for (int l = 0; l < num; l++)
			{
				if (!mask2D.Get(l, k))
				{
					continue;
				}
				bool flag = true;
				for (int m = 0; m < list.Count; m++)
				{
					if (CutSignedDist(list[m], (float)l + 0.5f, (float)k + 0.5f) <= 0f)
					{
						flag = false;
						break;
					}
				}
				array2[k * num + l] = flag;
			}
		}
		bool[] array3 = new bool[num * num2];
		int num3 = 0;
		for (int n = 0; n < num2; n++)
		{
			for (int num4 = 0; num4 < num; num4++)
			{
				int num5 = n * num + num4;
				if (array2[num5] && (num4 == 0 || !array2[num5 - 1] || num4 == num - 1 || !array2[num5 + 1] || n == 0 || !array2[num5 - num] || n == num2 - 1 || !array2[num5 + num]))
				{
					array3[num5] = true;
					num3++;
				}
			}
		}
		if (num3 == 0)
		{
			return Fail(outcome, "err-refine-empty-paint");
		}
		bool[] array4 = new bool[num * num2];
		int num6 = 0;
		for (int num7 = 0; num7 < xs.Length; num7++)
		{
			int num8 = xs[num7];
			int num9 = zs[num7];
			if (num8 < 0 || num9 < 0 || num8 >= num || num9 >= num2 || !array2[num9 * num + num8])
			{
				continue;
			}
			if (array3[num9 * num + num8])
			{
				if (!array4[num9 * num + num8])
				{
					array4[num9 * num + num8] = true;
					num6++;
				}
				continue;
			}
			int num10 = int.MaxValue;
			int num11 = -1;
			int num12 = -1;
			for (int num13 = -6; num13 <= 6; num13++)
			{
				for (int num14 = -6; num14 <= 6; num14++)
				{
					int num15 = num8 + num14;
					int num16 = num9 + num13;
					if (num15 >= 0 && num16 >= 0 && num15 < num && num16 < num2 && array3[num16 * num + num15])
					{
						int num17 = num14 * num14 + num13 * num13;
						if (num17 < num10)
						{
							num10 = num17;
							num11 = num15;
							num12 = num16;
						}
					}
				}
			}
			if (num11 >= 0 && !array4[num12 * num + num11])
			{
				array4[num12 * num + num11] = true;
				num6++;
			}
		}
		if (num6 == 0)
		{
			return Fail(outcome, "err-refine-empty-paint");
		}
		int[] array5 = WeaponGeometry.Bounds(array);
		List<float[]> list2 = LoadEdgesRaw(stack);
		for (int num18 = 0; num18 < num2; num18++)
		{
			int num19 = 0;
			while (num19 < num)
			{
				if (!array4[num18 * num + num19])
				{
					num19++;
					continue;
				}
				int num20 = num19;
				for (; num19 < num && array4[num18 * num + num19]; num19++)
				{
				}
				int num21 = num19 - 1;
				float sx = (float)num20 + 0.5f;
				float sx2 = (float)num21 + 0.5f;
				if (num20 == num21)
				{
					sx = (float)num20 + 0.25f;
					sx2 = (float)num20 + 0.75f;
				}
				float sz = (float)num18 + 0.5f;
				float[] array6 = new float[4];
				PackedToOrig(p, sx, sz, array5[0], array5[1], array5[4], array5[5], out array6[0], out array6[1]);
				PackedToOrig(p, sx2, sz, array5[0], array5[1], array5[4], array5[5], out array6[2], out array6[3]);
				list2.Add(array6);
			}
		}
		SaveEdges(stack, list2);
		outcome.RemovedSub = 0;
		outcome.BeforeSub = mask2D.Count;
		outcome.AfterSub = mask2D.Count;
		if (!string.Equals(WeaponMeshBuilder.ModeOf(stack), "smooth", StringComparison.OrdinalIgnoreCase))
		{
			stack.Attributes.SetString("ffRenderMode", "smooth");
		}
		WeaponMeshBuilder.BumpGeometryRevision(stack);
		outcome.Ok = true;
		return outcome;
	}

	/// <summary>清掉所有刃线：外形回到"整圈自动收薄"的旧外观。</summary>
	public static void ClearEdges(ItemStack stack)
	{
		if (((stack != null) ? stack.Attributes : null) != null)
		{
			stack.Attributes.RemoveAttribute("ffEdge");
			WeaponMeshBuilder.BumpGeometryRevision(stack);
		}
	}

	/// <summary>
	/// 把不跟主体相连的碎块去掉，返回是否真的改了。
	/// 划线裁剪只按线判上下，端点外那片料有时会跟刀身断开，成了悬空的薄片。
	/// </summary>
	public static bool CullIslands(bool[] occ, int w, int h)
	{
		if (occ == null || w <= 0 || h <= 0)
		{
			return false;
		}
		int num = w * h;
		int[] array = new int[num];
		int[] array2 = new int[num];
		int num2 = 0;
		int num3 = 0;
		int num4 = 0;
		for (int i = 0; i < num; i++)
		{
			if (!occ[i] || array[i] != 0)
			{
				continue;
			}
			num2++;
			int num5 = 0;
			int num6 = 0;
			array2[num5++] = i;
			array[i] = num2;
			while (num5 > 0)
			{
				int num7 = array2[--num5];
				num6++;
				int num8 = num7 % w;
				int num9 = num7 / w;
				if (num8 > 0)
				{
					int num10 = num7 - 1;
					if (occ[num10] && array[num10] == 0)
					{
						array[num10] = num2;
						array2[num5++] = num10;
					}
				}
				if (num8 < w - 1)
				{
					int num11 = num7 + 1;
					if (occ[num11] && array[num11] == 0)
					{
						array[num11] = num2;
						array2[num5++] = num11;
					}
				}
				if (num9 > 0)
				{
					int num12 = num7 - w;
					if (occ[num12] && array[num12] == 0)
					{
						array[num12] = num2;
						array2[num5++] = num12;
					}
				}
				if (num9 < h - 1)
				{
					int num13 = num7 + w;
					if (occ[num13] && array[num13] == 0)
					{
						array[num13] = num2;
						array2[num5++] = num13;
					}
				}
			}
			if (num6 > num4)
			{
				num4 = num6;
				num3 = num2;
			}
		}
		if (num2 <= 1)
		{
			return false;
		}
		bool result = false;
		for (int j = 0; j < num; j++)
		{
			if (occ[j] && array[j] != num3)
			{
				occ[j] = false;
				result = true;
			}
		}
		return result;
	}

	/// <summary>
	/// 折线在某个横坐标处的 z（轮廓的高度）。区间内取跨越该 x 的线段，多段相交取平均。
	/// </summary>
	public static bool ZAtX(float[] pts, float x, out float z)
	{
		z = 0f;
		if (pts == null || pts.Length < 4)
		{
			return false;
		}
		int num = pts.Length / 2;
		float num2 = 0f;
		int num3 = 0;
		for (int i = 0; i < num - 1; i++)
		{
			float num4 = pts[i * 2];
			float num5 = pts[i * 2 + 1];
			float num6 = pts[(i + 1) * 2];
			float num7 = pts[(i + 1) * 2 + 1];
			float num8 = num6 - num4;
			if (Math.Abs(num8) < 1E-06f)
			{
				if (!(Math.Abs(x - num4) > 0.001f))
				{
					num2 += (num5 + num7) * 0.5f;
					num3++;
				}
				continue;
			}
			float num9 = (x - num4) / num8;
			if (!(num9 < 0f) && !(num9 > 1f))
			{
				num2 += num5 + (num7 - num5) * num9;
				num3++;
			}
		}
		if (num3 == 0)
		{
			return false;
		}
		z = num2 / (float)num3;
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
		if (ZAtX(pts, x, out z))
		{
			return true;
		}
		inside = false;
		z = 0f;
		if (pts == null || pts.Length < 4)
		{
			return false;
		}
		int num = pts.Length / 2;
		float num2 = float.MaxValue;
		float num3 = float.MinValue;
		for (int i = 0; i < num; i++)
		{
			float num4 = pts[i * 2];
			if (num4 < num2)
			{
				num2 = num4;
			}
			if (num4 > num3)
			{
				num3 = num4;
			}
		}
		if (x > num2 && x < num3)
		{
			return false;
		}
		int num5 = ((!(x <= num2)) ? (num - 2) : 0);
		for (int j = 0; j < num - 1; j++)
		{
			int num6 = ((x <= num2) ? j : (num - 2 - j));
			if (Math.Abs(pts[(num6 + 1) * 2] - pts[num6 * 2]) > 1E-06f)
			{
				num5 = num6;
				break;
			}
		}
		float num7 = pts[num5 * 2];
		float num8 = pts[num5 * 2 + 1];
		float num9 = pts[(num5 + 1) * 2];
		float num10 = pts[(num5 + 1) * 2 + 1];
		float num11 = num9 - num7;
		if (Math.Abs(num11) < 1E-06f)
		{
			z = num8;
			return true;
		}
		z = num8 + (num10 - num8) * ((x - num7) / num11);
		return true;
	}

	/// <summary>把离刀口一格以内的顶点拉到刀口线上——贴顶点这条路留不住台阶，只作为老的兼容手段。</summary>
	public static void SnapToCut(List<CutRec> cuts, ref float wx, ref float wz)
	{
		if (cuts == null || cuts.Count == 0)
		{
			return;
		}
		int num = -1;
		float num2 = float.MinValue;
		for (int i = 0; i < cuts.Count; i++)
		{
			float num3 = CutSignedDist(cuts[i], wx, wz);
			if (num3 < 0f && num3 > num2)
			{
				num2 = num3;
				num = i;
			}
		}
		if (num < 0)
		{
			return;
		}
		float[] pts = cuts[num].Pts;
		if (pts == null || pts.Length < 4)
		{
			return;
		}
		float num4 = wx;
		float num5 = wz;
		float num6 = float.MaxValue;
		for (int j = 0; j + 3 < pts.Length; j += 2)
		{
			float num7 = pts[j];
			float num8 = pts[j + 1];
			float num9 = pts[j + 2];
			float num10 = pts[j + 3];
			float num11 = num9 - num7;
			float num12 = num10 - num8;
			float num13 = num11 * num11 + num12 * num12;
			float num14 = ((num13 <= 1E-06f) ? 0f : (((wx - num7) * num11 + (wz - num8) * num12) / num13));
			if (num14 < 0f)
			{
				num14 = 0f;
			}
			else if (num14 > 1f)
			{
				num14 = 1f;
			}
			float num15 = num7 + num11 * num14;
			float num16 = num8 + num12 * num14;
			float num17 = wx - num15;
			float num18 = wz - num16;
			float num19 = num17 * num17 + num18 * num18;
			if (num19 < num6)
			{
				num6 = num19;
				num4 = num15;
				num5 = num16;
			}
		}
		wx = num4;
		wz = num5;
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
		if (c?.Pts == null || c.Pts.Length < 4)
		{
			return float.MaxValue;
		}
		if (!c.Extend && (wx < c.MinX || wx > c.MaxX))
		{
			return float.MaxValue;
		}
		float z;
		if (c.Extend)
		{
			if (!ZAtXExt(c.Pts, wx, out z, out var _))
			{
				return float.MaxValue;
			}
		}
		else if (!ZAtX(c.Pts, wx, out z))
		{
			return float.MaxValue;
		}
		float num = DistToCurve(c.Pts, wx, wz);
		bool flag = c.Side > 0;
		if (wz >= z != flag)
		{
			return 0f - num;
		}
		return num;
	}

	/// <summary>读回精修掩码：没存过就按体素重新生成一份。</summary>
	public static WeaponGeometry.Mask2D LoadMask(ItemStack stack, byte[,,] voxels, WeaponGeometry.Packed p)
	{
		if (((stack != null) ? stack.Attributes : null) == null || voxels == null)
		{
			return null;
		}
		ITreeAttribute treeAttribute = stack.Attributes.GetTreeAttribute("ffMask");
		if (treeAttribute == null)
		{
			return null;
		}
		int length = voxels.GetLength(0);
		int length2 = voxels.GetLength(2);
		if (treeAttribute.GetInt("dx", 0) != length || treeAttribute.GetInt("dz", 0) != length2)
		{
			return null;
		}
		IAttribute val = treeAttribute["b"];
		long[] array = ((ArrayAttribute<long>)(object)((val is LongArrayAttribute) ? val : null))?.value;
		if (array == null || array.Length != length * length2 * 4 * 4 + 63 >> 6)
		{
			return null;
		}
		WeaponGeometry.Mask2D mask2D = new WeaponGeometry.Mask2D
		{
			W = length * 4,
			H = length2 * 4,
			Bits = array
		};
		WeaponGeometry.Mask2D mask2D2 = new WeaponGeometry.Mask2D
		{
			W = p.Len * 4,
			H = p.Wid * 4,
			Bits = new long[p.Len * 4 * p.Wid * 4 + 63 >> 6]
		};
		int[] array2 = WeaponGeometry.Bounds(voxels);
		int minX = array2[0];
		int maxX = array2[1];
		int minZ = array2[4];
		int maxZ = array2[5];
		for (int i = 0; i < length; i++)
		{
			for (int j = 0; j < length2; j++)
			{
				int num = Px(i, j, minX, maxX, minZ, maxZ, p.LengthZ, p.GripAtMaxEnd);
				int num2 = Pz(i, j, minX, minZ, p.LengthZ);
				if (num < 0 || num >= p.Len || num2 < 0 || num2 >= p.Wid)
				{
					continue;
				}
				for (int k = 0; k < 4; k++)
				{
					for (int l = 0; l < 4; l++)
					{
						int x = (p.LengthZ ? (j * 4 + k) : (i * 4 + k));
						int z = (p.LengthZ ? (i * 4 + l) : (j * 4 + l));
						if (mask2D.Get(x, z))
						{
							mask2D2.Set(num * 4 + k, num2 * 4 + l, v: true);
						}
					}
				}
			}
		}
		return mask2D2;
	}

	/// <summary>把精修掩码写进存档（按子格存，1 体素 4 格）。</summary>
	public static void SaveMask(ItemStack stack, byte[,,] voxels, WeaponGeometry.Packed p, WeaponGeometry.Mask2D mask)
	{
		//IL_0163: Unknown result type (might be due to invalid IL or missing references)
		//IL_016a: Expected Obj, but got Unknown
		//IL_01cc: Unknown result type (might be due to invalid IL or missing references)
		//IL_01d6: Expected Obj, but got Unknown
		if (((stack != null) ? stack.Attributes : null) == null || voxels == null || mask == null)
		{
			return;
		}
		int length = voxels.GetLength(0);
		int length2 = voxels.GetLength(2);
		WeaponGeometry.Mask2D mask2D = new WeaponGeometry.Mask2D
		{
			W = length * 4,
			H = length2 * 4,
			Bits = new long[length * length2 * 4 * 4 + 63 >> 6]
		};
		int[] array = WeaponGeometry.Bounds(voxels);
		int minX = array[0];
		int maxX = array[1];
		int minZ = array[4];
		int maxZ = array[5];
		for (int i = 0; i < length; i++)
		{
			for (int j = 0; j < length2; j++)
			{
				int num = Px(i, j, minX, maxX, minZ, maxZ, p.LengthZ, p.GripAtMaxEnd);
				int num2 = Pz(i, j, minX, minZ, p.LengthZ);
				if (num < 0 || num >= p.Len || num2 < 0 || num2 >= p.Wid)
				{
					continue;
				}
				for (int k = 0; k < 4; k++)
				{
					for (int l = 0; l < 4; l++)
					{
						if (mask.Get(num * 4 + k, num2 * 4 + l))
						{
							int x = (p.LengthZ ? (j * 4 + k) : (i * 4 + k));
							int z = (p.LengthZ ? (i * 4 + l) : (j * 4 + l));
							mask2D.Set(x, z, v: true);
						}
					}
				}
			}
		}
		TreeAttribute val = new TreeAttribute();
		val.SetInt("v", 1);
		val.SetInt("dx", length);
		val.SetInt("dz", length2);
		val.SetBool("lz", p.LengthZ);
		val.SetBool("grip", p.GripAtMaxEnd);
		val["b"] = (IAttribute)new LongArrayAttribute((long[])mask2D.Bits.Clone());
		stack.Attributes["ffMask"] = (IAttribute)(object)val;
	}

	/// <summary>清掉精修掩码（面板里"重置"用）。</summary>
	public static void ClearMask(ItemStack stack)
	{
		if (stack != null)
		{
			ITreeAttribute attributes = stack.Attributes;
			if (attributes != null)
			{
				attributes.RemoveAttribute("ffMask");
			}
		}
		if (stack != null)
		{
			ITreeAttribute attributes2 = stack.Attributes;
			if (attributes2 != null)
			{
				attributes2.RemoveAttribute("ffStrokes");
			}
		}
	}

	/// <summary>把一笔刷子（折线/闭合多边形）写进存档，同时更新包围盒范围。</summary>
	private static void SaveStroke(ItemStack stack, WeaponGeometry.Packed p, int[] xs, int[] zs, int minX, int maxX, int minZ, int maxZ, int keepX, int keepZ, bool closed)
	{
		//IL_0034: Unknown result type (might be due to invalid IL or missing references)
		//IL_003a: Expected Obj, but got Unknown
		//IL_0111: Unknown result type (might be due to invalid IL or missing references)
		//IL_011b: Expected Obj, but got Unknown
		if (((stack != null) ? stack.Attributes : null) != null && xs != null && zs != null && xs.Length >= 2)
		{
			ITreeAttribute treeAttribute = stack.Attributes.GetTreeAttribute("ffStrokes");
			TreeAttribute val = (TreeAttribute)(object)((treeAttribute is TreeAttribute) ? treeAttribute : null);
			if (val == null)
			{
				val = new TreeAttribute();
				stack.Attributes["ffStrokes"] = (IAttribute)(object)val;
			}
			float[] array = new float[xs.Length * 2];
			for (int i = 0; i < xs.Length; i++)
			{
				MapXZ(p, xs[i], zs[i], minX, maxX, minZ, maxZ, out var ox, out var oz);
				array[i * 2] = ox;
				array[i * 2 + 1] = oz;
			}
			MapXZ(p, keepX, keepZ, minX, maxX, minZ, maxZ, out var ox2, out var oz2);
			int num;
			if (closed)
			{
				num = (PointInPoly(array, ox2, oz2) ? 1 : (-1));
			}
			else
			{
				LongestSeg(xs, zs, out var ax, out var az, out var ax2, out var az2);
				num = LineSide(ax, az, ax2, az2, (float)keepX + 0.5f, (float)keepZ + 0.5f);
			}
			int num2 = val.GetInt("n", 0);
			val["s" + num2] = (IAttribute)new FloatArrayAttribute(array);
			val.SetInt("k" + num2, num);
			val.SetInt("c" + num2, closed ? 1 : 0);
			val.SetInt("n", num2 + 1);
		}
	}

	/// <summary>子格下标 → 存盘用的原始体素坐标（和 LoadStrokes 里的换算互逆）。</summary>
	private static void MapXZ(WeaponGeometry.Packed p, int sx, int sz, int minX, int maxX, int minZ, int maxZ, out float ox, out float oz)
	{
		float num = (float)sx / 4f;
		float num2 = (float)sz / 4f;
		if (p.LengthZ)
		{
			ox = (float)minX + num2;
			oz = (p.GripAtMaxEnd ? ((float)maxZ - num) : ((float)minZ + num));
		}
		else
		{
			ox = (p.GripAtMaxEnd ? ((float)maxX - num) : ((float)minX + num));
			oz = (float)minZ + num2;
		}
	}

	/// <summary>折线上最长的一段（单位：子格下标），用来定"这一刀"的方向。</summary>
	private static void LongestSeg(int[] xs, int[] zs, out int ax0, out int az0, out int ax1, out int az1)
	{
		ax0 = xs[0];
		az0 = zs[0];
		ax1 = xs[1];
		az1 = zs[1];
		float num = -1f;
		for (int i = 0; i < xs.Length - 1; i++)
		{
			float num2 = xs[i + 1] - xs[i];
			float num3 = zs[i + 1] - zs[i];
			float num4 = num2 * num2 + num3 * num3;
			if (!(num4 <= num))
			{
				num = num4;
				ax0 = xs[i];
				az0 = zs[i];
				ax1 = xs[i + 1];
				az1 = zs[i + 1];
			}
		}
	}

	/// <summary>点在有向线段所在直线的哪一侧：+1 / -1，0 = 在线上。</summary>
	private static int LineSide(int ax, int az, int bx, int bz, float px, float pz)
	{
		float num = (float)(bx - ax) * (pz - (float)az) - (float)(bz - az) * (px - (float)ax);
		if (num > 1E-06f)
		{
			return 1;
		}
		if (num < -1E-06f)
		{
			return -1;
		}
		return 0;
	}

	/// <summary>
	/// 从 (ax,az) 沿着背离 (bx,bz) 的方向外延 len 个单位。
	/// 折线是"一刀"，两端必须伸出胚料之外，否则线尾会让刀口停在半路。
	/// </summary>
	private static void Extend(int ax, int az, int bx, int bz, int len, out int rx, out int rz)
	{
		float num = ax - bx;
		float num2 = az - bz;
		float num3 = (float)Math.Sqrt(num * num + num2 * num2);
		if (num3 < 0.001f)
		{
			rx = ax;
			rz = az;
		}
		else
		{
			rx = ax + (int)Math.Round(num / num3 * (float)len);
			rz = az + (int)Math.Round(num2 / num3 * (float)len);
		}
	}

	/// <summary>
	/// 点落在折线的哪一侧：+1 / -1（0 = 正好在线上）。
	/// 取最近一段的方向做叉积，多段折线也按最近的段判断。
	/// </summary>
	public static int SideSign(int[] xs, int[] zs, float px, float pz)
	{
		float num = float.MaxValue;
		int result = 0;
		for (int i = 0; i < xs.Length - 1; i++)
		{
			float num2 = (float)xs[i] + 0.5f;
			float num3 = (float)zs[i] + 0.5f;
			float num4 = (float)xs[i + 1] + 0.5f;
			float num5 = (float)zs[i + 1] + 0.5f;
			float num6 = num4 - num2;
			float num7 = num5 - num3;
			float num8 = num6 * num6 + num7 * num7;
			float num9 = ((num8 <= 1E-06f) ? 0f : (((px - num2) * num6 + (pz - num3) * num7) / num8));
			if (num9 < 0f)
			{
				num9 = 0f;
			}
			else if (num9 > 1f)
			{
				num9 = 1f;
			}
			float num10 = px - (num2 + num6 * num9);
			float num11 = pz - (num3 + num7 * num9);
			float num12 = (float)Math.Sqrt(num10 * num10 + num11 * num11);
			if (!(num12 >= num))
			{
				num = num12;
				float num13 = num6 * (pz - num3) - num7 * (px - num2);
				result = ((num13 > 1E-06f) ? 1 : ((num13 < -1E-06f) ? (-1) : 0));
			}
		}
		return result;
	}

	/// <summary>点是否落在闭合折线（子格下标）内部。</summary>
	private static bool PointInPolySub(int[] xs, int[] zs, float px, float pz)
	{
		bool flag = false;
		int num = xs.Length;
		int num2 = 0;
		int num3 = num - 1;
		while (num2 < num)
		{
			float num4 = xs[num2];
			float num5 = zs[num2];
			float num6 = xs[num3];
			float num7 = zs[num3];
			if (num5 > pz != num7 > pz)
			{
				float num8 = num4 + (pz - num5) / (num7 - num5) * (num6 - num4);
				if (px < num8)
				{
					flag = !flag;
				}
			}
			num3 = num2++;
		}
		return flag;
	}

	/// <summary>点是否在多边形内（射线法），刷子选保留侧和裁切都靠它。</summary>
	private static bool PointInPoly(float[] pts, float px, float pz)
	{
		bool flag = false;
		int num = pts.Length / 2;
		int num2 = 0;
		int num3 = num - 1;
		while (num2 < num)
		{
			float num4 = pts[num2 * 2];
			float num5 = pts[num2 * 2 + 1];
			float num6 = pts[num3 * 2];
			float num7 = pts[num3 * 2 + 1];
			if (num5 > pz != num7 > pz)
			{
				float num8 = num4 + (pz - num5) / (num7 - num5) * (num6 - num4);
				if (px < num8)
				{
					flag = !flag;
				}
			}
			num3 = num2++;
		}
		return flag;
	}

	/// <summary>读回所有折线，换算到当前打包坐标（单位 1/64 格，x/z 交替）。</summary>
	public static List<Stroke> LoadStrokes(ItemStack stack, byte[,,] voxels, WeaponGeometry.Packed p)
	{
		List<Stroke> list = new List<Stroke>();
		if (((stack != null) ? stack.Attributes : null) == null || voxels == null)
		{
			return list;
		}
		ITreeAttribute treeAttribute = stack.Attributes.GetTreeAttribute("ffStrokes");
		if (treeAttribute == null)
		{
			return list;
		}
		int[] array = WeaponGeometry.Bounds(voxels);
		if (array[1] < 0)
		{
			return list;
		}
		int num = array[0];
		int num2 = array[1];
		int num3 = array[4];
		int num4 = array[5];
		int num5 = treeAttribute.GetInt("n", 0);
		for (int i = 0; i < num5; i++)
		{
			int num6 = treeAttribute.GetInt("k" + i, 0);
			if (num6 != 1 && num6 != -1)
			{
				return list;
			}
			bool closed = treeAttribute.GetInt("c" + i, 0) != 0;
			IAttribute val = treeAttribute["s" + i];
			float[] array2 = ((ArrayAttribute<float>)(object)((val is FloatArrayAttribute) ? val : null))?.value;
			if (array2 == null || array2.Length < 6)
			{
				continue;
			}
			float[] array3 = new float[array2.Length];
			for (int j = 0; j + 1 < array2.Length; j += 2)
			{
				float num7 = array2[j];
				float num8 = array2[j + 1];
				if (p.LengthZ)
				{
					array3[j] = 4f * (p.GripAtMaxEnd ? ((float)num4 - num8) : (num8 - (float)num3));
					array3[j + 1] = 4f * (num7 - (float)num);
				}
				else
				{
					array3[j] = 4f * (p.GripAtMaxEnd ? ((float)num2 - num7) : (num7 - (float)num));
					array3[j + 1] = 4f * (num8 - (float)num3);
				}
			}
			list.Add(new Stroke
			{
				Pts = array3,
				KeepSide = num6,
				Closed = closed
			});
		}
		return list;
	}

	/// <summary>还能磨掉多少子格（按基线算）。</summary>
	public static int Allowance(ItemStack stack, int currentSub)
	{
		int? num;
		if (stack == null)
		{
			num = null;
		}
		else
		{
			ITreeAttribute attributes = stack.Attributes;
			num = ((attributes != null) ? new int?(attributes.GetInt("ffRefineBaseSub", 0)) : ((int?)null));
		}
		int? num2 = num;
		int num3 = num2.GetValueOrDefault();
		if (num3 <= 0)
		{
			num3 = currentSub;
		}
		float num4 = WeaponBalance.Cfg?.refine?.maxRemovedFraction ?? 0.3f;
		int num5 = (int)Math.Floor((float)num3 * num4);
		return Math.Max(0, num5 - (num3 - currentSub));
	}

	/// <summary>只读度量：网格尺寸、体素数、实心子格数、基线、剩余可磨量。</summary>
	public static Outcome Measure(ItemStack stack)
	{
		Outcome outcome = new Outcome();
		byte[,,] array = WeaponMeshBuilder.VoxelsOf(stack);
		if (array == null)
		{
			return Fail(outcome, "err-refine-novoxels");
		}
		WeaponGeometry.Packed p = WeaponGeometry.Pack(array, stack.Attributes.GetInt("forgeFlip", 0), WeaponMeshBuilder.SizeFor(stack));
		if (!p.Valid)
		{
			return Fail(outcome, "err-refine-novoxels");
		}
		int num = p.Len * 4;
		int num2 = p.Wid * 4;
		WeaponGeometry.Mask2D mask2D = WeaponGeometry.Mask2D.FromPacked(p);
		WeaponGeometry.Mask2D mask2D2 = LoadMask(stack, array, p);
		if (mask2D2 != null)
		{
			for (int i = 0; i < num2; i++)
			{
				for (int j = 0; j < num; j++)
				{
					if (!mask2D2.Get(j, i))
					{
						mask2D.Set(j, i, v: false);
					}
				}
			}
		}
		outcome.Ok = true;
		outcome.GridW = num;
		outcome.GridH = num2;
		outcome.BeforeVoxels = p.VoxelCount;
		outcome.BeforeSub = mask2D.Count;
		outcome.AfterSub = mask2D.Count;
		outcome.AllowanceSub = Allowance(stack, mask2D.Count);
		return outcome;
	}

	/// <summary>一笔精修的总入口：判断保留侧、裁格、算磨除量、写存档，最后给出结果。</summary>
	public static Outcome Apply(ItemStack stack, int[] xs, int[] zs, int keepX, int keepZ, bool closed = false)
	{
		Outcome outcome = new Outcome();
		if (!WeaponMeshBuilder.IsBillet(stack))
		{
			return Fail(outcome, "err-refine-billet");
		}
		if (ForgeDemo.GetStage(stack) > 1)
		{
			return Fail(outcome, "err-refine-stage");
		}
		byte[,,] array = WeaponMeshBuilder.VoxelsOf(stack);
		if (array == null)
		{
			return Fail(outcome, "err-refine-novoxels");
		}
		WeaponGeometry.Packed p = WeaponGeometry.Pack(array, stack.Attributes.GetInt("forgeFlip", 0), WeaponMeshBuilder.SizeFor(stack));
		if (!p.Valid)
		{
			return Fail(outcome, "err-refine-novoxels");
		}
		int num = p.Len * 4;
		int num2 = p.Wid * 4;
		outcome.GridW = num;
		outcome.GridH = num2;
		outcome.BeforeVoxels = p.VoxelCount;
		WeaponGeometry.Mask2D mask2D = WeaponGeometry.Mask2D.FromPacked(p);
		WeaponGeometry.Mask2D mask2D2 = LoadMask(stack, array, p);
		if (mask2D2 != null)
		{
			for (int i = 0; i < num2; i++)
			{
				for (int j = 0; j < num; j++)
				{
					if (!mask2D2.Get(j, i))
					{
						mask2D.Set(j, i, v: false);
					}
				}
			}
		}
		outcome.BeforeSub = mask2D.Count;
		outcome.AllowanceSub = Allowance(stack, mask2D.Count);
		if (xs == null || zs == null || xs.Length < 2 || xs.Length != zs.Length)
		{
			return Fail(outcome, "err-refine-points");
		}
		if (keepX < 0 || keepX >= num || keepZ < 0 || keepZ >= num2)
		{
			return Fail(outcome, "err-refine-keep");
		}
		bool flag = false;
		int[] array2;
		int[] array3;
		if (closed)
		{
			if (xs.Length < 3)
			{
				return Fail(outcome, "err-refine-points");
			}
			array2 = xs;
			array3 = zs;
			flag = PointInPolySub(xs, zs, (float)keepX + 0.5f, (float)keepZ + 0.5f);
		}
		else
		{
			int len = num + num2;
			int num3 = xs.Length;
			array2 = new int[num3 + 2];
			array3 = new int[num3 + 2];
			Extend(xs[0], zs[0], xs[1], zs[1], len, out array2[0], out array3[0]);
			for (int k = 0; k < num3; k++)
			{
				array2[k + 1] = xs[k];
				array3[k + 1] = zs[k];
			}
			array2[num3 + 1] = xs[num3 - 1];
			array3[num3 + 1] = zs[num3 - 1];
			Extend(xs[num3 - 1], zs[num3 - 1], xs[num3 - 2], zs[num3 - 2], len, out array2[num3 + 1], out array3[num3 + 1]);
		}
		int ax = 0;
		int az = 0;
		int ax2 = 0;
		int az2 = 0;
		int num4 = 0;
		if (!closed)
		{
			LongestSeg(array2, array3, out ax, out az, out ax2, out az2);
			num4 = LineSide(ax, az, ax2, az2, (float)keepX + 0.5f, (float)keepZ + 0.5f);
			if (num4 == 0)
			{
				return Fail(outcome, "err-refine-keep");
			}
		}
		WeaponGeometry.Mask2D mask2D3 = new WeaponGeometry.Mask2D
		{
			W = num,
			H = num2,
			Bits = new long[num * num2 + 63 >> 6]
		};
		for (int l = 0; l < num2; l++)
		{
			for (int m = 0; m < num; m++)
			{
				if (mask2D.Get(m, l))
				{
					bool flag2;
					if (closed)
					{
						flag2 = PointInPolySub(array2, array3, (float)m + 0.5f, (float)l + 0.5f) == flag;
					}
					else
					{
						int num5 = LineSide(ax, az, ax2, az2, (float)m + 0.5f, (float)l + 0.5f);
						flag2 = num5 == 0 || num5 == num4;
					}
					if (flag2)
					{
						mask2D3.Set(m, l, v: true);
					}
				}
			}
		}
		outcome.AfterSub = mask2D3.Count;
		outcome.RemovedSub = outcome.BeforeSub - outcome.AfterSub;
		if (outcome.AfterSub <= 0)
		{
			return Fail(outcome, "err-refine-empty");
		}
		int num6 = stack.Attributes.GetInt("ffRefineBaseSub", 0);
		if (num6 <= 0)
		{
			num6 = mask2D.Count;
		}
		float num7 = WeaponBalance.Cfg?.refine?.maxRemovedFraction ?? 0.3f;
		int num8 = (int)Math.Floor((float)num6 * num7);
		if (num6 - outcome.AfterSub > num8)
		{
			outcome.AllowanceSub = Math.Max(0, num8 - (num6 - mask2D.Count));
			return Fail(outcome, "err-refine-limit");
		}
		int[] array4 = WeaponGeometry.Bounds(array);
		int minX = array4[0];
		int maxX = array4[1];
		int minZ = array4[4];
		int maxZ = array4[5];
		byte[,,] array5 = CullVoxels(array, mask2D3, p, out var afterVoxels);
		outcome.AfterVoxels = afterVoxels;
		stack.Attributes.SetBytes("voxels", BlockEntityAnvil.serializeVoxels(array5));
		SaveMask(stack, array, p, mask2D3);
		SaveStroke(stack, p, array2, array3, minX, maxX, minZ, maxZ, keepX, keepZ, closed);
		int num9 = 0;
		ITreeAttribute treeAttribute = stack.Attributes.GetTreeAttribute("ffStrokes");
		if (treeAttribute != null)
		{
			num9 = treeAttribute.GetInt("n", 0);
		}
		ICoreServerAPI serverApi = ForgeDemo.ServerApi;
		if (serverApi != null)
		{
			ILogger logger = ((ICoreAPI)serverApi).Logger;
			if (logger != null)
			{
				logger.Notification("[freeforge] 折线已写入：共 {0} 条", new object[1] { num9 });
			}
		}
		stack.Attributes.SetInt("ffRefineBaseSub", num6);
		WeaponMeshBuilder.BumpGeometryRevision(stack);
		if (ForgeDemo.GetStage(stack) < 1)
		{
			ForgeDemo.SetStage(stack, 1);
		}
		outcome.Ok = true;
		outcome.AllowanceSub = Math.Max(0, num8 - (num6 - outcome.AfterSub));
		return outcome;
	}

	/// <summary>
	/// 把玩家点的几个点采样成一条线：两个点就是直线，三个点以上就是穿过这些点的平滑曲线
	/// （Catmull-Rom，两端重复端点，不会越过首尾点）。
	/// 返回 x/z 交替的坐标，单位是 1/64 子格。
	/// </summary>
	public static float[] SampleCurve(int[] xs, int[] zs)
	{
		int num = xs.Length;
		if (num < 2)
		{
			return null;
		}
		switch (num)
		{
		case 2:
			return new float[4]
			{
				xs[0],
				zs[0],
				xs[1],
				zs[1]
			};
		case 3:
		{
			float[] array = SampleCircleArc(xs, zs);
			if (array != null)
			{
				return array;
			}
			break;
		}
		}
		List<float> list = new List<float>();
		list.Add(xs[0]);
		list.Add(zs[0]);
		for (int i = 0; i < num - 1; i++)
		{
			int num2 = Math.Max(i - 1, 0);
			int num3 = i;
			int num4 = i + 1;
			int num5 = Math.Min(i + 2, num - 1);
			float p = xs[num2];
			float p2 = zs[num2];
			float num6 = xs[num3];
			float num7 = zs[num3];
			float num8 = xs[num4];
			float num9 = zs[num4];
			float p3 = xs[num5];
			float p4 = zs[num5];
			float num10 = (float)Math.Sqrt((num8 - num6) * (num8 - num6) + (num9 - num7) * (num9 - num7));
			int num11 = Math.Max(2, (int)Math.Ceiling(num10 * 8f));
			for (int j = 1; j <= num11; j++)
			{
				float t = (float)j / (float)num11;
				list.Add(CatmullRom(p, num6, num8, p3, t));
				list.Add(CatmullRom(p2, num7, num9, p4, t));
			}
		}
		return list.ToArray();
	}

	/// <summary>Catmull-Rom 插值：把玩家画的折线变成圆滑曲线。</summary>
	private static float CatmullRom(float p0, float p1, float p2, float p3, float t)
	{
		float num = t * t;
		float num2 = num * t;
		return 0.5f * (2f * p1 + (0f - p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * num + (0f - p0 + 3f * p1 - 3f * p2 + p3) * num2);
	}

	/// <summary>角度归一化到 [0, 2π)。</summary>
	private static float Wrap2Pi(float a)
	{
		while (a < 0f)
		{
			a += (float)Math.PI * 2f;
		}
		while (a >= (float)Math.PI * 2f)
		{
			a -= (float)Math.PI * 2f;
		}
		return a;
	}

	/// <summary>过三个点画一段真正的圆弧（三点共线返回 null）。</summary>
	private static float[] SampleCircleArc(int[] xs, int[] zs)
	{
		float num = xs[0];
		float num2 = zs[0];
		float num3 = xs[1];
		float num4 = zs[1];
		float num5 = xs[2];
		float num6 = zs[2];
		float num7 = 2f * (num * (num4 - num6) + num3 * (num6 - num2) + num5 * (num2 - num4));
		if (Math.Abs(num7) < 0.001f)
		{
			return null;
		}
		float num8 = num * num + num2 * num2;
		float num9 = num3 * num3 + num4 * num4;
		float num10 = num5 * num5 + num6 * num6;
		float num11 = (num8 * (num4 - num6) + num9 * (num6 - num2) + num10 * (num2 - num4)) / num7;
		float num12 = (num8 * (num5 - num3) + num9 * (num - num5) + num10 * (num3 - num)) / num7;
		float num13 = (float)Math.Sqrt((num - num11) * (num - num11) + (num2 - num12) * (num2 - num12));
		if (num13 < 0.001f || float.IsNaN(num13) || float.IsInfinity(num13))
		{
			return null;
		}
		float num14 = (float)Math.Atan2(num2 - num12, num - num11);
		float num15 = (float)Math.Atan2(num4 - num12, num3 - num11);
		float num16 = Wrap2Pi((float)Math.Atan2(num6 - num12, num5 - num11) - num14);
		float num17 = ((Wrap2Pi(num15 - num14) <= num16) ? num16 : (num16 - (float)Math.PI * 2f));
		int num18 = Math.Max(10, (int)Math.Ceiling(Math.Abs(num17) * num13 * 8f));
		if (num18 > 4096)
		{
			num18 = 4096;
		}
		List<float> list = new List<float>(num18 * 2 + 2);
		for (int i = 0; i <= num18; i++)
		{
			float num19 = num14 + num17 * ((float)i / (float)num18);
			list.Add(num11 + num13 * (float)Math.Cos(num19));
			list.Add(num12 + num13 * (float)Math.Sin(num19));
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
		//IL_04bb: Unknown result type (might be due to invalid IL or missing references)
		//IL_04c5: Expected Obj, but got Unknown
		Outcome outcome = new Outcome();
		if (!WeaponMeshBuilder.IsBillet(stack))
		{
			return Fail(outcome, "err-refine-billet");
		}
		if (ForgeDemo.GetStage(stack) > 1)
		{
			return Fail(outcome, "err-refine-stage");
		}
		byte[,,] array = WeaponMeshBuilder.VoxelsOf(stack);
		if (array == null)
		{
			return Fail(outcome, "err-refine-novoxels");
		}
		WeaponGeometry.Packed p = WeaponGeometry.Pack(array, stack.Attributes.GetInt("forgeFlip", 0), WeaponMeshBuilder.SizeFor(stack));
		if (!p.Valid)
		{
			return Fail(outcome, "err-refine-novoxels");
		}
		int num = p.Len * 4;
		int num2 = p.Wid * 4;
		outcome.GridW = num;
		outcome.GridH = num2;
		outcome.BeforeVoxels = p.VoxelCount;
		WeaponGeometry.Mask2D mask2D = WeaponGeometry.Mask2D.FromPacked(p);
		WeaponGeometry.Mask2D mask2D2 = LoadMask(stack, array, p);
		if (mask2D2 != null)
		{
			for (int i = 0; i < num2; i++)
			{
				for (int j = 0; j < num; j++)
				{
					if (!mask2D2.Get(j, i))
					{
						mask2D.Set(j, i, v: false);
					}
				}
			}
		}
		outcome.BeforeSub = mask2D.Count;
		outcome.AllowanceSub = Allowance(stack, mask2D.Count);
		float[] array2 = SampleCurve(xs, zs);
		if (array2 == null || array2.Length < 4)
		{
			return Fail(outcome, "err-refine-line");
		}
		if (xs[0] == xs[^1] && zs[0] == zs[^1])
		{
			return Fail(outcome, "err-refine-line");
		}
		bool[] array3 = new bool[num * num2];
		for (int k = 0; k < num2; k++)
		{
			for (int l = 0; l < num; l++)
			{
				array3[k * num + l] = mask2D.Get(l, k);
			}
		}
		bool[] array4 = ComputeCut(array3, num, num2, array2, xs, zs, side, extend);
		int num3 = 0;
		for (int m = 0; m < array4.Length; m++)
		{
			if (array4[m])
			{
				num3++;
			}
		}
		if (num3 <= 0)
		{
			return Fail(outcome, "err-refine-empty-paint");
		}
		List<CutRec> list = LoadCuts(stack);
		int num4 = 0;
		int num5 = 0;
		for (int n = 0; n < num2; n++)
		{
			for (int num6 = 0; num6 < num; num6++)
			{
				if (!mask2D.Get(num6, n))
				{
					continue;
				}
				bool flag = true;
				for (int num7 = 0; num7 < list.Count; num7++)
				{
					if (CutSignedDist(list[num7], (float)num6 + 0.5f, (float)n + 0.5f) <= 0f)
					{
						flag = false;
						break;
					}
				}
				if (flag)
				{
					num4++;
					if (!array4[n * num + num6])
					{
						num5++;
					}
				}
			}
		}
		outcome.AfterSub = num5;
		outcome.RemovedSub = num4 - outcome.AfterSub;
		if (outcome.RemovedSub <= 0)
		{
			return Fail(outcome, "err-refine-empty-paint");
		}
		if (outcome.AfterSub <= 0)
		{
			return Fail(outcome, "err-refine-empty");
		}
		int num8 = stack.Attributes.GetInt("ffRefineBaseSub", 0);
		if (num8 <= 0)
		{
			num8 = num4;
		}
		float num9 = WeaponBalance.Cfg?.refine?.maxRemovedFraction ?? 0.3f;
		int num10 = (int)Math.Floor((float)num8 * num9);
		int num11 = num8 - num4;
		if (num8 - outcome.AfterSub > num10)
		{
			outcome.AllowanceSub = Math.Max(0, num10 - num11);
			outcome.PercentRemain = PercentRemain(outcome.AllowanceSub, num8);
			return Fail(outcome, "err-refine-limit");
		}
		outcome.AfterVoxels = outcome.BeforeVoxels;
		bool[] array5 = new bool[num * num2];
		for (int num12 = 0; num12 < num2; num12++)
		{
			for (int num13 = 0; num13 < num; num13++)
			{
				int num14 = num12 * num + num13;
				array5[num14] = mask2D.Get(num13, num12) && !array4[num14];
				for (int num15 = 0; num15 < list.Count; num15++)
				{
					if (!array5[num14])
					{
						break;
					}
					if (CutSignedDist(list[num15], (float)num13 + 0.5f, (float)num12 + 0.5f) <= 0f)
					{
						array5[num14] = false;
					}
				}
			}
		}
		CullIslands(array5, num, num2);
		WeaponGeometry.Mask2D mask2D3 = new WeaponGeometry.Mask2D
		{
			W = num,
			H = num2,
			Bits = new long[num * num2 + 63 >> 6]
		};
		for (int num16 = 0; num16 < num2; num16++)
		{
			for (int num17 = 0; num17 < num; num17++)
			{
				if (array5[num16 * num + num17])
				{
					mask2D3.Set(num17, num16, v: true);
				}
			}
		}
		SaveMask(stack, array, p, mask2D3);
		stack.Attributes.RemoveAttribute("ffStrokes");
		stack.Attributes["ffCutPts"] = (IAttribute)new FloatArrayAttribute(array2);
		AppendCutHistory(stack, array2, side, extend, xs, zs);
		stack.Attributes.SetInt("ffRefineBaseSub", num8);
		if (!string.Equals(WeaponMeshBuilder.ModeOf(stack), "smooth", StringComparison.OrdinalIgnoreCase))
		{
			stack.Attributes.SetString("ffRenderMode", "smooth");
		}
		WeaponMeshBuilder.BumpGeometryRevision(stack);
		if (ForgeDemo.GetStage(stack) < 1)
		{
			ForgeDemo.SetStage(stack, 1);
		}
		outcome.Ok = true;
		outcome.BeforeSub = num4;
		outcome.RemovedSub = num4 - outcome.AfterSub;
		outcome.AllowanceSub = Math.Max(0, num10 - (num8 - outcome.AfterSub));
		outcome.PercentRemain = PercentRemain(outcome.AllowanceSub, num8);
		return outcome;
	}

	/// <summary>
	/// 数学平面切割：删掉平面负侧（n·p+d &lt; 0）的所有料，正侧全部保留。
	/// 不做平滑、羽化、倒角，也不做连通性裁剪（保留侧哪怕分成几块也全保留）。
	/// 每个 1/64 子格的判定点取该子格中心（y 取厚度中线）；渲染时由渲染网格再按同一平面裁一次。
	/// </summary>
	public static Outcome ApplyPlaneCut(ItemStack stack, float nx, float ny, float nz, float d)
	{
		Outcome outcome = new Outcome();
		if (!WeaponMeshBuilder.IsBillet(stack))
		{
			return Fail(outcome, "err-refine-billet");
		}
		if (ForgeDemo.GetStage(stack) > 1)
		{
			return Fail(outcome, "err-refine-stage");
		}
		byte[,,] array = WeaponMeshBuilder.VoxelsOf(stack);
		if (array == null)
		{
			return Fail(outcome, "err-refine-novoxels");
		}
		WeaponGeometry.Packed p = WeaponGeometry.Pack(array, stack.Attributes.GetInt("forgeFlip", 0), WeaponMeshBuilder.SizeFor(stack));
		if (!p.Valid)
		{
			return Fail(outcome, "err-refine-novoxels");
		}
		PlaneCut.Plane plane = new PlaneCut.Plane
		{
			Nx = nx,
			Ny = ny,
			Nz = nz,
			D = d
		};
		if (!plane.Normalize())
		{
			return Fail(outcome, "err-refine-line");
		}
		int num = p.Len * 4;
		int num2 = p.Wid * 4;
		outcome.GridW = num;
		outcome.GridH = num2;
		outcome.BeforeVoxels = p.VoxelCount;
		WeaponGeometry.Mask2D mask2D = WeaponGeometry.Mask2D.FromPacked(p);
		WeaponGeometry.Mask2D mask2D2 = LoadMask(stack, array, p);
		if (mask2D2 != null)
		{
			for (int i = 0; i < num2; i++)
			{
				for (int j = 0; j < num; j++)
				{
					if (!mask2D2.Get(j, i))
					{
						mask2D.Set(j, i, v: false);
					}
				}
			}
		}
		outcome.BeforeSub = mask2D.Count;
		outcome.AllowanceSub = Allowance(stack, mask2D.Count);
		List<CutRec> cuts = LoadCuts(stack);
		List<PlaneCut.Plane> oldPlanes = LoadPlanes(stack);
		float cy = PlaneCut.CellCenterY(p.MinY, p.Thk * 4);
		bool[] kept = new bool[num * num2];
		int before = 0;
		int after = 0;
		for (int z = 0; z < num2; z++)
		{
			for (int x = 0; x < num; x++)
			{
				if (!mask2D.Get(x, z))
				{
					continue;
				}
				bool valid = true;
				for (int c = 0; c < cuts.Count; c++)
				{
					if (CutSignedDist(cuts[c], (float)x + 0.5f, (float)z + 0.5f) <= 0f)
					{
						valid = false;
						break;
					}
				}
				if (valid)
				{
					float cx = PlaneCut.CellCenterX(x);
					float cz = PlaneCut.CellCenterZ(z);
					for (int o = 0; o < oldPlanes.Count; o++)
					{
						if (oldPlanes[o].Signed(cx, cy, cz) < 0f)
						{
							valid = false;
							break;
						}
					}
				}
				if (!valid)
				{
					continue;
				}
				before++;
				if (plane.Signed(PlaneCut.CellCenterX(x), cy, PlaneCut.CellCenterZ(z)) >= 0f)
				{
					kept[z * num + x] = true;
					after++;
				}
			}
		}
		outcome.AfterSub = after;
		outcome.RemovedSub = before - after;
		if (outcome.RemovedSub <= 0)
		{
			return Fail(outcome, "err-refine-empty-paint");
		}
		if (outcome.AfterSub <= 0)
		{
			return Fail(outcome, "err-refine-empty");
		}
		int baseSub = stack.Attributes.GetInt("ffRefineBaseSub", 0);
		if (baseSub <= 0)
		{
			baseSub = before;
		}
		float maxRemoved = WeaponBalance.Cfg?.refine?.maxRemovedFraction ?? 0.3f;
		int maxRemoveSub = (int)Math.Floor((float)baseSub * maxRemoved);
		int alreadyRemoved = baseSub - before;
		if (baseSub - outcome.AfterSub > maxRemoveSub)
		{
			outcome.AllowanceSub = Math.Max(0, maxRemoveSub - alreadyRemoved);
			outcome.PercentRemain = PercentRemain(outcome.AllowanceSub, baseSub);
			return Fail(outcome, "err-refine-limit");
		}
		outcome.AfterVoxels = outcome.BeforeVoxels;
		WeaponGeometry.Mask2D newMask = new WeaponGeometry.Mask2D
		{
			W = num,
			H = num2,
			Bits = new long[num * num2 + 63 >> 6]
		};
		for (int z2 = 0; z2 < num2; z2++)
		{
			for (int x2 = 0; x2 < num; x2++)
			{
				if (kept[z2 * num + x2])
				{
					newMask.Set(x2, z2, v: true);
				}
			}
		}
		SaveMask(stack, array, p, newMask);
		stack.Attributes.RemoveAttribute("ffStrokes");
		List<PlaneCut.Plane> planes = new List<PlaneCut.Plane>(oldPlanes);
		planes.Add(plane);
		SavePlanes(stack, planes);
		stack.Attributes.SetInt("ffRefineBaseSub", baseSub);
		if (!string.Equals(WeaponMeshBuilder.ModeOf(stack), "smooth", StringComparison.OrdinalIgnoreCase))
		{
			stack.Attributes.SetString("ffRenderMode", "smooth");
		}
		WeaponMeshBuilder.BumpGeometryRevision(stack);
		if (ForgeDemo.GetStage(stack) < 1)
		{
			ForgeDemo.SetStage(stack, 1);
		}
		outcome.Ok = true;
		outcome.BeforeSub = before;
		outcome.AllowanceSub = Math.Max(0, maxRemoveSub - (baseSub - outcome.AfterSub));
		outcome.PercentRemain = PercentRemain(outcome.AllowanceSub, baseSub);
		return outcome;
	}

	/// <summary>
	/// 一刀的磨除区域（服务端、本地、面板预览共用同一套判定）。
	/// 一刀 = 沿这条线切开的半平面：线无限延长到料边，线"另一侧"整片磨掉。
	/// side: +1 = 保留叉积正侧（z 更大那侧）、磨掉另一侧；-1 = 反过来。
	/// </summary>
	public static bool[] ComputeCut(bool[] solid, int w, int h, float[] curve, int[] xs, int[] zs, int side, bool extend = false)
	{
		bool[] array = new bool[w * h];
		if (solid == null || curve == null || curve.Length < 4)
		{
			return array;
		}
		if (side == 0)
		{
			side = 1;
		}
		int num = Math.Min(xs[0], xs[^1]);
		int num2 = Math.Max(xs[0], xs[^1]);
		float[] array2 = new float[w];
		bool[] array3 = new bool[w];
		for (int i = 0; i < w; i++)
		{
			array3[i] = (extend ? ZAtXExt(curve, (float)i + 0.5f, out array2[i], out var _) : ZAtX(curve, (float)i + 0.5f, out array2[i]));
		}
		for (int j = 0; j < h; j++)
		{
			for (int k = 0; k < w; k++)
			{
				int num3 = j * w + k;
				if (!solid[num3] || (!extend && (k < num || k > num2)) || !array3[k])
				{
					continue;
				}
				float num4 = (float)j + 0.5f - array2[k];
				if (Math.Abs(num4) <= 0.5f)
				{
					array[num3] = true;
					continue;
				}
				bool flag = num4 < 0f;
				if (((side > 0) & flag) || (side < 0 && !flag))
				{
					array[num3] = true;
				}
			}
		}
		return array;
	}

	/// <summary>点到线段（不是无限直线）的距离。</summary>
	private static float SegDistCell(float px, float pz, float ax, float az, float bx, float bz)
	{
		float num = bx - ax;
		float num2 = bz - az;
		float num3 = num * num + num2 * num2;
		float num4 = ((num3 <= 1E-06f) ? 0f : (((px - ax) * num + (pz - az) * num2) / num3));
		if (num4 < 0f)
		{
			num4 = 0f;
		}
		else if (num4 > 1f)
		{
			num4 = 1f;
		}
		float num5 = px - (ax + num * num4);
		float num6 = pz - (az + num2 * num4);
		return (float)Math.Sqrt(num5 * num5 + num6 * num6);
	}

	/// <summary>点到点的距离（子格）。</summary>
	public static float DistPoint(float ax, float az, float bx, float bz)
	{
		return (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
	}

	/// <summary>点到整条采样线（各段折线）的最近距离，单位子格。</summary>
	private static float DistToCurve(float[] c, float px, float pz)
	{
		int num = c.Length / 2;
		float num2 = float.MaxValue;
		for (int i = 0; i < num - 1; i++)
		{
			float num3 = SegDistCell(px, pz, c[i * 2], c[i * 2 + 1], c[(i + 1) * 2], c[(i + 1) * 2 + 1]);
			if (num3 < num2)
			{
				num2 = num3;
			}
		}
		return num2;
	}

	/// <summary>上一刀的两个端点（子格坐标，x/z 交替），用来让切口与轮廓相接的角保持尖锐。</summary>
	public static float[] LoadCutEnds(ItemStack stack)
	{
		if (((stack != null) ? stack.Attributes : null) == null)
		{
			return null;
		}
		IAttribute val = stack.Attributes["ffCutPts"];
		float[] array = ((ArrayAttribute<float>)(object)((val is FloatArrayAttribute) ? val : null))?.value;
		if (array == null || array.Length < 4)
		{
			return null;
		}
		return new float[4]
		{
			array[0],
			array[1],
			array[^2],
			array[^1]
		};
	}

	/// <summary>只保留跟主体（面积最大的连通块）相连的格子，其余置空。</summary>
	private static void KeepMainBody(WeaponGeometry.Mask2D mask)
	{
		int w = mask.W;
		int h = mask.H;
		int num = w * h;
		int[] array = new int[num];
		for (int i = 0; i < num; i++)
		{
			array[i] = -1;
		}
		int[] array2 = new int[num];
		int num2 = -1;
		int num3 = 0;
		int num4 = 0;
		for (int j = 0; j < num; j++)
		{
			int x = j % w;
			int z = j / w;
			if (array[j] >= 0 || !mask.Get(x, z))
			{
				continue;
			}
			int num5 = 0;
			int num6 = 0;
			int num7 = 0;
			array2[num6++] = j;
			array[j] = num4;
			while (num5 < num6)
			{
				int num8 = array2[num5++];
				num7++;
				int num9 = num8 % w;
				int num10 = num8 / w;
				for (int k = 0; k < 4; k++)
				{
					int num11 = num9 + k switch
					{
						1 => -1, 
						0 => 1, 
						_ => 0, 
					};
					int num12 = num10 + k switch
					{
						3 => -1, 
						2 => 1, 
						_ => 0, 
					};
					if (num11 >= 0 && num11 < w && num12 >= 0 && num12 < h)
					{
						int num13 = num12 * w + num11;
						if (array[num13] < 0 && mask.Get(num11, num12))
						{
							array[num13] = num4;
							array2[num6++] = num13;
						}
					}
				}
			}
			if (num7 > num3)
			{
				num3 = num7;
				num2 = num4;
			}
			num4++;
		}
		if (num2 < 0)
		{
			return;
		}
		for (int l = 0; l < h; l++)
		{
			for (int m = 0; m < w; m++)
			{
				if (mask.Get(m, l) && array[l * w + m] != num2)
				{
					mask.Set(m, l, v: false);
				}
			}
		}
	}

	/// <summary>
	/// 面板刷子：Xs/Zs 是 1/64 子格坐标，每一对就是"磨掉这一格"。
	/// 没有"保留侧"这回事，涂到哪磨到哪，边缘那一圈也能直接刮掉。
	/// </summary>
	public static Outcome ApplyBrush(ItemStack stack, int[] xs, int[] zs)
	{
		Outcome outcome = new Outcome();
		if (!WeaponMeshBuilder.IsBillet(stack))
		{
			return Fail(outcome, "err-refine-billet");
		}
		if (ForgeDemo.GetStage(stack) > 1)
		{
			return Fail(outcome, "err-refine-stage");
		}
		byte[,,] array = WeaponMeshBuilder.VoxelsOf(stack);
		if (array == null)
		{
			return Fail(outcome, "err-refine-novoxels");
		}
		WeaponGeometry.Packed p = WeaponGeometry.Pack(array, stack.Attributes.GetInt("forgeFlip", 0), WeaponMeshBuilder.SizeFor(stack));
		if (!p.Valid)
		{
			return Fail(outcome, "err-refine-novoxels");
		}
		int num = p.Len * 4;
		int num2 = p.Wid * 4;
		outcome.GridW = num;
		outcome.GridH = num2;
		outcome.BeforeVoxels = p.VoxelCount;
		WeaponGeometry.Mask2D mask2D = WeaponGeometry.Mask2D.FromPacked(p);
		WeaponGeometry.Mask2D mask2D2 = LoadMask(stack, array, p);
		if (mask2D2 != null)
		{
			for (int i = 0; i < num2; i++)
			{
				for (int j = 0; j < num; j++)
				{
					if (!mask2D2.Get(j, i))
					{
						mask2D.Set(j, i, v: false);
					}
				}
			}
		}
		outcome.BeforeSub = mask2D.Count;
		outcome.AllowanceSub = Allowance(stack, mask2D.Count);
		if (xs == null || zs == null || xs.Length == 0 || xs.Length != zs.Length)
		{
			return Fail(outcome, "err-refine-empty-paint");
		}
		WeaponGeometry.Mask2D mask2D3 = new WeaponGeometry.Mask2D
		{
			W = num,
			H = num2,
			Bits = new long[num * num2 + 63 >> 6]
		};
		for (int k = 0; k < num2; k++)
		{
			for (int l = 0; l < num; l++)
			{
				if (mask2D.Get(l, k))
				{
					mask2D3.Set(l, k, v: true);
				}
			}
		}
		for (int m = 0; m < xs.Length; m++)
		{
			if (xs[m] >= 0 && xs[m] < num && zs[m] >= 0 && zs[m] < num2)
			{
				mask2D3.Set(xs[m], zs[m], v: false);
			}
		}
		outcome.AfterSub = mask2D3.Count;
		outcome.RemovedSub = outcome.BeforeSub - outcome.AfterSub;
		if (outcome.RemovedSub <= 0)
		{
			outcome.AllowanceSub = Allowance(stack, mask2D.Count);
			return Fail(outcome, "err-refine-empty-paint");
		}
		if (outcome.AfterSub <= 0)
		{
			return Fail(outcome, "err-refine-empty");
		}
		int num3 = stack.Attributes.GetInt("ffRefineBaseSub", 0);
		if (num3 <= 0)
		{
			num3 = mask2D.Count;
		}
		float num4 = WeaponBalance.Cfg?.refine?.maxRemovedFraction ?? 0.3f;
		int num5 = (int)Math.Floor((float)num3 * num4);
		if (num3 - outcome.AfterSub > num5)
		{
			outcome.AllowanceSub = Math.Max(0, num5 - (num3 - mask2D.Count));
			return Fail(outcome, "err-refine-limit");
		}
		byte[,,] array2 = CullVoxels(array, mask2D3, p, out var afterVoxels);
		outcome.AfterVoxels = afterVoxels;
		stack.Attributes.SetBytes("voxels", BlockEntityAnvil.serializeVoxels(array2));
		SaveMask(stack, array, p, mask2D3);
		stack.Attributes.RemoveAttribute("ffStrokes");
		stack.Attributes.SetInt("ffRefineBaseSub", num3);
		WeaponMeshBuilder.BumpGeometryRevision(stack);
		if (ForgeDemo.GetStage(stack) < 1)
		{
			ForgeDemo.SetStage(stack, 1);
		}
		outcome.Ok = true;
		outcome.AllowanceSub = Math.Max(0, num5 - (num3 - outcome.AfterSub));
		return outcome;
	}

	/// <summary>体素只砍"整列全空"的列（部分保留的列留着，轮廓交给掩码）。</summary>
	private static byte[,,] CullVoxels(byte[,,] voxels, WeaponGeometry.Mask2D next, WeaponGeometry.Packed p, out int afterVoxels)
	{
		int[] array = WeaponGeometry.Bounds(voxels);
		int num = array[0];
		int num2 = array[1];
		int num3 = array[4];
		int num4 = array[5];
		bool lengthZ = p.LengthZ;
		bool gripAtMaxEnd = p.GripAtMaxEnd;
		byte[,,] array2 = new byte[voxels.GetLength(0), voxels.GetLength(1), voxels.GetLength(2)];
		afterVoxels = 0;
		for (int i = 0; i < voxels.GetLength(0); i++)
		{
			for (int j = 0; j < voxels.GetLength(1); j++)
			{
				for (int k = 0; k < voxels.GetLength(2); k++)
				{
					if (voxels[i, j, k] == 0)
					{
						continue;
					}
					int num5;
					if (lengthZ)
					{
						num5 = (gripAtMaxEnd ? (num4 - k) : (k - num3));
					}
					else
					{
						num5 = (gripAtMaxEnd ? (num2 - i) : (i - num));
					}
					int num6 = (lengthZ ? (i - num) : (k - num3));
					if (num5 < 0 || num5 >= p.Len || num6 < 0 || num6 >= p.Wid)
					{
						continue;
					}
					bool flag = false;
					for (int l = 0; l < 4; l++)
					{
						if (flag)
						{
							break;
						}
						for (int m = 0; m < 4; m++)
						{
							if (flag)
							{
								break;
							}
							if (next.Get(num5 * 4 + l, num6 * 4 + m))
							{
								flag = true;
							}
						}
					}
					if (flag)
					{
						array2[i, j, k] = voxels[i, j, k];
						afterVoxels++;
					}
				}
			}
		}
		return array2;
	}

	/// <summary>把一条线段光栅化进二值格（Bresenham），刷子按格填。</summary>
	private static void RasterLine(bool[,] g, int x0, int z0, int x1, int z1)
	{
		int length = g.GetLength(0);
		int length2 = g.GetLength(1);
		int num = Math.Abs(x1 - x0);
		int num2 = ((x0 < x1) ? 1 : (-1));
		int num3 = -Math.Abs(z1 - z0);
		int num4 = ((z0 < z1) ? 1 : (-1));
		int num5 = num + num3;
		while (true)
		{
			if (x0 >= 0 && x0 < length && z0 >= 0 && z0 < length2)
			{
				g[x0, z0] = true;
			}
			if (x0 != x1 || z0 != z1)
			{
				int num6 = 2 * num5;
				if (num6 >= num3)
				{
					num5 += num3;
					x0 += num2;
				}
				if (num6 <= num)
				{
					num5 += num;
					z0 += num4;
				}
				continue;
			}
			break;
		}
	}

	/// <summary>四邻域洪泛，边界格与网格外都不可穿。</summary>
	private static bool[,] Flood(bool[,] edge, int w, int h, int sx, int sz)
	{
		bool[,] array = new bool[w, h];
		Queue<int> queue = new Queue<int>();
		array[sx, sz] = true;
		queue.Enqueue(sz * w + sx);
		while (queue.Count > 0)
		{
			int num = queue.Dequeue();
			int num2 = num % w;
			int num3 = num / w;
			int[][] array2 = new int[4][]
			{
				new int[2] { 1, 0 },
				new int[2] { -1, 0 },
				new int[2] { 0, 1 },
				new int[2] { 0, -1 }
			};
			foreach (int[] array3 in array2)
			{
				int num4 = num2 + array3[0];
				int num5 = num3 + array3[1];
				if (num4 >= 0 && num4 < w && num5 >= 0 && num5 < h && !edge[num4, num5] && !array[num4, num5])
				{
					array[num4, num5] = true;
					queue.Enqueue(num5 * w + num4);
				}
			}
		}
		return array;
	}
}
