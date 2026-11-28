using MinionMirage;

var kanE = new TravelCompanion(73, (nint)0x1000, DrawEnabled: true);
var merlwyb = new TravelCompanion(72, (nint)0x2000, DrawEnabled: true);
var travel = new CompanionTravel();

void Check(CompanionTravelRecovery? actual, CompanionTravelRecovery? expected, string scenario)
{
    if (actual != expected)
        throw new InvalidOperationException($"{scenario}: expected {expected}, got {actual}");
}

void Start(TravelCompanion companion)
{
    travel.Reset();
    Check(travel.Observe(132, false, true, companion, true), null, "ordinary frame");
}

Start(kanE);
Check(travel.Observe(132, true, false, null, false), null, "actor disappears on departure");
Check(travel.Observe(144, true, false, null, false), null, "destination during loading");
Check(travel.Observe(144, false, false, null, false), null, "local player still unavailable");
Check(travel.Observe(144, false, true, null, false), new(73, false), "same variant recreated on arrival");
Check(travel.Observe(144, false, true, null, false), null, "no retry during idle frames");

Start(merlwyb);
var drawingSceneBeforeTransfer = travel.DrawingScene;
Require(drawingSceneBeforeTransfer is not null, "appearance redraw ownership can be recorded in a ready scene");
Check(travel.Observe(132, true, false, null, false), null, "same-territory transfer starts");
Require(travel.DrawingScene is null, "appearance redraw ownership ends when travel starts");
Check(travel.Observe(132, false, true, null, false), new(72, false), "same-territory transfer completes");
Require(travel.DrawingScene is not null && travel.DrawingScene != drawingSceneBeforeTransfer,
    "same-territory arrival cannot reuse the departing scene's redraw ownership");

Start(kanE);
Check(travel.Observe(144, false, false, null, false), null, "territory change before player returns");
Check(travel.Observe(144, false, true, kanE, true), null, "game already restored the companion");

Start(kanE);
Check(travel.Observe(144, false, false, null, false), null, "territory changes while the player is absent");
Check(travel.Observe(144, false, true, null, false), new(73, false), "missing actor after territory-only signal");

Start(kanE);
travel.Observe(132, true, false, null, false);
Check(travel.Observe(144, false, true, kanE with { DrawEnabled = false }, true),
    new(73, true), "existing hidden companion only needs drawing");

var hiddenKanE = kanE with { DrawEnabled = false };
Start(hiddenKanE);
travel.Observe(132, true, false, null, false);
Check(travel.Observe(144, false, true, null, false), new(73, false, WasDrawn: false),
    "a summoned but temporarily hidden companion is recorded before travel");

Start(hiddenKanE);
travel.CancelForAction(new AcceptedCompanionAction(hiddenKanE));
travel.Observe(132, false, true, hiddenKanE, true);
travel.Observe(132, true, false, null, false);
Check(travel.Observe(144, false, true, null, false), null,
    "an accepted return cancels recovery of a summoned but hidden companion");

Start(kanE);
travel.Observe(132, true, false, null, false);
Check(travel.Observe(144, false, true, null, true), null, "occupied native companion slot");

Start(kanE);
travel.Observe(132, true, false, null, false);
Check(travel.Observe(144, false, true, merlwyb, true), null, "different companion already present");

Start(kanE);
travel.CancelForAction(new AcceptedCompanionAction(kanE));
travel.Observe(132, false, true, kanE, true);
travel.Observe(132, true, false, null, false);
Check(travel.Observe(144, false, true, null, false), null, "accepted return before departure with old actor still drawn");

Start(kanE);
travel.CancelForAction(new AcceptedCompanionAction(merlwyb));
travel.Observe(132, false, true, merlwyb, true);
travel.Observe(132, true, false, null, false);
Check(travel.Observe(144, false, true, null, false), null, "return uses the actor that replaced the last scanned one");

