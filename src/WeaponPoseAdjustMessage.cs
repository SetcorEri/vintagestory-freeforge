/// <summary>网络消息：调整武器摆位。</summary>

using ProtoBuf;
using Vintagestory.API.Server;

namespace Freeforge;

[ProtoContract]
public class WeaponPoseAdjustMessage : INetworkMessage
{
	[ProtoMember(1)]
	public int Kind { get; set; }

	[ProtoMember(2)]
	public int Axis { get; set; }

	[ProtoMember(3)]
	public float Value { get; set; }

	[ProtoMember(4)]
	public int Bx { get; set; }

	[ProtoMember(5)]
	public int By { get; set; }

	[ProtoMember(6)]
	public int Bz { get; set; }

	[ProtoMember(7)]
	public int SelIndex { get; set; }
}
