/// <summary>补丁：砧的远距离点选。</summary>

using HarmonyLib;
using Vintagestory.Client.NoObf;

namespace Freeforge;

[HarmonyPatch(typeof(SystemMouseInWorldInteractions), "UpdateCurrentSelection")]
public class PatchAnvilFarPick
{
	private static void Postfix()
	{
		AnvilFarPick.Refine();
	}
}
