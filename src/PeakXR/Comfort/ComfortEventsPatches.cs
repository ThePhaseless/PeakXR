using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Peak;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.UI.World;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Comfort;

/// <summary>
/// Hooks of <see cref="ComfortEventsFeature"/> at the sources of view-moving events. Every patch only reports the
/// event (or swaps a mono render effect for a VR-safe one); gameplay forces, damage and RPCs run as vanilla.
/// Paths are relative to decomp/Assembly-CSharp/.
/// </summary>
internal static class ComfortEventsPatches
{
    /// <summary>CharacterMovement.character (CharacterMovement.cs:32, private).</summary>
    internal static AccessTools.FieldRef<CharacterMovement, Character> MovementCharacter;

    /// <summary>ItemActionBase.item (ItemActionBase.cs:5, protected).</summary>
    internal static AccessTools.FieldRef<ItemActionBase, Item> ActionItem;

    /// <summary>Set while a push zone applies its force, so the impulse it sends is not also a knockback.</summary>
    private static bool inPushZone;

    public static void Resolve()
    {
        TornadoPull.Ignored = GameMember.Field<Tornado, List<Character>>("ignoredCharacters");
        TornadoPull.Caught = GameMember.Field<Tornado, List<Character>>("caughtCharacters");
        TornadoPull.Height = GameMember.Delegate<Func<Tornado, Character, float>>(
            typeof(Tornado),
            "Height",
            [typeof(Character)]
        );
        LavaPush.OutsideBounds = GameMember.Delegate<Func<Lava, Vector3, bool>>(
            typeof(Lava),
            "OutsideBounds",
            [typeof(Vector3)]
        );
        MovementCharacter = GameMember.Field<CharacterMovement, Character>("character");
        ActionItem = GameMember.Field<ItemActionBase, Item>("item");
        BlindWash.Material = GameMember.Field<IllegalScreenEffect, Material>("mat");
        BlindWash.Renderer = GameMember.Field<IllegalScreenEffect, MeshRenderer>("rend");
    }

    private static bool IsLocal(Character c) => c != null && c.IsLocal;

