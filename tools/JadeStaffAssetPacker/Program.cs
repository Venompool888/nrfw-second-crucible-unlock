using NRFWJadeStaff;

// Offline external asset packer entry point (T-190).
// Converts locally supplied source models, textures, and animations into the runtime
// manifest.json + .jmesh + .jmotion package loaded by NRFWJadeStaff.dll.
// No third-party assets are committed to this repository.
if (args.Length == 0 || args[0] is "-h" or "--help")
{
    Console.WriteLine("JadeStaffAssetPacker (T-190 offline asset packager)");
    Console.WriteLine("  --validate <package-dir>   Validate manifest.json, .jmesh, and .jmotion files in an external package.");
    return 0;
}

if (args[0] == "--validate" && args.Length >= 2)
{
    string root = Path.GetFullPath(args[1]);
    string manifestPath = Path.Combine(root, JadeAssetPathResolver.ManifestFileName);
    if (!File.Exists(manifestPath))
    {
        Console.Error.WriteLine("Missing manifest.json in " + root);
        return 1;
    }

    JadeAssetManifest manifest = JadeAssetManifestIO.LoadFile(manifestPath);
    int meshesChecked = 0;
    int motionsChecked = 0;

    foreach (var kv in manifest.Skins)
    {
        JadeSkinManifest skin = kv.Value;
        _ = JadeMeshFormat.ReadFile(Path.Combine(root, skin.Staff.MeshPath));
        ++meshesChecked;
        _ = JadeMeshFormat.ReadFile(Path.Combine(root, skin.Glaive.MeshPath));
        ++meshesChecked;
    }

    foreach (var kv in manifest.Motions)
    {
        _ = JadeMotionFormat.ReadFile(Path.Combine(root, kv.Value.Path));
        ++motionsChecked;
    }

    Console.WriteLine($"VALID: skins={manifest.Skins.Count} meshes={meshesChecked} motions={motionsChecked}");
    return 0;
}

Console.Error.WriteLine("Unknown command. Pass --help for usage.");
return 2;
