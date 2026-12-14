using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Freeforge;

public class GuiElementRefinePreview : GuiElement
{
	private enum Giz
	{
		None,
		Body,
		MoveX,
		MoveZ,
		MovePlane,
		Rotate
	}

	private readonly GuiElementRefineCanvas src;

	/// <summary>直接提交（划线裁切第三下 = 确认）。</summary>
	public Action OnSubmit;

	/// <summary>切割点或待确认平面变化时通知面板刷新状态行。</summary>
	public Action OnCutChanged;

	private const int SS = 2;

	private const int BW = 1248;

	private const int BH = 530;

	private const int OutW = 624;

	private const int OutH = 265;

	private readonly int[] pix = new int[165360];

	private readonly int[] big = new int[661440];

	private readonly float[] zbuf = new float[661440];

	private LoadedTexture tex;

	private bool dirty = true;

	private float yaw = -36f;

	private float pitch = 38f;

	private float zoom = 1f;

	private float panX;

	private float panY;

	private int lastX;

	private int lastY;

	private int downX;

	private int downY;

	public RefineMode Mode;

	private bool orbiting;

	private bool panning;

	private bool orbitMoved;

	private bool opDragging;

	private Giz opGiz;

	private bool opMoved;

	private bool opSel;

	private bool eraseOn = true;

	private bool edgePaintOn = true;

	private bool paintLastOk;

	private int paintLastX;

	private int paintLastZ;

	private bool strokeChanged;

	private const float BufPerPx = 1.3333334f;

	private const float GizLen = 122.66667f;

	private const float GizRing = 82.66667f;

	private const float GizPick = 17.333334f;

	private const float GizConeL = 32f;

	private const float GizConeR = 14.666667f;

	private float grabX;

	private float grabZ;

	private float axisT0;

	private float axisBaseX;

	private float axisBaseZ;

	private Giz hoverGiz;

	private float hoverPx;

	private float hoverPy;

	private bool hoverOk;

	private bool hoverCellOk;

	private int hoverGx;

	private int hoverGz;

	private float cosY;

	private float sinY;

	private float cosP;

	private float sinP;

	private float pscale;

	private float mcx;

	private float mcy;

	private float mcz;

	private readonly float[] vx2 = new float[64];

	private readonly float[] vy2 = new float[64];

	private readonly float[] vz2 = new float[64];

	private readonly bool[] cov = new bool[16];

	private readonly bool[] used = new bool[16];

	private readonly float[] covF = new float[16];

	private readonly bool[] part = new bool[16];

	/// <summary>当前这个箱子的覆盖度（刀口切到一半的格子画成半透明，边缘才是一条直边）。</summary>
	private float boxCov = 1f;

	private readonly List<float[]> boxes = new List<float[]>();

	/// <summary>当前这一批方块要不要洗色（选中的分区）。</summary>
	private int boxTint;

	private float boxTintK;

	private int curSec = -1;

	private bool pressOnSection;

	private SecXform curXf = SecXform.Ident;

	private bool opRotating => opGiz == Giz.Rotate;

	private float RingY => (float)src.ThkSub + 0.5f;

	/// <summary>预览空间点。</summary>
	private class V3
	{
		public float X;

		public float Y;

		public float Z;

		public V3(float x, float y, float z)
		{
			X = x;
			Y = y;
			Z = z;
		}
	}

	private sealed class FacePoly
	{
		public List<V3> Verts;

		public float Nx;

		public float Ny;

		public float Nz;
	}

	/// <summary>已提交平面（预览坐标，保留侧为正）。</summary>
	private readonly List<PlaneCut.Plane> committedPlanes = new List<PlaneCut.Plane>();

	/// <summary>本次绘制生效的全部平面（已提交 + 正在预览的这一刀）。</summary>
	private readonly List<PlaneCut.Plane> renderPlanes = new List<PlaneCut.Plane>();

	private const float PlaneEps = 1E-05f;

	/// <summary>平面切割操作：已点选的点数（0/1/2）。</summary>
	private int cutPointCount;

	private V3 cutP1Preview;

	private V3 cutP2Preview;

	private float cutP1Mx;

	private float cutP1My;

	private float cutP1Mz;

	private float cutP2Mx;

	private float cutP2My;

	private float cutP2Mz;

	/// <summary>由两点和当前视线确定、尚未定向的平面（模型空间）。</summary>
	private PlaneCut.Plane pendingBasePlane;

	/// <summary>鼠标停在删除侧时定向后的平面（保留侧为正，模型空间）。</summary>
	private PlaneCut.Plane pendingPlane;

	private bool hasPendingPlane;

	/// <summary>已点选的切割点数（0 = 未开始，1 = 有起点，2 = 有终点、等待确认）。</summary>
	public int CutPointCount => cutPointCount;

	/// <summary>两点已定、鼠标已选好删除侧，可以确认切割。</summary>
	public bool CutReady => cutPointCount >= 2 && hasPendingPlane;

	/// <summary>当前待确认平面会删掉多少个子格（状态行用）。</summary>
	public int CutRemovedCount => ((cutPointCount >= 2 && hasPendingPlane) ? src.CountPlaneRemoved(pendingPlane) : 0);

	/// <summary>当前待确认平面（模型空间，保留侧为正）。</summary>
	public PlaneCut.Plane PendingPlane => pendingPlane;

	public GuiElementRefinePreview(ICoreClientAPI capi, ElementBounds bounds, GuiElementRefineCanvas src)
		: base(capi, bounds)
	{
		this.src = src;
	}

	/// <summary>造型或视角变了就把图重画一次（不是每帧都算）。</summary>
	public void Invalidate()
	{
		dirty = true;
	}

	public override void RenderInteractiveElements(float deltaTime)
	{
		//IL_00ef: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f9: Expected Obj, but got Unknown
		float num = (float)base.Bounds.renderX;
		float num2 = (float)base.Bounds.renderY;
		float num3 = (float)base.Bounds.OuterWidth;
		float num4 = (float)base.Bounds.OuterHeight;
		base.api.Render.RenderRectangle(num, num2, 51f, num3, num4, -15394788);
		if (dirty)
		{
			dirty = false;
			try
			{
				Rebuild();
			}
			catch (Exception ex)
			{
				((ICoreAPI)base.api).Logger.Warning("[freeforge] 三维预览重建失败: " + ex.Message);
			}
		}
		if (tex != null && tex.TextureId > 0)
		{
			base.api.Render.Render2DTexture(tex.TextureId, num + 3f, num2 + 3f, num3 - 6f, num4 - 6f, 51.5f, new Vec4f(1f, 1f, 1f, 1f));
		}
		if (hoverOk && !orbiting && !panning && Mode != RefineMode.None)
		{
			BufToScreen(hoverPx, hoverPy, num, num2, num3, num4, out var sx, out var sy);
			int num5;
			if (Mode == RefineMode.Erase)
			{
				num5 = -34197;
			}
			else
			{
				num5 = ((Mode == RefineMode.Section) ? (-7347969) : (-11702));
			}
			base.api.Render.RenderRectangle(sx - 6f, sy - 1f, 53f, 12f, 2f, num5);
			base.api.Render.RenderRectangle(sx - 1f, sy - 6f, 53f, 2f, 12f, num5);
			base.api.Render.RenderRectangle(sx - 2f, sy - 2f, 53.5f, 4f, 4f, -1);
		}
		if (opSel && src.GetSelRect(out var x, out var z, out var x2, out var z2))
		{
			int color = -7347969;
			SecXform xf = src.SpaceAt(src.SelSpace);
			List<float> list = new List<float>();
			List<float> list2 = new List<float>();
			EdgeBuf(xf, x, z, x2 + 1, z, list, list2);
			EdgeBuf(xf, x2 + 1, z, x2 + 1, z2 + 1, list, list2);
			EdgeBuf(xf, x2 + 1, z2 + 1, x, z2 + 1, list, list2);
			EdgeBuf(xf, x, z2 + 1, x, z, list, list2);
			for (int i = 0; i + 1 < list.Count; i++)
			{
				BufToScreen(list[i], list2[i], num, num2, num3, num4, out var sx2, out var sy2);
				BufToScreen(list[i + 1], list2[i + 1], num, num2, num3, num4, out var sx3, out var sy3);
				DrawLine2D(sx2, sy2, sx3, sy3, 53f, color, 2f);
			}
		}
		if (Mode == RefineMode.Section && src.SelectedSection != null && opRotating)
		{
			HandleScreen(src.SelectedSection, out var sx4, out var sy4);
			base.api.Render.RenderRectangle(sx4 + 14f, sy4 - 8f, 55f, 8f, 16f, -11702);
		}
		if (Mode == RefineMode.Edge && hoverCellOk && !orbiting && !panning && ((GuiElement)this).IsPositionInside(base.api.Input.MouseX, base.api.Input.MouseY))
		{
			CellScreen(hoverGx, hoverGz, out var sx5, out var sy5);
			float num6 = 7f;
			base.api.Render.RenderRectangle(sx5 - num6, sy5 - num6, 53.2f, num6 * 2f, num6 * 2f, 1442824778);
			int num7 = -520109494;
			base.api.Render.RenderRectangle(sx5 - num6, sy5 - num6, 53.3f, num6 * 2f, 2f, num7);
			base.api.Render.RenderRectangle(sx5 - num6, sy5 + num6 - 2f, 53.3f, num6 * 2f, 2f, num7);
			base.api.Render.RenderRectangle(sx5 - num6, sy5 - num6, 53.3f, 2f, num6 * 2f, num7);
			base.api.Render.RenderRectangle(sx5 + num6 - 2f, sy5 - num6, 53.3f, 2f, num6 * 2f, num7);
		}
		if (Mode == RefineMode.Cut && cutPointCount > 0)
		{
			float[] mxs = new float[2];
			float[] mys = new float[2];
			for (int j = 0; j < cutPointCount && j < 2; j++)
			{
				V3 pp = ((j == 0) ? cutP1Preview : cutP2Preview);
				Project(pp.X, pp.Y, pp.Z, out var bx6, out var by6, out var _);
				BufToScreen(bx6, by6, num, num2, num3, num4, out mxs[j], out mys[j]);
				int num8 = ((j == 0) ? (-11702) : (-8396662));
				base.api.Render.RenderRectangle(mxs[j] - 8f, mys[j] - 8f, 53.4f, 16f, 16f, -1340860388);
				base.api.Render.RenderRectangle(mxs[j] - 6f, mys[j] - 6f, 53.5f, 12f, 12f, num8);
				base.api.Render.RenderRectangle(mxs[j] - 2f, mys[j] - 2f, 53.6f, 4f, 4f, -1);
			}
			if (cutPointCount >= 2)
			{
				DrawLine2D(mxs[0], mys[0], mxs[1], mys[1], 53.45f, -11702, 2f);
			}
		}
		int num9 = -12827314;
		base.api.Render.RenderRectangle(num, num2, 52f, num3, 2f, num9);
		base.api.Render.RenderRectangle(num, num2 + num4 - 2f, 52f, num3, 2f, num9);
		base.api.Render.RenderRectangle(num, num2, 52f, 2f, num4, num9);
		base.api.Render.RenderRectangle(num + num3 - 2f, num2, 52f, 2f, num4, num9);
		if (orbiting)
		{
			base.api.Render.RenderRectangle(num + num3 - 26f, num2 + 8f, 52.5f, 18f, 18f, -2130726073);
		}
	}

	/// <summary>某一格的格子中心 → 屏幕坐标（按它所在那一层摆、贴着料顶面）。</summary>
	private void CellScreen(int gx, int gz, out float sx, out float sy)
	{
		float ox = (float)gx + 0.5f;
		float oz = (float)gz + 0.5f;
		float num = src.TopAt(ox, oz);
		if (src.Sections != null && src.Sections.Count > 0)
		{
			SecXform[] array = src.Spaces();
			int num2 = SecTree.DeepestIndex(src.Sections, array, ox, oz);
			if (num2 >= 0 && num2 < array.Length)
			{
				array[num2].Apply(ox, oz, out ox, out oz);
			}
		}
		Project(ox, num + 0.8f, oz, out var sx2, out var sy2, out var _);
		BufToScreen(sx2, sy2, (float)base.Bounds.renderX, (float)base.Bounds.renderY, (float)base.Bounds.OuterWidth, (float)base.Bounds.OuterHeight, out sx, out sy);
	}

	/// <summary>缓冲像素坐标 → 屏幕坐标。</summary>
	private void BufToScreen(float bx, float by, float x, float y, float w, float h, out float sx, out float sy)
	{
		sx = x + 3f + bx / 1248f * (w - 6f);
		sy = y + 3f + by / 530f * (h - 6f);
	}

	private void DrawLine2D(float x0, float y0, float x1, float y1, float z, int color, float thick)
	{
		float num = x1 - x0;
		float num2 = y1 - y0;
		int num3 = (int)Math.Ceiling(Math.Max(Math.Abs(num), Math.Abs(num2))) + 1;
		if (num3 < 1)
		{
			num3 = 1;
		}
		if (num3 > 2000)
		{
			num3 = 2000;
		}
		for (int i = 0; i < num3; i++)
		{
			float num4 = ((num3 <= 1) ? 0f : ((float)i / (float)(num3 - 1)));
			base.api.Render.RenderRectangle(x0 + num * num4, y0 + num2 * num4, z, thick, thick, color);
		}
	}

