using System;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.GameContent;

namespace Freeforge
{
    /// <summary>
    /// 刀柄物品：合成出来的是未缠布的裸柄；副手持裸柄、主手持布料按住右键 1.5 秒，
    /// 把裸柄缠成对应布色的裹柄，期间显示游戏内置的白色进度条。
    /// </summary>
    public static class WeaponHandleItems
    {
        /// <summary>
        /// 所有柄物品码的公共前缀：handle-{kind}-{wood}；
        /// 裹柄再加一段 handle-{kind}-wrapped-{wood}-{color}。
        /// </summary>
        public const string HandlePrefix = "handle-";

        /// <summary>裹柄物品码里那一段固定标记。</summary>
        public const string WrappedMark = "wrapped";

        public const float WrapSeconds = 1.5f;

        /// <summary>能缠布的柄种类。长柄/加长柄是整根木杆，没有裹布版本。</summary>
        private static readonly System.Collections.Generic.HashSet<string> wrappableKinds =
            new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase) { "katana" };

        /// <summary>
        /// 拆柄物品码：handle-{kind}-{wood} 或 handle-{kind}-wrapped-{wood}-{color}。
        /// 认不出来返回 false（不是本模组的柄）。
        /// </summary>
        public static bool Parse(ItemStack stack, out string kind, out string wood, out string cloth, out bool wrapped)
        {
            kind = wood = cloth = null;
            wrapped = false;

            string path = stack?.Collectible?.Code?.Path;
            if (string.IsNullOrEmpty(path)) return false;
            if (!path.StartsWith(HandlePrefix, StringComparison.OrdinalIgnoreCase)) return false;

            string[] parts = path.Substring(HandlePrefix.Length).Split('-');
            if (parts.Length < 2 || parts[0].Length == 0 || parts[1].Length == 0) return false;

            kind = parts[0].ToLowerInvariant();
            if (string.Equals(parts[1], WrappedMark, StringComparison.OrdinalIgnoreCase))
            {
                if (parts.Length < 3 || parts[2].Length == 0) return false;
                wrapped = true;
                wood = parts[2];
                cloth = parts.Length >= 4 && parts[3].Length > 0 ? parts[3] : null;
            }
            else
            {
                wood = parts[1];
            }
            return true;
        }

        /// <summary>柄种类（katana / long / long2），不是柄返回 null。</summary>
        public static string KindOf(ItemStack stack)
            => Parse(stack, out string kind, out _, out _, out _) ? kind : null;

        public static string WoodOf(ItemStack stack)
            => Parse(stack, out _, out string wood, out _, out _) ? wood : null;

        public static bool IsUnwrappedHandle(ItemStack stack)
            => Parse(stack, out _, out _, out _, out bool wrapped) && !wrapped;

        public static bool IsHandle(ItemStack stack)
            => stack?.Collectible?.Code != null
               && string.Equals(stack.Collectible.Code.Domain, "freeforge", StringComparison.OrdinalIgnoreCase)
               && Parse(stack, out _, out _, out _, out _);

        /// <summary>裹柄的布色；裸柄/木柄返回 null。</summary>
        public static string ClothOf(ItemStack stack)
            => Parse(stack, out _, out _, out string cloth, out bool wrapped) && wrapped ? cloth : null;

        /// <summary>这种柄能不能缠布：只有登记过裹柄变体的种类可以（现在只有日本刀柄）。</summary>
        public static bool CanWrap(ItemStack stack)
            => IsUnwrappedHandle(stack) && KindOf(stack) is string k && wrappableKinds.Contains(k);

        /// <summary>主手布料物品（原版任意颜色的 cloth）返回布色，否则返回 null。</summary>
        public static string ClothColorOf(ItemStack stack)
        {
            AssetLocation code = stack?.Collectible?.Code;
            if (code == null) return null;
            if (!string.Equals(code.Domain, "game", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(code.Domain, "survival", StringComparison.OrdinalIgnoreCase)) return null;
            if (!code.Path.StartsWith("cloth-", StringComparison.OrdinalIgnoreCase)) return null;
            string color = code.Path.Substring("cloth-".Length);
            if (color.Length == 0 || color.IndexOf('-') >= 0) return null;
            return color;
        }

        public static ItemStack Wrap(ICoreAPI api, ItemStack handle, string clothColor)
        {
            if (api == null || clothColor == null) return null;
            if (!Parse(handle, out string kind, out string wood, out _, out _)) return null;
            if (wood == null || !wrappableKinds.Contains(kind)) return null;
            AssetLocation loc = new AssetLocation("freeforge",
                HandlePrefix + kind + "-" + WrappedMark + "-" + wood + "-" + clothColor);
            Item item = api.World.GetItem(loc);
            return item == null ? null : new ItemStack(item);
        }

        public static bool HasPair(ItemSlot main, EntityAgent byEntity, out string color)
        {
            color = ClothColorOf(main?.Itemstack);
            if (color == null) return false;
            if (byEntity is not EntityPlayer entity || entity.Player is not IPlayer player) return false;
            ItemSlot off = player.InventoryManager?.OffhandHotbarSlot;
            return off != null && CanWrap(off.Itemstack);
        }

        public static bool HasPair(ItemSlot main, EntityAgent byEntity)
        {
            return HasPair(main, byEntity, out _);
        }

        /// <summary>服务端完成缠布：扣 1 份布料，把副手裸柄换成裹柄。</summary>
        public static bool CompleteWrap(ICoreAPI api, ItemSlot main, EntityAgent byEntity, string color)
        {
            if (api == null || color == null) return false;
            if (byEntity is not EntityPlayer entity || entity.Player is not IPlayer player) return false;
            ItemSlot off = player.InventoryManager?.OffhandHotbarSlot;
            if (off == null || !CanWrap(off.Itemstack)) return false;

            ItemStack cloth = main?.Itemstack;
            ItemStack handle = off.Itemstack;
            if (cloth == null || handle == null) return false;

            ItemStack wrapped = Wrap(api, handle, color);
            if (wrapped == null) return false;

            cloth.StackSize--;
            if (cloth.StackSize <= 0) main.Itemstack = null;
            main.MarkDirty();

            if (handle.StackSize <= 1)
            {
                off.Itemstack = wrapped;
            }
            else
            {
                handle.StackSize--;
                if (!player.InventoryManager.TryGiveItemstack(wrapped, true))
                {
                    api.World.SpawnItemEntity(wrapped, player.Entity.Pos.XYZ);
                }
            }
            off.MarkDirty();
            return true;
        }
    }

