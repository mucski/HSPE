using System;
using System.Collections.Generic;
using System.Reflection;
#if IPA
using Harmony;
using IllusionPlugin;
#elif BEPINEX
using HarmonyLib;
using BepInEx;
#endif
using HSPE.AMModules;
using UILib;
using ToolBox;
using ToolBox.Extensions;
using UnityEngine.SceneManagement;

/*
 Changelog:
	v2.19.1:
	- Previous / next arrows beside the item dropdown (Dynamic Bones, Colliders, IK, Blend Shapes)
	v2.19.0:
	- Face window is non-destructive: an HSPE edit on a shape or bone the window takes becomes the face's base (captured
	  once, when you edit in the window; saved with the face, face data v3) and comes back when the face lets go.
	  Faces saved by 2.18 and Timeline playback keep the rest-pose base and never re-capture, so old scenes and
	  playback look the same wherever it starts
	- Faces saved by 2.18 and older (scenes, face presets, Face track keys) keep exactly the 2.18 drag point moves;
	  faces saved by 2.19 carry dragVersion="2" and use the new limits. A face keeps its version while edited and
	  takes the new limits once its points are reset; a Face track cross-fades keys of different versions. On an old
	  face, axes 2.18's points didn't have (forward / back, upper lids left / right) use the new limits on top
	- HSPE 2.18 opens scenes saved by 2.19 but may show their 2.19 faces differently (its own moves; new points and
	  points moved forward / back are left out)
	- FaceApi (HSRig / HSRigLite): FullDrag follows the face's own version; the same x on a point and its twin
	  mirrors wherever x slides the bones
	- New face sketch (front + profile), drawn as big as the panel allows with every dot inside at a full drag; the
	  window is 780 x 600. New points: lower lids, eye direction, lower cheeks, chin, tongue; profile view moves
	  lips, mouth corners, cheeks, whole mouth, chin, jaw and tongue forward / back; L / R tags on both views
	- Drag point limits in a spreadsheet (More > Edit drag point limits): Min / Max per bone axis and blend shape
	  (left / right are the character's), extra bones per row, and corner tables that blend shapes by where the dot
	  is (the tongue, on the tongue mesh only). The only place the moves are set (face_recipes.txt places the dots).
	  "Edit drag point limits" makes your copy, UserData\HSPE\Face\face_limits.csv, from the default in Plugins\HSPE
	  in your PC's number format (';' columns and decimal commas where Excel expects them); updates never touch it,
	  and points it doesn't list come from the new default. Reads comma, semicolon or tab sheets with decimal points
	  or commas
	- "Reset points", "Reset mood" and "Apply to character" buttons; resets ask first, like any edit, when the face
	  was changed elsewhere (checked at the click; More > "Ask before overwriting changes made elsewhere" off =
	  check once a second, resets never ask); "Overwrite" carries out the click that asked and is asked once at a time;
	  output_log.txt names what counted as changed elsewhere; undo is left of redo
	- "Game controls" side panel: Studio's eye / mouth pattern (typeable), open sliders, blink and lip sync; opens on
	  the window's left when the screen edge would cut it off; hidden while the Face window is collapsed
	- Face track playback doesn't allocate memory every frame (the tongue's mesh-only keys are split once)
	- Face window fits large HSUIKit UI scales (theme.txt uiScale): its minimum size gives way to the screen
	- Face window toolbar button next to HSPE's (modprefs [HSPE] FaceToolbarButton=0 hides it); HSPE window Options:
	  Advanced window and Face window shortcuts (off until set, e.g. Ctrl+U / Ctrl+Shift+U), saved in configNEO.xml;
	  the window key doesn't fire along with them
	- Needs HSUIKit 1.8.1 or newer
	- Face window features above contributed by EroGraphy
	v2.18.0:
	- Timeline: bone rotation / position / scale tracks per axis (X, Y, Z), for Timeline 2.0.0
	- Timeline: hair, skirt and breast physics can be baked into keys (Timeline 2.0.0 Bake)
	- Undo no longer re-reads the selected characters every 2 s while the pointer rests on an HSPE window
	- Bones and Blend Shapes pages pick up bones / meshes a clothing piece adds in place
	- Face window: teeth and tongue open with the mouth on stock heads 01 / 03 / 04 (a stray shape name kept their
	  shapes from matching) and on heads whose teeth / tongue / lashes / tears are named differently (they follow
	  the head through the game's own pattern table)
	- Face window and HSPE blend shapes keep working after a head is loaded later (Studio's Character Maker, some
	  replaces); a failed face write rebuilds and retries
	- Face window: "Overwrite" applies at once and is not asked again on every edit while something (a Timeline
	  Blend Shapes track) keeps writing the same shapes
	- The three Face window fixes above contributed by EroGraphy
	v2.17.0:
	- FK and Hands pages: right-click menu (copy arm / hand / leg to the other side, swap pose) as on the IK page
	- FK and Hands pages: Ctrl-click selects several bones, right-click selects a whole finger or every finger of a
	  hand; the rotate pads turn all of them
	- Bones page search finds bones of swapped hair / clothes and reloaded characters
	v2.16.0:
	- Merged Gru's HSPE 2.15.0 bone-presets fork (presets, blend, Reset All, bone settings on cards, scene save
	  protection) into the HSUIKit fork (new windows, copy / paste / presets, Face window); both groups' files load
	v2.15.0:
	- Per-character portable bone edits on character cards, with scene authority and clean replacement
	- Card saves during blend preview omit bone data without blocking the save or changing the preview
	v2.14.1:
	- Added confirmed Reset All in the main Bones tab, restoring only tracked edits and their FK guides
	v2.14.0:
	- Added reversible bone preset blending with frozen current-state fallback and selectable channels
	- Preview leaves dirty edits and FK guides untouched; explicit Apply, Cancel and guarded scene/pose/card saves
	v2.13.1:
	- Integrated bone presets into Advanced Mode with separate Load/Create views and per-value previews
	- Protected preset interaction from Studio camera dragging, wheel zoom and typing shortcuts
	v2.13.0.1:
	- Bone preset list clicks now select and preview; presets apply only through the explicit Load selected button
	v2.13.0:
	- Added selective bone modification presets with preserve-existing and overwrite-saved load modes
	v2.12.0.1:
	- Additional checks when working with blendshapdes, destroying colliders, applying weights and saving scenes that were loaded using the 'load (old)' feature
	- Changing a character's head now forces an update to the BlendShapesEditor list
	- Duplicating stuff in the studio should no longer throw errors
	v2.12.0.2:
	- new font colors
	- toggling Adv. mode now toggles changes to bust
	- blend shapes update when changing head-related parts
 */

