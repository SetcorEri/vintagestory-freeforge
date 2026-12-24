using System.Globalization;
using System.Collections.Generic;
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
        Hand = 2,
        /// <summary>钳子夹持：副手持钳子 + 手上工件烧红时，原版渲染器用物品属性 onTongTransform 摆位置。</summary>
        Tong = 3
    }

    /// <summary>全局默认值，存在 ModConfig 目录。单把武器的微调不写这里，只写那把武器自己的属性。</summary>
    public class WeaponPoseConfig
    {
        public float HandX { get; set; } = WeaponPose.HandXDefault;
        public float HandY { get; set; } = WeaponPose.HandYDefault;
        public float HandZ { get; set; } = WeaponPose.HandZDefault;
        /// <summary>手持的额外旋转（度），0 就是原来那个 90° 躺平姿态。</summary>
        public float HandRotX { get; set; } = WeaponPose.HandRotXDefault;
        public float HandRotY { get; set; } = WeaponPose.HandRotYDefault;
        public float HandRotZ { get; set; } = WeaponPose.HandRotZDefault;
        /// <summary>手持左右镜像（0 关 1 开），和 HandX/Y/Z 一起构成新武器的手持默认。</summary>
        public float HandFlipX { get; set; } = WeaponPose.HandFlipXDefault;
        /// <summary>手持上下镜像（0 关 1 开）。</summary>
        public float HandFlipY { get; set; } = WeaponPose.HandFlipYDefault;

        // 钳子夹持姿态：原版渲染器读物品属性 onTongTransform，所以这套是全局的，不分哪一把
        public float TongX { get; set; } = WeaponPose.TongXDefault;
        public float TongY { get; set; } = WeaponPose.TongYDefault;
        public float TongZ { get; set; } = WeaponPose.TongZDefault;
        public float TongRotX { get; set; } = WeaponPose.TongRotXDefault;
        public float TongRotY { get; set; } = WeaponPose.TongRotYDefault;
        public float TongRotZ { get; set; } = WeaponPose.TongRotZDefault;
        /// <summary>调过钳子姿态才写进物品模板，没调过就保持模板 JSON 里的原值。</summary>
        public bool TongCustom { get; set; } = false;
        /// <summary>
        /// 钳子夹持接管开关。关掉就完全退回 0.6.54 的渲染路径（工件照样飘，但绝不会崩），
        /// 用来在出问题时一眼排除钳口分支。
        /// </summary>
        public bool TongPose { get; set; } = true;

        public float RackX { get; set; } = WeaponPose.RackXDefault;
        public float RackY { get; set; } = WeaponPose.RackYDefault;
        public float RackZ { get; set; } = WeaponPose.RackZDefault;
        public float RackScale { get; set; } = WeaponPose.RackScaleDefault;
        /// <summary>工具架上的旋转角（度），默认 0/180/1 就是以前写死的那一套。</summary>
        public float RackRotX { get; set; } = WeaponPose.RackRotXDefault;
        public float RackRotY { get; set; } = WeaponPose.RackRotYDefault;
        public float RackRotZ { get; set; } = WeaponPose.RackRotZDefault;

        public float GroundX { get; set; } = WeaponPose.GroundXDefault;
        public float GroundY { get; set; } = WeaponPose.GroundYDefault;
        public float GroundZ { get; set; } = WeaponPose.GroundZDefault;
        public float GroundOriginX { get; set; } = WeaponPose.GroundOriginXDefault;
        /// <summary>地面摆放的倾斜角（度），默认就是实测调好的 41 / 90 / -87。</summary>
        public float GroundRotX { get; set; } = WeaponPose.GroundRotXDefault;
        public float GroundRotY { get; set; } = WeaponPose.GroundRotYDefault;
        public float GroundRotZ { get; set; } = WeaponPose.GroundRotZDefault;

        /// <summary>
        /// 地面默认姿态自动贴地：量出这份网格摆好后的最低点，把整把抬到最低点正好落在地面上。
        /// 长柄武器不会再插进地里；手动调过这把的地面姿态（写了位移属性）就整份按玩家的来，不再自动抬。
        /// </summary>
        public bool GroundAutoFit { get; set; } = true;

        public float ShelfX { get; set; } = WeaponPose.ShelfXDefault;
        public float ShelfY { get; set; } = WeaponPose.ShelfYDefault;
        public float ShelfZ { get; set; } = WeaponPose.ShelfZDefault;
        /// <summary>书架上的旋转角（度），默认 0/180/1 与以前写死的一致。</summary>
        public float ShelfRotX { get; set; } = WeaponPose.ShelfRotXDefault;
        public float ShelfRotY { get; set; } = WeaponPose.ShelfRotYDefault;
        public float ShelfRotZ { get; set; } = WeaponPose.ShelfRotZDefault;

        /// <summary>姿态面板每次位移多少格（自由摆放同款可调，默认沿用我们调好的 0.05）。</summary>
        public float MoveStep { get; set; } = WeaponPose.Step;

        /// <summary>姿态面板每次旋转多少度。</summary>
        public float TurnStep { get; set; } = WeaponPose.RotStep;
        // ---- 长武器分段：长度超过 LongLengthThreshold 的武器另用一套摆放 ----------
        // 长武器在架子和地上都要靠倾斜躲开穿模，短刀用同一套会斜得不自然。

        /// <summary>长度分界（体素）：超过它就算长武器。</summary>
        public int LongLengthThreshold { get; set; } = WeaponPose.LongLengthThresholdDefault;

        public float RackLongX { get; set; } = WeaponPose.RackLongXDefault;
        public float RackLongY { get; set; } = WeaponPose.RackLongYDefault;
        public float RackLongZ { get; set; } = WeaponPose.RackLongZDefault;
        public float RackLongScale { get; set; } = WeaponPose.RackLongScaleDefault;

        public float GroundLongX { get; set; } = WeaponPose.GroundLongXDefault;
        public float GroundLongY { get; set; } = WeaponPose.GroundLongYDefault;
        public float GroundLongZ { get; set; } = WeaponPose.GroundLongZDefault;
        public float GroundLongOriginX { get; set; } = WeaponPose.GroundLongOriginXDefault;
        public float GroundLongRotX { get; set; } = WeaponPose.GroundLongRotXDefault;
        public float GroundLongRotY { get; set; } = WeaponPose.GroundLongRotYDefault;
        public float GroundLongRotZ { get; set; } = WeaponPose.GroundLongRotZDefault;

        // 书架长武器：以前直接借用工具架那套 RackLong*，两者一旦分别调过就会互相串味。
        // 现在书架有自己的一档，默认值与书架短武器相同，不改数值时外观和以前完全一致。
        public float ShelfLongX { get; set; } = WeaponPose.ShelfLongXDefault;
        public float ShelfLongY { get; set; } = WeaponPose.ShelfLongYDefault;
        public float ShelfLongZ { get; set; } = WeaponPose.ShelfLongZDefault;
        public float ShelfLongScale { get; set; } = WeaponPose.ShelfLongScaleDefault;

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
        public const float HandYDefault = -1.1f;
        public const float HandZDefault = -0.04f;

        // 手持的额外旋转（度）：0 = 原来的 90° 躺平姿态
        public const float HandRotXDefault = 0f;
        public const float HandRotYDefault = 0f;
        public const float HandRotZDefault = 0f;

        // 手持镜像默认：网格锚点在刀柄中点，上下镜像开着刀才是正的；
        // 关掉整把刀会飘出手心（这把刀的体素模型 y 轴朝下做的）
        public const float HandFlipXDefault = 0f;
        public const float HandFlipYDefault = 1f;

        // 钳子夹持：先用原版工件模板里那套数值（钳口位置就是照它做的）
        public const float TongXDefault = -0.9f;
        public const float TongYDefault = -0.74f;
        public const float TongZDefault = -0.39f;
        public const float TongRotXDefault = -102f;
        public const float TongRotYDefault = -109f;
        public const float TongRotZDefault = 16f;

        // 工具架：实测调好的值
        public const float RackXDefault = -1.5f;
        public const float RackYDefault = 0.8f;
        public const float RackZDefault = -0.65f;
        public const float RackScaleDefault = 1.66f;
        // 工具架/书架原来写死的摆放旋转，现在当作默认值，改起来不动外观
        public const float RackRotXDefault = 0f;
        public const float RackRotYDefault = 180f;
        public const float RackRotZDefault = 1f;

        // 地面：按实测调好的数值
        public const float GroundXDefault = -0.3f;
        public const float GroundYDefault = 0.35f;
        public const float GroundZDefault = -0.5f;
        public const float GroundOriginXDefault = 1.25f;

        // 地面摆放的倾斜角（度）
        public const float GroundRotXDefault = 56f;
        public const float GroundRotYDefault = 105f;
        public const float GroundRotZDefault = -117f;

        // 物品栏图标：实测调好的位移与缩放（让整把武器在格子里居中）
        public const float GuiXDefault = -5f;
        public const float GuiYDefault = -33f;
        public const float GuiZDefault = 0f;
        public const float GuiScaleDefault = 1.5f;

        // 书架：先跟工具架一致
        public const float ShelfXDefault = RackXDefault;
        public const float ShelfYDefault = RackYDefault;
        public const float ShelfZDefault = RackZDefault;
        public const float ShelfRotXDefault = RackRotXDefault;
        public const float ShelfRotYDefault = RackRotYDefault;
        public const float ShelfRotZDefault = RackRotZDefault;

        // ---- 长武器分段默认值（长度 > 16 体素）----
        public const int LongLengthThresholdDefault = 16;
        // 工具架：暂时沿用短武器那套，等实测数值确定后再覆盖
        public const float RackLongXDefault = RackXDefault;
        public const float RackLongYDefault = RackYDefault;
        public const float RackLongZDefault = RackZDefault;
        public const float RackLongScaleDefault = RackScaleDefault;
        // 地面：实测调好的长刀倾斜姿态（与短武器共用同一套）
        public const float GroundLongXDefault = GroundXDefault;
        public const float GroundLongYDefault = GroundYDefault;
        public const float GroundLongZDefault = GroundZDefault;
        public const float GroundLongOriginXDefault = GroundOriginXDefault;
        public const float GroundLongRotXDefault = GroundRotXDefault;
        public const float GroundLongRotYDefault = GroundRotYDefault;
        public const float GroundLongRotZDefault = GroundRotZDefault;

        // 书架长武器：先跟书架短武器一致（旧行为就是拿工具架的值，这里不再借用）
        public const float ShelfLongXDefault = ShelfXDefault;
        public const float ShelfLongYDefault = ShelfYDefault;
        public const float ShelfLongZDefault = ShelfZDefault;
        public const float ShelfLongScaleDefault = RackScaleDefault;

        public const float Step = 0.05f;

        /// <summary>角度调整的步长（度）。</summary>
        public const float RotStep = 5f;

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
            // 钳子姿态是全局的（写在物品模板上），不分哪一把
            if (kind == WeaponPoseKind.Tong)
            {
                return axis switch
                {
                    0 => Cfg.TongX,
                    1 => Cfg.TongY,
                    2 => Cfg.TongZ,
                    3 => Cfg.TongRotX,
                    4 => Cfg.TongRotY,
                    _ => Cfg.TongRotZ
                };
            }

            // 6/7 = 手持镜像开关（左右 / 上下），0 关 1 开，也只写在这一把武器自己的属性里
            if (kind == WeaponPoseKind.Hand && axis >= 6)
            {
                // 没写属性的就读全局默认，否则界面显示"关"而模型其实是镜像过的
                return axis == 6 ? A(stack, ItemForgedWeapon.HandFlipXAttr, Cfg.HandFlipX)
                                 : A(stack, ItemForgedWeapon.HandFlipYAttr, Cfg.HandFlipY);
            }

            // 3/4/5 = 旋转角（度）：四套摆放各有自己的一份，只写在这一把武器自己的属性里
            if (axis >= 3)
            {
                switch (kind)
                {
                    case WeaponPoseKind.Hand:
                        return axis == 3 ? A(stack, ItemForgedWeapon.HandRotXAttr, Cfg.HandRotX)
                             : axis == 4 ? A(stack, ItemForgedWeapon.HandRotYAttr, Cfg.HandRotY)
                             : A(stack, ItemForgedWeapon.HandRotZAttr, Cfg.HandRotZ);
                    case WeaponPoseKind.Rack:
                        return axis == 3 ? A(stack, ItemForgedWeapon.RackRotXAttr, Cfg.RackRotX)
                             : axis == 4 ? A(stack, ItemForgedWeapon.RackRotYAttr, Cfg.RackRotY)
                             : A(stack, ItemForgedWeapon.RackRotZAttr, Cfg.RackRotZ);
                    case WeaponPoseKind.Shelf:
                        return axis == 3 ? A(stack, ItemForgedWeapon.ShelfRotXAttr, Cfg.ShelfRotX)
                             : axis == 4 ? A(stack, ItemForgedWeapon.ShelfRotYAttr, Cfg.ShelfRotY)
                             : A(stack, ItemForgedWeapon.ShelfRotZAttr, Cfg.ShelfRotZ);
                    default:
                        return axis == 3 ? A(stack, ItemForgedWeapon.GroundRotXAttr, Cfg.GroundRotX)
                             : axis == 4 ? A(stack, ItemForgedWeapon.GroundRotYAttr, Cfg.GroundRotY)
                             : A(stack, ItemForgedWeapon.GroundRotZAttr, Cfg.GroundRotZ);
                }
            }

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
            if (kind == WeaponPoseKind.Tong)
            {
                // 钳子姿态没有"哪一把"，只改全局配置，随后由 ApplyTongToAll 写回物品模板
                switch (axis)
                {
                    case 0: Cfg.TongX = value; break;
                    case 1: Cfg.TongY = value; break;
                    case 2: Cfg.TongZ = value; break;
                    case 3: Cfg.TongRotX = value; break;
                    case 4: Cfg.TongRotY = value; break;
                    default: Cfg.TongRotZ = value; break;
                }
                Cfg.TongCustom = true;
                return;
            }

            if (stack?.Attributes == null) return;

            // 手持镜像开关：左右（axis 6）、上下（axis 7）
            if (kind == WeaponPoseKind.Hand && axis >= 6)
            {
                stack.Attributes.SetFloat(axis == 6 ? ItemForgedWeapon.HandFlipXAttr : ItemForgedWeapon.HandFlipYAttr,
                    value > 0.5f ? 1f : 0f);
                return;
            }

            if (axis >= 3)
            {
                switch (kind)
                {
                    case WeaponPoseKind.Hand:
                        stack.Attributes.SetFloat(axis == 3 ? ItemForgedWeapon.HandRotXAttr
                            : axis == 4 ? ItemForgedWeapon.HandRotYAttr
                            : ItemForgedWeapon.HandRotZAttr, value);
                        return;
                    case WeaponPoseKind.Rack:
                        stack.Attributes.SetFloat(axis == 3 ? ItemForgedWeapon.RackRotXAttr
                            : axis == 4 ? ItemForgedWeapon.RackRotYAttr
                            : ItemForgedWeapon.RackRotZAttr, value);
                        return;
                    case WeaponPoseKind.Shelf:
                        stack.Attributes.SetFloat(axis == 3 ? ItemForgedWeapon.ShelfRotXAttr
                            : axis == 4 ? ItemForgedWeapon.ShelfRotYAttr
                            : ItemForgedWeapon.ShelfRotZAttr, value);
                        return;
                    default:
                        stack.Attributes.SetFloat(axis == 3 ? ItemForgedWeapon.GroundRotXAttr
                            : axis == 4 ? ItemForgedWeapon.GroundRotYAttr
                            : ItemForgedWeapon.GroundRotZAttr, value);
                        return;
                }
            }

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

        /// <summary>
        /// 这一轴一次挪多少（自由摆放同款：位移、旋转各有一个可调步长，配置文件里改）。
        /// 配置读成 0 或不合法就退回内置常量，免得面板按不动。
        /// </summary>
        public static float StepFor(int axis)
        {
            float v = axis >= 3 ? Cfg.TurnStep : Cfg.MoveStep;
            if (v > 0.0005f) return v;
            return axis >= 3 ? RotStep : Step;
        }

        /// <summary>把这一套姿态整份删掉，等于恢复默认（自由摆放的"恢复默认"就是这么做的）。</summary>
        public static void ClearValues(ItemStack stack, WeaponPoseKind kind)
        {
            if (stack?.Attributes == null) return;

            switch (kind)
            {
                case WeaponPoseKind.Rack:
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.RackXAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.RackYAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.RackZAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.RackRotXAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.RackRotYAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.RackRotZAttr);
                    break;
                case WeaponPoseKind.Shelf:
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.ShelfXAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.ShelfYAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.ShelfZAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.ShelfRotXAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.ShelfRotYAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.ShelfRotZAttr);
                    break;
                case WeaponPoseKind.Ground:
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.GroundXAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.GroundYAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.GroundZAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.GroundRotXAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.GroundRotYAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.GroundRotZAttr);
                    break;
                case WeaponPoseKind.Hand:
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.HandXAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.HandYAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.HandZAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.HandRotXAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.HandRotYAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.HandRotZAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.HandFlipXAttr);
                    stack.Attributes.RemoveAttribute(ItemForgedWeapon.HandFlipYAttr);
                    break;
            }
        }

        /// <summary>
        /// 钳子夹持的变换：原版渲染器在渲染被钳子夹着的东西时，会直接用
        /// 物品模板属性里的 onTongTransform 覆盖 renderinfo.Transform（我们改 renderinfo 没用），
        /// 所以只能把调好的数值写回模板属性。
        /// </summary>
        public static void EnsureTongTransform(ItemStack stack)
        {
            if (!Cfg.TongCustom) return;
            CollectibleObject c = stack?.Collectible;
            string code = c?.Code?.ToString();
            if (code == null) return;
            if (!tongApplied.Add(code)) return;
            ApplyTongTo(c);
        }

        /// <summary>调过钳子姿态后，把所有锻造物品模板都刷一遍（清掉"已写"标记）。</summary>
        public static void ApplyTongToAll(ICoreClientAPI capi)
        {
            tongApplied.Clear();
            if (capi?.World?.Items == null) return;
            foreach (CollectibleObject obj in capi.World.Items)
            {
                string path = obj?.Code?.Path;
                if (path == null || obj.Code.Domain != "freeforge") continue;
                if (!(obj is ItemForgedWeapon) && !path.StartsWith("rawweapon") && !path.StartsWith("workitem-billet")) continue;
                ApplyTongTo(obj);
                tongApplied.Add(obj.Code.ToString());
            }
        }

        private static void ApplyTongTo(CollectibleObject obj)
        {
            if (!(obj?.Attributes?.Token is JObject a)) return;
            // origin / scale 跟模板里的默认值保持一致（模板没写 origin 就是 0.5,0.5,0.5、scale 1），
            // 否则第一次调数值时工件会先跳一下，玩家会以为是调错了
            string json = "{"
                + "\"translation\":{\"x\":" + F(Cfg.TongX) + ",\"y\":" + F(Cfg.TongY) + ",\"z\":" + F(Cfg.TongZ) + "},"
                + "\"rotation\":{\"x\":" + F(Cfg.TongRotX) + ",\"y\":" + F(Cfg.TongRotY) + ",\"z\":" + F(Cfg.TongRotZ) + "},"
                + "\"origin\":{\"x\":0.5,\"y\":0.5,\"z\":0.5},"
                + "\"scale\":1}";
            JToken t = JToken.Parse(json);
            a["onTongTransform"] = t;
            // 金属钳子在原版里读的是 onMetalTongTransform（钳子自己的 transformCode），
            // 一份数值两把钳子都覆盖，免得换把钳子姿态就变回原版
            a["onMetalTongTransform"] = t.DeepClone();
        }

        private static readonly HashSet<string> tongApplied = new HashSet<string>();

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
            capi.Logger.Notification("[freeforge] 诊断·apply：姿态默认值已应用完毕");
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
                case 10:
                    // 一次性把当前三套姿态（手持 / 工具架 / 地面）存成新物品的默认值
                    SaveCurrentAllAsDefaults(capi);
                    break;
            }
        }

        /// <summary>
        /// 把手持、工具架、地面三套姿态一起存成全局默认：
        /// 手持取手上那把武器，工具架取附近工具架上的武器，地面取附近摆在地上的武器；
        /// 读出来的是这把武器当前实际生效的数值（有自己的属性就用自己的，没有就用当前默认），
        /// 写进配置时同时覆盖短武器与长武器两套默认，以后新做的刀不管多长都用这一套。
        /// </summary>
        public static void SaveCurrentAllAsDefaults(ICoreClientAPI capi)
        {
            IPlayer player = capi?.World?.Player;
            if (player?.Entity == null) return;

            ItemStack held = player.InventoryManager?.ActiveHotbarSlot?.Itemstack;
            ItemStack rackStack = null;
            ItemStack groundStack = null;

            int cx = (int)System.Math.Floor(player.Entity.Pos.X);
            int cy = (int)System.Math.Floor(player.Entity.Pos.Y);
            int cz = (int)System.Math.Floor(player.Entity.Pos.Z);
            const int radius = 24;
            double bestRack = double.MaxValue;
            double bestGround = double.MaxValue;

            for (int dx = -radius; dx <= radius; dx++)
            for (int dy = -radius; dy <= radius; dy++)
            for (int dz = -radius; dz <= radius; dz++)
            {
                BlockPos pos = new BlockPos(cx + dx, cy + dy, cz + dz);
                BlockEntity be = capi.World.BlockAccessor.GetBlockEntity(pos);
                if (be == null) continue;

                double d = dx * dx + dy * dy + dz * dz;

                if (be is Vintagestory.GameContent.BlockEntityToolrack tr)
                {
                    ItemStack s = FirstForgedWeapon(tr.inventory);
                    if (s != null && d < bestRack) { bestRack = d; rackStack = s; }
                }
                else if (be is Vintagestory.GameContent.BlockEntityDisplay disp
                         && !(be is Vintagestory.GameContent.BlockEntityBookshelf))
                {
                    ItemStack s = FirstForgedWeapon(disp.Inventory);
                    if (s != null && d < bestGround) { bestGround = d; groundStack = s; }
                }
            }

            int longThreshold = Cfg.LongLengthThreshold > 0 ? Cfg.LongLengthThreshold : LongLengthThresholdDefault;

            // 三套姿态属性都挂在武器自己的堆叠上，所以就算某一把没摆出来，
            // 只要附近/手上还有一把调过的成品武器，也能从它身上取到对应的那套数值
            bool heldIsForge = held != null && WeaponMeshBuilder.IsForgeItem(held);
            ItemStack handSrc = heldIsForge ? held : (rackStack ?? groundStack);
            ItemStack rackSrc = rackStack ?? handSrc;
            ItemStack groundSrc = groundStack ?? handSrc;

            // ---- 手持 ----
            if (handSrc != null)
            {
                Cfg.HandX = Effective(handSrc, ItemForgedWeapon.HandXAttr, Cfg.HandX);
                Cfg.HandY = Effective(handSrc, ItemForgedWeapon.HandYAttr, Cfg.HandY);
                Cfg.HandZ = Effective(handSrc, ItemForgedWeapon.HandZAttr, Cfg.HandZ);
                Cfg.HandRotX = Effective(handSrc, ItemForgedWeapon.HandRotXAttr, Cfg.HandRotX);
                Cfg.HandRotY = Effective(handSrc, ItemForgedWeapon.HandRotYAttr, Cfg.HandRotY);
                Cfg.HandRotZ = Effective(handSrc, ItemForgedWeapon.HandRotZAttr, Cfg.HandRotZ);
                Cfg.HandFlipX = Effective(handSrc, ItemForgedWeapon.HandFlipXAttr, Cfg.HandFlipX) > 0.5f ? 1f : 0f;
                Cfg.HandFlipY = Effective(handSrc, ItemForgedWeapon.HandFlipYAttr, Cfg.HandFlipY) > 0.5f ? 1f : 0f;
                capi.ShowChatMessage("[freeforge] " + Loc.L("msg-posedef",
                    F(Cfg.HandX), F(Cfg.HandY), F(Cfg.HandZ), F(Cfg.HandRotX), F(Cfg.HandRotY), F(Cfg.HandRotZ)));
            }
            else
            {
                capi.ShowChatMessage("[freeforge] " + Loc.L("msg-posedef-noheld"));
            }

            // ---- 工具架 ----
            if (rackSrc != null)
            {
                bool isLong = LenOf(rackSrc) > longThreshold;
                float x = Effective(rackSrc, ItemForgedWeapon.RackXAttr, isLong ? Cfg.RackLongX : Cfg.RackX);
                float y = Effective(rackSrc, ItemForgedWeapon.RackYAttr, isLong ? Cfg.RackLongY : Cfg.RackY);
                float z = Effective(rackSrc, ItemForgedWeapon.RackZAttr, isLong ? Cfg.RackLongZ : Cfg.RackZ);
                float sc = Effective(rackSrc, ItemForgedWeapon.RackScaleAttr, isLong ? Cfg.RackLongScale : Cfg.RackScale);

                Cfg.RackX = Cfg.RackLongX = x;
                Cfg.RackY = Cfg.RackLongY = y;
                Cfg.RackZ = Cfg.RackLongZ = z;
                Cfg.RackScale = Cfg.RackLongScale = sc;

                capi.ShowChatMessage("[freeforge] " + Loc.L("msg-posedef-rack", F(x), F(y), F(z), F(sc)));
            }
            else
            {
                capi.ShowChatMessage("[freeforge] " + Loc.L("msg-posedef-norack"));
            }

            // ---- 地面 ----
            if (groundSrc != null)
            {
                bool isLong = LenOf(groundSrc) > longThreshold;
                float x = Effective(groundSrc, ItemForgedWeapon.GroundXAttr, isLong ? Cfg.GroundLongX : Cfg.GroundX);
                float y = Effective(groundSrc, ItemForgedWeapon.GroundYAttr, isLong ? Cfg.GroundLongY : Cfg.GroundY);
                float z = Effective(groundSrc, ItemForgedWeapon.GroundZAttr, isLong ? Cfg.GroundLongZ : Cfg.GroundZ);
                float ox = Effective(groundSrc, ItemForgedWeapon.GroundOriginAttr, isLong ? Cfg.GroundLongOriginX : Cfg.GroundOriginX);
                float rx = Effective(groundSrc, ItemForgedWeapon.GroundRotXAttr, isLong ? Cfg.GroundLongRotX : Cfg.GroundRotX);
                float ry = Effective(groundSrc, ItemForgedWeapon.GroundRotYAttr, isLong ? Cfg.GroundLongRotY : Cfg.GroundRotY);
                float rz = Effective(groundSrc, ItemForgedWeapon.GroundRotZAttr, isLong ? Cfg.GroundLongRotZ : Cfg.GroundRotZ);

                Cfg.GroundX = Cfg.GroundLongX = x;
                Cfg.GroundY = Cfg.GroundLongY = y;
                Cfg.GroundZ = Cfg.GroundLongZ = z;
                Cfg.GroundOriginX = Cfg.GroundLongOriginX = ox;
                Cfg.GroundRotX = Cfg.GroundLongRotX = rx;
                Cfg.GroundRotY = Cfg.GroundLongRotY = ry;
                Cfg.GroundRotZ = Cfg.GroundLongRotZ = rz;

                capi.ShowChatMessage("[freeforge] " + Loc.L("msg-posedef-ground", F(x), F(y), F(z), F(ox), F(rx), F(ry), F(rz)));
            }
            else
            {
                capi.ShowChatMessage("[freeforge] " + Loc.L("msg-posedef-noground"));
            }

            Save(capi);
        }

        private static float Effective(ItemStack stack, string attr, float fallback)
            => stack?.Attributes == null ? fallback : stack.Attributes.GetFloat(attr, fallback);

        private static int LenOf(ItemStack stack)
        {
            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            return voxels == null ? 0 : WeaponMeshBuilder.LengthOf(stack, voxels);
        }

        private static ItemStack FirstForgedWeapon(IInventory inv)
        {
            if (inv == null) return null;
            foreach (ItemSlot slot in inv)
            {
                ItemStack stack = slot?.Itemstack;
                if (stack?.Collectible is ItemForgedWeapon) return stack;
            }
            return null;
        }

        /// <summary>把这一套姿态的当前数值打印出来（优先看正对着的那把，其次手上那把）。</summary>
        public static void PrintValues(ICoreClientAPI capi)
        {
            string defLine = Loc.L("dbg-default",
                F(Cfg.HandX), F(Cfg.HandY), F(Cfg.HandZ),
                F(Cfg.RackX), F(Cfg.RackY), F(Cfg.RackZ), F(Cfg.RackScale),
                F(Cfg.GroundX), F(Cfg.GroundY), F(Cfg.GroundZ), F(Cfg.GroundOriginX),
                F(Cfg.ShelfX), F(Cfg.ShelfY), F(Cfg.ShelfZ));
            capi.ShowChatMessage("[freeforge] " + defLine);
            capi.Logger.Notification("[freeforge] 姿态默认 hand={0},{1},{2} rack={3},{4},{5},{6} ground={7},{8},{9},{10} shelf={11},{12},{13}",
                F(Cfg.HandX), F(Cfg.HandY), F(Cfg.HandZ),
                F(Cfg.RackX), F(Cfg.RackY), F(Cfg.RackZ), F(Cfg.RackScale),
                F(Cfg.GroundX), F(Cfg.GroundY), F(Cfg.GroundZ), F(Cfg.GroundOriginX),
                F(Cfg.ShelfX), F(Cfg.ShelfY), F(Cfg.ShelfZ));
            capi.Logger.Notification("[freeforge] 长武器默认(>{0}) rack={1},{2},{3},{4} ground={5},{6},{7},{8} rot={9},{10},{11} shelf={12},{13},{14},{15}",
                Cfg.LongLengthThreshold,
                F(Cfg.RackLongX), F(Cfg.RackLongY), F(Cfg.RackLongZ), F(Cfg.RackLongScale),
                F(Cfg.GroundLongX), F(Cfg.GroundLongY), F(Cfg.GroundLongZ), F(Cfg.GroundLongOriginX),
                F(Cfg.GroundLongRotX), F(Cfg.GroundLongRotY), F(Cfg.GroundLongRotZ),
                F(Cfg.ShelfLongX), F(Cfg.ShelfLongY), F(Cfg.ShelfLongZ), F(Cfg.ShelfLongScale));

            ItemStack stack = LookedAtWeapon(capi) ?? capi.World.Player?.InventoryManager?.ActiveHotbarSlot?.Itemstack;
            if (stack != null && WeaponMeshBuilder.IsForgeItem(stack))
            {
                string thisLine = Loc.L("dbg-this",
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
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.ShelfZAttr, Cfg.ShelfZ)));
                capi.ShowChatMessage("[freeforge] " + thisLine);

                capi.Logger.Notification("[freeforge] 姿态这把 hand={0},{1},{2} rack={3},{4},{5},{6} ground={7},{8},{9},{10} rot={11},{12},{13} shelf={14},{15},{16} pivot={17},{18},{19}",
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
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.GroundRotXAttr, Cfg.GroundRotX)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.GroundRotYAttr, Cfg.GroundRotY)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.GroundRotZAttr, Cfg.GroundRotZ)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.ShelfXAttr, Cfg.ShelfX)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.ShelfYAttr, Cfg.ShelfY)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.ShelfZAttr, Cfg.ShelfZ)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.PivotXAttr, 0f)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.PivotYAttr, 0f)),
                    F(stack.Attributes.GetFloat(ItemForgedWeapon.PivotZAttr, 0f)));
            }
            else
            {
                capi.Logger.Notification("[freeforge] 姿态这把：准星没对着武器，手上也没有");
            }
        }

        public static ItemStack LookedAtWeapon(ICoreClientAPI capi)
        {
            return LookedAtSlot(capi)?.Itemstack;
        }

        /// <summary>
        /// 准星指着的那个**格子**里有什么。
        /// 以前这里一律返回"这个方块里第一把武器"，所以不管瞄哪一格，调的都是同一个位置；
        /// 现在按原版自己定位格子的规则走：工具架看命中点落象限、书架看选择框序号偏移、
        /// 地面摆放直接问 BlockEntityGroundStorage.GetSlotAt。
        /// </summary>
        public static ItemSlot LookedAtSlot(ICoreClientAPI capi)
        {
            LookedAtSlotIndex(capi, out ItemSlot slot);
            return slot;
        }

        /// <summary>准星指着的那一格：返回槽位号，并通过 <paramref name="slot"/> 带出那一格。</summary>
        public static int LookedAtSlotIndex(ICoreClientAPI capi, out ItemSlot slot)
        {
            slot = null;
            BlockSelection sel = capi.World.Player?.CurrentBlockSelection;
            if (sel == null) return -1;

            BlockEntity be = capi.World.BlockAccessor.GetBlockEntity(sel.Position);
            if (be == null) return -1;

            IInventory inv = InventoryOf(be);
            if (inv == null) return -1;

            int idx = SlotIndexAt(sel, be, inv);
            if (idx >= 0 && idx < inv.Count && inv[idx]?.Itemstack?.Collectible is ItemForgedWeapon)
            {
                slot = inv[idx];
                return idx;
            }

            // 定位不到（或那一格是空的）才退回"方块里第一把"，至少不会什么都调不动
            for (int i = 0; i < inv.Count; i++)
            {
                if (inv[i]?.Itemstack?.Collectible is ItemForgedWeapon)
                {
                    slot = inv[i];
                    return i;
                }
            }
            return -1;
        }

        /// <summary>准星那一下落在哪个槽位上；-1 表示这套方块没有可靠的映射。</summary>
        public static int SlotIndexAt(BlockSelection sel, BlockEntity be, IInventory inv)
        {
            if (sel == null || be == null || inv == null) return -1;

            if (be is Vintagestory.GameContent.BlockEntityToolrack)
            {
                // 原版 BlockEntityToolrack.OnPlayerInteract 的判断，2x2 四格
                BlockFacing facing = BlockFacing.FromCode(be.Block?.LastCodePart()) ?? BlockFacing.NORTH;
                Vec3d hit = sel.HitPosition ?? new Vec3d(0.5, 0.5, 0.5);
                int num = hit.Y < 0.5 ? 2 : 0;
                if (facing == BlockFacing.NORTH && hit.X > 0.5) num++;
                if (facing == BlockFacing.SOUTH && hit.X < 0.5) num++;
                if (facing == BlockFacing.WEST && hit.Z > 0.5) num++;
                if (facing == BlockFacing.EAST && hit.Z < 0.5) num++;
                return num < inv.Count ? num : -1;
            }

            if (be is Vintagestory.GameContent.BlockEntityGroundStorage gs)
            {
                // 地面摆放：原版自己有 GetSlotAt，直接借它的结论
                ItemSlot slot = gs.GetSlotAt(sel);
                if (slot == null) return -1;
                for (int i = 0; i < inv.Count; i++)
                {
                    if (ReferenceEquals(inv[i], slot)) return i;
                }
                return -1;
            }

            if (be is Vintagestory.GameContent.BlockEntityBookshelf)
            {
                // 书架的格位是选择框的一部分：原版用 SelectionBoxIndex - 5 取槽
                int i = sel.SelectionBoxIndex - 5;
                return i >= 0 && i < inv.Count ? i : -1;
            }

            // 其它展示类方块：选择框序号常常就等于槽位号，能对上就用
            if (sel.SelectionBoxIndex >= 0 && sel.SelectionBoxIndex < inv.Count) return sel.SelectionBoxIndex;
            return -1;
        }

        private static IInventory InventoryOf(BlockEntity be)
        {
            if (be == null) return null;
            if (be is IBlockEntityContainer container) return container.Inventory;

            // 工具架的背包是 public 字段，反射查找要同时带上 Public 与 NonPublic
            return be.GetType().GetField("inventory",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                ?.GetValue(be) as IInventory;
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
                var field = be.GetType().GetField("meshesDirty", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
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
