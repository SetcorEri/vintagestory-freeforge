/// <summary>补丁：敲击时的点选（决定打的是哪一块）。</summary>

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
