using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Freeforge
{
    /// <summary>
    /// 自由锻造：武器砧上的工件不要求形状吻合，锤过之后从砧上取下即变成「未开刃的武器」，
    /// 并保留实际锻出的体素形状。全部在服务端执行。
    /// </summary>
    public static class AnvilFreeforge
    {
        /// <summary>旧版胚料代码前缀，只为兼容已经造出来的老物品。</summary>
        public const string RawWeaponPrefix = "rawweapon-";
        /// <summary>
        /// 新版胚料代码前缀。代码第一段必须是 workitem，
        /// 原版 ForgeContentsRenderer 才会用体素网格把你锻出来的形状画在熔炉里。
        /// </summary>
        public const string BilletPrefix = "workitem-billet-";

        /// <summary>最近一次转换出来的未开刃武器，供自测读取。</summary>
        public static ItemStack LastCreated;

        private static readonly ConditionalWeakTable<BlockEntityAnvil, object> WorkedAnvils =
            new ConditionalWeakTable<BlockEntityAnvil, object>();

        public static void MarkWorked(BlockEntityAnvil be) => WorkedAnvils.AddOrUpdate(be, true);
        public static void ResetWorked(BlockEntityAnvil be) => WorkedAnvils.Remove(be);
        public static bool WasWorked(BlockEntityAnvil be) => WorkedAnvils.TryGetValue(be, out _);

        /// <summary>只有武器砧（anvil-beakhorn-*）走自由锻造，普通金属砧保持原版配方。</summary>
        public static bool IsWeaponAnvil(BlockEntityAnvil be)
        {
            string path = be?.Block?.Code?.Path;
            return path != null && path.StartsWith("anvil-beakhorn");
        }

        public static void Init(ICoreAPI api)
        {
            var harmony = new Harmony("freeforge.anvil-freeforge");
            harmony.PatchAll(typeof(AnvilFreeforge).Assembly);
            foreach (var m in harmony.GetPatchedMethods())
            {
                api.Logger.Notification("[freeforge] 已挂钩 {0}.{1}", m.DeclaringType?.Name, m.Name);
            }
            api.Logger.Notification("[freeforge] 自由锻造补丁已加载");
        }

        /// <summary>从工件堆栈取金属种类，取不到就从物品代码里解析。</summary>
        public static string GetMetal(ItemStack stack)
        {
            string metal = null;
            var variant = stack?.Collectible?.Variant;
            if (variant != null)
            {
                try { variant.TryGetValue("metal", out metal); } catch { }
            }
            if (string.IsNullOrEmpty(metal) && stack?.Collectible?.Code != null)
            {
                string path = stack.Collectible.Code.Path;
                int idx = path.LastIndexOf('-');
                if (idx >= 0 && idx < path.Length - 1) metal = path.Substring(idx + 1);
            }
            return metal;
        }

        /// <summary>把当前体素形状包装成未开刃武器物品。</summary>
        public static ItemStack CreateRawWeapon(IWorldAccessor world, ItemStack src, byte[,,] voxels)
        {
            string metal = GetMetal(src);
            if (string.IsNullOrEmpty(metal)) return null;

            Item item = world.GetItem(new AssetLocation("freeforge:" + BilletPrefix + metal));
            if (item == null) item = world.GetItem(new AssetLocation("freeforge:" + RawWeaponPrefix + metal));
            if (item == null)
            {
                world.Logger.Warning("[freeforge] 找不到物品 freeforge:{0}{1}", BilletPrefix, metal);
                return null;
            }

            ItemStack stack = new ItemStack(item, 1);
            stack.Attributes.SetBytes("voxels", BlockEntityAnvil.serializeVoxels(voxels));

            float temp = src.Collectible.GetTemperature(world, src);
            item.SetTemperature(world, stack, temp, true);

            LastCreated = stack;
            return stack;
        }

        /// <summary>按原版手感交给玩家：能塞进背包就塞，塞不下就掉在地上。</summary>
        public static bool GiveToPlayer(IWorldAccessor world, IPlayer byPlayer, BlockPos pos, ItemStack stack)
        {
            if (byPlayer != null && byPlayer.InventoryManager != null && byPlayer.InventoryManager.TryGiveItemstack(stack, false))
            {
                world.PlaySoundFor(new AssetLocation("sounds/player/collect"), byPlayer, false, 24, 1f);
                return true;
            }
            world.SpawnItemEntity(stack, pos.ToVec3d().Add(0.5, 0.626, 0.5), null);
            return true;
        }

        private static readonly System.Reflection.MethodInfo ClearWorkSpaceMethod =
            AccessTools.Method(typeof(BlockEntityAnvil), "clearWorkSpace");

        public static void ClearAnvil(BlockEntityAnvil be)
        {
            try { ClearWorkSpaceMethod?.Invoke(be, null); } catch { }
            be.MarkDirty(false, null);
            be.Api?.World?.BlockAccessor?.MarkBlockDirty(be.Pos, (IPlayer)null);
        }
    }

    // ---- 记录“这块工件被锤过”，避免把刚放上去的整块锭直接当武器拿走 ----

    [HarmonyPatch(typeof(BlockEntityAnvil), "OnHit")]
    public class PatchAnvilOnHit
    {
        static void Postfix(BlockEntityAnvil __instance)
        {
            if (AnvilFreeforge.IsWeaponAnvil(__instance)) AnvilFreeforge.MarkWorked(__instance);
        }
    }

    [HarmonyPatch(typeof(BlockEntityAnvil), "OnSplit")]
    public class PatchAnvilOnSplit
    {
        static void Postfix(BlockEntityAnvil __instance)
        {
            if (AnvilFreeforge.IsWeaponAnvil(__instance)) AnvilFreeforge.MarkWorked(__instance);
        }
    }

    [HarmonyPatch(typeof(BlockEntityAnvil), "OnUpset")]
    public class PatchAnvilOnUpset
    {
        static void Postfix(BlockEntityAnvil __instance)
        {
            if (AnvilFreeforge.IsWeaponAnvil(__instance)) AnvilFreeforge.MarkWorked(__instance);
        }
    }

    [HarmonyPatch(typeof(BlockEntityAnvil), "TryPut")]
    public class PatchAnvilTryPut
    {
        static void Postfix(BlockEntityAnvil __instance)
        {
            AnvilFreeforge.ResetWorked(__instance);
        }
    }

    // ---- 关掉原版“形状吻合自动完成”，改成取下才判定（只对武器砧） ----

    [HarmonyPatch(typeof(BlockEntityAnvil), "CheckIfFinished")]
    public class PatchAnvilCheckIfFinished
    {
        static bool Prefix(BlockEntityAnvil __instance)
        {
            // 武器砧：不自动完成；普通砧：原版照旧
            return !AnvilFreeforge.IsWeaponAnvil(__instance);
        }
    }

    // ---- 取下工件时转成未开刃武器 ----

    [HarmonyPatch(typeof(BlockEntityAnvil), "TryTake")]
    public class PatchAnvilTryTake
    {
        static bool Prefix(BlockEntityAnvil __instance, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref bool __result)
        {
            __result = false;
            if (!AnvilFreeforge.IsWeaponAnvil(__instance)) return true;
            if (!AnvilFreeforge.WasWorked(__instance)) return true;

            ItemStack workItem = __instance.WorkItemStack;
            if (workItem == null) return true;

            byte[,,] voxels = __instance.Voxels;
            if (voxels == null) return true;

            ItemStack rawWeapon = AnvilFreeforge.CreateRawWeapon(world, workItem, voxels);
            if (rawWeapon == null) return true;

            __result = AnvilFreeforge.GiveToPlayer(world, byPlayer, __instance.Pos, rawWeapon);
            AnvilFreeforge.ClearAnvil(__instance);
            AnvilFreeforge.ResetWorked(__instance);
            return false;
        }
    }
}
