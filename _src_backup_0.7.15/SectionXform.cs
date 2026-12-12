using System;
using System.Collections.Generic;

namespace Freeforge
{
    /// <summary>
    /// 平面的"旋转 + 平移"变换：p' = R(C,S)·p + t。
    /// 分区的每一层都能表示成一个这样的变换，串起来还是同一种形式，所以能一层层套下去。
    /// </summary>
    public struct SecXform
    {
        public float C, S, Tx, Tz;

        public static SecXform Ident { get { return new SecXform { C = 1f, S = 0f, Tx = 0f, Tz = 0f }; } }

        public bool IsIdent { get { return Math.Abs(C - 1f) < 1e-5f && Math.Abs(S) < 1e-5f && Math.Abs(Tx) < 1e-4f && Math.Abs(Tz) < 1e-4f; } }

        public void Apply(float x, float z, out float ox, out float oz)
        {
            ox = C * x - S * z + Tx;
            oz = S * x + C * z + Tz;
        }

        /// <summary>只转方向，不平移（给箭头方向、位移增量用）。</summary>
        public void Vec(float x, float z, out float ox, out float oz)
        {
            ox = C * x - S * z;
            oz = S * x + C * z;
        }

        /// <summary>方向的反解（只转不平移）。位移增量必须用这个，别用 Inv——Inv 会减掉平移量。</summary>
        public void InvVec(float x, float z, out float ox, out float oz)
        {
            ox = C * x + S * z;
            oz = -S * x + C * z;
        }

        /// <summary>反解：把外层的点转回去。</summary>
        public void Inv(float x, float z, out float ox, out float oz)
        {
            float dx = x - Tx, dz = z - Tz;
            ox = C * dx + S * dz;
            oz = -S * dx + C * dz;
        }

        /// <summary>把平移按比例缩放（模型单位 ↔ 方块单位换算用）。</summary>
        public SecXform Scaled(float k)
        {
            return new SecXform { C = C, S = S, Tx = Tx * k, Tz = Tz * k };
        }

        /// <summary>反变换（C,S 是纯旋转，转置即逆）。</summary>
        public SecXform Inverse()
        {
            return new SecXform
            {
                C = C,
                S = -S,
                Tx = -(C * Tx + S * Tz),
                Tz = S * Tx - C * Tz
            };
        }

        /// <summary>outer ∘ inner：先 inner 再 outer。</summary>
        public static SecXform Compose(SecXform outer, SecXform inner)
        {
            return new SecXform
            {
                C = outer.C * inner.C - outer.S * inner.S,
                S = outer.S * inner.C + outer.C * inner.S,
                Tx = outer.C * inner.Tx - outer.S * inner.Tz + outer.Tx,
                Tz = outer.S * inner.Tx + outer.C * inner.Tz + outer.Tz
            };
        }

        /// <summary>单块分区的变换：绕左端转轴旋转，再叠整体位移。</summary>
        public static SecXform Of(WeaponSections.Sec s)
        {
            if (s == null) return Ident;
            float rad = s.Angle * (float)Math.PI / 180f;
            float c = (float)Math.Cos(rad), sn = (float)Math.Sin(rad);
            float px = s.PivotX, pz = s.PivotZ;
            return new SecXform
            {
                C = c,
                S = sn,
                Tx = px - (c * px - sn * pz) + s.OffX,
                Tz = pz - (sn * px + c * pz) + s.OffZ
            };
        }
    }

    /// <summary>
    /// 分区是分层的：第 2 块可以框在"第 1 块已经转过之后"的位置上，接着转，就成了折弯。
    /// 每块存一个 Parent（-1 = 直接在原始模型上框的），这里负责把整条链算成矩阵。
    /// </summary>
    public static class SecTree
    {
        /// <summary>每一层的"从该层坐标回到模型坐标"的变换，按创建顺序算一遍。</summary>
        public static SecXform[] Spaces(IList<WeaponSections.Sec> list)
        {
            if (list == null) return new SecXform[0];
            var sp = new SecXform[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                WeaponSections.Sec s = list[i];
                if (s == null) { sp[i] = SecXform.Ident; continue; }
                SecXform parent = s.Parent >= 0 && s.Parent < i ? sp[s.Parent] : SecXform.Ident;
                // 这块的框和转角都写在"父层坐标"里：先在父层里转，再整体套上父层。
                // 顺序反了就成了"拿父层的点当模型点去转"，转轴会落在没转过的老位置。
                sp[i] = SecXform.Compose(parent, SecXform.Of(s));
            }
            return sp;
        }

        /// <summary>
        /// 这个点在"哪一层"里被最后一块框住（越靠后越深，也就是越贴用户看到的当前形状）。
        /// 返回 -1 表示没被任何分区框住。
        /// </summary>
        public static int DeepestIndex(IList<WeaponSections.Sec> list, SecXform[] sp, float x, float z)
        {
            if (list == null || sp == null) return -1;
            int best = -1;
            for (int i = 0; i < list.Count && i < sp.Length; i++)
            {
                WeaponSections.Sec s = list[i];
                if (s == null) continue;
                // 框的坐标本来就是"原始模型坐标"（画的时候已经反解过一次），
                // 这里再套一次父层变换会把归属算到别的体素上去。直接用原始坐标比。
                if (s.Contains(x, z)) best = i;
            }
            return best;
        }

        public static WeaponSections.Sec Deepest(IList<WeaponSections.Sec> list, SecXform[] sp, float x, float z)
        {
            int i = DeepestIndex(list, sp, x, z);
            return i >= 0 && i < list.Count ? list[i] : null;
        }

        /// <summary>
        /// 折缝补料：这一段是不是"子块最靠转轴那一列"（要按父层的位姿再画一遍才不开缝）。
        /// 预览和锻造管线都得用同一套，不然实物和预览会差一条缝。
        /// </summary>
        public static bool SeamBand(IList<WeaponSections.Sec> list, int di, float x)
        {
            if (list == null || di < 0 || di >= list.Count) return false;
            WeaponSections.Sec s = list[di];
            if (s == null || s.Parent < 0 || s.Parent >= list.Count || s.Parent >= di) return false;
            return x >= s.X0 && x < s.X0 + 4f;
        }

        /// <summary>这一层坐标里的点 → 模型坐标。</summary>
        public static void ToModel(IList<WeaponSections.Sec> list, SecXform[] sp, int space,
            float x, float z, out float mx, out float mz)
        {
            SecXform s = space >= 0 && sp != null && space < sp.Length ? sp[space] : SecXform.Ident;
            s.Apply(x, z, out mx, out mz);
        }

        /// <summary>模型坐标 → 这一层坐标。</summary>
        public static void FromModel(IList<WeaponSections.Sec> list, SecXform[] sp, int space,
            float x, float z, out float lx, out float lz)
        {
            SecXform s = space >= 0 && sp != null && space < sp.Length ? sp[space] : SecXform.Ident;
            s.Inv(x, z, out lx, out lz);
        }
    }
}
