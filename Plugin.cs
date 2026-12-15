using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.NamePlate;
using Dalamud.Hooking;
using Dalamud.IoC;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Component.GUI;
using MinionMirage.Localization;
using System.Reflection;
using System.Text;
using CompanionSheet = Lumina.Excel.Sheets.Companion;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using InstanceContent = Lumina.Excel.Sheets.InstanceContent;
using InstanceContentType = FFXIVClientStructs.FFXIV.Client.Game.InstanceContent.InstanceContentType;
using NativeCompanion = FFXIVClientStructs.FFXIV.Client.Game.Character.Companion;
using NativeVisibilityFlags = FFXIVClientStructs.FFXIV.Client.Game.Object.VisibilityFlags;
using TerritoryIntendedUse = FFXIVClientStructs.FFXIV.Client.Enums.TerritoryIntendedUse;
using TerritoryType = Lumina.Excel.Sheets.TerritoryType;

namespace MinionMirage;

public sealed unsafe class Plugin : IDalamudPlugin
{
    public const string DisplayName = "Minion Mirage";
    private const string ConfigCommand = "/minionmirage";
    private const int GPoseLocalPlayerIndex = 201;
    private const int CharacterBaseModelScaleOffset = 0x2A4;
    // TransparencyDelta is private in the API 15 layout.
    private const int CharacterBaseTransparencyDeltaOffset = 0x2A8;
    // Game 2026.08.11: SetupRaw stores ModelChara.Type here. PlayFootStepSound
    // reads this cached byte rather than re-resolving ModelCharaId.
    private const int ModelContainerCachedTypeOffset = 0x20;
    private static readonly Lazy<nint> RemovedNameplateField = new(() => (nint)typeof(INamePlateGui).Assembly
        .GetType("Dalamud.Game.Gui.NamePlate.NamePlateGui", throwOnError: true)!
        .GetField("EmptyStringPointer", BindingFlags.NonPublic | BindingFlags.Static)!
        .GetValue(null)!);

    [PluginService] private static IObjectTable ObjectTable { get; set; } = null!;
    [PluginService] private static IFramework Framework { get; set; } = null!;
    [PluginService] private static IDataManager DataManager { get; set; } = null!;
    [PluginService] private static IClientState ClientState { get; set; } = null!;
    [PluginService] private static INamePlateGui NamePlateGui { get; set; } = null!;
    [PluginService] private static ICondition ConditionState { get; set; } = null!;
    [PluginService] private static ITextureProvider TextureProvider { get; set; } = null!;
    [PluginService] private static IGameInteropProvider GameInteropProvider { get; set; } = null!;
    [PluginService] private static ISigScanner SigScanner { get; set; } = null!;
    [PluginService] private static ICommandManager CommandManager { get; set; } = null!;
    [PluginService] private static IPluginLog Log { get; set; } = null!;

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly IReadOnlyDictionary<PrototypeTargetKey, AppearancePayload> desiredByTarget;
    private readonly IReadOnlyDictionary<uint, uint> sourceModelCharaBySource;
    private readonly IReadOnlyDictionary<uint, FootstepIdentity> sourceFootsteps;
    private readonly MinionFootsteps minionFootsteps;
    private readonly IReadOnlyDictionary<uint, ushort> sourceOrderBySource;
    private readonly RuntimeStateReporter stateReporter;
    private readonly Hook<GetActionStatusDelegate>? getActionStatusHook;
    private readonly Hook<UseActionDelegate>? useActionHook;
    private readonly Hook<SetDrawTransparencyDelegate>? setDrawTransparencyHook;
    private readonly GPoseCameraGaze? gposeCameraGaze;
    private readonly CompanionStandingPoses? standingPoses;
    private readonly ConfigWindow configWindow;
    private readonly ReleaseNotesWindow releaseNotesWindow;
    private readonly WindowSystem windowSystem = new("MinionMirage");
    private readonly CompanionTravel companionTravel = new();
    private readonly NativeCompanionSelection nativeCompanionSelection = new();
    private AcceptedCompanionAction? acceptedCompanionAction;
    private TrackedActor? tracked;
    private (ActorIdentity Identity, nint Actor, nint Draw)? standingPoseActor;
    private FailedActorState? failedActor;
    private GPoseRepresentationState? gposeRepresentation;
    private HiddenCompanionDraws? hiddenCompanionDraws;
    private (CompanionNameplateTarget Target, byte[]? NpcName)? companionNameplate;
    private (INamePlateUpdateHandler Plate, byte[]? Name, byte[]? Title)? modifiedNameplate;
    private bool wasGPosing;
    private string gposeStatus = "outside";
    private TargetScanResult lastScan = TargetScanResult.NotStarted;
    private string lastTransition = "loaded";
    private DateTimeOffset lastTransitionAtUtc = DateTimeOffset.UtcNow;
    private string? lastError;
    private int normalSummonUnlockEnabled;
    private long normalSummonBypassCount;
    private int normalSummonLastBypassedRowId;
    private int normalSummonLastOriginalStatus;
    private long normalSummonLastBypassedUtcTicks;
    private long normalSummonLastReportedBypassCount;
    private long normalSummonIconClickCount;
    private int normalSummonLastIconClickRowId;
    private string? normalSummonLastIconClickResult;
    private bool visibilityHookFailed;
    private bool disposed;

    public Configuration Configuration { get; }

    public Localizer Localizer { get; }

    internal bool IsContextVisibilityAvailable => setDrawTransparencyHook is not null && !visibilityHookFailed;

    public static string DisplayVersion =>
        typeof(Plugin).Assembly
            .GetCustomAttributes(false)
            .OfType<AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()
            ?.InformationalVersion
            .Split('+')[0]
        ?? typeof(Plugin).Assembly.GetName().Version?.ToString(3)
        ?? "0.0.0";

    public Plugin(IDalamudPluginInterface pluginInterface)
    {
        this.pluginInterface = pluginInterface;
        Configuration = pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        var configurationChanged = NormalizeConfiguration();
        if (configurationChanged)
            SaveConfiguration();
        Localizer = new Localizer(Configuration, ClientState);
        configWindow = new ConfigWindow(this, pluginInterface.UiBuilder);
        releaseNotesWindow = new ReleaseNotesWindow(Localizer);
        windowSystem.AddWindow(configWindow);
        windowSystem.AddWindow(releaseNotesWindow);
        pluginInterface.UiBuilder.Draw += windowSystem.Draw;
        pluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;

        stateReporter = new RuntimeStateReporter(pluginInterface.ConfigDirectory.FullName, Log);
        desiredByTarget = PrototypeContract.Mappings
            .SelectMany(mapping => PrototypeContract.GetTargetCandidates(mapping.SourceCompanionRowId))
            .ToDictionary(
                PrototypeContract.GetTargetKey,
                mapping => TargetAppearanceResolver.Resolve(
                    DataManager,
                    PrototypeContract.GetAppearanceMapping(mapping)));
        var companionSheet = DataManager.GetExcelSheet<CompanionSheet>();
        sourceModelCharaBySource = PrototypeContract.Mappings.ToDictionary(
            mapping => mapping.SourceCompanionRowId,
            mapping => companionSheet.TryGetRow(mapping.SourceCompanionRowId, out var companion)
                && companion.Model.RowId is not 0
                    ? companion.Model.RowId
                    : throw new InvalidOperationException(
                        $"Companion {mapping.SourceCompanionRowId} has no source ModelChara."));
        sourceOrderBySource = PrototypeContract.Mappings.ToDictionary(
            mapping => mapping.SourceCompanionRowId,
            mapping => companionSheet.TryGetRow(mapping.SourceCompanionRowId == 73 ? 71u : mapping.SourceCompanionRowId, out var companion)
                ? companion.Order
                : ushort.MaxValue);
        var modelSheet = DataManager.GetExcelSheet<Lumina.Excel.Sheets.ModelChara>();
        sourceFootsteps = sourceModelCharaBySource.ToDictionary(
            entry => entry.Key,
            entry =>
            {
                var model = modelSheet.GetRow(entry.Value);
                return new FootstepIdentity(model.Type, model.SEPack);
            });
        try
        {
            minionFootsteps = new MinionFootsteps(ResolveFootstepSource, GameInteropProvider, SigScanner);
        }
        catch
        {
            pluginInterface.UiBuilder.Draw -= windowSystem.Draw;
            pluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
            windowSystem.RemoveAllWindows();
            configWindow.Dispose();
            throw;
        }
        Hook<GetActionStatusDelegate>? createdStatusHook = null;
        Hook<UseActionDelegate>? createdActionHook = null;
        try
        {
            createdStatusHook = GameInteropProvider.HookFromAddress<GetActionStatusDelegate>(
                (nint)ActionManager.MemberFunctionPointers.GetActionStatus,
                GetActionStatusDetour);
            createdActionHook = GameInteropProvider.HookFromAddress<UseActionDelegate>(
                (nint)ActionManager.MemberFunctionPointers.UseAction,
                UseActionDetour);
            getActionStatusHook = createdStatusHook;
            useActionHook = createdActionHook;
            // Leader selection is independent of restricted-area display.
            useActionHook.Enable();
            if (Configuration.ExperimentalEnableNormalCompanionSummon)
            {
                Volatile.Write(ref normalSummonUnlockEnabled, 1);
                useActionHook.Enable();
                getActionStatusHook.Enable();
            }
        }
        catch (Exception exception)
        {
            if (createdActionHook is not null)
            {
                if (createdActionHook.IsEnabled)
                    createdActionHook.Disable();
                createdActionHook.Dispose();
            }
            if (createdStatusHook is not null)
            {
                if (createdStatusHook.IsEnabled)
                    createdStatusHook.Disable();
                createdStatusHook.Dispose();
            }
            getActionStatusHook = null;
            useActionHook = null;
            Volatile.Write(ref normalSummonUnlockEnabled, 0);
            if (Configuration.ExperimentalEnableNormalCompanionSummon)
            {
                Configuration.ExperimentalEnableNormalCompanionSummon = false;
                SaveConfiguration();
            }
            Log.Error(exception, "Normal Companion summon unlock hook is unavailable.");
        }

        var characterBaseTable = CharacterBase.StaticVirtualTablePointer;
        if (characterBaseTable != null)
        {
            try
            {
                setDrawTransparencyHook = GameInteropProvider.HookFromAddress<SetDrawTransparencyDelegate>(
                    (nint)characterBaseTable->SetTransparency, SetDrawTransparencyDetour);
                UpdateVisibilityHook();
            }
            catch (Exception exception)
            {
                setDrawTransparencyHook?.Dispose();
                setDrawTransparencyHook = null;
                Log.Error(exception, "Companion context visibility hook is unavailable.");
            }
        }
        gposeCameraGaze = GPoseCameraGaze.Create(SigScanner, Log);
        standingPoses = CompanionStandingPoses.Create(DataManager, SigScanner, Log);
        CommandManager.AddHandler(
            ConfigCommand,
            new CommandInfo(OnConfigCommand)
            {
                HelpMessage = "Toggle Minion Mirage settings.",
            });
        Framework.Update += OnFrameworkUpdate;

        Log.Information(
            "Minion Mirage loaded. MappingCount={MappingCount}, Version={Version}, ModuleId={ModuleId}.",
            PrototypeContract.Mappings.Count,
            DisplayVersion,
            typeof(Plugin).Module.ModuleVersionId);
        Log.Information("Minion Mirage runtime state: {StateFilePath}", stateReporter.StateFilePath);
        PublishRuntimeState("running", force: true);
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        minionFootsteps.Dispose();
        Framework.Update -= OnFrameworkUpdate;
        ReleaseStandingPose();
        gposeCameraGaze?.End(ClientState.IsGPosing ? (Character*)(GetLocalGPoseCompanion()?.Address ?? 0) : null);
        SetCompanionNameplateTarget(null);
        Volatile.Write(ref hiddenCompanionDraws, null);
        setDrawTransparencyHook?.Dispose();
        CommandManager.RemoveHandler(ConfigCommand);
        pluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        pluginInterface.UiBuilder.Draw -= windowSystem.Draw;
        Volatile.Write(ref normalSummonUnlockEnabled, 0);

        if (tracked is not null && TryResolve(tracked.Identity, out var current))
        {
            if (!TryRestoreTrackedAppearance(current, tracked))
            {
                Log.Error("Failed to restore the tracked Companion while unloading.");
                lastError = "unload_restore_failed";
            }
        }

        if (getActionStatusHook is not null)
        {
            if (getActionStatusHook.IsEnabled)
                getActionStatusHook.Disable();
            getActionStatusHook.Dispose();
        }
        if (useActionHook is not null)
        {
            if (useActionHook.IsEnabled)
                useActionHook.Disable();
            useActionHook.Dispose();
        }

        SetTransition("disposed");
        tracked = null;
        PublishRuntimeState("disposed", force: true);
        windowSystem.RemoveAllWindows();
        configWindow.Dispose();
    }

