/// <summary>补丁：长砧上的敲击判定。</summary>

using HarmonyLib;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Freeforge;

[HarmonyPatch(typeof(BlockEntityAnvil), "OnHit")]
public class PatchAnvilLongHit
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
		AnvilLong.Hit(__instance, voxelPos);
		AnvilFreeforge.MarkWorked(__instance);
		return false;
	}
}
