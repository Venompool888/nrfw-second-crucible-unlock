using System;

namespace CrucibleUnlock;

public partial class ModMain
{
    private string _versionLabelCachedText;
    private bool _versionLabelCachedRed;
    private bool _versionLabelFailed;

    private void UpdateVersionLabel()
    {
        var text = _versionLabelText;
        var red = _versionLabelRed;
        if (_versionLabelFailed || text == null || (text == _versionLabelCachedText && red == _versionLabelCachedRed)) return;

        bool first = _versionLabelCachedText == null;
        string step = "canvas";
        try
        {
            if (first) CreateVersionLabel(ref step);
            step = "text.update";
            ApplyVersionLabel(text, red);
            _versionLabelCachedText = text;
            _versionLabelCachedRed = red;
            if (first) LoggerInstance.Msg($"[version-label] shown text={text}");
        }
        catch (Exception ex)
        {
            _versionLabelFailed = true;
            var cause = ex.GetBaseException();
            LoggerInstance.Warning($"[version-label] failed step={step}: {cause.GetType().Name}: {cause.Message}");
            DestroyVersionLabel();
        }
    }
}
