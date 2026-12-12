/// <summary>补丁：长砧上的镦粗操作。</summary>

using HarmonyLib;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Freeforge;

[HarmonyPatch(typeof(BlockEntityAnvil), "OnUpset")]
public class PatchAnvilLongUpset
{
	private static bool Prefix(BlockEntityAnvil __instance, Vec3i voxelPos, BlockFacing towardsFace)
	{
		if (!AnvilFreeforge.IsWeaponAnvil(__instance))
		{
			return true;
		}
		if (!AnvilLong.IsLong(__instance.Voxels))
		{
			return true;
		}
		AnvilLong.Upset(__instance, voxelPos, towardsFace);
		AnvilFreeforge.MarkWorked(__instance);
		return false;
	}
}
