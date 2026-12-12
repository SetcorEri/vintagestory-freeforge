/// <summary>网络消息：同步武器位姿数据。</summary>

using ProtoBuf;
using Vintagestory.API.Server;

namespace Freeforge;

[ProtoContract]
public class WeaponPoseMessage : INetworkMessage
{
	[ProtoMember(1)]
	public int Target { get; set; }

	[ProtoMember(2)]
	public float X { get; set; }

	[ProtoMember(3)]
	public float Y { get; set; }

	[ProtoMember(4)]
	public float Z { get; set; }

	[ProtoMember(5)]
	public float A { get; set; }
}
