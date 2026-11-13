namespace PeakXR.Core.Tests;

public class PivotLedgerTests
{
    const float Step = 1f / 50f;

    public enum Drawn
    {
        AtOnce,
        OverOneStep,
        AFrameLate,
    }

    public static TheoryData<Drawn, int> Ways()
    {
        var data = new TheoryData<Drawn, int>();
        foreach (var way in new[] { Drawn.AtOnce, Drawn.OverOneStep, Drawn.AFrameLate })
        {
            foreach (int hz in new[] { 25, 72, 90, 144 })
                data.Add(way, hz);
        }
        return data;
    }

    /// <summary>
    /// A 0.23 m pivot queued at the first physics step and applied in 0.05 m pieces at 50 Hz, with the root drawing
    /// each piece the given way at <paramref name="hz"/> render frames. Each frame reports the root's drawn travel, the
    /// ledger's rigid shift, the root drawn so far and what the queue and ledger still owe.
    /// </summary>
    static void Run(Drawn way, int hz, Action<int, Vector2, Vector2, Vector2, Vector2, float> frame)
    {
        var queue = new PivotQueue();
        var ledger = new PivotLedger();
        var shift = new Vector2(0.138f, -0.184f);
        var pieces = new System.Collections.Generic.List<(float at, int frame, Vector2 piece)>();
        float frameDt = 1f / hz;
        float nextStep = 0f;
        var drawnBefore = Vector2.Zero;
        for (int f = 0; f < hz / 2; f++)
        {
            float now = f * frameDt;
            while (nextStep <= now + 1e-6f)
            {
                var queued = pieces.Count == 0 ? shift : Vector2.Zero;
                queue.Step(nextStep, queued, true, false, out var piece);
                if (piece != Vector2.Zero)
                {
                    ledger.Book(piece, nextStep);
                    pieces.Add((nextStep, f, piece));
                }
                nextStep += Step;
            }

            var drawn = Vector2.Zero;
            foreach (var (at, bookedFrame, piece) in pieces)
            {
                drawn += way switch
                {
                    Drawn.AtOnce => piece,
                    Drawn.OverOneStep => piece * Math.Clamp((now - at) / Step, 0f, 1f),
                    _ => f > bookedFrame ? piece : Vector2.Zero,
                };
            }
            var travel = drawn - drawnBefore;
            drawnBefore = drawn;
            var rigid = ledger.Draw(travel, now, out float dropped);
            frame(f, travel, rigid, drawn, queue.Pending + ledger.Outstanding, dropped);
        }
        Assert.Equal(0, ledger.Drops);
        Assert.True(ledger.Outstanding.Length() < 1e-6f, $"left {ledger.Outstanding}");
        Assert.True((drawnBefore - shift).Length() < 1e-5f, $"drew {drawnBefore}");
    }

    [Theory]
    [MemberData(nameof(Ways))]
    public void TheViewNeverMoves_WhateverWayThePieceIsDrawn(Drawn way, int hz)
    {
        // The goal rides the root and the anchor moves by the rigid shift, so the view steps by their difference.
        Run(
            way,
            hz,
            (f, travel, rigid, _, _, dropped) =>
            {
                var viewStep = travel - rigid;
                Assert.True(
                    viewStep.Length() <= 1e-5f,
                    $"frame {f}: view stepped {viewStep.Length()}"
                );
                Assert.Equal(0f, dropped);
            }
        );
    }

    [Theory]
    [MemberData(nameof(Ways))]
    public void TheDebtStaysContinuous(Drawn way, int hz)
    {
        // D0 = N - S - P - L: S rides the drawn root, P is what the queue owes and L what the ledger owes.
        var neck = new Vector2(0.31f, 0.4f);
        var shift = new Vector2(0.138f, -0.184f);
        var before = neck - shift;
        Run(
            way,
            hz,
            (f, _, _, drawn, owed, _) =>
            {
                var debt = neck - drawn - owed;
                Assert.True(
                    Vector2.Distance(before, debt) <= 1e-4f,
                    $"frame {f}: debt {debt} moved from {before}"
                );
            }
        );
    }

    [Fact]
    public void WhatTheBodyNeverShows_IsDroppedAfterATenthOfASecond_AndTheViewStays()
    {
        var ledger = new PivotLedger();
        ledger.Book(new Vector2(0.05f, 0f), 1f);
        var rigid = ledger.Draw(new Vector2(0.03f, 0f), 1.02f, out float dropped);
        TestUtil.Near(0.03f, rigid.X, 1e-6f);
        Assert.Equal(0f, dropped);

        rigid = ledger.Draw(Vector2.Zero, 1.09f, out dropped);
        Assert.Equal(Vector2.Zero, rigid);
        Assert.Equal(0f, dropped);
        TestUtil.Near(0.02f, ledger.Outstanding.X, 1e-6f);

        rigid = ledger.Draw(Vector2.Zero, 1.1f, out dropped);
        Assert.Equal(Vector2.Zero, rigid); // the view stays: nothing drawn, nothing shifted
        TestUtil.Near(0.02f, dropped, 1e-6f);
        Assert.Equal(Vector2.Zero, ledger.Outstanding);
        Assert.Equal(1, ledger.Drops);

        // A late draw after the drop is the absorb's, not the ledger's.
        Assert.Equal(Vector2.Zero, ledger.Draw(new Vector2(0.02f, 0f), 1.12f, out _));
    }

    [Fact]
    public void TravelAcrossThePiece_IsLeftToTheAbsorb()
    {
        var ledger = new PivotLedger();
        ledger.Book(new Vector2(0.05f, 0f), 0f);
        var rigid = ledger.Draw(new Vector2(0.03f, 0.04f), 0.01f, out _);
        TestUtil.Near(new Vector3(0.03f, 0f, 0f), new Vector3(rigid, 0f), 1e-6f);

        // Past |L| the rest of the travel is left over; against L nothing is drawn.
        rigid = ledger.Draw(new Vector2(0.08f, 0f), 0.02f, out _);
        TestUtil.Near(new Vector3(0.02f, 0f, 0f), new Vector3(rigid, 0f), 1e-6f);
        ledger.Book(new Vector2(0.05f, 0f), 0.04f);
        Assert.Equal(Vector2.Zero, ledger.Draw(new Vector2(-0.02f, 0f), 0.05f, out _));
        TestUtil.Near(0.05f, ledger.Outstanding.X, 1e-6f);
    }

    [Fact]
    public void Settle_DrawsTheWholeOutstanding()
    {
        var ledger = new PivotLedger();
        ledger.Book(new Vector2(0f, -0.04f), 0f);
        ledger.Settle();
        Assert.Equal(Vector2.Zero, ledger.Outstanding);
        Assert.Equal(0, ledger.Drops);
        Assert.Equal(Vector2.Zero, ledger.Draw(new Vector2(0f, -0.04f), 0.02f, out float dropped));
        Assert.Equal(0f, dropped);
    }

    [Fact]
    public void Reset_ClearsTheOutstandingWithoutADrop()
    {
        var ledger = new PivotLedger();
        ledger.Book(new Vector2(0.05f, 0f), 0f);
        ledger.Reset();
        Assert.Equal(Vector2.Zero, ledger.Outstanding);
        Assert.Equal(Vector2.Zero, ledger.Draw(Vector2.Zero, 1f, out float dropped));
        Assert.Equal(0f, dropped);
        Assert.Equal(0, ledger.Drops);
    }
}
