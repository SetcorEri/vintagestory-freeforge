using System;

namespace Freeforge;

public static class WeaponFormulas
{
	private static float Clamp(float v, float min, float max)
	{
		if (!(v < min))
		{
			if (!(v > max))
			{
				return v;
			}
			return max;
		}
		return min;
	}

	/// <summary>
	/// 攻击范围（单位：格）。
	/// 线性：基础值 + 长度 × 每体素系数。
	/// 注意签名里没有材质参数——范围是几何的可达距离，换铜换钢一样远。
	/// </summary>
	public static float AttackRange(int lengthVoxels)
	{
		RangeBalance range = WeaponBalance.Cfg.range;
		return Clamp(range.baseRange + range.perLengthVoxel * (float)((lengthVoxels >= 0) ? lengthVoxels : 0), range.min, range.max);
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
		DamageBalance damage = cfg.damage;
		MetalBalance metalBalance = WeaponBalance.MetalOf(metal);
		float num = ((cfg.reference.solidVoxels <= 0) ? 1f : ((float)cfg.reference.solidVoxels));
		float num2 = ((solidVoxels < 0f) ? 0f : solidVoxels) / num;
		float num3 = damage.floor + (1f - damage.floor) * (float)Math.Pow(num2, damage.volumeExponent);
		return Clamp(damage.baseDamage * metalBalance.damage * num3, damage.min, damage.max);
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
		SpeedBalance speed = cfg.speed;
		MetalBalance metalBalance = WeaponBalance.MetalOf(metal);
		float num;
		if (speed.lengthRef > 0f)
		{
			num = speed.lengthRef;
		}
		else
		{
			num = ((cfg.reference.lengthVoxels <= 0) ? 1f : ((float)cfg.reference.lengthVoxels));
		}
		float num2;
		if (speed.volumeRef > 0f)
		{
			num2 = speed.volumeRef;
		}
		else
		{
			num2 = ((cfg.reference.solidVoxels <= 0) ? 1f : ((float)cfg.reference.solidVoxels));
		}
		float num3 = (float)Math.Pow(num / (float)((lengthVoxels <= 0) ? 1 : lengthVoxels), speed.lengthExponent);
		float num4 = (float)Math.Pow(num2 / ((solidVoxels <= 0f) ? 1f : solidVoxels), speed.volumeExponent);
		float num5 = speed.baseSpeed * metalBalance.speed * num3 * num4;
		if (num5 < speed.min)
		{
			num5 = speed.min;
		}
		if (speed.max > 0f && num5 > speed.max)
		{
			num5 = speed.max;
		}
		return num5;
	}

	/// <summary>
	/// 最终喂给动画的播放倍率 = 攻速倍率 × 全局增益。
	/// 全局增益用来整体调快调慢，不改公式；这里不再二次夹取，
	/// 这样把 animationGlobal 调到 1.2 时，整体节奏是真的整体变快。
	/// </summary>
	public static float AnimationSpeed(string metal, float solidVoxels, int lengthVoxels)
	{
		SpeedBalance speed = WeaponBalance.Cfg.speed;
		return AttackSpeedMul(metal, solidVoxels, lengthVoxels) * speed.animationGlobal;
	}

	/// <summary>
	/// 从体素量出公式要用的几何量。
	/// 长度轴判定与 ItemForgedWeapon.BuildMesh 保持一致（x / z 谁跨度大用谁），
	/// 否则短刀会被当成 32 格长。
	/// </summary>
	public static WeaponShape Measure(byte[,,] voxels)
	{
		WeaponShape result = default;
		if (voxels == null)
		{
			return result;
		}
		int length = voxels.GetLength(0);
		int length2 = voxels.GetLength(1);
		int length3 = voxels.GetLength(2);
		int num = length;
		int num2 = -1;
		int num3 = length2;
		int num4 = -1;
		int num5 = length3;
		int num6 = -1;
		int num7 = 0;
		for (int i = 0; i < length; i++)
		{
			for (int j = 0; j < length2; j++)
			{
				for (int k = 0; k < length3; k++)
				{
					if (voxels[i, j, k] != 0)
					{
						num7++;
						if (i < num)
						{
							num = i;
						}
						if (i > num2)
						{
							num2 = i;
						}
						if (j < num3)
						{
							num3 = j;
						}
						if (j > num4)
						{
							num4 = j;
						}
						if (k < num5)
						{
							num5 = k;
						}
						if (k > num6)
						{
							num6 = k;
						}
					}
				}
			}
		}
		if (num7 == 0)
		{
			return result;
		}
		result.SolidVoxels = num7;
		bool flag = num6 - num5 >= num2 - num;
		result.LengthVoxels = (flag ? (num6 - num5 + 1) : (num2 - num + 1));
		result.WidthVoxels = (flag ? (num2 - num + 1) : (num6 - num5 + 1));
		result.ThicknessVoxels = num4 - num3 + 1;
		return result;
	}
}
