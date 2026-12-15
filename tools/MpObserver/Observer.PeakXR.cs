using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using BepInEx.Bootstrap;
using HarmonyLib;
using PeakXR.Core;
using Photon.Pun;
using UnityEngine;
using NVector3 = System.Numerics.Vector3;

namespace MpObserver;

/// <summary>
/// The modded-B mode (docs/testing.md, "Modded B"): when B runs PeakXR flat, the observer also records PeakXR's side
/// of the pose sync, read only. The handshake property both players carry, A's poses on both paths (event 151, and the
/// ride: the trailing item of A's character update, <see cref="RideProbe"/>) with PeakXR's verdict on each
/// (<see cref="AcceptProbe"/>: the <c>pose</c> block counts both paths, <c>pose151</c> the events alone), A's avatar head and hand bones in A's body frame (<see cref="MpPoseFrame"/>,
/// the frame A's checkpoints use), what B raises itself (<see cref="SendProbe"/>), mod errors (<see cref="ModLog"/>), and
/// whether XR, a stereo camera or PeakXR's VR session ever ran on B. PeakXR is reached by name and reflection only.
/// </summary>
internal sealed partial class Observer
{
    const string PeakXRGuid = "com.thephaseless.peakxr";
    const string HandshakeKey = "PeakXR";

    static readonly object Unset = new();

    readonly RateWindow rate151 = new(1.0);
    bool modded;
    bool acceptProbed;
    string peakxrVersion;
    PropertyInfo vrActive;
    PropertyInfo driverFresh;
    PropertyInfo driverPose;
    FieldInfo posePackHand;
    PropertyInfo driverLean;
    PropertyInfo traceHands;
    MethodInfo handTraceJson;
    bool vrEverActive;
    bool xrEverActive;
    bool stereoEver;
    object lastHsA = Unset;
    object lastHsB = Unset;

    void StartPeakXR()
    {
        modded = Chainloader.PluginInfos.TryGetValue(PeakXRGuid, out var info);
        if (!modded)
            return;
        peakxrVersion = info.Metadata.Version.ToString();
        var accept = AcceptProbe.Target();
        if (accept != null)
        {
            new Harmony(MyPluginInfo.PLUGIN_GUID).Patch(
                accept,
                postfix: new HarmonyMethod(typeof(AcceptProbe), nameof(AcceptProbe.Postfix))
            );
            acceptProbed = true;
        }
        vrActive = AccessTools
            .TypeByName("PeakXR.VR.VRSession")
            ?.GetProperty("Active", BindingFlags.Public | BindingFlags.Static);
        // Every plugin's Awake has run by now, so PeakXR's features are installed.
        Write(
            new JsonLine()
                .Str("type", "peakxr")
                .Num("t", Unix)
                .Str("version", peakxrVersion)
                .Str("runtime", Environment.GetEnvironmentVariable("PEAKXR_RUNTIME"))
                .Bool("acceptProbe", acceptProbed)
                .Raw("features", Features())
                .Raw("patches", PatchOwners())
        );
    }

    void OnPoseEvent(byte code)
    {
        if (code == 151)
            rate151.Add(Time.realtimeSinceStartupAsDouble);
    }

    /// <summary>Twice a second: XR and camera state on B, PeakXR's VR session, and the handshake values.</summary>
    void SampleFlat(Character remote)
    {
        xrEverActive |= UnityEngine.XR.XRSettings.isDeviceActive;
        var cam = Camera.main;
        stereoEver |= cam != null && cam.stereoEnabled;
        if (!modded)
            return;
        vrEverActive |= vrActive != null && vrActive.GetValue(null) is true;
        var owner = remote != null ? remote.refs.view.Owner : null;
        object a = owner?.CustomProperties?[HandshakeKey];
        object b = PhotonNetwork.LocalPlayer?.CustomProperties?[HandshakeKey];
        if (Equals(a, lastHsA) && Equals(b, lastHsB))
            return;
        lastHsA = a;
        lastHsB = b;
        Write(
            new JsonLine()
                .Str("type", "handshake")
                .Num("t", Unix)
                .Num("actor", owner != null ? owner.ActorNumber : -1)
                .Raw("a", Hs(a))
                .Raw("b", Hs(b))
        );
    }

