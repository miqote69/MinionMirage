using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using MinionMirage.Localization;
using System.Numerics;

namespace MinionMirage;

internal sealed class ReleaseNotesWindow : Window
{
    private readonly Localizer localizer;

    internal ReleaseNotesWindow(Localizer localizer)
        : base($"{Plugin.DisplayName} — {localizer.Get(UiTextKey.ReleaseNotes)}###MinionMirageReleaseNotes")
    {
        this.localizer = localizer;
        Size = new Vector2(560, 360);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(360, 240),
            MaximumSize = new Vector2(1000, 10000),
        };
    }

    public override void PreDraw()
        => WindowName = $"{Plugin.DisplayName} — {localizer.Get(UiTextKey.ReleaseNotes)}###MinionMirageReleaseNotes";

    public override void Draw()
    {
        ImGui.TextUnformatted("0.1.0-beta.16");
        ImGui.Separator();
        ImGui.TextWrapped(localizer.Get(UiTextKey.ReleaseNotesBeta15Entry));
        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextUnformatted("0.1.0-beta.15");
        ImGui.Separator();
        ImGui.TextWrapped(localizer.Get(UiTextKey.ReleaseNotesBuildProcess));
        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextUnformatted("0.1.0-beta.14");
        ImGui.Separator();
        ImGui.TextWrapped(localizer.Get(UiTextKey.ReleaseNotesIdlePoses));
        ImGui.Spacing();
        ImGui.TextWrapped(localizer.Get(UiTextKey.ReleaseNotesIdleSetting));
        ImGui.Spacing();
        ImGui.TextWrapped(localizer.Get(UiTextKey.ReleaseNotesSettingsLayout));
        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextUnformatted("0.1.0-beta.13");
        ImGui.Separator();
        ImGui.TextWrapped(localizer.Get(UiTextKey.ReleaseNotesRestrictedAreaDisplay));
        ImGui.Spacing();
        ImGui.TextWrapped(localizer.Get(UiTextKey.ReleaseNotesContextVisibility));
        ImGui.Spacing();
        ImGui.TextWrapped(localizer.Get(UiTextKey.ReleaseNotesNameplateSettings));
        ImGui.Spacing();
        ImGui.TextWrapped(localizer.Get(UiTextKey.ReleaseNotesGPoseGaze));
        if (localizer.EffectiveLanguage != UiLanguage.Japanese)
        {
            ImGui.Spacing();
            ImGui.TextWrapped(localizer.Get(UiTextKey.ReleaseNotesSummonFade));
        }
        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextUnformatted("0.1.0-beta.12");
        ImGui.Separator();
        ImGui.TextWrapped(localizer.Get(UiTextKey.ReleaseNotesTravelRecovery));
        ImGui.Spacing();
        ImGui.TextWrapped(localizer.Get(UiTextKey.ReleaseNotesLeader));
        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextUnformatted("0.1.0-beta.11");
        ImGui.Separator();
        ImGui.TextWrapped(localizer.Get(UiTextKey.ReleaseNotesPrishe));
        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextUnformatted("0.1.0-beta.10");
        ImGui.Separator();
        ImGui.TextWrapped(localizer.Get(UiTextKey.ReleaseNotesFootsteps));
        ImGui.Spacing();
        ImGui.TextWrapped(localizer.Get(UiTextKey.ReleaseNotesMenu));
        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextUnformatted("0.1.0-beta.9");
        ImGui.Separator();
        ImGui.TextWrapped(localizer.Get(UiTextKey.ReleaseNotesBeta9));
    }
}
