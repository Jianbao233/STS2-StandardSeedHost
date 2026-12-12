using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;

namespace StandardSeedHost.Patches;

/// <summary>Discover optional screens at runtime so older game branches remain loadable.</summary>
internal static class SeedScreens
{
    private static readonly string[] Names =
    {
        "MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NCharacterSelectScreen",
        "MegaCrit.Sts2.Core.Nodes.Screens.Blitz.NBlitzScreen",
        "MegaCrit.Sts2.Core.Nodes.Screens.Dread.NDreadScreen"
    };

    internal static bool Supports(StartRunLobby lobby) =>
        AccessTools.Property(typeof(StartRunLobby), "IsCustom")?.GetValue(lobby) is not true &&
        Names.Contains(lobby.LobbyListener.GetType().FullName);

    internal static StartRunLobby? Lobby(Control screen) =>
        AccessTools.Property(screen.GetType(), "Lobby")?.GetValue(screen) as StartRunLobby;

    internal static IEnumerable<MethodBase> Methods(string name)
    {
        foreach (string typeName in Names)
        {
            Type? type = typeof(StartRunLobby).Assembly.GetType(typeName);
            MethodInfo? method = type == null ? null : AccessTools.DeclaredMethod(type, name);
            if (method != null) yield return method;
        }
    }
}

/// <summary>
/// Vanilla non-custom screens cannot handle SetSeed's display-only broadcast.
/// Keep the authoritative seed on the host; LobbyBeginRunMessage carries the final seed.
/// Custom runs retain native live synchronization.
/// </summary>
[HarmonyPatch(typeof(StartRunLobby), nameof(StartRunLobby.SetSeed))]
internal static class HostSeedPatch
{
    private static readonly Action<StartRunLobby, string?> SetLocalSeed =
        AccessTools.MethodDelegate<Action<StartRunLobby, string?>>(
            AccessTools.PropertySetter(typeof(StartRunLobby), nameof(StartRunLobby.Seed)));
    private static readonly AccessTools.FieldRef<StartRunLobby, bool> IsBeginningRun =
        AccessTools.FieldRefAccess<StartRunLobby, bool>("_isBeginningRun");

    static bool Prefix(StartRunLobby __instance, string? seed)
    {
        if (!SeedScreens.Supports(__instance) ||
            __instance.NetService.Type is not (NetGameType.Host or NetGameType.Singleplayer))
            return true;
        if (!IsBeginningRun(__instance))
            SetLocalSeed(__instance, string.IsNullOrWhiteSpace(seed) ? null : seed);
        return false;
    }
}

internal sealed class SeedUiState
{
    internal HBoxContainer Container = null!;
    internal MegaCrit.Sts2.Core.Nodes.GodotExtensions.NMegaLineEdit Input = null!;
    internal bool Syncing;
}

/// <summary>Reuse the native custom-run label, font, localization, and line edit.</summary>
[HarmonyPatch]
internal static class CharacterSelectSeedUiPatch
{
    private static readonly ConditionalWeakTable<Control, SeedUiState> States = new();
    static IEnumerable<MethodBase> TargetMethods() => SeedScreens.Methods("_Ready");

    static void Postfix(Control __instance)
    {
        if (States.TryGetValue(__instance, out _)) return;
        var container = new HBoxContainer
        {
            Name = "SeededStartSeedRow", Visible = false,
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        container.AddThemeConstantOverride("separation", 12);
        var label = new Label { VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeColorOverride("font_color", new Color(0.937255f, 0.784314f, 0.317647f, 1f));
        label.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.501961f));
        label.AddThemeConstantOverride("shadow_offset_x", 4);
        label.AddThemeConstantOverride("shadow_offset_y", 3);
        label.AddThemeFontOverride("font", GD.Load<FontVariation>("res://themes/kreon_bold_shared.tres"));
        label.AddThemeFontSizeOverride("font_size", 28);
        label.Text = new LocString("main_menu_ui", "CUSTOM_RUN_SCREEN.SEED_LABEL").GetFormattedText();
        var input = new MegaCrit.Sts2.Core.Nodes.GodotExtensions.NMegaLineEdit
        {
            CustomMinimumSize = new Vector2(320f, 0f),
            PlaceholderText = new LocString("main_menu_ui", "CUSTOM_RUN_SCREEN.SEED_RANDOM_PLACEHOLDER").GetFormattedText(),
            TooltipText = "留空随机，开局时同步给队友。\nEmpty = random. The final seed is shared when the run starts."
        };
        input.AddThemeFontSizeOverride("font_size", 24);
        var state = new SeedUiState { Container = container, Input = input };
        input.TextChanged += text =>
        {
            if (state.Syncing) return;
            StartRunLobby? lobby = SeedScreens.Lobby(__instance);
            if (lobby != null && lobby.NetService.Type is NetGameType.Host or NetGameType.Singleplayer)
                lobby.SetSeed(text);
        };
        container.AddChild(label);
        container.AddChild(input);
        __instance.AddChild(container);
        // Set offsets directly; Position would be converted relative to the bottom anchor.
        container.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        container.OffsetLeft = 24f;
        container.OffsetTop = -116f;
        container.OffsetRight = 544f;
        container.OffsetBottom = -64f;
        States.Add(__instance, state);
    }

    internal static void RefreshUi(Control screen)
    {
        if (!States.TryGetValue(screen, out SeedUiState? state)) return;
        StartRunLobby? lobby = SeedScreens.Lobby(screen);
        bool editable = lobby != null && SeedScreens.Supports(lobby) &&
            lobby.NetService.Type is NetGameType.Host or NetGameType.Singleplayer;
        state.Container.Visible = editable;
        state.Input.Editable = editable;
        state.Syncing = true;
        try { state.Input.Text = lobby?.Seed ?? string.Empty; }
        finally { state.Syncing = false; }
    }
}

/// <summary>Also accept display updates from old hosts without vanilla's unsupported callback.</summary>
[HarmonyPatch]
internal static class CharacterSelectSeedChangedPatch
{
    static IEnumerable<MethodBase> TargetMethods() => SeedScreens.Methods("SeedChanged");
    static bool Prefix() => false;
}

[HarmonyPatch]
internal static class CharacterSelectOnOpenedPatch
{
    static IEnumerable<MethodBase> TargetMethods() => SeedScreens.Methods("OnSubmenuOpened");
    static void Postfix(Control __instance) => CharacterSelectSeedUiPatch.RefreshUi(__instance);
}
