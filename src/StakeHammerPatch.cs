using System;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Vintagestory.GameContent;

namespace Freeforge
{
    /// <summary>
    /// 钢桩砧上的锤子操作（不改原版锤子物品，用 Harmony 在几个入口上分流）：
    ///   - F 模式选单：GetToolModes 在瞄准有工件的钢桩砧时给出「移动工件 / 弯折」两项
    ///   - 左键按下：副手必须有钳子；弯折模式直接发一次敲击，移动模式开始按住拖动
    ///   - 按住拖动期间每 tick 按视线与砧面求交平滑改 Slide，松手发消息让服务端按 1 体素吸附
    ///   - 锤子右键旋转与放件/取件在 BlockForgeStake.OnBlockInteractStart 里
    /// </summary>
    [HarmonyPatch(typeof(ItemHammer), "GetToolModes")]
    public static class PatchHammerStakeToolModes
    {
        static void Postfix(ItemSlot slot, IClientPlayer forPlayer, BlockSelection blockSel, ref SkillItem[] __result)
        {
            if (blockSel?.Position == null || forPlayer == null) return;
            if (!(forPlayer.Entity?.World?.BlockAccessor?.GetBlockEntity(blockSel.Position) is BlockEntityForgeStake be)) return;
            if (!be.HasWorkItem) return;
            ICoreClientAPI capi = forPlayer.Entity?.World?.Api as ICoreClientAPI;
            if (capi == null) capi = StakeHammerPatch.Capi;
            if (capi == null) return;
            __result = StakeAnvil.BuildToolModes(capi);
        }
    }

    [HarmonyPatch(typeof(ItemHammer), "OnHeldAttackStart")]
    public static class PatchHammerStakeAttackStart
    {
        static bool Prefix(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel,
            ref EnumHandHandling handling)
        {
            if (blockSel?.Position == null || byEntity?.World == null) return true;
            if (!(byEntity.World.BlockAccessor.GetBlockEntity(blockSel.Position) is BlockEntityForgeStake be)) return true;
            if (!be.HasWorkItem) return true;

            // 拦下原版挥砍/攻击，引擎仍会回传服务端（服务端只拦截，不重复执行）
            handling = EnumHandHandling.PreventDefault;
            if (byEntity.World.Side != EnumAppSide.Client) return false;

            ICoreClientAPI capi = byEntity.World.Api as ICoreClientAPI;
            if (capi == null) return false;
            if (!(byEntity is EntityPlayer ep) || ep.Player == null) return false;

            if (!StakeAnvil.HasTongsInOffhand(ep.Player))
            {
                capi.TriggerIngameError(StakeHammerPatch.ErrorSender, "stake-tongs", Loc.L("err-stake-need-tongs"));
                return false;
            }

            int mode = slot?.Itemstack?.Attributes?.GetInt(StakeAnvil.ModeAttr, 0) == StakeAnvil.ModeBend
                ? StakeAnvil.ModeBend : StakeAnvil.ModeMove;
            capi.Logger?.Notification("[ffstake] attack start mode={0}", mode);

            if (mode == StakeAnvil.ModeBend)
            {
                StakeHammerPatch.SendAction(capi, 2, blockSel.Position, 0f);
            }
            else
            {
                StakeClientDrag.Begin(capi, blockSel.Position, be.Slide, be.SlideZ);
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(ItemHammer), "OnHeldAttackStep")]
    public static class PatchHammerStakeAttackStep
    {
        static bool Prefix(ref bool __result)
        {
            if (!StakeClientDrag.IsDragging) return true;
            // 按住左键移动工件期间保持"正在使用"，松手才会走 Stop
            __result = true;
            return false;
        }
    }

