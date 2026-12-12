/// <summary>把生成的网格导出成 .obj，方便在外部软件里看形状。</summary>

using System;
using System.Globalization;
using System.IO;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace Freeforge;

public static class ObjExport
{
	public static string Export(ICoreClientAPI capi, ItemStack stack)
	{
		if (capi == null || ((stack != null) ? stack.Collectible : null) == null)
		{
			return "手上没有东西";
		}
		byte[,,] voxels = ItemWorkItem.GetVoxels(stack);
		if (voxels == null)
		{
			return "这个东西没有体素数据，导不了";
		}
		MeshData val = WeaponGeometry.Build(capi, stack, voxels, WeaponMeshBuilder.ModeOf(stack));
		if (val == null)
		{
			return "网格生成失败";
		}
		string text = Path.Combine(GamePaths.DataPath, "FreeforgeExport");
		Directory.CreateDirectory(text);
		AssetLocation code = ((RegistryObject)stack.Collectible).Code;
		string text2 = (((code != null) ? code.Path : null) ?? "item").Replace('/', '_');
		string text3 = Path.Combine(text, text2 + "-" + DateTime.Now.ToString("HHmmss") + ".obj");
		StringBuilder stringBuilder = new StringBuilder(65536);
		stringBuilder.Append("# freeforge export ").Append(((string)((RegistryObject)stack.Collectible).Code)).Append('\n');
		stringBuilder.Append("# 1 unit = 1 block, y 从 0.625 起（原版胚料坐标系）\n");
		stringBuilder.Append("o ").Append(text2).Append('\n');
		int verticesCount = val.VerticesCount;
		for (int i = 0; i < verticesCount; i++)
		{
			stringBuilder.Append("v ").Append(val.xyz[i * 3].ToString("0.#####", CultureInfo.InvariantCulture)).Append(' ')
				.Append(val.xyz[i * 3 + 1].ToString("0.#####", CultureInfo.InvariantCulture))
				.Append(' ')
				.Append(val.xyz[i * 3 + 2].ToString("0.#####", CultureInfo.InvariantCulture))
				.Append('\n');
		}
		int indicesCount = val.IndicesCount;
		for (int j = 0; j + 2 < indicesCount; j += 3)
		{
			stringBuilder.Append("f ").Append(val.Indices[j] + 1).Append(' ')
				.Append(val.Indices[j + 2] + 1)
				.Append(' ')
				.Append(val.Indices[j + 1] + 1)
				.Append('\n');
		}
		File.WriteAllText(text3, stringBuilder.ToString());
		return "已导出 " + verticesCount + " 顶点 / " + indicesCount / 3 + " 面 → " + text3;
	}
}
