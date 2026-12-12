/// <summary>分段数据：每段的折角、偏移、宽度区间和父段。</summary>

using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace Freeforge;

public static class WeaponSections
{
	public sealed class Sec
	{
		public int X0;

		public int X1;

		public int Z0;

		public int Z1;

		public float Angle;

		public float OffX;

		public float OffZ;

		public int Parent = -1;

		public float PivotX => X0;

		public float PivotZ => (float)(Z0 + Z1) * 0.5f;

		public bool Contains(float x, float z)
		{
			if (x >= (float)X0 && x <= (float)X1 && z >= (float)Z0)
			{
				return z <= (float)Z1;
			}
			return false;
		}

		public void ToWorld(float x, float z, out float wx, out float wz)
		{
			if (Math.Abs(Angle) > 0.01f)
			{
				float num = Angle * (float)Math.PI / 180f;
				float num2 = (float)Math.Cos(num);
				float num3 = (float)Math.Sin(num);
				float num4 = x - PivotX;
				float num5 = z - PivotZ;
				wx = PivotX + num4 * num2 - num5 * num3;
				wz = PivotZ + num4 * num3 + num5 * num2;
			}
			else
			{
				wx = x;
				wz = z;
			}
			wx += OffX;
			wz += OffZ;
		}

		public void ToLocal(float x, float z, out float lx, out float lz)
		{
			x -= OffX;
			z -= OffZ;
			if (Math.Abs(Angle) > 0.01f)
			{
				float num = (0f - Angle) * (float)Math.PI / 180f;
				float num2 = (float)Math.Cos(num);
				float num3 = (float)Math.Sin(num);
				float num4 = x - PivotX;
				float num5 = z - PivotZ;
				lx = PivotX + num4 * num2 - num5 * num3;
				lz = PivotZ + num4 * num3 + num5 * num2;
			}
			else
			{
				lx = x;
				lz = z;
			}
		}
	}

	public const string Attr = "ffSections";

	/// <summary>新版分区数据带有整体位移，写这个标记区分 5 列（旧）和 7 列（新）。</summary>
	public const string AttrVer = "ffSecVer";

	public static List<Sec> Load(ItemStack stack)
	{
		List<Sec> list = new List<Sec>();
		if (((stack != null) ? stack.Attributes : null) == null)
		{
			return list;
		}
		IAttribute val = stack.Attributes["ffSections"];
		float[] array = ((ArrayAttribute<float>)(object)((val is FloatArrayAttribute) ? val : null))?.value;
		if (array == null)
		{
			return list;
		}
		int num = (stack.Attributes.HasAttribute("ffSecVer") ? 8 : 5);
		if (num == 8 && array.Length % 8 != 0)
		{
			num = ((array.Length % 7 == 0) ? 7 : 5);
		}
		for (int i = 0; i + 4 < array.Length; i += num)
		{
			list.Add(new Sec
			{
				X0 = (int)Math.Round(array[i]),
				X1 = (int)Math.Round(array[i + 1]),
				Z0 = (int)Math.Round(array[i + 2]),
				Z1 = (int)Math.Round(array[i + 3]),
				Angle = array[i + 4],
				OffX = ((num >= 7 && i + 5 < array.Length) ? array[i + 5] : 0f),
				OffZ = ((num >= 7 && i + 6 < array.Length) ? array[i + 6] : 0f),
				Parent = ((num >= 8 && i + 7 < array.Length) ? ((int)Math.Round(array[i + 7])) : (-1))
			});
		}
		return list;
	}

	public static void Save(ItemStack stack, List<Sec> list)
	{
		//IL_00f8: Unknown result type (might be due to invalid IL or missing references)
		//IL_0102: Expected Obj, but got Unknown
		if (((stack != null) ? stack.Attributes : null) == null)
		{
			return;
		}
		if (list == null || list.Count == 0)
		{
			stack.Attributes.RemoveAttribute("ffSections");
			stack.Attributes.RemoveAttribute("ffSecVer");
			return;
		}
		float[] array = new float[list.Count * 8];
		for (int i = 0; i < list.Count; i++)
		{
			Sec sec = list[i];
			array[i * 8] = sec.X0;
			array[i * 8 + 1] = sec.X1;
			array[i * 8 + 2] = sec.Z0;
			array[i * 8 + 3] = sec.Z1;
			array[i * 8 + 4] = ((Math.Abs(sec.Angle) < 0.01f) ? 0f : sec.Angle);
			array[i * 8 + 5] = sec.OffX;
			array[i * 8 + 6] = sec.OffZ;
			array[i * 8 + 7] = sec.Parent;
		}
		stack.Attributes["ffSections"] = (IAttribute)new FloatArrayAttribute(array);
		stack.Attributes.SetInt("ffSecVer", 2);
	}

	/// <summary>点落在哪一块里（先命中先返回）；没有就 null。</summary>
	public static Sec Hit(List<Sec> list, float x, float z)
	{
		if (list == null)
		{
			return null;
		}
		for (int i = 0; i < list.Count; i++)
		{
			if (list[i].Contains(x, z))
			{
				return list[i];
			}
		}
		return null;
	}

	/// <summary>
	/// 把点的平面坐标（子格下标）按所属分区旋转一次。
	/// 返回 false 表示这个点不属于任何分区，坐标不动。
	/// </summary>
	public static bool Rotate(List<Sec> list, ref float x, ref float z)
	{
		Sec sec = Hit(list, x, z);
		if (sec == null || Math.Abs(sec.Angle) < 0.01f)
		{
			return sec != null;
		}
		float num = sec.Angle * (float)Math.PI / 180f;
		float num2 = (float)Math.Cos(num);
		float num3 = (float)Math.Sin(num);
		float num4 = x - sec.PivotX;
		float num5 = z - sec.PivotZ;
		x = sec.PivotX + num4 * num2 - num5 * num3;
		z = sec.PivotZ + num4 * num3 + num5 * num2;
		return true;
	}
}
