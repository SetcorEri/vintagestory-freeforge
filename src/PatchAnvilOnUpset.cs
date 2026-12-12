/// <summary>补丁：砧上的镦粗。</summary>

using HarmonyLib;
using Vintagestory.GameContent;

namespace Freeforge;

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
