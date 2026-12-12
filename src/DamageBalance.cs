/// <summary>伤害换算配置：按体积算基础伤害，再按区间夹住。</summary>

using Newtonsoft.Json;

namespace Freeforge;

public class DamageBalance
{
	[JsonProperty("base")]
	public float baseDamage = 6.5f;

	public float floor = 0.4f;

	public float volumeExponent = 0.65f;

	public float min = 1f;

	public float max = 9f;
}
