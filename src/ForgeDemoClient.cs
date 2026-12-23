using System;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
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

    /// <summary>服务端精修完把整棵物品属性推过来，客户端直接套到手上的那一份上。</summary>
    [ProtoContract]
    public class RefineSyncMessage : INetworkMessage
    {
        [ProtoMember(1)]
        public byte[] Data { get; set; }
    }

    /// <summary>精修面板画完的折线：坐标是 1/64 子格，KeepX/KeepZ 是保留侧的那一点。</summary>
    [ProtoContract]
    public class RefineStrokeMessage : INetworkMessage
    {
        [ProtoMember(1)]
        public int[] Xs { get; set; }

        [ProtoMember(2)]
        public int[] Zs { get; set; }

        [ProtoMember(3)]
        public int KeepX { get; set; }

        [ProtoMember(4)]
        public int KeepZ { get; set; }

        /// <summary>提交时面板看到的体素哈希；服务端对不上就拒收，避免状态错位。</summary>
        [ProtoMember(5)]
        public long ExpectHash { get; set; }

        /// <summary>true = 面板画的闭合轮廓（保留圈内或圈外），false = 老的一条直线。</summary>
        [ProtoMember(6)]
        public bool Closed { get; set; }

        /// <summary>true = 面板涂的格子（Xs/Zs 每个是一格），false = 折线。</summary>
        [ProtoMember(7)]
        public bool Brush { get; set; }

        /// <summary>true = 面板点的两点成线（Xs[0..1]/Zs[0..1] 就是那两点）。</summary>
        [ProtoMember(8)]
        public bool Line { get; set; }

        /// <summary>磨掉哪一侧：+1 = 屏幕下方（刃口侧），-1 = 屏幕上方（刀背侧）。</summary>
        [ProtoMember(9)]
        public int Side { get; set; }

        /// <summary>true = 端点外沿延长线切到料边；false = 端点锁死。</summary>
        [ProtoMember(10)]
        public bool Extend { get; set; }

        /// <summary>true = 刃口模式：Xs/Zs 是一段刃线，只记录开刃位置，不磨料。</summary>
        [ProtoMember(11)]
        public bool Edge { get; set; }

        /// <summary>true = 清掉这块料上所有刃线。</summary>
        [ProtoMember(12)]
        public bool ClearEdge { get; set; }
        /// <summary>只清除刀尖过渡线</summary>
        public bool ClearTip { get; set; }

        /// <summary>true = 刀尖过渡线：Xs/Zs 的前两个点是玩家画的红线端点。</summary>
        [ProtoMember(13)]
        public bool Tip { get; set; }
    }

    /// <summary>玩家选定的挥砍动作组 id；空字符串表示回到武器自带动作。</summary>
    [ProtoContract]
    public class WeaponSwingMessage : INetworkMessage
    {
        [ProtoMember(1)]
        public string Set { get; set; }
    }

    /// <summary>服务端让客户端弹动作选择框（刚做完武器时自动弹一次）。</summary>
    [ProtoContract]
    public class OpenSwingPickerMessage : INetworkMessage
    {
    }

    /// <summary>服务端让客户端弹"整体敲薄"厚度选择框，顺带告诉当前倍率。</summary>
    [ProtoContract]
    public class OpenThinPickerMessage : INetworkMessage
    {
        [ProtoMember(1)]
        public float Current { get; set; }
    }

    /// <summary>玩家选的厚度倍率（1 = 恢复原厚）。</summary>
    [ProtoContract]
    public class WeaponThinMessage : INetworkMessage
    {
        [ProtoMember(1)]
        public float Thin { get; set; }
    }

    /// <summary>玩家在精修界面「弯折」页签记录的一段选区弯折：每块 8 个数（x0,x1,z0,z1,角度,位移x,位移z,父层）。</summary>
    [ProtoContract]
    public class WeaponSectionMessage : INetworkMessage
    {
        [ProtoMember(1)]
        public float[] Data { get; set; }

        /// <summary>true = 只清除还没锻打的弯折记录，不影响已生效的分区。</summary>
        [ProtoMember(2)]
        public bool ClearPending { get; set; }

        /// <summary>一次提交多段选区弯折时的队列（格式同 ffBendQueue：段数 + 每段块数 + 每块 8 个数）。</summary>
        [ProtoMember(3)]
        public float[] QueueData { get; set; }
    }

    /// <summary>服务端喊客户端开精修面板（聊天指令走服务端，客户端注册的指令根本收不到）。</summary>
    [ProtoContract]
    public class OpenRefineUiMessage : INetworkMessage
    {
    }

    /// <summary>服务端让客户端弹出刀柄组装位置 3D 预览界面（淬火后对着空气右键装柄时）。</summary>
    [ProtoContract]
    public class OpenHandleUiMessage : INetworkMessage
    {
    }

    /// <summary>服务端让客户端把手上的东西导出成 .obj（导出要读客户端图集，只能客户端干）。</summary>
    [ProtoContract]
    public class ExportObjMessage : INetworkMessage
    {
    }

    /// <summary>玩家在 3D 预览里选定的刀柄位置/偏移/旋转（位置单位：体素，0 = 贴齐刀柄端；角度：度）。</summary>
    [ProtoContract]
    public class WeaponHandleMessage : INetworkMessage
    {
        [ProtoMember(1)]
        public float X { get; set; }
        [ProtoMember(2)]
        public float Y { get; set; }
        [ProtoMember(3)]
        public float Z { get; set; }
        [ProtoMember(4)]
        public float RX { get; set; }
        [ProtoMember(5)]
        public float RY { get; set; }
        [ProtoMember(6)]
        public float RZ { get; set; }
        [ProtoMember(7)]
        public int Flip { get; set; }   // 上下镜像（沿刀柄厚度 Y 翻转）0 = 正常，1 = 镜像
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
                .RegisterMessageType(typeof(RefineSyncMessage))
                .RegisterMessageType(typeof(RefineStrokeMessage))
                .RegisterMessageType(typeof(WeaponSwingMessage))
                .RegisterMessageType(typeof(OpenSwingPickerMessage))
                .RegisterMessageType(typeof(WeaponThinMessage))
                .RegisterMessageType(typeof(OpenThinPickerMessage))
                .RegisterMessageType(typeof(WeaponSectionMessage))
                .RegisterMessageType(typeof(OpenRefineUiMessage))
                .RegisterMessageType(typeof(OpenHandleUiMessage))
                .RegisterMessageType(typeof(WeaponHandleMessage))
                .RegisterMessageType(typeof(ExportObjMessage))
                .SetMessageHandler<WeaponPoseMessage>(msg => WeaponPose.OnMessage(api, msg))
                .SetMessageHandler<RefineSyncMessage>(msg => OnRefineSync(api, msg))
                .SetMessageHandler<OpenSwingPickerMessage>(msg => ForgeDemoClient.OpenSwingPicker(api))
                .SetMessageHandler<OpenRefineUiMessage>(msg => ForgeDemoClient.OpenRefineUi(api))
                .SetMessageHandler<OpenHandleUiMessage>(msg => ForgeDemoClient.OpenHandleUi(api))
                .SetMessageHandler<ExportObjMessage>(msg => ForgeDemoClient.ExportObj(api))
                .SetMessageHandler<OpenThinPickerMessage>(msg => ForgeDemoClient.OpenThinPicker(api, msg?.Current ?? 1f));

            // 聊天指令一律在服务端注册（CoreModSystem），客户端这里注册的根本不会被调用

            RegisterRefineHotkey(api);

            WeaponPose.Load(api);
            // 工具架 / 地面 / 书架上的武器：直接用和手持同一份 GPU 网格渲染（不走地形网格化）
            PlacedWeaponRenderer.Clear();
            api.Event.RegisterRenderer(new PlacedWeaponRenderer(api), EnumRenderStage.Opaque, "freeforge-placed-weapons");
            api.Event.LevelFinalize += () =>
            {
                // 每次进世界都重新读默认值并把物品模板上的摆放变换拍成单位变换
                PlacedWeaponRenderer.Clear();
                WeaponPose.Load(api);
                WeaponPose.Apply(api);
                // 钳子姿态只在进世界时写一次物品模板（以前放在渲染里逐帧写，
                // 万一模板属性正被遍历就会踩到并发修改，挪到这里彻底避开）
                if (WeaponPose.Cfg.TongCustom) WeaponPose.ApplyTongToAll(api);
            };
            WeaponPoseClient.Hook(api);
        }

        /// <summary>精修面板的热键代码，键位在"控制"设置里可改。</summary>
        public const string RefineHotkeyCode = "freeforge-refine";

        private static void RegisterRefineHotkey(ICoreClientAPI api)
        {
            // 默认是键盘上那个反斜杠键（中文输入法下打出来就是"、"），玩家可在"控制"设置里改键
            api.Input.RegisterHotKey(RefineHotkeyCode, Loc.L("ui-refine-title"),
                GlKeys.BackSlash, HotkeyType.GUIOrOtherControls);
            api.Input.SetHotKeyHandler(RefineHotkeyCode, _ =>
            {
                ForgeDemoClient.OpenRefineUi(api);
                return true;
            });
        }

        /// <summary>
        /// 精修改完之后，服务端那份物品属性已经变了，但客户端手上这一份不会自己跟着变，
        /// 网格就一直按旧数据命中缓存。这里直接把整棵属性替换过来，再让槽位标脏重建。
        /// </summary>
        private static void OnRefineSync(ICoreClientAPI api, RefineSyncMessage msg)
        {
            try
            {
                IPlayer player = api.World?.Player;
                if (player?.InventoryManager == null || msg?.Data == null) return;

                // 手上/热栏都试一遍，谁在渲染谁就吃到
                ItemSlot hand = player.Entity?.RightHandItemSlot;
                ItemSlot bar = player.InventoryManager.ActiveHotbarSlot;
                foreach (ItemSlot slot in new[] { hand, bar })
                {
                    if (slot?.Itemstack == null) continue;
                    slot.Itemstack.Attributes = TreeAttribute.CreateFromBytes(msg.Data.AsSpan());
                    slot.MarkDirty();
                }

                // 刚切完一刀：数据已经换成新的，把面板原地重开，不要退出去
                if (ForgeDemoClient.ConsumeRefineReopen())
                    ForgeDemoClient.ReopenRefine(api);
                else
                    ForgeDemoClient.RefreshRefineStat();
            }
            catch (Exception e)
            {
                api.Logger.Warning("[freeforge] 精修同步失败: " + e.Message);
            }
        }
    }

    public static class ForgeDemoClient
    {
        private static GuiDialogWeaponName currentDialog;
        private static GuiDialogRefine refineDialog;
        private static GuiDialogHandle handleDialog;
        private static GuiDialogSwingPick swingDialog;
        private static int swingOpenRetry;

        private static GuiDialogThinPick thinDialog;
        private static int thinOpenRetry;

        /// <summary>精修面板还开着时（比如弯折记录同步回来），刷新一下状态行上的待锻打数量。</summary>
        public static void RefreshRefineStat()
        {
            try
            {
                if (refineDialog != null && refineDialog.IsOpened()) refineDialog.RefreshStat();
            }
            catch
            {
            }
        }

        private static bool reopenRefine;

        /// <summary>切完一刀要原地重开面板（数据同步回来之后再开）。</summary>
        public static void RequestRefineReopen() => reopenRefine = true;

        public static bool ConsumeRefineReopen()
        {
            bool b = reopenRefine;
            reopenRefine = false;
            return b;
        }

        /// <summary>用新数据把精修面板重新打开（撤销历史靠静态栈留着）。</summary>
        public static void ReopenRefine(ICoreClientAPI capi)
        {
            try
            {
                if (refineDialog != null && refineDialog.IsOpened()) refineDialog.TryClose();
                refineDialog = null;
                capi.Event.RegisterCallback(dt => OpenRefineUi(capi), 60);
            }
            catch (Exception e)
            {
                capi.Logger.Warning("[freeforge] 精修面板重开失败: " + e.Message);
            }
        }

        /// <summary>打开精修面板；手上不是胚料、或者没有体素就直接提示。</summary>
        public static void OpenRefineUi(ICoreClientAPI capi)
        {
            ItemStack stack = capi.World?.Player?.InventoryManager?.ActiveHotbarSlot?.Itemstack;
            if (stack == null || !WeaponMeshBuilder.IsBillet(stack))
            {
                capi.ShowChatMessage(Loc.L("err-refine-billet"));
                return;
            }
            if (WeaponMeshBuilder.VoxelsOf(stack) == null)
            {
                capi.ShowChatMessage(Loc.L("err-refine-novoxels"));
                return;
            }
            // 开过刃（StageSharp）之后外形锁定，但刃线还能改；再往后就不行了
            if (ForgeDemo.GetStage(stack) > ForgeDemo.StageSharp)
            {
                capi.ShowChatMessage(Loc.L("err-refine-stage"));
                return;
            }
            if (stack.Collectible.GetTemperature(capi.World, stack) > ForgeDemo.CoolEnough)
            {
                capi.ShowChatMessage(Loc.L("err-refine-hot",
                    stack.Collectible.GetTemperature(capi.World, stack), ForgeDemo.CoolEnough));
                return;
            }
            if (refineDialog != null && refineDialog.IsOpened()) return;

            try
            {
                refineDialog = new GuiDialogRefine(capi, stack);
                refineDialog.TryOpen();
                refineDialog.RefreshStat();
            }
            catch (System.Exception e)
            {
                capi.Logger.Warning("[freeforge] 精修面板打开失败: " + e);
                capi.ShowChatMessage("精修面板打开失败：" + e.Message);
            }
        }

        /// <summary>把手上的东西导出成 .obj（.obj 落在存档目录的 FreeforgeExport）。</summary>
        public static void ExportObj(ICoreClientAPI capi)
        {
            ItemStack stack = capi.World?.Player?.InventoryManager?.ActiveHotbarSlot?.Itemstack;
            string msg;
            try { msg = ObjExport.Export(capi, stack); }
            catch (Exception e) { msg = "导出失败：" + e.Message; }
            capi.ShowChatMessage(msg);
        }

        /// <summary>打开刀柄组装位置 3D 预览；手上得是已淬火/已装柄的胚料。</summary>
        public static void OpenHandleUi(ICoreClientAPI capi)
        {
            ItemStack stack = capi.World?.Player?.InventoryManager?.ActiveHotbarSlot?.Itemstack;
            if (stack == null || !ForgeDemo.IsBillet(stack))
            {
                capi.ShowChatMessage(Loc.L("err-handle-billet"));
                return;
            }

            int stage = ForgeDemo.GetStage(stack);
            if (stage != ForgeDemo.StageQuenched && stage != ForgeDemo.StageHandled)
            {
                capi.ShowChatMessage(Loc.L("err-handle-stage"));
                return;
            }
            if (WeaponMeshBuilder.VoxelsOf(stack) == null)
            {
                capi.ShowChatMessage(Loc.L("err-refine-novoxels"));
                return;
            }
            if (handleDialog != null && handleDialog.IsOpened()) return;

            try
            {
                handleDialog = new GuiDialogHandle(capi, stack, t =>
                {
                    capi.Network.GetChannel(ForgeDemo.ChannelName)
                        .SendPacket(new WeaponHandleMessage
                        {
                            X = t.X, Y = t.Y, Z = t.Z,
                            RX = t.RX, RY = t.RY, RZ = t.RZ,
                            Flip = t.Flip
                        });
                });
                handleDialog.TryOpen();
            }
            catch (Exception e)
            {
                capi.Logger.Warning("[freeforge] 装柄界面打开失败: " + e);
                capi.ShowChatMessage("装柄界面打开失败：" + e.Message);
            }
        }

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

        /// <summary>打开挥砍动作选择框；刚换完武器时手上可能还是旧的胚料，等一下重试。</summary>
        public static void OpenSwingPicker(ICoreClientAPI capi)
        {
            swingOpenRetry = 6;
            TryOpenSwingPicker(capi);
        }

        private static void TryOpenSwingPicker(ICoreClientAPI capi)
        {
            ItemStack stack = capi.World?.Player?.InventoryManager?.ActiveHotbarSlot?.Itemstack;
            if (stack?.Collectible == null || !(stack.Collectible is ItemForgedWeapon))
            {
                // 服务端换武器和背包同步有先后，先等几拍再判断
                if (swingOpenRetry-- > 0)
                {
                    capi.Event.RegisterCallback(dt => TryOpenSwingPicker(capi), 150);
                    return;
                }
                capi.ShowChatMessage(Loc.L("err-hold-weapon"));
                return;
            }
            if (swingDialog != null && swingDialog.IsOpened()) return;

            try
            {
                swingDialog = new GuiDialogSwingPick(capi, stack, id =>
                {
                    capi.Network.GetChannel(ForgeDemo.ChannelName)
                        .SendPacket(new WeaponSwingMessage { Set = id });
                });
                swingDialog.TryOpen();
            }
            catch (Exception e)
            {
                capi.Logger.Warning("[freeforge] 动作选择框打开失败: " + e);
                capi.ShowChatMessage("动作选择框打开失败：" + e.Message);
            }
        }
        /// <summary>打开"整体敲薄"厚度选择框；手上得是胚料，同步慢的时候等一下重试。</summary>
        public static void OpenThinPicker(ICoreClientAPI capi, float current)
        {
            thinOpenRetry = 6;
            TryOpenThinPicker(capi, current);
        }

        private static void TryOpenThinPicker(ICoreClientAPI capi, float current)
        {
            ItemStack stack = capi.World?.Player?.InventoryManager?.ActiveHotbarSlot?.Itemstack;
            if (stack?.Collectible == null || !ForgeDemo.IsBillet(stack))
            {
                if (thinOpenRetry-- > 0)
                {
                    capi.Event.RegisterCallback(dt => TryOpenThinPicker(capi, current), 150);
                    return;
                }
                capi.ShowChatMessage(Loc.L("err-thin-billet"));
                return;
            }
            if (thinDialog != null && thinDialog.IsOpened()) return;

            try
            {
                thinDialog = new GuiDialogThinPick(capi, current, thin =>
                {
                    capi.Network.GetChannel(ForgeDemo.ChannelName)
                        .SendPacket(new WeaponThinMessage { Thin = thin });
                });
                thinDialog.TryOpen();
            }
            catch (Exception e)
            {
                capi.Logger.Warning("[freeforge] 敲薄选择框打开失败: " + e);
            }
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
