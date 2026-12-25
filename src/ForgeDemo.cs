using System;
using System.Collections.Generic;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Freeforge
{
    /// <summary>
    /// demo 四步：打磨开刃 → 组装手柄 → 命名武器 → 淬火变成武器。
    /// 全部复用原版物件：砂轮方块、水方块；刀柄用本 mod 的刀柄物品；状态存在胚料自身的 Attributes 里。
    /// 所有改数据的动作只在服务端做，客户端只负责开命名界面。
    /// </summary>
    public static class ForgeDemo
    {
        public const string RawPrefix = "rawweapon-";
        public const string BilletPrefix = "workitem-billet-";
        public const string WeaponPrefix = "weapon-";
        public const string ChannelName = "freeforgeforge";

        /// <summary>
        /// 每条精修线都打一行日志，默认关：拖面板时一刀接一刀，参数里还要现算体素/掩码，太贵。
        /// 用 /freeforge debug 切换，排查裁切问题时再打开。
        /// </summary>
        public static bool StrokeLog;

        /// <summary>砂轮上要磨几下才算开刃完成。</summary>
        public const int GrindHits = 10;
        /// <summary>胚料温度低于这个值才算冷却好，可以开刃。</summary>
        public const float CoolEnough = 40f;
        /// <summary>
        /// 原版 "太烫不能碰" 的门槛是 250 度（GlobalConstants.TooHotToTouchTemperature）。
        /// 低于这个温度原版不会走冷却，所以真正可用淬火范围的下限由 metal.json 的 quenchMinTemp 决定（铁/钢是 815）。
        /// </summary>
        public const float TooHotGate = 250f;

        public const string KStage = "forgeStage";
        public const string KGrind = "forgeGrind";
        public const string KName = "forgeName";
        /// <summary>这次淬火是否在有效温度区间内开始的，冷却到水温才换武器。</summary>
        public const string KQuenchArm = "forgeQuenchArmed";

        // 阶段：打造 → 取下冷却 → 精修外形 → 开刃打磨 → 淬火 → 装柄 → 取名成型
        public const int StageRaw = 0;       // 刚打造出来，还没修型
        public const int StageShaped = 1;    // 已修型（至少修过一刀）
        public const int StageSharp = 2;     // 已开刃
        public const int StageQuenched = 3;  // 已淬火，缺手柄
        public const int StageHandled = 4;   // 已装柄，缺名字
        public const int StageDone = 5;      // 已是武器（不会再出现在胚料上）

        internal static ICoreServerAPI ServerApi;
        /// <summary>当前这一侧的 API，冷却介质要拿它取 World。</summary>
        internal static ICoreAPI Api;

        public static bool IsBillet(ItemStack stack)
        {
            AssetLocation code = stack?.Collectible?.Code;
            if (code == null) return false;
            if (!string.Equals(code.Domain, "freeforge", StringComparison.OrdinalIgnoreCase)) return false;
            return code.Path.StartsWith(BilletPrefix, StringComparison.OrdinalIgnoreCase)
                || code.Path.StartsWith(RawPrefix, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 早期锻出来的是 rawweapon-* 胚料，代码第一段不是 workitem，
        /// 原版熔炉渲染器不认、只会画个空壳。这里把它原地换成 workitem-billet-*，
        /// 属性树整棵搬过去，阶段/名字/体素/温度都不丢。
        /// </summary>
        public static ItemStack UpgradeLegacyBillet(IWorldAccessor world, ItemStack stack)
        {
            AssetLocation code = stack?.Collectible?.Code;
            if (code == null) return null;
            if (!string.Equals(code.Domain, "freeforge", StringComparison.OrdinalIgnoreCase)) return null;
            if (!code.Path.StartsWith(RawPrefix, StringComparison.OrdinalIgnoreCase)) return null;

            string metal = AnvilFreeforge.GetMetal(stack);
            if (string.IsNullOrEmpty(metal)) return null;

            Item item = world.GetItem(new AssetLocation("freeforge:" + BilletPrefix + metal));
            if (item == null) return null;

            ItemStack upgraded = new ItemStack(item, stack.StackSize);
            if (stack.Attributes != null)
            {
                upgraded.Attributes.MergeTree((ITreeAttribute)stack.Attributes.Clone());
            }
            return upgraded;
        }

        public static bool IsDemoWeapon(ItemStack stack)
        {
            AssetLocation code = stack?.Collectible?.Code;
            return code != null
                && string.Equals(code.Domain, "freeforge", StringComparison.OrdinalIgnoreCase)
                && code.Path.StartsWith(WeaponPrefix, StringComparison.OrdinalIgnoreCase);
        }

        public static int GetStage(ItemStack stack)
        {
            return stack?.Attributes == null ? 0 : stack.Attributes.GetInt(KStage, 0);
        }

        public static void SetStage(ItemStack stack, int stage)
        {
            if (stack?.Attributes == null) return;
            stack.Attributes.SetInt(KStage, stage);
        }

        public static void Tell(IPlayer player, string text)
        {
            if (player is IServerPlayer sp && ServerApi != null)
            {
                ServerApi.SendIngameError(sp, "freeforge-forge", text);
            }
        }

        /// <summary>
        /// 手持胚料的右键入口。返回 true 表示这次右键被本功能接管。
        /// </summary>
        public static bool OnInteractStart(ICoreAPI api, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel)
        {
            ItemStack stack = slot?.Itemstack;
            if (!IsBillet(stack)) return false;

            EntityPlayer entity = byEntity as EntityPlayer;
            if (entity?.Player == null) return false;

            // 老版胚料（rawweapon-*）先原地升级成 workitem-billet-*，否则熔炉里画不出体素
            if (api.Side == EnumAppSide.Server)
            {
                ItemStack upgraded = UpgradeLegacyBillet(api.World, stack);
                if (upgraded != null)
                {
                    slot.Itemstack = upgraded;
                    slot.MarkDirty();
                    stack = upgraded;
                }
            }

            // 服务端拿到的 BlockSelection 经常只有坐标、Block 是空的，这里自己补查
            Block block = blockSel?.Block;
            if (block == null && blockSel?.Position != null && api.World?.BlockAccessor != null)
            {
                block = api.World.BlockAccessor.GetBlock(blockSel.Position);
            }
            if (block != null && blockSel != null) blockSel.Block = block;

            // 1. 打磨开刃：对着原版砂轮方块右键
            if (IsGrindingWheel(block)) return OnGrind(api, slot, stack, entity.Player, blockSel?.Position);

            // 2. 整体敲薄：烧热的胚料直接右键武器砧，走砧上的「敲薄胚料」配方（见 ThinAnvil）。
            //    普通右键把胚料放上砧，之后用锤子敲击推进厚度，不再弹厚度选择框。

            // 4. 淬火：水方块、装水的桶/水缸，都是原版的 ICoolingMedium，这里只负责判断和启动
            BlockPos coolPos;
            ICoolingMedium medium = FindCoolingMedium(api, blockSel, out coolPos);
            if (medium != null) return TryQuenchStart(api, stack, entity.Player, medium, coolPos);

            // 空中右键：装柄 / 命名
            if (blockSel == null) return OnRightClickAir(api, slot, stack, entity.Player);

            return false;
        }

        /// <summary>
        /// 这个坐标上是不是武器砧（自由锻造用的那种）。敲薄只认武器砧，普通金属砧保持原版。
        /// </summary>
        public static bool IsWeaponAnvilAt(ICoreAPI api, BlockPos pos)
        {
            if (api?.World?.BlockAccessor == null || pos == null) return false;
            BlockEntityAnvil be = api.World.BlockAccessor.GetBlockEntity(pos) as BlockEntityAnvil;
            return be != null && AnvilFreeforge.IsWeaponAnvil(be);
        }

        /// <summary>客户端选完厚度：写进这块料自己的属性，顺手切平滑外观并重建网格。</summary>
        private static void OnThinMessage(IServerPlayer player, WeaponThinMessage msg)
        {
            if (player?.InventoryManager == null) return;

            ItemSlot slot = player.InventoryManager.ActiveHotbarSlot;
            ItemStack stack = slot?.Itemstack;
            if (stack?.Collectible == null || !IsBillet(stack))
            {
                Reply(player, Loc.L("err-thin-billet"));
                return;
            }

            float temp = stack.Collectible.GetTemperature(ServerApi.World, stack);
            float workable = stack.Collectible.Attributes?["workableTemperature"].AsFloat(WorkableTemp) ?? WorkableTemp;
            if (temp < workable)
            {
                Reply(player, Loc.L("err-thin-cold"));
                return;
            }

            float thin = WeaponGeometry.ClampThinTarget(msg?.Thin ?? 0f);
            if (thin <= 0f)
            {
                stack.Attributes.RemoveAttribute(WeaponGeometry.ThinAttr);
            }
            else
            {
                stack.Attributes.SetFloat(WeaponGeometry.ThinAttr, thin);
            }
            if (!string.Equals(WeaponMeshBuilder.ModeOf(stack), WeaponGeometry.ModeSmooth, StringComparison.OrdinalIgnoreCase))
            {
                stack.Attributes.SetString(WeaponGeometry.RenderModeAttr, WeaponGeometry.ModeSmooth);
            }
            WeaponMeshBuilder.BumpGeometryRevision(stack, slot);
            Reply(player, thin <= 0f
                ? Loc.L("msg-thin-restored")
                : Loc.L("msg-thin-done", thin.ToString("0.##")));
        }

        /// <summary>
        /// 精修面板「弯折」页签：把玩家这次记录的一段选区弯折排进待锻打队列，
        /// 不立刻改实际渲染用的 ffSections；必须烧热后到武器砧上逐下锤击才按顺序生效。
        /// </summary>
        private static void OnSectionMessage(IServerPlayer player, WeaponSectionMessage msg)
        {
            if (player?.InventoryManager == null) return;

            ItemSlot slot = player.InventoryManager.ActiveHotbarSlot;
            ItemStack stack = slot?.Itemstack;
            if (stack?.Collectible == null)
            {
                Reply(player, Loc.L("err-thin-billet"));
                return;
            }

            if (msg?.ClearPending == true)
            {
                WeaponBends.ClearPending(stack);
                slot.MarkDirty();
                SendRefineSync(player, stack);
                Reply(player, Loc.L("msg-bend-cleared"));
                return;
            }

            var incoming = new List<WeaponSections.Sec[]>();
            if (msg?.QueueData != null && msg.QueueData.Length > 0)
            {
                incoming = WeaponBends.ParseQueue(msg.QueueData);
            }
            else if (msg?.Data != null && msg.Data.Length > 0)
            {
                float[] data = msg.Data;

                // 客户端 SectionData() 固定每块 8 个数：x0,x1,z0,z1,角度,dx,dz,父层。
                // 以前是拿总长度取模去猜 7 或 5，一旦猜错就整段错位、弯折分段全乱，还不报错；
                // 现在只认 8，长度对不上直接拒收，宁可让玩家重画也不静默改坏数据。
                if (data.Length % 8 != 0)
                {
                    Reply(player, Loc.L("err-bend-format", data.Length));
                    return;
                }

                var list = new List<WeaponSections.Sec>();
                for (int i = 0; i + 7 < data.Length; i += 8)
                {
                    list.Add(new WeaponSections.Sec
                    {
                        X0 = (int)Math.Round(data[i]),
                        X1 = (int)Math.Round(data[i + 1]),
                        Z0 = (int)Math.Round(data[i + 2]),
                        Z1 = (int)Math.Round(data[i + 3]),
                        Angle = data[i + 4],
                        OffX = data[i + 5],
                        OffZ = data[i + 6],
                        Parent = (int)Math.Round(data[i + 7])
                    });
                }
                if (list.Count > 0) incoming.Add(WeaponBends.SnapshotOf(list));
            }

            if (incoming.Count == 0)
            {
                Reply(player, Loc.L("err-bend-none"));
                return;
            }

            WeaponBends.RecordMany(stack, incoming);
            if (!string.Equals(WeaponMeshBuilder.ModeOf(stack),
                    WeaponGeometry.ModeSmooth, StringComparison.OrdinalIgnoreCase))
            {
                stack.Attributes.SetString(WeaponGeometry.RenderModeAttr, WeaponGeometry.ModeSmooth);
            }
            slot.MarkDirty();
            SendRefineSync(player, stack);
            Reply(player, Loc.L("msg-bend-recorded", WeaponBends.PendingCount(stack), WeaponBends.HitsPerBend));
        }

        /// <summary>可锻温度兜底值，取不到物品属性时用（和原版工件一个量级）。</summary>
        public const float WorkableTemp = 550f;

        /// <summary>
        /// 砂轮有「空砂轮 / 装了磨石 / 装了传动轴变成 grindingwheelassembly」几种状态，
        /// 方块类也跟着换，所以一律按方块代码判断，不看类型。
        /// </summary>
        public static bool IsGrindingWheel(Block block)
        {
            string path = block?.Code?.Path;
            return path != null && path.StartsWith("grindingwheel", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsWater(Block block) => IsWaterBlock(block);

        public static bool IsWaterBlock(Block block)
        {
            string path = block?.Code?.Path;
            if (path == null) return false;
            string first = path.Split('-')[0];
            return first == "water" || first == "saltwater";
        }

        /// <summary>
        /// 水方块没有选择框，点水时 BlockSelection 里的 Block 是空的，但坐标是有的。
        /// 原版 getCoolingMedium 就是拿这个坐标去取液体层（layer 2）的方块，这里照做。
        /// </summary>
        public static Block GetWaterAt(ICoreAPI api, BlockSelection blockSel)
        {
            if (api?.World?.BlockAccessor == null || blockSel?.Position == null) return null;

            Block liquid = api.World.BlockAccessor.GetBlock(blockSel.Position, 2);
            if (IsWaterBlock(liquid)) return liquid;

            Block at = api.World.BlockAccessor.GetBlock(blockSel.Position);
            return IsWaterBlock(at) ? at : null;
        }

        private static ItemStack lastGrindStack;
        private static long lastGrindTick;

        /// <summary>正在砂轮上按住右键打磨修型刀口的玩家（uid → 砂轮坐标）。进度由 TrimGrindTick 按时间推进。</summary>
        private static readonly Dictionary<string, BlockPos> trimGrindActive = new Dictionary<string, BlockPos>();

        private static bool OnGrind(ICoreAPI api, ItemSlot slot, ItemStack stack, IPlayer player, BlockPos wheelPos)
        {
            // 方块侧和物品侧可能各触发一次，同一瞬间只记一次
            long now = api.World.ElapsedMilliseconds;
            if (ReferenceEquals(stack, lastGrindStack) && now - lastGrindTick < 150)
            {
                return true;
            }

            int stage = GetStage(stack);
            if (stage < StageShaped)
            {
                if (api.Side == EnumAppSide.Server) Tell(player, Loc.L("demo-need-first", Loc.L("demo-step-shape")));
                return true;
            }
            bool postQuench = stage >= StageQuenched && stage < StageDone;
            // 淬火前：修型磨完后再划新线也照样能磨（只要求还有待磨刀口），淬火后才锁外形
            if (!postQuench && stage >= StageSharp && !WeaponRefine.HasPendingTrim(stack))
            {
                if (api.Side == EnumAppSide.Server && stage < StageQuenched) Tell(player, Loc.L("demo-trim-already"));
                return true;
            }
            if (postQuench && stack.Attributes.GetInt(WeaponRefine.EdgeGrindDoneAttr, 0) > 0)
            {
                if (api.Side == EnumAppSide.Server) Tell(player, Loc.L("demo-already-sharp"));
                return true;
            }

            float temp = stack.Collectible.GetTemperature(api.World, stack);
            if (temp > CoolEnough)
            {
                if (api.Side == EnumAppSide.Server) Tell(player, Loc.L("demo-too-hot", temp, CoolEnough));
                return true;
            }

            if (api.Side != EnumAppSide.Server) return true;

            if (!postQuench)
            {
                // 切割台划线的修型：不再数固定 10 下，改成按住右键按"磨掉的体积"计时，进度见 TrimGrindTick
                if (!WeaponRefine.HasPendingTrim(stack))
                {
                    Tell(player, Loc.L("demo-trim-already"));
                    return true;
                }
                lastGrindStack = stack;
                lastGrindTick = now;
                if (player is IServerPlayer spStart)
                {
                    lock (trimGrindActive) trimGrindActive[spStart.PlayerUID] = wheelPos == null ? null : wheelPos.Copy();
                    WeaponRefine.PendingTrimSummary(stack, out int pendingCuts, out float remainSec, out _);
                    Tell(player, Loc.L("msg-trim-grind-start", pendingCuts, remainSec.ToString("0.##")));
                }
                return true;
            }

            lastGrindStack = stack;
            lastGrindTick = now;

            int hits = stack.Attributes.GetInt(KGrind, 0) + 1;
            stack.Attributes.SetInt(KGrind, hits);

            if (hits >= GrindHits)
            {
                stack.Attributes.SetInt(KGrind, 0);
                // 淬火后的砂轮打磨：开刃斜面到这里才显示
                stack.Attributes.SetInt(WeaponRefine.EdgeGrindDoneAttr, 1);
                WeaponMeshBuilder.BumpGeometryRevision(stack, slot);
                if (player is IServerPlayer spEdge) SendRefineSync(spEdge, stack);
                Tell(player, Loc.L("demo-sharp-done"));
            }
            else
            {
                Tell(player, Loc.L("demo-grinding", hits, GrindHits));
            }

            slot.MarkDirty();
            return true;
        }

        /// <summary>
        /// 修型打磨每 50ms 推进一步：只要玩家还对着同一台砂轮、手里还拿着有待磨刀口的胚料，就按 dt 累加时间；
        /// 磨完一段就把几何重建 + 同步，全磨完就进入 StageSharp（修型完成，形状锁定）。
        /// </summary>
        private static void TrimGrindTick(float dt)
        {
            ICoreServerAPI api = ServerApi;
            if (api == null) return;
            int count;
            lock (trimGrindActive) count = trimGrindActive.Count;
            if (count == 0) return;

            List<KeyValuePair<string, BlockPos>> snapshot;
            lock (trimGrindActive) snapshot = new List<KeyValuePair<string, BlockPos>>(trimGrindActive);

            foreach (var kv in snapshot)
            {
                string uid = kv.Key;
                BlockPos wheelPos = kv.Value;
                IServerPlayer sp = api.World.PlayerByUid(uid) as IServerPlayer;
                if (sp?.InventoryManager == null) { lock (trimGrindActive) trimGrindActive.Remove(uid); continue; }

                ItemSlot slot = sp.InventoryManager.ActiveHotbarSlot;
                ItemStack stack = slot?.Itemstack;
                bool valid = stack != null && IsBillet(stack) && GetStage(stack) < StageQuenched
                             && WeaponRefine.HasPendingTrim(stack);

                if (valid)
                {
                    BlockSelection sel = sp.CurrentBlockSelection;
                    valid = wheelPos != null && sel?.Position != null && sel.Position.Equals(wheelPos)
                            && IsGrindingWheel(api.World.BlockAccessor.GetBlock(wheelPos));
                }
                if (valid)
                {
                    float temp = stack.Collectible.GetTemperature(api.World, stack);
                    if (temp > CoolEnough) valid = false;
                }

                if (!valid)
                {
                    StopTrimGrind(sp);
                    continue;
                }

                bool completed = WeaponRefine.GrindTrimStep(stack, dt, out _, out bool allDone);
                if (!completed) continue;

                WeaponMeshBuilder.BumpGeometryRevision(stack, slot);
                slot.MarkDirty();
                SendRefineSync(sp, stack, true);

                if (allDone)
                {
                    SetStage(stack, StageSharp);
                    stack.Attributes.SetInt(KGrind, 0);
                    slot.MarkDirty();
                    SendRefineSync(sp, stack, true);
                    Tell(sp, Loc.L("demo-trim-done"));
                    lock (trimGrindActive) trimGrindActive.Remove(uid);
                }
                else
                {
                    WeaponRefine.PendingTrimSummary(stack, out int pendingCuts, out float remainSec, out _);
                    Tell(sp, Loc.L("msg-trim-grind-step", pendingCuts, remainSec.ToString("0.##")));
                }
            }
        }

        /// <summary>结束修型打磨（松手 / 移开 / 换物品）：清掉状态并同步最后进度。</summary>
        public static void StopTrimGrind(IServerPlayer sp)
        {
            if (sp?.InventoryManager == null) return;
            string uid = sp.PlayerUID;
            bool had;
            lock (trimGrindActive) had = trimGrindActive.Remove(uid);
            if (!had) return;
            ItemSlot slot = sp.InventoryManager.ActiveHotbarSlot;
            if (slot?.Itemstack != null)
            {
                slot.MarkDirty();
                SendRefineSync(sp, slot.Itemstack, true);
            }
        }

        /// <summary>客户端按住砂轮时，让交互别因为原版砂轮"不是磨刀石就返回 false"而提前结束。</summary>
        public static bool IsHoldingTrimGrind(ItemSlot slot, Block block)
        {
            ItemStack stack = slot?.Itemstack;
            if (stack == null || !IsBillet(stack)) return false;
            if (!IsGrindingWheel(block)) return false;
            if (GetStage(stack) != StageShaped) return false;
            return WeaponRefine.HasPendingTrim(stack);
        }

        private static bool OnRightClickAir(ICoreAPI api, ItemSlot slot, ItemStack stack, IPlayer player)
        {
            int stage = GetStage(stack);

            if (stage == StageQuenched)
            {
                // 淬火后先在砂轮上打磨开刃，才能继续装手柄成型
                if (stack.Attributes.GetInt(WeaponRefine.EdgeGrindDoneAttr, 0) <= 0)
                {
                    if (api.Side == EnumAppSide.Server) Tell(player, Loc.L("demo-need-first", Loc.L("demo-step-sharp")));
                    return true;
                }

                ItemSlot off = player.InventoryManager?.OffhandHotbarSlot;
                ItemStack offStack = off?.Itemstack;
                bool offIsHandle = WeaponHandleItems.IsHandle(offStack);

                if (!offIsHandle)
                {
                    if (api.Side == EnumAppSide.Server) Tell(player, Loc.L("demo-need-handle"));
                    return true;
                }

                // 不直接扣刀柄：先让客户端弹 3D 预览选位界面，玩家确认位置后才真正装柄（见 OnHandleMessage）
                if (api.Side == EnumAppSide.Server && player is IServerPlayer sp && ServerApi != null)
                {
                    ServerApi.Network.GetChannel(ChannelName).SendPacket(new OpenHandleUiMessage(), sp);
                }
                return true;
            }

            if (stage == StageHandled)
            {
                if (api.Side == EnumAppSide.Client && api is Vintagestory.API.Client.ICoreClientAPI capi)
                {
                    string existing = stack.Attributes.GetString(KName, "");
                    ForgeDemoClient.OpenNamingDialog(capi, existing);
                }
                return true;
            }

            if (api.Side == EnumAppSide.Server)
            {
                string need = stage < StageShaped ? Loc.L("demo-step-shape")
                    : stage == StageShaped ? Loc.L("demo-step-grind")
                    : Loc.L("demo-step-quench");
                Tell(player, Loc.L("demo-need-first", need));
            }
            return true;
        }

        /// <summary>
        /// 淬火入口。热胚料 + 原版冷却介质（水 / 装水的桶），这里负责校验温度和阶段、打标记并按住降温。
        /// 降温本身走原版 ICoolingMedium.CoolNow → CollectibleBehaviorQuenchable.CoolToTemperature，
        /// 凉到目标温度后由服务端巡检换成武器。
        /// </summary>
        private static bool TryQuenchStart(ICoreAPI api, ItemStack stack, IPlayer player, ICoolingMedium medium, BlockPos coolPos)
        {
            int stage = GetStage(stack);

            if (stage >= StageQuenched)
            {
                if (api.Side == EnumAppSide.Server)
                {
                    Tell(player, Loc.L("demo-already-quenched"));
                }
                return true;
            }

            if (stage < StageSharp)
            {
                if (api.Side == EnumAppSide.Server)
                {
                    string need = stage < StageShaped ? Loc.L("demo-step-shape") : Loc.L("demo-step-grind");
                    Tell(player, Loc.L("demo-need-first", need));
                }
                return true;
            }

            string metal = AnvilFreeforge.GetMetal(stack);
            float min, max;
            MetalQuenchTable.Get(api, metal, out min, out max);

            float temp = stack.Collectible.GetTemperature(api.World, stack);
            if (temp < min)
            {
                if (api.Side == EnumAppSide.Server)
                {
                    Tell(player, Loc.L("demo-too-cool", temp, Loc.Metal(metal), min));
                }
                return true;
            }
            if (temp > max)
            {
                if (api.Side == EnumAppSide.Server)
                {
                    Tell(player, Loc.L("demo-overheat", temp, Loc.Metal(metal), max));
                }
                return true;
            }

            // 记下这次淬火有效。冷却本身还是由原版介质（水方块 / 装水的桶）来做，
            // 凉到水温后由服务端巡检换成武器。
            stack.Attributes.SetInt(KQuenchArm, 1);
            return true;
        }

        /// <summary>按住水时的每步降温，节奏和原版一致：0.02 → 200*0.02 = 4 度/次。</summary>
        public static void CoolOneStep(ICoreAPI api, ItemSlot slot, BlockPos pos, ICoolingMedium medium, float step)
        {
            if (api?.World == null || medium == null || pos == null) return;
            // 服务端这套内部会 PlaySound，从补丁里调不是主线程会抛异常，声音交给客户端
            bool sizzle = api.Side != EnumAppSide.Server;
            try
            {
                medium.CoolNow(slot, new Vec3d(pos.X + 0.5, pos.Y + 0.5, pos.Z + 0.5), step, sizzle);
            }
            catch (System.Exception e)
            {
                api.Logger.Debug("[freeforge] 冷却调用异常（已忽略）：{0}", e.Message);
            }
        }

        /// <summary>
        /// 找光标指向的原版冷却介质：水方块（BlockForFluidsLayer 自带 ICoolingMedium）、
        /// 装水的木桶/水缸（BlockEntityBarrel），统一按方块接口取，不再自己造介质。
        /// 水没有选择框，点到水面时坐标可能落在水面上方的空气里，所以往下、往上各试一格。
        /// </summary>
        public static ICoolingMedium FindCoolingMedium(ICoreAPI api, BlockSelection blockSel, out BlockPos found)
        {
            found = null;
            if (api?.World?.BlockAccessor == null || blockSel?.Position == null) return null;

            BlockPos[] candidates = new[]
            {
                blockSel.Position,
                blockSel.Position.AddCopy(0, 1, 0),
                blockSel.Position.AddCopy(0, -1, 0),
            };

            for (int i = 0; i < candidates.Length; i++)
            {
                BlockPos pos = candidates[i];

                Block liquid = api.World.BlockAccessor.GetBlock(pos, 2);
                ICoolingMedium medium = liquid?.GetInterface<ICoolingMedium>(api.World, pos);
                if (medium != null) { found = pos; return medium; }

                Block solid = api.World.BlockAccessor.GetBlock(pos);
                if (solid != null && !ReferenceEquals(solid, liquid))
                {
                    medium = solid.GetInterface<ICoolingMedium>(api.World, pos);
                    if (medium != null) { found = pos; return medium; }
                }
            }
            return null;
        }

        /// <summary>把胚料换成武器物品，保留体素形状、名字和材质。</summary>
        public static ItemStack CreateWeapon(IWorldAccessor world, ItemStack billet)
        {
            string metal = AnvilFreeforge.GetMetal(billet);
            if (string.IsNullOrEmpty(metal)) return null;

            Item item = world.GetItem(new AssetLocation("freeforge:" + WeaponPrefix + metal));
            if (item == null) return null;

            ItemStack weapon = new ItemStack(item, 1);

            byte[] voxels = billet.Attributes.GetBytes("voxels", null);
            if (voxels != null && voxels.Length > 0) weapon.Attributes.SetBytes("voxels", voxels);

            // 外形是靠矢量刀口剪出来的，这些必须跟着走到武器上，否则成型的刃口会退回方块
            // 渲染模式和翻转也要带过去：不然胚料是平滑的、淬完火突然变方块，尺寸也会跟着跳
            foreach (string key in new[] { WeaponRefine.CutHistAttr, WeaponRefine.CutPtsAttr,
                                           WeaponRefine.MaskAttr, WeaponRefine.BaseSubAttr,
                                           WeaponRefine.EdgeAttr, WeaponRefine.EdgeSideAttr, WeaponRefine.EdgeSidesAttr, WeaponGeometry.RenderModeAttr,
                                           WeaponRefine.EdgeTipAttr,
                                           WeaponRefine.TrimGrindDoneAttr, WeaponRefine.EdgeGrindDoneAttr,
                                           WeaponRefine.CutGrindAttr,
                                           WeaponGeometry.ThinAttr,
                                           WeaponSections.Attr, WeaponSections.AttrVer,
                                           HandleGeometry.Attr, HandleGeometry.AttrY, HandleGeometry.AttrZ,
                                           HandleGeometry.AttrRX, HandleGeometry.AttrRY, HandleGeometry.AttrRZ, HandleGeometry.AttrFlip,
                                           HandleBonusApi.ItemAttr, HandleBonusApi.WoodAttr, HandleBonusApi.WrappedAttr,
                                           HandleBonusApi.WrapAttr, HandleBonusApi.OwnAttr, HandleBonusApi.BonusAttr,
                                           HandleBonusApi.PartsAttr,
                                           ItemForgedWeapon.FlipAttr })
            {
                IAttribute attr = billet.Attributes[key];
                if (attr != null) weapon.Attributes[key] = attr.Clone();
            }

            // 有精修 / 刃口的成品一律用平滑外观：方块网格表达不了 1/64 的刀口和楔形，
            // 强行方块显示等于把玩家修出来的形状丢掉。玩家显式指定过模式的照他指定的来。
            if (!weapon.Attributes.HasAttribute(WeaponGeometry.RenderModeAttr)
                && (weapon.Attributes.HasAttribute(WeaponRefine.EdgeAttr)
                    || weapon.Attributes.HasAttribute(WeaponRefine.MaskAttr)
                    || weapon.Attributes.HasAttribute(WeaponRefine.CutPtsAttr)))
            {
                weapon.Attributes.SetString(WeaponGeometry.RenderModeAttr, WeaponGeometry.ModeSmooth);
            }

            string name = billet.Attributes.GetString(KName, null);
            if (!string.IsNullOrEmpty(name)) weapon.Attributes.SetString("customName", name);

            // 成品只认"已经锻打生效"的分区外形；还没上砧锤够次数的弯折记录一律丢掉，
            // 否则玩家只是记了计划、没锻打，成刀也照样是弯的
            int pending = WeaponBends.PendingCount(billet);
            WeaponBends.ClearPending(weapon);
            WeaponBends.ClearPending(billet);
            if (pending > 0)
            {
                world?.Logger?.Notification("[freeforge] 成刀时丢弃了 {0} 段未锻打的弯折记录", pending);
            }
            // 胚料上已经锤生效的分区会原样带到成品：如果这把刀看着是弯的，
            // 这行日志能说明弯是"这块胚料早就锻弯过"，还是别的原因
            System.Collections.Generic.List<WeaponSections.Sec> kept = WeaponSections.Load(weapon);
            int bentNow = 0;
            for (int i = 0; i < kept.Count; i++) if (Math.Abs(kept[i].Angle) > 0.01f) bentNow++;
            if (kept.Count > 0)
            {
                world?.Logger?.Notification("[freeforge] 成刀继承了胚料的 {0} 段分区（带角度 {1} 段）",
                    kept.Count, bentNow);
            }

            weapon.Attributes.SetString("weaponMetal", metal);
            weapon.Attributes.SetInt("quenched", 1);

            item.SetTemperature(world, weapon, 20f, true);

            // 淬火成型这一刻把数值算好写进这一把自己：伤害 / 范围 / 攻速倍率
            ItemForgedWeapon.RecomputeStats(weapon);

            return weapon;
        }

        /// <summary>
        /// 每个玩家上一次收到的那份属性指纹。同一份属性不再重复整包下发，
        /// 属性里含体素，一次动作一整包在联机和大武器上很吃带宽。
        /// </summary>
        private static readonly Dictionary<string, long> lastRefineSync = new Dictionary<string, long>();

        private static long SyncSig(byte[] data)
        {
            // FNV-1a 64：只用来判断"和上次发的是不是同一份"，不参与任何持久化
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < data.Length; i++)
            {
                h ^= data[i];
                h *= 1099511628211UL;
            }
            return (long)h;
        }

        /// <summary>
        /// 把服务端这一份物品属性打包推给客户端（精修后客户端那份不会自己跟着变）。
        /// <paramref name="force"/> = true 时不去重，用于"客户端那份已经错了，必须重发"的场合。
        /// </summary>
        public static void SendRefineSync(IServerPlayer player, ItemStack stack, bool force = false)
        {
            if (player == null || stack?.Attributes == null || ServerApi == null) return;
            byte[] data = ((TreeAttribute)stack.Attributes).ToBytes();

            long sig = SyncSig(data);
            string key = player.PlayerUID ?? "?";
            if (!force && lastRefineSync.TryGetValue(key, out long last) && last == sig) return;
            lastRefineSync[key] = sig;

            ServerApi.Network.GetChannel(ChannelName).SendPacket(new RefineSyncMessage { Data = data }, player);
        }

        /// <summary>
        /// 面板提交的一刀：先核对面板看到的体素哈希，再走与命令完全相同的 Apply。
        /// </summary>
        private static void OnRefineStrokeMessage(IServerPlayer player, RefineStrokeMessage msg)
        {
            if (player == null || msg?.Xs == null || msg.Zs == null) return;

            ItemSlot slot = player.InventoryManager?.ActiveHotbarSlot;
            ItemStack stack = slot?.Itemstack;
            if (stack == null || !WeaponMeshBuilder.IsBillet(stack))
            {
                Reply(player, Loc.L("err-refine-billet"));
                return;
            }

            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            if (voxels == null)
            {
                Reply(player, Loc.L("err-refine-novoxels"));
                return;
            }

            if (WeaponMeshBuilder.Hash(voxels) != msg.ExpectHash)
            {
                // 面板画的时候和服务端现在的状态不一致：拒收，并把最新的推回去让面板重开
                Reply(player, Loc.L("err-refine-stale"));
                // 这一份客户端肯定没有：绕过"同指纹不发"的去重，强制重发
                SendRefineSync(player, stack, true);
                return;
            }

            WeaponRefine.Outcome o;

            // 刃口模式：只记"这一段边界要开刃"，不动任何体素
            if (msg.ClearEdge)
            {
                WeaponRefine.ClearEdges(stack);
                slot.MarkDirty();
                SendRefineSync(player, stack);
                Reply(player, Loc.L("msg-edge-clear"));
                return;
            }

            if (msg.ClearTip)
            {
                WeaponRefine.ClearEdgeTip(stack);
                slot.MarkDirty();
                SendRefineSync(player, stack);
                Reply(player, Loc.L("msg-edge-tip-clear"));
                return;
            }

            if (msg.Tip)
            {
                if (msg.Xs == null || msg.Zs == null || msg.Xs.Length < 2 || msg.Zs.Length < 2)
                {
                    Reply(player, Loc.L("err-refine-line"));
                    return;
                }
                o = WeaponRefine.ApplyEdgeTip(stack, msg.Xs[0], msg.Zs[0], msg.Xs[1], msg.Zs[1]);
                if (!o.Ok)
                {
                    ServerApi?.SendIngameError(player, o.ErrorKey, Loc.L(o.ErrorKey));
                    // 被拒收：属性没变但客户端面板已经按本地改动画过了，必须强推一份把它拉回服务端真相
                    SendRefineSync(player, stack, true);
                    return;
                }
                slot.MarkDirty();
                SendRefineSync(player, stack);
                Reply(player, Loc.L("msg-edge-tip"));
                return;
            }

            if (msg.Edge)
            {
                // Brush = 面板涂抹的格子；否则是老的一段折线
                if (msg.Brush)
                {
                    o = WeaponRefine.ApplyEdgeBrush(stack, msg.Xs, msg.Zs);
                }
                else
                {
                    if (msg.Xs.Length < 2 || msg.Zs.Length < 2)
                    {
                        Reply(player, Loc.L("err-refine-line"));
                        return;
                    }

                    o = WeaponRefine.ApplyEdge(stack, msg.Xs, msg.Zs, msg.Side);
                }

                if (!o.Ok)
                {
                    ServerApi?.SendIngameError(player, o.ErrorKey, Loc.L(o.ErrorKey));
                    // 被拒收：属性没变但客户端面板已经按本地改动画过了，必须强推一份把它拉回服务端真相
                    SendRefineSync(player, stack, true);
                    return;
                }

                slot.MarkDirty();
                SendRefineSync(player, stack);

                System.Collections.Generic.List<float[]> edges = WeaponRefine.LoadEdgesRaw(stack);
                float lenSub = WeaponRefine.EdgeLengthSub(edges);
                Reply(player, Loc.L("msg-edge", edges.Count,
                    (lenSub / WeaponGeometry.SubDiv).ToString("0.#")));
                return;
            }

            if (msg.Line)
            {
                if (msg.Xs.Length < 2 || msg.Zs.Length < 2)
                {
                    Reply(player, Loc.L("err-refine-line"));
                    return;
                }
                o = WeaponRefine.ApplyCut(stack, msg.Xs, msg.Zs, msg.Side, msg.Extend);
                if (StrokeLog)
                {
                    byte[,,] vx = WeaponMeshBuilder.VoxelsOf(stack);
                    bool hasMask = WeaponRefine.LoadMask(stack, vx,
                        WeaponGeometry.Pack(vx, stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0),
                            WeaponMeshBuilder.SizeFor(stack))) != null;
                    ServerApi?.Logger?.Notification(
                        "[freeforge] 裁切：点 {0}→{1} 侧={2} ok={3} 错误={4} 磨掉={5} 保留={6} 刀口数={7} 掩码={8}",
                        msg.Xs[0] + "," + msg.Zs[0],
                        msg.Xs[msg.Xs.Length - 1] + "," + msg.Zs[msg.Zs.Length - 1],
                        msg.Side, o.Ok, o.ErrorKey ?? "-", o.RemovedSub, o.AfterSub,
                        WeaponRefine.LoadCuts(stack).Count, hasMask ? "有" : "无");
                }
            }
            else if (msg.Brush)
            {
                o = WeaponRefine.ApplyBrush(stack, msg.Xs, msg.Zs);
            }
            else
            {
                o = WeaponRefine.Apply(stack, msg.Xs, msg.Zs, msg.KeepX, msg.KeepZ, msg.Closed);
            }
            if (!o.Ok)
            {
                string err = o.ErrorKey == "err-refine-limit"
                    ? Loc.L("err-refine-limit", o.PercentRemain)
                    : (o.ErrorKey == "err-refine-empty-paint" || o.ErrorKey == "err-refine-line"
                        ? Loc.L(o.ErrorKey)
                        : Loc.L(o.ErrorKey, o.GridW, o.GridH));

                // 屏幕正中弹红字，别再往聊天栏刷
                ServerApi?.SendIngameError(player, o.ErrorKey, err);
                // 同上：拒收后强推一份，别让面板停在服务端并不认可的状态
                SendRefineSync(player, stack, true);
                return;
            }

            slot.MarkDirty();
            SendRefineSync(player, stack);
            Reply(player, Loc.L("msg-refine", o.RemovedSub,
                ((float)o.RemovedSub / WeaponGeometry.SubDiv).ToString("0.##"),
                o.BeforeSub, o.AfterSub, o.AllowanceSub));
        }

        private static void Reply(IServerPlayer player, string text)
        {
            ServerApi?.SendMessage(player, GlobalConstants.GeneralChatGroup, text, EnumChatType.Notification);
        }

        public static void InitServer(ICoreServerAPI api)
        {
            ServerApi = api;
            Api = api;
            api.Network.RegisterChannel(ChannelName)
                .RegisterMessageType(typeof(WeaponNameMessage))
                .RegisterMessageType(typeof(WeaponPoseMessage))
                .RegisterMessageType(typeof(WeaponPoseAdjustMessage))
                .RegisterMessageType(typeof(RefineSyncMessage))
                .RegisterMessageType(typeof(RefineStrokeMessage))
                .RegisterMessageType(typeof(WeaponSwingMessage))
                .RegisterMessageType(typeof(OpenSwingPickerMessage))
                .RegisterMessageType(typeof(WeaponThinMessage))
                .RegisterMessageType(typeof(WeaponSectionMessage))
                .RegisterMessageType(typeof(OpenRefineUiMessage))
                .RegisterMessageType(typeof(OpenHandleUiMessage))
                .RegisterMessageType(typeof(WeaponHandleMessage))
                .RegisterMessageType(typeof(ExportObjMessage))
                .SetMessageHandler<WeaponNameMessage>(OnNameMessage)
                .SetMessageHandler<RefineStrokeMessage>(OnRefineStrokeMessage)
                .SetMessageHandler<WeaponSwingMessage>(OnSwingMessage)
                .SetMessageHandler<WeaponThinMessage>(OnThinMessage)
                .SetMessageHandler<WeaponSectionMessage>(OnSectionMessage)
                .SetMessageHandler<WeaponPoseAdjustMessage>(OnPoseAdjustMessage)
                .SetMessageHandler<WeaponHandleMessage>(OnHandleMessage);

            // 不管用的是水方块、水桶还是水缸，只要凉到 20 度就把胚料换成武器
            api.Event.RegisterGameTickListener(QuenchCheckTick, 100);
            // 修型打磨：按住砂轮右键时按时间逐段磨掉划线切掉的体积（每 50ms 一步）
            api.Event.RegisterGameTickListener(TrimGrindTick, 50);
        }

        /// <summary>
        /// UI 的一次微调：客户端只报“目标绝对值”，服务端把它写进那一把武器自己的属性里。
        /// 属性跟着物品堆叠走，所以别的武器、原版物品都不会被牵动。
        /// </summary>
        private static void OnPoseAdjustMessage(IServerPlayer player, WeaponPoseAdjustMessage msg)
        {
            if (player?.InventoryManager == null) return;

            WeaponPoseKind kind = (WeaponPoseKind)msg.Kind;
            ItemSlot slot = kind == WeaponPoseKind.Hand
                ? player.InventoryManager.ActiveHotbarSlot
                : FindPoseSlot(player, msg);

            if (slot?.Itemstack?.Collectible == null || !WeaponMeshBuilder.IsForgeItem(slot.Itemstack)) return;

            // Axis = -1：恢复默认（自由摆放那套做法就是整份删掉，等于回到原版坐标）
            if (msg.Axis < 0) WeaponPose.ClearValues(slot.Itemstack, kind);
            else WeaponPose.SetValue(slot.Itemstack, kind, msg.Axis, msg.Value);
            slot.MarkDirty();

            // 这里以前每改一步就让那个方块重新生成网格（Target=6）。但网格是我们自己按属性实时画的，
            // 每步强制重算反而会在两次重建之间露出空帧，看着就是"调姿态时武器在闪"。
            // 客户端已经先在本地那份物品堆叠上写过数值，画面立刻跟手；服务端只负责落盘。
        }

        private static ItemSlot FindPoseSlot(IServerPlayer player, WeaponPoseAdjustMessage msg)
        {
            BlockPos pos = new BlockPos(msg.Bx, msg.By, msg.Bz);
            BlockEntity be = ServerApi.World.BlockAccessor.GetBlockEntity(pos);
            if (be == null) return null;

            IInventory inv = null;
            if (be is IBlockEntityContainer container) inv = container.Inventory;
            else
            {
                // 工具架的背包是私有的，反射拿一下
                // 工具架的背包是 public 字段，反射查找要同时带上 Public 与 NonPublic
                inv = be.GetType().GetField("inventory", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)?.GetValue(be) as IInventory;
            }
            if (inv == null) return null;

            // 先按点中的格子取，取不到再退化为“这个方块里第一把我们的武器”
            if (msg.SelIndex >= 0 && msg.SelIndex < inv.Count)
            {
                ItemSlot hit = inv[msg.SelIndex];
                if (hit?.Itemstack?.Collectible is ItemForgedWeapon) return hit;
            }
            foreach (ItemSlot s in inv)
            {
                if (s?.Itemstack?.Collectible is ItemForgedWeapon) return s;
            }
            return null;
        }

        private static void QuenchCheckTick(float dt)
        {
            if (ServerApi?.World?.AllOnlinePlayers == null) return;
            foreach (IPlayer player in ServerApi.World.AllOnlinePlayers)
            {
                if (player?.InventoryManager == null) continue;
                TryFinishQuench(player, player.InventoryManager.ActiveHotbarSlot);
                TryFinishQuench(player, player.InventoryManager.OffhandHotbarSlot);
            }
        }

        private static void TryFinishQuench(IPlayer player, ItemSlot slot)
        {
            ItemStack stack = slot?.Itemstack;
            if (!IsBillet(stack)) return;
            if (stack.Attributes.GetInt(KQuenchArm, 0) <= 0) return;
            if (GetStage(stack) != StageSharp) return;
            if (stack.Collectible.GetTemperature(ServerApi.World, stack) > 21f) return;

            stack.Attributes.SetInt(KQuenchArm, 0);
            stack.Attributes.SetInt(KGrind, 0);
            SetStage(stack, StageQuenched);
            slot.MarkDirty();
            ServerApi.Logger.Notification("[freeforge] 淬火完成：{0} 金属={1}",
                stack.Collectible.Code, AnvilFreeforge.GetMetal(stack));

            if (player is IServerPlayer sp)
                ServerApi.SendIngameError(sp, "freeforge-forge", Loc.L("demo-quench-done"));
        }

        private static void OnNameMessage(IServerPlayer player, WeaponNameMessage msg)
        {
            if (player?.InventoryManager == null) return;

            ItemSlot slot = player.InventoryManager.ActiveHotbarSlot;
            ItemStack stack = slot?.Itemstack;
            if (!IsBillet(stack) || GetStage(stack) != StageHandled) return;

            string name = (msg?.Name ?? "").Trim();
            if (name.Length == 0) return;
            if (name.Length > 24) name = name.Substring(0, 24);

            stack.Attributes.SetString(KName, name);

            ItemStack weapon = CreateWeapon(ServerApi.World, stack);
            if (weapon == null)
            {
                ServerApi.Logger.Warning("[freeforge] 取名后换武器失败：金属={0}", AnvilFreeforge.GetMetal(stack));
                slot.MarkDirty();
                return;
            }

            weapon.Attributes.SetString(KName, name);
            slot.Itemstack = weapon;
            slot.MarkDirty();

            Tell(player, Loc.L("demo-named-done", name));

            // 刚生成成品就弹一次挥砍动作选择；玩家不选就保持武器自带动作
            ServerApi.Network.GetChannel(ChannelName).SendPacket(new OpenSwingPickerMessage(), player);
        }

        /// <summary>
        /// 3D 预览里确认的刀柄位置：淬火后首次装柄会扣掉副手那把刀柄（裸柄/裹柄都行）并进入"已装柄"阶段；
        /// 已装柄的胚料再提交只更新位置（不重复扣刀柄）。
        /// </summary>
        private static void OnHandleMessage(IServerPlayer player, WeaponHandleMessage msg)
        {
            if (player?.InventoryManager == null) return;

            ItemSlot slot = player.InventoryManager.ActiveHotbarSlot;
            ItemStack stack = slot?.Itemstack;
            if (!IsBillet(stack)) return;

            int stage = GetStage(stack);
            if (stage != StageQuenched && stage != StageHandled) return;

            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            if (voxels == null) return;

            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), WeaponMeshBuilder.SizeFor(stack));
            if (!p.Valid) return;

            // 柄种类：已装过柄的按武器上记的柄物品码，首装按副手这把柄；都没有则按日本刀柄
            ItemStack defSrc = stack.Attributes.HasAttribute(HandleBonusApi.ItemAttr)
                ? stack
                : player.InventoryManager.OffhandHotbarSlot?.Itemstack;
            HandleGeometry.HandleDef def = HandleGeometry.DefOf(defSrc);

            float x = HandleGeometry.ClampX(p, msg?.X ?? def.DefaultX);
            HandleGeometry.HXform hx = HandleGeometry.Clamp(p, new HandleGeometry.HXform
            {
                X = x,
                Y = msg?.Y ?? 0f,
                Z = msg?.Z ?? 0f,
                RX = msg?.RX ?? 0f,
                RY = msg?.RY ?? 0f,
                RZ = msg?.RZ ?? 0f,
                Flip = msg?.Flip ?? 0
            });

            if (stage == StageQuenched)
            {
                if (stack.Attributes.GetInt(WeaponRefine.EdgeGrindDoneAttr, 0) <= 0)
                {
                    Tell(player, Loc.L("demo-need-first", Loc.L("demo-step-sharp")));
                    return;
                }

                ItemSlot off = player.InventoryManager.OffhandHotbarSlot;
                ItemStack offStack = off?.Itemstack;
                if (!WeaponHandleItems.IsHandle(offStack))
                {
                    Tell(player, Loc.L("demo-need-handle"));
                    return;
                }

                // 先记刀柄来源与增益，再扣掉副手那把（裸柄、裹柄都行，扣的是哪把就记哪把）
                HandleBonusApi.Attach(stack, offStack);

                offStack.StackSize--;
                if (offStack.StackSize <= 0) off.Itemstack = null;
                off.MarkDirty();

                SetStage(stack, StageHandled);
            }

            HandleGeometry.Save(stack, hx);
            x = hx.X;
            slot.MarkDirty();
            SendRefineSync(player, stack);

            if (stage == StageQuenched) Tell(player, Loc.L("demo-handle-done"));
            else ServerApi?.SendIngameError(player, "freeforge-forge", Loc.L("msg-handle-moved", x));
        }

        /// <summary>让客户端把精修面板打开（/refineui 与热键都走这里）。</summary>
        public static void SendOpenRefineUi(IServerPlayer player)
        {
            if (player == null || ServerApi == null) return;
            ServerApi.Network.GetChannel(ChannelName).SendPacket(new OpenRefineUiMessage(), player);
        }

        /// <summary>客户端选完动作组：只写手上这一把的属性。</summary>
        private static void OnSwingMessage(IServerPlayer player, WeaponSwingMessage msg)
        {
            if (player?.InventoryManager == null) return;

            string displayName;
            if (!SwingAnimationSets.Apply(player.InventoryManager.ActiveHotbarSlot, msg?.Set, out displayName))
            {
                Reply(player, Loc.L("err-anim-set"));
                return;
            }
            Reply(player, Loc.L("msg-anim-set", displayName));
        }
    }

    /// <summary>手持胚料时拦截原版右键行为。</summary>
    [HarmonyPatch(typeof(CollectibleObject), "OnHeldInteractStart")]
    public class PatchForgeDemoInteract
    {
        static bool Prefix(CollectibleObject __instance, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel,
            bool firstEvent, ref EnumHandHandling handling)
        {
            if (!firstEvent) return true;
            if (__instance is not Item) return true;
            if (!ForgeDemo.IsBillet(slot?.Itemstack)) return true;
            if (byEntity is not EntityPlayer) return true;

            ICoreAPI api = byEntity.World?.Api;
            if (api == null) return true;

            if (ForgeDemo.OnInteractStart(api, slot, byEntity, blockSel))
            {
                handling = EnumHandHandling.PreventDefault;
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// 按住水面时逐步降温。原版这段写在 CollectibleObject.OnHeldInteractStep 里靠 getCoolingMedium 驱动，
    /// 但水方块没有选择框、blockSel.Block 是 null，原版那条路走不通，这里按原版同样的节奏自己驱动。
    /// </summary>
    [HarmonyPatch(typeof(CollectibleObject), "OnHeldInteractStep")]
    public class PatchForgeDemoInteractStep
    {
        static bool Prefix(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, ref bool __result)
        {
            ItemStack stack = slot?.Itemstack;
            if (!ForgeDemo.IsBillet(stack)) return true;
            if (stack.Attributes.GetInt(ForgeDemo.KQuenchArm, 0) <= 0) return true;

            ICoreAPI api = byEntity?.World?.Api ?? ForgeDemo.Api;
            if (api == null) return true;

            BlockPos coolPos;
            ICoolingMedium medium = ForgeDemo.FindCoolingMedium(api, blockSel, out coolPos);
            if (medium == null) return true;

            ForgeDemo.CoolOneStep(api, slot, coolPos, medium, 0.02f);
            __result = true;
            return false;
        }
    }

    /// <summary>
    /// 方块侧拦截：砂轮的原版交互写在 BlockAxleAttachment / BlockGrindingWheelAssembly 两个重写方法里，
    /// 水方块走 Block 基类，三处都要挂，否则右键会被原版先吃掉。
    /// </summary>
    public static class ForgeDemoBlockHooks
    {
        public static bool TryIntercept(Block block, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref bool result)
        {
            if (byPlayer?.InventoryManager == null) return true;

            ItemStack held = byPlayer.InventoryManager.ActiveHotbarSlot?.Itemstack;
            if (!ForgeDemo.IsBillet(held)) return true;

            if (block == null) return true;
            if (!ForgeDemo.IsGrindingWheel(block) && !ForgeDemo.IsWaterBlock(block)) return true;

            ICoreAPI api = world?.Api;
            if (api == null) return true;

            EntityAgent agent = byPlayer.Entity;
            if (agent == null) return true;

            BlockSelection sel = blockSel ?? new BlockSelection();
            if (sel.Block == null) sel.Block = block;

            result = ForgeDemo.OnInteractStart(api, byPlayer.InventoryManager.ActiveHotbarSlot, agent, sel);

            // 没接管就把这次右键还给原版
            return !result;
        }
    }

    [HarmonyPatch(typeof(Block), "OnBlockInteractStart")]
    public class PatchForgeDemoBlockInteract
    {
        static bool Prefix(Block __instance, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref bool __result)
        {
            return ForgeDemoBlockHooks.TryIntercept(__instance, world, byPlayer, blockSel, ref __result);
        }
    }

    /// <summary>空砂轮 / 只装了磨石的砂轮。</summary>
    [HarmonyPatch(typeof(Vintagestory.GameContent.Mechanics.BlockAxleAttachment), "OnBlockInteractStart")]
    public class PatchForgeDemoAxleAttachmentInteract
    {
        static bool Prefix(Vintagestory.GameContent.Mechanics.BlockAxleAttachment __instance, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref bool __result)
        {
            return ForgeDemoBlockHooks.TryIntercept(__instance, world, byPlayer, blockSel, ref __result);
        }
    }

    /// <summary>装了传动轴后换成的 grindingwheelassembly 方块。</summary>
    [HarmonyPatch(typeof(Vintagestory.GameContent.Mechanics.BlockGrindingWheelAssembly), "OnBlockInteractStart")]
    public class PatchForgeDemoWheelAssemblyInteract
    {
        static bool Prefix(Vintagestory.GameContent.Mechanics.BlockGrindingWheelAssembly __instance, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref bool __result)
        {
            return ForgeDemoBlockHooks.TryIntercept(__instance, world, byPlayer, blockSel, ref __result);
        }
    }

    /// <summary>
    /// 修型打磨（淬火前）：原版砂轮的 Step 会判断"手里不是磨刀石"就返回 false 结束交互，
    /// 这里在按住期间把返回值顶成 true，松开后由 Stop/Cancel 收尾。
    /// </summary>
    [HarmonyPatch(typeof(Block), "OnBlockInteractStep")]
    public class PatchTrimGrindStepBase
    {
        static bool Prefix(Block __instance, IWorldAccessor world, IPlayer byPlayer, ref bool __result)
        {
            if (!ForgeDemo.IsHoldingTrimGrind(byPlayer?.InventoryManager?.ActiveHotbarSlot, __instance)) return true;
            __result = true;
            return false;
        }
    }

    [HarmonyPatch(typeof(Vintagestory.GameContent.Mechanics.BlockGrindingWheelAssembly), "OnBlockInteractStep")]
    public class PatchTrimGrindStepAssembly
    {
        static bool Prefix(Vintagestory.GameContent.Mechanics.BlockGrindingWheelAssembly __instance, IWorldAccessor world, IPlayer byPlayer, ref bool __result)
        {
            if (!ForgeDemo.IsHoldingTrimGrind(byPlayer?.InventoryManager?.ActiveHotbarSlot, __instance)) return true;
            __result = true;
            return false;
        }
    }

    [HarmonyPatch(typeof(Block), "OnBlockInteractStop")]
    public class PatchTrimGrindStop
    {
        static void Postfix(IWorldAccessor world, IPlayer byPlayer)
        {
            if (world?.Side == EnumAppSide.Server) ForgeDemo.StopTrimGrind(byPlayer as IServerPlayer);
        }
    }

    [HarmonyPatch(typeof(Block), "OnBlockInteractCancel")]
    public class PatchTrimGrindCancel
    {
        static void Postfix(IWorldAccessor world, IPlayer byPlayer)
        {
            if (world?.Side == EnumAppSide.Server) ForgeDemo.StopTrimGrind(byPlayer as IServerPlayer);
        }
    }
}


