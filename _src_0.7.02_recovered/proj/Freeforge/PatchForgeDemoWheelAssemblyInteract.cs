using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.GameContent.Mechanics;

namespace Freeforge;

[HarmonyPatch(typeof(BlockGrindingWheelAssembly), "OnBlockInteractStart")]
public class PatchForgeDemoWheelAssemblyInteract
{
	private static bool Prefix(BlockGrindingWheelAssembly __instance, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref bool __result)
	{
		return ForgeDemoBlockHooks.TryIntercept((Block)(object)__instance, world, byPlayer, blockSel, ref __result);
	}
}
