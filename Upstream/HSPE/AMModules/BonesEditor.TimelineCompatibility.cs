using System;
using System.Collections.Generic;
using System.Xml;
using Studio;
using ToolBox.Extensions;
using UnityEngine;

namespace HSPE.AMModules
{
	public partial class BonesEditor
	{
		internal static class TimelineCompatibility
		{
			public static void Populate()
			{
				ToolBox.TimelineCompatibility.AddInterpolableModelDynamic(
						owner: HSPE._name,
						id: "bonePos",
						name: "Bone Position",
						interpolateBefore: (oci, parameter, leftValue, rightValue, factor) =>
						{
							HashedPair<BonesEditor, Transform> pair = (HashedPair<BonesEditor, Transform>)parameter;
							pair.key.SetBonePosition(pair.value, Vector3.LerpUnclamped((Vector3)leftValue, (Vector3)rightValue, factor));
						},
						interpolateAfter: null,
						isCompatibleWithTarget: IsCompatibleWithTarget,
						getValue: (oci, parameter) => ((HashedPair<BonesEditor, Transform>)parameter).value.localPosition,
						readValueFromXml: (parameter, node) => node.ReadVector3("value"),
						writeValueToXml: (parameter, writer, o) => writer.WriteValue("value", (Vector3)o),
						getParameter: GetParameter,
						readParameterFromXml: ReadParameterFromXml,
						writeParameterToXml: WriteParameterToXml,
						checkIntegrity: CheckIntegrity,
						getFinalName: (name, oci, parameter) => $"B Position ({((HashedPair<BonesEditor, Transform>)parameter).value.name})"
				);
				ToolBox.TimelineCompatibility.AddInterpolableModelDynamic(
						owner: HSPE._name,
						id: "boneRot",
						name: "Bone Rotation",
						interpolateBefore: (oci, parameter, leftValue, rightValue, factor) =>
						{
							HashedPair<BonesEditor, Transform> pair = (HashedPair<BonesEditor, Transform>)parameter;
							pair.key.SetBoneRotation(pair.value, Quaternion.SlerpUnclamped((Quaternion)leftValue, (Quaternion)rightValue, factor));
						},
						interpolateAfter: null,
						isCompatibleWithTarget: IsCompatibleWithTarget,
						getValue: (oci, parameter) => ((HashedPair<BonesEditor, Transform>)parameter).value.localRotation,
						readValueFromXml: (parameter, node) => node.ReadQuaternion("value"),
						writeValueToXml: (parameter, writer, o) => writer.WriteValue("value", (Quaternion)o),
						getParameter: GetParameter,
						readParameterFromXml: ReadParameterFromXml,
						writeParameterToXml: WriteParameterToXml,
						checkIntegrity: CheckIntegrity,
						getFinalName: (name, oci, parameter) => $"B Rotation ({((HashedPair<BonesEditor, Transform>)parameter).value.name})"
				);
				ToolBox.TimelineCompatibility.AddInterpolableModelDynamic(
						owner: HSPE._name,
						id: "boneScale",
						name: "Bone Scale",
						interpolateBefore: (oci, parameter, leftValue, rightValue, factor) =>
						{
							HashedPair<BonesEditor, Transform> pair = (HashedPair<BonesEditor, Transform>)parameter;
							pair.key.SetBoneScale(pair.value, Vector3.LerpUnclamped((Vector3)leftValue, (Vector3)rightValue, factor));
						},
						interpolateAfter: null,
						isCompatibleWithTarget: IsCompatibleWithTarget,
						getValue: (oci, parameter) => ((HashedPair<BonesEditor, Transform>)parameter).value.localScale,
						readValueFromXml: (parameter, node) => node.ReadVector3("value"),
						writeValueToXml: (parameter, writer, o) => writer.WriteValue("value", (Vector3)o),
						getParameter: GetParameter,
						readParameterFromXml: ReadParameterFromXml,
						writeParameterToXml: WriteParameterToXml,
						checkIntegrity: CheckIntegrity,
						getFinalName: (name, oci, parameter) => $"B Scale ({((HashedPair<BonesEditor, Transform>)parameter).value.name})");
				PopulateAxes();
			}

			// ------------------------------------------------------------------ per-axis bone tracks
			// Float tracks bonePosX..boneScaleZ (Timeline offers them instead of the single bonePos / boneRot / boneScale,
			// which stay for old scenes). Each write updates one axis of a per-bone cache and sets the whole vector, so
			// axes without a track keep their cached value; the cache is rebuilt only when something else changed the
			// bone's target (rotations compared as rotations, so Unity's flipped / wrapped Euler read-back doesn't count).

