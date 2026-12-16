using System.Reflection;
using System.Runtime.InteropServices;
using System.Numerics;
using System.Text.Json;
using TieShanKao;
using Il2CppMoon.Forsaken;
using UnityEngine;

static void Test(bool ok, string label) { if (!ok) throw new Exception(label); }

static string FindRepoRoot()
{
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        if (Directory.Exists(Path.Combine(dir.FullName, "src", "TieShanKao"))) return dir.FullName;
    return Environment.CurrentDirectory;
}

string repoRoot = FindRepoRoot();

// Optionally check the source export retained locally by the animator.
using var export = args.Length == 0 ? null : JsonDocument.Parse(File.ReadAllBytes(args[0]));
var source = export?.RootElement;
var rows = source?.GetProperty("clip").GetProperty("tracks").EnumerateArray().ToDictionary(t => t.GetProperty("name").GetString()!, t => t.GetProperty("values").EnumerateArray().Select(x => x.GetSingle()).ToArray());
var path = Path.Combine(repoRoot, "src", "CrucibleUnlock", "bin", "Release", "CrucibleUnlock.dll");
var artifact = Assembly.LoadFile(path);
var expectedAssets = new[] { "ball.png", "ball1.wav", "ball2.wav", "ball3.wav", "ball4.wav", "cues.json", "dance.bin", "icon.png" };
var actualAssets = artifact.GetManifestResourceNames().ToHashSet(StringComparer.Ordinal);
Test(expectedAssets.All(actualAssets.Contains), "assets");

var clip = new Motion(artifact.GetManifestResourceStream("dance.bin")!);
var pose = new Quaternion[clip.Bones.Length];
float worst = 0;
for (int i = 0; i <= 900; i++)
{
    var t = i / 75f;
    bool active = clip.Sample(t, pose, out var root, out var center, out var spin);
    Test(active == (i < 668), "visibility at " + i);
    void TestQuaternion(string name, Quaternion q)
    {
        if (rows == null)
        {
            var expected = name == "Basketball" ? clip.Spins[i] :
                clip.Rotations[i * clip.Bones.Length + Array.IndexOf(clip.Bones, name)];
            Test(1 - Math.Abs(Quaternion.Dot(q, expected)) < .000001f, "rotation sample at " + i);
            return;
        }
        var p = rows[name + ".quaternion"];
        var k = i * 4;
        float diff = 1 - Math.Abs(Quaternion.Dot(q, new(p[k], -p[k + 1], -p[k + 2], p[k + 3])));
        Test(diff < .000001f, "rotation at " + i);
    }
    void TestPosition(string name, Vector3 v)
    {
        if (rows == null)
        {
            var expected = name == "Basketball" ? clip.Centers[i] : clip.Hips[i];
            var error = Vector3.Distance(expected, v);
            worst = Math.Max(worst, error);
            Test(error < .0001f, "position sample at " + i);
            return;
        }
        var p = rows[name + ".position"]; int k = i * 3;
        var err = Vector3.Distance(new(-p[k], p[k + 1], p[k + 2]), v);
        worst = Math.Max(worst, err);
        Test(err < .0001f, "position at " + i);
    }
    TestPosition(clip.Bones[0], root); TestPosition("Basketball", center);
    TestQuaternion("Basketball", spin);
    for (int j = 0; j < pose.Length; j++) TestQuaternion(clip.Bones[j], pose[j]);
}
Test(clip.Hips.Max(p => p.Y) - clip.Hips.Min(p => p.Y) > .1f, "hip movement");
Test(clip.Centers.Max(p => p.Y) - clip.Centers.Min(p => p.Y) > .4f, "ball movement");
var shoulder = Array.IndexOf(clip.Bones, "shoulderR1_base1_JNT");
Test(shoulder >= 0 && Enumerable.Range(668, 233).Any(i =>
    Math.Abs(Quaternion.Dot(clip.Rotations[668 * 21 + shoulder], clip.Rotations[i * 21 + shoulder])) < .995f), "right shoulder movement");
Console.WriteLine(rows == null ? "Comparing against embedded keys." : "Comparing against original studio export.");
Console.WriteLine($"PASS 901 keys, 21 rotation tracks, hip and ball, max deviation {worst} m.");

// Audio timeline, embedded ball samples, Win32 struct sizes, CueMixer & mix parity tests.
Test(Marshal.SizeOf<WinMmAudioOut.WAVEFORMATEX>() == 18, "WAVEFORMATEX size");
if (IntPtr.Size == 8)
{
    Test(Marshal.SizeOf<WinMmAudioOut.WAVEHDR>() == 48, "WAVEHDR x64 size");
    Test(Marshal.OffsetOf<WinMmAudioOut.WAVEHDR>(nameof(WinMmAudioOut.WAVEHDR.dwFlags)).ToInt32() == 24, "WAVEHDR dwFlags x64 offset");
}

