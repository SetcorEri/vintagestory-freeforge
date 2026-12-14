using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Freeforge;

public static class WeaponGeometry
{
	/// <summary>打包后的体素与尺寸信息。</summary>
	public struct Packed
	{
		public bool Valid;

		public byte[,,] Voxels;

		public int Len;

		public int Wid;

		public int Thk;

		public int MinY;

		public int MaxY;

		public bool LengthZ;

		public bool GripAtMaxEnd;

		public float Size;

		public int DimX;

		public int DimY;

		public int DimZ;

		public int VoxelCount;
	}

	/// <summary>
	/// 俯视 1/64 掩码：每格表示"这一列（整条厚度）有没有料"。
	/// 0.4 的精修就是往这个掩码上删格，因此它按子格存，不按体素存。
	/// 尺寸：Len×4 × Wid×4（32×16 体素 → 128×64，约 1KB）。
	/// </summary>
	public sealed class Mask2D
	{
		public int W;

		public int H;

		public long[] Bits;

		public int Count;

		public static Mask2D FromPacked(Packed p)
		{
			Mask2D mask2D = new Mask2D
			{
				W = p.Len * 4,
				H = p.Wid * 4
			};
			mask2D.Bits = new long[mask2D.W * mask2D.H + 63 >> 6];
			for (int i = 0; i < p.Len; i++)
			{
				for (int j = 0; j < p.Wid; j++)
				{
					bool flag = false;
					for (int k = p.MinY; k <= p.MaxY; k++)
					{
						if (flag)
						{
							break;
						}
						if (k >= 0 && k < p.DimY && p.Voxels[i, k, j] != 0)
						{
							flag = true;
						}
					}
					if (!flag)
					{
						continue;
					}
					for (int l = 0; l < 4; l++)
					{
						for (int m = 0; m < 4; m++)
						{
							mask2D.Set(i * 4 + l, j * 4 + m, v: true);
						}
					}
				}
			}
			return mask2D;
		}

		public bool Get(int x, int z)
		{
			if (x < 0 || z < 0 || x >= W || z >= H)
			{
				return false;
			}
			int num = z * W + x;
			return (Bits[num >> 6] & (1L << num)) != 0;
		}

		public void Set(int x, int z, bool v)
		{
			if (x < 0 || z < 0 || x >= W || z >= H)
			{
				return;
			}
			int num = z * W + x;
			long num2 = 1L << (num & 0x3F);
			if ((Bits[num >> 6] & num2) != 0 != v)
			{
				if (v)
				{
					Bits[num >> 6] |= num2;
					Count++;
				}
				else
				{
					Bits[num >> 6] &= ~num2;
					Count--;
				}
			}
		}
	}

	/// <summary>
	/// 1/64 有符号距离场。负数 = 料内，正数 = 料外，单位是子格（1/64 格）。
	/// 采样点在子格中心，四周各留一格空样本，保证最外层的面也能被提出。
	/// </summary>
	public sealed class Field3D
	{
		public int W;

		public int H;

		public int D;

		public float[] Data;

		public float At(int i, int j, int k)
		{
			return Data[i + j * W + k * W * H];
		}

		public void MirrorZ()
		{
			for (int i = 0; i < D / 2; i++)
			{
				for (int j = 0; j < H; j++)
				{
					for (int k = 0; k < W; k++)
					{
						int num = k + j * W + i * W * H;
						int num2 = k + j * W + (D - 1 - i) * W * H;
						float num3 = Data[num];
						Data[num] = Data[num2];
						Data[num2] = num3;
					}
				}
			}
		}

		public static Field3D Build(Packed p, Mask2D mask, float[] cutDist = null, float bevelSub = 0f, float minHalfSub = 0f, float[] edgeTaper = null)
		{
			Field3D field3D = new Field3D
			{
				W = p.Len * 4 + 2,
				H = p.Thk * 4 + 2,
				D = p.Wid * 4 + 2
			};
			int num = field3D.W * field3D.H * field3D.D;
			field3D.Data = new float[num];
			float[] array = new float[num];
			int num2 = p.Len * 4;
			int num3 = p.Wid * 4;
			float[] array2 = new float[num2 * num3];
			float[] array3 = new float[num2 * num3];
			bool flag = cutDist != null && bevelSub > 0f;
			for (int i = 0; i < p.Wid; i++)
			{
				for (int j = 0; j < p.Len; j++)
				{
					int num4 = -1;
					int num5 = -1;
					for (int k = 0; k < p.DimY; k++)
					{
						if (p.Voxels[j, k, i] != 0)
						{
							if (num4 < 0)
							{
								num4 = k;
							}
							num5 = k;
						}
					}
					if (num4 < 0)
					{
						continue;
					}
					float num6 = (float)(num4 + num5 + 1 - 2 * p.MinY) * 0.5f * 4f;
					float num7 = (float)((num5 - num4 + 1) * 4) * 0.5f;
					for (int l = 0; l < 4; l++)
					{
						for (int m = 0; m < 4; m++)
						{
							int num8 = j * 4 + m;
							int num9 = i * 4 + l;
							int num10 = num8 + num9 * num2;
							array2[num10] = num6;
							array3[num10] = num7;
						}
					}
				}
			}
			for (int n = 0; n < field3D.W; n++)
			{
				for (int num11 = 0; num11 < field3D.H; num11++)
				{
					for (int num12 = 0; num12 < field3D.D; num12++)
					{
						bool flag2 = false;
						int num13 = n - 1;
						int num14 = num11 - 1;
						int num15 = num12 - 1;
						if (num13 >= 0 && num14 >= 0 && num15 >= 0 && num13 < p.Len * 4 && num15 < p.Wid * 4 && num14 < p.Thk * 4)
						{
							int num16 = num13 / 4;
							int num17 = num15 / 4;
							int num18 = p.MinY + num14 / 4;
							float num19 = array3[num13 + num15 * num2];
							if (flag && num19 > 0f)
							{
								float num20 = (float)Math.Sqrt(cutDist[num13 + num15 * num2]);
								if (num20 < bevelSub)
								{
									float num21 = (bevelSub - num20) / bevelSub;
									float num22 = ((edgeTaper != null) ? edgeTaper[num13 + num15 * num2] : 1f);
									float num23 = ((minHalfSub > num19 * 0.5f) ? (num19 * 0.5f) : minHalfSub);
									float num24 = num19 - (num19 - num23) * num21 * num22;
									if (num24 < num23)
									{
										num24 = num23;
									}
									if (num24 < num19)
									{
										num19 = num24;
									}
								}
							}
							flag2 = mask.Get(num13, num15) && Math.Abs((float)num14 + 0.5f - array2[num13 + num15 * num2]) <= num19 && num18 >= 0 && num18 < p.DimY && p.Voxels[num16, num18, num17] != 0;
						}
						int num25 = n + num11 * field3D.W + num12 * field3D.W * field3D.H;
						field3D.Data[num25] = (flag2 ? 0f : 1E+09f);
						array[num25] = (flag2 ? 1E+09f : 0f);
					}
				}
			}
			Edt3D(field3D.Data, field3D.W, field3D.H, field3D.D);
			Edt3D(array, field3D.W, field3D.H, field3D.D);
			for (int num26 = 0; num26 < num; num26++)
			{
				float num27 = field3D.Data[num26];
				float num28 = array[num26];
				field3D.Data[num26] = ((num27 > 0.0001f) ? ((float)Math.Sqrt(num27)) : (0f - (float)Math.Sqrt(num28)));
			}
			return field3D;
		}

		public static Field3D BuildAnalytic(Packed p, List<WeaponRefine.Stroke> strokes, float[] edgeTaper = null)
		{
			Field3D field3D = new Field3D
			{
				W = p.Len * 4 + 2,
				H = p.Thk * 4 + 2,
				D = p.Wid * 4 + 2
			};
			int num = field3D.W * field3D.H * field3D.D;
			field3D.Data = new float[num];
			RefineBalance refineBalance = WeaponBalance.Cfg?.refine;
			float bevel = refineBalance?.edgeBevelSub ?? 0f;
			float minHalf = refineBalance?.edgeMinHalfSub ?? 1f;
			int num2 = p.Len * 4;
			int num3 = p.Wid * 4;
			float[] array = new float[num2 * num3];
			float[] array2 = new float[num2 * num3];
			for (int i = 0; i < p.Wid; i++)
			{
				for (int j = 0; j < p.Len; j++)
				{
					int num4 = -1;
					int num5 = -1;
					for (int k = 0; k < p.DimY; k++)
					{
						if (p.Voxels[j, k, i] != 0)
						{
							if (num4 < 0)
							{
								num4 = k;
							}
							num5 = k;
						}
					}
					if (num4 < 0)
					{
						continue;
					}
					float num6 = (float)(num4 + num5 + 1 - 2 * p.MinY) * 0.5f * 4f;
					float num7 = (float)((num5 - num4 + 1) * 4) * 0.5f;
					for (int l = 0; l < 4; l++)
					{
						for (int m = 0; m < 4; m++)
						{
							int num8 = j * 4 + m + (i * 4 + l) * num2;
							array[num8] = num6;
							array2[num8] = num7;
						}
					}
				}
			}
			float[] array3 = new float[num2 * num3];
			for (int n = 0; n < num3; n++)
			{
				for (int num9 = 0; num9 < num2; num9++)
				{
					float num10 = (float)num9 + 0.5f;
					float num11 = (float)n + 0.5f;
					float num12 = float.MaxValue;
					for (int num13 = 0; num13 < strokes.Count; num13++)
					{
						float[] pts = strokes[num13].Pts;
						bool closed = strokes[num13].Closed;
						float num14 = PolyDist(pts, num10, num11, closed);
						bool flag;
						if (closed)
						{
							flag = PointInPoly(pts, num10, num11) == strokes[num13].KeepSide > 0;
						}
						else
						{
							AxisSeg(pts, out var ax, out var az, out var bx, out var bz);
							float num15 = (bx - ax) * (num11 - az) - (bz - az) * (num10 - ax);
							int num16 = ((num15 > 1E-06f) ? 1 : ((num15 < -1E-06f) ? (-1) : 0));
							flag = num16 == 0 || num16 == strokes[num13].KeepSide;
						}
						float num17 = (flag ? num14 : (0f - num14));
						if (num17 < num12)
						{
							num12 = num17;
						}
					}
					array3[n * num2 + num9] = num12;
				}
			}
			SmoothThickness(array, array2, num2, num3);
			for (int num18 = 0; num18 < field3D.D; num18++)
			{
				for (int num19 = 0; num19 < field3D.H; num19++)
				{
					for (int num20 = 0; num20 < field3D.W; num20++)
					{
						int num21 = num20 - 1;
						int num22 = num19 - 1;
						int num23 = num18 - 1;
						float num24 = -1f;
						if (num21 >= 0 && num22 >= 0 && num23 >= 0 && num21 < num2 && num23 < num3 && num22 < p.Thk * 4)
						{
							int num25 = num21 + num23 * num2;
							float num26 = array2[num25];
							if (num26 > 0f)
							{
								float num27 = array3[num25];
								num26 = EdgeHalf(num26, num27, bevel, minHalf, edgeTaper, num25, num3);
								float num28 = Math.Abs((float)num22 + 0.5f - array[num25]);
								num24 = Math.Min(num27, num26 - num28);
							}
						}
						field3D.Data[num20 + num19 * field3D.W + num18 * field3D.W * field3D.H] = num24;
					}
				}
			}
			return field3D;
		}

		public static Field3D BuildAnalyticFromMask(Packed p, Mask2D mask, List<WeaponRefine.CutRec> cuts, float[] edgeTaper = null, int pinSmooth = -1)
		{
			Field3D field3D = new Field3D
			{
				W = p.Len * 4 + 2,
				H = p.Thk * 4 + 2,
				D = p.Wid * 4 + 2
			};
			int num = field3D.W * field3D.H * field3D.D;
			field3D.Data = new float[num];
			RefineBalance refineBalance = WeaponBalance.Cfg?.refine;
			float bevel = refineBalance?.edgeBevelSub ?? 0f;
			float minHalf = refineBalance?.edgeMinHalfSub ?? 1f;
			int num2 = p.Len * 4;
			int num3 = p.Wid * 4;
			float[] array = new float[num2 * num3];
			float[] array2 = new float[num2 * num3];
			for (int i = 0; i < p.Wid; i++)
			{
				for (int j = 0; j < p.Len; j++)
				{
					int num4 = -1;
					int num5 = -1;
					for (int k = 0; k < p.DimY; k++)
					{
						if (p.Voxels[j, k, i] != 0)
						{
							if (num4 < 0)
							{
								num4 = k;
							}
							num5 = k;
						}
					}
					if (num4 < 0)
					{
						continue;
					}
					float num6 = (float)(num4 + num5 + 1 - 2 * p.MinY) * 0.5f * 4f;
					float num7 = (float)((num5 - num4 + 1) * 4) * 0.5f;
					for (int l = 0; l < 4; l++)
					{
						for (int m = 0; m < 4; m++)
						{
							int num8 = j * 4 + m + (i * 4 + l) * num2;
							array[num8] = num6;
							array2[num8] = num7;
						}
					}
				}
			}
			SmoothThickness(array, array2, num2, num3);
			float[] array3 = new float[num2 * num3];
			float[] array4 = new float[num2 * num3];
			bool[] array5 = new bool[num2 * num3];
			bool flag = cuts != null && cuts.Count > 0;
			for (int n = 0; n < num3; n++)
			{
				for (int num9 = 0; num9 < num2; num9++)
				{
					int num10 = num9 + n * num2;
					array5[num10] = num9 < mask.W && n < mask.H && mask.Get(num9, n) && array2[num10] > 0f;
				}
			}
			float[] array6 = new float[num2 * num3];
			for (int num11 = 0; num11 < array6.Length; num11++)
			{
				array6[num11] = float.MaxValue;
			}
			if (flag)
			{
				for (int num12 = 0; num12 < num3; num12++)
				{
					for (int num13 = 0; num13 < num2; num13++)
					{
						int num14 = num13 + num12 * num2;
						float wx = (float)num13 + 0.5f;
						float wz = (float)num12 + 0.5f;
						float num15 = float.MaxValue;
						for (int num16 = 0; num16 < cuts.Count; num16++)
						{
							float num17 = WeaponRefine.CutSignedDist(cuts[num16], wx, wz);
							if (num17 < num15)
							{
								num15 = num17;
							}
						}
						array6[num14] = num15;
					}
				}
			}
			bool[] array7 = new bool[num2 * num3];
			for (int num18 = 0; num18 < array7.Length; num18++)
			{
				array7[num18] = array5[num18] && (!flag || array6[num18] > 0f);
			}
			WeaponRefine.CullIslands(array7, num2, num3);
			for (int num19 = 0; num19 < array7.Length; num19++)
			{
				array3[num19] = (array7[num19] ? 1E+09f : 0f);
				array4[num19] = (array7[num19] ? 0f : 1E+09f);
			}
			for (int num20 = 0; num20 < num3; num20++)
			{
				for (int num21 = 0; num21 < num2; num21++)
				{
					if (array7[num21 + num20 * num2] && (num21 == 0 || num21 == num2 - 1 || num20 == 0 || num20 == num3 - 1))
					{
						array3[num21 + num20 * num2] = 0.25f;
					}
				}
			}
			Edt2D(array3, num2, num3);
			Edt2D(array4, num2, num3);
			float[] array8 = new float[num2 * num3];
			for (int num22 = 0; num22 < array8.Length; num22++)
			{
				array8[num22] = (array7[num22] ? ((float)Math.Sqrt(array3[num22])) : (0f - (float)Math.Sqrt(array4[num22])));
				if (flag && array6[num22] < array8[num22])
				{
					array8[num22] = array6[num22];
				}
			}
			SmoothPin(array8, num2, num3, (pinSmooth >= 0) ? pinSmooth : (refineBalance?.outlineSmooth ?? 6));
			for (int num23 = 0; num23 < field3D.D; num23++)
			{
				for (int num24 = 0; num24 < field3D.H; num24++)
				{
					for (int num25 = 0; num25 < field3D.W; num25++)
					{
						int num26 = num25 - 1;
						int num27 = num24 - 1;
						int num28 = num23 - 1;
						float num29 = -1f;
						if (num26 >= 0 && num27 >= 0 && num28 >= 0 && num26 < num2 && num28 < num3 && num27 < p.Thk * 4)
						{
							int num30 = num26 + num28 * num2;
							float num31 = array2[num30];
							if (num31 > 0f)
							{
								float num32 = array8[num30];
								num31 = EdgeHalf(num31, num32, bevel, minHalf, edgeTaper, num30, num3);
								float num33 = Math.Abs((float)num27 + 0.5f - array[num30]);
								num29 = Math.Min(num32, num31 - num33);
							}
						}
						field3D.Data[num25 + num24 * field3D.W + num23 * field3D.W * field3D.H] = num29;
					}
				}
			}
			if (pinSmooth != 0)
			{
				BlurBand(field3D, 1, 1.5f);
			}
			return field3D;
		}

