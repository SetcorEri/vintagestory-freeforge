using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Freeforge
{
    /// <summary>
    /// 切割台方块（木桌 + 切割垫）：
    ///   无工件：手持胚料右键放上；空手/Shift 右键 → 返还切割垫（变回木桌）
    ///   有工件：刻刀右键加折线点（左键在保留侧提交）；
    ///           空手或 Shift 右键取回工件；锤子右键旋转（0→1→4→5→0，和钢桩砧同一套）；
    ///           锤子左键拖动移件（CuttingTableHammerPatch + CuttingClientDrag）
    ///   破坏掉落：木桌方块 + 切割垫（有工件时工件也一起掉）
    /// </summary>
    public class BlockCuttingTable : Block
    {
        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (blockSel?.Position == null || byPlayer == null) return base.OnBlockInteractStart(world, byPlayer, blockSel);
            if (!(world.BlockAccessor.GetBlockEntity(blockSel.Position) is BlockEntityCuttingTable be))
                return base.OnBlockInteractStart(world, byPlayer, blockSel);

            ICoreAPI api = world.Api;
            ItemSlot slot = byPlayer.InventoryManager?.ActiveHotbarSlot;
            ItemStack held = slot?.Itemstack;
            bool shift = byPlayer.Entity?.Controls?.ShiftKey ?? false;
            bool handled = false;

            if (!be.HasWorkItem)
            {
                if (held != null && WeaponMeshBuilder.IsBillet(held))
                {
                    if (world.Side == EnumAppSide.Server)
                        CuttingTable.ServerPlace(byPlayer as IServerPlayer, be, slot, held);
                    handled = true;
                }
                else if (held == null || shift)
                {
                    if (world.Side == EnumAppSide.Server)
                        CuttingTable.ServerRemoveMat(byPlayer as IServerPlayer, this, be);
                    handled = true;
                }
            }
            else
            {
                if (CuttingTable.IsKnife(held))
                {
                    if (world.Side == EnumAppSide.Client && api is ICoreClientAPI capi)
                        CuttingTable.ClientAddPoint(capi, be, blockSel.Position);
                    handled = true;
                }
                else if (CuttingTable.IsEdgeRemover(held))
                {
                    if (world.Side == EnumAppSide.Server)
                        CuttingTable.ServerClearEdges(byPlayer as IServerPlayer, be);
                    handled = true;
                }
                else if (StakeAnvil.IsHammer(held) && !shift)
                {
                    if (world.Side == EnumAppSide.Server)
                    {
                        // 刻刀在划线途中转工件/翻面会把折线坐标弄乱，先拦一下
                        if (be.Pts != null && be.Pts.Length > 0)
                            ForgeDemo.Tell(byPlayer, Loc.L("err-cuttable-busy-line"));
                        else
                            CuttingTable.ServerRotate(be);
                    }
                    handled = true;
                }
                else if (held == null || shift)
                {
                    if (world.Side == EnumAppSide.Server)
                        CuttingTable.ServerTake(byPlayer as IServerPlayer, be);
                    handled = true;
                }
            }

            if (handled) return true;
            return base.OnBlockInteractStart(world, byPlayer, blockSel);
        }

        public override ItemStack[] GetDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1f)
        {
            var list = new List<ItemStack>();
            string type = Variant != null && Variant.ContainsKey("type") ? Variant["type"] : "normal";
            Block table = world.GetBlock(new AssetLocation("game:table-" + type));
            if (table == null) table = world.GetBlock(new AssetLocation("game:table-normal"));
            if (table != null) list.Add(new ItemStack(table, 1));

            Item mat = world.GetItem(new AssetLocation("freeforge:cuttingmat"));
            if (mat != null) list.Add(new ItemStack(mat, 1));

            if (world.BlockAccessor.GetBlockEntity(pos) is BlockEntityCuttingTable be && be.WorkItemStack != null)
                list.Add(be.WorkItemStack);

            return list.ToArray();
        }

        /// <summary>告诉玩家这个切割台是哪种木桌变的（提示用）。</summary>
        public string TableType => Variant != null && Variant.ContainsKey("type") ? Variant["type"] : "normal";
    }
}