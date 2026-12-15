using Dalamud;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using MinionMirage.Localization;
using System.Numerics;

namespace MinionMirage;

public sealed partial class ConfigWindow
{
    private const float SettingsFontIncreasePx = 96f / 72f;
    private static readonly Vector4 SettingsPanel = new(0.110f, 0.129f, 0.188f, 1);
    private static readonly Vector4 SettingsDivider = new(0.176f, 0.208f, 0.286f, 1);
    private static readonly Vector4 SettingsControl = new(0.145f, 0.169f, 0.239f, 1);
    private static readonly Vector4 SettingsText = new(0.929f, 0.941f, 0.976f, 1);
    private static readonly Vector4 SettingsMuted = new(0.682f, 0.725f, 0.816f, 1);
    private static readonly Vector4 SettingsAccent = new(0.451f, 0.863f, 0.753f, 1);
    private static readonly Vector4 SettingsHighlight = new(0.110f, 0.224f, 0.224f, 1);
    private static readonly Vector4 SettingsOn = new(0.322f, 0.773f, 0.675f, 1);
    private static readonly Vector4 SettingsOff = new(0.282f, 0.325f, 0.424f, 1);
    private static readonly Vector4 SettingsOnKnob = new(0.067f, 0.122f, 0.141f, 1);
    private static readonly Vector4 SettingsWarning = new(0.914f, 0.757f, 0.494f, 1);

    private bool showSettings;
    private float settingsScroll;
    private float minionListScroll;

