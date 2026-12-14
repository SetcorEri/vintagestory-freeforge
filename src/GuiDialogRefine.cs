/// <summary>精修面板的外壳：标签页、按钮、状态行，把画布/预览两个元素拼起来。</summary>

using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Freeforge;

public class GuiDialogRefine : GuiDialog
{
	private const int TopY = 30;

	private const int PanelH = 396;

	private const int CanvasX = 0;

	private const int TotalW = 936;

	private const int TabsY = 436;

	private const int TabH = 30;

	private const int TabW = 156;

	private const int TabGap = 6;

	private const int UndoX = 650;

	private const int ClearX = 746;

	private const int ApplyX = 842;

	private const int ActW = 90;

	private const int StatY = 476;

	private const int HintY = 500;

	private readonly ItemStack stack;

	private readonly long hash;

	private readonly bool shapeLocked;

	/// <summary>当前工作方式。Erase = 单格擦除，Edge = 画刃线，Cut = 划线裁剪，Section = 分区。</summary>
	private RefineMode mode;

	private static RefineMode lastMode;

	private GuiElementRefineCanvas canvas;

	private GuiElementRefinePreview preview;

	private GuiElementRefineOverlay overlay;

	private GuiComposer compo;

	private GuiElementDynamicText statText;

	private GuiElementDynamicText hintText;

	private GuiElementDynamicText viewText;

	private GuiElementTextButton btnCut;

	private GuiElementTextButton btnErase;

	private GuiElementTextButton btnEdge;

	private GuiElementTextButton btnSection;

	private GuiElementTextButton btnClear;

	private GuiElementTextButton btnSubmit;

	private GuiElementTextButton btnUndo;

	private string lblCut;

	private string lblErase;

	private string lblEdge;

	private string lblSection;

	private string lastCutText;

	private string lastEraseText;

	private string lastEdgeText;

	private string lastSectionText;

	public override string ToggleKeyCombinationCode => null;

