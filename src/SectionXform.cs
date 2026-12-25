using System;
using System.Collections.Generic;

namespace Freeforge
{
    /// <summary>
    /// 分区变换：p' = R·p + t。
    /// 平面（俯视 XZ）那套 C/S 字段照旧保留（精修面板、箭头、法线都用它），
    /// 另外带一份 3x3 旋转矩阵 + Ty，用来支持钢桩砧"往地面方向（-Y）折"的分区：
    /// 往下折是绕沿宽度 Z 的轴在 XY 平面里转，单靠平面 C/S 表达不了。
    /// 平面分区的 3D 矩阵就是把它嵌进 y 不变的矩阵里，结果与旧版完全一致。
    /// </summary>
    public struct SecXform
    {
        // ---- 旧版平面字段（x,z 平面的旋转+平移；不含向下折时与旧版逐位一致）----
        public float C, S, Tx, Tz;

        // ---- 3D 扩展：完整旋转矩阵（行主序）+ Y 平移 ----
        public float Ty;
        public float M00, M01, M02, M10, M11, M12, M20, M21, M22;

        public static SecXform Ident
        {
            get
            {
                return new SecXform
                {
                    C = 1f, S = 0f, Tx = 0f, Tz = 0f, Ty = 0f,
                    M00 = 1f, M01 = 0f, M02 = 0f,
                    M10 = 0f, M11 = 1f, M12 = 0f,
                    M20 = 0f, M21 = 0f, M22 = 1f
                };
            }
        }

        public bool IsIdent
        {
            get
            {
                return Math.Abs(C - 1f) < 1e-5f && Math.Abs(S) < 1e-5f
                    && Math.Abs(Tx) < 1e-4f && Math.Abs(Tz) < 1e-4f && Math.Abs(Ty) < 1e-4f
                    && Math.Abs(M00 - 1f) < 1e-5f && Math.Abs(M01) < 1e-5f && Math.Abs(M02) < 1e-5f
                    && Math.Abs(M10) < 1e-5f && Math.Abs(M11 - 1f) < 1e-5f && Math.Abs(M12) < 1e-5f
                    && Math.Abs(M20) < 1e-5f && Math.Abs(M21) < 1e-5f && Math.Abs(M22 - 1f) < 1e-5f;
            }
        }

        // ---- 平面接口（旧版原样）----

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

        // ---- 3D 接口（几何出网格用，xy 一起转）----

        /// <summary>3D 点变换：p' = R·p + t。</summary>
        public void Apply3(float x, float y, float z, out float ox, out float oy, out float oz)
        {
            ox = M00 * x + M01 * y + M02 * z + Tx;
            oy = M10 * x + M11 * y + M12 * z + Ty;
            oz = M20 * x + M21 * y + M22 * z + Tz;
        }

        /// <summary>只转方向（法线用）。</summary>
        public void Vec3(float x, float y, float z, out float ox, out float oy, out float oz)
        {
            ox = M00 * x + M01 * y + M02 * z;
            oy = M10 * x + M11 * y + M12 * z;
            oz = M20 * x + M21 * y + M22 * z;
        }

        /// <summary>反解 3D 点（转置即逆旋转）。</summary>
        public void Inv3(float x, float y, float z, out float ox, out float oy, out float oz)
        {
            float dx = x - Tx, dy = y - Ty, dz = z - Tz;
            ox = M00 * dx + M10 * dy + M20 * dz;
            oy = M01 * dx + M11 * dy + M21 * dz;
            oz = M02 * dx + M12 * dy + M22 * dz;
        }

        /// <summary>把平移按比例缩放（模型单位 ↔ 方块单位换算用）。</summary>
        public SecXform Scaled(float k)
        {
            return new SecXform
            {
                C = C, S = S,
                Tx = Tx * k, Tz = Tz * k, Ty = Ty * k,
                M00 = M00, M01 = M01, M02 = M02,
                M10 = M10, M11 = M11, M12 = M12,
                M20 = M20, M21 = M21, M22 = M22
            };
        }

        /// <summary>反变换：旋转部分转置，平移部分 -R^T·t。</summary>
        public SecXform Inverse()
        {
            return new SecXform
            {
                C = C, S = -S,
                Tx = -(M00 * Tx + M10 * Ty + M20 * Tz),
                Ty = -(M01 * Tx + M11 * Ty + M21 * Tz),
                Tz = -(M02 * Tx + M12 * Ty + M22 * Tz),
                M00 = M00, M01 = M10, M02 = M20,
                M10 = M01, M11 = M11, M12 = M21,
                M20 = M02, M21 = M12, M22 = M22
            };
        }

