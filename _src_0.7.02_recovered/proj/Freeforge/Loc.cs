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

	public static string Metal(string metal)
	{
		if (string.IsNullOrEmpty(metal))
		{
			return metal;
		}
		return Lang.GetIfExists("game:item-ingot-" + metal, Array.Empty<object>()) ?? metal;
	}
}
