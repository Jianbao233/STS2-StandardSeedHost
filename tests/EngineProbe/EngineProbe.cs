using System.Reflection;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Transport.ENet;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Timeline.Epochs;

namespace SeededStartVerify;

/// <summary>Separate test observer. No product patches are installed by this assembly.</summary>
[ModInitializer(nameof(Initialize))]
public static class EngineProbe
{
    private static SceneTree _tree = null!;
    private static string _role = "", _out = "", _mode = "";
    private static bool _random, _guestMod, _edited, _readied, _done, _captured;
    private static int _checks, _displayMessages;
    private static double _started, _runAt, _screenAt, _editedAt;
    private static string? _beginSeed;
    private static ushort _port;
    private static string? _target;
    private const string InputSeed = " aoi20261122 ";
    private static string Expected => SeedHelper.CanonicalizeSeed(InputSeed);

    public static void Initialize()
    {
        if (!CommandLineHelper.TryGetValue("seedverify-role", out string? role)) return;
        _role = role!;
        CommandLineHelper.TryGetValue("seedverify-out", out string? output);
        CommandLineHelper.TryGetValue("seedverify-mode", out string? mode);
        _out = output!;
        _mode = mode!;
        if (!CommandLineHelper.TryGetValue("seedverify-port", out string? port) || !ushort.TryParse(port, out _port) || _port < 1024)
            throw new ArgumentException("Expected a dedicated test port");
        if (!CommandLineHelper.TryGetValue("seedverify-target", out _target))
            throw new ArgumentException("Missing version target");
        _random = CommandLineHelper.HasArg("seedverify-random");
        _guestMod = CommandLineHelper.HasArg("seedverify-guest-mod");
        _tree = (SceneTree)Engine.GetMainLoop();
        _started = Time.GetTicksMsec() / 1000.0;
        new Harmony("com.jianbao233.seededstart.verify").PatchAll(typeof(EngineProbe).Assembly);
        Schedule();
    }

    private static void Schedule()
    {
        if (_done) return;
        _tree.CreateTimer(0.5).Timeout += () =>
        {
            try { Tick(); }
            catch (Exception ex) { Finish(false, ex.ToString()); }
            Schedule();
        };
    }

    private static void Check(bool ok, string label)
    {
        _checks++;
        if (!ok) throw new Exception(label);
        GD.Print($"[SeededStartVerify] PASS {_role}: {label}");
    }

    private static IEnumerable<Node> Walk(Node node)
    {
        yield return node;
        foreach (Node child in node.GetChildren())
            foreach (Node descendant in Walk(child)) yield return descendant;
    }

    private static Control? Screen() => Walk(_tree.Root).OfType<Control>().FirstOrDefault(node =>
        node.GetType().Name == (_mode == "Blitz" ? "NBlitzScreen" : _mode == "Dread" ? "NDreadScreen" : "NCharacterSelectScreen") &&
        AccessTools.Property(node.GetType(), "Lobby")?.GetValue(node) is StartRunLobby lobby &&
        lobby.NetService.Type.ToString() == (_role == "single" ? "Singleplayer" : _role == "host" ? "Host" : "Client"));

