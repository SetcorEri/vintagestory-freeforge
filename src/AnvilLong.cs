/// <summary>加长砧：32 格长的砧面。包含判定、选择框重算和长砧专用数据格式。</summary>

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Freeforge;

public static class AnvilLong
{
	public const int LenCells = 32;

	private const byte Magic0 = 70;

	private const byte Magic1 = 70;

	private const byte Magic2 = 88;

	private static readonly FieldInfo SelectionBoxesField = AccessTools.Field(typeof(BlockEntityAnvil), "selectionBoxes");

	private static readonly MethodInfo RegenBoxesMethod = AccessTools.Method(typeof(BlockEntityAnvil), "RegenMeshAndSelectionBoxes", (Type[])null, (Type[])null);

	public static bool IsLong(byte[,,] v)
	{
		if (v != null)
		{
			if (v.GetLength(0) <= 16)
			{
				return v.GetLength(2) > 16;
			}
			return true;
		}
		return false;
	}

	public static void RegenBoxes(BlockEntityAnvil be)
	{
		try
		{
			RegenBoxesMethod?.Invoke(be, null);
		}
		catch
		{
		}
	}

	public static byte[,,] Widen(byte[,,] src)
	{
		int length = src.GetLength(0);
		int length2 = src.GetLength(1);
		int length3 = src.GetLength(2);
		if (length != 16 || length3 != 16 || length2 <= 0)
		{
			return src;
		}
		byte[,,] array = new byte[32, length2, length3];
		for (int i = 0; i < length; i++)
		{
			for (int j = 0; j < length2; j++)
			{
				for (int k = 0; k < length3; k++)
				{
					array[i, j, k] = src[i, j, k];
				}
			}
		}
		return array;
	}

	public static byte[] SerializeLong(byte[,,] voxels)
	{
		int length = voxels.GetLength(0);
		int length2 = voxels.GetLength(1);
		int length3 = voxels.GetLength(2);
		int num = length * length2 * length3;
		byte[] array = new byte[6 + (num + 3) / 4];
		array[0] = 70;
		array[1] = 70;
		array[2] = 88;
		array[3] = (byte)length;
		array[4] = (byte)length2;
		array[5] = (byte)length3;
		int num2 = 0;
		for (int i = 0; i < length; i++)
		{
			for (int j = 0; j < length2; j++)
			{
				for (int k = 0; k < length3; k++)
				{
					int num3 = 2 * (num2 % 4);
					array[6 + num2 / 4] |= (byte)((voxels[i, j, k] & 3) << num3);
					num2++;
				}
			}
		}
		return array;
	}

	public static byte[,,] DeserializeLong(byte[] data)
	{
		int num = data[3];
		int num2 = data[4];
		int num3 = data[5];
		if (num <= 0 || num2 <= 0 || num3 <= 0)
		{
			return null;
		}
		int num4 = num * num2 * num3;
		if (data.Length < 6 + (num4 + 3) / 4)
		{
			return null;
		}
		byte[,,] array = new byte[num, num2, num3];
		int num5 = 0;
		for (int i = 0; i < num; i++)
		{
			for (int j = 0; j < num2; j++)
			{
				for (int k = 0; k < num3; k++)
				{
					array[i, j, k] = (byte)((data[6 + num5 / 4] >> 2 * (num5 % 4)) & 3);
					num5++;
				}
			}
		}
		return array;
	}

