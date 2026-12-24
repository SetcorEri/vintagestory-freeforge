using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Freeforge
{
    /// <summary>
    /// 按下就生效的按钮。原版按钮是"松开时"才触发 onClick，
    /// 想要按住连发必须在按下那一刻就开始（抄自自由摆放 mod 的 RepeatButton）。
    /// </summary>
    public class RepeatButton : GuiElementTextButton
    {
        private readonly Action onPress;

        public RepeatButton(ICoreClientAPI capi, string text, CairoFont font, ElementBounds bounds, Action onPress)
            : base(capi, text, font, font, () => true, bounds, EnumButtonStyle.Normal)
        {
            this.onPress = onPress;
        }

        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
        {
            base.OnMouseDownOnElement(api, args);
            try { onPress?.Invoke(); }
            catch (Exception e) { Diag.Log(api, "pose-repeat-press", "姿态按钮按下回调出错：" + e.Message); }
        }
    }

    /// <summary>
    /// 姿态微调对话框：XYZ 各两个按钮（±0.05），不显示具体数字，数值用 /freeforge debug 看。
    /// 每次按键都发给服务端，只写“这一把武器”的属性，所以不会波及别的武器或原版物品。
    /// 唤出方式：对着目标按 P；或 ctrl+右键；或 /freeforge ui。
    /// </summary>
    public class GuiDialogWeaponPose : GuiDialog
    {
        private readonly WeaponPoseKind kind;
        private readonly BlockPos pos;
        private int selIndex;

        /// <summary>
        /// 打开界面时锁定的那一件：方块里有多把武器时就是准星指着的那个格子，
        /// 之后每次 ± 都改它，不会再跑回方块里的第一把。
        /// </summary>
        private ItemSlot target;

        // 按住连发：抄自由摆放 mod 的做法——游戏 tick 驱动，鼠标松开就停
        private long tickId = -1;
        private int repeatAxis = -2;
        private float repeatDir;
        private long repeatStart;
        private long lastRepeat;

        public override string ToggleKeyCombinationCode => null;

        public GuiDialogWeaponPose(ICoreClientAPI capi, WeaponPoseKind kind, BlockPos pos, int selIndex) : base(capi)
        {
            this.kind = kind;
            this.pos = pos;
            this.selIndex = selIndex;

            // 锁定目标：方块里的具体格子优先，手上那把兜底
            if (pos == null)
            {
                target = capi.World.Player?.InventoryManager?.ActiveHotbarSlot;
            }
            else
            {
                int idx = WeaponPose.LookedAtSlotIndex(capi, out ItemSlot slot);
                target = slot;
                if (idx >= 0) this.selIndex = idx;
            }

            ElementBounds bgBounds = ElementStdBounds.DialogBackground()
                .WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);

            CairoFont font = CairoFont.WhiteSmallText();

            int y = 26;
            GuiComposer compo = capi.Gui.CreateCompo("weaponpose", ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
                .AddShadedDialogBG(bgBounds, true, 5, 0.75f)
                .AddDialogTitleBar(Title(), OnTitleBarCloseClicked)
                .BeginChildElements(bgBounds);

            compo.AddStaticText(
                Loc.L("ui-pose-hint", WeaponPose.StepFor(0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)),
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

            // 旋转：四套摆放都能转（工具架/书架的旋转以前是写死的，现在跟位移一样是每把武器自己的属性）
            compo.AddStaticText(
                Loc.L("ui-pose-tilt-hint", WeaponPose.StepFor(3).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)),
                font, ElementBounds.Fixed(0, y, 280, 20));
            y += 30;
            compo = AddRow(compo, "RX", y, 3, font); y += 34;
            compo = AddRow(compo, "RY", y, 4, font); y += 34;
            compo = AddRow(compo, "RZ", y, 5, font); y += 34;

            // 复制 / 粘贴 / 恢复默认：跟自由摆放那套一样，方便一次调好再往别的刀上套
            compo.AddButton(Loc.L("ui-pose-copy"), OnCopy, ElementBounds.Fixed(0, y, 72, 28), EnumButtonStyle.Normal, "pose-copy");
            compo.AddButton(Loc.L("ui-pose-paste"), OnPaste, ElementBounds.Fixed(76, y, 72, 28), EnumButtonStyle.Normal, "pose-paste");
            compo.AddButton(Loc.L("ui-pose-reset"), OnReset, ElementBounds.Fixed(152, y, 100, 28), EnumButtonStyle.Normal, "pose-reset");
            y += 34;

            compo.AddButton(Loc.L("btn-close"), OnClose, ElementBounds.Fixed(146, y, 80, 28), EnumButtonStyle.Normal);

            SingleComposer = compo.EndChildElements().Compose();

            // 连发靠游戏 tick（40ms 一次），不依赖界面重绘
            tickId = capi.Event.RegisterGameTickListener(OnTick, 40);
            capi.Event.MouseUp += GlobalMouseUp;
        }

        public override void OnGuiClosed()
        {
            StopRepeat();
            FlushPose(); // 关界面前把攒着的数值发完，不然最后几下白调
            try { capi.Event.MouseUp -= GlobalMouseUp; }
            catch (Exception e) { Diag.Log(capi, "pose-unsub-mouseup", "退订鼠标松开事件失败（连发可能残留）：" + e.Message); }
            if (tickId >= 0)
            {
                capi.Event.UnregisterGameTickListener(tickId);
                tickId = -1;
            }
        }

        private void GlobalMouseUp(MouseEvent e)
        {
            StopRepeat();
            FlushPose(); // 松手立刻把这一串位移落盘（拖动过程中一个包都不发）
        }

        private void StopRepeat()
        {
            repeatAxis = -2;
        }

        private void OnTick(float dt)
        {
            if (repeatAxis < 0) return;

            // 松开鼠标就停。这里读的是原始按键状态，跟对话框是否抢焦点无关
            if (!capi.Input.MouseButton.Left)
            {
                StopRepeat();
                FlushPose();
                return;
            }

            long now = System.Environment.TickCount64;
            if (now - repeatStart < 320) return;
            if (now - lastRepeat < 40) return;

            lastRepeat = now;
            ApplyStep(repeatAxis, repeatDir);
        }

        private GuiComposer AddRow(GuiComposer compo, string label, int y, int axis, CairoFont font)
        {
            // 用 ASCII 的减号：U+2212 在部分语言的默认字体里没有字形，会显示成方块
            return compo
                .AddStaticText(label, font, ElementBounds.Fixed(0, y + 4, 40, 26))
                .AddInteractiveElement(new RepeatButton(capi, "-", font, ElementBounds.Fixed(44, y, 38, 28), () => Step(axis, -1f)), "pose-minus-" + axis)
                .AddInteractiveElement(new RepeatButton(capi, "+", font, ElementBounds.Fixed(86, y, 38, 28), () => Step(axis, 1f)), "pose-plus-" + axis);
        }

        /// <summary>按下那一下先走一步，之后由 OnTick 按 320ms/40ms 的节奏连发。</summary>
        private void ArmRepeat(int axis, float dir)
        {
            // 换到另一个轴之前，先把上一个轴攒着的数值发出去，免得它一直挂在本地
            if (repeatAxis >= 0 && repeatAxis != axis) FlushPose();

            repeatAxis = axis;
            repeatDir = dir;
            repeatStart = System.Environment.TickCount64;
            lastRepeat = repeatStart;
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

        /// <summary>按钮按下：先走一步，再把"按住哪个轴"记下来交给 OnTick 连发。</summary>
        private bool Step(int axis, float dir)
        {
            ArmRepeat(axis, dir);
            return ApplyStep(axis, dir);
        }

        /// <summary>真的改一格并排队发包（连发每一拍都走这里，不能再重新计时）。</summary>
        private bool ApplyStep(int axis, float dir)
        {
            // 用打开界面时锁定的那一件：方块里有多把武器时，不会再跑回第一把
            ItemStack stack = TargetStack();

            // 钳子姿态是全局的（写物品模板），其余三套写"这一件"的属性，都得先有那件东西
            if (stack?.Collectible == null || !WeaponMeshBuilder.IsForgeItem(stack)) return true;

            float step = WeaponPose.StepFor(axis);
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

            // 拖动过程中只改本地这一份，一个包都不发：服务端每次 MarkDirty 都会把整份物品
            // 回传给客户端，而回传的总比手上慢一拍，画面就会"闪回"到上一步。
            // 等松手 / 关界面时一次性把每个轴的最终值发过去。
            QueueSend(axis, next);

            if (WeaponPose.Cfg.Debug) WeaponPose.PrintValues(capi);
            return true;
        }

        /// <summary>待发送的最新数值：每个轴只留最后一次，松手或关界面时统一落地。</summary>
        private readonly System.Collections.Generic.Dictionary<int, float> pending =
            new System.Collections.Generic.Dictionary<int, float>();

        private void QueueSend(int axis, float value)
        {
            pending[axis] = value;
        }

        /// <summary>把攒着的数值一次性发给服务端（每个轴一个包）。</summary>
        private void FlushPose()
        {
            if (pending.Count == 0) return;

            foreach (System.Collections.Generic.KeyValuePair<int, float> kv in pending)
            {
                capi.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(new WeaponPoseAdjustMessage
                {
                    Kind = (int)kind,
                    Axis = kv.Key,
                    Value = kv.Value,
                    Bx = pos?.X ?? 0,
                    By = pos?.Y ?? 0,
                    Bz = pos?.Z ?? 0,
                    SelIndex = selIndex
                });
            }
            pending.Clear();
        }

        private ItemStack TargetStack()
        {
            // 锁定目标失效（方块被拆、物品被拿走）时才重新问一次准星
            if (target?.Itemstack?.Collectible is ItemForgedWeapon) return target.Itemstack;

            target = pos == null
                ? capi.World.Player?.InventoryManager?.ActiveHotbarSlot
                : WeaponPose.LookedAtSlot(capi);
            return target?.Itemstack;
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

        /// <summary>
        /// 复制出来的一份数值（每套姿态一份），照自由摆放的做法放在客户端内存里，
        /// 不写进游戏存档：它只是"把这一把调好的数搬到另一把上"的临时中转。
        /// </summary>
        private static readonly System.Collections.Generic.Dictionary<WeaponPoseKind, float[]> clipboard =
            new System.Collections.Generic.Dictionary<WeaponPoseKind, float[]>();

        /// <summary>这一套姿态有几个轴要复制：6 个之外，手持还多左右/上下两个镜像。</summary>
        private int AxisCount()
        {
            switch (kind)
            {
                case WeaponPoseKind.Hand: return 8;
                case WeaponPoseKind.Tong: return 6;
                default: return 6;
            }
        }

        private bool OnCopy()
        {
            ItemStack stack = TargetStack();
            if (stack?.Collectible == null || !WeaponMeshBuilder.IsForgeItem(stack)) return true;

            int n = AxisCount();
            float[] vals = new float[n];
            for (int i = 0; i < n; i++) vals[i] = WeaponPose.CurrentValue(stack, kind, i);
            clipboard[kind] = vals;

            capi.ShowChatMessage("[freeforge] " + Loc.L("ui-pose-copied"));
            return true;
        }

        private bool OnPaste()
        {
            float[] vals;
            if (!clipboard.TryGetValue(kind, out vals) || vals == null)
            {
                capi.ShowChatMessage("[freeforge] " + Loc.L("ui-pose-nothing-copied"));
                return true;
            }

            ItemStack stack = TargetStack();
            if (stack?.Collectible == null || !WeaponMeshBuilder.IsForgeItem(stack)) return true;

            int n = Math.Min(vals.Length, AxisCount());
            for (int i = 0; i < n; i++)
            {
                WeaponPose.SetValue(stack, kind, i, vals[i]);
                if (kind == WeaponPoseKind.Tong) continue; // 钳子那份是全局的，下面统一刷模板
                QueueSend(i, vals[i]);
            }

            if (kind == WeaponPoseKind.Tong)
            {
                WeaponPose.ApplyTongToAll(capi);
                WeaponPose.Save(capi);
            }

            if (WeaponPose.Cfg.Debug) WeaponPose.PrintValues(capi);
            return true;
        }

        /// <summary>恢复默认：把这一套姿态的属性整份删掉，退回全局默认值。</summary>
        private bool OnReset()
        {
            ItemStack stack = TargetStack();
            if (stack?.Collectible == null || !WeaponMeshBuilder.IsForgeItem(stack)) return true;

            if (kind == WeaponPoseKind.Tong)
            {
                // 钳子那套是全局配置，按内置默认值重来一遍
                WeaponPose.Cfg.TongX = WeaponPose.TongXDefault;
                WeaponPose.Cfg.TongY = WeaponPose.TongYDefault;
                WeaponPose.Cfg.TongZ = WeaponPose.TongZDefault;
                WeaponPose.Cfg.TongRotX = WeaponPose.TongRotXDefault;
                WeaponPose.Cfg.TongRotY = WeaponPose.TongRotYDefault;
                WeaponPose.Cfg.TongRotZ = WeaponPose.TongRotZDefault;
                WeaponPose.ApplyTongToAll(capi);
                WeaponPose.Save(capi);
                return true;
            }

            WeaponPose.ClearValues(stack, kind);

            // Axis = -1 是"这一套全清"，服务端照着删，不在物品上留任何残值
            capi.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(new WeaponPoseAdjustMessage
            {
                Kind = (int)kind,
                Axis = -1,
                Value = 0f,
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
            FlushPose(); // 关界面前把攒着的数值发完，不然最后几下白调
            TryClose();
            return true;
        }

        private void OnTitleBarCloseClicked()
        {
            FlushPose();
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
