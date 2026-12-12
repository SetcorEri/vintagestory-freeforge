/// <summary>网络消息：通知客户端打开敲薄选择框。</summary>

using ProtoBuf;
using Vintagestory.API.Server;

namespace Freeforge;

[ProtoContract]
public class OpenThinPickerMessage : INetworkMessage
{
	[ProtoMember(1)]
	public float Current { get; set; }
}