    /// <summary>The bend PeakXR gives A's avatar on B (<c>AvatarPoseDriver.LeanDegrees</c>, internal): mp-check reads it
    /// over the windows A names for vr.306-glance-peer. A sample of 0.5 s misses a glance, so it has its own interval.</summary>
    void SampleLean(Character remote)
    {
        var driver = remote != null ? remote.GetComponent("AvatarPoseDriver") : null;
        if (driver == null)
            return;
        driverLean ??= driver
            .GetType()
            .GetProperty("LeanDegrees", BindingFlags.Instance | BindingFlags.NonPublic);
        if (driverLean?.GetValue(driver) is float deg)
            Write(new JsonLine().Str("type", "lean").Num("t", Unix).Num("deg", deg));
    }

    /// <summary>How long (s) a closed copy window keeps sampling: A's copy lags A by the pose delay and the request poll.</summary>
    const float CopyTail = 1f;

    /// <summary>The longest (s) one copy window samples when A never closes it.</summary>
    const float CopyCap = 30f;

    /// <summary>A stick input over this counts as a gait episode on A's copy (a run of non-zero <c>movementInput</c>).</summary>
    const float RunInput = 0.01f;

    static AccessTools.FieldRef<CharacterAnimations, int> idleField;
    static bool idleLooked;

    string copyStep;
    string copyWindow;
    float copyUntil;
    int copySamples;
    int copyRuns;
    Vector3 copyHip0;
    Vector3 copyHipLast;
    float copyMost;
    float copyPeakInput;
    float copyBendMax;

    /// <summary>The deepest A's copy's held item went into B's test prop in the window, metres; null when none was
    /// sampled (no prop, or no item held).</summary>
    float? copyPropMax;
    bool copyInRun;
    double runFrom;
    Vector3 runHip0;
    float runPeak;

    /// <summary>The idle index a character's animator plays with empty hands (CharacterAnimations.cs:27), resolved on
    /// first use: a game update that drops <c>_idle</c> leaves the idle unread (-1), not the observer dead.</summary>
    static int IdleIndex(CharacterAnimations a)
    {
        if (!idleLooked)
        {
            idleLooked = true;
            if (AccessTools.Field(typeof(CharacterAnimations), "_idle")?.FieldType == typeof(int))
                idleField = AccessTools.FieldRefAccess<CharacterAnimations, int>("_idle");
        }
        return a != null && idleField != null ? idleField(a) : -1;
    }

    /// <summary>A <see cref="MpRequest.CopyWindow"/> request: a named window opens (closing the one before), or with
    /// no name the open one samples on for <see cref="CopyTail"/> and closes.</summary>
    void CopyRequest(string step, string window)
    {
        if (window == null)
        {
            if (copyWindow != null)
                copyUntil = Mathf.Min(copyUntil, Now + CopyTail);
            return;
        }
        EndCopyWindow();
        copyStep = step;
        copyWindow = window;
        copyUntil = Now + CopyCap;
        copySamples = copyRuns = 0;
        copyMost = copyPeakInput = copyBendMax = 0f;
        copyPropMax = null;
        copyHip0 = copyHipLast = Vector3.zero;
        copyInRun = false;
    }

