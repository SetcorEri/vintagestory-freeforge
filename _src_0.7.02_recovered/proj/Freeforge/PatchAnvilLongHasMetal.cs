using HarmonyLib;
using Vintagestory.GameContent;

namespace Freeforge;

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