    [HarmonyPatch(typeof(CollectibleObject), "OnHeldAttackStop")]
    public static class PatchHammerStakeAttackStop
    {
        static void Postfix(EntityAgent byEntity)
        {
            if (!StakeClientDrag.IsDragging) return;
            if (byEntity?.World?.Side != EnumAppSide.Client) return;
            StakeClientDrag.End("attack-stop");
        }
    }

    [HarmonyPatch(typeof(ItemHammer), "OnHeldAttackCancel")]
    public static class PatchHammerStakeAttackCancel
    {
        static void Postfix(EntityAgent byEntity)
        {
            if (!StakeClientDrag.IsDragging) return;
            if (byEntity?.World?.Side != EnumAppSide.Client) return;
            StakeClientDrag.End("attack-cancel");
        }
    }

    /// <summary>物理鼠标左键抬起：最可靠的结束拖动信号（不依赖 HandUse/InWorldMouseButton 状态机）。</summary>
    [HarmonyPatch(typeof(SystemMouseInWorldInteractions), "OnMouseUp")]
    public static class PatchStakeMouseUp
    {
        static void Postfix(MouseEvent args)
        {
            if (args?.Button == EnumMouseButton.Left)
                StakeClientDrag.End("mouse-up");
        }
    }

    public static class StakeHammerPatch
    {
        public static ICoreClientAPI Capi;
        public static readonly object ErrorSender = new object();

        public static void SendAction(ICoreClientAPI capi, int op, BlockPos pos, float value, float value2 = 0f)
        {
            if (capi == null || pos == null) return;
            try
            {
                capi.Network.GetChannel(StakeAnvil.ChannelName).SendPacket(new StakeAnvil.StakeActionMessage
                {
                    Op = op, X = pos.X, Y = pos.Y, Z = pos.Z, Value = value, Value2 = value2
                });
            }
            catch (Exception e)
            {
                capi.Logger.Warning("[freeforge] 发送钢桩砧操作失败: " + e.Message);
            }
        }
    }

    /// <summary>客户端按住左键拖动工件：只改本地 BE.Slide 做即时预览，松手才把结果发给服务端吸附。</summary>
    public static class StakeClientDrag
    {
        private static ICoreClientAPI capi;
        private static BlockPos pos;
        private static int startTick;
        private static float prevYaw, prevPitch;
        private static int logTick;

        public static bool IsDragging => capi != null && pos != null;

        public static void Begin(ICoreClientAPI api, BlockPos blockPos, float startSlide, float startSlideZ)
        {
            capi = api;
            pos = blockPos.Copy();
            startTick = Environment.TickCount;
            logTick = 0;
            var be = api?.World?.BlockAccessor?.GetBlockEntity(pos) as BlockEntityForgeStake;
            if (be != null)
            {
                be.Slide = startSlide;
                be.SlideZ = startSlideZ;
            }
            prevYaw = api?.Input?.MouseYaw ?? 0f;
            prevPitch = api?.Input?.MousePitch ?? 0f;
            api?.Logger?.Notification("[ffstake] drag begin slide={0:0.###}", startSlide);
        }

        public static void End(string why = "")
        {
            if (capi == null || pos == null) return;
            ICoreClientAPI api = capi;
            BlockPos p = pos;
            float slide = 0f, slideZ = 0f;
            var be = api.World?.BlockAccessor?.GetBlockEntity(p) as BlockEntityForgeStake;
            if (be != null)
            {
                slide = be.Slide;
                slideZ = be.SlideZ;
            }
            capi = null;
            pos = null;
            api.Logger?.Notification("[ffstake] drag end ({0}) slide={1:0.###},{2:0.###}", why, slide, slideZ);
            StakeHammerPatch.SendAction(api, 1, p, slide, slideZ);
        }

