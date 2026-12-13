using System.Globalization;
using Newtonsoft.Json.Linq;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Freeforge
{
    /// <summary>服务端 → 客户端的姿态数值 / 刷新指令。Target：0 工具架，1 地面，2 手持，3 打印数值，4 书架，5 开 UI，6 刷新某个方块。</summary>
    [ProtoContract]
    public class WeaponPoseMessage : INetworkMessage
    {
        [ProtoMember(1)]
        public int Target { get; set; }

        [ProtoMember(2)]
        public float X { get; set; }

        [ProtoMember(3)]
        public float Y { get; set; }

        [ProtoMember(4)]
        public float Z { get; set; }

        [ProtoMember(5)]
        public float A { get; set; }
    }

    /// <summary>UI 的一次按键：调哪套、哪个轴、目标绝对值，以及对着哪个方块的哪个格子。</summary>
    [ProtoContract]
    public class WeaponPoseAdjustMessage : INetworkMessage
    {
        [ProtoMember(1)]
        public int Kind { get; set; }

        [ProtoMember(2)]
        public int Axis { get; set; }

        [ProtoMember(3)]
        public float Value { get; set; }

        [ProtoMember(4)]
        public int Bx { get; set; }

        [ProtoMember(5)]
        public int By { get; set; }

        [ProtoMember(6)]
        public int Bz { get; set; }

        [ProtoMember(7)]
        public int SelIndex { get; set; }
    }

    public enum WeaponPoseKind
    {
        Rack = 0,
        Ground = 1,
        Shelf = 4,
        Hand = 2
    }

    /// <summary>全局默认值，存在 ModConfig 目录。单把武器的微调不写这里，只写那把武器自己的属性。</summary>
    public class WeaponPoseConfig
    {
        public float HandX { get; set; } = WeaponPose.HandXDefault;
        public float HandY { get; set; } = WeaponPose.HandYDefault;
        public float HandZ { get; set; } = WeaponPose.HandZDefault;

        public float RackX { get; set; } = WeaponPose.RackXDefault;
        public float RackY { get; set; } = WeaponPose.RackYDefault;
        public float RackZ { get; set; } = WeaponPose.RackZDefault;
        public float RackScale { get; set; } = WeaponPose.RackScaleDefault;

        public float GroundX { get; set; } = WeaponPose.GroundXDefault;
        public float GroundY { get; set; } = WeaponPose.GroundYDefault;
        public float GroundZ { get; set; } = WeaponPose.GroundZDefault;
        public float GroundOriginX { get; set; } = WeaponPose.GroundOriginXDefault;

        public float ShelfX { get; set; } = WeaponPose.ShelfXDefault;
        public float ShelfY { get; set; } = WeaponPose.ShelfYDefault;
        public float ShelfZ { get; set; } = WeaponPose.ShelfZDefault;

        /// <summary>物品栏图标（GUI）的额外位移与缩放，让整把武器在格子里居中。</summary>
        public float GuiX { get; set; } = WeaponPose.GuiXDefault;
        public float GuiY { get; set; } = WeaponPose.GuiYDefault;
        public float GuiZ { get; set; } = WeaponPose.GuiZDefault;
        public float GuiScale { get; set; } = WeaponPose.GuiScaleDefault;

        /// <summary>调试模式：开着的时候每次按 UI 都会把数值打到聊天栏。</summary>
        public bool Debug { get; set; } = false;
    }

    public static class WeaponPose
    {
        // 手持：实测调出来的值，也是新武器的默认值
        public const float HandXDefault = -0.5f;
        public const float HandYDefault = 0.3f;
        public const float HandZDefault = -0.04f;

        // 工具架：实测调好的值
        public const float RackXDefault = -1.5f;
        public const float RackYDefault = 0.8f;
        public const float RackZDefault = -0.65f;
        public const float RackScaleDefault = 1.66f;

        // 地面：按实测调好的数值
        public const float GroundXDefault = -0.8f;
        public const float GroundYDefault = 0.2f;
        public const float GroundZDefault = -0.6f;
        public const float GroundOriginXDefault = 1.25f;

        // 物品栏图标：实测调好的位移与缩放（让整把武器在格子里居中）
        public const float GuiXDefault = -5f;
        public const float GuiYDefault = -33f;
        public const float GuiZDefault = 0f;
        public const float GuiScaleDefault = 1.5f;

        // 书架：先跟工具架一致
        public const float ShelfXDefault = RackXDefault;
        public const float ShelfYDefault = RackYDefault;
        public const float ShelfZDefault = RackZDefault;

        public const float Step = 0.05f;

        private const string ConfigFile = "freeforge-weaponpose.json";

        public static WeaponPoseConfig Cfg = new WeaponPoseConfig();

        private static bool defaultsWritten = false;

        public static void Load(ICoreClientAPI capi)
        {
            WeaponPoseConfig loaded = capi.LoadModConfig<WeaponPoseConfig>(ConfigFile);
            if (loaded != null) Cfg = loaded;
            defaultsWritten = false;
        }

        public static void Save(ICoreClientAPI capi)
        {
            capi.StoreModConfig(Cfg, ConfigFile);
        }

        /// <summary>这一把武器在某一套姿态里，某个轴当前实际用的是多少（没有自己的值就取默认）。</summary>
        public static float CurrentValue(ItemStack stack, WeaponPoseKind kind, int axis)
        {
            switch (kind)
            {
                case WeaponPoseKind.Hand:
                    return axis == 0 ? A(stack, ItemForgedWeapon.HandXAttr, Cfg.HandX)
                         : axis == 1 ? A(stack, ItemForgedWeapon.HandYAttr, Cfg.HandY)
                         : A(stack, ItemForgedWeapon.HandZAttr, Cfg.HandZ);
                case WeaponPoseKind.Rack:
                    return axis == 0 ? A(stack, ItemForgedWeapon.RackXAttr, Cfg.RackX)
                         : axis == 1 ? A(stack, ItemForgedWeapon.RackYAttr, Cfg.RackY)
                         : A(stack, ItemForgedWeapon.RackZAttr, Cfg.RackZ);
                case WeaponPoseKind.Shelf:
                    return axis == 0 ? A(stack, ItemForgedWeapon.ShelfXAttr, Cfg.ShelfX)
                         : axis == 1 ? A(stack, ItemForgedWeapon.ShelfYAttr, Cfg.ShelfY)
                         : A(stack, ItemForgedWeapon.ShelfZAttr, Cfg.ShelfZ);
                default:
                    return axis == 0 ? A(stack, ItemForgedWeapon.GroundXAttr, Cfg.GroundX)
                         : axis == 1 ? A(stack, ItemForgedWeapon.GroundYAttr, Cfg.GroundY)
                         : A(stack, ItemForgedWeapon.GroundZAttr, Cfg.GroundZ);
            }
        }

        /// <summary>把某个轴的数值写进这一把武器自己的属性里（只影响这一个物品堆叠）。</summary>
        public static void SetValue(ItemStack stack, WeaponPoseKind kind, int axis, float value)
        {
            if (stack?.Attributes == null) return;

            switch (kind)
            {
                case WeaponPoseKind.Hand:
                    stack.Attributes.SetFloat(axis == 0 ? ItemForgedWeapon.HandXAttr : axis == 1 ? ItemForgedWeapon.HandYAttr : ItemForgedWeapon.HandZAttr, value);
                    break;
                case WeaponPoseKind.Rack:
                    stack.Attributes.SetFloat(axis == 0 ? ItemForgedWeapon.RackXAttr : axis == 1 ? ItemForgedWeapon.RackYAttr : ItemForgedWeapon.RackZAttr, value);
                    break;
                case WeaponPoseKind.Shelf:
                    stack.Attributes.SetFloat(axis == 0 ? ItemForgedWeapon.ShelfXAttr : axis == 1 ? ItemForgedWeapon.ShelfYAttr : ItemForgedWeapon.ShelfZAttr, value);
                    break;
                default:
                    stack.Attributes.SetFloat(axis == 0 ? ItemForgedWeapon.GroundXAttr : axis == 1 ? ItemForgedWeapon.GroundYAttr : ItemForgedWeapon.GroundZAttr, value);
                    break;
            }
        }

        private static float A(ItemStack stack, string key, float fallback)
        {
            return stack?.Attributes == null ? fallback : stack.Attributes.GetFloat(key, fallback);
        }

        /// <summary>
        /// 物品模板上的四个摆放变换键全部改写成单位变换：具体姿态改成在网格里烘进去，
        /// 这样每把武器各管各的，模板层面不再有任何共享数值，原版物品更不会被牵动。
        /// </summary>
        public static void Apply(ICoreClientAPI capi)
        {
            if (defaultsWritten) return;
            defaultsWritten = true;

            string identity = "{"
                + "\"translation\":{\"x\":0,\"y\":0,\"z\":0},"
                + "\"rotation\":{\"x\":0,\"y\":0,\"z\":0},"
                + "\"origin\":{\"x\":0.5,\"y\":0.5,\"z\":0.5},"
                + "\"scaleXYZ\":{\"x\":1,\"y\":1,\"z\":1}}";

            int count = 0;
            foreach (CollectibleObject obj in capi.World.Items)
            {
                if (obj?.Code == null || !(obj is ItemForgedWeapon)) continue;
                if (!(obj.Attributes?.Token is JObject attributes)) continue;

                attributes["toolrackTransform"] = JToken.Parse(identity);
                attributes["onshelfTransform"] = JToken.Parse(identity);
                attributes["groundStorageTransform"] = JToken.Parse(identity);
                attributes["onDisplayTransform"] = JToken.Parse(identity);
                count++;
            }

            if (count > 0) capi.Logger.Notification("[freeforge] 摆放变换已改为单位变换，姿态由每把武器自身决定（{0} 个物品）", count);
            else capi.Logger.Warning("[freeforge] 没找到成品武器物品");
        }

        public static void OnMessage(ICoreClientAPI capi, WeaponPoseMessage msg)
        {
            switch (msg.Target)
            {
                case 3:
                    PrintValues(capi);
                    break;
                case 5:
                    WeaponPoseClient.OpenForLooking(capi);
                    break;
                case 6:
                    RefreshAt(capi, new BlockPos((int)msg.X, (int)msg.Y, (int)msg.Z));
                    break;
                case 7:
                    // 0 = 切换，1 = 开，2 = 关
                    if (msg.X == 1f) Cfg.Debug = true;
                    else if (msg.X == 2f) Cfg.Debug = false;
                    else Cfg.Debug = !Cfg.Debug;
                    Save(capi);
                    capi.ShowChatMessage("[freeforge] " + Loc.L("dbg-debug", Loc.L(Cfg.Debug ? "state-on" : "state-off")));
                    if (Cfg.Debug) PrintValues(capi);
                    break;
                case 8:
                    Cfg.GuiX = msg.X;
                    Cfg.GuiY = msg.Y;
                    Cfg.GuiZ = msg.Z;
                    Cfg.GuiScale = msg.A;
                    Save(capi);
                    capi.ShowChatMessage("[freeforge] " + Loc.L("msg-icon-values", F(Cfg.GuiX), F(Cfg.GuiY), F(Cfg.GuiZ), F(Cfg.GuiScale)));
                    break;
                case 9:
                    capi.ShowChatMessage("[freeforge] " + Loc.L("msg-icon-values", F(Cfg.GuiX), F(Cfg.GuiY), F(Cfg.GuiZ), F(Cfg.GuiScale)));
                    break;
            }
        }

        /// <summary>把这一套姿态的当前数值打印出来（优先看正对着的那把，其次手上那把）。</summary>
        public static void PrintValues(ICoreClientAPI capi)
        {
            capi.ShowChatMessage("[freeforge] " + Loc.L("dbg-default",
                F(Cfg.HandX), F(Cfg.HandY), F(Cfg.HandZ),
                F(Cfg.RackX), F(Cfg.RackY), F(Cfg.RackZ), F(Cfg.RackScale),
                F(Cfg.GroundX), F(Cfg.GroundY), F(Cfg.GroundZ), F(Cfg.GroundOriginX),
                F(Cfg.ShelfX), F(Cfg.ShelfY), F(Cfg.ShelfZ)));

            ItemStack stack = LookedAtWeapon(capi) ?? capi.World.Player?.InventoryManager?.ActiveHotbarSlot?.Itemstack;
            if (stack?.Collectible is ItemForgedWeapon)
            {
                capi.ShowChatMessage("[freeforge] " + Loc.L("dbg-this",
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.HandXAttr, Cfg.HandX)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.HandYAttr, Cfg.HandY)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.HandZAttr, Cfg.HandZ)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.RackXAttr, Cfg.RackX)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.RackYAttr, Cfg.RackY)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.RackZAttr, Cfg.RackZ)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.RackScaleAttr, Cfg.RackScale)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.GroundXAttr, Cfg.GroundX)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.GroundYAttr, Cfg.GroundY)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.GroundZAttr, Cfg.GroundZ)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.GroundOriginAttr, Cfg.GroundOriginX)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.ShelfXAttr, Cfg.ShelfX)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.ShelfYAttr, Cfg.ShelfY)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.ShelfZAttr, Cfg.ShelfZ))));
            }
        }

        public static ItemStack LookedAtWeapon(ICoreClientAPI capi)
        {
            BlockSelection sel = capi.World.Player?.CurrentBlockSelection;
            if (sel == null) return null;

            BlockEntity be = capi.World.BlockAccessor.GetBlockEntity(sel.Position);
            if (be is Vintagestory.GameContent.BlockEntityDisplay display)
            {
                foreach (ItemSlot slot in display.Inventory)
                {
                    if (slot?.Itemstack?.Collectible is ItemForgedWeapon) return slot.Itemstack;
                }
            }
            else if (be is Vintagestory.GameContent.BlockEntityToolrack)
            {
                var inv = be.GetType().GetField("inventory", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(be) as IInventory;
                if (inv != null)
                {
                    foreach (ItemSlot slot in inv)
                    {
                        if (slot?.Itemstack?.Collectible is ItemForgedWeapon) return slot.Itemstack;
                    }
                }
            }
            return null;
        }

        /// <summary>调完立刻让眼前这个方块重新生成网格，不然看到的是缓存的老姿态。</summary>
        public static void RefreshAt(ICoreClientAPI capi, BlockPos pos)
        {
            if (pos == null) return;

            BlockEntity be = capi.World.BlockAccessor.GetBlockEntity(pos);
            if (be is Vintagestory.GameContent.BlockEntityDisplay display)
            {
                display.MarkMeshesDirty();
            }
            else if (be is Vintagestory.GameContent.BlockEntityToolrack)
            {
                var field = be.GetType().GetField("meshesDirty", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                field?.SetValue(be, true);
                capi.World.BlockAccessor.MarkBlockDirty(pos);
            }
        }

        private static string F(float v)
        {
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
