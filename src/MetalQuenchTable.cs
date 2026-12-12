using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace Freeforge;

public static class MetalQuenchTable
{
	/// <summary>原版没定义淬火区间的金属用的兜底下限。</summary>
	public const float FallbackMin = 500f;

	/// <summary>原版没定义淬火区间的金属用的兜底上限。</summary>
	public const float FallbackMax = 1050f;

	private static readonly Dictionary<string, float[]> Temps = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);

	private static bool loaded;

	public static void Load(ICoreAPI api)
	{
		//IL_0027: Unknown result type (might be due to invalid IL or missing references)
		//IL_0032: Expected Obj, but got Unknown
		//IL_0041: Unknown result type (might be due to invalid IL or missing references)
		//IL_004c: Expected Obj, but got Unknown
		if (loaded || ((api != null) ? api.Assets : null) == null)
		{
			return;
		}
		loaded = true;
		try
		{
			IAsset val = api.Assets.TryGet(new AssetLocation("game:worldproperties/block/metal.json"), true) ?? api.Assets.TryGet(new AssetLocation("survival:worldproperties/block/metal.json"), true);
			if (val == null)
			{
				api.Logger.Warning("[freeforge] 找不到 metal.json，淬火温度全部用兜底值");
				return;
			}
			JsonObject val2 = val.ToObject<JsonObject>((JsonSerializerSettings)null);
			object obj;
			if (val2 == null)
			{
				obj = null;
			}
			else
			{
				JsonObject val3 = val2["variants"];
				obj = ((val3 != null) ? val3.AsArray() : null);
			}
			JsonObject[] array = (JsonObject[])obj;
			if (array == null)
			{
				api.Logger.Warning("[freeforge] metal.json 里没有 variants");
				return;
			}
			JsonObject[] array2 = array;
			foreach (JsonObject obj2 in array2)
			{
				string text = obj2["code"].AsString((string)null);
				int num = obj2["quenchMinTemp"].AsInt(0);
				int num2 = obj2["quenchMaxTemp"].AsInt(0);
				if (!string.IsNullOrEmpty(text) && num > 0 && num2 > 0)
				{
					Temps[text] = new float[2] { num, num2 };
				}
			}
			api.Logger.Notification("[freeforge] 读到原版淬火温度：{0} 种金属（没读到的走兜底 {1}~{2} 度）", new object[3] { Temps.Count, 500f, 1050f });
		}
		catch (Exception ex)
		{
			api.Logger.Warning("[freeforge] 读 metal.json 失败：{0}", new object[1] { ex.Message });
		}
	}

	public static void Get(ICoreAPI api, string metal, out float min, out float max)
	{
		Load(api);
		if (!string.IsNullOrEmpty(metal) && Temps.TryGetValue(metal, out var value))
		{
			min = value[0];
			max = value[1];
		}
		else
		{
			min = 500f;
			max = 1050f;
		}
	}
}
