using System;

namespace ThirdPerson
{
    public sealed class ThirdPersonHookSpec
    {
        public string Assembly { get; }
        public string Type { get; }
        public string Method { get; }
        public string ReturnType { get; }
        public string[] Parameters { get; }
        public bool IsStatic { get; }
        public string Prefix { get; }
        public string Postfix { get; }
        public string StateType { get; }

        public ThirdPersonHookSpec(
            string assembly,
            string type,
            string method,
            string returnType,
            string[] parameters,
            bool isStatic,
            string prefix = null,
            string postfix = null,
            string stateType = null)
        {
            Assembly = assembly;
            Type = type;
            Method = method;
            ReturnType = returnType;
            Parameters = parameters ?? Array.Empty<string>();
            IsStatic = isStatic;
            Prefix = prefix;
            Postfix = postfix;
            StateType = stateType;
        }
    }

    public sealed class ThirdPersonDependencySpec
    {
        public string Assembly { get; }
        public string Type { get; }
        public string Method { get; }
        public string ReturnType { get; }
        public string[] Parameters { get; }
        public bool IsStatic { get; }

        public ThirdPersonDependencySpec(
            string assembly,
            string type,
            string method,
            string returnType,
            string[] parameters,
            bool isStatic)
        {
            Assembly = assembly;
            Type = type;
            Method = method;
            ReturnType = returnType;
            Parameters = parameters ?? Array.Empty<string>();
            IsStatic = isStatic;
        }
    }

    public static class ThirdPersonHookPlan
    {
        private const string Forsaken = "Il2Cpp__forsaken";
        private const string UnityCore = "UnityEngine.CoreModule";
        private const string PlayerCamera = "Il2CppMoon.Forsaken.PlayerCamera";
        private const string FeatureToggle = "Il2CppMoon.Forsaken.ThirdPersonCameraFeatureToggle";
        private const string CameraConfig = "Il2CppMoon.Forsaken.ThirdPersonCameraConfig";
        private const string CameraMode = "Il2CppMoon.Forsaken.PlayerCameraMode";
        private const string ControllerView = "Il2CppMoon.Forsaken.PlayerControllerView";
        private const string PlayerMenu = "Il2Cpp.PlayerMenu";
        private const string Vector3 = "UnityEngine.Vector3";
        private const string LayerMask = "UnityEngine.LayerMask";

        public static readonly ThirdPersonHookSpec[] Hooks =
        {
            new ThirdPersonHookSpec(
                Forsaken,
                FeatureToggle,
                "get_IsEnabled",
                "System.Boolean",
                Array.Empty<string>(),
                isStatic: true,
                postfix: "AfterFeatureToggleIsEnabled"),
            new ThirdPersonHookSpec(
                Forsaken,
                PlayerCamera,
                "InitializeThirdPersonMode",
                "Void",
                Array.Empty<string>(),
                isStatic: false,
                prefix: "BeforeInitializeThirdPersonMode"),
            new ThirdPersonHookSpec(
                Forsaken,
                PlayerCamera,
                "OnEnterThirdPersonMode",
                "Void",
                new[] { "System.Boolean" },
                isStatic: false,
                prefix: "BeforeOnEnterThirdPersonMode"),
            new ThirdPersonHookSpec(
                Forsaken,
                PlayerCamera,
                "SetCameraMode",
                "Void",
                new[] { CameraMode },
                isStatic: false,
                prefix: "BeforeSetCameraMode",
                postfix: "AfterSetCameraMode",
                stateType: CameraMode),
            new ThirdPersonHookSpec(
                Forsaken,
                PlayerCamera,
                "CalculateDesiredThirdPersonTransform",
                "Void",
                new[] { Vector3 + "&", Vector3 + "&", "System.Single" },
                isStatic: false,
                postfix: "AfterCalculateDesiredThirdPersonTransform"),
            new ThirdPersonHookSpec(
                Forsaken,
                PlayerCamera,
                "OnExitThirdPerson",
                "Void",
                Array.Empty<string>(),
                isStatic: false,
                postfix: "AfterOnExitThirdPerson"),
        };

