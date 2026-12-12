/// <summary>补丁：需要时压掉砧的默认轮廓高亮。</summary>

using HarmonyLib;
using Vintagestory.GameContent;

namespace Freeforge;

[HarmonyPatch(typeof(BlockEntityAnvil), "RegenMeshAndSelectionBoxes")]
public class PatchAnvilOutlineSuppress
{
	private static void Prefix(BlockEntityAnvil __instance)
	{
		AnvilFreeforge.SuppressOutline = AnvilFreeforge.IsFreeRecipe(__instance);
	}

	private static void Postfix()
	{
		AnvilFreeforge.SuppressOutline = false;
	}
}