		private static void SmoothPin(float[] pin, int w, int h, int passes)
		{
			if (pin == null || passes <= 0 || w < 5 || h < 5)
			{
				return;
			}
			float[] array = new float[pin.Length];
			int[] array2 = new int[5] { 1, 4, 6, 4, 1 };
			for (int i = 0; i < passes; i++)
			{
				Array.Copy(pin, array, pin.Length);
				for (int j = 0; j < h; j++)
				{
					for (int k = 0; k < w; k++)
					{
						float num = 0f;
						float num2 = 0f;
						for (int l = -2; l <= 2; l++)
						{
							int num3 = j + l;
							if (num3 < 0 || num3 >= h)
							{
								continue;
							}
							int num4 = array2[l + 2];
							for (int m = -2; m <= 2; m++)
							{
								int num5 = k + m;
								if (num5 >= 0 && num5 < w)
								{
									float num6 = num4 * array2[m + 2];
									num += array[num5 + num3 * w] * num6;
									num2 += num6;
								}
							}
						}
						if (num2 > 0f)
						{
							pin[k + j * w] = num / num2;
						}
					}
				}
			}
		}

		private static float EdgeHalf(float hh, float pind, float bevel, float minHalf, float[] edgeTaper, int ci, float wSub)
		{
			if (pind <= 0f || hh <= 0f)
			{
				return hh;
			}
			if (minHalf > hh * 0.5f)
			{
				minHalf = hh * 0.5f;
			}
			float num = hh;
			if (bevel > 0f)
			{
				float num2 = pind / bevel;
				if (num2 > 1f)
				{
					num2 = 1f;
				}
				float num3 = (float)Math.Sqrt(1f - (1f - num2) * (1f - num2));
				num = minHalf + (hh - minHalf) * num3;
				if (num > hh)
				{
					num = hh;
				}
			}
			if (edgeTaper == null || ci < 0 || ci >= edgeTaper.Length)
			{
				return num;
			}
			RefineBalance refineBalance = WeaponBalance.Cfg?.refine;
			float num4 = refineBalance?.edgeBluntTaper ?? 0.22f;
			if (num4 < 0f)
			{
				num4 = 0f;
			}
			else if (num4 > 0.98f)
			{
				num4 = 0.98f;
			}
			float num5 = hh + (num - hh) * num4;
			float num6 = (edgeTaper[ci] - num4) / (1f - num4);
			if (num6 <= 0f)
			{
				return num5;
			}
			if (num6 > 1f)
			{
				num6 = 1f;
			}
			float num7 = refineBalance?.edgeWedgeSub ?? 9f;
			if (num7 < 1f)
			{
				num7 = 1f;
			}
			float num8 = wSub * 0.45f;
			if (num8 > 1f && num7 > num8)
			{
				num7 = num8;
			}
			float num9 = refineBalance?.edgeApexSub ?? 0.5f;
			if (num9 < 0.6f)
			{
				num9 = 0.6f;
			}
			if (num9 > hh)
			{
				num9 = hh;
			}
			float num10 = pind / num7;
			if (num10 > 1f)
			{
				num10 = 1f;
			}
			float num11 = refineBalance?.edgeWedgePow ?? 1f;
			if (num11 > 1.01f)
			{
				num10 = (float)Math.Pow(num10, num11);
			}
			float num12 = num9 + (hh - num9) * num10;
			float num13 = num5 + (num12 - num5) * num6;
			if (!(num13 < hh))
			{
				return hh;
			}
			return num13;
		}

		public static float[] EdgeTaperMap(Packed p, List<float[]> edges)
		{
			if (edges == null || edges.Count == 0)
			{
				return null;
			}
			RefineBalance refineBalance = WeaponBalance.Cfg?.refine;
			float num = refineBalance?.edgeFeatherSub ?? 12f;
			float num2 = refineBalance?.edgeBluntTaper ?? 0.22f;
			if (num < 1f)
			{
				num = 1f;
			}
			if (num2 < 0f)
			{
				num2 = 0f;
			}
			if (num2 > 1f)
			{
				num2 = 1f;
			}
			int num3 = p.Len * 4;
			int num4 = p.Wid * 4;
			float num5 = (float)num4 * 0.5f;
			if (num > num5)
			{
				num = ((num5 < 2f) ? 2f : num5);
			}
			float[] array = new float[num3 * num4];
			for (int i = 0; i < num4; i++)
			{
				for (int j = 0; j < num3; j++)
				{
					float px = (float)j + 0.5f;
					float pz = (float)i + 0.5f;
					float num6 = float.MaxValue;
					for (int k = 0; k < edges.Count; k++)
					{
						float num7 = PolyDist(edges[k], px, pz);
						if (num7 < num6)
						{
							num6 = num7;
						}
					}
					float num8 = 1f - num6 / num;
					if (num8 < 0f)
					{
						num8 = 0f;
					}
					else if (num8 > 1f)
					{
						num8 = 1f;
					}
					array[j + i * num3] = num2 + (1f - num2) * num8;
				}
			}
			return array;
		}

		public static void BlurBand(Field3D f, int passes, float band)
		{
			if (passes <= 0)
			{
				return;
			}
			int w = f.W;
			int h = f.H;
			int d = f.D;
			float[] array = new float[f.Data.Length];
			float[] array2 = new float[f.Data.Length];
			Array.Copy(f.Data, array, array.Length);
			for (int i = 0; i < passes; i++)
			{
				for (int j = 0; j < d; j++)
				{
					for (int k = 0; k < h; k++)
					{
						for (int l = 0; l < w; l++)
						{
							int num = l + k * w + j * w * h;
							float num2 = array[num];
							if (Math.Abs(num2) > band)
							{
								array2[num] = num2;
								continue;
							}
							float num3 = num2;
							int num4 = 1;
							if (l > 0)
							{
								float num5 = array[num - 1];
								if (Math.Abs(num5) <= band + 1f)
								{
									num3 += num5;
									num4++;
								}
							}
							if (l + 1 < w)
							{
								float num6 = array[num + 1];
								if (Math.Abs(num6) <= band + 1f)
								{
									num3 += num6;
									num4++;
								}
							}
							if (k > 0)
							{
								float num7 = array[num - w];
								if (Math.Abs(num7) <= band + 1f)
								{
									num3 += num7;
									num4++;
								}
							}
							if (k + 1 < h)
							{
								float num8 = array[num + w];
								if (Math.Abs(num8) <= band + 1f)
								{
									num3 += num8;
									num4++;
								}
							}
							if (j > 0)
							{
								float num9 = array[num - w * h];
								if (Math.Abs(num9) <= band + 1f)
								{
									num3 += num9;
									num4++;
								}
							}
							if (j + 1 < d)
							{
								float num10 = array[num + w * h];
								if (Math.Abs(num10) <= band + 1f)
								{
									num3 += num10;
									num4++;
								}
							}
							array2[num] = num3 / (float)num4;
						}
					}
				}
				Array.Copy(array2, array, array.Length);
			}
			Array.Copy(array, f.Data, array.Length);
		}

		private static float SegDist(float px, float pz, float ax, float az, float bx, float bz)
		{
			float num = bx - ax;
			float num2 = bz - az;
			float num3 = num * num + num2 * num2;
			float num4 = ((num3 <= 1E-06f) ? 0f : (((px - ax) * num + (pz - az) * num2) / num3));
			if (num4 < 0f)
			{
				num4 = 0f;
			}
			else if (num4 > 1f)
			{
				num4 = 1f;
			}
			float num5 = px - (ax + num * num4);
			float num6 = pz - (az + num2 * num4);
			return (float)Math.Sqrt(num5 * num5 + num6 * num6);
		}

		private static float PolyDist(float[] pts, float px, float pz, bool closed = false)
		{
			int num = pts.Length / 2;
			float num2 = float.MaxValue;
			for (int i = 0; i < num - 1; i++)
			{
				float num3 = SegDist(px, pz, pts[i * 2], pts[i * 2 + 1], pts[(i + 1) * 2], pts[(i + 1) * 2 + 1]);
				if (num3 < num2)
				{
					num2 = num3;
				}
			}
			if (closed && num > 2)
			{
				float num4 = SegDist(px, pz, pts[(num - 1) * 2], pts[(num - 1) * 2 + 1], pts[0], pts[1]);
				if (num4 < num2)
				{
					num2 = num4;
				}
			}
			return num2;
		}

		private static void SmoothThickness(float[] colC, float[] colH, int W, int H)
		{
			float[] array = new float[W * H];
			float[] array2 = new float[W * H];
			Array.Copy(colC, array, colC.Length);
			Array.Copy(colH, array2, colH.Length);
			for (int i = 0; i < H; i++)
			{
				for (int j = 0; j < W; j++)
				{
					int num = j + i * W;
					if (colH[num] <= 0f)
					{
						continue;
					}
					float num2 = 0f;
					float num3 = 0f;
					float num4 = 0f;
					for (int k = -2; k <= 2; k++)
					{
						for (int l = -2; l <= 2; l++)
						{
							int num5 = j + l;
							int num6 = i + k;
							if (num5 >= 0 && num5 < W && num6 >= 0 && num6 < H)
							{
								int num7 = num5 + num6 * W;
								if (!(colH[num7] <= 0f))
								{
									float num8 = ((l == 0 && k == 0) ? 2f : 1f);
									num2 += colH[num7] * num8;
									num3 += colC[num7] * num8;
									num4 += num8;
								}
							}
						}
					}
					if (!(num4 <= 0f))
					{
						array[num] = num3 / num4;
						array2[num] = num2 / num4;
					}
				}
			}
			Array.Copy(array, colC, colC.Length);
			Array.Copy(array2, colH, colH.Length);
		}

		private static void AxisSeg(float[] pts, out float ax, out float az, out float bx, out float bz)
		{
			int num = pts.Length / 2;
			ax = pts[0];
			az = pts[1];
			bx = pts[2];
			bz = pts[3];
			float num2 = -1f;
			for (int i = 0; i < num - 1; i++)
			{
				float num3 = pts[(i + 1) * 2] - pts[i * 2];
				float num4 = pts[(i + 1) * 2 + 1] - pts[i * 2 + 1];
				float num5 = num3 * num3 + num4 * num4;
				if (!(num5 <= num2))
				{
					num2 = num5;
					ax = pts[i * 2];
					az = pts[i * 2 + 1];
					bx = pts[(i + 1) * 2];
					bz = pts[(i + 1) * 2 + 1];
				}
			}
		}

		private static bool PointInPoly(float[] pts, float px, float pz)
		{
			bool flag = false;
			int num = pts.Length / 2;
			int num2 = 0;
			int num3 = num - 1;
			while (num2 < num)
			{
				float num4 = pts[num2 * 2];
				float num5 = pts[num2 * 2 + 1];
				float num6 = pts[num3 * 2];
				float num7 = pts[num3 * 2 + 1];
				if (num5 > pz != num7 > pz)
				{
					float num8 = num4 + (pz - num5) / (num7 - num5) * (num6 - num4);
					if (px < num8)
					{
						flag = !flag;
					}
				}
				num3 = num2++;
			}
			return flag;
		}
	}

	/// <summary>发三角形/四边形的上下文：场尺寸、输出缓冲、当前块与网格名（等值面提取用）。</summary>
	private sealed class QuadCtx
	{
		public MeshData Mesh;

		public float[] Vert;

		public float[] Normals;

		public bool[] Has;

		public Packed Packed;

		public TextureAtlasPosition Tex;

		public float TileU;

		public float TileV;

		public float FlipU;

		public float FlipV;

		public int CX;

		public int CY;

		public int CZ;

