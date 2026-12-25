using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;

namespace Freeforge
{
    /// <summary>
    /// 刻刀：在切割台上给工件划线。
    ///   右键 = 在工件上点一个折线端点（连续多点成弧线，参考绘图软件的柳叶刀/多边形套索）
    ///   左键 = 在要保留的那一侧点一下，提交整条折线开始修型（之后去砂轮按住右键磨掉）
    ///   撤销 = 客户端注册的快捷键（默认 Z，按键注册在 CoreModSystem）
    /// </summary>
    public class ItemCarvingKnife : Item
    {
        public override void OnHeldAttackStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel,
            ref EnumHandHandling handling)
        {
            if (byEntity?.World?.Side == EnumAppSide.Client && byEntity is EntityPlayer ep)
            {
                ICoreClientAPI capi = byEntity.World.Api as ICoreClientAPI;
                if (capi != null && CuttingTable.TryCommitFromSelection(capi, ep, out _))
                {
                    handling = EnumHandHandling.PreventDefault;
                    return;
                }
            }
            base.OnHeldAttackStart(slot, byEntity, blockSel, entitySel, ref handling);
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            dsc.AppendLine(Loc.L("itemdesc-carvingknife"));
        }
    }
}