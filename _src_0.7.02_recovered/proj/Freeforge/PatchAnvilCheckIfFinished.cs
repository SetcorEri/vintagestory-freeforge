using HarmonyLib;
using Vintagestory.GameContent;

namespace Freeforge;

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
