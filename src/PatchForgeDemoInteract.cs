/// <summary>补丁：锻造台交互入口。</summary>

using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;

namespace Freeforge;

[HarmonyPatch(typeof(CollectibleObject), "OnHeldInteractStart")]
public class PatchForgeDemoInteract
{
	private static bool Prefix(CollectibleObject __instance, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, bool firstEvent, ref EnumHandHandling handling)
	{
		if (!firstEvent)
		{
			return true;
		}
		if (!(__instance is Item))
		{
			return true;
		}
		if (!ForgeDemo.IsBillet((slot != null) ? slot.Itemstack : null))
		{
			return true;
		}
		if (!(byEntity is EntityPlayer))
		{
			return true;
		}
		IWorldAccessor world = ((Entity)byEntity).World;
		ICoreAPI val = ((world != null) ? world.Api : null);
		if (val == null)
		{
			return true;
		}
		if (ForgeDemo.OnInteractStart(val, slot, byEntity, blockSel))
		{
			handling = (EnumHandHandling)4;
			return false;
		}
		return true;
	}
}
