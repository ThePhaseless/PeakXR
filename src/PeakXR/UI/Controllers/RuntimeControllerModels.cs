using System;
using System.Numerics;
using PeakXR.Core;
#if PEAKXR_OPENXR
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using PeakXR.XR;
using PeakXR.XRInput;
using UnityEngine.XR;
#endif

namespace PeakXR.UI.Controllers;

/// <summary>One hand's controller as the OpenXR runtime gave it, ready to draw.</summary>
internal sealed class RuntimeController
{
    /// <summary>A decoded image, first row on top; <see cref="Rgba"/> is null for one no material uses.</summary>
    internal struct Image
    {
        public byte[] Rgba;
        public int Width;
        public int Height;
    }

    /// <summary>"runtime/left/session.id.asset": the very model, for logs and <see cref="ControllerGhosts.TryState"/>.
    /// </summary>
    public string Key;
    public ControllerGhostModel Model;

    /// <summary>The hand's own model it was built with, which fills in what it does not name.</summary>
    public ControllerGhostModel StandIn;
    public RuntimeNodes Nodes;
    public GlbMaterial[] Materials;

    /// <summary>By <see cref="GlbMaterial.Image"/>; null once uploaded.</summary>
    public Image[] Images;

    /// <summary>The nearest moving node above each moving node, or -1.</summary>
    public int[] Above;

    /// <summary>Each moving node's own flag.</summary>
    public bool[] On;

#if PEAKXR_OPENXR
    public RenderModelFeature.Found Found;
    public RenderModelFeature.NodeState[] States;
#endif

    /// <summary>Whether moving node <paramref name="i"/> shows: a hidden node hides all under it.</summary>
    public bool Visible(int i)
    {
        for (; i >= 0; i = Above[i])
            if (!On[i])
                return false;
        return true;
    }
}

/// <summary>
/// The model of the controller in each hand, from the OpenXR runtime itself (<see cref="RenderModelFeature"/>) and never
/// stored: Core <see cref="RuntimeModelSlot"/> says when to ask, keep and drop, and a worker loads and decodes, which
/// takes longer than a frame. All but <see cref="Run"/> is for the main thread, and handles are released only there: a
/// worker's release could meet the end of the session.
/// </summary>
internal static class RuntimeControllerModels
{
#if PEAKXR_OPENXR
    /// <summary>A headset pixel covers more than a texel of this at arm's length, and it takes a quarter of the memory of
    /// SteamVR's 2048.</summary>
    private const int TextureSize = 1024;

    /// <summary>One load: what was asked, then what came of it, which counts once <see cref="Done"/> is set.</summary>
    private sealed class Job
    {
        public bool Left;
        public RenderModelFeature Feature;
        public ulong Grip;
        public RuntimeModelKey Shown;
        public RuntimeModelKey Refused;
        public int Changes;
        public ControllerGhostModel StandIn;

        public RenderModelFeature.Search Answer;
        public RenderModelFeature.Found Found;
        public RuntimeController Controller;
        public Exception Error;
        public long Milliseconds;
        public volatile bool Done;
    }

    private sealed class Hand
    {
        public readonly bool Left;
        public readonly string Side;
        public readonly RuntimeModelSlot Slot = new();

        /// <summary>The model of <see cref="RuntimeModelSlot.Shown"/>, or null.</summary>
        public RuntimeController Shown;

        /// <summary>The load under way, or null.</summary>
        public Job Job;

        /// <summary>Why there is no model, as last logged.</summary>
        public string Why;

        /// <summary>The model without a control that was last logged.</summary>
        public RuntimeModelKey Bare;

        public Hand(bool left)
        {
            Left = left;
            Side = left ? "left" : "right";
        }
    }

    private static readonly Hand LeftHand = new(true);
    private static readonly Hand RightHand = new(false);
    private static readonly List<InputDevice> Devices = new();

