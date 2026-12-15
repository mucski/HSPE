using System;
using System.Collections.Generic;
using System.Reflection;
using Studio;
using ToolBox.Extensions;
using UnityEngine;

namespace HSPE.AMModules
{
	// Addition (Timeline baking): small accessors the bake provider needs on the editors.
	public partial class DynamicBonesEditor
	{
		internal void BakeSetEnabled(DynamicBone db, bool enabled)
		{
			if (db.enabled != enabled)
				this.SetDynamicBoneEnabled(db, enabled);
		}
	}

	public partial class BoobsEditor
	{
		internal DynamicBone_Ver02 BakeBone(int which) => which == 0 ? this._leftBoob : this._rightBoob;

		internal bool BakeGetEnabled(DynamicBone_Ver02 bone) => this.GetEnabled(bone);

		internal void BakeSetEnabled(DynamicBone_Ver02 bone, bool enabled)
		{
			if (this.GetEnabled(bone) != enabled)
				this.SetEnabled(bone, enabled);
		}
	}

	public partial class BonesEditor
	{
		/// <summary>Drops HSPE's rotation / position override of a bone (the bone goes back to what drives it: physics, animation).</summary>
		internal void ReleaseBoneOverride(Transform bone, bool rotation, bool position)
		{
			if (bone == null || this._dirtyBones.TryGetValue(bone.gameObject, out TransformData data) == false)
				return;
			if (rotation)
				data.rotation.Reset();
			if (position)
				data.position.Reset();
			this.SetBoneNotDirtyIf(bone.gameObject);
		}
	}
}

namespace HSPE.Kit.Bake
{
	/// <summary>
	/// Gives Timeline's Bake the character's physics chains and lets it release baked bones. Timeline binds these public
	/// methods by name (no assembly reference either way; an older Timeline simply has no RegisterBakeProvider).
	/// A chain = object[] { int kind (0 physics, 1 breasts), string name, Transform root, Transform[] bones,
	/// string enabledModelId, object enabledParameter, bool enabled }.
	/// </summary>
	public sealed class HSPEBakeProvider
	{
		private static readonly string[] _boobIds = { "leftBoobEnabled", "rightBoobEnabled" };
		private static readonly string[] _boobNames = { "Left breast", "Right breast" };

		public string BakeOwner() => HSPE._name;

		private static PoseController ControllerOf(ObjectCtrlInfo oci)
		{
			if (oci == null || oci.guideObject == null || oci.guideObject.transformTarget == null)
				return null;
			return oci.guideObject.transformTarget.GetComponent<PoseController>();
		}

		public void BakeGetChains(ObjectCtrlInfo oci, List<object[]> into)
		{
			PoseController controller = ControllerOf(oci);
			if (controller == null)
				return;
			AMModules.DynamicBonesEditor dbe = controller._dynamicBonesEditor;
			if (dbe != null)
			{
				foreach (DynamicBone db in dbe._dynamicBones)
				{
					if (db == null || db.m_Root == null)
						continue;
					List<Transform> bones = new List<Transform>();
					CollectChain(db.m_Root, db.m_Exclusions, bones, 0);
					into.Add(new object[] { 0, db.m_Root.name, db.m_Root, bones.ToArray(), "dynamicBoneEnabled", AMModules.DynamicBonesEditor.TimelineCompatibility.EnabledParameter(dbe, db), db.enabled });
				}
			}
			CharaPoseController chara = controller as CharaPoseController;
			if (chara != null && chara._boobsEditor != null)
				for (int i = 0; i < 2; i++)
				{
					DynamicBone_Ver02 b = chara._boobsEditor.BakeBone(i);
					if (b == null || b.Bones == null || b.Bones.Count == 0)
						continue;
					into.Add(new object[] { 1, _boobNames[i], b.Bones[0], b.Bones.ToArray(), _boobIds[i], chara._boobsEditor, chara._boobsEditor.BakeGetEnabled(b) });
				}
		}

		private static void CollectChain(Transform t, List<Transform> exclusions, List<Transform> into, int depth)
		{
			if (t == null || depth > 64 || (exclusions != null && exclusions.Contains(t)))
				return;
			into.Add(t);
			for (int i = 0; i < t.childCount; i++)
				CollectChain(t.GetChild(i), exclusions, into, depth + 1);
		}

		public object BakeBoneParameter(ObjectCtrlInfo oci, Transform bone)
		{
			PoseController controller = ControllerOf(oci);
			if (controller == null || controller._bonesEditor == null || bone == null)
				return null;
			return new HashedPair<AMModules.BonesEditor, Transform>(controller._bonesEditor, bone);
		}

		public void BakeReleaseBone(ObjectCtrlInfo oci, object boneParameter, bool rotation, bool position)
		{
			HashedPair<AMModules.BonesEditor, Transform> pair = boneParameter as HashedPair<AMModules.BonesEditor, Transform>;
			if (pair == null || pair.key == null || pair.value == null)
				return;
			pair.key.ReleaseBoneOverride(pair.value, rotation, position);
		}

		public void BakeSetChainEnabled(ObjectCtrlInfo oci, string enabledModelId, Transform root, bool enabled)
		{
			PoseController controller = ControllerOf(oci);
			if (controller == null)
				return;
			if (enabledModelId == "dynamicBoneEnabled")
			{
				if (controller._dynamicBonesEditor == null)
					return;
				foreach (DynamicBone db in controller._dynamicBonesEditor._dynamicBones)
					if (db != null && db.m_Root == root)
					{
						controller._dynamicBonesEditor.BakeSetEnabled(db, enabled);
						return;
					}
				return;
			}
			CharaPoseController chara = controller as CharaPoseController;
			if (chara == null || chara._boobsEditor == null)
				return;
			for (int i = 0; i < 2; i++)
				if (enabledModelId == _boobIds[i])
				{
					DynamicBone_Ver02 b = chara._boobsEditor.BakeBone(i);
					if (b != null)
						chara._boobsEditor.BakeSetEnabled(b, enabled);
				}
		}

		/// <summary>Registers with Timeline if it supports baking.</summary>
		internal static void Register()
		{
			try
			{
				Type timeline = Type.GetType("Timeline.Timeline,Timeline");
				MethodInfo register = timeline != null ? timeline.GetMethod("RegisterBakeProvider", BindingFlags.Public | BindingFlags.Static) : null;
				if (ReferenceEquals(register, null))
					return;
				register.Invoke(null, new object[] { new HSPEBakeProvider() });
			}
			catch (Exception e)
			{
				Debug.LogWarning("HSPE: could not register the Timeline bake provider: " + e.Message);
			}
		}
	}
}
