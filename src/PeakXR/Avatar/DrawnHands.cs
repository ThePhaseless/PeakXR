using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Avatar;

/// <summary>
/// Draws the local VR player's hands smaller (<c>Avatar.HandScale</c>) about the controller grip, the forearms
/// thinned to match and the upper arms halfway, so the scout's chunky hands stop making the world read as gigantic.
/// The upper arm is also rolled after the forearm, so no elbow is drawn wrung (<see cref="UpperArmProxy"/>, #388).
/// Only the drawing changes: the character's skinned meshes are pointed at proxy copies of the arm bones, posed here
/// after everything else this frame, while the real bones (ragdoll rigidbodies on each Bodypart, Bodypart.cs:72-83, interpolated,
/// RigCreator.cs:100; colliders, IK, animation, the item
/// weld, net.pose) are never touched. Peers render their own copy of the character at the game's size.
/// The grip (the controller's point in the hand, <see cref="HandRig.ControllerToBone"/>) stays put, so a held item
/// stays in the palm; the forearm stretches to the drawn wrist so the arm never parts.
/// An empty hand is drawn where its controller is: the scout's shoulders sit 0.47 m under and 0.2 m behind its eyes
/// with a 0.6 m arm, so the ragdoll hand stops short of a controller held in front of the face (the reach map holds
/// it at the bent reach, a held or climbing arm locks straight). The whole drawn arm is scaled about its shoulder
/// (<see cref="ArmReach.DrawnStretch"/>, up to 1.5x) until its hand meets the controller; past that the ghost hand
/// shows the rest (<see cref="ReachGhost"/>). A hand holding an item alone stretches the same way, its item riding out
/// to the controller with it; both hands on an item, or a grip on a hold (a wall, rope, vine, handle or piton), are
/// drawn on the ragdoll hands.
/// </summary>
[DefaultExecutionOrder(32000)]
internal sealed class DrawnHands : MonoBehaviour
{
    private sealed class Side
    {
        public readonly bool Left;
        public HandRig Rig;
        public Transform Upper,
            Fore,
            Hand;
        public Transform UpperProxy,
            ForeProxy,
            HandProxy;
        public UpperArmProxy UpperArm;

        /// <summary>The skinned bones under the hand (fingers, thumb) and their proxies.</summary>
        public Transform[] Parts = System.Array.Empty<Transform>();
        public Transform[] PartProxies = System.Array.Empty<Transform>();

        /// <summary>This frame's drawn arm reaches for a target (<see cref="Stretch"/>): its controller, or the held
        /// item's grip.</summary>
        public bool Aims;

        /// <summary>The rest of the way onto the held item's grip past the stretch, world (Core
        /// <see cref="ArmReach.DrawnNudge"/>); zero for an empty hand but a page's or a Worn
        /// pack's, which goes to its controller.</summary>
        public Vector3 Nudge;

        /// <summary>How far the drawn hand is still left off that target (0 for an empty hand).</summary>
        public float Miss;

        /// <summary>This frame's arm reaches for an item it holds alone (<see cref="Stretch"/>).</summary>
        public bool Holding;

        /// <summary>How much of a holding arm's bend (Core <see cref="ArmReach.HeldBones"/>) is drawn, 0 to 1, eased over
        /// a grab, a release and the second hand's grip.</summary>
        public float Bent;

        /// <summary>The drawn elbow before that bend, world.</summary>
        public Vector3 Unbent;

        public Side(bool left) => Left = left;
    }

    private static DrawnHands local;

    /// <summary>Each hand's finger stop for its drawn size this frame (1 = none), set by <see cref="LocalAvatar"/>.</summary>
    internal static float WrapLeft = 1f;
    internal static float WrapRight = 1f;

    private readonly Side left = new(true);
    private readonly Side right = new(false);
    private readonly List<Transform> proxies = new();
    private readonly Dictionary<Transform, Transform> proxyOf = new();
    private SkinnedMeshRenderer[] skins = System.Array.Empty<SkinnedMeshRenderer>();
    private Transform[][] original = System.Array.Empty<Transform[]>();

    /// <summary>Each skin's own cull box and whether the game keeps it live, given back with its bones.</summary>
    private (bool Live, Bounds Box)[] culling = System.Array.Empty<(bool, Bounds)>();
    private Character character;
    private AvatarPoseDriver driver;
    private bool built;
    private bool swapped;

    /// <summary>How big the local VR player's hands are drawn now (1 = the game's size).</summary>
    public static float Factor =>
        VRSession.Active && local != null && local.character == Character.localCharacter
            ? HandScale.Clamp(AvatarConfig.Instance.HandScale)
            : 1f;

