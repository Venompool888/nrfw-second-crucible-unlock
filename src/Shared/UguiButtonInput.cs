using System;
using UnityEngine.UI;

namespace Nrfw.Ui;

internal static class UguiButtonInput
{
    internal static Action<Exception> OnError;

    internal static void Bind(Button button, Action click)
    {
        button.navigation = new Navigation { mode = Navigation.Mode.Automatic };
        if (click == null) return;
        button.onClick.AddListener((Action)(() =>
        {
            try { click(); }
            catch (Exception ex) when (OnError != null) { OnError(ex); }
        }));
    }
}
