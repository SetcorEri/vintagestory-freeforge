/// <summary>补丁：长砧的选择框轮廓。</summary>

using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Freeforge;

[HarmonyPatch(typeof(AnvilWorkItemRenderer), "RegenOutlineMesh")]
public class PatchAnvilLongOutline
{
	private static readonly FieldInfo ApiField = AccessTools.Field(typeof(AnvilWorkItemRenderer), "api");

	private static readonly FieldInfo OutlineField = AccessTools.Field(typeof(AnvilWorkItemRenderer), "recipeOutlineMeshRef");

	private static bool Prefix(AnvilWorkItemRenderer __instance, bool[,,] recipeToOutlineVoxels, byte[,,] voxels)
	{
		//IL_00c8: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cf: Expected Obj, but got Unknown
		if (AnvilFreeforge.SuppressOutline)
		{
			if (OutlineField == null)
			{
				return true;
			}
			object? value = OutlineField.GetValue(__instance);
			object? obj = ((value is MeshRef) ? value : null);
			if (obj != null)
			{
				((MeshRef)obj).Dispose();
			}
			OutlineField.SetValue(__instance, null);
			return false;
		}
		if (!AnvilLong.IsLong(voxels))
		{
			return true;
		}
		if (ApiField == null || OutlineField == null)
		{
			return true;
		}
		object? value2 = ApiField.GetValue(__instance);
		ICoreClientAPI val = (ICoreClientAPI)((value2 is ICoreClientAPI) ? value2 : null);
		if (val == null)
		{
			return true;
		}
		int length = voxels.GetLength(0);
		int length2 = voxels.GetLength(1);
		int length3 = voxels.GetLength(2);
		int num = recipeToOutlineVoxels?.GetLength(0) ?? 0;
		int num2 = recipeToOutlineVoxels?.GetLength(1) ?? 0;
		int num3 = recipeToOutlineVoxels?.GetLength(2) ?? 0;
		MeshData val2 = new MeshData(24, 36, false, false, true, false);
		val2.SetMode((EnumDrawMode)1);
		int color = val.ColorPreset.GetColor("anvilColorGreen");
		int color2 = val.ColorPreset.GetColor("anvilColorRed");
		int num4 = ColorUtil.ToRgba(150, 215, 215, 215);
		MeshData cube = LineMeshUtil.GetCube(color);
		MeshData cube2 = LineMeshUtil.GetCube(color2);
		MeshData cube3 = LineMeshUtil.GetCube(num4);
		for (int i = 0; i < cube.xyz.Length; i++)
		{
			cube.xyz[i] = cube.xyz[i] / 32f + 1f / 32f;
			cube2.xyz[i] = cube2.xyz[i] / 32f + 1f / 32f;
			cube3.xyz[i] = cube3.xyz[i] / 32f + 1f / 32f;
		}
		MeshData val3 = cube.Clone();
		for (int j = 0; j < length; j++)
		{
			for (int k = 0; k < length2; k++)
			{
				for (int l = 0; l < length3; l++)
				{
					bool flag = j < num && k < num2 && l < num3;
					bool flag2 = flag && recipeToOutlineVoxels[j, k, l];
					bool flag3 = voxels[j, k, l] != 0;
					if ((flag2 || flag3) && !(flag2 & flag3))
					{
						MeshData val4;
						if (flag)
						{
							val4 = (flag2 ? cube : cube2);
						}
						else
						{
							val4 = cube3;
						}
						float num5 = (float)j / 16f;
						float num6 = 0.625f + (float)k / 16f;
						float num7 = (float)l / 16f;
						for (int m = 0; m < val4.xyz.Length; m += 3)
						{
							val3.xyz[m] = num5 + val4.xyz[m];
							val3.xyz[m + 1] = num6 + val4.xyz[m + 1];
							val3.xyz[m + 2] = num7 + val4.xyz[m + 2];
						}
						val3.Rgba = val4.Rgba;
						val2.AddMeshData(val3);
					}
				}
			}
		}
		object? value3 = OutlineField.GetValue(__instance);
		object? obj2 = ((value3 is MeshRef) ? value3 : null);
		if (obj2 != null)
		{
			((MeshRef)obj2).Dispose();
		}
		OutlineField.SetValue(__instance, (val2.VerticesCount > 0) ? val.Render.UploadMesh(val2) : null);
		return false;
	}
}
