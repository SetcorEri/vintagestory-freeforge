/// <summary>补丁：长砧上还有没有金属。</summary>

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
