using System;

namespace Freeforge
{
    /// <summary>从体素量出来的几何量，三条公式的输入。</summary>
    public struct WeaponShape
    {
        /// <summary>沿长度轴的实心跨度（含中间空洞），单位：体素（1 体素 = 1/16 格）。</summary>
        public int LengthVoxels;

        /// <summary>实心体素总数。0 以外都算料（1 整格 / 2 剑刃 / 3 平滑倒角）。</summary>
        public float SolidVoxels;

        public int WidthVoxels;
        public int ThicknessVoxels;
    }

    /// <summary>
    /// 武器数值的三条公式。
    /// 设计前提：范围只由几何决定，材质只影响伤害与攻速。
    /// 所有输出都做了夹取，极端形状不会爆表，也不会出现负数。
    /// </summary>
    public static class WeaponFormulas
    {
        private static float Clamp(float v, float min, float max)
        {
            return v < min ? min : (v > max ? max : v);
        }

        /// <summary>
        /// 攻击范围（单位：格）。
        /// 线性：基础值 + 长度 × 每体素系数。
        /// 注意签名里没有材质参数——范围是几何的可达距离，换铜换钢一样远。
        /// </summary>
        public static float AttackRange(int lengthVoxels)
        {
            RangeBalance c = WeaponBalance.Cfg.range;
            float v = c.baseRange + c.perLengthVoxel * (lengthVoxels < 0 ? 0 : lengthVoxels);
            return Clamp(v, c.min, c.max);
        }

        /// <summary>
        /// 基础伤害。
        /// 材质倍率 × 体积曲线：体积相对基准的比值取 volumeExponent 次幂。
        /// floor 是下限兜底，避免小刀伤害趋近于 0。
        /// solidVoxels 用 float：精修接进来以后是"1/64 掩码加权计数 / 64"的精确体积，
        /// 不再是整数格数，这里提前留好口子。
        /// </summary>
        public static float BaseDamage(string metal, float solidVoxels)
        {
            WeaponBalanceConfig cfg = WeaponBalance.Cfg;
            DamageBalance c = cfg.damage;
            MetalBalance m = WeaponBalance.MetalOf(metal);

            float refV = cfg.reference.solidVoxels <= 0 ? 1f : cfg.reference.solidVoxels;
            float ratio = (solidVoxels < 0f ? 0f : solidVoxels) / refV;

            float shape = c.floor + (1f - c.floor) * (float)Math.Pow(ratio, c.volumeExponent);

            return Clamp(c.baseDamage * m.damage * shape, c.min, c.max);
        }

        /// <summary>
        /// 攻击速度倍率，1.0 = 原版节奏（注意是倍率，乘在原动画速度上）。
        /// 长度和体积各罚一项，都写成"基准 / 实际"的正比值再取幂：
        /// 这样越长越重值越小，且永远不会出现负数或负数次幂。
        /// 基准优先取 speed.lengthRef / speed.volumeRef，为 0 时回退到顶层 reference。
        /// </summary>
        public static float AttackSpeedMul(string metal, float solidVoxels, int lengthVoxels)
        {
            WeaponBalanceConfig cfg = WeaponBalance.Cfg;
            SpeedBalance c = cfg.speed;
            MetalBalance m = WeaponBalance.MetalOf(metal);

            float refL = c.lengthRef > 0f ? c.lengthRef
                : (cfg.reference.lengthVoxels <= 0 ? 1f : cfg.reference.lengthVoxels);
            float refV = c.volumeRef > 0f ? c.volumeRef
                : (cfg.reference.solidVoxels <= 0 ? 1f : cfg.reference.solidVoxels);

            float lenPen = (float)Math.Pow(refL / (lengthVoxels <= 0 ? 1 : lengthVoxels), c.lengthExponent);
            float massPen = (float)Math.Pow(refV / (solidVoxels <= 0f ? 1f : solidVoxels), c.volumeExponent);

            // max <= 0 表示不封顶：体素越少挥得越快，由伤害低来平衡
            float v = c.baseSpeed * m.speed * lenPen * massPen;
            if (v < c.min) v = c.min;
            if (c.max > 0f && v > c.max) v = c.max;
            return v;
        }

        /// <summary>
        /// 最终喂给动画的播放倍率 = 攻速倍率 × 全局增益。
        /// 全局增益用来整体调快调慢，不改公式；这里不再二次夹取，
        /// 这样把 animationGlobal 调到 1.2 时，整体节奏是真的整体变快。
        /// </summary>
        public static float AnimationSpeed(string metal, float solidVoxels, int lengthVoxels)
        {
            SpeedBalance c = WeaponBalance.Cfg.speed;
            return AttackSpeedMul(metal, solidVoxels, lengthVoxels) * c.animationGlobal;
        }

        /// <summary>
        /// 从体素量出公式要用的几何量。
        /// 长度轴判定与 ItemForgedWeapon.BuildMesh 保持一致（x / z 谁跨度大用谁），
        /// 否则短刀会被当成 32 格长。
        /// </summary>
        public static WeaponShape Measure(byte[,,] voxels)
        {
            WeaponShape r = new WeaponShape();
            if (voxels == null) return r;

            int sx = voxels.GetLength(0), sy = voxels.GetLength(1), sz = voxels.GetLength(2);
            int minX = sx, maxX = -1, minY = sy, maxY = -1, minZ = sz, maxZ = -1;
            int count = 0;

            for (int x = 0; x < sx; x++)
            for (int y = 0; y < sy; y++)
            for (int z = 0; z < sz; z++)
            {
                if (voxels[x, y, z] == 0) continue;

                count++;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
                if (z < minZ) minZ = z;
                if (z > maxZ) maxZ = z;
            }

            if (count == 0) return r;

            r.SolidVoxels = count;

            bool lengthZ = (maxZ - minZ) >= (maxX - minX);
            r.LengthVoxels = lengthZ ? maxZ - minZ + 1 : maxX - minX + 1;
            r.WidthVoxels = lengthZ ? maxX - minX + 1 : maxZ - minZ + 1;
            r.ThicknessVoxels = maxY - minY + 1;

            return r;
        }
    }
}
