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

            int y = 26;
            GuiComposer compo = capi.Gui.CreateCompo("weaponpose", ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
                .AddShadedDialogBG(bgBounds, true, 5, 0.75f)
                .AddDialogTitleBar(Title(), OnTitleBarCloseClicked)
                .BeginChildElements(bgBounds);

            compo.AddStaticText(
                Loc.L("ui-pose-hint", WeaponPose.Step.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)),
                font, ElementBounds.Fixed(0, y, 280, 20));
            y += 30;

            if (kind == WeaponPoseKind.Tong)
            {
                compo.AddStaticText(Loc.L("ui-pose-tong-hint"), font, ElementBounds.Fixed(0, y, 280, 20));
                y += 30;
            }

            int rowX = y;
            compo = AddRow(compo, "X", y, 0, font); y += 34;
            int rowY = y;
            compo = AddRow(compo, "Y", y, 1, font); y += 34;
            compo = AddRow(compo, "Z", y, 2, font); y += 34;

            // 镜像：只在手持这套里出现，左右镜像放在 X 行右侧、上下镜像放在 Y 行右侧
            if (kind == WeaponPoseKind.Hand)
            {
                compo.AddButton(Loc.L("ui-pose-flip-x"), () => ToggleFlip(6), ElementBounds.Fixed(130, rowX, 120, 28), EnumButtonStyle.Normal, "flip-x");
                compo.AddButton(Loc.L("ui-pose-flip-y"), () => ToggleFlip(7), ElementBounds.Fixed(130, rowY, 120, 28), EnumButtonStyle.Normal, "flip-y");
            }

            // 旋转：地面 / 手持 / 钳子这三套都有旋转
            if (kind == WeaponPoseKind.Ground || kind == WeaponPoseKind.Hand || kind == WeaponPoseKind.Tong)
            {
                compo.AddStaticText(
                    Loc.L("ui-pose-tilt-hint", WeaponPose.RotStep.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)),
                    font, ElementBounds.Fixed(0, y, 280, 20));
                y += 30;
                compo = AddRow(compo, "RX", y, 3, font); y += 34;
                compo = AddRow(compo, "RY", y, 4, font); y += 34;
                compo = AddRow(compo, "RZ", y, 5, font); y += 34;
            }

            compo.AddButton(Loc.L("btn-close"), OnClose, ElementBounds.Fixed(146, y, 80, 28), EnumButtonStyle.Normal);

            SingleComposer = compo.EndChildElements().Compose();
        }

        private GuiComposer AddRow(GuiComposer compo, string label, int y, int axis, CairoFont font)
        {
            return compo
                .AddStaticText(label, font, ElementBounds.Fixed(0, y + 4, 40, 26))
                .AddButton("−", () => Step(axis, -1f), ElementBounds.Fixed(44, y, 38, 28), EnumButtonStyle.Normal)
                .AddButton("+", () => Step(axis, 1f), ElementBounds.Fixed(86, y, 38, 28), EnumButtonStyle.Normal);
        }

        private string Title()
        {
            switch (kind)
            {
                case WeaponPoseKind.Rack: return Loc.L("ui-pose-title-rack");
                case WeaponPoseKind.Shelf: return Loc.L("ui-pose-title-shelf");
                case WeaponPoseKind.Ground: return Loc.L("ui-pose-title-ground");
                case WeaponPoseKind.Tong: return Loc.L("ui-pose-title-tong");
                default: return Loc.L("ui-pose-title-hand");
            }
        }

        private bool Step(int axis, float dir)
        {
            ItemStack stack = pos == null
                ? capi.World.Player?.InventoryManager?.ActiveHotbarSlot?.Itemstack
                : WeaponPose.LookedAtWeapon(capi);

            // 钳子姿态是全局的（写物品模板），其余三套写"这一件"的属性，都得先有那件东西
            if (stack?.Collectible == null || !WeaponMeshBuilder.IsForgeItem(stack)) return true;

            float step = axis >= 3 ? WeaponPose.RotStep : WeaponPose.Step;
            float next = WeaponPose.CurrentValue(stack, kind, axis) + step * dir;

            // 先在本地这份物品堆叠上写一遍，画面立刻跟手；服务端随后落盘并回传刷新
            WeaponPose.SetValue(stack, kind, axis, next);

            if (kind == WeaponPoseKind.Tong)
            {
                // 钳子姿态不在物品堆叠上，而是写回物品模板属性，改完立刻重新贴一遍
                WeaponPose.ApplyTongToAll(capi);
                WeaponPose.Save(capi);
                if (WeaponPose.Cfg.Debug) WeaponPose.PrintValues(capi);
                return true;
            }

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

        private ItemStack TargetStack()
        {
            return pos == null
                ? capi.World.Player?.InventoryManager?.ActiveHotbarSlot?.Itemstack
                : WeaponPose.LookedAtWeapon(capi);
        }

        /// <summary>切换左右（axis 6）/ 上下（axis 7）镜像：本地先写，立刻看到效果，再发给服务端落盘。</summary>
        private bool ToggleFlip(int axis)
        {
            ItemStack stack = TargetStack();
            if (stack?.Collectible == null || !WeaponMeshBuilder.IsForgeItem(stack)) return true;

            float next = WeaponPose.CurrentValue(stack, kind, axis) > 0.5f ? 0f : 1f;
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
            ItemSlot held = player.InventoryManager?.ActiveHotbarSlot;
            bool heldForge = held?.Itemstack != null && WeaponMeshBuilder.IsForgeItem(held.Itemstack);

            BlockEntity be = sel == null ? null : capi.World.BlockAccessor.GetBlockEntity(sel.Position);
            WeaponPoseKind? kind = null;
            if (be is Vintagestory.GameContent.BlockEntityToolrack) kind = WeaponPoseKind.Rack;
            else if (be is Vintagestory.GameContent.BlockEntityBookshelf) kind = WeaponPoseKind.Shelf;
            else if (be is Vintagestory.GameContent.BlockEntityDisplay) kind = WeaponPoseKind.Ground;

            // 手上拿着锻造件、准星也没对着架子/展示台：调手上这一套（钳子夹着就调钳子那套）。
            // 先于方块判断，否则对着草地按 P 会一直报"这里不能调"
            if (kind == null)
            {
                if (heldForge)
                {
                    WeaponPoseKind k = (WeaponPose.Cfg.TongPose && WeaponMeshBuilder.IsTonged(capi, held.Itemstack))
                        ? WeaponPoseKind.Tong
                        : WeaponPoseKind.Hand;
                    Open(capi, k, null, 0);
                    return true;
                }
                if (sel == null) return false;
                capi.ShowChatMessage("[freeforge] " + Loc.L("ui-cant-adjust", be == null ? Loc.L("ui-no-be") : be.GetType().Name));
                return false;
            }

            capi.ShowChatMessage("[freeforge] " + Loc.L("ui-adjusting", Loc.L("ui-pose-title-" + (kind.Value == WeaponPoseKind.Rack ? "rack" : kind.Value == WeaponPoseKind.Shelf ? "shelf" : "ground")), be.GetType().Name));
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