var logs = new List<string>();
var ballOnlyBank = SoundBank.Load(name => artifact.GetManifestResourceStream(name), null, logs.Add);
Test(ballOnlyBank.Timeline.DurationSeconds == 12.0, "timeline duration");
Test(ballOnlyBank.Timeline.SampleRate == 48000, "timeline sample rate");
Test(ballOnlyBank.Timeline.Events.Length == 28, "28 total cues");
Test(ballOnlyBank.Timeline.BallEventCount == 10, "10 ball bounces");
Test(ballOnlyBank.Timeline.VoiceEventCount == 18, "16 efforts + 2 breaths");
Test(ballOnlyBank.EmbeddedBallCount == 4, "4 embedded ball WAVs");
Test(ballOnlyBank.LocalVoiceCount == 0, "no local voice without dir");
Test(ballOnlyBank.ReadyCueCount == 10, "10 ball cues ready without local voice");
for (int b = 1; b <= 4; b++)
{
    var s = ballOnlyBank.Samples["ball" + b];
    Test(s.Length > 10000 && s.Max(Math.Abs) > 0.1f, $"ball{b} sample non-empty");
}
var hitFrames = ballOnlyBank.Timeline.Events
    .Where(e => e.Sample.StartsWith("hitClosed", StringComparison.Ordinal))
    .Select(e => e.MotionFrame).ToArray();
Test(hitFrames.SequenceEqual(new[] { 693, 721, 747, 780 }), "4 right-shoulder hit frames");
Test(ballOnlyBank.Timeline.Events.Count(e => e.Sample is "inhale" or "exhale") == 2, "2 breath cues");

var mixer = new CueMixer(ballOnlyBank);
mixer.Start(1.0f);
var block = new short[640 * 2];
for (int i = 0; i < 900; i++)
{
    mixer.AdvanceTo(i / 75f, (i + 1) / 75f);
    mixer.RenderStereoPcm16(block, 640);
}
Test(mixer.TriggeredCount == 10, "10 ball cues triggered in ball-only mode");

// Pause & immediate Stop + restart from zero.
mixer.Start(1.0f);
mixer.AdvanceTo(0f, 0.45f); // triggers ball1 at 0.4133s
Test(mixer.TriggeredCount == 1, "ball1 triggered before pause");
mixer.SetPaused(true);
mixer.AdvanceTo(0.45f, 1.05f); // would cross ball2/light if unpaused
Test(mixer.TriggeredCount == 1, "paused AdvanceTo does not trigger");
mixer.RenderStereoPcm16(block, 640);
Test(block.All(x => x == 0), "paused Render outputs silence");
mixer.SetPaused(false);
mixer.AdvanceTo(0.45f, 0.98f);
mixer.AdvanceTo(0.98f, 1.00f);
Test(mixer.TriggeredCount == 2, "resumed AdvanceTo catches ball2");
mixer.RenderStereoPcm16(block, 640);
Test(block.Any(x => x != 0), "resumed Render produces audio");
mixer.Stop();
mixer.RenderStereoPcm16(block, 640);
Test(block.All(x => x == 0), "Stop immediately zeroes output");
mixer.Start(1.0f);
mixer.AdvanceTo(0f, 0.45f);
Test(mixer.TriggeredCount == 1, "restart replays from zero");
mixer.Start(float.NaN);
mixer.AdvanceTo(0f, 0.45f);
mixer.RenderStereoPcm16(block, 640);
mixer.RenderStereoPcm16(block, 640);
Test(block.Any(x => x != 0), "NaN volume falls back cleanly");

// Optional local parity check against .tmp/T-172/audio-v2/mix.wav when present.
string localAudioV2 = Path.Combine(repoRoot, ".tmp", "T-172", "audio-v2");
if (Directory.Exists(Path.Combine(localAudioV2, "samples")) && File.Exists(Path.Combine(localAudioV2, "mix.wav")))
{
    var fullBank = SoundBank.Load(name => artifact.GetManifestResourceStream(name), localAudioV2, logs.Add);
    Test(fullBank.EmbeddedBallCount == 4 && fullBank.LocalVoiceCount == 17 && fullBank.ReadyCueCount == 28, "all 28 cues loaded");
    var fullMixer = new CueMixer(fullBank);
    fullMixer.Start(1.0f);
    var rendered = new short[576000 * 2];
    var stepBuf = new short[640 * 2];
    for (int i = 0; i < 900; i++)
    {
        fullMixer.AdvanceTo(i / 75f, (i + 1) / 75f);
        fullMixer.RenderStereoPcm16(stepBuf, 640);
        Array.Copy(stepBuf, 0, rendered, i * 640 * 2, 640 * 2);
    }
    Test(fullMixer.TriggeredCount == 28, "all 28 cues triggered");

    byte[] refBytes = File.ReadAllBytes(Path.Combine(localAudioV2, "mix.wav"));
    Test(refBytes.Length == 44 + 576000 * 4, "reference mix.wav byte length");
    var refSamples = new short[576000 * 2];
    Buffer.BlockCopy(refBytes, 44, refSamples, 0, refSamples.Length * 2);

    double dot = 0, normA = 0, normB = 0, sqErr = 0;
    for (int i = 0; i < refSamples.Length; i++)
    {
        double a = rendered[i] / 32768.0;
        double b = refSamples[i] / 32768.0;
        dot += a * b;
        normA += a * a;
        normB += b * b;
        double d = a - b;
        sqErr += d * d;
    }
    double corr = dot / Math.Sqrt(normA * normB);
    double rmsDiff = Math.Sqrt(sqErr / refSamples.Length);
    Console.WriteLine($"PASS audio 28/28 cues, mix parity correlation={corr:F5}, rmsDiff={rmsDiff:F5}.");
    Test(corr > 0.99 && rmsDiff < 0.02, $"mix parity out of tolerance (corr={corr:F5}, rmsDiff={rmsDiff:F5})");
}
else
{
    Console.WriteLine("PASS audio 10/10 ball cues, pause/stop/restart, WAV/PInvoke struct checks (local voice kit absent).");
}

