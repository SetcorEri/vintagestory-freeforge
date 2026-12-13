using System.Collections.Generic;

namespace Freeforge;

public class WeaponBalanceConfig
{
	public int version = 1;

	public ReferencePoint reference = new ReferencePoint();

	public float voxelSize = 0.0625f;

	public Dictionary<string, MetalBalance> metals = new Dictionary<string, MetalBalance>();

	public RangeBalance range = new RangeBalance();

	public DamageBalance damage = new DamageBalance();

	public SpeedBalance speed = new SpeedBalance();

	public CombatBalance combat = new CombatBalance();

	public GeometryBalance geometry = new GeometryBalance();

	public RefineBalance refine = new RefineBalance();
}
