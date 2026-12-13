using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Freeforge;

[HarmonyPatch(typeof(ItemHammer), "strikeAnvil")]
public class PatchAnvilStrikePick
{
	private static void Prefix(EntityAgent byEntity)
	{
		AnvilFarPick.EnsureSelectionForStrike((EntityPlayer)(object)((byEntity is EntityPlayer) ? byEntity : null));
	}
}
