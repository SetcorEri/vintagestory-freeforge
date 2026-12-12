/// <summary>补丁：胚料在砧面上的渲染（用我们自己的网格）。</summary>

using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Freeforge;

[HarmonyPatch(typeof(ItemWorkItem), "OnBeforeRender")]
public class PatchBilletRender
{
	private static bool Prefix(ICoreClientAPI capi, ItemStack itemstack, EnumItemRenderTarget target, ref ItemRenderInfo renderinfo)
	{
		//IL_0053: Unknown result type (might be due to invalid IL or missing references)
		//IL_0185: Unknown result type (might be due to invalid IL or missing references)
		//IL_0187: Invalid comparison between Unknown and I4
		try
		{
			if (WeaponMeshBuilder.IsBillet(itemstack))
			{
				byte[,,] array = WeaponMeshBuilder.VoxelsOf(itemstack);
				string key = "billet-seen-" + ((object)target/*cast due to constrained. prefix*/).ToString();
				InlineArray6<object> buffer = default;
				buffer[0] = ((RegistryObject)itemstack.Collectible).Code;
				buffer[1] = target;
				buffer[2] = ForgeDemo.GetStage(itemstack);
				buffer[3] = WeaponMeshBuilder.ModeOf(itemstack);
				buffer[4] = WeaponGeometry.SizeOf(itemstack);
				buffer[5] = ((array == null) ? "null" : (array.GetLength(0) + "x" + array.GetLength(1) + "x" + array.GetLength(2)));
				Diag.Log(capi, key, string.Format("{0} target={1} stage={2} mode={3} size={4} voxels={5}", (ReadOnlySpan<object?>)buffer));
			}
			if (!WeaponMeshBuilder.IsBillet(itemstack))
			{
				return true;
			}
			if (!itemstack.Attributes.HasAttribute("voxels"))
			{
				Diag.Log(capi, "billet-skip-novoxels", "属性里没有 voxels，交给原版");
				return true;
			}
			if (WeaponMeshBuilder.ModeOf(itemstack) != "smooth")
			{
				Diag.Log(capi, "billet-skip-mode", "渲染模式是 " + WeaponMeshBuilder.ModeOf(itemstack) + "，交给原版");
				return true;
			}
			float size = WeaponGeometry.SizeOf(itemstack);
			if ((int)target == 2)
			{
				if (WeaponPose.Cfg.TongPose && WeaponMeshBuilder.IsTonged(capi, itemstack))
				{
					Diag.Log(capi, "billet-tong", "胚料走钳口分支");
					MultiTextureMeshRef renderRef = WeaponMeshBuilder.GetRenderRef(capi, itemstack, WeaponMeshBuilder.VoxelsOf(itemstack), size, anchorToHand: false);
					if (renderRef == null)
					{
						return true;
					}
					renderinfo.ModelRef = renderRef;
					return false;
				}
				Diag.Log(capi, "billet-hand", "胚料走普通手持分支");
				MultiTextureMeshRef renderRef2 = WeaponMeshBuilder.GetRenderRef(capi, itemstack, WeaponMeshBuilder.VoxelsOf(itemstack), size, anchorToHand: true);
				if (renderRef2 == null)
				{
					return true;
				}
				renderinfo.ModelRef = renderRef2;
				renderinfo.Transform = ItemForgedWeapon.HandTransform(itemstack);
				return false;
			}
			MultiTextureMeshRef renderRef3 = WeaponMeshBuilder.GetRenderRef(capi, itemstack, WeaponMeshBuilder.VoxelsOf(itemstack), size, anchorToHand: false);
			if (renderRef3 == null)
			{
				Diag.Log(capi, "billet-null-" + ((object)target/*cast due to constrained. prefix*/).ToString(), "我们的网格没建出来，交给原版（会画成标准长方体）");
				return true;
			}
			Diag.Log(capi, "billet-ok-" + ((object)target/*cast due to constrained. prefix*/).ToString(), "用了我们的网格");
			renderinfo.ModelRef = renderRef3;
			return false;
		}
		catch (Exception ex)
		{
			((ICoreAPI)capi).Logger.Warning("[freeforge] 胚料网格生成失败，退回原版: " + ex.Message);
			return true;
		}
	}
}
