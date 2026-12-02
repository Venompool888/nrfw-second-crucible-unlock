using UnityEngine;

namespace CrucibleUnlock;

public partial class ModMain
{
    private GUIContent _versionLabelContent;
    private GUIStyle _versionLabelStyle;
    private Vector2 _versionLabelSize;

    public override void OnGUI()
    {
        try
        {
            if (_versionLabelText == null || Event.current.type != EventType.Repaint) return;
            if (_versionLabelStyle == null)
            {
                var style = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 13,
                    padding = new RectOffset(6, 6, 3, 3),
                    wordWrap = false
                };
                style.normal.textColor = _versionLabelMixed ? new Color(1f, 0.35f, 0.35f) : Color.white;
                _versionLabelContent = new GUIContent(_versionLabelText);
                _versionLabelSize = style.CalcSize(_versionLabelContent);
                _versionLabelStyle = style;
            }

            var rect = new Rect(8, Screen.height - _versionLabelSize.y - 8, _versionLabelSize.x, _versionLabelSize.y);
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f,
                new Color(0f, 0f, 0f, 0.55f), 0f, 0f);
            GUI.Label(rect, _versionLabelContent, _versionLabelStyle);
        }
        catch { }
    }
}
