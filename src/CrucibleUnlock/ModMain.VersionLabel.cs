using System;

namespace CrucibleUnlock;

public partial class ModMain
{
    private string _versionLabelCachedText;
    private bool _versionLabelCachedMixed;
    private bool _versionLabelFailed;

    private void UpdateVersionLabel()
    {
        var text = _versionLabelText;
        var mixed = _versionLabelMixed;
        if (_versionLabelFailed || text == null || (text == _versionLabelCachedText && mixed == _versionLabelCachedMixed)) return;

        bool first = _versionLabelCachedText == null;
        string step = "canvas";
        try
        {
            if (first) CreateVersionLabel(ref step);
            step = "text.update";
            ApplyVersionLabel(text, mixed);
            _versionLabelCachedText = text;
            _versionLabelCachedMixed = mixed;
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
