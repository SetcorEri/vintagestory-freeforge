/// <summary>网络消息：服务端把精修后的状态同步回客户端。</summary>

using ProtoBuf;
using Vintagestory.API.Server;

namespace Freeforge;

[ProtoContract]
public class RefineSyncMessage : INetworkMessage
{
	[ProtoMember(1)]
	public byte[] Data { get; set; }
}
