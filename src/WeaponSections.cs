using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace Freeforge
{
    /// <summary>
    /// 分区形变：玩家在精修界面里框出一块（沿长度的一段，覆盖整个厚度），
    /// 然后拖动它旋转。每块都是刚体旋转，块内保持笔直、块与块之间允许轻微台阶和重叠，
    /// 这样"用几段直料拼出弧线"才成立，也才像原版镰刀那种手绘体素轮廓。
    /// 坐标全部是 1/64 子格下标（和精修掩码同一套），绕该块左端、宽的中间转。
    /// </summary>
    public static class WeaponSections
    {
        public const string Attr = "ffSections";
        /// <summary>新版分区数据带有整体位移，写这个标记区分 5 列（旧）和 7 列（新）。</summary>
        public const string AttrVer = "ffSecVer";

        public sealed class Sec
        {
            public int X0, X1, Z0, Z1;
            public float Angle;      // 度，正 = 逆时针（在俯视图里）

            /// <summary>
            /// 这一块整体挪多远（子格单位，和 X0 同域，在父层坐标里算）。
            /// 先绕转轴旋转，再加上这个位移——所以挪动的是块里的料，不是只挪框。
            /// </summary>
            public float OffX, OffZ;

            /// <summary>框在哪一层里：-1 = 直接在原始模型上，否则是父分区的下标。</summary>
            public int Parent = -1;

            /// <summary>
            /// 往地面方向（模型 -Y，厚度方向）折的角度（度，负 = 往下折）。
            /// 绕 (PivotX, PivotY) 这条沿宽度 Z 的轴转，跟着同一套分区层级一起生效：
            /// 钢桩砧的弯折就是往 ffSections 里加这种 X 从折线一直盖到刀尖的分区。
            /// 只覆盖工件平放/翻面（本地 Y 竖直）时的往地面弯折。
            /// </summary>
            public float Down;

            /// <summary>
            /// 侧向（模型 Z 方向，宽度方向）折的角度（度）。绕本地 Y 轴（沿厚度）在 (PivotX, PivotZ) 转，
            /// 正 = 往模型 +Z 偏。用于工件侧立（宽度朝上/下，本地 Z 竖直）时仍然往世界地面弯折：
            /// 平放时 Down 覆盖不了这种姿态，换成绕厚度轴转。
            /// </summary>
            public float Side;

            /// <summary>钢桩砧锤击累计次数（每 3 下折 5°），跟着分区一起存。</summary>
            public int Hits;

            public float PivotX => X0;
            public float PivotZ => (Z0 + Z1) * 0.5f;
            /// <summary>往下折的转轴高度：模型底面（铁砧/桩砧接触面，y 子格 0 = 方块坐标 0.625）。</summary>
            public float PivotY => 0f;

            public bool Contains(float x, float z) => x >= X0 && x <= X1 && z >= Z0 && z <= Z1;

            /// <summary>块内局部点 → 世界点（先旋转，再平移）。</summary>
            public void ToWorld(float x, float z, out float wx, out float wz)
            {
                if (Math.Abs(Angle) > 0.01f)
                {
                    float rad = Angle * (float)Math.PI / 180f;
                    float ca = (float)Math.Cos(rad), sa = (float)Math.Sin(rad);
                    float dx = x - PivotX, dz = z - PivotZ;
                    wx = PivotX + dx * ca - dz * sa;
                    wz = PivotZ + dx * sa + dz * ca;
                }
                else
                {
                    wx = x;
                    wz = z;
                }
                wx += OffX;
                wz += OffZ;
            }

            /// <summary>世界点 → 块内局部点（反过来：先减平移，再反旋转）。</summary>
            public void ToLocal(float x, float z, out float lx, out float lz)
            {
                x -= OffX;
                z -= OffZ;
                if (Math.Abs(Angle) > 0.01f)
                {
                    float rad = -Angle * (float)Math.PI / 180f;
                    float ca = (float)Math.Cos(rad), sa = (float)Math.Sin(rad);
                    float dx = x - PivotX, dz = z - PivotZ;
                    lx = PivotX + dx * ca - dz * sa;
                    lz = PivotZ + dx * sa + dz * ca;
                }
                else
                {
                    lx = x;
                    lz = z;
                }
            }
        }

        public static List<Sec> Load(ItemStack stack)
        {
            var res = new List<Sec>();
            if (stack?.Attributes == null) return res;

            float[] raw = (stack.Attributes[Attr] as FloatArrayAttribute)?.value;
            if (raw == null) return res;

            int ver = stack.Attributes.HasAttribute(AttrVer) ? stack.Attributes.GetInt(AttrVer) : 0;
            int stride;
            if (ver >= 5) stride = 11;
            else if (ver >= 4) stride = 10;
            else if (ver > 0) stride = raw.Length % 8 == 0 ? 8 : raw.Length % 7 == 0 ? 7 : 5;
            else stride = 5;
            if (raw.Length % stride != 0) stride = raw.Length % 11 == 0 ? 11 : raw.Length % 10 == 0 ? 10 : raw.Length % 8 == 0 ? 8 : raw.Length % 5 == 0 ? 5 : stride;
            for (int i = 0; i + 4 < raw.Length; i += stride)
            {
                res.Add(new Sec
                {
                    X0 = (int)Math.Round(raw[i]),
                    X1 = (int)Math.Round(raw[i + 1]),
                    Z0 = (int)Math.Round(raw[i + 2]),
                    Z1 = (int)Math.Round(raw[i + 3]),
                    Angle = raw[i + 4],
                    OffX = stride >= 7 && i + 5 < raw.Length ? raw[i + 5] : 0f,
                    OffZ = stride >= 7 && i + 6 < raw.Length ? raw[i + 6] : 0f,
                    Parent = stride >= 8 && i + 7 < raw.Length ? (int)Math.Round(raw[i + 7]) : -1,
                    Down = stride >= 10 && i + 8 < raw.Length ? raw[i + 8] : 0f,
                    Hits = stride >= 10 && i + 9 < raw.Length ? (int)Math.Round(raw[i + 9]) : 0,
                    Side = stride >= 11 && i + 10 < raw.Length ? raw[i + 10] : 0f
                });
            }
            return res;
        }

        public static void Save(ItemStack stack, List<Sec> list)
        {
            if (stack?.Attributes == null) return;
            if (list == null || list.Count == 0)
            {
                stack.Attributes.RemoveAttribute(Attr);
                stack.Attributes.RemoveAttribute(AttrVer);
                return;
            }

            var raw = new float[list.Count * 11];
            for (int i = 0; i < list.Count; i++)
            {
                Sec s = list[i];
                int o = i * 11;
                raw[o] = s.X0;
                raw[o + 1] = s.X1;
                raw[o + 2] = s.Z0;
                raw[o + 3] = s.Z1;
                raw[o + 4] = Math.Abs(s.Angle) < 0.01f ? 0f : s.Angle;
                raw[o + 5] = s.OffX;
                raw[o + 6] = s.OffZ;
                raw[o + 7] = s.Parent;
                raw[o + 8] = Math.Abs(s.Down) < 0.01f ? 0f : s.Down;
                raw[o + 9] = s.Hits;
                raw[o + 10] = Math.Abs(s.Side) < 0.01f ? 0f : s.Side;
            }
            stack.Attributes[Attr] = new FloatArrayAttribute(raw);
            stack.Attributes.SetInt(AttrVer, 5);
        }

        /// <summary>点落在哪一块里（先命中先返回）；没有就 null。</summary>
        public static Sec Hit(List<Sec> list, float x, float z)
        {
            if (list == null) return null;
            for (int i = 0; i < list.Count; i++)
                if (list[i].Contains(x, z)) return list[i];
            return null;
        }

        /// <summary>
        /// 把点的平面坐标（子格下标）按所属分区旋转一次。
        /// 返回 false 表示这个点不属于任何分区，坐标不动。
        /// </summary>
        public static bool Rotate(List<Sec> list, ref float x, ref float z)
        {
            Sec s = Hit(list, x, z);
            if (s == null || Math.Abs(s.Angle) < 0.01f) return s != null;

            float rad = s.Angle * (float)Math.PI / 180f;
            float ca = (float)Math.Cos(rad), sa = (float)Math.Sin(rad);
            float dx = x - s.PivotX, dz = z - s.PivotZ;
            x = s.PivotX + dx * ca - dz * sa;
            z = s.PivotZ + dx * sa + dz * ca;
            return true;
        }
    }
}
