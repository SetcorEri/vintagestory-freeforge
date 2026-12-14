/// <summary>网络消息：一笔精修（笔画点、保留侧、是否闭合）。</summary>

using ProtoBuf;
using Vintagestory.API.Server;

namespace Freeforge;

[ProtoContract]
public class RefineStrokeMessage : INetworkMessage
{
	[ProtoMember(1)]
	public int[] Xs { get; set; }

	[ProtoMember(2)]
	public int[] Zs { get; set; }

	[ProtoMember(3)]
	public int KeepX { get; set; }

	[ProtoMember(4)]
	public int KeepZ { get; set; }

	[ProtoMember(5)]
	public long ExpectHash { get; set; }

	[ProtoMember(6)]
	public bool Closed { get; set; }

	[ProtoMember(7)]
	public bool Brush { get; set; }

	[ProtoMember(8)]
	public bool Line { get; set; }

	[ProtoMember(9)]
	public int Side { get; set; }

	[ProtoMember(10)]
	public bool Extend { get; set; }

	[ProtoMember(11)]
	public bool Edge { get; set; }

	[ProtoMember(12)]
	public bool ClearEdge { get; set; }

	/// <summary>true = 数学平面切割（用 PlaneNx/Ny/Nz/D，忽略 Xs/Zs）。</summary>
	[ProtoMember(13)]
	public bool PlaneCut { get; set; }

	[ProtoMember(14)]
	public float PlaneNx { get; set; }

	[ProtoMember(15)]
	public float PlaneNy { get; set; }

	[ProtoMember(16)]
	public float PlaneNz { get; set; }

	[ProtoMember(17)]
	public float PlaneD { get; set; }
}
