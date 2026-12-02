using System;
using System.Collections.Generic;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Vintagestory.GameContent;

namespace Freeforge
{
    /// <summary>
    /// 为什么伸出去那半截点不中（根因）：
    /// 原版的拾取是"按方块格子走"的：它先沿射线在方块网格里走格子，走进某个方块后，
    /// 才拿这个方块的选择框去和射线求交。工件长到铁砧那一格以外时，体素框其实落在
    /// 相邻方块（多数是旁边的土块/石头）的格子里，射线先命中的是邻块，铁砧这个方块根本
    /// 没机会被测试，于是怎么点都点不到。
    ///
    /// 所以这里不再去放大小体素框（那只是把框撑大，治标不治本），而是在客户端每帧
    /// 算完原版选中之后补一次自己的射线拾取：射线上只要穿过"长在铁砧一格以外"的体素，
    /// 就把选中直接改成那个体素。框保持原尺寸，看得见什么样就点什么样。
    /// </summary>
    public static class AnvilFarPick
    {
        public static ICoreClientAPI Api;

        private const float Pad = 0.004f; // 只补 1/250 格，纯数值容差，肉眼不可见
        private static long lastPickLogMs;
        private static long lastErrorLogMs;
        private static long lastNearLogMs;
        private static bool firstRunLogged;
        private static float lastMeshAngle;
        private static string lastVanillaSel = "?";
        // 诊断：最近一次 ScanNearest 的现场数据（给"没找到"的时候看原因）
        private static int dbgAnvils, dbgBoxes, dbgFar;
        private static double dbgMinDist, dbgMinAllowed, dbgMinScore = double.MaxValue;
        private static bool dbgSawCandidate;

        public static void Refine()
        {
            if (!firstRunLogged)
            {
                firstRunLogged = true;
                try { Api?.Logger?.Debug("[freeforge] 砧外拾取补丁已执行，Api={0}", Api != null); } catch { }
            }

            try
            {
                RefineInner();
            }
            catch (Exception e)
            {
                // 拾取每帧都跑，任何异常都不能往主循环里抛；但要留痕，否则查不出来
                long t = Environment.TickCount64;
                if (t - lastErrorLogMs > 5000)
                {
                    lastErrorLogMs = t;
                    try { Api?.Logger?.Debug("[freeforge] 砧外拾取出错: " + e); } catch { }
                }
            }
        }

