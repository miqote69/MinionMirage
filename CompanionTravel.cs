namespace MinionMirage;

internal readonly record struct TravelCompanion(uint RowId, nint Address, bool DrawEnabled)
{
    internal bool IsSameActor(TravelCompanion? other)
        => other is { } actor && RowId == actor.RowId && Address == actor.Address;
}

internal sealed record AcceptedCompanionAction(
    TravelCompanion? Previous,
    uint? LocalSummonRow = null,
    uint? NativeRequestedRow = null);

internal sealed class NativeCompanionSelection
{
    private uint? requestedRow;
    private uint requestTerritory;
    private bool returning;

    internal void Observe(AcceptedCompanionAction? action, uint territory, bool sceneReady, bool hasCompanion)
    {
        if (!sceneReady)
        {
            Reset();
            return;
        }

        if (action is not null)
        {
            requestedRow = action.NativeRequestedRow;
            requestTerritory = territory;
            returning = requestedRow is { } row && action.Previous?.RowId == row;
        }

        if (requestedRow is not null && (requestTerritory != territory || (returning && !hasCompanion)))
            Reset();
    }

    internal bool IsRequestedSummon(uint rowId) => !returning && requestedRow == rowId;

    internal bool AllowsAcquisition(uint rowId) => requestedRow is null || requestedRow == rowId;

    internal bool CompleteAcquisition(uint rowId)
    {
        if (requestedRow != rowId)
            return false;

        var initialSummon = !returning;
        Reset();
        return initialSummon;
    }

    internal void Reset()
    {
        requestedRow = null;
        requestTerritory = 0;
        returning = false;
    }
}

internal readonly record struct CompanionTravelRecovery(uint RowId, bool RedrawExisting, bool WasDrawn = true);

internal sealed class CompanionTravel
{
    private uint territory;
    private bool traveling;
    private ulong sceneRevision;
    private TravelCompanion? activeCompanion;
    private TravelCompanion? departureCompanion;
    private TravelCompanion? outgoing;

    internal ulong? DrawingScene => traveling || territory == 0 ? null : sceneRevision;

    internal void CancelForAction(AcceptedCompanionAction action)
    {
        departureCompanion = null;
        activeCompanion = null;
        outgoing = action.Previous?.RowId == action.LocalSummonRow ? null : action.Previous;
    }

    internal CompanionTravelRecovery? Observe(
        uint territoryId,
        bool betweenAreas,
        bool sceneReady,
        TravelCompanion? companion,
        bool hasCompanion)
    {
        var changedTerritory = territoryId != 0 && territory != 0 && territoryId != territory;
        if (territoryId != 0)
            territory = territoryId;

        if (!traveling && (betweenAreas || changedTerritory))
        {
            departureCompanion = activeCompanion;
            traveling = true;
            sceneRevision++;
        }

        if (betweenAreas || !sceneReady)
            return null;

        if (outgoing is { } previous && !previous.IsSameActor(companion))
            outgoing = null;

        activeCompanion = companion is { RowId: > 0 } active && outgoing is null
            ? active
            : null;

        if (!traveling)
            return null;

        traveling = false;
        var departed = departureCompanion;
        departureCompanion = null;
        if (departed is not { } previousCompanion)
            return null;

        if (companion is { DrawEnabled: false } current && current.RowId == previousCompanion.RowId)
            return new CompanionTravelRecovery(current.RowId, RedrawExisting: true, WasDrawn: previousCompanion.DrawEnabled);

        return hasCompanion ? null : new CompanionTravelRecovery(
            previousCompanion.RowId, RedrawExisting: false, WasDrawn: previousCompanion.DrawEnabled);
    }

    internal void Reset()
    {
        if (territory != 0 || traveling)
            sceneRevision++;
        territory = 0;
        traveling = false;
        activeCompanion = null;
        departureCompanion = null;
        outgoing = null;
    }
}
