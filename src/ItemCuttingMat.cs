using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace Freeforge
{
    /// <summary>
    /// 切割垫：手持右键原版木桌（normal/aged/whitemarble/redmarble/greenmarble 都认）→ 变成切割台。
    /// 切割台空手右键会变回木桌并返还这张垫子。
    /// </summary>
    public class ItemCuttingMat : Item
    {
        public const string MatAttr = "cuttingmat";

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel,
            bool firstEvent, ref EnumHandHandling handling)
        {
            if (blockSel?.Position != null && byEntity?.World?.BlockAccessor != null)
            {
                Block atPos = byEntity.World.BlockAccessor.GetBlock(blockSel.Position);
                string path = atPos?.Code?.Path;
                if (path != null && path.StartsWith("table-"))
                {
                    string type = path.Substring("table-".Length);
                    if (type == "normal" || type == "aged" || type == "whitemarble" || type == "redmarble" || type == "greenmarble")
                    {
                        if (byEntity.World.Side == EnumAppSide.Server)
                        {
                            Block target = byEntity.World.GetBlock(new AssetLocation("freeforge:cuttingtable-" + type));
                            if (target != null)
                            {
                                // 先把桌子里没东西（原版木桌没有方块实体），直接换方块
                                byEntity.World.BlockAccessor.SetBlock(target.Id, blockSel.Position);
                                bool creative = byEntity is EntityPlayer ep
                                    && ep.Player?.WorldData != null
                                    && ep.Player.WorldData.CurrentGameMode == EnumGameMode.Creative;
                                if (!creative)
                                {
                                    slot.TakeOut(1);
                                    slot.MarkDirty();
                                }
                            }
                        }
                        handling = EnumHandHandling.PreventDefault;
                        return;
                    }
                }
            }
            base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling);
        }
    }
}