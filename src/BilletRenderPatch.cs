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
                // 先把"这一件到底是啥、走没走我们的网格"记下来：每键只打一次。
                // 之前没有任何一条这种日志，等于没法判断模型到底是我们的网格还是原版兜底。
                if (WeaponMeshBuilder.IsBillet(itemstack))
                {
                    byte[,,] vs = WeaponMeshBuilder.VoxelsOf(itemstack);
                    Diag.Log(capi, "billet-seen-" + target,
                        string.Format("{0} target={1} stage={2} mode={3} size={4} voxels={5}",
                            itemstack.Collectible.Code, target, ForgeDemo.GetStage(itemstack),
                            WeaponMeshBuilder.ModeOf(itemstack), WeaponGeometry.SizeOf(itemstack),
                            vs == null ? "null" : vs.GetLength(0) + "x" + vs.GetLength(1) + "x" + vs.GetLength(2)));
                }

                if (!WeaponMeshBuilder.IsBillet(itemstack)) return true;
                // 没体素的空壳（还没上砧的锭形）继续交给原版
                if (!itemstack.Attributes.HasAttribute("voxels"))
                {
                    Diag.Log(capi, "billet-skip-novoxels", "属性里没有 voxels，交给原版");
                    return true;
                }
                // 方块外观只有"装了手柄"才需要接管（要画刀柄）；没装柄的方块胚料与原版一致
                if (WeaponMeshBuilder.ModeOf(itemstack) != WeaponGeometry.ModeSmooth
                    && !HandleGeometry.HasHandle(itemstack))
                {
                    Diag.Log(capi, "billet-skip-mode", "渲染模式是 " + WeaponMeshBuilder.ModeOf(itemstack) + "，交给原版");
                    return true;
                }

                // 缩放跟成品武器同一套：胚料 1:1 只有方块外观才对得上原版，
                // 平滑外观是"淬火后的预览"，尺寸必须和成刀一致，否则拿在手上会突然变大/变小
                float size = WeaponGeometry.SizeOf(itemstack);

                // 手持：和成品武器走完全相同的坐标系（同一个锚点 + 同一份手持变换），
                // 否则平滑胚料会按原版坐标落在手外面飘着
                if (target == EnumItemRenderTarget.HandTp)
                {
                    // 被钳子夹着：原版渲染器会把渲染点换到左手附着点、并用物品属性里的
                    // onTongTransform 覆盖变换，我们这边就不能用锚到握点的那份网格、也不能塞手持变换，
                    // 否则就是"钳子夹着实心工件却飘在钳口外面"
                    if (WeaponPose.Cfg.TongPose && WeaponMeshBuilder.IsTonged(capi, itemstack))
                    {
                        Diag.Log(capi, "billet-tong", "胚料走钳口分支");
                        MultiTextureMeshRef tongRef = WeaponMeshBuilder.GetRenderRef(capi, itemstack,
                            WeaponMeshBuilder.VoxelsOf(itemstack), size, false);
                        if (tongRef == null) return true;
                        renderinfo.ModelRef = tongRef;
                        return false;
                    }

                    Diag.Log(capi, "billet-hand", "胚料走普通手持分支");

                    MultiTextureMeshRef handRef = WeaponMeshBuilder.GetRenderRef(capi, itemstack,
                        WeaponMeshBuilder.VoxelsOf(itemstack), size, true);
                    if (handRef == null) return true;

                    renderinfo.ModelRef = handRef;
                    renderinfo.Transform = ItemForgedWeapon.HandTransform(itemstack);
                    return false;
                }

                MultiTextureMeshRef meshRef = WeaponMeshBuilder.GetRenderRef(capi, itemstack,
                    WeaponMeshBuilder.VoxelsOf(itemstack), size, false);
                if (meshRef == null)
                {
                    Diag.Log(capi, "billet-null-" + target, "我们的网格没建出来，交给原版（会画成标准长方体）");
                    return true;
                }

                Diag.Log(capi, "billet-ok-" + target, "用了我们的网格");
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
