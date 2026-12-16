using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Freeforge
{
    /// <summary>
    /// 原版 ItemWorkItem.GetMatchingRecipes 会先把工作件还原成 ingot，
    /// 结果胚料会被当成锭去匹配所有原版刀剑配方、弹出配方选择框并选错成自由锻造。
    /// 这里对胚料只返回武器砧的「敲薄胚料」那一条配方。
    /// </summary>
    [HarmonyPatch(typeof(ItemWorkItem), "GetMatchingRecipes")]
    public class PatchBilletMatchingRecipes
    {
        static bool Prefix(ItemStack stack, ref List<SmithingRecipe> __result)
        {
            if (!ForgeDemo.IsBillet(stack)) return true;
            __result = new List<SmithingRecipe>();
            string metal = AnvilFreeforge.GetMetal(stack);
            string want = "thinbillet-" + metal;
            ICoreAPI api = ForgeDemo.Api;
            if (api == null) return false;
            var recipes = api.GetSmithingRecipes();
            if (recipes != null)
            {
                for (int i = 0; i < recipes.Count; i++)
                {
                    SmithingRecipe r = recipes[i];
                    if (r == null) continue;
                    string cp = r.Code?.Path ?? "";
                    string np = r.Name?.Path ?? "";
                    if (string.Equals(cp, want, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(np, "thinbillet", StringComparison.OrdinalIgnoreCase))
                    {
                        __result.Add(r);
                        break;
                    }
                }
            }
            return false;
        }
    }
    /// <summary>
    /// 烧热的胚料 Shift+右键武器砧时直接放上砧，不走原版 TryPut 的配方选择窗口。
    /// 之前原版会拿胚料去匹配配方，匹配不到就弹出一个空的“选择成品”框卡死流程。
    /// </summary>
    [HarmonyPatch(typeof(BlockEntityAnvil), "OnPlayerInteract")]
    public class PatchAnvilInteractThinBillet
    {
        static bool Prefix(BlockEntityAnvil __instance, IWorldAccessor world, IPlayer byPlayer, ref bool __result)
        {
            if (!AnvilFreeforge.IsWeaponAnvil(__instance)) return true;
            ItemStack held = byPlayer?.InventoryManager?.ActiveHotbarSlot?.Itemstack;
            if (!ForgeDemo.IsBillet(held)) return true;
            bool shift = byPlayer?.Entity?.Controls?.ShiftKey == true;
            // 砧上已有工件且没按 Shift：交给原版 TryTake 把工件取下来
            if (!shift && __instance.WorkItemStack != null) return true;

            __result = true;
            if (world?.Side == EnumAppSide.Server)
            {
                if (!ThinAnvil.PlaceOnAnvil(world, byPlayer, __instance))
                {
                    world.Api?.Logger?.Notification("[freeforge] 敲薄胚料未能放上武器砧（砧上已有工件或体素数据读取失败）");
                }
            }
            return false;
        }
    }

    /// <summary>
    /// 武器砧上的「整体敲薄」配方。
    /// 烧热的胚料右键放上武器砧后，原版铁砧流程会把它当成普通工件放在砧上；
    /// 这里接管锤击：每次命中只把 WorkItemStack 的 ffThinVox 目标厚度往薄里推一步，
    /// 完全不改 Voxels 的体素排列。敲够次数（WeaponBalance.Cfg.thin.hits）后取下即得到变薄的胚料。
    /// </summary>
    public static class ThinAnvil
    {
        public const string BaseAttr = "ffThinBaseVox";
        public const string HitsAttr = "ffThinHits";
        public const string ActiveAttr = "ffThinActive";

        private static readonly FieldInfo WorkItemField =
            AccessTools.Field(typeof(BlockEntityAnvil), "workItemStack");
        private static readonly FieldInfo RotationField =
            AccessTools.Field(typeof(BlockEntityAnvil), "rotation");

        /// <summary>把胚料直接放上武器砧：保留体素、温度、敲击进度，只补一个敲薄标记。</summary>
        public static bool PlaceOnAnvil(IWorldAccessor world, IPlayer byPlayer, BlockEntityAnvil be)
        {
            if (world == null || world.Side != EnumAppSide.Server) return false;
            if (be == null || byPlayer?.InventoryManager == null) return false;
            if (be.WorkItemStack != null) return false;

            ItemSlot slot = byPlayer.InventoryManager.ActiveHotbarSlot;
            ItemStack held = slot?.Itemstack;
            if (held == null || !ForgeDemo.IsBillet(held)) return false;
            try
            {
                byte[] data = held.Attributes?.GetBytes("voxels");
                if (data == null || data.Length == 0) return false;

                byte[,,] vox = BlockEntityAnvil.deserializeVoxels(data);
                if (vox == null) return false;
                if (vox.GetLength(0) <= 16 && vox.GetLength(2) <= 16)
                    vox = AnvilLong.Widen(vox);

                ItemStack ws = held.Clone();
                ws.StackSize = 1;
                if (ws.Attributes == null) ws.Attributes = new Vintagestory.API.Datastructures.TreeAttribute();
                ws.Attributes.RemoveAttribute("selectedRecipeId");
                ws.Attributes.RemoveAttribute("rotation");
                ws.Attributes.SetBool(ActiveAttr, true);

                be.Voxels = vox;
                SmithingRecipe rec = FindPlacementRecipe(world.Api, AnvilFreeforge.GetMetal(held));
                be.SelectedRecipeId = rec?.RecipeId ?? -1;

                WorkItemField?.SetValue(be, ws);
                RotationField?.SetValue(be, 0);

                slot.TakeOut(1);
                slot.MarkDirty();
                AnvilFreeforge.ResetWorked(be);
                AnvilLong.RegenBoxes(be);
                be.MarkDirty(false, null);
                world.BlockAccessor?.MarkBlockDirty(be.Pos, (IPlayer)null);
                return true;
            }
            catch (Exception e)
            {
                world.Api?.Logger?.Warning("[freeforge] 放置敲薄胚料失败: {0}", e.Message);
                return false;
            }
        }

        /// <summary>优先找敲薄配方；没有就用任意武器砧配方占位，敲薄标记由工件属性控制。</summary>
        private static SmithingRecipe FindPlacementRecipe(ICoreAPI api, string metal)
        {
            var recipes = api?.GetSmithingRecipes();
            if (recipes == null) return null;
            string want = "thinbillet-" + metal;
            SmithingRecipe fallback = null;
            for (int i = 0; i < recipes.Count; i++)
            {
                SmithingRecipe r = recipes[i];
                if (r == null) continue;
                string cp = r.Code?.Path ?? "";
                string np = r.Name?.Path ?? "";
                if (string.Equals(cp, want, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(np, "thinbillet", StringComparison.OrdinalIgnoreCase))
                    return r;
                if (fallback == null && string.Equals(r.AnvilType, "beakhorn", StringComparison.OrdinalIgnoreCase))
                {
                    string outp = r.Output?.Code?.Path ?? "";
                    if (outp.StartsWith("workitem-billet", StringComparison.OrdinalIgnoreCase))
                        fallback = r;
                }
            }
            if (fallback == null)
            {
                for (int i = 0; i < recipes.Count; i++)
                {
                    if (recipes[i] != null) return recipes[i];
                }
            }
            return fallback;
        }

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

        /// <summary>锤击一次：只推进厚度，不碰体素。</summary>
        public static void Strike(BlockEntityAnvil be)
        {
            if (be == null) return;
            if (be.Api?.Side != EnumAppSide.Server) return;

            ItemStack ws = be.WorkItemStack;
            if (ws?.Attributes == null) return;

            // 有未锻打的弯折记录时，锤击先推进弯折（每段敲满 N 下才生效），不顺便敲薄
            if (WeaponBends.Strike(be)) return;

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

        /// <summary>从砧上取下：保留完整属性树，只清理本次敲薄的临时进度字段。</summary>
        public static bool TryTake(IWorldAccessor world, IPlayer byPlayer, BlockEntityAnvil be)
        {
            if (be == null) return false;
            ItemStack ws = be.WorkItemStack;
            if (ws == null) return false;

            ItemStack outStack = ws.Clone();
            if (outStack?.Attributes != null)
            {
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