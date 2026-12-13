using HarmonyLib;
using Vintagestory.GameContent;

namespace Freeforge;

[HarmonyPatch(typeof(BlockEntityAnvil), "TryPut")]
public class PatchAnvilTryPut
{
	private static void Postfix(BlockEntityAnvil __instance)
	{
		AnvilFreeforge.ResetWorked(__instance);
	}
}
