using System;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Freeforge
{
    /// <summary>
    /// 熔炉（Forge）里的加热工件渲染：
    /// 原版 ForgeContentsRenderer 只调 ItemWorkItem.GenMesh，胚料因此显示成方块体素长条。
    /// 这里对 Freeforge 的胚料直接使用与手持相同的平滑切割网格（WeaponMeshBuilder / WeaponGeometry），
    /// 并沿用原版熔炉的缩放、压到炉面的高度与炉子朝向旋转，再按红圈位置整体平移：
    /// 移到炉面右半边、从炉面后沿向前伸出的位置。
    /// </summary>
    [HarmonyPatch(typeof(ForgeContentsRenderer), "RegenMesh")]
    public class PatchForgeContentsRenderer
    {
        // 目标位置偏移（方块单位，炉子局部坐标）：
        // 沿工件长度方向往后退 0.25 格，向右侧移 0.25 格
        private const float BackShift = 0.25f;
        private const float RightShift = 0f;

        static bool Prefix(ForgeContentsRenderer __instance)
        {
            try
            {
                var tr = Traverse.Create(__instance);
                ItemStack stack = tr.Field("stack").GetValue<ItemStack>();
                if (stack == null) return true;
                if (!WeaponMeshBuilder.IsBillet(stack)) return true;
                if (WeaponMeshBuilder.ModeOf(stack) != WeaponGeometry.ModeSmooth) return true;
                if (stack.Attributes == null || !stack.Attributes.HasAttribute("voxels")) return true;

                ICoreClientAPI capi = tr.Field("capi").GetValue<ICoreClientAPI>();
                byte[,,] voxels = ItemWorkItem.GetVoxels(stack);
                if (capi == null || voxels == null) return true;

                MeshData mesh = BuildForgeMesh(capi, stack, voxels);
                if (mesh == null) return true;

                Vec3f rot = tr.Field("rotationRad").GetValue<Vec3f>() ?? new Vec3f();

                // 原版 ForgeContentsRenderer 对工件的变换
                mesh.Scale(0.9f, 0.9f, 0.9f);
                mesh.Translate(0f, -0.5625f, 0f);
                mesh.Rotate(new Vec3f(0.5f, 0f, 0.5f), rot.X, rot.Y, rot.Z);

                // 按画出的轮廓平移：找出旋转后工件在炉面局部坐标里的长度方向与伸出方向
                float fx, fz;
                LengthDirection(mesh, out fx, out fz);
                float rx = fz;      // 水平右方向 = cross(Y, F)
                float rz = -fx;
                mesh.Translate(-BackShift * fx + RightShift * rx, 0f, -BackShift * fz + RightShift * rz);

                MultiTextureMeshRef oldRef = tr.Field("workItemMeshRef").GetValue<MultiTextureMeshRef>();
                if (oldRef != null) oldRef.Dispose();
                MultiTextureMeshRef newRef = capi.Render.UploadMultiTextureMesh(mesh);
                tr.Field("workItemMeshRef").SetValue(newRef);
                return false;
            }
            catch (Exception e)
            {
                // 这里以前是一个"什么都不做"的 try：异常被吞掉，铁匠炉上的工件就静静退回方块外形，
                // 查的时候完全没有线索。改成一次性留痕，退回原版渲染的行为不变。
                Diag.Log("billet-render", "炉内工件网格替换失败，退回原版：" + e);
                return true;
            }
        }

        /// <summary>
        /// 生成与手持相同的平滑切割网格，但坐标还原成原版 ItemWorkItem.GenMesh 的体素坐标约定
        /// （x/z 为原始体素格坐标、y 从 0.625 起），这样原版熔炉变换能照常把它放到炉面上。
        /// </summary>
        private static MeshData BuildForgeMesh(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels)
        {
            const float size = 1f;
            WeaponGeometry.Packed p = WeaponGeometry.Pack(voxels,
                stack.Attributes.GetInt(ItemForgedWeapon.FlipAttr, 0), size);
            if (!p.Valid) return null;

            MeshData mesh = WeaponGeometry.Build(capi, stack, voxels, WeaponGeometry.ModeSmooth, size);
            if (mesh?.xyz == null) return null;

            int[] b = WeaponGeometry.Bounds(voxels);
            int minX = b[0], maxX = b[1], minZ = b[4], maxZ = b[5];
            float[] xyz = mesh.xyz;
            for (int i = 0; i < xyz.Length; i += 3)
            {
                // Build 输出的是打包坐标：长度固定在 x、宽度在 z，单位是体素格（1/16 格）
                float ix = xyz[i] * 16f;
                float iz = xyz[i + 2] * 16f;
                float ox, oz;
                if (p.LengthZ)
                {
                    float ozIdx = p.GripAtMaxEnd ? (maxZ - ix) : (minZ + ix);
                    float oxIdx = minX + iz;
                    ox = oxIdx / 16f;
                    oz = ozIdx / 16f;
                }
                else
                {
                    float oxIdx = p.GripAtMaxEnd ? (maxX - ix) : (minX + ix);
                    float ozIdx = minZ + iz;
                    ox = oxIdx / 16f;
                    oz = ozIdx / 16f;
                }
                xyz[i] = ox;
                xyz[i + 2] = oz;
            }
            return mesh;
        }

        /// <summary>
        /// 旋转后的工件长轴方向 F：取包围盒较长的水平轴，并指向离炉子中心（0.5,0.5）更远的一侧，
        /// 也就是原来工件从炉面中心伸出去的方向。
        /// </summary>
        private static void LengthDirection(MeshData mesh, out float fx, out float fz)
        {
            float minX = float.MaxValue, maxX = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;
            float[] xyz = mesh.xyz;
            for (int i = 0; i < xyz.Length; i += 3)
            {
                float x = xyz[i], z = xyz[i + 2];
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (z < minZ) minZ = z;
                if (z > maxZ) maxZ = z;
            }
            float cx = (minX + maxX) * 0.5f;
            float cz = (minZ + maxZ) * 0.5f;
            float dx = maxX - minX, dz = maxZ - minZ;
            if (dx >= dz)
            {
                fx = cx >= 0.5f ? 1f : -1f;
                fz = 0f;
            }
            else
            {
                fx = 0f;
                fz = cz >= 0.5f ? 1f : -1f;
            }
        }
    }
}