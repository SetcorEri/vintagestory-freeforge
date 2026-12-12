/// <summary>补丁：砧上的劈开。</summary>

using HarmonyLib;
using Vintagestory.GameContent;

namespace Freeforge;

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
