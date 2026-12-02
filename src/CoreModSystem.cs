using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace Freeforge
{
    /// <summary>
    /// 核心系统：只负责注册自检命令，用来确认 mod 被正常加载。
    /// 每个功能各自一个文件/ModSystem，不写在这里。
    /// </summary>
    public class CoreModSystem : ModSystem
    {
        public static readonly List<string> LoadedFeatures = new List<string>();

        public override void Start(ICoreAPI api)
        {
            // 成品武器有自己的物品类：体素外观 + 原版剑的坐标约定
            api.RegisterItemClass("ItemForgedWeapon", typeof(ItemForgedWeapon));
            LocalizeModInfo(api);

            // 客户端补拾取需要 api 句柄，这里就先拿好（StartClientSide 不一定先于补丁触发）
            if (api is ICoreClientAPI capi) AnvilFarPick.Api = capi;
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
                info.Description = chinese
                    ? "在武器砧上自由锻打，胚料形状就是你敲出来的形状；打磨开刃、组装手柄、命名、淬火成刀。成品保留体素外形，可挂工具架、摆地面、上书架。"
                    : "Free-form forging on the weapon anvil: the billet keeps the exact shape you hammered. Then sharpen, add a handle, name it and quench it into a weapon that stays voxel-shaped and can hang on a tool rack, lie on the ground or sit on a shelf.";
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
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            // 各个功能的初始化都挂在这里
            AnvilFreeforge.Init(api);
            LoadedFeatures.Add("feature-forging");

            ForgeDemo.InitServer(api);
            LoadedFeatures.Add("feature-demo");

            // 自检：确认胚料物品真的注册上了
            foreach (string metal in new[] { "copper", "tinbronze", "iron", "steel" })
            {
                Item item = api.World.GetItem(new AssetLocation("freeforge:" + AnvilFreeforge.BilletPrefix + metal));
                api.Logger.Notification("[freeforge] {0}{1} => {2}",
                    AnvilFreeforge.BilletPrefix, metal, item == null ? "缺失" : item.GetType().Name);
            }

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

        /// <summary>命令版微调：直接写进手上这一把武器的属性，只影响这一把。</summary>
        private TextCommandResult SetHeldPose(TextCommandCallingArgs args, WeaponPoseKind kind)
        {
            ItemSlot slot = HeldWeapon(args, out TextCommandResult err);
            if (err != null) return err;

            WeaponPose.SetValue(slot.Itemstack, kind, 0, (float)args[0]);
            WeaponPose.SetValue(slot.Itemstack, kind, 1, (float)args[1]);
            WeaponPose.SetValue(slot.Itemstack, kind, 2, (float)args[2]);
            slot.MarkDirty();

            return TextCommandResult.Success(Loc.L("msg-pose-set", args[0], args[1], args[2]));
        }

        private TextCommandResult OnHand(TextCommandCallingArgs args) => SetHeldPose(args, WeaponPoseKind.Hand);

        private TextCommandResult OnShelf(TextCommandCallingArgs args) => SetHeldPose(args, WeaponPoseKind.Shelf);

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
            ItemForgedWeapon.RackXAttr, ItemForgedWeapon.RackYAttr, ItemForgedWeapon.RackZAttr, ItemForgedWeapon.RackScaleAttr,
            ItemForgedWeapon.ShelfXAttr, ItemForgedWeapon.ShelfYAttr, ItemForgedWeapon.ShelfZAttr,
            ItemForgedWeapon.GroundXAttr, ItemForgedWeapon.GroundYAttr, ItemForgedWeapon.GroundZAttr, ItemForgedWeapon.GroundOriginAttr
        };

        /// <summary>把手上的这一把的姿态数值全部清掉，让它回到默认值（对齐修正后需要重调时用）。</summary>
        private TextCommandResult OnReset(TextCommandCallingArgs args)
        {
            ItemSlot slot = HeldWeapon(args, out TextCommandResult err);
            if (err != null) return err;

            foreach (string attr in PoseAttrs) slot.Itemstack.Attributes.RemoveAttribute(attr);
            slot.MarkDirty();

            return TextCommandResult.Success(Loc.L("msg-reset"));
        }

        private TextCommandResult OnDebug(TextCommandCallingArgs args)
        {
            IServerPlayer player = args.Caller.Player as IServerPlayer;
            if (player == null) return TextCommandResult.Error(Loc.L("err-ingame-only"));

            string word = args[0] is string s ? s.Trim().ToLowerInvariant() : "";
            float mode = word == "on" || word == "开" || word == "1" ? 1f
                : word == "off" || word == "关" || word == "0" ? 2f : 0f;

            ForgeDemo.ServerApi.Network.GetChannel(ForgeDemo.ChannelName).SendPacket(
                new WeaponPoseMessage { Target = 7, X = mode },
                player);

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
