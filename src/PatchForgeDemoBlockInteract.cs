/// <summary>补丁：锻造台方块交互。</summary>

using HarmonyLib;
using Vintagestory.API.Common;

namespace Freeforge;

[HarmonyPatch(typeof(Block), "OnBlockInteractStart")]
public class PatchForgeDemoBlockInteract
{
	private static bool Prefix(Block __instance, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref bool __result)
	{
		return ForgeDemoBlockHooks.TryIntercept(__instance, world, byPlayer, blockSel, ref __result);
	}
}