        private static void RefineInner()
        {
            ICoreClientAPI capi = Api;
            if (capi == null) return;

            IPlayer plr = capi.World?.Player;
            EntityPlayer ent = plr?.Entity;
            if (ent == null) return;

            // 只在锻造时接管：手里是锤子才补拾取，避免影响建造、放置、右键交互
            ItemStack held = plr.InventoryManager?.ActiveHotbarSlot?.Itemstack;
            if (held?.Collectible == null) return;
            bool hammer = held.Collectible is ItemHammer || held.Collectible.Tool == EnumTool.Hammer;
            if (!hammer) return;

            BlockSelection cur = ent.BlockSelection;
            lastVanillaSel = cur == null ? "null"
                : (cur.Block?.Code?.ToString() ?? "?") + "#" + cur.SelectionBoxIndex;
            // 不再"原版选中了就让它去"：砧摆成 90 度时原版给的那个体素经常是错的，
            // 现在一律由我们按视线重新找最近的体素，保证指着工件就有响应

            EntityPos pos = ent.Pos;
            Vec3d eye = pos.XYZ.AddCopy(ent.LocalEyePos);
            double reach = plr.WorldData.PickingRange;

            // 用和游戏自己那条"玩家视线射线"完全一样的构造方式，
            // 保证补拾取用的射线和准星严格重合
            Ray ray = Ray.FromAngles(eye, pos.Pitch, pos.Yaw, (float)reach);
            double rl = ray.Length;
            if (rl < 1e-6) return;
            Vec3d dir = new Vec3d(ray.dir.X / rl, ray.dir.Y / rl, ray.dir.Z / rl);

            IBlockAccessor acc = capi.World.BlockAccessor;

            // 先用真实体素框求交，再给一点点数值容差。
            // 容差故意留得很小：大容差会把"边缘那一格"的选点让给里面相邻的一格。
            foreach (float pad in new[] { Pad, 0.02f })
            {
                Hit hit = Scan(acc, eye, dir, reach, pad);
                if (hit == null) continue;

                BlockFacing face = hit.Axis == 0
                    ? (hit.Sign > 0 ? BlockFacing.EAST : BlockFacing.WEST)
                    : hit.Axis == 1
                        ? (hit.Sign > 0 ? BlockFacing.UP : BlockFacing.DOWN)
                        : (hit.Sign > 0 ? BlockFacing.SOUTH : BlockFacing.NORTH);

                ent.BlockSelection = new BlockSelection
                {
                    Position = hit.Pos,
                    Block = hit.Block,
                    Face = face,
                    HitPosition = new Vec3d(hit.X - hit.Pos.X, hit.Y - hit.Pos.Y, hit.Z - hit.Pos.Z),
                    SelectionBoxIndex = hit.Index,
                    DidOffset = false
                };

                // 诊断用：最多 1.5 秒一行，方便出问题时对着日志看补拾取到底有没有生效
                long now = capi.ElapsedMilliseconds;
                if (now - lastPickLogMs > 1500)
                {
                    lastPickLogMs = now;
                    capi.Logger.Debug("[freeforge] 砧外拾取补正 pad={0:0.###} box={1} pos={2}",
                        pad, hit.Index, hit.Pos);
                }
                return;
            }

            // 最后一道：准星离某个"砧外体素"很近但没真正穿过它时（薄刃、刃口边缘很常见），
            // 允许按"离视线最近的那个体素"算命中。
            // 顶部的守卫已经保证"原版选中了体素"时直接返回，所以这里不会抢砧上的正常点击；
            // 原版只选中砧本体(第0号本体框)或旁边方块时，都允许就近吸附。
            Hit near = ScanNearest(acc, eye, dir, reach, 0.105);
            if (near == null) return;

            ent.BlockSelection = new BlockSelection
            {
                Position = near.Pos,
                Block = near.Block,
                Face = BlockFacing.UP,
                HitPosition = new Vec3d(near.X - near.Pos.X, near.Y - near.Pos.Y, near.Z - near.Pos.Z),
                SelectionBoxIndex = near.Index,
                DidOffset = false
            };

            long now2 = capi.ElapsedMilliseconds;
            if (now2 - lastPickLogMs > 1500)
            {
                lastPickLogMs = now2;
                capi.Logger.Debug("[freeforge] 砧外就近吸附 box={0} pos={1}", near.Index, near.Pos);
            }
        }