	private void Rebuild()
	{
		//IL_02f7: Unknown result type (might be due to invalid IL or missing references)
		//IL_0301: Expected Obj, but got Unknown
		float num = yaw * (float)Math.PI / 180f;
		cosY = (float)Math.Cos(num);
		sinY = (float)Math.Sin(num);
		num = pitch * (float)Math.PI / 180f;
		cosP = (float)Math.Cos(num);
		sinP = (float)Math.Sin(num);
		mcx = (float)src.Gw * 0.5f;
		mcz = (float)src.Gh * 0.5f;
		mcy = (float)src.ThkSub * 0.5f;
		float num2 = (float)src.Gw * 0.5f;
		float num3 = (float)src.ThkSub * 0.5f;
		float num4 = (float)src.Gh * 0.5f;
		float num5 = Math.Abs(cosY) * num2 + Math.Abs(sinY) * num4;
		float num6 = Math.Abs(sinY) * num2 + Math.Abs(cosY) * num4;
		float num7 = Math.Abs(cosP) * num3 + Math.Abs(sinP) * num6;
		if (num5 < 1f)
		{
			num5 = 1f;
		}
		if (num7 < 1f)
		{
			num7 = 1f;
		}
		pscale = Math.Min(596f / num5, 237f / num7) * zoom;
		for (int i = 0; i < 530; i++)
		{
			int num8 = LerpColor(-15197151, -13946568, (float)i / 530f);
			int num9 = i * 1248;
			for (int j = 0; j < 1248; j++)
			{
				big[num9 + j] = num8;
				zbuf[num9 + j] = float.MaxValue;
			}
		}
		GridPass();
		RefreshPlanes();
		boxes.Clear();
		BuildBoxes();
		DrawMarks();
		if (Mode == RefineMode.Section)
		{
			DrawSections();
		}
		for (int k = 0; k < 265; k++)
		{
			for (int l = 0; l < 624; l++)
			{
				int num10 = 0;
				int num11 = 0;
				int num12 = 0;
				for (int m = 0; m < 2; m++)
				{
					for (int n = 0; n < 2; n++)
					{
						int num13 = big[(k * 2 + m) * 1248 + (l * 2 + n)];
						num12 += num13 & 0xFF;
						num11 += (num13 >> 8) & 0xFF;
						num10 += (num13 >> 16) & 0xFF;
					}
				}
				int num14 = 4;
				pix[k * 624 + l] = -16777216 | (num10 / num14 << 16) | (num11 / num14 << 8) | (num12 / num14);
			}
		}
		if (tex == null)
		{
			tex = new LoadedTexture(base.api);
			tex.Width = 624;
			tex.Height = 265;
		}
		base.api.Render.LoadOrUpdateTextureFromBgra(pix, true, 1, ref tex);
	}

	/// <summary>刷新已提交平面（模型空间 → 预览坐标）。</summary>
	private void RefreshCommittedPlanes()
	{
		committedPlanes.Clear();
		for (int i = 0; i < src.Planes.Count; i++)
		{
			committedPlanes.Add(PlaneCut.ToPreview(src.Planes[i], src.MinLo));
		}
	}

	/// <summary>刷新本次绘制要用的平面（已提交 + 待确认）。</summary>
	private void RefreshPlanes()
	{
		RefreshCommittedPlanes();
		renderPlanes.Clear();
		for (int i = 0; i < committedPlanes.Count; i++)
		{
			renderPlanes.Add(committedPlanes[i]);
		}
		if (cutPointCount >= 2 && hasPendingPlane)
		{
			renderPlanes.Add(PlaneCut.ToPreview(pendingPlane, src.MinLo));
		}
	}

	/// <summary>两个 0xAARRGGBB 颜色之间插值（别把通道顺序搞反，反了整块背景会变纯蓝）。</summary>
	private static int LerpColor(int a, int b, float t)
	{
		if (t < 0f)
		{
			t = 0f;
		}
		if (t > 1f)
		{
			t = 1f;
		}
		int num = (a >> 24) & 0xFF;
		int num2 = (a >> 16) & 0xFF;
		int num3 = (a >> 8) & 0xFF;
		int num4 = a & 0xFF;
		int num5 = (b >> 24) & 0xFF;
		int num6 = (b >> 16) & 0xFF;
		int num7 = (b >> 8) & 0xFF;
		int num8 = b & 0xFF;
		int num9 = (int)((float)num + (float)(num5 - num) * t);
		int num10 = (int)((float)num2 + (float)(num6 - num2) * t);
		int num11 = (int)((float)num3 + (float)(num7 - num3) * t);
		int num12 = (int)((float)num4 + (float)(num8 - num4) * t);
		return (num9 << 24) | (num10 << 16) | (num11 << 8) | num12;
	}

	private void Project(float x, float y, float z, out float sx, out float sy, out float d)
	{
		float num = x - mcx;
		float num2 = y - mcy;
		float num3 = z - mcz;
		float num4 = num * cosY - num3 * sinY;
		float num5 = num * sinY + num3 * cosY;
		float num6 = num2 * cosP + num5 * sinP;
		float num7 = (0f - num2) * sinP + num5 * cosP;
		sx = 624f + num4 * pscale + panX;
		sy = 265f - num6 * pscale + panY;
		d = num7;
	}

	/// <summary>
	/// 底面的辅助格线。1 体素一格（4 子格），每 4 体素一条亮的。
	/// 带深度测试：料挡住的格线不画，所以看起来是"铺在地上"而不是浮在模型上。
	/// </summary>
	private void GridPass()
	{
		int gw = src.Gw;
		int gh = src.Gh;
		if (gw > 0 && gh > 0)
		{
			for (int i = 0; i <= gw; i += 4)
			{
				bool flag = i % 16 == 0 || i == gw;
				GridLine(i, 0f, i, gh, flag ? (-4731943) : (-8612955), flag ? 0.42f : 0.2f);
			}
			for (int j = 0; j <= gh; j += 4)
			{
				bool flag2 = j % 16 == 0 || j == gh;
				GridLine(0f, j, gw, j, flag2 ? (-4731943) : (-8612955), flag2 ? 0.42f : 0.2f);
			}
		}
	}

	private void GridLine(float x0, float z0, float x1, float z1, int color, float a)
	{
		float num = x1 - x0;
		float num2 = z1 - z0;
		int num3 = (int)Math.Ceiling(Math.Max(Math.Abs(num), Math.Abs(num2)));
		if (num3 < 1)
		{
			num3 = 1;
		}
		if (num3 > 2048)
		{
			num3 = 2048;
		}
		for (int i = 0; i <= num3; i++)
		{
			float num4 = (float)i / (float)num3;
			Project(x0 + num * num4, 0f, z0 + num2 * num4, out var sx, out var sy, out var d);
			PlotDepth(sx, sy, d, color, a);
		}
	}

	/// <summary>带深度测试的点：比已有的更近才画（用来把格线压在料下面）。</summary>
	private void PlotDepth(float x, float y, float d, int color, float a)
	{
		int num = (int)x;
		int num2 = (int)y;
		for (int i = num2; i <= num2 + 1; i++)
		{
			if (i < 0 || i >= 530)
			{
				continue;
			}
			int num3 = i * 1248;
			for (int j = num; j <= num + 1; j++)
			{
				if (j >= 0 && j < 1248)
				{
					int num4 = num3 + j;
					if (!(d > zbuf[num4]))
					{
						BlendPx(num4, color, a);
						zbuf[num4] = d;
					}
				}
			}
		}
	}

	private void SetCorner(int i, float x, float y, float z)
	{
		if (!curXf.IsIdent)
		{
			curXf.Apply(x, z, out var ox, out var oz);
			x = ox;
			z = oz;
		}
		Project(x, y, z, out vx2[i], out vy2[i], out vz2[i]);
	}

	private void BuildBoxes()
	{
		int gw = src.Gw;
		int voxGw = src.VoxGw;
		int voxGh = src.VoxGh;
		for (int i = 0; i < voxGh; i++)
		{
			for (int j = 0; j < voxGw; j++)
			{
				int num = i * voxGw + j;
				int num2 = src.ColLo[num];
				int num3 = src.ColHi[num];
				if (num2 < 0)
				{
					continue;
				}
				int num4 = 0;
				for (int k = 0; k < 4; k++)
				{
					for (int l = 0; l < 4; l++)
					{
						int i2 = (i * 4 + k) * gw + j * 4 + l;
						bool flag = src.SolidAt(i2);
						covF[k * 4 + l] = (flag ? src.CoverAt(i2) : 0f);
						part[k * 4 + l] = flag && covF[k * 4 + l] < 0.995f;
						cov[k * 4 + l] = flag && !part[k * 4 + l];
						used[k * 4 + l] = false;
						if (flag)
						{
							num4++;
						}
					}
				}
				if (num4 == 0)
				{
					continue;
				}
				float y = (float)(num2 - src.MinLo) * 4f;
				float y2 = (float)(num3 - src.MinLo + 1) * 4f;
				WeaponSections.Sec sec = null;
				curXf = SecXform.Ident;
				curSec = -1;
				SecXform[] array = src.Spaces();
				if (src.Sections != null && src.Sections.Count > 0)
				{
					int num5 = SecTree.DeepestIndex(src.Sections, array, ((float)j + 0.5f) * 4f, ((float)i + 0.5f) * 4f);
					if (num5 >= 0 && num5 < array.Length)
					{
						sec = src.Sections[num5];
						curXf = array[num5];
						curSec = num5;
					}
				}
				boxTint = 0;
				boxTintK = 0f;
				if (Mode == RefineMode.Section && sec != null)
				{
					if (sec == src.SelectedSection)
					{
						boxTint = -24006;
						boxTintK = 0.14f;
					}
					else
					{
						boxTint = -8407297;
						boxTintK = 0.05f;
					}
				}
				bool flag2 = false;
				SecXform secXform = SecXform.Ident;
				int num6 = -1;
				if (curSec >= 0 && curSec < src.Sections.Count)
				{
					WeaponSections.Sec sec2 = src.Sections[curSec];
					if (sec2.Parent >= 0 && sec2.Parent < src.Sections.Count)
					{
						float num7 = (float)j * 4f;
						if (num7 + 4f > (float)sec2.X0 && num7 < (float)sec2.X0 + 4f)
						{
							flag2 = true;
							secXform = array[sec2.Parent];
							num6 = sec2.Parent;
						}
					}
				}
				for (int m = 0; m < 4; m++)
				{
					for (int n = 0; n < 4; n++)
					{
						int num8 = m * 4 + n;
						if (!cov[num8] || used[num8])
						{
							continue;
						}
						int num9;
						for (num9 = m; num9 + 1 < 4 && cov[(num9 + 1) * 4 + n] && !used[(num9 + 1) * 4 + n]; num9++)
						{
						}
						int num10;
						for (num10 = n; num10 + 1 < 4 && RunFree(num10 + 1, m, num9); num10++)
						{
						}
						for (int num11 = m; num11 <= num9; num11++)
						{
							for (int num12 = n; num12 <= num10; num12++)
							{
								used[num11 * 4 + num12] = true;
							}
						}
						if (flag2)
						{
							SecXform secXform2 = curXf;
							int num13 = curSec;
							int num14 = boxTint;
							float num15 = boxTintK;
							curXf = secXform;
							curSec = num6;
							boxTint = 0;
							boxTintK = 0f;
							EmitBox(j * 4 + n, y, i * 4 + m, j * 4 + num10 + 1, y2, i * 4 + num9 + 1);
							curXf = secXform2;
							curSec = num13;
							boxTint = num14;
							boxTintK = num15;
						}
						EmitBox(j * 4 + n, y, i * 4 + m, j * 4 + num10 + 1, y2, i * 4 + num9 + 1);
					}
				}
				for (int num16 = 0; num16 < 4; num16++)
				{
					for (int num17 = 0; num17 < 4; num17++)
					{
						int num18 = num16 * 4 + num17;
						if (part[num18])
						{
							boxCov = covF[num18];
							if (flag2)
							{
								SecXform secXform3 = curXf;
								int num19 = curSec;
								int num20 = boxTint;
								float num21 = boxTintK;
								curXf = secXform;
								curSec = num6;
								boxTint = 0;
								boxTintK = 0f;
								EmitBox(j * 4 + num17, y, i * 4 + num16, j * 4 + num17 + 1, y2, i * 4 + num16 + 1);
								curXf = secXform3;
								curSec = num19;
								boxTint = num20;
								boxTintK = num21;
							}
							EmitBox(j * 4 + num17, y, i * 4 + num16, j * 4 + num17 + 1, y2, i * 4 + num16 + 1);
							boxCov = 1f;
						}
					}
				}
			}
		}
	}