    public void SetUiLanguage(UiLanguage language)
    {
        if (Configuration.UiLanguage == language)
            return;

        Configuration.UiLanguage = language;
        SaveConfiguration();
    }

    public void SetUseMinionFootsteps(bool enabled)
    {
        if (Configuration.UseMinionFootsteps == enabled)
            return;

        Configuration.UseMinionFootsteps = enabled;
        SaveConfiguration();
    }

    internal void SetUseNpcIdleMotion(bool enabled)
    {
        Configuration.UseNpcIdleMotion = enabled;
        SaveConfiguration();
    }

    public void SetHideMinionOwnerName(bool enabled)
    {
        Configuration.HideMinionOwnerName = enabled;
        SaveConfiguration();
    }

    public void SetUseNpcNameOnMinionNameplate(bool enabled)
    {
        Configuration.UseNpcNameOnMinionNameplate = enabled;
        SaveConfiguration();
    }

    public void SetShowMinionsDuringCutscenes(bool enabled)
    {
        Configuration.ShowMinionsDuringCutscenes = enabled;
        SaveConfiguration();
        UpdateVisibilityHook();
    }

    public void SetShowMinionsDuringBattleContent(bool enabled)
    {
        Configuration.ShowMinionsDuringBattleContent = enabled;
        SaveConfiguration();
        UpdateVisibilityHook();
    }

    public void OpenReleaseNotes() => releaseNotesWindow.IsOpen = true;

    public void SetMappingEnabled(uint companionRowId, bool enabled)
    {
        if (!PrototypeContract.TryGetMapping(companionRowId, out _))
            return;

        var changed = enabled
            ? Configuration.DisabledCompanionRowIds.Remove(companionRowId)
            : Configuration.DisabledCompanionRowIds.Add(companionRowId);
        if (changed)
            SaveConfiguration();
    }

    public void SetSelectedTarget(uint sourceCompanionRowId, uint targetRowId)
    {
        if (sourceCompanionRowId == 73)
        {
            var leader = PrototypeContract.LeaderCandidates.FirstOrDefault(candidate => candidate.TargetRowId == targetRowId);
            if (leader is not null && Configuration.SelectedLeaderCompanionRowId != leader.SourceCompanionRowId)
            {
                Configuration.SelectedLeaderCompanionRowId = leader.SourceCompanionRowId;
                SaveConfiguration();
            }
            return;
        }

        if (!PrototypeContract.HasMultipleTargetCandidates(sourceCompanionRowId)
            || !PrototypeContract.TryGetTargetCandidate(sourceCompanionRowId, targetRowId, out _)
            || (Configuration.SelectedTargetRowIds.TryGetValue(sourceCompanionRowId, out var current)
                && current == targetRowId))
        {
            return;
        }

        Configuration.SelectedTargetRowIds[sourceCompanionRowId] = targetRowId;
        SaveConfiguration();
    }

    public void SetShowMinionsInRestrictedAreas(bool enabled)
    {
        if (Configuration.ExperimentalEnableNormalCompanionSummon == enabled)
            return;

        if (getActionStatusHook is null || useActionHook is null)
        {
            SetTransition("normal_summon_unlock_hook_unavailable");
            Log.Error("Normal Companion summon unlock could not be enabled because its native hook is unavailable.");
            PublishRuntimeState(lastError is null ? "running" : "error", force: true);
            return;
        }

        try
        {
            if (enabled)
            {
                Volatile.Write(ref normalSummonUnlockEnabled, 1);
                useActionHook.Enable();
                getActionStatusHook.Enable();
            }
            else
            {
                Volatile.Write(ref normalSummonUnlockEnabled, 0);
                getActionStatusHook.Disable();
            }

            Configuration.ExperimentalEnableNormalCompanionSummon = enabled;
            SaveConfiguration();
            SetTransition(enabled
                ? "normal_summon_unlock_enabled"
                : "normal_summon_unlock_disabled");
            Log.Information("Restricted-area minion display {State}.", enabled ? "enabled" : "disabled");
        }
        catch (Exception exception)
        {
            Volatile.Write(ref normalSummonUnlockEnabled, 0);
            if (getActionStatusHook.IsEnabled)
                getActionStatusHook.Disable();
            if (useActionHook.IsEnabled)
                useActionHook.Disable();
            Configuration.ExperimentalEnableNormalCompanionSummon = false;
            SaveConfiguration();
            SetTransition("normal_summon_unlock_toggle_failed");
            Log.Error(exception, "Normal Companion summon unlock toggle failed and was disabled.");
        }

        PublishRuntimeState(lastError is null ? "running" : "error", force: true);
    }

    public void SetAllMappingsEnabled(bool enabled)
    {
        var changed = false;
        foreach (var mapping in PrototypeContract.DisplayMappings)
        {
            changed |= enabled
                ? Configuration.DisabledCompanionRowIds.Remove(mapping.SourceCompanionRowId)
                : Configuration.DisabledCompanionRowIds.Add(mapping.SourceCompanionRowId);
        }

        if (changed)
            SaveConfiguration();
    }

    internal string GetCompanionName(PrototypeMapping mapping)
    {
        try
        {
            if (DataManager.GetExcelSheet<CompanionSheet>(ClientState.ClientLanguage)
                .TryGetRow(mapping.SourceCompanionRowId == 73 ? 71u : mapping.SourceCompanionRowId, out var companion))
            {
                var name = companion.Singular.ToString();
                if (!string.IsNullOrWhiteSpace(name))
                    return name;
            }
        }
        catch (Exception exception)
        {
            Log.Debug(
                exception,
                "Failed to read Companion name for row {CompanionRowId}.",
                mapping.SourceCompanionRowId);
        }

        return mapping.SourceName;
    }

    internal ushort GetCompanionOrder(PrototypeMapping mapping)
        => sourceOrderBySource.GetValueOrDefault(mapping.SourceCompanionRowId, ushort.MaxValue);

    internal bool IsCompanionUnlocked(uint companionRowId)
    {
        var uiState = UIState.Instance();
        return uiState == null || uiState->IsCompanionUnlocked(Configuration.GetCompanionActionRowId(companionRowId));
    }

    internal PrototypeMapping GetDisplayedMapping(PrototypeMapping sourceMapping)
        => sourceMapping.SourceCompanionRowId == 73
            ? PrototypeContract.LeaderCandidates.Single(candidate => candidate.SourceCompanionRowId == Configuration.SelectedLeaderCompanionRowId)
            : GetSelectedMapping(sourceMapping);

    internal PrototypeMapping GetSelectedMapping(PrototypeMapping sourceMapping)
        => PrototypeContract.GetSelectedMapping(
            sourceMapping.SourceCompanionRowId,
            Configuration.SelectedTargetRowIds);

    internal IReadOnlyList<PrototypeMapping> GetTargetCandidates(PrototypeMapping sourceMapping)
        => sourceMapping.SourceCompanionRowId == 73
            ? PrototypeContract.LeaderCandidates
            : PrototypeContract.GetTargetCandidates(sourceMapping.SourceCompanionRowId);

    internal string GetTargetName(PrototypeMapping mapping)
        => mapping.SourceCompanionRowId is 72 or 73 or 74
            ? DataManager.GetExcelSheet<Lumina.Excel.Sheets.ENpcResident>(ClientState.ClientLanguage)
                .GetRow(mapping.TargetRowId).Singular.ToString()
            : mapping.TargetName;

    internal bool IsYoungHuman(PrototypeMapping mapping)
    {
        var appearanceMapping = PrototypeContract.GetAppearanceMapping(mapping);
        return desiredByTarget.TryGetValue(PrototypeContract.GetTargetKey(appearanceMapping), out var appearance)
            && appearance.IsHuman
            && appearance.Customize.Length > 2
            && appearance.Customize[2] == 4;
    }

    internal IDisposable PushIconFont()
        => pluginInterface.UiBuilder.IconFontFixedWidthHandle.Push();

    public bool TryGetCompanionIcon(uint companionRowId, out IDalamudTextureWrap? texture)
    {
        texture = null;
        try
        {
            if (!DataManager.GetExcelSheet<CompanionSheet>().TryGetRow(companionRowId, out var companion))
                return false;

            var iconId = (uint)companion.Icon;
            if (iconId == 0)
                return false;

            texture = TextureProvider.GetFromGameIcon(new GameIconLookup(iconId)).GetWrapOrEmpty();
            return true;
        }
        catch (Exception exception)
        {
            Log.Debug(exception, "Failed to load Companion icon for row {CompanionRowId}.", companionRowId);
            return false;
        }
    }

    private void ToggleConfigUi()
        => configWindow.Toggle();

    private void OnConfigCommand(string command, string arguments)
        => configWindow.Toggle();

    private bool NormalizeConfiguration()
    {
        var changed = false;
        var migrateV1 = Configuration.Version < 2;

        if (Configuration.DisabledCompanionRowIds is null)
        {
            Configuration.DisabledCompanionRowIds = [];
            changed = true;
        }

        if (Configuration.SelectedTargetRowIds is null)
        {
            Configuration.SelectedTargetRowIds = [];
            changed = true;
        }

        foreach (var selection in Configuration.SelectedTargetRowIds.ToArray())
        {
            if (PrototypeContract.HasMultipleTargetCandidates(selection.Key)
                && PrototypeContract.TryGetTargetCandidate(selection.Key, selection.Value, out _))
            {
                continue;
            }

            Configuration.SelectedTargetRowIds.Remove(selection.Key);
            changed = true;
        }

        foreach (var sourceMapping in PrototypeContract.Mappings)
        {
            var sourceCompanionRowId = sourceMapping.SourceCompanionRowId;
            var hasValidSelection = Configuration.SelectedTargetRowIds.TryGetValue(
                    sourceCompanionRowId,
                    out var targetRowId)
                && PrototypeContract.TryGetTargetCandidate(sourceCompanionRowId, targetRowId, out _);
            if (!PrototypeContract.HasMultipleTargetCandidates(sourceCompanionRowId)
                || (!migrateV1 && hasValidSelection))
            {
                continue;
            }

            var defaultTargetRowId =
                PrototypeContract.GetDefaultTargetMapping(sourceCompanionRowId).TargetRowId;
            if (!hasValidSelection || targetRowId != defaultTargetRowId)
            {
                Configuration.SelectedTargetRowIds[sourceCompanionRowId] = defaultTargetRowId;
                changed = true;
            }
        }

        if (Configuration.Version != 5)
        {
            Configuration.Version = 5;
            changed = true;
        }

        return changed;
    }

    private void SaveConfiguration()
        => pluginInterface.SavePluginConfig(Configuration);

    private void OnFrameworkUpdate(IFramework framework)
    {
        CompanionNameplateTarget? hiddenNameplate = null;
        try
        {
            lastScan = ScanTargets();
            UpdateNormalSummonUnlockState();
            var isGPosing = ClientState.IsGPosing;
            UpdateCompanionTravel(lastScan, isGPosing);
            if (isGPosing)
            {
                UpdateGPoseRepresentation(lastScan);
                UpdateGPoseCameraGaze();
            }
            else
            {
                UpdateGPoseRepresentation(lastScan);
                UpdateTarget(lastScan.Candidate, lastScan.Mapping);
            }

            hiddenNameplate = UpdateCompanionVisibility(lastScan.OwnedCompanion?.Actor, isGPosing);
            UpdateStandingPose(lastScan.OwnedCompanion?.Actor, isGPosing, hiddenNameplate is not null);
        }
        catch (Exception exception)
        {
            Volatile.Write(ref hiddenCompanionDraws, null);
            Log.Error(exception, "Minion Mirage update failed; stopping writes for the current actor.");
            lastError = exception.Message;
            SetTransition("update_failed");
            if (ClientState.IsGPosing)
                gposeRepresentation = null;
            else
                FailCurrentActor();
        }
        finally
        {
            PublishRuntimeState(lastError is null ? "running" : "error");
        }

        SetCompanionNameplateTarget(hiddenNameplate ?? GetCompanionNameplateTarget());
    }

