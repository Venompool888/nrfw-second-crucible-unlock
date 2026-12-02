using System;
using UnityEngine;

namespace CrucibleUnlock;

public partial class ModMain
{
    private GUIContent _versionLabelContent;
    private GUIStyle _versionLabelStyle;
    private Vector2 _versionLabelSize;
    private string _versionLabelCachedText;
    private bool _versionLabelCachedMixed;
    private bool _versionLabelShown;
    private bool _versionLabelGuiWarningLogged;

    public override void OnGUI()
    {
        try
        {
            var text = _versionLabelText;
            if (text == null) return;

            // Only set GUIStyle members whose Il2CppInterop wrappers are real:
            // set_wordWrap, set_clipping, set_fontStyle, set_fixedWidth/Height
            // and GUIStyleState.get_textColor are unstripping stubs that throw
            // NotSupportedException (verify-third-trial `third-trial-hooks`).
            // Wrapping needs no override: CalcSize measures the unwrapped
            // single line and the label rect is exactly that wide.
            _versionLabelStyle ??= new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                padding = new RectOffset(6, 6, 3, 3)
            };
            _versionLabelContent ??= new GUIContent();
            if (Event.current.type != EventType.Repaint) return;

            var mixed = _versionLabelMixed;
            if (_versionLabelCachedText != text || _versionLabelCachedMixed != mixed)
            {
                _versionLabelContent.text = text;
                _versionLabelStyle.normal.textColor = mixed ? new Color(1f, 0.35f, 0.35f) : Color.white;
                _versionLabelSize = _versionLabelStyle.CalcSize(_versionLabelContent);
                _versionLabelCachedText = text;
                _versionLabelCachedMixed = mixed;
            }

            var rect = new Rect(8, Screen.height - _versionLabelSize.y - 8, _versionLabelSize.x, _versionLabelSize.y);
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f,
                new Color(0f, 0f, 0f, 0.55f), 0f, 0f);
            GUI.Label(rect, _versionLabelContent, _versionLabelStyle);
            if (!_versionLabelShown)
            {
                _versionLabelShown = true;
                LoggerInstance.Msg($"[version-label] shown text={text}");
            }
        }
        catch (Exception ex)
        {
            if (_versionLabelGuiWarningLogged) return;
            _versionLabelGuiWarningLogged = true;
            LoggerInstance.Warning($"[version-label] OnGUI failed: {ex.GetType().Name}");
        }
    }
}
