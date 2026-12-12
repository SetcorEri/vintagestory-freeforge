/// <summary>补丁：锻造台的分步交互。</summary>

using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.GameContent;

namespace Freeforge;

[HarmonyPatch(typeof(CollectibleObject), "OnHeldInteractStep")]
public class PatchForgeDemoInteractStep
{
	private static bool Prefix(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, ref bool __result)
	{
		ItemStack val = ((slot != null) ? slot.Itemstack : null);
		if (!ForgeDemo.IsBillet(val))
		{
			return true;
		}
		if (val.Attributes.GetInt("forgeQuenchArmed", 0) <= 0)
		{
			return true;
		}
		object obj;
		if (byEntity == null)
		{
			obj = null;
		}
		else
		{
			IWorldAccessor world = ((Entity)byEntity).World;
			obj = ((world != null) ? world.Api : null);
		}
		if (obj == null)
		{
			obj = ForgeDemo.Api;
		}
		ICoreAPI val2 = (ICoreAPI)obj;
		if (val2 == null)
		{
			return true;
		}
		ICoolingMedium val3 = ForgeDemo.FindCoolingMedium(val2, blockSel, out var found);
		if (val3 == null)
		{
			return true;
		}
		ForgeDemo.CoolOneStep(val2, slot, found, val3, 0.02f);
		__result = true;
		return false;
	}
}