    /// <summary>
    /// PerlinShake.AddShake(float, float, float) (PerlinShake.cs:28): every camera shake ends here
    /// (GamefeelHandler.AddPerlinShake :46 and AddPerlinShakeProximity :56, the Vector3 overload :38; rows IC-13,
    /// IC-35, CH-16, CH-21, ST-07, ST-09, ST-12, EN-07, EN-17, EN-23, EN-25, EN-43, EN-49, EN-52, EN-56). Its
    /// rotation never reaches the headset (rig.camera puts back the pose MainCameraMovement.LateUpdate writes, shake
    /// included); here it becomes a comfort cue.
    /// </summary>
    [HarmonyPatch]
    internal static class Shake
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(PerlinShake),
                nameof(PerlinShake.AddShake),
                [typeof(float), typeof(float), typeof(float)]
            );

        private static void Prefix(float amount, float duration)
        {
            if (VRSession.Active)
                ComfortEventsRuntime.RaiseShake(amount, duration);
        }
    }

    /// <summary>
    /// Per-frame juice: methods the game calls every frame that add a small camera shake each time. A shake raised
    /// inside one is ignored outright (no rumble, no comfort cue): it would be a steady buzz, not news.
    /// ItemVFX.Shake (ItemVFX.cs:33-37, from Update :28: the eating and casting buzz, castProgress × shakeAmount × dt),
    /// its override WarpCompassVFX.Shake (WarpCompassVFX.cs:61-64) and PeakGatePortal.Shake (Peak/PeakGatePortal.cs:
    /// 123-128, from Update :118, while the summit portal is held). A target missing in a game version is left out
    /// alone, so its shakes just reach the onset gate.
    /// </summary>
    [HarmonyPatch]
    internal static class PerFrameShake
    {
        private static int depth;

        /// <summary>A per-frame juice method is adding its shake right now.</summary>
        internal static bool Inside => depth > 0;

        private static IEnumerable<MethodBase> TargetMethods()
        {
            var targets = new (Type type, string name)[]
            {
                (typeof(ItemVFX), "Shake"),
                (typeof(WarpCompassVFX), "Shake"),
                (typeof(PeakGatePortal), "Shake"),
            };
            foreach (var (type, name) in targets)
            {
                var m = AccessTools.DeclaredMethod(type, name, Type.EmptyTypes);
                if (m != null)
                    yield return m;
                else
                    Plugin.Log.LogWarning(
                        $"[comfort.events] per-frame shake {type.Name}.{name} not found; its shakes are not ignored"
                    );
            }
        }

        private static void Prefix() => depth++;

        private static void Finalizer() => depth--;
    }

    /// <summary>
    /// Character.RPCA_Fall(float, float) (Character.cs:1792, [PunRPC] on every client; Character.Fall :1775 feeds it):
    /// the body starts tumbling (CH-30, CH-31, IT-05, IT-47, EN-03, EN-11, EN-14, EN-15, EN-30, EN-42, EN-44).
    /// Character.StartPassedOutOnTheBeach (Character.cs:2080-2086) sets passedOutOnTheBeach to 3 s, then calls
    /// Fall(7): a scripted wake-up, not a hit, so it rumbles the off hand only. Its vignette and detach stay.
    /// </summary>
    [HarmonyPatch]
    internal static class Fall
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(Character), "RPCA_Fall", [typeof(float), typeof(float)]);

        private static void Postfix(Character __instance, float seconds)
        {
            if (!VRSession.Active || seconds <= 0f || !IsLocal(__instance))
                return;
            if (__instance.data.passedOutOnTheBeach > 0f)
                ComfortEventsRuntime.RaiseOffHand(ComfortEvent.Ragdoll, seconds / 5f);
            else
                ComfortEventsRuntime.Raise(ComfortEvent.Ragdoll, seconds / 5f);
        }
    }

    /// <summary>
    /// Character.RPCA_AddForceAtPosition(Vector3, Vector3, float) (Character.cs:460, [PunRPC] on every client):
    /// impulse knockbacks from mobs, bonks, arrows, axes, rollers, explosions (CH-32, IT-47, EN-02, EN-03, EN-30,
    /// EN-44, EN-46, EN-48, EN-56). Vanilla impulses run 200 to 500+.
    /// </summary>
    [HarmonyPatch]
    internal static class ForceAtPosition
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(Character),
                nameof(Character.RPCA_AddForceAtPosition),
                [typeof(Vector3), typeof(Vector3), typeof(float)]
            );

        private static void Postfix(Character __instance, Vector3 force)
        {
            if (!VRSession.Active || !IsLocal(__instance))
                return;
            float size = Vector3.Magnitude(force);
            // A wind zone's own push (see WindZone): sized by the force it really applies, which shelter, the
            // intensity curve or low gravity can scale to 0. Its nominal 15 (WindChillZone.cs:52) gives 0.5.
            // Felt more on the side the push came from (against the force): windward, or facing the hit.
            if (inPushZone)
            {
                if (size > 0.5f)
                {
                    float strength = Mathf.Min(size / 30f, 1f);
                    ComfortEventsRuntime.RaiseFrom(ComfortEvent.WindPush, strength, -force);
                    // Shelter scales the force to 0 (WindChillZone.cs:202, :250), so the pressure fades behind rock.
                    ComfortEventsRuntime.Pressure(-force, BodyCues.PullAmplitude(strength));
                }
            }
            else if (size >= 50f)
                ComfortEventsRuntime.RaiseFrom(ComfortEvent.Knockback, size / 800f, -force);
        }
    }

    /// <summary>
    /// Character.RPCA_AddForceToBodyPart(BodypartType, Vector3, Vector3) (Character.cs:2132, [PunRPC]): drags by
    /// tongue, web, flytrap and rescue hook every frame, breakable pushes and the bad-mushroom launch (IN-18, EN-04,
    /// EN-07, EN-14, IC-53).
    /// </summary>
    [HarmonyPatch]
    internal static class ForceToBodyPart
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(Character),
                nameof(Character.RPCA_AddForceToBodyPart),
                [typeof(BodypartType), typeof(Vector3), typeof(Vector3)]
            );

        private static void Postfix(Character __instance, Vector3 wholeBodyForce)
        {
            if (!VRSession.Active || !IsLocal(__instance))
                return;
            float size = Vector3.Magnitude(wholeBodyForce);
            if (size >= 20f)
                ComfortEventsRuntime.RaiseFrom(
                    ComfortEvent.Knockback,
                    size / 1000f,
                    -wholeBodyForce
                );
        }
    }

    /// <summary>ScoutCannon.RPCA_LaunchTarget(int) (ScoutCannon.cs:268, [PunRPC] on every client) (IT-34).</summary>
    [HarmonyPatch]
    internal static class CannonLaunch
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(ScoutCannon), "RPCA_LaunchTarget", [typeof(int)]);

        private static void Postfix(int targetID)
        {
            var c = Character.localCharacter;
            if (
                VRSession.Active
                && c != null
                && c.refs.view != null
                && c.refs.view.ViewID == targetID
            )
                ComfortEventsRuntime.RaiseLaunch(1f);
        }
    }

    /// <summary>Action_LaunchPlayer.RunAction() (Action_LaunchPlayer.cs:5): an item flings its holder (IC-63, IT-39).</summary>
    [HarmonyPatch]
    internal static class ItemLaunch
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(Action_LaunchPlayer), nameof(Action_LaunchPlayer.RunAction));

        private static void Postfix(Action_LaunchPlayer __instance)
        {
            var item = ActionItem(__instance);
            if (VRSession.Active && item != null && IsLocal(item.holderCharacter))
                ComfortEventsRuntime.RaiseLaunch(0.8f);
        }
    }

    /// <summary>CharacterMovement.DoSuperJump(float, float, int, float) (CharacterMovement.cs:487): super jump
    /// amulet and mass super jump (IT-52, ST-39).</summary>
    [HarmonyPatch]
    internal static class SuperJump
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(CharacterMovement),
                nameof(CharacterMovement.DoSuperJump),
                [typeof(float), typeof(float), typeof(int), typeof(float)]
            );

        private static void Postfix(CharacterMovement __instance)
        {
            if (VRSession.Active && IsLocal(MovementCharacter(__instance)))
                ComfortEventsRuntime.RaiseLaunch(0.7f);
        }
    }

    /// <summary>Tornado.RPCA_CaptureCharacter(int) (Tornado.cs:311, [PunRPC]): the tornado lifts a player (EN-29).</summary>
    [HarmonyPatch]
    internal static class TornadoCapture
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(Tornado), "RPCA_CaptureCharacter", [typeof(int)]);

        private static void Postfix(int targetViewID)
        {
            var c = Character.localCharacter;
            if (
                VRSession.Active
                && c != null
                && c.refs.view != null
                && c.refs.view.ViewID == targetViewID
            )
                ComfortEventsRuntime.RaiseLaunch(1f);
        }
    }

    /// <summary>
    /// Steady pushes, each a comfort WindPush while it acts on the local body: WindChillZone.AddWindForceToCharacter
    /// (WindChillZone.cs:215, IsMine only; its force goes through RPCA_AddForceAtPosition, kept out of knockback by
    /// the scope flag) (EN-27), PlayerMoveZone.AddForceToCharacter (PlayerMoveZone.cs:42, local only) (EN-36),
    /// Tornado.AttractCharacters (Tornado.cs:279) (EN-29), Lava.DoEffects (Lava.cs:89, local only) (EN-21).
    /// </summary>
    [HarmonyPatch]
    internal static class WindZone
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(WindChillZone),
                "AddWindForceToCharacter",
                [typeof(Character), typeof(float)]
            );

        // The cue itself is raised by ForceAtPosition from the force this call really sends.
        private static void Prefix() => inPushZone = true;

        private static void Finalizer() => inPushZone = false;
    }

    /// <inheritdoc cref="WindZone"/>
    [HarmonyPatch]
    internal static class MoveZone
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(PlayerMoveZone), "AddForceToCharacter", Type.EmptyTypes);

        private static void Prefix()
        {
            if (VRSession.Active)
                ComfortEventsRuntime.Raise(ComfortEvent.WindPush, 0.5f);
        }
    }

    /// <inheritdoc cref="WindZone"/>
    [HarmonyPatch]
    internal static class TornadoPull
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(Tornado), "AttractCharacters", Type.EmptyTypes);

        /// <summary>Tornado.ignoredCharacters / caughtCharacters (Tornado.cs:42, :44, private).</summary>
        internal static AccessTools.FieldRef<Tornado, List<Character>> Ignored,
            Caught;

        /// <summary>Tornado.Height(Character) (Tornado.cs:237, private).</summary>
        internal static Func<Tornado, Character, float> Height;

        private static void Prefix(Tornado __instance)
        {
            var c = Character.localCharacter;
            if (!VRSession.Active || c == null)
                return;
            // Same tests as AttractCharacters (Tornado.cs:283-290): not ignored or caught, in reach and height.
            if (Ignored(__instance).Contains(c) || Caught(__instance).Contains(c))
                return;
            float reach = __instance.transform.localScale.x * __instance.range;
            var d = __instance.transform.position - c.Center;
            float h = Height(__instance, c);
            float flat = d.x * d.x + d.z * d.z;
            if (flat <= reach * reach && h >= -10f && h <= 50f)
            {
                ComfortEventsRuntime.Raise(ComfortEvent.WindPush, 0.7f);
                // G2: the pull grows toward the funnel (Tornado.cs:293-301); crouched it is a quarter (:296-300).
                float strength = reach > 0f ? 1f - Mathf.Sqrt(flat) / reach : 1f;
                ComfortEventsRuntime.Pressure(
                    d,
                    BodyCues.PullAmplitude(0.5f + 0.5f * strength, c.data.isCrouching)
                );
            }
        }
    }

    /// <inheritdoc cref="WindZone"/>
    [HarmonyPatch]
    internal static class LavaPush
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(Lava), "DoEffects", Type.EmptyTypes);

        /// <summary>Lava.OutsideBounds(Vector3) (Lava.cs:68, protected virtual).</summary>
        internal static Func<Lava, Vector3, bool> OutsideBounds;

        private static void Prefix(Lava __instance)
        {
            var c = Character.localCharacter;
            // Same tests as DoEffects (Lava.cs:92): inside the lava's bounds and not above its surface.
            if (
                VRSession.Active
                && c != null
                && c.Center.y - 0.5f <= __instance.transform.position.y
                && !OutsideBounds(__instance, c.Center)
            )
                ComfortEventsRuntime.Raise(ComfortEvent.WindPush, 0.6f);
        }
    }

    /// <summary>
    /// GUIManager.AddStatusFX(STATUSTYPE, float) (GUIManager.cs:862), called only for the local, observed character
    /// (CharacterAfflictions.cs:841-844): every status flash (IC-34, IC-50, ST-07, ST-10, ST-12, ST-13, ST-15,
    /// ST-16, ST-17, ST-19, ST-23, ST-24, ST-27, ST-34, ST-58).
    /// </summary>
    [HarmonyPatch]
    internal static class StatusFlash
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(GUIManager),
                nameof(GUIManager.AddStatusFX),
                [typeof(CharacterAfflictions.STATUSTYPE), typeof(float)]
            );

        private static void Prefix(float amount)
        {
            if (VRSession.Active)
                ComfortEventsRuntime.Raise(ComfortEvent.StatusFlash, amount * 4f);
        }
    }

    /// <summary>
    /// IllegalScreenEffect.Update (IllegalScreenEffect.cs:25): the BLIND status (Affliction_Blind.OnApplied,
    /// Peak.Afflictions/Affliction_Blind.cs:21, applied by explosion and flash AOEs, AOE.cs:118) shows Misc/BlindPost,
    /// a quad whose BlindPost shader (Forward pass: Blend SrcAlpha OneMinusSrcAlpha, ZTest LEqual, no ZWrite) lays a
    /// depth fog of HDR cyan (_Color1 (0, 3.1, 12), _Color2 (0, 6.1, 12)) over the view at <c>_Alpha</c>, which stays
    /// near 1 until the last 3 s (IllegalScreenEffect.cs:44-53). Capping <c>_Alpha</c> alone cannot help: 0.4 of a
    /// colour twelve times white still blows out after tonemapping, so the white colour override is required. In VR
    /// the quad draws recoloured white and capped at ComfortPolicy.BlindHaze through a property block on its renderer,
    /// which leaves the game's ramp in its material (<see cref="Strength"/> reads it). With UI.StatusOverlays Off, no
    /// <c>CameraQuad</c> on the quad, or ui.world not ready, the quad is not drawn (<c>forceRenderingOff</c>; the game
    /// keeps toggling <c>enabled</c>, :42, :45, :60) and a capped white haze replaces it (ComfortEventsRuntime). A
    /// white edge glow (ui.status) follows <see cref="Strength"/> on both paths. The status itself (isBlind) is untouched.
    /// </summary>
    [HarmonyPatch]
    internal static class BlindWash
    {
        /// <summary>IllegalScreenEffect.mat (IllegalScreenEffect.cs:16, private), its own material instance.</summary>
        internal static AccessTools.FieldRef<IllegalScreenEffect, Material> Material;

        /// <summary>IllegalScreenEffect.rend (IllegalScreenEffect.cs:14, private).</summary>
        internal static AccessTools.FieldRef<IllegalScreenEffect, MeshRenderer> Renderer;

        private static readonly int Color1Id = Shader.PropertyToID("_Color1");
        private static readonly int Color2Id = Shader.PropertyToID("_Color2");

        private static float strength;
        private static int frame = -10;
        private static bool gameQuad;
        private static float shownAlpha;

        /// <summary>The game's wash strength 0..1 (its <c>_Alpha</c> while the overlay is on), 0 when not blind or
        /// when no overlay updated in the last frame (scene change).</summary>
        internal static float Strength => Time.frameCount - frame <= 1 ? strength : 0f;

        /// <summary>True while the game's quad draws (white and capped) in place of the haze.</summary>
        internal static bool GameQuad => gameQuad && Time.frameCount - frame <= 1;

        /// <summary>The capped alpha the game's quad draws at this frame, 0 on the haze path.</summary>
        internal static float ShownAlpha => GameQuad ? shownAlpha : 0f;

        /// <summary>The renderer this patch stopped drawing, given back when VR stops so flat play sees BLIND again.</summary>
        private static MeshRenderer hidden;

        /// <summary>The renderer carrying <see cref="block"/>, cleared when VR stops or the haze path takes over.</summary>
        private static MeshRenderer blocked;
        private static readonly MaterialPropertyBlock block = new();

        /// <summary>The alpha last copied onto <see cref="blocked"/>'s block; NaN until a write for this effect.</summary>
        private static float blockedAlpha = float.NaN;

        /// <summary>The effect whose quad was last looked at, so <c>GetComponent</c> runs once per effect.</summary>
        private static IllegalScreenEffect quadOf;
        private static bool quadHas;
        private static int alphaId;

        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(IllegalScreenEffect), "Update", Type.EmptyTypes);

        private static void Postfix(IllegalScreenEffect __instance)
        {
            var rend = Renderer(__instance);
            if (!VRSession.Active)
            {
                if (hidden != null && ReferenceEquals(rend, hidden))
                {
                    hidden.forceRenderingOff = false;
                    hidden = null;
                }
                if (blocked != null && ReferenceEquals(rend, blocked))
                {
                    blocked.SetPropertyBlock(null);
                    blocked = null;
                }
                gameQuad = false;
                return;
            }
            var mat = Material(__instance);
            if (rend == null || mat == null)
                return;
            if (!ReferenceEquals(__instance, quadOf))
            {
                quadOf = __instance;
                quadHas = rend.GetComponent<CameraQuad>() != null;
                alphaId = Shader.PropertyToID(__instance.shaderVarName);
                blockedAlpha = float.NaN;
                Plugin.Log.LogInfo(
                    quadHas
                        ? "BLIND: the game's quad has a CameraQuad; it draws white and capped while StatusOverlays places it"
                        : "BLIND: the game's quad has no CameraQuad; the haze replaces it"
                );
            }
            strength = rend.enabled ? mat.GetFloat(alphaId) : 0f;
            frame = Time.frameCount;
            // Decided every frame, so a StatusOverlays flip mid-blind switches paths. CameraQuadPatch places the quad
            // only while ui.world is ready; mode Off scales it to zero (StatusOverlays.Place).
            gameQuad =
                quadHas
                && UIWorldRuntime.Ready
                && UIWorldFeature.Settings.StatusOverlays.Value != StatusOverlayMode.Off;
            if (gameQuad)
            {
                if (ReferenceEquals(rend, hidden))
                {
                    rend.forceRenderingOff = false;
                    hidden = null;
                }
                float alpha = ComfortPolicy.BlindHaze(strength);
                // Only this patch writes the quad's block (#6): the same alpha on the same renderer would copy what it
                // already holds. Every place that clears the block also clears blocked.
                if (!ReferenceEquals(rend, blocked) || alpha != blockedAlpha)
                {
                    block.SetFloat(alphaId, alpha);
                    block.SetColor(Color1Id, Color.white);
                    block.SetColor(Color2Id, Color.white);
                    rend.SetPropertyBlock(block);
                    blockedAlpha = alpha;
                }
                blocked = rend;
                shownAlpha = rend.enabled ? alpha : 0f;
                return;
            }
            if (ReferenceEquals(rend, blocked))
            {
                rend.SetPropertyBlock(null);
                blocked = null;
            }
            if (!rend.forceRenderingOff)
            {
                rend.forceRenderingOff = true;
                hidden = rend;
            }
            shownAlpha = 0f;
        }
    }

    /// <summary>
    /// Post-volume pulses on the local HUD: GUIManager.StartSugarRush (GUIManager.cs:988), StartEnergyDrink (:1011),
    /// StartHeat (:1027), PlayPertrifyFX(float) (:945) (IC-49, IC-52, ST-20, ST-26, ST-29, ST-31).
    /// </summary>
    [HarmonyPatch]
    internal static class PostEffect
    {
        private static MethodBase[] TargetMethods() =>
            [
                GameMember.Method(
                    typeof(GUIManager),
                    nameof(GUIManager.StartSugarRush),
                    Type.EmptyTypes
                ),
                GameMember.Method(
                    typeof(GUIManager),
                    nameof(GUIManager.StartEnergyDrink),
                    Type.EmptyTypes
                ),
                GameMember.Method(
                    typeof(GUIManager),
                    nameof(GUIManager.StartHeat),
                    Type.EmptyTypes
                ),
                GameMember.Method(
                    typeof(GUIManager),
                    nameof(GUIManager.PlayPertrifyFX),
                    [typeof(float)]
                ),
            ];

        private static void Prefix()
        {
            if (VRSession.Active)
                ComfortEventsRuntime.Raise(ComfortEvent.PostEffect, 1f);
        }
    }

    /// <summary>
    /// Cutscene camera jitter: CutsceneShake.Update (CutsceneShake.cs:11) and CinematicScreenShake.Update
    /// (Peak/CinematicScreenShake.cs:13, fed by AddCinematicScreenShake.FixedUpdate) shake the cutscene camera's
    /// position (ST-64, MF-51). In VR the camera keeps its smooth path without the jitter, and CinematicScreenShake's
    /// jitter becomes a shake cue (rumble by default). CutsceneShake's is a constant prefab wobble (nothing writes
    /// <c>shake</c>), so it gets no cue: it would rumble for the whole cutscene. Presentation only: these components
    /// move nothing else. The game's own Update still runs, with only the shake amount neutralised around it, so a
    /// change to the camera path in a game update carries over.
    /// </summary>
    [HarmonyPatch]
    internal static class CutsceneJitter
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CutsceneShake), "Update");

        // Zero for the game's Update, then the prefab value back, so flat play after VR keeps its wobble. The
        // finalizer restores it even when the game's Update throws.
        private static void Prefix(CutsceneShake __instance, out float __state)
        {
            __state = __instance.shake;
            if (VRSession.Active)
                __instance.shake = 0f;
        }

        private static void Finalizer(CutsceneShake __instance, float __state)
        {
            if (__instance != null)
                __instance.shake = __state;
        }
    }

    /// <inheritdoc cref="CutsceneJitter"/>
    [HarmonyPatch]
    internal static class CinematicJitter
    {
        /// <summary>Stands in for the real shake during the game's Update: its jitter is micrometres, and the decay
        /// the game applies to it (shake / Probe) is replayed on the real amount, so the decay stays the game's.</summary>
        private const float Probe = 1e-4f;

        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CinematicScreenShake), "Update");

        private static void Prefix(CinematicScreenShake __instance, out float __state)
        {
            __state = float.NaN;
            if (!VRSession.Active)
                return;
            __state = __instance.shake;
            __instance.shake = Probe;
            try
            {
                ComfortEventsRuntime.RaiseShake(__state * 0.1f, 0.1f);
            }
            catch (Exception e)
            {
                PatchGuard.Fail<ComfortEventsFeature>(e);
            }
        }

        // A finalizer, so the real amount comes back even when the game's Update throws: left at Probe, the shake
        // would be lost for flat play.
        private static void Finalizer(
            CinematicScreenShake __instance,
            Exception __exception,
            float __state
        )
        {
            if (float.IsNaN(__state) || __instance == null)
                return;
            __instance.shake = __exception == null ? __state * (__instance.shake / Probe) : __state;
        }
    }

    /// <summary>
    /// Mirror.LateUpdate (Mirror.cs:55, [DefaultExecutionOrder(99999)]) renders one reflection from Camera.main's
    /// pose (Mirror.cs:77-91), the point between the eyes in VR (IT-30), every frame wherever the player looks: a
    /// second render of the scene, a quarter of the airport's frame (#6). In VR the mirror camera runs only while the
    /// glass (the renderer Mirror.getQuadSize reads, Mirror.cs:46-53) can be in the headset's view
    /// (<see cref="MirrorView"/>); out of it the glass keeps its last reflection, and back in view the camera renders
    /// in the same frame, before the eyes (its depth is one below the main camera's, Mirror.cs:69). With
    /// ComfortEvents.Mirrors off it never runs and the glass keeps no reflection.
    /// </summary>
    [HarmonyPatch]
    internal static class MirrorRender
    {
        // Only cameras this patch stopped are turned back on; one that ships disabled stays off.
        private static readonly HashSet<Camera> stopped = new();
        private static readonly Dictionary<Mirror, Renderer> glass = new();

        private static MethodBase TargetMethod() => GameMember.Method(typeof(Mirror), "LateUpdate");

        private static bool Prefix(Mirror __instance)
        {
            var cam = __instance.mirrorCamera;
            if (!VRSession.Active || (ComfortEventsConfig.Mirrors && InView(__instance)))
            {
                // Mirrors switched back on, or the glass back in view: the camera this patch stopped renders again.
                if (stopped.Count > 0 && cam != null && stopped.Remove(cam))
                    cam.enabled = true;
                return true;
            }
            if (cam != null && cam.enabled)
            {
                cam.enabled = false;
                // Cameras of scenes left behind are destroyed: drop them before adding.
                stopped.RemoveWhere(c => c == null);
                stopped.Add(cam);
            }
            return false;
        }

        private static bool InView(Mirror mirror)
        {
            var rig = VRRig.Instance;
            var head = rig != null ? rig.Head : null;
            if (head == null || mirror.mirrorTransform == null)
                return true;
            if (!glass.TryGetValue(mirror, out var renderer))
            {
                // Mirrors of scenes left behind go once a few have piled up.
                if (glass.Count >= 8)
                    glass.Clear();
                glass[mirror] = renderer = mirror.mirrorTransform.GetComponent<Renderer>();
            }
            if (renderer == null)
                return true;
            var bounds = renderer.bounds;
            return MirrorView.InView(
                head.position.N(),
                head.forward.N(),
                bounds.center.N(),
                bounds.extents.N()
            );
        }
    }

    /// <summary>
    /// Mirage.fadeMirage (Mirage.cs:27) dissolves a desert mirage into particles that sample a mono screen-space
    /// render (MirageManager.sampleCamera MirageManager.cs:13, UVs from WorldToScreenPoint Mirage.cs:62), wrong
    /// in both eyes (ST-67, EN-58). In VR the mirage just vanishes at the same distance: its objects hide and the
    /// particles are cleared in the same frame, before they draw. The game's fadeMirage still runs (its one
    /// offscreen sample render, Play, the delayed hide), so a change to it in a game update carries over.
    /// </summary>
    [HarmonyPatch]
    internal static class MirageFade
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(Mirage), nameof(Mirage.fadeMirage));

        private static void Postfix(Mirage __instance)
        {
            if (!VRSession.Active)
                return;
            try
            {
                if (__instance.ps != null)
                    __instance.ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                if (__instance.hideObjects && __instance.objectsToHide != null)
                    foreach (var go in __instance.objectsToHide)
                        if (go != null)
                            go.SetActive(false);
            }
            catch (Exception e)
            {
                PatchGuard.Fail<ComfortEventsFeature>(e);
            }
        }
    }

    /// <summary>
    /// Hard cuts to Title (MF-19): NetworkConnector.LeaveRoom (NetworkConnector.cs:406, the quit path from
    /// PauseMenuMainPage.Quit :206) starts a fade while the room is left; NetworkConnector.OnLeftRoom (:219) and
    /// KickedState.Enter (KickedState.cs:22) call SceneManager.LoadScene at once, so the view goes black right
    /// before. ui.menu fades back in after the new scene (UIMenuRuntime.FadeInAfterCut).
    /// </summary>
    [HarmonyPatch]
    internal static class LeaveRoom
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(NetworkConnector),
                nameof(NetworkConnector.LeaveRoom),
                Type.EmptyTypes
            );

        private static void Prefix()
        {
            if (VRSession.Active)
                ComfortEventsRuntime.FadeForSceneCut(snap: false);
        }
    }

    /// <inheritdoc cref="LeaveRoom"/>
    [HarmonyPatch]
    internal static class SceneCut
    {
        private static MethodBase[] TargetMethods() =>
            [
                GameMember.Method(
                    typeof(NetworkConnector),
                    nameof(NetworkConnector.OnLeftRoom),
                    Type.EmptyTypes
                ),
                GameMember.Method(typeof(KickedState), nameof(KickedState.Enter), Type.EmptyTypes),
            ];

        private static void Prefix()
        {
            if (VRSession.Active)
                ComfortEventsRuntime.FadeForSceneCut(snap: true);
        }
    }
}
