/// <summary>补丁：从砧上取料。</summary>

using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Freeforge;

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
