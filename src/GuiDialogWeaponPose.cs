/// <summary>调整成品武器摆位（挂架、地面、书架上）的对话框。</summary>

using System;
using System.Globalization;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Freeforge;

public class GuiDialogWeaponPose : GuiDialog
{
	private readonly WeaponPoseKind kind;

	private readonly BlockPos pos;

	private readonly int selIndex;

	public override string ToggleKeyCombinationCode => null;

	public GuiDialogWeaponPose(ICoreClientAPI capi, WeaponPoseKind kind, BlockPos pos, int selIndex)
		: base(capi)
	{
		//IL_0229: Unknown result type (might be due to invalid IL or missing references)
		//IL_0257: Expected Obj, but got Unknown
		this.kind = kind;
		this.pos = pos;
		this.selIndex = selIndex;
		ElementBounds val = ElementStdBounds.DialogBackground().WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);
		CairoFont val2 = CairoFont.WhiteSmallText();
		int num = 26;
		GuiComposer val3 = GuiComposerHelpers.AddDialogTitleBar(GuiComposerHelpers.AddShadedDialogBG(capi.Gui.CreateCompo("weaponpose", ElementStdBounds.AutosizedMainDialog.WithAlignment((EnumDialogArea)6)), val, true, 5.0, 0.75f), Title(), (Action)OnTitleBarCloseClicked, (CairoFont)null, (ElementBounds)null, (string)null).BeginChildElements(val);
		GuiComposerHelpers.AddStaticText(val3, Loc.L("ui-pose-hint", 0.05f.ToString("0.##", CultureInfo.InvariantCulture)), val2, ElementBounds.Fixed(0.0, (double)num, 280.0, 20.0), (string)null);
		num += 30;
		if (kind == WeaponPoseKind.Tong)
		{
			GuiComposerHelpers.AddStaticText(val3, Loc.L("ui-pose-tong-hint"), val2, ElementBounds.Fixed(0.0, (double)num, 280.0, 20.0), (string)null);
			num += 30;
		}
		val3 = AddRow(val3, "X", num, 0, val2);
		num += 34;
		val3 = AddRow(val3, "Y", num, 1, val2);
		num += 34;
		val3 = AddRow(val3, "Z", num, 2, val2);
		num += 34;
		if (kind == WeaponPoseKind.Ground || kind == WeaponPoseKind.Hand || kind == WeaponPoseKind.Tong)
		{
			GuiComposerHelpers.AddStaticText(val3, Loc.L("ui-pose-tilt-hint", 5f.ToString("0.##", CultureInfo.InvariantCulture)), val2, ElementBounds.Fixed(0.0, (double)num, 280.0, 20.0), (string)null);
			num += 30;
			val3 = AddRow(val3, "RX", num, 3, val2);
			num += 34;
			val3 = AddRow(val3, "RY", num, 4, val2);
			num += 34;
			val3 = AddRow(val3, "RZ", num, 5, val2);
			num += 34;
		}
		GuiComposerHelpers.AddButton(val3, Loc.L("btn-close"), (ActionConsumable)OnClose, ElementBounds.Fixed(146.0, (double)num, 80.0, 28.0), (EnumButtonStyle)2, (string)null);
		((GuiDialog)this).SingleComposer = val3.EndChildElements().Compose(true);
	}

	private GuiComposer AddRow(GuiComposer compo, string label, int y, int axis, CairoFont font)
	{
		//IL_004f: Unknown result type (might be due to invalid IL or missing references)
		//IL_007d: Expected Obj, but got Unknown
		//IL_0089: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b7: Expected Obj, but got Unknown
		return GuiComposerHelpers.AddButton(GuiComposerHelpers.AddButton(GuiComposerHelpers.AddStaticText(compo, label, font, ElementBounds.Fixed(0.0, (double)(y + 4), 40.0, 26.0), (string)null), "−", (ActionConsumable)(() => Step(axis, -1f)), ElementBounds.Fixed(44.0, (double)y, 38.0, 28.0), (EnumButtonStyle)2, (string)null), "+", (ActionConsumable)(() => Step(axis, 1f)), ElementBounds.Fixed(86.0, (double)y, 38.0, 28.0), (EnumButtonStyle)2, (string)null);
	}

	private string Title()
	{
		return kind switch
		{
			WeaponPoseKind.Rack => Loc.L("ui-pose-title-rack"), 
			WeaponPoseKind.Shelf => Loc.L("ui-pose-title-shelf"), 
			WeaponPoseKind.Ground => Loc.L("ui-pose-title-ground"), 
			WeaponPoseKind.Tong => Loc.L("ui-pose-title-tong"), 
			_ => Loc.L("ui-pose-title-hand"), 
		};
	}

	private bool Step(int axis, float dir)
	{
		object obj;
		if (!(pos == (BlockPos)null))
		{
			obj = WeaponPose.LookedAtWeapon(base.capi);
		}
		else
		{
			IClientPlayer player = base.capi.World.Player;
			if (player == null)
			{
				obj = null;
			}
			else
			{
				IPlayerInventoryManager inventoryManager = ((IPlayer)player).InventoryManager;
				if (inventoryManager == null)
				{
					obj = null;
				}
				else
				{
					ItemSlot activeHotbarSlot = inventoryManager.ActiveHotbarSlot;
					obj = ((activeHotbarSlot != null) ? activeHotbarSlot.Itemstack : null);
				}
			}
		}
		ItemStack val = (ItemStack)obj;
		if (((val != null) ? val.Collectible : null) == null || !WeaponMeshBuilder.IsForgeItem(val))
		{
			return true;
		}
		float num = ((axis >= 3) ? 5f : 0.05f);
		float value = WeaponPose.CurrentValue(val, kind, axis) + num * dir;
		WeaponPose.SetValue(val, kind, axis, value);
		if (kind == WeaponPoseKind.Tong)
		{
			WeaponPose.ApplyTongToAll(base.capi);
			WeaponPose.Save(base.capi);
			if (WeaponPose.Cfg.Debug)
			{
				WeaponPose.PrintValues(base.capi);
			}
			return true;
		}
		base.capi.Network.GetChannel("freeforgeforge").SendPacket<WeaponPoseAdjustMessage>(new WeaponPoseAdjustMessage
		{
			Kind = (int)kind,
			Axis = axis,
			Value = value,
			Bx = (pos?.X ?? 0),
			By = (pos?.Y ?? 0),
			Bz = (pos?.Z ?? 0),
			SelIndex = selIndex
		});
		if (WeaponPose.Cfg.Debug)
		{
			WeaponPose.PrintValues(base.capi);
		}
		return true;
	}

	private bool OnClose()
	{
		((GuiDialog)this).TryClose();
		return true;
	}

	private void OnTitleBarCloseClicked()
	{
		((GuiDialog)this).TryClose();
	}
}
