/// <summary>补丁：按伤害模式切换挥砍动作组。</summary>

using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Freeforge;

[HarmonyPatch(typeof(CollectibleBehaviorDamageModes), "GetDamageMode")]
public static class PatchDamageModeSwingSet
{
	private static void Postfix(ItemStack stack, ref HeldAttackDamageMode __result)
	{
		//IL_001c: Unknown result type (might be due to invalid IL or missing references)
		if (__result != null && ((stack != null) ? stack.Collectible : null) is ItemForgedWeapon)
		{
			HeldAttackDamageMode val = SwingAnimationSets.Resolve(stack, __result.DamageType);
			if (val != null)
			{
				__result = val;
			}
		}
	}
}
