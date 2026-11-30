using System;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace Freeforge
{
    /// <summary>客户端把玩家输入的名字发给服务端，由服务端写进胚料。</summary>
    [ProtoContract]
    public class WeaponNameMessage : INetworkMessage
    {
        [ProtoMember(1)]
        public string Name { get; set; }
    }

    public class ForgeDemoClientMod : ModSystem
    {
        public override void StartClientSide(ICoreClientAPI api)
        {
            ForgeDemo.Api = api;
            ItemForgedWeapon.ClientApi = api;
            api.Network.RegisterChannel(ForgeDemo.ChannelName)
                .RegisterMessageType(typeof(WeaponNameMessage))
                .RegisterMessageType(typeof(WeaponPoseMessage))
                .RegisterMessageType(typeof(WeaponPoseAdjustMessage))
                .SetMessageHandler<WeaponPoseMessage>(msg => WeaponPose.OnMessage(api, msg));

            WeaponPose.Load(api);
            api.Event.LevelFinalize += () =>
            {
                // 每次进世界都重新读默认值并把物品模板上的摆放变换拍成单位变换
                WeaponPose.Load(api);
                WeaponPose.Apply(api);
            };
            WeaponPoseClient.Hook(api);
        }
    }

    public static class ForgeDemoClient
    {
        private static GuiDialogWeaponName currentDialog;

        public static void OpenNamingDialog(ICoreClientAPI capi, string initial)
        {
            if (currentDialog != null && currentDialog.IsOpened()) return;

            currentDialog = new GuiDialogWeaponName(capi, initial, name =>
            {
                capi.Network.GetChannel(ForgeDemo.ChannelName)
                    .SendPacket(new WeaponNameMessage { Name = name });
            });
            currentDialog.TryOpen();
        }
    }

    /// <summary>武器命名输入框：原版风格的小对话框，一个输入框加确定/取消。</summary>
    public class GuiDialogWeaponName : GuiDialog
    {
        private readonly Action<string> onConfirm;
        private string typed = "";

        public override string ToggleKeyCombinationCode => null;

        public GuiDialogWeaponName(ICoreClientAPI capi, string initial, Action<string> onConfirm) : base(capi)
        {
            this.onConfirm = onConfirm;
            this.typed = initial ?? "";

            // 按原版 GuiDialogConfirm 的写法：根用 AutosizedMainDialog，背景另开一份 bounds，
            // 两者不能是同一个 ElementBounds 实例，否则 Compose 时判定“自己包含自己”直接崩。
            ElementBounds bgBounds = ElementStdBounds.DialogBackground()
                .WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);

            SingleComposer = capi.Gui.CreateCompo("weaponnamer", ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
                .AddShadedDialogBG(bgBounds, true, 5, 0.75f)
                .AddDialogTitleBar(Loc.L("ui-name-title"), OnTitleBarCloseClicked)
                .BeginChildElements(bgBounds)
                .AddStaticText(Loc.L("ui-name-hint"), CairoFont.WhiteSmallText(), ElementBounds.Fixed(0, 30, 340, 20))
                .AddTextInput(ElementBounds.Fixed(0, 56, 340, 30), OnTextChanged, CairoFont.TextInput(), "nameField")
                .AddButton(Loc.L("btn-ok"), OnOkClicked, ElementBounds.Fixed(0, 94, 90, 28), EnumButtonStyle.Normal)
                .AddButton(Loc.L("btn-cancel"), OnCancelClicked, ElementBounds.Fixed(96, 94, 90, 28), EnumButtonStyle.Normal)
                .EndChildElements()
                .Compose();

            SingleComposer.GetTextInput("nameField")?.SetPlaceHolderText(Loc.L("ui-name-placeholder"));
        }

        private void OnTextChanged(string text)
        {
            typed = text ?? "";
        }

        private bool OnOkClicked()
        {
            string name = (typed ?? "").Trim();
            if (name.Length == 0) return false;
            if (name.Length > 24) name = name.Substring(0, 24);

            onConfirm?.Invoke(name);
            TryClose();
            return true;
        }

        private bool OnCancelClicked()
        {
            TryClose();
            return true;
        }

        private void OnTitleBarCloseClicked()
        {
            TryClose();
        }

        public override void OnGuiClosed()
        {
            base.OnGuiClosed();
        }
    }
}