	private bool RunFree(int dx, int dz, int dzEnd)
	{
		for (int i = dz; i <= dzEnd; i++)
		{
			int num = i * 4 + dx;
			if (!cov[num] || used[num])
			{
				return false;
			}
		}
		return true;
	}

	private void EmitBox(float x0, float y0, float z0, float x1, float y1, float z1)
	{
		boxes.Add(new float[11]
		{
			x0, y0, z0, x1, y1, z1, curXf.C, curXf.S, curXf.Tx, curXf.Tz,
			curSec
		});
		if (renderPlanes.Count == 0)
		{
			DrawBoxUnclipped(x0, y0, z0, x1, y1, z1);
			return;
		}
		V3[] c = new V3[8]
		{
			DisplayPoint(x0, y0, z0),
			DisplayPoint(x1, y0, z0),
			DisplayPoint(x1, y1, z0),
			DisplayPoint(x0, y1, z0),
			DisplayPoint(x0, y0, z1),
			DisplayPoint(x1, y0, z1),
			DisplayPoint(x1, y1, z1),
			DisplayPoint(x0, y1, z1)
		};
		bool anySplit = false;
		for (int i = 0; i < renderPlanes.Count; i++)
		{
			float minS = float.MaxValue;
			float maxS = float.MinValue;
			for (int k = 0; k < 8; k++)
			{
				float s = renderPlanes[i].Signed(c[k].X, c[k].Y, c[k].Z);
				if (s < minS)
				{
					minS = s;
				}
				if (s > maxS)
				{
					maxS = s;
				}
			}
			if (maxS <= PlaneEps)
			{
				return;
			}
			if (minS < -PlaneEps)
			{
				anySplit = true;
			}
		}
		if (!anySplit)
		{
			DrawBoxUnclipped(x0, y0, z0, x1, y1, z1);
			return;
		}
		List<FacePoly> faces = new List<FacePoly>(6);
		AddBoxFace(faces, c, 3, 7, 6, 2, 0f, 1f, 0f);
		AddBoxFace(faces, c, 0, 1, 5, 4, 0f, -1f, 0f);
		AddBoxFace(faces, c, 0, 4, 7, 3, -1f, 0f, 0f);
		AddBoxFace(faces, c, 1, 2, 6, 5, 1f, 0f, 0f);
		AddBoxFace(faces, c, 0, 3, 2, 1, 0f, 0f, -1f);
		AddBoxFace(faces, c, 4, 5, 6, 7, 0f, 0f, 1f);
		for (int pi = 0; pi < renderPlanes.Count && faces.Count > 0; pi++)
		{
			faces = ClipPolyhedron(faces, renderPlanes[pi]);
		}
		for (int fi = 0; fi < faces.Count; fi++)
		{
			PaintPoly(faces[fi]);
		}
	}

	private void DrawBoxUnclipped(float x0, float y0, float z0, float x1, float y1, float z1)
	{
		SetCorner(0, x0, y0, z0);
		SetCorner(1, x1, y0, z0);
		SetCorner(2, x1, y1, z0);
		SetCorner(3, x0, y1, z0);
		SetCorner(4, x0, y0, z1);
		SetCorner(5, x1, y0, z1);
		SetCorner(6, x1, y1, z1);
		SetCorner(7, x0, y1, z1);
		Face(3, 7, 6, 2, 0f, 1f, 0f);
		Face(0, 1, 5, 4, 0f, -1f, 0f);
		Face(0, 4, 7, 3, -1f, 0f, 0f);
		Face(1, 2, 6, 5, 1f, 0f, 0f);
		Face(0, 3, 2, 1, 0f, 0f, -1f);
		Face(4, 5, 6, 7, 0f, 0f, 1f);
	}

	private V3 DisplayPoint(float x, float y, float z)
	{
		if (!curXf.IsIdent)
		{
			curXf.Apply(x, z, out var ox, out var oz);
			x = ox;
			z = oz;
		}
		return new V3(x, y, z);
	}

	private void AddBoxFace(List<FacePoly> faces, V3[] c, int a, int b, int cc, int d, float nx, float ny, float nz)
	{
		float wx = curXf.C * nx - curXf.S * nz;
		float wy = ny;
		float wz = curXf.S * nx + curXf.C * nz;
		faces.Add(new FacePoly
		{
			Verts = new List<V3>(4) { c[a], c[b], c[cc], c[d] },
			Nx = wx,
			Ny = wy,
			Nz = wz
		});
	}

