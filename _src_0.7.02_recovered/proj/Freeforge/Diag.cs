using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Freeforge;

public static class Diag
{
	private static readonly HashSet<string> seen = new HashSet<string>();

	public static void Log(ICoreClientAPI capi, string key, string msg)
	{
		if (seen.Add(key) && capi != null)
		{
			ILogger logger = ((ICoreAPI)capi).Logger;
			if (logger != null)
			{
				logger.Notification("[freeforge] 诊断·" + key + "：" + msg);
			}
		}
	}
}
