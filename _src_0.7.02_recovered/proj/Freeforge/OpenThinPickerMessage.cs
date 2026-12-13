using ProtoBuf;
using Vintagestory.API.Server;

namespace Freeforge;

[ProtoContract]
public class OpenThinPickerMessage : INetworkMessage
{
	[ProtoMember(1)]
	public float Current { get; set; }
}
