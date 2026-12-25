using System;
using System.Collections.Generic;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Freeforge
{
    /// <summary>
    /// 切割台（木桌 + 切割垫）的公共逻辑：网络同步、工件摆放/拖动/旋转、刻刀折线划线、撤销栈。
    /// 方块交互在 BlockCuttingTable，刻刀左键提交在 ItemCarvingKnife，
    /// 渲染（工件 / 网格辅助线 / 划线预览）在 CuttingTableRenderer。
    /// </summary>
    public static class CuttingTable
    {
        public const string ChannelName = "freeforgecuttable";
        public const string KPts = "linePts";
        public const float SurfaceY = 1.0f;        // 木桌顶面（方块本地 y）
        public const float SlideLimit = 0.75f;
        public const int MaxPoints = 24;           // 一条折线最多几个点
        public const int MaxUndo = 40;
        public const float EdgePadVox = 8f;         // 划线点允许落在工件外多大范围（体素）：8 体素足够铺到整张切割台面，线端点能拖出料外，才能切到料边不留残料

        public static ICoreServerAPI ServerApi;

        // ---------------- 消息 ----------------

        [ProtoContract]
        public class CutActionMessage : INetworkMessage
        {
            [ProtoMember(1)] public int Op { get; set; }     // 1=移动, 4=加折线点, 5=选保留侧提交, 6=撤销
            [ProtoMember(2)] public int X { get; set; }
            [ProtoMember(3)] public int Y { get; set; }
            [ProtoMember(4)] public int Z { get; set; }
            [ProtoMember(5)] public float Value { get; set; }   // 移动=slide / 点=子格 x
            [ProtoMember(6)] public float Value2 { get; set; }  // 移动=slideZ / 点=子格 z
        }

        [ProtoContract]
        public class CutSyncMessage : INetworkMessage
        {
            [ProtoMember(1)] public int X { get; set; }
            [ProtoMember(2)] public int Y { get; set; }
            [ProtoMember(3)] public int Z { get; set; }
            [ProtoMember(4)] public float Slide { get; set; }
            [ProtoMember(5)] public float SlideZ { get; set; }
            [ProtoMember(6)] public int Up { get; set; }
            [ProtoMember(7)] public int Yaw { get; set; }
            [ProtoMember(8)] public string ItemCode { get; set; }
            [ProtoMember(9)] public byte[] ItemData { get; set; }
            [ProtoMember(10)] public float[] Pts { get; set; }
            [ProtoMember(11)] public int UndoCount { get; set; }
        }

        public static void InitServer(ICoreServerAPI api)
        {
            ServerApi = api;
            api.Network.RegisterChannel(ChannelName)
                .RegisterMessageType(typeof(CutActionMessage))
                .RegisterMessageType(typeof(CutSyncMessage))
                .SetMessageHandler<CutActionMessage>(OnServerAction);
        }

        public static void InitClient(ICoreClientAPI api)
        {
            api.Network.RegisterChannel(ChannelName)
                .RegisterMessageType(typeof(CutActionMessage))
                .RegisterMessageType(typeof(CutSyncMessage))
                .SetMessageHandler<CutSyncMessage>(msg => ApplySync(api, msg));
        }

        public static bool IsKnife(ItemStack stack)
            => stack?.Collectible is ItemCarvingKnife;

        public static float SnapSlide(float slide)
        {
            float snapped = (float)Math.Round(slide * 16f) / 16f;
            return GameMath.Clamp(snapped, -SlideLimit, SlideLimit);
        }

        // ---------------- 姿态与拾取 ----------------

        public struct PoseFrame
        {
            public float R00, R01, R02, R10, R11, R12, R20, R21, R22;
            public float Cx, Cy, Cz;       // 工件几何中心（模型本地）
            public float Ax, Ay, Az;       // 中心在方块本地的位置
            public float Hx, Hy, Hz;       // 半尺寸
            public int Len, Wid, MinY, MaxY;
            public float TopY;             // 工件旋转后最高点在方块本地的 y

            public float ModelYTop => 0.625f + (MaxY + 1) / 16f;   // 模型本地最高面
            public float ModelYBottom => 0.625f + MinY / 16f;      // 模型本地最低面
        }

        public static bool BuildPose(BlockEntityCuttingTable be, ItemStack stack, out PoseFrame pf)
        {
            pf = default(PoseFrame);
            if (be == null || stack == null) return false;
            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            if (voxels == null) return false;
            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), 1f, false);
            if (!p.Valid) return false;

            float cx = p.Len / 32f;
            float cy = 0.625f + (p.MinY + p.MaxY + 1) / 32f;
            float cz = p.Wid / 32f;
            float hx = p.Len / 32f;
            float hy = (p.MaxY + 1 - p.MinY) / 32f;
            float hz = p.Wid / 32f;

            int up = be.Up, yaw = be.Yaw;
            StakeAnvil.LocalDir(up, yaw, 1f, 0f, 0f, out float r00, out float r10, out float r20);
            StakeAnvil.LocalDir(up, yaw, 0f, 1f, 0f, out float r01, out float r11, out float r21);
            StakeAnvil.LocalDir(up, yaw, 0f, 0f, 1f, out float r02, out float r12, out float r22);
            StakeAnvil.LocalDir(up, yaw, cx, cy, cz, out float rcx, out float rcy, out float rcz);

            float drop = Math.Abs(r10) * hx + Math.Abs(r11) * hy + Math.Abs(r12) * hz;
            float ax = 0.5f + be.Slide, ay = SurfaceY + drop, az = 0.5f + be.SlideZ;

            pf.R00 = r00; pf.R01 = r01; pf.R02 = r02;
            pf.R10 = r10; pf.R11 = r11; pf.R12 = r12;
            pf.R20 = r20; pf.R21 = r21; pf.R22 = r22;
            pf.Cx = cx; pf.Cy = cy; pf.Cz = cz;
            pf.Ax = ax; pf.Ay = ay; pf.Az = az;
            pf.Hx = hx; pf.Hy = hy; pf.Hz = hz;
            pf.Len = p.Len; pf.Wid = p.Wid; pf.MinY = p.MinY; pf.MaxY = p.MaxY;
            pf.TopY = ay + drop;
            return true;
        }

        public static void LocalToBlock(PoseFrame pf, float px, float py, float pz,
            out float wx, out float wy, out float wz)
        {
            float dx = px - pf.Cx, dy = py - pf.Cy, dz = pz - pf.Cz;
            wx = pf.Ax + pf.R00 * dx + pf.R01 * dy + pf.R02 * dz;
            wy = pf.Ay + pf.R10 * dx + pf.R11 * dy + pf.R12 * dz;
            wz = pf.Az + pf.R20 * dx + pf.R21 * dy + pf.R22 * dz;
        }

        public static void BlockToLocal(PoseFrame pf, float wx, float wy, float wz,
            out float px, out float py, out float pz)
        {
            float dx = wx - pf.Ax, dy = wy - pf.Ay, dz = wz - pf.Az;
            px = pf.Cx + pf.R00 * dx + pf.R10 * dy + pf.R20 * dz;
            py = pf.Cy + pf.R01 * dx + pf.R11 * dy + pf.R21 * dz;
            pz = pf.Cz + pf.R02 * dx + pf.R12 * dy + pf.R22 * dz;
        }

        /// <summary>从方块本地坐标系原点的眼位 + 单位方向，求视线与工件朝上那一面的交点（子格坐标）。</summary>
        public static bool PickOnTop(PoseFrame pf, Vec3d eyeLocal, Vec3d dir, double maxDist, out float sx, out float sz,
            float padVox = 0f)
        {
            sx = sz = 0f;
            if (dir.Y > -1e-4) return false;
            double t = (pf.TopY - eyeLocal.Y) / dir.Y;
            if (t <= 0.0 || t > maxDist) return false;

            float wx = (float)(eyeLocal.X + dir.X * t);
            float wy = (float)(eyeLocal.Y + dir.Y * t);
            float wz = (float)(eyeLocal.Z + dir.Z * t);
            BlockToLocal(pf, wx, wy, wz, out float px, out _, out float pz);

            float len = pf.Len / 16f, wid = pf.Wid / 16f;
            // padVox > 0：允许落在工件包围盒外、切割台面上的点（柳叶刀式划线要把线端点拖出料外才能切干净）
            float pad = padVox > 0f ? padVox / 16f : 0f;
            if (px < -pad - 0.02f || px > len + pad + 0.02f || pz < -pad - 0.02f || pz > wid + pad + 0.02f) return false;

            float padSub = padVox > 0f ? padVox * 4f : 0f;
            sx = GameMath.Clamp(px * 64f, -padSub, pf.Len * 4f + padSub);
            sz = GameMath.Clamp(pz * 64f, -padSub, pf.Wid * 4f + padSub);
            return true;
        }

        /// <summary>玩家眼位（世界坐标）到这条工件上的子格点。pos 是切割台方块坐标。</summary>
        public static bool PickFromRay(BlockEntityCuttingTable be, BlockPos pos, ItemStack stack, Vec3d eyeWorld, Vec3d dirWorld,
            double reach, out float sx, out float sz, float padVox = 0f)
        {
            sx = sz = 0f;
            if (be == null || pos == null || !be.HasWorkItem) return false;
            if (!BuildPose(be, stack, out PoseFrame pf)) return false;
            var eyeLocal = new Vec3d(eyeWorld.X - pos.X, eyeWorld.Y - pos.Y, eyeWorld.Z - pos.Z);
            return PickOnTop(pf, eyeLocal, dirWorld, reach, out sx, out sz, padVox);
        }

        public static bool PickFromEntity(BlockEntityCuttingTable be, BlockPos pos, ItemStack stack, EntityPlayer ent, double reach,
            out float sx, out float sz, float padVox = 0f)
        {
            sx = sz = 0f;
            if (ent == null) return false;
            EntityPos ep = ent.Pos;
            Vec3d eye = ep.XYZ.AddCopy(ent.LocalEyePos);
            Ray ray = Ray.FromAngles(eye, ep.Pitch, ep.Yaw, (float)reach);
            double rl = ray.Length;
            if (rl < 1e-6) return false;
            var dir = new Vec3d(ray.dir.X / rl, ray.dir.Y / rl, ray.dir.Z / rl);
            return PickFromRay(be, pos, stack, eye, dir, reach, out sx, out sz, padVox);
        }

        /// <summary>这个子格现在是不是实心料（含已提交的刀口掩码）。</summary>
        public static bool IsSolidSubcell(ItemStack stack, float sx, float sz)
        {
            byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
            if (voxels == null) return false;
            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), 1f, false);
            if (!p.Valid) return false;
            int w = p.Len * WeaponGeometry.SubDiv, h = p.Wid * WeaponGeometry.SubDiv;
            int ix = (int)Math.Floor(sx), iz = (int)Math.Floor(sz);
            if (ix < 0 || iz < 0 || ix >= w || iz >= h) return false;
            WeaponGeometry.Mask2D m = WeaponRefine.LoadMask(stack, voxels, p);
            if (m == null) m = WeaponGeometry.Mask2D.FromPacked(p);
            return m.Get(ix, iz);
        }

        // ---------------- 撤销栈（放在方块实体上，随存档走） ----------------

        public static void PushUndo(BlockEntityCuttingTable be)
        {
            if (be?.WorkItemStack?.Attributes == null) return;
            be.UndoAttrs ??= new List<byte[]>();
            be.UndoPts ??= new List<float[]>();
            be.UndoAttrs.Add(((TreeAttribute)be.WorkItemStack.Attributes).ToBytes());
            be.UndoPts.Add(be.Pts == null ? null : (float[])be.Pts.Clone());
            while (be.UndoAttrs.Count > MaxUndo)
            {
                be.UndoAttrs.RemoveAt(0);
                be.UndoPts.RemoveAt(0);
            }
        }

        public static void PopUndo(BlockEntityCuttingTable be)
        {
            if (be?.UndoAttrs == null || be.UndoAttrs.Count == 0) return;
            be.UndoAttrs.RemoveAt(be.UndoAttrs.Count - 1);
            if (be.UndoPts != null && be.UndoPts.Count > 0) be.UndoPts.RemoveAt(be.UndoPts.Count - 1);
        }

        public static int UndoCount(BlockEntityCuttingTable be) => be?.UndoAttrs?.Count ?? 0;

        // ---------------- 服务端操作 ----------------

        private static void OnServerAction(IServerPlayer player, CutActionMessage msg)
        {
            if (player == null || msg == null || ServerApi == null) return;
            BlockPos pos = new BlockPos(msg.X, msg.Y, msg.Z);
            if (!(ServerApi.World.BlockAccessor.GetBlockEntity(pos) is BlockEntityCuttingTable be)) return;
            if (!be.HasWorkItem) return;

            ItemStack held = player.InventoryManager?.ActiveHotbarSlot?.Itemstack;

            if (msg.Op == 1)
            {
                be.Slide = SnapSlide(msg.Value);
                be.SlideZ = SnapSlide(msg.Value2);
                Broadcast(be);
                return;
            }
            if (msg.Op == 4)
            {
                if (!IsKnife(held)) return;
                AddPoint(player, be, msg.Value, msg.Value2);
                return;
            }
            if (msg.Op == 5)
            {
                if (!IsKnife(held)) return;
                CommitKeep(player, be, msg.Value, msg.Value2);
                return;
            }
            if (msg.Op == 6)
            {
                Undo(player, be);
            }
        }

        private static void AddPoint(IServerPlayer player, BlockEntityCuttingTable be, float sx, float sz)
        {
            ItemStack stack = be.WorkItemStack;
            if (stack == null || !WeaponMeshBuilder.IsBillet(stack)) return;

            int stage = ForgeDemo.GetStage(stack);
            // 修型完成（已磨完）也还能继续改，只有淬火之后才锁外形
            if (stage >= ForgeDemo.StageQuenched)
            {
                ForgeDemo.Tell(player, Loc.L("err-refine-stage"));
                return;
            }
            if (be.Up != 0 && be.Up != 1)
            {
                ForgeDemo.Tell(player, Loc.L("err-cuttable-layflat"));
                return;
            }
            if (!BuildPose(be, stack, out PoseFrame pf)) return;

            int count = be.Pts == null ? 0 : be.Pts.Length / 2;
            // 每一个点（包括第一个）都允许点在工件外的切割台面上：柳叶刀式划线要从料外画到料外，
            // 只允许起点落在料上会永远剩下一段切不掉的料。
            {
                float pad = EdgePadVox * 4f;
                sx = GameMath.Clamp(sx, -pad, pf.Len * 4f + pad);
                sz = GameMath.Clamp(sz, -pad, pf.Wid * 4f + pad);
            }
            if (count >= MaxPoints)
            {
                ForgeDemo.Tell(player, Loc.L("err-cuttable-too-many", MaxPoints));
                return;
            }
            if (count > 0)
            {
                float lx = be.Pts[be.Pts.Length - 2], lz = be.Pts[be.Pts.Length - 1];
                if (Math.Abs(lx - sx) < 0.6f && Math.Abs(lz - sz) < 0.6f) return;   // 同一点连点两次不算
            }

            PushUndo(be);
            var arr = new List<float>();
            if (be.Pts != null) arr.AddRange(be.Pts);
            arr.Add(sx);
            arr.Add(sz);
            be.Pts = arr.ToArray();
            Broadcast(be);
        }

        private static void CommitKeep(IServerPlayer player, BlockEntityCuttingTable be, float sx, float sz)
        {
            ItemStack stack = be.WorkItemStack;
            if (stack == null || !WeaponMeshBuilder.IsBillet(stack)) return;
            if (be.Pts == null || be.Pts.Length < 4)
            {
                ForgeDemo.Tell(player, Loc.L("err-cuttable-need-line"));
                return;
            }
            int stage = ForgeDemo.GetStage(stack);
            // 修型完成（已磨完）也还能继续改，只有淬火之后才锁外形
            if (stage >= ForgeDemo.StageQuenched)
            {
                ForgeDemo.Tell(player, Loc.L("err-refine-stage"));
                return;
            }
            if (be.Up != 0 && be.Up != 1)
            {
                ForgeDemo.Tell(player, Loc.L("err-cuttable-layflat"));
                return;
            }
            if (!BuildPose(be, stack, out PoseFrame pf)) return;
            float cpad = EdgePadVox * 4f;
            sx = GameMath.Clamp(sx, -cpad, pf.Len * 4f + cpad);
            sz = GameMath.Clamp(sz, -cpad, pf.Wid * 4f + cpad);

            int side = WeaponRefine.PolySide(be.Pts, sx, sz);
            if (side == 0)
            {
                ForgeDemo.Tell(player, Loc.L("err-cuttable-keep-side"));
                return;
            }
            int face = be.Up == 0 ? WeaponRefine.FaceTop : WeaponRefine.FaceBottom;

            PushUndo(be);
            WeaponRefine.Outcome o = WeaponRefine.ApplyPolyCut(stack, be.Pts, side, face);
            if (!o.Ok)
            {
                PopUndo(be);
                string err = o.ErrorKey == "err-refine-limit"
                    ? Loc.L("err-refine-limit", o.PercentRemain)
                    : (o.ErrorKey == "err-refine-empty-paint" || o.ErrorKey == "err-refine-line"
                        ? Loc.L(o.ErrorKey)
                        : Loc.L(o.ErrorKey, o.GridW, o.GridH));
                ServerApi?.SendIngameError(player, o.ErrorKey ?? "err-cuttable-commit", err);
                return;
            }

            int segCount = be.Pts.Length / 2 - 1;
            be.Pts = null;
            be.MarkDirty(false, null);
            ForgeDemo.SendRefineSync(player, stack, true);
            Broadcast(be);

            WeaponRefine.PendingTrimSummary(stack, out _, out float remainSec, out _);
            ForgeDemo.Tell(player, Loc.L("msg-cuttable-cut-ok", segCount, remainSec.ToString("0.##"),
                ((float)o.RemovedSub / WeaponGeometry.SubDiv).ToString("0.##")));
        }

        private static void Undo(IServerPlayer player, BlockEntityCuttingTable be)
        {
            ItemStack stack = be.WorkItemStack;
            if (stack?.Attributes == null) return;
            if (be.UndoAttrs == null || be.UndoAttrs.Count == 0)
            {
                ForgeDemo.Tell(player, Loc.L("msg-cuttable-nothing-undo"));
                return;
            }
            int n = be.UndoAttrs.Count;
            byte[] attrs = be.UndoAttrs[n - 1];
            float[] pts = be.UndoPts != null && be.UndoPts.Count >= n ? be.UndoPts[n - 1] : null;
            be.UndoAttrs.RemoveAt(n - 1);
            if (be.UndoPts != null && be.UndoPts.Count >= n) be.UndoPts.RemoveAt(n - 1);

            try
            {
                stack.Attributes = TreeAttribute.CreateFromBytes(attrs.AsSpan());
            }
            catch (Exception e)
            {
                ServerApi?.Logger?.Warning("[freeforge] 切割台撤销失败: " + e.Message);
                return;
            }
            be.Pts = pts == null ? null : (float[])pts.Clone();

            ItemSlot slot = player.InventoryManager?.ActiveHotbarSlot;
            slot?.MarkDirty();
            be.MarkDirty(false, null);
            ForgeDemo.SendRefineSync(player, stack, true);
            Broadcast(be);
            ForgeDemo.Tell(player, Loc.L("msg-cuttable-undone"));
        }

        // ---------------- 服务端：放件 / 取件 / 旋转 / 返还切割垫 ----------------

        public static bool ServerPlace(IServerPlayer player, BlockEntityCuttingTable be, ItemSlot slot, ItemStack held)
        {
            if (be == null || slot == null || held == null || !WeaponMeshBuilder.IsBillet(held)) return false;
            ItemStack st = held.Clone();
            st.StackSize = 1;
            slot.TakeOut(1);
            slot.MarkDirty();

            be.WorkItemStack = st;
            be.Slide = 0f;
            be.SlideZ = 0f;
            be.Up = 0;
            be.Yaw = 0;
            be.Pts = null;
            be.ClearUndo();
            Broadcast(be);
            return true;
        }

        public static bool ServerTake(IServerPlayer player, BlockEntityCuttingTable be)
        {
            if (be == null || !be.HasWorkItem) return false;
            ItemStack st = be.WorkItemStack;
            be.WorkItemStack = null;
            be.Slide = 0f;
            be.SlideZ = 0f;
            be.Up = 0;
            be.Yaw = 0;
            be.Pts = null;
            be.ClearUndo();
            if (st != null) AnvilFreeforge.GiveToPlayer(ServerApi.World, player, be.Pos, st);
            Broadcast(be);
            return true;
        }

        public static void ServerRotate(BlockEntityCuttingTable be)
        {
            if (be == null) return;
            be.Yaw++;
            if (be.Yaw >= 4)
            {
                be.Yaw = 0;
                be.Up = NextUp(be.Up);
            }
            Broadcast(be);
        }

        private static int NextUp(int up)
        {
            if (up == 0) return 1;
            if (up == 1) return 4;
            if (up == 4) return 5;
            return 0;
        }

        /// <summary>把切割台变回木桌并返还切割垫（工作台上还有工件时先拒绝）。</summary>
        public static bool ServerRemoveMat(IServerPlayer player, BlockCuttingTable block, BlockEntityCuttingTable be)
        {
            if (block == null || be == null || ServerApi == null) return false;
            if (be.HasWorkItem)
            {
                ForgeDemo.Tell(player, Loc.L("err-cuttable-take-work-first"));
                return true;
            }
            string type = block.Variant != null && block.Variant.ContainsKey("type") ? block.Variant["type"] : "normal";
            Block table = ServerApi.World.GetBlock(new AssetLocation("game:table-" + type));
            if (table == null) table = ServerApi.World.GetBlock(new AssetLocation("game:table-normal"));
            if (table == null) return false;

            AnvilFreeforge.GiveToPlayer(ServerApi.World, player, be.Pos,
                new ItemStack(ServerApi.World.GetItem(new AssetLocation("freeforge:cuttingmat")), 1));
            ServerApi.World.BlockAccessor.SetBlock(table.Id, be.Pos);
            return true;
        }

        // ---------------- 同步 ----------------

        public static void Broadcast(BlockEntityCuttingTable be)
        {
            if (be == null || ServerApi == null) return;
            be.MarkDirty(false, null);

            ItemStack stack = be.WorkItemStack;
            var msg = new CutSyncMessage
            {
                X = be.Pos.X, Y = be.Pos.Y, Z = be.Pos.Z,
                Slide = be.Slide, SlideZ = be.SlideZ, Up = be.Up, Yaw = be.Yaw,
                ItemCode = stack?.Collectible?.Code?.ToString(),
                ItemData = stack?.Attributes != null ? ((TreeAttribute)stack.Attributes).ToBytes() : null,
                Pts = be.Pts,
                UndoCount = UndoCount(be)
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
                ServerApi.Logger.Warning("[freeforge] 切割台同步失败: " + e.Message);
            }
        }

        private static void ApplySync(ICoreClientAPI api, CutSyncMessage msg)
        {
            if (api == null || msg == null) return;
            try
            {
                BlockPos pos = new BlockPos(msg.X, msg.Y, msg.Z);
                BlockEntity be = api.World.BlockAccessor.GetBlockEntity(pos);
                if (!(be is BlockEntityCuttingTable tb)) return;

                tb.Slide = msg.Slide;
                tb.SlideZ = msg.SlideZ;
                tb.Up = msg.Up;
                tb.Yaw = msg.Yaw;
                tb.Pts = msg.Pts == null || msg.Pts.Length == 0 ? null : (float[])msg.Pts.Clone();
                tb.ClientUndoCount = msg.UndoCount;

                if (string.IsNullOrEmpty(msg.ItemCode))
                {
                    tb.WorkItemStack = null;
                }
                else
                {
                    Item item = api.World.GetItem(new AssetLocation(msg.ItemCode));
                    if (item == null)
                    {
                        tb.WorkItemStack = null;
                    }
                    else
                    {
                        var st = new ItemStack(item, 1);
                        if (msg.ItemData != null && msg.ItemData.Length > 0)
                            st.Attributes = TreeAttribute.CreateFromBytes(msg.ItemData.AsSpan());
                        try { st.ResolveBlockOrItem(api.World); } catch { }
                        tb.WorkItemStack = st;
                    }
                }
                CuttingTableRenderer.Track(pos);
            }
            catch (Exception e)
            {
                api.Logger.Warning("[freeforge] 切割台客户端同步失败: " + e.Message);
            }
        }

        // ---------------- 客户端发包 ----------------

        public static void SendAction(ICoreClientAPI capi, int op, BlockPos pos, float value, float value2 = 0f)
        {
            if (capi == null || pos == null) return;
            try
            {
                capi.Network.GetChannel(ChannelName).SendPacket(new CutActionMessage
                {
                    Op = op, X = pos.X, Y = pos.Y, Z = pos.Z, Value = value, Value2 = value2
                });
            }
            catch (Exception e)
            {
                capi.Logger.Warning("[freeforge] 发送切割台操作失败: " + e.Message);
            }
        }

        public static void ClientAddPoint(ICoreClientAPI capi, BlockEntityCuttingTable be, BlockPos pos)
        {
            if (capi == null || be == null || pos == null || !be.HasWorkItem) return;
            ItemStack stack = be.WorkItemStack;
            if (stack == null || !WeaponMeshBuilder.IsBillet(stack)) return;

            // 先在客户端做个面别/朝向预检，避免白点一下
            if (be.Up != 0 && be.Up != 1)
            {
                capi.TriggerIngameError(StakeHammerPatch.ErrorSender, "cuttable-layflat", Loc.L("err-cuttable-layflat"));
                return;
            }
            IPlayer plr = capi.World?.Player;
            if (!(plr?.Entity is EntityPlayer ep)) return;
            if (!PickFromEntity(be, pos, stack, ep, plr.WorldData.PickingRange + 0.5, out float sx, out float sz, EdgePadVox)) return;
            SendAction(capi, 4, pos, sx, sz);
        }

        public static void ClientCommitKeep(ICoreClientAPI capi, BlockPos pos, float sx, float sz)
        {
            SendAction(capi, 5, pos, sx, sz);
        }

        /// <summary>对准某个切割台时有工件：从鼠标选中/远距离拾取拿到点后提交"保留侧"。</summary>
        public static bool TryCommitFromSelection(ICoreClientAPI capi, EntityPlayer ep, out BlockPos pos)
        {
            pos = null;
            if (capi == null || ep == null) return false;
            BlockSelection sel = ep.BlockSelection;
            if (sel?.Position == null) return false;
            if (!(capi.World.BlockAccessor.GetBlockEntity(sel.Position) is BlockEntityCuttingTable be)) return false;
            if (!be.HasWorkItem || be.Pts == null || be.Pts.Length < 4) return false;
            ItemStack stack = be.WorkItemStack;
            if (!PickFromEntity(be, sel.Position, stack, ep, capi.World.Player.WorldData.PickingRange + 0.8, out float sx, out float sz, EdgePadVox)) return false;
            pos = sel.Position.Copy();
            ClientCommitKeep(capi, pos, sx, sz);
            return true;
        }
    }
}