/// <summary>补丁：长砧上的劈开操作。</summary>

using HarmonyLib;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Freeforge;

[HarmonyPatch(typeof(BlockEntityAnvil), "OnSplit")]
public class PatchAnvilLongSplit
{
	private static bool Prefix(BlockEntityAnvil __instance, Vec3i voxelPos)
	{
		if (!AnvilFreeforge.IsWeaponAnvil(__instance))
		{
			return true;
		}
		if (!AnvilLong.IsLong(__instance.Voxels))
		{
			return true;
		}
		AnvilLong.Split(__instance, voxelPos);
		AnvilFreeforge.MarkWorked(__instance);
		return false;
	}
}