	public static MeshData GenLongMesh(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels)
	{
		if (stack == null)
		{
			return null;
		}
		int length = voxels.GetLength(0);
		int length2 = voxels.GetLength(1);
		int length3 = voxels.GetLength(2);
		MeshData val = null;
		for (int i = 0; i < length; i += 16)
		{
			for (int j = 0; j < length3; j += 16)
			{
				int num = Math.Min(16, length - i);
				int num2 = Math.Min(16, length3 - j);
				byte[,,] array = new byte[16, length2, 16];
				bool flag = false;
				for (int k = 0; k < num; k++)
				{
					for (int l = 0; l < length2; l++)
					{
						for (int m = 0; m < num2; m++)
						{
							byte b = voxels[i + k, l, j + m];
							if (b != 0)
							{
								array[k, l, m] = b;
								flag = true;
							}
						}
					}
				}
				if (!flag)
				{
					continue;
				}
				MeshData val2 = ItemWorkItem.GenMesh(capi, stack, array);
				if (val2 != null)
				{
					if (val == null)
					{
						val = val2;
					}
					else
					{
						val.AddMeshData(val2, (float)i / 16f, 0f, (float)j / 16f);
					}
				}
			}
		}
		return val;
	}

	public static void RebuildSelectionBoxes(BlockEntityAnvil be)
	{
		//IL_009b: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a5: Expected Obj, but got Unknown
		byte[,,] voxels = be.Voxels;
		if (voxels == null)
		{
			return;
		}
		int length = voxels.GetLength(0);
		int length2 = voxels.GetLength(1);
		int length3 = voxels.GetLength(2);
		List<Cuboidf> list = new List<Cuboidf> { null };
		for (int i = 0; i < length; i++)
		{
			for (int j = 0; j < length2; j++)
			{
				for (int k = 0; k < length3; k++)
				{
					if (voxels[i, j, k] != 0)
					{
						float num = (float)(j + 10) / 16f;
						list.Add(new Cuboidf((float)i / 16f, num, (float)k / 16f, (float)i / 16f + 0.0625f, num + 0.0625f, (float)k / 16f + 0.0625f));
					}
				}
			}
		}
		SelectionBoxesField?.SetValue(be, list.ToArray());
	}

	public static Cuboidf[] GetBoxes(BlockEntityAnvil be)
	{
		return SelectionBoxesField?.GetValue(be) as Cuboidf[];
	}

	private static bool In(Vec3i p, int lx, int ly, int lz)
	{
		if (p.X >= 0 && p.X < lx && p.Y >= 0 && p.Y < ly && p.Z >= 0)
		{
			return p.Z < lz;
		}
		return false;
	}

	public static void Hit(BlockEntityAnvil be, Vec3i p)
	{
		//IL_0080: Unknown result type (might be due to invalid IL or missing references)
		//IL_008d: Expected Obj, but got Unknown
		byte[,,] voxels = be.Voxels;
		int length = voxels.GetLength(0);
		int length2 = voxels.GetLength(1);
		int length3 = voxels.GetLength(2);
		if (!In(p, length, length2, length3) || voxels[p.X, p.Y, p.Z] != 1 || p.Y <= 0)
		{
			return;
		}
		int num = 0;
		for (int i = -1; i <= 1; i++)
		{
			for (int j = -1; j <= 1; j++)
			{
				if ((i != 0 || j != 0) && In(new Vec3i(p.X + i, p.Y, p.Z + j), length, length2, length3) && voxels[p.X + i, p.Y, p.Z + j] == 1 && MoveDown(be, p.Clone().Add(i, 0, j), null, 1))
				{
					num++;
				}
			}
		}
		if (voxels[p.X, p.Y, p.Z] == 1 && MoveDown(be, p.Clone(), null, 1))
		{
			num++;
		}
		if (num != 0)
		{
			return;
		}
		Vec3i val = null;
		for (int k = -1; k <= 1; k++)
		{
			for (int l = -1; l <= 1; l++)
			{
				if ((k == 0 && l == 0) || p.X + 2 * k < 0 || p.X + 2 * k >= length || p.Z + 2 * l < 0 || p.Z + 2 * l >= length3)
				{
					continue;
				}
				bool flag = voxels[p.X + 2 * k, p.Y, p.Z + 2 * l] == 0;
				if ((voxels[p.X + k, p.Y, p.Z + l] == 1) & flag)
				{
					voxels[p.X + k, p.Y, p.Z + l] = 0;
					if (voxels[p.X + 2 * k, p.Y - 1, p.Z + 2 * l] == 0)
					{
						voxels[p.X + 2 * k, p.Y - 1, p.Z + 2 * l] = 1;
					}
					else
					{
						voxels[p.X + 2 * k, p.Y, p.Z + 2 * l] = 1;
					}
				}
				else if (flag)
				{
					val = p.Clone().Add(k, 0, l);
				}
			}
		}
		if (val != (Vec3i)null && voxels[p.X, p.Y, p.Z] == 1)
		{
			voxels[p.X, p.Y, p.Z] = 0;
			if (voxels[val.X, val.Y - 1, val.Z] == 0)
			{
				voxels[val.X, val.Y - 1, val.Z] = 1;
			}
			else
			{
				voxels[val.X, val.Y, val.Z] = 1;
			}
		}
	}

