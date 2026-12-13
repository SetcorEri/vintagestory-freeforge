using ProtoBuf;
using Vintagestory.API.Server;

namespace Freeforge;

[ProtoContract]
public class WeaponSwingMessage : INetworkMessage
{
	[ProtoMember(1)]
	public string Set { get; set; }
}
