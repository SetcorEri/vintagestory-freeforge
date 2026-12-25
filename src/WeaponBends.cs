using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace Freeforge
{
    /// <summary>
    /// 弯折：精修面板「弯折」页签里每记录一次选区弯折，就把它当时的完整分区快照排进待锻打队列。
    /// 胚料烧热放到武器砧上，每锤击 N 下（默认 3，可在 weaponbalance.json 的 bend.hitsPerBend 配置）
    /// 才会把队首的那一份快照写进实际渲染用的 ffSections，严格按记录顺序逐段生效。
    /// </summary>
    public static class WeaponBends
    {
        /// <summary>待锻打弯折队列（FloatArrayAttribute：依次存 [段数, 每段块数, 每块 8 个数]）。</summary>
        public const string QueueAttr = "ffBendQueue";
        /// <summary>当前这一段弯折已经敲了多少下。</summary>
        public const string HitsAttr = "ffBendHits";

        /// <summary>最近一次锤击的玩家，由 ItemHammer.strikeAnvil 的补丁临时记下，用来发提示。</summary>
        public static IPlayer CurrentStriker;

        /// <summary>每一段选区弯折需要多少次实际锻打，默认 3。</summary>
        public static int HitsPerBend
        {
            get
            {
                int h = WeaponBalance.Cfg?.bend?.hitsPerBend ?? 3;
                return h < 1 ? 1 : h;
            }
        }

        private static WeaponSections.Sec CloneSec(WeaponSections.Sec src)
        {
            if (src == null) return new WeaponSections.Sec();
            return new WeaponSections.Sec
            {
                X0 = src.X0,
                X1 = src.X1,
                Z0 = src.Z0,
                Z1 = src.Z1,
                Angle = src.Angle,
                OffX = src.OffX,
                OffZ = src.OffZ,
                Parent = src.Parent,
                Down = src.Down,
                Side = src.Side,
                Hits = src.Hits
            };
        }

        public static WeaponSections.Sec[] SnapshotOf(IList<WeaponSections.Sec> list)
        {
            if (list == null) return new WeaponSections.Sec[0];
            var snapshot = new WeaponSections.Sec[list.Count];
            for (int i = 0; i < list.Count; i++) snapshot[i] = CloneSec(list[i]);
            return snapshot;
        }

        public static List<WeaponSections.Sec> ToList(WeaponSections.Sec[] snapshot)
        {
            var list = new List<WeaponSections.Sec>();
            if (snapshot == null) return list;
            for (int i = 0; i < snapshot.Length; i++) list.Add(CloneSec(snapshot[i]));
            return list;
        }

        public static List<WeaponSections.Sec[]> ParseQueue(float[] raw)
        {
            var res = new List<WeaponSections.Sec[]>();
            if (raw == null || raw.Length < 1) return res;

            int k = 0;
            int count = (int)Math.Round(raw[k++]);
            for (int qi = 0; qi < count && k < raw.Length; qi++)
            {
                int n = (int)Math.Round(raw[k++]);
                if (n < 0 || k + n * 8 > raw.Length) break;

                var snapshot = new WeaponSections.Sec[n];
                for (int i = 0; i < n; i++)
                {
                    snapshot[i] = new WeaponSections.Sec
                    {
                        X0 = (int)Math.Round(raw[k]),
                        X1 = (int)Math.Round(raw[k + 1]),
                        Z0 = (int)Math.Round(raw[k + 2]),
                        Z1 = (int)Math.Round(raw[k + 3]),
                        Angle = raw[k + 4],
                        OffX = raw[k + 5],
                        OffZ = raw[k + 6],
                        Parent = (int)Math.Round(raw[k + 7])
                    };
                    k += 8;
                }
                res.Add(snapshot);
            }
            return res;
        }

        public static float[] EncodeQueue(IList<WeaponSections.Sec[]> queue)
        {
            if (queue == null || queue.Count == 0) return new float[0];

            int total = 1;
            for (int i = 0; i < queue.Count; i++)
                total += 1 + (queue[i]?.Length ?? 0) * 8;

            var raw = new float[total];
            int k = 0;
            raw[k++] = queue.Count;
            for (int qi = 0; qi < queue.Count; qi++)
            {
                WeaponSections.Sec[] snapshot = queue[qi] ?? new WeaponSections.Sec[0];
                raw[k++] = snapshot.Length;
                for (int i = 0; i < snapshot.Length; i++)
                {
                    WeaponSections.Sec s = snapshot[i] ?? new WeaponSections.Sec();
                    raw[k++] = s.X0;
                    raw[k++] = s.X1;
                    raw[k++] = s.Z0;
                    raw[k++] = s.Z1;
                    raw[k++] = Math.Abs(s.Angle) < 0.01f ? 0f : s.Angle;
                    raw[k++] = s.OffX;
                    raw[k++] = s.OffZ;
                    raw[k++] = s.Parent;
                }
            }
            return raw;
        }

        public static List<WeaponSections.Sec[]> LoadQueue(ItemStack stack)
        {
            if (stack?.Attributes == null) return new List<WeaponSections.Sec[]>();
            float[] raw = (stack.Attributes[QueueAttr] as FloatArrayAttribute)?.value;
            return ParseQueue(raw);
        }

        public static void SaveQueue(ItemStack stack, List<WeaponSections.Sec[]> queue)
        {
            if (stack?.Attributes == null) return;
            if (queue == null || queue.Count == 0)
            {
                stack.Attributes.RemoveAttribute(QueueAttr);
                stack.Attributes.RemoveAttribute(HitsAttr);
                return;
            }
            stack.Attributes[QueueAttr] = new FloatArrayAttribute(EncodeQueue(queue));
        }

        public static int PendingCount(ItemStack stack)
        {
            return LoadQueue(stack).Count;
        }

        public static bool HasPending(ItemStack stack)
        {
            return PendingCount(stack) > 0;
        }

        /// <summary>面板打开时显示的分区：有尚未锻打的记录就显示最后一份计划中的形状，否则显示已生效的。</summary>
        public static List<WeaponSections.Sec> PanelSections(ItemStack stack)
        {
            List<WeaponSections.Sec[]> queue = LoadQueue(stack);
            if (queue.Count > 0) return ToList(queue[queue.Count - 1]);
            return WeaponSections.Load(stack);
        }

        /// <summary>在队尾记下这一次选区弯折。</summary>
        public static void Record(ItemStack stack, IList<WeaponSections.Sec> sections)
        {
            if (stack?.Attributes == null || sections == null || sections.Count == 0) return;
            List<WeaponSections.Sec[]> queue = LoadQueue(stack);
            queue.Add(SnapshotOf(sections));
            // 新记录从零开始数锤：绝不能继承上一段弯折已经敲过的下数，
            // 否则刚记完一放上砧第一锤就直接生效（表现就是"没锻打也弯了"）
            stack.Attributes.SetInt(HitsAttr, 0);
            SaveQueue(stack, queue);
        }

        /// <summary>把面板一次提交里包含的多段选区弯折按顺序全部排进队尾。</summary>
        public static void RecordMany(ItemStack stack, IList<WeaponSections.Sec[]> snapshots)
        {
            if (stack?.Attributes == null || snapshots == null || snapshots.Count == 0) return;
            List<WeaponSections.Sec[]> queue = LoadQueue(stack);
            int before = queue.Count;
            for (int i = 0; i < snapshots.Count; i++)
            {
                if (snapshots[i] == null || snapshots[i].Length == 0) continue;
                queue.Add(ToList(snapshots[i]).ToArray());
            }
            if (queue.Count == before) return;
            // 同上：新排进来的弯折要从零开始锤
            stack.Attributes.SetInt(HitsAttr, 0);
            SaveQueue(stack, queue);
        }

        public static void ClearPending(ItemStack stack)
        {
            if (stack?.Attributes == null) return;
            stack.Attributes.RemoveAttribute(QueueAttr);
            stack.Attributes.RemoveAttribute(HitsAttr);
        }

        /// <summary>
        /// 武器砧上选中「弯折」配方时的锤击入口：只处理待锻打的弯折队列，
        /// 没有待锻打记录时提示玩家并吃掉这一锤，不会落到普通锻打或敲薄上。
        /// </summary>
        public static bool StrikeInBendMode(BlockEntityAnvil be)
        {
            if (be == null) return false;
            if (be.Api?.Side != EnumAppSide.Server) return false;

            ItemStack ws = be.WorkItemStack;
            if (ws?.Attributes == null) return false;

            if (LoadQueue(ws).Count == 0)
            {
                ForgeDemo.Tell(CurrentStriker, Loc.L("err-bend-no-queue"));
                return true;
            }
            return Strike(be);
        }

        /// <summary>
        /// 武器砧上锤击一次：有待锻打弯折就推进当前段，满 N 下后把队首快照写成正式分区。
        /// 返回 true 表示这一下由弯折逻辑接管（不管有没有敲满，都不再同时走敲薄）。
        /// </summary>
        public static bool Strike(BlockEntityAnvil be)
        {
            if (be == null) return false;
            if (be.Api?.Side != EnumAppSide.Server) return false;

            ItemStack ws = be.WorkItemStack;
            if (ws?.Attributes == null) return false;

            List<WeaponSections.Sec[]> queue = LoadQueue(ws);
            if (queue.Count == 0) return false;

            IPlayer player = CurrentStriker;
            float temp = ws.Collectible != null ? ws.Collectible.GetTemperature(be.Api.World, ws) : 0f;
            float workable = ws.Collectible?.Attributes?["workableTemperature"].AsFloat(ForgeDemo.WorkableTemp) ?? ForgeDemo.WorkableTemp;
            if (temp < workable)
            {
                ForgeDemo.Tell(player, Loc.L("err-bend-cold", temp, workable));
                return true;
            }

            int need = HitsPerBend;
            int hits = ws.Attributes.GetInt(HitsAttr, 0) + 1;
            if (hits >= need)
            {
                WeaponSections.Sec[] next = queue[0];
                queue.RemoveAt(0);
                WeaponSections.Save(ws, ToList(next));
                SaveQueue(ws, queue);
                if (queue.Count > 0) ws.Attributes.SetInt(HitsAttr, 0);
                WeaponMeshBuilder.BumpGeometryRevision(ws);
                ForgeDemo.Tell(player, Loc.L("msg-bend-forged", queue.Count));
                be.Api.Logger.Notification("[freeforge] 弯折已锻打生效（剩余 {0} 段）：{1}",
                    queue.Count, ws.Collectible?.Code);
            }
            else
            {
                ws.Attributes.SetInt(HitsAttr, hits);
                ForgeDemo.Tell(player, Loc.L("msg-bend-hit", hits, need, queue.Count));
            }
            return true;
        }
    }
}