    /// <summary>The hand's model, or null while there is none; a new one is another object. Call it only while the model
    /// is wanted: it is what makes the runtime load one.</summary>
    /// <param name="left">The hand.</param>
    /// <param name="standIn">The hand's own model, final for this controller; may be null.</param>
    public static RuntimeController Get(bool left, ControllerGhostModel standIn)
    {
        var hand = left ? LeftHand : RightHand;
        var slot = hand.Slot;
        var feature = RenderModelFeature.Current;
        int session = RenderModelFeature.Session;
        float now = UnityEngine.Time.unscaledTime;

        if (hand.Job is { Done: true } job)
        {
            hand.Job = null;
            Take(hand, job, session);
        }
        if (slot.Ended(session))
            // Its handle died with the session, so nothing is released.
            Forget(hand, "its session ended");
        if (hand.Shown != null && !ReferenceEquals(hand.Shown.StandIn, standIn))
            Drop(hand, "the controller changed");
        if (
            slot.CheckHolder(now)
            && !(feature != null && feature.Holds(hand.Shown.Found, hand.Left))
        )
            Drop(hand, "it is not in this hand any more");

        // Read once: the runtime can report a change at any moment, and the job must carry the count it was asked under.
        int changes = RenderModelFeature.Changes;
        if (hand.Job == null && feature != null && slot.Wants(session, changes, now))
        {
            ulong grip = feature.GripAction(Device(left));
            // 0: Unity has no action for the device yet.
            if (grip != 0)
            {
                slot.Asked(changes, now);
                hand.Job = new Job
                {
                    Left = left,
                    Feature = feature,
                    Grip = grip,
                    Shown = slot.Shown,
                    Refused = slot.Refused,
                    Changes = changes,
                    StandIn = standIn,
                };
                ThreadPool.QueueUserWorkItem(Run, hand.Job);
            }
        }
        return hand.Shown;
    }

    /// <summary>Reads how the shown model's nodes stand now, each frame it is drawn. False when the runtime will not say:
    /// the model is dropped then, since it would freeze.</summary>
    public static bool Refresh(bool left)
    {
        var hand = left ? LeftHand : RightHand;
        var shown = hand.Shown;
        if (shown == null)
            return false;
        var feature = RenderModelFeature.Current;
        if (feature == null || !feature.ReadStates(shown.Found, shown.States))
        {
            Drop(hand, "its state cannot be read");
            hand.Slot.Refuse(shown.Found.Key, RenderModelFeature.Changes);
            return false;
        }
        for (int i = 0; i < shown.States.Length; i++)
        {
            shown.Nodes.Set(i, shown.States[i].Position, shown.States[i].Rotation);
            shown.On[i] = shown.States[i].Visible;
        }
        return true;
    }

    /// <summary>Puts a finished load to use.</summary>
    private static void Take(Hand hand, Job job, int session)
    {
        if (job.Error != null)
        {
            Release(job.Found);
            if (hand.Shown != null)
                Drop(hand, "another one could not be loaded");
            hand.Slot.Refuse(job.Found.Key, job.Changes);
            LogError(hand, job);
            return;
        }
        switch (job.Answer)
        {
            // An old session's is discarded: its handle is gone already.
            case RenderModelFeature.Search.Found when hand.Slot.Arrived(job.Found.Key, session):
                if (hand.Shown != null)
                    Release(hand.Shown.Found);
                hand.Shown = job.Controller;
                hand.Why = null;
                var sizes = job
                    .Controller.Images.Where(i => i.Rgba != null)
                    .Select(i => $"{i.Width}x{i.Height}");
                Plugin.Log.LogInfo(
                    $"[ui.controllers] {hand.Side}: controller model from the runtime, {job.Found.Why}, {job.Found.Nodes.Length} nodes, images {string.Join(" ", sizes)}, in {job.Milliseconds} ms"
                );
                break;
            case RenderModelFeature.Search.None:
                if (hand.Shown != null)
                    Drop(hand, job.Found.Why);
                else if (!string.Equals(job.Found.Why, hand.Why, StringComparison.Ordinal))
                    Plugin.Log.LogInfo(
                        $"[ui.controllers] {hand.Side}: no controller model from the runtime: {job.Found.Why}"
                    );
                hand.Why = job.Found.Why;
                break;
        }
    }

    private static void LogError(Hand hand, Job job)
    {
        // Normal for a bare hand: SteamVR gives it a model without buttons.
        if (
            job.Error is FormatException
            && string.Equals(
                job.Error.Message,
                ControllerGhostModel.NoControl,
                StringComparison.Ordinal
            )
        )
        {
            if (hand.Bare != job.Found.Key)
                Plugin.Log.LogInfo(
                    $"[ui.controllers] {hand.Side}: the runtime's model has no buttons, as a bare hand's; the stand-in shows"
                );
            hand.Bare = job.Found.Key;
            return;
        }
        // The parsers' and the native calls' own reasons name no path; other errors might, so only their kind is logged.
        var reason = job.Error is FormatException or InvalidOperationException
            ? job.Error.Message
            : job.Error.GetType().Name;
        Plugin.Log.LogWarning(
            $"[ui.controllers] {hand.Side}: cannot load the runtime's controller model: {reason}; the stand-in shows"
        );
    }

