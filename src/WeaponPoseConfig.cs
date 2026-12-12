/// <summary>摆位配置：三种姿态的默认平移、旋转、原点、缩放。</summary>

namespace Freeforge;

public class WeaponPoseConfig
{
	public float HandX { get; set; } = -0.5f;

	public float HandY { get; set; } = 0.3f;

	public float HandZ { get; set; } = -0.04f;

	public float HandRotX { get; set; }

	public float HandRotY { get; set; }

	public float HandRotZ { get; set; }

	public float TongX { get; set; } = -0.9f;

	public float TongY { get; set; } = -0.74f;

	public float TongZ { get; set; } = -0.39f;

	public float TongRotX { get; set; } = -102f;

	public float TongRotY { get; set; } = -109f;

	public float TongRotZ { get; set; } = 16f;

	public bool TongCustom { get; set; }

	public bool TongPose { get; set; } = true;

	public float RackX { get; set; } = -1.5f;

	public float RackY { get; set; } = 0.8f;

	public float RackZ { get; set; } = -0.65f;

	public float RackScale { get; set; } = 1.66f;

	public float GroundX { get; set; } = -0.8f;

	public float GroundY { get; set; } = 0.2f;

	public float GroundZ { get; set; } = -0.6f;

	public float GroundOriginX { get; set; } = 1.25f;

	public float GroundRotX { get; set; } = 41f;

	public float GroundRotY { get; set; } = 90f;

	public float GroundRotZ { get; set; } = -87f;

	public float ShelfX { get; set; } = -1.5f;

	public float ShelfY { get; set; } = 0.8f;

	public float ShelfZ { get; set; } = -0.65f;

	public int LongLengthThreshold { get; set; } = 16;

	public float RackLongX { get; set; } = -1.5f;

	public float RackLongY { get; set; } = 0.8f;

	public float RackLongZ { get; set; } = -0.65f;

	public float RackLongScale { get; set; } = 1.66f;

	public float GroundLongX { get; set; } = -0.5f;

	public float GroundLongY { get; set; } = 0.65f;

	public float GroundLongZ { get; set; } = -0.5f;

	public float GroundLongOriginX { get; set; } = 1.25f;

	public float GroundLongRotX { get; set; } = 16f;

	public float GroundLongRotY { get; set; } = 150f;

	public float GroundLongRotZ { get; set; } = -77f;

	public float GuiX { get; set; } = -5f;

	public float GuiY { get; set; } = -33f;

	public float GuiZ { get; set; }

	public float GuiScale { get; set; } = 1.5f;

	public bool Debug { get; set; }
}
