/// <summary>精修配置：笔刷半径、磨除上限、掩码清洗等参数。</summary>

namespace Freeforge;

public class RefineBalance
{
	public float maxRemovedFraction = 0.3f;

	public int minStrokeMs = 300;

	public float edgeBevelSub = 6f;

	public float edgeMinHalfSub = 1f;

	public float smoothBandSub = 16f;

	public float sharpCapSub = 3f;

	public float sharpFadeSub = 8f;

	public float edgeFeatherSub = 8f;

	public float edgeBluntTaper = 0.35f;

	public float edgeWedgeSub = 7f;

	public float edgeApexSub = 0.25f;

	public float edgeWedgePow = 2f;

	public int outlineSmooth = 6;

	public float edgeBandTaper = 0.55f;

	public bool cubeRender = true;
}
