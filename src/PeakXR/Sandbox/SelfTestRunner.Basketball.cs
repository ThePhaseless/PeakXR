using System.Collections;
using PeakXR.Avatar;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>Scripted step for the hand-carried basketball's dribble (vr.570, #210).</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// vr.570 (#210): walking with a hand-carried basketball. The game's dribble condition (move input over 0.5,
    /// grounded, not charging a throw, Basketball.cs:38) holds for the walk, and its routine would drag the drawn ball
    /// to the floor and move <c>defaultPos.y</c> (Basketball.cs:78-79). The ball must stay in the hand. Void when the
    /// condition held for under 0.5 s, since then the walk proves nothing.
    /// </summary>
    IEnumerator BasketballWalkStep(Item prefab)
    {
        if (!AvatarConfig.Instance.RetargetItems)
        {
            stepSkip = "Avatar.RetargetItems off: the game's own hold keeps the dribble";
            yield break;
        }
        var c = Character.localCharacter;
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var ball = HeldItem().GetComponent<Basketball>();
        if (ball == null)
        {
            Fail("held item has no Basketball component");
            yield break;
        }
        var rest = ball.basketballMesh.localPosition;
        float restY = ball.item.defaultPos.y;
        warpedForProp = true;
        bool move = OffLeft;
        Script(move).Stick = new Vector2(0f, 1f);
        float met = 0f,
            worst = 0f,
            worstY = 0f;
        for (float end = Now + 1.5f; Now < end; )
        {
            yield return null;
            if (
                ball.item.itemState == ItemState.Held
                && c.input.movementInput.magnitude > 0.5f
                && c.data.isGrounded
                && !c.refs.items.isChargingThrow
            )
                met += Time.deltaTime;
            worst = Mathf.Max(worst, (ball.basketballMesh.localPosition - rest).magnitude);
            worstY = Mathf.Max(worstY, Mathf.Abs(ball.item.defaultPos.y - restY));
        }
        Script(move).Stick = Vector2.zero;
        if (met < 0.5f)
            Fail(
                $"void: the walk met the game's dribble condition for only {met:0.00} s (not grounded, or the stick never reached the game's move input), so this proves nothing"
            );
        else if (ball.item.itemState != ItemState.Held)
            Fail("the ball left the hand during the walk");
        else if (worst > 0.05f || worstY > 0.01f)
            Fail(
                $"the ball left the hand: mesh {worst:0.000} m off, defaultPos.y moved {worstY:0.000}"
            );
        else
            stepNote =
                $"walked {met:0.00} s under the dribble condition, ball mesh {worst:0.000} m off the hand, defaultPos.y moved {worstY:0.000}";
    }
}
