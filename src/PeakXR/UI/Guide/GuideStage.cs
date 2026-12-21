using System;
using System.Collections;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Sandbox;
using PeakXR.UI.Affordances;
using PeakXR.UI.Controllers;
using PeakXR.UI.Settings;
using PeakXR.UI.World;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using Zorro.UI;
using Zorro.UI.Modal;

namespace PeakXR.UI.Guide;

/// <summary>
/// Plays VR Guide demos beside the settings panel, with the settings previews' timing (<see cref="PreviewClock"/>:
/// a rest of the laser on a row starts it, a click restarts it) and placement (beside the row's right edge, see
/// <see cref="VRTabGrid.RowOuterEdge"/>). The ghost and its caption are built when a demo starts and destroyed
/// when it ends or the tab closes. On the first VR visit to the title it opens the VR setup page once, then offers the
/// practice once, in the game's own yes/no modal with a ghost demo beside the title panel.
/// </summary>
internal sealed class GuideStage : MonoBehaviour
{
    private const float OfferCheckSeconds = 1f;
    private const float OfferSettleSeconds = 3f;

    public static GuideStage Instance { get; private set; }

    private readonly PreviewClock clock = new();
    private readonly Vector3[] corners = new Vector3[4];
    private GhostDemo demo;
    private GuideRow row;
    private GuideRow hoverRow;

    /// <summary>Seconds the laser has rested on <see cref="hoverRow"/>; below 0 when not counting. Kept apart from the
    /// demo clock: a rest that ends without starting a demo must not shorten the one on show.</summary>
    private float hoverDwell = -1f;
    private GameObject caption;
    private TextMeshProUGUI captionText;
    private float nextOfferCheck;
    private float titleSince = -1f;
    private bool offerTried;
    private bool setupTried;
    private GhostDemo offerDemo;
    private MainMenuPageHandler offerHandler;

    /// <summary>The header our offer put in the modal. <see cref="Modal"/> clears the header on every open
    /// (Modal.cs:71, Destroy at frame end), so another modal replacing ours leaves this null.</summary>
    private static GameObject offerHeader;

    /// <summary>The practice offer is the modal on show: our header is alive and the modal is open.</summary>
    internal static bool OfferOpen => offerHeader != null && Modal.IsOpen;

    /// <summary>The demo on show, for the self-test; null when none.</summary>
    public GhostDemo Demo => demo;

    /// <summary>Why the last demo ended or did not start, for the self-test note; null while none did.</summary>
    public string LastStop { get; private set; }

    private void Awake() => Instance = this;

    private void OnDestroy()
    {
        End();
        HideOffer();
        if (Instance == this)
            Instance = null;
    }

    private void OnDisable() => End();

    public void Hover(GuideRow target, bool enter)
    {
        if (enter)
        {
            hoverRow = target;
            hoverDwell = 0f;
        }
        else if (hoverRow == target)
        {
            hoverRow = null;
            hoverDwell = -1f;
        }
    }

    /// <summary>Starts <paramref name="target"/>'s demo for <paramref name="loops"/> loops beside its row.</summary>
    public void Play(GuideRow target, int loops)
    {
        if (!VRSession.Active || target.Cell == null)
        {
            LastStop =
                $"{target.Topic} not started (VR {VRSession.Active}, row shown {target.Cell != null})";
            Plugin.Log.LogDebug("[ui.guide] demo " + LastStop);
            return;
        }
        hoverDwell = -1f;
        row = target;
        if (demo == null || !demo.Alive)
            demo = new GhostDemo("PeakXR_GuideDemo", transform);
        demo.Play(target.Topic);
        float seconds = GuideTable.Get(target.Topic).Loop * loops;
        clock.Play(seconds);
        FillCaption(target);
        Plugin.Log.LogDebug($"[ui.guide] demo {target.Topic} started for {seconds:0.0} s");
    }

