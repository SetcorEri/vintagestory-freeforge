using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace Freeforge;

public static class WeaponBalance
{
	/// <summary>随包发布的默认值。</summary>
	public const string AssetPath = "config/weaponbalance.json";

	/// <summary>可选的本机覆盖，放在 ModConfig 目录；只写想改的那几个键即可。</summary>
	public const string OverrideFile = "freeforge-weaponbalance.json";

	/// <summary>
	/// 数值表。字段名用 public field 而不是 property，Json.NET 默认就能读写，少一层样板。
	/// </summary>
	public static WeaponBalanceConfig Cfg = new WeaponBalanceConfig();

	/// <summary>最近一次 Load 拿到的 api，供其他类打日志用（可能为 null）。</summary>
	public static ICoreAPI Api;

	/// <summary>数值表当前状态，给 /freeforge stats 显示用。</summary>
	public static string LoadState = "未载入（等待 AssetsLoaded）";

	/// <summary>在 ModSystem.AssetsLoaded（双端都调）里调用一次。</summary>
	public static void Load(ICoreAPI api)
	{
		//IL_0020: Unknown result type (might be due to invalid IL or missing references)
		//IL_002b: Expected Obj, but got Unknown
		//IL_0125: Unknown result type (might be due to invalid IL or missing references)
		//IL_012a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0136: Expected Obj, but got Unknown
		Cfg = new WeaponBalanceConfig();
		Api = api;
		try
		{
			IAsset val = api.Assets.TryGet(new AssetLocation("freeforge", "config/weaponbalance.json"), true);
			if (val == null)
			{
				LoadState = "找不到 config/weaponbalance.json，内置默认值";
				api.Logger.Warning("[freeforge] 找不到 {0}，数值表全部使用内置默认值", new object[1] { "config/weaponbalance.json" });
				return;
			}
			JObject val2 = JObject.Parse(val.ToText());
			JToken val3 = val2["metals"];
			JObject val4 = (JObject)(object)((val3 is JObject) ? val3 : null);
			if (val4 != null)
			{
				List<string> list = new List<string>();
				foreach (KeyValuePair<string, JToken> item in val4)
				{
					if (!(item.Value is JObject))
					{
						list.Add(item.Key);
					}
				}
				for (int i = 0; i < list.Count; i++)
				{
					val4.Remove(list[i]);
					api.Logger.Warning("[freeforge] metals 里的 \"{0}\" 不是金属条目，已忽略（说明文字请放 metalsNote）", new object[1] { list[i] });
				}
			}
			JObject val5 = ((ICoreAPICommon)api).LoadModConfig<JObject>("freeforge-weaponbalance.json");
			if (val5 != null)
			{
				((JContainer)val2).Merge((object)val5, new JsonMergeSettings
				{
					MergeArrayHandling = (MergeArrayHandling)2
				});
				api.Logger.Notification("[freeforge] 已合并本机覆盖 {0}", new object[1] { "freeforge-weaponbalance.json" });
			}
			JsonConvert.PopulateObject(((object)val2).ToString(), (object)Cfg);
			LoadState = "assets 默认值 v" + Cfg.version + ((val5 != null) ? " + ModConfig 覆盖" : "");
			WeaponGeometry.SmoothIterations = Math.Max(0, Cfg.geometry?.smoothIterations ?? 1);
			api.Logger.Notification("[freeforge] 数值表已载入 v{0}：{1} 种金属，基准 {2} 体素 / {3} 长；渲染模式 {4}（平滑 {5} 轮）", new object[6]
			{
				Cfg.version,
				Cfg.metals.Count,
				Cfg.reference.solidVoxels,
				Cfg.reference.lengthVoxels,
				Cfg.geometry?.renderMode ?? "voxel",
				WeaponGeometry.SmoothIterations
			});
			try
			{
				IWorldAccessor world = api.World;
				bool? flag;
				if (world == null)
				{
					flag = null;
				}
				else
				{
					ITreeAttribute config = world.Config;
					flag = ((config != null) ? new bool?(config.GetBool("obbCombat", false)) : ((bool?)null));
				}
				bool? flag2 = flag;
				bool valueOrDefault = flag2 == true;
				api.Logger.Notification("[freeforge] 本存档 obbCombat = {0}（{1}）", new object[2]
				{
					valueOrDefault,
					valueOrDefault ? "实际命中看 OBB 扫掠盒" : "按攻击范围距离判定"
				});
			}
			catch
			{
			}
		}
		catch (Exception ex)
		{
			Cfg = new WeaponBalanceConfig();
			LoadState = "读取失败，内置默认值（" + ex.Message + "）";
			api.Logger.Error("[freeforge] 数值表读取失败，已退回默认值：{0}", new object[1] { ex.Message });
		}
	}

	/// <summary>取金属倍率，查不到就退回 "*"，再查不到给个中性值。</summary>
	public static MetalBalance MetalOf(string metal)
	{
		if (!string.IsNullOrEmpty(metal) && Cfg.metals.TryGetValue(metal, out var value) && value != null)
		{
			return value;
		}
		if (Cfg.metals.TryGetValue("*", out var value2) && value2 != null)
		{
			return value2;
		}
		return new MetalBalance();
	}
}
