using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Freeforge
{
    /// <summary>
    /// 整体敲薄选择框：在武器砧上把整块料按档位压薄，刃口才会有"薄铁皮"的观感。
    /// 布局照抄动作选择框：根用 AutosizedMainDialog，背景另开一份 bounds（两者不能是同一个实例）。
    /// </summary>
    public class GuiDialogThinPick : GuiDialog
    {
        private readonly Action<float> onPick;

        public override string ToggleKeyCombinationCode => null;

        private static readonly float[] Steps = { 0.75f, 0.5f, 0.25f, 0f };

        public GuiDialogThinPick(ICoreClientAPI capi, float current, Action<float> onPick) : base(capi)
        {
            this.onPick = onPick;

            ElementBounds bgBounds = ElementStdBounds.DialogBackground()
                .WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);

            GuiComposer compo = capi.Gui.CreateCompo("thinpicker", ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
                .AddShadedDialogBG(bgBounds, true, 5, 0.75f)
                .AddDialogTitleBar(Loc.L("ui-thin-title"), OnTitleBarCloseClicked)
                .BeginChildElements(bgBounds);

            compo.AddStaticText(Loc.L("ui-thin-hint"), CairoFont.WhiteSmallText(),
                ElementBounds.Fixed(0, 30, 348, 22));

            int index = 0;
            foreach (float step in Steps)
            {
                float value = step;
                string label = value <= 0.001f
                    ? Loc.L("ui-thin-restore")
                    : Loc.L("ui-thin-step", value.ToString("0.##"));
                if (Math.Abs(current - step) < 0.001f) label += Loc.L("ui-anim-current");
                compo.AddButton(label, () => Pick(value), ButtonBounds(index++), EnumButtonStyle.Normal);
            }

            compo.AddButton(Loc.L("btn-close"), OnCloseClicked, ButtonBounds(index++), EnumButtonStyle.Normal);

            SingleComposer = compo.EndChildElements().Compose();
        }

        private ElementBounds ButtonBounds(int index)
        {
            return ElementBounds.Fixed((index % 2) * 178, 58 + (index / 2) * 34, 170, 28);
        }

        private bool Pick(float value)
        {
            onPick?.Invoke(value);
            TryClose();
            return true;
        }

        private bool OnCloseClicked()
        {
            TryClose();
            return true;
        }

        private void OnTitleBarCloseClicked()
        {
            TryClose();
        }
    }
}
