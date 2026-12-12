/// <summary>补丁：锻造台车轴附件交互。</summary>

using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.GameContent.Mechanics;

namespace Freeforge;

[HarmonyPatch(typeof(BlockAxleAttachment), "OnBlockInteractStart")]
public class PatchForgeDemoAxleAttachmentInteract
{
	private static bool Prefix(BlockAxleAttachment __instance, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref bool __result)
	{
		return ForgeDemoBlockHooks.TryIntercept((Block)(object)__instance, world, byPlayer, blockSel, ref __result);
	}
}
