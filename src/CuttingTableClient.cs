using System;
using System.Collections.Generic;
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
    /// 切割台的远距离拾取：工件伸出桌面半格时仍能指哪点哪。
    /// 每帧原版 UpdateCurrentSelection 之后补一次：手里拿刻刀或锤子、对着任意一个切割台上的工件时，
    /// 把选中改成那个切割台方块（位置=方块坐标），其余物品/方块不接管。
    /// </summary>
    public static class CuttingTablePick
    {
        public static ICoreClientAPI Api;
        private static long lastErrMs;

        public static void Refine()
        {
            try { RefineInner(); }
            catch (Exception e)
            {
                long t = Environment.TickCount64;
                if (t - lastErrMs > 5000) { lastErrMs = t; try { Api?.Logger?.Warning("[freeforge] 切割台拾取出错: " + e); } catch { } }
            }
        }

        /// <summary>视线对着的最近一个切割台（有工件）。返回是否命中，并给出命中距离。</summary>
        public static bool FindAimed(ICoreClientAPI capi, EntityPlayer ent, out BlockPos bestPos, out BlockEntityCuttingTable bestBe, out float sx, out float sz)
        {
            bestPos = null; bestBe = null; sx = sz = 0f;
            if (capi == null || ent == null) return false;
            IPlayer plr = capi.World?.Player;
            if (plr == null) return false;

            EntityPos ep = ent.Pos;
            Vec3d eye = ep.XYZ.AddCopy(ent.LocalEyePos);
            double reach = plr.WorldData.PickingRange + 1.0;
            // 拿刻刀时要能点到工件外的台面（柳叶刀式把线端点拖出料外），拿锤子拖动仍只认工件范围
            ItemStack heldAim = plr.InventoryManager?.ActiveHotbarSlot?.Itemstack;
            bool knifeAim = heldAim?.Collectible is ItemCarvingKnife;
            Ray ray = Ray.FromAngles(eye, ep.Pitch, ep.Yaw, (float)reach);
            double rl = ray.Length;
            if (rl < 1e-6) return false;
            var dir = new Vec3d(ray.dir.X / rl, ray.dir.Y / rl, ray.dir.Z / rl);
            if (dir.Y > -1e-4) return false;

            double bestT = double.MaxValue;
            List<BlockPos> tracked = CuttingTableRenderer.GetTracked();
            for (int i = 0; i < tracked.Count; i++)
            {
                BlockPos pos = tracked[i];
                double ddx = pos.X + 0.5 - eye.X, ddy = pos.Y + 0.5 - eye.Y, ddz = pos.Z + 0.5 - eye.Z;
                if (ddx * ddx + ddy * ddy + ddz * ddz > (reach + 2.0) * (reach + 2.0)) continue;
                if (!(capi.World.BlockAccessor.GetBlockEntity(pos) is BlockEntityCuttingTable be)) continue;
                if (!be.HasWorkItem) continue;
                if (!CuttingTable.BuildPose(be, be.WorkItemStack, out CuttingTable.PoseFrame pf)) continue;

                double t = (pos.Y + pf.TopY - eye.Y) / dir.Y;
                if (t <= 0.0 || t > reach || t >= bestT) continue;
                if (!CuttingTable.PickFromEntity(be, pos, be.WorkItemStack, ent, reach, out float px, out float pz,
                        knifeAim ? CuttingTable.EdgePadVox : 0f)) continue;

                bestT = t; bestPos = pos; bestBe = be; sx = px; sz = pz;
            }
            return bestPos != null;
        }

        private static void RefineInner()
        {
            ICoreClientAPI capi = Api;
            if (capi == null) return;
            IPlayer plr = capi.World?.Player;
            if (!(plr?.Entity is EntityPlayer ent)) return;

            ItemStack held = plr.InventoryManager?.ActiveHotbarSlot?.Itemstack;
            if (held?.Collectible == null) return;
            bool knife = held.Collectible is ItemCarvingKnife;
            bool hammer = held.Collectible is ItemHammer || held.Collectible.Tool == EnumTool.Hammer;
            if (!knife && !hammer) return;

            // 手里拿着工件/别的方块想放桌子旁边时由原版处理，这里只在对着工件时接管
            if (!FindAimed(capi, ent, out BlockPos pos, out _, out float sx, out float sz)) return;

            Block block = capi.World.BlockAccessor.GetBlock(pos);
            BlockSelection cur = ent.BlockSelection;
            if (cur?.Position != null && cur.Position.X == pos.X && cur.Position.Y == pos.Y && cur.Position.Z == pos.Z
                && cur.Block is BlockCuttingTable)
            {
                // 已经选中这个切割台：只把命中点更新成工件上的点
                cur.HitPosition = new Vec3d(sx / 64f, 1.0, sz / 64f);
                return;
            }
            ent.BlockSelection = new BlockSelection
            {
                Position = pos,
                Block = block,
                Face = BlockFacing.UP,
                HitPosition = new Vec3d(sx / 64f, CuttingTable.SurfaceY, sz / 64f),
                SelectionBoxIndex = 0,
                DidOffset = false
            };
        }
    }

    [HarmonyPatch(typeof(SystemMouseInWorldInteractions), "UpdateCurrentSelection")]
    public class PatchCuttingTablePick
    {
        private static void Postfix()
        {
            CuttingTablePick.Refine();
        }
    }

    // ---------------- 锤子左键拖动移件 ----------------

    [HarmonyPatch(typeof(ItemHammer), "OnHeldAttackStart")]
    public class PatchHammerCuttingAttackStart
    {
        static bool Prefix(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel,
            ref EnumHandHandling handling)
        {
            if (blockSel?.Position == null || byEntity?.World == null) return true;
            if (!(byEntity.World.BlockAccessor.GetBlockEntity(blockSel.Position) is BlockEntityCuttingTable be)) return true;
            if (!be.HasWorkItem) return true;

            handling = EnumHandHandling.PreventDefault;
            if (byEntity.World.Side != EnumAppSide.Client) return false;

            ICoreClientAPI capi = byEntity.World.Api as ICoreClientAPI;
            if (capi == null) return false;
            if (!(byEntity is EntityPlayer ep) || ep.Player == null) return false;

            if (be.Pts != null && be.Pts.Length > 0)
            {
                capi.TriggerIngameError(StakeHammerPatch.ErrorSender, "cuttable-busy-line", Loc.L("err-cuttable-busy-line"));
                return false;
            }
            CuttingClientDrag.Begin(capi, blockSel.Position, be.Slide, be.SlideZ, be);
            return false;
        }
    }

    [HarmonyPatch(typeof(ItemHammer), "OnHeldAttackStep")]
    public class PatchHammerCuttingAttackStep
    {
        static bool Prefix(ref bool __result)
        {
            if (!CuttingClientDrag.IsDragging) return true;
            __result = true;
            return false;
        }
    }

    [HarmonyPatch(typeof(CollectibleObject), "OnHeldAttackStop")]
    public class PatchHammerCuttingAttackStop
    {
        static void Postfix(EntityAgent byEntity)
        {
            if (!CuttingClientDrag.IsDragging) return;
            if (byEntity?.World?.Side != EnumAppSide.Client) return;
            CuttingClientDrag.End("attack-stop");
        }
    }

    [HarmonyPatch(typeof(ItemHammer), "OnHeldAttackCancel")]
    public class PatchHammerCuttingAttackCancel
    {
        static void Postfix(EntityAgent byEntity)
        {
            if (!CuttingClientDrag.IsDragging) return;
            if (byEntity?.World?.Side != EnumAppSide.Client) return;
            CuttingClientDrag.End("attack-cancel");
        }
    }

    [HarmonyPatch(typeof(SystemMouseInWorldInteractions), "OnMouseUp")]
    public class PatchCuttingMouseUp
    {
        static void Postfix(MouseEvent args)
        {
            if (args?.Button == EnumMouseButton.Left)
                CuttingClientDrag.End("mouse-up");
        }
    }

    /// <summary>切割台上的工件拖动：只改本地 BE.Slide 做预览，松手才把最终位置发给服务端吸附（和钢桩砧同一套手感）。</summary>
    public static class CuttingClientDrag
    {
        private static ICoreClientAPI capi;
        private static BlockPos pos;
        private static int startTick;
        private static float prevYaw, prevPitch;

        public static bool IsDragging => capi != null && pos != null;

        public static void Begin(ICoreClientAPI api, BlockPos blockPos, float startSlide, float startSlideZ, BlockEntityCuttingTable be)
        {
            capi = api;
            pos = blockPos.Copy();
            startTick = Environment.TickCount;
            if (be != null)
            {
                be.Slide = startSlide;
                be.SlideZ = startSlideZ;
            }
            prevYaw = api?.Input?.MouseYaw ?? 0f;
            prevPitch = api?.Input?.MousePitch ?? 0f;
        }

        public static void End(string why = "")
        {
            if (capi == null || pos == null) return;
            ICoreClientAPI api = capi;
            BlockPos p = pos;
            float slide = 0f, slideZ = 0f;
            if (api.World?.BlockAccessor?.GetBlockEntity(p) is BlockEntityCuttingTable be)
            {
                slide = be.Slide;
                slideZ = be.SlideZ;
            }
            capi = null;
            pos = null;
            CuttingTable.SendAction(api, 1, p, slide, slideZ);
        }

        public static void Tick(float dt)
        {
            if (capi == null || pos == null) return;
            try
            {
                if (!(capi.World?.BlockAccessor?.GetBlockEntity(pos) is BlockEntityCuttingTable be) || !be.HasWorkItem)
                {
                    capi = null; pos = null;
                    return;
                }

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
                double cx = pos.X + 0.5, cy = pos.Y + CuttingTable.SurfaceY, cz = pos.Z + 0.5;
                double dist = Math.Sqrt((cam.X - cx) * (cam.X - cx) + (cam.Y - cy) * (cam.Y - cy) + (cam.Z - cz) * (cam.Z - cz));
                if (dist < 0.5) dist = 0.5;
                if (dist > 6.0) dist = 6.0;

                Vec3f view = EntityPos.GetViewVector(pitchNow, yawNow);
                float fx = view.X, fz = view.Z;
                float fl = (float)Math.Sqrt(fx * fx + fz * fz);
                if (fl > 1e-4f) { fx /= fl; fz /= fl; } else { fx = 0f; fz = -1f; }
                float dotREX = -fz, dotFEX = fx, dotREZ = fx, dotFEZ = fz;

                const float gain = 0.5f;
                float dX = (float)((-dYaw * dotREX - dPitch * dotFEX) * dist * gain);
                float dZ = (float)((-dYaw * dotREZ - dPitch * dotFEZ) * dist * gain);
                be.Slide = GameMath.Clamp(be.Slide + dX, -CuttingTable.SlideLimit, CuttingTable.SlideLimit);
                be.SlideZ = GameMath.Clamp(be.SlideZ + dZ, -CuttingTable.SlideLimit, CuttingTable.SlideLimit);
            }
            catch (Exception e)
            {
                capi?.Logger?.Warning("[freeforge] 切割台拖动工件失败: " + e.Message);
                capi = null; pos = null;
            }
        }
    }

    /// <summary>切割台快捷键：撤销一步（默认 Z）。</summary>
    public static class CuttingTableHotkeys
    {
        public static void Undo(ICoreClientAPI capi)
        {
            if (capi == null) return;
            IPlayer plr = capi.World?.Player;
            if (!(plr?.Entity is EntityPlayer ent)) return;

            BlockSelection sel = ent.BlockSelection;
            BlockPos pos = null;
            if (sel?.Position != null && capi.World.BlockAccessor.GetBlockEntity(sel.Position) is BlockEntityCuttingTable tb0 && tb0.HasWorkItem)
            {
                pos = sel.Position.Copy();
            }
            else if (CuttingTablePick.FindAimed(capi, ent, out BlockPos aimPos, out _, out _, out _))
            {
                pos = aimPos;
            }
            if (pos == null) return;
            CuttingTable.SendAction(capi, 6, pos, 0f);
        }
    }
}