    private void UpdateStandingPose(IGameObject? owned, bool isGPosing, bool hidden)
    {
        if (standingPoses is null)
            return;

        var paused = !Configuration.UseNpcIdleMotion || isGPosing
            || ConditionState[ConditionFlag.BetweenAreas] || ConditionState[ConditionFlag.BetweenAreas51]
            || ConditionState[ConditionFlag.WatchingCutscene] || ConditionState[ConditionFlag.WatchingCutscene78];
        if (paused || hidden || tracked is not { Stage: ApplyStage.Redrawn } state
            || owned is null || !state.Identity.Matches(owned) || !owned.IsValid()
            || ObjectTable.LocalPlayer is not { } player)
        {
            ReleaseStandingPose();
            return;
        }

        var actor = (NativeCompanion*)owned.Address;
        var draw = actor == null ? null : actor->GetCharacterBase();
        if (draw == null || draw->Skeleton == null || (nint)draw != state.AppliedDrawObject
            || (actor->RenderFlags & NativeVisibilityFlags.Model) != 0)
        {
            ReleaseStandingPose();
            return;
        }

        var identity = (state.Identity, owned.Address, (nint)draw);
        if (standingPoseActor != identity)
        {
            ReleaseStandingPose();
            standingPoseActor = identity;
        }

        standingPoses.Update(actor, draw, (uint)actor->ModelContainer.ModelCharaId, player.Position, Environment.TickCount64);
    }

    private void ReleaseStandingPose()
    {
        if (standingPoseActor is not { } old)
            return;

        var actor = TryResolve(old.Identity, out var current) && current.Address == old.Actor
            ? (NativeCompanion*)current.Address : null;
        var sameDraw = actor != null && (nint)actor->DrawObject == old.Draw ? actor->GetCharacterBase() : null;
        standingPoses!.Reset(actor, sameDraw != null && sameDraw->Skeleton != null
            && actor->SpawnState == CompanionSpawnState.Active);
        standingPoseActor = null;
    }

    private void UpdateGPoseCameraGaze()
    {
        if (gposeCameraGaze is null)
            return;

        var companion = GetLocalGPoseCompanion();
        var character = (Character*)(companion?.Address ?? 0);
        var appearanceReady = companion is not null
            && gposeRepresentation is { Stage: ApplyStage.Redrawn } pose
            && pose.Identity.Matches(companion)
            && pose.AppliedDrawObject == (nint)character->DrawObject;
        gposeCameraGaze.Update(character, appearanceReady);
    }

    private void UpdateVisibilityHook()
    {
        if (setDrawTransparencyHook is not { } hook)
            return;

        var enabled = !Configuration.ShowMinionsDuringCutscenes || !Configuration.ShowMinionsDuringBattleContent;
        if (!enabled)
            Volatile.Write(ref hiddenCompanionDraws, null);

        try
        {
            if (enabled && !hook.IsEnabled)
                hook.Enable();
            else if (!enabled && hook.IsEnabled)
                hook.Disable();

            visibilityHookFailed = false;
        }
        catch (Exception exception)
        {
            Volatile.Write(ref hiddenCompanionDraws, null);
            visibilityHookFailed = true;
            Log.Error(exception, "Companion context visibility could not be applied.");
        }
    }

    private CompanionNameplateTarget? UpdateCompanionVisibility(IGameObject? companion, bool isGPosing)
    {
        if (!IsContextVisibilityAvailable || setDrawTransparencyHook?.IsEnabled != true)
            return null;

        var watchingCutscene = ConditionState[ConditionFlag.WatchingCutscene]
            || ConditionState[ConditionFlag.WatchingCutscene78];
        var inBattleContent = !Configuration.ShowMinionsDuringBattleContent
            && DataManager.GetExcelSheet<TerritoryType>().TryGetRow(ClientState.TerritoryType, out var territory)
            && IsBattleContent(territory);
        if (!Configuration.ShouldHideCompanion(watchingCutscene, inBattleContent))
        {
            Volatile.Write(ref hiddenCompanionDraws, null);
            return null;
        }

        var normal = GetHiddenCompanionDraw(companion);
        var pose = isGPosing
            ? GetHiddenCompanionDraw(GetLocalGPoseCompanion(), isGPose: true)
            : null;
        var previous = hiddenCompanionDraws;
        if (normal != previous?.Normal || pose != previous?.GPose)
            Volatile.Write(ref hiddenCompanionDraws, new HiddenCompanionDraws(normal, pose));

        return (pose ?? normal) is { } hidden
            ? new CompanionNameplateTarget(hidden.Identity, hidden.IsGPose, false, null, HideMinion: true)
            : null;
    }

    private static IGameObject? GetLocalGPoseCompanion()
    {
        if (ObjectTable[GPoseLocalPlayerIndex] is not { ObjectKind: ObjectKind.Pc, Address: not 0 } player
            || !player.IsValid())
            return null;

        // GPose keeps its own local player and Companion attachment.
        var companion = ((Character*)player.Address)->CompanionData.CompanionObject;
        if (companion == null || companion->ObjectIndex <= GPoseLocalPlayerIndex)
            return null;

        var entry = ObjectTable[companion->ObjectIndex];
        return entry is { ObjectKind: ObjectKind.Companion } && entry.Address == (nint)companion && entry.IsValid()
            ? entry
            : null;
    }

    private static HiddenCompanionDraw? GetHiddenCompanionDraw(IGameObject? companion, bool isGPose = false)
    {
        if (companion is null || companion.Address == nint.Zero || !companion.IsValid())
            return null;

        var gameObject = (GameObject*)companion.Address;
        return new HiddenCompanionDraw(
            ActorIdentity.From(companion), companion.Address, (nint)gameObject->GetCharacterBase(), isGPose);
    }

    private void SetDrawTransparencyDetour(DrawObject* draw, float transparency)
    {
        var hidden = Volatile.Read(ref hiddenCompanionDraws);
        // Pass through the game's own opacity when the context no longer hides the actor.
        // Its fade, render flags and DrawObject lifetime remain owned by the game.
        if (IsHiddenCompanionDraw(hidden?.Normal, draw) || IsHiddenCompanionDraw(hidden?.GPose, draw))
            transparency = 1f;

        setDrawTransparencyHook!.Original(draw, transparency);
    }

    private static bool IsHiddenCompanionDraw(HiddenCompanionDraw? target, DrawObject* draw)
    {
        if (target is not { } hidden || hidden.DrawAddress != (nint)draw)
            return false;

        return TryResolveHiddenCompanion(hidden.Identity, hidden.IsGPose, out var actor)
            && actor.Address == hidden.ActorAddress
            && ((GameObject*)actor.Address)->GetCharacterBase() == (CharacterBase*)draw;
    }

    private static bool TryResolveHiddenCompanion(ActorIdentity identity, bool isGPose, out IGameObject actor)
    {
        if (!isGPose)
            return TryResolve(identity, out actor, requireMapping: false);

        if (ClientState.IsGPosing && GetLocalGPoseCompanion() is { } companion && identity.Matches(companion))
        {
            actor = companion;
            return true;
        }

        actor = null!;
        return false;
    }

    private static bool IsBattleContent(TerritoryType territory)
    {
        var use = (TerritoryIntendedUse)territory.TerritoryIntendedUse.RowId;
        // Some non-combat instances, including mahjong, also use Dungeon territories.
        if (use == TerritoryIntendedUse.Dungeon)
            return territory.ContentFinderCondition.TryGetValue(out var duty)
                && duty.Content.TryGetValue<InstanceContent>(out var instance)
                && (InstanceContentType)instance.InstanceContentType.RowId is
                    InstanceContentType.Dungeon or InstanceContentType.GuildOrder or InstanceContentType.Trial;

        return use is TerritoryIntendedUse.Trial or TerritoryIntendedUse.Raid1 or TerritoryIntendedUse.Raid2
            or TerritoryIntendedUse.AllianceRaid or TerritoryIntendedUse.ChaoticRaid
            or TerritoryIntendedUse.Frontline or TerritoryIntendedUse.RivalWings
            or TerritoryIntendedUse.CrystallineConflict or TerritoryIntendedUse.CrystallineConflictCustomMatch
            or TerritoryIntendedUse.DeepDungeon or TerritoryIntendedUse.VariantDungeon
            or TerritoryIntendedUse.CriterionDungeon or TerritoryIntendedUse.CriterionDungeonSavage
            or TerritoryIntendedUse.PreEwOverworldQuestBattle or TerritoryIntendedUse.SoloDuty
            or TerritoryIntendedUse.HallOfTheNovice or TerritoryIntendedUse.MaskedCarnival
            or TerritoryIntendedUse.TreasureMapInstance or TerritoryIntendedUse.Eureka or TerritoryIntendedUse.Bozja
            or TerritoryIntendedUse.DelubrumReginae or TerritoryIntendedUse.DelubrumReginaeSavage
            or TerritoryIntendedUse.OccultCrescent or TerritoryIntendedUse.CrucibleOfTheUnbroken;
    }

    private CompanionNameplateTarget? GetCompanionNameplateTarget()
    {
        var hideOwner = Configuration.HideMinionOwnerName;
        var useNpcName = Configuration.UseNpcNameOnMinionNameplate;
        if (!hideOwner && !useNpcName)
            return null;

        if (ClientState.IsGPosing)
        {
            return gposeRepresentation is { Stage: ApplyStage.Redrawn } pose
                ? new CompanionNameplateTarget(pose.Identity, true, hideOwner, useNpcName ? pose.TargetKey : null)
                : null;
        }

        return tracked is { Stage: ApplyStage.Redrawn } normal
            ? new CompanionNameplateTarget(
                normal.Identity,
                false,
                hideOwner,
                useNpcName ? PrototypeContract.GetTargetKey(normal.Mapping) : null)
            : null;
    }

    private void SetCompanionNameplateTarget(CompanionNameplateTarget? target)
    {
        if (companionNameplate?.Target == target)
            return;

        if (target is not { } current)
        {
            NamePlateGui.OnNamePlateUpdate -= ApplyCompanionNameplate;
            NamePlateGui.OnPostNamePlateUpdate -= RestoreCompanionNameplate;
            companionNameplate = null;
        }
        else
        {
            var npcName = current.NpcTarget is { } key ? ResolveNameplateNpcName(key) : null;
            if (companionNameplate is null)
            {
                NamePlateGui.OnNamePlateUpdate += ApplyCompanionNameplate;
                NamePlateGui.OnPostNamePlateUpdate += RestoreCompanionNameplate;
            }

            companionNameplate = (current, npcName is null ? null : Encoding.UTF8.GetBytes(npcName + '\0'));
        }

        NamePlateGui.RequestRedraw();
    }

    private static string? ResolveNameplateNpcName(PrototypeTargetKey key)
    {
        if (!PrototypeContract.TryGetTargetCandidate(key.SourceCompanionRowId, key.TargetRowId, out var mapping))
            return null;

        var language = ClientState.ClientLanguage;
        var nameRowId = mapping.TargetNameRowId ?? mapping.TargetRowId;
        var name = mapping.TargetKind switch
        {
            PrototypeTargetKind.EventNpc when DataManager.GetExcelSheet<Lumina.Excel.Sheets.ENpcResident>(language)
                .TryGetRow(nameRowId, out var resident) => resident.Singular.ExtractText(),
            PrototypeTargetKind.BattleNpc when DataManager.GetExcelSheet<Lumina.Excel.Sheets.BNpcName>(language)
                .TryGetRow(nameRowId, out var battleName) => battleName.Singular.ExtractText(),
            _ => null,
        };
        return string.IsNullOrEmpty(name) ? null : name;
    }

