using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

string gameData = Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving += (_, name) =>
{
    string candidate = Path.Combine(gameData, name.Name + ".dll");
    if (!File.Exists(candidate) && args.Length > 2) candidate = Path.Combine(args[2], name.Name + ".dll");
    return File.Exists(candidate) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(candidate) : null;
};
Assembly game = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(gameData, "sts2.dll"));
Assembly impl = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[1]));
Assembly harmonyAssembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(gameData, "0Harmony.dll"));
Type harmonyType = harmonyAssembly.GetType("HarmonyLib.Harmony", true)!;
object harmony = Activator.CreateInstance(harmonyType, "com.jianbao233.standardseedhost")!;
harmonyType.GetMethod("PatchAll", new[] { typeof(Assembly) })!.Invoke(harmony, new object[] { impl });
Type lobbyType = game.GetType("MegaCrit.Sts2.Core.Multiplayer.Game.Lobby.StartRunLobby", true)!;
Type serviceType = game.GetType("MegaCrit.Sts2.Core.Multiplayer.Game.INetGameService", true)!;
Type netType = game.GetType("MegaCrit.Sts2.Core.Multiplayer.Game.NetGameType", true)!;
Type listenerType = game.GetType("MegaCrit.Sts2.Core.Multiplayer.Game.Lobby.IStartRunLobbyListener", true)!;
MethodInfo setSeed = lobbyType.GetMethod("SetSeed")!;
int checks = 0;
void Check(bool ok, string label)
{
    checks++;
    if (!ok) throw new Exception("FAIL " + label);
    Console.WriteLine("PASS " + label);
}
void Field(object instance, string name, object? value) =>
    lobbyType.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(instance, value);
object Shell(Type type)
{
    object result = RuntimeHelpers.GetUninitializedObject(type);
    GC.SuppressFinalize(result);
    return result;
}
foreach (string screenName in new[] { "CharacterSelect.NCharacterSelectScreen", "Blitz.NBlitzScreen", "Dread.NDreadScreen" })
{
    Type? screenType = game.GetType("MegaCrit.Sts2.Core.Nodes.Screens." + screenName);
    if (screenType == null) continue;
    object screen = Shell(screenType);
    foreach (string role in new[] { "Host", "Singleplayer" })
    {
        object service = DispatchProxy.Create(serviceType, typeof(ProbeProxy));
        var proxy = (ProbeProxy)service;
        proxy.Role = Enum.Parse(netType, role);
        object lobby = Shell(lobbyType);
        Field(lobby, "<NetService>k__BackingField", service);
        Field(lobby, "<LobbyListener>k__BackingField", screen);
        foreach ((string? input, string? expected) in new[] { ("seed123", "seed123"), ("", (string?)null), (" \t ", null), (" aoi ", " aoi ") })
        {
            setSeed.Invoke(lobby, new object?[] { input });
            Check((string?)lobbyType.GetProperty("Seed")!.GetValue(lobby) == expected, $"{screenName}/{role}: authoritative seed '{input}'");
        }
        Check(proxy.Sent.Count == 0, $"{screenName}/{role}: zero display broadcasts to vanilla clients");
        Field(lobby, "_isBeginningRun", true);
        setSeed.Invoke(lobby, new object?[] { "TOO_LATE" });
        Check((string?)lobbyType.GetProperty("Seed")!.GetValue(lobby) == " aoi ", $"{screenName}/{role}: seed frozen during launch");
        screenType.GetMethod("SeedChanged")!.Invoke(screen, null);
        Check(true, $"{screenName}/{role}: old-host display callback accepted");
    }
    object clientService = DispatchProxy.Create(serviceType, typeof(ProbeProxy));
    ((ProbeProxy)clientService).Role = Enum.Parse(netType, "Client");
    object clientLobby = Shell(lobbyType);
    Field(clientLobby, "<NetService>k__BackingField", clientService);
    Field(clientLobby, "<LobbyListener>k__BackingField", screen);
    bool denied = false;
    try { setSeed.Invoke(clientLobby, new object?[] { "DENIED" }); }
    catch (TargetInvocationException ex) when (ex.InnerException is InvalidOperationException) { denied = true; }
    Check(denied, screenName + ": native client permission retained");
}
// A custom lobby must keep vanilla's live broadcast and listener callback.
object customService = DispatchProxy.Create(serviceType, typeof(ProbeProxy));
((ProbeProxy)customService).Role = Enum.Parse(netType, "Host");
object customListener = DispatchProxy.Create(listenerType, typeof(ProbeProxy));
object customLobby = Shell(lobbyType);
Field(customLobby, "<NetService>k__BackingField", customService);
Field(customLobby, "<LobbyListener>k__BackingField", customListener);
if (lobbyType.GetField("<IsCustom>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic) != null)
    Field(customLobby, "<IsCustom>k__BackingField", true);
setSeed.Invoke(customLobby, new object?[] { "CUSTOM" });
Check(((ProbeProxy)customService).Sent.Single().GetType().Name == "LobbySeedChangedMessage", "custom lobby: native display broadcast retained");
Check(((ProbeProxy)customListener).SeedCallbacks == 1, "custom lobby: native listener callback retained");
MethodInfo canonicalize = game.GetType("MegaCrit.Sts2.Core.Helpers.SeedHelper", true)!.GetMethod("CanonicalizeSeed")!;
Check((string?)canonicalize.Invoke(null, new object[] { " aoi " }) == "A01", "native seed canonicalization retained");
Console.WriteLine($"RESULT=PASS checks={checks}");

public class ProbeProxy : DispatchProxy
{
    public object? Role;
    public readonly List<object> Sent = new();
    public int SeedCallbacks;
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod!.Name == "get_Type") return Role;
        if (targetMethod.Name == "SendMessage") Sent.Add(args![0]!);
        if (targetMethod.Name == "SeedChanged") SeedCallbacks++;
        return targetMethod.ReturnType == typeof(void) ? null :
            targetMethod.ReturnType.IsValueType ? Activator.CreateInstance(targetMethod.ReturnType) : null;
    }
}
