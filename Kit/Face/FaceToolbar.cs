using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace HSPE.Kit.Face
{
    /// <summary>
    /// The Face window's own Studio toolbar button (next to HSPE's, same size and background, a small face
    /// drawing). The button is on unless modprefs.ini [HSPE] FaceToolbarButton=0. Its shortcut (off until set
    /// in the HSPE window's Options) lives in Kit\Small\HspeHotkeys.
    /// MainWindow calls these only when HSUIKit is there.
    /// </summary>
    internal static class FaceToolbar
    {
        private static Image _image;

        /// <summary>A copy of HSPE's toolbar button in the next free slot of Studio's button column.</summary>
        internal static void Create(Button hspeButton)
        {
            if (hspeButton == null || IllusionPlugin.ModPrefs.GetBool("HSPE", "FaceToolbarButton", true, true) == false)
                return;
            try
            {
                RectTransform original = (RectTransform)hspeButton.transform;
                Transform column = original.parent;
                Vector2 pos = original.anchoredPosition;
                do
                    pos.y += 40f;
                while (Taken(column, pos));

                Button b = Object.Instantiate(original.gameObject).GetComponent<Button>();
                b.name = "Button HSPE Face";
                b.transform.SetParent(column, true);
                b.transform.localScale = original.localScale;
                ((RectTransform)b.transform).anchoredPosition = pos;
                b.onClick = new Button.ButtonClickedEvent();
                b.onClick.AddListener(FaceWindow.Toggle);
                // the copy brings HSPE's right-click handler along: drop it
                foreach (MonoBehaviour m in b.GetComponents<MonoBehaviour>())
                    if (m is Button == false && m is Graphic == false && m is IPointerDownHandler)
                        Object.Destroy(m);
                _image = b.targetGraphic as Image;
                Texture2D icon = FaceDiagram.EmbeddedTexture("HSPE.Face.Icon.png", false);
                if (_image != null && icon != null)
                {
                    _image.sprite = Sprite.Create(icon, new Rect(0f, 0f, 32f, 32f), new Vector2(16f, 16f));
                    _image.color = Color.white;
                }
                global::HSUIKit.KitTooltip.Attach(b.gameObject, "HSPE Face window (shortcut: HSPE window > Options)");
            }
            catch (System.Exception e)
            {
                Log.Write("face toolbar button: " + e);
            }
        }

        private static bool Taken(Transform column, Vector2 pos)
        {
            foreach (Transform c in column)
                if (c is RectTransform && (((RectTransform)c).anchoredPosition - pos).sqrMagnitude < 4f)
                    return true;
            return false;
        }

        private static bool _shown;

        /// <summary>Every frame (via HspeHotkeys.Tick): the button green while the window is open. The shortcut
        /// itself is HspeHotkeys' (set in the HSPE window's Options).</summary>
        internal static void Sync()
        {
            bool shown = FaceWindow.Visible;
            if (_image != null && shown != _shown)
            {
                _shown = shown;
                _image.color = shown ? Color.green : Color.white;
            }
        }
    }
}