    private void ApplyCompanionNameplate(INamePlateUpdateContext context, IReadOnlyList<INamePlateUpdateHandler> plates)
    {
        if (companionNameplate is not { } nameplate)
            return;

        var (target, npcName) = nameplate;
        foreach (var plate in plates)
        {
            if (plate.GameObjectId != target.Identity.GameObjectId)
                continue;

            var resolved = target.HideMinion
                ? TryResolveHiddenCompanion(target.Identity, target.IsGPose, out var actor)
                : target.IsGPose
                    ? TryResolveGPoseRepresentation(target.Identity, out actor)
                    : TryResolve(target.Identity, out actor);
            if (!resolved || plate.GameObject?.Address != actor.Address)
                continue;

            var originalName = target.HideMinion || npcName is not null
                ? CopyNameplateField(plate.GetFieldAsSpan(NamePlateStringField.Name))
                : null;
            // The Companion owner line is built from the title string.
            var title = target.HideOwner || target.HideMinion
                ? plate.GetFieldAsSpan(NamePlateStringField.Title)
                : default;
            var originalTitle = title.IsEmpty ? null : CopyNameplateField(title);

            if (originalName is null && originalTitle is null)
                continue;

            modifiedNameplate = (plate, originalName, originalTitle);
            if (target.HideMinion)
                RemoveNameplateField(context, plate, NamePlateStringField.Name);
            else if (npcName is not null)
                SetNameplateField(context, plate, NamePlateStringField.Name, npcName);
            if (originalTitle is not null)
                RemoveNameplateField(context, plate, NamePlateStringField.Title);
            return;
        }
    }

    private static byte[] CopyNameplateField(ReadOnlySpan<byte> text)
    {
        var copy = new byte[text.Length + 1];
        text.CopyTo(copy);
        return copy;
    }

    private static void RemoveNameplateField(
        INamePlateUpdateContext context,
        INamePlateUpdateHandler plate,
        NamePlateStringField field)
    {
        // Preserve the marker Dalamud's nameplate parts use to leave removed fields empty.
        var data = (StringArrayData*)context.StringArrayDataAddress;
        data->StringArray[plate.ArrayIndex + (int)field] = (byte*)RemovedNameplateField.Value;
    }

    private static void SetNameplateField(
        INamePlateUpdateContext context,
        INamePlateUpdateHandler plate,
        NamePlateStringField field,
        ReadOnlySpan<byte> text)
    {
        var value = new Utf8String();
        try
        {
            value.SetString(text);
            // SetValueUtf8 has its own native entry point; the raw SetValue signature can fail to resolve.
            var data = (StringArrayData*)context.StringArrayDataAddress;
            data->SetValueUtf8(plate.ArrayIndex + (int)field, &value, managed: true, suppressUpdates: true);
        }
        finally
        {
            value.Dtor();
        }
    }

    private void RestoreCompanionNameplate(INamePlateUpdateContext context, IReadOnlyList<INamePlateUpdateHandler> plates)
    {
        if (modifiedNameplate is not { } original)
            return;

        // Restore the game's input strings after the addon has drawn the nameplate.
        modifiedNameplate = null;
        if (original.Name is { } name)
            SetNameplateField(context, original.Plate, NamePlateStringField.Name, name);
        if (original.Title is { } title)
            SetNameplateField(context, original.Plate, NamePlateStringField.Title, title);
    }

    private void UpdateCompanionTravel(TargetScanResult scan, bool isGPosing)
    {
        var action = Interlocked.Exchange(ref acceptedCompanionAction, null);
        if (!ClientState.IsLoggedIn || isGPosing || useActionHook?.IsEnabled != true)
        {
            companionTravel.Reset();
            nativeCompanionSelection.Reset();
            return;
        }

        if (action is not null)
            companionTravel.CancelForAction(action);

        var localPlayer = ObjectTable.LocalPlayer;
        var gameMain = GameMain.Instance();
        var territory = gameMain == null ? 0 : gameMain->CurrentTerritoryTypeId;
        var betweenAreas = ConditionState[ConditionFlag.BetweenAreas] || ConditionState[ConditionFlag.BetweenAreas51];
        var sceneReady = territory != 0 && gameMain->TerritoryLoadState == 2
            && localPlayer is not null && localPlayer.Address != nint.Zero && localPlayer.IsValid();
        nativeCompanionSelection.Observe(action, territory, sceneReady && !betweenAreas, scan.HasCompanion);
        if (scan.OwnedCompanion is { Snapshot: { DrawEnabled: true } selected }
            && nativeCompanionSelection.IsRequestedSummon(selected.RowId)
            && (!Configuration.IsMappingEnabled(selected.RowId)
                || !PrototypeContract.TryGetMapping(selected.RowId, out _)))
        {
            nativeCompanionSelection.CompleteAcquisition(selected.RowId);
        }

        var recovery = companionTravel.Observe(
            territory,
            betweenAreas,
            sceneReady,
            scan.OwnedCompanion?.Snapshot,
            scan.HasCompanion);
        if (recovery is not { } request || Volatile.Read(ref acceptedCompanionAction) is not null)
            return;

        var restrictedAreaDisplay = Configuration.ExperimentalEnableNormalCompanionSummon;
        if (!restrictedAreaDisplay && !request.WasDrawn)
            return;

        var originalStatus = restrictedAreaDisplay && request.WasDrawn
            ? null
            : GetOriginalCompanionActionStatus(request.RowId);
        if (!Configuration.AllowsTravelCompanionRecovery(originalStatus, request.WasDrawn))
        {
            if (originalStatus == Configuration.MinionHiddenActionStatus)
                SetTransition("travel_companion_restricted_area_disabled");
            return;
        }

        if (request.RedrawExisting && scan.OwnedCompanion is { } owned)
        {
            if (tracked is { Stage: not ApplyStage.Redrawn } applying && applying.Identity.Matches(owned.Actor))
                return; // The existing appearance apply already owns DrawObject creation.

            var scale = scan.Candidate?.Address == owned.Snapshot.Address ? scan.Mapping?.TargetModelScale : null;
            if (TryEnableAppearanceDraw(owned.Actor, scale))
            {
                SetTransition("travel_companion_draw_enabled");
                Log.Information("Companion draw enabled after travel. CompanionRowId={CompanionRowId}.", request.RowId);
            }
            return;
        }

        var character = (Character*)localPlayer!.Address;
        if (character->CompanionData.CompanionObject != null)
            return;

        character->CompanionData.SetupCompanion(unchecked((short)request.RowId), 1);
        SetTransition("travel_companion_recreation_requested");
        Log.Information("Companion recreation requested after travel. CompanionRowId={CompanionRowId}.", request.RowId);
    }

    private bool IsCompanionDisplayRestricted(uint companionRowId)
        => !Configuration.ExperimentalEnableNormalCompanionSummon
            && GetOriginalCompanionActionStatus(companionRowId) == Configuration.MinionHiddenActionStatus;

    private uint? GetOriginalCompanionActionStatus(uint companionRowId)
    {
        var actionManager = ActionManager.Instance();
        return actionManager == null || getActionStatusHook is null ? null : getActionStatusHook.Original(
            actionManager,
            ActionType.Companion,
            Configuration.GetCompanionActionRowId(companionRowId),
            0xE000_0000,
            checkRecastActive: false,
            checkCastingActive: false,
            outOptExtraInfo: null);
    }

    private void UpdateGPoseRepresentation(TargetScanResult normalScan)
    {
        if (!ClientState.IsGPosing)
        {
            if (wasGPosing)
            {
                gposeCameraGaze?.End();
                Log.Information("GPose exited; released GPose-only Companion representation tracking.");
            }

            wasGPosing = false;
            gposeRepresentation = null;
            SetGPoseStatus("outside");
            return;
        }

        if (!wasGPosing)
        {
            wasGPosing = true;
            gposeRepresentation = null;
            Log.Information("GPose entered; waiting for the visible Companion representation.");
        }

        ActorIdentity? sourceIdentity = tracked?.Identity ?? gposeRepresentation?.SourceIdentity;
        uint? sourceCompanionRowId = tracked?.Mapping.SourceCompanionRowId
            ?? gposeRepresentation?.SourceCompanionRowId;
        if (sourceIdentity is null && normalScan.Candidate is { } observedSource)
            sourceIdentity = ActorIdentity.From(observedSource);
        sourceCompanionRowId ??= normalScan.Mapping?.SourceCompanionRowId;

        if (sourceIdentity is not { } fixedSourceIdentity
            || sourceCompanionRowId is not { } fixedSourceCompanionRowId
            || !Configuration.IsMappingEnabled(fixedSourceCompanionRowId)
            || !PrototypeContract.TryGetSelectedMapping(
                fixedSourceCompanionRowId,
                Configuration.SelectedTargetRowIds,
                out var mapping))
        {
            gposeRepresentation = null;
            SetGPoseStatus("waiting_for_normal_companion");
            return;
        }

        var representation = FindGPoseRepresentation(fixedSourceIdentity);
        if (representation is null)
        {
            gposeRepresentation = null;
            SetGPoseStatus("waiting_for_unique_representation");
            return;
        }

        var identity = ActorIdentity.From(representation);
        var targetKey = PrototypeContract.GetTargetKey(mapping);
        if (gposeRepresentation is null
            || !gposeRepresentation.Identity.Equals(identity)
            || !gposeRepresentation.SourceIdentity.Equals(fixedSourceIdentity)
            || gposeRepresentation.SourceCompanionRowId != fixedSourceCompanionRowId
            || !gposeRepresentation.TargetKey.Equals(targetKey))
        {
            gposeRepresentation = new GPoseRepresentationState(
                identity,
                fixedSourceIdentity,
                fixedSourceCompanionRowId,
                targetKey,
                ApplyStage.Pending,
                nint.Zero);
            Log.Information(
                "GPose Companion representation resolved. SourceObjectIndex={SourceObjectIndex}, RepresentationObjectIndex={RepresentationObjectIndex}, RepresentationKind={RepresentationKind}, GameObjectId={GameObjectId:X16}, EntityId={EntityId:X8}.",
                fixedSourceIdentity.ObjectIndex,
                representation.ObjectIndex,
                representation.ObjectKind,
                representation.GameObjectId,
                representation.EntityId);
        }

        var state = gposeRepresentation;
        if (state is null || !TryResolveGPoseRepresentation(state.Identity, out var current))
        {
            gposeRepresentation = null;
            SetGPoseStatus("representation_disappeared");
            return;
        }

        var desired = desiredByTarget[state.TargetKey];
        if (state.Stage == ApplyStage.Redrawn)
        {
            PreserveModelScaleIfAvailable(current, mapping.TargetModelScale);

            var gameObject = (GameObject*)current.Address;
            var currentDrawObject = gameObject == null ? nint.Zero : (nint)gameObject->DrawObject;
            if (currentDrawObject == nint.Zero || currentDrawObject == state.AppliedDrawObject)
                return;

            gposeRepresentation = state with
            {
                Stage = ApplyStage.Pending,
                AppliedDrawObject = nint.Zero,
            };
            SetGPoseStatus("draw_object_recreated");
            Log.Information(
                "GPose Companion DrawObject recreated; reapplying configured NPC. CompanionRowId={CompanionRowId}, OldDrawObject=0x{OldDrawObject:X16}, NewDrawObject=0x{NewDrawObject:X16}.",
                mapping.SourceCompanionRowId,
                state.AppliedDrawObject,
                currentDrawObject);
            return;
        }

        if (state.Stage == ApplyStage.Pending)
        {
            var gameObject = (GameObject*)current.Address;
            if (gameObject == null || gameObject->DrawObject == null || gameObject->GetCharacterBase() == null)
            {
                SetGPoseStatus("representation_draw_pending");
                return;
            }

            if (!TryApplyAppearance(current, desired, mapping.TargetModelScale))
            {
                gposeRepresentation = state with { Stage = ApplyStage.Failed };
                SetGPoseStatus("appearance_apply_failed");
                Log.Error(
                    "Failed to apply {TargetName} to the GPose Companion representation.",
                    mapping.TargetName);
                return;
            }

            gposeRepresentation = state with { Stage = ApplyStage.Verify };
            SetGPoseStatus("appearance_verify_pending");
            return;
        }

        if (state.Stage == ApplyStage.Failed)
            return;

        if (!IsAppearanceApplied(current, desired, mapping.TargetModelScale))
        {
            SetGPoseStatus("appearance_verify_pending");
            return;
        }

        var verifiedGameObject = (GameObject*)current.Address;
        var appliedDrawObject = verifiedGameObject == null
            ? nint.Zero
            : (nint)verifiedGameObject->DrawObject;
        if (appliedDrawObject == nint.Zero)
        {
            SetGPoseStatus("appearance_verify_pending");
            return;
        }

        gposeRepresentation = state with
        {
            Stage = ApplyStage.Redrawn,
            AppliedDrawObject = appliedDrawObject,
        };
        SetGPoseStatus("appearance_redrawn");
        Log.Information(
            "NPC appearance applied to GPose Companion representation. Companion={CompanionRowId}, Target={TargetKind}#{TargetRowId} ({TargetName}), RepresentationObjectIndex={ObjectIndex}.",
            mapping.SourceCompanionRowId,
            mapping.TargetKind,
            mapping.TargetRowId,
            mapping.TargetName,
            current.ObjectIndex);
    }

