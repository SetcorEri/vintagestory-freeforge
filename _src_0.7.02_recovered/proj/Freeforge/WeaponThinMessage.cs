using ProtoBuf;
using Vintagestory.API.Server;

namespace Freeforge;

[ProtoContract]
public class WeaponThinMessage : INetworkMessage
{
	[ProtoMember(1)]
	public float Thin { get; set; }
}
