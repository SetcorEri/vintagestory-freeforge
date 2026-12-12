/// <summary>给成品武器命名/改名的对话框。</summary>

using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Freeforge;

public class GuiDialogWeaponName : GuiDialog
{
	private readonly Action<string> onConfirm;

	private string typed = "";

	public override string ToggleKeyCombinationCode => null;

	public GuiDialogWeaponName(ICoreClientAPI capi, string initial, Action<string> onConfirm)
		: base(capi)
	{
		//IL_0135: Unknown result type (might be due to invalid IL or missing references)
		//IL_016a: Expected Obj, but got Unknown
		//IL_0180: Unknown result type (might be due to invalid IL or missing references)
		//IL_01b5: Expected Obj, but got Unknown
		this.onConfirm = onConfirm;
		typed = initial ?? "";
		ElementBounds val = ElementStdBounds.DialogBackground().WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);
		((GuiDialog)this).SingleComposer = GuiComposerHelpers.AddButton(GuiComposerHelpers.AddButton(GuiComposerHelpers.AddTextInput(GuiComposerHelpers.AddStaticText(GuiComposerHelpers.AddDialogTitleBar(GuiComposerHelpers.AddShadedDialogBG(capi.Gui.CreateCompo("weaponnamer", ElementStdBounds.AutosizedMainDialog.WithAlignment((EnumDialogArea)6)), val, true, 5.0, 0.75f), Loc.L("ui-name-title"), (Action)OnTitleBarCloseClicked, (CairoFont)null, (ElementBounds)null, (string)null).BeginChildElements(val), Loc.L("ui-name-hint"), CairoFont.WhiteSmallText(), ElementBounds.Fixed(0.0, 30.0, 340.0, 20.0), (string)null), ElementBounds.Fixed(0.0, 56.0, 340.0, 30.0), (Action<string>)OnTextChanged, CairoFont.TextInput(), "nameField"), Loc.L("btn-ok"), (ActionConsumable)OnOkClicked, ElementBounds.Fixed(0.0, 94.0, 90.0, 28.0), (EnumButtonStyle)2, (string)null), Loc.L("btn-cancel"), (ActionConsumable)OnCancelClicked, ElementBounds.Fixed(96.0, 94.0, 90.0, 28.0), (EnumButtonStyle)2, (string)null).EndChildElements().Compose(true);
		GuiElementTextInput textInput = GuiComposerHelpers.GetTextInput(((GuiDialog)this).SingleComposer, "nameField");
		if (textInput != null)
		{
			textInput.SetPlaceHolderText(Loc.L("ui-name-placeholder"));
		}
	}

	private void OnTextChanged(string text)
	{
		typed = text ?? "";
	}

	private bool OnOkClicked()
	{
		string text = (typed ?? "").Trim();
		if (text.Length == 0)
		{
			return false;
		}
		if (text.Length > 24)
		{
			text = text.Substring(0, 24);
		}
		onConfirm?.Invoke(text);
		((GuiDialog)this).TryClose();
		return true;
	}

	private bool OnCancelClicked()
	{
		((GuiDialog)this).TryClose();
		return true;
	}

	private void OnTitleBarCloseClicked()
	{
		((GuiDialog)this).TryClose();
	}

	public override void OnGuiClosed()
	{
		((GuiDialog)this).OnGuiClosed();
	}
}