    private static IGameObject? FindGPoseRepresentation(ActorIdentity source)
    {
        var candidates = ObjectTable
            .Where(candidate => candidate is ICharacter
                && candidate.Address != nint.Zero
                && candidate.IsValid()
                && candidate.ObjectIndex != source.ObjectIndex
                && !source.Matches(candidate))
            .ToArray();

        var match = UniqueCandidate(
            candidates,
            candidate => source.GameObjectId != 0 && candidate.GameObjectId == source.GameObjectId);
        match ??= UniqueCandidate(
            candidates,
            candidate => source.EntityId is not 0 and not 0xE0000000
                && candidate.EntityId == source.EntityId);
        match ??= UniqueCandidate(
            candidates,
            candidate => candidate.BaseId == source.BaseId);
        return match;
    }

    private static IGameObject? UniqueCandidate(
        IEnumerable<IGameObject> candidates,
        Func<IGameObject, bool> predicate)
    {
        using var enumerator = candidates.Where(predicate).Take(2).GetEnumerator();
        if (!enumerator.MoveNext())
            return null;

        var first = enumerator.Current;
        return enumerator.MoveNext() ? null : first;
    }

    private static bool TryResolveGPoseRepresentation(ActorIdentity identity, out IGameObject actor)
    {
        var current = ObjectTable[identity.ObjectIndex];
        if (current is null
            || current is not ICharacter
            || current.Address == nint.Zero
            || !current.IsValid()
            || !identity.Matches(current))
        {
            actor = null!;
            return false;
        }

        actor = current;
        return true;
    }

    private void SetGPoseStatus(string status)
    {
        if (gposeStatus == status)
            return;

        gposeStatus = status;
        Log.Information("GPose Companion representation state changed: {Status}.", status);
    }

    private void UpdateTarget(IGameObject? candidate, PrototypeMapping? mapping)
    {
        ClearFailureWhenIdentityChanges(candidate);

        if (tracked is not null
            && (candidate is null || !tracked.Identity.Matches(candidate)))
        {
            var trackedIdentityStillPresent = IsIdentityPresent(tracked.Identity);
            var trackedMappingStillEnabled = Configuration.IsMappingEnabled(
                tracked.Mapping.SourceCompanionRowId);

            if (candidate is null
                && trackedIdentityStillPresent
                && trackedMappingStillEnabled)
            {
                if (tracked.Stage == ApplyStage.Redrawn
                    && TryResolve(tracked.Identity, out var retainedActor))
                {
                    PreserveModelScaleIfAvailable(retainedActor, tracked.Mapping.TargetModelScale);
                }

                return;
            }

            var restoreDisabledMapping = candidate is null
                && trackedIdentityStillPresent
                && !trackedMappingStillEnabled;
            if (restoreDisabledMapping
                && TryResolve(tracked.Identity, out var oldActor)
                && !TryRestoreTrackedAppearance(oldActor, tracked))
            {
                Log.Error("Failed to restore the tracked Companion after its mapping was disabled.");
                lastError = "previous_actor_restore_failed";
            }

            tracked = null;
            SetTransition(restoreDisabledMapping
                ? "tracked_actor_restored_after_mapping_disabled"
                : "tracked_actor_released");
        }

        if (tracked is not null
            && candidate is not null
            && mapping is not null
            && tracked.Identity.Matches(candidate)
            && PrototypeContract.GetTargetKey(tracked.Mapping) != PrototypeContract.GetTargetKey(mapping))
        {
            var previous = tracked;
            if (!TryResolve(previous.Identity, out var oldActor))
            {
                Log.Error("Failed to restore the tracked Companion after its target selection changed.");
                lastError = "target_selection_restore_failed";
                failedActor = new FailedActorState(previous.Identity, previous.Mapping);
                tracked = null;
                SetTransition("target_selection_restore_failed");
                return;
            }

            ReleaseStandingPose();
            tracked = previous with
            {
                Mapping = mapping,
                Stage = ApplyStage.Pending,
                AppliedDrawObject = nint.Zero,
                InitialNativeSummon = false,
            };
            lastError = null;
            SetTransition("target_selection_changed");
        }

        if (candidate is null || mapping is null)
        {
            if (failedActor is null)
                lastError = null;
            return;
        }

        var identity = ActorIdentity.From(candidate);
        if (failedActor is { } failed && failed.Identity.Equals(identity))
            return;

        if (tracked is null)
        {
            if (!nativeCompanionSelection.AllowsAcquisition(identity.BaseId))
            {
                SetTransition("normal_summon_target_pending");
                return;
            }

            if (!IsSourceModelReady(candidate, mapping))
            {
                SetTransition("source_model_pending");
                return;
            }

            if (!TryCapture(candidate, out var original)
                || !TryCaptureModelScale(candidate, mapping.TargetModelScale, out var originalModelScale))
            {
                SetTransition("capture_not_ready");
                return;
            }

            tracked = new TrackedActor(
                identity,
                original,
                originalModelScale,
                mapping,
                ApplyStage.Pending,
                nint.Zero,
                nativeCompanionSelection.CompleteAcquisition(identity.BaseId));
            lastError = null;
            SetTransition("target_acquired");
            Log.Information(
                "Target Companion acquired. ObjectIndex={ObjectIndex}, GameObjectId={GameObjectId:X16}.",
                identity.ObjectIndex,
                identity.GameObjectId);
        }

        AdvanceTrackedActor();
    }

    private bool IsSourceModelReady(IGameObject actor, PrototypeMapping mapping)
    {
        var character = (Character*)actor.Address;
        return character != null
            && sourceModelCharaBySource.TryGetValue(mapping.SourceCompanionRowId, out var expectedModelCharaId)
            && character->ModelContainer.ModelCharaId == checked((int)expectedModelCharaId);
    }

    private void AdvanceTrackedActor()
    {
        var state = tracked;
        if (state is null)
            return;

        if (!TryResolve(state.Identity, out var current))
        {
            tracked = null;
            return;
        }

        var desired = desiredByTarget[PrototypeContract.GetTargetKey(state.Mapping)];
        if (state.Stage == ApplyStage.Redrawn)
        {
            PreserveModelScaleIfAvailable(current, state.Mapping.TargetModelScale);

            var gameObject = (GameObject*)current.Address;
            var currentDrawObject = gameObject == null ? nint.Zero : (nint)gameObject->DrawObject;
            if (currentDrawObject == nint.Zero)
                return;

            var drawObjectRecreated = currentDrawObject != state.AppliedDrawObject;
            var appearanceDrifted = !IsAppearanceApplied(
                current,
                desired,
                state.Mapping.TargetModelScale);
            if (!drawObjectRecreated && !appearanceDrifted)
                return;

            var character = (Character*)current.Address;
            var characterBase = !appearanceDrifted ? gameObject->GetCharacterBase() : null;
            if (IsRecreatedHumanAppearanceApplied(character, characterBase, desired))
            {
                PreserveCompanionFade(character, characterBase);
                tracked = state with { AppliedDrawObject = currentDrawObject };
                Log.Information(
                    "Companion DrawObject recreated with its NPC appearance intact. CompanionRowId={CompanionRowId}, DrawObject=0x{DrawObject:X16}.",
                    state.Mapping.SourceCompanionRowId,
                    currentDrawObject);
                return;
            }

            tracked = state with
            {
                Stage = ApplyStage.Pending,
                AppliedDrawObject = nint.Zero,
            };
            if (drawObjectRecreated)
            {
                SetTransition("draw_object_recreated");
                Log.Information(
                    "Companion DrawObject recreated; reapplying configured NPC. CompanionRowId={CompanionRowId}, OldDrawObject=0x{OldDrawObject:X16}, NewDrawObject=0x{NewDrawObject:X16}.",
                    state.Mapping.SourceCompanionRowId,
                    state.AppliedDrawObject,
                    currentDrawObject);
            }
            else
            {
                SetTransition("appearance_drift_detected");
                Log.Information(
                    "Companion appearance drifted while retaining its DrawObject; reapplying configured NPC. CompanionRowId={CompanionRowId}, DrawObject=0x{DrawObject:X16}.",
                    state.Mapping.SourceCompanionRowId,
                    currentDrawObject);
            }
            return;
        }

        var drawEnabled = ObserveTravelCompanion((GameObject*)current.Address).DrawEnabled;
        var ownsHiddenDraw = OwnsHiddenCompanionDraw(state);
        if (!drawEnabled && !ownsHiddenDraw && IsCompanionDisplayRestricted(state.Identity.BaseId))
            return;

        var appliedMapping = PrototypeContract.GetAppearanceMapping(state.Mapping);
        if (state.Stage == ApplyStage.Pending)
        {
            if (!TryWrite(current, desired))
            {
                Log.Error("{TargetName} backing write failed.", state.Mapping.TargetName);
                lastError = "appearance_write_failed";
                SetTransition("appearance_write_failed");
                FailCurrentActor();
                return;
            }

            state = state with { Stage = ApplyStage.BackingWritten };
            tracked = state;
            if (!state.InitialNativeSummon)
            {
                SetTransition("appearance_backing_written");
                return;
            }
        }

        if (state.Stage == ApplyStage.BackingWritten)
        {
            if (!TryDisableAppearanceDraw(current))
            {
                lastError = "appearance_disable_failed";
                SetTransition("appearance_disable_failed");
                FailCurrentActor();
                return;
            }

            state = state with
            {
                Stage = ApplyStage.Disabled,
                DrawDisabledInScene = drawEnabled || ownsHiddenDraw ? companionTravel.DrawingScene : null,
            };
            tracked = state;
            // Continue now when the original draw object has already been removed.
            if (!state.InitialNativeSummon || ((GameObject*)current.Address)->DrawObject != null)
            {
                SetTransition("appearance_disabled");
                return;
            }
        }

        if (state.Stage == ApplyStage.Disabled)
        {
            if (!TryWrite(current, desired))
            {
                Log.Error("{TargetName} hidden backing write failed.", state.Mapping.TargetName);
                lastError = "appearance_hidden_write_failed";
                SetTransition("appearance_hidden_write_failed");
                FailCurrentActor();
                return;
            }

            if (!state.InitialNativeSummon)
            {
                tracked = state with { Stage = ApplyStage.HiddenBackingWritten };
                SetTransition("appearance_hidden_backing_written");
                return;
            }
        }

        if (state.Stage is ApplyStage.HiddenBackingWritten or ApplyStage.Disabled)
        {
            if (!TryEnableAppearanceDraw(current, state.Mapping.TargetModelScale, preserveGameFade: true))
            {
                lastError = "appearance_enable_failed";
                SetTransition("appearance_enable_failed");
                FailCurrentActor();
                return;
            }

            state = state with { Stage = ApplyStage.Enabled, DrawDisabledInScene = null };
            tracked = state;
            if (!state.InitialNativeSummon)
            {
                SetTransition("appearance_enabled");
                return;
            }
        }

        if (state.Stage == ApplyStage.Enabled)
        {
            var finalizeResult = TryFinalizeAppearance(
                current, desired, state.Mapping.TargetModelScale, state.InitialNativeSummon);
            if (finalizeResult == AppearanceFinalizeResult.Pending)
            {
                SetTransition("appearance_finalize_pending");
                return;
            }

            if (finalizeResult == AppearanceFinalizeResult.Failed)
            {
                Log.Error(
                    "{TargetName} equipment finalization failed; stopping for the current actor without rollback.",
                    state.Mapping.TargetName);
                lastError = "appearance_finalize_failed";
                SetTransition("appearance_finalize_failed");
                FailCurrentActor();
                return;
            }

            tracked = state with { Stage = ApplyStage.Verify, InitialNativeSummon = false };
            SetTransition("appearance_verify_pending");
            return;
        }

        if (!IsAppearanceApplied(current, desired, state.Mapping.TargetModelScale))
        {
            SetTransition("appearance_verify_pending");
            return;
        }

        var verifiedGameObject = (GameObject*)current.Address;
        var appliedDrawObject = verifiedGameObject == null
            ? nint.Zero
            : (nint)verifiedGameObject->DrawObject;
        if (appliedDrawObject == nint.Zero)
        {
            SetTransition("appearance_verify_pending");
            return;
        }

        tracked = state with
        {
            Stage = ApplyStage.Redrawn,
            AppliedDrawObject = appliedDrawObject,
        };
        lastError = null;
        SetTransition("appearance_redrawn");
        Log.Information(
            "NPC appearance applied. Companion={CompanionRowId}, Selected={SelectedKind}#{SelectedRowId}, Applied={AppliedKind}#{AppliedRowId} ({AppliedName}), ModelChara={ModelCharaRowId}, Body=0x{Body:X16}, Legs=0x{Legs:X16}, Feet=0x{Feet:X16}.",
            state.Mapping.SourceCompanionRowId,
            state.Mapping.TargetKind,
            state.Mapping.TargetRowId,
            appliedMapping.TargetKind,
            appliedMapping.TargetRowId,
            appliedMapping.TargetName,
            desired.ModelCharaId,
            desired.Equipment[1],
            desired.Equipment[3],
            desired.Equipment[4]);
        if (state.Mapping.TargetModelScale is { } modelScale)
            Log.Information("{TargetName} draw-model scale set to {ModelScale}.", state.Mapping.TargetName, modelScale);
    }

