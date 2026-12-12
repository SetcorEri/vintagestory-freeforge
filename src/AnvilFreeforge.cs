/// <summary>砧与胚料的公共约定：前缀常量、胚料识别、工作标记，以及"清理砧面"这类反射调用。</summary>

using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Freeforge;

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
			AssetLocation val = (be.SelectedRecipe as LayeredVoxelRecipe)?.Output?.Code;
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
		RelaxedReadOnlyDictionary<string, string> val = stack?.Collectible?.Variant;
		if (val != null)
		{
			try
			{
				val.TryGetValue("metal", out text);
			}
			catch
			{
			}
		}
		if (string.IsNullOrEmpty(text) && stack?.Collectible?.Code != (AssetLocation)null)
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
