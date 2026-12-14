using Vintagestory.API.Config;

namespace Freeforge
{
    /// <summary>
    /// mod 的语言查询入口。语言包在 assets/freeforge/lang/ 下，键不带域前缀，
    /// 加载时会被写成 "freeforge:键"，所以这里统一加前缀。
    /// </summary>
    public static class Loc
    {
        public static string L(string key, params object[] args)
        {
            string full = "freeforge:" + key;
            if (args == null || args.Length == 0) return Lang.GetUnformatted(full);
            return Lang.Get(full, args);
        }

        /// <summary>把金属代码（iron、steel…）换成当前语言的金属名字，用原版锭的翻译。</summary>
        public static string Metal(string metal)
        {
            if (string.IsNullOrEmpty(metal)) return metal;
            string name = Lang.GetIfExists("game:item-ingot-" + metal);
            return name ?? metal;
        }
    }
}