    /// <summary>The drawn hands are on: the meshes draw the proxies.</summary>
    public static bool Drawn => local != null && local.swapped;

    /// <summary>The drawn proxy of a real bone, or the bone itself when it has none or the proxies are off (outside
    /// VR): they then stop being posed and keep their last pose (run 23's vr.08b read stale 0.50 proxies at 1.00 and
    /// got a span ratio of 1.00).</summary>
    public static Transform DrawnBone(Transform bone) =>
        local != null && local.swapped && bone != null && local.proxyOf.TryGetValue(bone, out var p)
            ? p
            : bone;

    /// <summary>The bones <paramref name="skin"/> had before the proxies (its own when unchanged).</summary>
    public static Transform[] Bones(SkinnedMeshRenderer skin)
    {
        if (local != null && local.swapped)
        {
            int i = System.Array.IndexOf(local.skins, skin);
            if (i >= 0)
                return local.original[i];
        }
        return skin.bones;
    }

    /// <summary>
    /// Where the <paramref name="isLeft"/> hand pokes UI (keyboard keys, passport cells): the drawn index fingertip,
    /// pointing straight, of a hand at the controller (the ragdoll arm lags it). 4 cm ahead of the aim pose without
    /// a calibrated avatar hand (the title menu).
    /// </summary>
    public static Vector3 PokeTip(VRRig rig, bool isLeft)
    {
        var aim = rig.Aim(isLeft);
        var grip = rig.Hand(isLeft);
        var pose = local != null ? AvatarPoseDriver.Of(local.character) : null;
        var hand = pose != null ? pose.HandRigOf(isLeft) : null;
        if (
            hand?.IndexTip is not { } tip
            || grip == null
            || local.character != Character.localCharacter
        )
            return aim.position + aim.forward * 0.04f;
        hand.BoneFromController(grip.position, grip.rotation, out var bone, out var rot);
        return grip.position + (bone + rot * tip - grip.position) * Factor;
    }

    /// <summary>The local hands' curls as drawn: stopped where the smaller fingers meet the held item.</summary>
    public static FingerCurls Curls(Character owner, bool isLeft, FingerCurls curls)
    {
        float wrap = isLeft ? WrapLeft : WrapRight;
        return wrap < 1f && local != null && ReferenceEquals(owner, local.character)
            ? HandPose.Wrap(curls, wrap)
            : curls;
    }

    private void Awake()
    {
        character = GetComponent<Character>();
        local = this;
    }

    private void LateUpdate()
    {
        // On in VR at every hand size: the stretch to the controller needs the proxies at the game's size too.
        if (
            !VRSession.Active
            || character != Character.localCharacter
            || !Build()
            // Both draw on the same meshes.
            || driver.DrawnAsFriend
            || driver.FriendUpper(true) != null
        )
        {
            Swap(false);
            return;
        }
        Swap(true);
        float s = Factor;
        Pose(left, s, Stretch(left));
        Pose(right, s, Stretch(right));
    }

    /// <summary>Whether <paramref name="owner"/>'s <paramref name="isLeft"/> arm is drawn stretched to its target
    /// (the local VR player's empty hand to its controller, a hand holding an item alone to the item's grip), as last
    /// posed: the ghost hand then waits for the drawn reach.</summary>
    public static bool Stretches(Character owner, bool isLeft) =>
        SideOf(owner, isLeft)?.Aims == true;

    /// <summary>How far <paramref name="owner"/>'s drawn <paramref name="isLeft"/> hand, as last posed, is left off the
    /// item it holds alone (m): the ghost hand shows it, so a drawn hand that cannot reach its item never misses it
    /// silently.</summary>
    public static float Miss(Character owner, bool isLeft) => SideOf(owner, isLeft)?.Miss ?? 0f;

    /// <summary>Self-test (vr.504): where the local <paramref name="isLeft"/> elbow would be drawn without a holding
    /// arm's bend, <paramref name="drawn"/> while the hands are not drawn.</summary>
    internal static Vector3 UnbentElbow(bool isLeft, Vector3 drawn) =>
        local != null && local.swapped ? (isLeft ? local.left : local.right).Unbent : drawn;

    private static Side SideOf(Character owner, bool isLeft) =>
        local != null && local.swapped && ReferenceEquals(owner, local.character)
            ? (isLeft ? local.left : local.right)
            : null;

