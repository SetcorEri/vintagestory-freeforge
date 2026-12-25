using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Freeforge
{
    /// <summary>
    /// 钢桩砧（弯折／整形台）功能方块。外观复用原版装饰方块 clutter-stakeblowhorn 的模型与贴图。
    /// 交互（都在服务端改状态，再由 StakeAnvil.Broadcast 同步给客户端）：
    ///   - 空砧 + 主手胚料：右键放上工件
    ///   - 有工件 + Shift + 右键：取回工件
    ///   - 有工件 + 主手锤子：右键旋转（原版铁砧逻辑；平放/侧立 16 向，跳过立在砧上过高的长轴竖直姿态）
    /// 左键的移动/弯折在 StakeHammerPatch（锤子 ItemHammer 的补丁）里处理。
    /// </summary>
    public class BlockForgeStake : Block
    {
        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (blockSel?.Position == null || world?.BlockAccessor == null)
                return base.OnBlockInteractStart(world, byPlayer, blockSel);

            BlockEntityForgeStake be = world.BlockAccessor.GetBlockEntity(blockSel.Position) as BlockEntityForgeStake;
            if (be == null) return base.OnBlockInteractStart(world, byPlayer, blockSel);

            ItemSlot slot = byPlayer?.InventoryManager?.ActiveHotbarSlot;
            ItemStack held = slot?.Itemstack;
            bool shift = byPlayer?.Entity?.Controls?.ShiftKey ?? false;

            if (!be.HasWorkItem)
            {
                if (held != null && ForgeDemo.IsBillet(held))
                {
                    if (world.Side == EnumAppSide.Server)
                    {
                        ItemStack st = held.Clone();
                        slot.TakeOut(1);
                        slot.MarkDirty();

                        be.WorkItemStack = st;
                        be.Slide = 0f;
                        be.SlideZ = 0f;
                        be.Up = 0;
                        be.Yaw = 0;
                        StakeAnvil.Broadcast(be);
                    }
                    return true;
                }
                return base.OnBlockInteractStart(world, byPlayer, blockSel);
            }

            // 有工件：Shift + 右键取回
            if (shift)
            {
                if (world.Side == EnumAppSide.Server)
                {
                    ItemStack st = be.WorkItemStack;
                    be.WorkItemStack = null;
                    be.Slide = 0f;
                    be.SlideZ = 0f;
                    be.Up = 0;
                    be.Yaw = 0;
                    if (st != null) AnvilFreeforge.GiveToPlayer(world, byPlayer, blockSel.Position, st);
                    StakeAnvil.Broadcast(be);
                }
                return true;
            }

            // 有工件 + 锤子：右键旋转（原版铁砧逻辑，但跳过"长轴竖直"的姿态，见 NextUp）
            if (StakeAnvil.IsHammer(held))
            {
                if (world.Side == EnumAppSide.Server)
                {
                    // Yaw 转满一圈后换下一个面朝上；NextUp 跳过工件像根柱子一样立在砧上的过高姿态
                    be.Yaw++;
                    if (be.Yaw >= 4)
                    {
                        be.Yaw = 0;
                        be.Up = NextUp(be.Up);
                    }
                    world.Logger?.Notification("[ffstake] rotate up={0} yaw={1}", be.Up, be.Yaw);
                    StakeAnvil.Broadcast(be);
                }
                return true;
            }

            return false;
        }

        /// <summary>
        /// 右键旋转的下一个"面朝上"：跳过长轴竖直的姿态（Up 2/3 = 工件立在砧上、像柱子一样过高），
        /// 只保留平放(0/1)与侧立(4/5)：0 → 1 → 4 → 5 → 0。
        /// 旧档若已在 2/3，下一次旋转会直接归到 0。
        /// </summary>
        private static int NextUp(int up)
        {
            if (up == 0) return 1;
            if (up == 1) return 4;
            if (up == 4) return 5;
            return 0;
        }
    }
}