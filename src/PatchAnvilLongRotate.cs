/// <summary>补丁：长砧上的旋转操作。</summary>

using HarmonyLib;
using Vintagestory.GameContent;

namespace Freeforge;

[HarmonyPatch(typeof(BlockEntityAnvil), "RotateWorkItem")]
public class PatchAnvilLongRotate
{
	private static bool Prefix(BlockEntityAnvil __instance, bool ccw, ref bool __result)
	{
		if (!AnvilFreeforge.IsWeaponAnvil(__instance))
		{
			return true;
		}
		if (!AnvilLong.IsLong(__instance.Voxels))
		{
			return true;
		}
		__result = AnvilLong.Rotate(__instance, ccw);
		return false;
	}
}
