/// <summary>一段的刚体变换（旋转 + 平移）：把该段的格子转到最终姿态。</summary>

using System;

namespace Freeforge;

public struct SecXform
{
	public float C;

	public float S;

	public float Tx;

	public float Tz;

	public static SecXform Ident => new SecXform
	{
		C = 1f,
		S = 0f,
		Tx = 0f,
		Tz = 0f
	};

	public bool IsIdent
	{
		get
		{
			if (Math.Abs(C - 1f) < 1E-05f && Math.Abs(S) < 1E-05f && Math.Abs(Tx) < 0.0001f)
			{
				return Math.Abs(Tz) < 0.0001f;
			}
			return false;
		}
	}

	public void Apply(float x, float z, out float ox, out float oz)
	{
		ox = C * x - S * z + Tx;
		oz = S * x + C * z + Tz;
	}

	public void Vec(float x, float z, out float ox, out float oz)
	{
		ox = C * x - S * z;
		oz = S * x + C * z;
	}

	public void InvVec(float x, float z, out float ox, out float oz)
	{
		ox = C * x + S * z;
		oz = (0f - S) * x + C * z;
	}

	public void Inv(float x, float z, out float ox, out float oz)
	{
		float num = x - Tx;
		float num2 = z - Tz;
		ox = C * num + S * num2;
		oz = (0f - S) * num + C * num2;
	}

	public SecXform Scaled(float k)
	{
		return new SecXform
		{
			C = C,
			S = S,
			Tx = Tx * k,
			Tz = Tz * k
		};
	}

	public SecXform Inverse()
	{
		return new SecXform
		{
			C = C,
			S = 0f - S,
			Tx = 0f - (C * Tx + S * Tz),
			Tz = S * Tx - C * Tz
		};
	}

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

	public static SecXform Of(WeaponSections.Sec s)
	{
		if (s == null)
		{
			return Ident;
		}
		float num = s.Angle * (float)Math.PI / 180f;
		float num2 = (float)Math.Cos(num);
		float num3 = (float)Math.Sin(num);
		float pivotX = s.PivotX;
		float pivotZ = s.PivotZ;
		return new SecXform
		{
			C = num2,
			S = num3,
			Tx = pivotX - (num2 * pivotX - num3 * pivotZ) + s.OffX,
			Tz = pivotZ - (num3 * pivotX + num2 * pivotZ) + s.OffZ
		};
	}
}
