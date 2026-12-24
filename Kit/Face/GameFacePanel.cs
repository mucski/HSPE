using Studio;
using UnityEngine;
using UnityEngine.UI;

namespace HSPE.Kit.Face
{
    using HSUIKit;

    /// <summary>
    /// Studio's own eye / mouth controls for the selected character (the same game calls as Studio's character
    /// panel): eye pattern, eyes open, blink, mouth pattern, mouth open, lip sync. A side panel beside the Face window,
    /// opened from its "Game controls" button. While the Face window drives the eyes or the mouth, the game can't show
    /// its own pattern there, so that half is greyed out with a note (reset the mood / sliders to hand it back).
    /// </summary>
    internal sealed class GameFacePanel : MonoBehaviour
    {
        private const float Width = 236f, Height = 436f, Gap = 4f, Top = -38f;

        private RectTransform _rect, _window;
        private bool _onLeft;
        private PoseController _target;
        private FaceSession _session;
        private Section _eyes, _mouth;
        private Text _empty;
        private bool _updating; // writing values into the controls: their callbacks must not call the game
        private float _nextRefresh;

        private sealed class Section
        {
            public CanvasGroup Group;
            public Text Max, Note;
            public KitInput Pattern; // click the number to type one
            public KitSlider Open;
            public KitCheckbox Toggle;
        }

        public bool Visible { get { return _rect != null && _rect.gameObject.activeSelf; } }

        public static GameFacePanel Create(RectTransform window)
        {
            RectTransform rt = Kit.Rect(window, "GameControls");
            Kit.Anchor(rt, new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(Gap, Top), new Vector2(Width, Height));
            Image bg = rt.gameObject.AddComponent<Image>();
            Kit.SetSprite(bg, Sprites.Rounded(Theme.Radius));
            bg.color = Theme.Surface;
            GameFacePanel p = rt.gameObject.AddComponent<GameFacePanel>();
            p._rect = rt;
            p._window = window;

            RectTransform body = Kit.Rect(rt, "Body");
            Kit.Fill(body, 12f, 10f, 12f, 10f);
            VerticalLayoutGroup v = body.gameObject.AddComponent<VerticalLayoutGroup>();
            v.spacing = 6f;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;

            Text title = Kit.MakeText(body, "Title", "GAME CONTROLS", Theme.SmallSize, Theme.TextDim, TextAnchor.MiddleLeft);
            title.fontStyle = FontStyle.Bold;
            Kit.Layout(title.gameObject, -1f, 18f);
            KitTooltip.Attach(title.gameObject, "Studio's own eye / mouth settings for this character (the same as its character panel)");

            p._eyes = p.BuildSection(body, "EYES", "Eyes open", "Blink", true);
            p._mouth = p.BuildSection(body, "MOUTH", "Mouth open", "Lip sync", false);

            p._empty = Kit.MakeText(rt, "Empty", "Select a character", Theme.SmallSize, Theme.TextDim, TextAnchor.MiddleCenter);
            p._empty.fontStyle = FontStyle.Italic;
            Kit.Fill(p._empty.rectTransform);
            // close X, top right (like a window's)
            KitIconButton close = KitIconButton.Create(rt, Sprites.Cross, 22f, true, p.Hide);
            Kit.Anchor(close.Rect, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-7f, -8f), new Vector2(22f, 22f));
            KitTooltip.Attach(close.gameObject, "Close");
            rt.gameObject.SetActive(false);
            return p;
        }