    /// <summary>
    /// B's copy sampler (design 7.2), every frame inside one of A's named windows: A's copy's hip (rigidbody), its
    /// synced <c>movementInput</c> (CharacterSyncer.cs:106) and look yaw, and on a modded B the target bend
    /// (<c>AvatarPoseDriver.LeanDegrees</c>), the physical torso-hip offset and the chest's and head bone's pitch (degrees,
    /// down positive). While B has a test prop (<see cref="MpRequest.TestProp"/>), the depth of A's copy's held item inside
    /// it (<c>propIn</c>, on either B). Runs of non-zero input are the copy's gait episodes, each a <c>copy-run</c> line
    /// with its hip travel; the window's end writes a <c>copy-window</c> summary. mp-check judges I7, I8, I14 and
    /// vr.509b-peer-prop from these.
    /// </summary>
    void SampleCopy(Character remote)
    {
        if (Now > copyUntil)
        {
            EndCopyWindow();
            return;
        }
        if (remote == null || remote.refs.hip == null || remote.refs.hip.Rig == null)
            return;
        var hip = remote.refs.hip.Rig.position;
        var input = remote.input.movementInput;
        if (copySamples == 0)
            copyHip0 = hip;
        copySamples++;
        copyHipLast = hip;
        copyMost = Mathf.Max(copyMost, Level(hip - copyHip0));
        copyPeakInput = Mathf.Max(copyPeakInput, input.magnitude);
        if (input.magnitude > RunInput)
        {
            if (!copyInRun)
            {
                copyInRun = true;
                runFrom = Unix;
                runHip0 = hip;
                runPeak = 0f;
            }
            runPeak = Mathf.Max(runPeak, input.magnitude);
        }
        else if (copyInRun)
            EndRun(hip);
        var j = new JsonLine()
            .Str("type", "copy")
            .Num("t", Unix)
            .Str("step", copyStep)
            .Str("w", copyWindow)
            .Vec("hip", hip.x, hip.y, hip.z)
            .Raw("in", "[" + F(input.x) + "," + F(input.y) + "]")
            .Num("yaw", remote.data.lookValues.x);
        var item = remote.data.currentItem;
        if (testProp != null && item != null)
        {
            // vr.509b: the depth of the item's centre inside the box from its nearest face, as A's InsideDepth (#295).
            var p = testProp.transform.InverseTransformPoint(item.Center());
            float depth =
                (0.5f - Mathf.Max(Mathf.Abs(p.x), Mathf.Max(Mathf.Abs(p.y), Mathf.Abs(p.z))))
                * MpRequest.TestPropEdge;
            j.Num("propIn", depth);
            copyPropMax = Mathf.Max(copyPropMax ?? depth, depth);
        }
        if (modded)
            CopyPeakXR(j, remote, hip);
        Buffer(j);
    }

    void CopyPeakXR(JsonLine j, Character remote, Vector3 hip)
    {
        var driver = remote.GetComponent("AvatarPoseDriver");
        if (driver != null)
        {
            driverLean ??= driver
                .GetType()
                .GetProperty("LeanDegrees", BindingFlags.Instance | BindingFlags.NonPublic);
            if (driverLean?.GetValue(driver) is float deg)
            {
                j.Num("bend", deg);
                copyBendMax = Mathf.Max(copyBendMax, deg);
            }
        }
        var parts = remote.refs.ragdoll != null ? remote.refs.ragdoll.partDict : null;
        if (
            parts != null
            && parts.TryGetValue(BodypartType.Torso, out var torso)
            && torso.Rig != null
        )
        {
            var o = torso.Rig.position - hip;
            j.Vec("torso", o.x, o.y, o.z).Num("chest", Pitch(torso.transform.forward));
        }
        if (remote.refs.head != null)
            j.Num("headPitch", Pitch(remote.refs.head.transform.forward));
        if (copyWindow == HandsWindow && driver != null)
            CopyHands(j, remote, driver);
    }

    /// <summary>The copy window A opens round a hands checkpoint (#145): every frame, each stage of the copy's hand
    /// targets (<c>AvatarPoseDriver.HandTraceJson</c>), its hand bones, all in world metres.</summary>
    const string HandsWindow = "hands";

    void CopyHands(JsonLine j, Character remote, Component driver)
    {
        traceHands ??= driver
            .GetType()
            .GetProperty("TraceHands", BindingFlags.Static | BindingFlags.NonPublic);
        handTraceJson ??= driver
            .GetType()
            .GetMethod("HandTraceJson", BindingFlags.Instance | BindingFlags.NonPublic);
        if (traceHands == null || handTraceJson == null)
            return;
        traceHands.SetValue(null, true);
        if (handTraceJson.Invoke(driver, null) is string trace)
            j.Raw("hands", trace);
        var parts = remote.refs.ragdoll != null ? remote.refs.ragdoll.partDict : null;
        if (
            parts != null
            && parts.TryGetValue(BodypartType.Hand_L, out var l)
            && parts.TryGetValue(BodypartType.Hand_R, out var r)
        )
            j.Vec("handL", l.transform.position.x, l.transform.position.y, l.transform.position.z)
                .Vec(
                    "handR",
                    r.transform.position.x,
                    r.transform.position.y,
                    r.transform.position.z
                );
    }

    void EndRun(Vector3 hip)
    {
        copyInRun = false;
        copyRuns++;
        Write(
            new JsonLine()
                .Str("type", "copy-run")
                .Num("t", Unix)
                .Str("step", copyStep)
                .Str("w", copyWindow)
                .Num("t0", runFrom)
                .Num("t1", Unix)
                .Num("travel", Level(hip - runHip0))
                .Num("peak", runPeak)
        );
    }

