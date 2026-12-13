using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Text;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.Client.NoObf;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

[assembly: CompilationRelaxations(8)]
[assembly: RuntimeCompatibility(WrapNonExceptionThrows = true)]
[assembly: Debuggable(DebuggableAttribute.DebuggingModes.IgnoreSymbolStoreSequencePoints)]
[assembly: TargetFramework(".NETCoreApp,Version=v10.0", FrameworkDisplayName = ".NET 10.0")]
[assembly: AssemblyCompany("Freeforge")]
[assembly: AssemblyConfiguration("Release")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: AssemblyInformationalVersion("1.0.0")]
[assembly: AssemblyProduct("Freeforge")]
[assembly: AssemblyTitle("Freeforge")]
[assembly: AssemblyVersion("1.0.0.0")]
[module: RefSafetyRules(11)]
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

	static AnvilFarPick()
	{
		//IL_001e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0028: Expected Obj, but got Unknown
	}
}
[HarmonyPatch(typeof(SystemMouseInWorldInteractions), "UpdateCurrentSelection")]
public class PatchAnvilFarPick
{
	private static void Postfix()
	{
		AnvilFarPick.Refine();
	}
}
[HarmonyPatch(typeof(ItemHammer), "strikeAnvil")]
public class PatchAnvilStrikePick
{
	private static void Prefix(EntityAgent byEntity)
	{
		AnvilFarPick.EnsureSelectionForStrike((EntityPlayer)(object)((byEntity is EntityPlayer) ? byEntity : null));
	}
}
public static class AnvilFreeforge
{
	public const string RawWeaponPrefix = "rawweapon-";

	public const string BilletPrefix = "workitem-billet-";

	public static ItemStack LastCreated;

	private static readonly ConditionalWeakTable<BlockEntityAnvil, object> WorkedAnvils = new ConditionalWeakTable<BlockEntityAnvil, object>();

	public static bool SuppressOutline;

	private static readonly MethodInfo ClearWorkSpaceMethod = AccessTools.Method(typeof(BlockEntityAnvil), "clearWorkSpace", (Type[])null, (Type[])null);

	public static void MarkWorked(BlockEntityAnvil be)
	{
		WorkedAnvils.AddOrUpdate(be, true);
	}

	public static void ResetWorked(BlockEntityAnvil be)
	{
		WorkedAnvils.Remove(be);
	}

	public static bool WasWorked(BlockEntityAnvil be)
	{
		object value;
		return WorkedAnvils.TryGetValue(be, out value);
	}

	public static bool IsWeaponAnvil(BlockEntityAnvil be)
	{
		object obj;
		if (be == null)
		{
			obj = null;
		}
		else
		{
			Block block = ((BlockEntity)be).Block;
			if (block == null)
			{
				obj = null;
			}
			else
			{
				AssetLocation code = ((RegistryObject)block).Code;
				obj = ((code != null) ? code.Path : null);
			}
		}
		return ((string)obj)?.StartsWith("anvil-beakhorn") ?? false;
	}

	public static bool IsFreeRecipe(BlockEntityAnvil be)
	{
		if (be == null)
		{
			return false;
		}
		try
		{
			AssetLocation val = ((LayeredVoxelRecipe)(be.SelectedRecipe?)).Output?.Code;
			return val != (AssetLocation)null && val.Domain == "freeforge" && val.Path.StartsWith("workitem-billet-");
		}
		catch
		{
			return false;
		}
	}

	public static void Init(ICoreAPI api)
	{
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		//IL_000a: Unknown result type (might be due to invalid IL or missing references)
		Harmony val = new Harmony("freeforge.anvil-freeforge");
		val.PatchAll(typeof(AnvilFreeforge).Assembly);
		foreach (MethodBase patchedMethod in val.GetPatchedMethods())
		{
			api.Logger.Notification("[freeforge] 已挂钩 {0}.{1}", new object[2]
			{
				patchedMethod.DeclaringType?.Name,
				patchedMethod.Name
			});
		}
		api.Logger.Notification("[freeforge] 自由锻造补丁已加载");
	}

	public static string GetMetal(ItemStack stack)
	{
		string text = null;
		RelaxedReadOnlyDictionary<string, string> val = ((stack == null) ? null : ((RegistryObject)(stack.Collectible?)).Variant);
		if (val != null)
		{
			try
			{
				val.TryGetValue("metal", ref text);
			}
			catch
			{
			}
		}
		if (string.IsNullOrEmpty(text) && ((stack == null) ? null : ((RegistryObject)(stack.Collectible?)).Code) != (AssetLocation)null)
		{
			string path = ((RegistryObject)stack.Collectible).Code.Path;
			int num = path.LastIndexOf('-');
			if (num >= 0 && num < path.Length - 1)
			{
				text = path.Substring(num + 1);
			}
		}
		return text;
	}

	public static ItemStack CreateRawWeapon(IWorldAccessor world, ItemStack src, byte[,,] voxels)
	{
		//IL_001d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0027: Expected Obj, but got Unknown
		//IL_0037: Unknown result type (might be due to invalid IL or missing references)
		//IL_0041: Expected Obj, but got Unknown
		//IL_006b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0071: Expected Obj, but got Unknown
		string metal = GetMetal(src);
		if (string.IsNullOrEmpty(metal))
		{
			return null;
		}
		Item item = world.GetItem(new AssetLocation("freeforge:workitem-billet-" + metal));
		if (item == null)
		{
			item = world.GetItem(new AssetLocation("freeforge:rawweapon-" + metal));
		}
		if (item == null)
		{
			world.Logger.Warning("[freeforge] 找不到物品 freeforge:{0}{1}", new object[2] { "workitem-billet-", metal });
			return null;
		}
		ItemStack val = new ItemStack(item, 1);
		val.Attributes.SetBytes("voxels", BlockEntityAnvil.serializeVoxels(voxels));
		val.Attributes.SetString("ffRenderMode", "smooth");
		float temperature = src.Collectible.GetTemperature(world, src);
		((CollectibleObject)item).SetTemperature(world, val, temperature, true);
		LastCreated = val;
		return val;
	}

	public static bool GiveToPlayer(IWorldAccessor world, IPlayer byPlayer, BlockPos pos, ItemStack stack)
	{
		//IL_0020: Unknown result type (might be due to invalid IL or missing references)
		//IL_0036: Expected Obj, but got Unknown
		if (byPlayer != null && byPlayer.InventoryManager != null && byPlayer.InventoryManager.TryGiveItemstack(stack, false))
		{
			world.PlaySoundFor(new AssetLocation("sounds/player/collect"), byPlayer, false, 24f, 1f);
			return true;
		}
		world.SpawnItemEntity(stack, pos.ToVec3d().Add(0.5, 0.626, 0.5), (Vec3d)null);
		return true;
	}

	public static void ClearAnvil(BlockEntityAnvil be)
	{
		try
		{
			ClearWorkSpaceMethod?.Invoke(be, null);
		}
		catch
		{
		}
		((BlockEntity)be).MarkDirty(false, (IPlayer)null);
		ICoreAPI api = ((BlockEntity)be).Api;
		if (api == null)
		{
			return;
		}
		IWorldAccessor world = api.World;
		if (world != null)
		{
			IBlockAccessor blockAccessor = world.BlockAccessor;
			if (blockAccessor != null)
			{
				blockAccessor.MarkBlockDirty(((BlockEntity)be).Pos, (IPlayer)null);
			}
		}
	}
}
[HarmonyPatch(typeof(BlockEntityAnvil), "OnHit")]
public class PatchAnvilOnHit
{
	private static void Postfix(BlockEntityAnvil __instance)
	{
		if (AnvilFreeforge.IsWeaponAnvil(__instance))
		{
			AnvilFreeforge.MarkWorked(__instance);
		}
	}
}
[HarmonyPatch(typeof(BlockEntityAnvil), "OnSplit")]
public class PatchAnvilOnSplit
{
	private static void Postfix(BlockEntityAnvil __instance)
	{
		if (AnvilFreeforge.IsWeaponAnvil(__instance))
		{
			AnvilFreeforge.MarkWorked(__instance);
		}
	}
}
[HarmonyPatch(typeof(BlockEntityAnvil), "OnUpset")]
public class PatchAnvilOnUpset
{
	private static void Postfix(BlockEntityAnvil __instance)
	{
		if (AnvilFreeforge.IsWeaponAnvil(__instance))
		{
			AnvilFreeforge.MarkWorked(__instance);
		}
	}
}
[HarmonyPatch(typeof(BlockEntityAnvil), "TryPut")]
public class PatchAnvilTryPut
{
	private static void Postfix(BlockEntityAnvil __instance)
	{
		AnvilFreeforge.ResetWorked(__instance);
	}
}
[HarmonyPatch(typeof(BlockEntityAnvil), "CheckIfFinished")]
public class PatchAnvilCheckIfFinished
{
	private static bool Prefix(BlockEntityAnvil __instance)
	{
		if (!AnvilFreeforge.IsWeaponAnvil(__instance))
		{
			return true;
		}
		return !AnvilFreeforge.IsFreeRecipe(__instance);
	}
}
[HarmonyPatch(typeof(BlockEntityAnvil), "RegenMeshAndSelectionBoxes")]
public class PatchAnvilOutlineSuppress
{
	private static void Prefix(BlockEntityAnvil __instance)
	{
		AnvilFreeforge.SuppressOutline = AnvilFreeforge.IsFreeRecipe(__instance);
	}

	private static void Postfix()
	{
		AnvilFreeforge.SuppressOutline = false;
	}
}
[HarmonyPatch(typeof(BlockEntityAnvil), "TryTake")]
public class PatchAnvilTryTake
{
	private static bool Prefix(BlockEntityAnvil __instance, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref bool __result)
	{
		__result = false;
		if (!AnvilFreeforge.IsWeaponAnvil(__instance))
		{
			return true;
		}
		if (!AnvilFreeforge.IsFreeRecipe(__instance))
		{
			return true;
		}
		if (!AnvilFreeforge.WasWorked(__instance))
		{
			return true;
		}
		ItemStack workItemStack = __instance.WorkItemStack;
		if (workItemStack == null)
		{
			return true;
		}
		byte[,,] voxels = __instance.Voxels;
		if (voxels == null)
		{
			return true;
		}
		ItemStack val = AnvilFreeforge.CreateRawWeapon(world, workItemStack, voxels);
		if (val == null)
		{
			return true;
		}
		__result = AnvilFreeforge.GiveToPlayer(world, byPlayer, ((BlockEntity)__instance).Pos, val);
		AnvilFreeforge.ClearAnvil(__instance);
		AnvilFreeforge.ResetWorked(__instance);
		return false;
	}
}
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
[HarmonyPatch(typeof(BlockEntityAnvil), "TryPut")]
public class PatchAnvilTryPutWiden
{
	private static void Postfix(BlockEntityAnvil __instance)
	{
		if (!AnvilFreeforge.IsWeaponAnvil(__instance))
		{
			return;
		}
		byte[,,] voxels = __instance.Voxels;
		if (voxels == null || voxels.GetLength(0) != 16 || voxels.GetLength(2) != 16)
		{
			return;
		}
		__instance.Voxels = AnvilLong.Widen(voxels);
		AnvilLong.RegenBoxes(__instance);
		((BlockEntity)__instance).MarkDirty(false, (IPlayer)null);
		ICoreAPI api = ((BlockEntity)__instance).Api;
		if (api != null)
		{
			ILogger logger = api.Logger;
			if (logger != null)
			{
				logger.Notification("[freeforge] 武器砧工作台已加长到 {0}×6×16", new object[1] { 32 });
			}
		}
	}
}
[HarmonyPatch(typeof(BlockEntityAnvil), "serializeVoxels")]
public class PatchAnvilSerializeVoxels
{
	private static bool Prefix(byte[,,] voxels, ref byte[] __result)
	{
		if (voxels == null)
		{
			return true;
		}
		if (voxels.GetLength(0) == 16 && voxels.GetLength(1) == 6 && voxels.GetLength(2) == 16)
		{
			return true;
		}
		__result = AnvilLong.SerializeLong(voxels);
		return false;
	}
}
[HarmonyPatch(typeof(BlockEntityAnvil), "deserializeVoxels")]
public class PatchAnvilDeserializeVoxels
{
	private static bool Prefix(byte[] data, ref byte[,,] __result)
	{
		if (data == null || data.Length < 6)
		{
			return true;
		}
		if (data[0] != 70 || data[1] != 70 || data[2] != 88)
		{
			return true;
		}
		byte[,,] array = AnvilLong.DeserializeLong(data);
		__result = array ?? new byte[16, 6, 16];
		return false;
	}
}
[HarmonyPatch(typeof(ItemWorkItem), "GenMesh")]
public class PatchWorkItemGenMeshLong
{
	private static bool Prefix(ICoreClientAPI capi, ItemStack workitemStack, byte[,,] voxels, ref MeshData __result)
	{
		if (voxels == null || workitemStack == null)
		{
			return true;
		}
		if (voxels.GetLength(0) <= 16 && voxels.GetLength(2) <= 16)
		{
			return true;
		}
		__result = AnvilLong.GenLongMesh(capi, workitemStack, voxels);
		return false;
	}
}
[HarmonyPatch(typeof(BlockEntityAnvil), "RegenMeshAndSelectionBoxes")]
public class PatchAnvilRegenBoxes
{
	private static void Postfix(BlockEntityAnvil __instance)
	{
		if (AnvilFreeforge.IsWeaponAnvil(__instance) && AnvilLong.IsLong(__instance.Voxels))
		{
			AnvilLong.RebuildSelectionBoxes(__instance);
		}
	}
}
[HarmonyPatch(typeof(AnvilWorkItemRenderer), "RegenOutlineMesh")]
public class PatchAnvilLongOutline
{
	private static readonly FieldInfo ApiField = AccessTools.Field(typeof(AnvilWorkItemRenderer), "api");

	private static readonly FieldInfo OutlineField = AccessTools.Field(typeof(AnvilWorkItemRenderer), "recipeOutlineMeshRef");

	private static bool Prefix(AnvilWorkItemRenderer __instance, bool[,,] recipeToOutlineVoxels, byte[,,] voxels)
	{
		//IL_00c8: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cf: Expected Obj, but got Unknown
		if (AnvilFreeforge.SuppressOutline)
		{
			if (OutlineField == null)
			{
				return true;
			}
			object? value = OutlineField.GetValue(__instance);
			object? obj = ((value is MeshRef) ? value : null);
			if (obj != null)
			{
				((MeshRef)obj).Dispose();
			}
			OutlineField.SetValue(__instance, null);
			return false;
		}
		if (!AnvilLong.IsLong(voxels))
		{
			return true;
		}
		if (ApiField == null || OutlineField == null)
		{
			return true;
		}
		object? value2 = ApiField.GetValue(__instance);
		ICoreClientAPI val = (ICoreClientAPI)((value2 is ICoreClientAPI) ? value2 : null);
		if (val == null)
		{
			return true;
		}
		int length = voxels.GetLength(0);
		int length2 = voxels.GetLength(1);
		int length3 = voxels.GetLength(2);
		int num = recipeToOutlineVoxels?.GetLength(0) ?? 0;
		int num2 = recipeToOutlineVoxels?.GetLength(1) ?? 0;
		int num3 = recipeToOutlineVoxels?.GetLength(2) ?? 0;
		MeshData val2 = new MeshData(24, 36, false, false, true, false);
		val2.SetMode((EnumDrawMode)1);
		int color = val.ColorPreset.GetColor("anvilColorGreen");
		int color2 = val.ColorPreset.GetColor("anvilColorRed");
		int num4 = ColorUtil.ToRgba(150, 215, 215, 215);
		MeshData cube = LineMeshUtil.GetCube(color);
		MeshData cube2 = LineMeshUtil.GetCube(color2);
		MeshData cube3 = LineMeshUtil.GetCube(num4);
		for (int i = 0; i < cube.xyz.Length; i++)
		{
			cube.xyz[i] = cube.xyz[i] / 32f + 1f / 32f;
			cube2.xyz[i] = cube2.xyz[i] / 32f + 1f / 32f;
			cube3.xyz[i] = cube3.xyz[i] / 32f + 1f / 32f;
		}
		MeshData val3 = cube.Clone();
		for (int j = 0; j < length; j++)
		{
			for (int k = 0; k < length2; k++)
			{
				for (int l = 0; l < length3; l++)
				{
					bool flag = j < num && k < num2 && l < num3;
					bool flag2 = flag && recipeToOutlineVoxels[j, k, l];
					bool flag3 = voxels[j, k, l] != 0;
					if ((flag2 || flag3) && !(flag2 & flag3))
					{
						MeshData val4;
						if (flag)
						{
							val4 = (flag2 ? cube : cube2);
						}
						else
						{
							val4 = cube3;
						}
						float num5 = (float)j / 16f;
						float num6 = 0.625f + (float)k / 16f;
						float num7 = (float)l / 16f;
						for (int m = 0; m < val4.xyz.Length; m += 3)
						{
							val3.xyz[m] = num5 + val4.xyz[m];
							val3.xyz[m + 1] = num6 + val4.xyz[m + 1];
							val3.xyz[m + 2] = num7 + val4.xyz[m + 2];
						}
						val3.Rgba = val4.Rgba;
						val2.AddMeshData(val3);
					}
				}
			}
		}
		object? value3 = OutlineField.GetValue(__instance);
		object? obj2 = ((value3 is MeshRef) ? value3 : null);
		if (obj2 != null)
		{
			((MeshRef)obj2).Dispose();
		}
		OutlineField.SetValue(__instance, (val2.VerticesCount > 0) ? val.Render.UploadMesh(val2) : null);
		return false;
	}
}
[HarmonyPatch(typeof(BlockEntityAnvil), "OnHit")]
public class PatchAnvilLongHit
{
	private static bool Prefix(BlockEntityAnvil __instance, Vec3i voxelPos)
	{
		if (!AnvilFreeforge.IsWeaponAnvil(__instance))
		{
			return true;
		}
		if (!AnvilLong.IsLong(__instance.Voxels))
		{
			return true;
		}
		AnvilLong.Hit(__instance, voxelPos);
		AnvilFreeforge.MarkWorked(__instance);
		return false;
	}
}
[HarmonyPatch(typeof(BlockEntityAnvil), "OnSplit")]
public class PatchAnvilLongSplit
{
	private static bool Prefix(BlockEntityAnvil __instance, Vec3i voxelPos)
	{
		if (!AnvilFreeforge.IsWeaponAnvil(__instance))
		{
			return true;
		}
		if (!AnvilLong.IsLong(__instance.Voxels))
		{
			return true;
		}
		AnvilLong.Split(__instance, voxelPos);
		AnvilFreeforge.MarkWorked(__instance);
		return false;
	}
}
[HarmonyPatch(typeof(BlockEntityAnvil), "OnUpset")]
public class PatchAnvilLongUpset
{
	private static bool Prefix(BlockEntityAnvil __instance, Vec3i voxelPos, BlockFacing towardsFace)
	{
		if (!AnvilFreeforge.IsWeaponAnvil(__instance))
		{
			return true;
		}
		if (!AnvilLong.IsLong(__instance.Voxels))
		{
			return true;
		}
		AnvilLong.Upset(__instance, voxelPos, towardsFace);
		AnvilFreeforge.MarkWorked(__instance);
		return false;
	}
}
[HarmonyPatch(typeof(BlockEntityAnvil), "HasAnyMetalVoxel")]
public class PatchAnvilLongHasMetal
{
	private static bool Prefix(BlockEntityAnvil __instance, ref bool __result)
	{
		if (!AnvilFreeforge.IsWeaponAnvil(__instance))
		{
			return true;
		}
		if (!AnvilLong.IsLong(__instance.Voxels))
		{
			return true;
		}
		__result = AnvilLong.HasMetal(__instance);
		return false;
	}
}
[HarmonyPatch(typeof(BlockEntityAnvil), "RotateWorkItem")]
public class PatchAnvilLongRotate
{
	private static bool Prefix(BlockEntityAnvil __instance, bool ccw, ref bool __result)
	{
		if (!AnvilFreeforge.IsWeaponAnvil(__instance))
		{
			return true;
		}
		if (!AnvilLong.IsLong(__instance.Voxels))
		{
			return true;
		}
		__result = AnvilLong.Rotate(__instance, ccw);
		return false;
	}
}
[HarmonyPatch(typeof(ItemWorkItem), "OnBeforeRender")]
public class PatchBilletRender
{
	private static bool Prefix(ICoreClientAPI capi, ItemStack itemstack, EnumItemRenderTarget target, ref ItemRenderInfo renderinfo)
	{
		//IL_0053: Unknown result type (might be due to invalid IL or missing references)
		//IL_0185: Unknown result type (might be due to invalid IL or missing references)
		//IL_0187: Invalid comparison between Unknown and I4
		try
		{
			if (WeaponMeshBuilder.IsBillet(itemstack))
			{
				byte[,,] array = WeaponMeshBuilder.VoxelsOf(itemstack);
				string key = "billet-seen-" + ((object)target/*cast due to constrained. prefix*/).ToString();
				InlineArray6<object> buffer = default;
				buffer[0] = ((RegistryObject)itemstack.Collectible).Code;
				buffer[1] = target;
				buffer[2] = ForgeDemo.GetStage(itemstack);
				buffer[3] = WeaponMeshBuilder.ModeOf(itemstack);
				buffer[4] = WeaponGeometry.SizeOf(itemstack);
				buffer[5] = ((array == null) ? "null" : (array.GetLength(0) + "x" + array.GetLength(1) + "x" + array.GetLength(2)));
				Diag.Log(capi, key, string.Format("{0} target={1} stage={2} mode={3} size={4} voxels={5}", (ReadOnlySpan<object?>)buffer));
			}
			if (!WeaponMeshBuilder.IsBillet(itemstack))
			{
				return true;
			}
			if (!itemstack.Attributes.HasAttribute("voxels"))
			{
				Diag.Log(capi, "billet-skip-novoxels", "属性里没有 voxels，交给原版");
				return true;
			}
			if (WeaponMeshBuilder.ModeOf(itemstack) != "smooth")
			{
				Diag.Log(capi, "billet-skip-mode", "渲染模式是 " + WeaponMeshBuilder.ModeOf(itemstack) + "，交给原版");
				return true;
			}
			float size = WeaponGeometry.SizeOf(itemstack);
			if ((int)target == 2)
			{
				if (WeaponPose.Cfg.TongPose && WeaponMeshBuilder.IsTonged(capi, itemstack))
				{
					Diag.Log(capi, "billet-tong", "胚料走钳口分支");
					MultiTextureMeshRef renderRef = WeaponMeshBuilder.GetRenderRef(capi, itemstack, WeaponMeshBuilder.VoxelsOf(itemstack), size, anchorToHand: false);
					if (renderRef == null)
					{
						return true;
					}
					renderinfo.ModelRef = renderRef;
					return false;
				}
				Diag.Log(capi, "billet-hand", "胚料走普通手持分支");
				MultiTextureMeshRef renderRef2 = WeaponMeshBuilder.GetRenderRef(capi, itemstack, WeaponMeshBuilder.VoxelsOf(itemstack), size, anchorToHand: true);
				if (renderRef2 == null)
				{
					return true;
				}
				renderinfo.ModelRef = renderRef2;
				renderinfo.Transform = ItemForgedWeapon.HandTransform(itemstack);
				return false;
			}
			MultiTextureMeshRef renderRef3 = WeaponMeshBuilder.GetRenderRef(capi, itemstack, WeaponMeshBuilder.VoxelsOf(itemstack), size, anchorToHand: false);
			if (renderRef3 == null)
			{
				Diag.Log(capi, "billet-null-" + ((object)target/*cast due to constrained. prefix*/).ToString(), "我们的网格没建出来，交给原版（会画成标准长方体）");
				return true;
			}
			Diag.Log(capi, "billet-ok-" + ((object)target/*cast due to constrained. prefix*/).ToString(), "用了我们的网格");
			renderinfo.ModelRef = renderRef3;
			return false;
		}
		catch (Exception ex)
		{
			((ICoreAPI)capi).Logger.Warning("[freeforge] 胚料网格生成失败，退回原版: " + ex.Message);
			return true;
		}
	}
}
public class CoreModSystem : ModSystem
{
	[Serializable]
	[CompilerGenerated]
	private sealed class <>c
	{
		public static readonly <>c <>9 = new <>c();

		public static OnCommandDelegate <>9__5_0;

		internal TextCommandResult <StartServerSide>b__5_0(TextCommandCallingArgs args)
		{
			IPlayer player = args.Caller.Player;
			IServerPlayer val = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
			if (val != null)
			{
				ForgeDemo.SendOpenRefineUi(val);
			}
			return TextCommandResult.Success("", (object)null);
		}
	}

	public static readonly List<string> LoadedFeatures = new List<string>();

	private static readonly string[] PoseAttrs = new string[17]
	{
		"handX", "handY", "handZ", "handRotX", "handRotY", "handRotZ", "rackX", "rackY", "rackZ", "rackScale",
		"shelfX", "shelfY", "shelfZ", "groundX", "groundY", "groundZ", "groundOx"
	};

	public override void Start(ICoreAPI api)
	{
		((ICoreAPICommon)api).RegisterItemClass("ItemForgedWeapon", typeof(ItemForgedWeapon));
		LocalizeModInfo(api);
		ICoreClientAPI val = (ICoreClientAPI)(object)((api is ICoreClientAPI) ? api : null);
		if (val != null)
		{
			AnvilFarPick.Api = val;
		}
	}

	public override void AssetsLoaded(ICoreAPI api)
	{
		WeaponBalance.Load(api);
	}

	private static void LocalizeModInfo(ICoreAPI api)
	{
		try
		{
			Mod mod = api.ModLoader.GetMod("freeforge");
			ModInfo val = ((mod != null) ? mod.Info : null);
			if (val != null)
			{
				bool flag = (Lang.CurrentLocale ?? "").StartsWith("zh", StringComparison.OrdinalIgnoreCase);
				val.Name = (flag ? "自由锻造" : "Free Forge");
				val.Description = (flag ? "在武器砧上自由锻打，胚料形状就是你敲出来的形状；打磨开刃、组装手柄、命名、淬火成刀。成品保留体素外形，可挂工具架、摆地面、上书架。" : "Free-form forging on the weapon anvil: the billet keeps the exact shape you hammered. Then sharpen, add a handle, name it and quench it into a weapon that stays voxel-shaped and can hang on a tool rack, lie on the ground or sit on a shelf.");
			}
		}
		catch (Exception ex)
		{
			api.Logger.Warning("[freeforge] 本地化 mod 名称失败: " + ex.Message);
		}
	}

	public override void StartClientSide(ICoreClientAPI api)
	{
		//IL_0048: Unknown result type (might be due to invalid IL or missing references)
		//IL_0052: Expected Obj, but got Unknown
		AnvilFarPick.Api = api;
		((ICoreAPI)api).ChatCommands.Create("freeforgeobj").WithDescription("把手上这件导出成 .obj").RequiresPrivilege(Privilege.chat)
			.HandleWith((OnCommandDelegate)((TextCommandCallingArgs a) =>
			{
				IClientPlayer player = api.World.Player;
				object obj;
				if (player == null)
				{
					obj = null;
				}
				else
				{
					IPlayerInventoryManager inventoryManager = ((IPlayer)player).InventoryManager;
					obj = ((inventoryManager != null) ? inventoryManager.ActiveHotbarSlot : null);
				}
				ItemSlot val = (ItemSlot)obj;
				string text;
				try
				{
					text = ObjExport.Export(api, (val != null) ? val.Itemstack : null);
				}
				catch (Exception ex)
				{
					text = "导出失败：" + ex.Message;
				}
				return TextCommandResult.Success(text, (object)null);
			}));
	}

	public override void StartServerSide(ICoreServerAPI api)
	{
		//IL_00e4: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ee: Expected Obj, but got Unknown
		//IL_015e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0168: Expected Obj, but got Unknown
		//IL_021c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0226: Expected Obj, but got Unknown
		//IL_02da: Unknown result type (might be due to invalid IL or missing references)
		//IL_02e4: Expected Obj, but got Unknown
		//IL_0327: Unknown result type (might be due to invalid IL or missing references)
		//IL_0331: Expected Obj, but got Unknown
		//IL_0374: Unknown result type (might be due to invalid IL or missing references)
		//IL_037e: Expected Obj, but got Unknown
		//IL_0454: Unknown result type (might be due to invalid IL or missing references)
		//IL_045e: Expected Obj, but got Unknown
		//IL_0534: Unknown result type (might be due to invalid IL or missing references)
		//IL_053e: Expected Obj, but got Unknown
		//IL_05f2: Unknown result type (might be due to invalid IL or missing references)
		//IL_05fc: Expected Obj, but got Unknown
		//IL_066c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0676: Expected Obj, but got Unknown
		//IL_06b9: Unknown result type (might be due to invalid IL or missing references)
		//IL_06c3: Expected Obj, but got Unknown
		//IL_07ad: Unknown result type (might be due to invalid IL or missing references)
		//IL_07b7: Expected Obj, but got Unknown
		//IL_07fa: Unknown result type (might be due to invalid IL or missing references)
		//IL_0804: Expected Obj, but got Unknown
		//IL_0847: Unknown result type (might be due to invalid IL or missing references)
		//IL_0851: Expected Obj, but got Unknown
		//IL_0894: Unknown result type (might be due to invalid IL or missing references)
		//IL_089e: Expected Obj, but got Unknown
		//IL_08c3: Unknown result type (might be due to invalid IL or missing references)
		//IL_08cd: Expected Obj, but got Unknown
		//IL_0933: Unknown result type (might be due to invalid IL or missing references)
		//IL_093d: Expected Obj, but got Unknown
		//IL_09a2: Unknown result type (might be due to invalid IL or missing references)
		//IL_09ac: Expected Obj, but got Unknown
		//IL_09ef: Unknown result type (might be due to invalid IL or missing references)
		//IL_09f9: Expected Obj, but got Unknown
		//IL_0a5f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0a69: Expected Obj, but got Unknown
		//IL_0ad9: Unknown result type (might be due to invalid IL or missing references)
		//IL_0ae3: Expected Obj, but got Unknown
		//IL_0aef: Unknown result type (might be due to invalid IL or missing references)
		//IL_0af9: Expected Obj, but got Unknown
		//IL_0067: Unknown result type (might be due to invalid IL or missing references)
		//IL_006c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0072: Expected Obj, but got Unknown
		AnvilFreeforge.Init((ICoreAPI)(object)api);
		LoadedFeatures.Add("feature-forging");
		ForgeDemo.InitServer(api);
		LoadedFeatures.Add("feature-demo");
		IChatCommand val = ((ICoreAPI)api).ChatCommands.Create("refineui").WithDescription("打开精修面板（手持胚料时）").RequiresPrivilege(Privilege.chat)
			.RequiresPlayer();
		OnCommandDelegate val2 = <>c.<>9__5_0;
		if (val2 == null)
		{
			OnCommandDelegate val3 = (TextCommandCallingArgs args) =>
			{
				IPlayer player = args.Caller.Player;
				IServerPlayer val4 = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
				if (val4 != null)
				{
					ForgeDemo.SendOpenRefineUi(val4);
				}
				return TextCommandResult.Success("", (object)null);
			};
			<>c.<>9__5_0 = val3;
			val2 = val3;
		}
		val.HandleWith(val2);
		((ICoreAPI)api).ChatCommands.Create("freeforge").WithDescription(Loc.L("cmd-desc")).WithAdditionalInformation(Loc.L("cmd-desc-info"))
			.RequiresPrivilege(Privilege.chat)
			.BeginSubCommand("flip")
			.WithDescription(Loc.L("cmd-flip-desc"))
			.RequiresPlayer()
			.HandleWith((OnCommandDelegate)OnFlip)
			.EndSubCommand()
			.BeginSubCommand("size")
			.WithDescription(Loc.L("cmd-size-desc"))
			.WithAdditionalInformation(Loc.L("cmd-size-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[1] { (ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-factor")) })
			.HandleWith((OnCommandDelegate)OnSize)
			.EndSubCommand()
			.BeginSubCommand("hand")
			.WithDescription(Loc.L("cmd-hand-desc"))
			.WithAdditionalInformation(Loc.L("cmd-hand-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[3]
			{
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-x")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-y")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-z"))
			})
			.HandleWith((OnCommandDelegate)OnHand)
			.EndSubCommand()
			.BeginSubCommand("handrot")
			.WithDescription(Loc.L("cmd-handrot-desc"))
			.WithAdditionalInformation(Loc.L("cmd-handrot-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[3]
			{
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-x")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-y")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-z"))
			})
			.HandleWith((OnCommandDelegate)OnHandRot)
			.EndSubCommand()
			.BeginSubCommand("handflip")
			.WithDescription(Loc.L("cmd-handflip-desc"))
			.WithAdditionalInformation(Loc.L("cmd-handflip-info"))
			.RequiresPlayer()
			.HandleWith((OnCommandDelegate)OnHandFlip)
			.EndSubCommand()
			.BeginSubCommand("posedef")
			.WithDescription(Loc.L("cmd-posedef-desc"))
			.WithAdditionalInformation(Loc.L("cmd-posedef-info"))
			.RequiresPlayer()
			.HandleWith((OnCommandDelegate)OnPoseDef)
			.EndSubCommand()
			.BeginSubCommand("rack")
			.WithDescription(Loc.L("cmd-rack-desc"))
			.WithAdditionalInformation(Loc.L("cmd-rack-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[4]
			{
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-x")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-y")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-z")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-scale"))
			})
			.HandleWith((OnCommandDelegate)OnRack)
			.EndSubCommand()
			.BeginSubCommand("ground")
			.WithDescription(Loc.L("cmd-ground-desc"))
			.WithAdditionalInformation(Loc.L("cmd-ground-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[4]
			{
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-x")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-y")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-z")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-pivotx"))
			})
			.HandleWith((OnCommandDelegate)OnGround)
			.EndSubCommand()
			.BeginSubCommand("shelf")
			.WithDescription(Loc.L("cmd-shelf-desc"))
			.WithAdditionalInformation(Loc.L("cmd-shelf-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[3]
			{
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-x")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-y")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-z"))
			})
			.HandleWith((OnCommandDelegate)OnShelf)
			.EndSubCommand()
			.BeginSubCommand("debug")
			.WithDescription(Loc.L("cmd-debug-desc"))
			.WithAdditionalInformation(Loc.L("cmd-debug-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[1] { (ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalWord(Loc.L("arg-toggle")) })
			.HandleWith((OnCommandDelegate)OnDebug)
			.EndSubCommand()
			.BeginSubCommand("ui")
			.WithDescription(Loc.L("cmd-ui-desc"))
			.WithAdditionalInformation(Loc.L("cmd-ui-info"))
			.RequiresPlayer()
			.HandleWith((OnCommandDelegate)OnUi)
			.EndSubCommand()
			.BeginSubCommand("gui")
			.WithDescription(Loc.L("cmd-gui-desc"))
			.WithAdditionalInformation(Loc.L("cmd-gui-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[4]
			{
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalFloat(Loc.L("arg-x"), 0f),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalFloat(Loc.L("arg-y"), 0f),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalFloat(Loc.L("arg-z"), 0f),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalFloat(Loc.L("arg-scale"), 0f)
			})
			.HandleWith((OnCommandDelegate)OnGui)
			.EndSubCommand()
			.BeginSubCommand("reset")
			.WithDescription(Loc.L("cmd-reset-desc"))
			.WithAdditionalInformation(Loc.L("cmd-reset-info"))
			.RequiresPlayer()
			.HandleWith((OnCommandDelegate)OnReset)
			.EndSubCommand()
			.BeginSubCommand("stats")
			.WithDescription(Loc.L("cmd-stats-desc"))
			.WithAdditionalInformation(Loc.L("cmd-stats-info"))
			.RequiresPlayer()
			.HandleWith((OnCommandDelegate)OnStats)
			.EndSubCommand()
			.BeginSubCommand("recalc")
			.WithDescription(Loc.L("cmd-recalc-desc"))
			.WithAdditionalInformation(Loc.L("cmd-recalc-info"))
			.RequiresPlayer()
			.HandleWith((OnCommandDelegate)OnRecalc)
			.EndSubCommand()
			.BeginSubCommand("mask")
			.WithDescription("导出手上这件料的体素轮廓与精修掩码到文本，方便核对形状")
			.RequiresPlayer()
			.HandleWith((OnCommandDelegate)OnMask)
			.EndSubCommand()
			.BeginSubCommand("geom")
			.WithDescription(Loc.L("cmd-geom-desc"))
			.WithAdditionalInformation(Loc.L("cmd-geom-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[1] { (ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalWord("mode") })
			.HandleWith((OnCommandDelegate)OnGeom)
			.EndSubCommand()
			.BeginSubCommand("edge")
			.WithDescription("刃口参数：不带参数看全部，edge <键> <值> 就地调")
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[2]
			{
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalWord("key"),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalFloat("value", 0f)
			})
			.HandleWith((OnCommandDelegate)OnEdge)
			.EndSubCommand()
			.BeginSubCommand("pose")
			.WithDescription(Loc.L("cmd-pose-desc"))
			.WithAdditionalInformation(Loc.L("cmd-pose-info"))
			.RequiresPlayer()
			.HandleWith((OnCommandDelegate)OnPose)
			.EndSubCommand()
			.BeginSubCommand("refine")
			.WithDescription(Loc.L("cmd-refine-desc"))
			.WithAdditionalInformation(Loc.L("cmd-refine-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[1] { (ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalWord("points") })
			.HandleWith((OnCommandDelegate)OnRefine)
			.EndSubCommand()
			.BeginSubCommand("anim")
			.WithDescription(Loc.L("cmd-anim-desc"))
			.WithAdditionalInformation(Loc.L("cmd-anim-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[1] { (ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalWord(Loc.L("arg-animset")) })
			.HandleWith((OnCommandDelegate)OnAnim)
			.EndSubCommand()
			.HandleWith((OnCommandDelegate)OnStatus);
	}

	private static ItemSlot HeldWeapon(TextCommandCallingArgs args, out TextCommandResult error)
	{
		error = null;
		IPlayer player = args.Caller.Player;
		IPlayer obj = ((player is IServerPlayer) ? player : null);
		object obj2;
		if (obj == null)
		{
			obj2 = null;
		}
		else
		{
			IPlayerInventoryManager inventoryManager = obj.InventoryManager;
			obj2 = ((inventoryManager != null) ? inventoryManager.ActiveHotbarSlot : null);
		}
		ItemSlot val = (ItemSlot)obj2;
		object obj3;
		if (val == null)
		{
			obj3 = null;
		}
		else
		{
			ItemStack itemstack = val.Itemstack;
			obj3 = ((itemstack != null) ? itemstack.Collectible : null);
		}
		if (obj3 == null || !(val.Itemstack.Collectible is ItemForgedWeapon))
		{
			error = TextCommandResult.Error(Loc.L("err-hold-weapon"), "");
			return null;
		}
		return val;
	}

	private static ItemSlot HeldForgeItem(TextCommandCallingArgs args, out TextCommandResult error)
	{
		error = null;
		IPlayer player = args.Caller.Player;
		IPlayer obj = ((player is IServerPlayer) ? player : null);
		object obj2;
		if (obj == null)
		{
			obj2 = null;
		}
		else
		{
			IPlayerInventoryManager inventoryManager = obj.InventoryManager;
			obj2 = ((inventoryManager != null) ? inventoryManager.ActiveHotbarSlot : null);
		}
		ItemSlot val = (ItemSlot)obj2;
		object obj3;
		if (val == null)
		{
			obj3 = null;
		}
		else
		{
			ItemStack itemstack = val.Itemstack;
			obj3 = ((itemstack != null) ? itemstack.Collectible : null);
		}
		if (obj3 == null || !WeaponMeshBuilder.IsForgeItem(val.Itemstack))
		{
			error = TextCommandResult.Error(Loc.L("err-hold-geom"), "");
			return null;
		}
		return val;
	}

	private TextCommandResult SetHeldPose(TextCommandCallingArgs args, WeaponPoseKind kind)
	{
		ItemSlot val = HeldForgeItem(args, out var error);
		if (error != null)
		{
			return error;
		}
		WeaponPose.SetValue(val.Itemstack, kind, 0, (float)args[0]);
		WeaponPose.SetValue(val.Itemstack, kind, 1, (float)args[1]);
		WeaponPose.SetValue(val.Itemstack, kind, 2, (float)args[2]);
		val.MarkDirty();
		return TextCommandResult.Success(Loc.L("msg-pose-set", args[0], args[1], args[2]), (object)null);
	}

	private TextCommandResult OnHand(TextCommandCallingArgs args)
	{
		return SetHeldPose(args, WeaponPoseKind.Hand);
	}

	private TextCommandResult OnHandRot(TextCommandCallingArgs args)
	{
		ItemSlot val = HeldForgeItem(args, out var error);
		if (error != null)
		{
			return error;
		}
		WeaponPose.SetValue(val.Itemstack, WeaponPoseKind.Hand, 3, (float)args[0]);
		WeaponPose.SetValue(val.Itemstack, WeaponPoseKind.Hand, 4, (float)args[1]);
		WeaponPose.SetValue(val.Itemstack, WeaponPoseKind.Hand, 5, (float)args[2]);
		val.MarkDirty();
		return TextCommandResult.Success(Loc.L("msg-handrot-set", args[0], args[1], args[2]), (object)null);
	}

	private TextCommandResult OnPoseDef(TextCommandCallingArgs args)
	{
		HeldForgeItem(args, out var error);
		if (error != null)
		{
			return error;
		}
		IPlayer player = args.Caller.Player;
		IServerPlayer val = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
		if (val == null)
		{
			return TextCommandResult.Error(Loc.L("err-ingame-only"), "");
		}
		ForgeDemo.ServerApi.Network.GetChannel("freeforgeforge").SendPacket<WeaponPoseMessage>(new WeaponPoseMessage
		{
			Target = 10
		}, new IServerPlayer[1] { val });
		return TextCommandResult.Success("", (object)null);
	}

	private TextCommandResult OnHandFlip(TextCommandCallingArgs args)
	{
		ItemSlot val = HeldForgeItem(args, out var error);
		if (error != null)
		{
			return error;
		}
		int num = ((!WeaponGeometry.EffectiveMirror(val.Itemstack)) ? 1 : 0);
		val.Itemstack.Attributes.SetInt("ffMirrorZ", num);
		WeaponMeshBuilder.BumpGeometryRevision(val.Itemstack, val);
		val.MarkDirty();
		return TextCommandResult.Success(Loc.L("msg-handflip", num), (object)null);
	}

	private TextCommandResult OnShelf(TextCommandCallingArgs args)
	{
		return SetHeldPose(args, WeaponPoseKind.Shelf);
	}

	private TextCommandResult OnPose(TextCommandCallingArgs args)
	{
		IPlayer player = args.Caller.Player;
		IServerPlayer val = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
		if (val == null)
		{
			return TextCommandResult.Error(Loc.L("err-ingame-only"), "");
		}
		ForgeDemo.ServerApi.Network.GetChannel("freeforgeforge").SendPacket<WeaponPoseMessage>(new WeaponPoseMessage
		{
			Target = 3
		}, new IServerPlayer[1] { val });
		return TextCommandResult.Success("", (object)null);
	}

	private TextCommandResult OnUi(TextCommandCallingArgs args)
	{
		IPlayer player = args.Caller.Player;
		IServerPlayer val = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
		if (val == null)
		{
			return TextCommandResult.Error(Loc.L("err-ingame-only"), "");
		}
		ForgeDemo.ServerApi.Network.GetChannel("freeforgeforge").SendPacket<WeaponPoseMessage>(new WeaponPoseMessage
		{
			Target = 5
		}, new IServerPlayer[1] { val });
		return TextCommandResult.Success(Loc.L("msg-ui-opened"), (object)null);
	}

	private TextCommandResult OnGui(TextCommandCallingArgs args)
	{
		IPlayer player = args.Caller.Player;
		IServerPlayer val = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
		if (val == null)
		{
			return TextCommandResult.Error(Loc.L("err-ingame-only"), "");
		}
		object obj = args[0];
		object obj2 = args[1];
		object obj3 = args[2];
		object obj4 = args[3];
		if (obj == null)
		{
			ForgeDemo.ServerApi.Network.GetChannel("freeforgeforge").SendPacket<WeaponPoseMessage>(new WeaponPoseMessage
			{
				Target = 9
			}, new IServerPlayer[1] { val });
			return TextCommandResult.Success(Loc.L("msg-icon-printed"), (object)null);
		}
		ForgeDemo.ServerApi.Network.GetChannel("freeforgeforge").SendPacket<WeaponPoseMessage>(new WeaponPoseMessage
		{
			Target = 8,
			X = ((obj is float num) ? num : 0f),
			Y = ((obj2 is float num2) ? num2 : 0f),
			Z = ((obj3 is float num3) ? num3 : 0f),
			A = ((obj4 is float num4) ? num4 : 1f)
		}, new IServerPlayer[1] { val });
		return TextCommandResult.Success(Loc.L("msg-icon-updated"), (object)null);
	}

	private TextCommandResult OnReset(TextCommandCallingArgs args)
	{
		ItemSlot val = HeldForgeItem(args, out var error);
		if (error != null)
		{
			return error;
		}
		string[] poseAttrs = PoseAttrs;
		foreach (string text in poseAttrs)
		{
			val.Itemstack.Attributes.RemoveAttribute(text);
		}
		val.MarkDirty();
		return TextCommandResult.Success(Loc.L("msg-reset"), (object)null);
	}

	private TextCommandResult OnDebug(TextCommandCallingArgs args)
	{
		IPlayer player = args.Caller.Player;
		IServerPlayer val = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
		if (val == null)
		{
			return TextCommandResult.Error(Loc.L("err-ingame-only"), "");
		}
		float num;
		switch ((args[0] is string text) ? text.Trim().ToLowerInvariant() : "")
		{
		default:
			num = 0f;
			break;
		case "off":
		case "关":
		case "0":
			num = 2f;
			break;
		case "on":
		case "开":
		case "1":
			num = 1f;
			break;
		}
		float num2 = num;
		ForgeDemo.ServerApi.Network.GetChannel("freeforgeforge").SendPacket<WeaponPoseMessage>(new WeaponPoseMessage
		{
			Target = 7,
			X = num2
		}, new IServerPlayer[1] { val });
		string key;
		if (num2 == 1f)
		{
			key = "msg-debug-on";
		}
		else
		{
			key = ((num2 == 2f) ? "msg-debug-off" : "msg-debug-toggle");
		}
		return TextCommandResult.Success(Loc.L(key), (object)null);
	}

	private TextCommandResult OnRack(TextCommandCallingArgs args)
	{
		ItemSlot val = HeldWeapon(args, out var error);
		if (error != null)
		{
			return error;
		}
		WeaponPose.SetValue(val.Itemstack, WeaponPoseKind.Rack, 0, (float)args[0]);
		WeaponPose.SetValue(val.Itemstack, WeaponPoseKind.Rack, 1, (float)args[1]);
		WeaponPose.SetValue(val.Itemstack, WeaponPoseKind.Rack, 2, (float)args[2]);
		val.Itemstack.Attributes.SetFloat("rackScale", (float)args[3]);
		val.MarkDirty();
		return TextCommandResult.Success(Loc.L("msg-rack-set", args[0], args[1], args[2], args[3]), (object)null);
	}

	private TextCommandResult OnGround(TextCommandCallingArgs args)
	{
		ItemSlot val = HeldWeapon(args, out var error);
		if (error != null)
		{
			return error;
		}
		WeaponPose.SetValue(val.Itemstack, WeaponPoseKind.Ground, 0, (float)args[0]);
		WeaponPose.SetValue(val.Itemstack, WeaponPoseKind.Ground, 1, (float)args[1]);
		WeaponPose.SetValue(val.Itemstack, WeaponPoseKind.Ground, 2, (float)args[2]);
		val.Itemstack.Attributes.SetFloat("groundOx", (float)args[3]);
		val.MarkDirty();
		return TextCommandResult.Success(Loc.L("msg-ground-set", args[0], args[1], args[2], args[3]), (object)null);
	}

	private TextCommandResult OnSize(TextCommandCallingArgs args)
	{
		IPlayer player = args.Caller.Player;
		IPlayer obj = ((player is IServerPlayer) ? player : null);
		object obj2;
		if (obj == null)
		{
			obj2 = null;
		}
		else
		{
			IPlayerInventoryManager inventoryManager = obj.InventoryManager;
			obj2 = ((inventoryManager != null) ? inventoryManager.ActiveHotbarSlot : null);
		}
		ItemSlot val = (ItemSlot)obj2;
		object obj3;
		if (val == null)
		{
			obj3 = null;
		}
		else
		{
			ItemStack itemstack = val.Itemstack;
			obj3 = ((itemstack != null) ? itemstack.Collectible : null);
		}
		if (obj3 == null || !(val.Itemstack.Collectible is ItemForgedWeapon))
		{
			return TextCommandResult.Error(Loc.L("err-hold-weapon"), "");
		}
		float num = (float)args[0];
		if (num < 0.3f || num > 3f)
		{
			return TextCommandResult.Error(Loc.L("err-size-range"), "");
		}
		val.Itemstack.Attributes.SetFloat("forgeSize", num);
		val.MarkDirty();
		return TextCommandResult.Success(Loc.L("msg-size-set", num.ToString("0.###", CultureInfo.InvariantCulture)), (object)null);
	}

	private TextCommandResult OnFlip(TextCommandCallingArgs args)
	{
		IPlayer player = args.Caller.Player;
		IPlayer obj = ((player is IServerPlayer) ? player : null);
		object obj2;
		if (obj == null)
		{
			obj2 = null;
		}
		else
		{
			IPlayerInventoryManager inventoryManager = obj.InventoryManager;
			obj2 = ((inventoryManager != null) ? inventoryManager.ActiveHotbarSlot : null);
		}
		ItemSlot val = (ItemSlot)obj2;
		object obj3;
		if (val == null)
		{
			obj3 = null;
		}
		else
		{
			ItemStack itemstack = val.Itemstack;
			obj3 = ((itemstack != null) ? itemstack.Collectible : null);
		}
		if (obj3 == null || !(val.Itemstack.Collectible is ItemForgedWeapon))
		{
			return TextCommandResult.Error(Loc.L("err-hold-weapon"), "");
		}
		int num = val.Itemstack.Attributes.GetInt("forgeFlip", 0);
		val.Itemstack.Attributes.SetInt("forgeFlip", (num == 0) ? 1 : 0);
		val.MarkDirty();
		return TextCommandResult.Success(Loc.L("msg-flip"), (object)null);
	}

	private TextCommandResult OnRecalc(TextCommandCallingArgs args)
	{
		ItemSlot val = HeldWeapon(args, out var error);
		if (error != null)
		{
			return error;
		}
		ItemForgedWeapon.RecomputeStats(val.Itemstack);
		val.MarkDirty();
		return TextCommandResult.Success(ItemForgedWeapon.Describe(val.Itemstack), (object)null);
	}

	private TextCommandResult OnStats(TextCommandCallingArgs args)
	{
		ItemSlot val = HeldWeapon(args, out var error);
		if (error != null)
		{
			return error;
		}
		return TextCommandResult.Success(ItemForgedWeapon.Describe(val.Itemstack), (object)null);
	}

	private TextCommandResult OnMask(TextCommandCallingArgs args)
	{
		ItemSlot val = HeldForgeItem(args, out var error);
		if (error != null)
		{
			return error;
		}
		ItemStack itemstack = val.Itemstack;
		byte[,,] array = WeaponMeshBuilder.VoxelsOf(itemstack);
		if (array == null)
		{
			return TextCommandResult.Error(Loc.L("err-hold-geom"), "");
		}
		WeaponGeometry.Packed p = WeaponGeometry.Pack(array, itemstack.Attributes.GetInt("forgeFlip", 0), WeaponMeshBuilder.SizeFor(itemstack));
		if (!p.Valid)
		{
			return TextCommandResult.Error(Loc.L("err-hold-geom"), "");
		}
		StringBuilder stringBuilder = new StringBuilder();
		InlineArray8<object> buffer = default;
		buffer[0] = p.Len;
		buffer[1] = p.Wid;
		buffer[2] = p.Thk;
		buffer[3] = p.MinY;
		buffer[4] = p.MaxY;
		buffer[5] = p.Size;
		buffer[6] = ForgeDemo.GetStage(itemstack);
		buffer[7] = WeaponMeshBuilder.ModeOf(itemstack);
		stringBuilder.AppendLine(string.Format("# len={0} wid={1} thk={2} minY={3} maxY={4} size={5} stage={6} mode={7}", (ReadOnlySpan<object?>)buffer));
		stringBuilder.AppendLine("# voxels：一格一个字符，数字=该列厚度方向有几格料，. = 空（上=宽度大端）");
		for (int num = p.Wid - 1; num >= 0; num--)
		{
			for (int i = 0; i < p.Len; i++)
			{
				int num2 = 0;
				for (int j = 0; j < p.DimY; j++)
				{
					if (p.Voxels[i, j, num] != 0)
					{
						num2++;
					}
				}
				stringBuilder.Append((num2 <= 0) ? '.' : ((char)(48 + Math.Min(num2, 9))));
			}
			stringBuilder.AppendLine();
		}
		WeaponGeometry.Mask2D mask2D = WeaponRefine.LoadMask(itemstack, array, p);
		if (mask2D != null)
		{
			stringBuilder.AppendLine($"# refined mask {mask2D.W}x{mask2D.H}（1/4 体素，# = 有料，o = 已磨掉）");
			for (int num3 = mask2D.H - 1; num3 >= 0; num3--)
			{
				for (int k = 0; k < mask2D.W; k++)
				{
					stringBuilder.Append(mask2D.Get(k, num3) ? '#' : 'o');
				}
				stringBuilder.AppendLine();
			}
		}
		else
		{
			stringBuilder.AppendLine("# 没有精修掩码（属性里没存）");
		}
		string text = GamePaths.DataPath + "/FreeforgeExport";
		Directory.CreateDirectory(text);
		string text2 = text + "/mask-" + DateTime.Now.ToString("MMdd-HHmmss") + ".txt";
		File.WriteAllText(text2, stringBuilder.ToString());
		InlineArray4<object> buffer2 = default;
		buffer2[0] = text2;
		buffer2[1] = p.Len;
		buffer2[2] = p.Wid;
		buffer2[3] = p.Thk;
		return TextCommandResult.Success(string.Format("已导出 {0}（长 {1} × 宽 {2} × 厚 {3} 体素）", (ReadOnlySpan<object?>)buffer2), (object)null);
	}

	private TextCommandResult OnGeom(TextCommandCallingArgs args)
	{
		ItemSlot val = HeldForgeItem(args, out var error);
		if (error != null)
		{
			return error;
		}
		string text = args[0] as string;
		if (!string.IsNullOrEmpty(text))
		{
			text = text.ToLowerInvariant();
			if (text != "voxel" && text != "smooth")
			{
				return TextCommandResult.Error(Loc.L("err-geom-mode"), "");
			}
			val.Itemstack.Attributes.SetString("ffRenderMode", text);
			val.MarkDirty();
			return TextCommandResult.Success(Loc.L("msg-geom-mode", text), (object)null);
		}
		byte[,,] array = WeaponMeshBuilder.VoxelsOf(val.Itemstack);
		if (array == null)
		{
			return TextCommandResult.Error(Loc.L("err-hold-geom"), "");
		}
		WeaponGeometry.Packed p = WeaponGeometry.Pack(array, val.Itemstack.Attributes.GetInt("forgeFlip", 0), WeaponMeshBuilder.SizeFor(val.Itemstack));
		if (!p.Valid)
		{
			return TextCommandResult.Error(Loc.L("err-hold-geom"), "");
		}
		WeaponGeometry.Mask2D mask2D = WeaponGeometry.Mask2D.FromPacked(p);
		string text2 = val.Itemstack.Attributes.GetString("ffRenderMode", (string)null) ?? WeaponBalance.Cfg?.geometry?.renderMode ?? "voxel";
		return TextCommandResult.Success(Loc.L("msg-geom", p.Len, p.Wid, p.Thk, p.VoxelCount, mask2D.Count, p.Len * 4, p.Wid * 4, WeaponGeometry.Hash(p, text2), text2, WeaponMeshBuilder.RevOf(val.Itemstack)), (object)null);
	}

	private TextCommandResult OnEdge(TextCommandCallingArgs args)
	{
		//IL_007e: Unknown result type (might be due to invalid IL or missing references)
		RefineBalance refineBalance = WeaponBalance.Cfg?.refine;
		if (refineBalance == null)
		{
			return TextCommandResult.Error("[freeforge] 数值表还没载入", "");
		}
		string text = (args[0] as string)?.Trim();
		if (string.IsNullOrEmpty(text))
		{
			return TextCommandResult.Success(EdgeDump(refineBalance), (object)null);
		}
		if (text.Equals("save", StringComparison.OrdinalIgnoreCase))
		{
			try
			{
				ICoreAPI api = WeaponBalance.Api;
				JObject val = ((api != null) ? ((ICoreAPICommon)api).LoadModConfig<JObject>("freeforge-weaponbalance.json") : null) ?? new JObject();
				val["refine"] = (JToken)(object)JObject.FromObject((object)refineBalance);
				ICoreAPI api2 = WeaponBalance.Api;
				if (api2 != null)
				{
					((ICoreAPICommon)api2).StoreModConfig<JObject>(val, "freeforge-weaponbalance.json");
				}
				return TextCommandResult.Success("[freeforge] 刃口参数已存入 freeforge-weaponbalance.json", (object)null);
			}
			catch (Exception ex)
			{
				return TextCommandResult.Error("[freeforge] 保存失败: " + ex.Message, "");
			}
		}
		FieldInfo field = typeof(RefineBalance).GetField(text, BindingFlags.Instance | BindingFlags.Public);
		if (field == null)
		{
			return TextCommandResult.Error("[freeforge] 没有这个参数：" + text + "\n" + EdgeDump(refineBalance), "");
		}
		float? num = args[1] as float?;
		if (!num.HasValue)
		{
			return TextCommandResult.Error("[freeforge] 用法：/freeforge edge " + text + " <数值>\n" + EdgeDump(refineBalance), "");
		}
		if (field.FieldType == typeof(float))
		{
			field.SetValue(refineBalance, num.Value);
		}
		else
		{
			if (!(field.FieldType == typeof(int)))
			{
				return TextCommandResult.Error("[freeforge] " + text + " 不是数值参数", "");
			}
			field.SetValue(refineBalance, (int)Math.Round(num.Value));
		}
		ItemSlot val2 = HeldForgeItem(args, out var _);
		if (((val2 != null) ? val2.Itemstack : null) != null)
		{
			WeaponMeshBuilder.BumpGeometryRevision(val2.Itemstack, val2);
		}
		return TextCommandResult.Success("[freeforge] " + text + " = " + field.GetValue(refineBalance)?.ToString() + "\n" + EdgeDump(refineBalance), (object)null);
	}

	private static string EdgeDump(RefineBalance rb)
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append("[freeforge] 刃口参数（/freeforge edge <键> <值> 调，edge save 存档）");
		FieldInfo[] fields = typeof(RefineBalance).GetFields(BindingFlags.Instance | BindingFlags.Public);
		foreach (FieldInfo fieldInfo in fields)
		{
			stringBuilder.Append("\n  ").Append(fieldInfo.Name).Append(" = ")
				.Append(fieldInfo.GetValue(rb));
		}
		return stringBuilder.ToString();
	}

	private TextCommandResult OnAnim(TextCommandCallingArgs args)
	{
		IPlayer player = args.Caller.Player;
		IServerPlayer val = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
		if (val == null)
		{
			return TextCommandResult.Error(Loc.L("err-ingame-only"), "");
		}
		ItemSlot slot = HeldWeapon(args, out var error);
		if (error != null)
		{
			return error;
		}
		string text = ((args[0] is string text2) ? text2.Trim() : null);
		if (string.IsNullOrEmpty(text))
		{
			ForgeDemo.ServerApi.Network.GetChannel("freeforgeforge").SendPacket<OpenSwingPickerMessage>(new OpenSwingPickerMessage(), new IServerPlayer[1] { val });
			return TextCommandResult.Success("", (object)null);
		}
		if (!SwingAnimationSets.Apply(slot, text, out var displayName))
		{
			return TextCommandResult.Error(Loc.L("err-anim-set"), "");
		}
		return TextCommandResult.Success(Loc.L("msg-anim-set", displayName), (object)null);
	}

	private TextCommandResult OnRefine(TextCommandCallingArgs args)
	{
		//IL_02f7: Unknown result type (might be due to invalid IL or missing references)
		ItemSlot val = HeldForgeItem(args, out var error);
		if (error != null)
		{
			return error;
		}
		ItemStack itemstack = val.Itemstack;
		string text = args[0] as string;
		if (string.IsNullOrEmpty(text))
		{
			WeaponRefine.Outcome outcome = WeaponRefine.Measure(itemstack);
			if (!outcome.Ok)
			{
				return TextCommandResult.Error(Loc.L(outcome.ErrorKey), "");
			}
			WeaponGeometry.Packed packed = WeaponGeometry.Pack(WeaponMeshBuilder.VoxelsOf(itemstack), itemstack.Attributes.GetInt("forgeFlip", 0), WeaponMeshBuilder.SizeFor(itemstack));
			int num = itemstack.Attributes.GetInt("ffRefineBaseSub", 0);
			if (num <= 0)
			{
				num = outcome.BeforeSub;
			}
			return TextCommandResult.Success(Loc.L("msg-refine-info", packed.Len, packed.Wid, outcome.GridW, outcome.GridH, outcome.BeforeVoxels, outcome.BeforeSub, num, outcome.AllowanceSub), (object)null);
		}
		string[] array = text.Split(';');
		if (array.Length < 4)
		{
			return TextCommandResult.Error(Loc.L("err-refine-points"), "");
		}
		if (!TryPoint(array[0], out var x, out var z))
		{
			return TextCommandResult.Error(Loc.L("err-refine-points"), "");
		}
		int num2 = array.Length - 1;
		int[] array2 = new int[num2];
		int[] array3 = new int[num2];
		for (int i = 0; i < num2; i++)
		{
			if (!TryPoint(array[i + 1], out array2[i], out array3[i]))
			{
				return TextCommandResult.Error(Loc.L("err-refine-points"), "");
			}
		}
		WeaponRefine.Outcome outcome2 = WeaponRefine.Apply(itemstack, array2, array3, x, z);
		if (!outcome2.Ok)
		{
			if (outcome2.ErrorKey == "err-refine-limit")
			{
				val.MarkDirty();
				return TextCommandResult.Error(Loc.L("err-refine-limit", outcome2.AllowanceSub), "");
			}
			return TextCommandResult.Error(Loc.L(outcome2.ErrorKey, outcome2.GridW, outcome2.GridH), "");
		}
		val.MarkDirty();
		ICoreServerAPI serverApi = ForgeDemo.ServerApi;
		if (serverApi != null)
		{
			ILogger logger = ((ICoreAPI)serverApi).Logger;
			if (logger != null)
			{
				logger.Notification("[freeforge] 精修写完：磨掉 {0} 子格，掩码已写入物品属性（网格 {1}×{2}）", new object[3] { outcome2.RemovedSub, outcome2.GridW, outcome2.GridH });
			}
		}
		IPlayer player = args.Caller.Player;
		IServerPlayer val2 = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
		if (val2 != null && ForgeDemo.ServerApi != null)
		{
			byte[] data = ((TreeAttribute)itemstack.Attributes).ToBytes();
			ForgeDemo.ServerApi.Network.GetChannel("freeforgeforge").SendPacket<RefineSyncMessage>(new RefineSyncMessage
			{
				Data = data
			}, new IServerPlayer[1] { val2 });
		}
		return TextCommandResult.Success(Loc.L("msg-refine", outcome2.RemovedSub, ((float)outcome2.RemovedSub / 4f).ToString("0.##"), outcome2.BeforeSub, outcome2.AfterSub, outcome2.AllowanceSub), (object)null);
	}

	private static bool TryPoint(string text, out int x, out int z)
	{
		x = (z = 0);
		string[] array = text.Trim().Split(',');
		if (array.Length == 2 && int.TryParse(array[0], out x))
		{
			return int.TryParse(array[1], out z);
		}
		return false;
	}

	private TextCommandResult OnStatus(TextCommandCallingArgs args)
	{
		string text;
		if (LoadedFeatures.Count == 0)
		{
			text = Loc.L("feature-none");
		}
		else
		{
			string value = Loc.L("feature-sep");
			StringBuilder stringBuilder = new StringBuilder();
			for (int i = 0; i < LoadedFeatures.Count; i++)
			{
				if (i > 0)
				{
					stringBuilder.Append(value);
				}
				stringBuilder.Append(Loc.L(LoadedFeatures[i]));
			}
			text = stringBuilder.ToString();
		}
		return TextCommandResult.Success(Loc.L("status-line", ((ModSystem)this).Mod.Info.Version, text), (object)null);
	}
}
public static class Diag
{
	private static readonly HashSet<string> seen = new HashSet<string>();

	public static void Log(ICoreClientAPI capi, string key, string msg)
	{
		if (seen.Add(key) && capi != null)
		{
			ILogger logger = ((ICoreAPI)capi).Logger;
			if (logger != null)
			{
				logger.Notification("[freeforge] 诊断·" + key + "：" + msg);
			}
		}
	}
}
public static class ForgeDemo
{
	public const string RawPrefix = "rawweapon-";

	public const string BilletPrefix = "workitem-billet-";

	public const string WeaponPrefix = "weapon-";

	public const string ChannelName = "freeforgeforge";

	public const int GrindHits = 10;

	public const float CoolEnough = 40f;

	public const float TooHotGate = 250f;

	public const string KStage = "forgeStage";

	public const string KGrind = "forgeGrind";

	public const string KName = "forgeName";

	public const string KQuenchArm = "forgeQuenchArmed";

	public const int StageRaw = 0;

	public const int StageShaped = 1;

	public const int StageSharp = 2;

	public const int StageQuenched = 3;

	public const int StageHandled = 4;

	public const int StageDone = 5;

	internal static ICoreServerAPI ServerApi;

	internal static ICoreAPI Api;

	public const float WorkableTemp = 550f;

	private static ItemStack lastGrindStack;

	private static long lastGrindTick;

	public static bool IsBillet(ItemStack stack)
	{
		AssetLocation val = ((stack == null) ? null : ((RegistryObject)(stack.Collectible?)).Code);
		if (val == (AssetLocation)null)
		{
			return false;
		}
		if (!string.Equals(val.Domain, "freeforge", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		if (!val.Path.StartsWith("workitem-billet-", StringComparison.OrdinalIgnoreCase))
		{
			return val.Path.StartsWith("rawweapon-", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	public static ItemStack UpgradeLegacyBillet(IWorldAccessor world, ItemStack stack)
	{
		//IL_006b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0075: Expected Obj, but got Unknown
		//IL_0082: Unknown result type (might be due to invalid IL or missing references)
		//IL_0088: Expected Obj, but got Unknown
		AssetLocation val = ((stack == null) ? null : ((RegistryObject)(stack.Collectible?)).Code);
		if (val == (AssetLocation)null)
		{
			return null;
		}
		if (!string.Equals(val.Domain, "freeforge", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		if (!val.Path.StartsWith("rawweapon-", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		string metal = AnvilFreeforge.GetMetal(stack);
		if (string.IsNullOrEmpty(metal))
		{
			return null;
		}
		Item item = world.GetItem(new AssetLocation("freeforge:workitem-billet-" + metal));
		if (item == null)
		{
			return null;
		}
		ItemStack val2 = new ItemStack(item, stack.StackSize);
		if (stack.Attributes != null)
		{
			val2.Attributes.MergeTree(stack.Attributes.Clone());
		}
		return val2;
	}

	public static bool IsDemoWeapon(ItemStack stack)
	{
		AssetLocation val = ((stack == null) ? null : ((RegistryObject)(stack.Collectible?)).Code);
		if (val != (AssetLocation)null && string.Equals(val.Domain, "freeforge", StringComparison.OrdinalIgnoreCase))
		{
			return val.Path.StartsWith("weapon-", StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	public static int GetStage(ItemStack stack)
	{
		if (((stack != null) ? stack.Attributes : null) != null)
		{
			return stack.Attributes.GetInt("forgeStage", 0);
		}
		return 0;
	}

	public static void SetStage(ItemStack stack, int stage)
	{
		if (((stack != null) ? stack.Attributes : null) != null)
		{
			stack.Attributes.SetInt("forgeStage", stage);
		}
	}

	private static void Tell(IPlayer player, string text)
	{
		IServerPlayer val = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
		if (val != null && ServerApi != null)
		{
			ServerApi.SendIngameError(val, "freeforge-forge", text, Array.Empty<object>());
		}
	}

	public static bool OnInteractStart(ICoreAPI api, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel)
	{
		//IL_002f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0035: Invalid comparison between Unknown and I4
		ItemStack stack = ((slot != null) ? slot.Itemstack : null);
		if (!IsBillet(stack))
		{
			return false;
		}
		EntityPlayer val = (EntityPlayer)(object)((byEntity is EntityPlayer) ? byEntity : null);
		if (((val != null) ? val.Player : null) == null)
		{
			return false;
		}
		if ((int)api.Side == 1)
		{
			ItemStack val2 = UpgradeLegacyBillet(api.World, stack);
			if (val2 != null)
			{
				slot.Itemstack = val2;
				slot.MarkDirty();
				stack = val2;
			}
		}
		Block val3 = blockSel?.Block;
		if (val3 == null && blockSel?.Position != (BlockPos)null)
		{
			IWorldAccessor world = api.World;
			if (((world != null) ? world.BlockAccessor : null) != null)
			{
				val3 = api.World.BlockAccessor.GetBlock(blockSel.Position);
			}
		}
		if (val3 != null && blockSel != null)
		{
			blockSel.Block = val3;
		}
		if (IsGrindingWheel(val3))
		{
			return OnGrind(api, slot, stack, val.Player);
		}
		if (val3 is BlockAnvil && IsWeaponAnvilAt(api, blockSel?.Position))
		{
			IPlayer player = val.Player;
			bool? flag;
			if (player == null)
			{
				flag = null;
			}
			else
			{
				EntityPlayer entity = player.Entity;
				if (entity == null)
				{
					flag = null;
				}
				else
				{
					EntityControls controls = ((EntityAgent)entity).Controls;
					flag = ((controls != null) ? new bool?(controls.Sneak) : ((bool?)null));
				}
			}
			bool? flag2 = flag;
			if (flag2 == true)
			{
				return OnThinStart(api, stack, val.Player);
			}
		}
		ICoolingMedium val4 = FindCoolingMedium(api, blockSel, out var found);
		if (val4 != null)
		{
			return TryQuenchStart(api, stack, val.Player, val4, found);
		}
		if (blockSel == null)
		{
			return OnRightClickAir(api, slot, stack, val.Player);
		}
		return false;
	}

	public static bool IsWeaponAnvilAt(ICoreAPI api, BlockPos pos)
	{
		object obj;
		if (api == null)
		{
			obj = null;
		}
		else
		{
			IWorldAccessor world = api.World;
			obj = ((world != null) ? world.BlockAccessor : null);
		}
		if (obj == null || pos == (BlockPos)null)
		{
			return false;
		}
		BlockEntity blockEntity = api.World.BlockAccessor.GetBlockEntity(pos);
		BlockEntityAnvil val = (BlockEntityAnvil)(object)((blockEntity is BlockEntityAnvil) ? blockEntity : null);
		if (val != null)
		{
			return AnvilFreeforge.IsWeaponAnvil(val);
		}
		return false;
	}

	private static bool OnThinStart(ICoreAPI api, ItemStack stack, IPlayer player)
	{
		//IL_0061: Unknown result type (might be due to invalid IL or missing references)
		//IL_0067: Invalid comparison between Unknown and I4
		//IL_0041: Unknown result type (might be due to invalid IL or missing references)
		//IL_0047: Invalid comparison between Unknown and I4
		float temperature = stack.Collectible.GetTemperature(api.World, stack);
		JsonObject attributes = stack.Collectible.Attributes;
		float num = ((attributes != null) ? attributes["workableTemperature"].AsFloat(550f) : 550f);
		if (temperature < num)
		{
			if ((int)api.Side == 1)
			{
				Tell(player, Loc.L("err-thin-cold"));
			}
			return true;
		}
		if ((int)api.Side == 1)
		{
			IServerPlayer val = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
			if (val != null && ServerApi != null)
			{
				ServerApi.Network.GetChannel("freeforgeforge").SendPacket<OpenThinPickerMessage>(new OpenThinPickerMessage
				{
					Current = WeaponGeometry.ThinTargetOf(stack)
				}, new IServerPlayer[1] { val });
			}
		}
		return true;
	}

	private static void OnThinMessage(IServerPlayer player, WeaponThinMessage msg)
	{
		if (((player != null) ? ((IPlayer)player).InventoryManager : null) == null)
		{
			return;
		}
		ItemSlot activeHotbarSlot = ((IPlayer)player).InventoryManager.ActiveHotbarSlot;
		ItemStack val = ((activeHotbarSlot != null) ? activeHotbarSlot.Itemstack : null);
		if (((val != null) ? val.Collectible : null) == null || !IsBillet(val))
		{
			Reply(player, Loc.L("err-thin-billet"));
			return;
		}
		float temperature = val.Collectible.GetTemperature((IWorldAccessor)(object)ServerApi.World, val);
		JsonObject attributes = val.Collectible.Attributes;
		float num = ((attributes != null) ? attributes["workableTemperature"].AsFloat(550f) : 550f);
		if (temperature < num)
		{
			Reply(player, Loc.L("err-thin-cold"));
			return;
		}
		float num2 = WeaponGeometry.ClampThinTarget(msg?.Thin ?? 0f);
		if (num2 <= 0f)
		{
			val.Attributes.RemoveAttribute("ffThinVox");
		}
		else
		{
			val.Attributes.SetFloat("ffThinVox", num2);
		}
		if (!string.Equals(WeaponMeshBuilder.ModeOf(val), "smooth", StringComparison.OrdinalIgnoreCase))
		{
			val.Attributes.SetString("ffRenderMode", "smooth");
		}
		WeaponMeshBuilder.BumpGeometryRevision(val, activeHotbarSlot);
		Reply(player, (num2 <= 0f) ? Loc.L("msg-thin-restored") : Loc.L("msg-thin-done", num2.ToString("0.##")));
	}

	private static void OnSectionMessage(IServerPlayer player, WeaponSectionMessage msg)
	{
		if (((player != null) ? ((IPlayer)player).InventoryManager : null) == null)
		{
			return;
		}
		ItemSlot activeHotbarSlot = ((IPlayer)player).InventoryManager.ActiveHotbarSlot;
		ItemStack val = ((activeHotbarSlot != null) ? activeHotbarSlot.Itemstack : null);
		if (((val != null) ? val.Collectible : null) == null)
		{
			Reply(player, Loc.L("err-thin-billet"));
			return;
		}
		float[] array = msg?.Data;
		List<WeaponSections.Sec> list = new List<WeaponSections.Sec>();
		if (array != null && array.Length != 0)
		{
			int num = 8;
			if (array.Length % 8 != 0)
			{
				num = ((array.Length % 7 == 0) ? 7 : 5);
			}
			for (int i = 0; i + 4 < array.Length; i += num)
			{
				list.Add(new WeaponSections.Sec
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
		}
		WeaponSections.Save(val, list);
		if (list.Count > 0 && !string.Equals(WeaponMeshBuilder.ModeOf(val), "smooth", StringComparison.OrdinalIgnoreCase))
		{
			val.Attributes.SetString("ffRenderMode", "smooth");
		}
		WeaponMeshBuilder.BumpGeometryRevision(val, activeHotbarSlot);
		Reply(player, (list.Count > 0) ? Loc.L("msg-section-done", list.Count) : Loc.L("msg-section-cleared"));
	}

	public static bool IsGrindingWheel(Block block)
	{
		object obj;
		if (block == null)
		{
			obj = null;
		}
		else
		{
			AssetLocation code = ((RegistryObject)block).Code;
			obj = ((code != null) ? code.Path : null);
		}
		return ((string)obj)?.StartsWith("grindingwheel", StringComparison.OrdinalIgnoreCase) ?? false;
	}

	private static bool IsWater(Block block)
	{
		return IsWaterBlock(block);
	}

	public static bool IsWaterBlock(Block block)
	{
		object obj;
		if (block == null)
		{
			obj = null;
		}
		else
		{
			AssetLocation code = ((RegistryObject)block).Code;
			obj = ((code != null) ? code.Path : null);
		}
		string text = (string)obj;
		if (text == null)
		{
			return false;
		}
		string text2 = text.Split('-')[0];
		if (!(text2 == "water"))
		{
			return text2 == "saltwater";
		}
		return true;
	}

	public static Block GetWaterAt(ICoreAPI api, BlockSelection blockSel)
	{
		object obj;
		if (api == null)
		{
			obj = null;
		}
		else
		{
			IWorldAccessor world = api.World;
			obj = ((world != null) ? world.BlockAccessor : null);
		}
		if (obj == null || blockSel?.Position == (BlockPos)null)
		{
			return null;
		}
		Block block = api.World.BlockAccessor.GetBlock(blockSel.Position, 2);
		if (IsWaterBlock(block))
		{
			return block;
		}
		Block block2 = api.World.BlockAccessor.GetBlock(blockSel.Position);
		if (!IsWaterBlock(block2))
		{
			return null;
		}
		return block2;
	}

	private static bool OnGrind(ICoreAPI api, ItemSlot slot, ItemStack stack, IPlayer player)
	{
		//IL_0031: Unknown result type (might be due to invalid IL or missing references)
		//IL_0037: Invalid comparison between Unknown and I4
		//IL_0068: Unknown result type (might be due to invalid IL or missing references)
		//IL_006e: Invalid comparison between Unknown and I4
		//IL_00da: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e0: Invalid comparison between Unknown and I4
		//IL_00a3: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a9: Invalid comparison between Unknown and I4
		long elapsedMilliseconds = api.World.ElapsedMilliseconds;
		if (stack == lastGrindStack && elapsedMilliseconds - lastGrindTick < 150)
		{
			return true;
		}
		int stage = GetStage(stack);
		if (stage < 1)
		{
			if ((int)api.Side == 1)
			{
				Tell(player, Loc.L("demo-need-first", Loc.L("demo-step-shape")));
			}
			return true;
		}
		if (stage >= 2)
		{
			if ((int)api.Side == 1)
			{
				Tell(player, Loc.L("demo-already-sharp"));
			}
			return true;
		}
		float temperature = stack.Collectible.GetTemperature(api.World, stack);
		if (temperature > 40f)
		{
			if ((int)api.Side == 1)
			{
				Tell(player, Loc.L("demo-too-hot", temperature, 40f));
			}
			return true;
		}
		if ((int)api.Side != 1)
		{
			return true;
		}
		lastGrindStack = stack;
		lastGrindTick = elapsedMilliseconds;
		int num = stack.Attributes.GetInt("forgeGrind", 0) + 1;
		stack.Attributes.SetInt("forgeGrind", num);
		if (num >= 10)
		{
			SetStage(stack, 2);
			stack.Attributes.SetInt("forgeGrind", 0);
			Tell(player, Loc.L("demo-sharp-done"));
		}
		else
		{
			Tell(player, Loc.L("demo-grinding", num, 10));
		}
		slot.MarkDirty();
		return true;
	}

	private static bool OnRightClickAir(ICoreAPI api, ItemSlot slot, ItemStack stack, IPlayer player)
	{
		//IL_013b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0141: Invalid comparison between Unknown and I4
		//IL_0104: Unknown result type (might be due to invalid IL or missing references)
		//IL_010a: Invalid comparison between Unknown and I4
		//IL_00ab: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b1: Invalid comparison between Unknown and I4
		//IL_008b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0091: Invalid comparison between Unknown and I4
		int stage = GetStage(stack);
		switch (stage)
		{
		case 3:
		{
			IPlayerInventoryManager inventoryManager = player.InventoryManager;
			ItemSlot val = ((inventoryManager != null) ? inventoryManager.OffhandHotbarSlot : null);
			ItemStack val2 = ((val != null) ? val.Itemstack : null);
			if (val2 != null)
			{
				CollectibleObject collectible = val2.Collectible;
				object a;
				if (collectible == null)
				{
					a = null;
				}
				else
				{
					AssetLocation code = ((RegistryObject)collectible).Code;
					a = ((code != null) ? code.Domain : null);
				}
				if (string.Equals((string?)a, "game", StringComparison.OrdinalIgnoreCase))
				{
					CollectibleObject collectible2 = val2.Collectible;
					object a2;
					if (collectible2 == null)
					{
						a2 = null;
					}
					else
					{
						AssetLocation code2 = ((RegistryObject)collectible2).Code;
						a2 = ((code2 != null) ? code2.Path : null);
					}
					if (string.Equals((string?)a2, "stick", StringComparison.OrdinalIgnoreCase))
					{
						if ((int)api.Side != 1)
						{
							return true;
						}
						int stackSize = val2.StackSize;
						val2.StackSize = stackSize - 1;
						if (val2.StackSize <= 0)
						{
							val.Itemstack = null;
						}
						val.MarkDirty();
						SetStage(stack, 4);
						slot.MarkDirty();
						Tell(player, Loc.L("demo-handle-done"));
						return true;
					}
				}
			}
			if ((int)api.Side == 1)
			{
				Tell(player, Loc.L("demo-need-stick"));
			}
			return true;
		}
		case 4:
			if ((int)api.Side == 2)
			{
				ICoreClientAPI val3 = (ICoreClientAPI)(object)((api is ICoreClientAPI) ? api : null);
				if (val3 != null)
				{
					string initial = stack.Attributes.GetString("forgeName", "");
					ForgeDemoClient.OpenNamingDialog(val3, initial);
				}
			}
			return true;
		default:
			if ((int)api.Side == 1)
			{
				string text;
				if (stage < 1)
				{
					text = Loc.L("demo-step-shape");
				}
				else
				{
					text = ((stage == 1) ? Loc.L("demo-step-grind") : Loc.L("demo-step-quench"));
				}
				Tell(player, Loc.L("demo-need-first", text));
			}
			return true;
		}
	}

	private static bool TryQuenchStart(ICoreAPI api, ItemStack stack, IPlayer player, ICoolingMedium medium, BlockPos coolPos)
	{
		//IL_000c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0012: Invalid comparison between Unknown and I4
		//IL_0030: Unknown result type (might be due to invalid IL or missing references)
		//IL_0036: Invalid comparison between Unknown and I4
		//IL_00a7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ad: Invalid comparison between Unknown and I4
		//IL_00e9: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ef: Invalid comparison between Unknown and I4
		int stage = GetStage(stack);
		if (stage >= 3)
		{
			if ((int)api.Side == 1)
			{
				Tell(player, Loc.L("demo-already-quenched"));
			}
			return true;
		}
		if (stage < 2)
		{
			if ((int)api.Side == 1)
			{
				string text = ((stage < 1) ? Loc.L("demo-step-shape") : Loc.L("demo-step-grind"));
				Tell(player, Loc.L("demo-need-first", text));
			}
			return true;
		}
		string metal = AnvilFreeforge.GetMetal(stack);
		MetalQuenchTable.Get(api, metal, out var min, out var max);
		float temperature = stack.Collectible.GetTemperature(api.World, stack);
		if (temperature < min)
		{
			if ((int)api.Side == 1)
			{
				Tell(player, Loc.L("demo-too-cool", temperature, Loc.Metal(metal), min));
			}
			return true;
		}
		if (temperature > max)
		{
			if ((int)api.Side == 1)
			{
				Tell(player, Loc.L("demo-overheat", temperature, Loc.Metal(metal), max));
			}
			return true;
		}
		stack.Attributes.SetInt("forgeQuenchArmed", 1);
		return true;
	}

	public static void CoolOneStep(ICoreAPI api, ItemSlot slot, BlockPos pos, ICoolingMedium medium, float step)
	{
		//IL_001c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0022: Invalid comparison between Unknown and I4
		//IL_005d: Unknown result type (might be due to invalid IL or missing references)
		//IL_006a: Expected Obj, but got Unknown
		if (((api != null) ? api.World : null) == null || medium == null || pos == (BlockPos)null)
		{
			return;
		}
		bool flag = (int)api.Side != 1;
		try
		{
			medium.CoolNow(slot, new Vec3d((double)pos.X + 0.5, (double)pos.Y + 0.5, (double)pos.Z + 0.5), step, flag);
		}
		catch (Exception ex)
		{
			api.Logger.Debug("[freeforge] 冷却调用异常（已忽略）：{0}", new object[1] { ex.Message });
		}
	}

	public static ICoolingMedium FindCoolingMedium(ICoreAPI api, BlockSelection blockSel, out BlockPos found)
	{
		found = null;
		object obj;
		if (api == null)
		{
			obj = null;
		}
		else
		{
			IWorldAccessor world = api.World;
			obj = ((world != null) ? world.BlockAccessor : null);
		}
		if (obj == null || blockSel?.Position == (BlockPos)null)
		{
			return null;
		}
		BlockPos[] array = new BlockPos[3]
		{
			blockSel.Position,
			blockSel.Position.AddCopy(0, 1, 0),
			blockSel.Position.AddCopy(0, -1, 0)
		};
		foreach (BlockPos val in array)
		{
			Block block = api.World.BlockAccessor.GetBlock(val, 2);
			ICoolingMedium val2 = ((block != null) ? block.GetInterface<ICoolingMedium>(api.World, val) : null);
			if (val2 != null)
			{
				found = val;
				return val2;
			}
			Block block2 = api.World.BlockAccessor.GetBlock(val);
			if (block2 != null && block2 != block)
			{
				val2 = block2.GetInterface<ICoolingMedium>(api.World, val);
				if (val2 != null)
				{
					found = val;
					return val2;
				}
			}
		}
		return null;
	}

	public static ItemStack CreateWeapon(IWorldAccessor world, ItemStack billet)
	{
		//IL_001d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0027: Expected Obj, but got Unknown
		//IL_002f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0035: Expected Obj, but got Unknown
		string metal = AnvilFreeforge.GetMetal(billet);
		if (string.IsNullOrEmpty(metal))
		{
			return null;
		}
		Item item = world.GetItem(new AssetLocation("freeforge:weapon-" + metal));
		if (item == null)
		{
			return null;
		}
		ItemStack val = new ItemStack(item, 1);
		byte[] bytes = billet.Attributes.GetBytes("voxels", (byte[])null);
		if (bytes != null && bytes.Length != 0)
		{
			val.Attributes.SetBytes("voxels", bytes);
		}
		string[] array = new string[8] { "ffCutHist", "ffCutPts", "ffMask", "ffRefineBaseSub", "ffEdge", "ffRenderMode", "ffThinVox", "forgeFlip" };
		foreach (string text in array)
		{
			IAttribute val2 = billet.Attributes[text];
			if (val2 != null)
			{
				val.Attributes[text] = val2.Clone();
			}
		}
		if (!val.Attributes.HasAttribute("ffRenderMode") && (val.Attributes.HasAttribute("ffEdge") || val.Attributes.HasAttribute("ffMask") || val.Attributes.HasAttribute("ffCutPts")))
		{
			val.Attributes.SetString("ffRenderMode", "smooth");
		}
		string text2 = billet.Attributes.GetString("forgeName", (string)null);
		if (!string.IsNullOrEmpty(text2))
		{
			val.Attributes.SetString("customName", text2);
		}
		val.Attributes.SetString("weaponMetal", metal);
		val.Attributes.SetInt("quenched", 1);
		((CollectibleObject)item).SetTemperature(world, val, 20f, true);
		ItemForgedWeapon.RecomputeStats(val);
		return val;
	}

	public static void SendRefineSync(IServerPlayer player, ItemStack stack)
	{
		//IL_001f: Unknown result type (might be due to invalid IL or missing references)
		if (player != null && ((stack != null) ? stack.Attributes : null) != null && ServerApi != null)
		{
			byte[] data = ((TreeAttribute)stack.Attributes).ToBytes();
			ServerApi.Network.GetChannel("freeforgeforge").SendPacket<RefineSyncMessage>(new RefineSyncMessage
			{
				Data = data
			}, new IServerPlayer[1] { player });
		}
	}

	private static void OnRefineStrokeMessage(IServerPlayer player, RefineStrokeMessage msg)
	{
		if (player == null || msg?.Xs == null || msg.Zs == null)
		{
			return;
		}
		IPlayerInventoryManager inventoryManager = ((IPlayer)player).InventoryManager;
		ItemSlot val = ((inventoryManager != null) ? inventoryManager.ActiveHotbarSlot : null);
		ItemStack val2 = ((val != null) ? val.Itemstack : null);
		if (val2 == null || !WeaponMeshBuilder.IsBillet(val2))
		{
			Reply(player, Loc.L("err-refine-billet"));
			return;
		}
		byte[,,] array = WeaponMeshBuilder.VoxelsOf(val2);
		if (array == null)
		{
			Reply(player, Loc.L("err-refine-novoxels"));
			return;
		}
		if (WeaponMeshBuilder.Hash(array) != msg.ExpectHash)
		{
			Reply(player, Loc.L("err-refine-stale"));
			SendRefineSync(player, val2);
			return;
		}
		if (msg.ClearEdge)
		{
			WeaponRefine.ClearEdges(val2);
			val.MarkDirty();
			SendRefineSync(player, val2);
			Reply(player, Loc.L("msg-edge-clear"));
			return;
		}
		WeaponRefine.Outcome outcome;
		if (msg.Edge)
		{
			if (msg.Brush)
			{
				outcome = WeaponRefine.ApplyEdgeBrush(val2, msg.Xs, msg.Zs);
			}
			else
			{
				if (msg.Xs.Length < 2 || msg.Zs.Length < 2)
				{
					Reply(player, Loc.L("err-refine-line"));
					return;
				}
				outcome = WeaponRefine.ApplyEdge(val2, msg.Xs, msg.Zs);
			}
			if (!outcome.Ok)
			{
				ICoreServerAPI serverApi = ServerApi;
				if (serverApi != null)
				{
					serverApi.SendIngameError(player, outcome.ErrorKey, Loc.L(outcome.ErrorKey), Array.Empty<object>());
				}
				SendRefineSync(player, val2);
			}
			else
			{
				val.MarkDirty();
				SendRefineSync(player, val2);
				List<float[]> list = WeaponRefine.LoadEdgesRaw(val2);
				float num = WeaponRefine.EdgeLengthSub(list);
				Reply(player, Loc.L("msg-edge", list.Count, (num / 4f).ToString("0.#")));
			}
			return;
		}
		if (!msg.Line)
		{
			outcome = ((!msg.Brush) ? WeaponRefine.Apply(val2, msg.Xs, msg.Zs, msg.KeepX, msg.KeepZ, msg.Closed) : WeaponRefine.ApplyBrush(val2, msg.Xs, msg.Zs));
		}
		else
		{
			if (msg.Xs.Length < 2 || msg.Zs.Length < 2)
			{
				Reply(player, Loc.L("err-refine-line"));
				return;
			}
			outcome = WeaponRefine.ApplyCut(val2, msg.Xs, msg.Zs, msg.Side, msg.Extend);
			ICoreServerAPI serverApi2 = ServerApi;
			if (serverApi2 != null)
			{
				ILogger logger = ((ICoreAPI)serverApi2).Logger;
				if (logger != null)
				{
					logger.Notification("[freeforge] 裁切：点 {0}→{1} 侧={2} ok={3} 错误={4} 磨掉={5} 保留={6} 刀口数={7} 掩码={8}", new object[9]
					{
						msg.Xs[0] + "," + msg.Zs[0],
						msg.Xs[msg.Xs.Length - 1] + "," + msg.Zs[msg.Zs.Length - 1],
						msg.Side,
						outcome.Ok,
						outcome.ErrorKey ?? "-",
						outcome.RemovedSub,
						outcome.AfterSub,
						WeaponRefine.LoadCuts(val2).Count,
						(WeaponRefine.LoadMask(val2, WeaponMeshBuilder.VoxelsOf(val2), WeaponGeometry.Pack(WeaponMeshBuilder.VoxelsOf(val2), val2.Attributes.GetInt("forgeFlip", 0), WeaponMeshBuilder.SizeFor(val2))) != null) ? "有" : "无"
					});
				}
			}
		}
		if (!outcome.Ok)
		{
			string text;
			if (outcome.ErrorKey == "err-refine-limit")
			{
				text = Loc.L("err-refine-limit", outcome.PercentRemain);
			}
			else
			{
				text = ((outcome.ErrorKey == "err-refine-empty-paint" || outcome.ErrorKey == "err-refine-line") ? Loc.L(outcome.ErrorKey) : Loc.L(outcome.ErrorKey, outcome.GridW, outcome.GridH));
			}
			ICoreServerAPI serverApi3 = ServerApi;
			if (serverApi3 != null)
			{
				serverApi3.SendIngameError(player, outcome.ErrorKey, text, Array.Empty<object>());
			}
			SendRefineSync(player, val2);
		}
		else
		{
			val.MarkDirty();
			SendRefineSync(player, val2);
			Reply(player, Loc.L("msg-refine", outcome.RemovedSub, ((float)outcome.RemovedSub / 4f).ToString("0.##"), outcome.BeforeSub, outcome.AfterSub, outcome.AllowanceSub));
		}
	}

	private static void Reply(IServerPlayer player, string text)
	{
		ICoreServerAPI serverApi = ServerApi;
		if (serverApi != null)
		{
			serverApi.SendMessage((IPlayer)(object)player, GlobalConstants.GeneralChatGroup, text, (EnumChatType)4, (string)null);
		}
	}

	public static void InitServer(ICoreServerAPI api)
	{
		ServerApi = api;
		Api = (ICoreAPI)(object)api;
		api.Network.RegisterChannel("freeforgeforge").RegisterMessageType(typeof(WeaponNameMessage)).RegisterMessageType(typeof(WeaponPoseMessage))
			.RegisterMessageType(typeof(WeaponPoseAdjustMessage))
			.RegisterMessageType(typeof(RefineSyncMessage))
			.RegisterMessageType(typeof(RefineStrokeMessage))
			.RegisterMessageType(typeof(WeaponSwingMessage))
			.RegisterMessageType(typeof(OpenSwingPickerMessage))
			.RegisterMessageType(typeof(WeaponThinMessage))
			.RegisterMessageType(typeof(OpenThinPickerMessage))
			.RegisterMessageType(typeof(WeaponSectionMessage))
			.RegisterMessageType(typeof(OpenRefineUiMessage))
			.SetMessageHandler<WeaponNameMessage>((NetworkClientMessageHandler<WeaponNameMessage>)OnNameMessage)
			.SetMessageHandler<RefineStrokeMessage>((NetworkClientMessageHandler<RefineStrokeMessage>)OnRefineStrokeMessage)
			.SetMessageHandler<WeaponSwingMessage>((NetworkClientMessageHandler<WeaponSwingMessage>)OnSwingMessage)
			.SetMessageHandler<WeaponThinMessage>((NetworkClientMessageHandler<WeaponThinMessage>)OnThinMessage)
			.SetMessageHandler<WeaponSectionMessage>((NetworkClientMessageHandler<WeaponSectionMessage>)OnSectionMessage)
			.SetMessageHandler<WeaponPoseAdjustMessage>((NetworkClientMessageHandler<WeaponPoseAdjustMessage>)OnPoseAdjustMessage);
		((IEventAPI)api.Event).RegisterGameTickListener((Action<float>)QuenchCheckTick, 100, 0);
	}

	private static void OnPoseAdjustMessage(IServerPlayer player, WeaponPoseAdjustMessage msg)
	{
		if (((player != null) ? ((IPlayer)player).InventoryManager : null) == null)
		{
			return;
		}
		WeaponPoseKind kind = (WeaponPoseKind)msg.Kind;
		ItemSlot val = ((kind == WeaponPoseKind.Hand) ? ((IPlayer)player).InventoryManager.ActiveHotbarSlot : FindPoseSlot(player, msg));
		object obj;
		if (val == null)
		{
			obj = null;
		}
		else
		{
			ItemStack itemstack = val.Itemstack;
			obj = ((itemstack != null) ? itemstack.Collectible : null);
		}
		if (obj != null && WeaponMeshBuilder.IsForgeItem(val.Itemstack))
		{
			WeaponPose.SetValue(val.Itemstack, kind, msg.Axis, msg.Value);
			val.MarkDirty();
			if (kind != WeaponPoseKind.Hand)
			{
				ServerApi.Network.GetChannel("freeforgeforge").SendPacket<WeaponPoseMessage>(new WeaponPoseMessage
				{
					Target = 6,
					X = msg.Bx,
					Y = msg.By,
					Z = msg.Bz
				}, new IServerPlayer[1] { player });
			}
		}
	}

	private static ItemSlot FindPoseSlot(IServerPlayer player, WeaponPoseAdjustMessage msg)
	{
		//IL_0012: Unknown result type (might be due to invalid IL or missing references)
		//IL_0018: Expected Obj, but got Unknown
		BlockPos val = new BlockPos(msg.Bx, msg.By, msg.Bz);
		BlockEntity blockEntity = ((IWorldAccessor)ServerApi.World).BlockAccessor.GetBlockEntity(val);
		if (blockEntity == null)
		{
			return null;
		}
		IInventory val2 = null;
		IBlockEntityContainer val3 = (IBlockEntityContainer)(object)((blockEntity is IBlockEntityContainer) ? blockEntity : null);
		if (val3 != null)
		{
			val2 = val3.Inventory;
		}
		else
		{
			object? obj = ((object)blockEntity).GetType().GetField("inventory", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(blockEntity);
			val2 = (IInventory)((obj is IInventory) ? obj : null);
		}
		if (val2 == null)
		{
			return null;
		}
		if (msg.SelIndex >= 0 && msg.SelIndex < ((IReadOnlyCollection<ItemSlot>)val2).Count)
		{
			ItemSlot val4 = val2[msg.SelIndex];
			object obj2;
			if (val4 == null)
			{
				obj2 = null;
			}
			else
			{
				ItemStack itemstack = val4.Itemstack;
				obj2 = ((itemstack != null) ? itemstack.Collectible : null);
			}
			if (obj2 is ItemForgedWeapon)
			{
				return val4;
			}
		}
		foreach (ItemSlot item in (IEnumerable<ItemSlot>)val2)
		{
			object obj3;
			if (item == null)
			{
				obj3 = null;
			}
			else
			{
				ItemStack itemstack2 = item.Itemstack;
				obj3 = ((itemstack2 != null) ? itemstack2.Collectible : null);
			}
			if (obj3 is ItemForgedWeapon)
			{
				return item;
			}
		}
		return null;
	}

	private static void QuenchCheckTick(float dt)
	{
		ICoreServerAPI serverApi = ServerApi;
		object obj;
		if (serverApi == null)
		{
			obj = null;
		}
		else
		{
			IServerWorldAccessor world = serverApi.World;
			obj = ((world != null) ? ((IWorldAccessor)world).AllOnlinePlayers : null);
		}
		if (obj == null)
		{
			return;
		}
		IPlayer[] allOnlinePlayers = ((IWorldAccessor)ServerApi.World).AllOnlinePlayers;
		foreach (IPlayer val in allOnlinePlayers)
		{
			if (((val != null) ? val.InventoryManager : null) != null)
			{
				TryFinishQuench(val, val.InventoryManager.ActiveHotbarSlot);
				TryFinishQuench(val, val.InventoryManager.OffhandHotbarSlot);
			}
		}
	}

	private static void TryFinishQuench(IPlayer player, ItemSlot slot)
	{
		ItemStack val = ((slot != null) ? slot.Itemstack : null);
		if (IsBillet(val) && val.Attributes.GetInt("forgeQuenchArmed", 0) > 0 && GetStage(val) == 2 && !(val.Collectible.GetTemperature((IWorldAccessor)(object)ServerApi.World, val) > 21f))
		{
			val.Attributes.SetInt("forgeQuenchArmed", 0);
			SetStage(val, 3);
			slot.MarkDirty();
			((ICoreAPI)ServerApi).Logger.Notification("[freeforge] 淬火完成：{0} 金属={1}", new object[2]
			{
				((RegistryObject)val.Collectible).Code,
				AnvilFreeforge.GetMetal(val)
			});
			IServerPlayer val2 = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
			if (val2 != null)
			{
				ServerApi.SendIngameError(val2, "freeforge-forge", Loc.L("demo-quench-done"), Array.Empty<object>());
			}
		}
	}

	private static void OnNameMessage(IServerPlayer player, WeaponNameMessage msg)
	{
		if (((player != null) ? ((IPlayer)player).InventoryManager : null) == null)
		{
			return;
		}
		ItemSlot activeHotbarSlot = ((IPlayer)player).InventoryManager.ActiveHotbarSlot;
		ItemStack val = ((activeHotbarSlot != null) ? activeHotbarSlot.Itemstack : null);
		if (!IsBillet(val) || GetStage(val) != 4)
		{
			return;
		}
		string text = (msg?.Name ?? "").Trim();
		if (text.Length != 0)
		{
			if (text.Length > 24)
			{
				text = text.Substring(0, 24);
			}
			val.Attributes.SetString("forgeName", text);
			ItemStack val2 = CreateWeapon((IWorldAccessor)(object)ServerApi.World, val);
			if (val2 == null)
			{
				((ICoreAPI)ServerApi).Logger.Warning("[freeforge] 取名后换武器失败：金属={0}", new object[1] { AnvilFreeforge.GetMetal(val) });
				activeHotbarSlot.MarkDirty();
				return;
			}
			val2.Attributes.SetString("forgeName", text);
			activeHotbarSlot.Itemstack = val2;
			activeHotbarSlot.MarkDirty();
			Tell((IPlayer)(object)player, Loc.L("demo-named-done", text));
			ServerApi.Network.GetChannel("freeforgeforge").SendPacket<OpenSwingPickerMessage>(new OpenSwingPickerMessage(), new IServerPlayer[1] { player });
		}
	}

	public static void SendOpenRefineUi(IServerPlayer player)
	{
		if (player != null && ServerApi != null)
		{
			ServerApi.Network.GetChannel("freeforgeforge").SendPacket<OpenRefineUiMessage>(new OpenRefineUiMessage(), new IServerPlayer[1] { player });
		}
	}

	private static void OnSwingMessage(IServerPlayer player, WeaponSwingMessage msg)
	{
		if (((player != null) ? ((IPlayer)player).InventoryManager : null) != null)
		{
			if (!SwingAnimationSets.Apply(((IPlayer)player).InventoryManager.ActiveHotbarSlot, msg?.Set, out var displayName))
			{
				Reply(player, Loc.L("err-anim-set"));
				return;
			}
			Reply(player, Loc.L("msg-anim-set", displayName));
		}
	}
}
[HarmonyPatch(typeof(CollectibleObject), "OnHeldInteractStart")]
public class PatchForgeDemoInteract
{
	private static bool Prefix(CollectibleObject __instance, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, bool firstEvent, ref EnumHandHandling handling)
	{
		if (!firstEvent)
		{
			return true;
		}
		if (!(__instance is Item))
		{
			return true;
		}
		if (!ForgeDemo.IsBillet((slot != null) ? slot.Itemstack : null))
		{
			return true;
		}
		if (!(byEntity is EntityPlayer))
		{
			return true;
		}
		IWorldAccessor world = ((Entity)byEntity).World;
		ICoreAPI val = ((world != null) ? world.Api : null);
		if (val == null)
		{
			return true;
		}
		if (ForgeDemo.OnInteractStart(val, slot, byEntity, blockSel))
		{
			handling = (EnumHandHandling)4;
			return false;
		}
		return true;
	}
}
[HarmonyPatch(typeof(CollectibleObject), "OnHeldInteractStep")]
public class PatchForgeDemoInteractStep
{
	private static bool Prefix(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, ref bool __result)
	{
		ItemStack val = ((slot != null) ? slot.Itemstack : null);
		if (!ForgeDemo.IsBillet(val))
		{
			return true;
		}
		if (val.Attributes.GetInt("forgeQuenchArmed", 0) <= 0)
		{
			return true;
		}
		object obj;
		if (byEntity == null)
		{
			obj = null;
		}
		else
		{
			IWorldAccessor world = ((Entity)byEntity).World;
			obj = ((world != null) ? world.Api : null);
		}
		if (obj == null)
		{
			obj = ForgeDemo.Api;
		}
		ICoreAPI val2 = (ICoreAPI)obj;
		if (val2 == null)
		{
			return true;
		}
		ICoolingMedium val3 = ForgeDemo.FindCoolingMedium(val2, blockSel, out var found);
		if (val3 == null)
		{
			return true;
		}
		ForgeDemo.CoolOneStep(val2, slot, found, val3, 0.02f);
		__result = true;
		return false;
	}
}
public static class ForgeDemoBlockHooks
{
	public static bool TryIntercept(Block block, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref bool result)
	{
		//IL_006a: Unknown result type (might be due to invalid IL or missing references)
		if (((byPlayer != null) ? byPlayer.InventoryManager : null) == null)
		{
			return true;
		}
		ItemSlot activeHotbarSlot = byPlayer.InventoryManager.ActiveHotbarSlot;
		if (!ForgeDemo.IsBillet((activeHotbarSlot != null) ? activeHotbarSlot.Itemstack : null))
		{
			return true;
		}
		if (block == null)
		{
			return true;
		}
		if (!ForgeDemo.IsGrindingWheel(block) && !ForgeDemo.IsWaterBlock(block))
		{
			return true;
		}
		ICoreAPI val = ((world != null) ? world.Api : null);
		if (val == null)
		{
			return true;
		}
		EntityAgent entity = (EntityAgent)(object)byPlayer.Entity;
		if (entity == null)
		{
			return true;
		}
		BlockSelection val2 = blockSel ?? new BlockSelection();
		if (val2.Block == null)
		{
			val2.Block = block;
		}
		result = ForgeDemo.OnInteractStart(val, byPlayer.InventoryManager.ActiveHotbarSlot, entity, val2);
		return !result;
	}
}
[HarmonyPatch(typeof(Block), "OnBlockInteractStart")]
public class PatchForgeDemoBlockInteract
{
	private static bool Prefix(Block __instance, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref bool __result)
	{
		return ForgeDemoBlockHooks.TryIntercept(__instance, world, byPlayer, blockSel, ref __result);
	}
}
[HarmonyPatch(typeof(BlockAxleAttachment), "OnBlockInteractStart")]
public class PatchForgeDemoAxleAttachmentInteract
{
	private static bool Prefix(BlockAxleAttachment __instance, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref bool __result)
	{
		return ForgeDemoBlockHooks.TryIntercept((Block)(object)__instance, world, byPlayer, blockSel, ref __result);
	}
}
[HarmonyPatch(typeof(BlockGrindingWheelAssembly), "OnBlockInteractStart")]
public class PatchForgeDemoWheelAssemblyInteract
{
	private static bool Prefix(BlockGrindingWheelAssembly __instance, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref bool __result)
	{
		return ForgeDemoBlockHooks.TryIntercept((Block)(object)__instance, world, byPlayer, blockSel, ref __result);
	}
}
[ProtoContract]
public class WeaponNameMessage : INetworkMessage
{
	[ProtoMember(1)]
	public string Name { get; set; }
}
[ProtoContract]
public class RefineSyncMessage : INetworkMessage
{
	[ProtoMember(1)]
	public byte[] Data { get; set; }
}
[ProtoContract]
public class RefineStrokeMessage : INetworkMessage
{
	[ProtoMember(1)]
	public int[] Xs { get; set; }

	[ProtoMember(2)]
	public int[] Zs { get; set; }

	[ProtoMember(3)]
	public int KeepX { get; set; }

	[ProtoMember(4)]
	public int KeepZ { get; set; }

	[ProtoMember(5)]
	public long ExpectHash { get; set; }

	[ProtoMember(6)]
	public bool Closed { get; set; }

	[ProtoMember(7)]
	public bool Brush { get; set; }

	[ProtoMember(8)]
	public bool Line { get; set; }

	[ProtoMember(9)]
	public int Side { get; set; }

	[ProtoMember(10)]
	public bool Extend { get; set; }

	[ProtoMember(11)]
	public bool Edge { get; set; }

	[ProtoMember(12)]
	public bool ClearEdge { get; set; }
}
[ProtoContract]
public class WeaponSwingMessage : INetworkMessage
{
	[ProtoMember(1)]
	public string Set { get; set; }
}
[ProtoContract]
public class OpenSwingPickerMessage : INetworkMessage
{
}
[ProtoContract]
public class OpenThinPickerMessage : INetworkMessage
{
	[ProtoMember(1)]
	public float Current { get; set; }
}
[ProtoContract]
public class WeaponThinMessage : INetworkMessage
{
	[ProtoMember(1)]
	public float Thin { get; set; }
}
[ProtoContract]
public class WeaponSectionMessage : INetworkMessage
{
	[ProtoMember(1)]
	public float[] Data { get; set; }
}
[ProtoContract]
public class OpenRefineUiMessage : INetworkMessage
{
}
public class ForgeDemoClientMod : ModSystem
{
	public const string RefineHotkeyCode = "freeforge-refine";

	public override void StartClientSide(ICoreClientAPI api)
	{
		//IL_0159: Unknown result type (might be due to invalid IL or missing references)
		//IL_0163: Expected Obj, but got Unknown
		ForgeDemo.Api = (ICoreAPI)(object)api;
		ItemForgedWeapon.ClientApi = api;
		api.Network.RegisterChannel("freeforgeforge").RegisterMessageType(typeof(WeaponNameMessage)).RegisterMessageType(typeof(WeaponPoseMessage))
			.RegisterMessageType(typeof(WeaponPoseAdjustMessage))
			.RegisterMessageType(typeof(RefineSyncMessage))
			.RegisterMessageType(typeof(RefineStrokeMessage))
			.RegisterMessageType(typeof(WeaponSwingMessage))
			.RegisterMessageType(typeof(OpenSwingPickerMessage))
			.RegisterMessageType(typeof(WeaponThinMessage))
			.RegisterMessageType(typeof(OpenThinPickerMessage))
			.RegisterMessageType(typeof(WeaponSectionMessage))
			.RegisterMessageType(typeof(OpenRefineUiMessage))
			.SetMessageHandler<WeaponPoseMessage>((NetworkServerMessageHandler<WeaponPoseMessage>)((WeaponPoseMessage msg) =>
			{
				WeaponPose.OnMessage(api, msg);
			}))
			.SetMessageHandler<RefineSyncMessage>((NetworkServerMessageHandler<RefineSyncMessage>)((RefineSyncMessage msg) =>
			{
				OnRefineSync(api, msg);
			}))
			.SetMessageHandler<OpenSwingPickerMessage>((NetworkServerMessageHandler<OpenSwingPickerMessage>)((OpenSwingPickerMessage msg) =>
			{
				ForgeDemoClient.OpenSwingPicker(api);
			}))
			.SetMessageHandler<OpenRefineUiMessage>((NetworkServerMessageHandler<OpenRefineUiMessage>)((OpenRefineUiMessage msg) =>
			{
				ForgeDemoClient.OpenRefineUi(api);
			}))
			.SetMessageHandler<OpenThinPickerMessage>((NetworkServerMessageHandler<OpenThinPickerMessage>)((OpenThinPickerMessage msg) =>
			{
				ForgeDemoClient.OpenThinPicker(api, msg?.Current ?? 1f);
			}));
		((ICoreAPI)api).ChatCommands.Create("refineui").WithDescription("打开精修面板（手持胚料时）").HandleWith((OnCommandDelegate)((TextCommandCallingArgs _) =>
		{
			ForgeDemoClient.OpenRefineUi(api);
			return TextCommandResult.Success("", (object)null);
		}));
		RegisterRefineHotkey(api);
		WeaponPose.Load(api);
		api.Event.LevelFinalize += () =>
		{
			WeaponPose.Load(api);
			WeaponPose.Apply(api);
			if (WeaponPose.Cfg.TongCustom)
			{
				WeaponPose.ApplyTongToAll(api);
			}
		};
		WeaponPoseClient.Hook(api);
	}

	private static void RegisterRefineHotkey(ICoreClientAPI api)
	{
		api.Input.RegisterHotKey("freeforge-refine", Loc.L("ui-refine-title"), (GlKeys)129, (HotkeyType)2, false, false, false);
		api.Input.SetHotKeyHandler("freeforge-refine", (ActionConsumable<KeyCombination>)((KeyCombination _) =>
		{
			ForgeDemoClient.OpenRefineUi(api);
			return true;
		}));
	}

	private static void OnRefineSync(ICoreClientAPI api, RefineSyncMessage msg)
	{
		try
		{
			IClientWorldAccessor world = api.World;
			IPlayer val = (IPlayer)(object)((world != null) ? world.Player : null);
			if (((val != null) ? val.InventoryManager : null) == null || msg?.Data == null)
			{
				return;
			}
			EntityPlayer entity = val.Entity;
			ItemSlot val2 = ((entity != null) ? ((EntityAgent)entity).RightHandItemSlot : null);
			ItemSlot activeHotbarSlot = val.InventoryManager.ActiveHotbarSlot;
			ItemSlot[] array = new ItemSlot[2] { val2, activeHotbarSlot };
			foreach (ItemSlot val3 in array)
			{
				if (((val3 != null) ? val3.Itemstack : null) != null)
				{
					val3.Itemstack.Attributes = (ITreeAttribute)(object)TreeAttribute.CreateFromBytes((ReadOnlySpan<byte>)msg.Data.AsSpan());
					val3.MarkDirty();
				}
			}
			if (ForgeDemoClient.ConsumeRefineReopen())
			{
				ForgeDemoClient.ReopenRefine(api);
			}
		}
		catch (Exception ex)
		{
			((ICoreAPI)api).Logger.Warning("[freeforge] 精修同步失败: " + ex.Message);
		}
	}
}
public static class ForgeDemoClient
{
	private static GuiDialogWeaponName currentDialog;

	private static GuiDialogRefine refineDialog;

	private static GuiDialogSwingPick swingDialog;

	private static int swingOpenRetry;

	private static GuiDialogThinPick thinDialog;

	private static int thinOpenRetry;

	private static bool reopenRefine;

	public static void RequestRefineReopen()
	{
		reopenRefine = true;
	}

	public static bool ConsumeRefineReopen()
	{
		bool result = reopenRefine;
		reopenRefine = false;
		return result;
	}

	public static void ReopenRefine(ICoreClientAPI capi)
	{
		try
		{
			if (refineDialog != null && ((GuiDialog)refineDialog).IsOpened())
			{
				((GuiDialog)refineDialog).TryClose();
			}
			refineDialog = null;
			((IEventAPI)capi.Event).RegisterCallback((Action<float>)((float dt) =>
			{
				OpenRefineUi(capi);
			}), 60);
		}
		catch (Exception ex)
		{
			((ICoreAPI)capi).Logger.Warning("[freeforge] 精修面板重开失败: " + ex.Message);
		}
	}

	public static void OpenRefineUi(ICoreClientAPI capi)
	{
		IClientWorldAccessor world = capi.World;
		object obj;
		if (world == null)
		{
			obj = null;
		}
		else
		{
			IClientPlayer player = world.Player;
			if (player == null)
			{
				obj = null;
			}
			else
			{
				IPlayerInventoryManager inventoryManager = ((IPlayer)player).InventoryManager;
				if (inventoryManager == null)
				{
					obj = null;
				}
				else
				{
					ItemSlot activeHotbarSlot = inventoryManager.ActiveHotbarSlot;
					obj = ((activeHotbarSlot != null) ? activeHotbarSlot.Itemstack : null);
				}
			}
		}
		ItemStack val = (ItemStack)obj;
		if (val == null || !WeaponMeshBuilder.IsBillet(val))
		{
			capi.ShowChatMessage(Loc.L("err-refine-billet"));
		}
		else if (WeaponMeshBuilder.VoxelsOf(val) == null)
		{
			capi.ShowChatMessage(Loc.L("err-refine-novoxels"));
		}
		else if (ForgeDemo.GetStage(val) > 2)
		{
			capi.ShowChatMessage(Loc.L("err-refine-stage"));
		}
		else if (val.Collectible.GetTemperature((IWorldAccessor)(object)capi.World, val) > 40f)
		{
			capi.ShowChatMessage(Loc.L("err-refine-hot", val.Collectible.GetTemperature((IWorldAccessor)(object)capi.World, val), 40f));
		}
		else if (refineDialog == null || !((GuiDialog)refineDialog).IsOpened())
		{
			try
			{
				refineDialog = new GuiDialogRefine(capi, val);
				((GuiDialog)refineDialog).TryOpen();
				refineDialog.RefreshStat();
			}
			catch (Exception ex)
			{
				((ICoreAPI)capi).Logger.Warning("[freeforge] 精修面板打开失败: " + ex);
				capi.ShowChatMessage("精修面板打开失败：" + ex.Message);
			}
		}
	}

	public static void OpenNamingDialog(ICoreClientAPI capi, string initial)
	{
		if (currentDialog == null || !((GuiDialog)currentDialog).IsOpened())
		{
			currentDialog = new GuiDialogWeaponName(capi, initial, (string name) =>
			{
				capi.Network.GetChannel("freeforgeforge").SendPacket<WeaponNameMessage>(new WeaponNameMessage
				{
					Name = name
				});
			});
			((GuiDialog)currentDialog).TryOpen();
		}
	}

	public static void OpenSwingPicker(ICoreClientAPI capi)
	{
		swingOpenRetry = 6;
		TryOpenSwingPicker(capi);
	}

	private static void TryOpenSwingPicker(ICoreClientAPI capi)
	{
		IClientWorldAccessor world = capi.World;
		object obj;
		if (world == null)
		{
			obj = null;
		}
		else
		{
			IClientPlayer player = world.Player;
			if (player == null)
			{
				obj = null;
			}
			else
			{
				IPlayerInventoryManager inventoryManager = ((IPlayer)player).InventoryManager;
				if (inventoryManager == null)
				{
					obj = null;
				}
				else
				{
					ItemSlot activeHotbarSlot = inventoryManager.ActiveHotbarSlot;
					obj = ((activeHotbarSlot != null) ? activeHotbarSlot.Itemstack : null);
				}
			}
		}
		ItemStack val = (ItemStack)obj;
		if (((val != null) ? val.Collectible : null) == null || !(val.Collectible is ItemForgedWeapon))
		{
			if (swingOpenRetry-- > 0)
			{
				((IEventAPI)capi.Event).RegisterCallback((Action<float>)((float dt) =>
				{
					TryOpenSwingPicker(capi);
				}), 150);
			}
			else
			{
				capi.ShowChatMessage(Loc.L("err-hold-weapon"));
			}
		}
		else
		{
			if (swingDialog != null && ((GuiDialog)swingDialog).IsOpened())
			{
				return;
			}
			try
			{
				swingDialog = new GuiDialogSwingPick(capi, val, (string id) =>
				{
					capi.Network.GetChannel("freeforgeforge").SendPacket<WeaponSwingMessage>(new WeaponSwingMessage
					{
						Set = id
					});
				});
				((GuiDialog)swingDialog).TryOpen();
			}
			catch (Exception ex)
			{
				((ICoreAPI)capi).Logger.Warning("[freeforge] 动作选择框打开失败: " + ex);
				capi.ShowChatMessage("动作选择框打开失败：" + ex.Message);
			}
		}
	}

	public static void OpenThinPicker(ICoreClientAPI capi, float current)
	{
		thinOpenRetry = 6;
		TryOpenThinPicker(capi, current);
	}

	private static void TryOpenThinPicker(ICoreClientAPI capi, float current)
	{
		IClientWorldAccessor world = capi.World;
		object obj;
		if (world == null)
		{
			obj = null;
		}
		else
		{
			IClientPlayer player = world.Player;
			if (player == null)
			{
				obj = null;
			}
			else
			{
				IPlayerInventoryManager inventoryManager = ((IPlayer)player).InventoryManager;
				if (inventoryManager == null)
				{
					obj = null;
				}
				else
				{
					ItemSlot activeHotbarSlot = inventoryManager.ActiveHotbarSlot;
					obj = ((activeHotbarSlot != null) ? activeHotbarSlot.Itemstack : null);
				}
			}
		}
		ItemStack val = (ItemStack)obj;
		if (((val != null) ? val.Collectible : null) == null || !ForgeDemo.IsBillet(val))
		{
			if (thinOpenRetry-- > 0)
			{
				((IEventAPI)capi.Event).RegisterCallback((Action<float>)((float dt) =>
				{
					TryOpenThinPicker(capi, current);
				}), 150);
			}
			else
			{
				capi.ShowChatMessage(Loc.L("err-thin-billet"));
			}
		}
		else
		{
			if (thinDialog != null && ((GuiDialog)thinDialog).IsOpened())
			{
				return;
			}
			try
			{
				thinDialog = new GuiDialogThinPick(capi, current, (float thin) =>
				{
					capi.Network.GetChannel("freeforgeforge").SendPacket<WeaponThinMessage>(new WeaponThinMessage
					{
						Thin = thin
					});
				});
				((GuiDialog)thinDialog).TryOpen();
			}
			catch (Exception ex)
			{
				((ICoreAPI)capi).Logger.Warning("[freeforge] 敲薄选择框打开失败: " + ex);
			}
		}
	}
}
public class GuiDialogWeaponName : GuiDialog
{
	private readonly Action<string> onConfirm;

	private string typed = "";

	public override string ToggleKeyCombinationCode => null;

	public GuiDialogWeaponName(ICoreClientAPI capi, string initial, Action<string> onConfirm)
		: base(capi)
	{
		//IL_0135: Unknown result type (might be due to invalid IL or missing references)
		//IL_016a: Expected Obj, but got Unknown
		//IL_0180: Unknown result type (might be due to invalid IL or missing references)
		//IL_01b5: Expected Obj, but got Unknown
		this.onConfirm = onConfirm;
		typed = initial ?? "";
		ElementBounds val = ElementStdBounds.DialogBackground().WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);
		((GuiDialog)this).SingleComposer = GuiComposerHelpers.AddButton(GuiComposerHelpers.AddButton(GuiComposerHelpers.AddTextInput(GuiComposerHelpers.AddStaticText(GuiComposerHelpers.AddDialogTitleBar(GuiComposerHelpers.AddShadedDialogBG(capi.Gui.CreateCompo("weaponnamer", ElementStdBounds.AutosizedMainDialog.WithAlignment((EnumDialogArea)6)), val, true, 5.0, 0.75f), Loc.L("ui-name-title"), (Action)OnTitleBarCloseClicked, (CairoFont)null, (ElementBounds)null, (string)null).BeginChildElements(val), Loc.L("ui-name-hint"), CairoFont.WhiteSmallText(), ElementBounds.Fixed(0.0, 30.0, 340.0, 20.0), (string)null), ElementBounds.Fixed(0.0, 56.0, 340.0, 30.0), (Action<string>)OnTextChanged, CairoFont.TextInput(), "nameField"), Loc.L("btn-ok"), (ActionConsumable)OnOkClicked, ElementBounds.Fixed(0.0, 94.0, 90.0, 28.0), (EnumButtonStyle)2, (string)null), Loc.L("btn-cancel"), (ActionConsumable)OnCancelClicked, ElementBounds.Fixed(96.0, 94.0, 90.0, 28.0), (EnumButtonStyle)2, (string)null).EndChildElements().Compose(true);
		GuiElementTextInput textInput = GuiComposerHelpers.GetTextInput(((GuiDialog)this).SingleComposer, "nameField");
		if (textInput != null)
		{
			textInput.SetPlaceHolderText(Loc.L("ui-name-placeholder"));
		}
	}

	private void OnTextChanged(string text)
	{
		typed = text ?? "";
	}

	private bool OnOkClicked()
	{
		string text = (typed ?? "").Trim();
		if (text.Length == 0)
		{
			return false;
		}
		if (text.Length > 24)
		{
			text = text.Substring(0, 24);
		}
		onConfirm?.Invoke(text);
		((GuiDialog)this).TryClose();
		return true;
	}

	private bool OnCancelClicked()
	{
		((GuiDialog)this).TryClose();
		return true;
	}

	private void OnTitleBarCloseClicked()
	{
		((GuiDialog)this).TryClose();
	}

	public override void OnGuiClosed()
	{
		((GuiDialog)this).OnGuiClosed();
	}
}
public enum RefineMode
{
	Cut,
	Erase,
	Edge,
	Section,
	None
}
public class GuiDialogRefine : GuiDialog
{
	private const int TopY = 30;

	private const int PanelH = 396;

	private const int CanvasX = 0;

	private const int TotalW = 936;

	private const int TabsY = 436;

	private const int TabH = 30;

	private const int TabW = 156;

	private const int TabGap = 6;

	private const int UndoX = 650;

	private const int ClearX = 746;

	private const int ApplyX = 842;

	private const int ActW = 90;

	private const int StatY = 476;

	private const int HintY = 500;

	private readonly ItemStack stack;

	private readonly long hash;

	private readonly bool shapeLocked;

	private RefineMode mode;

	private static RefineMode lastMode;

	private GuiElementRefineCanvas canvas;

	private GuiElementRefinePreview preview;

	private GuiElementRefineOverlay overlay;

	private GuiComposer compo;

	private GuiElementDynamicText statText;

	private GuiElementDynamicText hintText;

	private GuiElementDynamicText viewText;

	private GuiElementTextButton btnCut;

	private GuiElementTextButton btnErase;

	private GuiElementTextButton btnEdge;

	private GuiElementTextButton btnSection;

	private GuiElementTextButton btnClear;

	private GuiElementTextButton btnSubmit;

	private GuiElementTextButton btnUndo;

	private string lblCut;

	private string lblErase;

	private string lblEdge;

	private string lblSection;

	private string lastCutText;

	private string lastEraseText;

	private string lastEdgeText;

	private string lastSectionText;

	public override string ToggleKeyCombinationCode => null;

	public GuiDialogRefine(ICoreClientAPI capi, ItemStack stack)
		: base(capi)
	{
		//IL_03b2: Unknown result type (might be due to invalid IL or missing references)
		//IL_03bc: Expected Obj, but got Unknown
		//IL_03ee: Unknown result type (might be due to invalid IL or missing references)
		//IL_03f8: Expected Obj, but got Unknown
		//IL_0434: Unknown result type (might be due to invalid IL or missing references)
		//IL_043e: Expected Obj, but got Unknown
		//IL_0587: Unknown result type (might be due to invalid IL or missing references)
		//IL_05c0: Expected Obj, but got Unknown
		//IL_05cd: Unknown result type (might be due to invalid IL or missing references)
		//IL_0606: Expected Obj, but got Unknown
		//IL_0613: Unknown result type (might be due to invalid IL or missing references)
		//IL_064c: Expected Obj, but got Unknown
		//IL_0659: Unknown result type (might be due to invalid IL or missing references)
		//IL_0692: Expected Obj, but got Unknown
		//IL_06a8: Unknown result type (might be due to invalid IL or missing references)
		//IL_06e1: Expected Obj, but got Unknown
		//IL_06f7: Unknown result type (might be due to invalid IL or missing references)
		//IL_0730: Expected Obj, but got Unknown
		//IL_0746: Unknown result type (might be due to invalid IL or missing references)
		//IL_077f: Expected Obj, but got Unknown
		this.stack = stack;
		shapeLocked = ForgeDemo.GetStage(stack) >= 2;
		if (shapeLocked)
		{
			mode = RefineMode.Edge;
		}
		else if (lastMode != RefineMode.None)
		{
			mode = lastMode;
		}
		GuiElementRefineCanvas.BindOwner(stack);
		byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
		int flip = ((stack.Attributes != null) ? stack.Attributes.GetInt("forgeFlip", 0) : 0);
		WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels, flip, WeaponMeshBuilder.SizeFor(stack));
		if (!p.Valid)
		{
			throw new InvalidOperationException(Loc.L("err-refine-novoxels"));
		}
		int num = p.Len * 4;
		int num2 = p.Wid * 4;
		int len = p.Len;
		int wid = p.Wid;
		int[] array = new int[len * wid];
		int[] array2 = new int[len * wid];
		int num3 = int.MaxValue;
		int num4 = -1;
		for (int i = 0; i < wid; i++)
		{
			for (int j = 0; j < len; j++)
			{
				int num5 = -1;
				int num6 = -1;
				for (int k = 0; k < p.DimY; k++)
				{
					if (p.Voxels[j, k, i] != 0)
					{
						if (num5 < 0)
						{
							num5 = k;
						}
						num6 = k;
					}
				}
				array[i * len + j] = num5;
				array2[i * len + j] = num6;
				if (num5 >= 0)
				{
					if (num5 < num3)
					{
						num3 = num5;
					}
					if (num6 > num4)
					{
						num4 = num6;
					}
				}
			}
		}
		if (num3 == int.MaxValue)
		{
			num3 = 0;
			num4 = 0;
		}
		int thkSub = Math.Max(1, (num4 - num3 + 1) * 4);
		bool[] array3 = new bool[num * num2];
		WeaponGeometry.Mask2D mask2D = WeaponGeometry.Mask2D.FromPacked(p);
		WeaponGeometry.Mask2D mask2D2 = WeaponRefine.LoadMask(stack, voxels, p);
		if (mask2D2 != null)
		{
			for (int l = 0; l < num2; l++)
			{
				for (int m = 0; m < num; m++)
				{
					if (!mask2D2.Get(m, l))
					{
						mask2D.Set(m, l, v: false);
					}
				}
			}
		}
		for (int n = 0; n < num2; n++)
		{
			for (int num7 = 0; num7 < num; num7++)
			{
				array3[n * num + num7] = mask2D.Get(num7, n);
			}
		}
		bool[] array4 = new bool[array3.Length];
		Array.Copy(array3, array4, array3.Length);
		List<WeaponRefine.CutRec> list = WeaponRefine.LoadCuts(stack);
		if (list != null && list.Count > 0)
		{
			for (int num8 = 0; num8 < num2; num8++)
			{
				for (int num9 = 0; num9 < num; num9++)
				{
					int num10 = num8 * num + num9;
					if (!array3[num10])
					{
						continue;
					}
					for (int num11 = 0; num11 < list.Count; num11++)
					{
						if (WeaponRefine.CutSignedDist(list[num11], (float)num9 + 0.5f, (float)num8 + 0.5f) <= 0f)
						{
							array3[num10] = false;
							break;
						}
					}
				}
			}
			WeaponRefine.CullIslands(array3, num, num2);
		}
		hash = WeaponMeshBuilder.Hash(voxels);
		CairoFont val = CairoFont.WhiteSmallText();
		canvas = new GuiElementRefineCanvas(capi, ElementBounds.Fixed(0.0, 30.0, 936.0, 396.0), num, num2, array4, array3, list, WeaponRefine.LoadEdges(stack, voxels, p), WeaponSections.Load(stack), array, array2, len, wid, num3, thkSub);
		preview = new GuiElementRefinePreview(capi, ElementBounds.Fixed(0.0, 30.0, 936.0, 396.0), canvas);
		statText = new GuiElementDynamicText(capi, " ", val, ElementBounds.Fixed(0.0, 476.0, 936.0, 22.0));
		hintText = new GuiElementDynamicText(capi, " ", val, ElementBounds.Fixed(0.0, 500.0, 936.0, 22.0));
		viewText = new GuiElementDynamicText(capi, Loc.L("ui-refine-hint-view"), val, ElementBounds.Fixed(0.0, 522.0, 936.0, 22.0));
		lblCut = Loc.L("ui-refine-mode-line");
		lblErase = Loc.L("ui-refine-mode-erase");
		lblEdge = Loc.L("ui-refine-mode-edge");
		lblSection = Loc.L("ui-refine-mode-section");
		overlay = new GuiElementRefineOverlay(capi, ElementBounds.Fixed(0.0, 436.0, 936.0, 30.0), 4);
		ElementBounds val2 = ElementStdBounds.DialogBackground().WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);
		compo = GuiComposerHelpers.AddSmallButton(GuiComposerHelpers.AddSmallButton(GuiComposerHelpers.AddSmallButton(GuiComposerHelpers.AddSmallButton(GuiComposerHelpers.AddSmallButton(GuiComposerHelpers.AddSmallButton(GuiComposerHelpers.AddSmallButton(GuiComposerHelpers.AddDialogTitleBar(GuiComposerHelpers.AddShadedDialogBG(capi.Gui.CreateCompo("refineui", ElementStdBounds.AutosizedMainDialog.WithAlignment((EnumDialogArea)6)), val2, true, 5.0, 0.75f), Loc.L("ui-refine-title"), (Action)OnTitleBarClose, (CairoFont)null, (ElementBounds)null, (string)null).BeginChildElements(val2).AddInteractiveElement((GuiElement)(object)preview, "preview")
			.AddInteractiveElement((GuiElement)(object)statText, "statText")
			.AddInteractiveElement((GuiElement)(object)hintText, "hintText")
			.AddInteractiveElement((GuiElement)(object)viewText, "viewText"), lblCut, (ActionConsumable)(() => SetMode(RefineMode.Cut)), ElementBounds.Fixed(0.0, 436.0, 156.0, 30.0), (EnumButtonStyle)2, "btnCut"), lblErase, (ActionConsumable)(() => SetMode(RefineMode.Erase)), ElementBounds.Fixed(162.0, 436.0, 156.0, 30.0), (EnumButtonStyle)2, "btnErase"), lblEdge, (ActionConsumable)(() => SetMode(RefineMode.Edge)), ElementBounds.Fixed(324.0, 436.0, 156.0, 30.0), (EnumButtonStyle)2, "btnEdge"), lblSection, (ActionConsumable)(() => SetMode(RefineMode.Section)), ElementBounds.Fixed(486.0, 436.0, 156.0, 30.0), (EnumButtonStyle)2, "btnSection"), Loc.L("ui-refine-undo"), (ActionConsumable)OnUndoButton, ElementBounds.Fixed(650.0, 436.0, 90.0, 30.0), (EnumButtonStyle)2, "btnUndo"), Loc.L("ui-refine-clear"), (ActionConsumable)OnClearCurrent, ElementBounds.Fixed(746.0, 436.0, 90.0, 30.0), (EnumButtonStyle)2, "btnClear"), Loc.L("ui-refine-apply"), (ActionConsumable)OnApplyButton, ElementBounds.Fixed(842.0, 436.0, 90.0, 30.0), (EnumButtonStyle)2, "btnSubmit").AddInteractiveElement((GuiElement)(object)overlay, "overlay").EndChildElements()
			.Compose(true);
		try
		{
			GuiElement element = compo.GetElement("btnCut");
			btnCut = (GuiElementTextButton)(object)((element is GuiElementTextButton) ? element : null);
			GuiElement element2 = compo.GetElement("btnErase");
			btnErase = (GuiElementTextButton)(object)((element2 is GuiElementTextButton) ? element2 : null);
			GuiElement element3 = compo.GetElement("btnEdge");
			btnEdge = (GuiElementTextButton)(object)((element3 is GuiElementTextButton) ? element3 : null);
			GuiElement element4 = compo.GetElement("btnSection");
			btnSection = (GuiElementTextButton)(object)((element4 is GuiElementTextButton) ? element4 : null);
			GuiElement element5 = compo.GetElement("btnClear");
			btnClear = (GuiElementTextButton)(object)((element5 is GuiElementTextButton) ? element5 : null);
			GuiElement element6 = compo.GetElement("btnUndo");
			btnUndo = (GuiElementTextButton)(object)((element6 is GuiElementTextButton) ? element6 : null);
			GuiElement element7 = compo.GetElement("btnSubmit");
			btnSubmit = (GuiElementTextButton)(object)((element7 is GuiElementTextButton) ? element7 : null);
			overlay.Tabs = new GuiElementTextButton[4] { btnCut, btnErase, btnEdge, btnSection };
		}
		catch (Exception ex)
		{
			((ICoreAPI)capi).Logger.Warning("[freeforge] 面板按钮引用失败（选中反馈改为纯绘制，不影响使用）: " + ex.Message);
		}
		((GuiDialog)this).SingleComposer = compo;
		try
		{
			statText.SetNewText(" ", false, false, false);
			hintText.SetNewText(" ", false, false, false);
			viewText.SetNewText(Loc.L("ui-refine-hint-view"), false, false, false);
		}
		catch (Exception ex2)
		{
			((ICoreAPI)capi).Logger.Debug("[freeforge] 状态文本初始化: " + ex2.Message);
		}
		canvas.OnSubmit = Submit;
		if (preview != null)
		{
			preview.OnSubmit = Submit;
		}
		canvas.OnPreviewChanged = () =>
		{
			UpdateStat();
			if (preview != null)
			{
				preview.Invalidate();
			}
		};
		canvas.Mode = mode;
		preview.Mode = mode;
		RefreshModeUi();
		int num12 = 0;
		for (int num13 = 0; num13 < array3.Length; num13++)
		{
			if (array3[num13])
			{
				num12++;
			}
		}
		canvas.AllowanceSub = WeaponRefine.Allowance(stack, num12);
		canvas.BaselineSub = stack.Attributes.GetInt("ffRefineBaseSub", 0);
		if (canvas.BaselineSub <= 0)
		{
			canvas.BaselineSub = num12;
		}
	}

	public void RefreshStat()
	{
		try
		{
			UpdateStat();
		}
		catch (Exception ex)
		{
			((ICoreAPI)base.capi).Logger.Warning("[freeforge] 面板状态行刷新失败: " + ex.Message);
		}
	}

	private string ModeName()
	{
		if (mode != RefineMode.None)
		{
			if (mode != RefineMode.Edge)
			{
				if (mode != RefineMode.Erase)
				{
					if (mode != RefineMode.Section)
					{
						return lblCut;
					}
					return lblSection;
				}
				return lblErase;
			}
			return lblEdge;
		}
		return Loc.L("ui-refine-mode-none");
	}

	private void RefreshModeUi()
	{
		try
		{
			if (overlay != null)
			{
				overlay.Selected = (int)mode;
				overlay.Disabled[0] = shapeLocked;
				overlay.Disabled[1] = shapeLocked;
				overlay.Disabled[2] = false;
				overlay.Disabled[3] = shapeLocked;
			}
			SetTabText(ref btnCut, ref lastCutText, lblCut, on: false, !shapeLocked);
			SetTabText(ref btnErase, ref lastEraseText, lblErase, on: false, !shapeLocked);
			SetTabText(ref btnEdge, ref lastEdgeText, lblEdge, on: false, enabled: true);
			SetTabText(ref btnSection, ref lastSectionText, lblSection, on: false, !shapeLocked);
			if (btnClear != null)
			{
				bool enabled = mode != RefineMode.None && ((mode != RefineMode.Edge) ? ((mode == RefineMode.Section) ? (canvas.SectionCount > 0) : ((mode == RefineMode.Erase) ? (canvas.EraseCount > 0) : canvas.HasLine)) : (canvas.EdgeCount > 0 || canvas.EdgePaintCount > 0));
				((GuiElementControl)btnClear).Enabled = enabled;
			}
			if (btnSubmit != null)
			{
				((GuiElementControl)btnSubmit).Enabled = mode != RefineMode.None;
			}
			if (btnUndo != null)
			{
				((GuiElementControl)btnUndo).Enabled = canvas.CanUndoNow;
			}
		}
		catch (Exception ex)
		{
			((ICoreAPI)base.capi).Logger.Debug("[freeforge] 模式按钮刷新: " + ex.Message);
		}
	}

	private static void SetTabText(ref GuiElementTextButton btn, ref string last, string label, bool on, bool enabled)
	{
		if (btn != null)
		{
			((GuiElementControl)btn).Enabled = enabled;
			string text = (on ? "● " : "") + label;
			if (!(text == last))
			{
				last = text;
				btn.Text = text;
			}
		}
	}

	private bool SetMode(RefineMode m)
	{
		if (shapeLocked && m != RefineMode.Edge)
		{
			base.capi.TriggerIngameError((object)this, "err-refine-stage", Loc.L("err-refine-stage"));
			return true;
		}
		if (mode == m)
		{
			m = RefineMode.None;
		}
		mode = m;
		lastMode = m;
		canvas.Mode = m;
		preview.Mode = m;
		if (m != RefineMode.Section)
		{
			canvas.Select(null);
		}
		canvas.ClearPoints();
		canvas.ClearEdgePaint();
		RefreshModeUi();
		UpdateStat();
		return true;
	}

	private bool OnApplyButton()
	{
		Submit();
		return true;
	}

	private bool OnUndoButton()
	{
		canvas.UndoSection();
		RefreshModeUi();
		UpdateStat();
		return true;
	}

	private bool OnClearCurrent()
	{
		if (mode == RefineMode.None)
		{
			return true;
		}
		if (mode == RefineMode.Edge)
		{
			return OnClearEdge();
		}
		if (mode == RefineMode.Section)
		{
			return OnClearSection();
		}
		if (mode == RefineMode.Erase)
		{
			canvas.PushUndo();
			canvas.ClearErase();
			RefreshModeUi();
			UpdateStat();
			return true;
		}
		canvas.PushUndo();
		canvas.ClearPoints();
		RefreshModeUi();
		UpdateStat();
		return true;
	}

	private bool OnClearEdge()
	{
		base.capi.Network.GetChannel("freeforgeforge").SendPacket<RefineStrokeMessage>(new RefineStrokeMessage
		{
			Xs = new int[0],
			Zs = new int[0],
			ExpectHash = hash,
			ClearEdge = true
		});
		canvas.ClearEdges();
		canvas.ClearEdgePaint();
		RefreshModeUi();
		UpdateStat();
		return true;
	}

	private bool OnClearSection()
	{
		canvas.ClearSections();
		base.capi.Network.GetChannel("freeforgeforge").SendPacket<WeaponSectionMessage>(new WeaponSectionMessage
		{
			Data = new float[0]
		});
		RefreshModeUi();
		UpdateStat();
		return true;
	}

	private void UpdateStat()
	{
		try
		{
			if (statText == null || !((GuiDialog)this).IsOpened())
			{
				return;
			}
			int baselineSub = Math.Max(1, canvas.BaselineSub);
			string text;
			if (mode == RefineMode.None)
			{
				text = Loc.L("ui-refine-stat-nomode");
			}
			else if (mode != RefineMode.Section)
			{
				if (mode == RefineMode.Edge)
				{
					text = ((canvas.EdgePaintCount > 0) ? Loc.L("ui-refine-stat-edge-paint", canvas.EdgePaintCount, canvas.EdgeCount, (canvas.EdgeLenTotalSub / 4f).ToString("0.#")) : Loc.L("ui-refine-stat-edge", canvas.EdgeCount, (canvas.EdgeLenTotalSub / 4f).ToString("0.#")));
				}
				else if (mode == RefineMode.Erase)
				{
					text = Loc.L("ui-refine-stat-erase", WeaponRefine.PercentRemain(canvas.EraseCount, baselineSub), WeaponRefine.PercentRemain(canvas.AllowanceSub, baselineSub));
				}
				else if (canvas.HasLine)
				{
					text = ((canvas.RemovedCount <= canvas.AllowanceSub) ? Loc.L("ui-refine-stat", WeaponRefine.PercentRemain(canvas.RemovedCount, baselineSub), WeaponRefine.PercentRemain(canvas.AllowanceSub, baselineSub), canvas.SideName()) : Loc.L("ui-refine-stat-over", WeaponRefine.PercentRemain(canvas.RemovedCount, baselineSub), WeaponRefine.PercentRemain(canvas.AllowanceSub, baselineSub), canvas.SideName()));
				}
				else
				{
					text = Loc.L("ui-refine-stat-none", canvas.SideName());
				}
			}
			else
			{
				WeaponSections.Sec selectedSection = canvas.SelectedSection;
				text = ((selectedSection != null) ? Loc.L("ui-refine-stat-section-sel", canvas.SectionCount, (int)Math.Round(selectedSection.Angle)) : Loc.L("ui-refine-stat-section", canvas.SectionCount, canvas.SectionMaxAngle()));
				if (!string.IsNullOrEmpty(canvas.DragInfo))
				{
					text = text + "    " + canvas.DragInfo;
				}
			}
			statText.SetNewText(Loc.L("ui-refine-stat-head", ModeName(), text), false, false, false);
			if (hintText != null)
			{
				string text2;
				if (mode == RefineMode.None)
				{
					text2 = Loc.L("ui-refine-hint-none");
				}
				else if (mode == RefineMode.Edge)
				{
					text2 = Loc.L("ui-refine-hint-edge");
				}
				else if (mode == RefineMode.Erase)
				{
					text2 = Loc.L("ui-refine-hint-erase");
				}
				else
				{
					text2 = ((mode == RefineMode.Section) ? Loc.L("ui-refine-hint-section") : Loc.L("ui-refine-hint-cut"));
				}
				hintText.SetNewText(text2, false, false, false);
			}
			if (viewText != null)
			{
				viewText.SetNewText(Loc.L("ui-refine-hint-view"), false, false, false);
			}
		}
		catch (Exception ex)
		{
			((ICoreAPI)base.capi).Logger.Debug("[freeforge] 状态行: " + ex.Message);
		}
	}

	private void Submit()
	{
		if (mode == RefineMode.None)
		{
			return;
		}
		if (mode == RefineMode.Section)
		{
			base.capi.Network.GetChannel("freeforgeforge").SendPacket<WeaponSectionMessage>(new WeaponSectionMessage
			{
				Data = canvas.SectionData()
			});
			((GuiDialog)this).TryClose();
			return;
		}
		if (mode == RefineMode.Edge)
		{
			int[] array = canvas.EdgePaintCis();
			if (array.Length == 0)
			{
				base.capi.ShowChatMessage(Loc.L("err-refine-empty-edge"));
				return;
			}
			int[] array2 = new int[array.Length];
			int[] array3 = new int[array.Length];
			for (int i = 0; i < array.Length; i++)
			{
				array2[i] = array[i] % canvas.Gw;
				array3[i] = array[i] / canvas.Gw;
			}
			base.capi.Network.GetChannel("freeforgeforge").SendPacket<RefineStrokeMessage>(new RefineStrokeMessage
			{
				Xs = array2,
				Zs = array3,
				ExpectHash = hash,
				Edge = true,
				Brush = true
			});
			canvas.ClearEdgePaint();
			((GuiDialog)this).TryClose();
			return;
		}
		if (shapeLocked)
		{
			base.capi.TriggerIngameError((object)this, "err-refine-stage", Loc.L("err-refine-stage"));
			return;
		}
		if (mode == RefineMode.Erase)
		{
			int[] array4 = canvas.EraseCis();
			if (array4.Length == 0)
			{
				base.capi.ShowChatMessage(Loc.L("err-refine-empty-paint"));
				return;
			}
			int[] array5 = new int[array4.Length];
			int[] array6 = new int[array4.Length];
			for (int j = 0; j < array4.Length; j++)
			{
				array5[j] = array4[j] % canvas.Gw;
				array6[j] = array4[j] / canvas.Gw;
			}
			base.capi.Network.GetChannel("freeforgeforge").SendPacket<RefineStrokeMessage>(new RefineStrokeMessage
			{
				Xs = array5,
				Zs = array6,
				ExpectHash = hash,
				Brush = true,
				Line = false,
				Side = canvas.Side
			});
			((GuiDialog)this).TryClose();
			return;
		}
		if (!canvas.HasLine)
		{
			base.capi.ShowChatMessage(Loc.L("err-refine-line"));
			return;
		}
		if (canvas.RemovedCount > canvas.AllowanceSub)
		{
			base.capi.TriggerIngameError((object)this, "err-refine-limit", Loc.L("err-refine-limit", WeaponRefine.PercentRemain(canvas.AllowanceSub, Math.Max(1, canvas.BaselineSub))));
			return;
		}
		int[] xs = canvas.PointXs();
		int[] zs = canvas.PointZs();
		base.capi.Network.GetChannel("freeforgeforge").SendPacket<RefineStrokeMessage>(new RefineStrokeMessage
		{
			Xs = xs,
			Zs = zs,
			KeepX = 0,
			KeepZ = 0,
			ExpectHash = hash,
			Closed = false,
			Brush = false,
			Line = true,
			Side = canvas.Side
		});
		try
		{
			if (WeaponRefine.ApplyCut(stack, xs, zs, canvas.Side).Ok)
			{
				IClientWorldAccessor world = base.capi.World;
				if (world != null)
				{
					IClientPlayer player = world.Player;
					if (player != null)
					{
						IPlayerInventoryManager inventoryManager = ((IPlayer)player).InventoryManager;
						if (inventoryManager != null)
						{
							ItemSlot activeHotbarSlot = inventoryManager.ActiveHotbarSlot;
							if (activeHotbarSlot != null)
							{
								activeHotbarSlot.MarkDirty();
							}
						}
					}
				}
				IClientWorldAccessor world2 = base.capi.World;
				if (world2 != null)
				{
					IClientPlayer player2 = world2.Player;
					if (player2 != null)
					{
						EntityPlayer entity = ((IPlayer)player2).Entity;
						if (entity != null)
						{
							ItemSlot rightHandItemSlot = ((EntityAgent)entity).RightHandItemSlot;
							if (rightHandItemSlot != null)
							{
								rightHandItemSlot.MarkDirty();
							}
						}
					}
				}
			}
		}
		catch (Exception ex)
		{
			((ICoreAPI)base.capi).Logger.Warning("[freeforge] 本地裁切失败（等服务端同步）: " + ex.Message);
		}
		canvas.CommitCutLocal(canvas.Side);
		UpdateStat();
		if (preview != null)
		{
			preview.Invalidate();
		}
	}

	public override void OnKeyDown(KeyEvent args)
	{
		((GuiDialog)this).OnKeyDown(args);
		if (args.KeyCode == 53)
		{
			canvas.RemoveLastPoint();
			args.Handled = true;
		}
		else if (args.KeyCode == 108 && CtrlHeld())
		{
			canvas.UndoSection();
			RefreshModeUi();
			UpdateStat();
			args.Handled = true;
		}
		else if (args.KeyCode == 107 && CtrlHeld())
		{
			canvas.RedoSection();
			RefreshModeUi();
			UpdateStat();
			args.Handled = true;
		}
		else if (args.KeyCode == 50)
		{
			((GuiDialog)this).TryClose();
			args.Handled = true;
		}
	}

	private bool CtrlHeld()
	{
		try
		{
			bool[] keyboardKeyState = base.capi.Input.KeyboardKeyState;
			return keyboardKeyState[3] || keyboardKeyState[4];
		}
		catch
		{
			return false;
		}
	}

	private void OnTitleBarClose()
	{
		((GuiDialog)this).TryClose();
	}
}
public class GuiElementRefineCanvas : GuiElement
{
	public Action OnSubmit;

	public Action OnPreviewChanged;

	private readonly int gw;

	private readonly int gh;

	private readonly bool[] solid;

	private readonly bool[] raw;

	private readonly bool[] remove;

	private readonly List<WeaponRefine.CutRec> cuts;

	private readonly List<int> px = new List<int>();

	private readonly List<int> pz = new List<int>();

	private float[] curve;

	private int curX;

	private int curZ;

	private int side = 1;

	private readonly List<int> eraseCells = new List<int>();

	private readonly List<int> edgeCells = new List<int>();

	private readonly List<float[]> edges;

	public readonly int[] ColLo;

	public readonly int[] ColHi;

	public readonly int VoxGw;

	public readonly int VoxGh;

	public readonly int MinLo;

	public readonly int ThkSub;

	private float[] cover;

	private const int MaxPoints = 16;

	private readonly List<WeaponSections.Sec> sections;

	private bool selDragging;

	private bool rotDragging;

	private int selX0;

	private int selZ0;

	private int selX1;

	private int selZ1;

	private int selSpace = -1;

	private WeaponSections.Sec rotTarget;

	private float rotStartAngle;

	private float rotGrabAngle;

	private SecXform[] spaces = new SecXform[0];

	public readonly List<float[]> SecQuads = new List<float[]>();

	public const float SectionMaxDeg = 15f;

	private static readonly List<float[]> undoStack = new List<float[]>();

	private static readonly List<float[]> redoStack = new List<float[]>();

	private static ItemStack undoOwner;

	private float[] pendingUndo;

	public WeaponSections.Sec SelectedSection;

	public string DragInfo;

	private WeaponSections.Sec moveTarget;

	private float moveStartOffX;

	private float moveStartOffZ;

	private float moveOffX;

	private float moveOffZ;

	public int Gw => gw;

	public int Gh => gh;

	public List<WeaponSections.Sec> Sections => sections;

	public List<float[]> Edges => edges;

	public List<WeaponRefine.CutRec> Cuts => cuts;

	public float[] Curve => curve;

	public RefineMode Mode { get; set; }

	public bool EraseMode => Mode == RefineMode.Erase;

	public bool EdgeMode => Mode == RefineMode.Edge;

	public int EraseCount => eraseCells.Count;

	public int EdgePaintCount => edgeCells.Count;

	public int EdgeCount => edges.Count;

	public float EdgeLenTotalSub => WeaponRefine.EdgeLengthSub(edges);

	public float EdgeLenSub
	{
		get
		{
			if (curve == null || curve.Length < 4)
			{
				return 0f;
			}
			float num = 0f;
			for (int i = 0; i + 3 < curve.Length; i += 2)
			{
				num += WeaponRefine.DistPoint(curve[i], curve[i + 1], curve[i + 2], curve[i + 3]);
			}
			return num;
		}
	}

	public float[] CurvePts => curve;

	public int RemovedCount { get; private set; }

	public int AllowanceSub { get; set; }

	public int BaselineSub { get; set; } = 1;

	public int Side
	{
		get
		{
			return side;
		}
		set
		{
			side = ((value >= 0) ? 1 : (-1));
		}
	}

	public int SelSpace => selSpace;

	public int SectionCount => sections.Count;

	public bool CanUndo => undoStack.Count > 0;

	public bool CanRedo => redoStack.Count > 0;

	public bool CanUndoNow
	{
		get
		{
			if (pendingUndo == null)
			{
				return undoStack.Count > 0;
			}
			return true;
		}
	}

	public bool HasLine => px.Count >= 2;

	public int PointCount => px.Count;

	public bool IsMoving => moveTarget != null;

	public bool IsRotating => rotTarget != null;

	public float CoverAt(int i)
	{
		if (cover != null && i >= 0 && i < cover.Length)
		{
			return cover[i];
		}
		return 1f;
	}

	private void RecomputeCover()
	{
		int num = gw * gh;
		if (num <= 0)
		{
			return;
		}
		if (cover == null || cover.Length != num)
		{
			cover = new float[num];
		}
		for (int i = 0; i < num; i++)
		{
			cover[i] = 1f;
		}
		if (cuts != null && cuts.Count > 0)
		{
			for (int j = 0; j < gh; j++)
			{
				for (int k = 0; k < gw; k++)
				{
					int num2 = j * gw + k;
					for (int l = 0; l < cuts.Count; l++)
					{
						float num3 = WeaponRefine.CutSignedDist(cuts[l], (float)k + 0.5f, (float)j + 0.5f);
						if (num3 + 0.5f < cover[num2])
						{
							cover[num2] = num3 + 0.5f;
							if (cover[num2] < 0f)
							{
								cover[num2] = 0f;
							}
						}
					}
				}
			}
		}
		if (curve == null || curve.Length < 4 || px.Count < 2 || side == 0)
		{
			return;
		}
		for (int m = 0; m < gw; m++)
		{
			if (!WeaponRefine.ZAtX(curve, (float)m + 0.5f, out var z))
			{
				continue;
			}
			for (int n = 0; n < gh; n++)
			{
				int num4 = n * gw + m;
				float num5 = (float)n + 0.5f;
				float num6 = ((side > 0) ? (num5 - z) : (z - num5)) + 0.5f;
				if (num6 < 0f)
				{
					num6 = 0f;
				}
				else if (num6 > 1f)
				{
					num6 = 1f;
				}
				if (num6 < cover[num4])
				{
					cover[num4] = num6;
				}
			}
		}
	}

	public bool SolidAt(int i)
	{
		if (solid[i])
		{
			return !remove[i];
		}
		return false;
	}

	public void ClearErase()
	{
		eraseCells.Clear();
		BuildPreview();
	}

	public void ClearEdgePaint()
	{
		edgeCells.Clear();
		BuildPreview();
	}

	public void ClearPoints()
	{
		px.Clear();
		pz.Clear();
		curve = null;
		RecomputeCover();
		BuildPreview();
	}

	public void ClearEdges()
	{
		edges.Clear();
		BuildPreview();
	}

	public int[] EraseCis()
	{
		return eraseCells.ToArray();
	}

	public void CommitCutLocal(int cutSide)
	{
		if (curve != null && curve.Length >= 4)
		{
			float minX = Math.Min(curve[0], curve[curve.Length - 2]);
			float maxX = Math.Max(curve[0], curve[curve.Length - 2]);
			cuts.Add(new WeaponRefine.CutRec
			{
				Side = ((cutSide >= 0) ? 1 : (-1)),
				Extend = false,
				MinX = minX,
				MaxX = maxX,
				Pts = curve
			});
			for (int i = 0; i < gh; i++)
			{
				for (int j = 0; j < gw; j++)
				{
					int num = i * gw + j;
					if (solid[num] && WeaponRefine.CutSignedDist(cuts[cuts.Count - 1], (float)j + 0.5f, (float)i + 0.5f) <= 0f)
					{
						solid[num] = false;
					}
				}
			}
			WeaponRefine.CullIslands(solid, gw, gh);
		}
		px.Clear();
		pz.Clear();
		curve = null;
		RecomputeCover();
		BuildPreview();
	}

	public int[] EdgePaintCis()
	{
		return edgeCells.ToArray();
	}

	public string SideName()
	{
		return Loc.L((side >= 0) ? "ui-refine-side-down" : "ui-refine-side-up");
	}

	public GuiElementRefineCanvas(ICoreClientAPI capi, ElementBounds bounds, int gw, int gh, bool[] raw, bool[] solid, List<WeaponRefine.CutRec> cuts, List<float[]> edges, List<WeaponSections.Sec> sections, int[] colLo, int[] colHi, int voxGw, int voxGh, int minLo, int thkSub)
		: base(capi, bounds)
	{
		this.gw = gw;
		this.gh = gh;
		this.raw = raw;
		this.solid = solid;
		this.cuts = cuts;
		this.edges = edges ?? new List<float[]>();
		this.sections = sections ?? new List<WeaponSections.Sec>();
		RebuildSpaces();
		ColLo = colLo ?? new int[1] { -1 };
		ColHi = colHi ?? new int[1] { -1 };
		VoxGw = voxGw;
		VoxGh = voxGh;
		MinLo = minLo;
		ThkSub = thkSub;
		remove = new bool[gw * gh];
		curX = gw / 2;
		curZ = gh / 2;
		RecomputeCover();
	}

	public float TopAt(float x, float z)
	{
		int num = (int)Math.Floor(x / 4f);
		int num2 = (int)Math.Floor(z / 4f);
		if (num < 0 || num2 < 0 || num >= VoxGw || num2 >= VoxGh)
		{
			return ThkSub;
		}
		int num3 = ColHi[num2 * VoxGw + num];
		if (num3 < 0)
		{
			return ThkSub;
		}
		return (float)(num3 - MinLo + 1) * 4f;
	}

	public SecXform[] Spaces()
	{
		return spaces;
	}

	public void RebuildSpaces()
	{
		spaces = SecTree.Spaces(sections);
		if (SelectedSection != null && !sections.Contains(SelectedSection))
		{
			SelectedSection = null;
		}
	}

	public SecXform SpaceOf(WeaponSections.Sec s)
	{
		if (s == null)
		{
			return SecXform.Ident;
		}
		for (int i = 0; i < sections.Count && i < spaces.Length; i++)
		{
			if (sections[i] == s)
			{
				return spaces[i];
			}
		}
		return SecXform.Of(s);
	}

	public SecXform SpaceAt(int i)
	{
		if (i < 0 || i >= spaces.Length)
		{
			return SecXform.Ident;
		}
		return spaces[i];
	}

	public void ClearQuads()
	{
		SecQuads.Clear();
	}

	public void SetQuad(int i, float[] xs, float[] ys)
	{
		while (SecQuads.Count <= i)
		{
			SecQuads.Add(new float[8]);
		}
		float[] array = SecQuads[i];
		for (int j = 0; j < 4; j++)
		{
			array[j * 2] = xs[j];
			array[j * 2 + 1] = ys[j];
		}
	}

	public int SpaceAtScreen(float mx, float my)
	{
		int result = -1;
		int num = Math.Min(SecQuads.Count, sections.Count);
		for (int i = 0; i < num; i++)
		{
			if (InQuad(SecQuads[i], mx, my))
			{
				result = i;
			}
		}
		return result;
	}

	private static bool InQuad(float[] q, float x, float y)
	{
		bool flag = false;
		bool flag2 = false;
		for (int i = 0; i < 4; i++)
		{
			int num = (i + 1) & 3;
			float num2 = q[i * 2];
			float num3 = q[i * 2 + 1];
			float num4 = q[num * 2];
			float num5 = q[num * 2 + 1];
			float num6 = (num4 - num2) * (y - num3) - (num5 - num3) * (x - num2);
			if (num6 < 0f)
			{
				flag = true;
			}
			else if (num6 > 0f)
			{
				flag2 = true;
			}
			if (flag & flag2)
			{
				return false;
			}
		}
		return true;
	}

	public SecXform ParentSpaceOf(WeaponSections.Sec s)
	{
		if (s == null || s.Parent < 0 || s.Parent >= spaces.Length)
		{
			return SecXform.Ident;
		}
		return spaces[s.Parent];
	}

	public float SectionMaxAngle()
	{
		float num = 0f;
		for (int i = 0; i < sections.Count; i++)
		{
			if (Math.Abs(sections[i].Angle) > Math.Abs(num))
			{
				num = sections[i].Angle;
			}
		}
		return num;
	}

	public float[] SectionData()
	{
		float[] array = new float[sections.Count * 8];
		for (int i = 0; i < sections.Count; i++)
		{
			WeaponSections.Sec sec = sections[i];
			array[i * 8] = sec.X0;
			array[i * 8 + 1] = sec.X1;
			array[i * 8 + 2] = sec.Z0;
			array[i * 8 + 3] = sec.Z1;
			array[i * 8 + 4] = sec.Angle;
			array[i * 8 + 5] = sec.OffX;
			array[i * 8 + 6] = sec.OffZ;
			array[i * 8 + 7] = sec.Parent;
		}
		return array;
	}

	public void ClearSections()
	{
		if (sections.Count != 0)
		{
			PushUndo();
			sections.Clear();
			SelectedSection = null;
			RebuildSpaces();
			OnPreviewChanged?.Invoke();
		}
	}

	public static void BindOwner(ItemStack stack)
	{
		if (undoOwner != stack)
		{
			undoOwner = stack;
			undoStack.Clear();
			redoStack.Clear();
		}
	}

	private float[] Snapshot()
	{
		int count = sections.Count;
		int count2 = px.Count;
		int count3 = edgeCells.Count;
		float[] array = new float[2 + count * 8 + 1 + count2 * 2 + 1 + count3];
		int num = 0;
		array[num++] = count;
		array[num++] = ((SelectedSection == null) ? (-1) : sections.IndexOf(SelectedSection));
		for (int i = 0; i < count; i++)
		{
			WeaponSections.Sec sec = sections[i];
			array[num++] = sec.X0;
			array[num++] = sec.X1;
			array[num++] = sec.Z0;
			array[num++] = sec.Z1;
			array[num++] = sec.Angle;
			array[num++] = sec.OffX;
			array[num++] = sec.OffZ;
			array[num++] = sec.Parent;
		}
		array[num++] = count2;
		for (int j = 0; j < count2; j++)
		{
			array[num++] = px[j];
			array[num++] = pz[j];
		}
		array[num++] = count3;
		for (int k = 0; k < count3; k++)
		{
			array[num++] = edgeCells[k];
		}
		return array;
	}

	private void Restore(float[] a)
	{
		if (a == null || a.Length < 2)
		{
			return;
		}
		sections.Clear();
		edgeCells.Clear();
		px.Clear();
		pz.Clear();
		int num = 0;
		int num2 = (int)a[num++];
		int num3 = (int)a[num++];
		for (int i = 0; i < num2; i++)
		{
			if (num + 7 >= a.Length)
			{
				break;
			}
			WeaponSections.Sec item = new WeaponSections.Sec
			{
				X0 = (int)a[num],
				X1 = (int)a[num + 1],
				Z0 = (int)a[num + 2],
				Z1 = (int)a[num + 3],
				Angle = a[num + 4],
				OffX = a[num + 5],
				OffZ = a[num + 6],
				Parent = (int)a[num + 7]
			};
			num += 8;
			sections.Add(item);
		}
		if (num < a.Length)
		{
			int num4 = (int)a[num++];
			for (int j = 0; j < num4; j++)
			{
				if (num + 1 >= a.Length)
				{
					break;
				}
				px.Add((int)a[num]);
				pz.Add((int)a[num + 1]);
				num += 2;
			}
		}
		if (num < a.Length)
		{
			int num5 = (int)a[num++];
			for (int k = 0; k < num5; k++)
			{
				if (num >= a.Length)
				{
					break;
				}
				edgeCells.Add((int)a[num++]);
			}
		}
		RebuildSpaces();
		SelectedSection = ((num3 >= 0 && num3 < sections.Count) ? sections[num3] : null);
		curve = (HasLine ? WeaponRefine.SampleCurve(px.ToArray(), pz.ToArray()) : null);
		BuildPreview();
		OnPreviewChanged?.Invoke();
	}

	public void PushUndo()
	{
		undoStack.Add(Snapshot());
		if (undoStack.Count > 60)
		{
			undoStack.RemoveAt(0);
		}
		redoStack.Clear();
	}

	private void CommitPendingUndo()
	{
		if (pendingUndo != null)
		{
			undoStack.Add(pendingUndo);
			if (undoStack.Count > 60)
			{
				undoStack.RemoveAt(0);
			}
			redoStack.Clear();
			pendingUndo = null;
		}
	}

	private void BeginPendingUndo()
	{
		pendingUndo = Snapshot();
	}

	private void DropPendingUndo()
	{
		pendingUndo = null;
	}

	public void BeginStrokeUndo()
	{
		BeginPendingUndo();
	}

	public void EndStrokeUndo(bool changed)
	{
		if (changed)
		{
			CommitPendingUndo();
		}
		else
		{
			DropPendingUndo();
		}
	}

	public void UndoSection()
	{
		if (undoStack.Count != 0)
		{
			redoStack.Add(Snapshot());
			float[] a = undoStack[undoStack.Count - 1];
			undoStack.RemoveAt(undoStack.Count - 1);
			pendingUndo = null;
			Restore(a);
		}
	}

	public void RedoSection()
	{
		if (redoStack.Count != 0)
		{
			undoStack.Add(Snapshot());
			float[] a = redoStack[redoStack.Count - 1];
			redoStack.RemoveAt(redoStack.Count - 1);
			pendingUndo = null;
			Restore(a);
		}
	}

	private static float AngleDeg(float pvx, float pvz, float x, float z)
	{
		return (float)(Math.Atan2(z - pvz, x - pvx) * 180.0 / Math.PI);
	}

	private void DragSection(int cx, int cz)
	{
		if (rotTarget == null)
		{
			return;
		}
		float num = (float)cx + 0.5f;
		float num2 = (float)cz + 0.5f;
		float num3 = num - rotTarget.PivotX;
		float num4 = num2 - rotTarget.PivotZ;
		if (!(num3 * num3 + num4 * num4 < 9f))
		{
			float num5;
			for (num5 = AngleDeg(rotTarget.PivotX, rotTarget.PivotZ, num, num2) - rotGrabAngle; num5 > 180f; num5 -= 360f)
			{
			}
			for (; num5 < -180f; num5 += 360f)
			{
			}
			float num6 = rotStartAngle + num5;
			if (num6 > 15f)
			{
				num6 = 15f;
			}
			if (num6 < -15f)
			{
				num6 = -15f;
			}
			if (Math.Abs(num6 - rotTarget.Angle) > 0.01f)
			{
				CommitPendingUndo();
				rotTarget.Angle = num6;
				OnPreviewChanged?.Invoke();
			}
		}
	}

	private void SectionCorners(WeaponSections.Sec s, double ox, double oy, double cw, float[] sx, float[] sy)
	{
		float num = s.Angle * (float)Math.PI / 180f;
		float num2 = (float)Math.Cos(num);
		float num3 = (float)Math.Sin(num);
		float pivotX = s.PivotX;
		float pivotZ = s.PivotZ;
		float[] array = new float[4] { s.X0, s.X1, s.X1, s.X0 };
		float[] array2 = new float[4] { s.Z0, s.Z0, s.Z1, s.Z1 };
		for (int i = 0; i < 4; i++)
		{
			float num4 = array[i] - pivotX;
			float num5 = array2[i] - pivotZ;
			float num6 = pivotX + num4 * num2 - num5 * num3;
			float num7 = pivotZ + num4 * num3 + num5 * num2;
			sx[i] = (float)(ox + (double)num6 * cw);
			sy[i] = (float)(oy + (double)((float)gh - num7) * cw);
		}
	}

	private void DrawScreenSeg(float x0, float y0, float x1, float y1, float z, int color, float thick)
	{
		float num = x1 - x0;
		float num2 = y1 - y0;
		int num3 = (int)Math.Ceiling(Math.Max(Math.Abs(num), Math.Abs(num2))) + 1;
		if (num3 < 1)
		{
			num3 = 1;
		}
		if (num3 > 3000)
		{
			num3 = 3000;
		}
		for (int i = 0; i < num3; i++)
		{
			float num4 = ((num3 <= 1) ? 0f : ((float)i / (float)(num3 - 1)));
			base.api.Render.RenderRectangle(x0 + num * num4, y0 + num2 * num4, z, thick, thick, color);
		}
	}

	private void DrawSections(double ox, double oy, double cw)
	{
		float[] array = new float[4];
		float[] array2 = new float[4];
		for (int i = 0; i < sections.Count; i++)
		{
			WeaponSections.Sec sec = sections[i];
			SectionCorners(sec, ox, oy, cw, array, array2);
			bool flag = Math.Abs(sec.Angle) > 0.01f;
			int color = (flag ? 1189321276 : 1011599615);
			int num = (flag ? (-1004459) : (-9448449));
			FillPoly4(array, array2, 61.4f, color, ox, oy, (double)gw * cw, (double)gh * cw);
			for (int j = 0; j < 4; j++)
			{
				int num2 = (j + 1) & 3;
				DrawScreenSeg(array[j], array2[j], array[num2], array2[num2], 61.8f, num, 2f);
			}
			double num3 = ox + (double)sec.PivotX * cw;
			double num4 = oy + (double)((float)gh - sec.PivotZ) * cw;
			base.api.Render.RenderRectangle((float)(num3 - 3.0), (float)(num4 - 3.0), 62f, 6f, 6f, num);
		}
		if (selDragging)
		{
			int num5 = Math.Min(selX0, selX1);
			int num6 = Math.Max(selX0, selX1);
			int num7 = Math.Min(selZ0, selZ1);
			int num8 = Math.Max(selZ0, selZ1);
			float num9 = (float)(ox + (double)num5 * cw);
			float num10 = (float)(oy + (double)(gh - num8 - 1) * cw);
			float num11 = (float)((double)(num6 - num5 + 1) * cw);
			float num12 = (float)((double)(num8 - num7 + 1) * cw);
			base.api.Render.RenderRectangle(num9, num10, 61.4f, num11, num12, 877188863);
			DrawScreenSeg(num9, num10, num9 + num11, num10, 61.9f, -7347969, 2f);
			DrawScreenSeg(num9, num10 + num12, num9 + num11, num10 + num12, 61.9f, -7347969, 2f);
			DrawScreenSeg(num9, num10, num9, num10 + num12, 61.9f, -7347969, 2f);
			DrawScreenSeg(num9 + num11, num10, num9 + num11, num10 + num12, 61.9f, -7347969, 2f);
		}
	}

	private void FillPoly4(float[] sx, float[] sy, float z, int color, double ox, double oy, double areaW, double areaH)
	{
		float num = float.MaxValue;
		float num2 = float.MinValue;
		for (int i = 0; i < 4; i++)
		{
			if (sy[i] < num)
			{
				num = sy[i];
			}
			if (sy[i] > num2)
			{
				num2 = sy[i];
			}
		}
		int num3 = (int)Math.Floor(num);
		int num4 = (int)Math.Ceiling(num2);
		int num5 = (int)oy;
		int num6 = (int)(oy + areaH);
		if (num3 < num5)
		{
			num3 = num5;
		}
		if (num4 > num6)
		{
			num4 = num6;
		}
		float num7 = (float)ox;
		float num8 = (float)(ox + areaW);
		for (int j = num3; j < num4; j++)
		{
			float num9 = (float)j + 0.5f;
			float num10 = float.MaxValue;
			float num11 = float.MinValue;
			for (int k = 0; k < 4; k++)
			{
				int num12 = (k + 1) & 3;
				float num13 = sy[k];
				float num14 = sy[num12];
				if ((!(num9 < num13) || !(num9 < num14)) && (!(num9 >= num13) || !(num9 >= num14)))
				{
					float num15 = (num9 - num13) / (num14 - num13);
					float num16 = sx[k] + (sx[num12] - sx[k]) * num15;
					if (num16 < num10)
					{
						num10 = num16;
					}
					if (num16 > num11)
					{
						num11 = num16;
					}
				}
			}
			if (!(num11 <= num10))
			{
				if (num10 < num7)
				{
					num10 = num7;
				}
				if (num11 > num8)
				{
					num11 = num8;
				}
				if (!(num11 <= num10))
				{
					base.api.Render.RenderRectangle(num10, (float)j, z, num11 - num10, 1f, color);
				}
			}
		}
	}

	public int[] PointXs()
	{
		return px.ToArray();
	}

	public int[] PointZs()
	{
		return pz.ToArray();
	}

	public void RemoveLastPoint()
	{
		if (px.Count > 0)
		{
			PushUndo();
			px.RemoveAt(px.Count - 1);
			pz.RemoveAt(pz.Count - 1);
		}
		RebuildCurve();
	}

	private void RebuildCurve()
	{
		curve = (HasLine ? WeaponRefine.SampleCurve(px.ToArray(), pz.ToArray()) : null);
		RecomputeCover();
		BuildPreview();
	}

	public void RebuildPreviewPublic()
	{
		BuildPreview();
	}

	public bool IsSolidCell(int gx, int gz)
	{
		if (gx >= 0 && gx < gw && gz >= 0 && gz < gh)
		{
			return solid[gz * gw + gx];
		}
		return false;
	}

	public bool AddPointAt(int gx, int gz)
	{
		if (gx < 0)
		{
			gx = 0;
		}
		else if (gx > gw - 1)
		{
			gx = gw - 1;
		}
		if (gz < 0)
		{
			gz = 0;
		}
		else if (gz > gh - 1)
		{
			gz = gh - 1;
		}
		if (gw <= 0 || gh <= 0)
		{
			return false;
		}
		PushUndo();
		if (px.Count >= 2)
		{
			px.Clear();
			pz.Clear();
		}
		px.Add(gx);
		pz.Add(gz);
		RebuildCurve();
		return true;
	}

	public bool IsEraseCell(int gx, int gz)
	{
		if (gx < 0 || gx >= gw || gz < 0 || gz >= gh)
		{
			return false;
		}
		return eraseCells.Contains(gz * gw + gx);
	}

	public bool SetEraseCell(int gx, int gz, bool on)
	{
		if (!IsSolidCell(gx, gz))
		{
			return false;
		}
		int item = gz * gw + gx;
		int num = eraseCells.IndexOf(item);
		if (on)
		{
			if (num >= 0)
			{
				return false;
			}
			eraseCells.Add(item);
		}
		else
		{
			if (num < 0)
			{
				return false;
			}
			eraseCells.RemoveAt(num);
		}
		BuildPreview();
		return true;
	}

	public bool SetEdgeCell(int gx, int gz, bool on)
	{
		if (!IsSolidCell(gx, gz))
		{
			return false;
		}
		int item = gz * gw + gx;
		int num = edgeCells.IndexOf(item);
		if (on)
		{
			if (num >= 0)
			{
				return false;
			}
			edgeCells.Add(item);
		}
		else
		{
			if (num < 0)
			{
				return false;
			}
			edgeCells.RemoveAt(num);
		}
		BuildPreview();
		return true;
	}

	public bool IsEdgeCell(int gx, int gz)
	{
		if (gx < 0 || gx >= gw || gz < 0 || gz >= gh)
		{
			return false;
		}
		return edgeCells.Contains(gz * gw + gx);
	}

	public WeaponSections.Sec HitSectionAt(float x, float z)
	{
		return SecTree.Deepest(sections, spaces, x, z);
	}

	public void Select(WeaponSections.Sec s)
	{
		if (SelectedSection != s)
		{
			SelectedSection = s;
			OnPreviewChanged?.Invoke();
		}
	}

	public void BeginMove(WeaponSections.Sec s, float x, float z)
	{
		moveTarget = s;
		BeginPendingUndo();
		moveStartOffX = s.OffX;
		moveStartOffZ = s.OffZ;
		moveOffX = x;
		moveOffZ = z;
	}

	public void MoveByCells(float dx, float dz, bool snap)
	{
		if (moveTarget != null)
		{
			ParentSpaceOf(moveTarget).InvVec(dx, dz, out var ox, out var oz);
			dx = ox;
			dz = oz;
			float num = (float)Math.Round(dx);
			float num2 = (float)Math.Round(dz);
			if (snap)
			{
				num = (float)Math.Round(dx / 4f) * 4f;
				num2 = (float)Math.Round(dz / 4f) * 4f;
			}
			ApplyMove(moveStartOffX + num, moveStartOffZ + num2);
		}
	}

	private void ApplyMove(float offX, float offZ)
	{
		WeaponSections.Sec sec = moveTarget;
		if (sec != null)
		{
			float num = Math.Max(gw, gh);
			if (offX > num)
			{
				offX = num;
			}
			if (offX < 0f - num)
			{
				offX = 0f - num;
			}
			if (offZ > num)
			{
				offZ = num;
			}
			if (offZ < 0f - num)
			{
				offZ = 0f - num;
			}
			if (!(Math.Abs(offX - sec.OffX) < 0.001f) || !(Math.Abs(offZ - sec.OffZ) < 0.001f))
			{
				CommitPendingUndo();
				sec.OffX = offX;
				sec.OffZ = offZ;
				RebuildSpaces();
				DragInfo = "Δ " + (offX / 4f).ToString("+0.##;-0.##;0") + ", " + (offZ / 4f).ToString("+0.##;-0.##;0");
				OnPreviewChanged?.Invoke();
			}
		}
	}

	public void EndMove()
	{
		if (moveTarget != null)
		{
			moveTarget = null;
			DragInfo = null;
			OnPreviewChanged?.Invoke();
		}
	}

	public void BeginRotate(WeaponSections.Sec s, float x, float z)
	{
		rotTarget = s;
		BeginPendingUndo();
		rotStartAngle = s.Angle;
		SpaceOf(s).Apply(s.PivotX, s.PivotZ, out var ox, out var oz);
		rotGrabAngle = AngleDeg(ox, oz, x, z);
	}

	public void DragRotate(float x, float z, bool snap)
	{
		if (rotTarget == null)
		{
			return;
		}
		SpaceOf(rotTarget).Apply(rotTarget.PivotX, rotTarget.PivotZ, out var ox, out var oz);
		float num = x - ox;
		float num2 = z - oz;
		if (!(num * num + num2 * num2 < 9f))
		{
			float num3;
			for (num3 = AngleDeg(ox, oz, x, z) - rotGrabAngle; num3 > 180f; num3 -= 360f)
			{
			}
			for (; num3 < -180f; num3 += 360f)
			{
			}
			float num4 = rotStartAngle + num3;
			if (snap)
			{
				num4 = (float)Math.Round(num4 / 5f) * 5f;
			}
			if (num4 > 15f)
			{
				num4 = 15f;
			}
			if (num4 < -15f)
			{
				num4 = -15f;
			}
			if (!(Math.Abs(num4 - rotTarget.Angle) < 0.05f))
			{
				rotTarget.Angle = num4;
				RebuildSpaces();
				DragInfo = "∠ " + num4.ToString("0.0") + "°";
				OnPreviewChanged?.Invoke();
			}
		}
	}

	public void EndRotate()
	{
		if (rotTarget != null)
		{
			rotTarget = null;
			DragInfo = null;
			OnPreviewChanged?.Invoke();
		}
	}

	public void BeginSel(int space, int gx, int gz)
	{
		selSpace = space;
		selX0 = (selX1 = gx);
		selZ0 = (selZ1 = gz);
		selDragging = true;
	}

	public static int SnapVox(float v)
	{
		return (int)Math.Round(v / 4f) * 4;
	}

	public void DragSel(int gx, int gz)
	{
		if (selDragging)
		{
			selX1 = gx;
			selZ1 = gz;
		}
	}

	public void EndSel()
	{
		if (!selDragging)
		{
			return;
		}
		selDragging = false;
		int num = Math.Min(selX0, selX1);
		int num2 = Math.Max(selX0, selX1);
		int num3 = Math.Min(selZ0, selZ1);
		int num4 = Math.Max(selZ0, selZ1);
		if (num < 0)
		{
			num = 0;
		}
		if (num3 < 0)
		{
			num3 = 0;
		}
		if (num2 > gw)
		{
			num2 = gw;
		}
		if (num4 > gh)
		{
			num4 = gh;
		}
		if (num2 - num < 1 || num4 - num3 < 1 || (num2 - num < 8 && num4 - num3 < 8))
		{
			return;
		}
		if (selSpace < 0 && sections.Count > 0)
		{
			int num5 = SecTree.DeepestIndex(sections, SecTree.Spaces(sections), (float)(num + num2) * 0.5f, (float)(num3 + num4) * 0.5f);
			if (num5 >= 0 && num5 < sections.Count)
			{
				selSpace = num5;
			}
		}
		PushUndo();
		sections.Add(new WeaponSections.Sec
		{
			X0 = num,
			X1 = num2 + 1,
			Z0 = num3,
			Z1 = num4 + 1,
			Angle = 0f,
			Parent = selSpace
		});
		RebuildSpaces();
		SelectedSection = sections[sections.Count - 1];
		OnPreviewChanged?.Invoke();
	}

	public bool GetSelRect(out int x0, out int z0, out int x1, out int z1)
	{
		x0 = Math.Min(selX0, selX1);
		x1 = Math.Max(selX0, selX1);
		z0 = Math.Min(selZ0, selZ1);
		z1 = Math.Max(selZ0, selZ1);
		return selDragging;
	}

	public override void RenderInteractiveElements(float deltaTime)
	{
		double renderX = base.Bounds.renderX;
		double renderY = base.Bounds.renderY;
		ToGrid(out var ox, out var oy, out var cw);
		base.api.Render.RenderRectangle((float)renderX, (float)renderY, 60f, (float)base.Bounds.OuterWidth, (float)base.Bounds.OuterHeight, -14670806);
		base.api.Render.RenderRectangle((float)ox, (float)oy, 60.5f, (float)(cw * (double)gw), (float)(cw * (double)gh), -15724012);
		bool[] array = new bool[gw];
		double[] array2 = new double[gw];
		double[] array3 = new double[gw];
		bool flag = curve != null && px.Count >= 2 && curve.Length >= 4;
		float num = 0f;
		float num2 = 0f;
		if (px.Count >= 2)
		{
			num = Math.Min(px[0], px[px.Count - 1]);
			num2 = Math.Max(px[0], px[px.Count - 1]);
		}
		for (int i = 0; i < gw; i++)
		{
			int num3 = -1;
			int num4 = -1;
			for (int j = 0; j < gh; j++)
			{
				if (raw[j * gw + i])
				{
					if (num3 < 0)
					{
						num3 = j;
					}
					num4 = j;
				}
			}
			if (num3 < 0)
			{
				array[i] = true;
				continue;
			}
			double num5 = (double)num4 + 1.0;
			double num6 = num3;
			for (int k = 0; k < cuts.Count; k++)
			{
				WeaponRefine.CutRec cutRec = cuts[k];
				if ((!cutRec.Extend && ((float)i + 0.5f < cutRec.MinX || (float)i + 0.5f > cutRec.MaxX)) || !(cutRec.Extend ? WeaponRefine.ZAtXExt(cutRec.Pts, (float)i + 0.5f, out var z, out var _) : WeaponRefine.ZAtX(cutRec.Pts, (float)i + 0.5f, out z)))
				{
					continue;
				}
				if (cutRec.Side > 0)
				{
					if ((double)z > num6)
					{
						num6 = z;
					}
				}
				else if ((double)z < num5)
				{
					num5 = z;
				}
			}
			if (flag)
			{
				float z2 = 0f;
				if ((float)i + 0.5f >= num && (float)i + 0.5f <= num2 && WeaponRefine.ZAtX(curve, (float)i + 0.5f, out z2))
				{
					if (side > 0)
					{
						if ((double)z2 > num6)
						{
							num6 = z2;
						}
					}
					else if ((double)z2 < num5)
					{
						num5 = z2;
					}
				}
			}
			if (num5 <= num6)
			{
				array[i] = true;
				continue;
			}
			array2[i] = num5;
			array3[i] = num6;
		}
		bool[] array4 = new bool[gw * gh];
		for (int l = 0; l < gw; l++)
		{
			if (array[l])
			{
				continue;
			}
			int num7 = (int)Math.Floor(array3[l]);
			int num8 = (int)Math.Ceiling(array2[l]);
			if (num7 < 0)
			{
				num7 = 0;
			}
			if (num8 > gh)
			{
				num8 = gh;
			}
			for (int m = num7; m < num8; m++)
			{
				if (raw[m * gw + l])
				{
					array4[m * gw + l] = true;
				}
			}
		}
		if (WeaponRefine.CullIslands(array4, gw, gh))
		{
			for (int n = 0; n < gw; n++)
			{
				if (array[n])
				{
					continue;
				}
				int num9 = -1;
				int num10 = -1;
				for (int num11 = 0; num11 < gh; num11++)
				{
					if (array4[num11 * gw + n])
					{
						if (num9 < 0)
						{
							num9 = num11;
						}
						num10 = num11;
					}
				}
				if (num9 < 0)
				{
					array[n] = true;
					continue;
				}
				if (array2[n] > (double)(num10 + 1))
				{
					array2[n] = num10 + 1;
				}
				if (array3[n] < (double)num9)
				{
					array3[n] = num9;
				}
				if (array2[n] <= array3[n])
				{
					array[n] = true;
				}
			}
		}
		for (int num12 = 0; num12 < gw; num12++)
		{
			if (!array[num12])
			{
				double num13 = ox + (double)num12 * cw;
				double num14 = oy + ((double)gh - array2[num12]) * cw;
				double num15 = oy + ((double)gh - array3[num12]) * cw;
				int num16 = ((num12 / 4 % 2 == 0) ? (-6645098) : (-7566200));
				base.api.Render.RenderRectangle((float)num13, (float)num14, 61f, (float)Math.Ceiling(cw) + 1f, (float)(num15 - num14), num16);
			}
		}
		for (int num17 = 0; num17 < gh; num17++)
		{
			for (int num18 = 0; num18 < gw; num18++)
			{
				if (remove[num17 * gw + num18])
				{
					double num19 = ox + (double)num18 * cw;
					double num20 = oy + (double)(gh - num17 - 1) * cw;
					base.api.Render.RenderRectangle((float)num19, (float)num20, 61.3f, (float)Math.Ceiling(cw) + 1f, (float)Math.Ceiling(cw) + 1f, -15724012);
				}
			}
		}
		int num21 = 1428169768;
		for (int num22 = 0; num22 <= gw; num22++)
		{
			base.api.Render.RenderRectangle((float)(ox + (double)num22 * cw), (float)oy, 61.5f, 1f, (float)((double)gh * cw), num21);
		}
		for (int num23 = 0; num23 <= gh; num23++)
		{
			base.api.Render.RenderRectangle((float)ox, (float)(oy + (double)num23 * cw), 61.5f, (float)((double)gw * cw), 1f, num21);
		}
		double num24 = ox + (double)gw * cw * 0.5;
		double num25 = oy + (double)gh * cw * 0.5;
		float num26 = (float)Math.Max(2.0, cw * 0.6);
		int num27 = -1668295681;
		base.api.Render.RenderRectangle((float)(num24 - (double)num26 * 0.5), (float)oy, 61.5f, num26, (float)((double)gh * cw), num27);
		base.api.Render.RenderRectangle((float)ox, (float)(num25 - (double)num26 * 0.5), 61.5f, (float)((double)gw * cw), num26, num27);
		DrawSections(ox, oy, cw);
		for (int num28 = 0; num28 < edges.Count; num28++)
		{
			float[] array5 = edges[num28];
			if (array5 != null)
			{
				for (int num29 = 0; num29 + 3 < array5.Length; num29 += 2)
				{
					DrawSeg(array5[num29], array5[num29 + 1], array5[num29 + 2], array5[num29 + 3], ox, oy, cw, -30148, 0.55f);
				}
			}
		}
		for (int num30 = 0; num30 < px.Count; num30++)
		{
			Dot(ox, oy, cw, px[num30], pz[num30]);
		}
		if (curve != null)
		{
			int num31 = curve.Length / 2;
			for (int num32 = 0; num32 < num31 - 1; num32++)
			{
				DrawSeg(curve[num32 * 2], curve[num32 * 2 + 1], curve[(num32 + 1) * 2], curve[(num32 + 1) * 2 + 1], ox, oy, cw);
			}
		}
		if (Mode != RefineMode.Section || (!rotDragging && !selDragging))
		{
			double num33 = ox + (double)curX * cw;
			double num34 = oy + (double)(gh - curZ - 1) * cw;
			base.api.Render.RenderRectangle((float)num33, (float)num34, 63f, (float)cw, (float)cw, -2142058497);
		}
	}

	private void Dot(double ox, double oy, double cw, int x, int z)
	{
		double num = ox + (double)x * cw;
		double num2 = oy + (double)(gh - z - 1) * cw;
		base.api.Render.RenderRectangle((float)num, (float)num2, 62f, (float)cw, (float)cw, -11702);
	}

	private void DrawSeg(float x0, float z0, float x1, float z1, double ox, double oy, double cw, int color = -11702, float thick = 0.3f)
	{
		int num = (int)Math.Ceiling(Math.Max(Math.Abs(x1 - x0), Math.Abs(z1 - z0)) * 2f) + 1;
		for (int i = 0; i < num; i++)
		{
			float num2 = (float)i / (float)Math.Max(1, num - 1);
			float num3 = x0 + (x1 - x0) * num2;
			float num4 = z0 + (z1 - z0) * num2;
			double num5 = ox + (double)num3 * cw;
			double num6 = oy + (double)((float)gh - num4 - 1f) * cw;
			base.api.Render.RenderRectangle((float)num5, (float)num6, 62f, (float)Math.Ceiling(cw * (double)thick), (float)Math.Ceiling(cw * (double)thick), color);
		}
	}

	private void ToGrid(out double ox, out double oy, out double cw)
	{
		double outerWidth = base.Bounds.OuterWidth;
		double outerHeight = base.Bounds.OuterHeight;
		cw = Math.Min(outerWidth / (double)gw, outerHeight / (double)gh);
		ox = base.Bounds.renderX + (outerWidth - cw * (double)gw) * 0.5;
		oy = base.Bounds.renderY + (outerHeight - cw * (double)gh) * 0.5;
	}

	private bool ToCell(int mouseX, int mouseY, out int cx, out int cz)
	{
		ToGrid(out var ox, out var oy, out var cw);
		double num = (double)mouseX - ox;
		double num2 = (double)mouseY - oy;
		cx = (int)Math.Floor(num / cw);
		cz = gh - 1 - (int)Math.Floor(num2 / cw);
		if (cx < 0)
		{
			cx = 0;
		}
		if (cx >= gw)
		{
			cx = gw - 1;
		}
		if (cz < 0)
		{
			cz = 0;
		}
		if (cz >= gh)
		{
			cz = gh - 1;
		}
		if (num >= 0.0 && num <= cw * (double)gw && num2 >= 0.0)
		{
			return num2 <= cw * (double)gh;
		}
		return false;
	}

	public override void OnMouseMove(ICoreClientAPI api, MouseEvent args)
	{
		bool flag = ToCell(args.X, args.Y, out var cx, out var cz);
		curX = cx;
		curZ = cz;
		float z;
		if (Mode == RefineMode.Section)
		{
			if (rotDragging)
			{
				DragSection(cx, cz);
			}
			else if (selDragging)
			{
				selX1 = cx;
				selZ1 = cz;
			}
		}
		else if (flag && Mode == RefineMode.Cut && curve != null && curve.Length >= 4 && px.Count >= 2 && cx >= Math.Min(px[0], px[px.Count - 1]) && cx <= Math.Max(px[0], px[px.Count - 1]) && WeaponRefine.ZAtX(curve, (float)cx + 0.5f, out z))
		{
			int num = (((float)cz + 0.5f < z) ? 1 : (-1));
			if (num != side)
			{
				side = num;
				BuildPreview();
			}
		}
	}

	public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
	{
		//IL_00e4: Unknown result type (might be due to invalid IL or missing references)
		//IL_0026: Unknown result type (might be due to invalid IL or missing references)
		//IL_0178: Unknown result type (might be due to invalid IL or missing references)
		//IL_017e: Invalid comparison between Unknown and I4
		//IL_00c2: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c8: Invalid comparison between Unknown and I4
		if (!ToCell(args.X, args.Y, out var cx, out var cz))
		{
			return;
		}
		if (Mode == RefineMode.Section)
		{
			if ((int)args.Button == 0)
			{
				WeaponSections.Sec sec = SecTree.Deepest(sections, spaces, (float)cx + 0.5f, (float)cz + 0.5f);
				if (sec != null)
				{
					rotDragging = true;
					rotTarget = sec;
					rotStartAngle = sec.Angle;
					rotGrabAngle = AngleDeg(sec.PivotX, sec.PivotZ, (float)cx + 0.5f, (float)cz + 0.5f);
				}
				else
				{
					selDragging = true;
					selX0 = (selX1 = cx);
					selZ0 = (selZ1 = cz);
				}
			}
			else if ((int)args.Button == 2)
			{
				OnSubmit?.Invoke();
			}
			args.Handled = true;
		}
		else if ((int)args.Button == 0)
		{
			if (EraseMode)
			{
				int ci = cz * gw + cx;
				if (solid[ci])
				{
					int num = eraseCells.FindIndex((int i) => i == ci);
					if (num >= 0)
					{
						eraseCells.RemoveAt(num);
					}
					else
					{
						eraseCells.Add(ci);
					}
					BuildPreview();
				}
			}
			else
			{
				AddPointAt(cx, cz);
			}
			args.Handled = true;
		}
		else if ((int)args.Button == 2)
		{
			OnSubmit?.Invoke();
			args.Handled = true;
		}
	}

	public override void OnMouseUp(ICoreClientAPI api, MouseEvent args)
	{
		if (Mode == RefineMode.Section)
		{
			if (rotDragging)
			{
				rotDragging = false;
				rotTarget = null;
				OnPreviewChanged?.Invoke();
			}
			else if (selDragging)
			{
				selDragging = false;
				int num = Math.Min(selX0, selX1);
				int num2 = Math.Max(selX0, selX1);
				int num3 = Math.Min(selZ0, selZ1);
				int num4 = Math.Max(selZ0, selZ1);
				if (num2 - num >= 1 && num4 - num3 >= 1)
				{
					sections.Add(new WeaponSections.Sec
					{
						X0 = num,
						X1 = num2 + 1,
						Z0 = num3,
						Z1 = num4 + 1,
						Angle = 0f
					});
					OnPreviewChanged?.Invoke();
				}
			}
			args.Handled = true;
		}
		else
		{
			((GuiElement)this).OnMouseUp(api, args);
		}
	}

	private void BuildPreview()
	{
		Array.Clear(remove, 0, remove.Length);
		RemovedCount = 0;
		if (Mode == RefineMode.Erase)
		{
			for (int i = 0; i < eraseCells.Count; i++)
			{
				remove[eraseCells[i]] = true;
			}
			RemovedCount = eraseCells.Count;
			OnPreviewChanged?.Invoke();
			return;
		}
		if (Mode == RefineMode.Edge || Mode == RefineMode.Section)
		{
			OnPreviewChanged?.Invoke();
			return;
		}
		if (curve != null && curve.Length >= 4 && px.Count >= 2)
		{
			bool[] array = WeaponRefine.ComputeCut(solid, gw, gh, curve, px.ToArray(), pz.ToArray(), side);
			bool[] array2 = new bool[gw * gh];
			for (int j = 0; j < array2.Length; j++)
			{
				if (solid[j] && !array[j])
				{
					array2[j] = true;
				}
			}
			KeepMainBody(array2, out var mainBody);
			for (int k = 0; k < remove.Length; k++)
			{
				if (solid[k] && !mainBody[k])
				{
					remove[k] = true;
				}
			}
			for (int l = 0; l < remove.Length; l++)
			{
				if (remove[l])
				{
					RemovedCount++;
				}
			}
		}
		OnPreviewChanged?.Invoke();
	}

	private static float DistToCurve(float[] c, float px2, float pz2)
	{
		int num = c.Length / 2;
		float num2 = float.MaxValue;
		for (int i = 0; i < num - 1; i++)
		{
			float num3 = SegDist(px2, pz2, c[i * 2], c[i * 2 + 1], c[(i + 1) * 2], c[(i + 1) * 2 + 1]);
			if (num3 < num2)
			{
				num2 = num3;
			}
		}
		return num2;
	}

	private static float SegDist(float px2, float pz2, float ax, float az, float bx, float bz)
	{
		float num = bx - ax;
		float num2 = bz - az;
		float num3 = num * num + num2 * num2;
		float num4 = ((num3 <= 1E-06f) ? 0f : (((px2 - ax) * num + (pz2 - az) * num2) / num3));
		if (num4 < 0f)
		{
			num4 = 0f;
		}
		else if (num4 > 1f)
		{
			num4 = 1f;
		}
		float num5 = px2 - (ax + num * num4);
		float num6 = pz2 - (az + num2 * num4);
		return (float)Math.Sqrt(num5 * num5 + num6 * num6);
	}

	private void KeepMainBody(bool[] kept, out bool[] mainBody)
	{
		mainBody = new bool[gw * gh];
		int[] array = new int[gw * gh];
		for (int i = 0; i < array.Length; i++)
		{
			array[i] = -1;
		}
		int num = -1;
		int num2 = 0;
		int num3 = 0;
		int[] array2 = new int[gw * gh];
		for (int j = 0; j < kept.Length; j++)
		{
			if (!kept[j] || array[j] >= 0)
			{
				continue;
			}
			int num4 = 0;
			int tail = 0;
			int num5 = 0;
			array2[tail++] = j;
			array[j] = num3;
			while (num4 < tail)
			{
				int num6 = array2[num4++];
				num5++;
				int num7 = num6 % gw;
				int num8 = num6 / gw;
				if (num7 > 0)
				{
					Try(num6 - 1, num3, array, kept, array2, ref tail);
				}
				if (num7 + 1 < gw)
				{
					Try(num6 + 1, num3, array, kept, array2, ref tail);
				}
				if (num8 > 0)
				{
					Try(num6 - gw, num3, array, kept, array2, ref tail);
				}
				if (num8 + 1 < gh)
				{
					Try(num6 + gw, num3, array, kept, array2, ref tail);
				}
			}
			if (num5 > num2)
			{
				num2 = num5;
				num = num3;
			}
			num3++;
		}
		if (num < 0)
		{
			return;
		}
		for (int k = 0; k < kept.Length; k++)
		{
			if (kept[k] && array[k] == num)
			{
				mainBody[k] = true;
			}
		}
	}

	private void Try(int i, int tag, int[] label, bool[] kept, int[] queue, ref int tail)
	{
		if (kept[i] && label[i] < 0)
		{
			label[i] = tag;
			queue[tail++] = i;
		}
	}
}
public class GuiElementRefinePreview : GuiElement
{
	private enum Giz
	{
		None,
		Body,
		MoveX,
		MoveZ,
		MovePlane,
		Rotate
	}

	private readonly GuiElementRefineCanvas src;

	public Action OnSubmit;

	private const int SS = 2;

	private const int BW = 1248;

	private const int BH = 530;

	private const int OutW = 624;

	private const int OutH = 265;

	private readonly int[] pix = new int[165360];

	private readonly int[] big = new int[661440];

	private readonly float[] zbuf = new float[661440];

	private LoadedTexture tex;

	private bool dirty = true;

	private float yaw = -36f;

	private float pitch = 38f;

	private float zoom = 1f;

	private float panX;

	private float panY;

	private int lastX;

	private int lastY;

	private int downX;

	private int downY;

	public RefineMode Mode;

	private bool orbiting;

	private bool panning;

	private bool orbitMoved;

	private bool opDragging;

	private Giz opGiz;

	private bool opMoved;

	private bool opSel;

	private bool eraseOn = true;

	private bool edgePaintOn = true;

	private bool paintLastOk;

	private int paintLastX;

	private int paintLastZ;

	private bool strokeChanged;

	private const float BufPerPx = 1.3333334f;

	private const float GizLen = 122.66667f;

	private const float GizRing = 82.66667f;

	private const float GizPick = 17.333334f;

	private const float GizConeL = 32f;

	private const float GizConeR = 14.666667f;

	private float grabX;

	private float grabZ;

	private float axisT0;

	private float axisBaseX;

	private float axisBaseZ;

	private Giz hoverGiz;

	private float hoverPx;

	private float hoverPy;

	private bool hoverOk;

	private bool hoverCellOk;

	private int hoverGx;

	private int hoverGz;

	private float cosY;

	private float sinY;

	private float cosP;

	private float sinP;

	private float pscale;

	private float mcx;

	private float mcy;

	private float mcz;

	private readonly float[] vx2 = new float[8];

	private readonly float[] vy2 = new float[8];

	private readonly float[] vz2 = new float[8];

	private readonly bool[] cov = new bool[16];

	private readonly bool[] used = new bool[16];

	private readonly float[] covF = new float[16];

	private readonly bool[] part = new bool[16];

	private float boxCov = 1f;

	private readonly List<float[]> boxes = new List<float[]>();

	private int boxTint;

	private float boxTintK;

	private int curSec = -1;

	private bool pressOnSection;

	private SecXform curXf = SecXform.Ident;

	private bool opRotating => opGiz == Giz.Rotate;

	private float RingY => (float)src.ThkSub + 0.5f;

	public GuiElementRefinePreview(ICoreClientAPI capi, ElementBounds bounds, GuiElementRefineCanvas src)
		: base(capi, bounds)
	{
		this.src = src;
	}

	public void Invalidate()
	{
		dirty = true;
	}

	public override void RenderInteractiveElements(float deltaTime)
	{
		//IL_00ef: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f9: Expected Obj, but got Unknown
		float num = (float)base.Bounds.renderX;
		float num2 = (float)base.Bounds.renderY;
		float num3 = (float)base.Bounds.OuterWidth;
		float num4 = (float)base.Bounds.OuterHeight;
		base.api.Render.RenderRectangle(num, num2, 51f, num3, num4, -15394788);
		if (dirty)
		{
			dirty = false;
			try
			{
				Rebuild();
			}
			catch (Exception ex)
			{
				((ICoreAPI)base.api).Logger.Warning("[freeforge] 三维预览重建失败: " + ex.Message);
			}
		}
		if (tex != null && tex.TextureId > 0)
		{
			base.api.Render.Render2DTexture(tex.TextureId, num + 3f, num2 + 3f, num3 - 6f, num4 - 6f, 51.5f, new Vec4f(1f, 1f, 1f, 1f));
		}
		if (hoverOk && !orbiting && !panning && Mode != RefineMode.None)
		{
			BufToScreen(hoverPx, hoverPy, num, num2, num3, num4, out var sx, out var sy);
			int num5;
			if (Mode == RefineMode.Erase)
			{
				num5 = -34197;
			}
			else
			{
				num5 = ((Mode == RefineMode.Section) ? (-7347969) : (-11702));
			}
			base.api.Render.RenderRectangle(sx - 6f, sy - 1f, 53f, 12f, 2f, num5);
			base.api.Render.RenderRectangle(sx - 1f, sy - 6f, 53f, 2f, 12f, num5);
			base.api.Render.RenderRectangle(sx - 2f, sy - 2f, 53.5f, 4f, 4f, -1);
		}
		if (opSel && src.GetSelRect(out var x, out var z, out var x2, out var z2))
		{
			int color = -7347969;
			SecXform xf = src.SpaceAt(src.SelSpace);
			List<float> list = new List<float>();
			List<float> list2 = new List<float>();
			EdgeBuf(xf, x, z, x2 + 1, z, list, list2);
			EdgeBuf(xf, x2 + 1, z, x2 + 1, z2 + 1, list, list2);
			EdgeBuf(xf, x2 + 1, z2 + 1, x, z2 + 1, list, list2);
			EdgeBuf(xf, x, z2 + 1, x, z, list, list2);
			for (int i = 0; i + 1 < list.Count; i++)
			{
				BufToScreen(list[i], list2[i], num, num2, num3, num4, out var sx2, out var sy2);
				BufToScreen(list[i + 1], list2[i + 1], num, num2, num3, num4, out var sx3, out var sy3);
				DrawLine2D(sx2, sy2, sx3, sy3, 53f, color, 2f);
			}
		}
		if (Mode == RefineMode.Section && src.SelectedSection != null && opRotating)
		{
			HandleScreen(src.SelectedSection, out var sx4, out var sy4);
			base.api.Render.RenderRectangle(sx4 + 14f, sy4 - 8f, 55f, 8f, 16f, -11702);
		}
		if (Mode == RefineMode.Edge && hoverCellOk && !orbiting && !panning && ((GuiElement)this).IsPositionInside(base.api.Input.MouseX, base.api.Input.MouseY))
		{
			CellScreen(hoverGx, hoverGz, out var sx5, out var sy5);
			float num6 = 7f;
			base.api.Render.RenderRectangle(sx5 - num6, sy5 - num6, 53.2f, num6 * 2f, num6 * 2f, 1442824778);
			int num7 = -520109494;
			base.api.Render.RenderRectangle(sx5 - num6, sy5 - num6, 53.3f, num6 * 2f, 2f, num7);
			base.api.Render.RenderRectangle(sx5 - num6, sy5 + num6 - 2f, 53.3f, num6 * 2f, 2f, num7);
			base.api.Render.RenderRectangle(sx5 - num6, sy5 - num6, 53.3f, 2f, num6 * 2f, num7);
			base.api.Render.RenderRectangle(sx5 + num6 - 2f, sy5 - num6, 53.3f, 2f, num6 * 2f, num7);
		}
		if (Mode == RefineMode.Cut && src.PointCount > 0)
		{
			int[] array = src.PointXs();
			int[] array2 = src.PointZs();
			for (int j = 0; j < array.Length && j < 2; j++)
			{
				CellScreen(array[j], array2[j], out var sx6, out var sy6);
				int num8 = ((j == 0) ? (-11702) : (-8396662));
				base.api.Render.RenderRectangle(sx6 - 8f, sy6 - 8f, 53.4f, 16f, 16f, -1340860388);
				base.api.Render.RenderRectangle(sx6 - 6f, sy6 - 6f, 53.5f, 12f, 12f, num8);
				base.api.Render.RenderRectangle(sx6 - 2f, sy6 - 2f, 53.6f, 4f, 4f, -1);
			}
		}
		int num9 = -12827314;
		base.api.Render.RenderRectangle(num, num2, 52f, num3, 2f, num9);
		base.api.Render.RenderRectangle(num, num2 + num4 - 2f, 52f, num3, 2f, num9);
		base.api.Render.RenderRectangle(num, num2, 52f, 2f, num4, num9);
		base.api.Render.RenderRectangle(num + num3 - 2f, num2, 52f, 2f, num4, num9);
		if (orbiting)
		{
			base.api.Render.RenderRectangle(num + num3 - 26f, num2 + 8f, 52.5f, 18f, 18f, -2130726073);
		}
	}

	private void CellScreen(int gx, int gz, out float sx, out float sy)
	{
		float ox = (float)gx + 0.5f;
		float oz = (float)gz + 0.5f;
		float num = src.TopAt(ox, oz);
		if (src.Sections != null && src.Sections.Count > 0)
		{
			SecXform[] array = src.Spaces();
			int num2 = SecTree.DeepestIndex(src.Sections, array, ox, oz);
			if (num2 >= 0 && num2 < array.Length)
			{
				array[num2].Apply(ox, oz, out ox, out oz);
			}
		}
		Project(ox, num + 0.8f, oz, out var sx2, out var sy2, out var _);
		BufToScreen(sx2, sy2, (float)base.Bounds.renderX, (float)base.Bounds.renderY, (float)base.Bounds.OuterWidth, (float)base.Bounds.OuterHeight, out sx, out sy);
	}

	private void BufToScreen(float bx, float by, float x, float y, float w, float h, out float sx, out float sy)
	{
		sx = x + 3f + bx / 1248f * (w - 6f);
		sy = y + 3f + by / 530f * (h - 6f);
	}

	private void DrawLine2D(float x0, float y0, float x1, float y1, float z, int color, float thick)
	{
		float num = x1 - x0;
		float num2 = y1 - y0;
		int num3 = (int)Math.Ceiling(Math.Max(Math.Abs(num), Math.Abs(num2))) + 1;
		if (num3 < 1)
		{
			num3 = 1;
		}
		if (num3 > 2000)
		{
			num3 = 2000;
		}
		for (int i = 0; i < num3; i++)
		{
			float num4 = ((num3 <= 1) ? 0f : ((float)i / (float)(num3 - 1)));
			base.api.Render.RenderRectangle(x0 + num * num4, y0 + num2 * num4, z, thick, thick, color);
		}
	}

	private void Rebuild()
	{
		//IL_02f7: Unknown result type (might be due to invalid IL or missing references)
		//IL_0301: Expected Obj, but got Unknown
		float num = yaw * (float)Math.PI / 180f;
		cosY = (float)Math.Cos(num);
		sinY = (float)Math.Sin(num);
		num = pitch * (float)Math.PI / 180f;
		cosP = (float)Math.Cos(num);
		sinP = (float)Math.Sin(num);
		mcx = (float)src.Gw * 0.5f;
		mcz = (float)src.Gh * 0.5f;
		mcy = (float)src.ThkSub * 0.5f;
		float num2 = (float)src.Gw * 0.5f;
		float num3 = (float)src.ThkSub * 0.5f;
		float num4 = (float)src.Gh * 0.5f;
		float num5 = Math.Abs(cosY) * num2 + Math.Abs(sinY) * num4;
		float num6 = Math.Abs(sinY) * num2 + Math.Abs(cosY) * num4;
		float num7 = Math.Abs(cosP) * num3 + Math.Abs(sinP) * num6;
		if (num5 < 1f)
		{
			num5 = 1f;
		}
		if (num7 < 1f)
		{
			num7 = 1f;
		}
		pscale = Math.Min(596f / num5, 237f / num7) * zoom;
		for (int i = 0; i < 530; i++)
		{
			int num8 = LerpColor(-15197151, -13946568, (float)i / 530f);
			int num9 = i * 1248;
			for (int j = 0; j < 1248; j++)
			{
				big[num9 + j] = num8;
				zbuf[num9 + j] = float.MaxValue;
			}
		}
		GridPass();
		boxes.Clear();
		BuildBoxes();
		DrawMarks();
		if (Mode == RefineMode.Section)
		{
			DrawSections();
		}
		for (int k = 0; k < 265; k++)
		{
			for (int l = 0; l < 624; l++)
			{
				int num10 = 0;
				int num11 = 0;
				int num12 = 0;
				for (int m = 0; m < 2; m++)
				{
					for (int n = 0; n < 2; n++)
					{
						int num13 = big[(k * 2 + m) * 1248 + (l * 2 + n)];
						num12 += num13 & 0xFF;
						num11 += (num13 >> 8) & 0xFF;
						num10 += (num13 >> 16) & 0xFF;
					}
				}
				int num14 = 4;
				pix[k * 624 + l] = -16777216 | (num10 / num14 << 16) | (num11 / num14 << 8) | (num12 / num14);
			}
		}
		if (tex == null)
		{
			tex = new LoadedTexture(base.api);
			tex.Width = 624;
			tex.Height = 265;
		}
		base.api.Render.LoadOrUpdateTextureFromBgra(pix, true, 1, ref tex);
	}

	private static int LerpColor(int a, int b, float t)
	{
		if (t < 0f)
		{
			t = 0f;
		}
		if (t > 1f)
		{
			t = 1f;
		}
		int num = (a >> 24) & 0xFF;
		int num2 = (a >> 16) & 0xFF;
		int num3 = (a >> 8) & 0xFF;
		int num4 = a & 0xFF;
		int num5 = (b >> 24) & 0xFF;
		int num6 = (b >> 16) & 0xFF;
		int num7 = (b >> 8) & 0xFF;
		int num8 = b & 0xFF;
		int num9 = (int)((float)num + (float)(num5 - num) * t);
		int num10 = (int)((float)num2 + (float)(num6 - num2) * t);
		int num11 = (int)((float)num3 + (float)(num7 - num3) * t);
		int num12 = (int)((float)num4 + (float)(num8 - num4) * t);
		return (num9 << 24) | (num10 << 16) | (num11 << 8) | num12;
	}

	private void Project(float x, float y, float z, out float sx, out float sy, out float d)
	{
		float num = x - mcx;
		float num2 = y - mcy;
		float num3 = z - mcz;
		float num4 = num * cosY - num3 * sinY;
		float num5 = num * sinY + num3 * cosY;
		float num6 = num2 * cosP + num5 * sinP;
		float num7 = (0f - num2) * sinP + num5 * cosP;
		sx = 624f + num4 * pscale + panX;
		sy = 265f - num6 * pscale + panY;
		d = num7;
	}

	private void GridPass()
	{
		int gw = src.Gw;
		int gh = src.Gh;
		if (gw > 0 && gh > 0)
		{
			for (int i = 0; i <= gw; i += 4)
			{
				bool flag = i % 16 == 0 || i == gw;
				GridLine(i, 0f, i, gh, flag ? (-4731943) : (-8612955), flag ? 0.42f : 0.2f);
			}
			for (int j = 0; j <= gh; j += 4)
			{
				bool flag2 = j % 16 == 0 || j == gh;
				GridLine(0f, j, gw, j, flag2 ? (-4731943) : (-8612955), flag2 ? 0.42f : 0.2f);
			}
		}
	}

	private void GridLine(float x0, float z0, float x1, float z1, int color, float a)
	{
		float num = x1 - x0;
		float num2 = z1 - z0;
		int num3 = (int)Math.Ceiling(Math.Max(Math.Abs(num), Math.Abs(num2)));
		if (num3 < 1)
		{
			num3 = 1;
		}
		if (num3 > 2048)
		{
			num3 = 2048;
		}
		for (int i = 0; i <= num3; i++)
		{
			float num4 = (float)i / (float)num3;
			Project(x0 + num * num4, 0f, z0 + num2 * num4, out var sx, out var sy, out var d);
			PlotDepth(sx, sy, d, color, a);
		}
	}

	private void PlotDepth(float x, float y, float d, int color, float a)
	{
		int num = (int)x;
		int num2 = (int)y;
		for (int i = num2; i <= num2 + 1; i++)
		{
			if (i < 0 || i >= 530)
			{
				continue;
			}
			int num3 = i * 1248;
			for (int j = num; j <= num + 1; j++)
			{
				if (j >= 0 && j < 1248)
				{
					int num4 = num3 + j;
					if (!(d > zbuf[num4]))
					{
						BlendPx(num4, color, a);
						zbuf[num4] = d;
					}
				}
			}
		}
	}

	private void SetCorner(int i, float x, float y, float z)
	{
		if (!curXf.IsIdent)
		{
			curXf.Apply(x, z, out var ox, out var oz);
			x = ox;
			z = oz;
		}
		Project(x, y, z, out vx2[i], out vy2[i], out vz2[i]);
	}

	private void BuildBoxes()
	{
		int gw = src.Gw;
		int voxGw = src.VoxGw;
		int voxGh = src.VoxGh;
		for (int i = 0; i < voxGh; i++)
		{
			for (int j = 0; j < voxGw; j++)
			{
				int num = i * voxGw + j;
				int num2 = src.ColLo[num];
				int num3 = src.ColHi[num];
				if (num2 < 0)
				{
					continue;
				}
				int num4 = 0;
				for (int k = 0; k < 4; k++)
				{
					for (int l = 0; l < 4; l++)
					{
						int i2 = (i * 4 + k) * gw + j * 4 + l;
						bool flag = src.SolidAt(i2);
						covF[k * 4 + l] = (flag ? src.CoverAt(i2) : 0f);
						part[k * 4 + l] = flag && covF[k * 4 + l] < 0.995f;
						cov[k * 4 + l] = flag && !part[k * 4 + l];
						used[k * 4 + l] = false;
						if (flag)
						{
							num4++;
						}
					}
				}
				if (num4 == 0)
				{
					continue;
				}
				float y = (float)(num2 - src.MinLo) * 4f;
				float y2 = (float)(num3 - src.MinLo + 1) * 4f;
				WeaponSections.Sec sec = null;
				curXf = SecXform.Ident;
				curSec = -1;
				SecXform[] array = src.Spaces();
				if (src.Sections != null && src.Sections.Count > 0)
				{
					int num5 = SecTree.DeepestIndex(src.Sections, array, ((float)j + 0.5f) * 4f, ((float)i + 0.5f) * 4f);
					if (num5 >= 0 && num5 < array.Length)
					{
						sec = src.Sections[num5];
						curXf = array[num5];
						curSec = num5;
					}
				}
				boxTint = 0;
				boxTintK = 0f;
				if (Mode == RefineMode.Section && sec != null)
				{
					if (sec == src.SelectedSection)
					{
						boxTint = -24006;
						boxTintK = 0.14f;
					}
					else
					{
						boxTint = -8407297;
						boxTintK = 0.05f;
					}
				}
				bool flag2 = false;
				SecXform secXform = SecXform.Ident;
				int num6 = -1;
				if (curSec >= 0 && curSec < src.Sections.Count)
				{
					WeaponSections.Sec sec2 = src.Sections[curSec];
					if (sec2.Parent >= 0 && sec2.Parent < src.Sections.Count)
					{
						float num7 = (float)j * 4f;
						if (num7 + 4f > (float)sec2.X0 && num7 < (float)sec2.X0 + 4f)
						{
							flag2 = true;
							secXform = array[sec2.Parent];
							num6 = sec2.Parent;
						}
					}
				}
				for (int m = 0; m < 4; m++)
				{
					for (int n = 0; n < 4; n++)
					{
						int num8 = m * 4 + n;
						if (!cov[num8] || used[num8])
						{
							continue;
						}
						int num9;
						for (num9 = m; num9 + 1 < 4 && cov[(num9 + 1) * 4 + n] && !used[(num9 + 1) * 4 + n]; num9++)
						{
						}
						int num10;
						for (num10 = n; num10 + 1 < 4 && RunFree(num10 + 1, m, num9); num10++)
						{
						}
						for (int num11 = m; num11 <= num9; num11++)
						{
							for (int num12 = n; num12 <= num10; num12++)
							{
								used[num11 * 4 + num12] = true;
							}
						}
						if (flag2)
						{
							SecXform secXform2 = curXf;
							int num13 = curSec;
							int num14 = boxTint;
							float num15 = boxTintK;
							curXf = secXform;
							curSec = num6;
							boxTint = 0;
							boxTintK = 0f;
							EmitBox(j * 4 + n, y, i * 4 + m, j * 4 + num10 + 1, y2, i * 4 + num9 + 1);
							curXf = secXform2;
							curSec = num13;
							boxTint = num14;
							boxTintK = num15;
						}
						EmitBox(j * 4 + n, y, i * 4 + m, j * 4 + num10 + 1, y2, i * 4 + num9 + 1);
					}
				}
				for (int num16 = 0; num16 < 4; num16++)
				{
					for (int num17 = 0; num17 < 4; num17++)
					{
						int num18 = num16 * 4 + num17;
						if (part[num18])
						{
							boxCov = covF[num18];
							if (flag2)
							{
								SecXform secXform3 = curXf;
								int num19 = curSec;
								int num20 = boxTint;
								float num21 = boxTintK;
								curXf = secXform;
								curSec = num6;
								boxTint = 0;
								boxTintK = 0f;
								EmitBox(j * 4 + num17, y, i * 4 + num16, j * 4 + num17 + 1, y2, i * 4 + num16 + 1);
								curXf = secXform3;
								curSec = num19;
								boxTint = num20;
								boxTintK = num21;
							}
							EmitBox(j * 4 + num17, y, i * 4 + num16, j * 4 + num17 + 1, y2, i * 4 + num16 + 1);
							boxCov = 1f;
						}
					}
				}
			}
		}
	}

	private bool RunFree(int dx, int dz, int dzEnd)
	{
		for (int i = dz; i <= dzEnd; i++)
		{
			int num = i * 4 + dx;
			if (!cov[num] || used[num])
			{
				return false;
			}
		}
		return true;
	}

	private void EmitBox(float x0, float y0, float z0, float x1, float y1, float z1)
	{
		boxes.Add(new float[11]
		{
			x0, y0, z0, x1, y1, z1, curXf.C, curXf.S, curXf.Tx, curXf.Tz,
			curSec
		});
		SetCorner(0, x0, y0, z0);
		SetCorner(1, x1, y0, z0);
		SetCorner(2, x1, y1, z0);
		SetCorner(3, x0, y1, z0);
		SetCorner(4, x0, y0, z1);
		SetCorner(5, x1, y0, z1);
		SetCorner(6, x1, y1, z1);
		SetCorner(7, x0, y1, z1);
		Face(3, 7, 6, 2, 0f, 1f, 0f);
		Face(0, 1, 5, 4, 0f, -1f, 0f);
		Face(0, 4, 7, 3, -1f, 0f, 0f);
		Face(1, 2, 6, 5, 1f, 0f, 0f);
		Face(0, 3, 2, 1, 0f, 0f, -1f);
		Face(4, 5, 6, 7, 0f, 0f, 1f);
	}

	private void Face(int a, int b, int c, int d, float nx, float ny, float nz)
	{
		float num = nx * cosY - nz * sinY;
		float num2 = nx * sinY + nz * cosY;
		float num3 = ny * cosP + num2 * sinP;
		float num4 = (0f - ny) * sinP + num2 * cosP;
		if (!(num4 >= 0f))
		{
			float num5 = -0.42f;
			float num6 = 0.76f;
			float num7 = -0.5f;
			float num8 = (float)Math.Sqrt(num5 * num5 + num6 * num6 + num7 * num7);
			num5 /= num8;
			num6 /= num8;
			num7 /= num8;
			float num9 = num * num5 + num3 * num6 + num4 * num7;
			if (num9 < 0f)
			{
				num9 = 0f;
			}
			float num10 = 0.4f + 0.6f * num9;
			int num11 = Shade(-3552060, num10);
			if (ny > 0.5f)
			{
				num11 = Shade(-2565166, Math.Min(1.15f, num10 + 0.06f));
			}
			if (boxTint != 0)
			{
				num11 = BlendTo(num11, boxTint, boxTintK);
			}
			Tri(a, b, c, num11);
			Tri(a, c, d, num11);
		}
	}

	private static int BlendTo(int a, int b, float t)
	{
		int num = (a >> 16) & 0xFF;
		int num2 = (a >> 8) & 0xFF;
		int num3 = a & 0xFF;
		int num4 = (b >> 16) & 0xFF;
		int num5 = (b >> 8) & 0xFF;
		int num6 = b & 0xFF;
		int num7 = (int)((float)num + (float)(num4 - num) * t);
		int num8 = (int)((float)num2 + (float)(num5 - num2) * t);
		int num9 = (int)((float)num3 + (float)(num6 - num3) * t);
		return -16777216 | (num7 << 16) | (num8 << 8) | num9;
	}

	private static int Shade(int rgb, float k)
	{
		int num = (int)((float)((rgb >> 16) & 0xFF) * k);
		int num2 = (int)((float)((rgb >> 8) & 0xFF) * k);
		int num3 = (int)((float)(rgb & 0xFF) * k);
		if (num > 255)
		{
			num = 255;
		}
		if (num2 > 255)
		{
			num2 = 255;
		}
		if (num3 > 255)
		{
			num3 = 255;
		}
		return -16777216 | (num << 16) | (num2 << 8) | num3;
	}

	private void Tri(int ia, int ib, int ic, int color)
	{
		float num = vx2[ia];
		float num2 = vy2[ia];
		float num3 = vz2[ia];
		float num4 = vx2[ib];
		float num5 = vy2[ib];
		float num6 = vz2[ib];
		float num7 = vx2[ic];
		float num8 = vy2[ic];
		float num9 = vz2[ic];
		float num10 = (num4 - num) * (num8 - num2) - (num5 - num2) * (num7 - num);
		if (Math.Abs(num10) < 1E-05f)
		{
			return;
		}
		int num11 = (int)Math.Floor(Math.Min(num, Math.Min(num4, num7)));
		int num12 = (int)Math.Ceiling(Math.Max(num, Math.Max(num4, num7)));
		int num13 = (int)Math.Floor(Math.Min(num2, Math.Min(num5, num8)));
		int num14 = (int)Math.Ceiling(Math.Max(num2, Math.Max(num5, num8)));
		if (num12 < 0 || num14 < 0 || num11 >= 1248 || num13 >= 530)
		{
			return;
		}
		if (num11 < 0)
		{
			num11 = 0;
		}
		if (num13 < 0)
		{
			num13 = 0;
		}
		if (num12 > 1247)
		{
			num12 = 1247;
		}
		if (num14 > 529)
		{
			num14 = 529;
		}
		float num15 = 1f / num10;
		for (int i = num13; i <= num14; i++)
		{
			float num16 = (float)i + 0.5f;
			int num17 = i * 1248;
			for (int j = num11; j <= num12; j++)
			{
				float num18 = (float)j + 0.5f;
				float num19 = (num7 - num4) * (num16 - num5) - (num8 - num5) * (num18 - num4);
				float num20 = (num - num7) * (num16 - num8) - (num2 - num8) * (num18 - num7);
				float num21 = (num4 - num) * (num16 - num2) - (num5 - num2) * (num18 - num);
				float num22 = num19 * num15;
				float num23 = num20 * num15;
				float num24 = num21 * num15;
				if (num22 < -0.0001f || num23 < -0.0001f || num24 < -0.0001f)
				{
					continue;
				}
				float num25 = num22 * num3 + num23 * num6 + num24 * num9;
				if (!(num25 >= zbuf[num17 + j]))
				{
					zbuf[num17 + j] = num25;
					if (boxCov >= 0.995f)
					{
						big[num17 + j] = color;
					}
					else
					{
						big[num17 + j] = BlendTo(big[num17 + j], color, boxCov);
					}
				}
			}
		}
	}

	private void DrawMarks()
	{
		List<float[]> edges = src.Edges;
		for (int i = 0; i < edges.Count; i++)
		{
			MarkPolyline(edges[i], -4955873);
		}
		if (src.Mode == RefineMode.Edge)
		{
			int[] array = src.EdgePaintCis();
			for (int j = 0; j < array.Length; j++)
			{
				MarkEdgeCell(array[j] % src.Gw, array[j] / src.Gw, -15798);
			}
		}
		if (src.Curve != null && src.Mode != RefineMode.Erase && src.Mode != RefineMode.Edge)
		{
			MarkPolyline(src.Curve, -11702);
		}
	}

	private void MarkEdgeCell(int gx, int gz, int color)
	{
		float ox = (float)gx + 0.5f;
		float oz = (float)gz + 0.5f;
		float num = src.TopAt(ox, oz);
		if (src.Sections != null && src.Sections.Count > 0)
		{
			SecXform[] array = src.Spaces();
			int num2 = SecTree.DeepestIndex(src.Sections, array, ox, oz);
			if (num2 >= 0 && num2 < array.Length)
			{
				array[num2].Apply(ox, oz, out ox, out oz);
			}
		}
		Project(ox, num + 0.8f, oz, out var sx, out var sy, out var _);
		int num3 = 2;
		int num4 = (int)sx - num3;
		int num5 = (int)sy - num3;
		for (int i = num5; i <= num5 + 2 * num3; i++)
		{
			if (i < 0 || i >= 530)
			{
				continue;
			}
			int num6 = i * 1248;
			for (int j = num4; j <= num4 + 2 * num3; j++)
			{
				if (j >= 0 && j < 1248)
				{
					big[num6 + j] = color;
				}
			}
		}
	}

	private void MarkPolyline(float[] pts, int color)
	{
		if (pts == null || pts.Length < 4)
		{
			return;
		}
		for (int i = 0; i + 3 < pts.Length; i += 2)
		{
			float num = pts[i];
			float num2 = pts[i + 1];
			float num3 = pts[i + 2];
			float num4 = pts[i + 3];
			int num5 = (int)Math.Ceiling(Math.Max(Math.Abs(num3 - num), Math.Abs(num4 - num2)) * 3f) + 1;
			if (num5 > 512)
			{
				num5 = 512;
			}
			for (int j = 0; j < num5; j++)
			{
				float num6 = (float)j / (float)Math.Max(1, num5 - 1);
				MarkPoint(num + (num3 - num) * num6, num2 + (num4 - num2) * num6, color);
			}
		}
	}

	private void MarkPoint(float x, float z, int color)
	{
		int num = (int)Math.Floor(x / 4f);
		int num2 = (int)Math.Floor(z / 4f);
		if (num < 0 || num2 < 0 || num >= src.VoxGw || num2 >= src.VoxGh)
		{
			return;
		}
		int num3 = num2 * src.VoxGw + num;
		int num4 = src.ColHi[num3];
		if (num4 < 0)
		{
			return;
		}
		if (src.Sections != null && src.Sections.Count > 0)
		{
			SecXform[] array = src.Spaces();
			int num5 = SecTree.DeepestIndex(src.Sections, array, x, z);
			if (num5 >= 0 && num5 < array.Length)
			{
				array[num5].Apply(x, z, out x, out z);
			}
		}
		float y = (float)(num4 - src.MinLo + 1) * 4f + 0.35f;
		Project(x, y, z, out var sx, out var sy, out var _);
		int num6 = 3;
		int num7 = (int)sx - num6;
		int num8 = (int)sy - num6;
		for (int i = num8; i <= num8 + 2 * num6; i++)
		{
			if (i < 0 || i >= 530)
			{
				continue;
			}
			int num9 = i * 1248;
			for (int j = num7; j <= num7 + 2 * num6; j++)
			{
				if (j >= 0 && j < 1248)
				{
					big[num9 + j] = color;
				}
			}
		}
	}

	private void ScreenRay(int mx, int my, out float ox, out float oy, out float oz, out float dx, out float dy, out float dz)
	{
		float num = (float)base.Bounds.renderX;
		float num2 = (float)base.Bounds.renderY;
		float num3 = (float)base.Bounds.OuterWidth;
		float num4 = (float)base.Bounds.OuterHeight;
		float num5 = ((float)mx - (num + 3f)) / (num3 - 6f) * 1248f;
		float num6 = ((float)my - (num2 + 3f)) / (num4 - 6f) * 530f;
		float num7 = ((pscale < 0.0001f) ? 0.0001f : pscale);
		float num8 = (num5 - 624f - panX) / num7;
		float num9 = (265f - num6 + panY) / num7;
		float num10 = num8;
		float num11 = num9 * cosP - -4096f * sinP;
		float num12 = num9 * sinP + -4096f * cosP;
		float num13 = 0f;
		float num14 = 0f - sinP;
		float num15 = cosP;
		ox = num10 * cosY + num12 * sinY + mcx;
		oy = num11 + mcy;
		oz = (0f - num10) * sinY + num12 * cosY + mcz;
		dx = num13 * cosY + num15 * sinY;
		dy = num14;
		dz = (0f - num13) * sinY + num15 * cosY;
	}

	private bool RayModel(float rx0, float ry0, float rz0, float dx, float dy, float dz, out float hx, out float hy, out float hz)
	{
		int hitBox;
		return RayModel(rx0, ry0, rz0, dx, dy, dz, out hx, out hy, out hz, out hitBox);
	}

	private bool RayModel(float rx0, float ry0, float rz0, float dx, float dy, float dz, out float hx, out float hy, out float hz, out int hitBox)
	{
		hx = (hy = (hz = 0f));
		hitBox = -1;
		float num = float.MaxValue;
		bool flag = false;
		for (int i = 0; i < boxes.Count; i++)
		{
			float[] array = boxes[i];
			float num2 = rx0;
			float num3 = rz0;
			float num4 = dx;
			float num5 = dz;
			if (!(Math.Abs(array[6] - 1f) < 1E-05f) || !(Math.Abs(array[7]) < 1E-05f) || !(Math.Abs(array[8]) < 0.0001f) || !(Math.Abs(array[9]) < 0.0001f))
			{
				float num6 = array[6];
				float num7 = array[7];
				float num8 = array[8];
				float num9 = array[9];
				float num10 = num2 - num8;
				float num11 = num3 - num9;
				num2 = num6 * num10 + num7 * num11;
				num3 = (0f - num7) * num10 + num6 * num11;
				float num12 = num4;
				float num13 = num5;
				num4 = num6 * num12 + num7 * num13;
				num5 = (0f - num7) * num12 + num6 * num13;
			}
			float tmin = 0f;
			float tmax = 1E+09f;
			if (Slab(num2, array[0], array[3], num4, ref tmin, ref tmax) && Slab(ry0, array[1], array[4], dy, ref tmin, ref tmax) && Slab(num3, array[2], array[5], num5, ref tmin, ref tmax) && tmin < num)
			{
				num = tmin;
				flag = true;
				hitBox = i;
			}
		}
		if (!flag)
		{
			return false;
		}
		hx = rx0 + dx * num;
		hy = ry0 + dy * num;
		hz = rz0 + dz * num;
		return true;
	}

	private static bool Slab(float ox, float lo, float hi, float d, ref float tmin, ref float tmax)
	{
		if (Math.Abs(d) < 1E-06f)
		{
			if (ox >= lo)
			{
				return ox <= hi;
			}
			return false;
		}
		float num = (lo - ox) / d;
		float num2 = (hi - ox) / d;
		if (num > num2)
		{
			float num3 = num;
			num = num2;
			num2 = num3;
		}
		if (num > tmin)
		{
			tmin = num;
		}
		if (num2 < tmax)
		{
			tmax = num2;
		}
		return tmin <= tmax;
	}

	private bool RayPlane(int mx, int my, float planeY, out float px, out float pz)
	{
		px = (pz = 0f);
		ScreenRay(mx, my, out var ox, out var oy, out var oz, out var dx, out var dy, out var dz);
		if (Math.Abs(dy) < 0.0001f)
		{
			return false;
		}
		float num = (planeY - oy) / dy;
		if (num < 0f)
		{
			return false;
		}
		px = ox + dx * num;
		pz = oz + dz * num;
		return true;
	}

	private void DrawSections()
	{
		if (src.Sections == null)
		{
			return;
		}
		src.ClearQuads();
		float y = (float)src.ThkSub + 0.5f;
		bool[] array = new bool[src.Sections.Count];
		WeaponSections.Sec sec = src.SelectedSection;
		int num = 0;
		while (sec != null && num++ < 64)
		{
			int num2 = src.Sections.IndexOf(sec);
			if (num2 < 0)
			{
				break;
			}
			array[num2] = true;
			int parent = sec.Parent;
			sec = ((parent >= 0 && parent < src.Sections.Count) ? src.Sections[parent] : null);
		}
		if (src.SelectedSection == null)
		{
			for (int i = 0; i < array.Length; i++)
			{
				array[i] = true;
			}
		}
		for (int j = 0; j < src.Sections.Count; j++)
		{
			WeaponSections.Sec sec2 = src.Sections[j];
			if (sec2 == null)
			{
				continue;
			}
			bool flag = sec2 == src.SelectedSection;
			float[] xs = new float[4];
			float[] ys = new float[4];
			SecCornerBuf(sec2, sec2.X0, sec2.Z0, y, 0, xs, ys);
			SecCornerBuf(sec2, sec2.X1, sec2.Z0, y, 1, xs, ys);
			SecCornerBuf(sec2, sec2.X1, sec2.Z1, y, 2, xs, ys);
			SecCornerBuf(sec2, sec2.X0, sec2.Z1, y, 3, xs, ys);
			src.SetQuad(j, xs, ys);
			if (flag && (Math.Abs(sec2.OffX) > 0.01f || Math.Abs(sec2.OffZ) > 0.01f))
			{
				float[] array2 = new float[4];
				float[] array3 = new float[4];
				SecXform secXform = src.ParentSpaceOf(sec2);
				float[] array4 = new float[4] { sec2.X0, sec2.X1, sec2.X1, sec2.X0 };
				float[] array5 = new float[4] { sec2.Z0, sec2.Z0, sec2.Z1, sec2.Z1 };
				for (int k = 0; k < 4; k++)
				{
					secXform.Apply(array4[k], array5[k], out var ox, out var oz);
					Project(ox, y, oz, out array2[k], out array3[k], out var _);
				}
				for (int l = 0; l < 4; l++)
				{
					int num3 = (l + 1) & 3;
					LineBuf(array2[l], array3[l], array2[num3], array3[num3], -7696490, 0.75f, 1);
				}
			}
			if (flag || array[j])
			{
				int color = (flag ? (-678365) : (-8407297));
				float a = (flag ? 1f : 0.35f);
				int th = ((!flag) ? 1 : 3);
				SecXform xf = src.SpaceOf(sec2);
				List<float> list = new List<float>();
				List<float> list2 = new List<float>();
				EdgeBuf(xf, sec2.X0, sec2.Z0, sec2.X1, sec2.Z0, list, list2);
				EdgeBuf(xf, sec2.X1, sec2.Z0, sec2.X1, sec2.Z1, list, list2);
				EdgeBuf(xf, sec2.X1, sec2.Z1, sec2.X0, sec2.Z1, list, list2);
				EdgeBuf(xf, sec2.X0, sec2.Z1, sec2.X0, sec2.Z0, list, list2);
				for (int m = 0; m + 1 < list.Count; m++)
				{
					LineBuf(list[m], list2[m], list[m + 1], list2[m + 1], color, a, th);
				}
			}
		}
		if (src.SelectedSection != null)
		{
			DrawGizmo(src.SelectedSection);
		}
	}

	private void SecCornerBuf(WeaponSections.Sec s, float lx, float lz, float y, int i, float[] xs, float[] ys)
	{
		SecWorld(s, lx, lz, out var wx, out var wz);
		Project(wx, y, wz, out xs[i], out ys[i], out var _);
	}

	private void EdgeBuf(SecXform xf, float ax, float az, float bx, float bz, List<float> xs, List<float> ys)
	{
		int num = (int)Math.Ceiling(Math.Max(Math.Abs(bx - ax), Math.Abs(bz - az)) / 4f);
		if (num < 1)
		{
			num = 1;
		}
		if (num > 512)
		{
			num = 512;
		}
		float num2 = src.ThkSub;
		for (int i = 0; i <= num; i++)
		{
			float num3 = (float)i / (float)num;
			float x = ax + (bx - ax) * num3;
			float z = az + (bz - az) * num3;
			xf.Apply(x, z, out var ox, out var oz);
			float num4 = src.TopAt(x, z);
			if (Math.Abs(num4 - (float)src.ThkSub) < 0.01f)
			{
				num4 = num2;
			}
			else
			{
				num2 = num4;
			}
			Project(ox, num4 + 0.6f, oz, out var sx, out var sy, out var _);
			xs.Add(sx);
			ys.Add(sy);
		}
	}

	private void DrawGizmo(WeaponSections.Sec s)
	{
		GizmoBasis(s, out var cx, out var cy, out var xux, out var xuy, out var zux, out var zuy, out var _, out var _);
		int color = GizColor(Giz.MoveX, -1153434);
		int color2 = GizColor(Giz.MoveZ, -1201566);
		int color3 = GizColor(Giz.Rotate, -26046);
		int color4 = GizColor(Giz.MovePlane, -8925323);
		float ringY = RingY;
		src.SpaceOf(s).Apply(s.PivotX, s.PivotZ, out var ox2, out var oz);
		Project(ox2, ringY, oz, out var _, out var sy, out var d);
		float num = 82.66667f / Math.Max(0.0001f, pscale);
		bool flag = false;
		float x = 0f;
		float y = 0f;
		for (int i = 0; i <= 96; i++)
		{
			float num2 = (float)((double)i * Math.PI * 2.0 / 96.0);
			Project(ox2 + (float)Math.Cos(num2) * num, ringY, oz + (float)Math.Sin(num2) * num, out var sx2, out var sy2, out var d2);
			if (flag)
			{
				bool flag2 = d2 < d;
				LineBuf(x, y, sx2, sy2, color3, flag2 ? 0.95f : 0.35f, flag2 ? 4 : 2);
			}
			x = sx2;
			y = sy2;
			flag = true;
		}
		float num3 = s.Angle * (float)Math.PI / 180f;
		int num4 = Math.Max(2, (int)(Math.Abs(s.Angle) / 1.5f) + 2);
		bool flag3 = false;
		float x2 = 0f;
		float y2 = 0f;
		for (int j = 0; j <= num4; j++)
		{
			float num5 = num3 * (float)j / (float)num4;
			Project(ox2 + (float)Math.Cos(num5) * num, ringY, oz + (float)Math.Sin(num5) * num, out var sx3, out var sy3, out sy);
			if (flag3)
			{
				LineBuf(x2, y2, sx3, sy3, color3, 1f, 6);
			}
			x2 = sx3;
			y2 = sy3;
			flag3 = true;
		}
		Project(ox2 + (float)Math.Cos(num3) * num, ringY, oz + (float)Math.Sin(num3) * num, out var sx4, out var sy4, out sy);
		PlotBuf(sx4, sy4, -15460324, 1f, 1);
		DiscBuf(sx4, sy4, 17.333334f, -15460324, 1f);
		DiscBuf(sx4, sy4, 12f, color3, 1f);
		float[] array = new float[4];
		float[] array2 = new float[4];
		if (PlaneQuadBuf(s, array, array2))
		{
			FillQuadBuf(array, array2, color4, 0.3f);
			for (int k = 0; k < 4; k++)
			{
				int num6 = (k + 1) & 3;
				LineBuf(array[k], array2[k], array[num6], array2[num6], color4, 1f, 4);
			}
		}
		ArrowBuf(cx, cy, xux, xuy, 122.66667f, color);
		ArrowBuf(cx, cy, zux, zuy, 122.66667f, color2);
		DiscBuf(cx, cy, 8.666667f, -15460324, 1f);
		DiscBuf(cx, cy, 6f, -11150849, 1f);
	}

	private void DiscBuf(float cx, float cy, float r, int color, float a)
	{
		int num = Math.Max(0, (int)(cx - r));
		int num2 = Math.Min(1247, (int)(cx + r) + 1);
		int num3 = Math.Max(0, (int)(cy - r));
		int num4 = Math.Min(529, (int)(cy + r) + 1);
		float num5 = r * r;
		for (int i = num3; i <= num4; i++)
		{
			float num6 = (float)i + 0.5f - cy;
			int num7 = i * 1248;
			for (int j = num; j <= num2; j++)
			{
				float num8 = (float)j + 0.5f - cx;
				if (!(num8 * num8 + num6 * num6 > num5))
				{
					BlendPx(num7 + j, color, a);
				}
			}
		}
	}

	private int GizColor(Giz g, int baseColor)
	{
		if (opGiz != g && (opGiz != Giz.None || hoverGiz != g))
		{
			return baseColor;
		}
		return -11150849;
	}

	private bool PlaneQuadBuf(WeaponSections.Sec s, float[] xs, float[] ys)
	{
		float ringY = RingY;
		float num = 122.66667f / Math.Max(0.0001f, pscale);
		float num2 = 0.34f * num;
		float num3 = 0.62f * num;
		float num4 = (float)(s.X0 + s.X1) * 0.5f;
		float num5 = (float)(s.Z0 + s.Z1) * 0.5f;
		SecXform secXform = src.SpaceOf(s);
		float[] array = new float[4] { num2, num3, num3, num2 };
		float[] array2 = new float[4] { num2, num2, num3, num3 };
		for (int i = 0; i < 4; i++)
		{
			secXform.Apply(num4 + array[i], num5 + array2[i], out var ox, out var oz);
			Project(ox, ringY, oz, out xs[i], out ys[i], out var _);
			if (float.IsNaN(xs[i]) || float.IsNaN(ys[i]))
			{
				return false;
			}
		}
		return true;
	}

	private void ArrowBuf(float cx, float cy, float ux, float uy, float len, int color)
	{
		float num = 0f - uy;
		float num2 = cx + ux * (len - 32f);
		float num3 = cy + uy * (len - 32f);
		float num4 = cx + ux * len;
		float num5 = cy + uy * len;
		LineBuf(cx, cy, num2, num3, -15460324, 0.9f, 12);
		LineBuf(cx, cy, num2, num3, color, 1f, 6);
		TriBuf(num4 + ux * 2f, num5 + uy * 2f, num2 + num * 16.666668f, num3 + ux * 16.666668f, num2 - num * 16.666668f, num3 - ux * 16.666668f, -15460324, 1f);
		TriBuf(num4, num5, num2 + num * 14.666667f, num3 + ux * 14.666667f, num2 - num * 14.666667f, num3 - ux * 14.666667f, color, 1f);
	}

	private void TriBuf(float ax, float ay, float bx, float by, float cx, float cy, int color, float a)
	{
		float num = Math.Min(ax, Math.Min(bx, cx));
		float num2 = Math.Max(ax, Math.Max(bx, cx));
		float num3 = Math.Min(ay, Math.Min(by, cy));
		float num4 = Math.Max(ay, Math.Max(by, cy));
		int num5 = Math.Max(0, (int)num);
		int num6 = Math.Min(1247, (int)num2 + 1);
		int num7 = Math.Max(0, (int)num3);
		int num8 = Math.Min(529, (int)num4 + 1);
		float num9 = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy);
		if (Math.Abs(num9) < 1E-06f)
		{
			return;
		}
		for (int i = num7; i <= num8; i++)
		{
			float num10 = (float)i + 0.5f;
			int num11 = i * 1248;
			for (int j = num5; j <= num6; j++)
			{
				float num12 = (float)j + 0.5f;
				float num13 = ((by - cy) * (num12 - cx) + (cx - bx) * (num10 - cy)) / num9;
				float num14 = ((cy - ay) * (num12 - cx) + (ax - cx) * (num10 - cy)) / num9;
				float num15 = 1f - num13 - num14;
				if (!(num13 < 0f) && !(num14 < 0f) && !(num15 < 0f))
				{
					BlendPx(num11 + j, color, a);
				}
			}
		}
	}

	private static bool PointInQuad(float[] xs, float[] ys, float mx, float my)
	{
		bool flag = false;
		bool flag2 = false;
		for (int i = 0; i < 4; i++)
		{
			int num = (i + 1) & 3;
			float num2 = (xs[num] - xs[i]) * (my - ys[i]) - (ys[num] - ys[i]) * (mx - xs[i]);
			if (num2 > 0.01f)
			{
				flag = true;
			}
			else if (num2 < -0.01f)
			{
				flag2 = true;
			}
			if (flag & flag2)
			{
				return false;
			}
		}
		return true;
	}

	private void BlendPx(int i, int color, float a)
	{
		int num = big[i];
		int num2 = (num >> 16) & 0xFF;
		int num3 = (num >> 8) & 0xFF;
		int num4 = num & 0xFF;
		int num5 = (color >> 16) & 0xFF;
		int num6 = (color >> 8) & 0xFF;
		int num7 = color & 0xFF;
		num2 = (int)((float)num2 + (float)(num5 - num2) * a);
		num3 = (int)((float)num3 + (float)(num6 - num3) * a);
		num4 = (int)((float)num4 + (float)(num7 - num4) * a);
		big[i] = -16777216 | (num2 << 16) | (num3 << 8) | num4;
	}

	private void PlotBuf(float x, float y, int color, float a, int th)
	{
		if (th < 1)
		{
			th = 1;
		}
		int num = (int)x - th / 2;
		int num2 = (int)y - th / 2;
		for (int i = num2; i < num2 + th; i++)
		{
			if (i < 0 || i >= 530)
			{
				continue;
			}
			int num3 = i * 1248;
			for (int j = num; j < num + th; j++)
			{
				if (j >= 0 && j < 1248)
				{
					BlendPx(num3 + j, color, a);
				}
			}
		}
	}

	private void LineBuf(float x0, float y0, float x1, float y1, int color, float a, int th)
	{
		float num = x1 - x0;
		float num2 = y1 - y0;
		int num3 = (int)Math.Ceiling(Math.Max(Math.Abs(num), Math.Abs(num2))) + 1;
		if (num3 < 1)
		{
			num3 = 1;
		}
		if (num3 > 4000)
		{
			num3 = 4000;
		}
		for (int i = 0; i <= num3; i++)
		{
			float num4 = (float)i / (float)num3;
			PlotBuf(x0 + num * num4, y0 + num2 * num4, color, a, th);
		}
	}

	private void FillQuadBuf(float[] xs, float[] ys, int color, float a)
	{
		float num = float.MaxValue;
		float num2 = float.MinValue;
		for (int i = 0; i < 4; i++)
		{
			if (ys[i] < num)
			{
				num = ys[i];
			}
			if (ys[i] > num2)
			{
				num2 = ys[i];
			}
		}
		int num3 = Math.Max(0, (int)num);
		int num4 = Math.Min(529, (int)num2 + 1);
		if (num4 < num3)
		{
			return;
		}
		float[] array = new float[4];
		for (int j = num3; j <= num4; j++)
		{
			float num5 = (float)j + 0.5f;
			int num6 = 0;
			for (int k = 0; k < 4; k++)
			{
				int num7 = (k + 1) & 3;
				float num8 = ys[k];
				float num9 = ys[num7];
				if ((num5 >= num8 && num5 < num9) || (num5 >= num9 && num5 < num8))
				{
					float num10 = (num5 - num8) / (num9 - num8);
					array[num6++] = xs[k] + (xs[num7] - xs[k]) * num10;
					if (num6 >= 4)
					{
						break;
					}
				}
			}
			if (num6 < 2)
			{
				continue;
			}
			for (int l = 0; l < num6 - 1; l++)
			{
				for (int m = 0; m < num6 - 1 - l; m++)
				{
					if (array[m] > array[m + 1])
					{
						float num11 = array[m];
						array[m] = array[m + 1];
						array[m + 1] = num11;
					}
				}
			}
			for (int n = 0; n + 1 < num6; n += 2)
			{
				int num12 = Math.Max(0, (int)array[n]);
				int num13 = Math.Min(1247, (int)array[n + 1]);
				int num14 = j * 1248;
				for (int num15 = num12; num15 <= num13; num15++)
				{
					BlendPx(num14 + num15, color, a);
				}
			}
		}
	}

	private bool SnapCell(float x, float z, out int gx, out int gz)
	{
		gx = (int)Math.Floor(x);
		gz = (int)Math.Floor(z);
		if (src.IsSolidCell(gx, gz))
		{
			return true;
		}
		float num = 1E+09f;
		int num2 = -1;
		int num3 = -1;
		for (int i = -2; i <= 2; i++)
		{
			for (int j = -2; j <= 2; j++)
			{
				int num4 = gx + j;
				int num5 = gz + i;
				if (src.IsSolidCell(num4, num5))
				{
					float num6 = (float)num4 + 0.5f - x;
					float num7 = (float)num5 + 0.5f - z;
					float num8 = num6 * num6 + num7 * num7;
					if (num8 < num)
					{
						num = num8;
						num2 = num4;
						num3 = num5;
					}
				}
			}
		}
		if (num2 < 0)
		{
			return false;
		}
		gx = num2;
		gz = num3;
		return true;
	}

	private void HandleScreen(WeaponSections.Sec s, out float sx, out float sy)
	{
		src.SpaceOf(s).Apply(s.PivotX, s.PivotZ, out var ox, out var oz);
		Project(ox, src.ThkSub, oz, out var sx2, out var sy2, out var _);
		BufToScreen(sx2, sy2, (float)base.Bounds.renderX, (float)base.Bounds.renderY, (float)base.Bounds.OuterWidth, (float)base.Bounds.OuterHeight, out sx, out sy);
	}

	private void ScreenToBuf(int mx, int my, out float bx, out float by)
	{
		float num = (float)base.Bounds.renderX;
		float num2 = (float)base.Bounds.renderY;
		float num3 = (float)base.Bounds.OuterWidth;
		float num4 = (float)base.Bounds.OuterHeight;
		bx = ((float)mx - (num + 3f)) / (num3 - 6f) * 1248f;
		by = ((float)my - (num2 + 3f)) / (num4 - 6f) * 530f;
	}

	private void SecWorld(WeaponSections.Sec s, float lx, float lz, out float wx, out float wz)
	{
		src.SpaceOf(s).Apply(lx, lz, out wx, out wz);
	}

	private void GizmoBasis(WeaponSections.Sec s, out float cx, out float cy, out float xux, out float xuy, out float zux, out float zuy, out float ox, out float oy)
	{
		float ringY = RingY;
		float lx = (float)(s.X0 + s.X1) * 0.5f;
		float lz = (float)(s.Z0 + s.Z1) * 0.5f;
		SecWorld(s, lx, lz, out var wx, out var wz);
		Project(wx, ringY, wz, out cx, out cy, out var d);
		src.SpaceOf(s).Vec(1f, 0f, out var ox2, out var oz);
		Project(wx + ox2, ringY, wz + oz, out var sx, out var sy, out d);
		float num = sx - cx;
		float num2 = sy - cy;
		float num3 = (float)Math.Sqrt(num * num + num2 * num2);
		if (num3 < 0.0001f)
		{
			num = 1f;
			num2 = 0f;
			num3 = 1f;
		}
		xux = num / num3;
		xuy = num2 / num3;
		src.SpaceOf(s).Vec(0f, 1f, out ox2, out oz);
		Project(wx + ox2, ringY, wz + oz, out sx, out sy, out d);
		num = sx - cx;
		num2 = sy - cy;
		num3 = (float)Math.Sqrt(num * num + num2 * num2);
		if (num3 < 0.0001f)
		{
			num = 0f;
			num2 = 1f;
			num3 = 1f;
		}
		zux = num / num3;
		zuy = num2 / num3;
		SecWorld(s, s.PivotX, s.PivotZ, out var wx2, out var wz2);
		Project(wx2, ringY, wz2, out ox, out oy, out d);
	}

	private Giz HitGizmo(WeaponSections.Sec s, float mx, float my)
	{
		GizmoBasis(s, out var cx, out var cy, out var xux, out var xuy, out var zux, out var zuy, out var _, out var _);
		float[] xs = new float[4];
		float[] ys = new float[4];
		if (PlaneQuadBuf(s, xs, ys) && PointInQuad(xs, ys, mx, my))
		{
			return Giz.MovePlane;
		}
		float num = 17.333334f;
		Giz result = Giz.None;
		float ringY = RingY;
		float num2 = 82.66667f / Math.Max(0.0001f, pscale);
		src.SpaceOf(s).Apply(s.PivotX, s.PivotZ, out var ox2, out var oz);
		float num3 = s.Angle * (float)Math.PI / 180f;
		Project(ox2 + (float)Math.Cos(num3) * num2, ringY, oz + (float)Math.Sin(num3) * num2, out var sx, out var sy, out var d);
		if (Dist(mx, my, sx, sy) < 20f)
		{
			return Giz.Rotate;
		}
		float ax = 0f;
		float ay = 0f;
		bool flag = false;
		for (int i = 0; i <= 48; i++)
		{
			float num4 = (float)((double)i * Math.PI * 2.0 / 48.0);
			Project(ox2 + (float)Math.Cos(num4) * num2, ringY, oz + (float)Math.Sin(num4) * num2, out var sx2, out var sy2, out d);
			if (flag)
			{
				float num5 = DistToSeg(mx, my, ax, ay, sx2, sy2);
				if (num5 < num)
				{
					num = num5;
					result = Giz.Rotate;
				}
			}
			ax = sx2;
			ay = sy2;
			flag = true;
		}
		float num6 = DistToSeg(mx, my, cx, cy, cx + xux * 122.66667f, cy + xuy * 122.66667f);
		if (num6 < num)
		{
			num = num6;
			result = Giz.MoveX;
		}
		num6 = DistToSeg(mx, my, cx, cy, cx + zux * 122.66667f, cy + zuy * 122.66667f);
		if (num6 < num)
		{
			num = num6;
			result = Giz.MoveZ;
		}
		return result;
	}

	private static float Dist(float ax, float ay, float bx, float by)
	{
		float num = ax - bx;
		float num2 = ay - by;
		return (float)Math.Sqrt(num * num + num2 * num2);
	}

	private static float Dist2(float ax, float ay, float bx, float by)
	{
		float num = ax - bx;
		float num2 = ay - by;
		return num * num + num2 * num2;
	}

	private static float DistToSeg(float px, float py, float ax, float ay, float bx, float by)
	{
		float num = bx - ax;
		float num2 = by - ay;
		float num3 = num * num + num2 * num2;
		float num4 = ((num3 < 1E-06f) ? 0f : (((px - ax) * num + (py - ay) * num2) / num3));
		if (num4 < 0f)
		{
			num4 = 0f;
		}
		if (num4 > 1f)
		{
			num4 = 1f;
		}
		return Dist(px, py, ax + num * num4, ay + num2 * num4);
	}

	private void UpdateHover(int mx, int my)
	{
		hoverOk = false;
		hoverCellOk = false;
		if (!((GuiElement)this).IsPositionInside(mx, my))
		{
			return;
		}
		ScreenRay(mx, my, out var ox, out var oy, out var oz, out var dx, out var dy, out var dz);
		if (RayModel(ox, oy, oz, dx, dy, dz, out var hx, out var hy, out var hz))
		{
			Project(hx, hy, hz, out var sx, out var sy, out var _);
			hoverPx = sx;
			hoverPy = sy;
			hoverOk = true;
			if (Mode == RefineMode.Edge && CursorCell(mx, my, out var gx, out var gz))
			{
				hoverCellOk = true;
				hoverGx = gx;
				hoverGz = gz;
			}
		}
	}

	private bool CursorSource(int mx, int my, out float sx, out float sz, out int space)
	{
		sx = (sz = 0f);
		space = -1;
		ScreenRay(mx, my, out var ox, out var oy, out var oz, out var dx, out var dy, out var dz);
		if (!RayModel(ox, oy, oz, dx, dy, dz, out var hx, out var _, out var hz, out var hitBox))
		{
			return false;
		}
		if (hitBox < 0 || hitBox >= boxes.Count)
		{
			return false;
		}
		float[] array = boxes[hitBox];
		sx = hx;
		sz = hz;
		if (!(Math.Abs(array[6] - 1f) < 1E-05f) || !(Math.Abs(array[7]) < 1E-05f) || !(Math.Abs(array[8]) < 0.0001f) || !(Math.Abs(array[9]) < 0.0001f))
		{
			float num = array[6];
			float num2 = array[7];
			float num3 = array[8];
			float num4 = array[9];
			float num5 = sx - num3;
			float num6 = sz - num4;
			sx = num * num5 + num2 * num6;
			sz = (0f - num2) * num5 + num * num6;
		}
		space = ((array.Length > 10) ? ((int)array[10]) : (-1));
		return true;
	}

	private bool PaintLine(int gx, int gz, bool on)
	{
		bool result = false;
		if (!paintLastOk)
		{
			if (Mode == RefineMode.Edge)
			{
				return src.SetEdgeCell(gx, gz, on);
			}
			return src.SetEraseCell(gx, gz, on);
		}
		int num = paintLastX;
		int num2 = paintLastZ;
		int num3 = Math.Abs(gx - num);
		int num4 = Math.Abs(gz - num2);
		int num5 = ((num < gx) ? 1 : (-1));
		int num6 = ((num2 < gz) ? 1 : (-1));
		int num7 = num3 - num4;
		while (true)
		{
			if (Mode == RefineMode.Edge)
			{
				if (src.SetEdgeCell(num, num2, on))
				{
					result = true;
				}
			}
			else if (src.SetEraseCell(num, num2, on))
			{
				result = true;
			}
			if (num == gx && num2 == gz)
			{
				break;
			}
			int num8 = 2 * num7;
			if (num8 > -num4)
			{
				num7 -= num4;
				num += num5;
			}
			if (num8 < num3)
			{
				num7 += num3;
				num2 += num6;
			}
		}
		return result;
	}

	private bool CursorCell(int mx, int my, out int gx, out int gz)
	{
		gx = (gz = 0);
		if (!CursorRaw(mx, my, out var sx, out var sz))
		{
			return false;
		}
		return SnapCell(sx, sz, out gx, out gz);
	}

	private bool CursorRaw(int mx, int my, out float sx, out float sz)
	{
		if (CursorSource(mx, my, out sx, out sz, out var _))
		{
			return true;
		}
		if (!RayPlane(mx, my, src.ThkSub, out sx, out sz))
		{
			return false;
		}
		return true;
	}

	private bool CursorCellLoose(int mx, int my, out int gx, out int gz)
	{
		gx = (gz = 0);
		if (!CursorRaw(mx, my, out var sx, out var sz))
		{
			return false;
		}
		if (SnapCell(sx, sz, out gx, out gz))
		{
			return true;
		}
		int num = (int)Math.Floor(sx);
		int num2 = (int)Math.Floor(sz);
		if (num < 0)
		{
			num = 0;
		}
		else if (num > src.Gw - 1)
		{
			num = src.Gw - 1;
		}
		if (num2 < 0)
		{
			num2 = 0;
		}
		else if (num2 > src.Gh - 1)
		{
			num2 = src.Gh - 1;
		}
		gx = num;
		gz = num2;
		if (src.Gw > 0)
		{
			return src.Gh > 0;
		}
		return false;
	}

	private void ApplyCutSide(int mx, int my)
	{
		if (src.PointCount >= 2 && CursorRaw(mx, my, out var sx, out var sz))
		{
			int num = WeaponRefine.SideSign(src.PointXs(), src.PointZs(), sx, sz);
			if (num != 0)
			{
				src.Side = -num;
			}
		}
	}

	private int CursorLocal(int mx, int my, float mbx, float mby, float plx, float plz, int space, out float lx, out float lz)
	{
		SecXform[] sp = src.Spaces();
		if (CursorSource(mx, my, out var sx, out var sz, out var space2))
		{
			int result = ((space < 0) ? space2 : space);
			lx = sx;
			lz = sz;
			return result;
		}
		int num = ((space < 0) ? src.SpaceAtScreen(mbx, mby) : space);
		SecTree.FromModel(src.Sections, sp, num, plx, plz, out lx, out lz);
		return num;
	}

	public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
	{
		//IL_0016: Unknown result type (might be due to invalid IL or missing references)
		//IL_001c: Invalid comparison between Unknown and I4
		//IL_0054: Unknown result type (might be due to invalid IL or missing references)
		//IL_005a: Invalid comparison between Unknown and I4
		//IL_0099: Unknown result type (might be due to invalid IL or missing references)
		if (!((GuiElement)this).IsPositionInside(args.X, args.Y))
		{
			return;
		}
		if ((int)args.Button == 1)
		{
			panning = true;
			orbiting = false;
			lastX = args.X;
			lastY = args.Y;
			opDragging = false;
			args.Handled = true;
		}
		else if ((int)args.Button == 2)
		{
			orbiting = true;
			panning = false;
			orbitMoved = false;
			lastX = args.X;
			lastY = args.Y;
			opDragging = false;
			args.Handled = true;
		}
		else
		{
			if ((int)args.Button != 0 || src == null)
			{
				return;
			}
			if (Mode == RefineMode.None)
			{
				args.Handled = true;
				return;
			}
			lastX = args.X;
			lastY = args.Y;
			downX = args.X;
			downY = args.Y;
			if (Mode == RefineMode.Section)
			{
				float planeY = src.ThkSub;
				if (!RayPlane(args.X, args.Y, planeY, out var px, out var pz))
				{
					return;
				}
				ScreenToBuf(args.X, args.Y, out var bx, out var by);
				opDragging = true;
				opMoved = false;
				opSel = false;
				opGiz = Giz.None;
				WeaponSections.Sec selectedSection = src.SelectedSection;
				if (selectedSection != null)
				{
					Giz giz = HitGizmo(selectedSection, bx, by);
					if (giz != Giz.None)
					{
						opGiz = giz;
						if (giz == Giz.Rotate)
						{
							src.BeginRotate(selectedSection, px, pz);
						}
						else
						{
							src.BeginMove(selectedSection, px, pz);
							grabX = px;
							grabZ = pz;
							if (giz == Giz.MoveX || giz == Giz.MoveZ)
							{
								SecWorld(selectedSection, (float)(selectedSection.X0 + selectedSection.X1) * 0.5f, (float)(selectedSection.Z0 + selectedSection.Z1) * 0.5f, out axisBaseX, out axisBaseZ);
								ScreenRay(args.X, args.Y, out var ox, out var oy, out var oz, out var dx, out var dy, out var dz);
								src.SpaceOf(selectedSection).Vec((giz == Giz.MoveX) ? 1f : 0f, (giz == Giz.MoveX) ? 0f : 1f, out var ox2, out var oz2);
								if (!RayAxisT(ox, oy, oz, dx, dy, dz, axisBaseX, RingY, axisBaseZ, ox2, 0f, oz2, out axisT0))
								{
									axisT0 = 0f;
								}
							}
						}
						args.Handled = true;
						return;
					}
				}
				WeaponSections.Sec sec = null;
				int num = -1;
				if (CursorSource(args.X, args.Y, out var _, out var _, out var space))
				{
					num = space;
					if (space >= 0 && space < src.Sections.Count)
					{
						sec = src.Sections[space];
					}
				}
				if (sec == null)
				{
					num = src.SpaceAtScreen(bx, by);
					if (num < 0 || num >= src.Sections.Count)
					{
						SecXform[] sp = src.Spaces();
						for (int num2 = src.Sections.Count - 1; num2 >= 0; num2--)
						{
							SecTree.FromModel(src.Sections, sp, num2, px, pz, out var lx, out var lz);
							if (src.Sections[num2].Contains(lx, lz))
							{
								num = num2;
								break;
							}
						}
					}
					if (num >= 0 && num < src.Sections.Count)
					{
						sec = src.Sections[num];
					}
				}
				if (sec != null)
				{
					src.Select(sec);
					pressOnSection = true;
				}
				else
				{
					pressOnSection = false;
				}
				int space2 = CursorLocal(args.X, args.Y, bx, by, px, pz, num, out var lx2, out var lz2);
				opSel = true;
				src.BeginSel(space2, GuiElementRefineCanvas.SnapVox(lx2), GuiElementRefineCanvas.SnapVox(lz2));
				args.Handled = true;
			}
			else
			{
				if (!CursorCell(args.X, args.Y, out var gx, out var gz))
				{
					return;
				}
				if (Mode == RefineMode.Erase)
				{
					src.BeginStrokeUndo();
					eraseOn = !src.IsEraseCell(gx, gz);
					strokeChanged = src.SetEraseCell(gx, gz, eraseOn);
					opDragging = true;
					paintLastOk = true;
					paintLastX = gx;
					paintLastZ = gz;
					opSel = false;
					opGiz = Giz.None;
				}
				else if (Mode == RefineMode.Edge)
				{
					src.BeginStrokeUndo();
					edgePaintOn = !src.IsEdgeCell(gx, gz);
					strokeChanged = src.SetEdgeCell(gx, gz, edgePaintOn);
					opDragging = true;
					paintLastOk = true;
					paintLastX = gx;
					paintLastZ = gz;
					opSel = false;
					opGiz = Giz.None;
				}
				else if (Mode == RefineMode.Cut && src.PointCount >= 2)
				{
					ApplyCutSide(args.X, args.Y);
					OnSubmit?.Invoke();
				}
				else if (Mode == RefineMode.Cut)
				{
					if (CursorCellLoose(args.X, args.Y, out var gx2, out var gz2))
					{
						src.AddPointAt(gx2, gz2);
					}
				}
				else
				{
					src.AddPointAt(gx, gz);
				}
				args.Handled = true;
			}
		}
	}

	public override void OnMouseMove(ICoreClientAPI api, MouseEvent args)
	{
		if (panning)
		{
			int num = args.X - lastX;
			int num2 = args.Y - lastY;
			lastX = args.X;
			lastY = args.Y;
			if (num != 0 || num2 != 0)
			{
				float num3 = (float)base.Bounds.OuterWidth - 6f;
				float num4 = (float)base.Bounds.OuterHeight - 6f;
				if (num3 < 8f)
				{
					num3 = 8f;
				}
				if (num4 < 8f)
				{
					num4 = 8f;
				}
				panX += (float)(num * 1248) / num3;
				panY += (float)(num2 * 530) / num4;
				dirty = true;
				args.Handled = true;
			}
			return;
		}
		if (orbiting)
		{
			int num5 = args.X - lastX;
			int num6 = args.Y - lastY;
			lastX = args.X;
			lastY = args.Y;
			if (num5 != 0 || num6 != 0)
			{
				orbitMoved = true;
			}
			if (num5 != 0 || num6 != 0)
			{
				yaw += (float)num5 * 0.55f;
				pitch += (float)num6 * 0.45f;
				if (pitch > 82f)
				{
					pitch = 82f;
				}
				if (pitch < -16f)
				{
					pitch = -16f;
				}
				if (yaw > 360f)
				{
					yaw -= 360f;
				}
				if (yaw < -360f)
				{
					yaw += 360f;
				}
				dirty = true;
				args.Handled = true;
			}
			return;
		}
		if (opDragging && src != null)
		{
			if (Mode == RefineMode.Section && opGiz == Giz.Body && !opMoved && Dist(args.X, args.Y, downX, downY) < 4f)
			{
				args.Handled = true;
				return;
			}
			opMoved = true;
			int gx2;
			int gz2;
			if (Mode == RefineMode.Section)
			{
				if (!RayPlane(args.X, args.Y, src.ThkSub, out var px, out var pz))
				{
					return;
				}
				if (opGiz == Giz.Rotate)
				{
					src.DragRotate(px, pz, CtrlDown());
				}
				else if (opGiz == Giz.MoveX || opGiz == Giz.MoveZ)
				{
					ScreenRay(args.X, args.Y, out var ox, out var oy, out var oz, out var dx, out var dy, out var dz);
					if (RayAxisT(ox, oy, oz, dx, dy, dz, axisBaseX, RingY, axisBaseZ, (opGiz == Giz.MoveX) ? 1f : 0f, 0f, (opGiz == Giz.MoveX) ? 0f : 1f, out var t))
					{
						float num7 = t - axisT0;
						if (opGiz == Giz.MoveX)
						{
							src.MoveByCells(num7, 0f, CtrlDown());
						}
						else
						{
							src.MoveByCells(0f, num7, CtrlDown());
						}
					}
				}
				else if (opGiz == Giz.MovePlane)
				{
					src.MoveByCells(px - grabX, pz - grabZ, CtrlDown());
				}
				else if (opSel)
				{
					ScreenToBuf(args.X, args.Y, out var bx, out var by);
					CursorLocal(args.X, args.Y, bx, by, px, pz, src.SelSpace, out var lx, out var lz);
					src.DragSel(GuiElementRefineCanvas.SnapVox(lx), GuiElementRefineCanvas.SnapVox(lz));
				}
			}
			else if (Mode == RefineMode.Erase)
			{
				if (CursorCell(args.X, args.Y, out var gx, out var gz))
				{
					if (PaintLine(gx, gz, eraseOn))
					{
						strokeChanged = true;
					}
					paintLastX = gx;
					paintLastZ = gz;
					paintLastOk = true;
				}
			}
			else if (Mode == RefineMode.Edge && CursorCell(args.X, args.Y, out gx2, out gz2))
			{
				if (PaintLine(gx2, gz2, edgePaintOn))
				{
					strokeChanged = true;
				}
				paintLastX = gx2;
				paintLastZ = gz2;
				paintLastOk = true;
			}
			UpdateHover(args.X, args.Y);
			args.Handled = true;
			return;
		}
		UpdateHover(args.X, args.Y);
		if (Mode == RefineMode.Cut && !orbiting && !panning && !opDragging && src.PointCount >= 2 && ((GuiElement)this).IsPositionInside(args.X, args.Y) && CursorRaw(args.X, args.Y, out var sx, out var sz))
		{
			int num8 = WeaponRefine.SideSign(src.PointXs(), src.PointZs(), sx, sz);
			if (num8 != 0 && -num8 != src.Side)
			{
				src.Side = -num8;
				src.RebuildPreviewPublic();
			}
		}
		if (Mode == RefineMode.Section && !opDragging && !orbiting && !panning && src.SelectedSection != null && ((GuiElement)this).IsPositionInside(args.X, args.Y))
		{
			ScreenToBuf(args.X, args.Y, out var bx2, out var by2);
			Giz giz = HitGizmo(src.SelectedSection, bx2, by2);
			if (giz != hoverGiz)
			{
				hoverGiz = giz;
				dirty = true;
			}
		}
		else if (hoverGiz != Giz.None)
		{
			hoverGiz = Giz.None;
			dirty = true;
		}
	}

	private bool CtrlDown()
	{
		bool[] keyboardKeyState = base.api.Input.KeyboardKeyState;
		if (keyboardKeyState == null)
		{
			return false;
		}
		int num = 3;
		int num2 = 4;
		if (num < 0 || num >= keyboardKeyState.Length || !keyboardKeyState[num])
		{
			if (num2 >= 0 && num2 < keyboardKeyState.Length)
			{
				return keyboardKeyState[num2];
			}
			return false;
		}
		return true;
	}

	private static bool RayAxisT(float ox, float oy, float oz, float dx, float dy, float dz, float px, float py, float pz, float ax, float ay, float az, out float t)
	{
		t = 0f;
		float num = ox - px;
		float num2 = oy - py;
		float num3 = oz - pz;
		float num4 = dx * ax + dy * ay + dz * az;
		float num5 = 1f - num4 * num4;
		if (num5 < 0.0001f)
		{
			return false;
		}
		float num6 = dx * num + dy * num2 + dz * num3;
		float num7 = ax * num + ay * num2 + az * num3;
		t = (num7 - num4 * num6) / num5;
		return true;
	}

	public override void OnMouseUp(ICoreClientAPI api, MouseEvent args)
	{
		//IL_0037: Unknown result type (might be due to invalid IL or missing references)
		//IL_003d: Invalid comparison between Unknown and I4
		if (panning)
		{
			panning = false;
			args.Handled = true;
			((GuiElement)this).OnMouseUp(api, args);
			return;
		}
		if (orbiting)
		{
			orbiting = false;
			if (!orbitMoved && (int)args.Button == 2)
			{
				yaw = -36f;
				pitch = 38f;
				zoom = 1f;
				panX = 0f;
				panY = 0f;
				dirty = true;
			}
			args.Handled = true;
			((GuiElement)this).OnMouseUp(api, args);
			return;
		}
		if (opDragging && src != null)
		{
			opDragging = false;
			if (Mode == RefineMode.Section)
			{
				if (opGiz == Giz.Rotate)
				{
					src.EndRotate();
				}
				else if (opGiz == Giz.Body || opGiz == Giz.MoveX || opGiz == Giz.MoveZ || opGiz == Giz.MovePlane)
				{
					src.EndMove();
				}
				else if (opSel)
				{
					if (opMoved)
					{
						src.EndSel();
					}
					else
					{
						src.EndSel();
						if (!pressOnSection)
						{
							src.Select(null);
						}
					}
				}
			}
			opGiz = Giz.None;
			opSel = false;
			opMoved = false;
			paintLastOk = false;
			src.EndStrokeUndo(strokeChanged);
			strokeChanged = false;
			args.Handled = true;
		}
		UpdateHover(args.X, args.Y);
		((GuiElement)this).OnMouseUp(api, args);
	}

	public override void OnMouseWheel(ICoreClientAPI api, MouseWheelEventArgs args)
	{
		if (!((GuiElement)this).IsPositionInside(api.Input.MouseX, api.Input.MouseY))
		{
			return;
		}
		float deltaY = args.DeltaY;
		if (deltaY != 0f)
		{
			zoom *= ((deltaY > 0f) ? 1.1f : 0.9f);
			if (zoom < 0.55f)
			{
				zoom = 0.55f;
			}
			if (zoom > 2.8f)
			{
				zoom = 2.8f;
			}
			dirty = true;
			args.SetHandled(true);
		}
	}

	public override void Dispose()
	{
		try
		{
			if (tex != null)
			{
				tex.Dispose();
				tex = null;
			}
		}
		catch
		{
		}
		((GuiElement)this).Dispose();
	}
}
public class GuiElementRefineOverlay : GuiElement
{
	public int Selected = -1;

	public readonly bool[] Disabled;

	public GuiElementTextButton[] Tabs = new GuiElementTextButton[0];

	public override bool IsPositionInside(int posX, int posY)
	{
		return false;
	}

	public GuiElementRefineOverlay(ICoreClientAPI capi, ElementBounds bounds, int count)
		: base(capi, bounds)
	{
		Disabled = new bool[count];
	}

	public override void RenderInteractiveElements(float deltaTime)
	{
		GuiElementTextButton[] tabs = Tabs;
		if (tabs == null)
		{
			return;
		}
		for (int i = 0; i < tabs.Length; i++)
		{
			GuiElementTextButton val = tabs[i];
			if (val == null)
			{
				continue;
			}
			float num = (float)((GuiElement)val).Bounds.renderX;
			float num2 = (float)((GuiElement)val).Bounds.renderY;
			float num3 = (float)((GuiElement)val).Bounds.OuterWidth;
			float num4 = (float)((GuiElement)val).Bounds.OuterHeight;
			if (!(num3 < 4f) && !(num4 < 4f))
			{
				if (i == Selected)
				{
					base.api.Render.RenderRectangle(num, num2, 66f, num3, num4, -1946157056);
					base.api.Render.RenderRectangle(num, num2, 66.5f, num3, 2f, 822083583);
				}
				else if (i < Disabled.Length && Disabled[i])
				{
					DrawDiag(num, num2, num3, num4);
				}
			}
		}
	}

	private void DrawDiag(float x, float y, float w, float h)
	{
		int num = (int)(Math.Max(w, h) / 6f) + 1;
		for (int i = 0; i < num; i++)
		{
			float num2 = (float)i / (float)Math.Max(1, num - 1);
			base.api.Render.RenderRectangle(x + w * num2 - 3f, y + h * num2 - 3f, 66f, 6f, 6f, 1723879498);
		}
	}
}
public class GuiDialogSwingPick : GuiDialog
{
	private readonly Action<string> onPick;

	public override string ToggleKeyCombinationCode => null;

	public GuiDialogSwingPick(ICoreClientAPI capi, ItemStack stack, Action<string> onPick)
		: base(capi)
	{
		//IL_0148: Unknown result type (might be due to invalid IL or missing references)
		//IL_015f: Expected Obj, but got Unknown
		//IL_01bd: Unknown result type (might be due to invalid IL or missing references)
		//IL_01d4: Expected Obj, but got Unknown
		//IL_01ec: Unknown result type (might be due to invalid IL or missing references)
		//IL_0203: Expected Obj, but got Unknown
		this.onPick = onPick;
		string a = SwingAnimationSets.CurrentId(stack);
		ElementBounds val = ElementStdBounds.DialogBackground().WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);
		GuiComposer val2 = GuiComposerHelpers.AddDialogTitleBar(GuiComposerHelpers.AddShadedDialogBG(capi.Gui.CreateCompo("swingpicker", ElementStdBounds.AutosizedMainDialog.WithAlignment((EnumDialogArea)6)), val, true, 5.0, 0.75f), Loc.L("ui-anim-title"), (Action)OnTitleBarCloseClicked, (CairoFont)null, (ElementBounds)null, (string)null).BeginChildElements(val);
		GuiComposerHelpers.AddStaticText(val2, Loc.L("ui-anim-hint"), CairoFont.WhiteSmallText(), ElementBounds.Fixed(0.0, 30.0, 348.0, 22.0), (string)null);
		int num = 0;
		foreach (SwingAnimationSets.SwingSet item in SwingAnimationSets.All)
		{
			string id = item.Id;
			string text = Loc.L(item.NameKey);
			if (string.Equals(a, id, StringComparison.OrdinalIgnoreCase))
			{
				text += Loc.L("ui-anim-current");
			}
			GuiComposerHelpers.AddButton(val2, text, (ActionConsumable)(() => Pick(id)), ButtonBounds(num++), (EnumButtonStyle)2, (string)null);
		}
		string text2 = Loc.L("swingset-default");
		if (string.Equals(a, "default", StringComparison.OrdinalIgnoreCase))
		{
			text2 += Loc.L("ui-anim-current");
		}
		GuiComposerHelpers.AddButton(val2, text2, (ActionConsumable)(() => Pick("default")), ButtonBounds(num++), (EnumButtonStyle)2, (string)null);
		GuiComposerHelpers.AddButton(val2, Loc.L("btn-close"), (ActionConsumable)OnCloseClicked, ButtonBounds(num++), (EnumButtonStyle)2, (string)null);
		((GuiDialog)this).SingleComposer = val2.EndChildElements().Compose(true);
	}

	private ElementBounds ButtonBounds(int index)
	{
		return ElementBounds.Fixed((double)(index % 2 * 178), (double)(58 + index / 2 * 34), 170.0, 28.0);
	}

	private bool Pick(string id)
	{
		onPick?.Invoke(id);
		((GuiDialog)this).TryClose();
		return true;
	}

	private bool OnCloseClicked()
	{
		((GuiDialog)this).TryClose();
		return true;
	}

	private void OnTitleBarCloseClicked()
	{
		((GuiDialog)this).TryClose();
	}
}
public class GuiDialogThinPick : GuiDialog
{
	private readonly Action<float> onPick;

	private static readonly float[] Steps = new float[4] { 0.75f, 0.5f, 0.25f, 0f };

	public override string ToggleKeyCombinationCode => null;

	public GuiDialogThinPick(ICoreClientAPI capi, float current, Action<float> onPick)
		: base(capi)
	{
		//IL_01a7: Unknown result type (might be due to invalid IL or missing references)
		//IL_01be: Expected Obj, but got Unknown
		//IL_0168: Unknown result type (might be due to invalid IL or missing references)
		//IL_017f: Expected Obj, but got Unknown
		this.onPick = onPick;
		ElementBounds val = ElementStdBounds.DialogBackground().WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);
		GuiComposer val2 = GuiComposerHelpers.AddDialogTitleBar(GuiComposerHelpers.AddShadedDialogBG(capi.Gui.CreateCompo("thinpicker", ElementStdBounds.AutosizedMainDialog.WithAlignment((EnumDialogArea)6)), val, true, 5.0, 0.75f), Loc.L("ui-thin-title"), (Action)OnTitleBarCloseClicked, (CairoFont)null, (ElementBounds)null, (string)null).BeginChildElements(val);
		GuiComposerHelpers.AddStaticText(val2, Loc.L("ui-thin-hint"), CairoFont.WhiteSmallText(), ElementBounds.Fixed(0.0, 30.0, 348.0, 22.0), (string)null);
		int num = 0;
		float[] steps = Steps;
		foreach (float num2 in steps)
		{
			float value = num2;
			string text = ((value <= 0.001f) ? Loc.L("ui-thin-restore") : Loc.L("ui-thin-step", value.ToString("0.##")));
			if (Math.Abs(current - num2) < 0.001f)
			{
				text += Loc.L("ui-anim-current");
			}
			GuiComposerHelpers.AddButton(val2, text, (ActionConsumable)(() => Pick(value)), ButtonBounds(num++), (EnumButtonStyle)2, (string)null);
		}
		GuiComposerHelpers.AddButton(val2, Loc.L("btn-close"), (ActionConsumable)OnCloseClicked, ButtonBounds(num++), (EnumButtonStyle)2, (string)null);
		((GuiDialog)this).SingleComposer = val2.EndChildElements().Compose(true);
	}

	private ElementBounds ButtonBounds(int index)
	{
		return ElementBounds.Fixed((double)(index % 2 * 178), (double)(58 + index / 2 * 34), 170.0, 28.0);
	}

	private bool Pick(float value)
	{
		onPick?.Invoke(value);
		((GuiDialog)this).TryClose();
		return true;
	}

	private bool OnCloseClicked()
	{
		((GuiDialog)this).TryClose();
		return true;
	}

	private void OnTitleBarCloseClicked()
	{
		((GuiDialog)this).TryClose();
	}
}
public class ItemForgedWeapon : Item, IContainedMeshSource
{
	private sealed class SwingState
	{
		public HashSet<string> Before;

		public readonly List<string> Owned = new List<string>();

		public readonly Dictionary<string, float> BaseSpeed = new Dictionary<string, float>();
	}

	public const string FlipAttr = "forgeFlip";

	public const string SizeAttr = "forgeSize";

	public const float DefaultSizeFactor = 1.5f;

	public const string HandXAttr = "handX";

	public const string HandYAttr = "handY";

	public const string HandZAttr = "handZ";

	public const string HandRotXAttr = "handRotX";

	public const string HandRotYAttr = "handRotY";

	public const string HandRotZAttr = "handRotZ";

	public const string RackXAttr = "rackX";

	public const string RackYAttr = "rackY";

	public const string RackZAttr = "rackZ";

	public const string RackScaleAttr = "rackScale";

	public const string ShelfXAttr = "shelfX";

	public const string ShelfYAttr = "shelfY";

	public const string ShelfZAttr = "shelfZ";

	public const string GroundXAttr = "groundX";

	public const string GroundYAttr = "groundY";

	public const string GroundZAttr = "groundZ";

	public const string GroundOriginAttr = "groundOx";

	public const string GroundRotXAttr = "groundRotX";

	public const string GroundRotYAttr = "groundRotY";

	public const string GroundRotZAttr = "groundRotZ";

	public const float DefaultHandX = -0.5f;

	public const float DefaultHandY = 0.3f;

	public const float DefaultHandZ = -0.04f;

	public const string PivotXAttr = "pivotX";

	public const string PivotYAttr = "pivotY";

	public const string PivotZAttr = "pivotZ";

	private const float TargetXMin = -0.5f;

	private const float TargetYMin = -3f / 64f;

	private const float TargetYMax = 0.115625f;

	private const float TargetZMin = -3f / 32f;

	private const float TargetZMax = 11f / 32f;

	private const float TargetYC = 0.034375f;

	private const float TargetZC = 0.125f;

	public static ICoreClientAPI ClientApi;

	public const string AtkPowerAttr = "ffAtkPower";

	public const string AtkRangeAttr = "ffAtkRange";

	public const string AnimSpeedAttr = "ffAnimSpeed";

	public const string BodyLenAttr = "ffLength";

	public const string BodyVolAttr = "ffSolid";

	public const string DescAttr = "ffDesc";

	private static readonly Dictionary<long, SwingState> swings = new Dictionary<long, SwingState>();

	private static FieldInfo hitFreezeField;

	private static int hitFreezeBase = -1;

	private static readonly string[] skipAnims = new string[12]
	{
		"creative", "idle", "walk", "run", "sprint", "sneak", "swim", "climb", "sit", "sleep",
		"eat", "sleep"
	};

	public override void OnBeforeRender(ICoreClientAPI capi, ItemStack itemstack, EnumItemRenderTarget target, ref ItemRenderInfo renderinfo)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0002: Invalid comparison between Unknown and I4
		//IL_0071: Unknown result type (might be due to invalid IL or missing references)
		//IL_0086: Unknown result type (might be due to invalid IL or missing references)
		//IL_008d: Expected Obj, but got Unknown
		//IL_00d6: Unknown result type (might be due to invalid IL or missing references)
		//IL_0104: Unknown result type (might be due to invalid IL or missing references)
		//IL_0132: Unknown result type (might be due to invalid IL or missing references)
		//IL_0181: Unknown result type (might be due to invalid IL or missing references)
		//IL_01df: Unknown result type (might be due to invalid IL or missing references)
		//IL_0051: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			if ((int)target == 2)
			{
				Diag.Log(capi, "weapon-hand", "成品武器手持首帧");
				if (WeaponPose.Cfg.TongPose && WeaponMeshBuilder.IsTonged(capi, itemstack))
				{
					byte[,,] array = WeaponMeshBuilder.VoxelsOf(itemstack);
					if (array != null)
					{
						MultiTextureMeshRef renderRef = WeaponMeshBuilder.GetRenderRef(capi, itemstack, array, 1f, anchorToHand: false);
						if (renderRef != null)
						{
							renderinfo.ModelRef = renderRef;
						}
					}
					((CollectibleObject)this).OnBeforeRender(capi, itemstack, target, ref renderinfo);
					return;
				}
				renderinfo.Transform = HandTransform(itemstack);
			}
			else if ((int)target == 0)
			{
				ModelTransform transform = renderinfo.Transform;
				if (transform != null)
				{
					ModelTransform val = new ModelTransform();
					((ModelTransformNoDefaults)val).Translation.Set(((ModelTransformNoDefaults)transform).Translation.X + WeaponPose.Cfg.GuiX, ((ModelTransformNoDefaults)transform).Translation.Y + WeaponPose.Cfg.GuiY, ((ModelTransformNoDefaults)transform).Translation.Z + WeaponPose.Cfg.GuiZ);
					((ModelTransformNoDefaults)val).Rotation.Set(((ModelTransformNoDefaults)transform).Rotation.X, ((ModelTransformNoDefaults)transform).Rotation.Y, ((ModelTransformNoDefaults)transform).Rotation.Z);
					((ModelTransformNoDefaults)val).Origin.Set(((ModelTransformNoDefaults)transform).Origin.X, ((ModelTransformNoDefaults)transform).Origin.Y, ((ModelTransformNoDefaults)transform).Origin.Z);
					((ModelTransformNoDefaults)val).ScaleXYZ.Set(((ModelTransformNoDefaults)transform).ScaleXYZ.X * WeaponPose.Cfg.GuiScale, ((ModelTransformNoDefaults)transform).ScaleXYZ.Y * WeaponPose.Cfg.GuiScale, ((ModelTransformNoDefaults)transform).ScaleXYZ.Z * WeaponPose.Cfg.GuiScale);
					renderinfo.Transform = val;
				}
			}
			byte[,,] array2 = WeaponMeshBuilder.VoxelsOf(itemstack);
			if (array2 != null)
			{
				MultiTextureMeshRef renderRef2 = WeaponMeshBuilder.GetRenderRef(capi, itemstack, array2);
				if (renderRef2 != null)
				{
					renderinfo.ModelRef = renderRef2;
				}
			}
		}
		catch (Exception ex)
		{
			((ICoreAPI)capi).Logger.Warning("[freeforge] 成品武器网格生成失败: " + ex);
		}
		((CollectibleObject)this).OnBeforeRender(capi, itemstack, target, ref renderinfo);
	}

	public static ModelTransform HandTransform(ItemStack stack)
	{
		//IL_00a4: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c9: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e0: Unknown result type (might be due to invalid IL or missing references)
		//IL_00fb: Unknown result type (might be due to invalid IL or missing references)
		//IL_0116: Unknown result type (might be due to invalid IL or missing references)
		float num = stack.Attributes.GetFloat("handX", WeaponPose.Cfg.HandX);
		float num2 = stack.Attributes.GetFloat("handY", WeaponPose.Cfg.HandY);
		float num3 = stack.Attributes.GetFloat("handZ", WeaponPose.Cfg.HandZ);
		float num4 = stack.Attributes.GetFloat("handRotX", WeaponPose.Cfg.HandRotX);
		float num5 = stack.Attributes.GetFloat("handRotY", WeaponPose.Cfg.HandRotY);
		float num6 = stack.Attributes.GetFloat("handRotZ", WeaponPose.Cfg.HandRotZ);
		ModelTransform val = new ModelTransform().EnsureDefaultValues();
		((ModelTransformNoDefaults)val).Translation.Set(-0.93f + num, 0.03f + num2, -0.5f + num3);
		((ModelTransformNoDefaults)val).Rotation.Set(90f + num4, num5, num6);
		((ModelTransformNoDefaults)val).Origin.Set(0.5f, 0f, 0.5f);
		((ModelTransformNoDefaults)val).ScaleXYZ.Set(1f, 1f, 1f);
		return val;
	}

	public static ModelTransform PoseTransform(ItemStack stack, WeaponPoseKind kind, int lenVoxels = 0)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c2: Unknown result type (might be due to invalid IL or missing references)
		//IL_0182: Unknown result type (might be due to invalid IL or missing references)
		//IL_019d: Unknown result type (might be due to invalid IL or missing references)
		//IL_01ac: Unknown result type (might be due to invalid IL or missing references)
		//IL_01c7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f3: Unknown result type (might be due to invalid IL or missing references)
		//IL_010e: Unknown result type (might be due to invalid IL or missing references)
		//IL_023b: Unknown result type (might be due to invalid IL or missing references)
		//IL_02aa: Unknown result type (might be due to invalid IL or missing references)
		//IL_02e1: Unknown result type (might be due to invalid IL or missing references)
		//IL_02fc: Unknown result type (might be due to invalid IL or missing references)
		ModelTransform val = new ModelTransform().EnsureDefaultValues();
		WeaponPoseConfig cfg = WeaponPose.Cfg;
		bool flag = lenVoxels > ((cfg.LongLengthThreshold > 0) ? cfg.LongLengthThreshold : 16);
		float rackScale = cfg.RackScale;
		switch (kind)
		{
		case WeaponPoseKind.Rack:
			((ModelTransformNoDefaults)val).Translation.Set(stack.Attributes.GetFloat("rackX", flag ? cfg.RackLongX : cfg.RackX), stack.Attributes.GetFloat("rackY", flag ? cfg.RackLongY : cfg.RackY), stack.Attributes.GetFloat("rackZ", flag ? cfg.RackLongZ : cfg.RackZ));
			((ModelTransformNoDefaults)val).Rotation.Set(0f, 180f, 1f);
			rackScale = stack.Attributes.GetFloat("rackScale", flag ? cfg.RackLongScale : cfg.RackScale);
			((ModelTransformNoDefaults)val).ScaleXYZ.Set(rackScale, rackScale, rackScale);
			((ModelTransformNoDefaults)val).Origin.Set(0.5f, 0.5f, 0.5f);
			break;
		case WeaponPoseKind.Shelf:
			((ModelTransformNoDefaults)val).Translation.Set(stack.Attributes.GetFloat("shelfX", flag ? cfg.RackLongX : cfg.ShelfX), stack.Attributes.GetFloat("shelfY", flag ? cfg.RackLongY : cfg.ShelfY), stack.Attributes.GetFloat("shelfZ", flag ? cfg.RackLongZ : cfg.ShelfZ));
			((ModelTransformNoDefaults)val).Rotation.Set(0f, 180f, 1f);
			((ModelTransformNoDefaults)val).ScaleXYZ.Set(rackScale, rackScale, rackScale);
			((ModelTransformNoDefaults)val).Origin.Set(0.5f, 0.5f, 0.5f);
			break;
		default:
			((ModelTransformNoDefaults)val).Translation.Set(stack.Attributes.GetFloat("groundX", flag ? cfg.GroundLongX : cfg.GroundX), stack.Attributes.GetFloat("groundY", flag ? cfg.GroundLongY : cfg.GroundY), stack.Attributes.GetFloat("groundZ", flag ? cfg.GroundLongZ : cfg.GroundZ));
			((ModelTransformNoDefaults)val).Rotation.Set(stack.Attributes.GetFloat("groundRotX", flag ? cfg.GroundLongRotX : cfg.GroundRotX), stack.Attributes.GetFloat("groundRotY", flag ? cfg.GroundLongRotY : cfg.GroundRotY), stack.Attributes.GetFloat("groundRotZ", flag ? cfg.GroundLongRotZ : cfg.GroundRotZ));
			((ModelTransformNoDefaults)val).Origin.Set(stack.Attributes.GetFloat("groundOx", flag ? cfg.GroundLongOriginX : cfg.GroundOriginX), 0f, 0.5f);
			((ModelTransformNoDefaults)val).ScaleXYZ.Set(1f, 1f, 1f);
			break;
		}
		return val;
	}

	public static WeaponPoseKind KindAt(IClientWorldAccessor world, BlockPos pos)
	{
		if (pos == (BlockPos)null || ((world != null) ? ((IWorldAccessor)world).BlockAccessor : null) == null)
		{
			return WeaponPoseKind.Ground;
		}
		BlockEntity blockEntity = ((IWorldAccessor)world).BlockAccessor.GetBlockEntity(pos);
		if (blockEntity is BlockEntityToolrack)
		{
			return WeaponPoseKind.Rack;
		}
		if (blockEntity is BlockEntityBookshelf)
		{
			return WeaponPoseKind.Shelf;
		}
		return WeaponPoseKind.Ground;
	}

	private static bool DebugOn()
	{
		try
		{
			return WeaponPose.Cfg != null && WeaponPose.Cfg.Debug;
		}
		catch
		{
			return true;
		}
	}

	public MeshData GenMesh(ItemSlot slot, ITextureAtlasAPI targetAtlas, BlockPos atBlockPos)
	{
		ICoreClientAPI clientApi = ClientApi;
		if (clientApi == null || ((slot != null) ? slot.Itemstack : null) == null)
		{
			return null;
		}
		byte[,,] array = WeaponMeshBuilder.VoxelsOf(slot.Itemstack);
		if (array == null)
		{
			return null;
		}
		return WeaponMeshBuilder.BuildContained(clientApi, slot.Itemstack, array, targetAtlas, atBlockPos);
	}

	public string GetMeshCacheKey(ItemSlot slot)
	{
		if (((slot != null) ? slot.Itemstack : null) == null)
		{
			return null;
		}
		byte[,,] array = WeaponMeshBuilder.VoxelsOf(slot.Itemstack);
		if (array == null)
		{
			return null;
		}
		return WeaponMeshBuilder.ContainedKey(slot.Itemstack, array);
	}

	public static byte[,,] GetVoxelsForCommand(ItemStack stack)
	{
		if (stack != null)
		{
			return ItemWorkItem.GetVoxels(stack);
		}
		return null;
	}

	private static int[] Bounds(byte[,,] v)
	{
		int length = v.GetLength(0);
		int length2 = v.GetLength(1);
		int length3 = v.GetLength(2);
		int num = length;
		int num2 = -1;
		int num3 = length2;
		int num4 = -1;
		int num5 = length3;
		int num6 = -1;
		for (int i = 0; i < length; i++)
		{
			for (int j = 0; j < length2; j++)
			{
				for (int k = 0; k < length3; k++)
				{
					if (v[i, j, k] != 0)
					{
						if (i < num)
						{
							num = i;
						}
						if (i > num2)
						{
							num2 = i;
						}
						if (j < num3)
						{
							num3 = j;
						}
						if (j > num4)
						{
							num4 = j;
						}
						if (k < num5)
						{
							num5 = k;
						}
						if (k > num6)
						{
							num6 = k;
						}
					}
				}
			}
		}
		return new int[6] { num, num2, num3, num4, num5, num6 };
	}

	private static int EndWeight(byte[,,] v, bool lengthZ, bool atMaxEnd, int minX, int maxX, int minZ, int maxZ)
	{
		int num = 0;
		int length = v.GetLength(1);
		if (lengthZ)
		{
			int num2 = (atMaxEnd ? Math.Max(minZ, maxZ - 1) : minZ);
			int num3 = (atMaxEnd ? maxZ : Math.Min(maxZ, minZ + 1));
			for (int i = num2; i <= num3; i++)
			{
				for (int j = minX; j <= maxX; j++)
				{
					for (int k = 0; k < length; k++)
					{
						if (v[j, k, i] != 0)
						{
							num++;
						}
					}
				}
			}
		}
		else
		{
			int num4 = (atMaxEnd ? Math.Max(minX, maxX - 1) : minX);
			int num5 = (atMaxEnd ? maxX : Math.Min(maxX, minX + 1));
			for (int l = num4; l <= num5; l++)
			{
				for (int m = minZ; m <= maxZ; m++)
				{
					for (int n = 0; n < length; n++)
					{
						if (v[l, n, m] != 0)
						{
							num++;
						}
					}
				}
			}
		}
		return num;
	}

	private static string MetalOf(ItemStack stack)
	{
		return ((stack == null) ? null : ((RegistryObject)(stack.Collectible?)).Variant?["metal"]) ?? "iron";
	}

	public static void RecomputeStats(ItemStack stack)
	{
		if (((stack != null) ? stack.Attributes : null) != null)
		{
			WeaponShape weaponShape = WeaponFormulas.Measure(ItemWorkItem.GetVoxels(stack));
			if (!(weaponShape.SolidVoxels <= 0f))
			{
				string metal = MetalOf(stack);
				stack.Attributes.SetInt("ffLength", weaponShape.LengthVoxels);
				stack.Attributes.SetFloat("ffSolid", weaponShape.SolidVoxels);
				stack.Attributes.SetFloat("ffAtkPower", WeaponFormulas.BaseDamage(metal, weaponShape.SolidVoxels));
				stack.Attributes.SetFloat("ffAtkRange", WeaponFormulas.AttackRange(weaponShape.LengthVoxels));
				stack.Attributes.SetFloat("ffAnimSpeed", WeaponFormulas.AnimationSpeed(metal, weaponShape.SolidVoxels, weaponShape.LengthVoxels));
			}
		}
	}

	public static bool Stats(ItemStack stack, out float power, out float range, out float animSpeed)
	{
		power = 0f;
		range = 0f;
		animSpeed = 1f;
		ITreeAttribute val = ((stack != null) ? stack.Attributes : null);
		if (val != null && val.HasAttribute("ffAtkPower"))
		{
			power = val.GetFloat("ffAtkPower", 0f);
			range = val.GetFloat("ffAtkRange", 0f);
			animSpeed = val.GetFloat("ffAnimSpeed", 1f);
			return true;
		}
		WeaponShape weaponShape = WeaponFormulas.Measure(ItemWorkItem.GetVoxels(stack));
		if (weaponShape.SolidVoxels <= 0f)
		{
			return false;
		}
		string metal = MetalOf(stack);
		power = WeaponFormulas.BaseDamage(metal, weaponShape.SolidVoxels);
		range = WeaponFormulas.AttackRange(weaponShape.LengthVoxels);
		animSpeed = WeaponFormulas.AnimationSpeed(metal, weaponShape.SolidVoxels, weaponShape.LengthVoxels);
		return true;
	}

	public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
	{
		((Item)this).GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
		if (Stats((inSlot != null) ? inSlot.Itemstack : null, out var _, out var _, out var animSpeed))
		{
			string text = animSpeed.ToString("0.00", CultureInfo.InvariantCulture);
			dsc.AppendLine(Loc.L("info-attackspeed", text));
		}
		string text2 = SwingAnimationSets.CurrentName((inSlot != null) ? inSlot.Itemstack : null);
		if (!string.IsNullOrEmpty(text2))
		{
			dsc.AppendLine(Loc.L("info-swingset", text2));
		}
		object obj;
		if (inSlot == null)
		{
			obj = null;
		}
		else
		{
			ItemStack itemstack = inSlot.Itemstack;
			if (itemstack == null)
			{
				obj = null;
			}
			else
			{
				ITreeAttribute attributes = itemstack.Attributes;
				obj = ((attributes != null) ? attributes.GetString("ffDesc", (string)null) : null);
			}
		}
		string value = (string)obj;
		if (!string.IsNullOrEmpty(value))
		{
			dsc.AppendLine(value);
		}
	}

	public override float GetAttackPower(ItemStack itemstack)
	{
		if (!Stats(itemstack, out var power, out var _, out var _))
		{
			return ((CollectibleObject)this).GetAttackPower(itemstack);
		}
		return power;
	}

	public override float GetAttackRange(IItemStack withItemStack)
	{
		ItemStack val = (ItemStack)(object)((withItemStack is ItemStack) ? withItemStack : null);
		if (val != null && Stats(val, out var _, out var range, out var _))
		{
			return range;
		}
		return ((CollectibleObject)this).GetAttackRange(withItemStack);
	}

	private static void LogWarn(string fmt, params object[] args)
	{
		ICoreAPI api = WeaponBalance.Api;
		if (api != null)
		{
			api.Logger.Warning(fmt, args);
			return;
		}
		ICoreClientAPI clientApi = ClientApi;
		if (clientApi != null)
		{
			((ICoreAPI)clientApi).Logger.Warning(fmt, args);
		}
	}

	private static bool IsSwingAnim(string code, ItemStack stack)
	{
		if (string.IsNullOrEmpty(code))
		{
			return false;
		}
		if (SwingAnimationSets.Get(stack) != null)
		{
			return SwingAnimationSets.IsSwingAnim(stack, code);
		}
		string text = code.ToLowerInvariant();
		for (int i = 0; i < skipAnims.Length; i++)
		{
			if (text.StartsWith(skipAnims[i], StringComparison.Ordinal))
			{
				return false;
			}
		}
		return true;
	}

	public override void OnHeldAttackStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, ref EnumHandHandling handling)
	{
		IAnimationManager val = ((byEntity != null) ? ((Entity)byEntity).AnimManager : null);
		if (byEntity != null)
		{
			if (!swings.TryGetValue(((Entity)byEntity).EntityId, out var value) || value == null)
			{
				value = new SwingState();
				swings[((Entity)byEntity).EntityId] = value;
			}
			if (((val != null) ? val.ActiveAnimationsByAnimCode : null) != null)
			{
				value.Before = new HashSet<string>(val.ActiveAnimationsByAnimCode.Keys);
			}
			if (value.Before != null)
			{
				for (int i = 0; i < value.Owned.Count; i++)
				{
					value.Before.Remove(value.Owned[i]);
				}
			}
		}
		((CollectibleObject)this).OnHeldAttackStart(slot, byEntity, blockSel, entitySel, ref handling);
		if (((val != null) ? val.ActiveAnimationsByAnimCode : null) != null && Stats((slot != null) ? slot.Itemstack : null, out var _, out var _, out var animSpeed))
		{
			ScaleHitFreeze(animSpeed);
		}
	}

	public override bool OnHeldAttackStep(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
	{
		bool result = ((CollectibleObject)this).OnHeldAttackStep(secondsUsed, slot, byEntity, blockSel, entitySel);
		ApplySwingSpeed((slot != null) ? slot.Itemstack : null, byEntity);
		return result;
	}

	public override void OnHeldAttackStop(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
	{
		((CollectibleObject)this).OnHeldAttackStop(secondsUsed, slot, byEntity, blockSel, entitySel);
	}

	private void ScaleHitFreeze(float mul)
	{
		try
		{
			if (((CollectibleObject)this).CollectibleBehaviors == null)
			{
				return;
			}
			CollectibleBehavior[] collectibleBehaviors = ((CollectibleObject)this).CollectibleBehaviors;
			foreach (CollectibleBehavior val in collectibleBehaviors)
			{
				if (val == null)
				{
					continue;
				}
				Type type = ((object)val).GetType();
				if (hitFreezeField == null || hitFreezeField.DeclaringType != type)
				{
					hitFreezeField = type.GetField("HitFreezeMs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				}
				if (!(hitFreezeField == null) && !(hitFreezeField.FieldType != typeof(int)))
				{
					int num = (int)hitFreezeField.GetValue(val);
					if (hitFreezeBase < 0)
					{
						hitFreezeBase = ((num <= 0) ? 150 : num);
					}
					int num2 = (int)Math.Round((float)hitFreezeBase / Math.Max(1f, mul));
					if (num2 < 30)
					{
						num2 = 30;
					}
					if (num != num2)
					{
						hitFreezeField.SetValue(val, num2);
					}
					break;
				}
			}
		}
		catch (Exception ex)
		{
			LogWarn("[freeforge] 命中冻结缩放失败：{0}", ex.Message);
		}
	}

	private static void ApplySwingSpeed(ItemStack stack, EntityAgent byEntity)
	{
		if (byEntity == null)
		{
			return;
		}
		IAnimationManager animManager = ((Entity)byEntity).AnimManager;
		if (((animManager != null) ? animManager.ActiveAnimationsByAnimCode : null) == null || !Stats(stack, out var _, out var _, out var animSpeed))
		{
			return;
		}
		if (!swings.TryGetValue(((Entity)byEntity).EntityId, out var value) || value == null)
		{
			value = new SwingState();
			swings[((Entity)byEntity).EntityId] = value;
		}
		if (value.Before == null)
		{
			value.Before = new HashSet<string>(animManager.ActiveAnimationsByAnimCode.Keys);
			return;
		}
		foreach (KeyValuePair<string, AnimationMetaData> item in animManager.ActiveAnimationsByAnimCode)
		{
			if ((value.Before != null && value.Before.Contains(item.Key)) || item.Value == null || !IsSwingAnim(item.Key, stack))
			{
				continue;
			}
			if (!value.BaseSpeed.TryGetValue(item.Key, out var value2) || value2 <= 0f)
			{
				value2 = item.Value.AnimationSpeed;
				if (value2 <= 0f)
				{
					value2 = 1f;
				}
				value.BaseSpeed[item.Key] = value2;
			}
			if (!value.Owned.Contains(item.Key))
			{
				value.Owned.Add(item.Key);
			}
			float num = value2 * animSpeed;
			if (Math.Abs(item.Value.AnimationSpeed - num) > 0.001f)
			{
				item.Value.AnimationSpeed = num;
			}
		}
	}

	public override float GetDamageToEntity(float baseDamage, Entity entity, ItemStack itemStack, ref bool isCriticalHit)
	{
		float damageToEntity = ((CollectibleObject)this).GetDamageToEntity(baseDamage, entity, itemStack, ref isCriticalHit);
		if (entity != null && WeaponBalance.Cfg?.combat != null && WeaponBalance.Cfg.combat.ignoreInvFrames)
		{
			try
			{
				entity.SetActivityRunning("invulnerable", 0);
			}
			catch (Exception ex)
			{
				LogWarn("[freeforge] 清除无敌帧失败：{0}", ex.Message);
			}
		}
		return damageToEntity;
	}

	public static string Describe(ItemStack stack)
	{
		WeaponShape weaponShape = WeaponFormulas.Measure(ItemWorkItem.GetVoxels(stack));
		if (!Stats(stack, out var power, out var range, out var animSpeed))
		{
			return Loc.L("err-hold-weapon");
		}
		int num;
		if (stack == null)
		{
			num = 0;
		}
		else
		{
			ITreeAttribute attributes = stack.Attributes;
			num = ((((attributes != null) ? new bool?(attributes.HasAttribute("ffAtkPower")) : ((bool?)null)) == true) ? 1 : 0);
		}
		bool flag = (byte)num != 0;
		return Loc.L("msg-stats", weaponShape.LengthVoxels, weaponShape.SolidVoxels, MetalOf(stack), range, power, animSpeed, weaponShape.WidthVoxels, weaponShape.ThicknessVoxels) + " " + Loc.L(flag ? "msg-stats-cached" : "msg-stats-live");
	}
}
public static class Loc
{
	public static string L(string key, params object[] args)
	{
		string text = "freeforge:" + key;
		if (args == null || args.Length == 0)
		{
			return Lang.GetUnformatted(text);
		}
		return Lang.Get(text, args);
	}

	public static string Metal(string metal)
	{
		if (string.IsNullOrEmpty(metal))
		{
			return metal;
		}
		return Lang.GetIfExists("game:item-ingot-" + metal, Array.Empty<object>()) ?? metal;
	}
}
public static class MetalQuenchTable
{
	public const float FallbackMin = 500f;

	public const float FallbackMax = 1050f;

	private static readonly Dictionary<string, float[]> Temps = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);

	private static bool loaded;

	public static void Load(ICoreAPI api)
	{
		//IL_0027: Unknown result type (might be due to invalid IL or missing references)
		//IL_0032: Expected Obj, but got Unknown
		//IL_0041: Unknown result type (might be due to invalid IL or missing references)
		//IL_004c: Expected Obj, but got Unknown
		if (loaded || ((api != null) ? api.Assets : null) == null)
		{
			return;
		}
		loaded = true;
		try
		{
			IAsset val = api.Assets.TryGet(new AssetLocation("game:worldproperties/block/metal.json"), true) ?? api.Assets.TryGet(new AssetLocation("survival:worldproperties/block/metal.json"), true);
			if (val == null)
			{
				api.Logger.Warning("[freeforge] 找不到 metal.json，淬火温度全部用兜底值");
				return;
			}
			JsonObject val2 = val.ToObject<JsonObject>((JsonSerializerSettings)null);
			object obj;
			if (val2 == null)
			{
				obj = null;
			}
			else
			{
				JsonObject val3 = val2["variants"];
				obj = ((val3 != null) ? val3.AsArray() : null);
			}
			JsonObject[] array = (JsonObject[])obj;
			if (array == null)
			{
				api.Logger.Warning("[freeforge] metal.json 里没有 variants");
				return;
			}
			JsonObject[] array2 = array;
			foreach (JsonObject obj2 in array2)
			{
				string text = obj2["code"].AsString((string)null);
				int num = obj2["quenchMinTemp"].AsInt(0);
				int num2 = obj2["quenchMaxTemp"].AsInt(0);
				if (!string.IsNullOrEmpty(text) && num > 0 && num2 > 0)
				{
					Temps[text] = new float[2] { num, num2 };
				}
			}
			api.Logger.Notification("[freeforge] 读到原版淬火温度：{0} 种金属（没读到的走兜底 {1}~{2} 度）", new object[3] { Temps.Count, 500f, 1050f });
		}
		catch (Exception ex)
		{
			api.Logger.Warning("[freeforge] 读 metal.json 失败：{0}", new object[1] { ex.Message });
		}
	}

	public static void Get(ICoreAPI api, string metal, out float min, out float max)
	{
		Load(api);
		if (!string.IsNullOrEmpty(metal) && Temps.TryGetValue(metal, out var value))
		{
			min = value[0];
			max = value[1];
		}
		else
		{
			min = 500f;
			max = 1050f;
		}
	}
}
public static class ObjExport
{
	public static string Export(ICoreClientAPI capi, ItemStack stack)
	{
		if (capi == null || ((stack != null) ? stack.Collectible : null) == null)
		{
			return "手上没有东西";
		}
		byte[,,] voxels = ItemWorkItem.GetVoxels(stack);
		if (voxels == null)
		{
			return "这个东西没有体素数据，导不了";
		}
		MeshData val = WeaponGeometry.Build(capi, stack, voxels, WeaponMeshBuilder.ModeOf(stack));
		if (val == null)
		{
			return "网格生成失败";
		}
		string text = Path.Combine(GamePaths.DataPath, "FreeforgeExport");
		Directory.CreateDirectory(text);
		AssetLocation code = ((RegistryObject)stack.Collectible).Code;
		string text2 = (((code != null) ? code.Path : null) ?? "item").Replace('/', '_');
		string text3 = Path.Combine(text, text2 + "-" + DateTime.Now.ToString("HHmmss") + ".obj");
		StringBuilder stringBuilder = new StringBuilder(65536);
		stringBuilder.Append("# freeforge export ").Append(AssetLocation.op_Implicit(((RegistryObject)stack.Collectible).Code)).Append('\n');
		stringBuilder.Append("# 1 unit = 1 block, y 从 0.625 起（原版胚料坐标系）\n");
		stringBuilder.Append("o ").Append(text2).Append('\n');
		int verticesCount = val.VerticesCount;
		for (int i = 0; i < verticesCount; i++)
		{
			stringBuilder.Append("v ").Append(val.xyz[i * 3].ToString("0.#####", CultureInfo.InvariantCulture)).Append(' ')
				.Append(val.xyz[i * 3 + 1].ToString("0.#####", CultureInfo.InvariantCulture))
				.Append(' ')
				.Append(val.xyz[i * 3 + 2].ToString("0.#####", CultureInfo.InvariantCulture))
				.Append('\n');
		}
		int indicesCount = val.IndicesCount;
		for (int j = 0; j + 2 < indicesCount; j += 3)
		{
			stringBuilder.Append("f ").Append(val.Indices[j] + 1).Append(' ')
				.Append(val.Indices[j + 2] + 1)
				.Append(' ')
				.Append(val.Indices[j + 1] + 1)
				.Append('\n');
		}
		File.WriteAllText(text3, stringBuilder.ToString());
		return "已导出 " + verticesCount + " 顶点 / " + indicesCount / 3 + " 面 → " + text3;
	}
}
public struct SecXform
{
	public float C;

	public float S;

	public float Tx;

	public float Tz;

	public static SecXform Ident => new SecXform
	{
		C = 1f,
		S = 0f,
		Tx = 0f,
		Tz = 0f
	};

	public bool IsIdent
	{
		get
		{
			if (Math.Abs(C - 1f) < 1E-05f && Math.Abs(S) < 1E-05f && Math.Abs(Tx) < 0.0001f)
			{
				return Math.Abs(Tz) < 0.0001f;
			}
			return false;
		}
	}

	public void Apply(float x, float z, out float ox, out float oz)
	{
		ox = C * x - S * z + Tx;
		oz = S * x + C * z + Tz;
	}

	public void Vec(float x, float z, out float ox, out float oz)
	{
		ox = C * x - S * z;
		oz = S * x + C * z;
	}

	public void InvVec(float x, float z, out float ox, out float oz)
	{
		ox = C * x + S * z;
		oz = (0f - S) * x + C * z;
	}

	public void Inv(float x, float z, out float ox, out float oz)
	{
		float num = x - Tx;
		float num2 = z - Tz;
		ox = C * num + S * num2;
		oz = (0f - S) * num + C * num2;
	}

	public SecXform Scaled(float k)
	{
		return new SecXform
		{
			C = C,
			S = S,
			Tx = Tx * k,
			Tz = Tz * k
		};
	}

	public SecXform Inverse()
	{
		return new SecXform
		{
			C = C,
			S = 0f - S,
			Tx = 0f - (C * Tx + S * Tz),
			Tz = S * Tx - C * Tz
		};
	}

	public static SecXform Compose(SecXform outer, SecXform inner)
	{
		return new SecXform
		{
			C = outer.C * inner.C - outer.S * inner.S,
			S = outer.S * inner.C + outer.C * inner.S,
			Tx = outer.C * inner.Tx - outer.S * inner.Tz + outer.Tx,
			Tz = outer.S * inner.Tx + outer.C * inner.Tz + outer.Tz
		};
	}

	public static SecXform Of(WeaponSections.Sec s)
	{
		if (s == null)
		{
			return Ident;
		}
		float num = s.Angle * (float)Math.PI / 180f;
		float num2 = (float)Math.Cos(num);
		float num3 = (float)Math.Sin(num);
		float pivotX = s.PivotX;
		float pivotZ = s.PivotZ;
		return new SecXform
		{
			C = num2,
			S = num3,
			Tx = pivotX - (num2 * pivotX - num3 * pivotZ) + s.OffX,
			Tz = pivotZ - (num3 * pivotX + num2 * pivotZ) + s.OffZ
		};
	}
}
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
public static class SwingAnimationSets
{
	public sealed class SwingSet
	{
		public string Id;

		public string NameKey;

		public HeldAttackDamageMode Slash;

		public HeldAttackDamageMode Pierce;

		private string[] codes;

		public string[] Codes => codes;

		public HeldAttackDamageMode For(EnumDamageType type)
		{
			//IL_0000: Unknown result type (might be due to invalid IL or missing references)
			//IL_0002: Invalid comparison between Unknown and I4
			//IL_000b: Unknown result type (might be due to invalid IL or missing references)
			//IL_000d: Invalid comparison between Unknown and I4
			if ((int)type == 3)
			{
				return Slash;
			}
			if ((int)type == 4)
			{
				return Pierce;
			}
			return null;
		}

		public bool Matches(string anim)
		{
			if (string.IsNullOrEmpty(anim) || codes == null)
			{
				return false;
			}
			for (int i = 0; i < codes.Length; i++)
			{
				if (anim.StartsWith(codes[i], StringComparison.OrdinalIgnoreCase))
				{
					return true;
				}
			}
			return false;
		}

		internal void BuildCodes()
		{
			List<string> list = new List<string>();
			Collect(Slash, list);
			Collect(Pierce, list);
			codes = list.ToArray();
		}

		private static void Collect(HeldAttackDamageMode mode, List<string> into)
		{
			if (mode != null)
			{
				Add(mode.HeldTpHitAnimation, into);
				Add(mode.HeldTpHitCombo, into);
				Add(mode.HeldTpHitComboHigh, into);
				Add(mode.HeldTpHitComboMid, into);
				Add(mode.HeldTpHitComboLow, into);
			}
		}

		private static void Add(string code, List<string> into)
		{
			if (string.IsNullOrEmpty(code))
			{
				return;
			}
			for (int i = 0; i < into.Count; i++)
			{
				if (into[i] == code)
				{
					return;
				}
			}
			into.Add(code);
		}

		private static void Add(string[] codes, List<string> into)
		{
			if (codes != null)
			{
				for (int i = 0; i < codes.Length; i++)
				{
					Add(codes[i], into);
				}
			}
		}
	}

	public const string Attr = "ffSwingSet";

	public const string DefaultId = "default";

	private static readonly string[] SwordHigh = Combo("onehandthreehit", 3, "high");

	private static readonly string[] SwordMid = Combo("onehandthreehit", 3, "mid");

	private static readonly string[] SwordLow = Combo("onehandthreehit", 3, "low");

	private static readonly string[] StabHigh = Combo("onehandedstab", 3, "high");

	private static readonly string[] StabMid = Combo("onehandedstab", 3, "mid");

	private static readonly string[] StabLow = Combo("onehandedstab", 3, "low");

	private static readonly string[] TwoHigh = Combo("onehandtwohit", 2, "high");

	private static readonly string[] TwoMid = Combo("onehandtwohit", 2, "mid");

	private static readonly string[] TwoLow = Combo("onehandtwohit", 2, "low");

	private static readonly string[] KnifeHigh = Combo("knifethreestab", 3, "high");

	private static readonly string[] KnifeMid = Combo("knifethreestab", 3, "mid");

	private static readonly string[] KnifeLow = Combo("knifethreestab", 3, "low");

	private static readonly string[] FalxHigh = Combo("falxcut", 2, "high");

	private static readonly string[] FalxMid = Combo("falxcut", 2, "mid");

	private static readonly string[] FalxLow = Combo("falxcut", 2, "low");

	private static readonly HeldAttackDamageMode DefaultSlash = Mode((EnumDamageType)3, "weaponready", null, SwordHigh, SwordMid, SwordLow);

	private static readonly HeldAttackDamageMode DefaultPierce = Mode((EnumDamageType)4, "helditemreadyslant", null, StabHigh, StabMid, StabLow);

	public static readonly List<SwingSet> All = new List<SwingSet>
	{
		Set("sword", "swingset-sword", Mode((EnumDamageType)3, "weaponready", null, SwordHigh, SwordMid, SwordLow), Mode((EnumDamageType)4, "helditemreadyslant", null, StabHigh, StabMid, StabLow)),
		Set("falx", "swingset-falx", Mode((EnumDamageType)3, "weaponready", "falx", FalxHigh, FalxMid, FalxLow), null),
		Set("axe", "swingset-axe", Mode((EnumDamageType)3, "weaponready", "axechop", TwoHigh, TwoMid, TwoLow), null),
		Set("club", "swingset-club", Mode((EnumDamageType)3, "clubready", "breaktool", null, null, null), null),
		Set("knife", "swingset-knife", Mode((EnumDamageType)3, "bladeready", "knifecut", null, null, null), Mode((EnumDamageType)4, "bladeready", null, KnifeHigh, KnifeMid, KnifeLow)),
		Set("spear", "swingset-spear", null, Mode((EnumDamageType)4, "spearidle", "spearhit", null, null, null))
	};

	private static readonly Dictionary<string, SwingSet> ById = BuildIndex();

	private static readonly string[] DefaultCodes = BuildDefaultCodes();

	private static string[] Combo(string prefix, int count, string aim)
	{
		string[] array = new string[count];
		for (int i = 0; i < count; i++)
		{
			array[i] = prefix + (i + 1) + aim;
		}
		return array;
	}

	private static HeldAttackDamageMode Mode(EnumDamageType type, string ready, string single, string[] high, string[] mid, string[] low)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0009: Unknown result type (might be due to invalid IL or missing references)
		//IL_000f: Expected Obj, but got Unknown
		return new HeldAttackDamageMode(type, ready, single, (string[])null, high, mid, low);
	}

	private static SwingSet Set(string id, string nameKey, HeldAttackDamageMode slash, HeldAttackDamageMode pierce)
	{
		SwingSet swingSet = new SwingSet();
		swingSet.Id = id;
		swingSet.NameKey = nameKey;
		swingSet.Slash = slash;
		swingSet.Pierce = pierce;
		swingSet.BuildCodes();
		return swingSet;
	}

	private static Dictionary<string, SwingSet> BuildIndex()
	{
		Dictionary<string, SwingSet> dictionary = new Dictionary<string, SwingSet>(StringComparer.OrdinalIgnoreCase);
		foreach (SwingSet item in All)
		{
			dictionary[item.Id] = item;
		}
		return dictionary;
	}

	private static string[] BuildDefaultCodes()
	{
		List<string> list = new List<string>();
		SwingSet swingSet = Set("default", "swingset-default", DefaultSlash, DefaultPierce);
		for (int i = 0; i < swingSet.Codes.Length; i++)
		{
			list.Add(swingSet.Codes[i]);
		}
		return list.ToArray();
	}

	public static SwingSet Get(ItemStack stack)
	{
		object obj;
		if (stack == null)
		{
			obj = null;
		}
		else
		{
			ITreeAttribute attributes = stack.Attributes;
			obj = ((attributes != null) ? attributes.GetString("ffSwingSet", (string)null) : null);
		}
		string text = (string)obj;
		if (string.IsNullOrEmpty(text) || text == "default")
		{
			return null;
		}
		if (!ById.TryGetValue(text, out var value))
		{
			return null;
		}
		return value;
	}

	public static string CurrentId(ItemStack stack)
	{
		object obj;
		if (stack == null)
		{
			obj = null;
		}
		else
		{
			ITreeAttribute attributes = stack.Attributes;
			obj = ((attributes != null) ? attributes.GetString("ffSwingSet", (string)null) : null);
		}
		string text = (string)obj;
		if (string.IsNullOrEmpty(text))
		{
			return "default";
		}
		if (Get(stack) == null)
		{
			return "default";
		}
		return text;
	}

	public static string CurrentName(ItemStack stack)
	{
		SwingSet swingSet = Get(stack);
		if (swingSet != null)
		{
			return Loc.L(swingSet.NameKey);
		}
		return null;
	}

	public static string NameOf(string id)
	{
		if (string.IsNullOrEmpty(id) || id == "default")
		{
			return Loc.L("swingset-default");
		}
		if (!ById.TryGetValue(id, out var value))
		{
			return id;
		}
		return Loc.L(value.NameKey);
	}

	public static bool Exists(string id)
	{
		if (!string.IsNullOrEmpty(id))
		{
			if (!(id == "default"))
			{
				return ById.ContainsKey(id);
			}
			return true;
		}
		return false;
	}

	public static HeldAttackDamageMode Resolve(ItemStack stack, EnumDamageType type)
	{
		//IL_000b: Unknown result type (might be due to invalid IL or missing references)
		return Get(stack)?.For(type);
	}

	public static bool IsSwingAnim(ItemStack stack, string anim)
	{
		if (string.IsNullOrEmpty(anim))
		{
			return false;
		}
		SwingSet swingSet = Get(stack);
		if (swingSet != null && swingSet.Matches(anim))
		{
			return true;
		}
		for (int i = 0; i < DefaultCodes.Length; i++)
		{
			if (anim.StartsWith(DefaultCodes[i], StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	public static bool Apply(ItemSlot slot, string id, out string displayName)
	{
		displayName = null;
		ItemStack val = ((slot != null) ? slot.Itemstack : null);
		if (!(((val != null) ? val.Collectible : null) is ItemForgedWeapon))
		{
			return false;
		}
		if (string.IsNullOrEmpty(id) || id == "default")
		{
			val.Attributes.RemoveAttribute("ffSwingSet");
			displayName = Loc.L("swingset-default");
			slot.MarkDirty();
			return true;
		}
		if (!ById.TryGetValue(id, out var value))
		{
			return false;
		}
		val.Attributes.SetString("ffSwingSet", value.Id);
		displayName = Loc.L(value.NameKey);
		slot.MarkDirty();
		return true;
	}
}
[HarmonyPatch(typeof(CollectibleBehaviorDamageModes), "GetDamageMode")]
public static class PatchDamageModeSwingSet
{
	private static void Postfix(ItemStack stack, ref HeldAttackDamageMode __result)
	{
		//IL_001c: Unknown result type (might be due to invalid IL or missing references)
		if (__result != null && ((stack != null) ? stack.Collectible : null) is ItemForgedWeapon)
		{
			HeldAttackDamageMode val = SwingAnimationSets.Resolve(stack, __result.DamageType);
			if (val != null)
			{
				__result = val;
			}
		}
	}
}
public class MetalBalance
{
	public float damage = 1f;

	public float speed = 1f;

	public float durability = 1f;
}
public class ReferencePoint
{
	public int lengthVoxels = 24;

	public int solidVoxels = 100;
}
public class RangeBalance
{
	[JsonProperty("base")]
	public float baseRange = 1f;

	public float perLengthVoxel = 0.0625f;

	public float min = 1.2f;

	public float max = 3.6f;
}
public class DamageBalance
{
	[JsonProperty("base")]
	public float baseDamage = 6.5f;

	public float floor = 0.4f;

	public float volumeExponent = 0.65f;

	public float min = 1f;

	public float max = 9f;
}
public class SpeedBalance
{
	[JsonProperty("base")]
	public float baseSpeed = 1f;

	public float lengthRef = 24f;

	public float volumeRef = 50f;

	public float lengthExponent = 0.35f;

	public float volumeExponent = 0.45f;

	public float min = 0.4f;

	public float max = 2.2f;

	public float animationGlobal = 1f;
}
public class CombatBalance
{
	public bool ignoreInvFrames = true;
}
public class GeometryBalance
{
	public string renderMode = "voxel";

	public int smoothIterations = 1;
}
public class RefineBalance
{
	public float maxRemovedFraction = 0.3f;

	public int minStrokeMs = 300;

	public float edgeBevelSub = 6f;

	public float edgeMinHalfSub = 1f;

	public float smoothBandSub = 16f;

	public float sharpCapSub = 3f;

	public float sharpFadeSub = 8f;

	public float edgeFeatherSub = 8f;

	public float edgeBluntTaper = 0.35f;

	public float edgeWedgeSub = 7f;

	public float edgeApexSub = 0.25f;

	public float edgeWedgePow = 2f;

	public int outlineSmooth = 6;

	public float edgeBandTaper = 0.55f;

	public bool cubeRender = true;
}
public class WeaponBalanceConfig
{
	public int version = 1;

	public ReferencePoint reference = new ReferencePoint();

	public float voxelSize = 0.0625f;

	public Dictionary<string, MetalBalance> metals = new Dictionary<string, MetalBalance>();

	public RangeBalance range = new RangeBalance();

	public DamageBalance damage = new DamageBalance();

	public SpeedBalance speed = new SpeedBalance();

	public CombatBalance combat = new CombatBalance();

	public GeometryBalance geometry = new GeometryBalance();

	public RefineBalance refine = new RefineBalance();
}
public static class WeaponBalance
{
	public const string AssetPath = "config/weaponbalance.json";

	public const string OverrideFile = "freeforge-weaponbalance.json";

	public static WeaponBalanceConfig Cfg = new WeaponBalanceConfig();

	public static ICoreAPI Api;

	public static string LoadState = "未载入（等待 AssetsLoaded）";

	public static void Load(ICoreAPI api)
	{
		//IL_0020: Unknown result type (might be due to invalid IL or missing references)
		//IL_002b: Expected Obj, but got Unknown
		//IL_0125: Unknown result type (might be due to invalid IL or missing references)
		//IL_012a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0136: Expected Obj, but got Unknown
		Cfg = new WeaponBalanceConfig();
		Api = api;
		try
		{
			IAsset val = api.Assets.TryGet(new AssetLocation("freeforge", "config/weaponbalance.json"), true);
			if (val == null)
			{
				LoadState = "找不到 config/weaponbalance.json，内置默认值";
				api.Logger.Warning("[freeforge] 找不到 {0}，数值表全部使用内置默认值", new object[1] { "config/weaponbalance.json" });
				return;
			}
			JObject val2 = JObject.Parse(val.ToText());
			JToken val3 = val2["metals"];
			JObject val4 = (JObject)(object)((val3 is JObject) ? val3 : null);
			if (val4 != null)
			{
				List<string> list = new List<string>();
				foreach (KeyValuePair<string, JToken> item in val4)
				{
					if (!(item.Value is JObject))
					{
						list.Add(item.Key);
					}
				}
				for (int i = 0; i < list.Count; i++)
				{
					val4.Remove(list[i]);
					api.Logger.Warning("[freeforge] metals 里的 \"{0}\" 不是金属条目，已忽略（说明文字请放 metalsNote）", new object[1] { list[i] });
				}
			}
			JObject val5 = ((ICoreAPICommon)api).LoadModConfig<JObject>("freeforge-weaponbalance.json");
			if (val5 != null)
			{
				((JContainer)val2).Merge((object)val5, new JsonMergeSettings
				{
					MergeArrayHandling = (MergeArrayHandling)2
				});
				api.Logger.Notification("[freeforge] 已合并本机覆盖 {0}", new object[1] { "freeforge-weaponbalance.json" });
			}
			JsonConvert.PopulateObject(((object)val2).ToString(), (object)Cfg);
			LoadState = "assets 默认值 v" + Cfg.version + ((val5 != null) ? " + ModConfig 覆盖" : "");
			WeaponGeometry.SmoothIterations = Math.Max(0, Cfg.geometry?.smoothIterations ?? 1);
			api.Logger.Notification("[freeforge] 数值表已载入 v{0}：{1} 种金属，基准 {2} 体素 / {3} 长；渲染模式 {4}（平滑 {5} 轮）", new object[6]
			{
				Cfg.version,
				Cfg.metals.Count,
				Cfg.reference.solidVoxels,
				Cfg.reference.lengthVoxels,
				Cfg.geometry?.renderMode ?? "voxel",
				WeaponGeometry.SmoothIterations
			});
			try
			{
				IWorldAccessor world = api.World;
				bool? flag;
				if (world == null)
				{
					flag = null;
				}
				else
				{
					ITreeAttribute config = world.Config;
					flag = ((config != null) ? new bool?(config.GetBool("obbCombat", false)) : ((bool?)null));
				}
				bool? flag2 = flag;
				bool valueOrDefault = flag2 == true;
				api.Logger.Notification("[freeforge] 本存档 obbCombat = {0}（{1}）", new object[2]
				{
					valueOrDefault,
					valueOrDefault ? "实际命中看 OBB 扫掠盒" : "按攻击范围距离判定"
				});
			}
			catch
			{
			}
		}
		catch (Exception ex)
		{
			Cfg = new WeaponBalanceConfig();
			LoadState = "读取失败，内置默认值（" + ex.Message + "）";
			api.Logger.Error("[freeforge] 数值表读取失败，已退回默认值：{0}", new object[1] { ex.Message });
		}
	}

	public static MetalBalance MetalOf(string metal)
	{
		if (!string.IsNullOrEmpty(metal) && Cfg.metals.TryGetValue(metal, out var value) && value != null)
		{
			return value;
		}
		if (Cfg.metals.TryGetValue("*", out var value2) && value2 != null)
		{
			return value2;
		}
		return new MetalBalance();
	}
}
public struct WeaponShape
{
	public int LengthVoxels;

	public float SolidVoxels;

	public int WidthVoxels;

	public int ThicknessVoxels;
}
public static class WeaponFormulas
{
	private static float Clamp(float v, float min, float max)
	{
		if (!(v < min))
		{
			if (!(v > max))
			{
				return v;
			}
			return max;
		}
		return min;
	}

	public static float AttackRange(int lengthVoxels)
	{
		RangeBalance range = WeaponBalance.Cfg.range;
		return Clamp(range.baseRange + range.perLengthVoxel * (float)((lengthVoxels >= 0) ? lengthVoxels : 0), range.min, range.max);
	}

	public static float BaseDamage(string metal, float solidVoxels)
	{
		WeaponBalanceConfig cfg = WeaponBalance.Cfg;
		DamageBalance damage = cfg.damage;
		MetalBalance metalBalance = WeaponBalance.MetalOf(metal);
		float num = ((cfg.reference.solidVoxels <= 0) ? 1f : ((float)cfg.reference.solidVoxels));
		float num2 = ((solidVoxels < 0f) ? 0f : solidVoxels) / num;
		float num3 = damage.floor + (1f - damage.floor) * (float)Math.Pow(num2, damage.volumeExponent);
		return Clamp(damage.baseDamage * metalBalance.damage * num3, damage.min, damage.max);
	}

	public static float AttackSpeedMul(string metal, float solidVoxels, int lengthVoxels)
	{
		WeaponBalanceConfig cfg = WeaponBalance.Cfg;
		SpeedBalance speed = cfg.speed;
		MetalBalance metalBalance = WeaponBalance.MetalOf(metal);
		float num;
		if (speed.lengthRef > 0f)
		{
			num = speed.lengthRef;
		}
		else
		{
			num = ((cfg.reference.lengthVoxels <= 0) ? 1f : ((float)cfg.reference.lengthVoxels));
		}
		float num2;
		if (speed.volumeRef > 0f)
		{
			num2 = speed.volumeRef;
		}
		else
		{
			num2 = ((cfg.reference.solidVoxels <= 0) ? 1f : ((float)cfg.reference.solidVoxels));
		}
		float num3 = (float)Math.Pow(num / (float)((lengthVoxels <= 0) ? 1 : lengthVoxels), speed.lengthExponent);
		float num4 = (float)Math.Pow(num2 / ((solidVoxels <= 0f) ? 1f : solidVoxels), speed.volumeExponent);
		float num5 = speed.baseSpeed * metalBalance.speed * num3 * num4;
		if (num5 < speed.min)
		{
			num5 = speed.min;
		}
		if (speed.max > 0f && num5 > speed.max)
		{
			num5 = speed.max;
		}
		return num5;
	}

	public static float AnimationSpeed(string metal, float solidVoxels, int lengthVoxels)
	{
		SpeedBalance speed = WeaponBalance.Cfg.speed;
		return AttackSpeedMul(metal, solidVoxels, lengthVoxels) * speed.animationGlobal;
	}

	public static WeaponShape Measure(byte[,,] voxels)
	{
		WeaponShape result = default;
		if (voxels == null)
		{
			return result;
		}
		int length = voxels.GetLength(0);
		int length2 = voxels.GetLength(1);
		int length3 = voxels.GetLength(2);
		int num = length;
		int num2 = -1;
		int num3 = length2;
		int num4 = -1;
		int num5 = length3;
		int num6 = -1;
		int num7 = 0;
		for (int i = 0; i < length; i++)
		{
			for (int j = 0; j < length2; j++)
			{
				for (int k = 0; k < length3; k++)
				{
					if (voxels[i, j, k] != 0)
					{
						num7++;
						if (i < num)
						{
							num = i;
						}
						if (i > num2)
						{
							num2 = i;
						}
						if (j < num3)
						{
							num3 = j;
						}
						if (j > num4)
						{
							num4 = j;
						}
						if (k < num5)
						{
							num5 = k;
						}
						if (k > num6)
						{
							num6 = k;
						}
					}
				}
			}
		}
		if (num7 == 0)
		{
			return result;
		}
		result.SolidVoxels = num7;
		bool flag = num6 - num5 >= num2 - num;
		result.LengthVoxels = (flag ? (num6 - num5 + 1) : (num2 - num + 1));
		result.WidthVoxels = (flag ? (num2 - num + 1) : (num6 - num5 + 1));
		result.ThicknessVoxels = num4 - num3 + 1;
		return result;
	}
}
public static class WeaponGeometry
{
	public struct Packed
	{
		public bool Valid;

		public byte[,,] Voxels;

		public int Len;

		public int Wid;

		public int Thk;

		public int MinY;

		public int MaxY;

		public bool LengthZ;

		public bool GripAtMaxEnd;

		public float Size;

		public int DimX;

		public int DimY;

		public int DimZ;

		public int VoxelCount;
	}

	public sealed class Mask2D
	{
		public int W;

		public int H;

		public long[] Bits;

		public int Count;

		public static Mask2D FromPacked(Packed p)
		{
			Mask2D mask2D = new Mask2D
			{
				W = p.Len * 4,
				H = p.Wid * 4
			};
			mask2D.Bits = new long[mask2D.W * mask2D.H + 63 >> 6];
			for (int i = 0; i < p.Len; i++)
			{
				for (int j = 0; j < p.Wid; j++)
				{
					bool flag = false;
					for (int k = p.MinY; k <= p.MaxY; k++)
					{
						if (flag)
						{
							break;
						}
						if (k >= 0 && k < p.DimY && p.Voxels[i, k, j] != 0)
						{
							flag = true;
						}
					}
					if (!flag)
					{
						continue;
					}
					for (int l = 0; l < 4; l++)
					{
						for (int m = 0; m < 4; m++)
						{
							mask2D.Set(i * 4 + l, j * 4 + m, v: true);
						}
					}
				}
			}
			return mask2D;
		}

		public bool Get(int x, int z)
		{
			if (x < 0 || z < 0 || x >= W || z >= H)
			{
				return false;
			}
			int num = z * W + x;
			return (Bits[num >> 6] & (1L << num)) != 0;
		}

		public void Set(int x, int z, bool v)
		{
			if (x < 0 || z < 0 || x >= W || z >= H)
			{
				return;
			}
			int num = z * W + x;
			long num2 = 1L << (num & 0x3F);
			if ((Bits[num >> 6] & num2) != 0 != v)
			{
				if (v)
				{
					Bits[num >> 6] |= num2;
					Count++;
				}
				else
				{
					Bits[num >> 6] &= ~num2;
					Count--;
				}
			}
		}
	}

	public sealed class Field3D
	{
		public int W;

		public int H;

		public int D;

		public float[] Data;

		public float At(int i, int j, int k)
		{
			return Data[i + j * W + k * W * H];
		}

		public void MirrorZ()
		{
			for (int i = 0; i < D / 2; i++)
			{
				for (int j = 0; j < H; j++)
				{
					for (int k = 0; k < W; k++)
					{
						int num = k + j * W + i * W * H;
						int num2 = k + j * W + (D - 1 - i) * W * H;
						float num3 = Data[num];
						Data[num] = Data[num2];
						Data[num2] = num3;
					}
				}
			}
		}

		public static Field3D Build(Packed p, Mask2D mask, float[] cutDist = null, float bevelSub = 0f, float minHalfSub = 0f, float[] edgeTaper = null)
		{
			Field3D field3D = new Field3D
			{
				W = p.Len * 4 + 2,
				H = p.Thk * 4 + 2,
				D = p.Wid * 4 + 2
			};
			int num = field3D.W * field3D.H * field3D.D;
			field3D.Data = new float[num];
			float[] array = new float[num];
			int num2 = p.Len * 4;
			int num3 = p.Wid * 4;
			float[] array2 = new float[num2 * num3];
			float[] array3 = new float[num2 * num3];
			bool flag = cutDist != null && bevelSub > 0f;
			for (int i = 0; i < p.Wid; i++)
			{
				for (int j = 0; j < p.Len; j++)
				{
					int num4 = -1;
					int num5 = -1;
					for (int k = 0; k < p.DimY; k++)
					{
						if (p.Voxels[j, k, i] != 0)
						{
							if (num4 < 0)
							{
								num4 = k;
							}
							num5 = k;
						}
					}
					if (num4 < 0)
					{
						continue;
					}
					float num6 = (float)(num4 + num5 + 1 - 2 * p.MinY) * 0.5f * 4f;
					float num7 = (float)((num5 - num4 + 1) * 4) * 0.5f;
					for (int l = 0; l < 4; l++)
					{
						for (int m = 0; m < 4; m++)
						{
							int num8 = j * 4 + m;
							int num9 = i * 4 + l;
							int num10 = num8 + num9 * num2;
							array2[num10] = num6;
							array3[num10] = num7;
						}
					}
				}
			}
			for (int n = 0; n < field3D.W; n++)
			{
				for (int num11 = 0; num11 < field3D.H; num11++)
				{
					for (int num12 = 0; num12 < field3D.D; num12++)
					{
						bool flag2 = false;
						int num13 = n - 1;
						int num14 = num11 - 1;
						int num15 = num12 - 1;
						if (num13 >= 0 && num14 >= 0 && num15 >= 0 && num13 < p.Len * 4 && num15 < p.Wid * 4 && num14 < p.Thk * 4)
						{
							int num16 = num13 / 4;
							int num17 = num15 / 4;
							int num18 = p.MinY + num14 / 4;
							float num19 = array3[num13 + num15 * num2];
							if (flag && num19 > 0f)
							{
								float num20 = (float)Math.Sqrt(cutDist[num13 + num15 * num2]);
								if (num20 < bevelSub)
								{
									float num21 = (bevelSub - num20) / bevelSub;
									float num22 = ((edgeTaper != null) ? edgeTaper[num13 + num15 * num2] : 1f);
									float num23 = ((minHalfSub > num19 * 0.5f) ? (num19 * 0.5f) : minHalfSub);
									float num24 = num19 - (num19 - num23) * num21 * num22;
									if (num24 < num23)
									{
										num24 = num23;
									}
									if (num24 < num19)
									{
										num19 = num24;
									}
								}
							}
							flag2 = mask.Get(num13, num15) && Math.Abs((float)num14 + 0.5f - array2[num13 + num15 * num2]) <= num19 && num18 >= 0 && num18 < p.DimY && p.Voxels[num16, num18, num17] != 0;
						}
						int num25 = n + num11 * field3D.W + num12 * field3D.W * field3D.H;
						field3D.Data[num25] = (flag2 ? 0f : 1E+09f);
						array[num25] = (flag2 ? 1E+09f : 0f);
					}
				}
			}
			Edt3D(field3D.Data, field3D.W, field3D.H, field3D.D);
			Edt3D(array, field3D.W, field3D.H, field3D.D);
			for (int num26 = 0; num26 < num; num26++)
			{
				float num27 = field3D.Data[num26];
				float num28 = array[num26];
				field3D.Data[num26] = ((num27 > 0.0001f) ? ((float)Math.Sqrt(num27)) : (0f - (float)Math.Sqrt(num28)));
			}
			return field3D;
		}

		public static Field3D BuildAnalytic(Packed p, List<WeaponRefine.Stroke> strokes, float[] edgeTaper = null)
		{
			Field3D field3D = new Field3D
			{
				W = p.Len * 4 + 2,
				H = p.Thk * 4 + 2,
				D = p.Wid * 4 + 2
			};
			int num = field3D.W * field3D.H * field3D.D;
			field3D.Data = new float[num];
			RefineBalance refineBalance = WeaponBalance.Cfg?.refine;
			float bevel = refineBalance?.edgeBevelSub ?? 0f;
			float minHalf = refineBalance?.edgeMinHalfSub ?? 1f;
			int num2 = p.Len * 4;
			int num3 = p.Wid * 4;
			float[] array = new float[num2 * num3];
			float[] array2 = new float[num2 * num3];
			for (int i = 0; i < p.Wid; i++)
			{
				for (int j = 0; j < p.Len; j++)
				{
					int num4 = -1;
					int num5 = -1;
					for (int k = 0; k < p.DimY; k++)
					{
						if (p.Voxels[j, k, i] != 0)
						{
							if (num4 < 0)
							{
								num4 = k;
							}
							num5 = k;
						}
					}
					if (num4 < 0)
					{
						continue;
					}
					float num6 = (float)(num4 + num5 + 1 - 2 * p.MinY) * 0.5f * 4f;
					float num7 = (float)((num5 - num4 + 1) * 4) * 0.5f;
					for (int l = 0; l < 4; l++)
					{
						for (int m = 0; m < 4; m++)
						{
							int num8 = j * 4 + m + (i * 4 + l) * num2;
							array[num8] = num6;
							array2[num8] = num7;
						}
					}
				}
			}
			float[] array3 = new float[num2 * num3];
			for (int n = 0; n < num3; n++)
			{
				for (int num9 = 0; num9 < num2; num9++)
				{
					float num10 = (float)num9 + 0.5f;
					float num11 = (float)n + 0.5f;
					float num12 = float.MaxValue;
					for (int num13 = 0; num13 < strokes.Count; num13++)
					{
						float[] pts = strokes[num13].Pts;
						bool closed = strokes[num13].Closed;
						float num14 = PolyDist(pts, num10, num11, closed);
						bool flag;
						if (closed)
						{
							flag = PointInPoly(pts, num10, num11) == strokes[num13].KeepSide > 0;
						}
						else
						{
							AxisSeg(pts, out var ax, out var az, out var bx, out var bz);
							float num15 = (bx - ax) * (num11 - az) - (bz - az) * (num10 - ax);
							int num16 = ((num15 > 1E-06f) ? 1 : ((num15 < -1E-06f) ? (-1) : 0));
							flag = num16 == 0 || num16 == strokes[num13].KeepSide;
						}
						float num17 = (flag ? num14 : (0f - num14));
						if (num17 < num12)
						{
							num12 = num17;
						}
					}
					array3[n * num2 + num9] = num12;
				}
			}
			SmoothThickness(array, array2, num2, num3);
			for (int num18 = 0; num18 < field3D.D; num18++)
			{
				for (int num19 = 0; num19 < field3D.H; num19++)
				{
					for (int num20 = 0; num20 < field3D.W; num20++)
					{
						int num21 = num20 - 1;
						int num22 = num19 - 1;
						int num23 = num18 - 1;
						float num24 = -1f;
						if (num21 >= 0 && num22 >= 0 && num23 >= 0 && num21 < num2 && num23 < num3 && num22 < p.Thk * 4)
						{
							int num25 = num21 + num23 * num2;
							float num26 = array2[num25];
							if (num26 > 0f)
							{
								float num27 = array3[num25];
								num26 = EdgeHalf(num26, num27, bevel, minHalf, edgeTaper, num25, num3);
								float num28 = Math.Abs((float)num22 + 0.5f - array[num25]);
								num24 = Math.Min(num27, num26 - num28);
							}
						}
						field3D.Data[num20 + num19 * field3D.W + num18 * field3D.W * field3D.H] = num24;
					}
				}
			}
			return field3D;
		}

		public static Field3D BuildAnalyticFromMask(Packed p, Mask2D mask, List<WeaponRefine.CutRec> cuts, float[] edgeTaper = null, int pinSmooth = -1)
		{
			Field3D field3D = new Field3D
			{
				W = p.Len * 4 + 2,
				H = p.Thk * 4 + 2,
				D = p.Wid * 4 + 2
			};
			int num = field3D.W * field3D.H * field3D.D;
			field3D.Data = new float[num];
			RefineBalance refineBalance = WeaponBalance.Cfg?.refine;
			float bevel = refineBalance?.edgeBevelSub ?? 0f;
			float minHalf = refineBalance?.edgeMinHalfSub ?? 1f;
			int num2 = p.Len * 4;
			int num3 = p.Wid * 4;
			float[] array = new float[num2 * num3];
			float[] array2 = new float[num2 * num3];
			for (int i = 0; i < p.Wid; i++)
			{
				for (int j = 0; j < p.Len; j++)
				{
					int num4 = -1;
					int num5 = -1;
					for (int k = 0; k < p.DimY; k++)
					{
						if (p.Voxels[j, k, i] != 0)
						{
							if (num4 < 0)
							{
								num4 = k;
							}
							num5 = k;
						}
					}
					if (num4 < 0)
					{
						continue;
					}
					float num6 = (float)(num4 + num5 + 1 - 2 * p.MinY) * 0.5f * 4f;
					float num7 = (float)((num5 - num4 + 1) * 4) * 0.5f;
					for (int l = 0; l < 4; l++)
					{
						for (int m = 0; m < 4; m++)
						{
							int num8 = j * 4 + m + (i * 4 + l) * num2;
							array[num8] = num6;
							array2[num8] = num7;
						}
					}
				}
			}
			SmoothThickness(array, array2, num2, num3);
			float[] array3 = new float[num2 * num3];
			float[] array4 = new float[num2 * num3];
			bool[] array5 = new bool[num2 * num3];
			bool flag = cuts != null && cuts.Count > 0;
			for (int n = 0; n < num3; n++)
			{
				for (int num9 = 0; num9 < num2; num9++)
				{
					int num10 = num9 + n * num2;
					array5[num10] = num9 < mask.W && n < mask.H && mask.Get(num9, n) && array2[num10] > 0f;
				}
			}
			float[] array6 = new float[num2 * num3];
			for (int num11 = 0; num11 < array6.Length; num11++)
			{
				array6[num11] = float.MaxValue;
			}
			if (flag)
			{
				for (int num12 = 0; num12 < num3; num12++)
				{
					for (int num13 = 0; num13 < num2; num13++)
					{
						int num14 = num13 + num12 * num2;
						float wx = (float)num13 + 0.5f;
						float wz = (float)num12 + 0.5f;
						float num15 = float.MaxValue;
						for (int num16 = 0; num16 < cuts.Count; num16++)
						{
							float num17 = WeaponRefine.CutSignedDist(cuts[num16], wx, wz);
							if (num17 < num15)
							{
								num15 = num17;
							}
						}
						array6[num14] = num15;
					}
				}
			}
			bool[] array7 = new bool[num2 * num3];
			for (int num18 = 0; num18 < array7.Length; num18++)
			{
				array7[num18] = array5[num18] && (!flag || array6[num18] > 0f);
			}
			WeaponRefine.CullIslands(array7, num2, num3);
			for (int num19 = 0; num19 < array7.Length; num19++)
			{
				array3[num19] = (array7[num19] ? 1E+09f : 0f);
				array4[num19] = (array7[num19] ? 0f : 1E+09f);
			}
			for (int num20 = 0; num20 < num3; num20++)
			{
				for (int num21 = 0; num21 < num2; num21++)
				{
					if (array7[num21 + num20 * num2] && (num21 == 0 || num21 == num2 - 1 || num20 == 0 || num20 == num3 - 1))
					{
						array3[num21 + num20 * num2] = 0.25f;
					}
				}
			}
			Edt2D(array3, num2, num3);
			Edt2D(array4, num2, num3);
			float[] array8 = new float[num2 * num3];
			for (int num22 = 0; num22 < array8.Length; num22++)
			{
				array8[num22] = (array7[num22] ? ((float)Math.Sqrt(array3[num22])) : (0f - (float)Math.Sqrt(array4[num22])));
				if (flag && array6[num22] < array8[num22])
				{
					array8[num22] = array6[num22];
				}
			}
			SmoothPin(array8, num2, num3, (pinSmooth >= 0) ? pinSmooth : (refineBalance?.outlineSmooth ?? 6));
			for (int num23 = 0; num23 < field3D.D; num23++)
			{
				for (int num24 = 0; num24 < field3D.H; num24++)
				{
					for (int num25 = 0; num25 < field3D.W; num25++)
					{
						int num26 = num25 - 1;
						int num27 = num24 - 1;
						int num28 = num23 - 1;
						float num29 = -1f;
						if (num26 >= 0 && num27 >= 0 && num28 >= 0 && num26 < num2 && num28 < num3 && num27 < p.Thk * 4)
						{
							int num30 = num26 + num28 * num2;
							float num31 = array2[num30];
							if (num31 > 0f)
							{
								float num32 = array8[num30];
								num31 = EdgeHalf(num31, num32, bevel, minHalf, edgeTaper, num30, num3);
								float num33 = Math.Abs((float)num27 + 0.5f - array[num30]);
								num29 = Math.Min(num32, num31 - num33);
							}
						}
						field3D.Data[num25 + num24 * field3D.W + num23 * field3D.W * field3D.H] = num29;
					}
				}
			}
			if (pinSmooth != 0)
			{
				BlurBand(field3D, 1, 1.5f);
			}
			return field3D;
		}

		private static void SmoothPin(float[] pin, int w, int h, int passes)
		{
			if (pin == null || passes <= 0 || w < 5 || h < 5)
			{
				return;
			}
			float[] array = new float[pin.Length];
			int[] array2 = new int[5] { 1, 4, 6, 4, 1 };
			for (int i = 0; i < passes; i++)
			{
				Array.Copy(pin, array, pin.Length);
				for (int j = 0; j < h; j++)
				{
					for (int k = 0; k < w; k++)
					{
						float num = 0f;
						float num2 = 0f;
						for (int l = -2; l <= 2; l++)
						{
							int num3 = j + l;
							if (num3 < 0 || num3 >= h)
							{
								continue;
							}
							int num4 = array2[l + 2];
							for (int m = -2; m <= 2; m++)
							{
								int num5 = k + m;
								if (num5 >= 0 && num5 < w)
								{
									float num6 = num4 * array2[m + 2];
									num += array[num5 + num3 * w] * num6;
									num2 += num6;
								}
							}
						}
						if (num2 > 0f)
						{
							pin[k + j * w] = num / num2;
						}
					}
				}
			}
		}

		private static float EdgeHalf(float hh, float pind, float bevel, float minHalf, float[] edgeTaper, int ci, float wSub)
		{
			if (pind <= 0f || hh <= 0f)
			{
				return hh;
			}
			if (minHalf > hh * 0.5f)
			{
				minHalf = hh * 0.5f;
			}
			float num = hh;
			if (bevel > 0f)
			{
				float num2 = pind / bevel;
				if (num2 > 1f)
				{
					num2 = 1f;
				}
				float num3 = (float)Math.Sqrt(1f - (1f - num2) * (1f - num2));
				num = minHalf + (hh - minHalf) * num3;
				if (num > hh)
				{
					num = hh;
				}
			}
			if (edgeTaper == null || ci < 0 || ci >= edgeTaper.Length)
			{
				return num;
			}
			RefineBalance refineBalance = WeaponBalance.Cfg?.refine;
			float num4 = refineBalance?.edgeBluntTaper ?? 0.22f;
			if (num4 < 0f)
			{
				num4 = 0f;
			}
			else if (num4 > 0.98f)
			{
				num4 = 0.98f;
			}
			float num5 = hh + (num - hh) * num4;
			float num6 = (edgeTaper[ci] - num4) / (1f - num4);
			if (num6 <= 0f)
			{
				return num5;
			}
			if (num6 > 1f)
			{
				num6 = 1f;
			}
			float num7 = refineBalance?.edgeWedgeSub ?? 9f;
			if (num7 < 1f)
			{
				num7 = 1f;
			}
			float num8 = wSub * 0.45f;
			if (num8 > 1f && num7 > num8)
			{
				num7 = num8;
			}
			float num9 = refineBalance?.edgeApexSub ?? 0.5f;
			if (num9 < 0.6f)
			{
				num9 = 0.6f;
			}
			if (num9 > hh)
			{
				num9 = hh;
			}
			float num10 = pind / num7;
			if (num10 > 1f)
			{
				num10 = 1f;
			}
			float num11 = refineBalance?.edgeWedgePow ?? 1f;
			if (num11 > 1.01f)
			{
				num10 = (float)Math.Pow(num10, num11);
			}
			float num12 = num9 + (hh - num9) * num10;
			float num13 = num5 + (num12 - num5) * num6;
			if (!(num13 < hh))
			{
				return hh;
			}
			return num13;
		}

		public static float[] EdgeTaperMap(Packed p, List<float[]> edges)
		{
			if (edges == null || edges.Count == 0)
			{
				return null;
			}
			RefineBalance refineBalance = WeaponBalance.Cfg?.refine;
			float num = refineBalance?.edgeFeatherSub ?? 12f;
			float num2 = refineBalance?.edgeBluntTaper ?? 0.22f;
			if (num < 1f)
			{
				num = 1f;
			}
			if (num2 < 0f)
			{
				num2 = 0f;
			}
			if (num2 > 1f)
			{
				num2 = 1f;
			}
			int num3 = p.Len * 4;
			int num4 = p.Wid * 4;
			float num5 = (float)num4 * 0.5f;
			if (num > num5)
			{
				num = ((num5 < 2f) ? 2f : num5);
			}
			float[] array = new float[num3 * num4];
			for (int i = 0; i < num4; i++)
			{
				for (int j = 0; j < num3; j++)
				{
					float px = (float)j + 0.5f;
					float pz = (float)i + 0.5f;
					float num6 = float.MaxValue;
					for (int k = 0; k < edges.Count; k++)
					{
						float num7 = PolyDist(edges[k], px, pz);
						if (num7 < num6)
						{
							num6 = num7;
						}
					}
					float num8 = 1f - num6 / num;
					if (num8 < 0f)
					{
						num8 = 0f;
					}
					else if (num8 > 1f)
					{
						num8 = 1f;
					}
					array[j + i * num3] = num2 + (1f - num2) * num8;
				}
			}
			return array;
		}

		public static void BlurBand(Field3D f, int passes, float band)
		{
			if (passes <= 0)
			{
				return;
			}
			int w = f.W;
			int h = f.H;
			int d = f.D;
			float[] array = new float[f.Data.Length];
			float[] array2 = new float[f.Data.Length];
			Array.Copy(f.Data, array, array.Length);
			for (int i = 0; i < passes; i++)
			{
				for (int j = 0; j < d; j++)
				{
					for (int k = 0; k < h; k++)
					{
						for (int l = 0; l < w; l++)
						{
							int num = l + k * w + j * w * h;
							float num2 = array[num];
							if (Math.Abs(num2) > band)
							{
								array2[num] = num2;
								continue;
							}
							float num3 = num2;
							int num4 = 1;
							if (l > 0)
							{
								float num5 = array[num - 1];
								if (Math.Abs(num5) <= band + 1f)
								{
									num3 += num5;
									num4++;
								}
							}
							if (l + 1 < w)
							{
								float num6 = array[num + 1];
								if (Math.Abs(num6) <= band + 1f)
								{
									num3 += num6;
									num4++;
								}
							}
							if (k > 0)
							{
								float num7 = array[num - w];
								if (Math.Abs(num7) <= band + 1f)
								{
									num3 += num7;
									num4++;
								}
							}
							if (k + 1 < h)
							{
								float num8 = array[num + w];
								if (Math.Abs(num8) <= band + 1f)
								{
									num3 += num8;
									num4++;
								}
							}
							if (j > 0)
							{
								float num9 = array[num - w * h];
								if (Math.Abs(num9) <= band + 1f)
								{
									num3 += num9;
									num4++;
								}
							}
							if (j + 1 < d)
							{
								float num10 = array[num + w * h];
								if (Math.Abs(num10) <= band + 1f)
								{
									num3 += num10;
									num4++;
								}
							}
							array2[num] = num3 / (float)num4;
						}
					}
				}
				Array.Copy(array2, array, array.Length);
			}
			Array.Copy(array, f.Data, array.Length);
		}

		private static float SegDist(float px, float pz, float ax, float az, float bx, float bz)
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

		private static float PolyDist(float[] pts, float px, float pz, bool closed = false)
		{
			int num = pts.Length / 2;
			float num2 = float.MaxValue;
			for (int i = 0; i < num - 1; i++)
			{
				float num3 = SegDist(px, pz, pts[i * 2], pts[i * 2 + 1], pts[(i + 1) * 2], pts[(i + 1) * 2 + 1]);
				if (num3 < num2)
				{
					num2 = num3;
				}
			}
			if (closed && num > 2)
			{
				float num4 = SegDist(px, pz, pts[(num - 1) * 2], pts[(num - 1) * 2 + 1], pts[0], pts[1]);
				if (num4 < num2)
				{
					num2 = num4;
				}
			}
			return num2;
		}

		private static void SmoothThickness(float[] colC, float[] colH, int W, int H)
		{
			float[] array = new float[W * H];
			float[] array2 = new float[W * H];
			Array.Copy(colC, array, colC.Length);
			Array.Copy(colH, array2, colH.Length);
			for (int i = 0; i < H; i++)
			{
				for (int j = 0; j < W; j++)
				{
					int num = j + i * W;
					if (colH[num] <= 0f)
					{
						continue;
					}
					float num2 = 0f;
					float num3 = 0f;
					float num4 = 0f;
					for (int k = -2; k <= 2; k++)
					{
						for (int l = -2; l <= 2; l++)
						{
							int num5 = j + l;
							int num6 = i + k;
							if (num5 >= 0 && num5 < W && num6 >= 0 && num6 < H)
							{
								int num7 = num5 + num6 * W;
								if (!(colH[num7] <= 0f))
								{
									float num8 = ((l == 0 && k == 0) ? 2f : 1f);
									num2 += colH[num7] * num8;
									num3 += colC[num7] * num8;
									num4 += num8;
								}
							}
						}
					}
					if (!(num4 <= 0f))
					{
						array[num] = num3 / num4;
						array2[num] = num2 / num4;
					}
				}
			}
			Array.Copy(array, colC, colC.Length);
			Array.Copy(array2, colH, colH.Length);
		}

		private static void AxisSeg(float[] pts, out float ax, out float az, out float bx, out float bz)
		{
			int num = pts.Length / 2;
			ax = pts[0];
			az = pts[1];
			bx = pts[2];
			bz = pts[3];
			float num2 = -1f;
			for (int i = 0; i < num - 1; i++)
			{
				float num3 = pts[(i + 1) * 2] - pts[i * 2];
				float num4 = pts[(i + 1) * 2 + 1] - pts[i * 2 + 1];
				float num5 = num3 * num3 + num4 * num4;
				if (!(num5 <= num2))
				{
					num2 = num5;
					ax = pts[i * 2];
					az = pts[i * 2 + 1];
					bx = pts[(i + 1) * 2];
					bz = pts[(i + 1) * 2 + 1];
				}
			}
		}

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
	}

	private sealed class QuadCtx
	{
		public MeshData Mesh;

		public float[] Vert;

		public float[] Normals;

		public bool[] Has;

		public Packed Packed;

		public TextureAtlasPosition Tex;

		public float TileU;

		public float TileV;

		public float FlipU;

		public float FlipV;

		public int CX;

		public int CY;

		public int CZ;

		public int QuadIndex;

		public float[] SmoothW;

		public int SW;

		public int SH;

		public float[] NormalAcc;

		public int[] ViCell;

		public byte[] EdgeBand;

		public int EdgeLS;

		public int EdgeWS;

		public float EdgeUOff;
	}

	public const string ModeVoxel = "voxel";

	public const string ModeSmooth = "smooth";

	public const string RenderModeAttr = "ffRenderMode";

	public const string ThinAttr = "ffThinVox";

	public const string MirrorAttr = "ffMirrorZ";

	public const int SubDiv = 4;

	public static int SmoothIterations = 1;

	public static int SmoothIterationsRefined = 2;

	private static readonly int[,] EdgeCorner = new int[12, 2]
	{
		{ 0, 1 },
		{ 2, 3 },
		{ 4, 5 },
		{ 6, 7 },
		{ 0, 2 },
		{ 1, 3 },
		{ 4, 6 },
		{ 5, 7 },
		{ 0, 4 },
		{ 1, 5 },
		{ 2, 6 },
		{ 3, 7 }
	};

	private static readonly Vec3f[] CornerOffset = new Vec3f[8]
	{
		new Vec3f(0f, 0f, 0f),
		new Vec3f(1f, 0f, 0f),
		new Vec3f(0f, 1f, 0f),
		new Vec3f(1f, 1f, 0f),
		new Vec3f(0f, 0f, 1f),
		new Vec3f(1f, 0f, 1f),
		new Vec3f(0f, 1f, 1f),
		new Vec3f(1f, 1f, 1f)
	};

	private const int AxisX = 0;

	private const int AxisY = 1;

	private const int AxisZ = 2;

	private const float UvPeriod = 0.25f;

	private const float UvPeriodCube = 1f;

	public static float ThinTargetOf(ItemStack stack)
	{
		float? num;
		if (stack == null)
		{
			num = null;
		}
		else
		{
			ITreeAttribute attributes = stack.Attributes;
			num = ((attributes != null) ? new float?(attributes.GetFloat("ffThinVox", 0f)) : ((float?)null));
		}
		float? num2 = num;
		float valueOrDefault = num2.GetValueOrDefault();
		if (!(valueOrDefault < 0f))
		{
			return valueOrDefault;
		}
		return 0f;
	}

	public static float ThinRatio(ItemStack stack, Packed p)
	{
		float num = ThinTargetOf(stack);
		if (num <= 0f)
		{
			return 1f;
		}
		int num2 = p.MaxY - p.MinY + 1;
		if (num2 <= 0)
		{
			return 1f;
		}
		float num3 = num / (float)num2;
		if (num3 > 1f)
		{
			num3 = 1f;
		}
		if (num3 < 0.03f)
		{
			num3 = 0.03f;
		}
		return num3;
	}

	public static float ClampThinTarget(float t)
	{
		if (t > 8f)
		{
			return 8f;
		}
		if (t < 0.25f)
		{
			return 0.25f;
		}
		return t;
	}

	public static Packed Pack(byte[,,] voxels, int flip, float size)
	{
		Packed result = new Packed
		{
			Valid = false
		};
		if (voxels == null)
		{
			return result;
		}
		int length = voxels.GetLength(1);
		int length2 = voxels.GetLength(0);
		int length3 = voxels.GetLength(2);
		int[] array = Bounds(voxels);
		int num = array[0];
		int num2 = array[1];
		int num3 = array[2];
		int num4 = array[3];
		int num5 = array[4];
		int num6 = array[5];
		if (num2 < 0 || num6 < 0 || num4 < 0)
		{
			return result;
		}
		bool flag = num6 - num5 >= num2 - num;
		int num7 = EndWeight(voxels, flag, atMaxEnd: false, num, num2, num5, num6);
		int num8 = EndWeight(voxels, flag, atMaxEnd: true, num, num2, num5, num6);
		bool flag2 = num8 < num7;
		if (num7 == num8)
		{
			flag2 = false;
		}
		if (flip != 0)
		{
			flag2 = !flag2;
		}
		byte[,,] array2 = new byte[length2, length, length3];
		int num9 = 0;
		for (int i = 0; i < length2; i++)
		{
			for (int j = 0; j < length; j++)
			{
				for (int k = 0; k < length3; k++)
				{
					if (voxels[i, j, k] != 0)
					{
						if (flag)
						{
							array2[flag2 ? (num6 - k) : (k - num5), j, i - num] = voxels[i, j, k];
						}
						else
						{
							array2[flag2 ? (num2 - i) : (i - num), j, k - num5] = voxels[i, j, k];
						}
						num9++;
					}
				}
			}
		}
		if (num9 == 0)
		{
			return result;
		}
		result.Valid = true;
		result.Voxels = array2;
		result.Len = (flag ? (num6 - num5 + 1) : (num2 - num + 1));
		result.Wid = (flag ? (num2 - num + 1) : (num6 - num5 + 1));
		result.Thk = num4 - num3 + 1;
		result.MinY = num3;
		result.MaxY = num4;
		result.LengthZ = flag;
		result.GripAtMaxEnd = flag2;
		result.Size = size;
		result.DimX = length2;
		result.DimY = length;
		result.DimZ = length3;
		result.VoxelCount = num9;
		return result;
	}

	public static int[] Bounds(byte[,,] v)
	{
		int length = v.GetLength(0);
		int length2 = v.GetLength(1);
		int length3 = v.GetLength(2);
		int num = length;
		int num2 = -1;
		int num3 = length2;
		int num4 = -1;
		int num5 = length3;
		int num6 = -1;
		for (int i = 0; i < length; i++)
		{
			for (int j = 0; j < length2; j++)
			{
				for (int k = 0; k < length3; k++)
				{
					if (v[i, j, k] != 0)
					{
						if (i < num)
						{
							num = i;
						}
						if (i > num2)
						{
							num2 = i;
						}
						if (j < num3)
						{
							num3 = j;
						}
						if (j > num4)
						{
							num4 = j;
						}
						if (k < num5)
						{
							num5 = k;
						}
						if (k > num6)
						{
							num6 = k;
						}
					}
				}
			}
		}
		return new int[6] { num, num2, num3, num4, num5, num6 };
	}

	public static int EndWeight(byte[,,] v, bool lengthZ, bool atMaxEnd, int minX, int maxX, int minZ, int maxZ)
	{
		int num = 0;
		int length = v.GetLength(1);
		if (lengthZ)
		{
			int num2 = (atMaxEnd ? Math.Max(minZ, maxZ - 1) : minZ);
			int num3 = (atMaxEnd ? maxZ : Math.Min(maxZ, minZ + 1));
			for (int i = num2; i <= num3; i++)
			{
				for (int j = minX; j <= maxX; j++)
				{
					for (int k = 0; k < length; k++)
					{
						if (v[j, k, i] != 0)
						{
							num++;
						}
					}
				}
			}
		}
		else
		{
			int num4 = (atMaxEnd ? Math.Max(minX, maxX - 1) : minX);
			int num5 = (atMaxEnd ? maxX : Math.Min(maxX, minX + 1));
			for (int l = num4; l <= num5; l++)
			{
				for (int m = minZ; m <= maxZ; m++)
				{
					for (int n = 0; n < length; n++)
					{
						if (v[l, n, m] != 0)
						{
							num++;
						}
					}
				}
			}
		}
		return num;
	}

	public static float SizeOf(ItemStack stack)
	{
		float num = stack.Attributes.GetFloat("forgeSize", 1.5f);
		if (num < 0.3f)
		{
			num = 0.3f;
		}
		if (num > 3f)
		{
			num = 3f;
		}
		return num;
	}

	private static void Edt2D(float[] f, int W, int H)
	{
		int num = Math.Max(W, H);
		float[] array = new float[num];
		float[] array2 = new float[num];
		int[] v = new int[num];
		float[] z = new float[num + 1];
		for (int i = 0; i < H; i++)
		{
			int num2 = i * W;
			for (int j = 0; j < W; j++)
			{
				array[j] = f[num2 + j];
			}
			Edt1D(array, W, array2, v, z);
			for (int k = 0; k < W; k++)
			{
				f[num2 + k] = array2[k];
			}
		}
		for (int l = 0; l < W; l++)
		{
			for (int m = 0; m < H; m++)
			{
				array[m] = f[l + m * W];
			}
			Edt1D(array, H, array2, v, z);
			for (int n = 0; n < H; n++)
			{
				f[l + n * W] = array2[n];
			}
		}
	}

	private static void Edt3D(float[] f, int W, int H, int D)
	{
		int num = Math.Max(W, Math.Max(H, D));
		float[] array = new float[num];
		float[] array2 = new float[num];
		int[] v = new int[num];
		float[] z = new float[num + 1];
		for (int i = 0; i < D; i++)
		{
			for (int j = 0; j < H; j++)
			{
				int num2 = j * W + i * W * H;
				for (int k = 0; k < W; k++)
				{
					array[k] = f[num2 + k];
				}
				Edt1D(array, W, array2, v, z);
				for (int l = 0; l < W; l++)
				{
					f[num2 + l] = array2[l];
				}
			}
		}
		for (int m = 0; m < D; m++)
		{
			for (int n = 0; n < W; n++)
			{
				for (int num3 = 0; num3 < H; num3++)
				{
					array[num3] = f[n + num3 * W + m * W * H];
				}
				Edt1D(array, H, array2, v, z);
				for (int num4 = 0; num4 < H; num4++)
				{
					f[n + num4 * W + m * W * H] = array2[num4];
				}
			}
		}
		for (int num5 = 0; num5 < H; num5++)
		{
			for (int num6 = 0; num6 < W; num6++)
			{
				for (int num7 = 0; num7 < D; num7++)
				{
					array[num7] = f[num6 + num5 * W + num7 * W * H];
				}
				Edt1D(array, D, array2, v, z);
				for (int num8 = 0; num8 < D; num8++)
				{
					f[num6 + num5 * W + num8 * W * H] = array2[num8];
				}
			}
		}
	}

	private static void Edt1D(float[] f, int n, float[] d, int[] v, float[] z)
	{
		int num = 0;
		v[0] = 0;
		z[0] = float.NegativeInfinity;
		z[1] = float.PositiveInfinity;
		for (int i = 1; i < n; i++)
		{
			float num2 = 2f * (float)i - 2f * (float)v[num];
			float num3;
			for (num3 = ((num2 == 0f) ? float.PositiveInfinity : ((f[i] + (float)(i * i) - (f[v[num]] + (float)(v[num] * v[num]))) / num2)); num3 <= z[num]; num3 = ((num2 == 0f) ? float.PositiveInfinity : ((f[i] + (float)(i * i) - (f[v[num]] + (float)(v[num] * v[num]))) / num2)))
			{
				num--;
				num2 = 2f * (float)i - 2f * (float)v[num];
			}
			num++;
			v[num] = i;
			z[num] = num3;
			z[num + 1] = float.PositiveInfinity;
		}
		num = 0;
		for (int j = 0; j < n; j++)
		{
			for (; z[num + 1] < (float)j; num++)
			{
			}
			float num4 = j - v[num];
			d[j] = num4 * num4 + f[v[num]];
		}
	}

	public static MeshData Build(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels, string mode)
	{
		return Build(capi, stack, voxels, mode, SizeOf(stack));
	}

	public static MeshData Build(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels, string mode, float size)
	{
		Packed p = Pack(voxels, stack.Attributes.GetInt("forgeFlip", 0), size);
		if (!p.Valid)
		{
			return null;
		}
		if (mode == "smooth")
		{
			MeshData val = null;
			bool cube = WeaponBalance.Cfg?.refine?.cubeRender ?? true;
			try
			{
				val = BuildSmooth(capi, stack, p, voxels, cube);
			}
			catch (Exception ex)
			{
				if (capi != null)
				{
					ILogger logger = ((ICoreAPI)capi).Logger;
					if (logger != null)
					{
						logger.Warning("[freeforge] 平滑网格失败，退回方块：{0}", new object[1] { ex.Message });
					}
				}
			}
			if (val != null)
			{
				return val;
			}
		}
		return BuildVoxel(capi, stack, p);
	}

	private static MeshData BuildVoxel(ICoreClientAPI capi, ItemStack stack, Packed p)
	{
		return ItemWorkItem.GenMesh(capi, stack, p.Voxels);
	}

	private static bool ShouldMirrorZ(ItemStack stack, Packed p, List<float[]> edges)
	{
		if (((stack != null) ? stack.Attributes : null) == null)
		{
			return false;
		}
		int num = stack.Attributes.GetInt("ffMirrorZ", -1);
		if (num >= 0)
		{
			return num == 1;
		}
		if (edges == null || edges.Count == 0)
		{
			return false;
		}
		double num2 = 0.0;
		long num3 = 0L;
		for (int i = 0; i < edges.Count; i++)
		{
			float[] array = edges[i];
			for (int j = 1; j < array.Length; j += 2)
			{
				num2 += (double)array[j];
				num3++;
			}
		}
		if (num3 == 0L)
		{
			return false;
		}
		return num2 / (double)num3 < (double)((float)(p.Wid * 4) * 0.5f);
	}

	public static bool EffectiveMirror(ItemStack stack)
	{
		if (((stack != null) ? stack.Attributes : null) == null)
		{
			return false;
		}
		int num = stack.Attributes.GetInt("ffMirrorZ", -1);
		if (num >= 0)
		{
			return num == 1;
		}
		try
		{
			byte[,,] voxels = ItemWorkItem.GetVoxels(stack);
			if (voxels == null)
			{
				return false;
			}
			Packed p = Pack(voxels, stack.Attributes.GetInt("forgeFlip", 0), WeaponMeshBuilder.SizeFor(stack));
			if (!p.Valid)
			{
				return false;
			}
			return ShouldMirrorZ(stack, p, WeaponRefine.LoadEdges(stack, voxels, p));
		}
		catch
		{
			return false;
		}
	}

	private static void QuantizeMaskToVoxels(Mask2D mask)
	{
		if (mask == null)
		{
			return;
		}
		int num = mask.W / 4;
		int num2 = mask.H / 4;
		int num3 = 8;
		for (int i = 0; i < num2; i++)
		{
			for (int j = 0; j < num; j++)
			{
				int num4 = 0;
				for (int k = 0; k < 4; k++)
				{
					for (int l = 0; l < 4; l++)
					{
						if (mask.Get(j * 4 + l, i * 4 + k))
						{
							num4++;
						}
					}
				}
				if (num4 == 0 || num4 == 16)
				{
					continue;
				}
				bool v = num4 > num3;
				for (int m = 0; m < 4; m++)
				{
					for (int n = 0; n < 4; n++)
					{
						mask.Set(j * 4 + n, i * 4 + m, v);
					}
				}
			}
		}
	}

	private static MeshData BuildSmooth(ICoreClientAPI capi, ItemStack stack, Packed p, byte[,,] source, bool cube = false)
	{
		//IL_0d25: Unknown result type (might be due to invalid IL or missing references)
		//IL_0d2c: Expected Obj, but got Unknown
		//IL_0d43: Unknown result type (might be due to invalid IL or missing references)
		//IL_0d4a: Expected Obj, but got Unknown
		//IL_0d4d: Unknown result type (might be due to invalid IL or missing references)
		Mask2D mask2D = Mask2D.FromPacked(p);
		float num = ThinRatio(stack, p);
		List<WeaponRefine.CutRec> list = WeaponRefine.LoadCuts(stack);
		bool flag = WeaponRefine.LoadMask(stack, source, p) != null || list.Count > 0;
		if (cube && !flag)
		{
			return EmitVoxelBoxes(capi, stack, p, num);
		}
		Mask2D mask2D2 = WeaponRefine.LoadMask(stack, source, p);
		float[] array = null;
		float bevelSub = 0f;
		float minHalfSub = 1f;
		float[] smoothW = null;
		int swW = 0;
		int swH = 0;
		if (mask2D2 != null)
		{
			int count = mask2D.Count;
			for (int i = 0; i < mask2D.H; i++)
			{
				for (int j = 0; j < mask2D.W; j++)
				{
					if (!mask2D2.Get(j, i))
					{
						mask2D.Set(j, i, v: false);
					}
				}
			}
			if (capi != null)
			{
				ILogger logger = ((ICoreAPI)capi).Logger;
				if (logger != null)
				{
					logger.Notification("[freeforge] 精修掩码参与建场：{0} → {1} 子格（{2}×{3}）", new object[4] { count, mask2D.Count, mask2D.W, mask2D.H });
				}
			}
			RefineBalance refineBalance = WeaponBalance.Cfg?.refine;
			bevelSub = refineBalance?.edgeBevelSub ?? 0f;
			minHalfSub = refineBalance?.edgeMinHalfSub ?? 1f;
			Mask2D mask2D3 = Mask2D.FromPacked(p);
			int w = mask2D.W;
			int h = mask2D.H;
			array = new float[w * h];
			int num2 = 0;
			for (int k = 0; k < h; k++)
			{
				for (int l = 0; l < w; l++)
				{
					bool flag2 = mask2D3.Get(l, k) && !mask2D2.Get(l, k);
					array[k * w + l] = (flag2 ? 0f : 1E+09f);
					if (flag2)
					{
						num2++;
					}
				}
			}
			if (num2 > 0)
			{
				Edt2D(array, w, h);
			}
			else
			{
				array = null;
			}
			float num3 = refineBalance?.smoothBandSub ?? 16f;
			if (num3 > 0.5f)
			{
				smoothW = new float[w * h];
				swW = w;
				swH = h;
				if (array != null)
				{
					float[] array2 = WeaponRefine.LoadCutEnds(stack);
					float num4 = refineBalance?.sharpCapSub ?? 3f;
					float val = refineBalance?.sharpFadeSub ?? 8f;
					for (int m = 0; m < smoothW.Length; m++)
					{
						float num5 = (float)Math.Sqrt(array[m]);
						float num6 = 1f - num5 / num3;
						if (num6 <= 0f)
						{
							smoothW[m] = 0f;
							continue;
						}
						if (array2 != null)
						{
							int num7 = m % w;
							int num8 = m / w;
							float num9 = (Math.Min(WeaponRefine.DistPoint(array2[0], array2[1], (float)num7 + 0.5f, (float)num8 + 0.5f), WeaponRefine.DistPoint(array2[2], array2[3], (float)num7 + 0.5f, (float)num8 + 0.5f)) - num4) / Math.Max(1f, val);
							if (num9 < 0f)
							{
								num9 = 0f;
							}
							else if (num9 > 1f)
							{
								num9 = 1f;
							}
							num6 *= num9;
						}
						if (num6 > 1f)
						{
							num6 = 1f;
						}
						smoothW[m] = num6;
					}
				}
			}
		}
		if (cube && list.Count == 0)
		{
			QuantizeMaskToVoxels(mask2D);
		}
		List<WeaponRefine.Stroke> list2 = WeaponRefine.LoadStrokes(stack, source, p);
		float[] array3 = null;
		List<float[]> list3 = null;
		try
		{
			list3 = WeaponRefine.LoadEdges(stack, source, p);
			array3 = Field3D.EdgeTaperMap(p, list3);
			if (list3.Count > 0 && capi != null)
			{
				ILogger logger2 = ((ICoreAPI)capi).Logger;
				if (logger2 != null)
				{
					logger2.Notification("[freeforge] 刃线参与建场：{0} 段、总长 {1:0.#} 体素", new object[2]
					{
						list3.Count,
						WeaponRefine.EdgeLengthSub(list3) / 4f
					});
				}
			}
		}
		catch (Exception ex)
		{
			if (capi != null)
			{
				ILogger logger3 = ((ICoreAPI)capi).Logger;
				if (logger3 != null)
				{
					logger3.Warning("[freeforge] 刃线读取失败，按旧外观建场：{0}", new object[1] { ex.Message });
				}
			}
		}
		byte[] array4 = null;
		if (array3 != null && array3.Length != 0)
		{
			float num10 = WeaponBalance.Cfg?.refine?.edgeBandTaper ?? 0.55f;
			array4 = new byte[array3.Length];
			for (int n = 0; n < array3.Length; n++)
			{
				array4[n] = ((array3[n] >= num10) ? ((byte)1) : ((byte)0));
			}
		}
		List<WeaponRefine.CutRec> list4 = list;
		Field3D field3D;
		if (list4.Count <= 0 && mask2D2 == null && array3 == null)
		{
			field3D = ((list2.Count <= 0) ? Field3D.Build(p, mask2D, array, bevelSub, minHalfSub) : Field3D.BuildAnalytic(p, list2, array3));
		}
		else
		{
			field3D = Field3D.BuildAnalyticFromMask(p, mask2D, list4, array3, (!cube) ? (-1) : 0);
			if (capi != null)
			{
				ILogger logger4 = ((ICoreAPI)capi).Logger;
				if (logger4 != null)
				{
					logger4.Notification("[freeforge] 建场：掩码+刀口（刀口 {0} 段、掩码 {1}、折线 {2} 条）", new object[3]
					{
						list4.Count,
						(mask2D2 != null) ? "有" : "无",
						list2.Count
					});
				}
			}
		}
		try
		{
			if (ShouldMirrorZ(stack, p, list3))
			{
				field3D.MirrorZ();
				if (smoothW != null)
				{
					float[] array5 = new float[smoothW.Length];
					for (int num11 = 0; num11 < swH; num11++)
					{
						Array.Copy(smoothW, num11 * swW, array5, (swH - 1 - num11) * swW, swW);
					}
					smoothW = array5;
				}
				if (array4 != null)
				{
					byte[] array6 = new byte[array4.Length];
					int num12 = p.Len * 4;
					int num13 = p.Wid * 4;
					for (int num14 = 0; num14 < num13; num14++)
					{
						Array.Copy(array4, num14 * num12, array6, (num13 - 1 - num14) * num12, num12);
					}
					array4 = array6;
				}
			}
		}
		catch (Exception ex2)
		{
			if (capi != null)
			{
				ILogger logger5 = ((ICoreAPI)capi).Logger;
				if (logger5 != null)
				{
					logger5.Warning("[freeforge] 刃口朝向镜像失败，按原样建场：{0}", new object[1] { ex2.Message });
				}
			}
		}
		if (cube)
		{
			return EmitCubes(capi, stack, p, field3D, num);
		}
		int w2 = field3D.W;
		int h2 = field3D.H;
		int d = field3D.D;
		int num15 = w2 - 1;
		int num16 = h2 - 1;
		int num17 = d - 1;
		int num18 = num15 * num16 * num17;
		float[] array7 = new float[num18 * 3];
		float[] array8 = new float[num18 * 3];
		bool[] array9 = new bool[num18];
		float[] array10 = new float[8];
		for (int num19 = 0; num19 < num15; num19++)
		{
			for (int num20 = 0; num20 < num16; num20++)
			{
				for (int num21 = 0; num21 < num17; num21++)
				{
					GetCorners(field3D, num19, num20, num21, array10);
					int num22 = 0;
					float num23 = 0f;
					float num24 = 0f;
					float num25 = 0f;
					for (int num26 = 0; num26 < 12; num26++)
					{
						int num27 = EdgeCorner[num26, 0];
						int num28 = EdgeCorner[num26, 1];
						float num29 = array10[num27];
						float num30 = array10[num28];
						if (num29 < 0f != num30 < 0f)
						{
							float num31 = num29 / (num29 - num30);
							Vec3f val2 = CornerOffset[num27];
							Vec3f val3 = CornerOffset[num28];
							num23 += val2.X + num31 * (val3.X - val2.X);
							num24 += val2.Y + num31 * (val3.Y - val2.Y);
							num25 += val2.Z + num31 * (val3.Z - val2.Z);
							num22++;
						}
					}
					if (num22 != 0)
					{
						num23 /= (float)num22;
						num24 /= (float)num22;
						num25 /= (float)num22;
						int num32 = CellIndex(num19, num20, num21, num15, num16);
						array7[num32 * 3] = ((float)num19 - 0.5f + num23) / 64f;
						array7[num32 * 3 + 1] = 0.625f + ((float)(p.MinY * 4 + num20) - 0.5f + num24) / 64f;
						array7[num32 * 3 + 2] = ((float)num21 - 0.5f + num25) / 64f;
						array9[num32] = true;
						NormalAt(field3D, num19, num20, num21, num32, array8);
					}
				}
			}
		}
		int num33 = Math.Max(0, (mask2D2 != null) ? SmoothIterationsRefined : SmoothIterations);
		if (num33 > 0)
		{
			float[] array11 = new float[num18 * 3];
			int[] array12 = new int[num18];
			for (int num34 = 0; num34 < num33; num34++)
			{
				Array.Copy(array7, array11, array7.Length);
				Array.Clear(array12, 0, array12.Length);
				for (int num35 = 0; num35 < num15; num35++)
				{
					for (int num36 = 0; num36 < num16; num36++)
					{
						for (int num37 = 0; num37 < num17; num37++)
						{
							int num38 = CellIndex(num35, num36, num37, num15, num16);
							if (array9[num38])
							{
								if (num35 > 0)
								{
									Link(num38, CellIndex(num35 - 1, num36, num37, num15, num16), array11, array12, array7, array9);
								}
								if (num35 < num15 - 1)
								{
									Link(num38, CellIndex(num35 + 1, num36, num37, num15, num16), array11, array12, array7, array9);
								}
								if (num36 > 0)
								{
									Link(num38, CellIndex(num35, num36 - 1, num37, num15, num16), array11, array12, array7, array9);
								}
								if (num36 < num16 - 1)
								{
									Link(num38, CellIndex(num35, num36 + 1, num37, num15, num16), array11, array12, array7, array9);
								}
								if (num37 > 0)
								{
									Link(num38, CellIndex(num35, num36, num37 - 1, num15, num16), array11, array12, array7, array9);
								}
								if (num37 < num17 - 1)
								{
									Link(num38, CellIndex(num35, num36, num37 + 1, num15, num16), array11, array12, array7, array9);
								}
							}
						}
					}
				}
				for (int num39 = 0; num39 < num15; num39++)
				{
					for (int num40 = 0; num40 < num16; num40++)
					{
						for (int num41 = 0; num41 < num17; num41++)
						{
							int num42 = CellIndex(num39, num40, num41, num15, num16);
							if (array9[num42] && array12[num42] != 0 && num39 != 0 && num39 != num15 - 1)
							{
								float num43 = ColumnWeight(num39, num41);
								if (!(num43 <= 0.001f))
								{
									float num44 = array12[num42] + 1;
									float num45 = num43 * 0.5f;
									array7[num42 * 3] = array7[num42 * 3] * (1f - num45) + array11[num42 * 3] / num44 * num45;
									array7[num42 * 3 + 1] = array7[num42 * 3 + 1] * (1f - num45) + array11[num42 * 3 + 1] / num44 * num45;
									array7[num42 * 3 + 2] = array7[num42 * 3 + 2] * (1f - num45) + array11[num42 * 3 + 2] / num44 * num45;
								}
							}
						}
					}
				}
			}
		}
		if (num < 0.999f)
		{
			float num46 = 0.625f + (float)(p.MinY + p.MaxY + 1) * 0.5f / 16f;
			for (int num47 = 0; num47 < num18; num47++)
			{
				if (array9[num47])
				{
					array7[num47 * 3 + 1] = num46 + (array7[num47 * 3 + 1] - num46) * num;
				}
			}
		}
		int num48 = 0;
		for (int num49 = 0; num49 < num15; num49++)
		{
			for (int num50 = 1; num50 < num16; num50++)
			{
				for (int num51 = 1; num51 < num17; num51++)
				{
					if (SignChange(field3D, num49, num50, num51, 1, 0, 0))
					{
						num48++;
					}
				}
			}
		}
		for (int num52 = 1; num52 < num15; num52++)
		{
			for (int num53 = 0; num53 < num16; num53++)
			{
				for (int num54 = 1; num54 < num17; num54++)
				{
					if (SignChange(field3D, num52, num53, num54, 0, 1, 0))
					{
						num48++;
					}
				}
			}
		}
		for (int num55 = 1; num55 < num15; num55++)
		{
			for (int num56 = 1; num56 < num16; num56++)
			{
				for (int num57 = 0; num57 < num17; num57++)
				{
					if (SignChange(field3D, num55, num56, num57, 0, 0, 1))
					{
						num48++;
					}
				}
			}
		}
		if (num48 == 0)
		{
			return null;
		}
		TextureAtlasPosition val4 = AtlasPosition(capi, stack);
		if (val4 == null)
		{
			return null;
		}
		float num58 = val4.x2 - val4.x1;
		int width = ((ITextureAtlasAPI)capi.BlockTextureAtlas).Size.Width;
		int height = ((ITextureAtlasAPI)capi.BlockTextureAtlas).Size.Height;
		float tileU = num58;
		float tileV = val4.y2 - val4.y1;
		float flipU = 2f / (float)width;
		float flipV = 2f / (float)height;
		MeshData val5 = new MeshData(4 * num48, 6 * num48, false, true, true, true);
		val5.XyzFaces = new byte[num48];
		val5.XyzFacesCount = num48;
		CustomMeshDataPartByte val6 = new CustomMeshDataPartByte();
		val6.Conversion = (DataConversion)1;
		((CustomMeshDataPart<byte>)(object)val6).Count = 4 * num48;
		((CustomMeshDataPart<byte>)(object)val6).InterleaveSizes = new int[1] { 1 };
		((CustomMeshDataPart<byte>)(object)val6).InterleaveOffsets = new int[1];
		((CustomMeshDataPart<byte>)(object)val6).InterleaveStride = 1;
		((CustomMeshDataPart<byte>)(object)val6).Values = new byte[4 * num48];
		CustomMeshDataPartByte customBytes = val6;
		val5.CustomBytes = customBytes;
		int vOut = 0;
		int iOut = 0;
		float[] array13 = new float[num18 * 3];
		int[] array14 = new int[4 * num48];
		QuadCtx q = new QuadCtx
		{
			Mesh = val5,
			Vert = array7,
			Has = array9,
			Normals = array8,
			Packed = p,
			Tex = val4,
			TileU = tileU,
			TileV = tileV,
			FlipU = flipU,
			FlipV = flipV,
			CX = num15,
			CY = num16,
			CZ = num17,
			SmoothW = smoothW,
			SW = swW,
			SH = swH,
			NormalAcc = array13,
			ViCell = array14,
			EdgeBand = array4,
			EdgeLS = p.Len * 4,
			EdgeWS = p.Wid * 4,
			EdgeUOff = 0f
		};
		for (int num59 = 0; num59 < num15; num59++)
		{
			for (int num60 = 1; num60 < num16; num60++)
			{
				for (int num61 = 1; num61 < num17; num61++)
				{
					if (SignChange(field3D, num59, num60, num61, 1, 0, 0))
					{
						EmitQuad(ref q, ref vOut, ref iOut, CellIndex(num59, num60 - 1, num61 - 1, num15, num16), CellIndex(num59, num60, num61 - 1, num15, num16), CellIndex(num59, num60, num61, num15, num16), CellIndex(num59, num60 - 1, num61, num15, num16), 0, field3D.At(num59, num60, num61), field3D.At(num59 + 1, num60, num61));
					}
				}
			}
		}
		for (int num62 = 1; num62 < num15; num62++)
		{
			for (int num63 = 0; num63 < num16; num63++)
			{
				for (int num64 = 1; num64 < num17; num64++)
				{
					if (SignChange(field3D, num62, num63, num64, 0, 1, 0))
					{
						EmitQuad(ref q, ref vOut, ref iOut, CellIndex(num62 - 1, num63, num64 - 1, num15, num16), CellIndex(num62, num63, num64 - 1, num15, num16), CellIndex(num62, num63, num64, num15, num16), CellIndex(num62 - 1, num63, num64, num15, num16), 1, field3D.At(num62, num63, num64), field3D.At(num62, num63 + 1, num64));
					}
				}
			}
		}
		for (int num65 = 1; num65 < num15; num65++)
		{
			for (int num66 = 1; num66 < num16; num66++)
			{
				for (int num67 = 0; num67 < num17; num67++)
				{
					if (SignChange(field3D, num65, num66, num67, 0, 0, 1))
					{
						EmitQuad(ref q, ref vOut, ref iOut, CellIndex(num65 - 1, num66 - 1, num67, num15, num16), CellIndex(num65, num66 - 1, num67, num15, num16), CellIndex(num65, num66, num67, num15, num16), CellIndex(num65 - 1, num66, num67, num15, num16), 2, field3D.At(num65, num66, num67), field3D.At(num65, num66, num67 + 1));
					}
				}
			}
		}
		val5.VerticesCount = vOut;
		val5.IndicesCount = iOut;
		for (int num68 = 0; num68 < num18; num68++)
		{
			float num69 = array13[num68 * 3];
			float num70 = array13[num68 * 3 + 1];
			float num71 = array13[num68 * 3 + 2];
			float num72 = (float)Math.Sqrt(num69 * num69 + num70 * num70 + num71 * num71);
			if (!(num72 < 1E-06f))
			{
				array13[num68 * 3] = num69 / num72;
				array13[num68 * 3 + 1] = num70 / num72;
				array13[num68 * 3 + 2] = num71 / num72;
			}
		}
		for (int num73 = 0; num73 < vOut; num73++)
		{
			int num74 = array14[num73];
			val5.Flags[num73] = VertexFlags.PackNormal((double)array13[num74 * 3], (double)array13[num74 * 3 + 1], (double)array13[num74 * 3 + 2]);
		}
		return val5;
		float ColumnWeight(int num76, int num78)
		{
			if (smoothW == null)
			{
				return 0f;
			}
			int num75 = num76;
			int num77 = num78;
			if (num75 < 0)
			{
				num75 = 0;
			}
			if (num75 >= swW)
			{
				num75 = swW - 1;
			}
			if (num77 < 0)
			{
				num77 = 0;
			}
			if (num77 >= swH)
			{
				num77 = swH - 1;
			}
			return smoothW[num77 * swW + num75];
		}
	}

	private static void LogCubeProfile(ICoreClientAPI capi, ItemStack stack, Packed p, Field3D f)
	{
		if (capi == null || !p.Valid || f == null)
		{
			return;
		}
		StringBuilder stringBuilder = new StringBuilder();
		InlineArray4<object> buffer = default;
		buffer[0] = p.Len;
		buffer[1] = p.Wid;
		buffer[2] = p.Thk;
		buffer[3] = ThinRatio(stack, p);
		stringBuilder.AppendFormat("len={0} wid={1} thk={2} thin={3:0.##}", (ReadOnlySpan<object?>)buffer).Append('\n');
		stringBuilder.Append("voxels:").Append('\n');
		for (int num = p.Wid - 1; num >= 0; num--)
		{
			for (int i = 0; i < p.Len; i++)
			{
				int num2 = 0;
				for (int j = 0; j < p.DimY; j++)
				{
					if (p.Voxels[i, j, num] != 0)
					{
						num2++;
					}
				}
				stringBuilder.Append((num2 <= 0) ? '.' : ((char)(48 + Math.Min(num2, 9))));
			}
			stringBuilder.Append('\n');
		}
		stringBuilder.Append("field:").Append('\n');
		for (int num3 = p.Wid - 1; num3 >= 0; num3--)
		{
			for (int k = 0; k < p.Len; k++)
			{
				int num4 = 0;
				for (int l = 0; l < 4; l++)
				{
					for (int m = 0; m < 4; m++)
					{
						for (int n = 0; n < f.H; n++)
						{
							if (f.At(k * 4 + m + 1, n, num3 * 4 + l + 1) > 0f)
							{
								num4++;
							}
						}
					}
				}
				stringBuilder.Append((num4 <= 0) ? '.' : ((char)(48 + Math.Min(9, 1 + num4 / 4))));
			}
			stringBuilder.Append('\n');
		}
		string[] array = new string[6] { "cube-prof-", null, null, null, null, null };
		object obj;
		if (stack == null)
		{
			obj = null;
		}
		else
		{
			CollectibleObject collectible = stack.Collectible;
			if (collectible == null)
			{
				obj = null;
			}
			else
			{
				AssetLocation code = ((RegistryObject)collectible).Code;
				obj = ((code != null) ? code.Path : null);
			}
		}
		if (obj == null)
		{
			obj = "?";
		}
		array[1] = (string)obj;
		array[2] = "-";
		array[3] = p.Len.ToString();
		array[4] = "x";
		array[5] = p.Wid.ToString();
		Diag.Log(capi, string.Concat(array), "\n" + stringBuilder.ToString());
	}

	private static MeshData EmitVoxelBoxes(ICoreClientAPI capi, ItemStack stack, Packed p, float thin)
	{
		//IL_03da: Unknown result type (might be due to invalid IL or missing references)
		//IL_03e1: Expected Obj, but got Unknown
		//IL_03fa: Unknown result type (might be due to invalid IL or missing references)
		//IL_0401: Expected Obj, but got Unknown
		//IL_0404: Unknown result type (might be due to invalid IL or missing references)
		TextureAtlasPosition val = AtlasPosition(capi, stack);
		if (val == null)
		{
			return null;
		}
		int width = ((ITextureAtlasAPI)capi.BlockTextureAtlas).Size.Width;
		int height = ((ITextureAtlasAPI)capi.BlockTextureAtlas).Size.Height;
		float num = val.x2 - val.x1;
		float num2 = val.y2 - val.y1;
		float num3 = 2f / (float)width;
		float num4 = 2f / (float)height;
		int dx = p.DimX;
		int dy = p.DimY;
		int dz = p.DimZ;
		float num5 = 0.625f + (float)(p.MinY + p.MaxY + 1) * 0.5f / 16f;
		List<WeaponSections.Sec> list = null;
		try
		{
			list = WeaponSections.Load(stack);
		}
		catch
		{
			list = null;
		}
		if (list != null && list.Count == 0)
		{
			list = null;
		}
		SecXform[] array = ((list != null) ? SecTree.Spaces(list) : null);
		int num6 = 0;
		for (int i = 0; i < dx; i++)
		{
			for (int j = 0; j < dy; j++)
			{
				for (int k = 0; k < dz; k++)
				{
					if (p.Voxels[i, j, k] == 0)
					{
						continue;
					}
					int num7 = 0;
					for (int l = 0; l < 6; l++)
					{
						if (!Vox(i + ((l == 0) ? (-1) : ((l == 1) ? 1 : 0)), j + ((l == 2) ? (-1) : ((l == 3) ? 1 : 0)), k + ((l == 4) ? (-1) : ((l == 5) ? 1 : 0))))
						{
							num7++;
						}
					}
					num6 += num7;
					if (array != null)
					{
						float x = ((float)i + 0.5f) * 4f;
						int num8 = SecTree.DeepestIndex(list, array, x, ((float)k + 0.5f) * 4f);
						if (num8 >= 0 && SecTree.SeamBand(list, num8, x))
						{
							num6 += num7;
						}
					}
				}
			}
		}
		if (num6 == 0)
		{
			return null;
		}
		try
		{
			StringBuilder stringBuilder = new StringBuilder();
			InlineArray5<object> buffer = default;
			buffer[0] = p.Len;
			buffer[1] = p.Wid;
			buffer[2] = p.Thk;
			buffer[3] = thin;
			buffer[4] = num6;
			stringBuilder.AppendFormat("len={0} wid={1} thk={2} thin={3:0.##} faces={4}", (ReadOnlySpan<object?>)buffer).Append('\n');
			for (int num9 = dz - 1; num9 >= 0; num9--)
			{
				for (int m = 0; m < dx; m++)
				{
					int num10 = 0;
					for (int n = 0; n < dy; n++)
					{
						if (p.Voxels[m, n, num9] != 0)
						{
							num10++;
						}
					}
					stringBuilder.Append((num10 <= 0) ? '.' : ((char)(48 + Math.Min(num10, 9))));
				}
				stringBuilder.Append('\n');
			}
			string[] array2 = new string[6] { "vox-prof-", null, null, null, null, null };
			object obj2;
			if (stack == null)
			{
				obj2 = null;
			}
			else
			{
				CollectibleObject collectible = stack.Collectible;
				if (collectible == null)
				{
					obj2 = null;
				}
				else
				{
					AssetLocation code = ((RegistryObject)collectible).Code;
					obj2 = ((code != null) ? code.Path : null);
				}
			}
			if (obj2 == null)
			{
				obj2 = "?";
			}
			array2[1] = (string)obj2;
			array2[2] = "-";
			array2[3] = p.Len.ToString();
			array2[4] = "x";
			array2[5] = p.Wid.ToString();
			Diag.Log(capi, string.Concat(array2), "\n" + stringBuilder.ToString());
		}
		catch
		{
		}
		MeshData val2 = new MeshData(4 * num6, 6 * num6, false, true, true, true);
		val2.XyzFaces = new byte[num6];
		val2.XyzFacesCount = num6;
		CustomMeshDataPartByte val3 = new CustomMeshDataPartByte();
		val3.Conversion = (DataConversion)1;
		((CustomMeshDataPart<byte>)(object)val3).Count = 4 * num6;
		((CustomMeshDataPart<byte>)(object)val3).InterleaveSizes = new int[1] { 1 };
		((CustomMeshDataPart<byte>)(object)val3).InterleaveOffsets = new int[1];
		((CustomMeshDataPart<byte>)(object)val3).InterleaveStride = 1;
		((CustomMeshDataPart<byte>)(object)val3).Values = new byte[4 * num6];
		val2.CustomBytes = val3;
		int num11 = 0;
		int indicesCount = 0;
		int num12 = 0;
		float[] array3 = new float[12];
		for (int num13 = 0; num13 < 2; num13++)
		{
			for (int num14 = 0; num14 < dx; num14++)
			{
				for (int num15 = 0; num15 < dy; num15++)
				{
					for (int num16 = 0; num16 < dz; num16++)
					{
						byte b = p.Voxels[num14, num15, num16];
						if (b == 0)
						{
							continue;
						}
						float num17 = 0.625f + ((float)(num15 - p.MinY) + 0.5f) * 0.0625f;
						float x2 = ((float)num14 + 0.5f) * 4f;
						float z = ((float)num16 + 0.5f) * 4f;
						SecXform secXform = SecXform.Ident;
						if (array != null)
						{
							int num18 = SecTree.DeepestIndex(list, array, x2, z);
							if (num18 >= 0)
							{
								if (num13 == 1)
								{
									if (!SecTree.SeamBand(list, num18, x2))
									{
										continue;
									}
									secXform = array[list[num18].Parent];
								}
								else
								{
									secXform = array[num18];
								}
							}
							else if (num13 == 1)
							{
								continue;
							}
						}
						else if (num13 == 1)
						{
							continue;
						}
						SecXform secXform2 = secXform.Scaled(1f / 64f);
						float num19 = ((float)num14 + 0.5f) * 0.0625f;
						float num20 = ((float)num16 + 0.5f) * 0.0625f;
						byte b2 = 0;
						if (b != 1)
						{
							b2 = (byte)GameMath.Clamp(10 * (Math.Abs(num14 - 8) + Math.Abs(num16 - 8) + Math.Abs(num15 - 2)), 100, 250);
						}
						for (int num21 = 0; num21 < 6; num21++)
						{
							if (Vox(num14 + ((num21 == 0) ? (-1) : ((num21 == 1) ? 1 : 0)), num15 + ((num21 == 2) ? (-1) : ((num21 == 3) ? 1 : 0)), num16 + ((num21 == 4) ? (-1) : ((num21 == 5) ? 1 : 0))))
							{
								continue;
							}
							int num22 = ((num21 >= 2) ? ((num21 < 4) ? 1 : 2) : 0);
							float num23 = (((num21 & 1) == 0) ? (-1f) : 1f);
							int num24 = ((num22 == 0) ? 2 : 0);
							int num25 = ((num22 != 1) ? 1 : 2);
							for (int num26 = 0; num26 < 4; num26++)
							{
								float num27 = ((num26 == 1 || num26 == 2) ? (1f / 32f) : (-1f / 32f));
								float num28 = ((num26 >= 2) ? (1f / 32f) : (-1f / 32f));
								float num29 = num19;
								float num30 = num17;
								float num31 = num20;
								switch (num22)
								{
								case 0:
									num29 += num23 * (1f / 32f);
									break;
								case 1:
									num30 += num23 * (1f / 32f);
									break;
								default:
									num31 += num23 * (1f / 32f);
									break;
								}
								switch (num24)
								{
								case 0:
									num29 += num27;
									break;
								case 1:
									num30 += num27;
									break;
								default:
									num31 += num27;
									break;
								}
								switch (num25)
								{
								case 0:
									num29 += num28;
									break;
								case 1:
									num30 += num28;
									break;
								default:
									num31 += num28;
									break;
								}
								array3[num26 * 3] = num29;
								array3[num26 * 3 + 1] = num30;
								array3[num26 * 3 + 2] = num31;
							}
							if (!secXform2.IsIdent)
							{
								for (int num32 = 0; num32 < 4; num32++)
								{
									secXform2.Apply(array3[num32 * 3], array3[num32 * 3 + 2], out var ox, out var oz);
									array3[num32 * 3] = ox;
									array3[num32 * 3 + 2] = oz;
								}
							}
							float num33 = array3[3] - array3[0];
							float num34 = array3[4] - array3[1];
							float num35 = array3[5] - array3[2];
							float num36 = array3[6] - array3[0];
							float num37 = array3[7] - array3[1];
							float num38 = array3[8] - array3[2];
							float num39 = num34 * num38 - num35 * num37;
							float num40 = num35 * num36 - num33 * num38;
							float num41 = num33 * num37 - num34 * num36;
							float num42 = ((num22 == 0) ? num23 : 0f);
							float num43 = ((num22 == 1) ? num23 : 0f);
							float num44 = ((num22 == 2) ? num23 : 0f);
							if (num39 * num42 + num40 * num43 + num41 * num44 < 0f)
							{
								for (int num45 = 0; num45 < 3; num45++)
								{
									float num46 = array3[3 + num45];
									array3[3 + num45] = array3[9 + num45];
									array3[9 + num45] = num46;
								}
							}
							int num47 = num11;
							float num48 = 0f;
							float num49 = 0f;
							for (int num50 = 0; num50 < 4; num50++)
							{
								num48 += num24 switch
								{
									1 => array3[num50 * 3 + 1], 
									0 => array3[num50 * 3], 
									_ => array3[num50 * 3 + 2], 
								};
								num49 += num25 switch
								{
									1 => array3[num50 * 3 + 1], 
									0 => array3[num50 * 3], 
									_ => array3[num50 * 3 + 2], 
								};
							}
							num48 *= 0.25f;
							num49 *= 0.25f;
							float num51 = Frac(num48 / 1f);
							float num52 = Frac(num49 / 1f);
							float num53 = val.x1 + 0.5f * num3 + num51 * (num - num3);
							float num54 = val.y1 + 0.5f * num4 + num52 * (num2 - num4);
							for (int num55 = 0; num55 < 4; num55++)
							{
								int num56 = num11 + num55;
								float num57 = array3[num55 * 3];
								float num58 = array3[num55 * 3 + 1];
								float num59 = array3[num55 * 3 + 2];
								if (thin < 0.999f)
								{
									num58 = num5 + (num58 - num5) * thin;
								}
								val2.xyz[num56 * 3] = num57;
								val2.xyz[num56 * 3 + 1] = num58;
								val2.xyz[num56 * 3 + 2] = num59;
								val2.Flags[num56] = VertexFlags.PackNormal((double)num42, (double)num43, (double)num44);
								val2.Uv[num56 * 2] = num53;
								val2.Uv[num56 * 2 + 1] = num54;
								((CustomMeshDataPart<byte>)(object)val2.CustomBytes).Values[num56] = b2;
								val2.Rgba[num56 * 4] = byte.MaxValue;
								val2.Rgba[num56 * 4 + 1] = byte.MaxValue;
								val2.Rgba[num56 * 4 + 2] = byte.MaxValue;
								val2.Rgba[num56 * 4 + 3] = byte.MaxValue;
							}
							val2.AddTextureId(val.atlasTextureId);
							val2.XyzFaces[num12++] = num22 switch
							{
								1 => ((num23 > 0f) ? BlockFacing.UP : BlockFacing.DOWN).MeshDataIndex, 
								0 => ((num23 > 0f) ? BlockFacing.EAST : BlockFacing.WEST).MeshDataIndex, 
								_ => ((num23 > 0f) ? BlockFacing.SOUTH : BlockFacing.NORTH).MeshDataIndex, 
							};
							val2.Indices[indicesCount++] = num47;
							val2.Indices[indicesCount++] = num47 + 1;
							val2.Indices[indicesCount++] = num47 + 2;
							val2.Indices[indicesCount++] = num47;
							val2.Indices[indicesCount++] = num47 + 2;
							val2.Indices[indicesCount++] = num47 + 3;
							num11 += 4;
						}
					}
				}
			}
		}
		val2.VerticesCount = num11;
		val2.IndicesCount = indicesCount;
		return val2;
		bool Vox(int num60, int y, int num61)
		{
			if (num60 >= 0 && y >= 0 && num61 >= 0 && num60 < dx && y < dy && num61 < dz)
			{
				return p.Voxels[num60, y, num61] != 0;
			}
			return false;
		}
	}

	private static MeshData EmitCubes(ICoreClientAPI capi, ItemStack stack, Packed p, Field3D f, float thin)
	{
		//IL_0261: Unknown result type (might be due to invalid IL or missing references)
		//IL_0268: Expected Obj, but got Unknown
		//IL_0281: Unknown result type (might be due to invalid IL or missing references)
		//IL_0288: Expected Obj, but got Unknown
		//IL_028b: Unknown result type (might be due to invalid IL or missing references)
		LogCubeProfile(capi, stack, p, f);
		TextureAtlasPosition val = AtlasPosition(capi, stack);
		if (val == null)
		{
			return null;
		}
		int width = ((ITextureAtlasAPI)capi.BlockTextureAtlas).Size.Width;
		int height = ((ITextureAtlasAPI)capi.BlockTextureAtlas).Size.Height;
		float num = val.x2 - val.x1;
		float num2 = val.y2 - val.y1;
		float num3 = 2f / (float)width;
		float num4 = 2f / (float)height;
		int w = f.W;
		int h = f.H;
		int d = f.D;
		float num5 = 0.625f + (float)(p.MinY + p.MaxY + 1) * 0.5f / 16f;
		List<WeaponRefine.CutRec> list = WeaponRefine.LoadCuts(stack);
		List<WeaponSections.Sec> list2 = null;
		try
		{
			list2 = WeaponSections.Load(stack);
		}
		catch
		{
			list2 = null;
		}
		if (list2 != null && list2.Count == 0)
		{
			list2 = null;
		}
		SecXform[] array = ((list2 != null) ? SecTree.Spaces(list2) : null);
		int num6 = 0;
		for (int i = 0; i < w; i++)
		{
			for (int j = 0; j < h; j++)
			{
				for (int k = 0; k < d; k++)
				{
					if (f.At(i, j, k) <= 0f)
					{
						continue;
					}
					int num7 = 0;
					if (i <= 0 || f.At(i - 1, j, k) <= 0f)
					{
						num7++;
					}
					if (i >= w - 1 || f.At(i + 1, j, k) <= 0f)
					{
						num7++;
					}
					if (j <= 0 || f.At(i, j - 1, k) <= 0f)
					{
						num7++;
					}
					if (j >= h - 1 || f.At(i, j + 1, k) <= 0f)
					{
						num7++;
					}
					if (k <= 0 || f.At(i, j, k - 1) <= 0f)
					{
						num7++;
					}
					if (k >= d - 1 || f.At(i, j, k + 1) <= 0f)
					{
						num7++;
					}
					num6 += num7;
					if (array != null)
					{
						float x = (float)i - 0.5f;
						int num8 = SecTree.DeepestIndex(list2, array, x, (float)k - 0.5f);
						if (num8 >= 0 && SecTree.SeamBand(list2, num8, x))
						{
							num6 += num7;
						}
					}
				}
			}
		}
		if (num6 == 0)
		{
			return null;
		}
		MeshData val2 = new MeshData(4 * num6, 6 * num6, false, true, true, true);
		val2.XyzFaces = new byte[num6];
		val2.XyzFacesCount = num6;
		CustomMeshDataPartByte val3 = new CustomMeshDataPartByte();
		val3.Conversion = (DataConversion)1;
		((CustomMeshDataPart<byte>)(object)val3).Count = 4 * num6;
		((CustomMeshDataPart<byte>)(object)val3).InterleaveSizes = new int[1] { 1 };
		((CustomMeshDataPart<byte>)(object)val3).InterleaveOffsets = new int[1];
		((CustomMeshDataPart<byte>)(object)val3).InterleaveStride = 1;
		((CustomMeshDataPart<byte>)(object)val3).Values = new byte[4 * num6];
		val2.CustomBytes = val3;
		int num9 = 0;
		int indicesCount = 0;
		int num10 = 0;
		float[] array2 = new float[12];
		for (int l = 0; l < 2; l++)
		{
			for (int m = 0; m < w; m++)
			{
				for (int n = 0; n < h; n++)
				{
					for (int num11 = 0; num11 < d; num11++)
					{
						if (f.At(m, n, num11) <= 0f)
						{
							continue;
						}
						float num12 = 0.625f + ((float)(p.MinY * 4 + n) - 0.5f) * (1f / 64f);
						float x2 = (float)m - 0.5f;
						float z = (float)num11 - 0.5f;
						SecXform secXform = SecXform.Ident;
						if (array != null)
						{
							int num13 = SecTree.DeepestIndex(list2, array, x2, z);
							if (num13 >= 0)
							{
								if (l == 1)
								{
									if (!SecTree.SeamBand(list2, num13, x2))
									{
										continue;
									}
									secXform = array[list2[num13].Parent];
								}
								else
								{
									secXform = array[num13];
								}
							}
							else if (l == 1)
							{
								continue;
							}
						}
						else if (l == 1)
						{
							continue;
						}
						SecXform secXform2 = secXform.Scaled(1f / 64f);
						float num14 = ((float)m - 0.5f) * (1f / 64f);
						float num15 = ((float)num11 - 0.5f) * (1f / 64f);
						int num16 = Clamp((int)Math.Floor(num14 * 16f), 0, Math.Max(0, p.Len - 1));
						int num17 = Clamp((int)Math.Floor(num15 * 16f), 0, Math.Max(0, p.Wid - 1));
						int num18 = Clamp((int)Math.Floor((num12 - 0.625f) * 16f) - p.MinY, 0, Math.Max(0, p.Thk - 1));
						byte b = VoxelAt(p, num16, num18, num17);
						byte b2 = 0;
						if (b != 0 && b != 1)
						{
							b2 = (byte)GameMath.Clamp(10 * (Math.Abs(num16 - 8) + Math.Abs(num17 - 8) + Math.Abs(num18 - 2)), 100, 250);
						}
						for (int num19 = 0; num19 < 6; num19++)
						{
							int num20 = m + ((num19 == 0) ? (-1) : ((num19 == 1) ? 1 : 0));
							int num21 = n + ((num19 == 2) ? (-1) : ((num19 == 3) ? 1 : 0));
							int num22 = num11 + ((num19 == 4) ? (-1) : ((num19 == 5) ? 1 : 0));
							if (num20 >= 0 && num21 >= 0 && num22 >= 0 && num20 < w && num21 < h && num22 < d && !(f.At(num20, num21, num22) <= 0f))
							{
								continue;
							}
							int num23 = ((num19 >= 2) ? ((num19 < 4) ? 1 : 2) : 0);
							float num24 = (((num19 & 1) == 0) ? (-1f) : 1f);
							int num25 = ((num23 == 0) ? 2 : 0);
							int num26 = ((num23 != 1) ? 1 : 2);
							for (int num27 = 0; num27 < 4; num27++)
							{
								float num28 = ((num27 == 1 || num27 == 2) ? (1f / 128f) : (-1f / 128f));
								float num29 = ((num27 >= 2) ? (1f / 128f) : (-1f / 128f));
								float num30 = num14;
								float num31 = num12;
								float num32 = num15;
								switch (num23)
								{
								case 0:
									num30 += num24 * (1f / 128f);
									break;
								case 1:
									num31 += num24 * (1f / 128f);
									break;
								default:
									num32 += num24 * (1f / 128f);
									break;
								}
								switch (num25)
								{
								case 0:
									num30 += num28;
									break;
								case 1:
									num31 += num28;
									break;
								default:
									num32 += num28;
									break;
								}
								switch (num26)
								{
								case 0:
									num30 += num29;
									break;
								case 1:
									num31 += num29;
									break;
								default:
									num32 += num29;
									break;
								}
								if (list.Count > 0)
								{
									float wx = num30 / (1f / 64f) + 0.5f;
									float wz = num32 / (1f / 64f) + 0.5f;
									WeaponRefine.SnapToCut(list, ref wx, ref wz);
									num30 = (wx - 0.5f) * (1f / 64f);
									num32 = (wz - 0.5f) * (1f / 64f);
								}
								array2[num27 * 3] = num30;
								array2[num27 * 3 + 1] = num31;
								array2[num27 * 3 + 2] = num32;
							}
							if (!secXform2.IsIdent)
							{
								for (int num33 = 0; num33 < 4; num33++)
								{
									secXform2.Apply(array2[num33 * 3], array2[num33 * 3 + 2], out var ox, out var oz);
									array2[num33 * 3] = ox;
									array2[num33 * 3 + 2] = oz;
								}
							}
							float num34 = array2[3] - array2[0];
							float num35 = array2[4] - array2[1];
							float num36 = array2[5] - array2[2];
							float num37 = array2[6] - array2[0];
							float num38 = array2[7] - array2[1];
							float num39 = array2[8] - array2[2];
							float num40 = num35 * num39 - num36 * num38;
							float num41 = num36 * num37 - num34 * num39;
							float num42 = num34 * num38 - num35 * num37;
							float num43 = ((num23 == 0) ? num24 : 0f);
							float num44 = ((num23 == 1) ? num24 : 0f);
							float num45 = ((num23 == 2) ? num24 : 0f);
							if (num40 * num43 + num41 * num44 + num42 * num45 < 0f)
							{
								for (int num46 = 0; num46 < 3; num46++)
								{
									float num47 = array2[3 + num46];
									array2[3 + num46] = array2[9 + num46];
									array2[9 + num46] = num47;
								}
							}
							int num48 = num9;
							float num49 = 0f;
							float num50 = 0f;
							for (int num51 = 0; num51 < 4; num51++)
							{
								num49 += num25 switch
								{
									1 => array2[num51 * 3 + 1], 
									0 => array2[num51 * 3], 
									_ => array2[num51 * 3 + 2], 
								};
								num50 += num26 switch
								{
									1 => array2[num51 * 3 + 1], 
									0 => array2[num51 * 3], 
									_ => array2[num51 * 3 + 2], 
								};
							}
							num49 *= 0.25f;
							num50 *= 0.25f;
							float num52 = Frac(num49 / 1f);
							float num53 = Frac(num50 / 1f);
							float num54 = val.x1 + 0.5f * num3 + num52 * (num - num3);
							float num55 = val.y1 + 0.5f * num4 + num53 * (num2 - num4);
							for (int num56 = 0; num56 < 4; num56++)
							{
								int num57 = num9 + num56;
								float num58 = array2[num56 * 3];
								float num59 = array2[num56 * 3 + 1];
								float num60 = array2[num56 * 3 + 2];
								if (thin < 0.999f)
								{
									num59 = num5 + (num59 - num5) * thin;
								}
								val2.xyz[num57 * 3] = num58;
								val2.xyz[num57 * 3 + 1] = num59;
								val2.xyz[num57 * 3 + 2] = num60;
								val2.Flags[num57] = VertexFlags.PackNormal((double)num43, (double)num44, (double)num45);
								val2.Uv[num57 * 2] = num54;
								val2.Uv[num57 * 2 + 1] = num55;
								((CustomMeshDataPart<byte>)(object)val2.CustomBytes).Values[num57] = b2;
								val2.Rgba[num57 * 4] = byte.MaxValue;
								val2.Rgba[num57 * 4 + 1] = byte.MaxValue;
								val2.Rgba[num57 * 4 + 2] = byte.MaxValue;
								val2.Rgba[num57 * 4 + 3] = byte.MaxValue;
							}
							val2.AddTextureId(val.atlasTextureId);
							val2.XyzFaces[num10++] = num23 switch
							{
								1 => ((num24 > 0f) ? BlockFacing.UP : BlockFacing.DOWN).MeshDataIndex, 
								0 => ((num24 > 0f) ? BlockFacing.EAST : BlockFacing.WEST).MeshDataIndex, 
								_ => ((num24 > 0f) ? BlockFacing.SOUTH : BlockFacing.NORTH).MeshDataIndex, 
							};
							val2.Indices[indicesCount++] = num48;
							val2.Indices[indicesCount++] = num48 + 1;
							val2.Indices[indicesCount++] = num48 + 2;
							val2.Indices[indicesCount++] = num48;
							val2.Indices[indicesCount++] = num48 + 2;
							val2.Indices[indicesCount++] = num48 + 3;
							num9 += 4;
						}
					}
				}
			}
		}
		val2.VerticesCount = num9;
		val2.IndicesCount = indicesCount;
		return val2;
	}

	private static float Frac(float v)
	{
		return v - (float)Math.Floor(v);
	}

	private static int CellIndex(int i, int j, int k, int CX, int CY)
	{
		return i + j * CX + k * CX * CY;
	}

	private static bool SignChange(Field3D f, int i, int j, int k, int dx, int dy, int dz)
	{
		return f.At(i, j, k) < 0f != f.At(i + dx, j + dy, k + dz) < 0f;
	}

	private static void GetCorners(Field3D f, int i, int j, int k, float[] outp)
	{
		outp[0] = f.At(i, j, k);
		outp[1] = f.At(i + 1, j, k);
		outp[2] = f.At(i, j + 1, k);
		outp[3] = f.At(i + 1, j + 1, k);
		outp[4] = f.At(i, j, k + 1);
		outp[5] = f.At(i + 1, j, k + 1);
		outp[6] = f.At(i, j + 1, k + 1);
		outp[7] = f.At(i + 1, j + 1, k + 1);
	}

	private static void NormalAt(Field3D f, int i, int j, int k, int ci, float[] outp)
	{
		float num = f.At(i + 1, j, k) - f.At(i, j, k);
		float num2 = f.At(i, j + 1, k) - f.At(i, j, k);
		float num3 = f.At(i, j, k + 1) - f.At(i, j, k);
		float num4 = (float)Math.Sqrt(num * num + num2 * num2 + num3 * num3);
		if (num4 < 1E-06f)
		{
			num = 0f;
			num2 = 1f;
			num3 = 0f;
			num4 = 1f;
		}
		outp[ci * 3] = num / num4;
		outp[ci * 3 + 1] = num2 / num4;
		outp[ci * 3 + 2] = num3 / num4;
	}

	private static float QuadWeight(QuadCtx q, int c0, int c1, int c2, int c3)
	{
		if (q.SmoothW == null || q.SW <= 0)
		{
			return 0f;
		}
		int[] array = new int[4] { c0, c1, c2, c3 };
		float num = 0f;
		int num2 = q.CX * q.CY;
		for (int i = 0; i < 4; i++)
		{
			int num3 = array[i] % q.CX;
			int num4 = array[i] / num2;
			if (num3 < 0)
			{
				num3 = 0;
			}
			if (num3 >= q.SW)
			{
				num3 = q.SW - 1;
			}
			if (num4 < 0)
			{
				num4 = 0;
			}
			if (num4 >= q.SH)
			{
				num4 = q.SH - 1;
			}
			float num5 = q.SmoothW[num4 * q.SW + num3];
			if (num5 > num)
			{
				num = num5;
			}
		}
		return num;
	}

	private static bool OnEdgeBand(QuadCtx q, int c0, int c1, int c2, int c3)
	{
		if (q.EdgeBand == null || q.EdgeLS <= 0 || q.EdgeWS <= 0)
		{
			return false;
		}
		if (!BandAt(q, c0) && !BandAt(q, c1) && !BandAt(q, c2))
		{
			return BandAt(q, c3);
		}
		return true;
	}

	private static bool BandAt(QuadCtx q, int cell)
	{
		int num = cell % q.CX;
		int num2 = cell / q.CX / q.CY;
		int num3 = num - 1;
		int num4 = num2 - 1;
		if (num3 < 0 || num4 < 0 || num3 >= q.EdgeLS || num4 >= q.EdgeWS)
		{
			return false;
		}
		return q.EdgeBand[num3 + num4 * q.EdgeLS] != 0;
	}

	private static void EmitQuad(ref QuadCtx q, ref int vOut, ref int iOut, int c0, int c1, int c2, int c3, int axis, float fa, float fb)
	{
		if (!q.Has[c0] || !q.Has[c1] || !q.Has[c2] || !q.Has[c3])
		{
			return;
		}
		float num = ((axis == 0) ? ((float)Math.Sign(fb - fa)) : 0f);
		float num2 = ((axis == 1) ? ((float)Math.Sign(fb - fa)) : 0f);
		float num3 = ((axis == 2) ? ((float)Math.Sign(fb - fa)) : 0f);
		float num4 = q.Vert[c1 * 3] - q.Vert[c0 * 3];
		float num5 = q.Vert[c1 * 3 + 1] - q.Vert[c0 * 3 + 1];
		float num6 = q.Vert[c1 * 3 + 2] - q.Vert[c0 * 3 + 2];
		float num7 = q.Vert[c2 * 3] - q.Vert[c0 * 3];
		float num8 = q.Vert[c2 * 3 + 1] - q.Vert[c0 * 3 + 1];
		float num9 = q.Vert[c2 * 3 + 2] - q.Vert[c0 * 3 + 2];
		float num10 = num5 * num9 - num6 * num8;
		float num11 = num6 * num7 - num4 * num9;
		float num12 = num4 * num8 - num5 * num7;
		if (num10 * num + num11 * num2 + num12 * num3 < 0f)
		{
			int num13 = c1;
			c1 = c3;
			c3 = num13;
			num10 = 0f - num10;
			num11 = 0f - num11;
			num12 = 0f - num12;
		}
		q.NormalAcc[c0 * 3] += num10;
		q.NormalAcc[c0 * 3 + 1] += num11;
		q.NormalAcc[c0 * 3 + 2] += num12;
		q.NormalAcc[c1 * 3] += num10;
		q.NormalAcc[c1 * 3 + 1] += num11;
		q.NormalAcc[c1 * 3 + 2] += num12;
		q.NormalAcc[c2 * 3] += num10;
		q.NormalAcc[c2 * 3 + 1] += num11;
		q.NormalAcc[c2 * 3 + 2] += num12;
		q.NormalAcc[c3 * 3] += num10;
		q.NormalAcc[c3 * 3 + 1] += num11;
		q.NormalAcc[c3 * 3 + 2] += num12;
		int num14 = vOut;
		int[] array = new int[4] { c0, c1, c2, c3 };
		float num15 = Math.Abs(num10);
		float num16 = Math.Abs(num11);
		float num17 = Math.Abs(num12);
		int num18 = ((!(num15 >= num16) || !(num15 >= num17)) ? ((num16 >= num17) ? 1 : 2) : 0);
		float num19 = QuadWeight(q, c0, c1, c2, c3);
		float num20 = ((q.EdgeUOff > 0f && OnEdgeBand(q, c0, c1, c2, c3)) ? q.EdgeUOff : 0f);
		for (int i = 0; i < 4; i++)
		{
			int num21 = array[i];
			int num22 = vOut + i;
			MeshData mesh = q.Mesh;
			float num23 = q.Vert[num21 * 3];
			float num24 = q.Vert[num21 * 3 + 1];
			float num25 = q.Vert[num21 * 3 + 2];
			mesh.xyz[num22 * 3] = num23;
			mesh.xyz[num22 * 3 + 1] = num24;
			mesh.xyz[num22 * 3 + 2] = num25;
			if (num19 < 0.15f)
			{
				mesh.Flags[num22] = VertexFlags.PackNormal((double)num10, (double)num11, (double)num12);
			}
			else
			{
				mesh.Flags[num22] = VertexFlags.PackNormal((double)q.Normals[num21 * 3], (double)q.Normals[num21 * 3 + 1], (double)q.Normals[num21 * 3 + 2]);
			}
			if (q.ViCell != null)
			{
				q.ViCell[num22] = num21;
			}
			float num26 = ((num18 == 0) ? num25 : num23);
			float num27 = ((num18 == 1) ? num25 : num24);
			float num28 = Frac(num26 / 0.25f);
			float num29 = Frac(num27 / 0.25f);
			mesh.Uv[num22 * 2] = q.Tex.x1 + num20 + 0.5f * q.FlipU + num28 * (q.TileU - q.FlipU);
			mesh.Uv[num22 * 2 + 1] = q.Tex.y1 + 0.5f * q.FlipV + num29 * (q.TileV - q.FlipV);
			int num30 = Clamp((int)Math.Floor(num23 * 16f), 0, q.Packed.Len - 1);
			int num31 = Clamp((int)Math.Floor(num25 * 16f), 0, q.Packed.Wid - 1);
			int num32 = Clamp((int)Math.Floor((num24 - 0.625f) * 16f) - q.Packed.MinY, 0, q.Packed.Thk - 1);
			byte b = VoxelAt(q.Packed, num30, num32, num31);
			byte b2 = 0;
			if (b != 0 && b != 1)
			{
				b2 = (byte)GameMath.Clamp(10 * (Math.Abs(num30 - 8) + Math.Abs(num31 - 8) + Math.Abs(num32 - 2)), 100, 250);
			}
			((CustomMeshDataPart<byte>)(object)mesh.CustomBytes).Values[num22] = b2;
			mesh.Rgba[num22 * 4] = byte.MaxValue;
			mesh.Rgba[num22 * 4 + 1] = byte.MaxValue;
			mesh.Rgba[num22 * 4 + 2] = byte.MaxValue;
			mesh.Rgba[num22 * 4 + 3] = byte.MaxValue;
		}
		q.Mesh.AddTextureId(q.Tex.atlasTextureId);
		byte b3 = axis switch
		{
			1 => ((num2 > 0f) ? BlockFacing.UP : BlockFacing.DOWN).MeshDataIndex, 
			0 => ((num > 0f) ? BlockFacing.EAST : BlockFacing.WEST).MeshDataIndex, 
			_ => ((num3 > 0f) ? BlockFacing.SOUTH : BlockFacing.NORTH).MeshDataIndex, 
		};
		q.Mesh.XyzFaces[q.QuadIndex++] = b3;
		q.Mesh.Indices[iOut++] = num14;
		q.Mesh.Indices[iOut++] = num14 + 1;
		q.Mesh.Indices[iOut++] = num14 + 2;
		q.Mesh.Indices[iOut++] = num14;
		q.Mesh.Indices[iOut++] = num14 + 2;
		q.Mesh.Indices[iOut++] = num14 + 3;
		vOut += 4;
	}

	private static byte VoxelAt(Packed p, int vx, int vy, int vz)
	{
		int num = p.MinY + vy;
		if (vx < 0 || vz < 0 || num < 0 || vx >= p.DimX || num >= p.DimY || vz >= p.DimZ)
		{
			return 0;
		}
		return p.Voxels[vx, num, vz];
	}

	private static int Clamp(int v, int lo, int hi)
	{
		if (v >= lo)
		{
			if (v <= hi)
			{
				return v;
			}
			return hi;
		}
		return lo;
	}

	private static string MetalOf(ItemStack stack)
	{
		string text = null;
		((stack == null) ? null : ((RegistryObject)(stack.Collectible?)).Variant)?.TryGetValue("metal", ref text);
		if (string.IsNullOrEmpty(text))
		{
			text = "iron";
		}
		return text;
	}

	private static TextureAtlasPosition AtlasPosition(ICoreClientAPI capi, ItemStack stack)
	{
		//IL_0012: Unknown result type (might be due to invalid IL or missing references)
		//IL_001c: Expected Obj, but got Unknown
		string text = MetalOf(stack);
		try
		{
			Block block = ((IWorldAccessor)capi.World).GetBlock(new AssetLocation("ingotpile"));
			if (block == null)
			{
				return null;
			}
			return capi.BlockTextureAtlas.GetPosition(block, text, false);
		}
		catch
		{
			return null;
		}
	}

	private static void Link(int from, int to, float[] sum, int[] deg, float[] vert, bool[] has)
	{
		if (to >= 0 && to < has.Length && has[to])
		{
			sum[from * 3] += vert[to * 3];
			sum[from * 3 + 1] += vert[to * 3 + 1];
			sum[from * 3 + 2] += vert[to * 3 + 2];
			deg[from]++;
		}
	}

	public static string Hash(Packed p, string mode)
	{
		uint num = 2166136261u;
		byte[,,] voxels = p.Voxels;
		int length = voxels.GetLength(0);
		int length2 = voxels.GetLength(1);
		int length3 = voxels.GetLength(2);
		for (int i = 0; i < length; i++)
		{
			for (int j = 0; j < length2; j++)
			{
				for (int k = 0; k < length3; k++)
				{
					num = (num ^ voxels[i, j, k]) * 16777619;
				}
			}
		}
		num = (num ^ (uint)p.Len) * 16777619;
		num = (num ^ (uint)p.Wid) * 16777619;
		num = (num ^ (uint)p.Thk) * 16777619;
		num = (num ^ (uint)Math.Round(p.Size * 1000f)) * 16777619;
		return ((num ^ (uint)((!(mode == "smooth")) ? 1 : 7)) * 16777619).ToString("x8");
	}

	static WeaponGeometry()
	{
		//IL_003b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0041: Expected Obj, but got Unknown
		//IL_0052: Unknown result type (might be due to invalid IL or missing references)
		//IL_0058: Expected Obj, but got Unknown
		//IL_0069: Unknown result type (might be due to invalid IL or missing references)
		//IL_006f: Expected Obj, but got Unknown
		//IL_0080: Unknown result type (might be due to invalid IL or missing references)
		//IL_0086: Expected Obj, but got Unknown
		//IL_0097: Unknown result type (might be due to invalid IL or missing references)
		//IL_009d: Expected Obj, but got Unknown
		//IL_00ae: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b4: Expected Obj, but got Unknown
		//IL_00c5: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cb: Expected Obj, but got Unknown
		//IL_00dc: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e2: Expected Obj, but got Unknown
	}
}
public static class WeaponMeshBuilder
{
	public const string RevAttr = "ffGeomRev";

	private const float TargetXMin = -0.5f;

	private const float TargetYMin = -3f / 64f;

	private const float TargetYMax = 0.115625f;

	private const float TargetZMin = -3f / 32f;

	private const float TargetZMax = 11f / 32f;

	private const float TargetYC = 0.034375f;

	private const float TargetZC = 0.125f;

	public const float BilletSize = 1f;

	private static bool tongWarned;

	public static byte[,,] VoxelsOf(ItemStack stack)
	{
		if (stack != null)
		{
			return ItemWorkItem.GetVoxels(stack);
		}
		return null;
	}

	public static string ModeOf(ItemStack stack)
	{
		object obj;
		if (stack == null)
		{
			obj = null;
		}
		else
		{
			ITreeAttribute attributes = stack.Attributes;
			obj = ((attributes != null) ? attributes.GetString("ffRenderMode", (string)null) : null);
		}
		if (obj == null)
		{
			obj = WeaponBalance.Cfg?.geometry?.renderMode ?? "voxel";
		}
		return (string)obj;
	}

	public static int RevOf(ItemStack stack)
	{
		int? num;
		if (stack == null)
		{
			num = null;
		}
		else
		{
			ITreeAttribute attributes = stack.Attributes;
			num = ((attributes != null) ? new int?(attributes.GetInt("ffGeomRev", 0)) : ((int?)null));
		}
		int? num2 = num;
		return num2.GetValueOrDefault();
	}

	public static int LengthOf(ItemStack stack, byte[,,] voxels)
	{
		if (stack == null || voxels == null)
		{
			return 0;
		}
		WeaponGeometry.Packed packed = WeaponGeometry.Pack(voxels, stack.Attributes.GetInt("forgeFlip", 0), SizeFor(stack));
		if (!packed.Valid)
		{
			return 0;
		}
		return packed.Len;
	}

	public static void BumpGeometryRevision(ItemStack stack, ItemSlot slot = null)
	{
		if (((stack != null) ? stack.Attributes : null) != null)
		{
			stack.Attributes.SetInt("ffGeomRev", RevOf(stack) + 1);
			if (slot != null)
			{
				slot.MarkDirty();
			}
		}
	}

	public static bool IsBillet(ItemStack stack)
	{
		if (((stack == null) ? null : ((RegistryObject)(stack.Collectible?)).Code) == (AssetLocation)null)
		{
			return false;
		}
		if (((RegistryObject)stack.Collectible).Code.Domain != "freeforge")
		{
			return false;
		}
		string path = ((RegistryObject)stack.Collectible).Code.Path;
		if (path != null)
		{
			if (!path.StartsWith("rawweapon"))
			{
				return path.StartsWith("workitem-billet");
			}
			return true;
		}
		return false;
	}

	public static bool IsForgeItem(ItemStack stack)
	{
		if (!(((stack != null) ? stack.Collectible : null) is ItemForgedWeapon))
		{
			return IsBillet(stack);
		}
		return true;
	}

	public static bool IsTonged(ICoreClientAPI capi, ItemStack stack)
	{
		try
		{
			if (capi == null || ((stack != null) ? stack.Collectible : null) == null)
			{
				return false;
			}
			IClientWorldAccessor world = capi.World;
			IPlayer val = (IPlayer)(object)((world != null) ? world.Player : null);
			if (val == null)
			{
				return false;
			}
			IPlayerInventoryManager inventoryManager = val.InventoryManager;
			object obj;
			if (inventoryManager == null)
			{
				obj = null;
			}
			else
			{
				ItemSlot offhandHotbarSlot = inventoryManager.OffhandHotbarSlot;
				obj = ((offhandHotbarSlot != null) ? offhandHotbarSlot.Itemstack : null);
			}
			ItemStack val2 = (ItemStack)obj;
			if (val2 == null)
			{
				return false;
			}
			JsonObject itemAttributes = val2.ItemAttributes;
			if (itemAttributes == null || !itemAttributes.IsTrue("heatResistant"))
			{
				return false;
			}
			return stack.Collectible.GetTemperature((IWorldAccessor)(object)capi.World, stack) > (float)GlobalConstants.TooHotToTouchTemperature;
		}
		catch (Exception ex)
		{
			if (!tongWarned)
			{
				tongWarned = true;
				if (capi != null)
				{
					ILogger logger = ((ICoreAPI)capi).Logger;
					if (logger != null)
					{
						logger.Warning("[freeforge] 钳子判定失败，按普通手持处理: " + ex.Message);
					}
				}
			}
			return false;
		}
	}

	public static float SizeFor(ItemStack stack)
	{
		if (!IsBillet(stack))
		{
			return WeaponGeometry.SizeOf(stack);
		}
		return 1f;
	}

	public static string Key(ItemStack stack, byte[,,] voxels)
	{
		return Key(stack, voxels, SizeFor(stack));
	}

	public static string Key(ItemStack stack, byte[,,] voxels, float size, bool anchorToHand = true)
	{
		if (stack == null || voxels == null)
		{
			return null;
		}
		CollectibleObject collectible = stack.Collectible;
		object obj;
		if (collectible == null)
		{
			obj = null;
		}
		else
		{
			AssetLocation code = ((RegistryObject)collectible).Code;
			obj = ((code != null) ? code.Path : null);
		}
		if (obj == null)
		{
			obj = "item";
		}
		string text = (string)obj;
		string text2 = ((RegistryObject)(stack.Collectible?)).Variant?["metal"] ?? "unknown";
		int num = stack.Attributes.GetInt("forgeFlip", 0);
		int num2 = stack.Attributes.GetInt("ffMirrorZ", -1);
		InlineArray13<object> buffer = default;
		buffer[0] = text;
		buffer[1] = text2;
		buffer[2] = Hash(voxels);
		buffer[3] = num;
		buffer[4] = size;
		buffer[5] = ModeOf(stack);
		buffer[6] = RevOf(stack);
		buffer[7] = StrokeSig(stack);
		buffer[8] = EdgeSig(stack);
		buffer[9] = num2;
		buffer[10] = (anchorToHand ? 1 : 0);
		buffer[11] = WeaponGeometry.ThinTargetOf(stack);
		ref object reference = ref buffer[12];
		WeaponBalanceConfig cfg = WeaponBalance.Cfg;
		reference = ((cfg == null || cfg.refine?.cubeRender != false) ? 1 : 0);
		return string.Format("ffmesh-{0}-{1}-{2}-f{3}-s{4:0.###}-{5}-r{6}-{7}-{8}-m{9}-t{11:0.###}-a{10}-c{12}", (ReadOnlySpan<object?>)buffer);
	}

	private static string EdgeSig(ItemStack stack)
	{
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
		if (array == null || array.Length == 0)
		{
			return "ed0";
		}
		long num = 1469598103934665603L;
		for (int i = 0; i < array.Length; i++)
		{
			num ^= (long)Math.Round((double)array[i] * 1000.0);
			num *= 1099511628211L;
		}
		return "ed" + array.Length / 2 + "-" + num;
	}

	private static string StrokeSig(ItemStack stack)
	{
		object obj;
		if (stack == null)
		{
			obj = null;
		}
		else
		{
			ITreeAttribute attributes = stack.Attributes;
			obj = ((attributes != null) ? attributes.GetTreeAttribute("ffStrokes") : null);
		}
		ITreeAttribute val = (ITreeAttribute)obj;
		if (val == null)
		{
			return "st0";
		}
		int num = val.GetInt("n", 0);
		if (num <= 0)
		{
			return "st0";
		}
		long num2 = 1469598103934665603L;
		for (int i = 0; i < num; i++)
		{
			int num3 = val.GetInt("k" + i, -1);
			if (num3 < 0)
			{
				return "st0";
			}
			num2 ^= num3;
			num2 *= 1099511628211L;
			IAttribute val2 = val["s" + i];
			float[] array = ((ArrayAttribute<float>)(object)((val2 is FloatArrayAttribute) ? val2 : null))?.value;
			if (array == null || array.Length == 0)
			{
				return "st0";
			}
			for (int j = 0; j < array.Length; j++)
			{
				num2 ^= (long)Math.Round((double)array[j] * 1000.0);
				num2 *= 1099511628211L;
			}
		}
		return "st" + num + "-" + num2;
	}

	public static string ContainedKey(ItemStack stack, byte[,,] voxels)
	{
		string text = Key(stack, voxels);
		if (text == null)
		{
			return null;
		}
		return text + "-" + PoseKey(stack);
	}

	public static long Hash(byte[,,] voxels)
	{
		long num = 1469598103934665603L;
		for (int i = 0; i < voxels.GetLength(0); i++)
		{
			for (int j = 0; j < voxels.GetLength(1); j++)
			{
				for (int k = 0; k < voxels.GetLength(2); k++)
				{
					num ^= voxels[i, j, k];
					num *= 1099511628211L;
				}
			}
		}
		return num;
	}

	public static string PoseKey(ItemStack stack)
	{
		if (stack == null)
		{
			return "nopose";
		}
		InlineArray14<object> buffer = default;
		buffer[0] = stack.Attributes.GetFloat("rackX", WeaponPose.Cfg.RackX);
		buffer[1] = stack.Attributes.GetFloat("rackY", WeaponPose.Cfg.RackY);
		buffer[2] = stack.Attributes.GetFloat("rackZ", WeaponPose.Cfg.RackZ);
		buffer[3] = stack.Attributes.GetFloat("rackScale", WeaponPose.Cfg.RackScale);
		buffer[4] = stack.Attributes.GetFloat("shelfX", WeaponPose.Cfg.ShelfX);
		buffer[5] = stack.Attributes.GetFloat("shelfY", WeaponPose.Cfg.ShelfY);
		buffer[6] = stack.Attributes.GetFloat("shelfZ", WeaponPose.Cfg.ShelfZ);
		buffer[7] = stack.Attributes.GetFloat("groundX", WeaponPose.Cfg.GroundX);
		buffer[8] = stack.Attributes.GetFloat("groundY", WeaponPose.Cfg.GroundY);
		buffer[9] = stack.Attributes.GetFloat("groundZ", WeaponPose.Cfg.GroundZ);
		buffer[10] = stack.Attributes.GetFloat("groundOx", WeaponPose.Cfg.GroundOriginX);
		buffer[11] = stack.Attributes.GetFloat("groundRotX", WeaponPose.Cfg.GroundRotX);
		buffer[12] = stack.Attributes.GetFloat("groundRotY", WeaponPose.Cfg.GroundRotY);
		buffer[13] = stack.Attributes.GetFloat("groundRotZ", WeaponPose.Cfg.GroundRotZ);
		return string.Format("r{0:0.###},{1:0.###},{2:0.###},{3:0.###}-s{4:0.###},{5:0.###},{6:0.###}-g{7:0.###},{8:0.###},{9:0.###},{10:0.###}-gr{11:0.###},{12:0.###},{13:0.###}", (ReadOnlySpan<object?>)buffer);
	}

	public static MeshData BuildRaw(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels)
	{
		return BuildRaw(capi, stack, voxels, SizeFor(stack), anchorToHand: true);
	}

	public static MeshData BuildRaw(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels, float size, bool anchorToHand)
	{
		//IL_006b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0078: Expected Obj, but got Unknown
		if (capi == null || stack == null || voxels == null)
		{
			return null;
		}
		WeaponGeometry.Packed packed = WeaponGeometry.Pack(voxels, stack.Attributes.GetInt("forgeFlip", 0), size);
		if (!packed.Valid)
		{
			return null;
		}
		MeshData val = WeaponGeometry.Build(capi, stack, voxels, ModeOf(stack), size);
		if (val == null)
		{
			return null;
		}
		if ((float)packed.Len / 16f <= 0.0001f)
		{
			return null;
		}
		val.Scale(new Vec3f(0f, 0f, 0f), size, size, size);
		if (!anchorToHand)
		{
			int[] array = WeaponGeometry.Bounds(voxels);
			bool flag = array[5] - array[4] >= array[1] - array[0];
			float num = (float)(flag ? array[4] : array[0]) / 16f;
			float num2 = (float)(flag ? array[0] : array[4]) / 16f;
			val.Translate(num * size, 0f, num2 * size);
			return val;
		}
		float num3 = 0.625f + (float)packed.MinY / 16f;
		float num4 = 0.625f + (float)(packed.MaxY + 1) / 16f;
		float num5 = 0f;
		float num6 = (float)packed.Wid / 16f;
		val.Translate(-0.5f, 0.034375f - (num3 + num4) * 0.5f * size, 0.125f - (num5 + num6) * 0.5f * size);
		return val;
	}

	public static MeshData GetRaw(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels)
	{
		return GetRaw(capi, stack, voxels, SizeFor(stack), anchorToHand: true);
	}

	public static MeshData GetRaw(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels, float size, bool anchorToHand)
	{
		string text = Key(stack, voxels, size, anchorToHand);
		if (text == null)
		{
			return null;
		}
		return ObjectCacheUtil.GetOrCreate<MeshData>((ICoreAPI)(object)capi, text + "-data", (CreateCachableObjectDelegate<MeshData>)(() => BuildRaw(capi, stack, voxels, size, anchorToHand)));
	}

	public static MultiTextureMeshRef GetRenderRef(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels)
	{
		return GetRenderRef(capi, stack, voxels, SizeFor(stack), anchorToHand: true);
	}

	public static MultiTextureMeshRef GetRenderRef(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels, float size, bool anchorToHand)
	{
		string key = Key(stack, voxels, size, anchorToHand);
		if (key == null)
		{
			ICoreClientAPI capi2 = capi;
			ItemStack val = stack;
			object obj;
			if (val == null)
			{
				obj = null;
			}
			else
			{
				CollectibleObject collectible = val.Collectible;
				if (collectible == null)
				{
					obj = null;
				}
				else
				{
					AssetLocation code = ((RegistryObject)collectible).Code;
					obj = ((code != null) ? code.Path : null);
				}
			}
			if (obj == null)
			{
				obj = "?";
			}
			Diag.Log(capi2, "mesh-nokey-" + (string?)obj, "算不出网格键（体素无效），退回原版");
			return null;
		}
		return ObjectCacheUtil.GetOrCreate<MultiTextureMeshRef>((ICoreAPI)(object)capi, key + "-ref", (CreateCachableObjectDelegate<MultiTextureMeshRef>)(() =>
		{
			MeshData val2 = BuildRaw(capi, stack, voxels, size, anchorToHand);
			ICoreClientAPI capi3 = capi;
			string text = ((val2 == null) ? "fail" : "ok");
			ItemStack val3 = stack;
			object obj2;
			if (val3 == null)
			{
				obj2 = null;
			}
			else
			{
				CollectibleObject collectible2 = val3.Collectible;
				if (collectible2 == null)
				{
					obj2 = null;
				}
				else
				{
					AssetLocation code2 = ((RegistryObject)collectible2).Code;
					obj2 = ((code2 != null) ? code2.Path : null);
				}
			}
			if (obj2 == null)
			{
				obj2 = "?";
			}
			Diag.Log(capi3, "mesh-" + text + "-" + (string?)obj2, key + " verts=" + (val2?.VerticesCount ?? 0));
			return (val2 != null) ? capi.Render.UploadMultiTextureMesh(val2) : null;
		}));
	}

	public static MeshData BuildContained(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels, ITextureAtlasAPI targetAtlas, BlockPos atBlockPos)
	{
		//IL_0061: Unknown result type (might be due to invalid IL or missing references)
		//IL_006b: Expected Obj, but got Unknown
		if (capi == null || stack == null || voxels == null)
		{
			return null;
		}
		MeshData raw = GetRaw(capi, stack, voxels);
		if (raw == null)
		{
			return null;
		}
		MeshData val = raw.Clone();
		try
		{
			int num = -1;
			string text = ((RegistryObject)(stack.Collectible?)).Variant?["metal"] ?? "iron";
			TextureAtlasPosition val2 = ((targetAtlas != null) ? targetAtlas[new AssetLocation("game:block/metal/ingot/" + text)] : null);
			if (val2 != null)
			{
				num = val2.atlasTextureId;
			}
			else if (val.TextureIds != null && val.TextureIds.Length != 0)
			{
				num = val.TextureIds[0];
			}
			if (num >= 0)
			{
				if (val.TextureIds == null || val.TextureIds.Length == 0)
				{
					val.TextureIds = new int[1] { num };
					val.TextureIndices = new byte[val.VerticesCount];
					val.TextureIndicesCount = val.VerticesCount;
				}
				else if (val.TextureIndices == null || val.TextureIndices.Length < val.VerticesCount)
				{
					val.TextureIndices = new byte[val.VerticesCount];
					val.TextureIndicesCount = val.VerticesCount;
				}
			}
			int verticesCount = val.VerticesCount;
			if (val.ClimateColorMapIds == null || val.ClimateColorMapIds.Length < verticesCount)
			{
				val.ClimateColorMapIds = new byte[verticesCount];
			}
			if (val.SeasonColorMapIds == null || val.SeasonColorMapIds.Length < verticesCount)
			{
				val.SeasonColorMapIds = new byte[verticesCount];
			}
			if (val.FrostableBits == null || val.FrostableBits.Length < verticesCount)
			{
				val.FrostableBits = new bool[verticesCount];
			}
			if (val.RenderPassesAndExtraBits == null || val.RenderPassesAndExtraBits.Length < verticesCount)
			{
				val.RenderPassesAndExtraBits = new short[verticesCount];
			}
			if (val.Flags == null || val.Flags.Length < verticesCount)
			{
				val.Flags = new int[verticesCount];
			}
			if (val.Rgba == null || val.Rgba.Length < verticesCount * 4)
			{
				val.Rgba = new byte[verticesCount * 4];
				for (int i = 0; i < val.Rgba.Length; i++)
				{
					val.Rgba[i] = byte.MaxValue;
				}
			}
			WeaponPoseKind kind = ItemForgedWeapon.KindAt(capi.World, atBlockPos);
			int lenVoxels = LengthOf(stack, voxels);
			val.ModelTransform(ItemForgedWeapon.PoseTransform(stack, kind, lenVoxels));
		}
		catch (Exception ex)
		{
			((ICoreAPI)capi).Logger.Warning("[freeforge] 摆放网格补齐失败: " + ex);
		}
		return val;
	}
}
[ProtoContract]
public class WeaponPoseMessage : INetworkMessage
{
	[ProtoMember(1)]
	public int Target { get; set; }

	[ProtoMember(2)]
	public float X { get; set; }

	[ProtoMember(3)]
	public float Y { get; set; }

	[ProtoMember(4)]
	public float Z { get; set; }

	[ProtoMember(5)]
	public float A { get; set; }
}
[ProtoContract]
public class WeaponPoseAdjustMessage : INetworkMessage
{
	[ProtoMember(1)]
	public int Kind { get; set; }

	[ProtoMember(2)]
	public int Axis { get; set; }

	[ProtoMember(3)]
	public float Value { get; set; }

	[ProtoMember(4)]
	public int Bx { get; set; }

	[ProtoMember(5)]
	public int By { get; set; }

	[ProtoMember(6)]
	public int Bz { get; set; }

	[ProtoMember(7)]
	public int SelIndex { get; set; }
}
public enum WeaponPoseKind
{
	Rack = 0,
	Ground = 1,
	Shelf = 4,
	Hand = 2,
	Tong = 3
}
public class WeaponPoseConfig
{
	public float HandX { get; set; } = -0.5f;

	public float HandY { get; set; } = 0.3f;

	public float HandZ { get; set; } = -0.04f;

	public float HandRotX { get; set; }

	public float HandRotY { get; set; }

	public float HandRotZ { get; set; }

	public float TongX { get; set; } = -0.9f;

	public float TongY { get; set; } = -0.74f;

	public float TongZ { get; set; } = -0.39f;

	public float TongRotX { get; set; } = -102f;

	public float TongRotY { get; set; } = -109f;

	public float TongRotZ { get; set; } = 16f;

	public bool TongCustom { get; set; }

	public bool TongPose { get; set; } = true;

	public float RackX { get; set; } = -1.5f;

	public float RackY { get; set; } = 0.8f;

	public float RackZ { get; set; } = -0.65f;

	public float RackScale { get; set; } = 1.66f;

	public float GroundX { get; set; } = -0.8f;

	public float GroundY { get; set; } = 0.2f;

	public float GroundZ { get; set; } = -0.6f;

	public float GroundOriginX { get; set; } = 1.25f;

	public float GroundRotX { get; set; } = 41f;

	public float GroundRotY { get; set; } = 90f;

	public float GroundRotZ { get; set; } = -87f;

	public float ShelfX { get; set; } = -1.5f;

	public float ShelfY { get; set; } = 0.8f;

	public float ShelfZ { get; set; } = -0.65f;

	public int LongLengthThreshold { get; set; } = 16;

	public float RackLongX { get; set; } = -1.5f;

	public float RackLongY { get; set; } = 0.8f;

	public float RackLongZ { get; set; } = -0.65f;

	public float RackLongScale { get; set; } = 1.66f;

	public float GroundLongX { get; set; } = -0.5f;

	public float GroundLongY { get; set; } = 0.65f;

	public float GroundLongZ { get; set; } = -0.5f;

	public float GroundLongOriginX { get; set; } = 1.25f;

	public float GroundLongRotX { get; set; } = 16f;

	public float GroundLongRotY { get; set; } = 150f;

	public float GroundLongRotZ { get; set; } = -77f;

	public float GuiX { get; set; } = -5f;

	public float GuiY { get; set; } = -33f;

	public float GuiZ { get; set; }

	public float GuiScale { get; set; } = 1.5f;

	public bool Debug { get; set; }
}
public static class WeaponPose
{
	public const float HandXDefault = -0.5f;

	public const float HandYDefault = 0.3f;

	public const float HandZDefault = -0.04f;

	public const float HandRotXDefault = 0f;

	public const float HandRotYDefault = 0f;

	public const float HandRotZDefault = 0f;

	public const float TongXDefault = -0.9f;

	public const float TongYDefault = -0.74f;

	public const float TongZDefault = -0.39f;

	public const float TongRotXDefault = -102f;

	public const float TongRotYDefault = -109f;

	public const float TongRotZDefault = 16f;

	public const float RackXDefault = -1.5f;

	public const float RackYDefault = 0.8f;

	public const float RackZDefault = -0.65f;

	public const float RackScaleDefault = 1.66f;

	public const float GroundXDefault = -0.8f;

	public const float GroundYDefault = 0.2f;

	public const float GroundZDefault = -0.6f;

	public const float GroundOriginXDefault = 1.25f;

	public const float GroundRotXDefault = 41f;

	public const float GroundRotYDefault = 90f;

	public const float GroundRotZDefault = -87f;

	public const float GuiXDefault = -5f;

	public const float GuiYDefault = -33f;

	public const float GuiZDefault = 0f;

	public const float GuiScaleDefault = 1.5f;

	public const float ShelfXDefault = -1.5f;

	public const float ShelfYDefault = 0.8f;

	public const float ShelfZDefault = -0.65f;

	public const int LongLengthThresholdDefault = 16;

	public const float RackLongXDefault = -1.5f;

	public const float RackLongYDefault = 0.8f;

	public const float RackLongZDefault = -0.65f;

	public const float RackLongScaleDefault = 1.66f;

	public const float GroundLongXDefault = -0.5f;

	public const float GroundLongYDefault = 0.65f;

	public const float GroundLongZDefault = -0.5f;

	public const float GroundLongOriginXDefault = 1.25f;

	public const float GroundLongRotXDefault = 16f;

	public const float GroundLongRotYDefault = 150f;

	public const float GroundLongRotZDefault = -77f;

	public const float Step = 0.05f;

	public const float RotStep = 5f;

	private const string ConfigFile = "freeforge-weaponpose.json";

	public static WeaponPoseConfig Cfg = new WeaponPoseConfig();

	private static bool defaultsWritten = false;

	private static readonly HashSet<string> tongApplied = new HashSet<string>();

	public static void Load(ICoreClientAPI capi)
	{
		WeaponPoseConfig weaponPoseConfig = ((ICoreAPICommon)capi).LoadModConfig<WeaponPoseConfig>("freeforge-weaponpose.json");
		if (weaponPoseConfig != null)
		{
			Cfg = weaponPoseConfig;
		}
		defaultsWritten = false;
	}

	public static void Save(ICoreClientAPI capi)
	{
		((ICoreAPICommon)capi).StoreModConfig<WeaponPoseConfig>(Cfg, "freeforge-weaponpose.json");
	}

	public static float CurrentValue(ItemStack stack, WeaponPoseKind kind, int axis)
	{
		if (kind == WeaponPoseKind.Tong)
		{
			return axis switch
			{
				0 => Cfg.TongX, 
				1 => Cfg.TongY, 
				2 => Cfg.TongZ, 
				3 => Cfg.TongRotX, 
				4 => Cfg.TongRotY, 
				_ => Cfg.TongRotZ, 
			};
		}
		if (axis >= 3)
		{
			if (kind == WeaponPoseKind.Hand)
			{
				return axis switch
				{
					4 => A(stack, "handRotY", Cfg.HandRotY), 
					3 => A(stack, "handRotX", Cfg.HandRotX), 
					_ => A(stack, "handRotZ", Cfg.HandRotZ), 
				};
			}
			return axis switch
			{
				4 => A(stack, "groundRotY", Cfg.GroundRotY), 
				3 => A(stack, "groundRotX", Cfg.GroundRotX), 
				_ => A(stack, "groundRotZ", Cfg.GroundRotZ), 
			};
		}
		return kind switch
		{
			WeaponPoseKind.Hand => axis switch
			{
				1 => A(stack, "handY", Cfg.HandY), 
				0 => A(stack, "handX", Cfg.HandX), 
				_ => A(stack, "handZ", Cfg.HandZ), 
			}, 
			WeaponPoseKind.Rack => axis switch
			{
				1 => A(stack, "rackY", Cfg.RackY), 
				0 => A(stack, "rackX", Cfg.RackX), 
				_ => A(stack, "rackZ", Cfg.RackZ), 
			}, 
			WeaponPoseKind.Shelf => axis switch
			{
				1 => A(stack, "shelfY", Cfg.ShelfY), 
				0 => A(stack, "shelfX", Cfg.ShelfX), 
				_ => A(stack, "shelfZ", Cfg.ShelfZ), 
			}, 
			_ => axis switch
			{
				1 => A(stack, "groundY", Cfg.GroundY), 
				0 => A(stack, "groundX", Cfg.GroundX), 
				_ => A(stack, "groundZ", Cfg.GroundZ), 
			}, 
		};
	}

	public static void SetValue(ItemStack stack, WeaponPoseKind kind, int axis, float value)
	{
		if (kind == WeaponPoseKind.Tong)
		{
			switch (axis)
			{
			case 0:
				Cfg.TongX = value;
				break;
			case 1:
				Cfg.TongY = value;
				break;
			case 2:
				Cfg.TongZ = value;
				break;
			case 3:
				Cfg.TongRotX = value;
				break;
			case 4:
				Cfg.TongRotY = value;
				break;
			default:
				Cfg.TongRotZ = value;
				break;
			}
			Cfg.TongCustom = true;
		}
		else
		{
			if (((stack != null) ? stack.Attributes : null) == null)
			{
				return;
			}
			if (axis >= 3)
			{
				if (kind == WeaponPoseKind.Hand)
				{
					stack.Attributes.SetFloat(axis switch
					{
						4 => "handRotY", 
						3 => "handRotX", 
						_ => "handRotZ", 
					}, value);
				}
				else
				{
					stack.Attributes.SetFloat(axis switch
					{
						4 => "groundRotY", 
						3 => "groundRotX", 
						_ => "groundRotZ", 
					}, value);
				}
				return;
			}
			switch (kind)
			{
			case WeaponPoseKind.Hand:
				stack.Attributes.SetFloat(axis switch
				{
					1 => "handY", 
					0 => "handX", 
					_ => "handZ", 
				}, value);
				break;
			case WeaponPoseKind.Rack:
				stack.Attributes.SetFloat(axis switch
				{
					1 => "rackY", 
					0 => "rackX", 
					_ => "rackZ", 
				}, value);
				break;
			case WeaponPoseKind.Shelf:
				stack.Attributes.SetFloat(axis switch
				{
					1 => "shelfY", 
					0 => "shelfX", 
					_ => "shelfZ", 
				}, value);
				break;
			default:
				stack.Attributes.SetFloat(axis switch
				{
					1 => "groundY", 
					0 => "groundX", 
					_ => "groundZ", 
				}, value);
				break;
			}
		}
	}

	public static void EnsureTongTransform(ItemStack stack)
	{
		if (Cfg.TongCustom)
		{
			CollectibleObject val = ((stack != null) ? stack.Collectible : null);
			string text = ((object)((RegistryObject)(val?)).Code)?.ToString();
			if (text != null && tongApplied.Add(text))
			{
				ApplyTongTo(val);
			}
		}
	}

	public static void ApplyTongToAll(ICoreClientAPI capi)
	{
		tongApplied.Clear();
		object obj;
		if (capi == null)
		{
			obj = null;
		}
		else
		{
			IClientWorldAccessor world = capi.World;
			obj = ((world != null) ? ((IWorldAccessor)world).Items : null);
		}
		if (obj == null)
		{
			return;
		}
		foreach (Item item in ((IWorldAccessor)capi.World).Items)
		{
			object obj2;
			if (item == null)
			{
				obj2 = null;
			}
			else
			{
				AssetLocation code = ((RegistryObject)item).Code;
				obj2 = ((code != null) ? code.Path : null);
			}
			string text = (string)obj2;
			if (text != null && !(((RegistryObject)item).Code.Domain != "freeforge") && (item is ItemForgedWeapon || text.StartsWith("rawweapon") || text.StartsWith("workitem-billet")))
			{
				ApplyTongTo((CollectibleObject)(object)item);
				tongApplied.Add(((object)((RegistryObject)item).Code).ToString());
			}
		}
	}

	private static void ApplyTongTo(CollectibleObject obj)
	{
		object obj2;
		if (obj == null)
		{
			obj2 = null;
		}
		else
		{
			JsonObject attributes = obj.Attributes;
			obj2 = ((attributes != null) ? attributes.Token : null);
		}
		JObject val = (JObject)((obj2 is JObject) ? obj2 : null);
		if (val != null)
		{
			JToken val2 = (val["onTongTransform"] = JToken.Parse("{\"translation\":{\"x\":" + F(Cfg.TongX) + ",\"y\":" + F(Cfg.TongY) + ",\"z\":" + F(Cfg.TongZ) + "},\"rotation\":{\"x\":" + F(Cfg.TongRotX) + ",\"y\":" + F(Cfg.TongRotY) + ",\"z\":" + F(Cfg.TongRotZ) + "},\"origin\":{\"x\":0.5,\"y\":0.5,\"z\":0.5},\"scale\":1}"));
			val["onMetalTongTransform"] = val2.DeepClone();
		}
	}

	private static float A(ItemStack stack, string key, float fallback)
	{
		if (((stack != null) ? stack.Attributes : null) != null)
		{
			return stack.Attributes.GetFloat(key, fallback);
		}
		return fallback;
	}

	public static void Apply(ICoreClientAPI capi)
	{
		if (defaultsWritten)
		{
			return;
		}
		defaultsWritten = true;
		string text = "{\"translation\":{\"x\":0,\"y\":0,\"z\":0},\"rotation\":{\"x\":0,\"y\":0,\"z\":0},\"origin\":{\"x\":0.5,\"y\":0.5,\"z\":0.5},\"scaleXYZ\":{\"x\":1,\"y\":1,\"z\":1}}";
		int num = 0;
		foreach (Item item in ((IWorldAccessor)capi.World).Items)
		{
			if (!(((RegistryObject)(item?)).Code == (AssetLocation)null) && item is ItemForgedWeapon)
			{
				JsonObject attributes = ((CollectibleObject)item).Attributes;
				JToken obj = ((attributes != null) ? attributes.Token : null);
				JObject val = (JObject)(object)((obj is JObject) ? obj : null);
				if (val != null)
				{
					val["toolrackTransform"] = JToken.Parse(text);
					val["onshelfTransform"] = JToken.Parse(text);
					val["groundStorageTransform"] = JToken.Parse(text);
					val["onDisplayTransform"] = JToken.Parse(text);
					num++;
				}
			}
		}
		if (num > 0)
		{
			((ICoreAPI)capi).Logger.Notification("[freeforge] 摆放变换已改为单位变换，姿态由每把武器自身决定（{0} 个物品）", new object[1] { num });
		}
		else
		{
			((ICoreAPI)capi).Logger.Warning("[freeforge] 没找到成品武器物品");
		}
		((ICoreAPI)capi).Logger.Notification("[freeforge] 诊断·apply：姿态默认值已应用完毕");
	}

	public static void OnMessage(ICoreClientAPI capi, WeaponPoseMessage msg)
	{
		//IL_0055: Unknown result type (might be due to invalid IL or missing references)
		//IL_005f: Expected Obj, but got Unknown
		switch (msg.Target)
		{
		case 3:
			PrintValues(capi);
			break;
		case 5:
			WeaponPoseClient.OpenForLooking(capi);
			break;
		case 6:
			RefreshAt(capi, new BlockPos((int)msg.X, (int)msg.Y, (int)msg.Z));
			break;
		case 7:
			if (msg.X == 1f)
			{
				Cfg.Debug = true;
			}
			else if (msg.X == 2f)
			{
				Cfg.Debug = false;
			}
			else
			{
				Cfg.Debug = !Cfg.Debug;
			}
			Save(capi);
			capi.ShowChatMessage("[freeforge] " + Loc.L("dbg-debug", Loc.L(Cfg.Debug ? "state-on" : "state-off")));
			if (Cfg.Debug)
			{
				PrintValues(capi);
			}
			break;
		case 8:
			Cfg.GuiX = msg.X;
			Cfg.GuiY = msg.Y;
			Cfg.GuiZ = msg.Z;
			Cfg.GuiScale = msg.A;
			Save(capi);
			capi.ShowChatMessage("[freeforge] " + Loc.L("msg-icon-values", F(Cfg.GuiX), F(Cfg.GuiY), F(Cfg.GuiZ), F(Cfg.GuiScale)));
			break;
		case 9:
			capi.ShowChatMessage("[freeforge] " + Loc.L("msg-icon-values", F(Cfg.GuiX), F(Cfg.GuiY), F(Cfg.GuiZ), F(Cfg.GuiScale)));
			break;
		case 10:
		{
			IClientPlayer player = capi.World.Player;
			object obj;
			if (player == null)
			{
				obj = null;
			}
			else
			{
				IPlayerInventoryManager inventoryManager = ((IPlayer)player).InventoryManager;
				if (inventoryManager == null)
				{
					obj = null;
				}
				else
				{
					ItemSlot activeHotbarSlot = inventoryManager.ActiveHotbarSlot;
					obj = ((activeHotbarSlot != null) ? activeHotbarSlot.Itemstack : null);
				}
			}
			ItemStack val = (ItemStack)obj;
			if (val == null || !WeaponMeshBuilder.IsForgeItem(val))
			{
				capi.ShowChatMessage("[freeforge] " + Loc.L("err-hold-geom"));
				break;
			}
			Cfg.HandX = val.Attributes.GetFloat("handX", Cfg.HandX);
			Cfg.HandY = val.Attributes.GetFloat("handY", Cfg.HandY);
			Cfg.HandZ = val.Attributes.GetFloat("handZ", Cfg.HandZ);
			Cfg.HandRotX = val.Attributes.GetFloat("handRotX", Cfg.HandRotX);
			Cfg.HandRotY = val.Attributes.GetFloat("handRotY", Cfg.HandRotY);
			Cfg.HandRotZ = val.Attributes.GetFloat("handRotZ", Cfg.HandRotZ);
			Save(capi);
			capi.ShowChatMessage("[freeforge] " + Loc.L("msg-posedef", F(Cfg.HandX), F(Cfg.HandY), F(Cfg.HandZ), F(Cfg.HandRotX), F(Cfg.HandRotY), F(Cfg.HandRotZ)));
			break;
		}
		case 4:
			break;
		}
	}

	public static void PrintValues(ICoreClientAPI capi)
	{
		string text = Loc.L("dbg-default", F(Cfg.HandX), F(Cfg.HandY), F(Cfg.HandZ), F(Cfg.RackX), F(Cfg.RackY), F(Cfg.RackZ), F(Cfg.RackScale), F(Cfg.GroundX), F(Cfg.GroundY), F(Cfg.GroundZ), F(Cfg.GroundOriginX), F(Cfg.ShelfX), F(Cfg.ShelfY), F(Cfg.ShelfZ));
		capi.ShowChatMessage("[freeforge] " + text);
		((ICoreAPI)capi).Logger.Notification("[freeforge] 姿态默认 hand={0},{1},{2} rack={3},{4},{5},{6} ground={7},{8},{9},{10} shelf={11},{12},{13}", new object[14]
		{
			F(Cfg.HandX),
			F(Cfg.HandY),
			F(Cfg.HandZ),
			F(Cfg.RackX),
			F(Cfg.RackY),
			F(Cfg.RackZ),
			F(Cfg.RackScale),
			F(Cfg.GroundX),
			F(Cfg.GroundY),
			F(Cfg.GroundZ),
			F(Cfg.GroundOriginX),
			F(Cfg.ShelfX),
			F(Cfg.ShelfY),
			F(Cfg.ShelfZ)
		});
		((ICoreAPI)capi).Logger.Notification("[freeforge] 长武器默认(>{0}) rack={1},{2},{3},{4} ground={5},{6},{7},{8} rot={9},{10},{11}", new object[12]
		{
			Cfg.LongLengthThreshold,
			F(Cfg.RackLongX),
			F(Cfg.RackLongY),
			F(Cfg.RackLongZ),
			F(Cfg.RackLongScale),
			F(Cfg.GroundLongX),
			F(Cfg.GroundLongY),
			F(Cfg.GroundLongZ),
			F(Cfg.GroundLongOriginX),
			F(Cfg.GroundLongRotX),
			F(Cfg.GroundLongRotY),
			F(Cfg.GroundLongRotZ)
		});
		object obj = LookedAtWeapon(capi);
		if (obj == null)
		{
			IClientPlayer player = capi.World.Player;
			if (player == null)
			{
				obj = null;
			}
			else
			{
				IPlayerInventoryManager inventoryManager = ((IPlayer)player).InventoryManager;
				if (inventoryManager == null)
				{
					obj = null;
				}
				else
				{
					ItemSlot activeHotbarSlot = inventoryManager.ActiveHotbarSlot;
					obj = ((activeHotbarSlot != null) ? activeHotbarSlot.Itemstack : null);
				}
			}
		}
		ItemStack val = (ItemStack)obj;
		if (val != null && WeaponMeshBuilder.IsForgeItem(val))
		{
			string text2 = Loc.L("dbg-this", F(val.Attributes.GetFloat("handX", Cfg.HandX)), F(val.Attributes.GetFloat("handY", Cfg.HandY)), F(val.Attributes.GetFloat("handZ", Cfg.HandZ)), F(val.Attributes.GetFloat("rackX", Cfg.RackX)), F(val.Attributes.GetFloat("rackY", Cfg.RackY)), F(val.Attributes.GetFloat("rackZ", Cfg.RackZ)), F(val.Attributes.GetFloat("rackScale", Cfg.RackScale)), F(val.Attributes.GetFloat("groundX", Cfg.GroundX)), F(val.Attributes.GetFloat("groundY", Cfg.GroundY)), F(val.Attributes.GetFloat("groundZ", Cfg.GroundZ)), F(val.Attributes.GetFloat("groundOx", Cfg.GroundOriginX)), F(val.Attributes.GetFloat("shelfX", Cfg.ShelfX)), F(val.Attributes.GetFloat("shelfY", Cfg.ShelfY)), F(val.Attributes.GetFloat("shelfZ", Cfg.ShelfZ)));
			capi.ShowChatMessage("[freeforge] " + text2);
			((ICoreAPI)capi).Logger.Notification("[freeforge] 姿态这把 hand={0},{1},{2} rack={3},{4},{5},{6} ground={7},{8},{9},{10} rot={11},{12},{13} shelf={14},{15},{16} pivot={17},{18},{19}", new object[20]
			{
				F(val.Attributes.GetFloat("handX", Cfg.HandX)),
				F(val.Attributes.GetFloat("handY", Cfg.HandY)),
				F(val.Attributes.GetFloat("handZ", Cfg.HandZ)),
				F(val.Attributes.GetFloat("rackX", Cfg.RackX)),
				F(val.Attributes.GetFloat("rackY", Cfg.RackY)),
				F(val.Attributes.GetFloat("rackZ", Cfg.RackZ)),
				F(val.Attributes.GetFloat("rackScale", Cfg.RackScale)),
				F(val.Attributes.GetFloat("groundX", Cfg.GroundX)),
				F(val.Attributes.GetFloat("groundY", Cfg.GroundY)),
				F(val.Attributes.GetFloat("groundZ", Cfg.GroundZ)),
				F(val.Attributes.GetFloat("groundOx", Cfg.GroundOriginX)),
				F(val.Attributes.GetFloat("groundRotX", Cfg.GroundRotX)),
				F(val.Attributes.GetFloat("groundRotY", Cfg.GroundRotY)),
				F(val.Attributes.GetFloat("groundRotZ", Cfg.GroundRotZ)),
				F(val.Attributes.GetFloat("shelfX", Cfg.ShelfX)),
				F(val.Attributes.GetFloat("shelfY", Cfg.ShelfY)),
				F(val.Attributes.GetFloat("shelfZ", Cfg.ShelfZ)),
				F(val.Attributes.GetFloat("pivotX", 0f)),
				F(val.Attributes.GetFloat("pivotY", 0f)),
				F(val.Attributes.GetFloat("pivotZ", 0f))
			});
		}
		else
		{
			((ICoreAPI)capi).Logger.Notification("[freeforge] 姿态这把：准星没对着武器，手上也没有");
		}
	}

	public static ItemStack LookedAtWeapon(ICoreClientAPI capi)
	{
		IClientPlayer player = capi.World.Player;
		BlockSelection val = ((player != null) ? ((IPlayer)player).CurrentBlockSelection : null);
		if (val == null)
		{
			return null;
		}
		BlockEntity blockEntity = ((IWorldAccessor)capi.World).BlockAccessor.GetBlockEntity(val.Position);
		BlockEntityDisplay val2 = (BlockEntityDisplay)(object)((blockEntity is BlockEntityDisplay) ? blockEntity : null);
		if (val2 != null)
		{
			foreach (ItemSlot item in ((BlockEntityContainer)val2).Inventory)
			{
				object obj;
				if (item == null)
				{
					obj = null;
				}
				else
				{
					ItemStack itemstack = item.Itemstack;
					obj = ((itemstack != null) ? itemstack.Collectible : null);
				}
				if (obj is ItemForgedWeapon)
				{
					return item.Itemstack;
				}
			}
		}
		else if (blockEntity is BlockEntityToolrack)
		{
			object? obj2 = ((object)blockEntity).GetType().GetField("inventory", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(blockEntity);
			IInventory val3 = (IInventory)((obj2 is IInventory) ? obj2 : null);
			if (val3 != null)
			{
				foreach (ItemSlot item2 in (IEnumerable<ItemSlot>)val3)
				{
					object obj3;
					if (item2 == null)
					{
						obj3 = null;
					}
					else
					{
						ItemStack itemstack2 = item2.Itemstack;
						obj3 = ((itemstack2 != null) ? itemstack2.Collectible : null);
					}
					if (obj3 is ItemForgedWeapon)
					{
						return item2.Itemstack;
					}
				}
			}
		}
		return null;
	}

	public static void RefreshAt(ICoreClientAPI capi, BlockPos pos)
	{
		if (!(pos == (BlockPos)null))
		{
			BlockEntity blockEntity = ((IWorldAccessor)capi.World).BlockAccessor.GetBlockEntity(pos);
			BlockEntityDisplay val = (BlockEntityDisplay)(object)((blockEntity is BlockEntityDisplay) ? blockEntity : null);
			if (val != null)
			{
				val.MarkMeshesDirty();
			}
			else if (blockEntity is BlockEntityToolrack)
			{
				((object)blockEntity).GetType().GetField("meshesDirty", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(blockEntity, true);
				((IWorldAccessor)capi.World).BlockAccessor.MarkBlockDirty(pos, (IPlayer)null);
			}
		}
	}

	private static string F(float v)
	{
		return v.ToString("0.###", CultureInfo.InvariantCulture);
	}
}
public class GuiDialogWeaponPose : GuiDialog
{
	private readonly WeaponPoseKind kind;

	private readonly BlockPos pos;

	private readonly int selIndex;

	public override string ToggleKeyCombinationCode => null;

	public GuiDialogWeaponPose(ICoreClientAPI capi, WeaponPoseKind kind, BlockPos pos, int selIndex)
		: base(capi)
	{
		//IL_0229: Unknown result type (might be due to invalid IL or missing references)
		//IL_0257: Expected Obj, but got Unknown
		this.kind = kind;
		this.pos = pos;
		this.selIndex = selIndex;
		ElementBounds val = ElementStdBounds.DialogBackground().WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);
		CairoFont val2 = CairoFont.WhiteSmallText();
		int num = 26;
		GuiComposer val3 = GuiComposerHelpers.AddDialogTitleBar(GuiComposerHelpers.AddShadedDialogBG(capi.Gui.CreateCompo("weaponpose", ElementStdBounds.AutosizedMainDialog.WithAlignment((EnumDialogArea)6)), val, true, 5.0, 0.75f), Title(), (Action)OnTitleBarCloseClicked, (CairoFont)null, (ElementBounds)null, (string)null).BeginChildElements(val);
		GuiComposerHelpers.AddStaticText(val3, Loc.L("ui-pose-hint", 0.05f.ToString("0.##", CultureInfo.InvariantCulture)), val2, ElementBounds.Fixed(0.0, (double)num, 280.0, 20.0), (string)null);
		num += 30;
		if (kind == WeaponPoseKind.Tong)
		{
			GuiComposerHelpers.AddStaticText(val3, Loc.L("ui-pose-tong-hint"), val2, ElementBounds.Fixed(0.0, (double)num, 280.0, 20.0), (string)null);
			num += 30;
		}
		val3 = AddRow(val3, "X", num, 0, val2);
		num += 34;
		val3 = AddRow(val3, "Y", num, 1, val2);
		num += 34;
		val3 = AddRow(val3, "Z", num, 2, val2);
		num += 34;
		if (kind == WeaponPoseKind.Ground || kind == WeaponPoseKind.Hand || kind == WeaponPoseKind.Tong)
		{
			GuiComposerHelpers.AddStaticText(val3, Loc.L("ui-pose-tilt-hint", 5f.ToString("0.##", CultureInfo.InvariantCulture)), val2, ElementBounds.Fixed(0.0, (double)num, 280.0, 20.0), (string)null);
			num += 30;
			val3 = AddRow(val3, "RX", num, 3, val2);
			num += 34;
			val3 = AddRow(val3, "RY", num, 4, val2);
			num += 34;
			val3 = AddRow(val3, "RZ", num, 5, val2);
			num += 34;
		}
		GuiComposerHelpers.AddButton(val3, Loc.L("btn-close"), (ActionConsumable)OnClose, ElementBounds.Fixed(146.0, (double)num, 80.0, 28.0), (EnumButtonStyle)2, (string)null);
		((GuiDialog)this).SingleComposer = val3.EndChildElements().Compose(true);
	}

	private GuiComposer AddRow(GuiComposer compo, string label, int y, int axis, CairoFont font)
	{
		//IL_004f: Unknown result type (might be due to invalid IL or missing references)
		//IL_007d: Expected Obj, but got Unknown
		//IL_0089: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b7: Expected Obj, but got Unknown
		return GuiComposerHelpers.AddButton(GuiComposerHelpers.AddButton(GuiComposerHelpers.AddStaticText(compo, label, font, ElementBounds.Fixed(0.0, (double)(y + 4), 40.0, 26.0), (string)null), "−", (ActionConsumable)(() => Step(axis, -1f)), ElementBounds.Fixed(44.0, (double)y, 38.0, 28.0), (EnumButtonStyle)2, (string)null), "+", (ActionConsumable)(() => Step(axis, 1f)), ElementBounds.Fixed(86.0, (double)y, 38.0, 28.0), (EnumButtonStyle)2, (string)null);
	}

	private string Title()
	{
		return kind switch
		{
			WeaponPoseKind.Rack => Loc.L("ui-pose-title-rack"), 
			WeaponPoseKind.Shelf => Loc.L("ui-pose-title-shelf"), 
			WeaponPoseKind.Ground => Loc.L("ui-pose-title-ground"), 
			WeaponPoseKind.Tong => Loc.L("ui-pose-title-tong"), 
			_ => Loc.L("ui-pose-title-hand"), 
		};
	}

	private bool Step(int axis, float dir)
	{
		object obj;
		if (!(pos == (BlockPos)null))
		{
			obj = WeaponPose.LookedAtWeapon(base.capi);
		}
		else
		{
			IClientPlayer player = base.capi.World.Player;
			if (player == null)
			{
				obj = null;
			}
			else
			{
				IPlayerInventoryManager inventoryManager = ((IPlayer)player).InventoryManager;
				if (inventoryManager == null)
				{
					obj = null;
				}
				else
				{
					ItemSlot activeHotbarSlot = inventoryManager.ActiveHotbarSlot;
					obj = ((activeHotbarSlot != null) ? activeHotbarSlot.Itemstack : null);
				}
			}
		}
		ItemStack val = (ItemStack)obj;
		if (((val != null) ? val.Collectible : null) == null || !WeaponMeshBuilder.IsForgeItem(val))
		{
			return true;
		}
		float num = ((axis >= 3) ? 5f : 0.05f);
		float value = WeaponPose.CurrentValue(val, kind, axis) + num * dir;
		WeaponPose.SetValue(val, kind, axis, value);
		if (kind == WeaponPoseKind.Tong)
		{
			WeaponPose.ApplyTongToAll(base.capi);
			WeaponPose.Save(base.capi);
			if (WeaponPose.Cfg.Debug)
			{
				WeaponPose.PrintValues(base.capi);
			}
			return true;
		}
		base.capi.Network.GetChannel("freeforgeforge").SendPacket<WeaponPoseAdjustMessage>(new WeaponPoseAdjustMessage
		{
			Kind = (int)kind,
			Axis = axis,
			Value = value,
			Bx = (pos?.X ?? 0),
			By = (pos?.Y ?? 0),
			Bz = (pos?.Z ?? 0),
			SelIndex = selIndex
		});
		if (WeaponPose.Cfg.Debug)
		{
			WeaponPose.PrintValues(base.capi);
		}
		return true;
	}

	private bool OnClose()
	{
		((GuiDialog)this).TryClose();
		return true;
	}

	private void OnTitleBarCloseClicked()
	{
		((GuiDialog)this).TryClose();
	}
}
public static class WeaponPoseClient
{
	private static GuiDialogWeaponPose dialog;

	public static void Hook(ICoreClientAPI capi)
	{
		//IL_001f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0029: Expected Obj, but got Unknown
		capi.Event.MouseDown += (MouseEvent e) =>
		{
			OnMouseDown(capi, e);
		};
		capi.Input.RegisterHotKey("freeforgepose", Loc.L("hotkey-pose"), (GlKeys)98, (HotkeyType)2, false, false, false);
		capi.Input.SetHotKeyHandler("freeforgepose", (ActionConsumable<KeyCombination>)((KeyCombination key) =>
		{
			OpenForLooking(capi);
			return true;
		}));
	}

	private static void OnMouseDown(ICoreClientAPI capi, MouseEvent e)
	{
		//IL_0001: Unknown result type (might be due to invalid IL or missing references)
		//IL_0007: Invalid comparison between Unknown and I4
		if ((int)e.Button == 2 && (e.Modifiers & 1) != 0 && OpenForLooking(capi))
		{
			e.Handled = true;
		}
	}

	public static bool OpenForLooking(ICoreClientAPI capi)
	{
		IPlayer player = (IPlayer)(object)capi.World.Player;
		if (player == null)
		{
			return false;
		}
		BlockSelection currentBlockSelection = player.CurrentBlockSelection;
		IPlayerInventoryManager inventoryManager = player.InventoryManager;
		ItemSlot val = ((inventoryManager != null) ? inventoryManager.ActiveHotbarSlot : null);
		bool flag = ((val != null) ? val.Itemstack : null) != null && WeaponMeshBuilder.IsForgeItem(val.Itemstack);
		BlockEntity val2 = ((currentBlockSelection == null) ? null : ((IWorldAccessor)capi.World).BlockAccessor.GetBlockEntity(currentBlockSelection.Position));
		WeaponPoseKind? weaponPoseKind = null;
		if (val2 is BlockEntityToolrack)
		{
			weaponPoseKind = WeaponPoseKind.Rack;
		}
		else if (val2 is BlockEntityBookshelf)
		{
			weaponPoseKind = WeaponPoseKind.Shelf;
		}
		else if (val2 is BlockEntityDisplay)
		{
			weaponPoseKind = WeaponPoseKind.Ground;
		}
		if (!weaponPoseKind.HasValue)
		{
			if (flag)
			{
				WeaponPoseKind kind = ((WeaponPose.Cfg.TongPose && WeaponMeshBuilder.IsTonged(capi, val.Itemstack)) ? WeaponPoseKind.Tong : WeaponPoseKind.Hand);
				Open(capi, kind, null, 0);
				return true;
			}
			if (currentBlockSelection == null)
			{
				return false;
			}
			capi.ShowChatMessage("[freeforge] " + Loc.L("ui-cant-adjust", (val2 == null) ? Loc.L("ui-no-be") : ((object)val2).GetType().Name));
			return false;
		}
		capi.ShowChatMessage("[freeforge] " + Loc.L("ui-adjusting", Loc.L("ui-pose-title-" + ((weaponPoseKind.Value == WeaponPoseKind.Rack) ? "rack" : ((weaponPoseKind.Value == WeaponPoseKind.Shelf) ? "shelf" : "ground"))), ((object)val2).GetType().Name));
		Open(capi, weaponPoseKind.Value, currentBlockSelection.Position, currentBlockSelection.SelectionBoxIndex);
		return true;
	}

	private static void Open(ICoreClientAPI capi, WeaponPoseKind kind, BlockPos pos, int selIndex)
	{
		if (dialog != null && ((GuiDialog)dialog).IsOpened())
		{
			((GuiDialog)dialog).TryClose();
		}
		dialog = new GuiDialogWeaponPose(capi, kind, pos, selIndex);
		((GuiDialog)dialog).TryOpen();
	}
}
public static class WeaponRefine
{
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

	public sealed class CutRec
	{
		public int Side;

		public bool Extend;

		public float MinX;

		public float MaxX;

		public float[] Pts;
	}

	public sealed class Stroke
	{
		public float[] Pts;

		public int KeepSide;

		public bool Closed;
	}

	public const string MaskAttr = "ffMask";

	public const string BaseSubAttr = "ffRefineBaseSub";

	public const string StrokeAttr = "ffStrokes";

	private const int Sub = 4;

	public const string CutHistAttr = "ffCutHist";

	public const string EdgeAttr = "ffEdge";

	public const string CutPtsAttr = "ffCutPts";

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

	private static Outcome Fail(Outcome o, string key)
	{
		o.Ok = false;
		o.ErrorKey = key;
		return o;
	}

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

	private static int Pz(int x, int z, int minX, int minZ, bool lengthZ)
	{
		if (!lengthZ)
		{
			return z - minZ;
		}
		return x - minX;
	}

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

	public static void ClearEdges(ItemStack stack)
	{
		if (((stack != null) ? stack.Attributes : null) != null)
		{
			stack.Attributes.RemoveAttribute("ffEdge");
			WeaponMeshBuilder.BumpGeometryRevision(stack);
		}
	}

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

	private static float CatmullRom(float p0, float p1, float p2, float p3, float t)
	{
		float num = t * t;
		float num2 = num * t;
		return 0.5f * (2f * p1 + (0f - p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * num + (0f - p0 + 3f * p1 - 3f * p2 + p3) * num2);
	}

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

	public static float DistPoint(float ax, float az, float bx, float bz)
	{
		return (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
	}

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
