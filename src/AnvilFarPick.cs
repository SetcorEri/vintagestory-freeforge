/// <summary>砧上远距离点选：准心够不到砧面时也用射线找最近的砧/胚料，并把命中点投到砧面上。</summary>

using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Freeforge;

public static class AnvilFarPick
{
	private sealed class Hit
	{
		public BlockPos Pos;

		public Block Block;

		public int Index;

		public int Axis;

		public int Sign;

		public double X;

		public double Y;

		public double Z;
	}

	public static ICoreClientAPI Api;

	private const float Pad = 0.004f;

	private static long lastErrorLogMs;

	private static readonly Cuboidf UnitCube = new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f);

	public static void Refine()
	{
		try
		{
			RefineInner();
		}
		catch (Exception ex)
		{
			long tickCount = Environment.TickCount64;
			if (tickCount - lastErrorLogMs <= 5000)
			{
				return;
			}
			lastErrorLogMs = tickCount;
			try
			{
				ICoreClientAPI api = Api;
				if (api != null)
				{
					ILogger logger = ((ICoreAPI)api).Logger;
					if (logger != null)
					{
						logger.Warning("[freeforge] 砧外拾取出错: " + ex);
					}
				}
			}
			catch
			{
			}
		}
	}

	private static void RefineInner()
	{
		//IL_00dc: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e2: Invalid comparison between Unknown and I4
		//IL_0172: Unknown result type (might be due to invalid IL or missing references)
		//IL_0179: Expected Obj, but got Unknown
		//IL_02db: Unknown result type (might be due to invalid IL or missing references)
		//IL_02e0: Unknown result type (might be due to invalid IL or missing references)
		//IL_02ed: Unknown result type (might be due to invalid IL or missing references)
		//IL_02fa: Unknown result type (might be due to invalid IL or missing references)
		//IL_0305: Unknown result type (might be due to invalid IL or missing references)
		//IL_0345: Unknown result type (might be due to invalid IL or missing references)
		//IL_034f: Expected Obj, but got Unknown
		//IL_034f: Unknown result type (might be due to invalid IL or missing references)
		//IL_035c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0368: Expected Obj, but got Unknown
		//IL_0221: Unknown result type (might be due to invalid IL or missing references)
		//IL_0226: Unknown result type (might be due to invalid IL or missing references)
		//IL_0233: Unknown result type (might be due to invalid IL or missing references)
		//IL_0240: Unknown result type (might be due to invalid IL or missing references)
		//IL_0248: Unknown result type (might be due to invalid IL or missing references)
		//IL_0288: Unknown result type (might be due to invalid IL or missing references)
		//IL_0292: Expected Obj, but got Unknown
		//IL_0292: Unknown result type (might be due to invalid IL or missing references)
		//IL_029f: Unknown result type (might be due to invalid IL or missing references)
		//IL_02ab: Expected Obj, but got Unknown
		ICoreClientAPI api = Api;
		if (api == null)
		{
			return;
		}
		IClientWorldAccessor world = api.World;
		IPlayer val = (IPlayer)(object)((world != null) ? world.Player : null);
		EntityPlayer val2 = ((val != null) ? val.Entity : null);
		if (val2 == null)
		{
			return;
		}
		BlockSelection blockSelection = val2.BlockSelection;
		if (blockSelection != null)
		{
			Block block = blockSelection.Block;
			bool? flag;
			if (block == null)
			{
				flag = null;
			}
			else
			{
				AssetLocation code = ((RegistryObject)block).Code;
				flag = ((code == null) ? ((bool?)null) : code.Path?.StartsWith("anvilpart", StringComparison.Ordinal));
			}
			bool? flag2 = flag;
			if (flag2 == true)
			{
				return;
			}
		}
		IPlayerInventoryManager inventoryManager = val.InventoryManager;
		object obj;
		if (inventoryManager == null)
		{
			obj = null;
		}
		else
		{
			ItemSlot activeHotbarSlot = inventoryManager.ActiveHotbarSlot;
			obj = ((activeHotbarSlot != null) ? activeHotbarSlot.Itemstack : null);
		}
		ItemStack val3 = (ItemStack)obj;
		if (((val3 != null) ? val3.Collectible : null) == null || (!(val3.Collectible is ItemHammer) && (int)val3.Collectible.Tool.GetValueOrDefault() != 5))
		{
			return;
		}
		EntityPos pos = ((Entity)val2).Pos;
		Vec3d val4 = pos.XYZ.AddCopy(((Entity)val2).LocalEyePos);
		double num = val.WorldData.PickingRange;
		Ray val5 = Ray.FromAngles(val4, pos.Pitch, pos.Yaw, (float)num);
		double length = val5.Length;
		if (length < 1E-06)
		{
			return;
		}
		Vec3d dir = new Vec3d(val5.dir.X / length, val5.dir.Y / length, val5.dir.Z / length);
		IBlockAccessor blockAccessor = ((IWorldAccessor)api.World).BlockAccessor;
		float[] array = new float[2] { 0.004f, 0.02f };
		foreach (float pad in array)
		{
			Hit hit = Scan(blockAccessor, val4, dir, num, pad);
			if (hit != null)
			{
				BlockFacing face;
				if (hit.Axis != 0)
				{
					if (hit.Axis != 1)
					{
						face = ((hit.Sign > 0) ? BlockFacing.SOUTH : BlockFacing.NORTH);
					}
					else
					{
						face = ((hit.Sign > 0) ? BlockFacing.UP : BlockFacing.DOWN);
					}
				}
				else
				{
					face = ((hit.Sign > 0) ? BlockFacing.EAST : BlockFacing.WEST);
				}
				val2.BlockSelection = new BlockSelection
				{
					Position = hit.Pos,
					Block = hit.Block,
					Face = face,
					HitPosition = new Vec3d(hit.X - (double)hit.Pos.X, hit.Y - (double)hit.Pos.Y, hit.Z - (double)hit.Pos.Z),
					SelectionBoxIndex = hit.Index,
					DidOffset = false
				};
				return;
			}
		}
		Hit hit2 = ScanNearest(blockAccessor, val4, dir, num, 0.105);
		if (hit2 != null)
		{
			val2.BlockSelection = new BlockSelection
			{
				Position = hit2.Pos,
				Block = hit2.Block,
				Face = BlockFacing.UP,
				HitPosition = new Vec3d(hit2.X - (double)hit2.Pos.X, hit2.Y - (double)hit2.Pos.Y, hit2.Z - (double)hit2.Pos.Z),
				SelectionBoxIndex = hit2.Index,
				DidOffset = false
			};
		}
	}

	/// <summary>
	/// 沿视线找"离射线最近的砧外体素"（不要求射线真的穿过它）。
	/// 容差按"视角"算而不是按世界距离算：允许的偏移 = 距离 × tan(角度)，
	/// 这样站近站远手感一致。按世界距离给的固定容差，站得越近等于角度越大，
	/// 就会把边缘那格的选点让给里面那一格，看起来就是"非得站远才选得中"。
	/// </summary>
	private static Hit ScanNearest(IBlockAccessor acc, Vec3d eye, Vec3d dir, double reach, double maxAngleRad)
	{
		//IL_0007: Unknown result type (might be due to invalid IL or missing references)
		//IL_000d: Expected Obj, but got Unknown
		//IL_021a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0141: Unknown result type (might be due to invalid IL or missing references)
		//IL_0147: Invalid comparison between Unknown and I4
		//IL_014b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0152: Invalid comparison between Unknown and I4
		//IL_0295: Unknown result type (might be due to invalid IL or missing references)
		//IL_029c: Expected Obj, but got Unknown
		HashSet<long> hashSet = new HashSet<long>();
		BlockPos val = new BlockPos(0);
		double num = double.MaxValue;
		Hit result = null;
		double num2 = 1.0;
		List<BlockEntityAnvil> list = new List<BlockEntityAnvil>();
		List<BlockPos> list2 = new List<BlockPos>();
		BlockPos val2 = null;
		for (double num3 = 0.05; num3 <= reach + 0.5; num3 += 0.25)
		{
			int num4 = (int)Math.Floor(eye.X + dir.X * num3);
			int num5 = (int)Math.Floor(eye.Y + dir.Y * num3);
			int num6 = (int)Math.Floor(eye.Z + dir.Z * num3);
			long item = ((long)(num4 & 0x1FFFFF) << 44) | ((long)(num5 & 0x1FFFFF) << 22) | (num6 & 0x1FFFFF);
			if (!hashSet.Add(item))
			{
				continue;
			}
			val.Set(num4, num5, num6);
			Block block = acc.GetBlock(val);
			if (block != null && ((CollectibleObject)block).Id != 0)
			{
				BlockEntity blockEntity = acc.GetBlockEntity(val);
				BlockEntityAnvil val3 = (BlockEntityAnvil)(object)((blockEntity is BlockEntityAnvil) ? blockEntity : null);
				double tHit;
				int axis;
				int sign;
				double hx;
				double hy;
				double hz;
				if (val3 != null && AnvilFreeforge.IsWeaponAnvil(val3) && AnvilLong.IsLong(val3.Voxels))
				{
					list.Add(val3);
					list2.Add(val.Copy());
				}
				else if (block.CollisionBoxes != null && block.CollisionBoxes.Length != 0 && (int)block.BlockMaterial != 8 && (int)block.BlockMaterial != 17 && RayCuboid(eye, dir, val, UnitCube, 0f, out tHit, out axis, out sign, out hx, out hy, out hz) && tHit > 0.01 && tHit < num)
				{
					num = tHit;
					val2 = val.Copy();
				}
			}
		}
		if (list.Count == 0)
		{
			BlockPos val4 = val2 ?? new BlockPos((int)Math.Floor(eye.X + dir.X * 2.0), (int)Math.Floor(eye.Y + dir.Y * 2.0), (int)Math.Floor(eye.Z + dir.Z * 2.0));
			for (int i = -2; i <= 2; i++)
			{
				for (int j = -2; j <= 2; j++)
				{
					for (int k = -2; k <= 2; k++)
					{
						int num7 = val4.X + i;
						int num8 = val4.Y + j;
						int num9 = val4.Z + k;
						long item2 = ((long)(num7 & 0x1FFFFF) << 44) | ((long)(num8 & 0x1FFFFF) << 22) | (num9 & 0x1FFFFF);
						if (!hashSet.Add(item2))
						{
							continue;
						}
						BlockPos val5 = new BlockPos(num7, num8, num9);
						Block block2 = acc.GetBlock(val5);
						if (block2 != null && ((CollectibleObject)block2).Id != 0)
						{
							BlockEntity blockEntity2 = acc.GetBlockEntity(val5);
							BlockEntityAnvil val6 = (BlockEntityAnvil)(object)((blockEntity2 is BlockEntityAnvil) ? blockEntity2 : null);
							if (val6 != null && AnvilFreeforge.IsWeaponAnvil(val6) && AnvilLong.IsLong(val6.Voxels))
							{
								list.Add(val6);
								list2.Add(val5);
							}
						}
					}
				}
			}
		}
		for (int l = 0; l < list.Count; l++)
		{
			BlockEntityAnvil be = list[l];
			BlockPos val7 = list2[l];
			Cuboidf[] boxes = AnvilLong.GetBoxes(be);
			if (boxes == null)
			{
				continue;
			}
			Block block3 = acc.GetBlock(val7);
			if (block3 == null)
			{
				continue;
			}
			for (int m = 1; m < boxes.Length; m++)
			{
				Cuboidf val8 = boxes[m];
				if (val8 == null)
				{
					continue;
				}
				double num10 = (double)val7.X + (double)(val8.X1 + val8.X2) * 0.5;
				double num11 = (double)val7.Y + (double)(val8.Y1 + val8.Y2) * 0.5;
				double num12 = (double)val7.Z + (double)(val8.Z1 + val8.Z2) * 0.5;
				double num13 = num10 - eye.X;
				double num14 = num11 - eye.Y;
				double num15 = num12 - eye.Z;
				double num16 = num13 * dir.X + num14 * dir.Y + num15 * dir.Z;
				if (!(num16 <= 0.05) && !(num16 > reach) && !(num16 >= num + 0.6))
				{
					double num17 = eye.X + dir.X * num16;
					double num18 = eye.Y + dir.Y * num16;
					double num19 = eye.Z + dir.Z * num16;
					double num20 = Math.Clamp(num17, (float)val7.X + val8.X1, (float)val7.X + val8.X2);
					double num21 = Math.Clamp(num18, (float)val7.Y + val8.Y1, (float)val7.Y + val8.Y2);
					double num22 = Math.Clamp(num19, (float)val7.Z + val8.Z1, (float)val7.Z + val8.Z2);
					double num23 = Math.Sqrt((num17 - num20) * (num17 - num20) + (num18 - num21) * (num18 - num21) + (num19 - num22) * (num19 - num22));
					double num24 = Math.Min(0.45, Math.Max(0.08, num16 * Math.Tan(maxAngleRad)));
					double num25 = num23 / num24;
					if (!(num25 >= num2))
					{
						num2 = num25;
						result = new Hit
						{
							Pos = val7.Copy(),
							Block = block3,
							Index = m,
							Axis = 1,
							Sign = 1,
							X = num20,
							Y = num21,
							Z = num22
						};
					}
				}
			}
		}
		return result;
	}

	private static Hit Scan(IBlockAccessor acc, Vec3d eye, Vec3d dir, double reach, float pad)
	{
		//IL_0007: Unknown result type (might be due to invalid IL or missing references)
		//IL_000d: Expected Obj, but got Unknown
		//IL_011e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0124: Invalid comparison between Unknown and I4
		//IL_012b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0132: Invalid comparison between Unknown and I4
		HashSet<long> hashSet = new HashSet<long>();
		BlockPos val = new BlockPos(0);
		double num = double.MaxValue;
		Hit result = null;
		double num2 = double.MaxValue;
		for (double num3 = 0.05; num3 <= reach + 0.5; num3 += 0.125)
		{
			int num4 = (int)Math.Floor(eye.X + dir.X * num3);
			int num5 = (int)Math.Floor(eye.Y + dir.Y * num3);
			int num6 = (int)Math.Floor(eye.Z + dir.Z * num3);
			long item = ((long)(num4 & 0x1FFFFF) << 44) | ((long)(num5 & 0x1FFFFF) << 22) | (num6 & 0x1FFFFF);
			if (!hashSet.Add(item))
			{
				continue;
			}
			val.Set(num4, num5, num6);
			Block block = acc.GetBlock(val);
			if (block == null || ((CollectibleObject)block).Id == 0)
			{
				continue;
			}
			BlockEntity blockEntity = acc.GetBlockEntity(val);
			BlockEntityAnvil val2 = (BlockEntityAnvil)(object)((blockEntity is BlockEntityAnvil) ? blockEntity : null);
			if (val2 == null || !AnvilFreeforge.IsWeaponAnvil(val2) || !AnvilLong.IsLong(val2.Voxels))
			{
				if (block.CollisionBoxes != null && block.CollisionBoxes.Length != 0 && (int)block.BlockMaterial != 8 && (int)block.BlockMaterial != 17 && RayCuboid(eye, dir, val, UnitCube, 0f, out var tHit, out var _, out var _, out var _, out var _, out var _) && tHit > 0.01 && tHit < num)
				{
					num = tHit;
				}
				continue;
			}
			Cuboidf[] boxes = AnvilLong.GetBoxes(val2);
			if (boxes == null)
			{
				continue;
			}
			for (int i = 1; i < boxes.Length; i++)
			{
				Cuboidf val3 = boxes[i];
				if (val3 != null && RayCuboid(eye, dir, val, val3, pad, out var tHit2, out var axis2, out var sign2, out var hx2, out var hy2, out var hz2) && !(tHit2 <= 0.01) && !(tHit2 > reach) && !(tHit2 >= num) && !(tHit2 >= num2))
				{
					num2 = tHit2;
					result = new Hit
					{
						Pos = val.Copy(),
						Block = block,
						Index = i,
						Axis = axis2,
						Sign = sign2,
						X = hx2,
						Y = hy2,
						Z = hz2
					};
				}
			}
		}
		return result;
	}

	public static void EnsureSelectionForStrike(EntityPlayer ent)
	{
		//IL_013c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0143: Expected Obj, but got Unknown
		//IL_016c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0171: Unknown result type (might be due to invalid IL or missing references)
		//IL_017e: Unknown result type (might be due to invalid IL or missing references)
		//IL_018b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0196: Unknown result type (might be due to invalid IL or missing references)
		//IL_01d6: Unknown result type (might be due to invalid IL or missing references)
		//IL_01e0: Expected Obj, but got Unknown
		//IL_01e0: Unknown result type (might be due to invalid IL or missing references)
		//IL_01ed: Unknown result type (might be due to invalid IL or missing references)
		//IL_01f9: Expected Obj, but got Unknown
		try
		{
			ICoreClientAPI api = Api;
			if (api == null || ent == null)
			{
				return;
			}
			BlockSelection blockSelection = ent.BlockSelection;
			if (blockSelection != null)
			{
				Block block = blockSelection.Block;
				bool? flag;
				if (block == null)
				{
					flag = null;
				}
				else
				{
					AssetLocation code = ((RegistryObject)block).Code;
					flag = ((code == null) ? ((bool?)null) : code.Path?.StartsWith("anvilpart", StringComparison.Ordinal));
				}
				bool? flag2 = flag;
				if (flag2 == true)
				{
					return;
				}
			}
			if (blockSelection?.Block is BlockAnvil && blockSelection.SelectionBoxIndex > 0)
			{
				return;
			}
			double num = (double)((IPlayer)api.World.Player).WorldData.PickingRange + 0.6;
			Vec3d val = ((Entity)ent).Pos.XYZ.AddCopy(((Entity)ent).LocalEyePos);
			Ray val2 = Ray.FromAngles(val, ((Entity)ent).Pos.Pitch, ((Entity)ent).Pos.Yaw, (float)num);
			double length = val2.Length;
			if (!(length < 1E-06))
			{
				Vec3d dir = new Vec3d(val2.dir.X / length, val2.dir.Y / length, val2.dir.Z / length);
				Hit hit = ScanNearest(((IWorldAccessor)api.World).BlockAccessor, val, dir, num, 0.3);
				if (hit != null)
				{
					ent.BlockSelection = new BlockSelection
					{
						Position = hit.Pos,
						Block = hit.Block,
						Face = BlockFacing.UP,
						HitPosition = new Vec3d(hit.X - (double)hit.Pos.X, hit.Y - (double)hit.Pos.Y, hit.Z - (double)hit.Pos.Z),
						SelectionBoxIndex = hit.Index,
						DidOffset = false
					};
				}
			}
		}
		catch (Exception ex)
		{
			long tickCount = Environment.TickCount64;
			if (tickCount - lastErrorLogMs <= 5000)
			{
				return;
			}
			lastErrorLogMs = tickCount;
			try
			{
				ICoreClientAPI api2 = Api;
				if (api2 != null)
				{
					ILogger logger = ((ICoreAPI)api2).Logger;
					if (logger != null)
					{
						logger.Warning("[freeforge] 击打补正出错: " + ex);
					}
				}
			}
			catch
			{
			}
		}
	}

	private static Vec3d RotateY(Vec3d p, double cx, double cz, float ca, float sa)
	{
		//IL_0030: Unknown result type (might be due to invalid IL or missing references)
		//IL_0036: Expected Obj, but got Unknown
		double num = p.X - cx;
		double num2 = p.Z - cz;
		return new Vec3d(cx + num * (double)ca - num2 * (double)sa, p.Y, cz + num * (double)sa + num2 * (double)ca);
	}

	/// <summary>
	/// 射线与"方块内某个轴对齐长方体"求交（世界坐标）。返回最近的那个入射面，
	/// 顺带给出命中点和是从哪个面进来的（用来填 BlockSelection.Face）。
	/// </summary>
	private static bool RayCuboid(Vec3d o, Vec3d d, BlockPos bpos, Cuboidf c, float pad, out double tHit, out int axis, out int sign, out double hx, out double hy, out double hz)
	{
		tHit = 0.0;
		axis = 1;
		sign = 1;
		hx = (hy = (hz = 0.0));
		double[] array = new double[3]
		{
			(float)bpos.X + c.X1 - pad,
			(float)bpos.Y + c.Y1 - pad,
			(float)bpos.Z + c.Z1 - pad
		};
		double[] array2 = new double[3]
		{
			(float)bpos.X + c.X2 + pad,
			(float)bpos.Y + c.Y2 + pad,
			(float)bpos.Z + c.Z2 + pad
		};
		double[] array3 = new double[3] { o.X, o.Y, o.Z };
		double[] array4 = new double[3] { d.X, d.Y, d.Z };
		double num = 0.0;
		double num2 = double.MaxValue;
		int num3 = -1;
		int num4 = 1;
		for (int i = 0; i < 3; i++)
		{
			if (Math.Abs(array4[i]) < 1E-09)
			{
				if (array3[i] < array[i] || array3[i] > array2[i])
				{
					return false;
				}
				continue;
			}
			double num5 = 1.0 / array4[i];
			double num6 = (array[i] - array3[i]) * num5;
			double num7 = (array2[i] - array3[i]) * num5;
			int num8 = -1;
			if (num6 > num7)
			{
				double num9 = num6;
				num6 = num7;
				num7 = num9;
				num8 = 1;
			}
			if (num6 > num)
			{
				num = num6;
				num3 = i;
				num4 = num8;
			}
			if (num7 < num2)
			{
				num2 = num7;
			}
			if (num > num2)
			{
				return false;
			}
		}
		tHit = num;
		axis = ((num3 < 0) ? 1 : num3);
		sign = num4;
		hx = array3[0] + array4[0] * num;
		hy = array3[1] + array4[1] * num;
		hz = array3[2] + array4[2] * num;
		return true;
	}

	/// <summary>
	/// 为什么伸出去那半截点不中（根因）：
	/// 原版的拾取是"按方块格子走"的：它先沿射线在方块网格里走格子，走进某个方块后，
	/// 才拿这个方块的选择框去和射线求交。工件长到铁砧那一格以外时，体素框其实落在
	/// 相邻方块（多数是旁边的土块/石头）的格子里，射线先命中的是邻块，铁砧这个方块根本
	/// 没机会被测试，于是怎么点都点不到。
	///
	/// 所以这里不再去放大小体素框（那只是把框撑大，治标不治本），而是在客户端每帧
	/// 算完原版选中之后补一次自己的射线拾取：射线上只要穿过"长在铁砧一格以外"的体素，
	/// 就把选中直接改成那个体素。框保持原尺寸，看得见什么样就点什么样。
	/// </summary>
	static AnvilFarPick()
	{
		//IL_001e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0028: Expected Obj, but got Unknown
	}
}