Start(kanE);
travel.Observe(132, true, false, null, false);
travel.CancelForAction(new AcceptedCompanionAction(kanE, LocalSummonRow: 72));
Check(travel.Observe(144, false, true, null, false), null, "accepted switch cancels pending restoration");
travel.Observe(144, false, true, merlwyb, true);
travel.Observe(144, true, false, null, false);
Check(travel.Observe(132, false, true, null, false), new(72, false), "next transfer uses the newer companion");

Start(kanE);
travel.CancelForAction(new AcceptedCompanionAction(kanE, LocalSummonRow: 73));
travel.Observe(132, false, true, kanE, true);
travel.Observe(132, true, false, null, false);
Check(travel.Observe(144, false, true, null, false), new(73, false), "intentional same-row local summon stays eligible");

Start(kanE);
Check(travel.Observe(132, false, true, null, false), null, "loss outside a transfer causes no recreation");
travel.Observe(132, true, false, null, false);
Check(travel.Observe(144, false, true, null, false), null, "already returned on departure");

Start(kanE);
travel.Observe(132, true, false, null, false);
travel.Reset();
Check(travel.Observe(144, false, true, null, false), null, "logout clears pending restoration");

Console.WriteLine("Companion travel regression tests passed.");

var selection = new NativeCompanionSelection();
var ysayle = new TravelCompanion(145, (nint)0x1000, DrawEnabled: true);

void Require(bool condition, string scenario)
{
    if (!condition)
        throw new InvalidOperationException(scenario);
}

selection.Observe(new AcceptedCompanionAction(null, NativeRequestedRow: 145), 132, true, false);
selection.Observe(null, 132, true, true);
Require(!selection.AllowsAcquisition(98), "a transient Minfilia row must not start the requested Ysayle conversion");
Require(!selection.CompleteAcquisition(98), "a different row must not complete an accepted summon");
Require(selection.AllowsAcquisition(145) && selection.CompleteAcquisition(145),
    "the requested actor can start the initial native appearance change");
Require(selection.AllowsAcquisition(98), "a completed summon no longer restricts new actors");

selection.Observe(new AcceptedCompanionAction(ysayle, NativeRequestedRow: 248), 132, true, true);
Require(!selection.AllowsAcquisition(145) && selection.AllowsAcquisition(248),
    "a switch uses the requested row independently of the previous actor");
selection.Observe(new AcceptedCompanionAction(null, NativeRequestedRow: 294), 132, true, false);
Require(!selection.AllowsAcquisition(248) && selection.CompleteAcquisition(294),
    "a newer accepted native summon replaces the previous selection");

selection.Observe(new AcceptedCompanionAction(ysayle, NativeRequestedRow: 145), 132, true, true);
Require(!selection.AllowsAcquisition(98), "a different row must not start a conversion during the native return");
selection.Observe(null, 132, true, false);
Require(selection.AllowsAcquisition(98) && !selection.CompleteAcquisition(145),
    "once the native return removes the actor, no summon remains pending");

selection.Observe(new AcceptedCompanionAction(ysayle, NativeRequestedRow: 145), 132, true, true);
Require(selection.AllowsAcquisition(145) && !selection.CompleteAcquisition(145),
    "if the engine presents the requested row again, the ordinary appearance path remains available");

selection.Observe(new AcceptedCompanionAction(null, NativeRequestedRow: 145), 132, true, false);
selection.Observe(null, 144, true, false);
Require(selection.AllowsAcquisition(248), "the accepted row does not restrict the destination territory");
selection.Observe(new AcceptedCompanionAction(null, NativeRequestedRow: 145), 144, true, false);
selection.Observe(null, 144, false, false);
Require(selection.AllowsAcquisition(248), "leaving the ready scene clears an in-progress summon selection");

selection.Observe(new AcceptedCompanionAction(null, NativeRequestedRow: 145), 132, true, false);
selection.Observe(new AcceptedCompanionAction(kanE, LocalSummonRow: 72), 132, true, true);
Require(selection.AllowsAcquisition(72) && !selection.CompleteAcquisition(72),
    "the existing local leader transition owns its own destination");

Console.WriteLine("Native companion selection regression tests passed.");
