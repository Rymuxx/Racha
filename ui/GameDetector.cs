using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.IO;

namespace Racha;

/// <summary>Clasificación local de una ventana a partir de sus metadatos. Sin consultas de disco o de red.</summary>
internal static class GameDetector
{
    private const StringComparison Ord = StringComparison.OrdinalIgnoreCase;

    // Ejecutables de juego, no los clientes de sus tiendas. También funcionan cuando
    // un proceso protegido deja ver su nombre pero no la ruta de instalación.
    private static readonly FrozenDictionary<string, string> Known =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["League of Legends"] = "League of Legends",
            ["TFTClient-Win64-Shipping"] = "Teamfight Tactics",
            ["VALORANT-Win64-Shipping"] = "VALORANT",
            ["VALORANT"] = "VALORANT",
            ["DungeonCrawler"] = "Dark and Darker", ["DarkAndDarker"] = "Dark and Darker",
            ["WardogsClient-Win64-Shipping"] = "Wardogs", ["ABInfinite"] = "Arena Breakout Infinite",
            ["DeltaForceClient-Win64-Shipping"] = "Delta Force", ["DeltaForceClient"] = "Delta Force",
            ["Brawlhalla"] = "Brawlhalla", ["ROB RUN"] = "Rob Run", ["Tabletop Simulator"] = "Tabletop Simulator",
            ["cs2"] = "Counter-Strike 2", ["csgo"] = "Counter-Strike Global Offensive",
            ["deadlock"] = "Deadlock", ["hl2"] = "Half-Life 2", ["gmod"] = "Garry's Mod",
            ["tf_win64"] = "Team Fortress 2", ["dota2"] = "Dota 2", ["left4dead2"] = "Left 4 Dead 2",
            ["RustClient"] = "Rust", ["Rust"] = "Rust", ["DayZ_x64"] = "DayZ",
            ["FortniteClient-Win64-Shipping"] = "Fortnite", ["RocketLeague"] = "Rocket League",
            ["FallGuys_client_game"] = "Fall Guys", ["TslGame"] = "PUBG Battlegrounds",
            ["r5apex"] = "Apex Legends", ["r5apex_dx12"] = "Apex Legends",
            ["RainbowSix"] = "Rainbow Six Siege", ["RainbowSix_Vulkan"] = "Rainbow Six Siege",
            ["RainbowSix_DX11"] = "Rainbow Six Siege", ["RainbowSix_DX12"] = "Rainbow Six Siege",
            ["EscapeFromTarkov"] = "Escape from Tarkov", ["EscapeFromTarkovArena"] = "Escape from Tarkov Arena",
            ["Overwatch"] = "Overwatch 2", ["Hearthstone"] = "Hearthstone",
            ["HeroesOfTheStorm_x64"] = "Heroes of the Storm", ["SC2_x64"] = "StarCraft II",
            ["Wow"] = "World of Warcraft", ["WowClassic"] = "World of Warcraft Classic",
            ["WowClassicT"] = "World of Warcraft Classic", ["WowB"] = "World of Warcraft",
            ["Diablo IV"] = "Diablo IV", ["Diablo III64"] = "Diablo III", ["D2R"] = "Diablo II Resurrected",
            ["cod"] = "Call of Duty", ["ModernWarfare"] = "Call of Duty Modern Warfare",
            ["BlackOpsColdWar"] = "Call of Duty Black Ops Cold War", ["bf2042"] = "Battlefield 2042",
            ["Destiny2"] = "Destiny 2", ["Marvel-Win64-Shipping"] = "Marvel Rivals",
            ["Discovery-Win64-Shipping"] = "THE FINALS", ["PioneerGame"] = "ARC Raiders",
            ["GTA5"] = "Grand Theft Auto V", ["GTA5_Enhanced"] = "Grand Theft Auto V Enhanced",
            ["RDR2"] = "Red Dead Redemption 2", ["Cyberpunk2077"] = "Cyberpunk 2077",
            ["witcher3"] = "The Witcher 3", ["eldenring"] = "Elden Ring", ["sekiro"] = "Sekiro",
            ["bg3"] = "Baldur's Gate 3", ["bg3_dx11"] = "Baldur's Gate 3", ["SkyrimSE"] = "Skyrim",
            ["ffxiv_dx11"] = "Final Fantasy XIV", ["ffxiv"] = "Final Fantasy XIV",
            ["GenshinImpact"] = "Genshin Impact", ["StarRail"] = "Honkai Star Rail",
            ["ZenlessZoneZero"] = "Zenless Zone Zero", ["PathOfExile"] = "Path of Exile",
            ["PathOfExile_x64"] = "Path of Exile", ["PathOfExile2"] = "Path of Exile 2",
            ["Minecraft.Windows"] = "Minecraft", ["RobloxPlayerBeta"] = "Roblox",
            ["Terraria"] = "Terraria", ["Stardew Valley"] = "Stardew Valley", ["Balatro"] = "Balatro",
            ["Among Us"] = "Among Us", ["Phasmophobia"] = "Phasmophobia", ["Lethal Company"] = "Lethal Company",
            ["Palworld-Win64-Shipping"] = "Palworld", ["Palworld"] = "Palworld", ["helldivers2"] = "Helldivers 2",
            ["DeadByDaylight-Win64-Shipping"] = "Dead by Daylight", ["ReadyOrNot-Win64-Shipping"] = "Ready or Not",
            ["ForzaHorizon5"] = "Forza Horizon 5", ["ForzaHorizon4"] = "Forza Horizon 4",
            ["FC24"] = "EA Sports FC 24", ["FC25"] = "EA Sports FC 25", ["FC26"] = "EA Sports FC 26",
            ["azahar"] = "Azahar", ["dolphin-emu"] = "Dolphin", ["pcsx2-qt"] = "PCSX2",
            ["rpcs3"] = "RPCS3", ["Ryujinx"] = "Ryujinx", ["yuzu"] = "Yuzu"
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> NotGames = new[]
    {
        "Racha", "Racha.Capture", "explorer", "ApplicationFrameHost", "dwm", "msedge", "msedgewebview2",
        "firefox", "chrome", "opera", "brave", "vivaldi", "iexplore", "discord", "DiscordPTB", "DiscordCanary",
        "spotify", "vlc", "wmplayer", "mpv", "mpc-hc64", "ffmpeg", "ffprobe", "ffplay", "VideoPlayer", "obs32", "obs64", "Streamlabs OBS", "medal",
        "steam", "steamservice", "steamwebhelper", "GameOverlayUI", "steamvr", "vrmonitor", "vrserver",
        "wallpaper32", "wallpaper64", "wallpaperui", "CrosshairX", "CrosshairV2", "LosslessScaling",
        "RTSS", "MSIAfterburner", "PresentMon", "NVIDIA App", "XboxPcApp", "GameBar", "Blender", "Aseprite",
        "Battle.net", "Agent", "EADesktop", "Origin", "UbisoftConnect", "upc", "GalaxyClient", "EpicWebHelper",
        "RiotClientServices", "RiotClientUx", "RiotClientUxRender", "LeagueClient", "LeagueClientUx", "LeagueClientUxRender",
        "TFTClient", "Tavern", "TavernDart", "TavernWorker", "TslGame_BE", "PlayGTAV", "start_protected_game",
        "Unity", "Unity Hub", "UnrealCEFSubProcess", "ShaderCompileWorker", "RobloxStudioBeta", "ZFGameBrowser",
        "CaptiveAppEntry", "EAC", "vgtray", "RiotClientCrashHandler", "BEService", "BEService_x64", "cmd", "powershell", "pwsh",
        "rundll32", "dotnet", "node", "python", "pythonw", "7z", "dxsetup", "setup", "elevate"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] AuxiliaryMarkers =
    [
        "launcher", "helper", "crashhandler", "crashpad", "crashreport", "crashdump", "bugreport",
        "anticheat", "anti-cheat", "battleye", "overlay", "crosshair", "updater", "patcher",
        "unins", "installer", "editor", "dedicatedserver", "gameserver", "redistributable", "vcredist",
        "prereq", "benchmark", "replayviewer", "configurator", "cheatguard", "bootstrapper", "gamerecorder"
    ];