    private static void Tick()
    {
        if (Time.GetTicksMsec() / 1000.0 - _started > 150) throw new TimeoutException("engine probe timed out");
        if (_mode is "Locked" or "Unlocked")
        {
            var stack = Walk(_tree.Root).OfType<NSubmenuStack>().FirstOrDefault();
            if (stack == null || NGame.Instance?.MainMenu == null) return;
            CheckProduct();
            bool unlocked = _mode == "Unlocked";
            Check(SaveManager.Instance.IsEpochRevealed<BlitzEpoch>() == unlocked, "native Blitz epoch");
            Check(SaveManager.Instance.IsEpochRevealed<DreadEpoch>() == unlocked, "native Dread epoch");
            foreach (var menu in new NSubmenu[] { stack.GetSubmenuType<NSingleplayerSubmenu>(), stack.GetSubmenuType<NMultiplayerHostSubmenu>() })
            {
                menu.OnSubmenuOpened();
                NSubmenuButton blitz = menu.GetNode<NSubmenuButton>("%BlitzButton");
                NSubmenuButton dread = menu.GetNode<NSubmenuButton>("%DreadButton");
                Check(blitz.IsEnabled == unlocked, menu.Name + " respects Blitz unlock");
                Check(dread.IsEnabled == unlocked && dread.Visible == unlocked, menu.Name + " respects Dread unlock");
            }
            Finish(true, "native menus " + _mode);
            return;
        }
        if (_beginSeed != null && RunManager.Instance.IsInProgress && NGame.Instance?.CurrentRunNode != null)
        {
            if (_runAt == 0) { _runAt = Time.GetTicksMsec() / 1000.0; return; }
            if (Time.GetTicksMsec() / 1000.0 - _runAt < 3) return;
            object state = AccessTools.Property(typeof(RunManager), "State").GetValue(RunManager.Instance)!;
            if (AccessTools.Property(state.GetType(), "CurrentRoom").GetValue(state) == null) return;
            object rng = AccessTools.Property(state.GetType(), "Rng").GetValue(state)!;
            string actualSeed = (string)AccessTools.Property(rng.GetType(), "StringSeed").GetValue(rng)!;
            Check(actualSeed == _beginSeed, "run RNG uses the seed received by the native lobby");
            Check(true, "actual run scene and first room are initialized");
            Check(_random ? actualSeed.Length == 12 : actualSeed == Expected, "final seed matches selected input/random policy");
            Check(_displayMessages == 0, "no unsupported seed display messages received");
            Finish(true, actualSeed);
            return;
        }

        Control? screen = Screen();
        if (screen == null && _role == "single")
        {
            var stack = Walk(_tree.Root).OfType<NSubmenuStack>().FirstOrDefault();
            Type? type = typeof(NGame).Assembly.GetType("MegaCrit.Sts2.Core.Nodes.Screens." +
                (_mode == "Blitz" ? "Blitz.NBlitzScreen" : _mode == "Dread" ? "Dread.NDreadScreen" : "CharacterSelect.NCharacterSelectScreen"));
            if (stack == null || type == null || NGame.Instance?.MainMenu == null) return;
            NSubmenu submenu = stack.GetSubmenuType(type);
            AccessTools.Method(type, "InitializeSingleplayer").Invoke(submenu, null);
            stack.Push(submenu);
            return;
        }
        if (screen == null) return;
        if (_role == "single")
        {
            if (_screenAt == 0) _screenAt = Time.GetTicksMsec() / 1000.0;
            if (Time.GetTicksMsec() / 1000.0 - _screenAt < 2.5) return;
        }
        var lobby = (StartRunLobby)AccessTools.Property(screen.GetType(), "Lobby").GetValue(screen)!;
        string lobbyReady = Path.Combine(_out, _role + "-lobby-ready");
        if (!File.Exists(lobbyReady)) File.WriteAllText(lobbyReady, "ready");
        if (_role != "single" && lobby.Players.Count < 2) return;

        if (!_edited)
        {
            CheckProduct();
            if (_role == "join")
            {
                if (!File.Exists(Path.Combine(_out, "host-edited"))) return;
                Check(_displayMessages == 0, "host edited seed after this vanilla client joined without display broadcasts");
                Control? row = screen.GetNodeOrNull<Control>("SeededStartSeedRow");
                Check(row == null || !row.Visible, "guest has no stale editable seed field");
                lobby.SetLocalCharacter(ModelDb.Character<Ironclad>());
                _edited = true;
                lobby.SetReady(true);
                _readied = true;
                return;
            }

            var rowHost = screen.GetNodeOrNull<Control>("SeededStartSeedRow");
            Check(rowHost is { Visible: true }, "native-style seed input is visible for host/singleplayer");
            var input = rowHost!.GetChildren().OfType<LineEdit>().Single();
            Check(input.Editable, "host seed field is editable");
            void Edit(string text)
            {
                input.Text = text;
                input.CaretColumn = text.Length;
                input.EmitSignal(LineEdit.SignalName.TextChanged, text);
                Check(input.CaretColumn == text.Length, "typing preserves the caret");
            }
            Edit(" "); Check(lobby.Seed == null, "whitespace input selects random seed");
            Edit("FIRST"); Edit("SECOND");
            Edit(_random ? "" : InputSeed);
            Check(lobby.Seed == (_random ? null : InputSeed), "input updates host-authoritative seed");
            Rect2 rect = rowHost.GetGlobalRect();
            Check(rect.Position.X >= 0 && rect.Position.Y >= 0 && rect.End.X <= screen.GetGlobalRect().End.X + 1 && rect.End.Y <= screen.GetGlobalRect().End.Y + 1,
                "seed row fits within the screen");
            lobby.SetLocalCharacter(ModelDb.Character<Ironclad>());
            _edited = true;
            _editedAt = Time.GetTicksMsec() / 1000.0;
            File.WriteAllText(Path.Combine(_out, "host-edited"), "edited");
            Write("EDITED", "waiting for ready");
        }
        if (_role == "single" && !_captured && DisplayServer.GetName() != "headless")
        {
            if (Time.GetTicksMsec() / 1000.0 - _editedAt < 1.0) return;
            _tree.Root.GetViewport().GetTexture().GetImage().SavePng(Path.Combine(_out, _mode + "-seed-field.png"));
            _captured = true;
        }
        if (_role != "join" && !_readied && (_role == "single" || lobby.Players.Any(p => p.id != lobby.NetService.NetId && p.isReady)))
        {
            _readied = true;
            lobby.SetReady(true);
        }
    }

