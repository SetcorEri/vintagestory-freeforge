/// <summary>网络消息：同步敲薄档位。</summary>

using ProtoBuf;
using Vintagestory.API.Server;

namespace Freeforge;

[ProtoContract]
public class WeaponThinMessage : INetworkMessage
{
	[ProtoMember(1)]
	public float Thin { get; set; }
}
