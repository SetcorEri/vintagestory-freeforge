using System;
using System.Collections.Generic;
using Vintagestory.API.Common;

namespace Freeforge
{
    /// <summary>
    /// 钢桩砧的"往地面方向弯折"：不再另起一套几何/渲染数据，
    /// 直接往旧的 WeaponSections（ffSections）里加"下折分区"——
    /// X 从折线一直盖到刀尖、覆盖全宽，Down 存下折角度（正 = 往模型 +Y、负 = 往模型 -Y，方向随锤击时朝向换算成朝世界地面）。
    /// 渲染沿用旧的分区框架（SecTree + 几何顶点处的分区矩阵变换，见 WeaponGeometry），
    /// 这里只负责在锤击时维护这些分区记录：每 3 下折 5°。
    /// </summary>
    public static class StakeBend
    {
        public const int HitsPerBend = 3;
        public const float DegPerBend = 5f;

        public static bool IsVertSec(WeaponSections.Sec s)
        {
            if (s == null) return false;
            return Math.Abs(s.Angle) < 0.01f && Math.Abs(s.OffX) < 0.01f && Math.Abs(s.OffZ) < 0.01f
                && (Math.Abs(s.Down) > 0.01f || Math.Abs(s.Side) > 0.01f || s.Hits > 0);
        }

        /// <summary>
        /// 在 creaseVox 处敲一下：第 3 下把这一折的角度再往下加 5°。
        /// downSign/sideSign 由当前工件摆放朝向换算（StakeAnvil.BendSigns）：
        /// 平放/翻面走 downSign（绕本地 Z，往模型 ±Y 折），侧立走 sideSign（绕本地 Y，往模型 ±Z 折），
        /// 两者都指向世界地面方向。折线位置按 1/4 体素对齐；返回 true 表示这次真的折了（网格需要重建）。
        /// </summary>
        public static bool Strike(ItemStack stack, int lenVox, int widVox, float creaseVox, int downSign, int sideSign,
            out bool bent, out float bendDeg, out int hitsNow)
        {
            bent = false;
            bendDeg = 0f;
            hitsNow = 0;
            if (stack?.Attributes == null || lenVox <= 0 || widVox <= 0) return false;

            int lenSub = lenVox * 4;
            int widSub = widVox * 4;
            float creaseSub = (float)Math.Round(creaseVox * 4f);
            if (creaseSub < 4f) creaseSub = 4f;
            if (creaseSub > lenSub - 4f) creaseSub = lenSub - 4f;
            if (creaseSub <= 0f) return false;

            List<WeaponSections.Sec> all = WeaponSections.Load(stack);
            var others = new List<WeaponSections.Sec>();
            var verts = new List<WeaponSections.Sec>();
            for (int i = 0; i < all.Count; i++)
            {
                WeaponSections.Sec s = all[i];
                if (s == null) continue;
                if (IsVertSec(s)) verts.Add(s);
                else others.Add(s);
            }

            WeaponSections.Sec hit = null;
            for (int i = 0; i < verts.Count; i++)
            {
                if (Math.Abs(verts[i].X0 - creaseSub) < 0.5f) { hit = verts[i]; break; }
            }
            if (hit == null)
            {
                hit = new WeaponSections.Sec
                {
                    X0 = (int)creaseSub,
                    X1 = lenSub,
                    Z0 = 0,
                    Z1 = widSub,
                    Angle = 0f,
                    OffX = 0f,
                    OffZ = 0f,
                    Down = 0f,
                    Side = 0f,
                    Hits = 0,
                    Parent = -1
                };
                verts.Add(hit);
            }

            hit.Hits++;
            if (hit.Hits >= HitsPerBend)
            {
                hit.Hits = 0;
                if (sideSign != 0) hit.Side += sideSign * DegPerBend;
                else if (downSign != 0) hit.Down += downSign * DegPerBend;
                else hit.Down -= DegPerBend;
                bent = true;
            }
            bendDeg = Math.Max(Math.Abs(hit.Down), Math.Abs(hit.Side));
            hitsNow = hit.Hits;

            // 所有下折分区统一覆盖全宽、从各自折线一直盖到刀尖
            for (int i = 0; i < verts.Count; i++)
            {
                verts[i].X1 = lenSub;
                verts[i].Z0 = 0;
                verts[i].Z1 = widSub;
                verts[i].Angle = 0f;
                verts[i].OffX = 0f;
                verts[i].OffZ = 0f;
            }
            verts.Sort((a, b) => a.X0.CompareTo(b.X0));

            // 重建列表：旧的其它分区（精修面板的平面分区）原样留在前面，
            // 下折分区按折线从料根到刀尖排好，每一折挂在上一折下面（父子链 = 外层先转再套内层）
            var result = new List<WeaponSections.Sec>(others.Count + verts.Count);
            var oldToNew = new Dictionary<WeaponSections.Sec, int>();
            for (int i = 0; i < others.Count; i++)
            {
                WeaponSections.Sec s = others[i];
                oldToNew[s] = result.Count;
                result.Add(s);
            }
            for (int i = 0; i < others.Count; i++)
            {
                WeaponSections.Sec s = others[i];
                if (s.Parent >= 0 && s.Parent < all.Count && all[s.Parent] != null
                    && oldToNew.TryGetValue(all[s.Parent], out int np))
                    s.Parent = np;
                else if (s.Parent >= 0)
                    s.Parent = -1;
            }
            int prevIdx = -1;
            for (int i = 0; i < verts.Count; i++)
            {
                verts[i].Parent = prevIdx;
                prevIdx = result.Count;
                result.Add(verts[i]);
            }

            WeaponSections.Save(stack, result);
            return true;
        }

        /// <summary>当前最大弯折角度（绝对值，度，Down 与 Side 取较大），给提示/调试用。</summary>
        public static float MaxDownDeg(ItemStack stack)
        {
            List<WeaponSections.Sec> all = WeaponSections.Load(stack);
            float m = 0f;
            for (int i = 0; i < all.Count; i++)
            {
                if (!IsVertSec(all[i])) continue;
                if (Math.Abs(all[i].Down) > m) m = Math.Abs(all[i].Down);
                if (Math.Abs(all[i].Side) > m) m = Math.Abs(all[i].Side);
            }
            return m;
        }
    }
}