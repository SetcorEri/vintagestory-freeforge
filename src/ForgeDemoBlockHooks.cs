/// <summary>方块交互钩子：把砧/工作台的右键接到自由锻造流程上。</summary>

using Vintagestory.API.Common;

namespace Freeforge;

public static class ForgeDemoBlockHooks
{
	public static bool TryIntercept(Block block, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref bool result)
	{
		//IL_006a: Unknown result type (might be due to invalid IL or missing references)
		if (((byPlayer != null) ? byPlayer.InventoryManager : null) == null)
		{
			return true;
		}
		ItemSlot activeHotbarSlot = byPlayer.InventoryManager.ActiveHotbarSlot;
		if (!ForgeDemo.IsBillet((activeHotbarSlot != null) ? activeHotbarSlot.Itemstack : null))
		{
			return true;
		}
		if (block == null)
		{
			return true;
		}
		if (!ForgeDemo.IsGrindingWheel(block) && !ForgeDemo.IsWaterBlock(block))
		{
			return true;
		}
		ICoreAPI val = ((world != null) ? world.Api : null);
		if (val == null)
		{
			return true;
		}
		EntityAgent entity = (EntityAgent)(object)byPlayer.Entity;
		if (entity == null)
		{
			return true;
		}
		BlockSelection val2 = blockSel ?? new BlockSelection();
		if (val2.Block == null)
		{
			val2.Block = block;
		}
		result = ForgeDemo.OnInteractStart(val, byPlayer.InventoryManager.ActiveHotbarSlot, entity, val2);
		return !result;
	}
}