namespace HSPE
{
#if BEPINEX
	[BepInPlugin(_guid, _name, _versionNum)]
	[BepInDependency("com.bepis.bepinex.extendedsave")]
#if KOIKATSU
	[BepInProcess("CharaStudio")]
#elif AISHOUJO || HONEYSELECT2
	[BepInProcess("StudioNEOV2")]
#endif
#endif
	internal class HSPE : GenericPlugin
#if HONEYSELECT || PLAYHOME
	, IEnhancedPlugin
#endif
	{
#if HONEYSELECT
		internal const string _name = "HSPE";
		internal const string _guid = "com.joan6694.illusionplugins.poseeditor";
#elif PLAYHOME
		internal const string _name = "PHPE";
		internal const string _guid = "com.joan6694.illusionplugins.poseeditor";
#elif KOIKATSU
		internal const string _name = "KKPE";
		internal const string _guid = "com.joan6694.kkplugins.kkpe";
		internal const int saveVersion = 0;
#elif AISHOUJO
		internal const string _name = "AIPE";
		internal const string _guid = "com.joan6694.illusionplugins.poseeditor";
		internal const int saveVersion = 0;
#elif HONEYSELECT2
		internal const string _name = "HS2PE";
		internal const string _guid = "com.joan6694.illusionplugins.poseeditor";
		internal const int saveVersion = 0;
#endif
		internal const string _versionNum = "2.19.1";

#if IPA
		public override string Name { get { return _name; } }
		//public override string Version { get { return _versionNum; } }
#if HONEYSELECT
		public override string[] Filter { get { return new[] { "StudioNEO_32", "StudioNEO_64" }; } }
#elif PLAYHOME
		public override string[] Filter { get { return new[] { "PlayHomeStudio32bit", "PlayHomeStudio64bit" }; } }
#endif
#endif

		// addition (KitGuard): false when HSUIKit.dll is missing or too old; then only the HSUIKit windows are skipped
		// (Joan's canvas / IMGUI Advanced window are used) and a red banner says why. Awake runs from OnApplicationStart.
		internal static bool _kitAvailable;

		protected override void Awake()
		{
			base.Awake();
			_kitAvailable = global::HSKitGuard.KitGuard.Check(_name, "1.8.1"); // the new windows are built against HSUIKit 1.8.1
			HarmonyExtensions.CreateInstance(_guid).PatchAllSafe();
		}

#if AISHOUJO || HONEYSELECT2
		protected override void LevelLoaded(Scene scene, LoadSceneMode mode)
		{
			base.LevelLoaded(scene, mode);
			if (mode == LoadSceneMode.Single && scene.name.Equals("Studio"))
				this.gameObject.AddComponent<MainWindow>();
		}
#else
		protected override void LevelLoaded(int level)
		{
			base.LevelLoaded(level);
#if HONEYSELECT
			if (level == 3)
#elif KOIKATSU
			if (level == 1)
#elif PLAYHOME
			if (level == 1)
#endif
				gameObject.AddComponent<MainWindow>();
		}
#endif
	}
}
