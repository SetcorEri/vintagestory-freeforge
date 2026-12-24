using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Freeforge
{
    /// <summary>
    /// 原版 ItemWorkItem.GetMatchingRecipes 会先把胚料还原成锭去匹配原版刀剑配方。
    /// 这里对胚料只返回武器砧的三条胚料配方：继续锻造（自由锻造）、敲薄胚料、弯折，
    /// 放上武器砧时由原版配方选择窗口让玩家自己挑。
    /// </summary>
    [HarmonyPatch(typeof(ItemWorkItem), "GetMatchingRecipes")]
    public class PatchBilletMatchingRecipes
    {
        /// <summary>胚料可选的配方名（对应 recipe.Name / recipe.Code 前缀），也是窗口里的显示顺序。</summary>
        public static readonly string[] BilletRecipeNames = { "billetforge", "thinbillet", "bendbillet" };

        static bool Prefix(ItemStack stack, ref List<SmithingRecipe> __result)
        {
            if (!ForgeDemo.IsBillet(stack)) return true;
            __result = new List<SmithingRecipe>();
            string metal = AnvilFreeforge.GetMetal(stack);
            ICoreAPI api = ForgeDemo.Api;
            if (api == null) return false;
            var recipes = api.GetSmithingRecipes();
            if (recipes == null) return false;
            for (int n = 0; n < BilletRecipeNames.Length; n++)
            {
                string name = BilletRecipeNames[n];
                SmithingRecipe sameMetal = null;
                SmithingRecipe anyMetal = null;
                for (int i = 0; i < recipes.Count; i++)
                {
                    SmithingRecipe r = recipes[i];
                    if (r == null || !Named(r, name)) continue;
                    if (MetalMatches(r, metal)) { sameMetal = r; break; }
                    if (anyMetal == null) anyMetal = r;
                }
                SmithingRecipe found = sameMetal ?? anyMetal;
                if (found != null) __result.Add(found);
            }
            if (__result.Count == 0)
                api.Logger.Warning("[freeforge] 胚料配方匹配为空（金属 {0}），配方选择窗口会没有选项", metal ?? "?");
            return false;
        }

        /// <summary>
        /// 配方名判定。原版 SmithingRecipe.ToBytes 只同步 Name、不同步 Code，
        /// 客户端收到的配方 Code 恒为 null，所以必须以 Name 为准，Code 只作兜底。
        /// </summary>
        static bool Named(SmithingRecipe r, string name)
        {
            string np = r.Name?.Path ?? "";
            if (np.Length > 0)
                return np.Equals(name, StringComparison.OrdinalIgnoreCase)
                    || np.StartsWith(name + "-", StringComparison.OrdinalIgnoreCase);
            string cp = r.Code?.Path ?? "";
            return cp.Equals(name, StringComparison.OrdinalIgnoreCase)
                || cp.StartsWith(name + "-", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 按金属筛配方。原料与产物的代码都带金属名，而且这两项都会同步到客户端，
        /// 所以用它们判断金属，而不是用没同步的配方 Code。
        /// </summary>
        static bool MetalMatches(SmithingRecipe r, string metal)
        {
            if (string.IsNullOrEmpty(metal)) return true;
            string code = r.Ingredient?.Code?.Path;
            if (string.IsNullOrEmpty(code)) code = r.Output?.Code?.Path;
            if (string.IsNullOrEmpty(code)) return true;
            if (code.EndsWith("*", StringComparison.Ordinal)) return true;   // 通配残留，不区分金属
            int i = code.LastIndexOf('-');
            if (i < 0) return true;
            return code.Substring(i + 1).Equals(metal, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// 原版 ItemWorkItem.TryPlaceOn 会把坯料上一次留下的 selectedRecipeId（或默认 0）抄到砧上，
    /// 若正好撞上某个配方 ID 就不会弹选择窗口。这里改成一个肯定不存在的非负 ID，
    /// 既保证弹窗（取消时原版也能正常把胚料退回来，-1 会让 1003 取消包被忽略）。
    /// </summary>
    [HarmonyPatch(typeof(ItemWorkItem), "TryPlaceOn")]
    public class PatchBilletTryPlaceOnClearRecipe
    {
        static void Postfix(ItemStack stack, BlockEntityAnvil beAnvil)
        {
            if (beAnvil == null || !ForgeDemo.IsBillet(stack)) return;
            int sentinel = 0;
            try
            {
                var recipes = ForgeDemo.Api?.GetSmithingRecipes();
                if (recipes != null)
                {
                    int max = 0;
                    for (int i = 0; i < recipes.Count; i++)
                    {
                        int id = recipes[i]?.RecipeId ?? 0;
                        if (id > max) max = id;
                    }
                    sentinel = max + 1;
                }
            }
            catch (Exception e)
            {
                // 取不到配方表就是拿不到哨兵 id，退回 0（原版行为），但必须留痕，否则"配方窗口不弹"查不出来
                Diag.Log(beAnvil?.Api, "thin-sentinel", "算敲薄哨兵配方 id 失败，退回 0：" + e.Message);
            }
            beAnvil.SelectedRecipeId = sentinel;
        }
    }

    /// <summary>
    /// 空武器砧 + 手持胚料直接右键也当作放上砧（等同 Shift+右键），
    /// 之后同样走原版 TryPut 弹出继续锻造 / 敲薄 / 弯折的配方选择窗口。
    /// 砧上已有工件时不拦，仍按原版右键把工件取下来。
    /// </summary>
    [HarmonyPatch(typeof(BlockEntityAnvil), "OnPlayerInteract")]
    public class PatchAnvilInteractBilletPlace
    {
        private static readonly MethodInfo TryPutMethod =
            AccessTools.Method(typeof(BlockEntityAnvil), "TryPut");

        static bool Prefix(BlockEntityAnvil __instance, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref bool __result)
        {
            if (!AnvilFreeforge.IsWeaponAnvil(__instance)) return true;
            ItemStack held = byPlayer?.InventoryManager?.ActiveHotbarSlot?.Itemstack;
            if (!ForgeDemo.IsBillet(held)) return true;
            bool shift = byPlayer?.Entity?.Controls?.ShiftKey == true;
            if (shift || __instance.WorkItemStack != null) return true;

            __result = false;
            if (TryPutMethod != null)
            {
                try { __result = (bool)TryPutMethod.Invoke(__instance, new object[] { world, byPlayer, blockSel }); }
                catch (Exception e) { world?.Api?.Logger?.Warning("[freeforge] 胚料放上武器砧失败: {0}", e.Message); }
            }
            return false;
        }
    }

    /// <summary>
    /// 武器砧上的「整体敲薄胚料」配方（在配方选择窗口里单独选中才会进入）。
    /// 每次命中只把 WorkItemStack 的 ffThinVox 目标厚度往薄里推一步，
    /// 完全不改 Voxels 的体素排列。敲够次数（WeaponBalance.Cfg.thin.hits）后取下即得到变薄的胚料。
    /// </summary>
    public static class ThinAnvil
    {
        public const string BaseAttr = "ffThinBaseVox";
        public const string HitsAttr = "ffThinHits";
        /// <summary>旧版直接放砧的标记，现在只用于取件时清掉老数据。</summary>
        public const string ActiveAttr = "ffThinActive";

        private static int HitsPerStep
        {
            get
            {
                int h = WeaponBalance.Cfg?.thin?.hitsPerStep ?? 5;
                return h < 1 ? 1 : h;
            }
        }

        private static float StepVox
        {
            get
            {
                float s = WeaponBalance.Cfg?.thin?.stepVox ?? 0.25f;
                return s <= 0f ? 0.25f : s;
            }
        }

        private static float MinThickness
        {
            get
            {
                float minVox = WeaponBalance.Cfg?.thin?.minVox ?? 0.25f;
                return Math.Max(0.05f, minVox);
            }
        }

        /// <summary>从砧上当前体素算原始厚度（占用到的 y 层数），和渲染层 ThinRatio 的基准一致。</summary>
        private static int OriginalThickness(byte[,,] voxels)
        {
            if (voxels == null) return 0;
            int minY = int.MaxValue, maxY = -1;
            int lx = voxels.GetLength(0), ly = voxels.GetLength(1), lz = voxels.GetLength(2);
            for (int x = 0; x < lx; x++)
                for (int y = 0; y < ly; y++)
                    for (int z = 0; z < lz; z++)
                    {
                        if (voxels[x, y, z] == 0) continue;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
            return maxY >= minY ? maxY - minY + 1 : 0;
        }

        /// <summary>锤击一次：只推进厚度，不碰体素；弯折由单独的「弯折」配方接管。</summary>
        public static void Strike(BlockEntityAnvil be)
        {
            if (be == null) return;
            if (be.Api?.Side != EnumAppSide.Server) return;

            ItemStack ws = be.WorkItemStack;
            if (ws?.Attributes == null) return;

            try
            {
                // 基准厚度只在第一次敲时记一次；旧版已经敲薄过的胚料以当前厚度为基准，不会反向变厚
                if (!ws.Attributes.HasAttribute(BaseAttr))
                {
                    int orig = OriginalThickness(be.Voxels);
                    float current = WeaponGeometry.ThinTargetOf(ws);
                    float baseVox = current > 0.01f ? Math.Min(current, orig) : orig;
                    if (baseVox <= 0.01f) return;
                    ws.Attributes.SetFloat(BaseAttr, baseVox);
                    ws.Attributes.SetInt(HitsAttr, 0);
                }

                int hits = ws.Attributes.GetInt(HitsAttr, 0) + 1;
                float baseThick = ws.Attributes.GetFloat(BaseAttr, 0f);
                int per = HitsPerStep;
                int steps = hits / per;                 // 每满 N 下才减薄一档，未满时保持当前厚度
                float cur = baseThick - steps * StepVox;
                float minVox = MinThickness;
                if (cur < minVox) cur = minVox;

                // 还没敲满第一档时不写 ThinAttr，保持原厚
                if (cur < baseThick - 1e-4f)
                    ws.Attributes.SetFloat(WeaponGeometry.ThinAttr, cur);
                ws.Attributes.SetInt(HitsAttr, hits);

                be.Api.Logger.Notification("[freeforge] 敲薄 {0} 下（每 {1} 下减 {2:0.##} 格）：厚度 {3:0.###} 格",
                    hits, per, StepVox, cur);
            }
            catch (Exception e)
            {
                be.Api?.Logger?.Warning("[freeforge] 敲薄失败: {0}", e.Message);
            }
        }

        /// <summary>
        /// 从武器砧上取下胚料（继续锻造 / 敲薄 / 弯折 通用）：保留完整属性树，
        /// 把砧上当前的体素写回去，并清理临时进度字段。
        /// </summary>
        public static bool TryTake(IWorldAccessor world, IPlayer byPlayer, BlockEntityAnvil be)
        {
            if (be == null) return false;
            ItemStack ws = be.WorkItemStack;
            if (ws == null) return false;

            ItemStack outStack = ws.Clone();
            if (outStack?.Attributes != null)
            {
                byte[,,] voxels = be.Voxels;
                if (voxels != null)
                    outStack.Attributes.SetBytes("voxels", BlockEntityAnvil.serializeVoxels(voxels));
                outStack.Attributes.RemoveAttribute("selectedRecipeId");
                outStack.Attributes.RemoveAttribute("rotation");
                outStack.Attributes.RemoveAttribute(ActiveAttr);
                outStack.Attributes.SetString(WeaponGeometry.RenderModeAttr, WeaponGeometry.ModeSmooth);
            }

            AnvilFreeforge.GiveToPlayer(world, byPlayer, be.Pos, outStack);
            AnvilFreeforge.ClearAnvil(be);
            AnvilFreeforge.ResetWorked(be);
            world?.BlockAccessor?.MarkBlockDirty(be.Pos, (IPlayer)null);
            return true;
        }
    }
}