        /// <summary>
        /// 每 tick 调：按住左键时，按"拖动期间鼠标转过的角度"直接换算成工件沿砧梁（本地 X）的位移，
        /// 不再用射线和几何体求交（站在砧梁轴向时射线投影会卡死不动）。
        /// 水平鼠标移动 → 沿屏幕横向的世界 X 分量；上下移动 → 沿视线前方（地面投影）的世界 X 分量。
        /// </summary>
        public static void Tick(float dt)
        {
            if (capi == null || pos == null) return;
            try
            {
                var be = capi.World?.BlockAccessor?.GetBlockEntity(pos) as BlockEntityForgeStake;
                if (be == null || !be.HasWorkItem)
                {
                    capi = null; pos = null;
                    return;
                }

                // 引擎把 HandUse 清掉（取消/结束攻击）也视为松手；刚按下这 2 tick 不判，等引擎写入 HandUse
                IPlayer plr = capi.World.Player;
                if (plr?.Entity == null) return;
                if ((Environment.TickCount - startTick) > 120)
                {
                    EnumHandInteract hu = plr.Entity.Controls?.HandUse ?? EnumHandInteract.None;
                    if (hu != EnumHandInteract.HeldItemAttack)
                    {
                        End("handuse=" + hu);
                        return;
                    }
                }

                float yawNow = capi.Input.MouseYaw;
                float pitchNow = capi.Input.MousePitch;
                float dYaw = yawNow - prevYaw;
                float dPitch = pitchNow - prevPitch;
                prevYaw = yawNow;
                prevPitch = pitchNow;

                Vec3d cam = plr.Entity.CameraPos;
                double cx = pos.X + 0.5, cy = pos.Y + StakeAnvil.SurfaceY, cz = pos.Z + 0.5;
                double dist = Math.Sqrt((cam.X - cx) * (cam.X - cx) + (cam.Y - cy) * (cam.Y - cy) + (cam.Z - cz) * (cam.Z - cz));
                if (dist < 0.5) dist = 0.5;
                if (dist > 6.0) dist = 6.0;

                // 相机水平朝向 f 与屏幕右向 r = cross(f, up)
                Vec3f view = EntityPos.GetViewVector(pitchNow, yawNow);
                float fx = view.X, fz = view.Z;
                float fl = (float)Math.Sqrt(fx * fx + fz * fz);
                if (fl > 1e-4f) { fx /= fl; fz /= fl; } else { fx = 0f; fz = -1f; }
                float dotREX = -fz;   // r·Ex
                float dotFEX = fx;   // f·Ex
                float dotREZ = fx;   // r·Ez（r = (-fz, 0, fx)）
                float dotFEZ = fz;   // f·Ez

                // 鼠标转过的角度(弧度) → 工件在砧面内的四向位移（X 沿砧梁、Z 垂直于砧梁）
                // 注意 pitch 的基准是 π：抬头 pitch 变小、低头 pitch 变大（游戏把 Pos.Pitch 夹在 π/2~3π/2）。
                //   → 鼠标往上推（dPitch<0）应当把工件往视线前方推，所以前向分量取 -dPitch。
                const float gain = 0.5f;
                float dX = (float)((-dYaw * dotREX - dPitch * dotFEX) * dist * gain);
                float dZ = (float)((-dYaw * dotREZ - dPitch * dotFEZ) * dist * gain);
                be.Slide = GameMath.Clamp(be.Slide + dX, -StakeAnvil.SlideLimit, StakeAnvil.SlideLimit);
                be.SlideZ = GameMath.Clamp(be.SlideZ + dZ, -StakeAnvil.SlideLimit, StakeAnvil.SlideLimit);

                if (++logTick % 25 == 1)
                    capi.Logger?.Notification("[ffstake] drag tick slide={0:0.###},{1:0.###} dYaw={2:0.####} dPitch={3:0.####} handUse={4}",
                        be.Slide, be.SlideZ, dYaw, dPitch, plr.Entity.Controls?.HandUse);
            }
            catch (Exception e)
            {
                capi?.Logger?.Warning("[freeforge] 拖动工件失败: " + e.Message);
                capi = null; pos = null;
            }
        }
    }
}