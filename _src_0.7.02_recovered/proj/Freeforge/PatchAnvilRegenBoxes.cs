using HarmonyLib;
using Vintagestory.GameContent;

namespace Freeforge;

[HarmonyPatch(typeof(BlockEntityAnvil), "RegenMeshAndSelectionBoxes")]
public class PatchAnvilRegenBoxes
{
	private static void Postfix(BlockEntityAnvil __instance)
	{
		if (AnvilFreeforge.IsWeaponAnvil(__instance) && AnvilLong.IsLong(__instance.Voxels))
		{
			AnvilLong.RebuildSelectionBoxes(__instance);
		}
	}
}