		public int QuadIndex;

		public float[] SmoothW;

		public int SW;

		public int SH;

		public float[] NormalAcc;

		public int[] ViCell;

		public byte[] EdgeBand;

		public int EdgeLS;

		public int EdgeWS;

		public float EdgeUOff;
	}

	/// <summary>渲染模式：方块（现状） / 平滑等值面。</summary>
	public const string ModeVoxel = "voxel";

	/// <summary>渲染模式：平滑等值面。</summary>
	public const string ModeSmooth = "smooth";

	/// <summary>单把武器的渲染模式覆盖（/freeforge geom 写这个属性做 A/B）。</summary>
	public const string RenderModeAttr = "ffRenderMode";

	/// <summary>
	/// 整体敲薄的目标厚度（单位：体素）：0 = 没敲过，0.75 / 0.5 / 0.25 是砧上的三档。
	/// 存绝对值而不是倍率——料本来是 2 格还是 3 格厚，"敲到 0.5 格"都该是一个结果。
	/// </summary>
	public const string ThinAttr = "ffThinVox";

	/// <summary>
	/// 刃口朝向的宽度轴镜像：-1 / 缺省 = 按已画刃线自动判断（刃口永远朝手持的下方），
	/// 0 / 1 = 玩家手动指定（/freeforge handflip 写这个属性）。
	/// </summary>
	public const string MirrorAttr = "ffMirrorZ";

	/// <summary>1 体素切成 4 个子格，即 1/64 格分辨率。</summary>
	public const int SubDiv = 4;

	/// <summary>平滑迭代次数（0 = 直接用等值面顶点）。</summary>
	public static int SmoothIterations = 1;

	/// <summary>精修过的胚料多用几轮平滑，把 1/64 的台阶磨成连续弧面。</summary>
	public static int SmoothIterationsRefined = 2;

	/// <summary>立方体 12 条棱的端点编号表（Marching Cubes 的棱表）。</summary>
	private static readonly int[,] EdgeCorner = new int[12, 2]
	{
		{ 0, 1 },
		{ 2, 3 },
		{ 4, 5 },
		{ 6, 7 },
		{ 0, 2 },
		{ 1, 3 },
		{ 4, 6 },
		{ 5, 7 },
		{ 0, 4 },
		{ 1, 5 },
		{ 2, 6 },
		{ 3, 7 }
	};

	/// <summary>立方体 8 个角相对格子中心的偏移（0/1 组合）。</summary>
	private static readonly Vec3f[] CornerOffset = new Vec3f[8]
	{
		new Vec3f(0f, 0f, 0f),
		new Vec3f(1f, 0f, 0f),
		new Vec3f(0f, 1f, 0f),
		new Vec3f(1f, 1f, 0f),
		new Vec3f(0f, 0f, 1f),
		new Vec3f(1f, 0f, 1f),
		new Vec3f(0f, 1f, 1f),
		new Vec3f(1f, 1f, 1f)
	};

	/// <summary>轴编号：x = 长度轴。</summary>
	private const int AxisX = 0;

	/// <summary>轴编号：y = 厚度轴。</summary>
	private const int AxisY = 1;

	/// <summary>轴编号：z = 宽度轴。</summary>
	private const int AxisZ = 2;

	/// <summary>平滑网格的 UV 密度：每 4 个体素铺满一张贴图。</summary>
	private const float UvPeriod = 0.25f;

	/// <summary>
	/// 方块外观的 UV 密度：一张贴图铺满 1 个方块（16 体素），也就是一个体素正好一个贴图点。
	/// 以前沿用平滑那套 0.25（每 4 体素一张），贴图被压得太细，看着比原版糊得多。
	/// </summary>
	private const float UvPeriodCube = 1f;

	/// <summary>这一件被敲到的目标厚度（体素），没敲过是 0。</summary>
	public static float ThinTargetOf(ItemStack stack)
	{
		float? num;
		if (stack == null)
		{
			num = null;
		}
		else
		{
			ITreeAttribute attributes = stack.Attributes;
			num = ((attributes != null) ? new float?(attributes.GetFloat("ffThinVox", 0f)) : ((float?)null));
		}
		float? num2 = num;
		float valueOrDefault = num2.GetValueOrDefault();
		if (!(valueOrDefault < 0f))
		{
			return valueOrDefault;
		}
		return 0f;
	}

	/// <summary>
	/// 厚度倍率 = 目标厚度 / 料原本的厚度。只作用于平滑外观的厚度方向，
	/// 长度、宽度、落点都不动。
	/// </summary>
	public static float ThinRatio(ItemStack stack, Packed p)
	{
		float num = ThinTargetOf(stack);
		if (num <= 0f)
		{
			return 1f;
		}
		int num2 = p.MaxY - p.MinY + 1;
		if (num2 <= 0)
		{
			return 1f;
		}
		float num3 = num / (float)num2;
		if (num3 > 1f)
		{
			num3 = 1f;
		}
		if (num3 < 0.03f)
		{
			num3 = 0.03f;
		}
		return num3;
	}

	/// <summary>敲薄档位限制：太薄就没有实体感了，顺手挡住乱写的数。</summary>
	public static float ClampThinTarget(float t)
	{
		if (t > 8f)
		{
			return 8f;
		}
		if (t < 0.25f)
		{
			return 0.25f;
		}
		return t;
	}

	/// <summary>
	/// 把体素重排成"长度沿 x、刀柄端在 0、宽度沿 z、厚度沿 y"。
	/// 长度轴判定、刀柄端判定、翻转处理全部沿用原有规则，
	/// 保证同一把刀在新旧两条渲染路径下列位一致。
	/// </summary>
	public static Packed Pack(byte[,,] voxels, int flip, float size)
	{
		Packed result = new Packed
		{
			Valid = false
		};
		if (voxels == null)
		{
			return result;
		}
		int length = voxels.GetLength(1);
		int length2 = voxels.GetLength(0);
		int length3 = voxels.GetLength(2);
		int[] array = Bounds(voxels);
		int num = array[0];
		int num2 = array[1];
		int num3 = array[2];
		int num4 = array[3];
		int num5 = array[4];
		int num6 = array[5];
		if (num2 < 0 || num6 < 0 || num4 < 0)
		{
			return result;
		}
		bool flag = num6 - num5 >= num2 - num;
		int num7 = EndWeight(voxels, flag, atMaxEnd: false, num, num2, num5, num6);
		int num8 = EndWeight(voxels, flag, atMaxEnd: true, num, num2, num5, num6);
		bool flag2 = num8 < num7;
		if (num7 == num8)
		{
			flag2 = false;
		}
		if (flip != 0)
		{
			flag2 = !flag2;
		}
		byte[,,] array2 = new byte[length2, length, length3];
		int num9 = 0;
		for (int i = 0; i < length2; i++)
		{
			for (int j = 0; j < length; j++)
			{
				for (int k = 0; k < length3; k++)
				{
					if (voxels[i, j, k] != 0)
					{
						if (flag)
						{
							array2[flag2 ? (num6 - k) : (k - num5), j, i - num] = voxels[i, j, k];
						}
						else
						{
							array2[flag2 ? (num2 - i) : (i - num), j, k - num5] = voxels[i, j, k];
						}
						num9++;
					}
				}
			}
		}
		if (num9 == 0)
		{
			return result;
		}
		result.Valid = true;
		result.Voxels = array2;
		result.Len = (flag ? (num6 - num5 + 1) : (num2 - num + 1));
		result.Wid = (flag ? (num2 - num + 1) : (num6 - num5 + 1));
		result.Thk = num4 - num3 + 1;
		result.MinY = num3;
		result.MaxY = num4;
		result.LengthZ = flag;
		result.GripAtMaxEnd = flag2;
		result.Size = size;
		result.DimX = length2;
		result.DimY = length;
		result.DimZ = length3;
		result.VoxelCount = num9;
		return result;
	}

