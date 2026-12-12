/// <summary>速度配置（挥砍、锻造动作的时长等）。</summary>

using Newtonsoft.Json;

namespace Freeforge;

public class SpeedBalance
{
	[JsonProperty("base")]
	public float baseSpeed = 1f;

	public float lengthRef = 24f;

	public float volumeRef = 50f;

	public float lengthExponent = 0.35f;

	public float volumeExponent = 0.45f;

	public float min = 0.4f;

	public float max = 2.2f;

	public float animationGlobal = 1f;
}
