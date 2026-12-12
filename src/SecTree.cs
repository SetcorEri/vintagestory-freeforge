/// <summary>分段弯的层树：算每格属于哪一段、折缝在哪一列、模型坐标与段坐标互转。</summary>

using System.Collections.Generic;

namespace Freeforge;

public static class SecTree
{
	public static SecXform[] Spaces(IList<WeaponSections.Sec> list)
	{
		if (list == null)
		{
			return new SecXform[0];
		}
		SecXform[] array = new SecXform[list.Count];
		for (int i = 0; i < list.Count; i++)
		{
			WeaponSections.Sec sec = list[i];
			if (sec == null)
			{
				array[i] = SecXform.Ident;
				continue;
			}
			SecXform outer = ((sec.Parent >= 0 && sec.Parent < i) ? array[sec.Parent] : SecXform.Ident);
			array[i] = SecXform.Compose(outer, SecXform.Of(sec));
		}
		return array;
	}

	public static int DeepestIndex(IList<WeaponSections.Sec> list, SecXform[] sp, float x, float z)
	{
		if (list == null || sp == null)
		{
			return -1;
		}
		int result = -1;
		for (int i = 0; i < list.Count && i < sp.Length; i++)
		{
			WeaponSections.Sec sec = list[i];
			if (sec != null && sec.Contains(x, z))
			{
				result = i;
			}
		}
		return result;
	}

	public static WeaponSections.Sec Deepest(IList<WeaponSections.Sec> list, SecXform[] sp, float x, float z)
	{
		int num = DeepestIndex(list, sp, x, z);
		if (num < 0 || num >= list.Count)
		{
			return null;
		}
		return list[num];
	}

	public static bool SeamBand(IList<WeaponSections.Sec> list, int di, float x)
	{
		if (list == null || di < 0 || di >= list.Count)
		{
			return false;
		}
		WeaponSections.Sec sec = list[di];
		if (sec == null || sec.Parent < 0 || sec.Parent >= list.Count || sec.Parent >= di)
		{
			return false;
		}
		if (x >= (float)sec.X0)
		{
			return x < (float)sec.X0 + 4f;
		}
		return false;
	}

	public static void ToModel(IList<WeaponSections.Sec> list, SecXform[] sp, int space, float x, float z, out float mx, out float mz)
	{
		((space >= 0 && sp != null && space < sp.Length) ? sp[space] : SecXform.Ident).Apply(x, z, out mx, out mz);
	}

	public static void FromModel(IList<WeaponSections.Sec> list, SecXform[] sp, int space, float x, float z, out float lx, out float lz)
	{
		((space >= 0 && sp != null && space < sp.Length) ? sp[space] : SecXform.Ident).Inv(x, z, out lx, out lz);
	}
}