    /// <summary>客户端内置白色进度条的创建、更新与回收。</summary>
    public static class HandleWrapProgress
    {
        private static IProgressBar bar;

        public static void Begin(ICoreClientAPI capi)
        {
            End(capi);
            if (capi?.ModLoader == null) return;
            ModSystemProgressBar system = capi.ModLoader.GetModSystem<ModSystemProgressBar>(true);
            if (system == null) return;
            bar = system.AddProgressbar();
            if (bar != null) bar.Progress = 0f;
        }

        public static void Set(float progress)
        {
            if (bar == null) return;
            bar.Progress = progress < 0f ? 0f : (progress > 1f ? 1f : progress);
        }

        public static void End(ICoreClientAPI capi)
        {
            if (bar == null) return;
            if (capi?.ModLoader != null)
            {
                ModSystemProgressBar system = capi.ModLoader.GetModSystem<ModSystemProgressBar>(true);
                system?.RemoveProgressbar(bar);
            }
            bar = null;
        }
    }

    [HarmonyPatch(typeof(CollectibleObject), "OnHeldInteractStart")]
    public class PatchHandleWrapInteractStart
    {
        static bool Prefix(CollectibleObject __instance, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel,
            bool firstEvent, ref EnumHandHandling handling)
        {
            if (!firstEvent) return true;
            if (!WeaponHandleItems.HasPair(slot, byEntity)) return true;

            ICoreAPI api = byEntity.World?.Api;
            if (api == null) return true;

            if (api is ICoreClientAPI capi) HandleWrapProgress.Begin(capi);

            handling = EnumHandHandling.PreventDefault;
            return false;
        }
    }

    [HarmonyPatch(typeof(CollectibleObject), "OnHeldInteractStep")]
    public class PatchHandleWrapInteractStep
    {
        static bool Prefix(CollectibleObject __instance, float secondsUsed, ItemSlot slot, EntityAgent byEntity,
            BlockSelection blockSel, EntitySelection entitySel, ref bool __result)
        {
            ICoreAPI api = byEntity?.World?.Api;
            if (api == null) return true;

            if (!WeaponHandleItems.HasPair(slot, byEntity))
            {
                if (api is ICoreClientAPI capi) HandleWrapProgress.End(capi);
                return true;
            }

            float progress = secondsUsed / WeaponHandleItems.WrapSeconds;
            if (api is ICoreClientAPI clientApi) HandleWrapProgress.Set(progress);

            __result = secondsUsed < WeaponHandleItems.WrapSeconds;
            return false;
        }
    }

    [HarmonyPatch(typeof(CollectibleObject), "OnHeldInteractStop")]
    public class PatchHandleWrapInteractStop
    {
        static bool Prefix(CollectibleObject __instance, float secondsUsed, ItemSlot slot, EntityAgent byEntity,
            BlockSelection blockSel, EntitySelection entitySel)
        {
            ICoreAPI api = byEntity?.World?.Api;
            if (api == null) return true;

            if (api is ICoreClientAPI capi) HandleWrapProgress.End(capi);

            if (api.Side == EnumAppSide.Server && secondsUsed >= WeaponHandleItems.WrapSeconds
                && WeaponHandleItems.HasPair(slot, byEntity, out string color))
            {
                WeaponHandleItems.CompleteWrap(api, slot, byEntity, color);
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(CollectibleObject), "OnHeldInteractCancel")]
    public class PatchHandleWrapInteractCancel
    {
        static bool Prefix(CollectibleObject __instance, float secondsUsed, ItemSlot slot, EntityAgent byEntity,
            BlockSelection blockSel, EntitySelection entitySel)
        {
            if (byEntity?.World?.Api is ICoreClientAPI capi) HandleWrapProgress.End(capi);
            return true;
        }
    }
}