    private void FailCurrentActor()
    {
        var state = tracked;
        if (state is null)
            return;

        ReleaseStandingPose();
        failedActor = new FailedActorState(state.Identity, state.Mapping);
        tracked = null;
    }

    private void ClearFailureWhenIdentityChanges(IGameObject? candidate)
    {
        if (failedActor is not { } failure)
            return;

        if (IsIdentityPresent(failure.Identity)
            && (candidate is null || failure.Identity.Matches(candidate)))
        {
            return;
        }

        failedActor = null;
        lastError = null;
    }

    private static bool IsIdentityPresent(ActorIdentity identity)
    {
        var current = ObjectTable[identity.ObjectIndex];
        return current is not null
            && current.Address != nint.Zero
            && current.IsValid()
            && current.ObjectKind == ObjectKind.Companion
            && identity.Matches(current);
    }

    private TargetScanResult ScanTargets()
    {
        var localPlayer = ObjectTable.LocalPlayer;
        var localPlayerAvailable = localPlayer is not null && localPlayer.Address != nint.Zero;
        var attachedCompanion = localPlayerAvailable
            ? (nint)((Character*)localPlayer!.Address)->CompanionData.CompanionObject
            : nint.Zero;
        var observations = new List<CompanionRuntimeObservation>();
        var ownedTargets = new List<TargetCandidate>();
        var validSourceCount = 0;
        var ownedCount = 0;
        IGameObject? ownedCompanion = null;

        foreach (var candidate in ObjectTable)
        {
            if (candidate.ObjectKind != ObjectKind.Companion)
                continue;

            var valid = candidate.Address != nint.Zero && candidate.IsValid();
            var ownership = ObserveOwnership(candidate, localPlayerAvailable ? localPlayer : null, valid);
            observations.Add(ObserveCompanion(candidate, valid, ownership));
            if (ownership.IsOwned)
            {
                ownedCount++;
                if (ownedCount == 1 || candidate.Address == attachedCompanion)
                    ownedCompanion = candidate;
            }

            if (!valid
                || !PrototypeContract.TryGetMapping(candidate.BaseId, out _)
                || !Configuration.IsMappingEnabled(candidate.BaseId))
            {
                continue;
            }

            validSourceCount++;
            if (ownership.IsOwned
                && PrototypeContract.TryGetSelectedMapping(
                    candidate.BaseId,
                    Configuration.SelectedTargetRowIds,
                    out var selectedMapping))
            {
                ownedTargets.Add(new TargetCandidate(candidate, selectedMapping));
            }
        }

        var selectionState = !localPlayerAvailable
            ? "local_player_unavailable"
            : observations.Count == 0
                ? "no_companion"
                : validSourceCount == 0
                    ? "source_not_present"
                    : ownedTargets.Count == 0
                        ? "source_not_owned"
                        : ownedTargets.Count > 1
                            ? "multiple_owned_sources"
                            : "target_ready";

        var localPlayerObservation = localPlayerAvailable
            ? ObserveLocalPlayer(localPlayer!)
            : null;

        ObservedTravelCompanion? travelCompanion = null;
        if (ownedCompanion is not null && (ownedCount == 1 || ownedCompanion.Address == attachedCompanion))
        {
            travelCompanion = new ObservedTravelCompanion(
                ownedCompanion, ObserveTravelCompanion((GameObject*)ownedCompanion.Address));
        }

        return new TargetScanResult(
            ownedTargets.Count == 1 ? ownedTargets[0].Actor : null,
            ownedTargets.Count == 1 ? ownedTargets[0].Mapping : null,
            localPlayerObservation,
            selectionState,
            observations,
            travelCompanion,
            attachedCompanion != nint.Zero || ownedCount > 0);
    }

    private static TravelCompanion ObserveTravelCompanion(GameObject* actor)
        => new(actor->BaseId, (nint)actor,
            actor->DrawObject != null && (actor->RenderFlags & NativeVisibilityFlags.Model) == 0);

    private static TravelCompanion? ObserveAttachedCompanion()
    {
        if (ObjectTable.LocalPlayer is not { } player || player.Address == nint.Zero)
            return null;

        var actor = (GameObject*)((Character*)player.Address)->CompanionData.CompanionObject;
        return actor == null ? null : ObserveTravelCompanion(actor);
    }

    private void UpdateNormalSummonUnlockState()
    {
        var bypassCount = Interlocked.Read(ref normalSummonBypassCount);
        if (bypassCount == normalSummonLastReportedBypassCount)
            return;

        var firstBypass = normalSummonLastReportedBypassCount == 0;
        normalSummonLastReportedBypassCount = bypassCount;
        if (!firstBypass)
            return;

        SetTransition("normal_summon_status_bypassed");
        Log.Warning(
            "Normal Companion summon status bypassed. CompanionRowId={CompanionRowId}, OriginalStatus={OriginalStatus}, BypassCount={BypassCount}.",
            Volatile.Read(ref normalSummonLastBypassedRowId),
            Volatile.Read(ref normalSummonLastOriginalStatus),
            bypassCount);
    }

    private uint GetActionStatusDetour(
        ActionManager* actionManager,
        ActionType actionType,
        uint actionId,
        ulong targetId,
        bool checkRecastActive,
        bool checkCastingActive,
        uint* outOptExtraInfo)
    {
        var originalStatus = getActionStatusHook!.Original(
            actionManager,
            actionType,
            actionId,
            targetId,
            checkRecastActive,
            checkCastingActive,
            outOptExtraInfo);
        if (Volatile.Read(ref normalSummonUnlockEnabled) != 1
            || actionType != ActionType.Companion
            || originalStatus != Configuration.MinionHiddenActionStatus)
        {
            return originalStatus;
        }

        Volatile.Write(ref normalSummonLastBypassedRowId, unchecked((int)actionId));
        Volatile.Write(ref normalSummonLastOriginalStatus, unchecked((int)originalStatus));
        Interlocked.Exchange(ref normalSummonLastBypassedUtcTicks, DateTime.UtcNow.Ticks);
        Interlocked.Increment(ref normalSummonBypassCount);
        return 0;
    }

    private bool UseActionDetour(
        ActionManager* actionManager,
        ActionType actionType,
        uint actionId,
        ulong targetId,
        uint extraParam,
        ActionManager.UseActionMode mode,
        uint comboRouteId,
        bool* outOptAreaTargeted)
    {
        var isCompanionAction = actionType == ActionType.Companion;
        var resolvedActionId = isCompanionAction
            ? Configuration.ResolveCompanionAction(actionId)
            : actionId;
        var leaderSelection = actionId == 71 && resolvedActionId != actionId;
        var unlockCompanionAction = Volatile.Read(ref normalSummonUnlockEnabled) == 1
            && isCompanionAction;
        var originalStatus = unlockCompanionAction || leaderSelection
            ? getActionStatusHook!.Original(
                actionManager,
                actionType,
                actionId,
                targetId,
                true,
                true,
                null)
            : 0;

        if (leaderSelection && Configuration.UseLocalLeaderTransition(originalStatus))
        {
            // Only row 71 is unlockable. Keep its native eligibility result,
            // then supply the selected real row to the existing local transition.
            // Do not also execute row 71: it would summon the Grand Company choice.
            Volatile.Write(ref normalSummonLastIconClickRowId, unchecked((int)actionId));
            Interlocked.Increment(ref normalSummonIconClickCount);
            return InvokeLocalCompanionTransition(actionId, resolvedActionId, true);
        }

        var previousCompanion = isCompanionAction ? ObserveAttachedCompanion() : null;
        var originalResult = useActionHook!.Original(
            actionManager,
            actionType,
            actionId,
            targetId,
            extraParam,
            mode,
            comboRouteId,
            outOptAreaTargeted);
        if (isCompanionAction && originalResult)
        {
            // Row 71 can produce any Grand Company variant in the native path.
            uint? nativeRequestedRow = actionId != 71 && originalStatus != Configuration.MinionHiddenActionStatus
                ? actionId
                : null;
            Volatile.Write(
                ref acceptedCompanionAction,
                new AcceptedCompanionAction(previousCompanion, NativeRequestedRow: nativeRequestedRow));
        }

        if (!unlockCompanionAction)
        {
            return originalResult;
        }

        Volatile.Write(ref normalSummonLastIconClickRowId, unchecked((int)actionId));
        Interlocked.Increment(ref normalSummonIconClickCount);
        if (originalStatus != Configuration.MinionHiddenActionStatus)
        {
            Volatile.Write(
                ref normalSummonLastIconClickResult,
                originalResult ? "original_action_executed" : "original_action_rejected");
            return originalResult;
        }

        var previousNativeCompanion = ObserveAttachedCompanion();
        var nativeResult = actionManager->UseActionLocation(
            actionType,
            actionId,
            targetId,
            null,
            extraParam);
        Volatile.Write(
            ref normalSummonLastIconClickResult,
            nativeResult ? "native_action_executed" : "native_action_rejected");
        Log.Information(
            "Companion click native action result. CompanionRowId={CompanionRowId}, OriginalStatus={OriginalStatus}, OriginalResult={OriginalResult}, UseActionLocationResult={NativeResult}.",
            actionId,
            originalStatus,
            originalResult,
            nativeResult);
        if (nativeResult)
        {
            Volatile.Write(ref acceptedCompanionAction, new AcceptedCompanionAction(previousNativeCompanion));
            return true;
        }

        return InvokeLocalCompanionTransition(actionId, actionId, false);
    }