    /// <summary>Closes the open copy window, if any: a run still going ends here, then the window's summary.</summary>
    void EndCopyWindow()
    {
        if (copyWindow == null)
            return;
        if (copyInRun)
            EndRun(copyHipLast);
        var j = new JsonLine()
            .Str("type", "copy-window")
            .Num("t", Unix)
            .Str("step", copyStep)
            .Str("w", copyWindow)
            .Num("samples", copySamples)
            .Num("runs", copyRuns)
            .Num("travel", Level(copyHipLast - copyHip0))
            .Num("most", copyMost)
            .Num("peakInput", copyPeakInput);
        if (modded)
            j.Num("bendMax", copyBendMax);
        if (copyPropMax is { } propMax)
            j.Num("propInMax", propMax);
        Write(j);
        copyWindow = null;
        // The trace is turned on per frame by CopyHands: off again with every window's end.
        traceHands?.SetValue(null, false);
    }

    static float Level(Vector3 v) => new Vector2(v.x, v.z).magnitude;

    /// <summary>A direction's pitch below the horizon, degrees.</summary>
    static float Pitch(Vector3 forward) =>
        -Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f)) * Mathf.Rad2Deg;

    /// <summary>A's avatar on B: whether PeakXR drives it from A's poses, the pack hand B decoded from them
    /// (<c>AvatarPose.PackHand</c>, -1 unread), and its head and hand bones in A's frame (hip rigidbody, look yaw), the
    /// way A writes its own in a-checkpoints.jsonl.</summary>
    void PoseFields(JsonLine j, Character c)
    {
        if (!modded)
            return;
        var driver = c.GetComponent("AvatarPoseDriver");
        bool fresh = false;
        int packHand = -1;
        if (driver != null)
        {
            driverFresh ??= driver.GetType().GetProperty("HasFreshPose");
            fresh = driverFresh != null && driverFresh.GetValue(driver) is true;
            driverPose ??= driver.GetType().GetProperty("Pose");
            var pose = driverPose?.GetValue(driver);
            posePackHand ??= pose?.GetType().GetField("PackHand");
            if (pose != null && posePackHand?.GetValue(pose) is byte b)
                packHand = b;
        }
        j.Bool("vrDriven", fresh).Num("acc151", Result("Accepted")).Num("packHand", packHand);
        var rig = c.refs.hip != null ? c.refs.hip.Rig : null;
        var parts = c.refs.ragdoll != null ? c.refs.ragdoll.partDict : null;
        if (rig == null || parts == null)
            return;
        var root = N(rig.position);
        float yaw = c.data.lookValues.x;
        void Put(string key, BodypartType type)
        {
            if (!parts.TryGetValue(type, out var part) || part.Rig == null)
                return;
            var v = MpPoseFrame.ToFrame(N(part.Rig.position), root, yaw);
            j.Vec(key, v.X, v.Y, v.Z);
        }
        Put("boneHead", BodypartType.Head);
        Put("boneL", BodypartType.Hand_L);
        Put("boneR", BodypartType.Hand_R);
        // What Unity culls the drawn body by, in its own frame: an arm outside it vanishes at the edge of the view (#363).
        var skin = c.refs.mainRenderer;
        if (
            skin != null
            && skin.rootBone != null
            && parts.TryGetValue(BodypartType.Hand_L, out var handL)
            && parts.TryGetValue(BodypartType.Hand_R, out var handR)
        )
        {
            var box = skin.localBounds;
            bool Boxed(Bodypart hand) =>
                box.Contains(skin.rootBone.InverseTransformPoint(hand.transform.position));
            j.Bool("handsBoxed", Boxed(handL) && Boxed(handR))
                .Vec("cullHalf", box.extents.x, box.extents.y, box.extents.z);
        }
    }

    /// <summary>Summary fields for both modes; the PeakXR block only when it is loaded.</summary>
    void SummaryFlat(JsonLine j)
    {
        var sent = new JsonLine();
        foreach (var kv in SendProbe.Sent)
            sent.Num(kv.Key.ToString(CultureInfo.InvariantCulture), kv.Value);
        var log = ModLog.Instance;
        lock (log.FirstErrors)
        {
            j.Num("sent151", SendProbe.Sent.TryGetValue(151, out int n) ? n : 0)
                .Raw("sentEvents", sent.ToString())
                .Bool("xrEverActive", xrEverActive)
                .Bool("stereoEver", stereoEver)
                .Num("bepinexErrors", log.Errors)
                .Raw("firstBepinexErrors", Strings(log.FirstErrors))
                .Bool("peakxrLoaded", modded);
            if (!modded)
                return;
            var results = new JsonLine();
            foreach (var kv in AcceptProbe.Results)
                results.Num(kv.Key, kv.Value);
            var verdicts = results.ToString();
            var both = AcceptProbe.Window;
            j.Raw(
                "peakxr",
                new JsonLine()
                    .Str("version", peakxrVersion)
                    .Str("runtime", Environment.GetEnvironmentVariable("PEAKXR_RUNTIME"))
                    .Bool("vrEverActive", vrEverActive)
                    .Bool("acceptProbe", acceptProbed)
                    .Raw("features", Features())
                    .Raw("patches", PatchOwners())
                    .Num("warnings", log.PeakXRWarnings)
                    .Raw("firstWarnings", Strings(log.FirstWarnings))
                    .Raw(
                        "pose151",
                        new JsonLine()
                            .Num("received", rate151.Count)
                            .Num("peak1s", rate151.Peak)
                            .Num("busySeconds", rate151.BusySeconds)
                            .Num("meanBusy", rate151.MeanBusy)
                            .Raw("results", verdicts)
                            .ToString()
                    )
                    .Raw(
                        "pose",
                        new JsonLine()
                            .Num("received", both.Count)
                            .Num("peak1s", both.Peak)
                            .Num("busySeconds", both.BusySeconds)
                            .Num("meanBusy", both.MeanBusy)
                            .Raw("results", verdicts)
                            .ToString()
                    )
                    .ToString()
            );
        }
    }

    static int Result(string key) => AcceptProbe.Results.TryGetValue(key, out int n) ? n : 0;

    /// <summary>PeakXR's feature report (<c>FeatureManager.Features</c>, src/PeakXR/Framework/FeatureManager.cs).</summary>
    static string Features()
    {
        var list =
            AccessTools
                .TypeByName("PeakXR.Framework.FeatureManager")
                ?.GetProperty("Features", BindingFlags.Public | BindingFlags.Static)
                ?.GetValue(null) as IEnumerable;
        var sb = new StringBuilder("[");
        if (list != null)
        {
            foreach (var f in list)
            {
                var t = f.GetType();
                sb.Append(sb.Length > 1 ? "," : "")
                    .Append(
                        new JsonLine()
                            .Str("id", t.GetProperty("Id")?.GetValue(f) as string)
                            .Str("state", t.GetProperty("State")?.GetValue(f)?.ToString())
                            .Str("reason", t.GetProperty("FailureReason")?.GetValue(f) as string)
                    );
            }
        }
        return sb.Append(']').ToString();
    }

    /// <summary>Game methods PeakXR's features patch, counted per feature (Harmony id <c>com.thephaseless.peakxr.&lt;id&gt;</c>).</summary>
    static string PatchOwners()
    {
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var method in Harmony.GetAllPatchedMethods())
        {
            var info = Harmony.GetPatchInfo(method);
            if (info == null)
                continue;
            foreach (var owner in info.Owners)
            {
                if (!owner.StartsWith(PeakXRGuid, StringComparison.Ordinal))
                    continue;
                var id = owner.Substring(PeakXRGuid.Length).TrimStart('.');
                counts.TryGetValue(id, out int n);
                counts[id] = n + 1;
            }
        }
        var j = new JsonLine();
        foreach (var kv in counts)
            j.Num(kv.Key, kv.Value);
        return j.ToString();
    }

    static string Strings(List<string> items)
    {
        var sb = new StringBuilder("[");
        for (int i = 0; i < items.Count; i++)
            sb.Append(i > 0 ? "," : "").Append(new JsonLine().Str("e", items[i]));
        return sb.Append(']').ToString();
    }

    static string Hs(object value) =>
        value is int i ? i.ToString(CultureInfo.InvariantCulture) : "null";

    static NVector3 N(Vector3 v) => new(v.x, v.y, v.z);
}
