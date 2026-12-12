/// <summary>补丁：读砧的体素存档（含长砧格式）。</summary>

using HarmonyLib;
using Vintagestory.GameContent;

namespace Freeforge;

[HarmonyPatch(typeof(BlockEntityAnvil), "deserializeVoxels")]
public class PatchAnvilDeserializeVoxels
{
	private static bool Prefix(byte[] data, ref byte[,,] __result)
	{
		if (data == null || data.Length < 6)
		{
			return true;
		}
		if (data[0] != 70 || data[1] != 70 || data[2] != 88)
		{
			return true;
		}
		byte[,,] array = AnvilLong.DeserializeLong(data);
		__result = array ?? new byte[16, 6, 16];
		return false;
	}
}
