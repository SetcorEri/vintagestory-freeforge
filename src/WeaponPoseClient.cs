/// <summary>客户端摆位逻辑：把服务端算好的位姿应用到手/方块上。</summary>

using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Freeforge;

public static class WeaponPoseClient
{
	private static GuiDialogWeaponPose dialog;

	public static void Hook(ICoreClientAPI capi)
	{
		//IL_001f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0029: Expected Obj, but got Unknown
		capi.Event.MouseDown += (MouseEvent e) =>
		{
			OnMouseDown(capi, e);
		};
		capi.Input.RegisterHotKey("freeforgepose", Loc.L("hotkey-pose"), (GlKeys)98, (HotkeyType)2, false, false, false);
		capi.Input.SetHotKeyHandler("freeforgepose", (ActionConsumable<KeyCombination>)((KeyCombination key) =>
		{
			OpenForLooking(capi);
			return true;
		}));
	}

	private static void OnMouseDown(ICoreClientAPI capi, MouseEvent e)
	{
		//IL_0001: Unknown result type (might be due to invalid IL or missing references)
		//IL_0007: Invalid comparison between Unknown and I4
		if ((int)e.Button == 2 && (e.Modifiers & 1) != 0 && OpenForLooking(capi))
		{
			e.Handled = true;
		}
	}

	/// <summary>按玩家当前瞄着的东西决定调哪套姿态。返回 true 表示已经打开了 UI。</summary>
	public static bool OpenForLooking(ICoreClientAPI capi)
	{
		IPlayer player = (IPlayer)(object)capi.World.Player;
		if (player == null)
		{
			return false;
		}
		BlockSelection currentBlockSelection = player.CurrentBlockSelection;
		IPlayerInventoryManager inventoryManager = player.InventoryManager;
		ItemSlot val = ((inventoryManager != null) ? inventoryManager.ActiveHotbarSlot : null);
		bool flag = ((val != null) ? val.Itemstack : null) != null && WeaponMeshBuilder.IsForgeItem(val.Itemstack);
		BlockEntity val2 = ((currentBlockSelection == null) ? null : ((IWorldAccessor)capi.World).BlockAccessor.GetBlockEntity(currentBlockSelection.Position));
		WeaponPoseKind? weaponPoseKind = null;
		if (val2 is BlockEntityToolrack)
		{
			weaponPoseKind = WeaponPoseKind.Rack;
		}
		else if (val2 is BlockEntityBookshelf)
		{
			weaponPoseKind = WeaponPoseKind.Shelf;
		}
		else if (val2 is BlockEntityDisplay)
		{
			weaponPoseKind = WeaponPoseKind.Ground;
		}
		if (!weaponPoseKind.HasValue)
		{
			if (flag)
			{
				WeaponPoseKind kind = ((WeaponPose.Cfg.TongPose && WeaponMeshBuilder.IsTonged(capi, val.Itemstack)) ? WeaponPoseKind.Tong : WeaponPoseKind.Hand);
				Open(capi, kind, null, 0);
				return true;
			}
			if (currentBlockSelection == null)
			{
				return false;
			}
			capi.ShowChatMessage("[freeforge] " + Loc.L("ui-cant-adjust", (val2 == null) ? Loc.L("ui-no-be") : ((object)val2).GetType().Name));
			return false;
		}
		capi.ShowChatMessage("[freeforge] " + Loc.L("ui-adjusting", Loc.L("ui-pose-title-" + ((weaponPoseKind.Value == WeaponPoseKind.Rack) ? "rack" : ((weaponPoseKind.Value == WeaponPoseKind.Shelf) ? "shelf" : "ground"))), ((object)val2).GetType().Name));
		Open(capi, weaponPoseKind.Value, currentBlockSelection.Position, currentBlockSelection.SelectionBoxIndex);
		return true;
	}

	private static void Open(ICoreClientAPI capi, WeaponPoseKind kind, BlockPos pos, int selIndex)
	{
		if (dialog != null && ((GuiDialog)dialog).IsOpened())
		{
			((GuiDialog)dialog).TryClose();
		}
		dialog = new GuiDialogWeaponPose(capi, kind, pos, selIndex);
		((GuiDialog)dialog).TryOpen();
	}
}