    private bool InvokeLocalCompanionTransition(uint clickedActionId, uint actionId, bool leaderSelection)
    {
        if (ObjectTable.LocalPlayer is not { } localPlayer || localPlayer.Address == nint.Zero)
        {
            Volatile.Write(ref normalSummonLastIconClickResult, "local_companion_unavailable");
            return false;
        }

        try
        {
            var character = (Character*)localPlayer.Address;
            var previousCompanion = ObserveAttachedCompanion();
            var activeCompanionRowId = previousCompanion?.RowId ?? character->CompanionData.CompanionId;
            var requestedCompanionRowId = leaderSelection
                ? Configuration.GetLeaderTransition(actionId, activeCompanionRowId, previousCompanion is not null)
                : Configuration.GetLocalCompanionTransition(actionId, activeCompanionRowId, previousCompanion is not null);
            character->CompanionData.SetupCompanion(
                unchecked((short)requestedCompanionRowId),
                1);
            Volatile.Write(ref acceptedCompanionAction, new AcceptedCompanionAction(
                previousCompanion, requestedCompanionRowId == 0 ? null : requestedCompanionRowId));

            var result = requestedCompanionRowId == 0
                ? "local_companion_dismiss_invoked"
                : activeCompanionRowId == 0
                    ? "local_companion_summon_invoked"
                    : "local_companion_replace_invoked";
            Volatile.Write(ref normalSummonLastIconClickResult, result);
            Log.Information(
                "Companion click local transition invoked. ClickedCompanionRowId={ClickedCompanionRowId}, ActiveCompanionRowId={ActiveCompanionRowId}, RequestedCompanionRowId={RequestedCompanionRowId}, TransitionParameter=1, Result={Result}.",
                clickedActionId,
                activeCompanionRowId,
                requestedCompanionRowId,
                result);
            return true;
        }
        catch (Exception exception)
        {
            Volatile.Write(ref normalSummonLastIconClickResult, "local_companion_invoke_failed");
            Log.Error(
                exception,
                "Companion click local transition failed. CompanionRowId={CompanionRowId}.",
                actionId);
            return false;
        }
    }

    private NormalCompanionSummonUnlockObservation ObserveNormalCompanionSummonUnlock()
    {
        var bypassCount = Interlocked.Read(ref normalSummonBypassCount);
        var lastBypassedRowId = Volatile.Read(ref normalSummonLastBypassedRowId);
        var lastOriginalStatus = Volatile.Read(ref normalSummonLastOriginalStatus);
        var lastBypassedUtcTicks = Interlocked.Read(ref normalSummonLastBypassedUtcTicks);
        var companionObserved = lastBypassedRowId > 0
            && lastScan.Companions.Any(companion =>
                companion.IsValid
                && companion.IsOwnedByLocalPlayer
                && companion.BaseId == (uint)lastBypassedRowId);
        var hookAvailable = getActionStatusHook is not null;
        var hookEnabled = getActionStatusHook?.IsEnabled == true;
        var actionHookAvailable = useActionHook is not null;
        var actionHookEnabled = useActionHook?.IsEnabled == true;
        var iconClickCount = Interlocked.Read(ref normalSummonIconClickCount);
        var lastIconClickRowId = Volatile.Read(ref normalSummonLastIconClickRowId);
        var lastIconClickResult = Volatile.Read(ref normalSummonLastIconClickResult);
        var result = !Configuration.ExperimentalEnableNormalCompanionSummon
            ? "disabled"
            : !hookAvailable || !actionHookAvailable
                ? "hook_unavailable"
                : companionObserved
                    ? "companion_observed"
                    : iconClickCount > 0
                        ? lastIconClickResult ?? "icon_click_observed"
                    : bypassCount > 0
                        ? "status_bypassed"
                        : "ready";

        return new NormalCompanionSummonUnlockObservation(
            Configuration.ExperimentalEnableNormalCompanionSummon,
            hookAvailable,
            hookEnabled,
            actionHookAvailable,
            actionHookEnabled,
            "all_companion_rows",
            bypassCount,
            lastBypassedRowId > 0 ? unchecked((uint)lastBypassedRowId) : null,
            lastOriginalStatus > 0 ? unchecked((uint)lastOriginalStatus) : null,
            lastBypassedUtcTicks > 0
                ? new DateTimeOffset(new DateTime(lastBypassedUtcTicks, DateTimeKind.Utc))
                : null,
            iconClickCount,
            lastIconClickRowId > 0 ? unchecked((uint)lastIconClickRowId) : null,
            lastIconClickResult,
            result,
            companionObserved);
    }

    private static bool IsOwnedByLocalPlayer(IGameObject candidate, IGameObject localPlayer)
        => ObserveOwnership(candidate, localPlayer, candidate.Address != nint.Zero && candidate.IsValid()).IsOwned;

    private static OwnershipObservation ObserveOwnership(
        IGameObject candidate,
        IGameObject? localPlayer,
        bool candidateValid)
    {
        if (!candidateValid)
            return new OwnershipObservation(false, "candidate_invalid");
        if (localPlayer is null || localPlayer.Address == nint.Zero)
            return new OwnershipObservation(false, "local_player_unavailable");

        var companion = (Companion*)candidate.Address;
        if (companion->Owner == (BattleChara*)localPlayer.Address)
            return new OwnershipObservation(true, "native_owner_pointer");

        var localEntityId = GetObjectIdPart(localPlayer.EntityId);
        var localGameObjectId = GetObjectIdPart(localPlayer.GameObjectId);
        var ownerId = GetObjectIdPart(candidate.OwnerId);
        if (IsSameObjectId(ownerId, localEntityId))
            return new OwnershipObservation(true, "owner_id_matches_entity_id");
        if (IsSameObjectId(ownerId, localGameObjectId))
            return new OwnershipObservation(true, "owner_id_matches_game_object_id");
        return new OwnershipObservation(false, "owner_mismatch");
    }

    private static CompanionRuntimeObservation ObserveCompanion(
        IGameObject candidate,
        bool valid,
        OwnershipObservation ownership)
    {
        int? modelCharaId = null;
        var drawObject = Hex(0);
        var renderFlags = Hex(0);
        string? modelType = null;

        if (valid)
        {
            var character = (Character*)candidate.Address;
            var gameObject = (GameObject*)candidate.Address;
            modelCharaId = character->ModelContainer.ModelCharaId;
            drawObject = Hex((ulong)(nuint)gameObject->DrawObject);
            renderFlags = Hex((ulong)gameObject->RenderFlags);
            var characterBase = gameObject->GetCharacterBase();
            modelType = characterBase == null ? null : characterBase->GetModelType().ToString();
        }

        return new CompanionRuntimeObservation(
            candidate.ObjectIndex,
            Hex((ulong)(nuint)candidate.Address),
            candidate.BaseId,
            candidate.Name.ToString(),
            Hex(candidate.GameObjectId),
            Hex(candidate.EntityId),
            Hex(candidate.OwnerId),
            valid,
            ownership.IsOwned,
            ownership.Evidence,
            modelCharaId,
            drawObject,
            renderFlags,
            modelType);
    }

    private static LocalPlayerRuntimeObservation ObserveLocalPlayer(IGameObject localPlayer)
    {
        var character = (Character*)localPlayer.Address;
        return new LocalPlayerRuntimeObservation(
            localPlayer.ObjectIndex,
            Hex((ulong)(nuint)localPlayer.Address),
            Hex(localPlayer.GameObjectId),
            Hex(localPlayer.EntityId),
            character->CompanionData.CompanionId,
            Hex((ulong)(nuint)character->CompanionData.CompanionObject),
            Hex((ulong)(nuint)character->ChildObject));
    }

    private FootstepIdentity? ResolveFootstepSource(nint address)
    {
        if (disposed || !Configuration.UseMinionFootsteps)
            return null;

        if (tracked is { } normal
            && Configuration.IsMappingEnabled(normal.Mapping.SourceCompanionRowId)
            && TryResolve(normal.Identity, out var actor)
            && actor.Address == address)
        {
            return sourceFootsteps[normal.Mapping.SourceCompanionRowId];
        }

        if (gposeRepresentation is { } pose
            && Configuration.IsMappingEnabled(pose.SourceCompanionRowId)
            && TryResolveGPoseRepresentation(pose.Identity, out var representation)
            && representation.Address == address)
        {
            return sourceFootsteps[pose.SourceCompanionRowId];
        }

        return null;
    }

    private static bool TryCapture(IGameObject actor, out AppearancePayload appearance)
    {
        var character = (Character*)actor.Address;
        var gameObject = (GameObject*)actor.Address;
        var characterBase = gameObject == null ? null : gameObject->GetCharacterBase();
        if (character == null || gameObject == null || gameObject->DrawObject == null || characterBase == null)
        {
            appearance = null!;
            return false;
        }

        appearance = new AppearancePayload(
            checked((uint)character->ModelContainer.ModelCharaId),
            character->DrawData.CustomizeData.Data.ToArray(),
            character->DrawData.EquipmentModelIds.ToArray().Select(static item => item.Value).ToArray(),
            characterBase->GetModelType() == CharacterBase.ModelType.Human,
            *((byte*)&character->ModelContainer + ModelContainerCachedTypeOffset),
            character->Vfx.VoiceId);
        return appearance.Customize.Length == 26 && appearance.Equipment.Length == 10;
    }

    private static bool TryWrite(IGameObject actor, AppearancePayload appearance)
    {
        var character = (Character*)actor.Address;
        if (character == null
            || appearance.Customize.Length != character->DrawData.CustomizeData.Data.Length
            || appearance.Equipment.Length != character->DrawData.EquipmentModelIds.Length)
        {
            return false;
        }

        character->ModelContainer.ModelCharaId = checked((int)appearance.ModelCharaId);
        appearance.Customize.AsSpan().CopyTo(character->DrawData.CustomizeData.Data);
        for (var index = 0; index < appearance.Equipment.Length; ++index)
            character->DrawData.EquipmentModelIds[index].Value = appearance.Equipment[index];
        var cachedType = (byte*)&character->ModelContainer + ModelContainerCachedTypeOffset;
        var previousType = *cachedType;
        var previousVoiceId = character->Vfx.VoiceId;
        *cachedType = appearance.CachedModelType;
        if (appearance.VoiceId is { } voiceId)
            character->Vfx.VoiceId = voiceId;
        Log.Information(
            "Appearance audio written. ObjectIndex={ObjectIndex}, CachedType={PreviousType}->{CachedType}, VoiceId={PreviousVoiceId}->{VoiceId}.",
            actor.ObjectIndex, previousType, *cachedType, previousVoiceId, character->Vfx.VoiceId);
        return true;
    }

    private static bool TryCaptureModelScale(
        IGameObject actor,
        float? targetModelScale,
        out float? originalModelScale)
    {
        originalModelScale = null;
        if (targetModelScale is null)
            return true;

        var gameObject = (GameObject*)actor.Address;
        var characterBase = gameObject == null ? null : gameObject->GetCharacterBase();
        if (characterBase == null)
            return false;

        originalModelScale = *(float*)((byte*)characterBase + CharacterBaseModelScaleOffset);
        return true;
    }

    private bool TryRestoreTrackedAppearance(IGameObject actor, TrackedActor state)
    {
        ReleaseStandingPose();
        var keepHidden = !ObserveTravelCompanion((GameObject*)actor.Address).DrawEnabled
            && !OwnsHiddenCompanionDraw(state)
            && IsCompanionDisplayRestricted(actor.BaseId);
        return TryApplyAppearance(actor, state.Original, state.OriginalModelScale, keepHidden);
    }

    private bool OwnsHiddenCompanionDraw(TrackedActor state)
        => state.DrawDisabledInScene is { } scene && companionTravel.DrawingScene == scene;

    private static bool TryApplyAppearance(
        IGameObject actor,
        AppearancePayload appearance,
        float? modelScale,
        bool keepHidden = false)
    {
        try
        {
            var gameObject = (GameObject*)actor.Address;
            if (gameObject == null || !TryWrite(actor, appearance))
                return false;

            if (keepHidden)
            {
                if (gameObject->DrawObject != null)
                    gameObject->DisableDraw();
                return true;
            }

            gameObject->RenderFlags |= NativeVisibilityFlags.Model;
            gameObject->DisableDraw();
            gameObject->RenderFlags &= ~NativeVisibilityFlags.Model;
            gameObject->EnableDraw();

            var character = (Character*)actor.Address;
            if (appearance.IsHuman && !TryLoadHumanEquipment(character, appearance.Equipment))
                return false;

            if (modelScale is { } requestedScale)
            {
                var characterBase = gameObject->GetCharacterBase();
                if (characterBase == null)
                    return false;

                *(float*)((byte*)characterBase + CharacterBaseModelScaleOffset) = requestedScale;
            }

            return true;
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Backing write or full redraw call failed.");
            return false;
        }
    }

    private static bool TryDisableAppearanceDraw(IGameObject actor)
    {
        try
        {
            var gameObject = (GameObject*)actor.Address;
            if (gameObject == null)
                return false;

            gameObject->RenderFlags |= NativeVisibilityFlags.Model;
            gameObject->DisableDraw();
            return true;
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Appearance draw disable failed.");
            return false;
        }
    }

