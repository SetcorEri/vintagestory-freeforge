/// <summary>敲薄档位选择对话框（0.75 / 0.5 / 0.25 / 不敲）。</summary>

using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Freeforge;

public class GuiDialogThinPick : GuiDialog
{
	private readonly Action<float> onPick;

	private static readonly float[] Steps = new float[4] { 0.75f, 0.5f, 0.25f, 0f };

	public override string ToggleKeyCombinationCode => null;

	public GuiDialogThinPick(ICoreClientAPI capi, float current, Action<float> onPick)
		: base(capi)
	{
		//IL_01a7: Unknown result type (might be due to invalid IL or missing references)
		//IL_01be: Expected Obj, but got Unknown
		//IL_0168: Unknown result type (might be due to invalid IL or missing references)
		//IL_017f: Expected Obj, but got Unknown
		this.onPick = onPick;
		ElementBounds val = ElementStdBounds.DialogBackground().WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);
		GuiComposer val2 = GuiComposerHelpers.AddDialogTitleBar(GuiComposerHelpers.AddShadedDialogBG(capi.Gui.CreateCompo("thinpicker", ElementStdBounds.AutosizedMainDialog.WithAlignment((EnumDialogArea)6)), val, true, 5.0, 0.75f), Loc.L("ui-thin-title"), (Action)OnTitleBarCloseClicked, (CairoFont)null, (ElementBounds)null, (string)null).BeginChildElements(val);
		GuiComposerHelpers.AddStaticText(val2, Loc.L("ui-thin-hint"), CairoFont.WhiteSmallText(), ElementBounds.Fixed(0.0, 30.0, 348.0, 22.0), (string)null);
		int num = 0;
		float[] steps = Steps;
		foreach (float num2 in steps)
		{
			float value = num2;
			string text = ((value <= 0.001f) ? Loc.L("ui-thin-restore") : Loc.L("ui-thin-step", value.ToString("0.##")));
			if (Math.Abs(current - num2) < 0.001f)
			{
				text += Loc.L("ui-anim-current");
			}
			GuiComposerHelpers.AddButton(val2, text, (ActionConsumable)(() => Pick(value)), ButtonBounds(num++), (EnumButtonStyle)2, (string)null);
		}
		GuiComposerHelpers.AddButton(val2, Loc.L("btn-close"), (ActionConsumable)OnCloseClicked, ButtonBounds(num++), (EnumButtonStyle)2, (string)null);
		((GuiDialog)this).SingleComposer = val2.EndChildElements().Compose(true);
	}

	private ElementBounds ButtonBounds(int index)
	{
		return ElementBounds.Fixed((double)(index % 2 * 178), (double)(58 + index / 2 * 34), 170.0, 28.0);
	}

	private bool Pick(float value)
	{
		onPick?.Invoke(value);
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
