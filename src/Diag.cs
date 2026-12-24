using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Freeforge
{
    /// <summary>
    /// 一次性诊断日志：每个键只打一次，用来定位"进去就崩"是在哪一步。
    /// 崩在某个函数里时，日志最后一行就是它前面那条，据此定位，不用玩家反复开关游戏。
    /// </summary>
    public static class Diag
    {
        private static readonly HashSet<string> seen = new HashSet<string>();

        public static void Log(ICoreClientAPI capi, string key, string msg)
        {
            if (!seen.Add(key)) return;
            capi?.Logger?.Notification("[freeforge] 诊断·" + key + "：" + msg);
        }

        /// <summary>服务端或拿不到客户端 api 的地方用这个：自动退到当前能拿到的那个 api。</summary>
        public static void Log(ICoreAPI api, string key, string msg)
        {
            if (!seen.Add(key)) return;
            (api ?? (ICoreAPI)ForgeDemo.Api ?? ItemForgedWeapon.ClientApi)?
                .Logger?.Notification("[freeforge] 诊断·" + key + "：" + msg);
        }

        /// <summary>连 api 参数都没有的静态处（如物品模板里的 getter）用这个。</summary>
        public static void Log(string key, string msg)
            => Log((ICoreAPI)ForgeDemo.Api ?? ItemForgedWeapon.ClientApi, key, msg);
    }
}
