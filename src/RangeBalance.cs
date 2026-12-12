/// <summary>攻击距离配置。</summary>

using Newtonsoft.Json;

namespace Freeforge;

public class RangeBalance
{
	[JsonProperty("base")]
	public float baseRange = 1f;

	public float perLengthVoxel = 0.0625f;

	public float min = 1.2f;

	public float max = 3.6f;
}
