/// <summary>补丁：写砧的体素存档。</summary>

using HarmonyLib;
using Vintagestory.GameContent;

namespace Freeforge;

[HarmonyPatch(typeof(BlockEntityAnvil), "serializeVoxels")]
public class PatchAnvilSerializeVoxels
{
	private static bool Prefix(byte[,,] voxels, ref byte[] __result)
	{
		if (voxels == null)
		{
			return true;
		}
		if (voxels.GetLength(0) == 16 && voxels.GetLength(1) == 6 && voxels.GetLength(2) == 16)
		{
			return true;
		}
		__result = AnvilLong.SerializeLong(voxels);
		return false;
	}
}