        /// <summary>
        /// 沿视线找"离射线最近的砧外体素"（不要求射线真的穿过它）。
        /// 容差按"视角"算而不是按世界距离算：允许的偏移 = 距离 × tan(角度)，
        /// 这样站近站远手感一致。按世界距离给的固定容差，站得越近等于角度越大，
        /// 就会把边缘那格的选点让给里面那一格，看起来就是"非得站远才选得中"。
        /// </summary>
        private static Hit ScanNearest(IBlockAccessor acc, Vec3d eye, Vec3d dir, double reach, double maxAngleRad)
        {
            HashSet<long> visited = new HashSet<long>();
            BlockPos probe = new BlockPos(0);
            double occluderT = double.MaxValue;
            Hit best = null;
            double bestScore = 1.0;

            // 自检用：记录"最近的一个砧外体素"的距离/容差，即使没选中也打出来，
            // 这样点不中的时候日志里能看到到底差多少
            bool sawCandidate = false;
            double minDist = 0, minAllowed = 0, minScore = double.MaxValue;
            int minIdx = 0;
            int farCount = 0;
            float maxExtent = 0f;
            int longAnvils = 0;

            List<BlockEntityAnvil> anvils = new List<BlockEntityAnvil>();
            List<BlockPos> anvilPos = new List<BlockPos>();
            BlockPos firstSolid = null;

            for (double t = 0.05; t <= reach + 0.5; t += 0.25)
            {
                int bx = (int)Math.Floor(eye.X + dir.X * t);
                int by = (int)Math.Floor(eye.Y + dir.Y * t);
                int bz = (int)Math.Floor(eye.Z + dir.Z * t);

                long key = ((long)(bx & 0x1FFFFF) << 44) | ((long)(by & 0x1FFFFF) << 22) | (long)(bz & 0x1FFFFF);
                if (!visited.Add(key)) continue;

                probe.Set(bx, by, bz);
                Block block = acc.GetBlock(probe);
                if (block == null || block.Id == 0) continue;

                BlockEntityAnvil be = acc.GetBlockEntity(probe) as BlockEntityAnvil;
                bool ours = be != null && AnvilFreeforge.IsWeaponAnvil(be) && AnvilLong.IsLong(be.Voxels);

                if (ours)
                {
                    anvils.Add(be);
                    anvilPos.Add(probe.Copy());
                    continue;
                }

                if (block.CollisionBoxes != null && block.CollisionBoxes.Length > 0
                    && block.BlockMaterial != EnumBlockMaterial.Water
                    && block.BlockMaterial != EnumBlockMaterial.Lava)
                {
                    if (RayCuboid(eye, dir, probe, UnitCube, 0f,
                                  out double tIn, out _, out _, out _, out _, out _)
                        && tIn > 0.01 && tIn < occluderT)
                    {
                        occluderT = tIn;
                        firstSolid = probe.Copy();
                    }
                }
            }

            // 关键补扫：射线只穿过它经过的那几格，工件伸出砧外那截落在"旁边那一格"里，
            // 射线贴着它擦过去时压根不会进入砧所在的那格，于是永远扫不到这个砧。
            // 所以在射线第一个砸到实心方块的位置周围补扫一圈格子，把旁边的砧找出来。
            // 只在"这一帧沿射线没扫到砧"时才补扫，避免每帧白跑 125 次方块查询。
            if (anvils.Count == 0)
            {
                BlockPos center = firstSolid ?? new BlockPos(
                    (int)Math.Floor(eye.X + dir.X * 2.0),
                    (int)Math.Floor(eye.Y + dir.Y * 2.0),
                    (int)Math.Floor(eye.Z + dir.Z * 2.0));

                for (int dx = -2; dx <= 2; dx++)
                    for (int dy = -2; dy <= 2; dy++)
                        for (int dz = -2; dz <= 2; dz++)
                        {
                            int px2 = center.X + dx, py2 = center.Y + dy, pz2 = center.Z + dz;
                            long key = ((long)(px2 & 0x1FFFFF) << 44) | ((long)(py2 & 0x1FFFFF) << 22) | (long)(pz2 & 0x1FFFFF);
                            if (!visited.Add(key)) continue;

                            BlockPos p2 = new BlockPos(px2, py2, pz2);
                            Block b2 = acc.GetBlock(p2);
                            if (b2 == null || b2.Id == 0) continue;

                            BlockEntityAnvil be2 = acc.GetBlockEntity(p2) as BlockEntityAnvil;
                            if (be2 != null && AnvilFreeforge.IsWeaponAnvil(be2) && AnvilLong.IsLong(be2.Voxels))
                            {
                                anvils.Add(be2);
                                anvilPos.Add(p2);
                            }
                        }
            }

            for (int ai = 0; ai < anvils.Count; ai++)
            {
                BlockEntityAnvil be = anvils[ai];
                BlockPos apos = anvilPos[ai];
                Cuboidf[] boxes = AnvilLong.GetBoxes(be);
                if (boxes == null) continue;
                Block block = acc.GetBlock(apos);
                if (block == null) continue;

                longAnvils++;
                int lx = be.Voxels.GetLength(0), lz = be.Voxels.GetLength(2);
                maxExtent = Math.Max(maxExtent, Math.Max((float)lx / 16f, (float)lz / 16f));
                for (int q = 1; q < boxes.Length; q++)
                {
                    Cuboidf cb = boxes[q];
                    if (cb != null && (cb.X1 >= 1.0f || cb.Z1 >= 1.0f)) farCount++;
                }

                // 砧上工件由 AnvilWorkItemRenderer 绘制，那个 modelMatrix 只有位移、没有旋转，
                // 所以体素框（raw 坐标系）和肉眼看到的工件是重合的，不能按 MeshAngle 去转射线。
                lastMeshAngle = be.MeshAngle;
                Vec3d o = eye, d = dir;

                for (int i = 1; i < boxes.Length; i++)
                {
                    Cuboidf c = boxes[i];
                    if (c == null) continue;
                    // 全部体素都参与：砧摆成 90 度时，原版连砧内那半截框都可能对不上，
                    // 只测"砧外"会漏掉一大片

                    double bcx = apos.X + (c.X1 + c.X2) * 0.5;
                    double bcy = apos.Y + (c.Y1 + c.Y2) * 0.5;
                    double bcz = apos.Z + (c.Z1 + c.Z2) * 0.5;

                    double wx = bcx - o.X, wy = bcy - o.Y, wz = bcz - o.Z;
                    double tOnRay = wx * d.X + wy * d.Y + wz * d.Z;
                    if (tOnRay <= 0.05 || tOnRay > reach) continue;
                    // 就近吸附这一档放宽遮挡：刃尖/刃口边缘那半格，射线常常是"贴着边擦过去、
                    // 随后才落在后面的地面上"，严格比先后会把边缘全部判掉。
                    if (tOnRay >= occluderT + 0.6) continue;

                    // 到"体素表面"的距离，而不是到体素中心的距离。
                    // 用中心算的话，瞄准体素外表面时中心天然就在里面半格，
                    // 站得越近这半格占的角度越大，于是近处反而选不中边缘。
                    double px = o.X + d.X * tOnRay;
                    double py = o.Y + d.Y * tOnRay;
                    double pz = o.Z + d.Z * tOnRay;

                    double qx = Math.Clamp(px, apos.X + c.X1, apos.X + c.X2);
                    double qy = Math.Clamp(py, apos.Y + c.Y1, apos.Y + c.Y2);
                    double qz = Math.Clamp(pz, apos.Z + c.Z1, apos.Z + c.Z2);

                    double dist = Math.Sqrt((px - qx) * (px - qx) + (py - qy) * (py - qy) + (pz - qz) * (pz - qz));

                    // 容差：随距离放大的角度窗口（约 7 度），上限 0.4 格、下限 0.07 格。
                    // 客户要的是"指着工件就该选中工件"，不是拿角度抠精度
                    double allowed = Math.Min(0.45, Math.Max(0.08, tOnRay * Math.Tan(maxAngleRad)));
                    double score = dist / allowed;

                    sawCandidate = true;
                    if (score < minScore) { minScore = score; minDist = dist; minAllowed = allowed; minIdx = i; }

                    if (score >= bestScore) continue;

                    bestScore = score;
                    best = new Hit
                    {
                        Pos = apos.Copy(),
                        Block = block,
                        Index = i,
                        Axis = 1,
                        Sign = 1,
                        X = qx, Y = qy, Z = qz
                    };
                }
            }

            dbgAnvils = longAnvils;
            dbgBoxes = farCount;
            dbgFar = farCount;
            dbgSawCandidate = sawCandidate;
            dbgMinDist = minDist;
            dbgMinAllowed = minAllowed;
            dbgMinScore = minScore;

            if (best == null && sawCandidate && Api != null)
            {
                long now = Environment.TickCount64;
                if (now - lastNearLogMs > 2500)
                {
                    lastNearLogMs = now;
                    Api.Logger.Debug("[freeforge] 最近砧外体素 box={0} 偏差={1:0.000} 允许={2:0.000} 倍数={3:0.00} 砧数={4} 外段框={5} 体素长={6:0.000} mesh角={7:0.00} 原版选中={8}",
                        minIdx, minDist, minAllowed, minScore, longAnvils, farCount, maxExtent, lastMeshAngle, lastVanillaSel);
                }
            }

            return best;
        }