    private static void CheckProduct()
    {
        var assembly = AppDomain.CurrentDomain.GetAssemblies().SingleOrDefault(a => a.GetName().Name == "StandardSeedHost.Impl");
        Check((assembly != null) == (_role != "join" || _guestMod), "product assembly presence matches the test role");
        if (assembly != null)
            Check(System.Environment.GetEnvironmentVariable("AMS_LOADER_SELECTED_VERSION") == _target, "loader selected " + _target);
    }

    private static void Write(string result, string detail)
    {
        Directory.CreateDirectory(_out);
        File.WriteAllText(Path.Combine(_out, _role + ".json"), JsonSerializer.Serialize(new
        {
            result, detail, role = _role, mode = _mode, checks = _checks,
            target = System.Environment.GetEnvironmentVariable("AMS_LOADER_SELECTED_VERSION"),
            beginSeed = _beginSeed, displayMessages = _displayMessages,
            productLoaded = AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "StandardSeedHost.Impl")
        }));
    }

    private static void Finish(bool pass, string detail)
    {
        _done = true;
        Write(pass ? "PASS" : "FAIL", detail);
        GD.Print($"[SeededStartVerify] RESULT={(pass ? "PASS" : "FAIL")} role={_role} checks={_checks} {detail}");
        _tree.Quit(pass ? 0 : 2);
    }

    [HarmonyPatch(typeof(StartRunLobby), "BeginRunLocally")]
    private static class BeginObserver
    {
        static void Prefix(string seed) => _beginSeed = seed;
    }

    [HarmonyPatch(typeof(StartRunLobby), "HandleSeedChangedMessage")]
    private static class DisplayObserver
    {
        static void Prefix() => _displayMessages++;
    }

    // Vanilla fastmp hardcodes the same port for every test. Change only the
    // transport endpoint, never messages, lobby state, unlocks or RNG.
    [HarmonyPatch(typeof(ENetHost), nameof(ENetHost.StartHost))]
    private static class HostPort
    {
        static void Prefix(ref ushort port) => port = _port;
    }

    [HarmonyPatch(typeof(ENetClient), nameof(ENetClient.ConnectToHost))]
    private static class ClientPort
    {
        static void Prefix(ref ushort port) => port = _port;
    }
}
