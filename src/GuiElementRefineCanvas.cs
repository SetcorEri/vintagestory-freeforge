/// <summary>精修画布：画刀口线、画刃线、刷子抹料，以及笔画命中判定。</summary>

using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Freeforge;

public class GuiElementRefineCanvas : GuiElement
{
	public Action OnSubmit;

	public Action OnPreviewChanged;

	private readonly int gw;

	private readonly int gh;

	private readonly bool[] solid;

	private readonly bool[] raw;

	private readonly bool[] remove;

	private readonly List<WeaponRefine.CutRec> cuts;

	private readonly List<int> px = new List<int>();

	private readonly List<int> pz = new List<int>();

	private float[] curve;

	private int curX;

	private int curZ;

	private int side = 1;

	private readonly List<int> eraseCells = new List<int>();

	private readonly List<int> edgeCells = new List<int>();

	private readonly List<float[]> edges;

	/// <summary>已保存的数学切割平面（模型空间，保留侧 n·p+d >= 0）。</summary>
	public readonly List<PlaneCut.Plane> Planes;

	public readonly int[] ColLo;

	/// <summary>每体素列的厚度占位（体素下标，-1 = 空列）。</summary>
	public readonly int[] ColHi;

	public readonly int VoxGw;

	public readonly int VoxGh;

	public readonly int MinLo;

	public readonly int ThkSub;

	private float[] cover;

	private const int MaxPoints = 16;

	private readonly List<WeaponSections.Sec> sections;

	private bool selDragging;

	private bool rotDragging;

	private int selX0;

	private int selZ0;

	private int selX1;

	private int selZ1;

	/// <summary>框选是在哪一层里画的。</summary>
	private int selSpace = -1;

	private WeaponSections.Sec rotTarget;

	private float rotStartAngle;

	private float rotGrabAngle;

	private SecXform[] spaces = new SecXform[0];

	public readonly List<float[]> SecQuads = new List<float[]>();

	/// <summary>分区最大转角：超过 45° 就会自己打结，硬限住。</summary>
	public const float SectionMaxDeg = 15f;

	private static readonly List<float[]> undoStack = new List<float[]>();

	private static readonly List<float[]> redoStack = new List<float[]>();

	private static ItemStack undoOwner;

	private float[] pendingUndo;

	/// <summary>当前选中的分区（预览里按它洗色、画手柄）。</summary>
	public WeaponSections.Sec SelectedSection;

	/// <summary>拖动中的实时读数（状态行显示），松开就清掉。</summary>
	public string DragInfo;

	private WeaponSections.Sec moveTarget;

	private float moveStartOffX;

	private float moveStartOffZ;

	private float moveOffX;

	private float moveOffZ;

	public int Gw => gw;

	public int Gh => gh;

	public List<WeaponSections.Sec> Sections => sections;

	public List<float[]> Edges => edges;

	public List<WeaponRefine.CutRec> Cuts => cuts;

	public float[] Curve => curve;

	/// <summary>当前工作方式。Erase = 单格擦除，Edge = 画刃线，Cut = 划线裁剪，Section = 分区。</summary>
	public RefineMode Mode { get; set; }

	public bool EraseMode => Mode == RefineMode.Erase;

	public bool EdgeMode => Mode == RefineMode.Edge;

	public int EraseCount => eraseCells.Count;

	/// <summary>刃口模式涂抹了几格（还没提交的部分）。</summary>
	public int EdgePaintCount => edgeCells.Count;

	public int EdgeCount => edges.Count;

	/// <summary>已保存的刃线总长（1/64 子格）。</summary>
	public float EdgeLenTotalSub => WeaponRefine.EdgeLengthSub(edges);

	/// <summary>当前正在画的那一段长度（1/64 子格）。</summary>
	public float EdgeLenSub
	{
		get
		{
			if (curve == null || curve.Length < 4)
			{
				return 0f;
			}
			float num = 0f;
			for (int i = 0; i + 3 < curve.Length; i += 2)
			{
				num += WeaponRefine.DistPoint(curve[i], curve[i + 1], curve[i + 2], curve[i + 3]);
			}
			return num;
		}
	}

	public float[] CurvePts => curve;

	public int RemovedCount { get; private set; }

	public int AllowanceSub { get; set; }

	public int BaselineSub { get; set; } = 1;

	public int Side
	{
		get
		{
			return side;
		}
		set
		{
			side = ((value >= 0) ? 1 : (-1));
		}
	}

	/// <summary>框选是在哪一层里画的。</summary>
	public int SelSpace => selSpace;

	public int SectionCount => sections.Count;

	public bool CanUndo => undoStack.Count > 0;

	public bool CanRedo => redoStack.Count > 0;

	public bool CanUndoNow
	{
		get
		{
			if (pendingUndo == null)
			{
				return undoStack.Count > 0;
			}
			return true;
		}
	}

	public bool HasLine => px.Count >= 2;

	/// <summary>划线已经点了几个点（1 = 起点，2 = 起点+终点，第 3 下确认裁切）。</summary>
	public int PointCount => px.Count;

	public bool IsMoving => moveTarget != null;

	public bool IsRotating => rotTarget != null;

	/// <summary>这一格有多少（0..1）还留着料。</summary>
	public float CoverAt(int i)
	{
		if (cover != null && i >= 0 && i < cover.Length)
		{
			return cover[i];
		}
		return 1f;
	}

	/// <summary>按所有刀口 + 正在画的那一刀，重算每格的保留比例。</summary>
	private void RecomputeCover()
	{
		int num = gw * gh;
		if (num <= 0)
		{
			return;
		}
		if (cover == null || cover.Length != num)
		{
			cover = new float[num];
		}
		for (int i = 0; i < num; i++)
		{
			cover[i] = 1f;
		}
		if (cuts != null && cuts.Count > 0)
		{
			for (int j = 0; j < gh; j++)
			{
				for (int k = 0; k < gw; k++)
				{
					int num2 = j * gw + k;
					for (int l = 0; l < cuts.Count; l++)
					{
						float num3 = WeaponRefine.CutSignedDist(cuts[l], (float)k + 0.5f, (float)j + 0.5f);
						if (num3 + 0.5f < cover[num2])
						{
							cover[num2] = num3 + 0.5f;
							if (cover[num2] < 0f)
							{
								cover[num2] = 0f;
							}
						}
					}
				}
			}
		}
		if (curve == null || curve.Length < 4 || px.Count < 2 || side == 0)
		{
			return;
		}
		for (int m = 0; m < gw; m++)
		{
			if (!WeaponRefine.ZAtX(curve, (float)m + 0.5f, out var z))
			{
				continue;
			}
			for (int n = 0; n < gh; n++)
			{
				int num4 = n * gw + m;
				float num5 = (float)n + 0.5f;
				float num6 = ((side > 0) ? (num5 - z) : (z - num5)) + 0.5f;
				if (num6 < 0f)
				{
					num6 = 0f;
				}
				else if (num6 > 1f)
				{
					num6 = 1f;
				}
				if (num6 < cover[num4])
				{
					cover[num4] = num6;
				}
			}
		}
	}

