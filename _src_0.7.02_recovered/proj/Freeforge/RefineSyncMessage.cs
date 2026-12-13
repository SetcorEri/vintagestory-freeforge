using ProtoBuf;
using Vintagestory.API.Server;

namespace Freeforge;

[ProtoContract]
public class RefineSyncMessage : INetworkMessage
{
	[ProtoMember(1)]
	public byte[] Data { get; set; }
}
