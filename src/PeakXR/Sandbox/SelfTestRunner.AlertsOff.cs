using System.Collections;
using PeakXR.UI.Affordances;
using PeakXR.UI.Spatial;
using UnityEngine;

namespace PeakXR.Sandbox;

internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// ui.05b (#402 F57): with <c>UI.StatusAlerts</c> off (back after the step, a timeout too) and stamina full, a
    /// stamina refusal (<c>Affordance.DenyStamina</c>, which raises the wrist pulse) must leave no pulse behind: once
    /// alerts are on again, <c>HudSplit.WristPulse</c> stays 0 for 1 s. Then, as the control that the pulse can show,
    /// a refusal with alerts on pulses the wrist within 1.5 s (else the step fails as setup). Red when
    /// <c>StatusAlerts.Release</c> keeps the raise, so the old refusal pulses the bar when alerts come back.
    /// </summary>
    IEnumerator RefusalPulseOffStep()
    {
        var alerts = SpatialFeature.Settings?.StatusAlerts;
        var c = Character.localCharacter;
        if (alerts == null || c == null)
        {
            stepSkip = alerts == null ? "ui.spatial not installed" : "no character";
            yield break;
        }
        if (!Affordance.Enabled)
        {
            Fail("setup: ui.affordance is not enabled, so no refusal can raise the pulse");
            yield break;
        }
        bool was = alerts.Value;
        OnRestore(() => alerts.Value = was);
        c.data.currentStamina = c.GetMaxStamina();
        alerts.Value = false;
        yield return Wait(0.3f);
        Affordance.ResetGate();
        Affordance.DenyStamina(DomLeft);
        yield return Wait(0.3f);
        alerts.Value = true;
        float peak = 0f;
        for (float start = Now; Now - start < 1f; )
        {
            yield return null;
            peak = Mathf.Max(peak, UI.World.HudSplit.WristPulse);
        }
        Affordance.ResetGate();
        Affordance.DenyStamina(DomLeft);
        float control = 0f;
        for (float start = Now; Now - start < 1.5f && control <= 0f; )
        {
            yield return null;
            control = Mathf.Max(control, UI.World.HudSplit.WristPulse);
        }
        var note = F(
            $"refusal with UI.StatusAlerts off, then alerts on: wrist pulse peak {peak:0.00} over 1 s; a refusal with alerts on pulsed {control:0.00}"
        );
        if (peak > 0f)
            Fail(
                "a stamina refusal made while alerts were off pulsed the wrist once they came back: "
                    + note
            );
        else if (!(control > 0f))
            Fail(
                "setup: a refusal with alerts on did not pulse the wrist either, so the clause proves nothing: "
                    + note
            );
        else
            Note(note);
    }
}