    private void DrawMenuBar()
    {
        if (!ImGui.BeginMenuBar())
            return;

        DrawPageItem(UiTextKey.MinionList, "###minions-page", settings: false);
        DrawPageItem(UiTextKey.Settings, "###settings-page", settings: true);

        var releaseNotes = plugin.Localizer.Get(UiTextKey.ReleaseNotes);
        var style = ImGui.GetStyle();
        var right = ImGui.GetWindowWidth() - style.WindowPadding.X
            - ImGui.CalcTextSize(releaseNotes).X - style.ItemSpacing.X;
        ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), right));
        if (ImGui.MenuItem($"{releaseNotes}###release-notes-menu"))
            plugin.OpenReleaseNotes();

        ImGui.EndMenuBar();
    }

    private void DrawPageItem(UiTextKey key, string id, bool settings)
    {
        var selected = showSettings == settings;
        if (selected)
            ImGui.PushStyleColor(ImGuiCol.Text, SettingsAccent);
        var pressed = ImGui.MenuItem($"{plugin.Localizer.Get(key)}{id}");
        if (selected)
        {
            ImGui.PopStyleColor();
            var min = ImGui.GetItemRectMin();
            var max = ImGui.GetItemRectMax();
            ImGui.GetWindowDrawList().AddLine(new Vector2(min.X, max.Y - 1), new Vector2(max.X, max.Y - 1),
                ImGui.GetColorU32(SettingsAccent), 2);
        }

        if (pressed && !selected)
        {
            if (showSettings)
                settingsScroll = ImGui.GetScrollY();
            else
                minionListScroll = ImGui.GetScrollY();
            showSettings = settings;
            ImGui.SetScrollY(settings ? settingsScroll : minionListScroll);
        }
    }

    private void DrawSettingsPage()
    {
        using var font = settingsFont.Push();
        var scale = ImGuiHelpers.GlobalScale;
        var available = ImGui.GetContentRegionAvail().X;
        var gap = 12 * scale;
        var twoColumns = ImGui.GetWindowWidth() >= 600 * scale;
        var width = twoColumns ? (available - gap) / 2 : available;

        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 4) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4 * scale);
        ImGui.PushStyleColor(ImGuiCol.Text, SettingsText);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, SettingsControl);
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, SettingsDivider);
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, SettingsControl);
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, SettingsHighlight);

        var drawList = ImGui.GetWindowDrawList();
        // Backgrounds, the highlighted motion row, and ImGui controls share the same scrollable window.
        drawList.ChannelsSplit(3);
        drawList.ChannelsSetCurrent(2);
        try
        {
            ImGui.Dummy(new Vector2(0, 4 * scale));
            ImGui.BeginGroup();
            DrawMotionSettings(width, scale);
            ImGui.Dummy(new Vector2(0, 4 * scale));
            DrawNameplateSettings(width, scale);
            ImGui.EndGroup();

            if (twoColumns)
                ImGui.SameLine(0, gap);
            else
                ImGui.Dummy(new Vector2(0, 4 * scale));

            ImGui.BeginGroup();
            DrawVisibilitySettings(width, scale);
            ImGui.Dummy(new Vector2(0, 4 * scale));
            DrawGeneralSettings(width, scale);
            ImGui.EndGroup();
        }
        finally
        {
            drawList.ChannelsMerge();
            ImGui.PopStyleColor(5);
            ImGui.PopStyleVar(2);
        }
    }

    private void DrawMotionSettings(float width, float scale)
    {
        var position = BeginSettingsPanel(UiTextKey.MotionAndSound, FontAwesomeIcon.WaveSquare, width, scale);
        var config = plugin.Configuration;
        var body = width - 24 * scale;
        var highlight = ImGui.GetCursorScreenPos();
        ImGui.BeginGroup();
        ImGui.Indent(8 * scale);
        if (DrawSettingsToggle(UiTextKey.IdleMotion, config.UseNpcIdleMotion, body - 16 * scale, scale))
            plugin.SetUseNpcIdleMotion(!config.UseNpcIdleMotion);
        DrawSettingsNote(UiTextKey.IdleMotionHelp, body - 16 * scale, SettingsMuted);
        ImGui.Unindent(8 * scale);
        ImGui.Dummy(new Vector2(0, 4 * scale));
        ImGui.EndGroup();
        DrawSettingsBox(highlight, body, 5 * scale, SettingsHighlight, channel: 1);

        DrawFootstepSetting(body, scale);
        EndSettingsPanel(position, width, scale);
    }

    private void DrawNameplateSettings(float width, float scale)
    {
        var position = BeginSettingsPanel(UiTextKey.Nameplate, FontAwesomeIcon.Tag, width, scale);
        var config = plugin.Configuration;
        var body = width - 24 * scale;
        if (DrawSettingsToggle(UiTextKey.HideMinionOwnerName, config.HideMinionOwnerName, body, scale))
            plugin.SetHideMinionOwnerName(!config.HideMinionOwnerName);
        DrawSettingsDivider(body);
        if (DrawSettingsToggle(UiTextKey.UseNpcNameOnMinionNameplate, config.UseNpcNameOnMinionNameplate, body, scale))
            plugin.SetUseNpcNameOnMinionNameplate(!config.UseNpcNameOnMinionNameplate);
        DrawSettingsNote(UiTextKey.NameplateHelp, body, SettingsMuted);
        EndSettingsPanel(position, width, scale);
    }

    private void DrawVisibilitySettings(float width, float scale)
    {
        var position = BeginSettingsPanel(UiTextKey.VisibilityContexts, FontAwesomeIcon.Eye, width, scale);
        var config = plugin.Configuration;
        var body = width - 24 * scale;
        if (DrawSettingsToggle(UiTextKey.ShowMinionsDuringCutscenes, config.ShowMinionsDuringCutscenes, body, scale))
            plugin.SetShowMinionsDuringCutscenes(!config.ShowMinionsDuringCutscenes);
        DrawSettingsDivider(body);
        if (DrawSettingsToggle(UiTextKey.ShowMinionsDuringBattleContent, config.ShowMinionsDuringBattleContent, body, scale))
            plugin.SetShowMinionsDuringBattleContent(!config.ShowMinionsDuringBattleContent);
        DrawSettingsNote(UiTextKey.MinionContextVisibilityHelp, body, SettingsMuted);
        if (!plugin.IsContextVisibilityAvailable)
            DrawSettingsNote(UiTextKey.MinionContextVisibilityUnavailable, body, SettingsWarning);

        DrawSettingsDivider(body);
        if (DrawSettingsToggle(UiTextKey.ShowMinionsInRestrictedAreas, config.ExperimentalEnableNormalCompanionSummon, body, scale))
            plugin.SetShowMinionsInRestrictedAreas(!config.ExperimentalEnableNormalCompanionSummon);
        DrawSettingsNote(UiTextKey.ShowMinionsInRestrictedAreasHelp, body, SettingsMuted);
        var warningLeft = ImGui.GetCursorPosX();
        DrawSettingsIcon(FontAwesomeIcon.ExclamationTriangle, SettingsWarning);
        ImGui.SameLine(0, 5 * scale);
        DrawSettingsNote(UiTextKey.RestrictedAreaBetaNotice, body - (ImGui.GetCursorPosX() - warningLeft), SettingsWarning);
        EndSettingsPanel(position, width, scale);
    }

    private void DrawGeneralSettings(float width, float scale)
    {
        var position = BeginSettingsPanel(UiTextKey.GeneralSettings, FontAwesomeIcon.Language, width, scale);
        var body = width - 24 * scale;
        var currentLanguage = plugin.Configuration.UiLanguage;
        var comboWidth = 120 * scale;
        AlignSettingControl(UiTextKey.UiLanguage, body, comboWidth);
        ImGui.SetNextItemWidth(comboWidth);
        if (ImGui.BeginCombo("##ui-language", plugin.Localizer.GetLanguageName(currentLanguage)))
        {
            foreach (var language in Enum.GetValues<UiLanguage>())
            {
                var selected = currentLanguage == language;
                if (ImGui.Selectable($"{plugin.Localizer.GetLanguageName(language)}###ui-language-{language}", selected))
                    plugin.SetUiLanguage(language);
                if (selected)
                    ImGui.SetItemDefaultFocus();
            }

            ImGui.EndCombo();
        }

        EndSettingsPanel(position, width, scale);
    }

    private void DrawFootstepSetting(float width, float scale)
    {
        var minion = plugin.Localizer.Get(UiTextKey.MinionFootsteps);
        var npc = plugin.Localizer.Get(UiTextKey.NpcFootsteps);
        var padding = 14 * scale;
        var minionWidth = Math.Max(44 * scale, ImGui.CalcTextSize(minion).X + padding);
        var npcWidth = Math.Max(44 * scale, ImGui.CalcTextSize(npc).X + padding);
        var footstepWidth = minionWidth + npcWidth + 2 * scale;
        AlignSettingControl(UiTextKey.FootstepSound, width, footstepWidth);
        var useMinion = plugin.Configuration.UseMinionFootsteps;
        if (DrawFootstepChoice($"{minion}###minion-footsteps", minionWidth, useMinion))
            plugin.SetUseMinionFootsteps(true);
        ImGui.SameLine(0, 2 * scale);
        if (DrawFootstepChoice($"{npc}###npc-footsteps", npcWidth, !useMinion))
            plugin.SetUseMinionFootsteps(false);
    }

    private static bool DrawFootstepChoice(string label, float width, bool selected)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, selected ? SettingsHighlight : SettingsControl);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, SettingsDivider);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, SettingsHighlight);
        ImGui.PushStyleColor(ImGuiCol.Text, selected ? SettingsAccent : SettingsMuted);
        var pressed = ImGui.Button(label, new Vector2(width, 0));
        ImGui.PopStyleColor(4);
        return pressed;
    }

    private void AlignSettingControl(UiTextKey label, float width, float controlWidth)
    {
        var left = ImGui.GetCursorPosX();
        ImGui.AlignTextToFramePadding();
        ImGui.PushTextWrapPos(left + width - controlWidth - ImGui.GetStyle().ItemSpacing.X);
        ImGui.TextUnformatted(plugin.Localizer.Get(label));
        ImGui.PopTextWrapPos();
        ImGui.SameLine();
        ImGui.SetCursorPosX(left + width - controlWidth);
    }

    private Vector2 BeginSettingsPanel(UiTextKey label, FontAwesomeIcon icon, float width, float scale)
    {
        var position = ImGui.GetCursorScreenPos();
        ImGui.BeginGroup();
        ImGui.Dummy(new Vector2(width, 5 * scale));
        ImGui.Indent(12 * scale);
        DrawSettingsIcon(icon, SettingsMuted);
        ImGui.SameLine(0, 7 * scale);
        ImGui.TextUnformatted(plugin.Localizer.Get(label));
        DrawSettingsDivider(width - 24 * scale);
        return position;
    }

    private void DrawSettingsIcon(FontAwesomeIcon icon, Vector4 color)
    {
        using (plugin.PushIconFont())
            ImGui.TextColored(color, icon.ToIconString());
    }

    private static void EndSettingsPanel(Vector2 position, float width, float scale)
    {
        ImGui.Unindent(12 * scale);
        ImGui.Dummy(new Vector2(0, 4 * scale));
        ImGui.EndGroup();
        DrawSettingsBox(position, width, 6 * scale, SettingsPanel, channel: 0);
    }

    private static void DrawSettingsBox(Vector2 position, float width, float rounding, Vector4 color, int channel)
    {
        var end = new Vector2(position.X + width, ImGui.GetItemRectMax().Y);
        var drawList = ImGui.GetWindowDrawList();
        drawList.ChannelsSetCurrent(channel);
        drawList.AddRectFilled(position, end, ImGui.GetColorU32(color), rounding);
        if (channel == 0)
            drawList.AddRect(position, end, ImGui.GetColorU32(SettingsDivider), rounding);
        drawList.ChannelsSetCurrent(2);
    }

    private static void DrawSettingsDivider(float width)
    {
        var start = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(start, start + new Vector2(width, 0), ImGui.GetColorU32(SettingsDivider));
        ImGui.Dummy(new Vector2(width, 1));
    }

    private bool DrawSettingsToggle(UiTextKey key, bool enabled, float width, float scale)
    {
        var label = plugin.Localizer.Get(key);
        var start = ImGui.GetCursorScreenPos();
        var switchSize = new Vector2(37, 21) * scale;
        var labelWidth = width - switchSize.X - 10 * scale;
        var textSize = ImGui.CalcTextSize(label, false, labelWidth);
        var rowHeight = Math.Max(32 * scale, textSize.Y + 8 * scale);
        var pressed = ImGui.Selectable($"##{key}", false, ImGuiSelectableFlags.None, new Vector2(width, rowHeight));
        if (pressed)
            enabled = !enabled;

        var drawList = ImGui.GetWindowDrawList();
        drawList.AddText(ImGui.GetFont(), ImGui.GetFontSize(), start + new Vector2(0, (rowHeight - textSize.Y) / 2),
            ImGui.GetColorU32(SettingsText), label, labelWidth);

        var switchStart = start + new Vector2(width - switchSize.X, (rowHeight - switchSize.Y) / 2);
        var radius = switchSize.Y / 2;
        drawList.AddRectFilled(switchStart, switchStart + switchSize, ImGui.GetColorU32(enabled ? SettingsOn : SettingsOff), radius);
        var center = switchStart + new Vector2(enabled ? switchSize.X - radius : radius, radius);
        drawList.AddCircleFilled(center, radius - 3 * scale, ImGui.GetColorU32(enabled ? SettingsOnKnob : SettingsText));
        return pressed;
    }

    private void DrawSettingsNote(UiTextKey key, float width, Vector4 color)
    {
        using var font = settingsNoteFont.Push();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted(plugin.Localizer.Get(key));
        ImGui.PopStyleColor();
        ImGui.PopTextWrapPos();
    }

    private static unsafe void BuildSettingsFont(IFontAtlasBuildToolkitPreBuild fonts, float baseSizePx)
    {
        // Render both sizes from outlines. AXIS would resample a fixed-size texture at +1 pt.
        using var rangeScope = ImGuiHelpers.NewFontGlyphRangeBuilderPtrScoped(out var ranges);
        ranges.AddRanges(fonts.NewImAtlas.GetGlyphRangesJapanese());
        ranges.AddChar(0x2019); // French apostrophe, regardless of Dalamud's language.
        var config = new SafeFontConfig
        {
            SizePx = baseSizePx + SettingsFontIncreasePx,
            PixelSnapH = true,
            OversampleH = 1,
            OversampleV = 1,
            // Keep thin strokes legible without brightening the entire antialiased edge.
            RasterizerGamma = 1f,
            RasterizerMultiply = 1.15f,
            GlyphRanges = ranges.BuildRangesToArray(true, true),
        };
        fonts.Font = fonts.AddDalamudAssetFont(DalamudAsset.NotoSansCjkMedium, config);
        config.MergeFont = fonts.Font;
        fonts.AttachExtraGlyphsForDalamudLanguage(config);
    }
}