    /// <summary>The hand stays drawn on its ragdoll hand: both hands hold the item (it sits between them), or its grip
    /// holds the world (a wall climb, a rope, vine, handle or piton, a carried friend:
    /// <see cref="Interact.PhysicalInteraction.GripHolds"/>). A climbing controller runs up to 0.5 m ahead of the body
    /// while the game pays off the pull (ClimbDebt), and a stretched hand would slide off the hold. A hand holding the
    /// item alone stretches like an empty one: its item rides out to the controller past an arm too short for it
    /// (AvatarPoseDriver.HeldShift, #23). The item's own armed grip (for GripToggle) is no world grip
    /// (<see cref="Interact.PhysicalInteraction.WorldGripHolds"/>): it kept the hand short of its item (vr.352,
    /// vr.244). With
    /// <c>Avatar.RetargetItems</c> off the game's frame and two-hand weld hold the item (CharacterItems.AttachItem,
    /// decomp CharacterItems.cs:641-651): both hands stay on it (Core <see cref="ArmReach.DrawnOnRagdoll"/>).</summary>
    private bool Holds(AvatarPose pose, bool isLeft)
    {
        var item = character.data.currentItem;
        return ArmReach.DrawnOnRagdoll(
            item != null,
            pose.TwoHandHold,
            driver.ItemFrameOverridden,
            // Only the game's own frame asks (DrawnOnRagdoll): not read while ours carries the item.
            !driver.ItemFrameOverridden && driver.HandWelded(isLeft, item),
            Interact.PhysicalInteraction.WorldGripHolds(isLeft)
        );
    }