    private void Update()
    {
        clock.Tick(Time.unscaledDeltaTime);
        if (hoverDwell >= 0f && (hoverDwell += Time.unscaledDeltaTime) >= PreviewClock.HoverDwell)
        {
            hoverDwell = -1f;
            // Resting on the row already playing leaves it running.
            if (hoverRow != null && (hoverRow != row || demo == null))
                Play(hoverRow, GuideRows.DemoLoops);
        }
        CheckOffer();
        TickOffer(Time.unscaledDeltaTime);
        // The comfort-first view lasts while its menu is open; closing the settings returns the tab to normal.
        if (
            GuideRows.ComfortFirst && (GuideRows.Menu == null || !GuideRows.Menu.isActiveAndEnabled)
        )
            GuideRows.ComfortFirst = false;
        // Leaving the setup page by any route counts as done: its choices applied as they were made.
        if (VRTab.SetupFilled && !VRTab.SetupOnShow)
            VRTab.MarkSetupDone();

        var rig = VRRig.Instance;
        var cell = row != null ? row.Cell : null;
        if (demo == null)
            return;
        string stop =
            !clock.Active ? "its loops ran out"
            : !VRSession.Active ? "VR stopped"
            : rig == null || rig.Head == null ? "no rig"
            : cell == null ? "its row was removed"
            : !cell.gameObject.activeInHierarchy ? "its row was hidden"
            : null;
        if (stop != null)
        {
            LastStop = $"{demo.Topic} ended: {stop}";
            Plugin.Log.LogDebug("[ui.guide] demo " + LastStop);
            End();
            return;
        }
        Place((RectTransform)cell.transform, rig.Head.position);
        demo.Tick(Time.unscaledDeltaTime, clock.Alpha, rig.Head);
        if (captionText != null)
            captionText.alpha = clock.Alpha;
    }

    /// <summary>The ghost stands beside the row's outer edge (<see cref="VRTabGrid.RowOuterEdge"/>), a little toward the
    /// viewer, facing the way you face.</summary>
    private void Place(RectTransform cell, Vector3 viewer)
    {
        VRTabGrid.RowOuterEdge(cell, corners, out var edge, out var outward);
        var facing = Vector3.ProjectOnPlane(cell.forward, Vector3.up);
        if (facing.sqrMagnitude < 1e-4f)
            facing = Vector3.forward;
        var eye = edge + outward * 0.3f + Vector3.up * 0.15f - cell.forward * 0.08f;
        demo.Root.SetPositionAndRotation(eye, Quaternion.LookRotation(facing, Vector3.up));
        if (caption != null)
        {
            var at = eye + Vector3.down * 0.6f;
            caption.transform.SetPositionAndRotation(at, cell.rotation);
            caption.transform.localScale =
                Vector3.one * CaptionScale(at, viewer, CaptionMetersPerPixel);
        }
    }

    private const float CaptionPixels = 30f;
    private const float CaptionMetersPerPixel = 0.001f;

    /// <summary>Canvas scale for <see cref="CaptionPixels"/> text designed at <paramref name="metersPerPixel"/>, seen
    /// at <paramref name="at"/> from <paramref name="viewer"/>: grown until its em meets
    /// <see cref="ReadableText.MinDegrees"/>, then by <c>UI.TextScale</c> like every other text the mod places.</summary>
    private static float CaptionScale(Vector3 at, Vector3 viewer, float metersPerPixel)
    {
        var ui = UIWorldFeature.Settings;
        float textScale = ReadableText.Scale(ui != null ? ui.TextScale.Value : 1f);
        float grow = ReadableText.Grow(
            CaptionPixels * metersPerPixel,
            Vector3.Distance(at, viewer),
            float.MaxValue
        );
        return metersPerPixel * grow * textScale;
    }

    private void FillCaption(GuideRow target)
    {
        // Text is optional: shown only with UI.ActionHintText, like the refusal labels.
        if (AffordanceFeature.ActionHintText == null || !AffordanceFeature.ActionHintText.Value)
            return;
        if (caption == null)
        {
            caption = new GameObject("PeakXR_GuideCaption", typeof(RectTransform));
            caption.transform.SetParent(transform, false);
            WorldSign(caption);
            ((RectTransform)caption.transform).sizeDelta = new Vector2(520f, 90f);
            caption.transform.localScale = Vector3.one * CaptionMetersPerPixel;
            captionText = caption.AddComponent<TextMeshProUGUI>();
            captionText.fontSize = CaptionPixels;
            captionText.alignment = TextAlignmentOptions.Center;
            captionText.raycastTarget = false;
            var label = target.Cell != null ? target.Cell.m_text : null;
            if (label != null)
                captionText.font = label.font;
        }
        captionText.text = GuideTable.Caption(
            target.Topic,
            VRInput.OffHandLeft,
            ControllerGhosts.PrintedGlyph(VRControl.Secondary, VRInput.OffHandLeft)
        );
    }

    private void End()
    {
        clock.Stop();
        demo?.Destroy();
        demo = null;
        if (caption != null)
            Destroy(caption);
        caption = null;
        captionText = null;
        row = null;
    }

    // ---- the first-run setup and the once-only offer ----

