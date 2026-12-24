using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Freeforge
{
    /// <summary>
    /// 武器砧的加长工作台。
    /// 原版 BlockEntityAnvil 的 Voxels 是写死的 16×6×16（长度轴 16 体素 = 1 格），
    /// 所有锤击/延展/序列化/网格都按这个尺寸来，所以一块锭再怎么打也只有一格长。
    /// 这里只对武器砧（anvil-beakhorn-*）把长度轴扩到 32 体素（2 格）：
    ///   - 工件仍然落在铁砧正上方（下标 0..15 一格），空的 16..31 是往 +x 长的空间；
    ///   - 锤击 / 切断 / 延展 / 旋转 / 体素序列化 / 网格全部改成按实际尺寸走；
    ///   - 普通金属砧一律保持原版，不受影响。
    /// 说明：工件往 +x（旋转后往 +z）长出铁砧那一格时，体素框会落到相邻方块格子里，
    /// 原版"按格子走"的拾取测试不到这些框，所以伸出去那半截的选中由 AnvilFarPick 在客户端补算。
    /// </summary>
    public static class AnvilLong
    {
        /// <summary>长度轴体素数：32 = 2 格。以后想更长改这里就行。</summary>
        public const int LenCells = 32;

        private const byte Magic0 = 0x46; // 'F'
        private const byte Magic1 = 0x46; // 'F'
        private const byte Magic2 = 0x58; // 'X'

        private static readonly FieldInfo SelectionBoxesField =
            AccessTools.Field(typeof(BlockEntityAnvil), "selectionBoxes");

        private static readonly MethodInfo RegenBoxesMethod =
            AccessTools.Method(typeof(BlockEntityAnvil), "RegenMeshAndSelectionBoxes");

        public static bool IsLong(byte[,,] v)
        {
            return v != null && (v.GetLength(0) > 16 || v.GetLength(2) > 16);
        }

        /// <summary>
        /// 放砧时留一条记录：工件占了几格、厚度落在哪几层。
        /// "第二次放上砧敲不动"这类问题全靠这一行判断是不是贴底层（y=0）的 1 层薄件。
        /// </summary>
        public static void DiagLayers(BlockEntityAnvil be)
        {
            byte[,,] v = be?.Voxels;
            if (v == null) return;
            int lx = v.GetLength(0), ly = v.GetLength(1), lz = v.GetLength(2);
            int minY = int.MaxValue, maxY = -1, count = 0;
            for (int x = 0; x < lx; x++)
                for (int y = 0; y < ly; y++)
                    for (int z = 0; z < lz; z++)
                    {
                        if (v[x, y, z] == 0) continue;
                        count++;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
            if (count == 0) return;

            Diag.Log(be.Api, string.Format("anvil-layers-{0}x{1}x{2}-y{3}-{4}", lx, ly, lz, minY, maxY),
                string.Format("砧上工件 {0}×{1}×{2}，占 {3} 格，厚度落 y={4}..{5}（最底层是 y=0）",
                    lx, ly, lz, count, minY, maxY));
        }

        private static bool regenErrLogged;

        public static void RegenBoxes(BlockEntityAnvil be)
        {
            try { RegenBoxesMethod?.Invoke(be, null); }
            catch (Exception e)
            {
                // 砧座每次重建都会调，只在第一次留痕，否则一闪就刷满日志；
                // 反射一旦失效，砧上的方块网格就不会刷新，不留痕根本查不出来
                if (regenErrLogged) return;
                regenErrLogged = true;
                be?.Api?.Logger?.Warning("[freeforge] 砧座网格重算失败（后续同类错误不再提示）: {0}", e.Message);
            }
        }

        /// <summary>
        /// 把工件摆回"自由锻造"的起始坐标系：长度沿 x、宽度沿 z、各轴从 0 起，尺寸统一成 32×6×16。
        ///
        /// 为什么必须做：取下来的工件是把砧上那一整张网格原样存进物品属性的，里面既有
        /// 玩家"旋转工件"转成沿 z 的朝向，也可能停在加宽那半张（x≥16）上。再次放上砧时
        /// 原版一句 deserialize 就照搬回来 —— 于是"继续锻造"的起点和第一次"自由锻造"
        /// 的起点根本不是同一个坐标系：模型沿长度轴转了 90°（看着被镜像）、整件偏到砧外、
        /// 红色配方轮廓还在规范位置上，敲哪都对不上。
        /// 这里在放上砧的瞬间统一归位，两个阶段之后走的就是同一套坐标。
        /// </summary>
        public static byte[,,] Normalize(byte[,,] v)
        {
            if (v == null) return null;
            int dimX = v.GetLength(0), dimY = v.GetLength(1), dimZ = v.GetLength(2);

            int minX = dimX, maxX = -1, minY = dimY, maxY = -1, minZ = dimZ, maxZ = -1;
            for (int x = 0; x < dimX; x++)
                for (int y = 0; y < dimY; y++)
                    for (int z = 0; z < dimZ; z++)
                    {
                        if (v[x, y, z] == 0) continue;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                        if (z < minZ) minZ = z;
                        if (z > maxZ) maxZ = z;
                    }
            if (maxX < 0) return v;

            // 长度跑到了 z 轴上：绕 Y 轴转 90° 转回来（真旋转，不是镜像，
            // 所以工件外形保持不变、"旋转工件"转过的那一刀也不会变反手）
            byte[,,] src = v;
            int sx, sy, sz;
            bool turned = (maxZ - minZ) > (maxX - minX);
            if (turned)
            {
                byte[,,] rot = new byte[dimZ, dimY, dimX];
                for (int x = 0; x < dimX; x++)
                    for (int y = 0; y < dimY; y++)
                        for (int z = 0; z < dimZ; z++)
                        {
                            byte val = v[x, y, z];
                            if (val == 0) continue;
                            rot[z, y, dimX - 1 - x] = val;
                        }
                src = rot;
                sx = dimZ; sy = dimY; sz = dimX;
                int tMinX = minZ, tMaxX = maxZ, tMinZ = dimX - 1 - maxX, tMaxZ = dimX - 1 - minX;
                minX = tMinX; maxX = tMaxX; minZ = tMinZ; maxZ = tMaxZ;
            }
            else
            {
                sx = dimX; sy = dimY; sz = dimZ;
            }

            // 各轴平移到 0，并塞进标准工作台：短件保持原版 16×6×16（旋转、拾取全走原版），
            // 超过一格长的工件才撑到 32 格的工作台（要留出横向铺金属的余量）
            int needX = maxX - minX + 1;
            int outX = needX > 16 ? Math.Max(LenCells, needX) : 16;
            int outY = Math.Max(6, maxY - minY + 1);
            int needZ = maxZ - minZ + 1;
            int outZ = needZ > 16 ? needZ : 16;
            byte[,,] dst = new byte[outX, outY, outZ];
            for (int x = minX; x <= maxX; x++)
                for (int y = minY; y <= maxY; y++)
                    for (int z = minZ; z <= maxZ; z++)
                    {
                        byte val = src[x, y, z];
                        if (val == 0) continue;
                        dst[x - minX, y - minY, z - minZ] = val;
                    }

            if (turned)
            {
                Diag.Log("billet-normalized-turned",
                    "工件长度原本沿 z，放上砧时已转回沿 x");
            }
            return dst;
        }

        /// <summary>把新放上来的 16×6×16 工件加宽成 32×6×16，原体素下标不动。</summary>
        public static byte[,,] Widen(byte[,,] src)
        {
            int sx = src.GetLength(0), sy = src.GetLength(1), sz = src.GetLength(2);
            if (sx != 16 || sz != 16 || sy <= 0) return src;

            byte[,,] dst = new byte[LenCells, sy, sz];
            for (int x = 0; x < sx; x++)
                for (int y = 0; y < sy; y++)
                    for (int z = 0; z < sz; z++)
                        dst[x, y, z] = src[x, y, z];
            return dst;
        }

        // ---------------- 体素序列化（加长版带尺寸头，短件仍用原版 384 字节格式） ----------------

        public static byte[] SerializeLong(byte[,,] voxels)
        {
            int lx = voxels.GetLength(0), ly = voxels.GetLength(1), lz = voxels.GetLength(2);
            int total = lx * ly * lz;
            byte[] data = new byte[6 + (total + 3) / 4];
            data[0] = Magic0; data[1] = Magic1; data[2] = Magic2;
            data[3] = (byte)lx; data[4] = (byte)ly; data[5] = (byte)lz;

            int n = 0;
            for (int x = 0; x < lx; x++)
                for (int y = 0; y < ly; y++)
                    for (int z = 0; z < lz; z++)
                    {
                        int shift = 2 * (n % 4);
                        data[6 + n / 4] |= (byte)((voxels[x, y, z] & 3) << shift);
                        n++;
                    }
            return data;
        }

        public static byte[,,] DeserializeLong(byte[] data)
        {
            int lx = data[3], ly = data[4], lz = data[5];
            if (lx <= 0 || ly <= 0 || lz <= 0) return null;

            int total = lx * ly * lz;
            if (data.Length < 6 + (total + 3) / 4) return null;

            byte[,,] voxels = new byte[lx, ly, lz];
            int n = 0;
            for (int x = 0; x < lx; x++)
                for (int y = 0; y < ly; y++)
                    for (int z = 0; z < lz; z++)
                    {
                        voxels[x, y, z] = (byte)((data[6 + n / 4] >> (2 * (n % 4))) & 3);
                        n++;
                    }
            return voxels;
        }

        // ---------------- 网格：把长件切成 16 宽的小段，分别用原版 GenMesh 生成再拼起来 ----------------

        internal static bool InThinGen;

        public static MeshData GenLongMesh(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels)
        {
            if (stack == null) return null;

            int lx = voxels.GetLength(0), ly = voxels.GetLength(1), lz = voxels.GetLength(2);
            MeshData result = null;
            bool prevIn = InThinGen;
            InThinGen = true;
            try
            {
                for (int ox = 0; ox < lx; ox += 16)
                {
                    for (int oz = 0; oz < lz; oz += 16)
                    {
                        int ex = Math.Min(16, lx - ox);
                        int ez = Math.Min(16, lz - oz);

                        byte[,,] slice = new byte[16, ly, 16];
                        bool any = false;
                        for (int x = 0; x < ex; x++)
                            for (int y = 0; y < ly; y++)
                                for (int z = 0; z < ez; z++)
                                {
                                    byte b = voxels[ox + x, y, oz + z];
                                    if (b == 0) continue;
                                    slice[x, y, z] = b;
                                    any = true;
                                }
                        if (!any) continue;

                        MeshData part = ItemWorkItem.GenMesh(capi, stack, slice);
                        if (part == null) continue;

                        if (result == null) result = part;
                        else result.AddMeshData(part, ox / 16f, 0f, oz / 16f);
                    }
                }
            }
            finally
            {
                InThinGen = prevIn;
            }
            ApplyThinScale(result, stack, voxels);
            return result;
        }

        /// <summary>
        /// 武器砧上的工件也要按 ffThinVox 变薄显示：只缩放厚度轴 y，围绕占用厚度的中心压扁，
        /// 不改体素排列，也不动长度/宽度/落点。
        /// </summary>
        private static void ApplyThinScale(MeshData mesh, ItemStack stack, byte[,,] voxels)
        {
            if (mesh?.xyz == null || stack == null || voxels == null) return;
            float tgt = WeaponGeometry.ThinTargetOf(stack);
            if (tgt <= 0.01f) return;

            int minY = int.MaxValue, maxY = -1;
            int lx = voxels.GetLength(0), ly = voxels.GetLength(1), lz = voxels.GetLength(2);
            for (int x = 0; x < lx; x++)
                for (int y = 0; y < ly; y++)
                    for (int z = 0; z < lz; z++)
                    {
                        if (voxels[x, y, z] == 0) continue;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
            if (maxY < minY) return;

            int orig = maxY - minY + 1;
            float ratio = tgt / orig;
            if (ratio >= 0.999f) return;
            if (ratio < 0.03f) ratio = 0.03f;

            // 和 ItemWorkItem.GenMesh 一致：第 y 层从 0.625 + y/16 开始，每层高 1/16
            float center = 0.625f + (minY + maxY + 1) * 0.5f / 16f;
            float[] xyz = mesh.xyz;
            for (int i = 1; i < xyz.Length; i += 3)
                xyz[i] = center + (xyz[i] - center) * ratio;
        }

        // ---------------- 砧上工件网格 + 每体素选择框 ----------------

        public static void RebuildSelectionBoxes(BlockEntityAnvil be)
        {
            byte[,,] v = be.Voxels;
            if (v == null) return;

            int lx = v.GetLength(0), ly = v.GetLength(1), lz = v.GetLength(2);
            List<Cuboidf> list = new List<Cuboidf> { null };
            for (int i = 0; i < lx; i++)
                for (int j = 0; j < ly; j++)
                    for (int k = 0; k < lz; k++)
                    {
                        if (v[i, j, k] == 0) continue;
                        float y0 = (float)(j + 10) / 16f;
                        list.Add(new Cuboidf(
                            (float)i / 16f, y0, (float)k / 16f,
                            (float)i / 16f + 0.0625f, y0 + 0.0625f, (float)k / 16f + 0.0625f));
                    }
            SelectionBoxesField?.SetValue(be, list.ToArray());
            // 选择框保持 1:1 真实尺寸，不为“好点”做任何放大。
            // 伸到铁砧一格以外那半截的拾取由 AnvilFarPick 在客户端自己补一次射线求解。
        }

        /// <summary>取铁砧当前的每体素选择框数组（下标 0 是占位本体框，体素从 1 开始）。</summary>
        public static Cuboidf[] GetBoxes(BlockEntityAnvil be)
        {
            return SelectionBoxesField?.GetValue(be) as Cuboidf[];
        }

        // ---------------- 锤击 / 切断 / 延展（按实际尺寸，越界检查都用 GetLength） ----------------

        private static bool In(Vec3i p, int lx, int ly, int lz)
        {
            return p.X >= 0 && p.X < lx && p.Y >= 0 && p.Y < ly && p.Z >= 0 && p.Z < lz;
        }

        public static void Hit(BlockEntityAnvil be, Vec3i p)
        {
            byte[,,] v = be.Voxels;
            int lx = v.GetLength(0), ly = v.GetLength(1), lz = v.GetLength(2);
            if (!In(p, lx, ly, lz)) return;
            // 原版这里还有一条「p.Y <= 0 直接返回」，那是为了下面铺开时读 y-1 不越界。
            // 但本 mod 锻出来的胚料几乎都是 1 层厚、正好贴在最底层（vox-prof 记作 thk=1），
            // 照原版写就等于整块敲不动 —— 表现就是「第二次放上砧继续锻造，怎么敲都没反应」。
            // 所以这里只保留"该格不是金属就不动"，把越界的 y-1 改成落在同一层。
            if (v[p.X, p.Y, p.Z] != 1) return;

            int moved = 0;
            for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                {
                    if (i == 0 && j == 0) continue;
                    if (In(new Vec3i(p.X + i, p.Y, p.Z + j), lx, ly, lz)
                        && v[p.X + i, p.Y, p.Z + j] == 1)
                    {
                        if (MoveDown(be, p.Clone().Add(i, 0, j), null, 1)) moved++;
                    }
                }
            if (v[p.X, p.Y, p.Z] == 1 && MoveDown(be, p.Clone(), null, 1)) moved++;
            if (moved != 0) return;

            Vec3i best = null;
            for (int k = -1; k <= 1; k++)
                for (int l = -1; l <= 1; l++)
                {
                    if (k == 0 && l == 0) continue;
                    if (p.X + 2 * k < 0 || p.X + 2 * k >= lx || p.Z + 2 * l < 0 || p.Z + 2 * l >= lz) continue;

                    bool free2 = v[p.X + 2 * k, p.Y, p.Z + 2 * l] == 0;
                    if (v[p.X + k, p.Y, p.Z + l] == 1 && free2)
                    {
                        v[p.X + k, p.Y, p.Z + l] = 0;
                        // 贴底层（y=0）时没有下一层可落，就落在同一层
                        int dropY = p.Y - 1;
                        if (dropY >= 0 && v[p.X + 2 * k, dropY, p.Z + 2 * l] == 0)
                            v[p.X + 2 * k, dropY, p.Z + 2 * l] = 1;
                        else
                            v[p.X + 2 * k, p.Y, p.Z + 2 * l] = 1;
                    }
                    else if (free2)
                    {
                        best = p.Clone().Add(k, 0, l);
                    }
                }

            // 贴底层（y=0）只走上面那条"把邻格挤出去"的路：金属往外铺、不减少体素。
            // 原版那条"整格挪到斜对面"在底层挪完会在原处留个洞，薄刃上会敲出一排孔，
            // 看着像把刀敲漏了，所以底层不启用。
            if (best != null && p.Y > 0 && v[p.X, p.Y, p.Z] == 1)
            {
                v[p.X, p.Y, p.Z] = 0;
                int dropY = best.Y - 1;
                if (dropY >= 0 && v[best.X, dropY, best.Z] == 0) v[best.X, dropY, best.Z] = 1;
                else v[best.X, best.Y, best.Z] = 1;
            }
        }

        public static void Split(BlockEntityAnvil be, Vec3i p)
        {
            byte[,,] v = be.Voxels;
            int lx = v.GetLength(0), ly = v.GetLength(1), lz = v.GetLength(2);
            if (!In(p, lx, ly, lz)) return;

            if (v[p.X, p.Y, p.Z] == 2)
            {
                for (int i = -1; i <= 1; i++)
                    for (int j = -1; j <= 1; j++)
                    {
                        int x = p.X + i, z = p.Z + j;
                        if (x >= 0 && z >= 0 && x < lx && z < lz && v[x, p.Y, z] == 2)
                            v[x, p.Y, z] = 0;
                    }
            }
            v[p.X, p.Y, p.Z] = 0;
        }

        public static void Upset(BlockEntityAnvil be, Vec3i p, BlockFacing towardsFace)
        {
            byte[,,] v = be.Voxels;
            int lx = v.GetLength(0), ly = v.GetLength(1), lz = v.GetLength(2);
            if (!In(p, lx, ly, lz)) return;
            if (v[p.X, p.Y, p.Z] != 1 || (p.Y < ly - 1 && v[p.X, p.Y + 1, p.Z] != 0)) return;

            Vec3i target = p.Clone().Add(towardsFace, 1);
            Vec3i normali = towardsFace.Opposite.Normali;
            if (!In(target, lx, ly, lz)) return;

            if (p.Y > 0)
            {
                if (v[target.X, target.Y, target.Z] == 0 && v[target.X, target.Y - 1, target.Z] != 0)
                {
                    v[target.X, target.Y, target.Z] = 1;
                    v[p.X, p.Y, p.Z] = 0;
                    return;
                }
                target.Y++;
                if (p.X + normali.X >= 0 && p.X + normali.X < lx && p.Z + normali.Z >= 0 && p.Z + normali.Z < lz)
                {
                    if (target.Y < ly && v[target.X, target.Y, target.Z] == 0
                        && v[target.X, target.Y - 1, target.Z] != 0
                        && v[p.X + normali.X, p.Y, p.Z + normali.Z] == 0)
                    {
                        v[target.X, target.Y, target.Z] = 1;
                        v[p.X, p.Y, p.Z] = 0;
                    }
                    else if (!MoveDown(be, p.Clone(), towardsFace, 1))
                    {
                        MoveDown(be, p.Clone(), towardsFace, 2);
                    }
                }
            }
            else
            {
                target.Y++;
                if (In(target, lx, ly, lz)
                    && p.X + normali.X >= 0 && p.X + normali.X < lx
                    && p.Z + normali.Z >= 0 && p.Z + normali.Z < lz
                    && target.Y < ly
                    && v[target.X, target.Y, target.Z] == 0
                    && v[target.X, target.Y - 1, target.Z] != 0
                    && v[p.X + normali.X, p.Y, p.Z + normali.Z] == 0)
                {
                    v[target.X, target.Y, target.Z] = 1;
                    v[p.X, p.Y, p.Z] = 0;
                }
            }
        }

        private static Vec3i ClosestBfs(BlockEntityAnvil be, Vec3i start, BlockFacing towardsFace, int maxDist)
        {
            byte[,,] v = be.Voxels;
            int lx = v.GetLength(0), ly = v.GetLength(1), lz = v.GetLength(2);

            Queue<Vec3i> queue = new Queue<Vec3i>();
            HashSet<Vec3i> seen = new HashSet<Vec3i>();
            queue.Enqueue(start);

            while (queue.Count > 0)
            {
                Vec3i cur = queue.Dequeue();
                for (int i = 0; i < BlockFacing.HORIZONTALS.Length; i++)
                {
                    BlockFacing dir = BlockFacing.HORIZONTALS[i];
                    Vec3i next = cur.Clone().Add(dir, 1);
                    if (!In(next, lx, ly, lz) || seen.Contains(next)) continue;
                    seen.Add(next);

                    double dx = next.X - start.X;
                    double dz = next.Z - start.Z;
                    double dist = GameMath.Sqrt(dx * dx + dz * dz);
                    if (dist > maxDist) continue;

                    dx /= dist;
                    dz /= dist;
                    if ((towardsFace == null
                         || Math.Abs((float)Math.Acos(towardsFace.Normalf.X * dx + towardsFace.Normalf.Z * dz)) < 0.43633232f)
                        && v[next.X, next.Y, next.Z] == 0)
                    {
                        return next;
                    }
                    if (v[next.X, next.Y, next.Z] == 1)
                    {
                        queue.Enqueue(next);
                    }
                }
            }
            return null;
        }

        private static bool MoveDown(BlockEntityAnvil be, Vec3i p, BlockFacing towardsFace, int maxDist)
        {
            byte[,,] v = be.Voxels;
            int ly = v.GetLength(1);
            int y0 = p.Y;
            while (p.Y > 0)
            {
                p.Y--;
                Vec3i closest = ClosestBfs(be, p, towardsFace, maxDist);
                if (closest == null) continue;

                v[p.X, y0, p.Z] = 0;
                for (int i = 0; i <= closest.Y; i++)
                {
                    if (v[closest.X, i, closest.Z] == 0)
                    {
                        v[closest.X, i, closest.Z] = 1;
                        return true;
                    }
                }
                return true;
            }
            return false;
        }

        /// <summary>
        /// 工件旋转：和原版逐格同一条公式 —— 绕**方块中心** (8,8) 转 90°，
        /// 顺时针 cw： (cx,cz) → (cz, 16-cx)，逆时针 ccw： (cx,cz) → (16-cz, cx)。
        /// 原版只认 16×6×16，长件转过来必然跨两格，所以按落点范围把网格撑大
        /// （永不丢金属，也不像以前那样绕 32 格的中线转 —— 那会把工件整件甩到隔壁方块上）。
        /// </summary>
        public static bool Rotate(BlockEntityAnvil be, bool ccw)
        {
            byte[,,] src = be.Voxels;
            if (src == null) return false;

            int a = src.GetLength(0), b = src.GetLength(1), c = src.GetLength(2);

            // 先算落点，确定要不要平移（负坐标会让下标越界）
            int minNX = int.MaxValue, maxNX = int.MinValue, minNZ = int.MaxValue, maxNZ = int.MinValue;
            int count = 0;
            for (int i = 0; i < a; i++)
                for (int j = 0; j < b; j++)
                    for (int k = 0; k < c; k++)
                    {
                        if (src[i, j, k] == 0) continue;
                        float cx = i + 0.5f, cz = k + 0.5f;
                        int nx = (int)Math.Round(ccw ? 16f - cz - 0.5f : cz - 0.5f);
                        int nz = (int)Math.Round(ccw ? cx - 0.5f : 16f - cx - 0.5f);
                        if (nx < minNX) minNX = nx;
                        if (nx > maxNX) maxNX = nx;
                        if (nz < minNZ) minNZ = nz;
                        if (nz > maxNZ) maxNZ = nz;
                        count++;
                    }
            if (count == 0) return false;

            int shiftX = minNX < 0 ? -minNX : 0;
            int shiftZ = minNZ < 0 ? -minNZ : 0;
            int outX = Math.Max(16, maxNX + shiftX + 1);
            int outZ = Math.Max(16, maxNZ + shiftZ + 1);
            byte[,,] dst = new byte[outX, b, outZ];

            for (int i = 0; i < a; i++)
                for (int j = 0; j < b; j++)
                    for (int k = 0; k < c; k++)
                    {
                        byte val = src[i, j, k];
                        if (val == 0) continue;
                        float cx = i + 0.5f, cz = k + 0.5f;
                        int nx = (int)Math.Round(ccw ? 16f - cz - 0.5f : cz - 0.5f) + shiftX;
                        int nz = (int)Math.Round(ccw ? cx - 0.5f : 16f - cx - 0.5f) + shiftZ;
                        if (nx < 0 || nx >= outX || nz < 0 || nz >= outZ) continue;
                        dst[nx, j, nz] = val;
                    }

            be.Voxels = dst;
            be.rotation = (be.rotation + (ccw ? 270 : 90)) % 360;
            RegenBoxes(be);
            be.MarkDirty(false, null);
            return true;
        }

        public static bool HasMetal(BlockEntityAnvil be)
        {
            byte[,,] v = be.Voxels;
            if (v == null) return false;
            int lx = v.GetLength(0), ly = v.GetLength(1), lz = v.GetLength(2);
            for (int i = 0; i < lx; i++)
                for (int j = 0; j < ly; j++)
                    for (int k = 0; k < lz; k++)
                        if (v[i, j, k] == 1) return true;
            return false;
        }
    }

    // ---------------- Harmony 挂钩 ----------------

    /// <summary>
    /// 放上工件后统一归位（长度沿 x、各轴从 0 起）+ 把工作台加宽到 32×6×16。
    /// 归位这一步让"继续锻造"和第一次"自由锻造"从同一个坐标系出发。
    /// </summary>
    [HarmonyPatch(typeof(BlockEntityAnvil), "TryPut")]
    public class PatchAnvilTryPutWiden
    {
        static void Postfix(BlockEntityAnvil __instance)
        {
            if (!AnvilFreeforge.IsWeaponAnvil(__instance)) return;
            byte[,,] v = __instance.Voxels;
            if (v == null) return;

            byte[,,] norm = AnvilLong.Normalize(v);
            if (norm == null) return;

            bool changed = !ReferenceEquals(norm, v)
                || norm.GetLength(0) != v.GetLength(0)
                || norm.GetLength(1) != v.GetLength(1)
                || norm.GetLength(2) != v.GetLength(2);
            __instance.Voxels = norm;
            AnvilLong.RegenBoxes(__instance);
            if (changed) __instance.MarkDirty(false, null);
            __instance.Api?.Logger?.Notification("[freeforge] 武器砧工作台已归位到 {0}×{1}×{2}",
                norm.GetLength(0), norm.GetLength(1), norm.GetLength(2));
        }
    }

    /// <summary>长件用带尺寸头的格式，短件保持原版 384 字节，老存档照旧能读。</summary>
    [HarmonyPatch(typeof(BlockEntityAnvil), "serializeVoxels")]
    public class PatchAnvilSerializeVoxels
    {
        static bool Prefix(byte[,,] voxels, ref byte[] __result)
        {
            if (voxels == null) return true;
            if (voxels.GetLength(0) == 16 && voxels.GetLength(1) == 6 && voxels.GetLength(2) == 16) return true;

            __result = AnvilLong.SerializeLong(voxels);
            return false;
        }
    }

    [HarmonyPatch(typeof(BlockEntityAnvil), "deserializeVoxels")]
    public class PatchAnvilDeserializeVoxels
    {
        static bool Prefix(byte[] data, ref byte[,,] __result)
        {
            if (data == null || data.Length < 6) return true;
            if (data[0] != 0x46 || data[1] != 0x46 || data[2] != 0x58) return true;

            byte[,,] parsed = AnvilLong.DeserializeLong(data);
            __result = parsed ?? new byte[16, 6, 16];
            return false;
        }
    }

    /// <summary>网格：长件切片拼合，16 宽的照原版走。</summary>
    [HarmonyPatch(typeof(ItemWorkItem), "GenMesh")]
    public class PatchWorkItemGenMeshLong
    {
        static bool Prefix(ICoreClientAPI capi, ItemStack workitemStack, byte[,,] voxels, ref MeshData __result)
        {
            if (voxels == null || workitemStack == null) return true;
            if (AnvilLong.InThinGen) return true;

            // 敲薄配方放在武器砧上的工件：直接渲染和手持完全相同的平滑切割网格
            // （同一套 WeaponMeshBuilder / WeaponGeometry，含平面切割、刃口和敲薄后的厚度）。
            // 用 anchorToHand=false 保留铁砧坐标（x/z 从原位起、y 从 0.625 起）。
            if (workitemStack.Attributes?.GetBool(ThinAnvil.ActiveAttr, false) == true)
            {
                MeshData smooth = WeaponMeshBuilder.BuildRaw(capi, workitemStack, voxels,
                    WeaponMeshBuilder.BilletSize, false);
                if (smooth != null)
                {
                    // 坐标必须和体素格 1:1 对齐：原版 AnvilWorkItemRenderer 只有位移没有旋转也没有缩放，
                    // 每体素就是 x/16、y 从 0.625 起。这里只要多挪半格，画出来的工件就和
                    // 选择框/体素格错位 8 格 —— 看着"工件飞到砧外面"，敲的时候也像方向反了。
                    __result = smooth;
                    return false;
                }
            }

            bool longVox = voxels.GetLength(0) > 16 || voxels.GetLength(2) > 16;
            // 敲薄过的工件统一走 GenLongMesh，最后按 ffThinVox 压厚度显示
            if (!longVox && WeaponGeometry.ThinTargetOf(workitemStack) <= 0.01f) return true;

            __result = AnvilLong.GenLongMesh(capi, workitemStack, voxels);
            return false;
        }
    }

    /// <summary>选择框按实际尺寸重建（原版只扫 16×6×16）。</summary>
    [HarmonyPatch(typeof(BlockEntityAnvil), "RegenMeshAndSelectionBoxes")]
    public class PatchAnvilRegenBoxes
    {
        static void Postfix(BlockEntityAnvil __instance)
        {
            if (!AnvilFreeforge.IsWeaponAnvil(__instance)) return;
            if (!AnvilLong.IsLong(__instance.Voxels)) return;
            AnvilLong.RebuildSelectionBoxes(__instance);
        }
    }

    /// <summary>
    /// 砧上的辅助网格（原版那圈绿/红立方线框）。
    /// 原版只按 16×6×16 画，长件整段都画不到，等于网格消失；
    /// 这里按实际尺寸画，配方范围之外的那半截用灰白线框补上，方便瞄准体素。
    /// </summary>
    [HarmonyPatch(typeof(AnvilWorkItemRenderer), "RegenOutlineMesh")]
    public class PatchAnvilLongOutline
    {
        static readonly FieldInfo ApiField = AccessTools.Field(typeof(AnvilWorkItemRenderer), "api");
        static readonly FieldInfo OutlineField = AccessTools.Field(typeof(AnvilWorkItemRenderer), "recipeOutlineMeshRef");

        static bool Prefix(AnvilWorkItemRenderer __instance, bool[,,] recipeToOutlineVoxels, byte[,,] voxels)
        {
            // 自由锻造配方不约束形状：整块不画，省得一片红/绿误导
            if (AnvilFreeforge.SuppressOutline)
            {
                if (OutlineField == null) return true;
                MeshRef none = OutlineField.GetValue(__instance) as MeshRef;
                none?.Dispose();
                OutlineField.SetValue(__instance, null);
                return false;
            }

            if (!AnvilLong.IsLong(voxels)) return true;
            if (ApiField == null || OutlineField == null) return true;

            ICoreClientAPI api = ApiField.GetValue(__instance) as ICoreClientAPI;
            if (api == null) return true;

            int lx = voxels.GetLength(0), ly = voxels.GetLength(1), lz = voxels.GetLength(2);
            int rx = recipeToOutlineVoxels?.GetLength(0) ?? 0;
            int ry = recipeToOutlineVoxels?.GetLength(1) ?? 0;
            int rz = recipeToOutlineVoxels?.GetLength(2) ?? 0;

            MeshData mesh = new MeshData(24, 36, false, false, true, false);
            mesh.SetMode(EnumDrawMode.Lines);

            int green = api.ColorPreset.GetColor("anvilColorGreen");
            int red = api.ColorPreset.GetColor("anvilColorRed");
            int gray = ColorUtil.ToRgba(150, 215, 215, 215);

            MeshData cubeGreen = LineMeshUtil.GetCube(green);
            MeshData cubeRed = LineMeshUtil.GetCube(red);
            MeshData cubeGray = LineMeshUtil.GetCube(gray);
            for (int i = 0; i < cubeGreen.xyz.Length; i++)
            {
                cubeGreen.xyz[i] = cubeGreen.xyz[i] / 32f + 1f / 32f;
                cubeRed.xyz[i] = cubeRed.xyz[i] / 32f + 1f / 32f;
                cubeGray.xyz[i] = cubeGray.xyz[i] / 32f + 1f / 32f;
            }

            MeshData tmp = cubeGreen.Clone();
            for (int x = 0; x < lx; x++)
                for (int y = 0; y < ly; y++)
                    for (int z = 0; z < lz; z++)
                    {
                        bool inRecipe = x < rx && y < ry && z < rz;
                        bool required = inRecipe && recipeToOutlineVoxels[x, y, z];
                        bool hasVoxel = voxels[x, y, z] != 0;

                        if (!required && !hasVoxel) continue;
                        if (required && hasVoxel) continue;

                        MeshData src;
                        if (inRecipe) src = required ? cubeGreen : cubeRed;
                        else src = cubeGray;

                        float ox = (float)x / 16f;
                        float oy = 0.625f + (float)y / 16f;
                        float oz = (float)z / 16f;
                        for (int i = 0; i < src.xyz.Length; i += 3)
                        {
                            tmp.xyz[i] = ox + src.xyz[i];
                            tmp.xyz[i + 1] = oy + src.xyz[i + 1];
                            tmp.xyz[i + 2] = oz + src.xyz[i + 2];
                        }
                        tmp.Rgba = src.Rgba;
                        mesh.AddMeshData(tmp);
                    }

            MeshRef old = OutlineField.GetValue(__instance) as MeshRef;
            old?.Dispose();
            OutlineField.SetValue(__instance, mesh.VerticesCount > 0 ? api.Render.UploadMesh(mesh) : null);
            return false;
        }
    }

    /// <summary>三种锤击动作改成按实际尺寸算（原版到处写死 16）。</summary>
    [HarmonyPatch(typeof(BlockEntityAnvil), "OnHit")]
    public class PatchAnvilLongHit
    {
        static bool Prefix(BlockEntityAnvil __instance, Vec3i voxelPos)
        {
            if (!AnvilFreeforge.IsWeaponAnvil(__instance)) return true;
            // 敲薄配方：锤击只压整体厚度，不动体素排列
            if (AnvilFreeforge.IsThinRecipe(__instance))
            {
                ThinAnvil.Strike(__instance);
                AnvilFreeforge.MarkWorked(__instance);
                return false;
            }
            // 弯折配方：锤击只推进待锻打的弯折队列，不动体素排列
            if (AnvilFreeforge.IsBendRecipe(__instance))
            {
                WeaponBends.StrikeInBendMode(__instance);
                AnvilFreeforge.MarkWorked(__instance);
                return false;
            }
            if (!AnvilLong.IsLong(__instance.Voxels)) return true;
            AnvilLong.Hit(__instance, voxelPos);
            AnvilFreeforge.MarkWorked(__instance);
            return false;
        }
    }

    [HarmonyPatch(typeof(BlockEntityAnvil), "OnSplit")]
    public class PatchAnvilLongSplit
    {
        static bool Prefix(BlockEntityAnvil __instance, Vec3i voxelPos)
        {
            if (!AnvilFreeforge.IsWeaponAnvil(__instance)) return true;
            if (AnvilFreeforge.IsThinRecipe(__instance) || AnvilFreeforge.IsBendRecipe(__instance)) return false;
            if (!AnvilLong.IsLong(__instance.Voxels)) return true;
            AnvilLong.Split(__instance, voxelPos);
            AnvilFreeforge.MarkWorked(__instance);
            return false;
        }
    }

    [HarmonyPatch(typeof(BlockEntityAnvil), "OnUpset")]
    public class PatchAnvilLongUpset
    {
        static bool Prefix(BlockEntityAnvil __instance, Vec3i voxelPos, BlockFacing towardsFace)
        {
            if (!AnvilFreeforge.IsWeaponAnvil(__instance)) return true;
            if (AnvilFreeforge.IsThinRecipe(__instance) || AnvilFreeforge.IsBendRecipe(__instance)) return false;
            if (!AnvilLong.IsLong(__instance.Voxels)) return true;
            AnvilLong.Upset(__instance, voxelPos, towardsFace);
            AnvilFreeforge.MarkWorked(__instance);
            return false;
        }
    }

    /// <summary>原版只扫 16 列，工件全被推过 16 列时会误判成“空了”把工件清掉。</summary>
    [HarmonyPatch(typeof(BlockEntityAnvil), "HasAnyMetalVoxel")]
    public class PatchAnvilLongHasMetal
    {
        static bool Prefix(BlockEntityAnvil __instance, ref bool __result)
        {
            if (!AnvilFreeforge.IsWeaponAnvil(__instance)) return true;
            if (!AnvilLong.IsLong(__instance.Voxels)) return true;
            __result = AnvilLong.HasMetal(__instance);
            return false;
        }
    }

    /// <summary>旋转工件：尺寸跟着轴互换。</summary>
    [HarmonyPatch(typeof(BlockEntityAnvil), "RotateWorkItem")]
    public class PatchAnvilLongRotate
    {
        static bool Prefix(BlockEntityAnvil __instance, bool ccw, ref bool __result)
        {
            if (!AnvilFreeforge.IsWeaponAnvil(__instance)) return true;
            if (AnvilFreeforge.IsThinRecipe(__instance) || AnvilFreeforge.IsBendRecipe(__instance)) { __result = false; return false; }
            if (!AnvilLong.IsLong(__instance.Voxels)) return true;
            __result = AnvilLong.Rotate(__instance, ccw);
            return false;
        }
    }
}