    /// <summary>Gives the shown model back and stops showing it.</summary>
    private static void Drop(Hand hand, string why)
    {
        Release(hand.Shown.Found);
        hand.Slot.Gone();
        Forget(hand, why);
    }

    private static void Forget(Hand hand, string why)
    {
        hand.Shown = null;
        Plugin.Log.LogInfo(
            $"[ui.controllers] {hand.Side}: dropped the runtime's controller model: {why}"
        );
    }

    private static void Release(in RenderModelFeature.Found found)
    {
        var feature = RenderModelFeature.Current;
        if (feature != null)
            feature.Release(found);
    }

    /// <summary>The device <see cref="XRInputSampler"/> reads for the hand, whose grip pose the rig hand follows.</summary>
    private static InputDevice Device(bool left) =>
        XRInputSampler.Pick(
            Devices,
            InputDeviceCharacteristics.Controller
                | (left ? InputDeviceCharacteristics.Left : InputDeviceCharacteristics.Right),
            prefer: InputDeviceCharacteristics.HeldInHand,
            exclude: InputDeviceCharacteristics.HandTracking
        );

    /// <summary>Worker. Nothing may escape: an exception on this thread would end the game. A handle it got goes back with
    /// the job, also when the model cannot be read.</summary>
    private static void Run(object state)
    {
        var job = (Job)state;
        try
        {
            var clock = Stopwatch.StartNew();
            job.Answer = job.Feature.TryFind(
                job.Left,
                job.Grip,
                job.Shown,
                job.Refused,
                out job.Found
            );
            if (job.Answer == RenderModelFeature.Search.Found)
                job.Controller = Read(job);
            job.Milliseconds = clock.ElapsedMilliseconds;
        }
        catch (Exception e)
        {
            job.Error = e;
        }
        finally
        {
            job.Done = true;
        }
    }

    /// <summary>Worker: the model, its nodes and its pixels.</summary>
    private static RuntimeController Read(Job job)
    {
        var glb = Glb.Read(job.Found.Glb);
        job.Found.Glb = null;
        var names = job.Found.Nodes;
        // First, since it refuses a bare hand's model before any image is decoded.
        var model = ControllerGhostModel.FromRuntime(
            glb,
            names,
            Matrix4x4.CreateFromQuaternion(job.Found.Rotation)
                * Matrix4x4.CreateTranslation(job.Found.Position),
            job.StandIn,
            out var nodes
        );

        var images = new RuntimeController.Image[glb.Images.Length];
        foreach (var material in glb.Materials)
        {
            if (material.Image < 0 || images[material.Image].Rgba != null)
                continue;
            ref var image = ref images[material.Image];
            image.Rgba = PngPixels.Read(
                glb.Images[material.Image],
                TextureSize,
                out image.Width,
                out image.Height
            );
        }

        var moving = Array.ConvertAll(names, glb.Find);
        var above = new int[moving.Length];
        for (int i = 0; i < above.Length; i++)
        {
            int node = glb.Nodes[moving[i]].Parent;
            while (node >= 0 && Array.IndexOf(moving, node) < 0)
                node = glb.Nodes[node].Parent;
            above[i] = node < 0 ? -1 : Array.IndexOf(moving, node);
        }

        // The nodes keep the file's tree for as long as the model shows, and with it all its bytes.
        glb.Meshes = null;
        glb.Images = null;

        var key = job.Found.Key;
        return new RuntimeController
        {
            Key =
                $"runtime/{(job.Left ? "left" : "right")}/{key.Session}.{key.Id}.{key.Asset.ToString("N")[..8]}",
            Model = model,
            StandIn = job.StandIn,
            Nodes = nodes,
            Materials = glb.Materials,
            Images = images,
            Above = above,
            On = new bool[names.Length],
            Found = job.Found,
            States = RenderModelFeature.NodeState.AtRest(names.Length),
        };
    }
#else
    public static RuntimeController Get(bool left, ControllerGhostModel standIn) => null;

    public static bool Refresh(bool left) => false;
#endif
}
