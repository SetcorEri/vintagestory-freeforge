/// <summary>网络消息：通知客户端打开挥砍选择框。</summary>

using ProtoBuf;
using Vintagestory.API.Server;

namespace Freeforge;

[ProtoContract]
public class OpenSwingPickerMessage : INetworkMessage
{
}
