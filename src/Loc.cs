using System;
using Vintagestory.API.Config;

namespace Freeforge;

public static class Loc
{
	public static string L(string key, params object[] args)
	{
		string text = "freeforge:" + key;
		if (args == null || args.Length == 0)
		{
			return Lang.GetUnformatted(text);
		}
		return Lang.Get(text, args);
	}

	/// <summary>把金属代码（iron、steel…）换成当前语言的金属名字，用原版锭的翻译。</summary>
	public static string Metal(string metal)
	{
		if (string.IsNullOrEmpty(metal))
		{
			return metal;
		}
		return Lang.GetIfExists("game:item-ingot-" + metal, Array.Empty<object>()) ?? metal;
	}
}