	private static List<FacePoly> ClipPolyhedron(List<FacePoly> faces, PlaneCut.Plane plane)
	{
		float minS = float.MaxValue;
		float maxS = float.MinValue;
		for (int i = 0; i < faces.Count; i++)
		{
			List<V3> vs = faces[i].Verts;
			for (int j = 0; j < vs.Count; j++)
			{
				float s = plane.Signed(vs[j].X, vs[j].Y, vs[j].Z);
				if (s < minS)
				{
					minS = s;
				}
				if (s > maxS)
				{
					maxS = s;
				}
			}
		}
		if (maxS <= PlaneEps)
		{
			return new List<FacePoly>();
		}
		if (minS >= -PlaneEps)
		{
			return faces;
		}
		List<FacePoly> result = new List<FacePoly>(faces.Count + 1);
		List<V3> sect = new List<V3>();
		for (int i = 0; i < faces.Count; i++)
		{
			List<V3> vs = faces[i].Verts;
			int n = vs.Count;
			for (int j = 0; j < n; j++)
			{
				V3 a = vs[j];
				V3 b = vs[(j + 1) % n];
				float sa = plane.Signed(a.X, a.Y, a.Z);
				float sb = plane.Signed(b.X, b.Y, b.Z);
				if (Math.Abs(sa) <= PlaneEps)
				{
					AddUniquePoint(sect, a);
				}
				if ((sa > PlaneEps && sb < -PlaneEps) || (sa < -PlaneEps && sb > PlaneEps))
				{
					float t = sa / (sa - sb);
					AddUniquePoint(sect, new V3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t));
				}
			}
			List<V3> clipped = ClipPolyVerts(vs, plane);
			if (clipped.Count >= 3)
			{
				result.Add(new FacePoly
				{
					Verts = clipped,
					Nx = faces[i].Nx,
					Ny = faces[i].Ny,
					Nz = faces[i].Nz
				});
			}
		}
		if (sect.Count >= 3)
		{
			float nx = 0f - plane.Nx;
			float ny = 0f - plane.Ny;
			float nz = 0f - plane.Nz;
			float rx = ((Math.Abs(ny) < 0.9f) ? 0f : 1f);
			float ry = ((Math.Abs(ny) < 0.9f) ? 1f : 0f);
			float rz = 0f;
			float ux = ry * nz - rz * ny;
			float uy = rz * nx - rx * nz;
			float uz = rx * ny - ry * nx;
			float ul = (float)Math.Sqrt(ux * ux + uy * uy + uz * uz);
			if (ul > 1E-06f)
			{
				ux /= ul;
				uy /= ul;
				uz /= ul;
				float vx = ny * uz - nz * uy;
				float vy = nz * ux - nx * uz;
				float vz = nx * uy - ny * ux;
				float cx = 0f;
				float cy = 0f;
				float cz = 0f;
				for (int i = 0; i < sect.Count; i++)
				{
					cx += sect[i].X;
					cy += sect[i].Y;
					cz += sect[i].Z;
				}
				cx /= (float)sect.Count;
				cy /= (float)sect.Count;
				cz /= (float)sect.Count;
				List<KeyValuePair<float, V3>> sorted = new List<KeyValuePair<float, V3>>(sect.Count);
				for (int i = 0; i < sect.Count; i++)
				{
					float dx = sect[i].X - cx;
					float dy = sect[i].Y - cy;
					float dz = sect[i].Z - cz;
					float ang = (float)Math.Atan2(dx * vx + dy * vy + dz * vz, dx * ux + dy * uy + dz * uz);
					sorted.Add(new KeyValuePair<float, V3>(ang, sect[i]));
				}
				sorted.Sort((KeyValuePair<float, V3> a, KeyValuePair<float, V3> b) => a.Key.CompareTo(b.Key));
				List<V3> cap = new List<V3>(sorted.Count);
				for (int i = 0; i < sorted.Count; i++)
				{
					cap.Add(sorted[i].Value);
				}
				result.Add(new FacePoly
				{
					Verts = cap,
					Nx = nx,
					Ny = ny,
					Nz = nz
				});
			}
		}
		return result;
	}

	private static void AddUniquePoint(List<V3> list, V3 p)
	{
		for (int i = 0; i < list.Count; i++)
		{
			float dx = list[i].X - p.X;
			float dy = list[i].Y - p.Y;
			float dz = list[i].Z - p.Z;
			if (dx * dx + dy * dy + dz * dz < 1E-08f)
			{
				return;
			}
		}
		list.Add(p);
	}

	private static List<V3> ClipPolyVerts(List<V3> poly, PlaneCut.Plane plane)
	{
		List<V3> result = new List<V3>(poly.Count + 1);
		int n = poly.Count;
		for (int i = 0; i < n; i++)
		{
			V3 a = poly[i];
			V3 b = poly[(i + 1) % n];
			float sa = plane.Signed(a.X, a.Y, a.Z);
			float sb = plane.Signed(b.X, b.Y, b.Z);
			bool inA = sa >= -PlaneEps;
			bool inB = sb >= -PlaneEps;
			if (inA)
			{
				result.Add(a);
			}
			if (inA != inB)
			{
				float denom = sa - sb;
				float t = ((Math.Abs(denom) < 1E-12f) ? 0.5f : (sa / denom));
				if (t < 0f)
				{
					t = 0f;
				}
				else if (t > 1f)
				{
					t = 1f;
				}
				result.Add(new V3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t));
			}
		}
		List<V3> clean = new List<V3>(result.Count);
		for (int i = 0; i < result.Count; i++)
		{
			if (clean.Count == 0)
			{
				clean.Add(result[i]);
				continue;
			}
			V3 last = clean[clean.Count - 1];
			float dx = last.X - result[i].X;
			float dy = last.Y - result[i].Y;
			float dz = last.Z - result[i].Z;
			if (dx * dx + dy * dy + dz * dz > 1E-10f)
			{
				clean.Add(result[i]);
			}
		}
		if (clean.Count > 1)
		{
			V3 first = clean[0];
			V3 last2 = clean[clean.Count - 1];
			float dx2 = first.X - last2.X;
			float dy2 = first.Y - last2.Y;
			float dz2 = first.Z - last2.Z;
			if (dx2 * dx2 + dy2 * dy2 + dz2 * dz2 <= 1E-10f)
			{
				clean.RemoveAt(clean.Count - 1);
			}
		}
		return clean;
	}

	/// <summary>画一个任意凸多边形面（切割后的面），明暗/背剔与 Face 一致。</summary>
	private void PaintPoly(FacePoly poly)
	{
		float nx = poly.Nx;
		float ny = poly.Ny;
		float nz = poly.Nz;
		float num = nx * cosY - nz * sinY;
		float num2 = nx * sinY + nz * cosY;
		float num3 = ny * cosP + num2 * sinP;
		float num4 = (0f - ny) * sinP + num2 * cosP;
		if (num4 >= 0f)
		{
			return;
		}
		float num5 = -0.42f;
		float num6 = 0.76f;
		float num7 = -0.5f;
		float num8 = (float)Math.Sqrt(num5 * num5 + num6 * num6 + num7 * num7);
		num5 /= num8;
		num6 /= num8;
		num7 /= num8;
		float num9 = num * num5 + num3 * num6 + num4 * num7;
		if (num9 < 0f)
		{
			num9 = 0f;
		}
		float num10 = 0.4f + 0.6f * num9;
		int color = Shade(-3552060, num10);
		if (ny > 0.5f)
		{
			color = Shade(-2565166, Math.Min(1.15f, num10 + 0.06f));
		}
		if (boxTint != 0)
		{
			color = BlendTo(color, boxTint, boxTintK);
		}
		int n = poly.Verts.Count;
		if (n < 3 || n > 64)
		{
			return;
		}
		for (int i = 0; i < n; i++)
		{
			V3 p = poly.Verts[i];
			Project(p.X, p.Y, p.Z, out vx2[i], out vy2[i], out vz2[i]);
		}
		for (int j = 1; j + 1 < n; j++)
		{
			Tri(0, j, j + 1, color);
		}
	}

	private void Face(int a, int b, int c, int d, float nx, float ny, float nz)
	{
		float num = nx * cosY - nz * sinY;
		float num2 = nx * sinY + nz * cosY;
		float num3 = ny * cosP + num2 * sinP;
		float num4 = (0f - ny) * sinP + num2 * cosP;
		if (!(num4 >= 0f))
		{
			float num5 = -0.42f;
			float num6 = 0.76f;
			float num7 = -0.5f;
			float num8 = (float)Math.Sqrt(num5 * num5 + num6 * num6 + num7 * num7);
			num5 /= num8;
			num6 /= num8;
			num7 /= num8;
			float num9 = num * num5 + num3 * num6 + num4 * num7;
			if (num9 < 0f)
			{
				num9 = 0f;
			}
			float num10 = 0.4f + 0.6f * num9;
			int num11 = Shade(-3552060, num10);
			if (ny > 0.5f)
			{
				num11 = Shade(-2565166, Math.Min(1.15f, num10 + 0.06f));
			}
			if (boxTint != 0)
			{
				num11 = BlendTo(num11, boxTint, boxTintK);
			}
			Tri(a, b, c, num11);
			Tri(a, c, d, num11);
		}
	}

	/// <summary>把已有的明暗色往某个色调上拉，保留原亮度层次。</summary>
	private static int BlendTo(int a, int b, float t)
	{
		int num = (a >> 16) & 0xFF;
		int num2 = (a >> 8) & 0xFF;
		int num3 = a & 0xFF;
		int num4 = (b >> 16) & 0xFF;
		int num5 = (b >> 8) & 0xFF;
		int num6 = b & 0xFF;
		int num7 = (int)((float)num + (float)(num4 - num) * t);
		int num8 = (int)((float)num2 + (float)(num5 - num2) * t);
		int num9 = (int)((float)num3 + (float)(num6 - num3) * t);
		return -16777216 | (num7 << 16) | (num8 << 8) | num9;
	}

	private static int Shade(int rgb, float k)
	{
		int num = (int)((float)((rgb >> 16) & 0xFF) * k);
		int num2 = (int)((float)((rgb >> 8) & 0xFF) * k);
		int num3 = (int)((float)(rgb & 0xFF) * k);
		if (num > 255)
		{
			num = 255;
		}
		if (num2 > 255)
		{
			num2 = 255;
		}
		if (num3 > 255)
		{
			num3 = 255;
		}
		return -16777216 | (num << 16) | (num2 << 8) | num3;
	}

	private void Tri(int ia, int ib, int ic, int color)
	{
		float num = vx2[ia];
		float num2 = vy2[ia];
		float num3 = vz2[ia];
		float num4 = vx2[ib];
		float num5 = vy2[ib];
		float num6 = vz2[ib];
		float num7 = vx2[ic];
		float num8 = vy2[ic];
		float num9 = vz2[ic];
		float num10 = (num4 - num) * (num8 - num2) - (num5 - num2) * (num7 - num);
		if (Math.Abs(num10) < 1E-05f)
		{
			return;
		}
		int num11 = (int)Math.Floor(Math.Min(num, Math.Min(num4, num7)));
		int num12 = (int)Math.Ceiling(Math.Max(num, Math.Max(num4, num7)));
		int num13 = (int)Math.Floor(Math.Min(num2, Math.Min(num5, num8)));
		int num14 = (int)Math.Ceiling(Math.Max(num2, Math.Max(num5, num8)));
		if (num12 < 0 || num14 < 0 || num11 >= 1248 || num13 >= 530)
		{
			return;
		}
		if (num11 < 0)
		{
			num11 = 0;
		}
		if (num13 < 0)
		{
			num13 = 0;
		}
		if (num12 > 1247)
		{
			num12 = 1247;
		}
		if (num14 > 529)
		{
			num14 = 529;
		}
		float num15 = 1f / num10;
		for (int i = num13; i <= num14; i++)
		{
			float num16 = (float)i + 0.5f;
			int num17 = i * 1248;
			for (int j = num11; j <= num12; j++)
			{
				float num18 = (float)j + 0.5f;
				float num19 = (num7 - num4) * (num16 - num5) - (num8 - num5) * (num18 - num4);
				float num20 = (num - num7) * (num16 - num8) - (num2 - num8) * (num18 - num7);
				float num21 = (num4 - num) * (num16 - num2) - (num5 - num2) * (num18 - num);
				float num22 = num19 * num15;
				float num23 = num20 * num15;
				float num24 = num21 * num15;
				if (num22 < -0.0001f || num23 < -0.0001f || num24 < -0.0001f)
				{
					continue;
				}
				float num25 = num22 * num3 + num23 * num6 + num24 * num9;
				if (!(num25 >= zbuf[num17 + j]))
				{
					zbuf[num17 + j] = num25;
					if (boxCov >= 0.995f)
					{
						big[num17 + j] = color;
					}
					else
					{
						big[num17 + j] = BlendTo(big[num17 + j], color, boxCov);
					}
				}
			}
		}
	}

	private void DrawMarks()
	{
		List<float[]> edges = src.Edges;
		for (int i = 0; i < edges.Count; i++)
		{
			MarkPolyline(edges[i], -4955873);
		}
		if (src.Mode == RefineMode.Edge)
		{
			int[] array = src.EdgePaintCis();
			for (int j = 0; j < array.Length; j++)
			{
				MarkEdgeCell(array[j] % src.Gw, array[j] / src.Gw, -15798);
			}
		}
		if (src.Curve != null && src.Mode != RefineMode.Erase && src.Mode != RefineMode.Edge)
		{
			MarkPolyline(src.Curve, -11702);
		}
	}

	/// <summary>刃口涂抹的一格：按它自己那一层摆位置、贴着料顶面画一个小方块。</summary>
	private void MarkEdgeCell(int gx, int gz, int color)
	{
		float ox = (float)gx + 0.5f;
		float oz = (float)gz + 0.5f;
		float num = src.TopAt(ox, oz);
		if (src.Sections != null && src.Sections.Count > 0)
		{
			SecXform[] array = src.Spaces();
			int num2 = SecTree.DeepestIndex(src.Sections, array, ox, oz);
			if (num2 >= 0 && num2 < array.Length)
			{
				array[num2].Apply(ox, oz, out ox, out oz);
			}
		}
		Project(ox, num + 0.8f, oz, out var sx, out var sy, out var _);
		int num3 = 2;
		int num4 = (int)sx - num3;
		int num5 = (int)sy - num3;
		for (int i = num5; i <= num5 + 2 * num3; i++)
		{
			if (i < 0 || i >= 530)
			{
				continue;
			}
			int num6 = i * 1248;
			for (int j = num4; j <= num4 + 2 * num3; j++)
			{
				if (j >= 0 && j < 1248)
				{
					big[num6 + j] = color;
				}
			}
		}
	}

	private void MarkPolyline(float[] pts, int color)
	{
		if (pts == null || pts.Length < 4)
		{
			return;
		}
		for (int i = 0; i + 3 < pts.Length; i += 2)
		{
			float num = pts[i];
			float num2 = pts[i + 1];
			float num3 = pts[i + 2];
			float num4 = pts[i + 3];
			int num5 = (int)Math.Ceiling(Math.Max(Math.Abs(num3 - num), Math.Abs(num4 - num2)) * 3f) + 1;
			if (num5 > 512)
			{
				num5 = 512;
			}
			for (int j = 0; j < num5; j++)
			{
				float num6 = (float)j / (float)Math.Max(1, num5 - 1);
				MarkPoint(num + (num3 - num) * num6, num2 + (num4 - num2) * num6, color);
			}
		}
	}

	private void MarkPoint(float x, float z, int color)
	{
		int num = (int)Math.Floor(x / 4f);
		int num2 = (int)Math.Floor(z / 4f);
		if (num < 0 || num2 < 0 || num >= src.VoxGw || num2 >= src.VoxGh)
		{
			return;
		}
		int num3 = num2 * src.VoxGw + num;
		int num4 = src.ColHi[num3];
		if (num4 < 0)
		{
			return;
		}
		if (src.Sections != null && src.Sections.Count > 0)
		{
			SecXform[] array = src.Spaces();
			int num5 = SecTree.DeepestIndex(src.Sections, array, x, z);
			if (num5 >= 0 && num5 < array.Length)
			{
				array[num5].Apply(x, z, out x, out z);
			}
		}
		float y = (float)(num4 - src.MinLo + 1) * 4f + 0.35f;
		Project(x, y, z, out var sx, out var sy, out var _);
		int num6 = 3;
		int num7 = (int)sx - num6;
		int num8 = (int)sy - num6;
		for (int i = num8; i <= num8 + 2 * num6; i++)
		{
			if (i < 0 || i >= 530)
			{
				continue;
			}
			int num9 = i * 1248;
			for (int j = num7; j <= num7 + 2 * num6; j++)
			{
				if (j >= 0 && j < 1248)
				{
					big[num9 + j] = color;
				}
			}
		}
	}

	/// <summary>屏幕点反推成模型空间的射线（正交投影，方向恒定）。</summary>
	private void ScreenRay(int mx, int my, out float ox, out float oy, out float oz, out float dx, out float dy, out float dz)
	{
		float num = (float)base.Bounds.renderX;
		float num2 = (float)base.Bounds.renderY;
		float num3 = (float)base.Bounds.OuterWidth;
		float num4 = (float)base.Bounds.OuterHeight;
		float num5 = ((float)mx - (num + 3f)) / (num3 - 6f) * 1248f;
		float num6 = ((float)my - (num2 + 3f)) / (num4 - 6f) * 530f;
		float num7 = ((pscale < 0.0001f) ? 0.0001f : pscale);
		float num8 = (num5 - 624f - panX) / num7;
		float num9 = (265f - num6 + panY) / num7;
		float num10 = num8;
		float num11 = num9 * cosP - -4096f * sinP;
		float num12 = num9 * sinP + -4096f * cosP;
		float num13 = 0f;
		float num14 = 0f - sinP;
		float num15 = cosP;
		ox = num10 * cosY + num12 * sinY + mcx;
		oy = num11 + mcy;
		oz = (0f - num10) * sinY + num12 * cosY + mcz;
		dx = num13 * cosY + num15 * sinY;
		dy = num14;
		dz = (0f - num13) * sinY + num15 * cosY;
	}

	/// <summary>射线与显示方块求交，返回最近的命中点（模型空间）。</summary>
	private bool RayModel(float rx0, float ry0, float rz0, float dx, float dy, float dz, out float hx, out float hy, out float hz)
	{
		int hitBox;
		return RayModel(rx0, ry0, rz0, dx, dy, dz, out hx, out hy, out hz, out hitBox);
	}

	/// <summary>射线与显示方块求交，返回最近的命中点（模型空间）。</summary>
	private bool RayModel(float rx0, float ry0, float rz0, float dx, float dy, float dz, out float hx, out float hy, out float hz, out int hitBox)
	{
		hx = (hy = (hz = 0f));
		hitBox = -1;
		RefreshCommittedPlanes();
		float num = float.MaxValue;
		bool flag = false;
		for (int i = 0; i < boxes.Count; i++)
		{
			float[] array = boxes[i];
			float num2 = rx0;
			float num3 = rz0;
			float num4 = dx;
			float num5 = dz;
			if (!(Math.Abs(array[6] - 1f) < 1E-05f) || !(Math.Abs(array[7]) < 1E-05f) || !(Math.Abs(array[8]) < 0.0001f) || !(Math.Abs(array[9]) < 0.0001f))
			{
				float num6 = array[6];
				float num7 = array[7];
				float num8 = array[8];
				float num9 = array[9];
				float num10 = num2 - num8;
				float num11 = num3 - num9;
				num2 = num6 * num10 + num7 * num11;
				num3 = (0f - num7) * num10 + num6 * num11;
				float num12 = num4;
				float num13 = num5;
				num4 = num6 * num12 + num7 * num13;
				num5 = (0f - num7) * num12 + num6 * num13;
			}
			float tmin = 0f;
			float tmax = 1E+09f;
			if (!Slab(num2, array[0], array[3], num4, ref tmin, ref tmax) || !Slab(ry0, array[1], array[4], dy, ref tmin, ref tmax) || !Slab(num3, array[2], array[5], num5, ref tmin, ref tmax))
			{
				continue;
			}
			bool planeOk = true;
			float c = array[6];
			float s = array[7];
			float tx = array[8];
			float tz = array[9];
			for (int pi = 0; pi < committedPlanes.Count; pi++)
			{
				PlaneCut.Plane pl = committedPlanes[pi];
				// 世界平面转到盒子本地：n_local = R^T * n，d_local = d + n·T
				float lnx = c * pl.Nx + s * pl.Nz;
				float lny = pl.Ny;
				float lnz = (0f - s) * pl.Nx + c * pl.Nz;
				float ld = pl.D + pl.Nx * tx + pl.Nz * tz;
				float s0 = lnx * num2 + lny * ry0 + lnz * num3 + ld;
				float sd = lnx * num4 + lny * dy + lnz * num5;
				if (Math.Abs(sd) < 1E-06f)
				{
					if (s0 < 0f)
					{
						planeOk = false;
						break;
					}
					continue;
				}
				float tc = (0f - s0) / sd;
				if (sd > 0f)
				{
					if (tc > tmin)
					{
						tmin = tc;
					}
				}
				else if (tc < tmax)
				{
					tmax = tc;
				}
				if (tmin > tmax)
				{
					planeOk = false;
					break;
				}
			}
			if (planeOk && tmin < num)
			{
				num = tmin;
				flag = true;
				hitBox = i;
			}
		}
		if (!flag)
		{
			return false;
		}
		hx = rx0 + dx * num;
		hy = ry0 + dy * num;
		hz = rz0 + dz * num;
		return true;
	}

	private static bool Slab(float ox, float lo, float hi, float d, ref float tmin, ref float tmax)
	{
		if (Math.Abs(d) < 1E-06f)
		{
			if (ox >= lo)
			{
				return ox <= hi;
			}
			return false;
		}
		float num = (lo - ox) / d;
		float num2 = (hi - ox) / d;
		if (num > num2)
		{
			float num3 = num;
			num = num2;
			num2 = num3;
		}
		if (num > tmin)
		{
			tmin = num;
		}
		if (num2 < tmax)
		{
			tmax = num2;
		}
		return tmin <= tmax;
	}

	/// <summary>射线打到某个水平面上（分区拧转 / 框选用，永远不会打空）。</summary>
	private bool RayPlane(int mx, int my, float planeY, out float px, out float pz)
	{
		px = (pz = 0f);
		ScreenRay(mx, my, out var ox, out var oy, out var oz, out var dx, out var dy, out var dz);
		if (Math.Abs(dy) < 0.0001f)
		{
			return false;
		}
		float num = (planeY - oy) / dy;
		if (num < 0f)
		{
			return false;
		}
		px = ox + dx * num;
		pz = oz + dz * num;
		return true;
	}

	/// <summary>把每个分区的覆盖范围画在模型顶面上：别人是暗蓝细框，选中的是琥珀粗框+淡色填充。</summary>
	private void DrawSections()
	{
		if (src.Sections == null)
		{
			return;
		}
		src.ClearQuads();
		float y = (float)src.ThkSub + 0.5f;
		bool[] array = new bool[src.Sections.Count];
		WeaponSections.Sec sec = src.SelectedSection;
		int num = 0;
		while (sec != null && num++ < 64)
		{
			int num2 = src.Sections.IndexOf(sec);
			if (num2 < 0)
			{
				break;
			}
			array[num2] = true;
			int parent = sec.Parent;
			sec = ((parent >= 0 && parent < src.Sections.Count) ? src.Sections[parent] : null);
		}
		if (src.SelectedSection == null)
		{
			for (int i = 0; i < array.Length; i++)
			{
				array[i] = true;
			}
		}
		for (int j = 0; j < src.Sections.Count; j++)
		{
			WeaponSections.Sec sec2 = src.Sections[j];
			if (sec2 == null)
			{
				continue;
			}
			bool flag = sec2 == src.SelectedSection;
			float[] xs = new float[4];
			float[] ys = new float[4];
			SecCornerBuf(sec2, sec2.X0, sec2.Z0, y, 0, xs, ys);
			SecCornerBuf(sec2, sec2.X1, sec2.Z0, y, 1, xs, ys);
			SecCornerBuf(sec2, sec2.X1, sec2.Z1, y, 2, xs, ys);
			SecCornerBuf(sec2, sec2.X0, sec2.Z1, y, 3, xs, ys);
			src.SetQuad(j, xs, ys);
			if (flag && (Math.Abs(sec2.OffX) > 0.01f || Math.Abs(sec2.OffZ) > 0.01f))
			{
				float[] array2 = new float[4];
				float[] array3 = new float[4];
				SecXform secXform = src.ParentSpaceOf(sec2);
				float[] array4 = new float[4] { sec2.X0, sec2.X1, sec2.X1, sec2.X0 };
				float[] array5 = new float[4] { sec2.Z0, sec2.Z0, sec2.Z1, sec2.Z1 };
				for (int k = 0; k < 4; k++)
				{
					secXform.Apply(array4[k], array5[k], out var ox, out var oz);
					Project(ox, y, oz, out array2[k], out array3[k], out var _);
				}
				for (int l = 0; l < 4; l++)
				{
					int num3 = (l + 1) & 3;
					LineBuf(array2[l], array3[l], array2[num3], array3[num3], -7696490, 0.75f, 1);
				}
			}
			if (flag || array[j])
			{
				int color = (flag ? (-678365) : (-8407297));
				float a = (flag ? 1f : 0.35f);
				int th = ((!flag) ? 1 : 3);
				SecXform xf = src.SpaceOf(sec2);
				List<float> list = new List<float>();
				List<float> list2 = new List<float>();
				EdgeBuf(xf, sec2.X0, sec2.Z0, sec2.X1, sec2.Z0, list, list2);
				EdgeBuf(xf, sec2.X1, sec2.Z0, sec2.X1, sec2.Z1, list, list2);
				EdgeBuf(xf, sec2.X1, sec2.Z1, sec2.X0, sec2.Z1, list, list2);
				EdgeBuf(xf, sec2.X0, sec2.Z1, sec2.X0, sec2.Z0, list, list2);
				for (int m = 0; m + 1 < list.Count; m++)
				{
					LineBuf(list[m], list2[m], list[m + 1], list2[m + 1], color, a, th);
				}
			}
		}
		if (src.SelectedSection != null)
		{
			DrawGizmo(src.SelectedSection);
		}
	}

	private void SecCornerBuf(WeaponSections.Sec s, float lx, float lz, float y, int i, float[] xs, float[] ys)
	{
		SecWorld(s, lx, lz, out var wx, out var wz);
		Project(wx, y, wz, out xs[i], out ys[i], out var _);
	}

	/// <summary>
	/// 一段框线按 1 体素切开，每一小段用该处料的顶高：框就顺着料面走，
	/// 凸起的地方跟着抬起来，看起来是"贴着工件"而不是悬在上方一个平面上。
	/// </summary>
	private void EdgeBuf(SecXform xf, float ax, float az, float bx, float bz, List<float> xs, List<float> ys)
	{
		int num = (int)Math.Ceiling(Math.Max(Math.Abs(bx - ax), Math.Abs(bz - az)) / 4f);
		if (num < 1)
		{
			num = 1;
		}
		if (num > 512)
		{
			num = 512;
		}
		float num2 = src.ThkSub;
		for (int i = 0; i <= num; i++)
		{
			float num3 = (float)i / (float)num;
			float x = ax + (bx - ax) * num3;
			float z = az + (bz - az) * num3;
			xf.Apply(x, z, out var ox, out var oz);
			float num4 = src.TopAt(x, z);
			if (Math.Abs(num4 - (float)src.ThkSub) < 0.01f)
			{
				num4 = num2;
			}
			else
			{
				num2 = num4;
			}
			Project(ox, num4 + 0.6f, oz, out var sx, out var sy, out var _);
			xs.Add(sx);
			ys.Add(sy);
		}
	}

	/// <summary>
	/// 选中分区的把手。配色和形状照 VSDirector：X 红、Z 橙、平面块绿、旋转环橙，
	/// 悬停/拖动中的把手变青色；环画在水平面上，所以会随俯仰压成椭圆。
	/// </summary>
	private void DrawGizmo(WeaponSections.Sec s)
	{
		GizmoBasis(s, out var cx, out var cy, out var xux, out var xuy, out var zux, out var zuy, out var _, out var _);
		int color = GizColor(Giz.MoveX, -1153434);
		int color2 = GizColor(Giz.MoveZ, -1201566);
		int color3 = GizColor(Giz.Rotate, -26046);
		int color4 = GizColor(Giz.MovePlane, -8925323);
		float ringY = RingY;
		src.SpaceOf(s).Apply(s.PivotX, s.PivotZ, out var ox2, out var oz);
		Project(ox2, ringY, oz, out var _, out var sy, out var d);
		float num = 82.66667f / Math.Max(0.0001f, pscale);
		bool flag = false;
		float x = 0f;
		float y = 0f;
		for (int i = 0; i <= 96; i++)
		{
			float num2 = (float)((double)i * Math.PI * 2.0 / 96.0);
			Project(ox2 + (float)Math.Cos(num2) * num, ringY, oz + (float)Math.Sin(num2) * num, out var sx2, out var sy2, out var d2);
			if (flag)
			{
				bool flag2 = d2 < d;
				LineBuf(x, y, sx2, sy2, color3, flag2 ? 0.95f : 0.35f, flag2 ? 4 : 2);
			}
			x = sx2;
			y = sy2;
			flag = true;
		}
		float num3 = s.Angle * (float)Math.PI / 180f;
		int num4 = Math.Max(2, (int)(Math.Abs(s.Angle) / 1.5f) + 2);
		bool flag3 = false;
		float x2 = 0f;
		float y2 = 0f;
		for (int j = 0; j <= num4; j++)
		{
			float num5 = num3 * (float)j / (float)num4;
			Project(ox2 + (float)Math.Cos(num5) * num, ringY, oz + (float)Math.Sin(num5) * num, out var sx3, out var sy3, out sy);
			if (flag3)
			{
				LineBuf(x2, y2, sx3, sy3, color3, 1f, 6);
			}
			x2 = sx3;
			y2 = sy3;
			flag3 = true;
		}
		Project(ox2 + (float)Math.Cos(num3) * num, ringY, oz + (float)Math.Sin(num3) * num, out var sx4, out var sy4, out sy);
		PlotBuf(sx4, sy4, -15460324, 1f, 1);
		DiscBuf(sx4, sy4, 17.333334f, -15460324, 1f);
		DiscBuf(sx4, sy4, 12f, color3, 1f);
		float[] array = new float[4];
		float[] array2 = new float[4];
		if (PlaneQuadBuf(s, array, array2))
		{
			FillQuadBuf(array, array2, color4, 0.3f);
			for (int k = 0; k < 4; k++)
			{
				int num6 = (k + 1) & 3;
				LineBuf(array[k], array2[k], array[num6], array2[num6], color4, 1f, 4);
			}
		}
		ArrowBuf(cx, cy, xux, xuy, 122.66667f, color);
		ArrowBuf(cx, cy, zux, zuy, 122.66667f, color2);
		DiscBuf(cx, cy, 8.666667f, -15460324, 1f);
		DiscBuf(cx, cy, 6f, -11150849, 1f);
	}

	/// <summary>实心圆（把手端头用，方形看着太糙）。</summary>
	private void DiscBuf(float cx, float cy, float r, int color, float a)
	{
		int num = Math.Max(0, (int)(cx - r));
		int num2 = Math.Min(1247, (int)(cx + r) + 1);
		int num3 = Math.Max(0, (int)(cy - r));
		int num4 = Math.Min(529, (int)(cy + r) + 1);
		float num5 = r * r;
		for (int i = num3; i <= num4; i++)
		{
			float num6 = (float)i + 0.5f - cy;
			int num7 = i * 1248;
			for (int j = num; j <= num2; j++)
			{
				float num8 = (float)j + 0.5f - cx;
				if (!(num8 * num8 + num6 * num6 > num5))
				{
					BlendPx(num7 + j, color, a);
				}
			}
		}
	}

	private int GizColor(Giz g, int baseColor)
	{
		if (opGiz != g && (opGiz != Giz.None || hoverGiz != g))
		{
			return baseColor;
		}
		return -11150849;
	}

	/// <summary>平面块（自由平移）：在 XZ 平面上从中心往外一个方块。</summary>
	private bool PlaneQuadBuf(WeaponSections.Sec s, float[] xs, float[] ys)
	{
		float ringY = RingY;
		float num = 122.66667f / Math.Max(0.0001f, pscale);
		float num2 = 0.34f * num;
		float num3 = 0.62f * num;
		float num4 = (float)(s.X0 + s.X1) * 0.5f;
		float num5 = (float)(s.Z0 + s.Z1) * 0.5f;
		SecXform secXform = src.SpaceOf(s);
		float[] array = new float[4] { num2, num3, num3, num2 };
		float[] array2 = new float[4] { num2, num2, num3, num3 };
		for (int i = 0; i < 4; i++)
		{
			secXform.Apply(num4 + array[i], num5 + array2[i], out var ox, out var oz);
			Project(ox, ringY, oz, out xs[i], out ys[i], out var _);
			if (float.IsNaN(xs[i]) || float.IsNaN(ys[i]))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>箭头：杆 + 实心锥头（拿两个三角形拼，跟 mod 的锥体一个意思）。</summary>
	private void ArrowBuf(float cx, float cy, float ux, float uy, float len, int color)
	{
		float num = 0f - uy;
		float num2 = cx + ux * (len - 32f);
		float num3 = cy + uy * (len - 32f);
		float num4 = cx + ux * len;
		float num5 = cy + uy * len;
		LineBuf(cx, cy, num2, num3, -15460324, 0.9f, 12);
		LineBuf(cx, cy, num2, num3, color, 1f, 6);
		TriBuf(num4 + ux * 2f, num5 + uy * 2f, num2 + num * 16.666668f, num3 + ux * 16.666668f, num2 - num * 16.666668f, num3 - ux * 16.666668f, -15460324, 1f);
		TriBuf(num4, num5, num2 + num * 14.666667f, num3 + ux * 14.666667f, num2 - num * 14.666667f, num3 - ux * 14.666667f, color, 1f);
	}

	/// <summary>缓冲里的实心三角形（重心坐标填充）。</summary>
	private void TriBuf(float ax, float ay, float bx, float by, float cx, float cy, int color, float a)
	{
		float num = Math.Min(ax, Math.Min(bx, cx));
		float num2 = Math.Max(ax, Math.Max(bx, cx));
		float num3 = Math.Min(ay, Math.Min(by, cy));
		float num4 = Math.Max(ay, Math.Max(by, cy));
		int num5 = Math.Max(0, (int)num);
		int num6 = Math.Min(1247, (int)num2 + 1);
		int num7 = Math.Max(0, (int)num3);
		int num8 = Math.Min(529, (int)num4 + 1);
		float num9 = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy);
		if (Math.Abs(num9) < 1E-06f)
		{
			return;
		}
		for (int i = num7; i <= num8; i++)
		{
			float num10 = (float)i + 0.5f;
			int num11 = i * 1248;
			for (int j = num5; j <= num6; j++)
			{
				float num12 = (float)j + 0.5f;
				float num13 = ((by - cy) * (num12 - cx) + (cx - bx) * (num10 - cy)) / num9;
				float num14 = ((cy - ay) * (num12 - cx) + (ax - cx) * (num10 - cy)) / num9;
				float num15 = 1f - num13 - num14;
				if (!(num13 < 0f) && !(num14 < 0f) && !(num15 < 0f))
				{
					BlendPx(num11 + j, color, a);
				}
			}
		}
	}

	/// <summary>点是不是落在平面块里（屏幕空间凸四边形）。</summary>
	private static bool PointInQuad(float[] xs, float[] ys, float mx, float my)
	{
		bool flag = false;
		bool flag2 = false;
		for (int i = 0; i < 4; i++)
		{
			int num = (i + 1) & 3;
			float num2 = (xs[num] - xs[i]) * (my - ys[i]) - (ys[num] - ys[i]) * (mx - xs[i]);
			if (num2 > 0.01f)
			{
				flag = true;
			}
			else if (num2 < -0.01f)
			{
				flag2 = true;
			}
			if (flag & flag2)
			{
				return false;
			}
		}
		return true;
	}

	private void BlendPx(int i, int color, float a)
	{
		int num = big[i];
		int num2 = (num >> 16) & 0xFF;
		int num3 = (num >> 8) & 0xFF;
		int num4 = num & 0xFF;
		int num5 = (color >> 16) & 0xFF;
		int num6 = (color >> 8) & 0xFF;
		int num7 = color & 0xFF;
		num2 = (int)((float)num2 + (float)(num5 - num2) * a);
		num3 = (int)((float)num3 + (float)(num6 - num3) * a);
		num4 = (int)((float)num4 + (float)(num7 - num4) * a);
		big[i] = -16777216 | (num2 << 16) | (num3 << 8) | num4;
	}

	private void PlotBuf(float x, float y, int color, float a, int th)
	{
		if (th < 1)
		{
			th = 1;
		}
		int num = (int)x - th / 2;
		int num2 = (int)y - th / 2;
		for (int i = num2; i < num2 + th; i++)
		{
			if (i < 0 || i >= 530)
			{
				continue;
			}
			int num3 = i * 1248;
			for (int j = num; j < num + th; j++)
			{
				if (j >= 0 && j < 1248)
				{
					BlendPx(num3 + j, color, a);
				}
			}
		}
	}

	private void LineBuf(float x0, float y0, float x1, float y1, int color, float a, int th)
	{
		float num = x1 - x0;
		float num2 = y1 - y0;
		int num3 = (int)Math.Ceiling(Math.Max(Math.Abs(num), Math.Abs(num2))) + 1;
		if (num3 < 1)
		{
			num3 = 1;
		}
		if (num3 > 4000)
		{
			num3 = 4000;
		}
		for (int i = 0; i <= num3; i++)
		{
			float num4 = (float)i / (float)num3;
			PlotBuf(x0 + num * num4, y0 + num2 * num4, color, a, th);
		}
	}

	/// <summary>凸四边形填充（四个点已经是缓冲坐标），按行找交线填。</summary>
	private void FillQuadBuf(float[] xs, float[] ys, int color, float a)
	{
		float num = float.MaxValue;
		float num2 = float.MinValue;
		for (int i = 0; i < 4; i++)
		{
			if (ys[i] < num)
			{
				num = ys[i];
			}
			if (ys[i] > num2)
			{
				num2 = ys[i];
			}
		}
		int num3 = Math.Max(0, (int)num);
		int num4 = Math.Min(529, (int)num2 + 1);
		if (num4 < num3)
		{
			return;
		}
		float[] array = new float[4];
		for (int j = num3; j <= num4; j++)
		{
			float num5 = (float)j + 0.5f;
			int num6 = 0;
			for (int k = 0; k < 4; k++)
			{
				int num7 = (k + 1) & 3;
				float num8 = ys[k];
				float num9 = ys[num7];
				if ((num5 >= num8 && num5 < num9) || (num5 >= num9 && num5 < num8))
				{
					float num10 = (num5 - num8) / (num9 - num8);
					array[num6++] = xs[k] + (xs[num7] - xs[k]) * num10;
					if (num6 >= 4)
					{
						break;
					}
				}
			}
			if (num6 < 2)
			{
				continue;
			}
			for (int l = 0; l < num6 - 1; l++)
			{
				for (int m = 0; m < num6 - 1 - l; m++)
				{
					if (array[m] > array[m + 1])
					{
						float num11 = array[m];
						array[m] = array[m + 1];
						array[m + 1] = num11;
					}
				}
			}
			for (int n = 0; n + 1 < num6; n += 2)
			{
				int num12 = Math.Max(0, (int)array[n]);
				int num13 = Math.Min(1247, (int)array[n + 1]);
				int num14 = j * 1248;
				for (int num15 = num12; num15 <= num13; num15++)
				{
					BlendPx(num14 + num15, color, a);
				}
			}
		}
	}

	/// <summary>把命中点落到一个实心格子上（偏一点就找最近的实心格）。</summary>
	private bool SnapCell(float x, float z, out int gx, out int gz)
	{
		gx = (int)Math.Floor(x);
		gz = (int)Math.Floor(z);
		if (src.IsSolidCell(gx, gz))
		{
			return true;
		}
		float num = 1E+09f;
		int num2 = -1;
		int num3 = -1;
		for (int i = -2; i <= 2; i++)
		{
			for (int j = -2; j <= 2; j++)
			{
				int num4 = gx + j;
				int num5 = gz + i;
				if (src.IsSolidCell(num4, num5))
				{
					float num6 = (float)num4 + 0.5f - x;
					float num7 = (float)num5 + 0.5f - z;
					float num8 = num6 * num6 + num7 * num7;
					if (num8 < num)
					{
						num = num8;
						num2 = num4;
						num3 = num5;
					}
				}
			}
		}
		if (num2 < 0)
		{
			return false;
		}
		gx = num2;
		gz = num3;
		return true;
	}

	private void HandleScreen(WeaponSections.Sec s, out float sx, out float sy)
	{
		src.SpaceOf(s).Apply(s.PivotX, s.PivotZ, out var ox, out var oz);
		Project(ox, src.ThkSub, oz, out var sx2, out var sy2, out var _);
		BufToScreen(sx2, sy2, (float)base.Bounds.renderX, (float)base.Bounds.renderY, (float)base.Bounds.OuterWidth, (float)base.Bounds.OuterHeight, out sx, out sy);
	}

	/// <summary>屏幕坐标 → 缓冲坐标（和 BufToScreen 同一套换算）。</summary>
	private void ScreenToBuf(int mx, int my, out float bx, out float by)
	{
		float num = (float)base.Bounds.renderX;
		float num2 = (float)base.Bounds.renderY;
		float num3 = (float)base.Bounds.OuterWidth;
		float num4 = (float)base.Bounds.OuterHeight;
		bx = ((float)mx - (num + 3f)) / (num3 - 6f) * 1248f;
		by = ((float)my - (num2 + 3f)) / (num4 - 6f) * 530f;
	}

	/// <summary>分区局部坐标 → 模型坐标（连父层的旋转/位移一起算）。</summary>
	private void SecWorld(WeaponSections.Sec s, float lx, float lz, out float wx, out float wz)
	{
		src.SpaceOf(s).Apply(lx, lz, out wx, out wz);
	}

	/// <summary>把手用的屏幕基：分区中心、X/Z 轴的屏幕方向、转轴（分区左端）位置。</summary>
	private void GizmoBasis(WeaponSections.Sec s, out float cx, out float cy, out float xux, out float xuy, out float zux, out float zuy, out float ox, out float oy)
	{
		float ringY = RingY;
		float lx = (float)(s.X0 + s.X1) * 0.5f;
		float lz = (float)(s.Z0 + s.Z1) * 0.5f;
		SecWorld(s, lx, lz, out var wx, out var wz);
		Project(wx, ringY, wz, out cx, out cy, out var d);
		src.SpaceOf(s).Vec(1f, 0f, out var ox2, out var oz);
		Project(wx + ox2, ringY, wz + oz, out var sx, out var sy, out d);
		float num = sx - cx;
		float num2 = sy - cy;
		float num3 = (float)Math.Sqrt(num * num + num2 * num2);
		if (num3 < 0.0001f)
		{
			num = 1f;
			num2 = 0f;
			num3 = 1f;
		}
		xux = num / num3;
		xuy = num2 / num3;
		src.SpaceOf(s).Vec(0f, 1f, out ox2, out oz);
		Project(wx + ox2, ringY, wz + oz, out sx, out sy, out d);
		num = sx - cx;
		num2 = sy - cy;
		num3 = (float)Math.Sqrt(num * num + num2 * num2);
		if (num3 < 0.0001f)
		{
			num = 0f;
			num2 = 1f;
			num3 = 1f;
		}
		zux = num / num3;
		zuy = num2 / num3;
		SecWorld(s, s.PivotX, s.PivotZ, out var wx2, out var wz2);
		Project(wx2, ringY, wz2, out ox, out oy, out d);
	}

	/// <summary>
	/// 鼠标（缓冲坐标）压在哪个把手上。照 mod 的判定：先看面块，再按"谁离得近"取线/环。
	/// </summary>
	private Giz HitGizmo(WeaponSections.Sec s, float mx, float my)
	{
		GizmoBasis(s, out var cx, out var cy, out var xux, out var xuy, out var zux, out var zuy, out var _, out var _);
		float[] xs = new float[4];
		float[] ys = new float[4];
		if (PlaneQuadBuf(s, xs, ys) && PointInQuad(xs, ys, mx, my))
		{
			return Giz.MovePlane;
		}
		float num = 17.333334f;
		Giz result = Giz.None;
		float ringY = RingY;
		float num2 = 82.66667f / Math.Max(0.0001f, pscale);
		src.SpaceOf(s).Apply(s.PivotX, s.PivotZ, out var ox2, out var oz);
		float num3 = s.Angle * (float)Math.PI / 180f;
		Project(ox2 + (float)Math.Cos(num3) * num2, ringY, oz + (float)Math.Sin(num3) * num2, out var sx, out var sy, out var d);
		if (Dist(mx, my, sx, sy) < 20f)
		{
			return Giz.Rotate;
		}
		float ax = 0f;
		float ay = 0f;
		bool flag = false;
		for (int i = 0; i <= 48; i++)
		{
			float num4 = (float)((double)i * Math.PI * 2.0 / 48.0);
			Project(ox2 + (float)Math.Cos(num4) * num2, ringY, oz + (float)Math.Sin(num4) * num2, out var sx2, out var sy2, out d);
			if (flag)
			{
				float num5 = DistToSeg(mx, my, ax, ay, sx2, sy2);
				if (num5 < num)
				{
					num = num5;
					result = Giz.Rotate;
				}
			}
			ax = sx2;
			ay = sy2;
			flag = true;
		}
		float num6 = DistToSeg(mx, my, cx, cy, cx + xux * 122.66667f, cy + xuy * 122.66667f);
		if (num6 < num)
		{
			num = num6;
			result = Giz.MoveX;
		}
		num6 = DistToSeg(mx, my, cx, cy, cx + zux * 122.66667f, cy + zuy * 122.66667f);
		if (num6 < num)
		{
			num = num6;
			result = Giz.MoveZ;
		}
		return result;
	}

	private static float Dist(float ax, float ay, float bx, float by)
	{
		float num = ax - bx;
		float num2 = ay - by;
		return (float)Math.Sqrt(num * num + num2 * num2);
	}

	private static float Dist2(float ax, float ay, float bx, float by)
	{
		float num = ax - bx;
		float num2 = ay - by;
		return num * num + num2 * num2;
	}

	private static float DistToSeg(float px, float py, float ax, float ay, float bx, float by)
	{
		float num = bx - ax;
		float num2 = by - ay;
		float num3 = num * num + num2 * num2;
		float num4 = ((num3 < 1E-06f) ? 0f : (((px - ax) * num + (py - ay) * num2) / num3));
		if (num4 < 0f)
		{
			num4 = 0f;
		}
		if (num4 > 1f)
		{
			num4 = 1f;
		}
		return Dist(px, py, ax + num * num4, ay + num2 * num4);
	}

	private void UpdateHover(int mx, int my)
	{
		hoverOk = false;
		hoverCellOk = false;
		if (!((GuiElement)this).IsPositionInside(mx, my))
		{
			return;
		}
		ScreenRay(mx, my, out var ox, out var oy, out var oz, out var dx, out var dy, out var dz);
		if (RayModel(ox, oy, oz, dx, dy, dz, out var hx, out var hy, out var hz))
		{
			Project(hx, hy, hz, out var sx, out var sy, out var _);
			hoverPx = sx;
			hoverPy = sy;
			hoverOk = true;
			if (Mode == RefineMode.Edge && CursorCell(mx, my, out var gx, out var gz))
			{
				hoverCellOk = true;
				hoverGx = gx;
				hoverGz = gz;
			}
		}
	}

	/// <summary>
	/// 鼠标指到的那颗体素：返回它在**原始模型**里的位置，以及它属于哪一层。
	/// 转过、搬过的料会甩出原来的框，光靠"点在框里"判断会掉回没转的那一层，所以直接认料。
	/// 返回 false = 这一下没指到料（指到空白平面上）。
	/// </summary>
	private bool CursorSource(int mx, int my, out float sx, out float sz, out int space)
	{
		sx = (sz = 0f);
		space = -1;
		ScreenRay(mx, my, out var ox, out var oy, out var oz, out var dx, out var dy, out var dz);
		if (!RayModel(ox, oy, oz, dx, dy, dz, out var hx, out var _, out var hz, out var hitBox))
		{
			return false;
		}
		if (hitBox < 0 || hitBox >= boxes.Count)
		{
			return false;
		}
		float[] array = boxes[hitBox];
		sx = hx;
		sz = hz;
		if (!(Math.Abs(array[6] - 1f) < 1E-05f) || !(Math.Abs(array[7]) < 1E-05f) || !(Math.Abs(array[8]) < 0.0001f) || !(Math.Abs(array[9]) < 0.0001f))
		{
			float num = array[6];
			float num2 = array[7];
			float num3 = array[8];
			float num4 = array[9];
			float num5 = sx - num3;
			float num6 = sz - num4;
			sx = num * num5 + num2 * num6;
			sz = (0f - num2) * num5 + num * num6;
		}
		space = ((array.Length > 10) ? ((int)array[10]) : (-1));
		return true;
	}

	/// <summary>
	/// 涂一格，并且把"上一次涂到的格 → 这一格"中间漏掉的一起补上。
	/// 拖得快的时候鼠标事件是跳的，只涂当前格会涂成一串断续的点。
	/// </summary>
	/// <summary>
	/// 涂一格，并且把"上一次涂到的格 → 这一格"中间漏掉的一起补上。
	/// 拖得快的时候鼠标事件是跳的，只涂当前格会涂成一串断续的点。
	/// 返回 true = 真的有格子变了（撤销按"一次涂抹一步"记）。
	/// </summary>
	private bool PaintLine(int gx, int gz, bool on)
	{
		bool result = false;
		if (!paintLastOk)
		{
			if (Mode == RefineMode.Edge)
			{
				return src.SetEdgeCell(gx, gz, on);
			}
			return src.SetEraseCell(gx, gz, on);
		}
		int num = paintLastX;
		int num2 = paintLastZ;
		int num3 = Math.Abs(gx - num);
		int num4 = Math.Abs(gz - num2);
		int num5 = ((num < gx) ? 1 : (-1));
		int num6 = ((num2 < gz) ? 1 : (-1));
		int num7 = num3 - num4;
		while (true)
		{
			if (Mode == RefineMode.Edge)
			{
				if (src.SetEdgeCell(num, num2, on))
				{
					result = true;
				}
			}
			else if (src.SetEraseCell(num, num2, on))
			{
				result = true;
			}
			if (num == gx && num2 == gz)
			{
				break;
			}
			int num8 = 2 * num7;
			if (num8 > -num4)
			{
				num7 -= num4;
				num += num5;
			}
			if (num8 < num3)
			{
				num7 += num3;
				num2 += num6;
			}
		}
		return result;
	}

	/// <summary>
	/// 鼠标指到的那一格（已经换算回这一层自己的坐标）。
	/// 指不到料才退回"顶面平面投影"，这样空白处也能落点、不会整块面板失灵。
	/// </summary>
	private bool CursorCell(int mx, int my, out int gx, out int gz)
	{
		gx = (gz = 0);
		if (!CursorRaw(mx, my, out var sx, out var sz))
		{
			return false;
		}
		return SnapCell(sx, sz, out gx, out gz);
	}

	/// <summary>鼠标指到的位置（这一层自己的坐标，不吸格）。划线定哪一侧要用它。</summary>
	private bool CursorRaw(int mx, int my, out float sx, out float sz)
	{
		if (CursorSource(mx, my, out sx, out sz, out var _))
		{
			return true;
		}
		if (!RayPlane(mx, my, src.ThkSub, out sx, out sz))
		{
			return false;
		}
		return true;
	}

	/// <summary>鼠标指到的格子（宽松版）：点到料外面也照样给一格，只按网格范围夹一下。</summary>
	private bool CursorCellLoose(int mx, int my, out int gx, out int gz)
	{
		gx = (gz = 0);
		if (!CursorRaw(mx, my, out var sx, out var sz))
		{
			return false;
		}
		if (SnapCell(sx, sz, out gx, out gz))
		{
			return true;
		}
		int num = (int)Math.Floor(sx);
		int num2 = (int)Math.Floor(sz);
		if (num < 0)
		{
			num = 0;
		}
		else if (num > src.Gw - 1)
		{
			num = src.Gw - 1;
		}
		if (num2 < 0)
		{
			num2 = 0;
		}
		else if (num2 > src.Gh - 1)
		{
			num2 = src.Gh - 1;
		}
		gx = num;
		gz = num2;
		if (src.Gw > 0)
		{
			return src.Gh > 0;
		}
		return false;
	}

	/// <summary>按鼠标停的那一侧定"切掉哪边"：SideSign 给的是鼠标侧，裁切要的是磨除侧，符号反一下。</summary>
	/// <summary>把预览空间命中换算成模型空间坐标（与 Pack 的渲染坐标一致）。</summary>
	private void PreviewToModel(float hx, float hy, float hz, out float mx, out float my, out float mz)
	{
		mx = hx / 64f;
		my = 0.625f + ((float)src.MinLo * 4f + hy) / 64f;
		mz = hz / 64f;
	}

	private bool PickHit(int mx, int my, out float hx, out float hy, out float hz, out float px, out float py, out float pz)
	{
		hx = (hy = (hz = 0f));
		px = (py = (pz = 0f));
		ScreenRay(mx, my, out var ox, out var oy, out var oz, out var dx, out var dy, out var dz);
		if (!RayModel(ox, oy, oz, dx, dy, dz, out hx, out hy, out hz, out var _))
		{
			return false;
		}
		PreviewToModel(hx, hy, hz, out px, out py, out pz);
		return true;
	}

	private bool PickModelPoint(int mx, int my, out float px, out float py, out float pz)
	{
		return PickHit(mx, my, out var _, out var _, out var _, out px, out py, out pz);
	}

	private void AddCutPoint(int mx, int my)
	{
		if (!PickHit(mx, my, out var hx, out var hy, out var hz, out var px, out var py, out var pz))
		{
			return;
		}
		if (cutPointCount == 0)
		{
			cutP1Preview = new V3(hx, hy, hz);
			cutP1Mx = px;
			cutP1My = py;
			cutP1Mz = pz;
			cutPointCount = 1;
			hasPendingPlane = false;
			dirty = true;
			OnCutChanged?.Invoke();
			return;
		}
		if (cutPointCount == 1)
		{
			if (Math.Abs(cutP1Mx - px) + Math.Abs(cutP1My - py) + Math.Abs(cutP1Mz - pz) < 1E-06f)
			{
				return;
			}
			ScreenRay(mx, my, out var _, out var _, out var _, out var vx, out var vy, out var vz);
			if (!PlaneCut.TryPlaneFromPoints(cutP1Mx, cutP1My, cutP1Mz, px, py, pz, vx, vy, vz, out pendingBasePlane))
			{
				return;
			}
			cutP2Preview = new V3(hx, hy, hz);
			cutP2Mx = px;
			cutP2My = py;
			cutP2Mz = pz;
			cutPointCount = 2;
			hasPendingPlane = false;
			dirty = true;
			OnCutChanged?.Invoke();
		}
	}

	/// <summary>鼠标在切割模式下移动时，按鼠标所在的一侧决定删除哪一侧并刷新预览。</summary>
	private void UpdatePendingPlaneFromCursor(int mx, int my)
	{
		if (cutPointCount < 2)
		{
			return;
		}
		if (!PickModelPoint(mx, my, out var px, out var py, out var pz))
		{
			return;
		}
		float sd = pendingBasePlane.Signed(px, py, pz);
		PlaneCut.Plane np;
		if (sd > 1E-06f)
		{
			np = pendingBasePlane.Flipped();
		}
		else if (sd < -1E-06f)
		{
			np = pendingBasePlane;
		}
		else
		{
			if (!hasPendingPlane)
			{
				return;
			}
			np = pendingPlane;
		}
		if (hasPendingPlane && Math.Abs(np.Nx - pendingPlane.Nx) + Math.Abs(np.Ny - pendingPlane.Ny) + Math.Abs(np.Nz - pendingPlane.Nz) + Math.Abs(np.D - pendingPlane.D) < 1E-05f)
		{
			return;
		}
		pendingPlane = np;
		hasPendingPlane = true;
		dirty = true;
		OnCutChanged?.Invoke();
	}

	/// <summary>清空当前未提交的切割点。</summary>
	public void ClearCutPoints()
	{
		if (cutPointCount == 0 && !hasPendingPlane)
		{
			return;
		}
		cutPointCount = 0;
		hasPendingPlane = false;
		cutP1Preview = null;
		cutP2Preview = null;
		dirty = true;
		OnCutChanged?.Invoke();
	}

	/// <summary>退回上一个未提交的切割点。</summary>
	public bool RemoveLastCutPoint()
	{
		if (cutPointCount == 0)
		{
			return false;
		}
		if (cutPointCount >= 2)
		{
			cutPointCount = 1;
			hasPendingPlane = false;
			cutP2Preview = null;
			dirty = true;
			OnCutChanged?.Invoke();
			return true;
		}
		cutPointCount = 0;
		hasPendingPlane = false;
		cutP1Preview = null;
		dirty = true;
		OnCutChanged?.Invoke();
		return true;
	}

	public bool HasCutPoints => cutPointCount > 0;

	private void ApplyCutSide(int mx, int my)
	{
		if (src.PointCount >= 2 && CursorRaw(mx, my, out var sx, out var sz))
		{
			int num = WeaponRefine.SideSign(src.PointXs(), src.PointZs(), sx, sz);
			if (num != 0)
			{
				src.Side = -num;
			}
		}
	}

	/// <summary>
	/// 框选的落点：优先钉在鼠标指到的体素上（吸体素格也最准），
	/// 指不到料才退回"顶面平面投影"，这样起点永远压在你看见的那颗体素上。
	/// space &lt; 0 表示由这里自己决定落在哪一层，否则统一换算到指定层（拖动中要固定层）。
	/// </summary>
	private int CursorLocal(int mx, int my, float mbx, float mby, float plx, float plz, int space, out float lx, out float lz)
	{
		SecXform[] sp = src.Spaces();
		if (CursorSource(mx, my, out var sx, out var sz, out var space2))
		{
			int result = ((space < 0) ? space2 : space);
			lx = sx;
			lz = sz;
			return result;
		}
		int num = ((space < 0) ? src.SpaceAtScreen(mbx, mby) : space);
		SecTree.FromModel(src.Sections, sp, num, plx, plz, out lx, out lz);
		return num;
	}

	public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
	{
		//IL_0016: Unknown result type (might be due to invalid IL or missing references)
		//IL_001c: Invalid comparison between Unknown and I4
		//IL_0054: Unknown result type (might be due to invalid IL or missing references)
		//IL_005a: Invalid comparison between Unknown and I4
		//IL_0099: Unknown result type (might be due to invalid IL or missing references)
		if (!((GuiElement)this).IsPositionInside(args.X, args.Y))
		{
			return;
		}
		if ((int)args.Button == 1)
		{
			panning = true;
			orbiting = false;
			lastX = args.X;
			lastY = args.Y;
			opDragging = false;
			args.Handled = true;
		}
		else if ((int)args.Button == 2)
		{
			orbiting = true;
			panning = false;
			orbitMoved = false;
			lastX = args.X;
			lastY = args.Y;
			opDragging = false;
			args.Handled = true;
		}
		else
		{
			if ((int)args.Button != 0 || src == null)
			{
				return;
			}
			if (Mode == RefineMode.None)
			{
				args.Handled = true;
				return;
			}
			lastX = args.X;
			lastY = args.Y;
			downX = args.X;
			downY = args.Y;
			if (Mode == RefineMode.Section)
			{
				float planeY = src.ThkSub;
				if (!RayPlane(args.X, args.Y, planeY, out var px, out var pz))
				{
					return;
				}
				ScreenToBuf(args.X, args.Y, out var bx, out var by);
				opDragging = true;
				opMoved = false;
				opSel = false;
				opGiz = Giz.None;
				WeaponSections.Sec selectedSection = src.SelectedSection;
				if (selectedSection != null)
				{
					Giz giz = HitGizmo(selectedSection, bx, by);
					if (giz != Giz.None)
					{
						opGiz = giz;
						if (giz == Giz.Rotate)
						{
							src.BeginRotate(selectedSection, px, pz);
						}
						else
						{
							src.BeginMove(selectedSection, px, pz);
							grabX = px;
							grabZ = pz;
							if (giz == Giz.MoveX || giz == Giz.MoveZ)
							{
								SecWorld(selectedSection, (float)(selectedSection.X0 + selectedSection.X1) * 0.5f, (float)(selectedSection.Z0 + selectedSection.Z1) * 0.5f, out axisBaseX, out axisBaseZ);
								ScreenRay(args.X, args.Y, out var ox, out var oy, out var oz, out var dx, out var dy, out var dz);
								src.SpaceOf(selectedSection).Vec((giz == Giz.MoveX) ? 1f : 0f, (giz == Giz.MoveX) ? 0f : 1f, out var ox2, out var oz2);
								if (!RayAxisT(ox, oy, oz, dx, dy, dz, axisBaseX, RingY, axisBaseZ, ox2, 0f, oz2, out axisT0))
								{
									axisT0 = 0f;
								}
							}
						}
						args.Handled = true;
						return;
					}
				}
				WeaponSections.Sec sec = null;
				int num = -1;
				if (CursorSource(args.X, args.Y, out var _, out var _, out var space))
				{
					num = space;
					if (space >= 0 && space < src.Sections.Count)
					{
						sec = src.Sections[space];
					}
				}
				if (sec == null)
				{
					num = src.SpaceAtScreen(bx, by);
					if (num < 0 || num >= src.Sections.Count)
					{
						SecXform[] sp = src.Spaces();
						for (int num2 = src.Sections.Count - 1; num2 >= 0; num2--)
						{
							SecTree.FromModel(src.Sections, sp, num2, px, pz, out var lx, out var lz);
							if (src.Sections[num2].Contains(lx, lz))
							{
								num = num2;
								break;
							}
						}
					}
					if (num >= 0 && num < src.Sections.Count)
					{
						sec = src.Sections[num];
					}
				}
				if (sec != null)
				{
					src.Select(sec);
					pressOnSection = true;
				}
				else
				{
					pressOnSection = false;
				}
				int space2 = CursorLocal(args.X, args.Y, bx, by, px, pz, num, out var lx2, out var lz2);
				opSel = true;
				src.BeginSel(space2, GuiElementRefineCanvas.SnapVox(lx2), GuiElementRefineCanvas.SnapVox(lz2));
				args.Handled = true;
			}
			else
			{
				if (!CursorCell(args.X, args.Y, out var gx, out var gz))
				{
					return;
				}
				if (Mode == RefineMode.Erase)
				{
					src.BeginStrokeUndo();
					eraseOn = !src.IsEraseCell(gx, gz);
					strokeChanged = src.SetEraseCell(gx, gz, eraseOn);
					opDragging = true;
					paintLastOk = true;
					paintLastX = gx;
					paintLastZ = gz;
					opSel = false;
					opGiz = Giz.None;
				}
				else if (Mode == RefineMode.Edge)
				{
					src.BeginStrokeUndo();
					edgePaintOn = !src.IsEdgeCell(gx, gz);
					strokeChanged = src.SetEdgeCell(gx, gz, edgePaintOn);
					opDragging = true;
					paintLastOk = true;
					paintLastX = gx;
					paintLastZ = gz;
					opSel = false;
					opGiz = Giz.None;
				}
				else if (Mode == RefineMode.Cut)
				{
					if (cutPointCount >= 2)
					{
						UpdatePendingPlaneFromCursor(args.X, args.Y);
						if (hasPendingPlane)
						{
							OnSubmit?.Invoke();
						}
					}
					else
					{
						AddCutPoint(args.X, args.Y);
					}
				}
				else
				{
					src.AddPointAt(gx, gz);
				}
				args.Handled = true;
			}
		}
	}

	public override void OnMouseMove(ICoreClientAPI api, MouseEvent args)
	{
		if (panning)
		{
			int num = args.X - lastX;
			int num2 = args.Y - lastY;
			lastX = args.X;
			lastY = args.Y;
			if (num != 0 || num2 != 0)
			{
				float num3 = (float)base.Bounds.OuterWidth - 6f;
				float num4 = (float)base.Bounds.OuterHeight - 6f;
				if (num3 < 8f)
				{
					num3 = 8f;
				}
				if (num4 < 8f)
				{
					num4 = 8f;
				}
				panX += (float)(num * 1248) / num3;
				panY += (float)(num2 * 530) / num4;
				dirty = true;
				args.Handled = true;
			}
			return;
		}
		if (orbiting)
		{
			int num5 = args.X - lastX;
			int num6 = args.Y - lastY;
			lastX = args.X;
			lastY = args.Y;
			if (num5 != 0 || num6 != 0)
			{
				orbitMoved = true;
			}
			if (num5 != 0 || num6 != 0)
			{
				yaw += (float)num5 * 0.55f;
				pitch += (float)num6 * 0.45f;
				if (pitch > 82f)
				{
					pitch = 82f;
				}
				if (pitch < -16f)
				{
					pitch = -16f;
				}
				if (yaw > 360f)
				{
					yaw -= 360f;
				}
				if (yaw < -360f)
				{
					yaw += 360f;
				}
				dirty = true;
				args.Handled = true;
			}
			return;
		}
		if (opDragging && src != null)
		{
			if (Mode == RefineMode.Section && opGiz == Giz.Body && !opMoved && Dist(args.X, args.Y, downX, downY) < 4f)
			{
				args.Handled = true;
				return;
			}
			opMoved = true;
			int gx2;
			int gz2;
			if (Mode == RefineMode.Section)
			{
				if (!RayPlane(args.X, args.Y, src.ThkSub, out var px, out var pz))
				{
					return;
				}
				if (opGiz == Giz.Rotate)
				{
					src.DragRotate(px, pz, CtrlDown());
				}
				else if (opGiz == Giz.MoveX || opGiz == Giz.MoveZ)
				{
					ScreenRay(args.X, args.Y, out var ox, out var oy, out var oz, out var dx, out var dy, out var dz);
					if (RayAxisT(ox, oy, oz, dx, dy, dz, axisBaseX, RingY, axisBaseZ, (opGiz == Giz.MoveX) ? 1f : 0f, 0f, (opGiz == Giz.MoveX) ? 0f : 1f, out var t))
					{
						float num7 = t - axisT0;
						if (opGiz == Giz.MoveX)
						{
							src.MoveByCells(num7, 0f, CtrlDown());
						}
						else
						{
							src.MoveByCells(0f, num7, CtrlDown());
						}
					}
				}
				else if (opGiz == Giz.MovePlane)
				{
					src.MoveByCells(px - grabX, pz - grabZ, CtrlDown());
				}
				else if (opSel)
				{
					ScreenToBuf(args.X, args.Y, out var bx, out var by);
					CursorLocal(args.X, args.Y, bx, by, px, pz, src.SelSpace, out var lx, out var lz);
					src.DragSel(GuiElementRefineCanvas.SnapVox(lx), GuiElementRefineCanvas.SnapVox(lz));
				}
			}
			else if (Mode == RefineMode.Erase)
			{
				if (CursorCell(args.X, args.Y, out var gx, out var gz))
				{
					if (PaintLine(gx, gz, eraseOn))
					{
						strokeChanged = true;
					}
					paintLastX = gx;
					paintLastZ = gz;
					paintLastOk = true;
				}
			}
			else if (Mode == RefineMode.Edge && CursorCell(args.X, args.Y, out gx2, out gz2))
			{
				if (PaintLine(gx2, gz2, edgePaintOn))
				{
					strokeChanged = true;
				}
				paintLastX = gx2;
				paintLastZ = gz2;
				paintLastOk = true;
			}
			UpdateHover(args.X, args.Y);
			args.Handled = true;
			return;
		}
		UpdateHover(args.X, args.Y);
		if (Mode == RefineMode.Cut && !orbiting && !panning && !opDragging && cutPointCount >= 2 && ((GuiElement)this).IsPositionInside(args.X, args.Y))
		{
			UpdatePendingPlaneFromCursor(args.X, args.Y);
		}
		if (Mode == RefineMode.Section && !opDragging && !orbiting && !panning && src.SelectedSection != null && ((GuiElement)this).IsPositionInside(args.X, args.Y))
		{
			ScreenToBuf(args.X, args.Y, out var bx2, out var by2);
			Giz giz = HitGizmo(src.SelectedSection, bx2, by2);
			if (giz != hoverGiz)
			{
				hoverGiz = giz;
				dirty = true;
			}
		}
		else if (hoverGiz != Giz.None)
		{
			hoverGiz = Giz.None;
			dirty = true;
		}
	}

	/// <summary>按住 Ctrl（吸附用）。</summary>
	private bool CtrlDown()
	{
		bool[] keyboardKeyState = base.api.Input.KeyboardKeyState;
		if (keyboardKeyState == null)
		{
			return false;
		}
		int num = 3;
		int num2 = 4;
		if (num < 0 || num >= keyboardKeyState.Length || !keyboardKeyState[num])
		{
			if (num2 >= 0 && num2 < keyboardKeyState.Length)
			{
				return keyboardKeyState[num2];
			}
			return false;
		}
		return true;
	}

	/// <summary>
	/// 射线与一条过 p、方向 dir 的直线的最近点在直线上离 p 的距离。
	/// 和 VSDirector 里沿轴拖动用的是同一套解（只在轴向偏移上取值，所以视角斜也不会飘）。
	/// </summary>
	private static bool RayAxisT(float ox, float oy, float oz, float dx, float dy, float dz, float px, float py, float pz, float ax, float ay, float az, out float t)
	{
		t = 0f;
		float num = ox - px;
		float num2 = oy - py;
		float num3 = oz - pz;
		float num4 = dx * ax + dy * ay + dz * az;
		float num5 = 1f - num4 * num4;
		if (num5 < 0.0001f)
		{
			return false;
		}
		float num6 = dx * num + dy * num2 + dz * num3;
		float num7 = ax * num + ay * num2 + az * num3;
		t = (num7 - num4 * num6) / num5;
		return true;
	}

	public override void OnMouseUp(ICoreClientAPI api, MouseEvent args)
	{
		//IL_0037: Unknown result type (might be due to invalid IL or missing references)
		//IL_003d: Invalid comparison between Unknown and I4
		if (panning)
		{
			panning = false;
			args.Handled = true;
			((GuiElement)this).OnMouseUp(api, args);
			return;
		}
		if (orbiting)
		{
			orbiting = false;
			if (!orbitMoved && (int)args.Button == 2)
			{
				yaw = -36f;
				pitch = 38f;
				zoom = 1f;
				panX = 0f;
				panY = 0f;
				dirty = true;
			}
			args.Handled = true;
			((GuiElement)this).OnMouseUp(api, args);
			return;
		}
		if (opDragging && src != null)
		{
			opDragging = false;
			if (Mode == RefineMode.Section)
			{
				if (opGiz == Giz.Rotate)
				{
					src.EndRotate();
				}
				else if (opGiz == Giz.Body || opGiz == Giz.MoveX || opGiz == Giz.MoveZ || opGiz == Giz.MovePlane)
				{
					src.EndMove();
				}
				else if (opSel)
				{
					if (opMoved)
					{
						src.EndSel();
					}
					else
					{
						src.EndSel();
						if (!pressOnSection)
						{
							src.Select(null);
						}
					}
				}
			}
			opGiz = Giz.None;
			opSel = false;
			opMoved = false;
			paintLastOk = false;
			src.EndStrokeUndo(strokeChanged);
			strokeChanged = false;
			args.Handled = true;
		}
		UpdateHover(args.X, args.Y);
		((GuiElement)this).OnMouseUp(api, args);
	}

	public override void OnMouseWheel(ICoreClientAPI api, MouseWheelEventArgs args)
	{
		if (!((GuiElement)this).IsPositionInside(api.Input.MouseX, api.Input.MouseY))
		{
			return;
		}
		float deltaY = args.DeltaY;
		if (deltaY != 0f)
		{
			zoom *= ((deltaY > 0f) ? 1.1f : 0.9f);
			if (zoom < 0.55f)
			{
				zoom = 0.55f;
			}
			if (zoom > 2.8f)
			{
				zoom = 2.8f;
			}
			dirty = true;
			args.SetHandled(true);
		}
	}

	public override void Dispose()
	{
		try
		{
			if (tex != null)
			{
				tex.Dispose();
				tex = null;
			}
		}
		catch
		{
		}
		((GuiElement)this).Dispose();
	}
}