        private sealed class Hit
        {
            public BlockPos Pos;
            public Block Block;
            public int Index;
            public int Axis;
            public int Sign;
            public double X, Y, Z;
        }

        private static Hit Scan(IBlockAccessor acc, Vec3d eye, Vec3d dir, double reach, float pad)
        {
            HashSet<long> visited = new HashSet<long>();
            BlockPos probe = new BlockPos(0);
            double occluderT = double.MaxValue;

            Hit best = null;
            double bestT = double.MaxValue;

            for (double t = 0.05; t <= reach + 0.5; t += 0.125)
            {
                int bx = (int)Math.Floor(eye.X + dir.X * t);
                int by = (int)Math.Floor(eye.Y + dir.Y * t);
                int bz = (int)Math.Floor(eye.Z + dir.Z * t);

                long key = ((long)(bx & 0x1FFFFF) << 44) | ((long)(by & 0x1FFFFF) << 22) | (long)(bz & 0x1FFFFF);
                if (!visited.Add(key)) continue;

                probe.Set(bx, by, bz);
                Block block = acc.GetBlock(probe);
                if (block == null || block.Id == 0) continue;

                BlockEntityAnvil be = acc.GetBlockEntity(probe) as BlockEntityAnvil;
                bool ours = be != null && AnvilFreeforge.IsWeaponAnvil(be) && AnvilLong.IsLong(be.Voxels);

                if (!ours)
                {
                    // 遮挡距离用这个格子的精确入射点算，不能拿采样步长去估
                    if (block.CollisionBoxes != null && block.CollisionBoxes.Length > 0
                        && block.BlockMaterial != EnumBlockMaterial.Water
                        && block.BlockMaterial != EnumBlockMaterial.Lava)
                    {
                        if (RayCuboid(eye, dir, probe, UnitCube, 0f,
                                      out double tIn, out _, out _, out _, out _, out _)
                            && tIn > 0.01 && tIn < occluderT)
                        {
                            occluderT = tIn;
                        }
                    }
                    continue;
                }

                Cuboidf[] boxes = AnvilLong.GetBoxes(be);
                if (boxes == null) continue;

                // 砧被放置时转过朝向的话，体素框是没转的；把射线转进砧自己的坐标系再测
                // 砧上工件由 AnvilWorkItemRenderer 绘制，那个 modelMatrix 只有位移、没有旋转，
                // 所以体素框（raw 坐标系）和肉眼看到的工件是重合的，不能按 MeshAngle 去转射线。
                lastMeshAngle = be.MeshAngle;
                Vec3d o = eye, d = dir;

                for (int i = 1; i < boxes.Length; i++)
                {
                    Cuboidf c = boxes[i];
                    if (c == null) continue;
                    // 全体素参与，不再区分"砧内/砧外"

                    if (!RayCuboid(o, d, probe, c, pad, out double tHit, out int axis, out int sign,
                                   out double hx, out double hy, out double hz)) continue;
                    if (tHit <= 0.01 || tHit > reach) continue;
                    if (tHit >= occluderT) continue;
                    if (tHit >= bestT) continue;

                    bestT = tHit;
                    best = new Hit
                    {
                        Pos = probe.Copy(),
                        Block = block,
                        Index = i,
                        Axis = axis,
                        Sign = sign,
                        X = hx, Y = hy, Z = hz
                    };
                }
            }

            return best;
        }

