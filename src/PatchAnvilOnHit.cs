/// <summary>补丁：砧被敲击时的入口。</summary>

using HarmonyLib;
using Vintagestory.GameContent;

namespace Freeforge;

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