var owner = new TieMod(); var wheel = new Wheel(owner); wheel.Install();
var view = new GestureScreen(); var page = view.CurrentPage;
var slot = page.Up; var old = slot.icon.sprite; view.EmptyGestureIcon = old;
var sFlags = BindingFlags.Static | BindingFlags.NonPublic;
object? Fire(string hook, params object[] args) => typeof(Wheel).GetMethod(hook, sFlags)!.Invoke(null, args);
void Update() => Fire("Refresh", view);
view.m_selectedSlot = slot;
Update(); Test(slot.icon.sprite == owner.Icon && view.GestureName.text == "铁山靠", "highlight");
Test((bool)Fire("Confirm", view)! == false && owner.count == 1 && view.closed && slot.icon.sprite == old, "confirm and restore");
slot.Gesture = new object(); page.UpRight.icon.sprite = null;
Update(); Test(slot.icon.sprite == old && page.UpRight.icon.sprite == owner.Icon, "skip equipped");
Test((bool)Fire("Press", view, slot)! == true && owner.count == 1, "pass through");
Fire("Hide", view);
Test(page.UpRight.icon.sprite == null, "hide cleanup");
page.Right.Callout = new object(); Update(); Test(page.UpRight.icon.sprite == null, "skip callout page");
page.Right.Callout = null; view.GestureSwapScreen.IsVisible = true; Update(); Test(page.UpRight.icon.sprite == null, "swap guard");
view.GestureSwapScreen.IsVisible = false; Update();
page.UpRight.Gesture = new object(); page.UpRight.icon.sprite = new Sprite();
var newIcon = page.UpRight.icon.sprite;
Test((bool)Fire("Press", view, page.UpRight)! == true, "other gesture installed while open");
Update(); Test(page.UpRight.icon.sprite == newIcon, "preserve new sprite");
foreach (var item in new[] { page.Up, page.Down, page.Left, page.Right, page.UpLeft, page.UpRight, page.DownLeft, page.DownRight }) { item.Gesture = new object(); item.icon.sprite = new Sprite(); }
Update(); Test((bool)Fire("Confirm", view)! == true, "full page");
wheel.Shutdown(); Console.WriteLine("PASS simulated slot, selection, original, replacement, callout, full wheel.");
namespace TieShanKao
{
    public class TieMod
    {
        public readonly Sprite Icon = new(); public int count; public void Request(object? hero) => count++;
        public TieMod LoggerInstance => this; public void Warning(string text) => throw new Exception(text);
    }
}
namespace HarmonyLib
{
    public class Harmony { public Harmony(string id) { } public void Patch(MethodInfo m, HarmonyMethod? prefix = null, HarmonyMethod? postfix = null) { } public void UnpatchSelf() { } }
    public class HarmonyMethod { public HarmonyMethod(Type t, string n) { } }
}
namespace UnityEngine
{
    public class Sprite { }
    public struct Color { public static Color white => new(); }
    public static class Time { public static int frameCount => 10; }
    public class GameObject { public bool activeSelf = true; public bool activeInHierarchy => activeSelf; public void SetActive(bool a) => activeSelf = a; }
}
namespace UnityEngine.UI
{
    public class Image { public GameObject gameObject = new(); public Sprite? sprite = new(); public Color color = new(); public bool enabled = true; }
}
namespace Il2CppMoon.Forsaken
{
    public class GestureSlot { public UnityEngine.UI.Image icon = new(); public object? Gesture, Callout; public GameObject gameObject = new(); }
    public class GesturePage { public GestureSlot Up = new(), Down = new(), Left = new(), Right = new(), UpRight = new(), UpLeft = new(), DownRight = new(), DownLeft = new(); }
    public class GestureScreen
    {
        public GesturePage CurrentPage = new(); public GestureSlot? m_selectedSlot; public bool closed = false, IsVisible = true, isActiveAndEnabled = true; public Sprite? EmptyGestureIcon;
        public class Caption { public string text = ""; }
        public Caption GestureName = new(); public class Swap { public bool IsVisible = false; }
        public Swap GestureSwapScreen = new();
        public GestureScreen Context => this; public object HeroView => this; public void RequestBackClose() => closed = true;
        public void Hide() { }
        public void OnUpdateActiveScreen(float t) { }
        public void OnSlotPressed(GestureSlot s) { }
        public void ConfirmSelectedGesture() { }
    }
}