			private sealed class AxisEntry
			{
				public readonly float[] V = new float[3], Last = new float[3];
				public Quaternion LastRotation; // exactly what was handed to SetBoneRotation (no Euler read-back noise near 90 deg)
				public bool Written;
			}

			private static readonly List<Transform> _deadBones = new List<Transform>();

			/// <summary>Drops cache entries of bones that no longer exist (scene reloads, deleted characters).</summary>
			private static void PruneDead(Dictionary<Transform, AxisEntry> cache)
			{
				_deadBones.Clear();
				foreach (KeyValuePair<Transform, AxisEntry> pair in cache)
					if (pair.Key == null)
						_deadBones.Add(pair.Key);
				foreach (Transform t in _deadBones)
					cache.Remove(t);
				_deadBones.Clear();
			}

			private static Quaternion TargetRotation(HashedPair<BonesEditor, Transform> pair)
			{
				pair.key._dirtyBones.TryGetValue(pair.value.gameObject, out TransformData td);
				return td != null && td.rotation.hasValue ? td.rotation.value : pair.value.localRotation;
			}

			private static readonly Dictionary<Transform, AxisEntry>[] _axisCache = { new Dictionary<Transform, AxisEntry>(), new Dictionary<Transform, AxisEntry>(), new Dictionary<Transform, AxisEntry>() };
			private static readonly string[] _axisIds = { "bonePos", "boneRot", "boneScale" };
			private static readonly string[] _axisNames = { "B Position", "B Rotation", "B Scale" };
			private static readonly string[] _axisSuffix = { "X", "Y", "Z" };
			private static readonly float[] _axCur = new float[3], _axRef = new float[3];
			private static readonly bool[] _axOnly = new bool[3];

			private static void PopulateAxes()
			{
				for (int c = 0; c < 3; c++)
					for (int a = 0; a < 3; a++)
					{
						int channel = c, axis = a;
						ToolBox.TimelineCompatibility.AddInterpolableModelDynamic(
								owner: HSPE._name,
								id: _axisIds[c] + _axisSuffix[a],
								name: _axisNames[c] + " " + _axisSuffix[a],
								interpolateBefore: (oci, parameter, leftValue, rightValue, factor) => WriteAxis(channel, parameter, axis, Mathf.LerpUnclamped((float)leftValue, (float)rightValue, factor)),
								interpolateAfter: null,
								isCompatibleWithTarget: IsCompatibleWithTarget,
								getValue: (oci, parameter) => ValueForKeying(channel, parameter, axis),
								readValueFromXml: (parameter, node) => node.ReadFloat("value"),
								writeValueToXml: (parameter, writer, o) => writer.WriteValue("value", (float)o),
								getParameter: GetParameter,
								readParameterFromXml: ReadParameterFromXml,
								writeParameterToXml: WriteParameterToXml,
								checkIntegrity: CheckIntegrity,
								getFinalName: (name, oci, parameter) => $"{_axisNames[channel]} ({((HashedPair<BonesEditor, Transform>)parameter).value.name}) {_axisSuffix[axis]}");
					}
			}

			/// <summary>The bone's current target for a channel (HSPE's pending value if set, else the transform), rotations as Euler degrees.</summary>
			private static void CurrentTarget(int channel, HashedPair<BonesEditor, Transform> pair, float[] o)
			{
				Transform bone = pair.value;
				pair.key._dirtyBones.TryGetValue(bone.gameObject, out TransformData td);
				Vector3 v;
				if (channel == 0)
					v = td != null && td.position.hasValue ? td.position.value : bone.localPosition;
				else if (channel == 1)
					v = (td != null && td.rotation.hasValue ? td.rotation.value : bone.localRotation).eulerAngles;
				else
					v = td != null && td.scale.hasValue ? td.scale.value : bone.localScale;
				o[0] = v.x;
				o[1] = v.y;
				o[2] = v.z;
			}