        private Section BuildSection(RectTransform parent, string name, string openLabel, string toggleLabel, bool eyes)
        {
            Section s = new Section();
            RectTransform box = Kit.Rect(parent, name);
            VerticalLayoutGroup v = box.gameObject.AddComponent<VerticalLayoutGroup>();
            v.spacing = 4f;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;
            s.Group = box.gameObject.AddComponent<CanvasGroup>();

            Text header = Kit.MakeText(box, "Header", name, Theme.SmallSize, Theme.Text, TextAnchor.MiddleLeft);
            header.fontStyle = FontStyle.Bold;
            Kit.Layout(header.gameObject, -1f, 20f);

            // pattern: < number > like Studio's own stepper (wraps around)
            RectTransform row = KitLayout.Row(box, 6f);
            Kit.Layout(row.gameObject, -1f, 28f);
            Text label = Kit.MakeText(row, "Label", "Pattern", Theme.FontSize, Theme.Text, TextAnchor.MiddleLeft);
            Kit.Layout(label.gameObject, 56f, 26f).flexibleWidth = 1f;
            KitIconButton prev = KitIconButton.Create(row, Sprites.Chevron, 26f, false, () => Step(eyes, -1));
            prev.Icon.transform.localEulerAngles = new Vector3(0f, 0f, -90f);
            Kit.Layout(prev.gameObject, 26f, 26f);
            // the number is a text box - click, type, Enter (or click away)
            s.Pattern = KitInput.Create(row, "", "0", null);
            s.Pattern.Field.contentType = InputField.ContentType.IntegerNumber;
            s.Pattern.Field.characterLimit = 3;
            s.Pattern.Field.textComponent.alignment = TextAnchor.MiddleCenter;
            Kit.Fill(s.Pattern.Field.textComponent.rectTransform, 2f, 0f, 2f, 0f);
            Kit.Layout(s.Pattern.gameObject, 40f, 26f);
            s.Pattern.OnSubmit = text => TypePattern(eyes, text);
            KitTooltip.Attach(s.Pattern.gameObject, "Click to type a pattern number");
            s.Max = Kit.MakeText(row, "Max", "/ -", Theme.FontSize, Theme.TextDim, TextAnchor.MiddleLeft);
            Kit.Layout(s.Max.gameObject, 34f, 26f);
            KitIconButton next = KitIconButton.Create(row, Sprites.Chevron, 26f, false, () => Step(eyes, 1));
            next.Icon.transform.localEulerAngles = new Vector3(0f, 0f, 90f);
            Kit.Layout(next.gameObject, 26f, 26f);

            s.Open = KitSlider.Create(box, openLabel, 0f, 1f, eyes ? 1f : 0f, false, f => SetOpen(eyes, f));
            s.Toggle = KitCheckbox.Create(box, toggleLabel, false, on => SetToggle(eyes, on));
            Kit.Layout(s.Toggle.gameObject, -1f, 26f);

            s.Note = Kit.MakeText(box, "Note", "", Theme.SmallSize, Theme.Warning, TextAnchor.UpperLeft);
            s.Note.horizontalOverflow = HorizontalWrapMode.Wrap;
            Kit.Layout(s.Note.gameObject, -1f, 50f); // room for three lines
            KitLayout.Space(parent, 4f);
            return s;
        }

        // ---------------------------------------------------------------- showing

        public void Toggle()
        {
            _rect.gameObject.SetActive(!_rect.gameObject.activeSelf);
            if (Visible)
                Refresh(true);
        }

        public void Hide()
        {
            _rect.gameObject.SetActive(false);
            _reopen = false;
        }

        private bool _reopen; // open when the Face window was collapsed: comes back when it is expanded

        /// <summary>
        /// Hidden while the Face window is collapsed to its title bar, back
        /// when the window is expanded if it was open before.
        /// </summary>
        public void Collapsed(bool collapsed)
        {
            if (collapsed)
            {
                if (Visible)
                {
                    _rect.gameObject.SetActive(false);
                    _reopen = true;
                }
            }
            else if (_reopen)
            {
                _reopen = false;
                _rect.gameObject.SetActive(true);
                Refresh(true);
            }
        }

        public void Bind(PoseController target, FaceSession session)
        {
            _target = target;
            _session = session;
            if (Visible)
                Refresh(true);
        }

        private void Update()
        {
            Side();
            if (Time.unscaledTime < _nextRefresh)
                return;
            _nextRefresh = Time.unscaledTime + 0.4f; // Studio's own panel or a scene can change these too
            Refresh(false);
        }

        private static readonly Vector3[] _corners = new Vector3[4];

        /// <summary>
        /// Beside the window's right edge - or its left edge when the screen's right side would cut the panel
        /// off (and there is more room on the left), like the ABMtoHSPE / Move Controller Extra flyouts.
        /// </summary>
        private void Side()
        {
            _window.GetWorldCorners(_corners); // overlay canvas: world = screen pixels
            float scale = _window.lossyScale.x;
            float need = (Width + Gap) * scale;
            float right = Screen.width - _corners[2].x, left = _corners[0].x;
            bool onLeft = right < need && left > right;
            if (onLeft == _onLeft)
                return;
            _onLeft = onLeft;
            if (onLeft)
                Kit.Anchor(_rect, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(-Gap, Top), new Vector2(Width, Height));
            else
                Kit.Anchor(_rect, new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(Gap, Top), new Vector2(Width, Height));
        }

        private OCIChar Oci
        {
            get { return _target != null && _target._target != null ? _target._target.ociChar : null; }
        }