    /// <summary>Once a second until both are done: when VR has stayed a moment on the title's main page, the next
    /// first-run step (<see cref="FirstRun.Next"/>): the setup page, then the offer. The setup is tried once per launch
    /// and marked done only when left; the offer is marked only when answered (accept or dismiss), so leaving the title
    /// without answering offers it again next launch. Test launches get neither.</summary>
    private void CheckOffer()
    {
        if (offerTried || Time.unscaledTime < nextOfferCheck)
            return;
        nextOfferCheck = Time.unscaledTime + OfferCheckSeconds;
        var offered = GuideFeature.Offered;
        var setupDone = GuideFeature.SetupDone;
        if (offered == null || setupDone == null || (offered.Value && setupDone.Value))
        {
            offerTried = true;
            return;
        }
        var handler = VRSession.Active ? MainPage() : null;
        var step = FirstRun.Next(
            VRSession.Active,
            FeatureManager.IsActive<SelfTestFeature>() || FeatureManager.IsActive<MpTestFeature>(),
            handler != null,
            setupDone.Value,
            offered.Value
        );
        if (step == FirstRunStep.None)
        {
            titleSince = -1f;
            return;
        }
        if (titleSince < 0f)
            titleSince = Time.unscaledTime;
        if (Time.unscaledTime - titleSince < OfferSettleSeconds)
            return;
        if (step == FirstRunStep.Setup)
        {
            // A setup that could not open waits for the next launch, and so does the offer after it.
            if (setupTried || Modal.IsOpen)
                return;
            setupTried = true;
            StartCoroutine(OpenSetup(handler));
            return;
        }
        offerTried = true;
        ShowOffer(handler);
    }

    /// <summary>The title's settings on the VR tab's setup page, the way <see cref="OpenPractice"/> opens them.</summary>
    private static IEnumerator OpenSetup(MainMenuPageHandler handler)
    {
        if (handler == null)
            yield break;
        // MainMenuMainPage.SettingsClicked (MainMenuMainPage.cs:218) does the same transition.
        var page = handler.TransistionToPage<MainMenuSettingsPage>(new SetActivePageTransistion());
        yield return null;
        VRTab.Nav.Open(SettingCatalog.SetupPage);
        VRTab.SetupFirstRun = true;
        if (OpenVRTab(page != null ? page.SharedSettingsMenu : null))
        {
            Plugin.Log.LogInfo("[ui.guide] opened the VR setup (first VR launch)");
            yield break;
        }
        VRTab.Nav.Open(SettingCatalog.MainPage);
        VRTab.SetupFirstRun = false;
        Plugin.Log.LogWarning("[ui.guide] could not open the VR tab for the setup");
    }

    private static MainMenuPageHandler MainPage()
    {
        if (!GuideScene.Title || LoadingScreenHandler.loading)
            return null;
        var handler = FindAnyObjectByType<MainMenuPageHandler>();
        return IsMainPage(handler) ? handler : null;
    }

    private static bool IsMainPage(MainMenuPageHandler handler) =>
        handler != null
        && handler.currentPage is MainMenuMainPage page
        && page.gameObject.activeInHierarchy;

    /// <summary>
    /// Opens the practice offer in the game's yes/no modal (Modal.cs:39), which ui.world already shows in the world and
    /// the laser, poke and gamepad answer. False, and nothing opens, while any modal is open: ours would replace it.
    /// </summary>
    internal static bool OpenOffer(Action onYes, Action onNo)
    {
        if (Modal.IsOpen)
            return false;
        Modal.OpenYesNoModal(
            new DefaultHeaderModalOption("VR practice", "Practise the VR controls?"),
            "Not now",
            "Practise",
            onNo,
            onYes,
            () => offerHeader = null
        );
        // The header's last child is ours: the old children are destroyed only at frame end (ClearChildren).
        var hp = Modal.Instance.headerParent;
        offerHeader = hp.GetChild(hp.childCount - 1).gameObject;
        return true;
    }

