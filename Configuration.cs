using Dalamud.Configuration;

namespace MinionMirage;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    internal const uint MinionHiddenActionStatus = 1325;

    public int Version { get; set; } = 5;

    public UiLanguage UiLanguage { get; set; } = UiLanguage.Automatic;

    public HashSet<uint> DisabledCompanionRowIds { get; set; } = [];

    public Dictionary<uint, uint> SelectedTargetRowIds { get; set; } = [];

    // Keep the serialized key for existing installations.
    public bool ExperimentalEnableNormalCompanionSummon { get; set; }

    public bool ShowMinionsDuringCutscenes { get; set; } = true;

    public bool ShowMinionsDuringBattleContent { get; set; } = true;

    public bool UseMinionFootsteps { get; set; } = true;

    public bool UseNpcIdleMotion { get; set; } = true;

    public bool HideMinionOwnerName { get; set; }

    public bool UseNpcNameOnMinionNameplate { get; set; }

    public uint SelectedLeaderCompanionRowId { get; set; } = 73;

    public bool IsMappingEnabled(uint companionRowId)
        => !DisabledCompanionRowIds.Contains(companionRowId is 72 or 74 ? 73 : companionRowId);

    internal bool ShouldHideCompanion(bool watchingCutscene, bool inBattleContent)
        => (watchingCutscene && !ShowMinionsDuringCutscenes)
            || (inBattleContent && !ShowMinionsDuringBattleContent);

    internal uint ResolveCompanionAction(uint actionId)
        => actionId == 71 && IsMappingEnabled(73) ? SelectedLeaderCompanionRowId : actionId;

    internal bool UseLocalLeaderTransition(uint originalStatus)
        => originalStatus == 0
            || (ExperimentalEnableNormalCompanionSummon && originalStatus == MinionHiddenActionStatus);

    internal bool AllowsTravelCompanionRecovery(uint? originalActionStatus, bool wasDrawn = true)
        => wasDrawn
            ? ExperimentalEnableNormalCompanionSummon || originalActionStatus != MinionHiddenActionStatus
            : ExperimentalEnableNormalCompanionSummon && originalActionStatus == MinionHiddenActionStatus;

    internal static uint GetCompanionActionRowId(uint companionRowId)
        => companionRowId is 72 or 73 or 74 ? 71u : companionRowId;

    internal static uint GetLocalCompanionTransition(uint actionRowId, uint activeRowId, bool hasCompanionObject)
        => actionRowId == activeRowId
            || (actionRowId == 71 && hasCompanionObject && GetCompanionActionRowId(activeRowId) == 71)
            ? 0u : actionRowId;

    internal static uint GetLeaderTransition(uint selectedRowId, uint activeRowId, bool hasCompanionObject)
        => hasCompanionObject && activeRowId == selectedRowId ? 0u : selectedRowId;
}

public enum UiLanguage
{
    Automatic,
    English,
    Japanese,
    German,
    French,
}