        /// <summary>Values from the game; greys out the half the Face window is driving.</summary>
        public void Refresh(bool force)
        {
            OCIChar oci = Oci;
            bool ok = oci != null && oci.charInfo != null && oci.charInfo.chaBody != null;
            _empty.enabled = !ok;
            _eyes.Group.alpha = _mouth.Group.alpha = ok ? 1f : 0f;
            if (ok == false)
                return;
            _updating = true;
            try
            {
                CharBody body = oci.charInfo.chaBody;
                FBSBase eyes = body.eyesCtrl, mouth = body.mouthCtrl;
                ShowPattern(_eyes, eyes != null ? oci.charInfo.GetEyesPtn() : -1, eyes != null ? eyes.GetMaxPtn() : 0);
                ShowPattern(_mouth, mouth != null ? oci.charInfo.GetMouthPtn() : -1, mouth != null ? mouth.GetMaxPtn() : 0);
                if (eyes != null && (force || _eyes.Open.Dragging == false))
                    _eyes.Open.SetValue(eyes.OpenMax, false, false);
                if (mouth != null && (force || _mouth.Open.Dragging == false))
                    _mouth.Open.SetValue(mouth.FixedRate, false, false);
                if (oci.charFileInfoStatus != null)
                    _eyes.Toggle.SetValue(oci.charFileInfoStatus.eyesBlink, false, false);
                if (oci.oiCharInfo != null)
                    _mouth.Toggle.SetValue(oci.oiCharInfo.lipSync, false, false);
            }
            finally
            {
                _updating = false;
            }
            Grey(_eyes, _session != null && (_session.Drives(FacePart.Eyes) || _session.Drives(FacePart.Brows)), "eyes");
            Grey(_mouth, _session != null && _session.Drives(FacePart.Mouth), "mouth");
        }

        private static void ShowPattern(Section s, int now, int max)
        {
            if (s.Pattern.Field.isFocused == false) // never under the user's typing
                s.Pattern.Text = now >= 0 ? now.ToString() : "-";
            s.Max.text = max > 0 ? "/ " + (max - 1) : "/ -";
        }

        private static void Grey(Section s, bool held, string what)
        {
            s.Group.alpha = held ? 0.45f : 1f;
            s.Group.interactable = s.Group.blocksRaycasts = held == false;
            s.Note.text = held ? "The Face window is holding the " + what + " (mood, vowel or its sliders). Reset them to use these." : "";
        }

        // ---------------------------------------------------------------- game calls (as Studio's character panel)

        private void Step(bool eyes, int dir)
        {
            OCIChar oci = Oci;
            if (oci == null || oci.charInfo == null || oci.charInfo.chaBody == null)
                return;
            FBSBase ctrl = eyes ? (FBSBase)oci.charInfo.chaBody.eyesCtrl : oci.charInfo.chaBody.mouthCtrl;
            if (ctrl == null)
                return;
            int max = ctrl.GetMaxPtn();
            if (max <= 0)
                return;
            int now = eyes ? oci.charInfo.GetEyesPtn() : oci.charInfo.GetMouthPtn();
            int p = ((now + dir) % max + max) % max;
            if (eyes)
                oci.charInfo.ChangeEyesPtn(p, true);
            else
                oci.charInfo.ChangeMouthPtn(p, true);
            Refresh(false);
        }

        /// <summary>A typed pattern number (kept inside 0 .. last).</summary>
        private void TypePattern(bool eyes, string text)
        {
            OCIChar oci = Oci;
            int typed;
            if (_updating || oci == null || oci.charInfo == null || oci.charInfo.chaBody == null || int.TryParse(text, out typed) == false)
            {
                Refresh(true);
                return;
            }
            FBSBase ctrl = eyes ? (FBSBase)oci.charInfo.chaBody.eyesCtrl : oci.charInfo.chaBody.mouthCtrl;
            if (ctrl == null || ctrl.GetMaxPtn() <= 0)
                return;
            int p = Mathf.Clamp(typed, 0, ctrl.GetMaxPtn() - 1);
            if (eyes)
                oci.charInfo.ChangeEyesPtn(p, true);
            else
                oci.charInfo.ChangeMouthPtn(p, true);
            Refresh(true);
        }

        private void SetOpen(bool eyes, float value)
        {
            OCIChar oci = Oci;
            if (_updating || oci == null)
                return;
            if (eyes)
                oci.ChangeEyesOpen(value);
            else
                oci.ChangeMouthOpen(value);
        }

        private void SetToggle(bool eyes, bool on)
        {
            OCIChar oci = Oci;
            if (_updating || oci == null)
                return;
            if (eyes)
                oci.ChangeBlink(on);
            else
                oci.ChangeLipSync(on);
        }
    }
}
