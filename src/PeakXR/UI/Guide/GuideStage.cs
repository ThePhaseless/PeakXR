using System;
using System.Collections;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Sandbox;
using PeakXR.UI.Affordances;
using PeakXR.UI.Settings;
using PeakXR.VR;
using UnityEngine;
using Zorro.UI;
using Zorro.UI.Modal;

namespace PeakXR.UI.Guide;

/// <summary>
/// The first run: on the first VR visit to the title it opens the VR setup page once, then offers the training island once,
/// in the game's own yes/no modal.
/// </summary>
internal sealed class GuideStage : MonoBehaviour
{
    private const float OfferCheckSeconds = 1f;
    private const float OfferSettleSeconds = 3f;

    public static GuideStage Instance { get; private set; }

    private float nextOfferCheck;
    private float titleSince = -1f;
    private bool offerTried;
    private bool setupTried;

    /// <summary>Our offer was opened and neither answered nor taken away; <see cref="offerHandler"/> is the title page it
    /// was made on.</summary>
    private bool offering;
    private MainMenuPageHandler offerHandler;

    /// <summary>The header our offer put in the modal. <see cref="Modal"/> clears the header on every open
    /// (Modal.cs:71, Destroy at frame end), so another modal replacing ours leaves this null.</summary>
    private static GameObject offerHeader;

    /// <summary>The island's offer is the modal on show: our header is alive and the modal is open.</summary>
    internal static bool OfferOpen => offerHeader != null && Modal.IsOpen;

    private void Awake() => Instance = this;

    private void OnDestroy()
    {
        HideOffer();
        if (Instance == this)
            Instance = null;
    }

    private void Update()
    {
        CheckOffer();
        TickOffer();
        // Leaving the setup page by any route counts as done: its choices applied as they were made.
        if (VRTab.SetupFilled && !VRTab.SetupOnShow)
            VRTab.MarkSetupDone();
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

    /// <summary>The title's settings on the VR setup.</summary>
    private static IEnumerator OpenSetup(MainMenuPageHandler handler)
    {
        if (handler == null)
            yield break;
        // MainMenuMainPage.SettingsClicked (MainMenuMainPage.cs:218) does the same transition.
        var page = handler.TransistionToPage<MainMenuSettingsPage>(new SetActivePageTransistion());
        yield return null;
        VRTab.Place.View = SettingsView.Setup;
        VRTab.SetupFirstRun = true;
        if (OpenVRTab(page != null ? page.SharedSettingsMenu : null))
        {
            Plugin.Log.LogInfo("[ui.guide] opened the VR setup (first VR launch)");
            yield break;
        }
        VRTab.Place.View = SettingsView.All;
        VRTab.SetupFirstRun = false;
        Plugin.Log.LogWarning("[ui.guide] could not open the settings for the setup");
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
    /// Opens the island's offer in the game's yes/no modal (Modal.cs:39), which ui.world already shows in the world and
    /// the laser, poke and gamepad answer. False, and nothing opens, while any modal is open: ours would replace it.
    /// </summary>
    internal static bool OpenOffer(Action onYes, Action onNo)
    {
        if (Modal.IsOpen)
            return false;
        Modal.OpenYesNoModal(
            new DefaultHeaderModalOption(
                Loc.Text("PEAKXR_TRAINING_ISLAND", LessonTable.Island),
                Loc.Text("PEAKXR_TRAINING_OFFER", LessonTable.Offer)
            ),
            Loc.Text("PEAKXR_TRAINING_OFFER_NO", LessonTable.OfferNo),
            Loc.Text("PEAKXR_TRAINING_OFFER_YES", LessonTable.OfferYes),
            onNo,
            onYes,
            () => offerHeader = null
        );
        // The header's last child is ours: the old children are destroyed only at frame end (ClearChildren).
        var hp = Modal.Instance.headerParent;
        offerHeader = hp.GetChild(hp.childCount - 1).gameObject;
        return true;
    }

    /// <summary>Not shown while another modal is open; <see cref="CheckOffer"/> tries again a second later.</summary>
    private void ShowOffer(MainMenuPageHandler handler)
    {
        if (!OpenOffer(AcceptOffer, DismissOffer))
        {
            offerTried = false;
            return;
        }
        offering = true;
        offerHandler = handler;
        Plugin.Log.LogInfo("[ui.guide] offered the training island (first VR launch)");
    }

    private void AcceptOffer()
    {
        GuideFeature.Offered.Value = true;
        HideOffer();
        if (TrainingRun.Begin(null))
        {
            CueAudio.Play(CueSound.WouldWork, TrainingRun.InFront(), 1f);
            return;
        }
        Plugin.Log.LogWarning("[ui.guide] the training island could not start from its offer");
        CueAudio.Play(CueSound.Refused, TrainingRun.InFront(), 1f);
    }

    private void DismissOffer()
    {
        GuideFeature.Offered.Value = true;
        CueAudio.Play(CueSound.Notice, TrainingRun.InFront(), 0.6f);
        Plugin.Log.LogInfo("[ui.guide] training island offer dismissed");
        HideOffer();
    }

    /// <summary>Takes the offer away as soon as the player moves on (another page, a load, leaving the title), or when
    /// another modal replaced it unanswered.</summary>
    private void TickOffer()
    {
        if (
            offering
            && (
                !VRSession.Active
                || !GuideScene.Title
                || LoadingScreenHandler.loading
                || !IsMainPage(offerHandler)
                || !OfferOpen
            )
        )
            HideOffer();
    }

    private void HideOffer()
    {
        offering = false;
        offerHandler = null;
        if (OfferOpen)
            Modal.CloseModal();
    }

    /// <summary>Shows our settings in <paramref name="menu"/>, an open one, in the current view; false when it has
    /// none.</summary>
    public static bool OpenVRTab(SharedSettingsMenu menu) =>
        VRTab.Show(menu, SettingCatalog.GuidePage);

    /// <summary>A sign in the world, sorted over the world's transparents like converted menus
    /// (<see cref="DrawOrder.WorldUi"/>) so smoke or glass nearer by centre never blends over its text.</summary>
    internal static void WorldSign(GameObject go)
    {
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = DrawOrder.WorldUi;
    }
}