        // ------------------- 按下锤子瞬间的兜底 -------------------
        // 每帧改写选中只影响"高亮显示"，真正决定敲到哪一格的是按下之后动画帧回调里的
        // strikeAnvil：它在那一刻重新读 player.CurrentBlockSelection。这里在它读之前
        // 再算一次，保证"指着坯料敲下去就一定有反应"，不受高亮框有没有跟着变的影响。
        private static string lastSetKey;
        private static long lastSetMs;
        private static long lastStrikeLogMs;

        public static void EnsureSelectionForStrike(EntityPlayer ent)
        {
            try
            {
                ICoreClientAPI capi = Api;
                if (capi == null || ent == null) return;

                BlockSelection cur = ent.BlockSelection;
                string curKey = cur == null ? "null"
                    : (cur.Block?.Code?.ToString() ?? "?") + "#" + cur.SelectionBoxIndex;
                if (cur?.Block is BlockAnvil && cur.SelectionBoxIndex > 0)
                {
                    // 游戏自己已经选中了体素，交给原版
                    return;
                }

                double reach = capi.World.Player.WorldData.PickingRange + 0.6;
                Vec3d eye = ent.Pos.XYZ.AddCopy(ent.LocalEyePos);
                Ray ray = Ray.FromAngles(eye, ent.Pos.Pitch, ent.Pos.Yaw, (float)reach);
                double rl = ray.Length;
                if (rl < 1e-6) return;
                Vec3d dir = new Vec3d(ray.dir.X / rl, ray.dir.Y / rl, ray.dir.Z / rl);

                // 按下这一刻窗口给得更宽：用户既然把锤子砸下去了，就是想打工件
                Hit hit = ScanNearest(capi.World.BlockAccessor, eye, dir, reach, 0.30);
                long now = Environment.TickCount64;

                if (hit == null)
                {
                    if (now - lastStrikeLogMs > 1000)
                    {
                        lastStrikeLogMs = now;
                        capi.Logger.Debug("[freeforge] 击打：没找到，游戏选中={0} 砧数={1} 候选={2} 最短偏差={3:0.000} 允许={4:0.000} 倍数={5:0.00} 外段框={6} 眼={7} 向={8}",
                            curKey, dbgAnvils, dbgSawCandidate, dbgMinDist, dbgMinAllowed,
                            dbgMinScore == double.MaxValue ? -1 : dbgMinScore, dbgBoxes,
                            eye, new Vec3d(dir.X, dir.Y, dir.Z));
                    }
                    return;
                }

                ent.BlockSelection = new BlockSelection
                {
                    Position = hit.Pos,
                    Block = hit.Block,
                    Face = BlockFacing.UP,
                    HitPosition = new Vec3d(hit.X - hit.Pos.X, hit.Y - hit.Pos.Y, hit.Z - hit.Pos.Z),
                    SelectionBoxIndex = hit.Index,
                    DidOffset = false
                };
                lastSetKey = hit.Pos + "#" + hit.Index;
                lastSetMs = now;

                if (now - lastStrikeLogMs > 500)
                {
                    lastStrikeLogMs = now;
                    capi.Logger.Debug("[freeforge] 击打：选中改成工件体素 box={0} pos={1}（原为 {2}）",
                        hit.Index, hit.Pos, curKey);
                }
            }
            catch (Exception e)
            {
                long t = Environment.TickCount64;
                if (t - lastErrorLogMs > 5000)
                {
                    lastErrorLogMs = t;
                    try { Api?.Logger?.Debug("[freeforge] 击打补正出错: " + e); } catch { }
                }
            }
        }

