using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace Freeforge
{
    /// <summary>
    /// 核心系统：负责物品类注册、把各功能的初始化挂上去，以及 freeforge 命令表。
    /// 每个功能的实现各自一个文件，不写在这里。
    /// </summary>
    public class CoreModSystem : ModSystem
    {
        public static readonly List<string> LoadedFeatures = new List<string>();

        public override void Start(ICoreAPI api)
        {
            // 成品武器有自己的物品类：体素外观 + 原版剑的坐标约定
            api.RegisterItemClass("ItemForgedWeapon", typeof(ItemForgedWeapon));

            // 刀柄物品类：只为了在说明面板里把装柄后生效的数值列出来
            api.RegisterItemClass("ItemForgeHandle", typeof(ItemForgeHandle));

            // 钢桩砧（弯折／整形台）：mod 自己的第一个自定义方块与方块实体
            api.RegisterBlockClass("BlockForgeStake", typeof(BlockForgeStake));
            api.RegisterBlockEntityClass("BlockEntityForgeStake", typeof(BlockEntityForgeStake));

            // 切割台（木桌 + 切割垫）与刻刀：淬火前沉浸式修型
            api.RegisterBlockClass("BlockCuttingTable", typeof(BlockCuttingTable));
            api.RegisterBlockEntityClass("BlockEntityCuttingTable", typeof(BlockEntityCuttingTable));
            api.RegisterItemClass("ItemCuttingMat", typeof(ItemCuttingMat));
            api.RegisterItemClass("ItemCarvingKnife", typeof(ItemCarvingKnife));

            // 数值表不在这里读：Start() 阶段不允许碰 assets（会报 "must not get assets before AssetsLoaded stage"），
            // 改由下面的 AssetsLoaded() 处理。

            LocalizeModInfo(api);

            // 客户端补拾取需要 api 句柄，这里就先拿好（StartClientSide 不一定先于补丁触发）
            if (api is ICoreClientAPI capi) AnvilFarPick.Api = capi;
        }

        /// <summary>
        /// 数值表在这里读：assets 到这一阶段才可用，双端都会调，保证两端算出同一份范围/伤害/攻速。
        /// </summary>
        public override void AssetsLoaded(ICoreAPI api)
        {
            WeaponBalance.Load(api);
        }

        /// <summary>
        /// mod 列表里的名字和简介按语言显示：中文「自由锻造」，其他语言「Free Forge」。
        /// 原版 ModInfo 只是原样读 modinfo.json，不做本地化，所以这里按当前语言改一下。
        /// </summary>
        private static void LocalizeModInfo(ICoreAPI api)
        {
            try
            {
                ModInfo info = api.ModLoader.GetMod("freeforge")?.Info;
                if (info == null) return;

                string locale = Lang.CurrentLocale ?? "";
                bool chinese = locale.StartsWith("zh", System.StringComparison.OrdinalIgnoreCase);

                info.Name = chinese ? "自由锻造" : "Free Forge";
                // 说明文字不再在这里覆盖：以前硬编码一份，改 modinfo.json 永远不生效，
                // 文案还停在"组装手柄"那个版本。现在只有名字按语言切，说明以 modinfo.json 为准。
            }
            catch (System.Exception e)
            {
                api.Logger.Warning("[freeforge] 本地化 mod 名称失败: " + e.Message);
            }
        }

        public override void StartClientSide(ICoreClientAPI api)
        {
            // 客户端补拾取：原版按方块格子走射线，砧外那半截永远拿不到选中
            AnvilFarPick.Api = api;

            // 钢桩砧（弯折台）：网络同步、砧上工件/框选渲染、按住左键拖动工件的 tick
            StakeAnvil.InitClient(api);
            StakeHammerPatch.Capi = api;
            api.Event.RegisterRenderer(new StakeRenderer(api), EnumRenderStage.Opaque, "freeforge-stake");
            api.Event.RegisterGameTickListener(StakeClientDrag.Tick, 20);

            // 切割台：网络同步、远距离拾取、工件/网格/划线预览渲染、锤子左键拖动移件、Z 撤销
            CuttingTable.InitClient(api);
            CuttingTablePick.Api = api;
            api.Event.RegisterRenderer(new CuttingTableRenderer(api), EnumRenderStage.Opaque, "freeforge-cuttingtable");
            api.Event.RegisterGameTickListener(CuttingClientDrag.Tick, 20);
            try
            {
                api.Input.RegisterHotKey("freeforge-cutundo", Loc.L("hotkey-cutundo"), GlKeys.Z, HotkeyType.GUIOrOtherControls);
                api.Input.SetHotKeyHandler("freeforge-cutundo", _ => { CuttingTableHotkeys.Undo(api); return true; });
            }
            catch (System.Exception e)
            {
                api.Logger.Warning("[freeforge] 切割台撤销快捷键注册失败: " + e.Message);
            }
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            // 各个功能的初始化都挂在这里
            AnvilFreeforge.Init(api);
            LoadedFeatures.Add("feature-forging");

            ForgeDemo.InitServer(api);
            LoadedFeatures.Add("feature-demo");

            StakeAnvil.InitServer(api);
            LoadedFeatures.Add("feature-stake");

            CuttingTable.InitServer(api);
            LoadedFeatures.Add("feature-cuttingtable");

            // 聊天指令一律由服务端收（客户端注册的 /refineui 根本不会被调用），
            // 所以这里接一下，再发消息让客户端把面板打开
            api.ChatCommands.Create("refineui")
                .WithDescription("打开精修面板（手持胚料时）")
                .RequiresPrivilege(Privilege.chat)
                .RequiresPlayer()
                .HandleWith(args =>
                {
                    if (args.Caller.Player is IServerPlayer sp) ForgeDemo.SendOpenRefineUi(sp);
                    return TextCommandResult.Success();
                });

            api.ChatCommands.Create("handleui")
                .WithDescription("打开刀柄组装位置 3D 预览（手持已淬火/已装柄胚料时）")
                .RequiresPrivilege(Privilege.chat)
                .RequiresPlayer()
                .HandleWith(args =>
                {
                    if (args.Caller.Player is IServerPlayer sp)
                        api.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(new OpenHandleUiMessage(), sp);
                    return TextCommandResult.Success();
                });

            // 导出要读客户端图集，只能在客户端跑，所以服务端收指令再让客户端动手
            api.ChatCommands.Create("freeforgeobj")
                .WithDescription("把手上这件导出成 .obj")
                .RequiresPrivilege(Privilege.chat)
                .RequiresPlayer()
                .HandleWith(args =>
                {
                    if (args.Caller.Player is IServerPlayer sp)
                        api.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(new ExportObjMessage(), sp);
                    return TextCommandResult.Success();
                });

            api.ChatCommands.Create("freeforge")
                .WithDescription(Loc.L("cmd-desc"))
                .WithAdditionalInformation(Loc.L("cmd-desc-info"))
                .RequiresPrivilege(Privilege.chat)
                .BeginSubCommand("flip")
                    .WithDescription(Loc.L("cmd-flip-desc"))
                    .RequiresPlayer()
                    .HandleWith(OnFlip)
                .EndSubCommand()
                .BeginSubCommand("size")
                    .WithDescription(Loc.L("cmd-size-desc"))
                    .WithAdditionalInformation(Loc.L("cmd-size-info"))
                    .RequiresPlayer()
                    .WithArgs(api.ChatCommands.Parsers.Float(Loc.L("arg-factor")))
                    .HandleWith(OnSize)
                .EndSubCommand()
                .BeginSubCommand("hand")
                    .WithDescription(Loc.L("cmd-hand-desc"))
                    .WithAdditionalInformation(Loc.L("cmd-hand-info"))
                    .RequiresPlayer()
                    .WithArgs(api.ChatCommands.Parsers.Float(Loc.L("arg-x")), api.ChatCommands.Parsers.Float(Loc.L("arg-y")), api.ChatCommands.Parsers.Float(Loc.L("arg-z")))
                    .HandleWith(OnHand)
                .EndSubCommand()
                .BeginSubCommand("handrot")
                    .WithDescription(Loc.L("cmd-handrot-desc"))
                    .WithAdditionalInformation(Loc.L("cmd-handrot-info"))
                    .RequiresPlayer()
                    .WithArgs(api.ChatCommands.Parsers.Float(Loc.L("arg-x")), api.ChatCommands.Parsers.Float(Loc.L("arg-y")), api.ChatCommands.Parsers.Float(Loc.L("arg-z")))
                    .HandleWith(OnHandRot)
                .EndSubCommand()
                .BeginSubCommand("handflip")
                    .WithDescription(Loc.L("cmd-handflip-desc"))
                    .WithAdditionalInformation(Loc.L("cmd-handflip-info"))
                    .RequiresPlayer()
                    .HandleWith(OnHandFlip)
                .EndSubCommand()
                .BeginSubCommand("posedef")
                    .WithDescription(Loc.L("cmd-posedef-desc"))
                    .WithAdditionalInformation(Loc.L("cmd-posedef-info"))
                    .RequiresPlayer()
                    .HandleWith(OnPoseDef)
                .EndSubCommand()
                .BeginSubCommand("rack")
                    .WithDescription(Loc.L("cmd-rack-desc"))
                    .WithAdditionalInformation(Loc.L("cmd-rack-info"))
                    .RequiresPlayer()
                    .WithArgs(api.ChatCommands.Parsers.Float(Loc.L("arg-x")), api.ChatCommands.Parsers.Float(Loc.L("arg-y")), api.ChatCommands.Parsers.Float(Loc.L("arg-z")), api.ChatCommands.Parsers.Float(Loc.L("arg-scale")))
                    .HandleWith(OnRack)
                .EndSubCommand()
                .BeginSubCommand("ground")
                    .WithDescription(Loc.L("cmd-ground-desc"))
                    .WithAdditionalInformation(Loc.L("cmd-ground-info"))
                    .RequiresPlayer()
                    .WithArgs(api.ChatCommands.Parsers.Float(Loc.L("arg-x")), api.ChatCommands.Parsers.Float(Loc.L("arg-y")), api.ChatCommands.Parsers.Float(Loc.L("arg-z")), api.ChatCommands.Parsers.Float(Loc.L("arg-pivotx")))
                    .HandleWith(OnGround)
                .EndSubCommand()
                .BeginSubCommand("shelf")
                    .WithDescription(Loc.L("cmd-shelf-desc"))
                    .WithAdditionalInformation(Loc.L("cmd-shelf-info"))
                    .RequiresPlayer()
                    .WithArgs(api.ChatCommands.Parsers.Float(Loc.L("arg-x")), api.ChatCommands.Parsers.Float(Loc.L("arg-y")), api.ChatCommands.Parsers.Float(Loc.L("arg-z")))
                    .HandleWith(OnShelf)
                .EndSubCommand()
                .BeginSubCommand("debug")
                    .WithDescription(Loc.L("cmd-debug-desc"))
                    .WithAdditionalInformation(Loc.L("cmd-debug-info"))
                    .RequiresPlayer()
                    .WithArgs(api.ChatCommands.Parsers.OptionalWord(Loc.L("arg-toggle")))
                    .HandleWith(OnDebug)
                .EndSubCommand()
                .BeginSubCommand("ui")
                    .WithDescription(Loc.L("cmd-ui-desc"))
                    .WithAdditionalInformation(Loc.L("cmd-ui-info"))
                    .RequiresPlayer()
                    .HandleWith(OnUi)
                .EndSubCommand()
                .BeginSubCommand("gui")
                    .WithDescription(Loc.L("cmd-gui-desc"))
                    .WithAdditionalInformation(Loc.L("cmd-gui-info"))
                    .RequiresPlayer()
                    .WithArgs(api.ChatCommands.Parsers.OptionalFloat(Loc.L("arg-x")), api.ChatCommands.Parsers.OptionalFloat(Loc.L("arg-y")),
                        api.ChatCommands.Parsers.OptionalFloat(Loc.L("arg-z")), api.ChatCommands.Parsers.OptionalFloat(Loc.L("arg-scale")))
                    .HandleWith(OnGui)
                .EndSubCommand()
                .BeginSubCommand("reset")
                    .WithDescription(Loc.L("cmd-reset-desc"))
                    .WithAdditionalInformation(Loc.L("cmd-reset-info"))
                    .RequiresPlayer()
                    .HandleWith(OnReset)
                .EndSubCommand()
                .BeginSubCommand("stats")
                    .WithDescription(Loc.L("cmd-stats-desc"))
                    .WithAdditionalInformation(Loc.L("cmd-stats-info"))
                    .RequiresPlayer()
                    .HandleWith(OnStats)
                .EndSubCommand()
                .BeginSubCommand("recalc")
                    .WithDescription(Loc.L("cmd-recalc-desc"))
                    .WithAdditionalInformation(Loc.L("cmd-recalc-info"))
                    .RequiresPlayer()
                    .HandleWith(OnRecalc)
                .EndSubCommand()
                .BeginSubCommand("mask")
                    .WithDescription("导出手上这件料的体素轮廓与精修掩码到文本，方便核对形状")
                    .RequiresPlayer()
                    .HandleWith(OnMask)
                .EndSubCommand()
                .BeginSubCommand("bend")
                    .WithDescription("看手上这把的弯折状态：不带参数打印分区/角度/待锻打队列，bend clear 退回直料")
                    .RequiresPlayer()
                    .WithArgs(api.ChatCommands.Parsers.OptionalWord("action"))
                    .HandleWith(OnBend)
                .EndSubCommand()
                .BeginSubCommand("geom")
                    .WithDescription(Loc.L("cmd-geom-desc"))
                    .WithAdditionalInformation(Loc.L("cmd-geom-info"))
                    .RequiresPlayer()
                    .WithArgs(api.ChatCommands.Parsers.OptionalWord("mode"))
                    .HandleWith(OnGeom)
                .EndSubCommand()
                .BeginSubCommand("edge")
                    .WithDescription("刃口参数：不带参数看全部，edge <键> <值> 就地调")
                    .RequiresPlayer()
                    .WithArgs(api.ChatCommands.Parsers.OptionalWord("key"), api.ChatCommands.Parsers.OptionalFloat("value"))
                    .HandleWith(OnEdge)
                .EndSubCommand()
                .BeginSubCommand("pose")
                    .WithDescription(Loc.L("cmd-pose-desc"))
                    .WithAdditionalInformation(Loc.L("cmd-pose-info"))
                    .RequiresPlayer()
                    .HandleWith(OnPose)
                .EndSubCommand()
                .BeginSubCommand("refine")
                    .WithDescription(Loc.L("cmd-refine-desc"))
                    .WithAdditionalInformation(Loc.L("cmd-refine-info"))
                    .RequiresPlayer()
                    .WithArgs(api.ChatCommands.Parsers.OptionalWord("points"))
                    .HandleWith(OnRefine)
                .EndSubCommand()
                .BeginSubCommand("anim")
                    .WithDescription(Loc.L("cmd-anim-desc"))
                    .WithAdditionalInformation(Loc.L("cmd-anim-info"))
                    .RequiresPlayer()
                    .WithArgs(api.ChatCommands.Parsers.OptionalWord(Loc.L("arg-animset")))
                    .HandleWith(OnAnim)
                .EndSubCommand()
                .HandleWith(OnStatus);
        }

        private static ItemSlot HeldWeapon(TextCommandCallingArgs args, out TextCommandResult error)
        {
            error = null;
            IServerPlayer player = args.Caller.Player as IServerPlayer;
            ItemSlot slot = player?.InventoryManager?.ActiveHotbarSlot;
            if (slot?.Itemstack?.Collectible == null || !(slot.Itemstack.Collectible is ItemForgedWeapon))
            {
                error = TextCommandResult.Error(Loc.L("err-hold-weapon"));
                return null;
            }
            return slot;
        }

        /// <summary>几何相关的命令要用这个：成品武器和胚料都吃同一套网格链。</summary>
        private static ItemSlot HeldForgeItem(TextCommandCallingArgs args, out TextCommandResult error)
        {
            error = null;
            IServerPlayer player = args.Caller.Player as IServerPlayer;
            ItemSlot slot = player?.InventoryManager?.ActiveHotbarSlot;
            if (slot?.Itemstack?.Collectible == null || !WeaponMeshBuilder.IsForgeItem(slot.Itemstack))
            {
                error = TextCommandResult.Error(Loc.L("err-hold-geom"));
                return null;
            }
            return slot;
        }

        /// <summary>命令版微调：直接写进手上这一把武器（或胚料）的属性，只影响这一件。</summary>
        private TextCommandResult SetHeldPose(TextCommandCallingArgs args, WeaponPoseKind kind)
        {
            ItemSlot slot = HeldForgeItem(args, out TextCommandResult err);
            if (err != null) return err;

            WeaponPose.SetValue(slot.Itemstack, kind, 0, (float)args[0]);
            WeaponPose.SetValue(slot.Itemstack, kind, 1, (float)args[1]);
            WeaponPose.SetValue(slot.Itemstack, kind, 2, (float)args[2]);
            slot.MarkDirty();

            return TextCommandResult.Success(Loc.L("msg-pose-set", args[0], args[1], args[2]));
        }

        private TextCommandResult OnHand(TextCommandCallingArgs args) => SetHeldPose(args, WeaponPoseKind.Hand);

        /// <summary>手持旋转：三个数是叠加在 90° 基准上的角度，和姿态面板的 RX/RY/RZ 是同一组值。</summary>
        private TextCommandResult OnHandRot(TextCommandCallingArgs args)
        {
            ItemSlot slot = HeldForgeItem(args, out TextCommandResult err);
            if (err != null) return err;

            WeaponPose.SetValue(slot.Itemstack, WeaponPoseKind.Hand, 3, (float)args[0]);
            WeaponPose.SetValue(slot.Itemstack, WeaponPoseKind.Hand, 4, (float)args[1]);
            WeaponPose.SetValue(slot.Itemstack, WeaponPoseKind.Hand, 5, (float)args[2]);
            slot.MarkDirty();

            return TextCommandResult.Success(Loc.L("msg-handrot-set", args[0], args[1], args[2]));
        }

        /// <summary>
        /// 把当前三套姿态（手持 / 工具架 / 地面）一起存成新物品的默认值（写进 freeforge-weaponpose.json）。
        /// 不要求手里一定拿着武器：会同时看手上那把、附近工具架上的那把和附近地面上的那把。
        /// </summary>
        private TextCommandResult OnPoseDef(TextCommandCallingArgs args)
        {
            IServerPlayer player = args.Caller.Player as IServerPlayer;
            if (player == null) return TextCommandResult.Error(Loc.L("err-ingame-only"));

            ForgeDemo.ServerApi.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(
                new WeaponPoseMessage { Target = 10 }, player);

            return TextCommandResult.Success();
        }

        /// <summary>把刃口朝向翻到宽度轴的另一面：只是把网格镜像一次，位置和尺寸都不动。</summary>
        private TextCommandResult OnHandFlip(TextCommandCallingArgs args)
        {
            ItemSlot slot = HeldForgeItem(args, out TextCommandResult err);
            if (err != null) return err;

            int next = WeaponGeometry.EffectiveMirror(slot.Itemstack) ? 0 : 1;
            slot.Itemstack.Attributes.SetInt(WeaponGeometry.MirrorAttr, next);
            WeaponMeshBuilder.BumpGeometryRevision(slot.Itemstack, slot);
            slot.MarkDirty();

            return TextCommandResult.Success(Loc.L("msg-handflip", next));
        }

        private TextCommandResult OnShelf(TextCommandCallingArgs args) => SetHeldPose(args, WeaponPoseKind.Shelf);

        /// <summary>
        /// 打印姿态数值：准星对着架子/地面上的武器执行，会同时打印"全局默认"和"这一把的属性值"，
        /// 客户端聊天栏和 client-main.log 各一份（日志那份方便直接抄进默认配置）。
        /// </summary>
        private TextCommandResult OnPose(TextCommandCallingArgs args)
        {
            IServerPlayer player = args.Caller.Player as IServerPlayer;
            if (player == null) return TextCommandResult.Error(Loc.L("err-ingame-only"));

            ForgeDemo.ServerApi.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(
                new WeaponPoseMessage { Target = 3 },
                player);
            return TextCommandResult.Success();
        }

        private TextCommandResult OnUi(TextCommandCallingArgs args)
        {
            IServerPlayer player = args.Caller.Player as IServerPlayer;
            if (player == null) return TextCommandResult.Error(Loc.L("err-ingame-only"));

            ForgeDemo.ServerApi.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(
                new WeaponPoseMessage { Target = 5 },
                player);

            return TextCommandResult.Success(Loc.L("msg-ui-opened"));
        }

        private TextCommandResult OnGui(TextCommandCallingArgs args)
        {
            IServerPlayer player = args.Caller.Player as IServerPlayer;
            if (player == null) return TextCommandResult.Error(Loc.L("err-ingame-only"));

            object a0 = args[0], a1 = args[1], a2 = args[2], a3 = args[3];
            if (a0 == null)
            {
                ForgeDemo.ServerApi.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(
                    new WeaponPoseMessage { Target = 9 }, player);
                return TextCommandResult.Success(Loc.L("msg-icon-printed"));
            }

            ForgeDemo.ServerApi.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(
                new WeaponPoseMessage
                {
                    Target = 8,
                    X = a0 is float x ? x : 0f,
                    Y = a1 is float y ? y : 0f,
                    Z = a2 is float z ? z : 0f,
                    A = a3 is float sc ? sc : 1f
                }, player);

            return TextCommandResult.Success(Loc.L("msg-icon-updated"));
        }

        private static readonly string[] PoseAttrs =
        {
            ItemForgedWeapon.HandXAttr, ItemForgedWeapon.HandYAttr, ItemForgedWeapon.HandZAttr,
            ItemForgedWeapon.HandRotXAttr, ItemForgedWeapon.HandRotYAttr, ItemForgedWeapon.HandRotZAttr,
            ItemForgedWeapon.HandFlipXAttr, ItemForgedWeapon.HandFlipYAttr,
            ItemForgedWeapon.RackXAttr, ItemForgedWeapon.RackYAttr, ItemForgedWeapon.RackZAttr, ItemForgedWeapon.RackScaleAttr,
            ItemForgedWeapon.RackRotXAttr, ItemForgedWeapon.RackRotYAttr, ItemForgedWeapon.RackRotZAttr,
            ItemForgedWeapon.ShelfXAttr, ItemForgedWeapon.ShelfYAttr, ItemForgedWeapon.ShelfZAttr,
            ItemForgedWeapon.ShelfRotXAttr, ItemForgedWeapon.ShelfRotYAttr, ItemForgedWeapon.ShelfRotZAttr,
            ItemForgedWeapon.GroundXAttr, ItemForgedWeapon.GroundYAttr, ItemForgedWeapon.GroundZAttr,
            ItemForgedWeapon.GroundOriginAttr,
            ItemForgedWeapon.GroundRotXAttr, ItemForgedWeapon.GroundRotYAttr, ItemForgedWeapon.GroundRotZAttr,
            ItemForgedWeapon.PivotXAttr, ItemForgedWeapon.PivotYAttr, ItemForgedWeapon.PivotZAttr
        };

        /// <summary>把手上的这一把的姿态数值全部清掉，让它回到默认值（对齐修正后需要重调时用）。</summary>
        private TextCommandResult OnReset(TextCommandCallingArgs args)
        {
            ItemSlot slot = HeldForgeItem(args, out TextCommandResult err);
            if (err != null) return err;

            foreach (string attr in PoseAttrs) slot.Itemstack.Attributes.RemoveAttribute(attr);
            slot.MarkDirty();

            return TextCommandResult.Success(Loc.L("msg-reset"));
        }

        private TextCommandResult OnDebug(TextCommandCallingArgs args)        {
            IServerPlayer player = args.Caller.Player as IServerPlayer;
            if (player == null) return TextCommandResult.Error(Loc.L("err-ingame-only"));

            string word = args[0] is string s ? s.Trim().ToLowerInvariant() : "";
            float mode = word == "on" || word == "开" || word == "1" ? 1f
                : word == "off" || word == "关" || word == "0" ? 2f : 0f;

            ForgeDemo.ServerApi.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(
                new WeaponPoseMessage { Target = 7, X = mode },
                player);

            // 服务端也跟一份：裁切日志是服务端打的，客户端那份只管姿态数值
            if (mode == 1f) ForgeDemo.StrokeLog = true;
            else if (mode == 2f) ForgeDemo.StrokeLog = false;
            else ForgeDemo.StrokeLog = !ForgeDemo.StrokeLog;

            return TextCommandResult.Success(Loc.L(mode == 1f ? "msg-debug-on" : mode == 2f ? "msg-debug-off" : "msg-debug-toggle"));
        }

        private TextCommandResult OnRack(TextCommandCallingArgs args)
        {
            ItemSlot slot = HeldWeapon(args, out TextCommandResult err);
            if (err != null) return err;

            WeaponPose.SetValue(slot.Itemstack, WeaponPoseKind.Rack, 0, (float)args[0]);
            WeaponPose.SetValue(slot.Itemstack, WeaponPoseKind.Rack, 1, (float)args[1]);
            WeaponPose.SetValue(slot.Itemstack, WeaponPoseKind.Rack, 2, (float)args[2]);
            slot.Itemstack.Attributes.SetFloat(ItemForgedWeapon.RackScaleAttr, (float)args[3]);
            slot.MarkDirty();

            return TextCommandResult.Success(Loc.L("msg-rack-set", args[0], args[1], args[2], args[3]));
        }

        private TextCommandResult OnGround(TextCommandCallingArgs args)
        {
            ItemSlot slot = HeldWeapon(args, out TextCommandResult err);
            if (err != null) return err;

            WeaponPose.SetValue(slot.Itemstack, WeaponPoseKind.Ground, 0, (float)args[0]);
            WeaponPose.SetValue(slot.Itemstack, WeaponPoseKind.Ground, 1, (float)args[1]);
            WeaponPose.SetValue(slot.Itemstack, WeaponPoseKind.Ground, 2, (float)args[2]);
            slot.Itemstack.Attributes.SetFloat(ItemForgedWeapon.GroundOriginAttr, (float)args[3]);
            slot.MarkDirty();

            return TextCommandResult.Success(Loc.L("msg-ground-set", args[0], args[1], args[2], args[3]));
        }

        private TextCommandResult OnSize(TextCommandCallingArgs args)
        {
            IServerPlayer player = args.Caller.Player as IServerPlayer;
            ItemSlot slot = player?.InventoryManager?.ActiveHotbarSlot;
            if (slot?.Itemstack?.Collectible == null || !(slot.Itemstack.Collectible is ItemForgedWeapon))
            {
                return TextCommandResult.Error(Loc.L("err-hold-weapon"));
            }

            float size = (float)args[0];
            if (size < 0.3f || size > 3f) return TextCommandResult.Error(Loc.L("err-size-range"));

            slot.Itemstack.Attributes.SetFloat(ItemForgedWeapon.SizeAttr, size);
            slot.MarkDirty();
            return TextCommandResult.Success(Loc.L("msg-size-set", size.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)));
        }

        private TextCommandResult OnFlip(TextCommandCallingArgs args)
        {
            IServerPlayer player = args.Caller.Player as IServerPlayer;
            ItemSlot slot = player?.InventoryManager?.ActiveHotbarSlot;
            if (slot?.Itemstack?.Collectible == null || !(slot.Itemstack.Collectible is ItemForgedWeapon))
            {
                return TextCommandResult.Error(Loc.L("err-hold-weapon"));
            }

            int cur = slot.Itemstack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0);
            slot.Itemstack.Attributes.SetInt(ItemForgedWeapon.FlipAttr, cur == 0 ? 1 : 0);
            slot.MarkDirty();

            return TextCommandResult.Success(Loc.L("msg-flip"));
        }

        /// <summary>按当前数值表把手上这把的三个数值重算一遍，覆盖掉旧的快照。</summary>
        private TextCommandResult OnRecalc(TextCommandCallingArgs args)
        {
            ItemSlot slot = HeldWeapon(args, out TextCommandResult err);
            if (err != null) return err;

            ItemForgedWeapon.RecomputeStats(slot.Itemstack);
            slot.MarkDirty();

            return TextCommandResult.Success(ItemForgedWeapon.Describe(slot.Itemstack));
        }

        /// <summary>
        /// 弯折状态查询 / 清理：
        ///   /freeforge bend          打印手上这把"生效分区几段、几段带角度、最大角度、待锻打几段、已敲几下"
        ///   /freeforge bend clear    清掉待锻打队列 + 已生效分区，这把外形退回直料
        /// 用来分辨"手上看着弯"到底是数据真弯了，还是网格缓存/旧存档带进来的。
        /// </summary>
        private TextCommandResult OnBend(TextCommandCallingArgs args)
        {
            ItemSlot slot = HeldForgeItem(args, out TextCommandResult err);
            if (err != null) return err;

            ItemStack stack = slot.Itemstack;
            if (stack?.Attributes == null) return TextCommandResult.Error(Loc.L("err-hold-geom"));

            string action = (args[0] as string)?.Trim().ToLowerInvariant();
            if (action == "clear")
            {
                WeaponBends.ClearPending(stack);
                WeaponSections.Save(stack, null);
                WeaponMeshBuilder.BumpGeometryRevision(stack);
                slot.MarkDirty();
                return TextCommandResult.Success("已清掉未锻打的弯折记录与已生效分区，这件退回直料外形");
            }

            var sb = new System.Text.StringBuilder();
            List<WeaponSections.Sec> secs = WeaponSections.Load(stack);
            int bent = 0;
            float maxAbs = 0f;
            for (int i = 0; i < secs.Count; i++)
            {
                float a = Math.Abs(secs[i].Angle);
                if (a > 0.01f) bent++;
                if (a > maxAbs) maxAbs = a;
            }

            int pending = WeaponBends.PendingCount(stack);
            int hits = stack.Attributes.GetInt(WeaponBends.HitsAttr, 0);
            sb.AppendLine(string.Format("生效分区 {0} 段，其中带角度 {1} 段，最大 {2:0.#}°；待锻打 {3} 段，已敲 {4}/{5} 下",
                secs.Count, bent, maxAbs, pending, hits, WeaponBends.HitsPerBend));

            int show = Math.Min(secs.Count, 8);
            for (int i = 0; i < show; i++)
            {
                WeaponSections.Sec s = secs[i];
                sb.AppendLine(string.Format("  #{0} x{1}~{2} z{3}~{4} 角度{5:0.#}° 位移({6:0.#},{7:0.#}) 父{8}",
                    i, s.X0, s.X1, s.Z0, s.Z1, s.Angle, s.OffX, s.OffZ, s.Parent));
            }
            if (secs.Count > show) sb.AppendLine("  …共 " + secs.Count + " 段");

            return TextCommandResult.Success(sb.ToString());
        }

        /// <summary>打印手上这把武器的三个数值，用来核对数值表跑通没有。</summary>
        private TextCommandResult OnStats(TextCommandCallingArgs args)
        {
            ItemSlot slot = HeldWeapon(args, out TextCommandResult err);
            if (err != null) return err;

            return TextCommandResult.Success(ItemForgedWeapon.Describe(slot.Itemstack));
        }

        /// <summary>
        /// 几何层查看 / 切换：
        ///   /freeforge geom            打印这一把的尺寸、体素数、1/64 掩码覆盖率、哈希与当前模式
        ///   /freeforge geom smooth     这一把改用平滑网格
        ///   /freeforge geom voxel      这一把退回方块网格
        /// 只写这一把的属性，不动全局配置。
        /// </summary>
        /// <summary>
        /// 把手上这件料的轮廓导成文本：体素那一层逐格数厚度，精修掩码按 1/4 体素摊开画。
        /// 只为了让"我明明留了刀茎"这种事能拿数字对质，不再靠猜。
        /// </summary>
        private TextCommandResult OnMask(TextCommandCallingArgs args)
        {
            ItemSlot slot = HeldForgeItem(args, out TextCommandResult err);
            if (err != null) return err;

            ItemStack stack = slot.Itemstack;
            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            if (voxels == null) return TextCommandResult.Error(Loc.L("err-hold-geom"));

            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0),
                WeaponMeshBuilder.SizeFor(stack));
            if (!p.Valid) return TextCommandResult.Error(Loc.L("err-hold-geom"));

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(string.Format(
                "# len={0} wid={1} thk={2} minY={3} maxY={4} size={5} stage={6} mode={7}",
                p.Len, p.Wid, p.Thk, p.MinY, p.MaxY, p.Size,
                ForgeDemo.GetStage(stack), WeaponMeshBuilder.ModeOf(stack)));

            sb.AppendLine("# voxels：一格一个字符，数字=该列厚度方向有几格料，. = 空（上=宽度大端）");
            for (int vz = p.Wid - 1; vz >= 0; vz--)
            {
                for (int vx = 0; vx < p.Len; vx++)
                {
                    int c = 0;
                    for (int vy = 0; vy < p.DimY; vy++)
                        if (p.Voxels[vx, vy, vz] != 0) c++;
                    sb.Append(c <= 0 ? '.' : (char)('0' + Math.Min(c, 9)));
                }
                sb.AppendLine();
            }

            WeaponGeometry.Mask2D refined = WeaponRefine.LoadMask(stack, voxels, p);
            if (refined != null)
            {
                sb.AppendLine(string.Format("# refined mask {0}x{1}（1/4 体素，# = 有料，o = 已磨掉）", refined.W, refined.H));
                for (int vz = refined.H - 1; vz >= 0; vz--)
                {
                    for (int vx = 0; vx < refined.W; vx++) sb.Append(refined.Get(vx, vz) ? '#' : 'o');
                    sb.AppendLine();
                }
            }
            else
            {
                sb.AppendLine("# 没有精修掩码（属性里没存）");
            }

            string dir = GamePaths.DataPath + "/FreeforgeExport";
            System.IO.Directory.CreateDirectory(dir);
            string file = dir + "/mask-" + DateTime.Now.ToString("MMdd-HHmmss") + ".txt";
            System.IO.File.WriteAllText(file, sb.ToString());

            return TextCommandResult.Success(string.Format(
                "已导出 {0}（长 {1} × 宽 {2} × 厚 {3} 体素）", file, p.Len, p.Wid, p.Thk));
        }

        private TextCommandResult OnGeom(TextCommandCallingArgs args)
        {
            ItemSlot slot = HeldForgeItem(args, out TextCommandResult err);
            if (err != null) return err;

            string mode = args[0] as string;
            if (!string.IsNullOrEmpty(mode))
            {
                mode = mode.ToLowerInvariant();
                if (mode != WeaponGeometry.ModeVoxel && mode != WeaponGeometry.ModeSmooth)
                {
                    return TextCommandResult.Error(Loc.L("err-geom-mode"));
                }
                slot.Itemstack.Attributes.SetString(WeaponGeometry.RenderModeAttr, mode);
                slot.MarkDirty();
                return TextCommandResult.Success(Loc.L("msg-geom-mode", mode));
            }

            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(slot.Itemstack);
            if (voxels == null) return TextCommandResult.Error(Loc.L("err-hold-geom"));

            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                slot.Itemstack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0),
                WeaponMeshBuilder.SizeFor(slot.Itemstack));
            if (!p.Valid) return TextCommandResult.Error(Loc.L("err-hold-geom"));

            WeaponGeometry.Mask2D mask = WeaponGeometry.Mask2D.FromPacked(p);
            string cur = slot.Itemstack.Attributes.GetString(WeaponGeometry.RenderModeAttr, null)
                ?? WeaponBalance.Cfg?.geometry?.renderMode
                ?? WeaponGeometry.ModeVoxel;

            return TextCommandResult.Success(Loc.L("msg-geom",
                p.Len, p.Wid, p.Thk, p.VoxelCount, mask.Count,
                p.Len * WeaponGeometry.SubDiv, p.Wid * WeaponGeometry.SubDiv,
                WeaponGeometry.Hash(p, cur), cur, WeaponMeshBuilder.RevOf(slot.Itemstack)));
        }

        /// <summary>
        /// 刃口参数就地调：不带参数列出全部；`edge 键 值` 改一个并立刻重建手上这把的网格；
        /// `edge save` 写进 ModConfig，下次进游戏也生效。
        /// </summary>
        private TextCommandResult OnEdge(TextCommandCallingArgs args)
        {
            RefineBalance rb = WeaponBalance.Cfg?.refine;
            if (rb == null) return TextCommandResult.Error("[freeforge] 数值表还没载入");

            string key = (args[0] as string)?.Trim();
            if (string.IsNullOrEmpty(key)) return TextCommandResult.Success(EdgeDump(rb));

            if (key.Equals("save", System.StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    JObject over = WeaponBalance.Api?.LoadModConfig<JObject>(WeaponBalance.OverrideFile) ?? new JObject();
                    over["refine"] = JObject.FromObject(rb);
                    WeaponBalance.Api?.StoreModConfig(over, WeaponBalance.OverrideFile);
                    return TextCommandResult.Success("[freeforge] 刃口参数已存入 " + WeaponBalance.OverrideFile);
                }
                catch (System.Exception e)
                {
                    return TextCommandResult.Error("[freeforge] 保存失败: " + e.Message);
                }
            }

            System.Reflection.FieldInfo fi = typeof(RefineBalance).GetField(key,
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            if (fi == null)
            {
                return TextCommandResult.Error("[freeforge] 没有这个参数：" + key + "\n" + EdgeDump(rb));
            }

            float? v = args[1] as float?;
            if (v == null)
            {
                return TextCommandResult.Error("[freeforge] 用法：/freeforge edge " + key + " <数值>\n" + EdgeDump(rb));
            }

            if (fi.FieldType == typeof(float)) fi.SetValue(rb, v.Value);
            else if (fi.FieldType == typeof(int)) fi.SetValue(rb, (int)System.Math.Round(v.Value));
            else return TextCommandResult.Error("[freeforge] " + key + " 不是数值参数");

            // 手上这把的几何修订号 +1，网格下一帧按新参数重建，不用重进世界
            ItemSlot slot = HeldForgeItem(args, out _);
            if (slot?.Itemstack != null) WeaponMeshBuilder.BumpGeometryRevision(slot.Itemstack, slot);

            return TextCommandResult.Success("[freeforge] " + key + " = " + fi.GetValue(rb) + "\n" + EdgeDump(rb));
        }

        private static string EdgeDump(RefineBalance rb)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append("[freeforge] 刃口参数（/freeforge edge <键> <值> 调，edge save 存档）");
            foreach (System.Reflection.FieldInfo f in typeof(RefineBalance).GetFields(
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                sb.Append("\n  ").Append(f.Name).Append(" = ").Append(f.GetValue(rb));
            }
            return sb.ToString();
        }

        /// <summary>
        /// 挥砍动作组：不带参数弹选择框；带 id 直接写（sword/axe/club/knife/spear/falx/default）。
        /// </summary>
        private TextCommandResult OnAnim(TextCommandCallingArgs args)
        {
            IServerPlayer player = args.Caller.Player as IServerPlayer;
            if (player == null) return TextCommandResult.Error(Loc.L("err-ingame-only"));

            ItemSlot slot = HeldWeapon(args, out TextCommandResult err);
            if (err != null) return err;

            string id = args[0] is string s ? s.Trim() : null;
            if (string.IsNullOrEmpty(id))
            {
                ForgeDemo.ServerApi.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(
                    new OpenSwingPickerMessage(), player);
                return TextCommandResult.Success();
            }

            string displayName;
            if (!SwingAnimationSets.Apply(slot, id, out displayName))
            {
                return TextCommandResult.Error(Loc.L("err-anim-set"));
            }
            return TextCommandResult.Success(Loc.L("msg-anim-set", displayName));
        }

        /// <summary>
        /// 精修（第一期只有命令入口，面板在 0.7.0）：
        ///   /freeforge refine                     打印这套料的网格尺寸、体积与剩余可磨量
        ///   /freeforge refine keep;点;点;点...     提交一条折线，1/64 网格坐标，"x,z" 一对
        /// 第一段是保留侧（光标所在的格子），后面是折线顶点（至少三个），首尾自动闭合。
        /// </summary>
        private TextCommandResult OnRefine(TextCommandCallingArgs args)
        {
            ItemSlot slot = HeldForgeItem(args, out TextCommandResult err);
            if (err != null) return err;
            ItemStack stack = slot.Itemstack;

            string spec = args[0] as string;
            if (string.IsNullOrEmpty(spec))
            {
                WeaponRefine.Outcome m = WeaponRefine.Measure(stack);
                if (!m.Ok) return TextCommandResult.Error(Loc.L(m.ErrorKey));

                byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
                WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                    stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0),
                    WeaponMeshBuilder.SizeFor(stack));

                int baseline = stack.Attributes.GetInt(WeaponRefine.BaseSubAttr, 0);
                if (baseline <= 0) baseline = m.BeforeSub;

                return TextCommandResult.Success(Loc.L("msg-refine-info",
                    p.Len, p.Wid, m.GridW, m.GridH,
                    m.BeforeVoxels, m.BeforeSub, baseline, m.AllowanceSub));
            }

            string[] parts = spec.Split(';');
            if (parts.Length < 4) return TextCommandResult.Error(Loc.L("err-refine-points"));

            int keepX, keepZ;
            if (!TryPoint(parts[0], out keepX, out keepZ)) return TextCommandResult.Error(Loc.L("err-refine-points"));

            int n = parts.Length - 1;
            int[] xs = new int[n], zs = new int[n];
            for (int i = 0; i < n; i++)
            {
                if (!TryPoint(parts[i + 1], out xs[i], out zs[i])) return TextCommandResult.Error(Loc.L("err-refine-points"));
            }

            WeaponRefine.Outcome o = WeaponRefine.Apply(stack, xs, zs, keepX, keepZ);
            if (!o.Ok)
            {
                if (o.ErrorKey == "err-refine-limit")
                {
                    slot.MarkDirty();
                    return TextCommandResult.Error(Loc.L("err-refine-limit", o.AllowanceSub));
                }
                return TextCommandResult.Error(Loc.L(o.ErrorKey, o.GridW, o.GridH));
            }

            slot.MarkDirty();
            ForgeDemo.ServerApi?.Logger?.Notification("[freeforge] 精修写完：磨掉 {0} 子格，掩码已写入物品属性（网格 {1}×{2}）",
                o.RemovedSub, o.GridW, o.GridH);

            // 槽位标脏在本项目里没能让客户端手上那一份跟着变，
            // 所以再把整棵属性直接推过去一份，客户端拿到就替换并重建网格。
            if (args.Caller.Player is IServerPlayer sp && ForgeDemo.ServerApi != null)
            {
                byte[] data = ((Vintagestory.API.Datastructures.TreeAttribute)stack.Attributes).ToBytes();
                ForgeDemo.ServerApi.Network.GetChannel(ForgeDemo.ChannelName)
                    .SendPacket(new RefineSyncMessage { Data = data }, sp);
            }
            return TextCommandResult.Success(Loc.L("msg-refine",
                o.RemovedSub, ((float)o.RemovedSub / WeaponGeometry.SubDiv).ToString("0.##"),
                o.BeforeSub, o.AfterSub, o.AllowanceSub));
        }

        private static bool TryPoint(string text, out int x, out int z)
        {
            x = z = 0;
            string[] pair = text.Trim().Split(',');
            return pair.Length == 2 && int.TryParse(pair[0], out x) && int.TryParse(pair[1], out z);
        }

        private TextCommandResult OnStatus(TextCommandCallingArgs args)
        {
            string features;
            if (LoadedFeatures.Count == 0) features = Loc.L("feature-none");
            else
            {
                string sep = Loc.L("feature-sep");
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                for (int i = 0; i < LoadedFeatures.Count; i++)
                {
                    if (i > 0) sb.Append(sep);
                    sb.Append(Loc.L(LoadedFeatures[i]));
                }
                features = sb.ToString();
            }

            return TextCommandResult.Success(Loc.L("status-line", Mod.Info.Version, features));
        }
    }
}