	public static void Split(BlockEntityAnvil be, Vec3i p)
	{
		byte[,,] voxels = be.Voxels;
		int length = voxels.GetLength(0);
		int length2 = voxels.GetLength(1);
		int length3 = voxels.GetLength(2);
		if (!In(p, length, length2, length3))
		{
			return;
		}
		if (voxels[p.X, p.Y, p.Z] == 2)
		{
			for (int i = -1; i <= 1; i++)
			{
				for (int j = -1; j <= 1; j++)
				{
					int num = p.X + i;
					int num2 = p.Z + j;
					if (num >= 0 && num2 >= 0 && num < length && num2 < length3 && voxels[num, p.Y, num2] == 2)
					{
						voxels[num, p.Y, num2] = 0;
					}
				}
			}
		}
		voxels[p.X, p.Y, p.Z] = 0;
	}

	public static void Upset(BlockEntityAnvil be, Vec3i p, BlockFacing towardsFace)
	{
		byte[,,] voxels = be.Voxels;
		int length = voxels.GetLength(0);
		int length2 = voxels.GetLength(1);
		int length3 = voxels.GetLength(2);
		if (!In(p, length, length2, length3) || voxels[p.X, p.Y, p.Z] != 1 || (p.Y < length2 - 1 && voxels[p.X, p.Y + 1, p.Z] != 0))
		{
			return;
		}
		Vec3i val = p.Clone().Add(towardsFace, 1);
		Vec3i normali = towardsFace.Opposite.Normali;
		if (!In(val, length, length2, length3))
		{
			return;
		}
		if (p.Y > 0)
		{
			if (voxels[val.X, val.Y, val.Z] == 0 && voxels[val.X, val.Y - 1, val.Z] != 0)
			{
				voxels[val.X, val.Y, val.Z] = 1;
				voxels[p.X, p.Y, p.Z] = 0;
				return;
			}
			val.Y++;
			if (p.X + normali.X >= 0 && p.X + normali.X < length && p.Z + normali.Z >= 0 && p.Z + normali.Z < length3)
			{
				if (val.Y < length2 && voxels[val.X, val.Y, val.Z] == 0 && voxels[val.X, val.Y - 1, val.Z] != 0 && voxels[p.X + normali.X, p.Y, p.Z + normali.Z] == 0)
				{
					voxels[val.X, val.Y, val.Z] = 1;
					voxels[p.X, p.Y, p.Z] = 0;
				}
				else if (!MoveDown(be, p.Clone(), towardsFace, 1))
				{
					MoveDown(be, p.Clone(), towardsFace, 2);
				}
			}
		}
		else
		{
			val.Y++;
			if (In(val, length, length2, length3) && p.X + normali.X >= 0 && p.X + normali.X < length && p.Z + normali.Z >= 0 && p.Z + normali.Z < length3 && val.Y < length2 && voxels[val.X, val.Y, val.Z] == 0 && voxels[val.X, val.Y - 1, val.Z] != 0 && voxels[p.X + normali.X, p.Y, p.Z + normali.Z] == 0)
			{
				voxels[val.X, val.Y, val.Z] = 1;
				voxels[p.X, p.Y, p.Z] = 0;
			}
		}
	}

