/// <summary>补丁：让半成品/胚料按长砧尺寸生成网格。</summary>

using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Freeforge;

[HarmonyPatch(typeof(ItemWorkItem), "GenMesh")]
public class PatchWorkItemGenMeshLong
{
	private static bool Prefix(ICoreClientAPI capi, ItemStack workitemStack, byte[,,] voxels, ref MeshData __result)
	{
		if (voxels == null || workitemStack == null)
		{
			return true;
		}
		if (voxels.GetLength(0) <= 16 && voxels.GetLength(2) <= 16)
		{
			return true;
		}
		__result = AnvilLong.GenLongMesh(capi, workitemStack, voxels);
		return false;
	}
}