        /// <summary>outer ∘ inner：先 inner 再 outer。</summary>
        public static SecXform Compose(SecXform outer, SecXform inner)
        {
            return new SecXform
            {
                // 平面字段单独按 2D 旋转复合：向下折分区平面部分恒为恒等，不会影响精修面板
                C = outer.C * inner.C - outer.S * inner.S,
                S = outer.S * inner.C + outer.C * inner.S,
                Tx = outer.M00 * inner.Tx + outer.M01 * inner.Ty + outer.M02 * inner.Tz + outer.Tx,
                Ty = outer.M10 * inner.Tx + outer.M11 * inner.Ty + outer.M12 * inner.Tz + outer.Ty,
                Tz = outer.M20 * inner.Tx + outer.M21 * inner.Ty + outer.M22 * inner.Tz + outer.Tz,
                M00 = outer.M00 * inner.M00 + outer.M01 * inner.M10 + outer.M02 * inner.M20,
                M01 = outer.M00 * inner.M01 + outer.M01 * inner.M11 + outer.M02 * inner.M21,
                M02 = outer.M00 * inner.M02 + outer.M01 * inner.M12 + outer.M02 * inner.M22,
                M10 = outer.M10 * inner.M00 + outer.M11 * inner.M10 + outer.M12 * inner.M20,
                M11 = outer.M10 * inner.M01 + outer.M11 * inner.M11 + outer.M12 * inner.M21,
                M12 = outer.M10 * inner.M02 + outer.M11 * inner.M12 + outer.M12 * inner.M22,
                M20 = outer.M20 * inner.M00 + outer.M21 * inner.M10 + outer.M22 * inner.M20,
                M21 = outer.M20 * inner.M01 + outer.M21 * inner.M11 + outer.M22 * inner.M21,
                M22 = outer.M20 * inner.M02 + outer.M21 * inner.M12 + outer.M22 * inner.M22
            };
        }

        /// <summary>
        /// 单块分区的变换：
        ///   Angle  = 绕竖轴（俯视 XZ）在 (PivotX, PivotZ) 转；
        ///   Down   = 绕宽度轴（沿 Z）在 (PivotX, PivotY) 往地面（-Y）转，负角度即往下折；
        ///   Side   = 绕厚度轴（沿 Y）在 (PivotX, PivotZ) 转，用于工件侧立时仍往地面弯折。
        /// 再叠整体位移 OffX/OffZ。Angle 与 Side 同轴，合并成一个 Ry 一起转。
        /// </summary>
        public static SecXform Of(WeaponSections.Sec s)
        {
            if (s == null) return Ident;

            float a = (s.Angle + s.Side) * (float)Math.PI / 180f;
            float ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
            float d = s.Down * (float)Math.PI / 180f;
            float cd = (float)Math.Cos(d), sd = (float)Math.Sin(d);

            // 俯视旋转 Ry：x' = ca*x - sa*z, z' = sa*x + ca*z（和旧版 C/S 公式一致）
            // 下折旋转 Rz：x' = cd*x - sd*y, y' = sd*x + cd*y
            // 合成 R = Ry · Rz（两者只会单独出现；同时有值时先下折再俯视转）
            float m00 = ca * cd, m01 = -ca * sd, m02 = -sa;
            float m10 = sd, m11 = cd, m12 = 0f;
            float m20 = sa * cd, m21 = -sa * sd, m22 = ca;

            float px = s.PivotX, py = s.PivotY, pz = s.PivotZ;
            float tx = px - (m00 * px + m01 * py + m02 * pz) + s.OffX;
            float ty = py - (m10 * px + m11 * py + m12 * pz);
            float tz = pz - (m20 * px + m21 * py + m22 * pz) + s.OffZ;

            return new SecXform
            {
                // 平面字段只反映 Angle 部分（和旧版公式逐位一致）
                C = ca, S = sa,
                Tx = px - (ca * px - sa * pz) + s.OffX,
                Tz = pz - (sa * px + ca * pz) + s.OffZ,
                Ty = ty,
                M00 = m00, M01 = m01, M02 = m02,
                M10 = m10, M11 = m11, M12 = m12,
                M20 = m20, M21 = m21, M22 = m22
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