	public GuiDialogRefine(ICoreClientAPI capi, ItemStack stack)
		: base(capi)
	{
		//IL_03b2: Unknown result type (might be due to invalid IL or missing references)
		//IL_03bc: Expected Obj, but got Unknown
		//IL_03ee: Unknown result type (might be due to invalid IL or missing references)
		//IL_03f8: Expected Obj, but got Unknown
		//IL_0434: Unknown result type (might be due to invalid IL or missing references)
		//IL_043e: Expected Obj, but got Unknown
		//IL_0587: Unknown result type (might be due to invalid IL or missing references)
		//IL_05c0: Expected Obj, but got Unknown
		//IL_05cd: Unknown result type (might be due to invalid IL or missing references)
		//IL_0606: Expected Obj, but got Unknown
		//IL_0613: Unknown result type (might be due to invalid IL or missing references)
		//IL_064c: Expected Obj, but got Unknown
		//IL_0659: Unknown result type (might be due to invalid IL or missing references)
		//IL_0692: Expected Obj, but got Unknown
		//IL_06a8: Unknown result type (might be due to invalid IL or missing references)
		//IL_06e1: Expected Obj, but got Unknown
		//IL_06f7: Unknown result type (might be due to invalid IL or missing references)
		//IL_0730: Expected Obj, but got Unknown
		//IL_0746: Unknown result type (might be due to invalid IL or missing references)
		//IL_077f: Expected Obj, but got Unknown
		this.stack = stack;
		shapeLocked = ForgeDemo.GetStage(stack) >= 2;
		if (shapeLocked)
		{
			mode = RefineMode.Edge;
		}
		else if (lastMode != RefineMode.None)
		{
			mode = lastMode;
		}
		GuiElementRefineCanvas.BindOwner(stack);
		byte[,,] voxels = WeaponMeshBuilder.VoxelsOf(stack);
		int flip = ((stack.Attributes != null) ? stack.Attributes.GetInt("forgeFlip", 0) : 0);
		WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels, flip, WeaponMeshBuilder.SizeFor(stack));
		if (!p.Valid)
		{
			throw new InvalidOperationException(Loc.L("err-refine-novoxels"));
		}
		int num = p.Len * 4;
		int num2 = p.Wid * 4;
		int len = p.Len;
		int wid = p.Wid;
		int[] array = new int[len * wid];
		int[] array2 = new int[len * wid];
		int num3 = int.MaxValue;
		int num4 = -1;
		for (int i = 0; i < wid; i++)
		{
			for (int j = 0; j < len; j++)
			{
				int num5 = -1;
				int num6 = -1;
				for (int k = 0; k < p.DimY; k++)
				{
					if (p.Voxels[j, k, i] != 0)
					{
						if (num5 < 0)
						{
							num5 = k;
						}
						num6 = k;
					}
				}
				array[i * len + j] = num5;
				array2[i * len + j] = num6;
				if (num5 >= 0)
				{
					if (num5 < num3)
					{
						num3 = num5;
					}
					if (num6 > num4)
					{
						num4 = num6;
					}
				}
			}
		}
		if (num3 == int.MaxValue)
		{
			num3 = 0;
			num4 = 0;
		}
		int thkSub = Math.Max(1, (num4 - num3 + 1) * 4);
		bool[] array3 = new bool[num * num2];
		WeaponGeometry.Mask2D mask2D = WeaponGeometry.Mask2D.FromPacked(p);
		WeaponGeometry.Mask2D mask2D2 = WeaponRefine.LoadMask(stack, voxels, p);
		if (mask2D2 != null)
		{
			for (int l = 0; l < num2; l++)
			{
				for (int m = 0; m < num; m++)
				{
					if (!mask2D2.Get(m, l))
					{
						mask2D.Set(m, l, v: false);
					}
				}
			}
		}
		for (int n = 0; n < num2; n++)
		{
			for (int num7 = 0; num7 < num; num7++)
			{
				array3[n * num + num7] = mask2D.Get(num7, n);
			}
		}
		bool[] array4 = new bool[array3.Length];
		Array.Copy(array3, array4, array3.Length);
		List<WeaponRefine.CutRec> list = WeaponRefine.LoadCuts(stack);
		if (list != null && list.Count > 0)
		{
			for (int num8 = 0; num8 < num2; num8++)
			{
				for (int num9 = 0; num9 < num; num9++)
				{
					int num10 = num8 * num + num9;
					if (!array3[num10])
					{
						continue;
					}
					for (int num11 = 0; num11 < list.Count; num11++)
					{
						if (WeaponRefine.CutSignedDist(list[num11], (float)num9 + 0.5f, (float)num8 + 0.5f) <= 0f)
						{
							array3[num10] = false;
							break;
						}
					}
				}
			}
			WeaponRefine.CullIslands(array3, num, num2);
		}
		hash = WeaponMeshBuilder.Hash(voxels);
		CairoFont val = CairoFont.WhiteSmallText();
		canvas = new GuiElementRefineCanvas(capi, ElementBounds.Fixed(0.0, 30.0, 936.0, 396.0), num, num2, array4, array3, list, WeaponRefine.LoadEdges(stack, voxels, p), WeaponSections.Load(stack), array, array2, len, wid, num3, thkSub, WeaponRefine.LoadPlanes(stack));
		preview = new GuiElementRefinePreview(capi, ElementBounds.Fixed(0.0, 30.0, 936.0, 396.0), canvas);
		statText = new GuiElementDynamicText(capi, " ", val, ElementBounds.Fixed(0.0, 476.0, 936.0, 22.0));
		hintText = new GuiElementDynamicText(capi, " ", val, ElementBounds.Fixed(0.0, 500.0, 936.0, 22.0));
		viewText = new GuiElementDynamicText(capi, Loc.L("ui-refine-hint-view"), val, ElementBounds.Fixed(0.0, 522.0, 936.0, 22.0));
		lblCut = Loc.L("ui-refine-mode-line");
		lblErase = Loc.L("ui-refine-mode-erase");
		lblEdge = Loc.L("ui-refine-mode-edge");
		lblSection = Loc.L("ui-refine-mode-section");
		overlay = new GuiElementRefineOverlay(capi, ElementBounds.Fixed(0.0, 436.0, 936.0, 30.0), 4);
		ElementBounds val2 = ElementStdBounds.DialogBackground().WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);
		compo = GuiComposerHelpers.AddSmallButton(GuiComposerHelpers.AddSmallButton(GuiComposerHelpers.AddSmallButton(GuiComposerHelpers.AddSmallButton(GuiComposerHelpers.AddSmallButton(GuiComposerHelpers.AddSmallButton(GuiComposerHelpers.AddSmallButton(GuiComposerHelpers.AddDialogTitleBar(GuiComposerHelpers.AddShadedDialogBG(capi.Gui.CreateCompo("refineui", ElementStdBounds.AutosizedMainDialog.WithAlignment((EnumDialogArea)6)), val2, true, 5.0, 0.75f), Loc.L("ui-refine-title"), (Action)OnTitleBarClose, (CairoFont)null, (ElementBounds)null, (string)null).BeginChildElements(val2).AddInteractiveElement((GuiElement)(object)preview, "preview")
			.AddInteractiveElement((GuiElement)(object)statText, "statText")
			.AddInteractiveElement((GuiElement)(object)hintText, "hintText")
			.AddInteractiveElement((GuiElement)(object)viewText, "viewText"), lblCut, (ActionConsumable)(() => SetMode(RefineMode.Cut)), ElementBounds.Fixed(0.0, 436.0, 156.0, 30.0), (EnumButtonStyle)2, "btnCut"), lblErase, (ActionConsumable)(() => SetMode(RefineMode.Erase)), ElementBounds.Fixed(162.0, 436.0, 156.0, 30.0), (EnumButtonStyle)2, "btnErase"), lblEdge, (ActionConsumable)(() => SetMode(RefineMode.Edge)), ElementBounds.Fixed(324.0, 436.0, 156.0, 30.0), (EnumButtonStyle)2, "btnEdge"), lblSection, (ActionConsumable)(() => SetMode(RefineMode.Section)), ElementBounds.Fixed(486.0, 436.0, 156.0, 30.0), (EnumButtonStyle)2, "btnSection"), Loc.L("ui-refine-undo"), (ActionConsumable)OnUndoButton, ElementBounds.Fixed(650.0, 436.0, 90.0, 30.0), (EnumButtonStyle)2, "btnUndo"), Loc.L("ui-refine-clear"), (ActionConsumable)OnClearCurrent, ElementBounds.Fixed(746.0, 436.0, 90.0, 30.0), (EnumButtonStyle)2, "btnClear"), Loc.L("ui-refine-apply"), (ActionConsumable)OnApplyButton, ElementBounds.Fixed(842.0, 436.0, 90.0, 30.0), (EnumButtonStyle)2, "btnSubmit").AddInteractiveElement((GuiElement)(object)overlay, "overlay").EndChildElements()
			.Compose(true);
		try
		{
			GuiElement element = compo.GetElement("btnCut");
			btnCut = (GuiElementTextButton)(object)((element is GuiElementTextButton) ? element : null);
			GuiElement element2 = compo.GetElement("btnErase");
			btnErase = (GuiElementTextButton)(object)((element2 is GuiElementTextButton) ? element2 : null);
			GuiElement element3 = compo.GetElement("btnEdge");
			btnEdge = (GuiElementTextButton)(object)((element3 is GuiElementTextButton) ? element3 : null);
			GuiElement element4 = compo.GetElement("btnSection");
			btnSection = (GuiElementTextButton)(object)((element4 is GuiElementTextButton) ? element4 : null);
			GuiElement element5 = compo.GetElement("btnClear");
			btnClear = (GuiElementTextButton)(object)((element5 is GuiElementTextButton) ? element5 : null);
			GuiElement element6 = compo.GetElement("btnUndo");
			btnUndo = (GuiElementTextButton)(object)((element6 is GuiElementTextButton) ? element6 : null);
			GuiElement element7 = compo.GetElement("btnSubmit");
			btnSubmit = (GuiElementTextButton)(object)((element7 is GuiElementTextButton) ? element7 : null);
			overlay.Tabs = new GuiElementTextButton[4] { btnCut, btnErase, btnEdge, btnSection };
		}
		catch (Exception ex)
		{
			((ICoreAPI)capi).Logger.Warning("[freeforge] 面板按钮引用失败（选中反馈改为纯绘制，不影响使用）: " + ex.Message);
		}
		((GuiDialog)this).SingleComposer = compo;
		try
		{
			statText.SetNewText(" ", false, false, false);
			hintText.SetNewText(" ", false, false, false);
			viewText.SetNewText(Loc.L("ui-refine-hint-view"), false, false, false);
		}
		catch (Exception ex2)
		{
			((ICoreAPI)capi).Logger.Debug("[freeforge] 状态文本初始化: " + ex2.Message);
		}
		canvas.OnSubmit = Submit;
		if (preview != null)
		{
			preview.OnSubmit = Submit;
			preview.OnCutChanged = () =>
			{
				RefreshModeUi();
				UpdateStat();
			};
		}
		canvas.OnPreviewChanged = () =>
		{
			UpdateStat();
			if (preview != null)
			{
				preview.Invalidate();
			}
		};
		canvas.Mode = mode;
		preview.Mode = mode;
		RefreshModeUi();
		int num12 = 0;
		for (int num13 = 0; num13 < array3.Length; num13++)
		{
			if (array3[num13])
			{
				num12++;
			}
		}
		canvas.AllowanceSub = WeaponRefine.Allowance(stack, num12);
		canvas.BaselineSub = stack.Attributes.GetInt("ffRefineBaseSub", 0);
		if (canvas.BaselineSub <= 0)
		{
			canvas.BaselineSub = num12;
		}
	}

	/// <summary>打开后再刷一次状态行：动态文本要在合成、挂到界面上之后才能安全改字。</summary>
	public void RefreshStat()
	{
		try
		{
			UpdateStat();
		}
		catch (Exception ex)
		{
			((ICoreAPI)base.capi).Logger.Warning("[freeforge] 面板状态行刷新失败: " + ex.Message);
		}
	}

	/// <summary>模式名（标题和状态行都用它）。</summary>
	private string ModeName()
	{
		if (mode != RefineMode.None)
		{
			if (mode != RefineMode.Edge)
			{
				if (mode != RefineMode.Erase)
				{
					if (mode != RefineMode.Section)
					{
						return lblCut;
					}
					return lblSection;
				}
				return lblErase;
			}
			return lblEdge;
		}
		return Loc.L("ui-refine-mode-none");
	}

	/// <summary>
	/// 选中反馈：选中的页签整块压暗（由 overlay 按按钮自己的 Bounds 画），
	/// 状态行开头再写一遍模式名，两处对照着看不会搞错。
	/// </summary>
	private void RefreshModeUi()
	{
		try
		{
			if (overlay != null)
			{
				overlay.Selected = (int)mode;
				overlay.Disabled[0] = shapeLocked;
				overlay.Disabled[1] = shapeLocked;
				overlay.Disabled[2] = false;
				overlay.Disabled[3] = shapeLocked;
			}
			SetTabText(ref btnCut, ref lastCutText, lblCut, on: false, !shapeLocked);
			SetTabText(ref btnErase, ref lastEraseText, lblErase, on: false, !shapeLocked);
			SetTabText(ref btnEdge, ref lastEdgeText, lblEdge, on: false, enabled: true);
			SetTabText(ref btnSection, ref lastSectionText, lblSection, on: false, !shapeLocked);
			if (btnClear != null)
			{
				bool enabled = mode != RefineMode.None && ((mode != RefineMode.Edge) ? ((mode == RefineMode.Section) ? (canvas.SectionCount > 0) : ((mode == RefineMode.Erase) ? (canvas.EraseCount > 0) : (preview != null && preview.HasCutPoints))) : (canvas.EdgeCount > 0 || canvas.EdgePaintCount > 0));
				((GuiElementControl)btnClear).Enabled = enabled;
			}
			if (btnSubmit != null)
			{
				((GuiElementControl)btnSubmit).Enabled = mode != RefineMode.None;
			}
			if (btnUndo != null)
			{
				((GuiElementControl)btnUndo).Enabled = canvas.CanUndoNow;
			}
		}
		catch (Exception ex)
		{
			((ICoreAPI)base.capi).Logger.Debug("[freeforge] 模式按钮刷新: " + ex.Message);
		}
	}

	private static void SetTabText(ref GuiElementTextButton btn, ref string last, string label, bool on, bool enabled)
	{
		if (btn != null)
		{
			((GuiElementControl)btn).Enabled = enabled;
			string text = (on ? "● " : "") + label;
			if (!(text == last))
			{
				last = text;
				btn.Text = text;
			}
		}
	}

	/// <summary>点页签：同一个再点一次就是取消选中（回到"没选"，模型上左键不做事）。</summary>
	private bool SetMode(RefineMode m)
	{
		if (shapeLocked && m != RefineMode.Edge)
		{
			base.capi.TriggerIngameError((object)this, "err-refine-stage", Loc.L("err-refine-stage"));
			return true;
		}
		if (mode == m)
		{
			m = RefineMode.None;
		}
		mode = m;
		lastMode = m;
		canvas.Mode = m;
		preview.Mode = m;
		if (m != RefineMode.Section)
		{
			canvas.Select(null);
		}
		canvas.ClearPoints();
		canvas.ClearEdgePaint();
		if (preview != null)
		{
			preview.ClearCutPoints();
			preview.Invalidate();
		}
		RefreshModeUi();
		UpdateStat();
		return true;
	}

	private bool OnApplyButton()
	{
		Submit();
		return true;
	}

	/// <summary>撤销一步分区操作（选区太容易点错，必须能退）。</summary>
	private bool OnUndoButton()
	{
		canvas.UndoSection();
		RefreshModeUi();
		UpdateStat();
		return true;
	}

	/// <summary>清除当前模式下的东西：划线清点、精细清涂格、刃口清刃线、分区清分区。</summary>
	private bool OnClearCurrent()
	{
		if (mode == RefineMode.None)
		{
			return true;
		}
		if (mode == RefineMode.Edge)
		{
			return OnClearEdge();
		}
		if (mode == RefineMode.Section)
		{
			return OnClearSection();
		}
		if (mode == RefineMode.Erase)
		{
			canvas.PushUndo();
			canvas.ClearErase();
			RefreshModeUi();
			UpdateStat();
			return true;
		}
		if (preview != null)
		{
			preview.ClearCutPoints();
			preview.Invalidate();
		}
		RefreshModeUi();
		UpdateStat();
		return true;
	}

	private bool OnClearEdge()
	{
		base.capi.Network.GetChannel("freeforgeforge").SendPacket<RefineStrokeMessage>(new RefineStrokeMessage
		{
			Xs = new int[0],
			Zs = new int[0],
			ExpectHash = hash,
			ClearEdge = true
		});
		canvas.ClearEdges();
		canvas.ClearEdgePaint();
		RefreshModeUi();
		UpdateStat();
		return true;
	}

	private bool OnClearSection()
	{
		canvas.ClearSections();
		base.capi.Network.GetChannel("freeforgeforge").SendPacket<WeaponSectionMessage>(new WeaponSectionMessage
		{
			Data = new float[0]
		});
		RefreshModeUi();
		UpdateStat();
		return true;
	}

	private void UpdateStat()
	{
		try
		{
			if (statText == null || !((GuiDialog)this).IsOpened())
			{
				return;
			}
			int baselineSub = Math.Max(1, canvas.BaselineSub);
			string text;
			if (mode == RefineMode.None)
			{
				text = Loc.L("ui-refine-stat-nomode");
			}
			else if (mode != RefineMode.Section)
			{
				if (mode == RefineMode.Edge)
				{
					text = ((canvas.EdgePaintCount > 0) ? Loc.L("ui-refine-stat-edge-paint", canvas.EdgePaintCount, canvas.EdgeCount, (canvas.EdgeLenTotalSub / 4f).ToString("0.#")) : Loc.L("ui-refine-stat-edge", canvas.EdgeCount, (canvas.EdgeLenTotalSub / 4f).ToString("0.#")));
				}
				else if (mode == RefineMode.Erase)
				{
					text = Loc.L("ui-refine-stat-erase", WeaponRefine.PercentRemain(canvas.EraseCount, baselineSub), WeaponRefine.PercentRemain(canvas.AllowanceSub, baselineSub));
				}
				else if (preview != null && preview.CutPointCount >= 2 && preview.CutReady)
				{
					int removed = preview.CutRemovedCount;
					text = ((removed <= canvas.AllowanceSub) ? Loc.L("ui-refine-stat", WeaponRefine.PercentRemain(removed, baselineSub), WeaponRefine.PercentRemain(canvas.AllowanceSub, baselineSub), Loc.L("ui-refine-side-plane")) : Loc.L("ui-refine-stat-over", WeaponRefine.PercentRemain(removed, baselineSub), WeaponRefine.PercentRemain(canvas.AllowanceSub, baselineSub), Loc.L("ui-refine-side-plane")));
				}
				else if (preview != null && preview.CutPointCount > 0)
				{
					text = ((preview.CutPointCount == 1) ? Loc.L("ui-refine-stat-plane-pick") : Loc.L("ui-refine-stat-plane-ready"));
				}
				else if (canvas.HasLine)
				{
					text = ((canvas.RemovedCount <= canvas.AllowanceSub) ? Loc.L("ui-refine-stat", WeaponRefine.PercentRemain(canvas.RemovedCount, baselineSub), WeaponRefine.PercentRemain(canvas.AllowanceSub, baselineSub), canvas.SideName()) : Loc.L("ui-refine-stat-over", WeaponRefine.PercentRemain(canvas.RemovedCount, baselineSub), WeaponRefine.PercentRemain(canvas.AllowanceSub, baselineSub), canvas.SideName()));
				}
				else
				{
					text = Loc.L("ui-refine-stat-none", canvas.SideName());
				}
			}
			else
			{
				WeaponSections.Sec selectedSection = canvas.SelectedSection;
				text = ((selectedSection != null) ? Loc.L("ui-refine-stat-section-sel", canvas.SectionCount, (int)Math.Round(selectedSection.Angle)) : Loc.L("ui-refine-stat-section", canvas.SectionCount, canvas.SectionMaxAngle()));
				if (!string.IsNullOrEmpty(canvas.DragInfo))
				{
					text = text + "    " + canvas.DragInfo;
				}
			}
			statText.SetNewText(Loc.L("ui-refine-stat-head", ModeName(), text), false, false, false);
			if (hintText != null)
			{
				string text2;
				if (mode == RefineMode.None)
				{
					text2 = Loc.L("ui-refine-hint-none");
				}
				else if (mode == RefineMode.Edge)
				{
					text2 = Loc.L("ui-refine-hint-edge");
				}
				else if (mode == RefineMode.Erase)
				{
					text2 = Loc.L("ui-refine-hint-erase");
				}
				else
				{
					text2 = ((mode == RefineMode.Section) ? Loc.L("ui-refine-hint-section") : Loc.L("ui-refine-hint-cut"));
				}
				hintText.SetNewText(text2, false, false, false);
			}
			if (viewText != null)
			{
				viewText.SetNewText(Loc.L("ui-refine-hint-view"), false, false, false);
			}
		}
		catch (Exception ex)
		{
			((ICoreAPI)base.capi).Logger.Debug("[freeforge] 状态行: " + ex.Message);
		}
	}

	private void Submit()
	{
		if (mode == RefineMode.None)
		{
			return;
		}
		if (mode == RefineMode.Section)
		{
			base.capi.Network.GetChannel("freeforgeforge").SendPacket<WeaponSectionMessage>(new WeaponSectionMessage
			{
				Data = canvas.SectionData()
			});
			((GuiDialog)this).TryClose();
			return;
		}
		if (mode == RefineMode.Edge)
		{
			int[] array = canvas.EdgePaintCis();
			if (array.Length == 0)
			{
				base.capi.ShowChatMessage(Loc.L("err-refine-empty-edge"));
				return;
			}
			int[] array2 = new int[array.Length];
			int[] array3 = new int[array.Length];
			for (int i = 0; i < array.Length; i++)
			{
				array2[i] = array[i] % canvas.Gw;
				array3[i] = array[i] / canvas.Gw;
			}
			base.capi.Network.GetChannel("freeforgeforge").SendPacket<RefineStrokeMessage>(new RefineStrokeMessage
			{
				Xs = array2,
				Zs = array3,
				ExpectHash = hash,
				Edge = true,
				Brush = true
			});
			canvas.ClearEdgePaint();
			((GuiDialog)this).TryClose();
			return;
		}
		if (shapeLocked)
		{
			base.capi.TriggerIngameError((object)this, "err-refine-stage", Loc.L("err-refine-stage"));
			return;
		}
		if (mode == RefineMode.Erase)
		{
			int[] array4 = canvas.EraseCis();
			if (array4.Length == 0)
			{
				base.capi.ShowChatMessage(Loc.L("err-refine-empty-paint"));
				return;
			}
			int[] array5 = new int[array4.Length];
			int[] array6 = new int[array4.Length];
			for (int j = 0; j < array4.Length; j++)
			{
				array5[j] = array4[j] % canvas.Gw;
				array6[j] = array4[j] / canvas.Gw;
			}
			base.capi.Network.GetChannel("freeforgeforge").SendPacket<RefineStrokeMessage>(new RefineStrokeMessage
			{
				Xs = array5,
				Zs = array6,
				ExpectHash = hash,
				Brush = true,
				Line = false,
				Side = canvas.Side
			});
			((GuiDialog)this).TryClose();
			return;
		}
		if (mode == RefineMode.Cut && preview != null)
		{
			if (!preview.CutReady)
			{
				base.capi.ShowChatMessage(Loc.L("err-refine-line"));
				return;
			}
			PlaneCut.Plane plane = preview.PendingPlane;
			base.capi.Network.GetChannel("freeforgeforge").SendPacket<RefineStrokeMessage>(new RefineStrokeMessage
			{
				ExpectHash = hash,
				PlaneCut = true,
				PlaneNx = plane.Nx,
				PlaneNy = plane.Ny,
				PlaneNz = plane.Nz,
				PlaneD = plane.D
			});
			try
			{
				if (WeaponRefine.ApplyPlaneCut(stack, plane.Nx, plane.Ny, plane.Nz, plane.D).Ok)
				{
					IClientWorldAccessor world = base.capi.World;
					if (world != null)
					{
						IClientPlayer player = world.Player;
						if (player != null)
						{
							IPlayerInventoryManager inventoryManager = ((IPlayer)player).InventoryManager;
							if (inventoryManager != null)
							{
								ItemSlot activeHotbarSlot = inventoryManager.ActiveHotbarSlot;
								if (activeHotbarSlot != null)
								{
									activeHotbarSlot.MarkDirty();
								}
							}
						}
						IClientPlayer player2 = world.Player;
						if (player2 != null)
						{
							EntityPlayer entity = ((IPlayer)player2).Entity;
							if (entity != null)
							{
								ItemSlot rightHandItemSlot = ((EntityAgent)entity).RightHandItemSlot;
								if (rightHandItemSlot != null)
								{
									rightHandItemSlot.MarkDirty();
								}
							}
						}
					}
				}
			}
			catch (Exception ex3)
			{
				((ICoreAPI)base.capi).Logger.Warning("[freeforge] 本地平面切割失败（等服务端同步）: " + ex3.Message);
			}
			canvas.CommitPlaneCutLocal(plane);
			preview.ClearCutPoints();
			UpdateStat();
			RefreshModeUi();
			preview.Invalidate();
			return;
		}
		if (!canvas.HasLine)
		{
			base.capi.ShowChatMessage(Loc.L("err-refine-line"));
			return;
		}
		if (canvas.RemovedCount > canvas.AllowanceSub)
		{
			base.capi.TriggerIngameError((object)this, "err-refine-limit", Loc.L("err-refine-limit", WeaponRefine.PercentRemain(canvas.AllowanceSub, Math.Max(1, canvas.BaselineSub))));
			return;
		}
		int[] xs = canvas.PointXs();
		int[] zs = canvas.PointZs();
		base.capi.Network.GetChannel("freeforgeforge").SendPacket<RefineStrokeMessage>(new RefineStrokeMessage
		{
			Xs = xs,
			Zs = zs,
			KeepX = 0,
			KeepZ = 0,
			ExpectHash = hash,
			Closed = false,
			Brush = false,
			Line = true,
			Side = canvas.Side
		});
		try
		{
			if (WeaponRefine.ApplyCut(stack, xs, zs, canvas.Side).Ok)
			{
				IClientWorldAccessor world = base.capi.World;
				if (world != null)
				{
					IClientPlayer player = world.Player;
					if (player != null)
					{
						IPlayerInventoryManager inventoryManager = ((IPlayer)player).InventoryManager;
						if (inventoryManager != null)
						{
							ItemSlot activeHotbarSlot = inventoryManager.ActiveHotbarSlot;
							if (activeHotbarSlot != null)
							{
								activeHotbarSlot.MarkDirty();
							}
						}
					}
				}
				IClientWorldAccessor world2 = base.capi.World;
				if (world2 != null)
				{
					IClientPlayer player2 = world2.Player;
					if (player2 != null)
					{
						EntityPlayer entity = ((IPlayer)player2).Entity;
						if (entity != null)
						{
							ItemSlot rightHandItemSlot = ((EntityAgent)entity).RightHandItemSlot;
							if (rightHandItemSlot != null)
							{
								rightHandItemSlot.MarkDirty();
							}
						}
					}
				}
			}
		}
		catch (Exception ex)
		{
			((ICoreAPI)base.capi).Logger.Warning("[freeforge] 本地裁切失败（等服务端同步）: " + ex.Message);
		}
		canvas.CommitCutLocal(canvas.Side);
		UpdateStat();
		if (preview != null)
		{
			preview.Invalidate();
		}
	}

	public override void OnKeyDown(KeyEvent args)
	{
		((GuiDialog)this).OnKeyDown(args);
		if (args.KeyCode == 53)
		{
			if (mode == RefineMode.Cut && preview != null)
			{
				preview.RemoveLastCutPoint();
				preview.Invalidate();
			}
			else
			{
				canvas.RemoveLastPoint();
			}
			RefreshModeUi();
			UpdateStat();
			args.Handled = true;
		}
		else if (args.KeyCode == 108 && CtrlHeld())
		{
			canvas.UndoSection();
			RefreshModeUi();
			UpdateStat();
			args.Handled = true;
		}
		else if (args.KeyCode == 107 && CtrlHeld())
		{
			canvas.RedoSection();
			RefreshModeUi();
			UpdateStat();
			args.Handled = true;
		}
		else if (args.KeyCode == 50)
		{
			((GuiDialog)this).TryClose();
			args.Handled = true;
		}
	}

	private bool CtrlHeld()
	{
		try
		{
			bool[] keyboardKeyState = base.capi.Input.KeyboardKeyState;
			return keyboardKeyState[3] || keyboardKeyState[4];
		}
		catch
		{
			return false;
		}
	}

	private void OnTitleBarClose()
	{
		((GuiDialog)this).TryClose();
	}
}