    private static readonly string[] AuxiliaryFolders =
    [
        @"\Launcher\", @"\Riot Client\", @"\Steamworks Shared\", @"\_CommonRedist\", @"\ThirdParty\",
        @"\Engine\Binaries\", @"\CEF\", @"\Modding\", @"\ModTools\", @"\Redist\", @"\EasyAntiCheat\", @"\BattlEye\", @"\CrosshairX\",
        @"\wallpaper_engine\", @"\Lossless Scaling\", @"\SteamVR\", @"\Battle.net\Battle.net.",
        @"\Epic Games\UE_", @"\Unity\Hub\Editor\", @"\Epic Games\Launcher\", @"\node_modules\"
    ];

    // Importa la estructura de la biblioteca, no la letra de la unidad.
    private static readonly string[] Libraries =
    [
        @"\steamapps\common\", @"\Epic Games\", @"\EpicGames\", @"\Riot Games\", @"\Battle.net\Games\",
        @"\Battle.net\", @"\Blizzard Games\", @"\XboxGames\", @"\GOG Galaxy\Games\", @"\GOG Games\",
        @"\Ubisoft Game Launcher\games\", @"\Ubisoft\games\", @"\EA Games\", @"\Origin Games\",
        @"\Rockstar Games\", @"\Amazon Games\Library\", @"\Bethesda.net Launcher\games\"
    ];