	/// <summary>这一格现在还有没有料（已扣掉这次面板里涂掉/要磨掉的）。</summary>
	public bool SolidAt(int i)
	{
		if (solid[i])
		{
			return !remove[i];
		}
		return false;
	}

	public void ClearErase()
	{
		eraseCells.Clear();
		BuildPreview();
	}

	public void ClearEdgePaint()
	{
		edgeCells.Clear();
		BuildPreview();
	}

	public void ClearPoints()
	{
		px.Clear();
		pz.Clear();
		curve = null;
		RecomputeCover();
		BuildPreview();
	}

	public void ClearEdges()
	{
		edges.Clear();
		BuildPreview();
	}

	public int[] EraseCis()
	{
		return eraseCells.ToArray();
	}

	/// <summary>
	/// 这一刀已经发出去了：本地先把它记成一刀（削掉那半边、清掉点），
	/// 面板就这么开着继续修，不用关了再开。
	/// </summary>
	public void CommitCutLocal(int cutSide)
	{
		if (curve != null && curve.Length >= 4)
		{
			float minX = Math.Min(curve[0], curve[curve.Length - 2]);
			float maxX = Math.Max(curve[0], curve[curve.Length - 2]);
			cuts.Add(new WeaponRefine.CutRec
			{
				Side = ((cutSide >= 0) ? 1 : (-1)),
				Extend = false,
				MinX = minX,
				MaxX = maxX,
				Pts = curve
			});
			for (int i = 0; i < gh; i++)
			{
				for (int j = 0; j < gw; j++)
				{
					int num = i * gw + j;
					if (solid[num] && WeaponRefine.CutSignedDist(cuts[cuts.Count - 1], (float)j + 0.5f, (float)i + 0.5f) <= 0f)
					{
						solid[num] = false;
					}
				}
			}
			WeaponRefine.CullIslands(solid, gw, gh);
		}
		px.Clear();
		pz.Clear();
		curve = null;
		RecomputeCover();
		BuildPreview();
	}

	public int[] EdgePaintCis()
	{
		return edgeCells.ToArray();
	}

	public string SideName()
	{
		return Loc.L((side >= 0) ? "ui-refine-side-down" : "ui-refine-side-up");
	}

	public GuiElementRefineCanvas(ICoreClientAPI capi, ElementBounds bounds, int gw, int gh, bool[] raw, bool[] solid, List<WeaponRefine.CutRec> cuts, List<float[]> edges, List<WeaponSections.Sec> sections, int[] colLo, int[] colHi, int voxGw, int voxGh, int minLo, int thkSub, List<PlaneCut.Plane> planes = null)
		: base(capi, bounds)
	{
		this.gw = gw;
		this.gh = gh;
		this.raw = raw;
		this.solid = solid;
		this.cuts = cuts;
		this.edges = edges ?? new List<float[]>();
		Planes = planes ?? new List<PlaneCut.Plane>();
		this.sections = sections ?? new List<WeaponSections.Sec>();
		RebuildSpaces();
		ColLo = colLo ?? new int[1] { -1 };
		ColHi = colHi ?? new int[1] { -1 };
		VoxGw = voxGw;
		VoxGh = voxGh;
		MinLo = minLo;
		ThkSub = thkSub;
		remove = new bool[gw * gh];
		curX = gw / 2;
		curZ = gh / 2;
		RecomputeCover();
	}

	/// <summary>局部提交一刀平面切割：把被删侧的子格从掩码里去掉并记下平面，不清除连通碎块。</summary>
	public void CommitPlaneCutLocal(PlaneCut.Plane plane)
	{
		Planes.Add(plane);
		float cy = PlaneCut.CellCenterY(MinLo, ThkSub);
		for (int z = 0; z < gh; z++)
		{
			for (int x = 0; x < gw; x++)
			{
				int idx = z * gw + x;
				if (solid[idx] && plane.Signed(PlaneCut.CellCenterX(x), cy, PlaneCut.CellCenterZ(z)) < 0f)
				{
					solid[idx] = false;
				}
			}
		}
		px.Clear();
		pz.Clear();
		curve = null;
		RecomputeCover();
		BuildPreview();
	}

	/// <summary>这一刀会删掉多少个当前实心子格（面板状态行预览用）。</summary>
	public int CountPlaneRemoved(PlaneCut.Plane plane)
	{
		float cy = PlaneCut.CellCenterY(MinLo, ThkSub);
		int num = 0;
		for (int z = 0; z < gh; z++)
		{
			for (int x = 0; x < gw; x++)
			{
				if (solid[z * gw + x] && plane.Signed(PlaneCut.CellCenterX(x), cy, PlaneCut.CellCenterZ(z)) < 0f)
				{
					num++;
				}
			}
		}
		return num;
	}

	/// <summary>这一刀之后还会剩多少个实心子格。</summary>
	public int CountPlaneKept(PlaneCut.Plane plane)
	{
		float cy = PlaneCut.CellCenterY(MinLo, ThkSub);
		int num = 0;
		for (int z = 0; z < gh; z++)
		{
			for (int x = 0; x < gw; x++)
			{
				if (solid[z * gw + x] && plane.Signed(PlaneCut.CellCenterX(x), cy, PlaneCut.CellCenterZ(z)) >= 0f)
				{
					num++;
				}
			}
		}
		return num;
	}

	/// <summary>模型这个位置上料的顶面高度（子格单位）。空列返回顶面平面，用来让框线贴着料走。</summary>
	public float TopAt(float x, float z)
	{
		int num = (int)Math.Floor(x / 4f);
		int num2 = (int)Math.Floor(z / 4f);
		if (num < 0 || num2 < 0 || num >= VoxGw || num2 >= VoxGh)
		{
			return ThkSub;
		}
		int num3 = ColHi[num2 * VoxGw + num];
		if (num3 < 0)
		{
			return ThkSub;
		}
		return (float)(num3 - MinLo + 1) * 4f;
	}

	public SecXform[] Spaces()
	{
		return spaces;
	}

	public void RebuildSpaces()
	{
		spaces = SecTree.Spaces(sections);
		if (SelectedSection != null && !sections.Contains(SelectedSection))
		{
			SelectedSection = null;
		}
	}

	/// <summary>某一块所在那一层（就是它自己转完之后）的变换。</summary>
	public SecXform SpaceOf(WeaponSections.Sec s)
	{
		if (s == null)
		{
			return SecXform.Ident;
		}
		for (int i = 0; i < sections.Count && i < spaces.Length; i++)
		{
			if (sections[i] == s)
			{
				return spaces[i];
			}
		}
		return SecXform.Of(s);
	}

	public SecXform SpaceAt(int i)
	{
		if (i < 0 || i >= spaces.Length)
		{
			return SecXform.Ident;
		}
		return spaces[i];
	}

	public void ClearQuads()
	{
		SecQuads.Clear();
	}

	public void SetQuad(int i, float[] xs, float[] ys)
	{
		while (SecQuads.Count <= i)
		{
			SecQuads.Add(new float[8]);
		}
		float[] array = SecQuads[i];
		for (int j = 0; j < 4; j++)
		{
			array[j * 2] = xs[j];
			array[j * 2 + 1] = ys[j];
		}
	}

