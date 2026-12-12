/// <summary>网络消息：服务端通知客户端打开精修面板。</summary>

using ProtoBuf;
using Vintagestory.API.Server;

namespace Freeforge;

[ProtoContract]
public class OpenRefineUiMessage : INetworkMessage
{
}