	private static Vec3i ClosestBfs(BlockEntityAnvil be, Vec3i start, BlockFacing towardsFace, int maxDist)
	{
		byte[,,] voxels = be.Voxels;
		int length = voxels.GetLength(0);
		int length2 = voxels.GetLength(1);
		int length3 = voxels.GetLength(2);
		Queue<Vec3i> queue = new Queue<Vec3i>();
		HashSet<Vec3i> hashSet = new HashSet<Vec3i>();
		queue.Enqueue(start);
		while (queue.Count > 0)
		{
			Vec3i val = queue.Dequeue();
			for (int i = 0; i < BlockFacing.HORIZONTALS.Length; i++)
			{
				BlockFacing val2 = BlockFacing.HORIZONTALS[i];
				Vec3i val3 = val.Clone().Add(val2, 1);
				if (!In(val3, length, length2, length3) || hashSet.Contains(val3))
				{
					continue;
				}
				hashSet.Add(val3);
				double num = val3.X - start.X;
				double num2 = val3.Z - start.Z;
				double num3 = GameMath.Sqrt(num * num + num2 * num2);
				if (!(num3 > (double)maxDist))
				{
					num /= num3;
					num2 /= num3;
					if ((towardsFace == null || Math.Abs((float)Math.Acos((double)towardsFace.Normalf.X * num + (double)towardsFace.Normalf.Z * num2)) < 0.43633232f) && voxels[val3.X, val3.Y, val3.Z] == 0)
					{
						return val3;
					}
					if (voxels[val3.X, val3.Y, val3.Z] == 1)
					{
						queue.Enqueue(val3);
					}
				}
			}
		}
		return null;
	}

	private static bool MoveDown(BlockEntityAnvil be, Vec3i p, BlockFacing towardsFace, int maxDist)
	{
		byte[,,] voxels = be.Voxels;
		voxels.GetLength(1);
		int y = p.Y;
		while (p.Y > 0)
		{
			p.Y--;
			Vec3i val = ClosestBfs(be, p, towardsFace, maxDist);
			if (val == (Vec3i)null)
			{
				continue;
			}
			voxels[p.X, y, p.Z] = 0;
			for (int i = 0; i <= val.Y; i++)
			{
				if (voxels[val.X, i, val.Z] == 0)
				{
					voxels[val.X, i, val.Z] = 1;
					return true;
				}
			}
			return true;
		}
		return false;
	}

	public static bool Rotate(BlockEntityAnvil be, bool ccw)
	{
		byte[,,] voxels = be.Voxels;
		if (voxels == null)
		{
			return false;
		}
		int length = voxels.GetLength(0);
		int length2 = voxels.GetLength(1);
		int length3 = voxels.GetLength(2);
		byte[,,] array = new byte[length3, length2, length];
		for (int i = 0; i < length; i++)
		{
			for (int j = 0; j < length2; j++)
			{
				for (int k = 0; k < length3; k++)
				{
					array[k, j, i] = (ccw ? voxels[i, j, length3 - 1 - k] : voxels[length - 1 - i, j, k]);
				}
			}
		}
		be.Voxels = array;
		be.rotation = (be.rotation + (ccw ? 270 : 90)) % 360;
		RegenBoxes(be);
		((BlockEntity)be).MarkDirty(false, (IPlayer)null);
		return true;
	}

	public static bool HasMetal(BlockEntityAnvil be)
	{
		byte[,,] voxels = be.Voxels;
		if (voxels == null)
		{
			return false;
		}
		int length = voxels.GetLength(0);
		int length2 = voxels.GetLength(1);
		int length3 = voxels.GetLength(2);
		for (int i = 0; i < length; i++)
		{
			for (int j = 0; j < length2; j++)
			{
				for (int k = 0; k < length3; k++)
				{
					if (voxels[i, j, k] == 1)
					{
						return true;
					}
				}
			}
		}
		return false;
	}
}
