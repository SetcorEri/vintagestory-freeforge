using ProtoBuf;
using Vintagestory.API.Server;

namespace Freeforge;

[ProtoContract]
public class WeaponNameMessage : INetworkMessage
{
	[ProtoMember(1)]
	public string Name { get; set; }
}
