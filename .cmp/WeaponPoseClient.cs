using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Freeforge
{
    /// <summary>
    /// 姿态微调对话框：XYZ 各两个按钮（±0.05），不显示具体数字，数值用 /freeforge debug 看。
    /// 每次按键都发给服务端，只写“这一把武器”的属性，所以不会波及别的武器或原版物品。
    /// 唤出方式：对着目标按 P；或 ctrl+右键；或 /freeforge ui。
    /// </summary>
    public class GuiDialogWeaponPose : GuiDialog
    {
        private readonly WeaponPoseKind kind;
        private readonly BlockPos pos;
        private readonly int selIndex;

        public override string ToggleKeyCombinationCode => null;

        public GuiDialogWeaponPose(ICoreClientAPI capi, WeaponPoseKind kind, BlockPos pos, int selIndex) : base(capi)
        {
            this.kind = kind;
            this.pos = pos;
            this.selIndex = selIndex;

            ElementBounds bgBounds = ElementStdBounds.DialogBackground()
                .WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);

            CairoFont font = CairoFont.WhiteSmallText();

            SingleComposer = capi.Gui.CreateCompo("weaponpose", ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
                .AddShadedDialogBG(bgBounds, true, 5, 0.75f)
                .AddDialogTitleBar(Title(), OnTitleBarCloseClicked)
                .BeginChildElements(bgBounds)
                .AddStaticText(Loc.L("ui-pose-hint", WeaponPose.Step.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)), font, ElementBounds.Fixed(0, 26, 280, 20))
                .AddStaticText("X", font, ElementBounds.Fixed(0, 58, 22, 26))
                .AddButton("−", () => Step(0, -1f), ElementBounds.Fixed(26, 54, 38, 28), EnumButtonStyle.Normal)
                .AddButton("+", () => Step(0, 1f), ElementBounds.Fixed(68, 54, 38, 28), EnumButtonStyle.Normal)
                .AddStaticText("Y", font, ElementBounds.Fixed(120, 58, 22, 26))
                .AddButton("−", () => Step(1, -1f), ElementBounds.Fixed(146, 54, 38, 28), EnumButtonStyle.Normal)
                .AddButton("+", () => Step(1, 1f), ElementBounds.Fixed(188, 54, 38, 28), EnumButtonStyle.Normal)
                .AddStaticText("Z", font, ElementBounds.Fixed(0, 94, 22, 26))
                .AddButton("−", () => Step(2, -1f), ElementBounds.Fixed(26, 90, 38, 28), EnumButtonStyle.Normal)
                .AddButton("+", () => Step(2, 1f), ElementBounds.Fixed(68, 90, 38, 28), EnumButtonStyle.Normal)
                .AddButton(Loc.L("btn-close"), OnClose, ElementBounds.Fixed(146, 90, 80, 28), EnumButtonStyle.Normal)
                .EndChildElements()
                .Compose();
        }

        private string Title()
        {
            switch (kind)
            {
                case WeaponPoseKind.Rack: return Loc.L("ui-pose-title-rack");
                case WeaponPoseKind.Shelf: return Loc.L("ui-pose-title-shelf");
                case WeaponPoseKind.Ground: return Loc.L("ui-pose-title-ground");
                default: return Loc.L("ui-pose-title-hand");
            }
        }

        private bool Step(int axis, float dir)
        {
            ItemStack stack = pos == null
                ? capi.World.Player?.InventoryManager?.ActiveHotbarSlot?.Itemstack
                : WeaponPose.LookedAtWeapon(capi);

            if (stack?.Collectible == null || !(stack.Collectible is ItemForgedWeapon)) return true;

            float next = WeaponPose.CurrentValue(stack, kind, axis) + WeaponPose.Step * dir;

            // 先在本地这份物品堆叠上写一遍，画面立刻跟手；服务端随后落盘并回传刷新
            WeaponPose.SetValue(stack, kind, axis, next);

            capi.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(new WeaponPoseAdjustMessage
            {
                Kind = (int)kind,
                Axis = axis,
                Value = next,
                Bx = pos?.X ?? 0,
                By = pos?.Y ?? 0,
                Bz = pos?.Z ?? 0,
                SelIndex = selIndex
            });

            if (WeaponPose.Cfg.Debug) WeaponPose.PrintValues(capi);
            return true;
        }

        private bool OnClose()
        {
            TryClose();
            return true;
        }

        private void OnTitleBarCloseClicked()
        {
            TryClose();
        }
    }

    public static class WeaponPoseClient
    {
        private static GuiDialogWeaponPose dialog;

        public static void Hook(ICoreClientAPI capi)
        {
            capi.Event.MouseDown += e => OnMouseDown(capi, e);

            // 快捷键：对着目标按 P 直接开 UI，不和原版 ctrl+右键 抢
            capi.Input.RegisterHotKey("freeforgepose", Loc.L("hotkey-pose"), GlKeys.P, HotkeyType.GUIOrOtherControls, false, false, false);
            capi.Input.SetHotKeyHandler("freeforgepose", key =>
            {
                OpenForLooking(capi);
                return true;
            });
        }

        private static void OnMouseDown(ICoreClientAPI capi, MouseEvent e)
        {
            if (e.Button != EnumMouseButton.Right) return;
            if ((e.Modifiers & (int)EnumModifierKey.CTRL) == 0) return;

            if (OpenForLooking(capi)) e.Handled = true;
        }

        /// <summary>按玩家当前瞄着的东西决定调哪套姿态。返回 true 表示已经打开了 UI。</summary>
        public static bool OpenForLooking(ICoreClientAPI capi)
        {
            IPlayer player = capi.World.Player;
            if (player == null) return false;

            BlockSelection sel = player.CurrentBlockSelection;

            if (sel == null)
            {
                ItemSlot held = player.InventoryManager?.ActiveHotbarSlot;
                if (held?.Itemstack?.Collectible is ItemForgedWeapon)
                {
                    Open(capi, WeaponPoseKind.Hand, null, 0);
                    return true;
                }
                return false;
            }

            BlockEntity be = capi.World.BlockAccessor.GetBlockEntity(sel.Position);
            WeaponPoseKind? kind = null;
            if (be is Vintagestory.GameContent.BlockEntityToolrack) kind = WeaponPoseKind.Rack;
            else if (be is Vintagestory.GameContent.BlockEntityBookshelf) kind = WeaponPoseKind.Shelf;
            else if (be is Vintagestory.GameContent.BlockEntityDisplay) kind = WeaponPoseKind.Ground;

            if (kind == null)
            {
                capi.ShowChatMessage("[freeforge] " + Loc.L("ui-cant-adjust", be == null ? Loc.L("ui-no-be") : be.GetType().Name));
                return false;
            }

            capi.ShowChatMessage("[freeforge] " + Loc.L("ui-adjusting",
                Loc.L("ui-pose-title-" + (kind.Value == WeaponPoseKind.Rack ? "rack" : kind.Value == WeaponPoseKind.Shelf ? "shelf" : "ground")),
                be.GetType().Name));
            Open(capi, kind.Value, sel.Position, sel.SelectionBoxIndex);
            return true;
        }

        private static void Open(ICoreClientAPI capi, WeaponPoseKind kind, BlockPos pos, int selIndex)
        {
            if (dialog != null && dialog.IsOpened()) dialog.TryClose();
            dialog = new GuiDialogWeaponPose(capi, kind, pos, selIndex);
            dialog.TryOpen();
        }
    }
}
