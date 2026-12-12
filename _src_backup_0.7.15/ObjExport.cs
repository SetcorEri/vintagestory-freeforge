using System;
using System.Globalization;
using System.IO;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace Freeforge
{
    /// <summary>
    /// 把手上的胚料 / 武器导出成 .obj，方便拖进建模软件（Blockbench / Blender）看形状或演示。
    /// 导的是当前渲染模式下的原始坐标（未缩放、未摆姿态），单位是"方块"，1 = 1 格。
    /// </summary>
    public static class ObjExport
    {
        public static string Export(ICoreClientAPI capi, ItemStack stack)
        {
            if (capi == null || stack?.Collectible == null) return "手上没有东西";

            byte[,,] voxels = ItemWorkItem.GetVoxels(stack);
            if (voxels == null) return "这个东西没有体素数据，导不了";

            MeshData mesh = WeaponGeometry.Build(capi, stack, voxels, WeaponMeshBuilder.ModeOf(stack));
            if (mesh == null) return "网格生成失败";

            string dir = Path.Combine(GamePaths.DataPath, "FreeforgeExport");
            Directory.CreateDirectory(dir);
            string safe = (stack.Collectible.Code?.Path ?? "item").Replace('/', '_');
            string file = Path.Combine(dir, safe + "-" + DateTime.Now.ToString("HHmmss") + ".obj");

            var sb = new StringBuilder(1024 * 64);
            sb.Append("# freeforge export ").Append(stack.Collectible.Code).Append('\n');
            sb.Append("# 1 unit = 1 block, y 从 0.625 起（原版胚料坐标系）\n");
            sb.Append("o ").Append(safe).Append('\n');

            int n = mesh.VerticesCount;
            for (int i = 0; i < n; i++)
            {
                sb.Append("v ")
                  .Append(mesh.xyz[i * 3].ToString("0.#####", CultureInfo.InvariantCulture)).Append(' ')
                  .Append(mesh.xyz[i * 3 + 1].ToString("0.#####", CultureInfo.InvariantCulture)).Append(' ')
                  .Append(mesh.xyz[i * 3 + 2].ToString("0.#####", CultureInfo.InvariantCulture)).Append('\n');
            }

            int idx = mesh.IndicesCount;
            for (int i = 0; i + 2 < idx; i += 3)
            {
                // OBJ 是 1 起、且绕序与游戏相反
                sb.Append("f ")
                  .Append(mesh.Indices[i] + 1).Append(' ')
                  .Append(mesh.Indices[i + 2] + 1).Append(' ')
                  .Append(mesh.Indices[i + 1] + 1).Append('\n');
            }

            File.WriteAllText(file, sb.ToString());
            return "已导出 " + n + " 顶点 / " + (idx / 3) + " 面 → " + file;
        }
    }
}
