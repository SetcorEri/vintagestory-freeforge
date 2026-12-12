/// <summary>挥砍动作选择对话框。</summary>

using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Freeforge;

public class GuiDialogSwingPick : GuiDialog
{
	private readonly Action<string> onPick;

	public override string ToggleKeyCombinationCode => null;

	public GuiDialogSwingPick(ICoreClientAPI capi, ItemStack stack, Action<string> onPick)
		: base(capi)
	{
		//IL_0148: Unknown result type (might be due to invalid IL or missing references)
		//IL_015f: Expected Obj, but got Unknown
		//IL_01bd: Unknown result type (might be due to invalid IL or missing references)
		//IL_01d4: Expected Obj, but got Unknown
		//IL_01ec: Unknown result type (might be due to invalid IL or missing references)
		//IL_0203: Expected Obj, but got Unknown
		this.onPick = onPick;
		string a = SwingAnimationSets.CurrentId(stack);
		ElementBounds val = ElementStdBounds.DialogBackground().WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);
		GuiComposer val2 = GuiComposerHelpers.AddDialogTitleBar(GuiComposerHelpers.AddShadedDialogBG(capi.Gui.CreateCompo("swingpicker", ElementStdBounds.AutosizedMainDialog.WithAlignment((EnumDialogArea)6)), val, true, 5.0, 0.75f), Loc.L("ui-anim-title"), (Action)OnTitleBarCloseClicked, (CairoFont)null, (ElementBounds)null, (string)null).BeginChildElements(val);
		GuiComposerHelpers.AddStaticText(val2, Loc.L("ui-anim-hint"), CairoFont.WhiteSmallText(), ElementBounds.Fixed(0.0, 30.0, 348.0, 22.0), (string)null);
		int num = 0;
		foreach (SwingAnimationSets.SwingSet item in SwingAnimationSets.All)
		{
			string id = item.Id;
			string text = Loc.L(item.NameKey);
			if (string.Equals(a, id, StringComparison.OrdinalIgnoreCase))
			{
				text += Loc.L("ui-anim-current");
			}
			GuiComposerHelpers.AddButton(val2, text, (ActionConsumable)(() => Pick(id)), ButtonBounds(num++), (EnumButtonStyle)2, (string)null);
		}
		string text2 = Loc.L("swingset-default");
		if (string.Equals(a, "default", StringComparison.OrdinalIgnoreCase))
		{
			text2 += Loc.L("ui-anim-current");
		}
		GuiComposerHelpers.AddButton(val2, text2, (ActionConsumable)(() => Pick("default")), ButtonBounds(num++), (EnumButtonStyle)2, (string)null);
		GuiComposerHelpers.AddButton(val2, Loc.L("btn-close"), (ActionConsumable)OnCloseClicked, ButtonBounds(num++), (EnumButtonStyle)2, (string)null);
		((GuiDialog)this).SingleComposer = val2.EndChildElements().Compose(true);
	}

	private ElementBounds ButtonBounds(int index)
	{
		return ElementBounds.Fixed((double)(index % 2 * 178), (double)(58 + index / 2 * 34), 170.0, 28.0);
	}

	private bool Pick(string id)
	{
		onPick?.Invoke(id);
		((GuiDialog)this).TryClose();
		return true;
	}

	private bool OnCloseClicked()
	{
		((GuiDialog)this).TryClose();
		return true;
	}

	private void OnTitleBarCloseClicked()
	{
		((GuiDialog)this).TryClose();
	}
}
