using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace Freeforge
{
    /// <summary>
    /// 擦线器：在切割台上对着工件右键 → 完全清除这件工件上已画好的刃线
    /// （还没磨的、磨到一半的、已磨完的刃线一起清掉，外形回到默认的整圈自动收薄），
    /// 正在点但还没提交的那条折线也一并清空。这一步进切割台的撤销栈，Z 可以撤回。
    /// </summary>
    public class ItemEdgeRemover : Item
    {
        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            dsc.AppendLine(Loc.L("itemdesc-edgeremover"));
        }
    }
}