/// <summary>网络消息：同步分段（弯折）数据。</summary>

using ProtoBuf;
using Vintagestory.API.Server;

namespace Freeforge;

[ProtoContract]
public class WeaponSectionMessage : INetworkMessage
{
	[ProtoMember(1)]
	public float[] Data { get; set; }
}
