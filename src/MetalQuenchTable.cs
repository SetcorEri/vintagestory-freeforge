using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace Freeforge
{
    /// <summary>
    /// 原版淬火温度表：assets/survival/worldproperties/block/metal.json。
    /// 里面只有 iron / meteoriciron / steel / stainlesssteel 定义了
    /// quenchMinTemp = 815、quenchMaxTemp = 1050（temperMinTemp = 550、temperMaxTemp = 700）。
    /// 其它金属原版没给淬火区间，demo 用兜底值，并在日志里标明。
    /// </summary>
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
            if (loaded || api?.Assets == null) return;
            loaded = true;

            try
            {
                IAsset asset = api.Assets.TryGet(new AssetLocation("game:worldproperties/block/metal.json"), true)
                               ?? api.Assets.TryGet(new AssetLocation("survival:worldproperties/block/metal.json"), true);
                if (asset == null)
                {
                    api.Logger.Warning("[freeforge] 找不到 metal.json，淬火温度全部用兜底值");
                    return;
                }

                JsonObject root = asset.ToObject<JsonObject>();
                JsonObject[] variants = root?["variants"]?.AsArray();
                if (variants == null)
                {
                    api.Logger.Warning("[freeforge] metal.json 里没有 variants");
                    return;
                }

                foreach (JsonObject variant in variants)
                {
                    string code = variant["code"].AsString();
                    int min = variant["quenchMinTemp"].AsInt(0);
                    int max = variant["quenchMaxTemp"].AsInt(0);
                    if (string.IsNullOrEmpty(code) || min <= 0 || max <= 0) continue;
                    Temps[code] = new[] { (float)min, (float)max };
                }

                api.Logger.Notification("[freeforge] 读到原版淬火温度：{0} 种金属（另有 {1} 种走兜底 {2}~{3} 度）",
                    Temps.Count, "其余", FallbackMin, FallbackMax);
            }
            catch (Exception e)
            {
                api.Logger.Warning("[freeforge] 读 metal.json 失败：{0}", e.Message);
            }
        }

        public static void Get(ICoreAPI api, string metal, out float min, out float max)
        {
            Load(api);
            float[] range;
            if (!string.IsNullOrEmpty(metal) && Temps.TryGetValue(metal, out range))
            {
                min = range[0];
                max = range[1];
                return;
            }
            min = FallbackMin;
            max = FallbackMax;
        }
    }
}
