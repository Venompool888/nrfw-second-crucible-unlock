using System;
using Il2CppMoon.Forsaken;
using Nrfw;

namespace UnityEngine
{
    internal enum HideFlags { DontSave }
    internal class Object
    {
        public static LocalizedMessage Instantiate(LocalizedMessage template) => new() { FailAt = template.FailAt };
    }
}
namespace Il2CppMoon.Forsaken
{
    internal class LocalizedMessage
    {
        internal string FailAt;
        internal UnityEngine.HideFlags hideFlags { set => Set(nameof(hideFlags)); }
        internal string Id, English, SimplifiedChinese, TraditionalChinese, French, Italian, German, Spanish, BrazilianPortuguese, Korean, Russian, Japanese;
        internal string Polish { set => Set(nameof(Polish)); }
        private void Set(string field) { if (FailAt == field) throw new InvalidOperationException(field); }
    }
}
internal static class OwnedNameRegression
{
    internal static void Run(Action<bool,string> check)
    {
        foreach (string field in new[] { "hideFlags", "Polish", null })
        {
            var template = new LocalizedMessage { FailAt = field };
            LocalizedMessage owned = null, result = null;
            int registrations = 0;
            try { result = OwnedItemName.Clone(template, "id", "zh", "en", m => { owned = m; registrations++; }); }
            catch (InvalidOperationException e) when (e.Message == field) { }
            check(registrations == 1 && owned != null && owned != template && template.Id == null &&
                (field == null ? result == owned && owned.SimplifiedChinese == "zh" : result == null),
                "clone handed to cleanup exactly once, setter=" + (field ?? "success"));
        }
    }
}