    private static string Normalize(string s) => s.Trim().Trim('"').Replace('/', '\\');

    private static bool Matches(IReadOnlyCollection<string> rules, string path, string file, bool exclude)
    {
        foreach (var rule in rules)
        {
            if (string.IsNullOrWhiteSpace(rule)) continue;
            var value = Normalize(rule);
            if (path.Equals(value, Ord) || file.Equals(value, Ord)) return true;
            // Si el proceso oculta la ruta, se respeta una exclusión por nombre.
            // Una inclusión por ruta, en cambio, requiere identificar el binario exacto.
            if (exclude && path.Length == file.Length && file.Equals(Path.GetFileName(value), Ord)) return true;
        }
        return false;
    }

    private static bool ContainsAny(string text, string[] parts)
    {
        foreach (string part in parts)
            if (text.Contains(part, Ord)) return true;
        return false;
    }

    private static string? LibraryTitle(string path)
    {
        foreach (var library in Libraries)
        {
            int offset = path.IndexOf(library, Ord);
            if (offset < 0) continue;
            int first = offset + library.Length;
            int last = path.IndexOf('\\', first);
            if (last > first) return path[first..last];
        }
        return null;
    }

    private static bool MinecraftJava(string path) =>
        path.Contains(@"\.minecraft\", Ord) || path.Contains(@"\.lunarclient\", Ord) ||
        path.Contains(@"\Minecraft Launcher\runtime\", Ord) || path.Contains(@"\Minecraft\Install\runtime\", Ord) ||
        path.Contains(@"\PrismLauncher\java\", Ord);

    internal static bool IsGame(string exePath, string className, IReadOnlyCollection<string> included, IReadOnlyCollection<string> excluded)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return false;
        string path = Normalize(exePath);
        string file = Path.GetFileName(path);
        if (!file.EndsWith(".exe", Ord) || file.Length <= 4) return false;
        if (Matches(excluded, path, file, true)) return false;
        if (Matches(included, path, file, false)) return true;

        string name = file[..^4];
        if (NotGames.Contains(name) || ContainsAny(name, AuxiliaryMarkers) ||
            name.EndsWith("Server", Ord) || name.EndsWith("_BE", Ord) || name.EndsWith("_EAC", Ord) ||
            name.EndsWith("-Setup", Ord) || ContainsAny(path, AuxiliaryFolders)) return false;
        if (name.Equals("javaw", Ord) || name.Equals("java", Ord)) return MinecraftJava(path);

        className ??= string.Empty;
        if (className.StartsWith("Chrome_WidgetWin", Ord) || className.Equals("MozillaWindowClass", Ord) ||
            className.Equals("CabinetWClass", Ord) || className.Equals("#32770", Ord)) return false;
        if (Known.ContainsKey(name)) return true;
        if (className.Equals("UnityWndClass", Ord) || className.Equals("UnrealWindow", Ord) ||
            className.Equals("Valve001", Ord)) return true;
        if (name.EndsWith("-Win64-Shipping", Ord) && path.Contains(@"\Binaries\Win64\", Ord)) return true;
        return LibraryTitle(path) is not null;
    }

    internal static string DisplayName(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return "Juego";
        string path = Normalize(exePath);
        string name = Path.GetFileName(path);
        if (name.EndsWith(".exe", Ord)) name = name[..^4];
        if (Known.TryGetValue(name, out string? title)) return title;
        if ((name.Equals("javaw", Ord) || name.Equals("java", Ord)) && MinecraftJava(path)) return "Minecraft Java";
        var folder = LibraryTitle(path);
        if (folder is not null && !folder.Equals("Content", Ord)) name = folder;
        foreach (string suffix in new[] {"-Win64-Shipping", "-Win32-Shipping", "-Win64", "_x64", "_Win64"})
            if (name.EndsWith(suffix, Ord)) { name = name[..^suffix.Length]; break; }
        name = name.Replace('_', ' ').Trim();
        return name.Length == 0 ? "Juego" : name;
    }
}