        private static readonly Cuboidf UnitCube = new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f);

        private static Vec3d RotateY(Vec3d p, double cx, double cz, float ca, float sa)
        {
            double dx = p.X - cx, dz = p.Z - cz;
            return new Vec3d(cx + dx * ca - dz * sa, p.Y, cz + dx * sa + dz * ca);
        }

        /// <summary>
        /// 射线与"方块内某个轴对齐长方体"求交（世界坐标）。返回最近的那个入射面，
        /// 顺带给出命中点和是从哪个面进来的（用来填 BlockSelection.Face）。
        /// </summary>
        private static bool RayCuboid(Vec3d o, Vec3d d, BlockPos bpos, Cuboidf c, float pad,
                                      out double tHit, out int axis, out int sign,
                                      out double hx, out double hy, out double hz)
        {
            tHit = 0; axis = 1; sign = 1; hx = hy = hz = 0;

            double[] mins = { bpos.X + c.X1 - pad, bpos.Y + c.Y1 - pad, bpos.Z + c.Z1 - pad };
            double[] maxs = { bpos.X + c.X2 + pad, bpos.Y + c.Y2 + pad, bpos.Z + c.Z2 + pad };
            double[] org = { o.X, o.Y, o.Z };
            double[] dd = { d.X, d.Y, d.Z };

            double tmin = 0, tmax = double.MaxValue;
            int hitAxis = -1, hitSign = 1;

            for (int a = 0; a < 3; a++)
            {
                if (Math.Abs(dd[a]) < 1e-9)
                {
                    if (org[a] < mins[a] || org[a] > maxs[a]) return false;
                    continue;
                }

                double inv = 1.0 / dd[a];
                double t1 = (mins[a] - org[a]) * inv;
                double t2 = (maxs[a] - org[a]) * inv;
                int s = -1;
                if (t1 > t2) { double tmp = t1; t1 = t2; t2 = tmp; s = 1; }

                if (t1 > tmin) { tmin = t1; hitAxis = a; hitSign = s; }
                if (t2 < tmax) tmax = t2;
                if (tmin > tmax) return false;
            }

            tHit = tmin;
            axis = hitAxis < 0 ? 1 : hitAxis;
            sign = hitSign;
            hx = org[0] + dd[0] * tmin;
            hy = org[1] + dd[1] * tmin;
            hz = org[2] + dd[2] * tmin;
            return true;
        }
    }

    /// <summary>原版每帧更新一次选中（UpdateCurrentSelection），之后我们补一次拾取。</summary>
    [HarmonyPatch(typeof(SystemMouseInWorldInteractions), "UpdateCurrentSelection")]
    public class PatchAnvilFarPick
    {
        private static void Postfix()
        {
            AnvilFarPick.Refine();
        }
    }

    /// <summary>锤子落下的那一刻再兜一次底，绕开高亮显示的时序问题。</summary>
    [HarmonyPatch(typeof(ItemHammer), "strikeAnvil")]
    public class PatchAnvilStrikePick
    {
        private static void Prefix(EntityAgent byEntity)
        {
            AnvilFarPick.EnsureSelectionForStrike(byEntity as EntityPlayer);
        }
    }
}