    private static bool TryEnableAppearanceDraw(IGameObject actor, float? modelScale, bool preserveGameFade = false)
    {
        try
        {
            var gameObject = (GameObject*)actor.Address;
            if (gameObject == null)
                return false;

            gameObject->RenderFlags &= ~NativeVisibilityFlags.Model;
            gameObject->EnableDraw();
            if (preserveGameFade)
                PreserveCompanionFade((Character*)actor.Address, gameObject->GetCharacterBase());

            PreserveModelScaleIfAvailable(actor, modelScale);
            return true;
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Appearance draw enable failed.");
            return false;
        }
    }

    private static void PreserveCompanionFade(Character* character, CharacterBase* characterBase)
    {
        if (characterBase == null)
            return;

        // A new draw object can start opaque while the game's summon/dismiss fade is active.
        var gameTransparency = 1f - character->Alpha;
        var drawTransparency = (float*)((byte*)characterBase + CharacterBaseTransparencyDeltaOffset);
        if (gameTransparency > 0f && *drawTransparency < gameTransparency)
        {
            var previous = *drawTransparency;
            *drawTransparency = gameTransparency;
            Log.Information(
                "Companion redraw inherited game fade. ObjectIndex={ObjectIndex}, DrawTransparency={Before:F3}->{After:F3}.",
                character->ObjectIndex,
                previous,
                gameTransparency);
        }
    }

    private static void PreserveModelScaleIfAvailable(IGameObject actor, float? modelScale)
    {
        if (modelScale is not { } requestedScale)
            return;

        var gameObject = (GameObject*)actor.Address;
        var characterBase = gameObject == null ? null : gameObject->GetCharacterBase();
        if (characterBase != null
            && MathF.Abs(*(float*)((byte*)characterBase + CharacterBaseModelScaleOffset) - requestedScale) >= 0.0001f)
        {
            *(float*)((byte*)characterBase + CharacterBaseModelScaleOffset) = requestedScale;
        }
    }

    private static AppearanceFinalizeResult TryFinalizeAppearance(
        IGameObject actor,
        AppearancePayload appearance,
        float? modelScale,
        bool initialNativeSummon)
    {
        try
        {
            var gameObject = (GameObject*)actor.Address;
            var character = (Character*)actor.Address;
            var characterBase = gameObject == null ? null : gameObject->GetCharacterBase();
            if (gameObject == null || character == null)
                return AppearanceFinalizeResult.Failed;
            if (gameObject->DrawObject == null || characterBase == null)
                return AppearanceFinalizeResult.Pending;
            if (appearance.IsHuman && characterBase->GetModelType() != CharacterBase.ModelType.Human)
                return AppearanceFinalizeResult.Pending;

            PreserveCompanionFade(character, characterBase);
            if (appearance.IsHuman && !TryLoadHumanEquipment(
                    character, appearance.Equipment, initialNativeSummon ? (Human*)characterBase : null))
                return AppearanceFinalizeResult.Failed;

            if (modelScale is { } requestedScale)
                *(float*)((byte*)characterBase + CharacterBaseModelScaleOffset) = requestedScale;

            return AppearanceFinalizeResult.Applied;
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Appearance equipment finalization failed.");
            return AppearanceFinalizeResult.Failed;
        }
    }

    private static bool IsAppearanceApplied(
        IGameObject actor,
        AppearancePayload appearance,
        float? modelScale)
    {
        var gameObject = (GameObject*)actor.Address;
        var character = (Character*)actor.Address;
        if (gameObject == null
            || character == null
            || character->ModelContainer.ModelCharaId != checked((int)appearance.ModelCharaId)
            || !appearance.Customize.AsSpan().SequenceEqual(character->DrawData.CustomizeData.Data))
        {
            return false;
        }

        for (var index = 0; index < appearance.Equipment.Length; ++index)
            if (character->DrawData.EquipmentModelIds[index].Value != appearance.Equipment[index])
                return false;

        if (modelScale is not { } expectedScale)
            return true;

        var characterBase = gameObject->GetCharacterBase();
        return characterBase != null
            && MathF.Abs(*(float*)((byte*)characterBase + CharacterBaseModelScaleOffset) - expectedScale) < 0.0001f;
    }

    private static bool IsRecreatedHumanAppearanceApplied(
        Character* character, CharacterBase* characterBase, AppearancePayload appearance)
    {
        // ModelChara 0 is fully described by the Human draw object's customize and equipment.
        if (!appearance.IsHuman || appearance.ModelCharaId != 0
            || characterBase == null || characterBase->GetModelType() != CharacterBase.ModelType.Human)
        {
            return false;
        }

        var human = (Human*)characterBase;
        var drawnEquipment = human->EquipmentModels;
        if (!appearance.Customize.AsSpan().SequenceEqual(human->Customize.Data)
            || drawnEquipment.Length != appearance.Equipment.Length
            || *((byte*)&character->ModelContainer + ModelContainerCachedTypeOffset) != appearance.CachedModelType
            || (appearance.VoiceId is { } voiceId && character->Vfx.VoiceId != voiceId))
        {
            return false;
        }

        for (var index = 0; index < drawnEquipment.Length; ++index)
            if (drawnEquipment[index].Value != appearance.Equipment[index])
                return false;

        return true;
    }

    private static bool TryLoadHumanEquipment(
        Character* character,
        IReadOnlyList<ulong> equipment,
        Human* drawnHuman = null)
    {
        if (character == null || equipment.Count != character->DrawData.EquipmentModelIds.Length)
            return false;

        for (var index = 0; index < equipment.Count; ++index)
        {
            if (drawnHuman != null && drawnHuman->EquipmentModels[index].Value == equipment[index])
                continue;

            var model = new EquipmentModelId { Value = equipment[index] };
            character->DrawData.LoadEquipment((DrawDataContainer.EquipmentSlot)index, &model, true);
        }

        return true;
    }

    private static bool TryResolve(ActorIdentity identity, out IGameObject actor, bool requireMapping = true)
    {
        var current = ObjectTable[identity.ObjectIndex];
        if (current is null
            || current.Address == nint.Zero
            || !current.IsValid()
            || current.ObjectKind != ObjectKind.Companion
            || current.BaseId != identity.BaseId
            || (requireMapping && !PrototypeContract.TryGetMapping(current.BaseId, out _))
            || current.GameObjectId != identity.GameObjectId
            || current.EntityId != identity.EntityId
            || ObjectTable.LocalPlayer is not { } localPlayer
            || !IsOwnedByLocalPlayer(current, localPlayer))
        {
            actor = null!;
            return false;
        }

        actor = current;
        return true;
    }

    private static bool IsSameObjectId(uint left, uint right)
        => left != 0 && right != 0 && left == right;

    private static uint GetObjectIdPart(ulong value)
        => (uint)(value & uint.MaxValue);

    private static string Hex(ulong value)
        => $"0x{value:X16}";

    private void SetTransition(string transition)
    {
        if (string.Equals(lastTransition, transition, StringComparison.Ordinal))
            return;

        lastTransition = transition;
        lastTransitionAtUtc = DateTimeOffset.UtcNow;
    }

    private void PublishRuntimeState(string pluginState, bool force = false)
    {
        var snapshot = new RuntimeStateSnapshot(
            RuntimeStateReporter.CurrentSchemaVersion,
            DateTimeOffset.UtcNow,
            pluginState,
            PrototypeContract.Mappings.Select(GetSelectedMapping).Select(ObserveMapping).ToArray(),
            lastScan.LocalPlayer,
            ObserveNormalCompanionSummonUnlock(),
            lastScan.SelectionState,
            lastScan.Companions,
            tracked is null ? null : ObserveTracked(tracked.Identity, tracked.Mapping, tracked.Stage.ToString()),
            failedActor is null ? null : ObserveFailed(failedActor),
            lastTransition,
            lastTransitionAtUtc,
            lastError);
        stateReporter.TryWrite(snapshot, force);
    }

    private static RuntimeMappingObservation ObserveMapping(PrototypeMapping mapping)
        => new(
            mapping.SourceCompanionRowId,
            mapping.SourceName,
            mapping.TargetKind.ToString(),
            mapping.TargetRowId,
            mapping.TargetModelCharaRowId,
            mapping.TargetName,
            mapping.IsHuman,
            mapping.TargetModelScale);

    private static TrackedRuntimeObservation ObserveFailed(FailedActorState failure)
        => ObserveTracked(failure.Identity, failure.Mapping, "failed");

    private static TrackedRuntimeObservation ObserveTracked(
        ActorIdentity identity,
        PrototypeMapping mapping,
        string stage)
        => new(
            identity.ObjectIndex,
            Hex(identity.GameObjectId),
            Hex(identity.EntityId),
            mapping.SourceCompanionRowId,
            mapping.TargetKind.ToString(),
            mapping.TargetRowId,
            mapping.TargetModelCharaRowId,
            stage);

    private delegate void SetDrawTransparencyDelegate(DrawObject* draw, float transparency);

    private delegate uint GetActionStatusDelegate(
        ActionManager* actionManager,
        ActionType actionType,
        uint actionId,
        ulong targetId,
        bool checkRecastActive,
        bool checkCastingActive,
        uint* outOptExtraInfo);

    private delegate bool UseActionDelegate(
        ActionManager* actionManager,
        ActionType actionType,
        uint actionId,
        ulong targetId,
        uint extraParam,
        ActionManager.UseActionMode mode,
        uint comboRouteId,
        bool* outOptAreaTargeted);

    private enum ApplyStage
    {
        Pending,
        BackingWritten,
        Disabled,
        HiddenBackingWritten,
        Enabled,
        Verify,
        Redrawn,
        Failed,
    }

    private enum AppearanceFinalizeResult
    {
        Pending,
        Applied,
        Failed,
    }

    private readonly record struct ActorIdentity(
        ushort ObjectIndex,
        ulong GameObjectId,
        uint EntityId,
        uint BaseId)
    {
        public static ActorIdentity From(IGameObject actor)
            => new(actor.ObjectIndex, actor.GameObjectId, actor.EntityId, actor.BaseId);

        public bool Matches(IGameObject actor)
            => actor.ObjectIndex == ObjectIndex
                && actor.GameObjectId == GameObjectId
                && actor.EntityId == EntityId
                && actor.BaseId == BaseId;
    }

    private readonly record struct CompanionNameplateTarget(
        ActorIdentity Identity,
        bool IsGPose,
        bool HideOwner,
        PrototypeTargetKey? NpcTarget,
        bool HideMinion = false);

    private readonly record struct HiddenCompanionDraw(
        ActorIdentity Identity,
        nint ActorAddress,
        nint DrawAddress,
        bool IsGPose);

    private sealed record HiddenCompanionDraws(HiddenCompanionDraw? Normal, HiddenCompanionDraw? GPose);

    private sealed record TrackedActor(
        ActorIdentity Identity,
        AppearancePayload Original,
        float? OriginalModelScale,
        PrototypeMapping Mapping,
        ApplyStage Stage,
        nint AppliedDrawObject,
        bool InitialNativeSummon,
        ulong? DrawDisabledInScene = null);

    private sealed record FailedActorState(
        ActorIdentity Identity,
        PrototypeMapping Mapping);

    private sealed record GPoseRepresentationState(
        ActorIdentity Identity,
        ActorIdentity SourceIdentity,
        uint SourceCompanionRowId,
        PrototypeTargetKey TargetKey,
        ApplyStage Stage,
        nint AppliedDrawObject);

    private readonly record struct OwnershipObservation(bool IsOwned, string Evidence);
    private readonly record struct ObservedTravelCompanion(IGameObject Actor, TravelCompanion Snapshot);

    private sealed record TargetScanResult(
        IGameObject? Candidate,
        PrototypeMapping? Mapping,
        LocalPlayerRuntimeObservation? LocalPlayer,
        string SelectionState,
        IReadOnlyList<CompanionRuntimeObservation> Companions,
        ObservedTravelCompanion? OwnedCompanion,
        bool HasCompanion)
    {
        public static TargetScanResult NotStarted { get; } =
            new(null, null, null, "not_started", Array.Empty<CompanionRuntimeObservation>(), null, false);
    }

    private sealed record TargetCandidate(IGameObject Actor, PrototypeMapping Mapping);
}
