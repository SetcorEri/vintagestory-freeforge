using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Freeforge
{
    /// <summary>
    /// 挥砍动作选择框：列出官方动作组，点一下就写进手上这把武器的属性。
    /// 布局照抄命名框的写法：根用 AutosizedMainDialog，背景另开一份 bounds。
    /// </summary>
    public class GuiDialogSwingPick : GuiDialog
    {
        private readonly Action<string> onPick;

        public override string ToggleKeyCombinationCode => null;

        public GuiDialogSwingPick(ICoreClientAPI capi, ItemStack stack, Action<string> onPick) : base(capi)
        {
            this.onPick = onPick;
            string current = SwingAnimationSets.CurrentId(stack);

            ElementBounds bgBounds = ElementStdBounds.DialogBackground()
                .WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);

            GuiComposer compo = capi.Gui.CreateCompo("swingpicker", ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
                .AddShadedDialogBG(bgBounds, true, 5, 0.75f)
                .AddDialogTitleBar(Loc.L("ui-anim-title"), OnTitleBarCloseClicked)
                .BeginChildElements(bgBounds);

            compo.AddStaticText(Loc.L("ui-anim-hint"), CairoFont.WhiteSmallText(),
                ElementBounds.Fixed(0, 30, 348, 22));

            int index = 0;
            foreach (SwingAnimationSets.SwingSet set in SwingAnimationSets.All)
            {
                string id = set.Id;
                string label = Loc.L(set.NameKey);
                if (string.Equals(current, id, StringComparison.OrdinalIgnoreCase)) label += Loc.L("ui-anim-current");
                compo.AddButton(label, () => Pick(id), ButtonBounds(index++), EnumButtonStyle.Normal);
            }

            string defaultLabel = Loc.L("swingset-default");
            if (string.Equals(current, SwingAnimationSets.DefaultId, StringComparison.OrdinalIgnoreCase)) defaultLabel += Loc.L("ui-anim-current");
            compo.AddButton(defaultLabel, () => Pick(SwingAnimationSets.DefaultId), ButtonBounds(index++), EnumButtonStyle.Normal);

            compo.AddButton(Loc.L("btn-close"), OnCloseClicked, ButtonBounds(index++), EnumButtonStyle.Normal);

            SingleComposer = compo.EndChildElements().Compose();
        }

        private ElementBounds ButtonBounds(int index)
        {
            return ElementBounds.Fixed((index % 2) * 178, 58 + (index / 2) * 34, 170, 28);
        }

        private bool Pick(string id)
        {
            onPick?.Invoke(id);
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
