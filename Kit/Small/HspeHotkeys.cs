using HSUIKit;
using UnityEngine;

namespace HSPE.Kit.Small
{
    /// <summary>
    /// The Advanced window and Face window shortcuts (with Ctrl / Shift / Alt), set in the HSPE window's
    /// Options next to "Window key" and saved in Plugins\HSPE\configNEO.xml with the other HSPE settings (the
    /// release doesn't ship that file, so updates keep them). Both are off until the user sets one (suggested:
    /// Ctrl+U and Ctrl+Shift+U). MainWindow keeps them as text so it needs no HSUIKit type; these run only when
    /// HSUIKit is there.
    /// </summary>
    internal static class HspeHotkeys
    {
        internal const string SuggestedAdvanced = "Ctrl+U";
        internal const string SuggestedFace = "Ctrl+Shift+U";

        private static string _advancedText, _faceText;
        private static KitHotkey _advanced, _face;
        private static int _changedFrame = -10;

        internal static KitHotkey Advanced(MainWindow m)
        {
            if (m._advancedWindowHotkey != _advancedText)
            {
                _advancedText = m._advancedWindowHotkey;
                _advanced = KitHotkey.Parse(_advancedText);
            }
            return _advanced;
        }

        internal static KitHotkey Face(MainWindow m)
        {
            if (m._faceWindowHotkey != _faceText)
            {
                _faceText = m._faceWindowHotkey;
                _face = KitHotkey.Parse(_faceText);
            }
            return _face;
        }

        internal static void SetAdvanced(MainWindow m, KitHotkey k)
        {
            m._advancedWindowHotkey = k.Serialize();
            _changedFrame = Time.frameCount;
        }

        internal static void SetFace(MainWindow m, KitHotkey k)
        {
            m._faceWindowHotkey = k.Serialize();
            _changedFrame = Time.frameCount;
        }

        /// <summary>
        /// Every frame (MainWindow.GUILogic). True when this frame's key press belongs to these shortcuts, or a
        /// shortcut box is waiting for a key - then the plain window key must not also fire (with the window key
        /// on U, Ctrl+U would toggle the HSPE window as well).
        /// </summary>
        internal static bool Tick(MainWindow m)
        {
            global::HSPE.Kit.Face.FaceToolbar.Sync();
            if (KitHotkeyField.AnyCapturing || Time.frameCount - _changedFrame <= 1 || KitSmallWindow.TypingInField())
                return KitHotkeyField.AnyCapturing || Time.frameCount - _changedFrame <= 1;
            KitHotkey face = Face(m), advanced = Advanced(m);
            if (face.IsDown())
            {
                global::HSPE.Kit.Face.FaceWindow.Toggle();
                return true;
            }
            if (advanced.IsDown())
            {
                m.ToggleAdvancedModeForTarget();
                return true;
            }
            return false;
        }
    }
}