	/// <summary>体素的包围盒（最小/最大 x、y、z），全空时返回 null。</summary>
	public static int[] Bounds(byte[,,] v)
	{
		int length = v.GetLength(0);
		int length2 = v.GetLength(1);
		int length3 = v.GetLength(2);
		int num = length;
		int num2 = -1;
		int num3 = length2;
		int num4 = -1;
		int num5 = length3;
		int num6 = -1;
		for (int i = 0; i < length; i++)
		{
			for (int j = 0; j < length2; j++)
			{
				for (int k = 0; k < length3; k++)
				{
					if (v[i, j, k] != 0)
					{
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
		return new int[6] { num, num2, num3, num4, num5, num6 };
	}

	/// <summary>沿长度轴统计两端两层的实体体素数量，用来判断哪一端是刀柄。</summary>
	public static int EndWeight(byte[,,] v, bool lengthZ, bool atMaxEnd, int minX, int maxX, int minZ, int maxZ)
	{
		int num = 0;
		int length = v.GetLength(1);
		if (lengthZ)
		{
			int num2 = (atMaxEnd ? Math.Max(minZ, maxZ - 1) : minZ);
			int num3 = (atMaxEnd ? maxZ : Math.Min(maxZ, minZ + 1));
			for (int i = num2; i <= num3; i++)
			{
				for (int j = minX; j <= maxX; j++)
				{
					for (int k = 0; k < length; k++)
					{
						if (v[j, k, i] != 0)
						{
							num++;
						}
					}
				}
			}
		}
		else
		{
			int num4 = (atMaxEnd ? Math.Max(minX, maxX - 1) : minX);
			int num5 = (atMaxEnd ? maxX : Math.Min(maxX, minX + 1));
			for (int l = num4; l <= num5; l++)
			{
				for (int m = minZ; m <= maxZ; m++)
				{
					for (int n = 0; n < length; n++)
					{
						if (v[l, n, m] != 0)
						{
							num++;
						}
					}
				}
			}
		}
		return num;
	}

	/// <summary>这一件显示时用的缩放（存的是 ffSize 属性，缺省 1.5）。</summary>
	public static float SizeOf(ItemStack stack)
	{
		float num = stack.Attributes.GetFloat("forgeSize", 1.5f);
		if (num < 0.3f)
		{
			num = 0.3f;
		}
		if (num > 3f)
		{
			num = 3f;
		}
		return num;
	}

	/// <summary>可分离的 2D 平方欧氏距离变换（原地写入）。</summary>
	private static void Edt2D(float[] f, int W, int H)
	{
		int num = Math.Max(W, H);
		float[] array = new float[num];
		float[] array2 = new float[num];
		int[] v = new int[num];
		float[] z = new float[num + 1];
		for (int i = 0; i < H; i++)
		{
			int num2 = i * W;
			for (int j = 0; j < W; j++)
			{
				array[j] = f[num2 + j];
			}
			Edt1D(array, W, array2, v, z);
			for (int k = 0; k < W; k++)
			{
				f[num2 + k] = array2[k];
			}
		}
		for (int l = 0; l < W; l++)
		{
			for (int m = 0; m < H; m++)
			{
				array[m] = f[l + m * W];
			}
			Edt1D(array, H, array2, v, z);
			for (int n = 0; n < H; n++)
			{
				f[l + n * W] = array2[n];
			}
		}
	}

	/// <summary>可分离的平方欧氏距离变换（Felzenszwalb 抛物线下包），原地写入结果。</summary>
	private static void Edt3D(float[] f, int W, int H, int D)
	{
		int num = Math.Max(W, Math.Max(H, D));
		float[] array = new float[num];
		float[] array2 = new float[num];
		int[] v = new int[num];
		float[] z = new float[num + 1];
		for (int i = 0; i < D; i++)
		{
			for (int j = 0; j < H; j++)
			{
				int num2 = j * W + i * W * H;
				for (int k = 0; k < W; k++)
				{
					array[k] = f[num2 + k];
				}
				Edt1D(array, W, array2, v, z);
				for (int l = 0; l < W; l++)
				{
					f[num2 + l] = array2[l];
				}
			}
		}
		for (int m = 0; m < D; m++)
		{
			for (int n = 0; n < W; n++)
			{
				for (int num3 = 0; num3 < H; num3++)
				{
					array[num3] = f[n + num3 * W + m * W * H];
				}
				Edt1D(array, H, array2, v, z);
				for (int num4 = 0; num4 < H; num4++)
				{
					f[n + num4 * W + m * W * H] = array2[num4];
				}
			}
		}
		for (int num5 = 0; num5 < H; num5++)
		{
			for (int num6 = 0; num6 < W; num6++)
			{
				for (int num7 = 0; num7 < D; num7++)
				{
					array[num7] = f[num6 + num5 * W + num7 * W * H];
				}
				Edt1D(array, D, array2, v, z);
				for (int num8 = 0; num8 < D; num8++)
				{
					f[num6 + num5 * W + num8 * W * H] = array2[num8];
				}
			}
		}
	}

	/// <summary>一维平方距离变换（Felzenszwalb 那套下包络线算法），Edt2D/Edt3D 都靠它。</summary>
	private static void Edt1D(float[] f, int n, float[] d, int[] v, float[] z)
	{
		int num = 0;
		v[0] = 0;
		z[0] = float.NegativeInfinity;
		z[1] = float.PositiveInfinity;
		for (int i = 1; i < n; i++)
		{
			float num2 = 2f * (float)i - 2f * (float)v[num];
			float num3;
			for (num3 = ((num2 == 0f) ? float.PositiveInfinity : ((f[i] + (float)(i * i) - (f[v[num]] + (float)(v[num] * v[num]))) / num2)); num3 <= z[num]; num3 = ((num2 == 0f) ? float.PositiveInfinity : ((f[i] + (float)(i * i) - (f[v[num]] + (float)(v[num] * v[num]))) / num2)))
			{
				num--;
				num2 = 2f * (float)i - 2f * (float)v[num];
			}
			num++;
			v[num] = i;
			z[num] = num3;
			z[num + 1] = float.PositiveInfinity;
		}
		num = 0;
		for (int j = 0; j < n; j++)
		{
			for (; z[num + 1] < (float)j; num++)
			{
			}
			float num4 = j - v[num];
			d[j] = num4 * num4 + f[v[num]];
		}
	}

	/// <summary>生成网格的入口：不缩放，直接按体素原尺寸出。</summary>
	public static MeshData Build(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels, string mode)
	{
		return Build(capi, stack, voxels, mode, SizeOf(stack));
	}

	/// <summary>生成网格的入口：先按 size 缩放体素，再走方块或平滑两条路。</summary>
	public static MeshData Build(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels, string mode, float size)
	{
		Packed p = Pack(voxels, stack.Attributes.GetInt("forgeFlip", 0), size);
		if (!p.Valid)
		{
			return null;
		}
		if (mode == "smooth")
		{
			MeshData val = null;
			bool cube = WeaponBalance.Cfg?.refine?.cubeRender ?? true;
			try
			{
				val = BuildSmooth(capi, stack, p, voxels, cube);
			}
			catch (Exception ex)
			{
				if (capi != null)
				{
					ILogger logger = ((ICoreAPI)capi).Logger;
					if (logger != null)
					{
						logger.Warning("[freeforge] 平滑网格失败，退回方块：{0}", new object[1] { ex.Message });
					}
				}
			}
			if (val != null)
			{
				return val;
			}
		}
		MeshData fallback = BuildVoxel(capi, stack, p);
		try
		{
			if (fallback != null && WeaponRefine.LoadPlanes(stack).Count > 0)
			{
				fallback = ApplyCutPlanes(capi, stack, p, fallback, false);
			}
		}
		catch (Exception ex2)
		{
			if (capi != null)
			{
				capi.Logger?.Warning("[freeforge] 回退网格裁剪失败: " + ex2.Message);
			}
		}
		return fallback;
	}

	/// <summary>方块网格：直接交给原版 GenMesh（长件由 AnvilLong 的补丁自动切片）。</summary>
	private static MeshData BuildVoxel(ICoreClientAPI capi, ItemStack stack, Packed p)
	{
		return ItemWorkItem.GenMesh(capi, stack, p.Voxels);
	}

	/// <summary>
	/// Surface Nets 提面。
	/// MeshData 是"每 4 个顶点一个四边形、每四边形一个贴图号"的布局，
	/// 所以这里按四边形展开顶点（不共享），索引固定走 0,1,2 / 0,2,3。
	/// </summary>
	/// <summary>
	/// 这一列刃口该不该镜像：属性里写了就按属性，没写就按刃线的 z 均值判断。
	/// 手持时模型 +z 朝下，所以让刃口落在 +z 一侧，拿在手里刃口就是朝下的。
	/// </summary>
	private static bool ShouldMirrorZ(ItemStack stack, Packed p, List<float[]> edges)
	{
		if (((stack != null) ? stack.Attributes : null) == null)
		{
			return false;
		}
		int num = stack.Attributes.GetInt("ffMirrorZ", -1);
		if (num >= 0)
		{
			return num == 1;
		}
		if (edges == null || edges.Count == 0)
		{
			return false;
		}
		double num2 = 0.0;
		long num3 = 0L;
		for (int i = 0; i < edges.Count; i++)
		{
			float[] array = edges[i];
			for (int j = 1; j < array.Length; j += 2)
			{
				num2 += (double)array[j];
				num3++;
			}
		}
		if (num3 == 0L)
		{
			return false;
		}
		return num2 / (double)num3 < (double)((float)(p.Wid * 4) * 0.5f);
	}

	/// <summary>这一把当前实际用的刃口镜像（属性优先，否则按刃线自动判断），命令用。</summary>
	public static bool EffectiveMirror(ItemStack stack)
	{
		if (((stack != null) ? stack.Attributes : null) == null)
		{
			return false;
		}
		int num = stack.Attributes.GetInt("ffMirrorZ", -1);
		if (num >= 0)
		{
			return num == 1;
		}
		try
		{
			byte[,,] voxels = ItemWorkItem.GetVoxels(stack);
			if (voxels == null)
			{
				return false;
			}
			Packed p = Pack(voxels, stack.Attributes.GetInt("forgeFlip", 0), WeaponMeshBuilder.SizeFor(stack));
			if (!p.Valid)
			{
				return false;
			}
			return ShouldMirrorZ(stack, p, WeaponRefine.LoadEdges(stack, voxels, p));
		}
		catch
		{
			return false;
		}
	}

	/// <summary>
	/// 把 1/64 的轮廓掩码按整格（1/16）量化：一列 4x4 子格里过半有料就整列算有料。
	/// 目的只有一个——让侧影回到"手绘体素"的观感：直的地方是长直边，拐的地方是单格台阶，
	/// 而不是每 1/4 体素挪一下的那种均匀斜线。厚度方向仍然是细的（1/4 体素）。
	/// </summary>
	private static void QuantizeMaskToVoxels(Mask2D mask)
	{
		if (mask == null)
		{
			return;
		}
		int num = mask.W / 4;
		int num2 = mask.H / 4;
		int num3 = 8;
		for (int i = 0; i < num2; i++)
		{
			for (int j = 0; j < num; j++)
			{
				int num4 = 0;
				for (int k = 0; k < 4; k++)
				{
					for (int l = 0; l < 4; l++)
					{
						if (mask.Get(j * 4 + l, i * 4 + k))
						{
							num4++;
						}
					}
				}
				if (num4 == 0 || num4 == 16)
				{
					continue;
				}
				bool v = num4 > num3;
				for (int m = 0; m < 4; m++)
				{
					for (int n = 0; n < 4; n++)
					{
						mask.Set(j * 4 + n, i * 4 + m, v);
					}
				}
			}
		}
	}

	/// <summary>把已保存的数学切割平面套到最终渲染网格上：裁掉负侧并生成平直封盖。</summary>
	private static MeshData ApplyCutPlanes(ICoreClientAPI capi, ItemStack stack, Packed p, MeshData mesh, bool mirroredZ)
	{
		if (mesh == null)
		{
			return null;
		}
		List<PlaneCut.Plane> cutPlanes = WeaponRefine.LoadPlanes(stack);
		if (cutPlanes.Count == 0)
		{
			return mesh;
		}
		if (mirroredZ)
		{
			for (int i = 0; i < cutPlanes.Count; i++)
			{
				cutPlanes[i] = PlaneCut.MirrorZ(cutPlanes[i], p.Wid);
			}
		}
		int tex = ((mesh.TextureIds != null && mesh.TextureIds.Length > 0) ? mesh.TextureIds[0] : 0);
		float cu = 0.5f;
		float cv = 0.5f;
		try
		{
			TextureAtlasPosition pos = AtlasPosition(capi, stack);
			if (pos != null)
			{
				tex = pos.atlasTextureId;
				cu = (pos.x1 + pos.x2) * 0.5f;
				cv = (pos.y1 + pos.y2) * 0.5f;
			}
		}
		catch (Exception ex)
		{
			if (capi != null)
			{
				((ICoreAPI)capi).Logger.Warning("[freeforge] 切割面材质读取失败: " + ex.Message);
			}
		}
		MeshData clipped = PlaneCut.ClipMesh(mesh, cutPlanes, tex, cu, cv);
		return clipped ?? mesh;
	}

	/// <summary>平滑外观的总入口：体素 → 掩码 → 距离场 → 等值面，最后按 cube 决定走方块发射器还是等值面提取。</summary>
	private static MeshData BuildSmooth(ICoreClientAPI capi, ItemStack stack, Packed p, byte[,,] source, bool cube = false)
	{
		//IL_0d25: Unknown result type (might be due to invalid IL or missing references)
		//IL_0d2c: Expected Obj, but got Unknown
		//IL_0d43: Unknown result type (might be due to invalid IL or missing references)
		//IL_0d4a: Expected Obj, but got Unknown
		//IL_0d4d: Unknown result type (might be due to invalid IL or missing references)
		Mask2D mask2D = Mask2D.FromPacked(p);
		float num = ThinRatio(stack, p);
		List<WeaponRefine.CutRec> list = WeaponRefine.LoadCuts(stack);
		List<PlaneCut.Plane> cutPlanes = WeaponRefine.LoadPlanes(stack);
		bool flag = WeaponRefine.LoadMask(stack, source, p) != null || list.Count > 0 || cutPlanes.Count > 0;
		if (cube && !flag)
		{
			return EmitVoxelBoxes(capi, stack, p, num);
		}
		Mask2D mask2D2 = WeaponRefine.LoadMask(stack, source, p);
		float[] array = null;
		float bevelSub = 0f;
		float minHalfSub = 1f;
		float[] smoothW = null;
		int swW = 0;
		int swH = 0;
		if (mask2D2 != null)
		{
			int count = mask2D.Count;
			for (int i = 0; i < mask2D.H; i++)
			{
				for (int j = 0; j < mask2D.W; j++)
				{
					if (!mask2D2.Get(j, i))
					{
						mask2D.Set(j, i, v: false);
					}
				}
			}
			if (capi != null)
			{
				ILogger logger = ((ICoreAPI)capi).Logger;
				if (logger != null)
				{
					logger.Notification("[freeforge] 精修掩码参与建场：{0} → {1} 子格（{2}×{3}）", new object[4] { count, mask2D.Count, mask2D.W, mask2D.H });
				}
			}
			RefineBalance refineBalance = WeaponBalance.Cfg?.refine;
			bevelSub = refineBalance?.edgeBevelSub ?? 0f;
			minHalfSub = refineBalance?.edgeMinHalfSub ?? 1f;
			Mask2D mask2D3 = Mask2D.FromPacked(p);
			int w = mask2D.W;
			int h = mask2D.H;
			array = new float[w * h];
			int num2 = 0;
			for (int k = 0; k < h; k++)
			{
				for (int l = 0; l < w; l++)
				{
					bool flag2 = mask2D3.Get(l, k) && !mask2D2.Get(l, k);
					array[k * w + l] = (flag2 ? 0f : 1E+09f);
					if (flag2)
					{
						num2++;
					}
				}
			}
			if (num2 > 0)
			{
				Edt2D(array, w, h);
			}
			else
			{
				array = null;
			}
			float num3 = refineBalance?.smoothBandSub ?? 16f;
			if (num3 > 0.5f)
			{
				smoothW = new float[w * h];
				swW = w;
				swH = h;
				if (array != null)
				{
					float[] array2 = WeaponRefine.LoadCutEnds(stack);
					float num4 = refineBalance?.sharpCapSub ?? 3f;
					float val = refineBalance?.sharpFadeSub ?? 8f;
					for (int m = 0; m < smoothW.Length; m++)
					{
						float num5 = (float)Math.Sqrt(array[m]);
						float num6 = 1f - num5 / num3;
						if (num6 <= 0f)
						{
							smoothW[m] = 0f;
							continue;
						}
						if (array2 != null)
						{
							int num7 = m % w;
							int num8 = m / w;
							float num9 = (Math.Min(WeaponRefine.DistPoint(array2[0], array2[1], (float)num7 + 0.5f, (float)num8 + 0.5f), WeaponRefine.DistPoint(array2[2], array2[3], (float)num7 + 0.5f, (float)num8 + 0.5f)) - num4) / Math.Max(1f, val);
							if (num9 < 0f)
							{
								num9 = 0f;
							}
							else if (num9 > 1f)
							{
								num9 = 1f;
							}
							num6 *= num9;
						}
						if (num6 > 1f)
						{
							num6 = 1f;
						}
						smoothW[m] = num6;
					}
				}
			}
		}
		if (cube && list.Count == 0 && cutPlanes.Count == 0)
		{
			QuantizeMaskToVoxels(mask2D);
		}
		List<WeaponRefine.Stroke> list2 = WeaponRefine.LoadStrokes(stack, source, p);
		float[] array3 = null;
		List<float[]> list3 = null;
		try
		{
			list3 = WeaponRefine.LoadEdges(stack, source, p);
			array3 = Field3D.EdgeTaperMap(p, list3);
			if (list3.Count > 0 && capi != null)
			{
				ILogger logger2 = ((ICoreAPI)capi).Logger;
				if (logger2 != null)
				{
					logger2.Notification("[freeforge] 刃线参与建场：{0} 段、总长 {1:0.#} 体素", new object[2]
					{
						list3.Count,
						WeaponRefine.EdgeLengthSub(list3) / 4f
					});
				}
			}
		}
		catch (Exception ex)
		{
			if (capi != null)
			{
				ILogger logger3 = ((ICoreAPI)capi).Logger;
				if (logger3 != null)
				{
					logger3.Warning("[freeforge] 刃线读取失败，按旧外观建场：{0}", new object[1] { ex.Message });
				}
			}
		}
		byte[] array4 = null;
		if (array3 != null && array3.Length != 0)
		{
			float num10 = WeaponBalance.Cfg?.refine?.edgeBandTaper ?? 0.55f;
			array4 = new byte[array3.Length];
			for (int n = 0; n < array3.Length; n++)
			{
				array4[n] = ((array3[n] >= num10) ? ((byte)1) : ((byte)0));
			}
		}
		List<WeaponRefine.CutRec> list4 = list;
		Field3D field3D;
		if (list4.Count <= 0 && mask2D2 == null && array3 == null)
		{
			field3D = ((list2.Count <= 0) ? Field3D.Build(p, mask2D, array, bevelSub, minHalfSub) : Field3D.BuildAnalytic(p, list2, array3));
		}
		else
		{
			field3D = Field3D.BuildAnalyticFromMask(p, mask2D, list4, array3, (!cube) ? (-1) : 0);
			if (capi != null)
			{
				ILogger logger4 = ((ICoreAPI)capi).Logger;
				if (logger4 != null)
				{
					logger4.Notification("[freeforge] 建场：掩码+刀口（刀口 {0} 段、掩码 {1}、折线 {2} 条）", new object[3]
					{
						list4.Count,
						(mask2D2 != null) ? "有" : "无",
						list2.Count
					});
				}
			}
		}
		bool mirroredZ = false;
		try
		{
			if (ShouldMirrorZ(stack, p, list3))
			{
				mirroredZ = true;
				field3D.MirrorZ();
				if (smoothW != null)
				{
					float[] array5 = new float[smoothW.Length];
					for (int num11 = 0; num11 < swH; num11++)
					{
						Array.Copy(smoothW, num11 * swW, array5, (swH - 1 - num11) * swW, swW);
					}
					smoothW = array5;
				}
				if (array4 != null)
				{
					byte[] array6 = new byte[array4.Length];
					int num12 = p.Len * 4;
					int num13 = p.Wid * 4;
					for (int num14 = 0; num14 < num13; num14++)
					{
						Array.Copy(array4, num14 * num12, array6, (num13 - 1 - num14) * num12, num12);
					}
					array4 = array6;
				}
			}
		}
		catch (Exception ex2)
		{
			if (capi != null)
			{
				ILogger logger5 = ((ICoreAPI)capi).Logger;
				if (logger5 != null)
				{
					logger5.Warning("[freeforge] 刃口朝向镜像失败，按原样建场：{0}", new object[1] { ex2.Message });
				}
			}
		}
		if (cube)
		{
			MeshData cubes = EmitCubes(capi, stack, p, field3D, num);
			return ApplyCutPlanes(capi, stack, p, cubes, mirroredZ);
		}
		int w2 = field3D.W;
		int h2 = field3D.H;
		int d = field3D.D;
		int num15 = w2 - 1;
		int num16 = h2 - 1;
		int num17 = d - 1;
		int num18 = num15 * num16 * num17;
		float[] array7 = new float[num18 * 3];
		float[] array8 = new float[num18 * 3];
		bool[] array9 = new bool[num18];
		float[] array10 = new float[8];
		for (int num19 = 0; num19 < num15; num19++)
		{
			for (int num20 = 0; num20 < num16; num20++)
			{
				for (int num21 = 0; num21 < num17; num21++)
				{
					GetCorners(field3D, num19, num20, num21, array10);
					int num22 = 0;
					float num23 = 0f;
					float num24 = 0f;
					float num25 = 0f;
					for (int num26 = 0; num26 < 12; num26++)
					{
						int num27 = EdgeCorner[num26, 0];
						int num28 = EdgeCorner[num26, 1];
						float num29 = array10[num27];
						float num30 = array10[num28];
						if (num29 < 0f != num30 < 0f)
						{
							float num31 = num29 / (num29 - num30);
							Vec3f val2 = CornerOffset[num27];
							Vec3f val3 = CornerOffset[num28];
							num23 += val2.X + num31 * (val3.X - val2.X);
							num24 += val2.Y + num31 * (val3.Y - val2.Y);
							num25 += val2.Z + num31 * (val3.Z - val2.Z);
							num22++;
						}
					}
					if (num22 != 0)
					{
						num23 /= (float)num22;
						num24 /= (float)num22;
						num25 /= (float)num22;
						int num32 = CellIndex(num19, num20, num21, num15, num16);
						array7[num32 * 3] = ((float)num19 - 0.5f + num23) / 64f;
						array7[num32 * 3 + 1] = 0.625f + ((float)(p.MinY * 4 + num20) - 0.5f + num24) / 64f;
						array7[num32 * 3 + 2] = ((float)num21 - 0.5f + num25) / 64f;
						array9[num32] = true;
						NormalAt(field3D, num19, num20, num21, num32, array8);
					}
				}
			}
		}
		int num33 = Math.Max(0, (mask2D2 != null) ? SmoothIterationsRefined : SmoothIterations);
		if (num33 > 0)
		{
			float[] array11 = new float[num18 * 3];
			int[] array12 = new int[num18];
			for (int num34 = 0; num34 < num33; num34++)
			{
				Array.Copy(array7, array11, array7.Length);
				Array.Clear(array12, 0, array12.Length);
				for (int num35 = 0; num35 < num15; num35++)
				{
					for (int num36 = 0; num36 < num16; num36++)
					{
						for (int num37 = 0; num37 < num17; num37++)
						{
							int num38 = CellIndex(num35, num36, num37, num15, num16);
							if (array9[num38])
							{
								if (num35 > 0)
								{
									Link(num38, CellIndex(num35 - 1, num36, num37, num15, num16), array11, array12, array7, array9);
								}
								if (num35 < num15 - 1)
								{
									Link(num38, CellIndex(num35 + 1, num36, num37, num15, num16), array11, array12, array7, array9);
								}
								if (num36 > 0)
								{
									Link(num38, CellIndex(num35, num36 - 1, num37, num15, num16), array11, array12, array7, array9);
								}
								if (num36 < num16 - 1)
								{
									Link(num38, CellIndex(num35, num36 + 1, num37, num15, num16), array11, array12, array7, array9);
								}
								if (num37 > 0)
								{
									Link(num38, CellIndex(num35, num36, num37 - 1, num15, num16), array11, array12, array7, array9);
								}
								if (num37 < num17 - 1)
								{
									Link(num38, CellIndex(num35, num36, num37 + 1, num15, num16), array11, array12, array7, array9);
								}
							}
						}
					}
				}
				for (int num39 = 0; num39 < num15; num39++)
				{
					for (int num40 = 0; num40 < num16; num40++)
					{
						for (int num41 = 0; num41 < num17; num41++)
						{
							int num42 = CellIndex(num39, num40, num41, num15, num16);
							if (array9[num42] && array12[num42] != 0 && num39 != 0 && num39 != num15 - 1)
							{
								float num43 = ColumnWeight(num39, num41);
								if (!(num43 <= 0.001f))
								{
									float num44 = array12[num42] + 1;
									float num45 = num43 * 0.5f;
									array7[num42 * 3] = array7[num42 * 3] * (1f - num45) + array11[num42 * 3] / num44 * num45;
									array7[num42 * 3 + 1] = array7[num42 * 3 + 1] * (1f - num45) + array11[num42 * 3 + 1] / num44 * num45;
									array7[num42 * 3 + 2] = array7[num42 * 3 + 2] * (1f - num45) + array11[num42 * 3 + 2] / num44 * num45;
								}
							}
						}
					}
				}
			}
		}
		if (num < 0.999f)
		{
			float num46 = 0.625f + (float)(p.MinY + p.MaxY + 1) * 0.5f / 16f;
			for (int num47 = 0; num47 < num18; num47++)
			{
				if (array9[num47])
				{
					array7[num47 * 3 + 1] = num46 + (array7[num47 * 3 + 1] - num46) * num;
				}
			}
		}
		int num48 = 0;
		for (int num49 = 0; num49 < num15; num49++)
		{
			for (int num50 = 1; num50 < num16; num50++)
			{
				for (int num51 = 1; num51 < num17; num51++)
				{
					if (SignChange(field3D, num49, num50, num51, 1, 0, 0))
					{
						num48++;
					}
				}
			}
		}
		for (int num52 = 1; num52 < num15; num52++)
		{
			for (int num53 = 0; num53 < num16; num53++)
			{
				for (int num54 = 1; num54 < num17; num54++)
				{
					if (SignChange(field3D, num52, num53, num54, 0, 1, 0))
					{
						num48++;
					}
				}
			}
		}
		for (int num55 = 1; num55 < num15; num55++)
		{
			for (int num56 = 1; num56 < num16; num56++)
			{
				for (int num57 = 0; num57 < num17; num57++)
				{
					if (SignChange(field3D, num55, num56, num57, 0, 0, 1))
					{
						num48++;
					}
				}
			}
		}
		if (num48 == 0)
		{
			return null;
		}
		TextureAtlasPosition val4 = AtlasPosition(capi, stack);
		if (val4 == null)
		{
			return null;
		}
		float num58 = val4.x2 - val4.x1;
		int width = ((ITextureAtlasAPI)capi.BlockTextureAtlas).Size.Width;
		int height = ((ITextureAtlasAPI)capi.BlockTextureAtlas).Size.Height;
		float tileU = num58;
		float tileV = val4.y2 - val4.y1;
		float flipU = 2f / (float)width;
		float flipV = 2f / (float)height;
		MeshData val5 = new MeshData(4 * num48, 6 * num48, false, true, true, true);
		val5.XyzFaces = new byte[num48];
		val5.XyzFacesCount = num48;
		CustomMeshDataPartByte val6 = new CustomMeshDataPartByte();
		val6.Conversion = (DataConversion)1;
		((CustomMeshDataPart<byte>)(object)val6).Count = 4 * num48;
		((CustomMeshDataPart<byte>)(object)val6).InterleaveSizes = new int[1] { 1 };
		((CustomMeshDataPart<byte>)(object)val6).InterleaveOffsets = new int[1];
		((CustomMeshDataPart<byte>)(object)val6).InterleaveStride = 1;
		((CustomMeshDataPart<byte>)(object)val6).Values = new byte[4 * num48];
		CustomMeshDataPartByte customBytes = val6;
		val5.CustomBytes = customBytes;
		int vOut = 0;
		int iOut = 0;
		float[] array13 = new float[num18 * 3];
		int[] array14 = new int[4 * num48];
		QuadCtx q = new QuadCtx
		{
			Mesh = val5,
			Vert = array7,
			Has = array9,
			Normals = array8,
			Packed = p,
			Tex = val4,
			TileU = tileU,
			TileV = tileV,
			FlipU = flipU,
			FlipV = flipV,
			CX = num15,
			CY = num16,
			CZ = num17,
			SmoothW = smoothW,
			SW = swW,
			SH = swH,
			NormalAcc = array13,
			ViCell = array14,
			EdgeBand = array4,
			EdgeLS = p.Len * 4,
			EdgeWS = p.Wid * 4,
			EdgeUOff = 0f
		};
		for (int num59 = 0; num59 < num15; num59++)
		{
			for (int num60 = 1; num60 < num16; num60++)
			{
				for (int num61 = 1; num61 < num17; num61++)
				{
					if (SignChange(field3D, num59, num60, num61, 1, 0, 0))
					{
						EmitQuad(ref q, ref vOut, ref iOut, CellIndex(num59, num60 - 1, num61 - 1, num15, num16), CellIndex(num59, num60, num61 - 1, num15, num16), CellIndex(num59, num60, num61, num15, num16), CellIndex(num59, num60 - 1, num61, num15, num16), 0, field3D.At(num59, num60, num61), field3D.At(num59 + 1, num60, num61));
					}
				}
			}
		}
		for (int num62 = 1; num62 < num15; num62++)
		{
			for (int num63 = 0; num63 < num16; num63++)
			{
				for (int num64 = 1; num64 < num17; num64++)
				{
					if (SignChange(field3D, num62, num63, num64, 0, 1, 0))
					{
						EmitQuad(ref q, ref vOut, ref iOut, CellIndex(num62 - 1, num63, num64 - 1, num15, num16), CellIndex(num62, num63, num64 - 1, num15, num16), CellIndex(num62, num63, num64, num15, num16), CellIndex(num62 - 1, num63, num64, num15, num16), 1, field3D.At(num62, num63, num64), field3D.At(num62, num63 + 1, num64));
					}
				}
			}
		}
		for (int num65 = 1; num65 < num15; num65++)
		{
			for (int num66 = 1; num66 < num16; num66++)
			{
				for (int num67 = 0; num67 < num17; num67++)
				{
					if (SignChange(field3D, num65, num66, num67, 0, 0, 1))
					{
						EmitQuad(ref q, ref vOut, ref iOut, CellIndex(num65 - 1, num66 - 1, num67, num15, num16), CellIndex(num65, num66 - 1, num67, num15, num16), CellIndex(num65, num66, num67, num15, num16), CellIndex(num65 - 1, num66, num67, num15, num16), 2, field3D.At(num65, num66, num67), field3D.At(num65, num66, num67 + 1));
					}
				}
			}
		}
		val5.VerticesCount = vOut;
		val5.IndicesCount = iOut;
		for (int num68 = 0; num68 < num18; num68++)
		{
			float num69 = array13[num68 * 3];
			float num70 = array13[num68 * 3 + 1];
			float num71 = array13[num68 * 3 + 2];
			float num72 = (float)Math.Sqrt(num69 * num69 + num70 * num70 + num71 * num71);
			if (!(num72 < 1E-06f))
			{
				array13[num68 * 3] = num69 / num72;
				array13[num68 * 3 + 1] = num70 / num72;
				array13[num68 * 3 + 2] = num71 / num72;
			}
		}
		for (int num73 = 0; num73 < vOut; num73++)
		{
			int num74 = array14[num73];
			val5.Flags[num73] = VertexFlags.PackNormal((double)array13[num74 * 3], (double)array13[num74 * 3 + 1], (double)array13[num74 * 3 + 2]);
		}
		return ApplyCutPlanes(capi, stack, p, val5, mirroredZ);
		float ColumnWeight(int num76, int num78)
		{
			if (smoothW == null)
			{
				return 0f;
			}
			int num75 = num76;
			int num77 = num78;
			if (num75 < 0)
			{
				num75 = 0;
			}
			if (num75 >= swW)
			{
				num75 = swW - 1;
			}
			if (num77 < 0)
			{
				num77 = 0;
			}
			if (num77 >= swH)
			{
				num77 = swH - 1;
			}
			return smoothW[num77 * swW + num75];
		}
	}

	/// <summary>
	/// 体素形变渲染：把 1/64 场当成体素数组，只在"实心格里挨着空格"处出一张方块面。
	/// 一格 = 1/4 体素，所以最细的台阶是四分之一体素；法线按面算，光是硬的，没有曲面过渡带。
	/// 刃口楔形、整体敲薄都靠场的值表达，压薄仍绕料的中性层做，所以"变薄"和"形变"能同时成立。
	/// 走这条路时贴图只有一张、UV 是平面投影，不会再有曲面网格的串号 / 碎面问题。
	/// </summary>
	/// <summary>
	/// 把这一件的俯视剖面打进日志（每件一次）：上面是体素本身有几格厚，
	/// 下面是 1/64 的场在对应 4x4 子格里实际有几格有料。
	/// 两段一比就知道"锤出来的形状是没进体素，还是进了体素却被场吃掉了"。
	/// </summary>
	private static void LogCubeProfile(ICoreClientAPI capi, ItemStack stack, Packed p, Field3D f)
	{
		if (capi == null || !p.Valid || f == null)
		{
			return;
		}
		StringBuilder stringBuilder = new StringBuilder();
		InlineArray4<object> buffer = default;
		buffer[0] = p.Len;
		buffer[1] = p.Wid;
		buffer[2] = p.Thk;
		buffer[3] = ThinRatio(stack, p);
		stringBuilder.AppendFormat("len={0} wid={1} thk={2} thin={3:0.##}", (ReadOnlySpan<object?>)buffer).Append('\n');
		stringBuilder.Append("voxels:").Append('\n');
		for (int num = p.Wid - 1; num >= 0; num--)
		{
			for (int i = 0; i < p.Len; i++)
			{
				int num2 = 0;
				for (int j = 0; j < p.DimY; j++)
				{
					if (p.Voxels[i, j, num] != 0)
					{
						num2++;
					}
				}
				stringBuilder.Append((num2 <= 0) ? '.' : ((char)(48 + Math.Min(num2, 9))));
			}
			stringBuilder.Append('\n');
		}
		stringBuilder.Append("field:").Append('\n');
		for (int num3 = p.Wid - 1; num3 >= 0; num3--)
		{
			for (int k = 0; k < p.Len; k++)
			{
				int num4 = 0;
				for (int l = 0; l < 4; l++)
				{
					for (int m = 0; m < 4; m++)
					{
						for (int n = 0; n < f.H; n++)
						{
							if (f.At(k * 4 + m + 1, n, num3 * 4 + l + 1) > 0f)
							{
								num4++;
							}
						}
					}
				}
				stringBuilder.Append((num4 <= 0) ? '.' : ((char)(48 + Math.Min(9, 1 + num4 / 4))));
			}
			stringBuilder.Append('\n');
		}
		string[] array = new string[6] { "cube-prof-", null, null, null, null, null };
		object obj;
		if (stack == null)
		{
			obj = null;
		}
		else
		{
			CollectibleObject collectible = stack.Collectible;
			if (collectible == null)
			{
				obj = null;
			}
			else
			{
				AssetLocation code = ((RegistryObject)collectible).Code;
				obj = ((code != null) ? code.Path : null);
			}
		}
		if (obj == null)
		{
			obj = "?";
		}
		array[1] = (string)obj;
		array[2] = "-";
		array[3] = p.Len.ToString();
		array[4] = "x";
		array[5] = p.Wid.ToString();
		Diag.Log(capi, string.Concat(array), "\n" + stringBuilder.ToString());
	}

	/// <summary>
	/// 体素形变渲染（原版外观）：一个体素 = 一个方块，只剔除看不见的面。
	/// 形状完全来自存下来的体素本身 —— 不建距离场、不做刃口收薄、不平滑轮廓，
	/// 所以锤出来的刀茎、宽窄台阶、只有 1 格宽的东西都原样保留。
	/// 敲薄（thin）与分区旋转只作用在整块上，不改形状。
	/// </summary>
	private static MeshData EmitVoxelBoxes(ICoreClientAPI capi, ItemStack stack, Packed p, float thin)
	{
		//IL_03da: Unknown result type (might be due to invalid IL or missing references)
		//IL_03e1: Expected Obj, but got Unknown
		//IL_03fa: Unknown result type (might be due to invalid IL or missing references)
		//IL_0401: Expected Obj, but got Unknown
		//IL_0404: Unknown result type (might be due to invalid IL or missing references)
		TextureAtlasPosition val = AtlasPosition(capi, stack);
		if (val == null)
		{
			return null;
		}
		int width = ((ITextureAtlasAPI)capi.BlockTextureAtlas).Size.Width;
		int height = ((ITextureAtlasAPI)capi.BlockTextureAtlas).Size.Height;
		float num = val.x2 - val.x1;
		float num2 = val.y2 - val.y1;
		float num3 = 2f / (float)width;
		float num4 = 2f / (float)height;
		int dx = p.DimX;
		int dy = p.DimY;
		int dz = p.DimZ;
		float num5 = 0.625f + (float)(p.MinY + p.MaxY + 1) * 0.5f / 16f;
		List<WeaponSections.Sec> list = null;
		try
		{
			list = WeaponSections.Load(stack);
		}
		catch
		{
			list = null;
		}
		if (list != null && list.Count == 0)
		{
			list = null;
		}
		SecXform[] array = ((list != null) ? SecTree.Spaces(list) : null);
		int num6 = 0;
		for (int i = 0; i < dx; i++)
		{
			for (int j = 0; j < dy; j++)
			{
				for (int k = 0; k < dz; k++)
				{
					if (p.Voxels[i, j, k] == 0)
					{
						continue;
					}
					int num7 = 0;
					for (int l = 0; l < 6; l++)
					{
						if (!Vox(i + ((l == 0) ? (-1) : ((l == 1) ? 1 : 0)), j + ((l == 2) ? (-1) : ((l == 3) ? 1 : 0)), k + ((l == 4) ? (-1) : ((l == 5) ? 1 : 0))))
						{
							num7++;
						}
					}
					num6 += num7;
					if (array != null)
					{
						float x = ((float)i + 0.5f) * 4f;
						int num8 = SecTree.DeepestIndex(list, array, x, ((float)k + 0.5f) * 4f);
						if (num8 >= 0 && SecTree.SeamBand(list, num8, x))
						{
							num6 += num7;
						}
					}
				}
			}
		}
		if (num6 == 0)
		{
			return null;
		}
		try
		{
			StringBuilder stringBuilder = new StringBuilder();
			InlineArray5<object> buffer = default;
			buffer[0] = p.Len;
			buffer[1] = p.Wid;
			buffer[2] = p.Thk;
			buffer[3] = thin;
			buffer[4] = num6;
			stringBuilder.AppendFormat("len={0} wid={1} thk={2} thin={3:0.##} faces={4}", (ReadOnlySpan<object?>)buffer).Append('\n');
			for (int num9 = dz - 1; num9 >= 0; num9--)
			{
				for (int m = 0; m < dx; m++)
				{
					int num10 = 0;
					for (int n = 0; n < dy; n++)
					{
						if (p.Voxels[m, n, num9] != 0)
						{
							num10++;
						}
					}
					stringBuilder.Append((num10 <= 0) ? '.' : ((char)(48 + Math.Min(num10, 9))));
				}
				stringBuilder.Append('\n');
			}
			string[] array2 = new string[6] { "vox-prof-", null, null, null, null, null };
			object obj2;
			if (stack == null)
			{
				obj2 = null;
			}
			else
			{
				CollectibleObject collectible = stack.Collectible;
				if (collectible == null)
				{
					obj2 = null;
				}
				else
				{
					AssetLocation code = ((RegistryObject)collectible).Code;
					obj2 = ((code != null) ? code.Path : null);
				}
			}
			if (obj2 == null)
			{
				obj2 = "?";
			}
			array2[1] = (string)obj2;
			array2[2] = "-";
			array2[3] = p.Len.ToString();
			array2[4] = "x";
			array2[5] = p.Wid.ToString();
			Diag.Log(capi, string.Concat(array2), "\n" + stringBuilder.ToString());
		}
		catch
		{
		}
		MeshData val2 = new MeshData(4 * num6, 6 * num6, false, true, true, true);
		val2.XyzFaces = new byte[num6];
		val2.XyzFacesCount = num6;
		CustomMeshDataPartByte val3 = new CustomMeshDataPartByte();
		val3.Conversion = (DataConversion)1;
		((CustomMeshDataPart<byte>)(object)val3).Count = 4 * num6;
		((CustomMeshDataPart<byte>)(object)val3).InterleaveSizes = new int[1] { 1 };
		((CustomMeshDataPart<byte>)(object)val3).InterleaveOffsets = new int[1];
		((CustomMeshDataPart<byte>)(object)val3).InterleaveStride = 1;
		((CustomMeshDataPart<byte>)(object)val3).Values = new byte[4 * num6];
		val2.CustomBytes = val3;
		int num11 = 0;
		int indicesCount = 0;
		int num12 = 0;
		float[] array3 = new float[12];
		for (int num13 = 0; num13 < 2; num13++)
		{
			for (int num14 = 0; num14 < dx; num14++)
			{
				for (int num15 = 0; num15 < dy; num15++)
				{
					for (int num16 = 0; num16 < dz; num16++)
					{
						byte b = p.Voxels[num14, num15, num16];
						if (b == 0)
						{
							continue;
						}
						float num17 = 0.625f + ((float)(num15 - p.MinY) + 0.5f) * 0.0625f;
						float x2 = ((float)num14 + 0.5f) * 4f;
						float z = ((float)num16 + 0.5f) * 4f;
						SecXform secXform = SecXform.Ident;
						if (array != null)
						{
							int num18 = SecTree.DeepestIndex(list, array, x2, z);
							if (num18 >= 0)
							{
								if (num13 == 1)
								{
									if (!SecTree.SeamBand(list, num18, x2))
									{
										continue;
									}
									secXform = array[list[num18].Parent];
								}
								else
								{
									secXform = array[num18];
								}
							}
							else if (num13 == 1)
							{
								continue;
							}
						}
						else if (num13 == 1)
						{
							continue;
						}
						SecXform secXform2 = secXform.Scaled(1f / 64f);
						float num19 = ((float)num14 + 0.5f) * 0.0625f;
						float num20 = ((float)num16 + 0.5f) * 0.0625f;
						byte b2 = 0;
						if (b != 1)
						{
							b2 = (byte)GameMath.Clamp(10 * (Math.Abs(num14 - 8) + Math.Abs(num16 - 8) + Math.Abs(num15 - 2)), 100, 250);
						}
						for (int num21 = 0; num21 < 6; num21++)
						{
							if (Vox(num14 + ((num21 == 0) ? (-1) : ((num21 == 1) ? 1 : 0)), num15 + ((num21 == 2) ? (-1) : ((num21 == 3) ? 1 : 0)), num16 + ((num21 == 4) ? (-1) : ((num21 == 5) ? 1 : 0))))
							{
								continue;
							}
							int num22 = ((num21 >= 2) ? ((num21 < 4) ? 1 : 2) : 0);
							float num23 = (((num21 & 1) == 0) ? (-1f) : 1f);
							int num24 = ((num22 == 0) ? 2 : 0);
							int num25 = ((num22 != 1) ? 1 : 2);
							for (int num26 = 0; num26 < 4; num26++)
							{
								float num27 = ((num26 == 1 || num26 == 2) ? (1f / 32f) : (-1f / 32f));
								float num28 = ((num26 >= 2) ? (1f / 32f) : (-1f / 32f));
								float num29 = num19;
								float num30 = num17;
								float num31 = num20;
								switch (num22)
								{
								case 0:
									num29 += num23 * (1f / 32f);
									break;
								case 1:
									num30 += num23 * (1f / 32f);
									break;
								default:
									num31 += num23 * (1f / 32f);
									break;
								}
								switch (num24)
								{
								case 0:
									num29 += num27;
									break;
								case 1:
									num30 += num27;
									break;
								default:
									num31 += num27;
									break;
								}
								switch (num25)
								{
								case 0:
									num29 += num28;
									break;
								case 1:
									num30 += num28;
									break;
								default:
									num31 += num28;
									break;
								}
								array3[num26 * 3] = num29;
								array3[num26 * 3 + 1] = num30;
								array3[num26 * 3 + 2] = num31;
							}
							if (!secXform2.IsIdent)
							{
								for (int num32 = 0; num32 < 4; num32++)
								{
									secXform2.Apply(array3[num32 * 3], array3[num32 * 3 + 2], out var ox, out var oz);
									array3[num32 * 3] = ox;
									array3[num32 * 3 + 2] = oz;
								}
							}
							float num33 = array3[3] - array3[0];
							float num34 = array3[4] - array3[1];
							float num35 = array3[5] - array3[2];
							float num36 = array3[6] - array3[0];
							float num37 = array3[7] - array3[1];
							float num38 = array3[8] - array3[2];
							float num39 = num34 * num38 - num35 * num37;
							float num40 = num35 * num36 - num33 * num38;
							float num41 = num33 * num37 - num34 * num36;
							float num42 = ((num22 == 0) ? num23 : 0f);
							float num43 = ((num22 == 1) ? num23 : 0f);
							float num44 = ((num22 == 2) ? num23 : 0f);
							if (num39 * num42 + num40 * num43 + num41 * num44 < 0f)
							{
								for (int num45 = 0; num45 < 3; num45++)
								{
									float num46 = array3[3 + num45];
									array3[3 + num45] = array3[9 + num45];
									array3[9 + num45] = num46;
								}
							}
							int num47 = num11;
							float num48 = 0f;
							float num49 = 0f;
							for (int num50 = 0; num50 < 4; num50++)
							{
								num48 += num24 switch
								{
									1 => array3[num50 * 3 + 1], 
									0 => array3[num50 * 3], 
									_ => array3[num50 * 3 + 2], 
								};
								num49 += num25 switch
								{
									1 => array3[num50 * 3 + 1], 
									0 => array3[num50 * 3], 
									_ => array3[num50 * 3 + 2], 
								};
							}
							num48 *= 0.25f;
							num49 *= 0.25f;
							float num51 = Frac(num48 / 1f);
							float num52 = Frac(num49 / 1f);
							float num53 = val.x1 + 0.5f * num3 + num51 * (num - num3);
							float num54 = val.y1 + 0.5f * num4 + num52 * (num2 - num4);
							for (int num55 = 0; num55 < 4; num55++)
							{
								int num56 = num11 + num55;
								float num57 = array3[num55 * 3];
								float num58 = array3[num55 * 3 + 1];
								float num59 = array3[num55 * 3 + 2];
								if (thin < 0.999f)
								{
									num58 = num5 + (num58 - num5) * thin;
								}
								val2.xyz[num56 * 3] = num57;
								val2.xyz[num56 * 3 + 1] = num58;
								val2.xyz[num56 * 3 + 2] = num59;
								val2.Flags[num56] = VertexFlags.PackNormal((double)num42, (double)num43, (double)num44);
								val2.Uv[num56 * 2] = num53;
								val2.Uv[num56 * 2 + 1] = num54;
								((CustomMeshDataPart<byte>)(object)val2.CustomBytes).Values[num56] = b2;
								val2.Rgba[num56 * 4] = byte.MaxValue;
								val2.Rgba[num56 * 4 + 1] = byte.MaxValue;
								val2.Rgba[num56 * 4 + 2] = byte.MaxValue;
								val2.Rgba[num56 * 4 + 3] = byte.MaxValue;
							}
							val2.AddTextureId(val.atlasTextureId);
							val2.XyzFaces[num12++] = num22 switch
							{
								1 => ((num23 > 0f) ? BlockFacing.UP : BlockFacing.DOWN).MeshDataIndex, 
								0 => ((num23 > 0f) ? BlockFacing.EAST : BlockFacing.WEST).MeshDataIndex, 
								_ => ((num23 > 0f) ? BlockFacing.SOUTH : BlockFacing.NORTH).MeshDataIndex, 
							};
							val2.Indices[indicesCount++] = num47;
							val2.Indices[indicesCount++] = num47 + 1;
							val2.Indices[indicesCount++] = num47 + 2;
							val2.Indices[indicesCount++] = num47;
							val2.Indices[indicesCount++] = num47 + 2;
							val2.Indices[indicesCount++] = num47 + 3;
							num11 += 4;
						}
					}
				}
			}
		}
		val2.VerticesCount = num11;
		val2.IndicesCount = indicesCount;
		return val2;
		bool Vox(int num60, int y, int num61)
		{
			if (num60 >= 0 && y >= 0 && num61 >= 0 && num60 < dx && y < dy && num61 < dz)
			{
				return p.Voxels[num60, y, num61] != 0;
			}
			return false;
		}
	}

	/// <summary>方块外观：一格一个 1/4 体素的小方块，只发看得见的面，离刀口一格以内的顶点往线上贴。</summary>
	private static MeshData EmitCubes(ICoreClientAPI capi, ItemStack stack, Packed p, Field3D f, float thin)
	{
		//IL_0261: Unknown result type (might be due to invalid IL or missing references)
		//IL_0268: Expected Obj, but got Unknown
		//IL_0281: Unknown result type (might be due to invalid IL or missing references)
		//IL_0288: Expected Obj, but got Unknown
		//IL_028b: Unknown result type (might be due to invalid IL or missing references)
		LogCubeProfile(capi, stack, p, f);
		TextureAtlasPosition val = AtlasPosition(capi, stack);
		if (val == null)
		{
			return null;
		}
		int width = ((ITextureAtlasAPI)capi.BlockTextureAtlas).Size.Width;
		int height = ((ITextureAtlasAPI)capi.BlockTextureAtlas).Size.Height;
		float num = val.x2 - val.x1;
		float num2 = val.y2 - val.y1;
		float num3 = 2f / (float)width;
		float num4 = 2f / (float)height;
		int w = f.W;
		int h = f.H;
		int d = f.D;
		float num5 = 0.625f + (float)(p.MinY + p.MaxY + 1) * 0.5f / 16f;
		List<WeaponRefine.CutRec> list = WeaponRefine.LoadCuts(stack);
		List<WeaponSections.Sec> list2 = null;
		try
		{
			list2 = WeaponSections.Load(stack);
		}
		catch
		{
			list2 = null;
		}
		if (list2 != null && list2.Count == 0)
		{
			list2 = null;
		}
		SecXform[] array = ((list2 != null) ? SecTree.Spaces(list2) : null);
		int num6 = 0;
		for (int i = 0; i < w; i++)
		{
			for (int j = 0; j < h; j++)
			{
				for (int k = 0; k < d; k++)
				{
					if (f.At(i, j, k) <= 0f)
					{
						continue;
					}
					int num7 = 0;
					if (i <= 0 || f.At(i - 1, j, k) <= 0f)
					{
						num7++;
					}
					if (i >= w - 1 || f.At(i + 1, j, k) <= 0f)
					{
						num7++;
					}
					if (j <= 0 || f.At(i, j - 1, k) <= 0f)
					{
						num7++;
					}
					if (j >= h - 1 || f.At(i, j + 1, k) <= 0f)
					{
						num7++;
					}
					if (k <= 0 || f.At(i, j, k - 1) <= 0f)
					{
						num7++;
					}
					if (k >= d - 1 || f.At(i, j, k + 1) <= 0f)
					{
						num7++;
					}
					num6 += num7;
					if (array != null)
					{
						float x = (float)i - 0.5f;
						int num8 = SecTree.DeepestIndex(list2, array, x, (float)k - 0.5f);
						if (num8 >= 0 && SecTree.SeamBand(list2, num8, x))
						{
							num6 += num7;
						}
					}
				}
			}
		}
		if (num6 == 0)
		{
			return null;
		}
		MeshData val2 = new MeshData(4 * num6, 6 * num6, false, true, true, true);
		val2.XyzFaces = new byte[num6];
		val2.XyzFacesCount = num6;
		CustomMeshDataPartByte val3 = new CustomMeshDataPartByte();
		val3.Conversion = (DataConversion)1;
		((CustomMeshDataPart<byte>)(object)val3).Count = 4 * num6;
		((CustomMeshDataPart<byte>)(object)val3).InterleaveSizes = new int[1] { 1 };
		((CustomMeshDataPart<byte>)(object)val3).InterleaveOffsets = new int[1];
		((CustomMeshDataPart<byte>)(object)val3).InterleaveStride = 1;
		((CustomMeshDataPart<byte>)(object)val3).Values = new byte[4 * num6];
		val2.CustomBytes = val3;
		int num9 = 0;
		int indicesCount = 0;
		int num10 = 0;
		float[] array2 = new float[12];
		for (int l = 0; l < 2; l++)
		{
			for (int m = 0; m < w; m++)
			{
				for (int n = 0; n < h; n++)
				{
					for (int num11 = 0; num11 < d; num11++)
					{
						if (f.At(m, n, num11) <= 0f)
						{
							continue;
						}
						float num12 = 0.625f + ((float)(p.MinY * 4 + n) - 0.5f) * (1f / 64f);
						float x2 = (float)m - 0.5f;
						float z = (float)num11 - 0.5f;
						SecXform secXform = SecXform.Ident;
						if (array != null)
						{
							int num13 = SecTree.DeepestIndex(list2, array, x2, z);
							if (num13 >= 0)
							{
								if (l == 1)
								{
									if (!SecTree.SeamBand(list2, num13, x2))
									{
										continue;
									}
									secXform = array[list2[num13].Parent];
								}
								else
								{
									secXform = array[num13];
								}
							}
							else if (l == 1)
							{
								continue;
							}
						}
						else if (l == 1)
						{
							continue;
						}
						SecXform secXform2 = secXform.Scaled(1f / 64f);
						float num14 = ((float)m - 0.5f) * (1f / 64f);
						float num15 = ((float)num11 - 0.5f) * (1f / 64f);
						int num16 = Clamp((int)Math.Floor(num14 * 16f), 0, Math.Max(0, p.Len - 1));
						int num17 = Clamp((int)Math.Floor(num15 * 16f), 0, Math.Max(0, p.Wid - 1));
						int num18 = Clamp((int)Math.Floor((num12 - 0.625f) * 16f) - p.MinY, 0, Math.Max(0, p.Thk - 1));
						byte b = VoxelAt(p, num16, num18, num17);
						byte b2 = 0;
						if (b != 0 && b != 1)
						{
							b2 = (byte)GameMath.Clamp(10 * (Math.Abs(num16 - 8) + Math.Abs(num17 - 8) + Math.Abs(num18 - 2)), 100, 250);
						}
						for (int num19 = 0; num19 < 6; num19++)
						{
							int num20 = m + ((num19 == 0) ? (-1) : ((num19 == 1) ? 1 : 0));
							int num21 = n + ((num19 == 2) ? (-1) : ((num19 == 3) ? 1 : 0));
							int num22 = num11 + ((num19 == 4) ? (-1) : ((num19 == 5) ? 1 : 0));
							if (num20 >= 0 && num21 >= 0 && num22 >= 0 && num20 < w && num21 < h && num22 < d && !(f.At(num20, num21, num22) <= 0f))
							{
								continue;
							}
							int num23 = ((num19 >= 2) ? ((num19 < 4) ? 1 : 2) : 0);
							float num24 = (((num19 & 1) == 0) ? (-1f) : 1f);
							int num25 = ((num23 == 0) ? 2 : 0);
							int num26 = ((num23 != 1) ? 1 : 2);
							for (int num27 = 0; num27 < 4; num27++)
							{
								float num28 = ((num27 == 1 || num27 == 2) ? (1f / 128f) : (-1f / 128f));
								float num29 = ((num27 >= 2) ? (1f / 128f) : (-1f / 128f));
								float num30 = num14;
								float num31 = num12;
								float num32 = num15;
								switch (num23)
								{
								case 0:
									num30 += num24 * (1f / 128f);
									break;
								case 1:
									num31 += num24 * (1f / 128f);
									break;
								default:
									num32 += num24 * (1f / 128f);
									break;
								}
								switch (num25)
								{
								case 0:
									num30 += num28;
									break;
								case 1:
									num31 += num28;
									break;
								default:
									num32 += num28;
									break;
								}
								switch (num26)
								{
								case 0:
									num30 += num29;
									break;
								case 1:
									num31 += num29;
									break;
								default:
									num32 += num29;
									break;
								}
								if (list.Count > 0)
								{
									float wx = num30 / (1f / 64f) + 0.5f;
									float wz = num32 / (1f / 64f) + 0.5f;
									WeaponRefine.SnapToCut(list, ref wx, ref wz);
									num30 = (wx - 0.5f) * (1f / 64f);
									num32 = (wz - 0.5f) * (1f / 64f);
								}
								array2[num27 * 3] = num30;
								array2[num27 * 3 + 1] = num31;
								array2[num27 * 3 + 2] = num32;
							}
							if (!secXform2.IsIdent)
							{
								for (int num33 = 0; num33 < 4; num33++)
								{
									secXform2.Apply(array2[num33 * 3], array2[num33 * 3 + 2], out var ox, out var oz);
									array2[num33 * 3] = ox;
									array2[num33 * 3 + 2] = oz;
								}
							}
							float num34 = array2[3] - array2[0];
							float num35 = array2[4] - array2[1];
							float num36 = array2[5] - array2[2];
							float num37 = array2[6] - array2[0];
							float num38 = array2[7] - array2[1];
							float num39 = array2[8] - array2[2];
							float num40 = num35 * num39 - num36 * num38;
							float num41 = num36 * num37 - num34 * num39;
							float num42 = num34 * num38 - num35 * num37;
							float num43 = ((num23 == 0) ? num24 : 0f);
							float num44 = ((num23 == 1) ? num24 : 0f);
							float num45 = ((num23 == 2) ? num24 : 0f);
							if (num40 * num43 + num41 * num44 + num42 * num45 < 0f)
							{
								for (int num46 = 0; num46 < 3; num46++)
								{
									float num47 = array2[3 + num46];
									array2[3 + num46] = array2[9 + num46];
									array2[9 + num46] = num47;
								}
							}
							int num48 = num9;
							float num49 = 0f;
							float num50 = 0f;
							for (int num51 = 0; num51 < 4; num51++)
							{
								num49 += num25 switch
								{
									1 => array2[num51 * 3 + 1], 
									0 => array2[num51 * 3], 
									_ => array2[num51 * 3 + 2], 
								};
								num50 += num26 switch
								{
									1 => array2[num51 * 3 + 1], 
									0 => array2[num51 * 3], 
									_ => array2[num51 * 3 + 2], 
								};
							}
							num49 *= 0.25f;
							num50 *= 0.25f;
							float num52 = Frac(num49 / 1f);
							float num53 = Frac(num50 / 1f);
							float num54 = val.x1 + 0.5f * num3 + num52 * (num - num3);
							float num55 = val.y1 + 0.5f * num4 + num53 * (num2 - num4);
							for (int num56 = 0; num56 < 4; num56++)
							{
								int num57 = num9 + num56;
								float num58 = array2[num56 * 3];
								float num59 = array2[num56 * 3 + 1];
								float num60 = array2[num56 * 3 + 2];
								if (thin < 0.999f)
								{
									num59 = num5 + (num59 - num5) * thin;
								}
								val2.xyz[num57 * 3] = num58;
								val2.xyz[num57 * 3 + 1] = num59;
								val2.xyz[num57 * 3 + 2] = num60;
								val2.Flags[num57] = VertexFlags.PackNormal((double)num43, (double)num44, (double)num45);
								val2.Uv[num57 * 2] = num54;
								val2.Uv[num57 * 2 + 1] = num55;
								((CustomMeshDataPart<byte>)(object)val2.CustomBytes).Values[num57] = b2;
								val2.Rgba[num57 * 4] = byte.MaxValue;
								val2.Rgba[num57 * 4 + 1] = byte.MaxValue;
								val2.Rgba[num57 * 4 + 2] = byte.MaxValue;
								val2.Rgba[num57 * 4 + 3] = byte.MaxValue;
							}
							val2.AddTextureId(val.atlasTextureId);
							val2.XyzFaces[num10++] = num23 switch
							{
								1 => ((num24 > 0f) ? BlockFacing.UP : BlockFacing.DOWN).MeshDataIndex, 
								0 => ((num24 > 0f) ? BlockFacing.EAST : BlockFacing.WEST).MeshDataIndex, 
								_ => ((num24 > 0f) ? BlockFacing.SOUTH : BlockFacing.NORTH).MeshDataIndex, 
							};
							val2.Indices[indicesCount++] = num48;
							val2.Indices[indicesCount++] = num48 + 1;
							val2.Indices[indicesCount++] = num48 + 2;
							val2.Indices[indicesCount++] = num48;
							val2.Indices[indicesCount++] = num48 + 2;
							val2.Indices[indicesCount++] = num48 + 3;
							num9 += 4;
						}
					}
				}
			}
		}
		val2.VerticesCount = num9;
		val2.IndicesCount = indicesCount;
		return val2;
	}

	/// <summary>取小数部分（UV 按 0.25 格平铺时用）。</summary>
	private static float Frac(float v)
	{
		return v - (float)Math.Floor(v);
	}

	/// <summary>立方体下标 → 数组索引（含四周留一圈空样本的偏移）。</summary>
	private static int CellIndex(int i, int j, int k, int CX, int CY)
	{
		return i + j * CX + k * CX * CY;
	}

	/// <summary>这一格的这条棱上，两端的场值是不是异号（有等值面穿过）。</summary>
	private static bool SignChange(Field3D f, int i, int j, int k, int dx, int dy, int dz)
	{
		return f.At(i, j, k) < 0f != f.At(i + dx, j + dy, k + dz) < 0f;
	}

	/// <summary>取立方体 8 个角的场值，按 CornerOffset 的顺序填进 outp。</summary>
	private static void GetCorners(Field3D f, int i, int j, int k, float[] outp)
	{
		outp[0] = f.At(i, j, k);
		outp[1] = f.At(i + 1, j, k);
		outp[2] = f.At(i, j + 1, k);
		outp[3] = f.At(i + 1, j + 1, k);
		outp[4] = f.At(i, j, k + 1);
		outp[5] = f.At(i + 1, j, k + 1);
		outp[6] = f.At(i, j + 1, k + 1);
		outp[7] = f.At(i + 1, j + 1, k + 1);
	}

	/// <summary>顶点法线 = 距离场梯度（负号省掉：料外为正，梯度自然朝外）。</summary>
	private static void NormalAt(Field3D f, int i, int j, int k, int ci, float[] outp)
	{
		float num = f.At(i + 1, j, k) - f.At(i, j, k);
		float num2 = f.At(i, j + 1, k) - f.At(i, j, k);
		float num3 = f.At(i, j, k + 1) - f.At(i, j, k);
		float num4 = (float)Math.Sqrt(num * num + num2 * num2 + num3 * num3);
		if (num4 < 1E-06f)
		{
			num = 0f;
			num2 = 1f;
			num3 = 0f;
			num4 = 1f;
		}
		outp[ci * 3] = num / num4;
		outp[ci * 3 + 1] = num2 / num4;
		outp[ci * 3 + 2] = num3 / num4;
	}

	/// <summary>四边形要不要发：按四个角的场值算权重，决定面朝哪、是不是该由相邻格来发。</summary>
	private static float QuadWeight(QuadCtx q, int c0, int c1, int c2, int c3)
	{
		if (q.SmoothW == null || q.SW <= 0)
		{
			return 0f;
		}
		int[] array = new int[4] { c0, c1, c2, c3 };
		float num = 0f;
		int num2 = q.CX * q.CY;
		for (int i = 0; i < 4; i++)
		{
			int num3 = array[i] % q.CX;
			int num4 = array[i] / num2;
			if (num3 < 0)
			{
				num3 = 0;
			}
			if (num3 >= q.SW)
			{
				num3 = q.SW - 1;
			}
			if (num4 < 0)
			{
				num4 = 0;
			}
			if (num4 >= q.SH)
			{
				num4 = q.SH - 1;
			}
			float num5 = q.SmoothW[num4 * q.SW + num3];
			if (num5 > num)
			{
				num = num5;
			}
		}
		return num;
	}

	/// <summary>往 MeshData 里塞一个四边形（4 个独立顶点 + 6 个索引）。</summary>
	/// <summary>
	/// 这个四边形是不是落在刃带里：四个 cell 对应的那一列有任意一个是刃带就算。
	/// cell 序号拆成 (i,j,k) 后，掩码列坐标是 (i-1, k-1)。
	/// </summary>
	private static bool OnEdgeBand(QuadCtx q, int c0, int c1, int c2, int c3)
	{
		if (q.EdgeBand == null || q.EdgeLS <= 0 || q.EdgeWS <= 0)
		{
			return false;
		}
		if (!BandAt(q, c0) && !BandAt(q, c1) && !BandAt(q, c2))
		{
			return BandAt(q, c3);
		}
		return true;
	}

	/// <summary>这一格是不是落在收薄带（刃口/斜面）里。</summary>
	private static bool BandAt(QuadCtx q, int cell)
	{
		int num = cell % q.CX;
		int num2 = cell / q.CX / q.CY;
		int num3 = num - 1;
		int num4 = num2 - 1;
		if (num3 < 0 || num4 < 0 || num3 >= q.EdgeLS || num4 >= q.EdgeWS)
		{
			return false;
		}
		return q.EdgeBand[num3 + num4 * q.EdgeLS] != 0;
	}

	/// <summary>发一个四边形：四点互不重合 + 6 个索引（引擎按 4 顶点读顶点光照，重合会导致只画一半）。</summary>
	private static void EmitQuad(ref QuadCtx q, ref int vOut, ref int iOut, int c0, int c1, int c2, int c3, int axis, float fa, float fb)
	{
		if (!q.Has[c0] || !q.Has[c1] || !q.Has[c2] || !q.Has[c3])
		{
			return;
		}
		float num = ((axis == 0) ? ((float)Math.Sign(fb - fa)) : 0f);
		float num2 = ((axis == 1) ? ((float)Math.Sign(fb - fa)) : 0f);
		float num3 = ((axis == 2) ? ((float)Math.Sign(fb - fa)) : 0f);
		float num4 = q.Vert[c1 * 3] - q.Vert[c0 * 3];
		float num5 = q.Vert[c1 * 3 + 1] - q.Vert[c0 * 3 + 1];
		float num6 = q.Vert[c1 * 3 + 2] - q.Vert[c0 * 3 + 2];
		float num7 = q.Vert[c2 * 3] - q.Vert[c0 * 3];
		float num8 = q.Vert[c2 * 3 + 1] - q.Vert[c0 * 3 + 1];
		float num9 = q.Vert[c2 * 3 + 2] - q.Vert[c0 * 3 + 2];
		float num10 = num5 * num9 - num6 * num8;
		float num11 = num6 * num7 - num4 * num9;
		float num12 = num4 * num8 - num5 * num7;
		if (num10 * num + num11 * num2 + num12 * num3 < 0f)
		{
			int num13 = c1;
			c1 = c3;
			c3 = num13;
			num10 = 0f - num10;
			num11 = 0f - num11;
			num12 = 0f - num12;
		}
		q.NormalAcc[c0 * 3] += num10;
		q.NormalAcc[c0 * 3 + 1] += num11;
		q.NormalAcc[c0 * 3 + 2] += num12;
		q.NormalAcc[c1 * 3] += num10;
		q.NormalAcc[c1 * 3 + 1] += num11;
		q.NormalAcc[c1 * 3 + 2] += num12;
		q.NormalAcc[c2 * 3] += num10;
		q.NormalAcc[c2 * 3 + 1] += num11;
		q.NormalAcc[c2 * 3 + 2] += num12;
		q.NormalAcc[c3 * 3] += num10;
		q.NormalAcc[c3 * 3 + 1] += num11;
		q.NormalAcc[c3 * 3 + 2] += num12;
		int num14 = vOut;
		int[] array = new int[4] { c0, c1, c2, c3 };
		float num15 = Math.Abs(num10);
		float num16 = Math.Abs(num11);
		float num17 = Math.Abs(num12);
		int num18 = ((!(num15 >= num16) || !(num15 >= num17)) ? ((num16 >= num17) ? 1 : 2) : 0);
		float num19 = QuadWeight(q, c0, c1, c2, c3);
		float num20 = ((q.EdgeUOff > 0f && OnEdgeBand(q, c0, c1, c2, c3)) ? q.EdgeUOff : 0f);
		for (int i = 0; i < 4; i++)
		{
			int num21 = array[i];
			int num22 = vOut + i;
			MeshData mesh = q.Mesh;
			float num23 = q.Vert[num21 * 3];
			float num24 = q.Vert[num21 * 3 + 1];
			float num25 = q.Vert[num21 * 3 + 2];
			mesh.xyz[num22 * 3] = num23;
			mesh.xyz[num22 * 3 + 1] = num24;
			mesh.xyz[num22 * 3 + 2] = num25;
			if (num19 < 0.15f)
			{
				mesh.Flags[num22] = VertexFlags.PackNormal((double)num10, (double)num11, (double)num12);
			}
			else
			{
				mesh.Flags[num22] = VertexFlags.PackNormal((double)q.Normals[num21 * 3], (double)q.Normals[num21 * 3 + 1], (double)q.Normals[num21 * 3 + 2]);
			}
			if (q.ViCell != null)
			{
				q.ViCell[num22] = num21;
			}
			float num26 = ((num18 == 0) ? num25 : num23);
			float num27 = ((num18 == 1) ? num25 : num24);
			float num28 = Frac(num26 / 0.25f);
			float num29 = Frac(num27 / 0.25f);
			mesh.Uv[num22 * 2] = q.Tex.x1 + num20 + 0.5f * q.FlipU + num28 * (q.TileU - q.FlipU);
			mesh.Uv[num22 * 2 + 1] = q.Tex.y1 + 0.5f * q.FlipV + num29 * (q.TileV - q.FlipV);
			int num30 = Clamp((int)Math.Floor(num23 * 16f), 0, q.Packed.Len - 1);
			int num31 = Clamp((int)Math.Floor(num25 * 16f), 0, q.Packed.Wid - 1);
			int num32 = Clamp((int)Math.Floor((num24 - 0.625f) * 16f) - q.Packed.MinY, 0, q.Packed.Thk - 1);
			byte b = VoxelAt(q.Packed, num30, num32, num31);
			byte b2 = 0;
			if (b != 0 && b != 1)
			{
				b2 = (byte)GameMath.Clamp(10 * (Math.Abs(num30 - 8) + Math.Abs(num31 - 8) + Math.Abs(num32 - 2)), 100, 250);
			}
			((CustomMeshDataPart<byte>)(object)mesh.CustomBytes).Values[num22] = b2;
			mesh.Rgba[num22 * 4] = byte.MaxValue;
			mesh.Rgba[num22 * 4 + 1] = byte.MaxValue;
			mesh.Rgba[num22 * 4 + 2] = byte.MaxValue;
			mesh.Rgba[num22 * 4 + 3] = byte.MaxValue;
		}
		q.Mesh.AddTextureId(q.Tex.atlasTextureId);
		byte b3 = axis switch
		{
			1 => ((num2 > 0f) ? BlockFacing.UP : BlockFacing.DOWN).MeshDataIndex, 
			0 => ((num > 0f) ? BlockFacing.EAST : BlockFacing.WEST).MeshDataIndex, 
			_ => ((num3 > 0f) ? BlockFacing.SOUTH : BlockFacing.NORTH).MeshDataIndex, 
		};
		q.Mesh.XyzFaces[q.QuadIndex++] = b3;
		q.Mesh.Indices[iOut++] = num14;
		q.Mesh.Indices[iOut++] = num14 + 1;
		q.Mesh.Indices[iOut++] = num14 + 2;
		q.Mesh.Indices[iOut++] = num14;
		q.Mesh.Indices[iOut++] = num14 + 2;
		q.Mesh.Indices[iOut++] = num14 + 3;
		vOut += 4;
	}

	/// <summary>取体素材质（0 = 空，1 = 正常，2 及以上 = 渣）。界外按空处理。</summary>
	private static byte VoxelAt(Packed p, int vx, int vy, int vz)
	{
		int num = p.MinY + vy;
		if (vx < 0 || vz < 0 || num < 0 || vx >= p.DimX || num >= p.DimY || vz >= p.DimZ)
		{
			return 0;
		}
		return p.Voxels[vx, num, vz];
	}

	/// <summary>夹到闭区间。</summary>
	private static int Clamp(int v, int lo, int hi)
	{
		if (v >= lo)
		{
			if (v <= hi)
			{
				return v;
			}
			return hi;
		}
		return lo;
	}

	/// <summary>读这件武器的金属种类（属性里的 metal，缺省铁）。</summary>
	private static string MetalOf(ItemStack stack)
	{
		string text = null;
		stack?.Collectible?.Variant?.TryGetValue("metal", out text);
		if (string.IsNullOrEmpty(text))
		{
			text = "iron";
		}
		return text;
	}

	/// <summary>从方块图集里取这件武器的贴图位置（按金属种类选）。</summary>
	private static TextureAtlasPosition AtlasPosition(ICoreClientAPI capi, ItemStack stack)
	{
		//IL_0012: Unknown result type (might be due to invalid IL or missing references)
		//IL_001c: Expected Obj, but got Unknown
		string text = MetalOf(stack);
		try
		{
			Block block = ((IWorldAccessor)capi.World).GetBlock(new AssetLocation("ingotpile"));
			if (block == null)
			{
				return null;
			}
			return capi.BlockTextureAtlas.GetPosition(block, text, false);
		}
		catch
		{
			return null;
		}
	}

	/// <summary>顶点合并：把 to 并进 from，累加坐标与度数，最后取平均（平滑迭代用）。</summary>
	private static void Link(int from, int to, float[] sum, int[] deg, float[] vert, bool[] has)
	{
		if (to >= 0 && to < has.Length && has[to])
		{
			sum[from * 3] += vert[to * 3];
			sum[from * 3 + 1] += vert[to * 3 + 1];
			sum[from * 3 + 2] += vert[to * 3 + 2];
			deg[from]++;
		}
	}

	/// <summary>
	/// 几何哈希：同形状、同材质、同模式、同倍率 → 同一份网格。
	/// 用 FNV-1a 走一遍打包后的体素，比逐字节比较便宜得多。
	/// </summary>
	public static string Hash(Packed p, string mode)
	{
		uint num = 2166136261u;
		byte[,,] voxels = p.Voxels;
		int length = voxels.GetLength(0);
		int length2 = voxels.GetLength(1);
		int length3 = voxels.GetLength(2);
		for (int i = 0; i < length; i++)
		{
			for (int j = 0; j < length2; j++)
			{
				for (int k = 0; k < length3; k++)
				{
					num = (num ^ voxels[i, j, k]) * 16777619;
				}
			}
		}
		num = (num ^ (uint)p.Len) * 16777619;
		num = (num ^ (uint)p.Wid) * 16777619;
		num = (num ^ (uint)p.Thk) * 16777619;
		num = (num ^ (uint)Math.Round(p.Size * 1000f)) * 16777619;
		return ((num ^ (uint)((!(mode == "smooth")) ? 1 : 7)) * 16777619).ToString("x8");
	}

	/// <summary>
	/// 几何层：体素 → 打包 → 1/64 掩码 → 距离场 → 网格。
	/// 纯计算，不往存档里写任何东西。
	/// 坐标约定与 <see cref="ItemWorkItem.GenMesh"/> 保持一致：
	///   x 从 0 起（长度轴）、z 从 0 起（宽度轴）、y 从 0.625 起（厚度轴），每体素 1/16 格。
	/// 缩放与对齐仍由 <see cref="ItemForgedWeapon"/> 负责，这一层只管"长什么样"。
	/// </summary>
	static WeaponGeometry()
	{
		//IL_003b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0041: Expected Obj, but got Unknown
		//IL_0052: Unknown result type (might be due to invalid IL or missing references)
		//IL_0058: Expected Obj, but got Unknown
		//IL_0069: Unknown result type (might be due to invalid IL or missing references)
		//IL_006f: Expected Obj, but got Unknown
		//IL_0080: Unknown result type (might be due to invalid IL or missing references)
		//IL_0086: Expected Obj, but got Unknown
		//IL_0097: Unknown result type (might be due to invalid IL or missing references)
		//IL_009d: Expected Obj, but got Unknown
		//IL_00ae: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b4: Expected Obj, but got Unknown
		//IL_00c5: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cb: Expected Obj, but got Unknown
		//IL_00dc: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e2: Expected Obj, but got Unknown
	}
}