        public static readonly ThirdPersonDependencySpec[] Dependencies =
        {
            // PlayerCamera runtime reads & calls
            new ThirdPersonDependencySpec(Forsaken, PlayerCamera, "get_All", "Il2CppSystem.Collections.Generic.List`1<" + PlayerCamera + ">", Array.Empty<string>(), true),
            new ThirdPersonDependencySpec(Forsaken, PlayerCamera, "get_Mode", CameraMode, Array.Empty<string>(), false),
            new ThirdPersonDependencySpec(Forsaken, PlayerCamera, "get_IsLocalPlayerCamera", "System.Boolean", Array.Empty<string>(), false),
            new ThirdPersonDependencySpec(Forsaken, PlayerCamera, "get_Camera", "UnityEngine.Camera", Array.Empty<string>(), false),
            new ThirdPersonDependencySpec(Forsaken, PlayerCamera, "get_Target", "UnityEngine.Transform", Array.Empty<string>(), false),
            new ThirdPersonDependencySpec(Forsaken, PlayerCamera, "get_CinematicWeight", "System.Single", Array.Empty<string>(), false),
            new ThirdPersonDependencySpec(Forsaken, PlayerCamera, "get_m_playerControllerView", ControllerView, Array.Empty<string>(), false),
            new ThirdPersonDependencySpec(Forsaken, PlayerCamera, "get_ThirdPersonConfig", CameraConfig, Array.Empty<string>(), false),
            new ThirdPersonDependencySpec(Forsaken, PlayerCamera, "set_ThirdPersonConfig", "Void", new[] { CameraConfig }, false),
            new ThirdPersonDependencySpec(Forsaken, PlayerCamera, "IsTargetingEnemy", "System.Boolean", Array.Empty<string>(), false),
            new ThirdPersonDependencySpec(Forsaken, PlayerCamera, "ApplyCollisionConstraints", Vector3, new[] { Vector3, Vector3 }, false),

            // Menu / cutscene safety reads
            new ThirdPersonDependencySpec(Forsaken, ControllerView, "get_Menu", PlayerMenu, Array.Empty<string>(), false),
            new ThirdPersonDependencySpec(Forsaken, ControllerView, "get_OverlayBlockingInput", "System.Boolean", Array.Empty<string>(), false),
            new ThirdPersonDependencySpec(Forsaken, ControllerView, "get_m_localPlayerInCinematic", "System.Boolean", Array.Empty<string>(), false),
            new ThirdPersonDependencySpec(Forsaken, PlayerMenu, "get_IsOpen", "System.Boolean", Array.Empty<string>(), false),

            // ThirdPersonCameraConfig setters used during runtime instantiation & preference sync
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_EnableThirdPersonCamera", "Void", new[] { "System.Boolean" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_DefaultDistance", "Void", new[] { "System.Single" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_DefaultHeight", "Void", new[] { "System.Single" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_LookAtHeight", "Void", new[] { "System.Single" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_MinDistance", "Void", new[] { "System.Single" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_MaxDistance", "Void", new[] { "System.Single" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_MouseSensitivityX", "Void", new[] { "System.Single" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_MouseSensitivityY", "Void", new[] { "System.Single" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_GamepadSensitivityX", "Void", new[] { "System.Single" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_GamepadSensitivityY", "Void", new[] { "System.Single" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_MinPitch", "Void", new[] { "System.Single" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_MaxPitch", "Void", new[] { "System.Single" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_CollisionLayers", "Void", new[] { LayerMask }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_CollisionRadius", "Void", new[] { "System.Single" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_CollisionSmoothTime", "Void", new[] { "System.Single" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_CombatDistance", "Void", new[] { "System.Single" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_CombatHeight", "Void", new[] { "System.Single" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_CombatLookAtHeight", "Void", new[] { "System.Single" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_LockOnOffset", "Void", new[] { Vector3 }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_UseCustomFOV", "Void", new[] { "System.Boolean" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_ThirdPersonFOV", "Void", new[] { "System.Single" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_DisableDOF", "Void", new[] { "System.Boolean" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_DisableFaderGroups", "Void", new[] { "System.Boolean" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_DisableCurvedWorld", "Void", new[] { "System.Boolean" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_LockOnLookBlendSpeed", "Void", new[] { "System.Single" }, false),
            new ThirdPersonDependencySpec(Forsaken, CameraConfig, "set_LockOnBlendDuration", "Void", new[] { "System.Single" }, false),

            // UnityEngine.CoreModule APIs
            new ThirdPersonDependencySpec(UnityCore, "UnityEngine.ScriptableObject", "CreateInstance", "!!0", Array.Empty<string>(), true),
            new ThirdPersonDependencySpec(UnityCore, "UnityEngine.Resources", "FindObjectsOfTypeAll", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase`1<!!0>", Array.Empty<string>(), true),
            new ThirdPersonDependencySpec(UnityCore, "UnityEngine.LayerMask", "NameToLayer", "System.Int32", new[] { "System.String" }, true),
            new ThirdPersonDependencySpec(UnityCore, "UnityEngine.Application", "get_isFocused", "System.Boolean", Array.Empty<string>(), true),
            new ThirdPersonDependencySpec(UnityCore, "UnityEngine.Behaviour", "get_isActiveAndEnabled", "System.Boolean", Array.Empty<string>(), false),
            new ThirdPersonDependencySpec(UnityCore, "UnityEngine.Transform", "get_position", Vector3, Array.Empty<string>(), false),
        };
    }
}