    /// <summary>
    /// The offer: the game's yes/no modal, and beside the title panel a ghost reaching for an apple, the "what this
    /// is" picture. Not shown while another modal is open; <see cref="CheckOffer"/> tries again a second later.
    /// </summary>
    private void ShowOffer(MainMenuPageHandler handler)
    {
        var rig = VRRig.Instance;
        if (rig == null || rig.Head == null || !OpenOffer(AcceptOffer, DismissOffer))
        {
            offerTried = false;
            return;
        }
        offerHandler = handler;
        var canvas = handler.GetComponentInParent<Canvas>();
        var panel = canvas != null ? (RectTransform)canvas.rootCanvas.transform : null;
        Vector3 edge,
            right;
        if (panel != null)
            VRTabGrid.RowOuterEdge(panel, corners, out edge, out right);
        else
        {
            edge = handler.transform.position;
            right = handler.transform.right;
        }
        right = Vector3.ProjectOnPlane(right, Vector3.up).normalized;
        var facing = Vector3.Cross(right, Vector3.up);
        var toPanel = Vector3.ProjectOnPlane(edge - rig.Head.position, Vector3.up);
        if (Vector3.Dot(facing, toPanel) < 0f)
            facing = -facing;
        offerDemo = new GhostDemo("PeakXR_GuideOffer", transform);
        offerDemo.Play(GuideTopic.Grab);
        offerDemo.Root.SetPositionAndRotation(
            edge + right * 0.3f + Vector3.up * 0.15f,
            Quaternion.LookRotation(facing, Vector3.up)
        );
        Plugin.Log.LogInfo("[ui.guide] offered the VR practice (first VR launch)");
    }

    private void AcceptOffer()
    {
        GuideFeature.Offered.Value = true;
        CueAudio.Play(CueSound.WouldWork, CuePoint(), 1f);
        var handler = offerHandler;
        HideOffer();
        // The setup page just asked turning and seated: start the practice without asking again.
        if (VRTab.SetupSeenThisLaunch)
        {
            var entry = PracticeRun.Entry();
            if (entry != PracticeEntry.Refused && PracticeRun.Begin(entry))
                return;
        }
        StartCoroutine(OpenPractice(handler));
    }

    private void DismissOffer()
    {
        GuideFeature.Offered.Value = true;
        CueAudio.Play(CueSound.Notice, CuePoint(), 0.6f);
        Plugin.Log.LogInfo("[ui.guide] practice offer dismissed");
        HideOffer();
    }

    /// <summary>Where the answer's cue sounds: the ghost beside the panel, or in front of the eyes without it.</summary>
    private Vector3 CuePoint()
    {
        if (offerDemo != null && offerDemo.Alive)
            return offerDemo.Root.position;
        var rig = VRRig.Instance;
        return rig != null && rig.Head != null
            ? rig.Head.position + rig.Head.forward * 0.6f
            : Vector3.zero;
    }

    private void TickOffer(float dt)
    {
        if (offerDemo == null)
            return;
        var rig = VRRig.Instance;
        // Gone as soon as the player moves on (another page, a load, leaving the title), or when another modal
        // replaced ours unanswered.
        if (
            rig == null
            || rig.Head == null
            || !VRSession.Active
            || !GuideScene.Title
            || LoadingScreenHandler.loading
            || !IsMainPage(offerHandler)
            || !OfferOpen
        )
        {
            HideOffer();
            return;
        }
        offerDemo.Tick(dt, 1f, rig.Head);
    }

    private void HideOffer()
    {
        offerDemo?.Destroy();
        offerDemo = null;
        offerHandler = null;
        if (OfferOpen)
            Modal.CloseModal();
    }

    /// <summary>Accepted: the title settings on the VR tab's comfort-first practice view, as the Practice row opens it.</summary>
    private static IEnumerator OpenPractice(MainMenuPageHandler handler)
    {
        if (handler == null)
            yield break;
        // MainMenuMainPage.SettingsClicked (MainMenuMainPage.cs:218) does the same transition.
        var page = handler.TransistionToPage<MainMenuSettingsPage>(new SetActivePageTransistion());
        yield return null;
        GuideRows.ComfortFirst = true;
        if (!OpenVRTab(page != null ? page.SharedSettingsMenu : null))
        {
            GuideRows.ComfortFirst = false;
            Plugin.Log.LogWarning("[ui.guide] could not open the VR tab for the practice");
        }
    }

    /// <summary>Selects the VR tab of <paramref name="menu"/> and fills it again in the current view.</summary>
    public static bool OpenVRTab(SharedSettingsMenu menu)
    {
        if (menu == null || UISettingsFeature.TabsRef == null)
            return false;
        var tabs = UISettingsFeature.TabsRef(menu);
        if (tabs == null)
            return false;
        foreach (var b in tabs.buttons)
        {
            if (b == null || b.category != VRTab.Category)
                continue;
            tabs.Select(b);
            // Select does nothing when the tab is already selected; refill it for the new view either way.
            menu.ShowSettings(VRTab.Category);
            return true;
        }
        return false;
    }

    /// <summary>A caption sign in the world, sorted over the world's transparents like converted menus
    /// (<see cref="DrawOrder.WorldUi"/>) so smoke or glass nearer by centre never blends over its text.</summary>
    internal static void WorldSign(GameObject go)
    {
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = DrawOrder.WorldUi;
    }
}