    /// <summary>The drawn arm's scale about its shoulder that puts the hand at its target's distance (1: as the
    /// ragdoll has it), and the rest of the way onto it (<see cref="Side.Nudge"/>).</summary>
    private float Stretch(Side side)
    {
        side.Aims = side.Holding = false;
        side.Nudge = Vector3.zero;
        side.Miss = 0f;
        if (driver == null || !driver.HasFreshPose || driver.ArmsSuspended)
            return 1f;
        var pose = driver.Pose;
        if (!(side.Left ? pose.HasLeftHand : pose.HasRightHand) || Holds(pose, side.Left))
            return 1f;
        // A hand holding the item alone reaches for the item's grip as it lies: on it through the weld's shift, a free
        // carry, and the shift easing back in after a two-hand hold (#23, #66). That shift runs with Avatar.ArmIK off
        // too. An empty hand reaches for its controller, only while its arm follows the controller (ArmIK).
        bool held = driver.HeldGripBone(side.Left, out var bone);
        if (!held && !AvatarConfig.Instance.ArmIK)
            return 1f;
        // A page in the hand hangs at the controller: the boarding card, and the open book or passport, whose item is
        // drawn nowhere else. That item trails a turning body: drawn onto its grip, the wrist slid up to 10 mm along the
        // page as the view turned to it, and on its controller 1 mm at most (#377). So does a Worn pack's stand-in, its
        // strap in this hand: the fist hung up to 2 cm off it (#317).
        bool atController =
            AvatarConfig.Instance.ArmIK
            && (
                UI.Common.HeldPage.HeldIn(side.Left)
                || (!held && Inventory.PackHold.Instance.Carrying(side.Left))
            );
        if (!held || atController)
            side.Rig.BoneFromController(
                side.Left ? pose.LeftHandPosition : pose.RightHandPosition,
                side.Left ? pose.LeftHandRotation : pose.RightHandRotation,
                out bone,
                out _
            );
        var shoulder = side.Upper.position;
        var elbow = side.Fore.position;
        var hand = side.Hand.position;
        float k = ArmReach.DrawnStretch(
            Vector3.Distance(shoulder, hand),
            Vector3.Distance(shoulder, bone),
            Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, hand),
            driver.ArmWeight
        );
        // The stretch keeps the ragdoll arm's direction, which a free carry can point away from the item. Only the
        // item hand: an empty one is short of its controller where the ragdoll hand is blocked (rock, a wall, a
        // friend's hand it grasps, a rope), and the nudge drew it into that; the ghost shows the rest instead. The
        // hand of a page or a Worn pack counts as holding: drawn centimetres off its controller it lay over the page (#360),
        // and what it carries is drawn at the controller whatever the hand meets.
        if (held || atController)
        {
            side.Nudge = ArmReach
                .DrawnNudge(
                    (hand + (hand - shoulder) * (k - 1f)).N(),
                    bone.N(),
                    driver.ArmWeight,
                    out float miss
                )
                .U();
            side.Miss = miss;
        }
        side.Aims = true;
        side.Holding = held;
        return k;
    }

    /// <summary>Poses one arm's proxies: the hand <paramref name="s"/> times smaller about its grip, the arm
    /// <paramref name="k"/> times longer about its shoulder, and bent at the elbow while it holds an item alone
    /// (<see cref="Bend"/>).</summary>
    private void Pose(Side side, float s, float k)
    {
        side.Rig.ControllerToBone(out var lp, out var lr);
        var hand = side.Hand;
        var rot = hand.rotation;
        var shoulder = side.Upper.position;
        // The stretch moves the elbow and hand out along their own lines from the shoulder: the arm keeps its shape.
        // The hand then moves the rest of the way onto its target; the forearm below runs to it.
        var shift = (hand.position - shoulder) * (k - 1f) + side.Nudge;
        var grip = hand.position + shift - rot * Quaternion.Inverse(lr) * lp;
        Place(side.HandProxy, hand, grip, shift, s);
        for (int i = 0; i < side.Parts.Length; i++)
            Place(side.PartProxies[i], side.Parts[i], grip, shift, s);
        // The forearm runs from its (stretched) elbow to the drawn wrist, as thin as the hand is scaled.
        var elbow = shoulder + (side.Fore.position - shoulder) * k;
        var from = hand.position - side.Fore.position;
        side.Unbent = elbow;
        var bent = Bend(side, shoulder, elbow, side.HandProxy.position, k);
        var to = side.HandProxy.position - bent;
        float length = from.sqrMagnitude > 1e-8f ? to.magnitude / from.magnitude : 1f;
        side.ForeProxy.SetPositionAndRotation(
            bent,
            Quaternion.FromToRotation(from, to) * side.Fore.rotation
        );
        // Scout arm bones run along their +Y (Hand_R sits at (0, 0.637, 0) under Elbow_R in the prefab).
        side.ForeProxy.localScale = Vector3.Scale(side.Fore.lossyScale, new Vector3(s, length, s));
        float u = HandScale.UpperArm(s);
        var was = elbow - shoulder;
        var now = bent - shoulder;
        side.UpperProxy.SetPositionAndRotation(
            shoulder,
            Quaternion.FromToRotation(was, now) * side.Upper.rotation
        );
        float along = was.sqrMagnitude > 1e-8f ? k * now.magnitude / was.magnitude : k;
        side.UpperProxy.localScale = Vector3.Scale(side.Upper.lossyScale, new Vector3(u, along, u));
        side.UpperArm.Roll(driver, side.Left, side.ForeProxy, true);
    }

    /// <summary>
    /// Where the elbow is drawn on an arm that holds an item alone: bent as an empty hand's, on bones up to 3 percent
    /// longer (Core <see cref="ArmReach.HeldBones"/>), with the shoulder and the hand where they were (#199). To the side
    /// the ragdoll's elbow still points to, and to the driver's choice (<see cref="AvatarPoseDriver.SwivelInWorld"/>) as the
    /// arm straightens and has none. A friend's copy draws its ragdoll arm, straight.
    /// </summary>
    private Vector3 Bend(Side side, Vector3 shoulder, Vector3 elbow, Vector3 wrist, float k)
    {
        side.Bent = Mathf.MoveTowards(
            side.Bent,
            side.Holding ? driver.HeldBendShare(side.Left) : 0f,
            Time.deltaTime / ArmReach.FadeSeconds
        );
        // No bend without the driver's side for it (ArmIK off): a straight arm's own is millimetres of noise.
        var swivel = driver.SwivelInWorld(side.Left);
        if (side.Bent <= 0f || swivel == Vector3.zero)
            return elbow;
        float upper = Vector3.Distance(shoulder, elbow);
        float fore = Vector3.Distance(elbow, wrist);
        float longer =
            (ArmReach.HeldBones(Vector3.Distance(shoulder, wrist) / (upper + fore), k) - 1f)
            * side.Bent;
        if (!(longer > 0f))
            return elbow;
        var line = wrist - shoulder;
        // Metres off the line against the share of the longer bones: the ragdoll's elbow decides until it nears the line.
        var dir = Vector3.ProjectOnPlane(elbow - shoulder + swivel * longer, line);
        if (dir.sqrMagnitude < 1e-10f)
            return elbow;
        return ArmSwivel
            .ElbowAt(
                shoulder.N(),
                wrist.N(),
                upper * (1f + longer),
                fore * (1f + longer),
                dir.normalized.N(),
                out _
            )
            .U();
    }

    private static void Place(Transform proxy, Transform real, Vector3 grip, Vector3 shift, float s)
    {
        proxy.SetPositionAndRotation(grip + (real.position + shift - grip) * s, real.rotation);
        proxy.localScale = real.lossyScale * s;
    }

    /// <summary>Proxies for both arms once the driver has calibrated the hands. False until it can.</summary>
    private bool Build()
    {
        if (built)
            return true;
        if (character == null || character.refs?.ragdoll == null)
            return false;
        driver = AvatarPoseDriver.Of(character);
        if (driver == null || driver.HandRigOf(true) == null || driver.HandRigOf(false) == null)
            return false;
        skins = character.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        original = new Transform[skins.Length][];
        culling = new (bool, Bounds)[skins.Length];
        for (int i = 0; i < skins.Length; i++)
        {
            original[i] = skins[i].bones;
            culling[i] = (skins[i].updateWhenOffscreen, skins[i].localBounds);
        }
        var parts = character.refs.ragdoll.partDict;
        if (
            !Bind(left, parts, BodypartType.Arm_L, BodypartType.Elbow_L, BodypartType.Hand_L)
            || !Bind(right, parts, BodypartType.Arm_R, BodypartType.Elbow_R, BodypartType.Hand_R)
        )
        {
            // Not this rig: stay at the game's size for good.
            Plugin.Log.LogWarning("[avatar.local] no arm bodyparts, hands drawn at game size");
            enabled = false;
            return false;
        }
        built = true;
        Plugin.Log.LogInfo(
            $"[avatar.local] drawn hands: {proxies.Count} proxy bones over {skins.Length} skinned meshes"
        );
        return true;
    }

    private bool Bind(
        Side side,
        Dictionary<BodypartType, Bodypart> parts,
        BodypartType upper,
        BodypartType fore,
        BodypartType hand
    )
    {
        if (
            !parts.TryGetValue(upper, out var u)
            || !parts.TryGetValue(fore, out var f)
            || !parts.TryGetValue(hand, out var h)
        )
            return false;
        side.Rig = driver.HandRigOf(side.Left);
        side.Upper = u.transform;
        side.Fore = f.transform;
        side.Hand = h.transform;
        side.UpperProxy = Proxy(side.Upper);
        side.UpperArm = new UpperArmProxy(
            side.UpperProxy,
            side.Upper,
            side.Fore,
            original,
            proxyOf
        );
        side.ForeProxy = Proxy(side.Fore);
        side.HandProxy = Proxy(side.Hand);
        var under = new List<Transform>();
        foreach (var bones in original)
        {
            foreach (var b in bones)
            {
                if (b != null && b != side.Hand && b.IsChildOf(side.Hand) && !under.Contains(b))
                    under.Add(b);
            }
        }
        side.Parts = under.ToArray();
        side.PartProxies = new Transform[side.Parts.Length];
        for (int i = 0; i < side.Parts.Length; i++)
            side.PartProxies[i] = Proxy(side.Parts[i]);
        return true;
    }

    private Transform Proxy(Transform real)
    {
        var p = new GameObject("PeakXR.Drawn." + real.name)
        {
            hideFlags = HideFlags.HideAndDontSave,
        }.transform;
        proxies.Add(p);
        proxyOf[real] = p;
        return p;
    }

    /// <summary>Points the skinned meshes at the proxies (<paramref name="on"/>) or back at the real bones. While
    /// on they keep live bounds: the authored ones are a fixed box on the hip that ends about 0.4 m ahead of it at chest
    /// height, so with the eyes 0.3 m ahead of the hip a few millimetres of body drift took the box out of the view and
    /// the eyes dropped both arms, hands in plain sight (#355). The game turns live bounds on itself, but only for the
    /// first character after joining a room (CharacterCustomization.cs:112-119): the airport's, so the island's went
    /// without.</summary>
    private void Swap(bool on)
    {
        if (on == swapped)
            return;
        swapped = on;
        for (int i = 0; i < skins.Length; i++)
        {
            if (skins[i] == null)
                continue;
            if (!on)
            {
                skins[i].bones = original[i];
                skins[i].updateWhenOffscreen = culling[i].Live;
                skins[i].localBounds = culling[i].Box;
                continue;
            }
            skins[i].bones = UpperArmProxy.Swapped(original[i], proxyOf);
            skins[i].updateWhenOffscreen = true;
        }
    }

    private void OnDestroy()
    {
        Swap(false);
        foreach (var p in proxies)
        {
            if (p != null)
                Destroy(p.gameObject);
        }
        if (local == this)
            local = null;
    }
}