			private static void WriteAxis(int channel, object parameter, int axis, float value)
			{
				if (parameter == null)
					return;
				HashedPair<BonesEditor, Transform> pair = (HashedPair<BonesEditor, Transform>)parameter;
				if (pair.key == null || pair.value == null)
					return;
				Dictionary<Transform, AxisEntry> cache = _axisCache[channel];
				if (cache.TryGetValue(pair.value, out AxisEntry e) == false)
				{
					PruneDead(cache);
					e = new AxisEntry();
					cache.Add(pair.value, e);
				}
				bool rebuild;
				if (e.Written == false)
					rebuild = true;
				else if (channel == 1)
					rebuild = Quaternion.Angle(TargetRotation(pair), e.LastRotation) > 0.01f;
				else
				{
					CurrentTarget(channel, pair, _axCur);
					rebuild = Mathf.Abs(_axCur[0] - e.Last[0]) > 1e-5f || Mathf.Abs(_axCur[1] - e.Last[1]) > 1e-5f || Mathf.Abs(_axCur[2] - e.Last[2]) > 1e-5f;
				}
				if (rebuild)
				{
					CurrentTarget(channel, pair, _axCur);
					if (channel == 1 && e.Written)
					{
						// changed since the last write (an edit made then): the form nearest that write, all axes
						Timeline.Graphs.EulerMath.NearestEquivalent(e.Last, _axCur, null);
					}
					else if (channel == 1)
					{
						// first write: the Euler form whose written axis matches the track; the other axes follow that form
						for (int i = 0; i < 3; i++)
						{
							_axRef[i] = 0f;
							_axOnly[i] = i == axis;
						}
						_axRef[axis] = value;
						Timeline.Graphs.EulerMath.NearestEquivalent(_axRef, _axCur, _axOnly);
					}
					Array.Copy(_axCur, e.V, 3);
				}
				e.V[axis] = value;
				Vector3 v = new Vector3(e.V[0], e.V[1], e.V[2]);
				if (channel == 0)
					pair.key.SetBonePosition(pair.value, v);
				else if (channel == 1)
				{
					e.LastRotation = Quaternion.Euler(v);
					pair.key.SetBoneRotation(pair.value, e.LastRotation);
				}
				else
					pair.key.SetBoneScale(pair.value, v);
				Array.Copy(e.V, e.Last, 3);
				e.Written = true;
			}

			/// <summary>An axis value for keying: the bone's target in the form nearest the last played values (or nearest zero).</summary>
			private static object ValueForKeying(int channel, object parameter, int axis)
			{
				HashedPair<BonesEditor, Transform> pair = (HashedPair<BonesEditor, Transform>)parameter;
				if (pair == null || pair.key == null || pair.value == null)
					return 0f;
				CurrentTarget(channel, pair, _axCur);
				if (channel == 1)
				{
					if (_axisCache[channel].TryGetValue(pair.value, out AxisEntry e) && e.Written)
						Array.Copy(e.V, _axRef, 3);
					else
						_axRef[0] = _axRef[1] = _axRef[2] = 0f;
					Timeline.Graphs.EulerMath.NearestEquivalent(_axRef, _axCur, null);
				}
				return _axCur[axis];
			}

			private static bool CheckIntegrity(ObjectCtrlInfo oci, object parameter, object leftValue, object rightValue)
			{
				if (parameter == null)
					return false;
				HashedPair<BonesEditor, Transform> pair = (HashedPair<BonesEditor, Transform>)parameter;
				return pair.key != null && pair.value;
			}

			private static bool IsCompatibleWithTarget(ObjectCtrlInfo oci)
			{
				return oci != null && oci.guideObject != null && oci.guideObject.transformTarget && oci.guideObject.transformTarget.GetComponent<PoseController>();
			}

			private static object GetParameter(ObjectCtrlInfo oci)
			{
				PoseController controller = oci.guideObject.transformTarget.GetComponent<PoseController>();
				return new HashedPair<BonesEditor, Transform>(controller._bonesEditor, controller._bonesEditor._boneTarget);
			}

			private static object ReadParameterFromXml(ObjectCtrlInfo oci, XmlNode node)
			{
				PoseController controller = oci.guideObject.transformTarget.GetComponent<PoseController>();
				return new HashedPair<BonesEditor, Transform>(controller._bonesEditor, controller.transform.Find(node.Attributes["parameter"].Value));
			}

			private static void WriteParameterToXml(ObjectCtrlInfo oci, XmlTextWriter writer, object parameter)
			{
				writer.WriteAttributeString("parameter", ((HashedPair<BonesEditor, Transform>)parameter).value.GetPathFrom(oci.guideObject.transformTarget));
			}
		}
	}
}