using System;
using Il2CppMoon.Forsaken;
using UnityEngine;

namespace Nrfw;

internal static class OwnedItemName
{
    internal static LocalizedMessage Clone(LocalizedMessage template, string id, string zh, string en, Action<LocalizedMessage> own)
    {
        if (template == null) return null;
        var msg = UnityEngine.Object.Instantiate(template);
        if (msg == null) throw new InvalidOperationException("LocalizedMessage clone failed");
        own(msg);
        msg.hideFlags = HideFlags.DontSave;
        msg.Id = id;
        msg.English = en;
        msg.SimplifiedChinese = zh;
        msg.TraditionalChinese = zh;
        msg.French = en;
        msg.Italian = en;
        msg.German = en;
        msg.Spanish = en;
        msg.BrazilianPortuguese = en;
        msg.Korean = en;
        msg.Russian = en;
        msg.Japanese = en;
        msg.Polish = en;
        return msg;
    }
}
