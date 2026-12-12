using System;
using Vintagestory.API.Client;

namespace Freeforge;

public class GuiElementRefineOverlay : GuiElement
{
	public int Selected = -1;

	public readonly bool[] Disabled;

	/// <summary>由对话框在合成之后塞进来（那时才拿得到按钮对象）。</summary>
	public GuiElementTextButton[] Tabs = new GuiElementTextButton[0];

	/// <summary>只负责画：永远不参与鼠标命中，绝不抢按钮的点击。</summary>
	public override bool IsPositionInside(int posX, int posY)
	{
		return false;
	}

	public GuiElementRefineOverlay(ICoreClientAPI capi, ElementBounds bounds, int count)
		: base(capi, bounds)
	{
		Disabled = new bool[count];
	}

	public override void RenderInteractiveElements(float deltaTime)
	{
		GuiElementTextButton[] tabs = Tabs;
		if (tabs == null)
		{
			return;
		}
		for (int i = 0; i < tabs.Length; i++)
		{
			GuiElementTextButton val = tabs[i];
			if (val == null)
			{
				continue;
			}
			float num = (float)((GuiElement)val).Bounds.renderX;
			float num2 = (float)((GuiElement)val).Bounds.renderY;
			float num3 = (float)((GuiElement)val).Bounds.OuterWidth;
			float num4 = (float)((GuiElement)val).Bounds.OuterHeight;
			if (!(num3 < 4f) && !(num4 < 4f))
			{
				if (i == Selected)
				{
					base.api.Render.RenderRectangle(num, num2, 66f, num3, num4, -1946157056);
					base.api.Render.RenderRectangle(num, num2, 66.5f, num3, 2f, 822083583);
				}
				else if (i < Disabled.Length && Disabled[i])
				{
					DrawDiag(num, num2, num3, num4);
				}
			}
		}
	}

	private void DrawDiag(float x, float y, float w, float h)
	{
		int num = (int)(Math.Max(w, h) / 6f) + 1;
		for (int i = 0; i < num; i++)
		{
			float num2 = (float)i / (float)Math.Max(1, num - 1);
			base.api.Render.RenderRectangle(x + w * num2 - 3f, y + h * num2 - 3f, 66f, 6f, 6f, 1723879498);
		}
	}
}
