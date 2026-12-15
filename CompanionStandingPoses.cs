using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using Companion = FFXIVClientStructs.FFXIV.Client.Game.Character.Companion;

namespace MinionMirage;

internal sealed unsafe class CompanionStandingPoses(
    StandingPoseCatalog catalog, ExcelSheet<ModelChara> models, CompanionStandingPoses.StopSlot stopSlot, IPluginLog log)
{
    private const int SettleTimeMs = 4000;
    private const int StandingPoseIntervalMs = 20000;
    private const uint BaseSlot = 0;

    private ushort[]? poses;
    private (Vector3 Player, Vector3 Companion)? positions;
    private long nextPose;
    private ushort activePose;
    private int nextPoseIndex;

    internal delegate void StopSlot(ActionTimelineSequencer* sequencer, uint slot, byte flags);

    internal static CompanionStandingPoses? Create(IDataManager data, ISigScanner scanner, IPluginLog log)
    {
        try
        {
            // The native emote stop releases both the base slot and its blend state.
            var stop = Marshal.GetDelegateForFunctionPointer<StopSlot>(
                scanner.ScanText("E8 ?? ?? ?? ?? 48 8B 46 08 66 83 B8 88 06 00 00 00 74"));
            var table = data.GetFile(StandingPoseCatalog.LoadTablePath)?.Data
                ?? throw new InvalidDataException("Missing PAP load table.");
            return new CompanionStandingPoses(new StandingPoseCatalog(data.GetExcelSheet<Emote>(), table, data.FileExists),
                data.GetExcelSheet<ModelChara>(), stop, log);
        }
        catch (Exception exception)
        {
            log.Error(exception, "Companion standing poses are unavailable on this client.");
            return null;
        }
    }

    internal void Update(Companion* actor, CharacterBase* draw, uint modelCharaId, Vector3 playerPosition, long now)
    {
        var timeline = &actor->Timeline;
        if (actor->SpawnState != CompanionSpawnState.Active
            || actor->BehaviorState is not (CompanionBehaviorState.Idle or CompanionBehaviorState.Follow)
            || actor->EmoteController.EmoteId != 0
            || (timeline->BaseOverride != 0 && timeline->BaseOverride != activePose))
        {
            Pause(actor, stopPlayback: actor->SpawnState == CompanionSpawnState.Active);
            return;
        }

        if (timeline->BaseOverride == 0 && timeline->TimelineSequencer.TimelineIds[(int)BaseSlot] != activePose)
            activePose = 0;

        var sample = (playerPosition, (Vector3)actor->Position);
        if (positions != sample)
        {
            Pause(actor, stopPlayback: true);
            positions = sample;
            nextPose = now + SettleTimeMs;
            return;
        }

        if (now < nextPose)
            return;

        poses ??= ResolvePoses(draw, modelCharaId);
        if (poses.Length == 0)
            return;

        if (nextPoseIndex == poses.Length)
        {
            // Let the game play its usual stance for the same interval as each NPC pose.
            ReleasePose(actor, stopPlayback: true);
            nextPoseIndex = 0;
        }
        else
        {
            activePose = poses[nextPoseIndex++];
            timeline->BaseOverride = activePose;
            timeline->TimelineSequencer.PlayTimeline(activePose);
        }

        nextPose = now + StandingPoseIntervalMs;
    }

    internal void Reset(Companion* actor, bool stopPlayback)
    {
        Pause(actor, stopPlayback);
        poses = null;
        nextPoseIndex = 0;
    }

    private ushort[] ResolvePoses(CharacterBase* draw, uint modelCharaId)
    {
        try
        {
            var model = draw->GetModelType() == CharacterBase.ModelType.Human
                ? ((Human*)draw)->RaceSexId
                : GetNonHumanModel(models.GetRow(modelCharaId));
            return catalog.GetPoses(model, draw->AnimationVariant);
        }
        catch (Exception exception)
        {
            log.Error(exception, "Companion standing pose lookup failed for ModelChara {ModelCharaId}.", modelCharaId);
            return [];
        }
    }

    private static uint GetNonHumanModel(ModelChara model)
        => model.Model | ((model.Type == 2 ? 2u : 1u) << 16);

    private void Pause(Companion* actor, bool stopPlayback)
    {
        ReleasePose(actor, stopPlayback);
        positions = null;
    }

    private void ReleasePose(Companion* actor, bool stopPlayback)
    {
        if (actor != null && activePose != 0)
        {
            var timeline = &actor->Timeline;
            if (timeline->BaseOverride == activePose)
                timeline->BaseOverride = 0;

            if (stopPlayback && timeline->TimelineSequencer.TimelineIds[(int)BaseSlot] == activePose)
                stopSlot(&timeline->TimelineSequencer, BaseSlot, 0);
        }

        activePose = 0;
    }
}
