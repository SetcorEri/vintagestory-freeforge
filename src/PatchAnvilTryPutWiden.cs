/// <summary>补丁：放宽放料的位置限制（加长砧用）。</summary>

using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Freeforge;

[HarmonyPatch(typeof(BlockEntityAnvil), "TryPut")]
public class PatchAnvilTryPutWiden
{
	private static void Postfix(BlockEntityAnvil __instance)
	{
		if (!AnvilFreeforge.IsWeaponAnvil(__instance))
		{
			return;
		}
		byte[,,] voxels = __instance.Voxels;
		if (voxels == null || voxels.GetLength(0) != 16 || voxels.GetLength(2) != 16)
		{
			return;
		}
		__instance.Voxels = AnvilLong.Widen(voxels);
		AnvilLong.RegenBoxes(__instance);
		((BlockEntity)__instance).MarkDirty(false, (IPlayer)null);
		ICoreAPI api = ((BlockEntity)__instance).Api;
		if (api != null)
		{
			ILogger logger = api.Logger;
			if (logger != null)
			{
				logger.Notification("[freeforge] 武器砧工作台已加长到 {0}×6×16", new object[1] { 32 });
			}
		}
	}
}
