using System;
using System.Collections.Generic;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Freeforge
{
    /// <summary>
    /// 钢桩砧（弯折台）的公共逻辑：网络同步、工件 24 向姿态、敲击弯折与左键拖动吸附。
    /// 渲染仍在 StakeRenderer，锤子/方块交互在 BlockForgeStake / StakeHammerPatch。
    /// </summary>
    public static class StakeAnvil
    {
        public const string ChannelName = "freeforgestake";
        public const string ModeAttr = "toolMode";
        public const int ModeMove = 0;
        public const int ModeBend = 1;
        public const float SurfaceY = 0.875f;      // 砧梁顶面（方块本地 y）
        public const float SlideLimit = 0.75f;     // 工件沿 X 最多滑出砧心多远（方块单位）
        // 框选固定压在砧的"角（horn）"这一侧：模型里角在本地 +X，顶部范围约 x 0.594..0.987
        public const float FrameCenterX = 0.78f;
        public const float FrameHalfX = 0.16f;     // 约 5 体素宽
        public const float FrameHalfZ = 0.22f;     // 角顶 Z 向大约 ±0.22
        public const float FrameY = 0.995f;        // 框选线略高于角顶（角最高约 0.978）

        public static ICoreServerAPI ServerApi;

        // ---------------- 消息 ----------------

        [ProtoContract]
        public class StakeActionMessage : INetworkMessage
        {
            [ProtoMember(1)] public int Op { get; set; }     // 1 = 移动（Value=滑动量）, 2 = 敲击弯折
            [ProtoMember(2)] public int X { get; set; }
            [ProtoMember(3)] public int Y { get; set; }
            [ProtoMember(4)] public int Z { get; set; }
            [ProtoMember(5)] public float Value { get; set; }
            [ProtoMember(6)] public float Value2 { get; set; } // 移动时 = Z 向滑动量
        }

        [ProtoContract]
        public class StakeSyncMessage : INetworkMessage
        {
            [ProtoMember(1)] public int X { get; set; }
            [ProtoMember(2)] public int Y { get; set; }
            [ProtoMember(3)] public int Z { get; set; }
            [ProtoMember(4)] public float Slide { get; set; }
            [ProtoMember(5)] public int Up { get; set; }
            [ProtoMember(6)] public int Yaw { get; set; }
            [ProtoMember(7)] public string ItemCode { get; set; }
            [ProtoMember(8)] public byte[] ItemData { get; set; }
            [ProtoMember(9)] public float SlideZ { get; set; }
        }

        // ---------------- 初始化 ----------------

        public static void InitServer(ICoreServerAPI api)
        {
            ServerApi = api;
            api.Network.RegisterChannel(ChannelName)
                .RegisterMessageType(typeof(StakeActionMessage))
                .RegisterMessageType(typeof(StakeSyncMessage))
                .SetMessageHandler<StakeActionMessage>(OnServerAction);
        }

        public static void InitClient(ICoreClientAPI api)
        {
            api.Network.RegisterChannel(ChannelName)
                .RegisterMessageType(typeof(StakeActionMessage))
                .RegisterMessageType(typeof(StakeSyncMessage))
                .SetMessageHandler<StakeSyncMessage>(msg => ApplySync(api, msg));
        }

        public static void TrackClientBe(BlockPos pos, BlockEntityForgeStake be) => StakeRenderer.Track(pos);
        public static void UntrackClientBe(BlockPos pos) => StakeRenderer.Untrack(pos);

        // ---------------- 物品判定 ----------------

        public static bool IsHammer(ItemStack stack)
        {
            if (stack?.Collectible == null) return false;
            return stack.Collectible is ItemHammer || stack.Collectible.Tool == EnumTool.Hammer;
        }

        public static bool IsTongs(ItemStack stack)
        {
            if (stack?.Collectible == null) return false;
            if (stack.Collectible is ItemTongs) return true;
            string path = stack.Collectible.Code?.Path;
            return path != null && path.StartsWith("tongs", StringComparison.OrdinalIgnoreCase);
        }

        public static bool HasTongsInOffhand(IPlayer player)
        {
            ItemSlot off = player?.InventoryManager?.OffhandHotbarSlot;
            return off != null && IsTongs(off.Itemstack);
        }

        public static float WorkableTemp(ItemStack stack)
        {
            if (stack?.Collectible?.Attributes == null) return ForgeDemo.WorkableTemp;
            return stack.Collectible.Attributes["workableTemperature"].AsFloat(ForgeDemo.WorkableTemp);
        }

        public static bool BilletPack(ItemStack stack, out WeaponGeometry.Packed p, out int lenVox, out int widVox)
        {
            p = default(WeaponGeometry.Packed);
            lenVox = widVox = 0;
            byte[,,] voxels = stack == null ? null : WeaponMeshBuilder.VoxelsOf(stack);
            if (voxels == null) return false;
            p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), 1f, false);
            if (!p.Valid) return false;
            lenVox = p.Len;
            widVox = p.Wid;
            return lenVox > 0 && widVox > 0;
        }

        // ---------------- 工件 24 向姿态 ----------------
        // 本地模型坐标：x = 长度（0..Len），y = 厚度（朝上），z = 宽度。
        // Up: 0=+Y 朝上（平放）、1=-Y 朝上、2=+X 朝上、3=-X 朝上、4=+Z 朝上、5=-Z 朝上
        // Yaw: 再绕世界竖轴转 0/90/180/270°

        private static void UpDir(int up, float x, float y, float z, out float ox, out float oy, out float oz)
        {
            switch (up)
            {
                case 1: ox = x; oy = -y; oz = -z; break;
                case 2: ox = -y; oy = x; oz = z; break;
                case 3: ox = y; oy = -x; oz = z; break;
                case 4: ox = x; oy = z; oz = -y; break;
                case 5: ox = x; oy = -z; oz = y; break;
                default: ox = x; oy = y; oz = z; break;
            }
        }

        private static void UpDirInv(int up, float x, float y, float z, out float ox, out float oy, out float oz)
        {
            switch (up)
            {
                case 1: ox = x; oy = -y; oz = -z; break;
                case 2: ox = y; oy = -x; oz = z; break;
                case 3: ox = -y; oy = x; oz = z; break;
                case 4: ox = x; oy = -z; oz = y; break;
                case 5: ox = x; oy = z; oz = -y; break;
                default: ox = x; oy = y; oz = z; break;
            }
        }

        /// <summary>本地方向 → 世界方向。</summary>
        public static void LocalDir(int up, int yaw, float x, float y, float z,
            out float wx, out float wy, out float wz)
        {
            UpDir(up, x, y, z, out float ux, out float uy, out float uz);
            float rad = yaw * 90f * (float)Math.PI / 180f;
            float c = (float)Math.Round(Math.Cos(rad));
            float s = (float)Math.Round(Math.Sin(rad));
            wx = c * ux + s * uz;
            wy = uy;
            wz = -s * ux + c * uz;
        }

        /// <summary>世界方向 → 本地方向。</summary>
        public static void WorldDir(int up, int yaw, float wx, float wy, float wz,
            out float lx, out float ly, out float lz)
        {
            float rad = yaw * 90f * (float)Math.PI / 180f;
            float c = (float)Math.Round(Math.Cos(rad));
            float s = (float)Math.Round(Math.Sin(rad));
            float ux = c * wx - s * wz;
            float uz = s * wx + c * wz;
            UpDirInv(up, ux, wy, uz, out lx, out ly, out lz);
        }

        /// <summary>
        /// 固定框选（方块中心 x=0.5 上方横带）在当前工件本地模型坐标里对应的折线位置（体素下标）。
        /// </summary>
        public static float CreaseVox(BlockEntityForgeStake be, int lenVox)
        {
            // 框选中心固定在本地 (FrameCenterX, 0.5)；工件中心在方块本地 (0.5+Slide, 0.5+SlideZ)
            // → 框选中心相对工件中心的世界位移 = (FrameCenterX-(0.5+Slide), 0, -SlideZ)
            WorldDir(be.Up, be.Yaw, FrameCenterX - (0.5f + be.Slide), 0f, -be.SlideZ, out float lx, out _, out _);
            float centerVox = lenVox * 0.5f;
            return centerVox + lx * 16f;
        }

        public static float SnapSlide(float slide)
        {
            float snapped = (float)Math.Round(slide * 16f) / 16f;
            return GameMath.Clamp(snapped, -SlideLimit, SlideLimit);
        }

        /// <summary>
        /// 当前工件姿态下，"往世界地面（-Y）折"应落到哪个本地弯折分量及符号。
        /// 世界向下 (0,-1,0) 反解到本地 (lx,ly,lz)：
        ///   本地 y 有竖直分量 → 用 Down（绕本地 Z 转），ly&gt;0 往 +Y、ly&lt;0 往 -Y；
        ///   本地 z 有竖直分量 → 用 Side（绕本地 Y 转），lz&gt;0 往 +Z、lz&lt;0 往 -Z。
        /// 平放(0)/翻面(1)走 Down，侧立(4/5)走 Side；Yaw 绕世界竖轴、不改变世界向下方向，故不参与。
        /// </summary>
        public static void BendSigns(int up, int yaw, out int downSign, out int sideSign)
        {
            WorldDir(up, yaw, 0f, -1f, 0f, out float lx, out float ly, out float lz);
            if (Math.Abs(ly) > 0.01f)
            {
                downSign = ly > 0 ? 1 : -1;
                sideSign = 0;
            }
            else if (Math.Abs(lz) > 0.01f)
            {
                sideSign = lz > 0 ? 1 : -1;
                downSign = 0;
            }
            else
            {
                downSign = -1;
                sideSign = 0;
            }
        }

        // ---------------- 服务端操作 ----------------

        private static void OnServerAction(IServerPlayer player, StakeActionMessage msg)
        {
            if (player == null || msg == null || ServerApi == null) return;
            BlockPos pos = new BlockPos(msg.X, msg.Y, msg.Z);
            BlockEntityForgeStake be = ServerApi.World.BlockAccessor.GetBlockEntity(pos) as BlockEntityForgeStake;
            if (be == null || !be.HasWorkItem) return;

            ItemSlot hand = player.InventoryManager?.ActiveHotbarSlot;
            ItemStack held = hand?.Itemstack;
            if (!IsHammer(held))
            {
                ForgeDemo.Tell(player, Loc.L("err-stake-need-hammer"));
                return;
            }
            if (!HasTongsInOffhand(player))
            {
                ForgeDemo.Tell(player, Loc.L("err-stake-need-tongs"));
                return;
            }

            int mode = held.Attributes != null && held.Attributes.GetInt(ModeAttr, 0) == ModeBend ? ModeBend : ModeMove;

            if (msg.Op == 1) // 移动（松手吸附）
            {
                if (mode != ModeMove) return;
                be.Slide = SnapSlide(msg.Value);
                be.SlideZ = SnapSlide(msg.Value2);
                be.MarkDirty(false, null);
                Broadcast(be);
                return;
            }

            if (msg.Op == 2) // 敲击弯折
            {
                if (mode != ModeBend) return;
                StrikeServer(player, pos, be, held);
            }
        }

        private static void StrikeServer(IServerPlayer player, BlockPos pos, BlockEntityForgeStake be, ItemStack held)
        {
            ItemStack stack = be.WorkItemStack;
            if (stack == null) return;

            float temp = stack.Collectible.GetTemperature(ServerApi.World, stack);
            float need = WorkableTemp(stack);
            if (temp < need)
            {
                ForgeDemo.Tell(player, Loc.L("err-stake-cold", (int)need, (int)temp));
                return;
            }

            if (!BilletPack(stack, out _, out int lenVox, out int widVox))
            {
                ForgeDemo.Tell(player, Loc.L("err-stake-not-billet"));
                return;
            }

            float crease = CreaseVox(be, lenVox);
            BendSigns(be.Up, be.Yaw, out int downSign, out int sideSign);
            ServerApi.Logger.Notification(
                $"[ffstake] bend up={be.Up} yaw={be.Yaw} downSign={downSign} sideSign={sideSign} creaseVox={crease:0.##} lenVox={lenVox}");
            StakeBend.Strike(stack, lenVox, widVox, crease, downSign, sideSign, out bool bent, out float downDeg, out int hitsNow);
            if (bent)
            {
                var secs = WeaponSections.Load(stack);
                foreach (var s in secs)
                    if (StakeBend.IsVertSec(s))
                        ServerApi.Logger.Notification($"[ffstake] vert X0={s.X0} Down={s.Down} Side={s.Side} Hits={s.Hits}");
            }
            if (bent) WeaponMeshBuilder.BumpGeometryRevision(stack, null);

            ServerApi.World.PlaySoundAt(new AssetLocation("sounds/effect/anvilhit"),
                pos.X + 0.5, pos.Y + 0.9, pos.Z + 0.5, null, true, 16f, 0.7f);

            be.MarkDirty(false, null);
            Broadcast(be);

            if (bent)
            {
                ServerApi.SendMessage(player, GlobalConstants.GeneralChatGroup,
                    Loc.L("msg-stake-bent", StakeBend.HitsPerBend, StakeBend.DegPerBend, (int)Math.Abs(downDeg)),
                    EnumChatType.Notification);
            }
        }

        /// <summary>服务端改了 BE（放件/取回/旋转/移动/弯折）后统一走这里：存盘 + 广播给所有在线客户端。</summary>
        public static void Broadcast(BlockEntityForgeStake be)
        {
            if (be == null || ServerApi == null) return;
            be.MarkDirty(false, null);

            ItemStack stack = be.WorkItemStack;
            var msg = new StakeSyncMessage
            {
                X = be.Pos.X, Y = be.Pos.Y, Z = be.Pos.Z,
                Slide = be.Slide, SlideZ = be.SlideZ, Up = be.Up, Yaw = be.Yaw,
                ItemCode = stack?.Collectible?.Code?.ToString(),
                ItemData = stack?.Attributes != null ? ((TreeAttribute)stack.Attributes).ToBytes() : null
            };
            try
            {
                foreach (IPlayer p in ServerApi.World.AllOnlinePlayers)
                {
                    if (p is IServerPlayer sp)
                        ServerApi.Network.GetChannel(ChannelName).SendPacket(msg, sp);
                }
            }
            catch (Exception e)
            {
                ServerApi.Logger.Warning("[freeforge] 钢桩砧同步失败: " + e.Message);
            }
        }

        // ---------------- 客户端：收到同步 ----------------

        private static void ApplySync(ICoreClientAPI api, StakeSyncMessage msg)
        {
            if (api == null || msg == null) return;
            try
            {
                BlockPos pos = new BlockPos(msg.X, msg.Y, msg.Z);
                BlockEntity be = api.World.BlockAccessor.GetBlockEntity(pos);
                if (!(be is BlockEntityForgeStake sb)) return;

                sb.Slide = msg.Slide;
                sb.SlideZ = msg.SlideZ;
                sb.Up = msg.Up;
                sb.Yaw = msg.Yaw;
                api.Logger.Notification($"[ffstake] sync up={msg.Up} yaw={msg.Yaw} slide={msg.Slide:0.##} slideZ={msg.SlideZ:0.##} item={msg.ItemCode}");

                if (string.IsNullOrEmpty(msg.ItemCode))
                {
                    sb.WorkItemStack = null;
                }
                else
                {
                    Item item = api.World.GetItem(new AssetLocation(msg.ItemCode));
                    if (item == null)
                    {
                        sb.WorkItemStack = null;
                    }
                    else
                    {
                        var st = new ItemStack(item, 1);
                        if (msg.ItemData != null && msg.ItemData.Length > 0)
                            st.Attributes = TreeAttribute.CreateFromBytes(msg.ItemData.AsSpan());
                        try { st.ResolveBlockOrItem(api.World); } catch { }
                        sb.WorkItemStack = st;
                    }
                }
                StakeRenderer.Track(pos);
            }
            catch (Exception e)
            {
                api.Logger.Warning("[freeforge] 钢桩砧客户端同步失败: " + e.Message);
            }
        }

        // ---------------- 客户端：锤子 F 模式选单 ----------------

        public static SkillItem[] BuildToolModes(ICoreClientAPI capi)
        {
            return new[]
            {
                new SkillItem
                {
                    Code = new AssetLocation("freeforge:stakemove"),
                    Name = Loc.L("stake-mode-move")
                }.WithLetterIcon(capi, "移"),
                new SkillItem
                {
                    Code = new AssetLocation("freeforge:stakebend"),
                    Name = Loc.L("stake-mode-bend")
                }.WithLetterIcon(capi, "弯")
            };
        }
    }
}