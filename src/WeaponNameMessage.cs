/// <summary>网络消息：给武器命名/改名。</summary>

using ProtoBuf;
using Vintagestory.API.Server;

namespace Freeforge;

[ProtoContract]
public class WeaponNameMessage : INetworkMessage
{
	[ProtoMember(1)]
	public string Name { get; set; }
}