	/// <summary>鼠标落在哪一层的框里（越靠后越深）。-1 = 原始模型。</summary>
	public int SpaceAtScreen(float mx, float my)
	{
		int result = -1;
		int num = Math.Min(SecQuads.Count, sections.Count);
		for (int i = 0; i < num; i++)
		{
			if (InQuad(SecQuads[i], mx, my))
			{
				result = i;
			}
		}
		return result;
	}

	private static bool InQuad(float[] q, float x, float y)
	{
		bool flag = false;
		bool flag2 = false;
		for (int i = 0; i < 4; i++)
		{
			int num = (i + 1) & 3;
			float num2 = q[i * 2];
			float num3 = q[i * 2 + 1];
			float num4 = q[num * 2];
			float num5 = q[num * 2 + 1];
			float num6 = (num4 - num2) * (y - num3) - (num5 - num3) * (x - num2);
			if (num6 < 0f)
			{
				flag = true;
			}
			else if (num6 > 0f)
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

	/// <summary>某一块的父层变换（它在哪一层里被框出来的）——给"原位灰框"用。</summary>
	public SecXform ParentSpaceOf(WeaponSections.Sec s)
	{
		if (s == null || s.Parent < 0 || s.Parent >= spaces.Length)
		{
			return SecXform.Ident;
		}
		return spaces[s.Parent];
	}

	public float SectionMaxAngle()
	{
		float num = 0f;
		for (int i = 0; i < sections.Count; i++)
		{
			if (Math.Abs(sections[i].Angle) > Math.Abs(num))
			{
				num = sections[i].Angle;
			}
		}
		return num;
	}

	/// <summary>交给服务端保存的分区数据：每块 8 个数（框 4 + 角度 + 位移 2 + 父层）。</summary>
	public float[] SectionData()
	{
		float[] array = new float[sections.Count * 8];
		for (int i = 0; i < sections.Count; i++)
		{
			WeaponSections.Sec sec = sections[i];
			array[i * 8] = sec.X0;
			array[i * 8 + 1] = sec.X1;
			array[i * 8 + 2] = sec.Z0;
			array[i * 8 + 3] = sec.Z1;
			array[i * 8 + 4] = sec.Angle;
			array[i * 8 + 5] = sec.OffX;
			array[i * 8 + 6] = sec.OffZ;
			array[i * 8 + 7] = sec.Parent;
		}
		return array;
	}

	public void ClearSections()
	{
		if (sections.Count != 0)
		{
			PushUndo();
			sections.Clear();
			SelectedSection = null;
			RebuildSpaces();
			OnPreviewChanged?.Invoke();
		}
	}

	/// <summary>换了另一件胚料就清空历史；同一件（面板关了再开）继续用。</summary>
	public static void BindOwner(ItemStack stack)
	{
		if (undoOwner != stack)
		{
			undoOwner = stack;
			undoStack.Clear();
			redoStack.Clear();
		}
	}

	/// <summary>把当前所有分区、划线的点、涂着的刃口格打一份快照（撤销要一把退干净）。</summary>
	private float[] Snapshot()
	{
		int count = sections.Count;
		int count2 = px.Count;
		int count3 = edgeCells.Count;
		float[] array = new float[2 + count * 8 + 1 + count2 * 2 + 1 + count3];
		int num = 0;
		array[num++] = count;
		array[num++] = ((SelectedSection == null) ? (-1) : sections.IndexOf(SelectedSection));
		for (int i = 0; i < count; i++)
		{
			WeaponSections.Sec sec = sections[i];
			array[num++] = sec.X0;
			array[num++] = sec.X1;
			array[num++] = sec.Z0;
			array[num++] = sec.Z1;
			array[num++] = sec.Angle;
			array[num++] = sec.OffX;
			array[num++] = sec.OffZ;
			array[num++] = sec.Parent;
		}
		array[num++] = count2;
		for (int j = 0; j < count2; j++)
		{
			array[num++] = px[j];
			array[num++] = pz[j];
		}
		array[num++] = count3;
		for (int k = 0; k < count3; k++)
		{
			array[num++] = edgeCells[k];
		}
		return array;
	}

	private void Restore(float[] a)
	{
		if (a == null || a.Length < 2)
		{
			return;
		}
		sections.Clear();
		edgeCells.Clear();
		px.Clear();
		pz.Clear();
		int num = 0;
		int num2 = (int)a[num++];
		int num3 = (int)a[num++];
		for (int i = 0; i < num2; i++)
		{
			if (num + 7 >= a.Length)
			{
				break;
			}
			WeaponSections.Sec item = new WeaponSections.Sec
			{
				X0 = (int)a[num],
				X1 = (int)a[num + 1],
				Z0 = (int)a[num + 2],
				Z1 = (int)a[num + 3],
				Angle = a[num + 4],
				OffX = a[num + 5],
				OffZ = a[num + 6],
				Parent = (int)a[num + 7]
			};
			num += 8;
			sections.Add(item);
		}
		if (num < a.Length)
		{
			int num4 = (int)a[num++];
			for (int j = 0; j < num4; j++)
			{
				if (num + 1 >= a.Length)
				{
					break;
				}
				px.Add((int)a[num]);
				pz.Add((int)a[num + 1]);
				num += 2;
			}
		}
		if (num < a.Length)
		{
			int num5 = (int)a[num++];
			for (int k = 0; k < num5; k++)
			{
				if (num >= a.Length)
				{
					break;
				}
				edgeCells.Add((int)a[num++]);
			}
		}
		RebuildSpaces();
		SelectedSection = ((num3 >= 0 && num3 < sections.Count) ? sections[num3] : null);
		curve = (HasLine ? WeaponRefine.SampleCurve(px.ToArray(), pz.ToArray()) : null);
		BuildPreview();
		OnPreviewChanged?.Invoke();
	}

	/// <summary>改之前先存一份（改一步就能退一步）。</summary>
	public void PushUndo()
	{
		undoStack.Add(Snapshot());
		if (undoStack.Count > 60)
		{
			undoStack.RemoveAt(0);
		}
		redoStack.Clear();
	}

	/// <summary>拖动类操作：真的动了才记一步，点了没拖不算。</summary>
	private void CommitPendingUndo()
	{
		if (pendingUndo != null)
		{
			undoStack.Add(pendingUndo);
			if (undoStack.Count > 60)
			{
				undoStack.RemoveAt(0);
			}
			redoStack.Clear();
			pendingUndo = null;
		}
	}

	private void BeginPendingUndo()
	{
		pendingUndo = Snapshot();
	}

	private void DropPendingUndo()
	{
		pendingUndo = null;
	}

	/// <summary>一次拖动（一次涂抹）开始时记一步：松手才算数，中间不会塞满撤销栈。</summary>
	public void BeginStrokeUndo()
	{
		BeginPendingUndo();
	}

	public void EndStrokeUndo(bool changed)
	{
		if (changed)
		{
			CommitPendingUndo();
		}
		else
		{
			DropPendingUndo();
		}
	}

	public void UndoSection()
	{
		if (undoStack.Count != 0)
		{
			redoStack.Add(Snapshot());
			float[] a = undoStack[undoStack.Count - 1];
			undoStack.RemoveAt(undoStack.Count - 1);
			pendingUndo = null;
			Restore(a);
		}
	}

	public void RedoSection()
	{
		if (redoStack.Count != 0)
		{
			undoStack.Add(Snapshot());
			float[] a = redoStack[redoStack.Count - 1];
			redoStack.RemoveAt(redoStack.Count - 1);
			pendingUndo = null;
			Restore(a);
		}
	}

	private static float AngleDeg(float pvx, float pvz, float x, float z)
	{
		return (float)(Math.Atan2(z - pvz, x - pvx) * 180.0 / Math.PI);
	}

	/// <summary>把分区旋到鼠标方向：抓住的那一条跟着指针走，最大 ±45°。</summary>
	private void DragSection(int cx, int cz)
	{
		if (rotTarget == null)
		{
			return;
		}
		float num = (float)cx + 0.5f;
		float num2 = (float)cz + 0.5f;
		float num3 = num - rotTarget.PivotX;
		float num4 = num2 - rotTarget.PivotZ;
		if (!(num3 * num3 + num4 * num4 < 9f))
		{
			float num5;
			for (num5 = AngleDeg(rotTarget.PivotX, rotTarget.PivotZ, num, num2) - rotGrabAngle; num5 > 180f; num5 -= 360f)
			{
			}
			for (; num5 < -180f; num5 += 360f)
			{
			}
			float num6 = rotStartAngle + num5;
			if (num6 > 15f)
			{
				num6 = 15f;
			}
			if (num6 < -15f)
			{
				num6 = -15f;
			}
			if (Math.Abs(num6 - rotTarget.Angle) > 0.01f)
			{
				CommitPendingUndo();
				rotTarget.Angle = num6;
				OnPreviewChanged?.Invoke();
			}
		}
	}

	/// <summary>把一块分区的四角按旋转算到屏幕坐标。</summary>
	private void SectionCorners(WeaponSections.Sec s, double ox, double oy, double cw, float[] sx, float[] sy)
	{
		float num = s.Angle * (float)Math.PI / 180f;
		float num2 = (float)Math.Cos(num);
		float num3 = (float)Math.Sin(num);
		float pivotX = s.PivotX;
		float pivotZ = s.PivotZ;
		float[] array = new float[4] { s.X0, s.X1, s.X1, s.X0 };
		float[] array2 = new float[4] { s.Z0, s.Z0, s.Z1, s.Z1 };
		for (int i = 0; i < 4; i++)
		{
			float num4 = array[i] - pivotX;
			float num5 = array2[i] - pivotZ;
			float num6 = pivotX + num4 * num2 - num5 * num3;
			float num7 = pivotZ + num4 * num3 + num5 * num2;
			sx[i] = (float)(ox + (double)num6 * cw);
			sy[i] = (float)(oy + (double)((float)gh - num7) * cw);
		}
	}

	private void DrawScreenSeg(float x0, float y0, float x1, float y1, float z, int color, float thick)
	{
		float num = x1 - x0;
		float num2 = y1 - y0;
		int num3 = (int)Math.Ceiling(Math.Max(Math.Abs(num), Math.Abs(num2))) + 1;
		if (num3 < 1)
		{
			num3 = 1;
		}
		if (num3 > 3000)
		{
			num3 = 3000;
		}
		for (int i = 0; i < num3; i++)
		{
			float num4 = ((num3 <= 1) ? 0f : ((float)i / (float)(num3 - 1)));
			base.api.Render.RenderRectangle(x0 + num * num4, y0 + num2 * num4, z, thick, thick, color);
		}
	}

	/// <summary>分区：整块画成旋转后的半透明四边形（按行扫描填充，边缘是直的，不再是格子堆）。</summary>
	private void DrawSections(double ox, double oy, double cw)
	{
		float[] array = new float[4];
		float[] array2 = new float[4];
		for (int i = 0; i < sections.Count; i++)
		{
			WeaponSections.Sec sec = sections[i];
			SectionCorners(sec, ox, oy, cw, array, array2);
			bool flag = Math.Abs(sec.Angle) > 0.01f;
			int color = (flag ? 1189321276 : 1011599615);
			int num = (flag ? (-1004459) : (-9448449));
			FillPoly4(array, array2, 61.4f, color, ox, oy, (double)gw * cw, (double)gh * cw);
			for (int j = 0; j < 4; j++)
			{
				int num2 = (j + 1) & 3;
				DrawScreenSeg(array[j], array2[j], array[num2], array2[num2], 61.8f, num, 2f);
			}
			double num3 = ox + (double)sec.PivotX * cw;
			double num4 = oy + (double)((float)gh - sec.PivotZ) * cw;
			base.api.Render.RenderRectangle((float)(num3 - 3.0), (float)(num4 - 3.0), 62f, 6f, 6f, num);
		}
		if (selDragging)
		{
			int num5 = Math.Min(selX0, selX1);
			int num6 = Math.Max(selX0, selX1);
			int num7 = Math.Min(selZ0, selZ1);
			int num8 = Math.Max(selZ0, selZ1);
			float num9 = (float)(ox + (double)num5 * cw);
			float num10 = (float)(oy + (double)(gh - num8 - 1) * cw);
			float num11 = (float)((double)(num6 - num5 + 1) * cw);
			float num12 = (float)((double)(num8 - num7 + 1) * cw);
			base.api.Render.RenderRectangle(num9, num10, 61.4f, num11, num12, 877188863);
			DrawScreenSeg(num9, num10, num9 + num11, num10, 61.9f, -7347969, 2f);
			DrawScreenSeg(num9, num10 + num12, num9 + num11, num10 + num12, 61.9f, -7347969, 2f);
			DrawScreenSeg(num9, num10, num9, num10 + num12, 61.9f, -7347969, 2f);
			DrawScreenSeg(num9 + num11, num10, num9 + num11, num10 + num12, 61.9f, -7347969, 2f);
		}
	}

	/// <summary>凸四边形按行扫描填充（每行一条 1px 横条），裁到网格区域内。</summary>
	private void FillPoly4(float[] sx, float[] sy, float z, int color, double ox, double oy, double areaW, double areaH)
	{
		float num = float.MaxValue;
		float num2 = float.MinValue;
		for (int i = 0; i < 4; i++)
		{
			if (sy[i] < num)
			{
				num = sy[i];
			}
			if (sy[i] > num2)
			{
				num2 = sy[i];
			}
		}
		int num3 = (int)Math.Floor(num);
		int num4 = (int)Math.Ceiling(num2);
		int num5 = (int)oy;
		int num6 = (int)(oy + areaH);
		if (num3 < num5)
		{
			num3 = num5;
		}
		if (num4 > num6)
		{
			num4 = num6;
		}
		float num7 = (float)ox;
		float num8 = (float)(ox + areaW);
		for (int j = num3; j < num4; j++)
		{
			float num9 = (float)j + 0.5f;
			float num10 = float.MaxValue;
			float num11 = float.MinValue;
			for (int k = 0; k < 4; k++)
			{
				int num12 = (k + 1) & 3;
				float num13 = sy[k];
				float num14 = sy[num12];
				if ((!(num9 < num13) || !(num9 < num14)) && (!(num9 >= num13) || !(num9 >= num14)))
				{
					float num15 = (num9 - num13) / (num14 - num13);
					float num16 = sx[k] + (sx[num12] - sx[k]) * num15;
					if (num16 < num10)
					{
						num10 = num16;
					}
					if (num16 > num11)
					{
						num11 = num16;
					}
				}
			}
			if (!(num11 <= num10))
			{
				if (num10 < num7)
				{
					num10 = num7;
				}
				if (num11 > num8)
				{
					num11 = num8;
				}
				if (!(num11 <= num10))
				{
					base.api.Render.RenderRectangle(num10, (float)j, z, num11 - num10, 1f, color);
				}
			}
		}
	}

	public int[] PointXs()
	{
		return px.ToArray();
	}

	public int[] PointZs()
	{
		return pz.ToArray();
	}

	public void RemoveLastPoint()
	{
		if (px.Count > 0)
		{
			PushUndo();
			px.RemoveAt(px.Count - 1);
			pz.RemoveAt(pz.Count - 1);
		}
		RebuildCurve();
	}

	private void RebuildCurve()
	{
		curve = (HasLine ? WeaponRefine.SampleCurve(px.ToArray(), pz.ToArray()) : null);
		RecomputeCover();
		BuildPreview();
	}

	public void RebuildPreviewPublic()
	{
		BuildPreview();
	}

	public bool IsSolidCell(int gx, int gz)
	{
		if (gx >= 0 && gx < gw && gz >= 0 && gz < gh)
		{
			return solid[gz * gw + gx];
		}
		return false;
	}

	/// <summary>在模型上点一个点（划线）。两点成线：已经有起止两点了，这一下当成新的起点。</summary>
	public bool AddPointAt(int gx, int gz)
	{
		if (gx < 0)
		{
			gx = 0;
		}
		else if (gx > gw - 1)
		{
			gx = gw - 1;
		}
		if (gz < 0)
		{
			gz = 0;
		}
		else if (gz > gh - 1)
		{
			gz = gh - 1;
		}
		if (gw <= 0 || gh <= 0)
		{
			return false;
		}
		PushUndo();
		if (px.Count >= 2)
		{
			px.Clear();
			pz.Clear();
		}
		px.Add(gx);
		pz.Add(gz);
		RebuildCurve();
		return true;
	}

	public bool IsEraseCell(int gx, int gz)
	{
		if (gx < 0 || gx >= gw || gz < 0 || gz >= gh)
		{
			return false;
		}
		return eraseCells.Contains(gz * gw + gx);
	}

	/// <summary>涂 / 擦一格（模型上拖笔用）。</summary>
	public bool SetEraseCell(int gx, int gz, bool on)
	{
		if (!IsSolidCell(gx, gz))
		{
			return false;
		}
		int item = gz * gw + gx;
		int num = eraseCells.IndexOf(item);
		if (on)
		{
			if (num >= 0)
			{
				return false;
			}
			eraseCells.Add(item);
		}
		else
		{
			if (num < 0)
			{
				return false;
			}
			eraseCells.RemoveAt(num);
		}
		BuildPreview();
		return true;
	}

	/// <summary>涂 / 擦一格刃口（刃口模式拖笔用）。</summary>
	public bool SetEdgeCell(int gx, int gz, bool on)
	{
		if (!IsSolidCell(gx, gz))
		{
			return false;
		}
		int item = gz * gw + gx;
		int num = edgeCells.IndexOf(item);
		if (on)
		{
			if (num >= 0)
			{
				return false;
			}
			edgeCells.Add(item);
		}
		else
		{
			if (num < 0)
			{
				return false;
			}
			edgeCells.RemoveAt(num);
		}
		BuildPreview();
		return true;
	}

	public bool IsEdgeCell(int gx, int gz)
	{
		if (gx < 0 || gx >= gw || gz < 0 || gz >= gh)
		{
			return false;
		}
		return edgeCells.Contains(gz * gw + gx);
	}

	/// <summary>点中的分区：按"哪一层把它框住"逐层判，最里面那层优先。</summary>
	public WeaponSections.Sec HitSectionAt(float x, float z)
	{
		return SecTree.Deepest(sections, spaces, x, z);
	}

	public void Select(WeaponSections.Sec s)
	{
		if (SelectedSection != s)
		{
			SelectedSection = s;
			OnPreviewChanged?.Invoke();
		}
	}

	/// <summary>整体平移：把这一块里的料（连同它的框）一起按整数格挪，不能挪出锻造面。</summary>
	public void BeginMove(WeaponSections.Sec s, float x, float z)
	{
		moveTarget = s;
		BeginPendingUndo();
		moveStartOffX = s.OffX;
		moveStartOffZ = s.OffZ;
		moveOffX = x;
		moveOffZ = z;
	}

	/// <summary>按"从按下那点开始的位移"挪（单位：子格，4 子格 = 1 体素）。永远从起始位置重算，不累积误差。</summary>
	public void MoveByCells(float dx, float dz, bool snap)
	{
		if (moveTarget != null)
		{
			ParentSpaceOf(moveTarget).InvVec(dx, dz, out var ox, out var oz);
			dx = ox;
			dz = oz;
			float num = (float)Math.Round(dx);
			float num2 = (float)Math.Round(dz);
			if (snap)
			{
				num = (float)Math.Round(dx / 4f) * 4f;
				num2 = (float)Math.Round(dz / 4f) * 4f;
			}
			ApplyMove(moveStartOffX + num, moveStartOffZ + num2);
		}
	}

	private void ApplyMove(float offX, float offZ)
	{
		WeaponSections.Sec sec = moveTarget;
		if (sec != null)
		{
			float num = Math.Max(gw, gh);
			if (offX > num)
			{
				offX = num;
			}
			if (offX < 0f - num)
			{
				offX = 0f - num;
			}
			if (offZ > num)
			{
				offZ = num;
			}
			if (offZ < 0f - num)
			{
				offZ = 0f - num;
			}
			if (!(Math.Abs(offX - sec.OffX) < 0.001f) || !(Math.Abs(offZ - sec.OffZ) < 0.001f))
			{
				CommitPendingUndo();
				sec.OffX = offX;
				sec.OffZ = offZ;
				RebuildSpaces();
				DragInfo = "Δ " + (offX / 4f).ToString("+0.##;-0.##;0") + ", " + (offZ / 4f).ToString("+0.##;-0.##;0");
				OnPreviewChanged?.Invoke();
			}
		}
	}

	public void EndMove()
	{
		if (moveTarget != null)
		{
			moveTarget = null;
			DragInfo = null;
			OnPreviewChanged?.Invoke();
		}
	}

	public void BeginRotate(WeaponSections.Sec s, float x, float z)
	{
		rotTarget = s;
		BeginPendingUndo();
		rotStartAngle = s.Angle;
		SpaceOf(s).Apply(s.PivotX, s.PivotZ, out var ox, out var oz);
		rotGrabAngle = AngleDeg(ox, oz, x, z);
	}

	public void DragRotate(float x, float z, bool snap)
	{
		if (rotTarget == null)
		{
			return;
		}
		SpaceOf(rotTarget).Apply(rotTarget.PivotX, rotTarget.PivotZ, out var ox, out var oz);
		float num = x - ox;
		float num2 = z - oz;
		if (!(num * num + num2 * num2 < 9f))
		{
			float num3;
			for (num3 = AngleDeg(ox, oz, x, z) - rotGrabAngle; num3 > 180f; num3 -= 360f)
			{
			}
			for (; num3 < -180f; num3 += 360f)
			{
			}
			float num4 = rotStartAngle + num3;
			if (snap)
			{
				num4 = (float)Math.Round(num4 / 5f) * 5f;
			}
			if (num4 > 15f)
			{
				num4 = 15f;
			}
			if (num4 < -15f)
			{
				num4 = -15f;
			}
			if (!(Math.Abs(num4 - rotTarget.Angle) < 0.05f))
			{
				rotTarget.Angle = num4;
				RebuildSpaces();
				DragInfo = "∠ " + num4.ToString("0.0") + "°";
				OnPreviewChanged?.Invoke();
			}
		}
	}

	public void EndRotate()
	{
		if (rotTarget != null)
		{
			rotTarget = null;
			DragInfo = null;
			OnPreviewChanged?.Invoke();
		}
	}

	public void BeginSel(int space, int gx, int gz)
	{
		selSpace = space;
		selX0 = (selX1 = gx);
		selZ0 = (selZ1 = gz);
		selDragging = true;
	}

	/// <summary>框选吸附到整格体素（1 体素 = 4 细格），不然框会越框越歪、越难对齐。</summary>
	public static int SnapVox(float v)
	{
		return (int)Math.Round(v / 4f) * 4;
	}

	public void DragSel(int gx, int gz)
	{
		if (selDragging)
		{
			selX1 = gx;
			selZ1 = gz;
		}
	}

	public void EndSel()
	{
		if (!selDragging)
		{
			return;
		}
		selDragging = false;
		int num = Math.Min(selX0, selX1);
		int num2 = Math.Max(selX0, selX1);
		int num3 = Math.Min(selZ0, selZ1);
		int num4 = Math.Max(selZ0, selZ1);
		if (num < 0)
		{
			num = 0;
		}
		if (num3 < 0)
		{
			num3 = 0;
		}
		if (num2 > gw)
		{
			num2 = gw;
		}
		if (num4 > gh)
		{
			num4 = gh;
		}
		if (num2 - num < 1 || num4 - num3 < 1 || (num2 - num < 8 && num4 - num3 < 8))
		{
			return;
		}
		if (selSpace < 0 && sections.Count > 0)
		{
			int num5 = SecTree.DeepestIndex(sections, SecTree.Spaces(sections), (float)(num + num2) * 0.5f, (float)(num3 + num4) * 0.5f);
			if (num5 >= 0 && num5 < sections.Count)
			{
				selSpace = num5;
			}
		}
		PushUndo();
		sections.Add(new WeaponSections.Sec
		{
			X0 = num,
			X1 = num2 + 1,
			Z0 = num3,
			Z1 = num4 + 1,
			Angle = 0f,
			Parent = selSpace
		});
		RebuildSpaces();
		SelectedSection = sections[sections.Count - 1];
		OnPreviewChanged?.Invoke();
	}

	/// <summary>正在框选时的矩形（格坐标），给三维预览描边用。</summary>
	public bool GetSelRect(out int x0, out int z0, out int x1, out int z1)
	{
		x0 = Math.Min(selX0, selX1);
		x1 = Math.Max(selX0, selX1);
		z0 = Math.Min(selZ0, selZ1);
		z1 = Math.Max(selZ0, selZ1);
		return selDragging;
	}

	public override void RenderInteractiveElements(float deltaTime)
	{
		double renderX = base.Bounds.renderX;
		double renderY = base.Bounds.renderY;
		ToGrid(out var ox, out var oy, out var cw);
		base.api.Render.RenderRectangle((float)renderX, (float)renderY, 60f, (float)base.Bounds.OuterWidth, (float)base.Bounds.OuterHeight, -14670806);
		base.api.Render.RenderRectangle((float)ox, (float)oy, 60.5f, (float)(cw * (double)gw), (float)(cw * (double)gh), -15724012);
		bool[] array = new bool[gw];
		double[] array2 = new double[gw];
		double[] array3 = new double[gw];
		bool flag = curve != null && px.Count >= 2 && curve.Length >= 4;
		float num = 0f;
		float num2 = 0f;
		if (px.Count >= 2)
		{
			num = Math.Min(px[0], px[px.Count - 1]);
			num2 = Math.Max(px[0], px[px.Count - 1]);
		}
		for (int i = 0; i < gw; i++)
		{
			int num3 = -1;
			int num4 = -1;
			for (int j = 0; j < gh; j++)
			{
				if (raw[j * gw + i])
				{
					if (num3 < 0)
					{
						num3 = j;
					}
					num4 = j;
				}
			}
			if (num3 < 0)
			{
				array[i] = true;
				continue;
			}
			double num5 = (double)num4 + 1.0;
			double num6 = num3;
			for (int k = 0; k < cuts.Count; k++)
			{
				WeaponRefine.CutRec cutRec = cuts[k];
				if ((!cutRec.Extend && ((float)i + 0.5f < cutRec.MinX || (float)i + 0.5f > cutRec.MaxX)) || !(cutRec.Extend ? WeaponRefine.ZAtXExt(cutRec.Pts, (float)i + 0.5f, out var z, out var _) : WeaponRefine.ZAtX(cutRec.Pts, (float)i + 0.5f, out z)))
				{
					continue;
				}
				if (cutRec.Side > 0)
				{
					if ((double)z > num6)
					{
						num6 = z;
					}
				}
				else if ((double)z < num5)
				{
					num5 = z;
				}
			}
			if (flag)
			{
				float z2 = 0f;
				if ((float)i + 0.5f >= num && (float)i + 0.5f <= num2 && WeaponRefine.ZAtX(curve, (float)i + 0.5f, out z2))
				{
					if (side > 0)
					{
						if ((double)z2 > num6)
						{
							num6 = z2;
						}
					}
					else if ((double)z2 < num5)
					{
						num5 = z2;
					}
				}
			}
			if (num5 <= num6)
			{
				array[i] = true;
				continue;
			}
			array2[i] = num5;
			array3[i] = num6;
		}
		bool[] array4 = new bool[gw * gh];
		for (int l = 0; l < gw; l++)
		{
			if (array[l])
			{
				continue;
			}
			int num7 = (int)Math.Floor(array3[l]);
			int num8 = (int)Math.Ceiling(array2[l]);
			if (num7 < 0)
			{
				num7 = 0;
			}
			if (num8 > gh)
			{
				num8 = gh;
			}
			for (int m = num7; m < num8; m++)
			{
				if (raw[m * gw + l])
				{
					array4[m * gw + l] = true;
				}
			}
		}
		if (WeaponRefine.CullIslands(array4, gw, gh))
		{
			for (int n = 0; n < gw; n++)
			{
				if (array[n])
				{
					continue;
				}
				int num9 = -1;
				int num10 = -1;
				for (int num11 = 0; num11 < gh; num11++)
				{
					if (array4[num11 * gw + n])
					{
						if (num9 < 0)
						{
							num9 = num11;
						}
						num10 = num11;
					}
				}
				if (num9 < 0)
				{
					array[n] = true;
					continue;
				}
				if (array2[n] > (double)(num10 + 1))
				{
					array2[n] = num10 + 1;
				}
				if (array3[n] < (double)num9)
				{
					array3[n] = num9;
				}
				if (array2[n] <= array3[n])
				{
					array[n] = true;
				}
			}
		}
		for (int num12 = 0; num12 < gw; num12++)
		{
			if (!array[num12])
			{
				double num13 = ox + (double)num12 * cw;
				double num14 = oy + ((double)gh - array2[num12]) * cw;
				double num15 = oy + ((double)gh - array3[num12]) * cw;
				int num16 = ((num12 / 4 % 2 == 0) ? (-6645098) : (-7566200));
				base.api.Render.RenderRectangle((float)num13, (float)num14, 61f, (float)Math.Ceiling(cw) + 1f, (float)(num15 - num14), num16);
			}
		}
		for (int num17 = 0; num17 < gh; num17++)
		{
			for (int num18 = 0; num18 < gw; num18++)
			{
				if (remove[num17 * gw + num18])
				{
					double num19 = ox + (double)num18 * cw;
					double num20 = oy + (double)(gh - num17 - 1) * cw;
					base.api.Render.RenderRectangle((float)num19, (float)num20, 61.3f, (float)Math.Ceiling(cw) + 1f, (float)Math.Ceiling(cw) + 1f, -15724012);
				}
			}
		}
		int num21 = 1428169768;
		for (int num22 = 0; num22 <= gw; num22++)
		{
			base.api.Render.RenderRectangle((float)(ox + (double)num22 * cw), (float)oy, 61.5f, 1f, (float)((double)gh * cw), num21);
		}
		for (int num23 = 0; num23 <= gh; num23++)
		{
			base.api.Render.RenderRectangle((float)ox, (float)(oy + (double)num23 * cw), 61.5f, (float)((double)gw * cw), 1f, num21);
		}
		double num24 = ox + (double)gw * cw * 0.5;
		double num25 = oy + (double)gh * cw * 0.5;
		float num26 = (float)Math.Max(2.0, cw * 0.6);
		int num27 = -1668295681;
		base.api.Render.RenderRectangle((float)(num24 - (double)num26 * 0.5), (float)oy, 61.5f, num26, (float)((double)gh * cw), num27);
		base.api.Render.RenderRectangle((float)ox, (float)(num25 - (double)num26 * 0.5), 61.5f, (float)((double)gw * cw), num26, num27);
		DrawSections(ox, oy, cw);
		for (int num28 = 0; num28 < edges.Count; num28++)
		{
			float[] array5 = edges[num28];
			if (array5 != null)
			{
				for (int num29 = 0; num29 + 3 < array5.Length; num29 += 2)
				{
					DrawSeg(array5[num29], array5[num29 + 1], array5[num29 + 2], array5[num29 + 3], ox, oy, cw, -30148, 0.55f);
				}
			}
		}
		for (int num30 = 0; num30 < px.Count; num30++)
		{
			Dot(ox, oy, cw, px[num30], pz[num30]);
		}
		if (curve != null)
		{
			int num31 = curve.Length / 2;
			for (int num32 = 0; num32 < num31 - 1; num32++)
			{
				DrawSeg(curve[num32 * 2], curve[num32 * 2 + 1], curve[(num32 + 1) * 2], curve[(num32 + 1) * 2 + 1], ox, oy, cw);
			}
		}
		if (Mode != RefineMode.Section || (!rotDragging && !selDragging))
		{
			double num33 = ox + (double)curX * cw;
			double num34 = oy + (double)(gh - curZ - 1) * cw;
			base.api.Render.RenderRectangle((float)num33, (float)num34, 63f, (float)cw, (float)cw, -2142058497);
		}
	}

	private void Dot(double ox, double oy, double cw, int x, int z)
	{
		double num = ox + (double)x * cw;
		double num2 = oy + (double)(gh - z - 1) * cw;
		base.api.Render.RenderRectangle((float)num, (float)num2, 62f, (float)cw, (float)cw, -11702);
	}

	private void DrawSeg(float x0, float z0, float x1, float z1, double ox, double oy, double cw, int color = -11702, float thick = 0.3f)
	{
		int num = (int)Math.Ceiling(Math.Max(Math.Abs(x1 - x0), Math.Abs(z1 - z0)) * 2f) + 1;
		for (int i = 0; i < num; i++)
		{
			float num2 = (float)i / (float)Math.Max(1, num - 1);
			float num3 = x0 + (x1 - x0) * num2;
			float num4 = z0 + (z1 - z0) * num2;
			double num5 = ox + (double)num3 * cw;
			double num6 = oy + (double)((float)gh - num4 - 1f) * cw;
			base.api.Render.RenderRectangle((float)num5, (float)num6, 62f, (float)Math.Ceiling(cw * (double)thick), (float)Math.Ceiling(cw * (double)thick), color);
		}
	}

	private void ToGrid(out double ox, out double oy, out double cw)
	{
		double outerWidth = base.Bounds.OuterWidth;
		double outerHeight = base.Bounds.OuterHeight;
		cw = Math.Min(outerWidth / (double)gw, outerHeight / (double)gh);
		ox = base.Bounds.renderX + (outerWidth - cw * (double)gw) * 0.5;
		oy = base.Bounds.renderY + (outerHeight - cw * (double)gh) * 0.5;
	}

	private bool ToCell(int mouseX, int mouseY, out int cx, out int cz)
	{
		ToGrid(out var ox, out var oy, out var cw);
		double num = (double)mouseX - ox;
		double num2 = (double)mouseY - oy;
		cx = (int)Math.Floor(num / cw);
		cz = gh - 1 - (int)Math.Floor(num2 / cw);
		if (cx < 0)
		{
			cx = 0;
		}
		if (cx >= gw)
		{
			cx = gw - 1;
		}
		if (cz < 0)
		{
			cz = 0;
		}
		if (cz >= gh)
		{
			cz = gh - 1;
		}
		if (num >= 0.0 && num <= cw * (double)gw && num2 >= 0.0)
		{
			return num2 <= cw * (double)gh;
		}
		return false;
	}

	public override void OnMouseMove(ICoreClientAPI api, MouseEvent args)
	{
		bool flag = ToCell(args.X, args.Y, out var cx, out var cz);
		curX = cx;
		curZ = cz;
		float z;
		if (Mode == RefineMode.Section)
		{
			if (rotDragging)
			{
				DragSection(cx, cz);
			}
			else if (selDragging)
			{
				selX1 = cx;
				selZ1 = cz;
			}
		}
		else if (flag && Mode == RefineMode.Cut && curve != null && curve.Length >= 4 && px.Count >= 2 && cx >= Math.Min(px[0], px[px.Count - 1]) && cx <= Math.Max(px[0], px[px.Count - 1]) && WeaponRefine.ZAtX(curve, (float)cx + 0.5f, out z))
		{
			int num = (((float)cz + 0.5f < z) ? 1 : (-1));
			if (num != side)
			{
				side = num;
				BuildPreview();
			}
		}
	}

	public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
	{
		//IL_00e4: Unknown result type (might be due to invalid IL or missing references)
		//IL_0026: Unknown result type (might be due to invalid IL or missing references)
		//IL_0178: Unknown result type (might be due to invalid IL or missing references)
		//IL_017e: Invalid comparison between Unknown and I4
		//IL_00c2: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c8: Invalid comparison between Unknown and I4
		if (!ToCell(args.X, args.Y, out var cx, out var cz))
		{
			return;
		}
		if (Mode == RefineMode.Section)
		{
			if ((int)args.Button == 0)
			{
				WeaponSections.Sec sec = SecTree.Deepest(sections, spaces, (float)cx + 0.5f, (float)cz + 0.5f);
				if (sec != null)
				{
					rotDragging = true;
					rotTarget = sec;
					rotStartAngle = sec.Angle;
					rotGrabAngle = AngleDeg(sec.PivotX, sec.PivotZ, (float)cx + 0.5f, (float)cz + 0.5f);
				}
				else
				{
					selDragging = true;
					selX0 = (selX1 = cx);
					selZ0 = (selZ1 = cz);
				}
			}
			else if ((int)args.Button == 2)
			{
				OnSubmit?.Invoke();
			}
			args.Handled = true;
		}
		else if ((int)args.Button == 0)
		{
			if (EraseMode)
			{
				int ci = cz * gw + cx;
				if (solid[ci])
				{
					int num = eraseCells.FindIndex((int i) => i == ci);
					if (num >= 0)
					{
						eraseCells.RemoveAt(num);
					}
					else
					{
						eraseCells.Add(ci);
					}
					BuildPreview();
				}
			}
			else
			{
				AddPointAt(cx, cz);
			}
			args.Handled = true;
		}
		else if ((int)args.Button == 2)
		{
			OnSubmit?.Invoke();
			args.Handled = true;
		}
	}

	public override void OnMouseUp(ICoreClientAPI api, MouseEvent args)
	{
		if (Mode == RefineMode.Section)
		{
			if (rotDragging)
			{
				rotDragging = false;
				rotTarget = null;
				OnPreviewChanged?.Invoke();
			}
			else if (selDragging)
			{
				selDragging = false;
				int num = Math.Min(selX0, selX1);
				int num2 = Math.Max(selX0, selX1);
				int num3 = Math.Min(selZ0, selZ1);
				int num4 = Math.Max(selZ0, selZ1);
				if (num2 - num >= 1 && num4 - num3 >= 1)
				{
					sections.Add(new WeaponSections.Sec
					{
						X0 = num,
						X1 = num2 + 1,
						Z0 = num3,
						Z1 = num4 + 1,
						Angle = 0f
					});
					OnPreviewChanged?.Invoke();
				}
			}
			args.Handled = true;
		}
		else
		{
			((GuiElement)this).OnMouseUp(api, args);
		}
	}

	/// <summary>
	/// 预览：线所在的那一侧整片磨掉（左右止于首末点），保留侧再做一次连通裁剪。
	/// 判定完全复用服务端 WeaponRefine.ComputeCut，所以红格就是提交后真正会被磨掉的格子。
	/// </summary>
	private void BuildPreview()
	{
		Array.Clear(remove, 0, remove.Length);
		RemovedCount = 0;
		if (Mode == RefineMode.Erase)
		{
			for (int i = 0; i < eraseCells.Count; i++)
			{
				remove[eraseCells[i]] = true;
			}
			RemovedCount = eraseCells.Count;
			OnPreviewChanged?.Invoke();
			return;
		}
		if (Mode == RefineMode.Edge || Mode == RefineMode.Section)
		{
			OnPreviewChanged?.Invoke();
			return;
		}
		if (curve != null && curve.Length >= 4 && px.Count >= 2)
		{
			bool[] array = WeaponRefine.ComputeCut(solid, gw, gh, curve, px.ToArray(), pz.ToArray(), side);
			bool[] array2 = new bool[gw * gh];
			for (int j = 0; j < array2.Length; j++)
			{
				if (solid[j] && !array[j])
				{
					array2[j] = true;
				}
			}
			KeepMainBody(array2, out var mainBody);
			for (int k = 0; k < remove.Length; k++)
			{
				if (solid[k] && !mainBody[k])
				{
					remove[k] = true;
				}
			}
			for (int l = 0; l < remove.Length; l++)
			{
				if (remove[l])
				{
					RemovedCount++;
				}
			}
		}
		OnPreviewChanged?.Invoke();
	}

	private static float DistToCurve(float[] c, float px2, float pz2)
	{
		int num = c.Length / 2;
		float num2 = float.MaxValue;
		for (int i = 0; i < num - 1; i++)
		{
			float num3 = SegDist(px2, pz2, c[i * 2], c[i * 2 + 1], c[(i + 1) * 2], c[(i + 1) * 2 + 1]);
			if (num3 < num2)
			{
				num2 = num3;
			}
		}
		return num2;
	}

	private static float SegDist(float px2, float pz2, float ax, float az, float bx, float bz)
	{
		float num = bx - ax;
		float num2 = bz - az;
		float num3 = num * num + num2 * num2;
		float num4 = ((num3 <= 1E-06f) ? 0f : (((px2 - ax) * num + (pz2 - az) * num2) / num3));
		if (num4 < 0f)
		{
			num4 = 0f;
		}
		else if (num4 > 1f)
		{
			num4 = 1f;
		}
		float num5 = px2 - (ax + num * num4);
		float num6 = pz2 - (az + num2 * num4);
		return (float)Math.Sqrt(num5 * num5 + num6 * num6);
	}

	private void KeepMainBody(bool[] kept, out bool[] mainBody)
	{
		mainBody = new bool[gw * gh];
		int[] array = new int[gw * gh];
		for (int i = 0; i < array.Length; i++)
		{
			array[i] = -1;
		}
		int num = -1;
		int num2 = 0;
		int num3 = 0;
		int[] array2 = new int[gw * gh];
		for (int j = 0; j < kept.Length; j++)
		{
			if (!kept[j] || array[j] >= 0)
			{
				continue;
			}
			int num4 = 0;
			int tail = 0;
			int num5 = 0;
			array2[tail++] = j;
			array[j] = num3;
			while (num4 < tail)
			{
				int num6 = array2[num4++];
				num5++;
				int num7 = num6 % gw;
				int num8 = num6 / gw;
				if (num7 > 0)
				{
					Try(num6 - 1, num3, array, kept, array2, ref tail);
				}
				if (num7 + 1 < gw)
				{
					Try(num6 + 1, num3, array, kept, array2, ref tail);
				}
				if (num8 > 0)
				{
					Try(num6 - gw, num3, array, kept, array2, ref tail);
				}
				if (num8 + 1 < gh)
				{
					Try(num6 + gw, num3, array, kept, array2, ref tail);
				}
			}
			if (num5 > num2)
			{
				num2 = num5;
				num = num3;
			}
			num3++;
		}
		if (num < 0)
		{
			return;
		}
		for (int k = 0; k < kept.Length; k++)
		{
			if (kept[k] && array[k] == num)
			{
				mainBody[k] = true;
			}
		}
	}

	private void Try(int i, int tag, int[] label, bool[] kept, int[] queue, ref int tail)
	{
		if (kept[i] && label[i] < 0)
		{
			label[i] = tag;
			queue[tail++] = i;
		}
	}
}
