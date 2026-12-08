using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Freeforge
{
    /// <summary>
    /// 胚料（rawweapon-* / workitem-billet-*）的手持、图标、掉落显示接到统一网格链上。
    ///
    /// 原版 <see cref="ItemWorkItem.OnBeforeRender"/> 自己就有一套"体素 → GenMesh → 上传"，
    /// 但它只出方块外观，且网格用物品属性里的 meshRefId 当缓存键，体素一改不刷新。
    /// 这里只在"平滑外观 + 我们自己的胚料"这两个条件同时成立时接管，
    /// 其余情况一律放行原版：方块外观本来就和原版一模一样，没必要抢。
    ///
    /// 胚料不套 forgeSize（它一直是 1:1），也不挪到握点（原版坐标手上才正），
    /// 所以走 <see cref="WeaponMeshBuilder.BilletSize"/> + anchor=false 那条路。
    ///
    /// 砧上的精修界面不走这里，仍是原版那套（保守路线）。
    /// </summary>
    [HarmonyPatch(typeof(ItemWorkItem), "OnBeforeRender")]
    public class PatchBilletRender
    {
        static bool Prefix(ICoreClientAPI capi, ItemStack itemstack, EnumItemRenderTarget target, ref ItemRenderInfo renderinfo)
        {
            try
            {
                if (!WeaponMeshBuilder.IsBillet(itemstack)) return true;
                // 没体素的空壳（还没上砧的锭形）继续交给原版
                if (!itemstack.Attributes.HasAttribute("voxels")) return true;
                // 方块外观结果与原版完全一致，不必接管
                if (WeaponMeshBuilder.ModeOf(itemstack) != WeaponGeometry.ModeSmooth) return true;

                MultiTextureMeshRef meshRef = WeaponMeshBuilder.GetRenderRef(capi, itemstack,
                    WeaponMeshBuilder.VoxelsOf(itemstack), WeaponMeshBuilder.BilletSize, false);
                if (meshRef == null) return true;

                renderinfo.ModelRef = meshRef;
                return false;
            }
            catch (System.Exception e)
            {
                capi.Logger.Warning("[freeforge] 胚料网格生成失败，退回原版: " + e.Message);
                return true;
            }
        }
    }
}
