/// <summary>网络消息：同步挥砍动作组。</summary>

using ProtoBuf;
using Vintagestory.API.Server;

namespace Freeforge;

[ProtoContract]
public class WeaponSwingMessage : INetworkMessage
{
	[ProtoMember(1)]
	public string Set { get; set; }
}
