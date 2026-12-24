using System;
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

        /// <summary>
        /// 配方自身的标识名。原版 SmithingRecipe.ToBytes 只同步 Name，不同步 Code，
        /// 所以客户端拿到的配方 Code 恒为 null；判断配方必须 Name 优先，Code 只作兜底。
        /// </summary>
        public static string RecipeNameOf(SmithingRecipe recipe)
        {
            if (recipe == null) return "";
            string name = recipe.Name?.Path;
            if (!string.IsNullOrEmpty(name)) return name;
            return recipe.Code?.Path ?? "";
        }

        /// <summary>
        /// 当前工件选中的是不是「自由锻造」那条配方。
        /// 判据是配方输出指向本 mod 的胚料（freeforge:workitem-billet-*），
        /// 这样玩家在原版剑刃配方上仍走原版流程，互不干扰。
        /// </summary>
        public static bool IsFreeRecipe(BlockEntityAnvil be)
        {
            if (be == null) return false;
            try
            {
                SmithingRecipe recipe = be.SelectedRecipe;
                AssetLocation outCode = recipe?.Output?.Code;
                if (outCode == null
                    || outCode.Domain != "freeforge"
                    || !outCode.Path.StartsWith(BilletPrefix))
                    return false;
                // 敲薄 / 弯折配方同样产出胚料，但它们是另外两条配方，不能按自由锻造成型处理
                string name = RecipeNameOf(recipe);
                if (name.StartsWith("thinbillet", System.StringComparison.OrdinalIgnoreCase)) return false;
                if (name.StartsWith("bendbillet", System.StringComparison.OrdinalIgnoreCase)) return false;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>选中的是不是武器砧上的「整体敲薄」配方。</summary>
        public static bool IsThinRecipe(BlockEntityAnvil be)
        {
            if (be == null) return false;
            try
            {
                return be.SelectedRecipe != null
                    && RecipeNameOf(be.SelectedRecipe).StartsWith("thinbillet", System.StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>选中的是不是武器砧上的「弯折胚料」配方。</summary>
        public static bool IsBendRecipe(BlockEntityAnvil be)
        {
            if (be == null) return false;
            try
            {
                return be.SelectedRecipe != null
                    && RecipeNameOf(be.SelectedRecipe).StartsWith("bendbillet", System.StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 重画砧上网格时，若选中的是自由锻造配方就不画配方的绿/红线框
        /// （自由锻造没有形状要求，画出来只会误导）。
        /// </summary>
        public static bool SuppressOutline;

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
                try { variant.TryGetValue("metal", out metal); }
                catch (Exception e) { Diag.Log("variant-metal", "读变体 metal 失败，退回按代码解析：" + e.Message); }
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
            // 从武器砧上取下来的那一刻就是平滑外观：方块外观表达不了锻出来的斜面和之后要敲的刃口，
            // 先切成平滑，玩家后面画刃线、敲薄都能立刻看到效果，不用再记指令
            stack.Attributes.SetString(WeaponGeometry.RenderModeAttr, WeaponGeometry.ModeSmooth);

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
            try { ClearWorkSpaceMethod?.Invoke(be, null); }
            catch (Exception e) { Diag.Log(be?.Api, "anvil-clearworkspace", "反射调 clearWorkSpace 失败：" + e.Message); }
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
            if (!AnvilFreeforge.IsWeaponAnvil(__instance)) return;
            // 记一条工件厚度层，用来核对"贴底层 1 层薄件敲不动"这类问题
            AnvilLong.DiagLayers(__instance);
            // 胚料放回武器砧（任意一条胚料配方）都按平滑外观渲染
            if (ForgeDemo.IsBillet(__instance.WorkItemStack))
            {
                __instance.WorkItemStack?.Attributes?.SetBool(ThinAnvil.ActiveAttr, true);
            }
        }
    }

    // ---- 关掉原版“形状吻合自动完成”：只对自由锻造配方，原版配方照旧 ----

    [HarmonyPatch(typeof(BlockEntityAnvil), "CheckIfFinished")]
    public class PatchAnvilCheckIfFinished
    {
        static bool Prefix(BlockEntityAnvil __instance)
        {
            if (!AnvilFreeforge.IsWeaponAnvil(__instance)) return true;
            // 自由锻造 / 敲薄 / 弯折配方都不自动完成，取下来才产出胚料
            return !AnvilFreeforge.IsFreeRecipe(__instance)
                && !AnvilFreeforge.IsThinRecipe(__instance)
                && !AnvilFreeforge.IsBendRecipe(__instance);
        }
    }

    // ---- 自由锻造时不画配方的绿/红线框（配方只是入口，不约束形状） ----

    [HarmonyPatch(typeof(BlockEntityAnvil), "RegenMeshAndSelectionBoxes")]
    public class PatchAnvilOutlineSuppress
    {
        static void Prefix(BlockEntityAnvil __instance)
        {
            AnvilFreeforge.SuppressOutline = AnvilFreeforge.IsFreeRecipe(__instance)
                || AnvilFreeforge.IsThinRecipe(__instance)
                || AnvilFreeforge.IsBendRecipe(__instance);
        }

        static void Postfix()
        {
            AnvilFreeforge.SuppressOutline = false;
        }
    }

    // ---- 取下工件时转成未开刃武器（只在自由锻造配方下） ----

    [HarmonyPatch(typeof(BlockEntityAnvil), "TryTake")]
    public class PatchAnvilTryTake
    {
        static bool Prefix(BlockEntityAnvil __instance, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref bool __result)
        {
            __result = false;
            if (!AnvilFreeforge.IsWeaponAnvil(__instance)) return true;
            // 胚料放回武器砧（继续锻造 / 敲薄 / 弯折）：取下时保留整棵属性树，只把当前体素写回去
            bool billetMode = ForgeDemo.IsBillet(__instance.WorkItemStack)
                && (AnvilFreeforge.IsFreeRecipe(__instance)
                    || AnvilFreeforge.IsThinRecipe(__instance)
                    || AnvilFreeforge.IsBendRecipe(__instance));
            if (billetMode || AnvilFreeforge.IsThinRecipe(__instance) || AnvilFreeforge.IsBendRecipe(__instance))
            {
                __result = ThinAnvil.TryTake(world, byPlayer, __instance);
                return false;
            }
            if (!AnvilFreeforge.IsFreeRecipe(__instance)) return true;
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
