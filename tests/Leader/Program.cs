using MinionMirage;
using System.Text.Json;

void Check(bool value, string name)
{
    if (!value) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}

var configuration = new Configuration();
Check(configuration.SelectedLeaderCompanionRowId == 73, "existing users retain Kan-E-Senna selection");
Check(PrototypeContract.DisplayMappings.Count(m => m.SourceCompanionRowId is 72 or 73 or 74) == 1,
    "one Leader card in both views");
Check(PrototypeContract.LeaderCandidates.Select(m => m.SourceCompanionRowId).SequenceEqual(new uint[] {73, 72, 74}),
    "three distinct leader choices");
foreach (var (source, target) in new[] {(73u, 1026816u), (72u, 1002441u), (74u, 1003786u)})
{
    configuration.SelectedLeaderCompanionRowId = source;
    Check(configuration.ResolveCompanionAction(71) == source, $"leader button resolves {source}");
    Check(PrototypeContract.GetSelectedMapping(source, configuration.SelectedTargetRowIds).TargetRowId == target,
        $"spawned row {source} resolves NPC {target}");
    Check(Configuration.GetLeaderTransition(source, source, false) == source, "retained ID without object summons");
    Check(Configuration.GetLeaderTransition(source, source, true) == 0, "same active selection dismisses");
    Check(Configuration.GetLeaderTransition(source, 294, true) == source, "different active minion is replaced");
    Check(Configuration.GetLocalCompanionTransition(71, source, true) == 0,
        $"Leader icon dismisses restored row {source} with the mapping disabled");
    Check(Configuration.GetLocalCompanionTransition(71, source, false) == 71,
        $"Leader icon summons when row {source} is stored without an actor");
    Check(configuration.ResolveCompanionAction(294) == 294, "other minion unchanged");
    Check(JsonSerializer.Deserialize<Configuration>(JsonSerializer.Serialize(configuration))!.SelectedLeaderCompanionRowId == source,
        "selection survives save/load");
}
configuration.DisabledCompanionRowIds.Add(73);
Check(new uint[] {72, 73, 74}.All(id => !configuration.IsMappingEnabled(id)), "existing Kan-E-Senna OFF controls group");
Check(configuration.ResolveCompanionAction(71) == 71, "OFF restores native Leader action");
Check(configuration.IsMappingEnabled(294), "group toggle does not affect other minions");
Check(configuration.UseLocalLeaderTransition(0), "owned Leader uses selected local transition");
Check(!configuration.UseLocalLeaderTransition(1325), "restricted-area display OFF does not bypass area status");
Check(!configuration.AllowsTravelCompanionRecovery(1325), "OFF leaves the companion hidden after restricted-area travel");
Check(configuration.AllowsTravelCompanionRecovery(0), "OFF permits usual travel recovery in an ordinary area");
Check(configuration.AllowsTravelCompanionRecovery(579), "another action status does not disable usual travel recovery");
Check(configuration.AllowsTravelCompanionRecovery(null), "an unavailable status leaves usual travel recovery available");
Check(!configuration.AllowsTravelCompanionRecovery(1325, wasDrawn: false),
    "OFF leaves a summoned but hidden companion hidden after restricted-area travel");

var savedEnabledConfiguration = JsonSerializer.Deserialize<Configuration>(
    """{"Version":5,"ExperimentalEnableNormalCompanionSummon":true}""")!;
Check(savedEnabledConfiguration.UseLocalLeaderTransition(1325), "the saved ON setting permits manual Leader summon");
Check(savedEnabledConfiguration.AllowsTravelCompanionRecovery(1325), "the saved ON setting permits restricted-area travel recovery");
Check(savedEnabledConfiguration.AllowsTravelCompanionRecovery(null), "ON permits travel recovery without an action-status lookup");
Check(savedEnabledConfiguration.AllowsTravelCompanionRecovery(1325, wasDrawn: false),
    "ON brings back a summoned companion that was hidden before restricted-area travel");
Check(!savedEnabledConfiguration.AllowsTravelCompanionRecovery(0, wasDrawn: false),
    "ON preserves the existing recovery rules during ordinary travel");
Check(!savedEnabledConfiguration.UseLocalLeaderTransition(573), "unowned native Leader remains unchanged");
Check(!savedEnabledConfiguration.UseLocalLeaderTransition(579), "other native eligibility result remains unchanged");

Check(savedEnabledConfiguration.ShowMinionsDuringCutscenes && savedEnabledConfiguration.ShowMinionsDuringBattleContent,
    "existing settings preserve both kinds of visibility");
savedEnabledConfiguration.ShowMinionsDuringCutscenes = false;
Check(savedEnabledConfiguration.ShouldHideCompanion(watchingCutscene: true, inBattleContent: false)
    && savedEnabledConfiguration.ShouldHideCompanion(watchingCutscene: true, inBattleContent: true)
    && !savedEnabledConfiguration.ShouldHideCompanion(watchingCutscene: false, inBattleContent: true),
    "cutscene switch hides in cutscenes, including during battle content");
savedEnabledConfiguration.ShowMinionsDuringCutscenes = true;
savedEnabledConfiguration.ShowMinionsDuringBattleContent = false;
var savedVisibility = JsonSerializer.Deserialize<Configuration>(JsonSerializer.Serialize(savedEnabledConfiguration))!;
Check(savedVisibility.ShouldHideCompanion(watchingCutscene: false, inBattleContent: true)
    && savedVisibility.ShouldHideCompanion(watchingCutscene: true, inBattleContent: true)
    && !savedVisibility.ShouldHideCompanion(watchingCutscene: true, inBattleContent: false)
    && !savedVisibility.ShouldHideCompanion(watchingCutscene: false, inBattleContent: false),
    "battle-content switch survives save/load and applies independently of cutscenes");
Check(savedVisibility.AllowsTravelCompanionRecovery(1325)
    && savedVisibility.UseLocalLeaderTransition(1325),
    "visibility switches leave restricted-area travel and summoning enabled");

namespace Dalamud.Configuration
{
    public interface IPluginConfiguration { int Version { get; set; } }
}
