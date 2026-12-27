using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace NaxGameBackup.Core;

public sealed class GameDiscoveryService
{
    private static readonly Regex VdfKeyValueRegex = new(
        "^\\s*\"(?<key>[^\"]+)\"\\s+\"(?<val>(?:\\\\.|[^\"])*)\"\\s*$",
        RegexOptions.Compiled);

    private static readonly string[] IgnoredFolderNames =
    [
        "Microsoft", "Windows", "Packages", "Temp", "D3DSCache", "CrashDumps", "Google", "Mozilla",
        "Adobe", "NVIDIA", "AMD", "Intel", "Programs", "Steam", "EpicGamesLauncher", "GOG.com",
        "Ubisoft Game Launcher", "Origin", "Electronic Arts", "Battle.net", "Blizzard Entertainment",
        "Nax-GameBackup", "Nax-Copy", "Nax-Explorer", "Nax-TaskManager"
    ];

    private static readonly (string SubPath, string Label)[] CommonModSubPaths =
    [
        (@"archive\pc\mod", "Archive Mods"),
        (@"r6\scripts", "Redscript Mods"),
        (@"r6\tweaks", "TweakXL Mods"),
        (@"red4ext", "RED4ext Plugins"),
        (@"bin\x64\plugins", "x64 Plugins (CET/ASI)"),
        (@"bin\x64\mods", "x64 Mods"),
        (@"bin64\mods", "bin64 Mods"),
        (@"bin64\plugins", "bin64 Plugins"),
        (@"BepInEx", "BepInEx Mods"),
        (@"Content\Paks\~mods", "Unreal Pak Mods"),
        (@"Mods", "Mods Folder"),
        (@"mods", "Mods Folder"),
        (@"Interface\AddOns", "WoW AddOns"),
        (@"addons", "Addons"),
        (@"reshade-shaders", "ReShade Shaders"),
        (@"Plugins", "Plugins")
    ];

    private static readonly (string SubPath, string Label)[] CommonInstallSavesSubPaths =
    [
        (@"SAVEDATA", "Install Folder Saves"),
        (@"SaveData", "Install Folder Saves"),
        (@"Saves", "Install Folder Saves"),
        (@"SaveGames", "Install Folder Saves")
    ];

    private static readonly (string SubPath, string Label)[] CommonInstallSettingsSubPaths =
    [
        (@"WTF", "WoW Account & AddOn Settings"),
        (@"engine\config\platform\pc", "Engine Config"),
        (@"r6\config", "Game Input & Config"),
        (@"conf", "Game Config")
    ];

    private sealed record KnownGameRule(
        string MatchToken,
        string DisplayName,
        (TargetCategory Category, string Label, string PathTemplate, string? FilePattern)[] Targets);

    private static readonly KnownGameRule[] KnownGameRules =
    [
        new("cyberpunk 2077", "Cyberpunk 2077",
        [
            (TargetCategory.Saves, "Saved Games", @"%USERPROFILE%\Saved Games\CD Projekt Red\Cyberpunk 2077", null),
            (TargetCategory.Settings, "User Settings", @"%LOCALAPPDATA%\CD Projekt Red\Cyberpunk 2077", null)
        ]),
        new("witcher 3", "The Witcher 3: Wild Hunt",
        [
            (TargetCategory.Saves, "Saves", @"%DOCUMENTS%\The Witcher 3\gamesaves", null),
            (TargetCategory.Settings, "Config Files", @"%DOCUMENTS%\The Witcher 3", "*.settings;*.bak;*.ini")
        ]),
        new("hogwarts legacy", "Hogwarts Legacy",
        [
            (TargetCategory.Saves, "Save Games", @"%LOCALAPPDATA%\Hogwarts Legacy\Saved\SaveGames", null),
            (TargetCategory.Settings, "Engine & Game Config", @"%LOCALAPPDATA%\Hogwarts Legacy\Saved\Config", null)
        ]),
        new("baldur's gate 3", "Baldur's Gate 3",
        [
            (TargetCategory.Saves, "Player Profiles & Saves", @"%LOCALAPPDATA%\Larian Studios\Baldur's Gate 3\PlayerProfiles", null),
            (TargetCategory.Mods, "Local Mods", @"%LOCALAPPDATA%\Larian Studios\Baldur's Gate 3\Mods", null),
            (TargetCategory.Settings, "Graphics & Global Settings", @"%LOCALAPPDATA%\Larian Studios\Baldur's Gate 3", "*.lsx;*.json")
        ]),
        new("elden ring", "Elden Ring",
        [
            (TargetCategory.Saves, "Saves & Config", @"%APPDATA%\EldenRing", null)
        ]),
        new("skyrim special edition", "Skyrim Special Edition",
        [
            (TargetCategory.Saves, "Saves", @"%DOCUMENTS%\My Games\Skyrim Special Edition\Saves", null),
            (TargetCategory.Settings, "INI Settings", @"%DOCUMENTS%\My Games\Skyrim Special Edition", "*.ini"),
            (TargetCategory.Settings, "Plugin Load Order", @"%LOCALAPPDATA%\Skyrim Special Edition", "*.txt")
        ]),
        new("fallout 4", "Fallout 4",
        [
            (TargetCategory.Saves, "Saves", @"%DOCUMENTS%\My Games\Fallout4\Saves", null),
            (TargetCategory.Settings, "INI Settings", @"%DOCUMENTS%\My Games\Fallout4", "*.ini"),
            (TargetCategory.Settings, "Plugin Load Order", @"%LOCALAPPDATA%\Fallout4", "*.txt")
        ]),
        new("starfield", "Starfield",
        [
            (TargetCategory.Saves, "Saves", @"%DOCUMENTS%\My Games\Starfield\Saves", null),
            (TargetCategory.Settings, "INI Settings", @"%DOCUMENTS%\My Games\Starfield", "*.ini")
        ]),
        new("red dead redemption 2", "Red Dead Redemption 2",
        [
            (TargetCategory.Saves, "Profiles & Saves", @"%DOCUMENTS%\Rockstar Games\Red Dead Redemption 2\Profiles", null),
            (TargetCategory.Settings, "Graphics Settings", @"%DOCUMENTS%\Rockstar Games\Red Dead Redemption 2\Settings", null)
        ]),
        new("guild wars 2", "Guild Wars 2",
        [
            (TargetCategory.Settings, "Local Config & Screenshots", @"%APPDATA%\Guild Wars 2", null),
            (TargetCategory.Mods, "Blish HUD & Addons", @"%DOCUMENTS%\Guild Wars 2\addons", null)
        ]),
        new("crimson desert", "Crimson Desert",
        [
            (TargetCategory.Saves, "Pearl Abyss Saves", @"%LOCALAPPDATA%\Pearl Abyss\CD\save", null),
            (TargetCategory.Settings, "Engine & Input Settings", @"%LOCALAPPDATA%\Pearl Abyss\CD\save", "*.xml;*.save"),
            (TargetCategory.Saves, "Documents Saves", @"%DOCUMENTS%\Crimson Desert", null)
        ]),
        new("dawnwalker", "The Blood of Dawnwalker",
        [
            (TargetCategory.Saves, "Save Games", @"%LOCALAPPDATA%\Dawnwalker\Saved\SaveGames", null),
            (TargetCategory.Settings, "Engine & Game Config", @"%LOCALAPPDATA%\Dawnwalker\Saved\Config", null)
        ]),
        new("expedition 33", "Clair Obscur: Expedition 33",
        [
            (TargetCategory.Saves, "Save Games", @"%LOCALAPPDATA%\Sandfall\Saved\SaveGames", null),
            (TargetCategory.Settings, "Engine & Game Config", @"%LOCALAPPDATA%\Sandfall\Saved\Config", null)
        ]),
        new("robocop: rogue city", "RoboCop: Rogue City",
        [
            (TargetCategory.Saves, "Save Games", @"%LOCALAPPDATA%\RoboCop\Saved\SaveGames", null),
            (TargetCategory.Settings, "Engine & Game Config", @"%LOCALAPPDATA%\RoboCop\Saved\Config", null)
        ]),
        new("ghostrunner 2", "Ghostrunner 2",
        [
            (TargetCategory.Saves, "Save Games", @"%LOCALAPPDATA%\Ghostrunner2\Saved\SaveGames", null),
            (TargetCategory.Settings, "Engine & Game Config", @"%LOCALAPPDATA%\Ghostrunner2\Saved\Config", null)
        ]),
        new("dune: spice wars", "Dune: Spice Wars",
        [
            (TargetCategory.Saves, "Save Games", @"%LOCALAPPDATA%\DuneSandbox\Saved\SaveGames", null),
            (TargetCategory.Settings, "Engine & Game Config", @"%LOCALAPPDATA%\DuneSandbox\Saved\Config", null)
        ]),
        new("x4: foundations", "X4: Foundations",
        [
            (TargetCategory.Saves, "Saves & Config", @"%DOCUMENTS%\Egosoft\X4", null)
        ]),
        new("elder scrolls online", "The Elder Scrolls Online",
        [
            (TargetCategory.Mods, "AddOns", @"%DOCUMENTS%\Elder Scrolls Online\live\AddOns", null),
            (TargetCategory.Settings, "SavedVariables & Settings", @"%DOCUMENTS%\Elder Scrolls Online\live\SavedVariables", null),
            (TargetCategory.Settings, "User Settings", @"%DOCUMENTS%\Elder Scrolls Online\live", "*.txt")
        ]),
        new("kingdom come: deliverance ii", "Kingdom Come: Deliverance II",
        [
            (TargetCategory.Saves, "Saves", @"%USERPROFILE%\Saved Games\kingdomcome2", null)
        ]),
        new("kingdom come", "Kingdom Come: Deliverance",
        [
            (TargetCategory.Saves, "Saves", @"%USERPROFILE%\Saved Games\kingdomcome", null)
        ]),
        new("stardew valley", "Stardew Valley",
        [
            (TargetCategory.Saves, "Saves", @"%APPDATA%\StardewValley\Saves", null)
        ]),
        new("valheim", "Valheim",
        [
            (TargetCategory.Saves, "Worlds & Characters", @"%USERPROFILE%\AppData\LocalLow\IronGate\Valheim", null)
        ]),
        new("factorio", "Factorio",
        [
            (TargetCategory.Saves, "Saves", @"%APPDATA%\Factorio\saves", null),
            (TargetCategory.Mods, "Mods", @"%APPDATA%\Factorio\mods", null),
            (TargetCategory.Settings, "Config", @"%APPDATA%\Factorio\config", null)
        ]),
        new("rimworld", "RimWorld",
        [
            (TargetCategory.Saves, "Saves", @"%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Saves", null),
            (TargetCategory.Settings, "Config", @"%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Config", null)
        ]),
        new("no man's sky", "No Man's Sky",
        [
            (TargetCategory.Saves, "Saves", @"%APPDATA%\HelloGames\NMS", null)
        ]),
        new("rogue trader", "Warhammer 40,000: Rogue Trader",
        [
            (TargetCategory.Saves, "Saved Games", @"%USERPROFILE%\AppData\LocalLow\Owlcat Games\Warhammer 40000 Rogue Trader\Saved Games", null),
            (TargetCategory.Saves, "Custom Portraits", @"%USERPROFILE%\AppData\LocalLow\Owlcat Games\Warhammer 40000 Rogue Trader\Portraits", null),
            (TargetCategory.Settings, "Game & User Settings", @"%USERPROFILE%\AppData\LocalLow\Owlcat Games\Warhammer 40000 Rogue Trader", "*.json;*.cfg;*.ini"),
            (TargetCategory.Mods, "UnityModManager Mods", @"%USERPROFILE%\AppData\LocalLow\Owlcat Games\Warhammer 40000 Rogue Trader\UnityModManager", null),
            (TargetCategory.Mods, "Owlcat Modifications", @"%USERPROFILE%\AppData\LocalLow\Owlcat Games\Warhammer 40000 Rogue Trader\Modifications", null)
        ]),
        new("diablo iv", "Diablo IV",
        [
            (TargetCategory.Settings, "Local Preferences", @"%DOCUMENTS%\Diablo IV", "*.txt;*.ini")
        ])
    ];

    public List<GameProfile> DiscoverGames(IEnumerable<GameProfile>? existingProfiles = null)
    {
        var discovered = new Dictionary<string, GameProfile>(StringComparer.OrdinalIgnoreCase);

        void RegisterGame(GameProfile profile)
        {
            var key = NormalizeMatchKey(profile.Name);
            if (string.IsNullOrWhiteSpace(key))
                return;

            // Deduplicate by InstallPath first (catches GOG/Steam DLC entries sharing the base game's folder)
            GameProfile? existing = null;
            if (!string.IsNullOrWhiteSpace(profile.InstallPath))
            {
                var normalizedInstall = PathSafety.NormalizePath(profile.InstallPath);
                existing = discovered.Values.FirstOrDefault(g =>
                    !string.IsNullOrWhiteSpace(g.InstallPath) &&
                    string.Equals(PathSafety.NormalizePath(g.InstallPath), normalizedInstall, StringComparison.OrdinalIgnoreCase));
            }

            if (existing is null)
                discovered.TryGetValue(key, out existing);

            if (existing is null)
            {
                discovered[key] = profile;
                return;
            }

            // Prefer the shorter base game title over DLC/edition suffixes when sharing an InstallPath
            if (profile.Name.Length < existing.Name.Length)
                existing.Name = profile.Name;

            if (string.IsNullOrWhiteSpace(existing.InstallPath) && !string.IsNullOrWhiteSpace(profile.InstallPath))
                existing.InstallPath = profile.InstallPath;

            if (string.IsNullOrWhiteSpace(existing.SteamAppId) && !string.IsNullOrWhiteSpace(profile.SteamAppId))
                existing.SteamAppId = profile.SteamAppId;

            foreach (var target in profile.Targets)
                AddTargetIfUnique(existing, target);
        }

        // 1. Launcher-based discovery
        foreach (var game in DiscoverSteamGames()) RegisterGame(game);
        foreach (var game in DiscoverGogGames()) RegisterGame(game);
        foreach (var game in DiscoverEpicGames()) RegisterGame(game);
        foreach (var game in DiscoverEaGames()) RegisterGame(game);
        foreach (var game in DiscoverUbisoftGames()) RegisterGame(game);
        foreach (var game in DiscoverBattleNetGames()) RegisterGame(game);

        // 2. Enrich discovered games with known rules, install-folder mod detection, and heuristic save/config matches
        var saveSearchRoots = GetSaveSearchRoots();
        foreach (var game in discovered.Values)
        {
            ApplyKnownRules(game);
            DetectInstallFolderTargets(game);
            DetectHeuristicUserDataTargets(game, saveSearchRoots);
        }

        // 3. Standalone detection for known rules even if the launcher registry entry was missing
        foreach (var rule in KnownGameRules)
        {
            var key = NormalizeMatchKey(rule.DisplayName);
            if (discovered.ContainsKey(key) ||
                discovered.Values.Any(g => g.Name.Contains(rule.MatchToken, StringComparison.OrdinalIgnoreCase)))
                continue;

            var matchedTargets = new List<BackupTarget>();
            foreach (var (category, label, template, pattern) in rule.Targets)
            {
                var expanded = PathSafety.ExpandPortableTokenPath(template);
                if (Directory.Exists(expanded))
                {
                    var normalizedExpanded = PathSafety.NormalizePath(expanded);
                    if (discovered.Values.Any(g => g.Targets.Any(t => PathSafety.IsOverlapping(t.Path, normalizedExpanded))))
                        continue;

                    matchedTargets.Add(new BackupTarget
                    {
                        Category = category,
                        Label = label,
                        Path = normalizedExpanded,
                        FilePattern = pattern,
                        Enabled = true,
                        IsAutoDetected = true
                    });
                }
            }

            if (matchedTargets.Count > 0)
            {
                RegisterGame(new GameProfile
                {
                    Name = rule.DisplayName,
                    Launcher = GameLauncher.Detected,
                    Enabled = true,
                    Targets = matchedTargets
                });
            }
        }

        // 4. Standalone folders in Saved Games and Documents\My Games
        DiscoverStandaloneFolders(discovered);

        // Keep all launcher-installed games (even if 0 targets detected yet, unchecked by default)
        // and any standalone detected folders that have at least one target.
        foreach (var game in discovered.Values)
        {
            if (game.Targets.Count == 0)
                game.Enabled = false;
        }

        var validDiscovered = discovered.Values
            .Where(g => g.Targets.Count > 0 || g.Launcher != GameLauncher.Detected)
            .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return MergeWithExisting(validDiscovered, existingProfiles);
    }

    public static List<string> ParseSteamLibraryFolders(string vdfContent)
    {
        var paths = new List<string>();
        foreach (var rawLine in vdfContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var match = VdfKeyValueRegex.Match(rawLine);
            if (!match.Success)
                continue;

            var key = match.Groups["key"].Value;
            if (!string.Equals(key, "path", StringComparison.OrdinalIgnoreCase))
                continue;

            var unescaped = match.Groups["val"].Value.Replace("\\\\", "\\");
            if (!string.IsNullOrWhiteSpace(unescaped))
                paths.Add(unescaped);
        }
        return paths;
    }

    public static (string? AppId, string? Name, string? InstallDir) ParseSteamAppManifest(string acfContent)
    {
        string? appId = null;
        string? name = null;
        string? installDir = null;

        foreach (var rawLine in acfContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var match = VdfKeyValueRegex.Match(rawLine);
            if (!match.Success)
                continue;

            var key = match.Groups["key"].Value;
            var val = match.Groups["val"].Value.Replace("\\\\", "\\");

            if (string.Equals(key, "appid", StringComparison.OrdinalIgnoreCase))
                appId = val;
            else if (string.Equals(key, "name", StringComparison.OrdinalIgnoreCase))
                name = val;
            else if (string.Equals(key, "installdir", StringComparison.OrdinalIgnoreCase))
                installDir = val;
        }

        return (appId, name, installDir);
    }

    private static List<GameProfile> DiscoverSteamGames()
    {
        var results = new List<GameProfile>();
        var steamPath = TryGetRegistryString(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath")
                        ?? TryGetRegistryString(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath")
                        ?? TryGetRegistryString(Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath");

        if (string.IsNullOrWhiteSpace(steamPath) || !Directory.Exists(steamPath))
            return results;

        steamPath = PathSafety.NormalizePath(steamPath.Replace('/', '\\'));
        var libraryRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steamPath };

        var vdfPath = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdfPath))
        {
            try
            {
                foreach (var libPath in ParseSteamLibraryFolders(File.ReadAllText(vdfPath)))
                {
                    if (Directory.Exists(libPath))
                        libraryRoots.Add(PathSafety.NormalizePath(libPath));
                }
            }
            catch { }
        }

        // Find Steam userdata folders for local Steam Cloud saves
        var userDataDirs = new List<string>();
        var userDataRoot = Path.Combine(steamPath, "userdata");
        if (Directory.Exists(userDataRoot))
        {
            try
            {
                userDataDirs.AddRange(Directory.GetDirectories(userDataRoot));
            }
            catch { }
        }

        foreach (var libRoot in libraryRoots)
        {
            var steamApps = Path.Combine(libRoot, "steamapps");
            if (!Directory.Exists(steamApps))
                continue;

            string[] manifests;
            try { manifests = Directory.GetFiles(steamApps, "appmanifest_*.acf"); }
            catch { continue; }

            foreach (var manifest in manifests)
            {
                try
                {
                    var (appId, name, installDir) = ParseSteamAppManifest(File.ReadAllText(manifest));
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(installDir))
                        continue;

                    if (name.Contains("Steamworks Common Redistributables", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("Proton ", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase) ||
                        name.EndsWith(" Soundtrack", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var fullInstall = Path.Combine(steamApps, "common", installDir);
                    var profile = new GameProfile
                    {
                        Name = name.Trim(),
                        Launcher = GameLauncher.Steam,
                        SteamAppId = appId,
                        InstallPath = Directory.Exists(fullInstall) ? PathSafety.NormalizePath(fullInstall) : null,
                        Enabled = true
                    };

                    if (!string.IsNullOrWhiteSpace(appId))
                    {
                        foreach (var userDir in userDataDirs)
                        {
                            var remoteDir = Path.Combine(userDir, appId, "remote");
                            if (Directory.Exists(remoteDir))
                            {
                                AddTargetIfUnique(profile, new BackupTarget
                                {
                                    Category = TargetCategory.Saves,
                                    Label = "Steam UserData Saves",
                                    Path = PathSafety.NormalizePath(remoteDir),
                                    Enabled = true,
                                    IsAutoDetected = true
                                });
                            }
                        }
                    }

                    results.Add(profile);
                }
                catch { }
            }
        }

        return results;
    }

    private static List<GameProfile> DiscoverGogGames()
    {
        var results = new List<GameProfile>();
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
            if (key is null) return results;

            foreach (var subName in key.GetSubKeyNames())
            {
                using var sub = key.OpenSubKey(subName);
                // Skip GOG DLC/expansion entries which reference a parent base game via dependsOn
                var dependsOn = sub?.GetValue("dependsOn") as string;
                if (!string.IsNullOrWhiteSpace(dependsOn))
                    continue;

                var name = sub?.GetValue("gameName") as string ?? sub?.GetValue("GAMENAME") as string;
                var path = sub?.GetValue("path") as string ?? sub?.GetValue("PATH") as string;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
                    continue;

                results.Add(new GameProfile
                {
                    Name = name.Trim(),
                    Launcher = GameLauncher.Gog,
                    InstallPath = PathSafety.NormalizePath(path),
                    Enabled = true
                });
            }
        }
        catch { }

        return results;
    }

    private static List<GameProfile> DiscoverEpicGames()
    {
        var results = new List<GameProfile>();
        var manifestsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic", "EpicGamesLauncher", "Data", "Manifests");

        if (!Directory.Exists(manifestsDir))
            return results;

        try
        {
            foreach (var file in Directory.GetFiles(manifestsDir, "*.item"))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(file));
                    var root = doc.RootElement;
                    var name = root.TryGetProperty("DisplayName", out var n) ? n.GetString() : null;
                    var location = root.TryGetProperty("InstallLocation", out var loc) ? loc.GetString() : null;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(location) || !Directory.Exists(location))
                        continue;

                    results.Add(new GameProfile
                    {
                        Name = name.Trim(),
                        Launcher = GameLauncher.Epic,
                        InstallPath = PathSafety.NormalizePath(location),
                        Enabled = true
                    });
                }
                catch { }
            }
        }
        catch { }

        return results;
    }

    private static List<GameProfile> DiscoverEaGames()
    {
        var results = new List<GameProfile>();
        string[] regPaths = [@"SOFTWARE\WOW6432Node\Origin Games", @"SOFTWARE\WOW6432Node\EA Games", @"SOFTWARE\EA Games"];

        foreach (var regPath in regPaths)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(regPath);
                if (key is null) continue;

                foreach (var subName in key.GetSubKeyNames())
                {
                    using var sub = key.OpenSubKey(subName);
                    var name = sub?.GetValue("DisplayName") as string ?? subName;
                    var path = sub?.GetValue("Install Dir") as string ?? sub?.GetValue("InstallDir") as string;
                    if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
                        continue;

                    results.Add(new GameProfile
                    {
                        Name = name.Trim(),
                        Launcher = GameLauncher.Ea,
                        InstallPath = PathSafety.NormalizePath(path),
                        Enabled = true
                    });
                }
            }
            catch { }
        }

        return results;
    }

    private static List<GameProfile> DiscoverUbisoftGames()
    {
        var results = new List<GameProfile>();
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs");
            if (key is null) return results;

            foreach (var subName in key.GetSubKeyNames())
            {
                using var sub = key.OpenSubKey(subName);
                var path = sub?.GetValue("InstallDir") as string;
                if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
                    continue;

                var normalized = PathSafety.NormalizePath(path);
                var folderName = Path.GetFileName(normalized);
                if (string.IsNullOrWhiteSpace(folderName))
                    continue;

                results.Add(new GameProfile
                {
                    Name = folderName,
                    Launcher = GameLauncher.Ubisoft,
                    InstallPath = normalized,
                    Enabled = true
                });
            }
        }
        catch { }

        return results;
    }

    private static List<GameProfile> DiscoverBattleNetGames()
    {
        var results = new List<GameProfile>();
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall");
            if (key is null) return results;

            foreach (var subName in key.GetSubKeyNames())
            {
                using var sub = key.OpenSubKey(subName);
                var publisher = sub?.GetValue("Publisher") as string;
                if (string.IsNullOrWhiteSpace(publisher) ||
                    !publisher.Contains("Blizzard", StringComparison.OrdinalIgnoreCase))
                    continue;

                var name = sub?.GetValue("DisplayName") as string;
                var location = sub?.GetValue("InstallLocation") as string;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(location) || !Directory.Exists(location))
                    continue;

                if (name.Equals("Battle.net", StringComparison.OrdinalIgnoreCase))
                    continue;

                var profile = new GameProfile
                {
                    Name = name.Trim(),
                    Launcher = GameLauncher.BattleNet,
                    InstallPath = PathSafety.NormalizePath(location),
                    Enabled = true
                };

                // World of Warcraft has _retail_ / _classic_ subfolders containing Interface\AddOns and WTF
                if (name.Contains("World of Warcraft", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var flavor in new[] { "_retail_", "_classic_", "_classic_era_" })
                    {
                        var flavorPath = Path.Combine(location, flavor);
                        var addons = Path.Combine(flavorPath, "Interface", "AddOns");
                        var wtf = Path.Combine(flavorPath, "WTF");
                        if (Directory.Exists(addons))
                        {
                            AddTargetIfUnique(profile, new BackupTarget
                            {
                                Category = TargetCategory.Mods,
                                Label = $"AddOns ({flavor.Trim('_')})",
                                Path = PathSafety.NormalizePath(addons),
                                Enabled = true,
                                IsAutoDetected = true
                            });
                        }
                        if (Directory.Exists(wtf))
                        {
                            AddTargetIfUnique(profile, new BackupTarget
                            {
                                Category = TargetCategory.Settings,
                                Label = $"WTF Settings ({flavor.Trim('_')})",
                                Path = PathSafety.NormalizePath(wtf),
                                Enabled = true,
                                IsAutoDetected = true
                            });
                        }
                    }
                }

                results.Add(profile);
            }
        }
        catch { }

        return results;
    }

    private static void ApplyKnownRules(GameProfile game)
    {
        var lower = game.Name.ToLowerInvariant();
        foreach (var rule in KnownGameRules)
        {
            if (!lower.Contains(rule.MatchToken, StringComparison.OrdinalIgnoreCase))
                continue;

            foreach (var (category, label, template, pattern) in rule.Targets)
            {
                var expanded = PathSafety.ExpandPortableTokenPath(template);
                if (Directory.Exists(expanded))
                {
                    AddTargetIfUnique(game, new BackupTarget
                    {
                        Category = category,
                        Label = label,
                        Path = PathSafety.NormalizePath(expanded),
                        FilePattern = pattern,
                        Enabled = true,
                        IsAutoDetected = true
                    });
                }
            }
        }
    }

    private static void DetectInstallFolderTargets(GameProfile game)
    {
        if (string.IsNullOrWhiteSpace(game.InstallPath) || !Directory.Exists(game.InstallPath))
            return;

        foreach (var (subPath, label) in CommonModSubPaths)
        {
            var candidate = Path.Combine(game.InstallPath, subPath);
            if (Directory.Exists(candidate))
            {
                AddTargetIfUnique(game, new BackupTarget
                {
                    Category = TargetCategory.Mods,
                    Label = label,
                    Path = PathSafety.NormalizePath(candidate),
                    Enabled = true,
                    IsAutoDetected = true
                });
            }
        }

        foreach (var (subPath, label) in CommonInstallSavesSubPaths)
        {
            var candidate = Path.Combine(game.InstallPath, subPath);
            if (Directory.Exists(candidate))
            {
                AddTargetIfUnique(game, new BackupTarget
                {
                    Category = TargetCategory.Saves,
                    Label = label,
                    Path = PathSafety.NormalizePath(candidate),
                    Enabled = true,
                    IsAutoDetected = true
                });
            }
        }

        foreach (var (subPath, label) in CommonInstallSettingsSubPaths)
        {
            var candidate = Path.Combine(game.InstallPath, subPath);
            if (Directory.Exists(candidate))
            {
                AddTargetIfUnique(game, new BackupTarget
                {
                    Category = TargetCategory.Settings,
                    Label = label,
                    Path = PathSafety.NormalizePath(candidate),
                    Enabled = true,
                    IsAutoDetected = true
                });
            }
        }

        // Detect ASI / ReShade / RenoDX / Nax-* mods inside bin64 or bin\x64 folders
        foreach (var binSub in new[] { "bin64", @"bin\x64" })
        {
            var binDir = Path.Combine(game.InstallPath, binSub);
            if (!Directory.Exists(binDir))
                continue;

            var reshadeDir = Path.Combine(binDir, "reshade-shaders");
            if (Directory.Exists(reshadeDir))
            {
                AddTargetIfUnique(game, new BackupTarget
                {
                    Category = TargetCategory.Mods,
                    Label = $"ReShade Shaders ({binSub})",
                    Path = PathSafety.NormalizePath(reshadeDir),
                    Enabled = true,
                    IsAutoDetected = true
                });
            }

            try
            {
                var hasAsiOrAddon = Directory.EnumerateFiles(binDir, "*.asi").Any() ||
                                    Directory.EnumerateFiles(binDir, "*.addon64").Any() ||
                                    File.Exists(Path.Combine(binDir, "ReShade.ini"));

                if (hasAsiOrAddon)
                {
                    AddTargetIfUnique(game, new BackupTarget
                    {
                        Category = TargetCategory.Mods,
                        Label = $"ASI / RenoDX Plugins ({binSub})",
                        Path = PathSafety.NormalizePath(binDir),
                        FilePattern = "*.asi;*.addon64;winmm.dll;dxgi.dll;dinput8.dll;version.dll",
                        Enabled = true,
                        IsAutoDetected = true
                    });

                    AddTargetIfUnique(game, new BackupTarget
                    {
                        Category = TargetCategory.Settings,
                        Label = $"Mod & ReShade User Settings ({binSub})",
                        Path = PathSafety.NormalizePath(binDir),
                        FilePattern = "*.ini",
                        Enabled = true,
                        IsAutoDetected = true
                    });
                }

                foreach (var modAssetDir in Directory.GetDirectories(binDir, "Nax*"))
                {
                    AddTargetIfUnique(game, new BackupTarget
                    {
                        Category = TargetCategory.Mods,
                        Label = Path.GetFileName(modAssetDir),
                        Path = PathSafety.NormalizePath(modAssetDir),
                        Enabled = true,
                        IsAutoDetected = true
                    });
                }
            }
            catch { }
        }

        // Detect Unreal Engine project-named ~mods folders AND matching %LOCALAPPDATA%\<ProjectName>\Saved folders
        try
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach (var subDir in Directory.GetDirectories(game.InstallPath))
            {
                var paksDir = Path.Combine(subDir, "Content", "Paks");
                if (!Directory.Exists(paksDir))
                    continue;

                var unrealMods = Path.Combine(paksDir, "~mods");
                if (Directory.Exists(unrealMods))
                {
                    AddTargetIfUnique(game, new BackupTarget
                    {
                        Category = TargetCategory.Mods,
                        Label = "Unreal Pak Mods",
                        Path = PathSafety.NormalizePath(unrealMods),
                        Enabled = true,
                        IsAutoDetected = true
                    });
                }

                var projectName = Path.GetFileName(subDir);
                if (!string.IsNullOrWhiteSpace(projectName) &&
                    !string.Equals(projectName, "Engine", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(localAppData))
                {
                    var projectLocalDir = Path.Combine(localAppData, projectName);
                    var unrealSaves = Path.Combine(projectLocalDir, "Saved", "SaveGames");
                    var unrealConfig = Path.Combine(projectLocalDir, "Saved", "Config");
                    if (Directory.Exists(unrealSaves))
                    {
                        AddTargetIfUnique(game, new BackupTarget
                        {
                            Category = TargetCategory.Saves,
                            Label = "Unreal SaveGames",
                            Path = PathSafety.NormalizePath(unrealSaves),
                            Enabled = true,
                            IsAutoDetected = true
                        });
                    }
                    if (Directory.Exists(unrealConfig))
                    {
                        AddTargetIfUnique(game, new BackupTarget
                        {
                            Category = TargetCategory.Settings,
                            Label = "Unreal Config",
                            Path = PathSafety.NormalizePath(unrealConfig),
                            Enabled = true,
                            IsAutoDetected = true
                        });
                    }
                }
            }
        }
        catch { }
    }

    private static List<(string RootPath, string LabelPrefix)> GetSaveSearchRoots()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var localLow = Path.Combine(userProfile, "AppData", "LocalLow");

        var candidates = new (string Path, string Prefix)[]
        {
            (Path.Combine(userProfile, "Saved Games"), "Saved Games"),
            (Path.Combine(docs, "My Games"), "My Games"),
            (docs, "Documents"),
            (localAppData, "LocalAppData"),
            (appData, "AppData"),
            (localLow, "LocalLow")
        };

        return candidates.Where(c => !string.IsNullOrWhiteSpace(c.Path) && Directory.Exists(c.Path)).ToList();
    }

    private static void DetectHeuristicUserDataTargets(GameProfile game, List<(string RootPath, string LabelPrefix)> searchRoots)
    {
        var normalizedGameName = NormalizeMatchKey(game.Name);
        if (normalizedGameName.Length < 4)
            return;

        // Also build a Roman-numeral-normalized key (e.g. "kingdomcomedeliveranceii" -> "kingdomcomedeliverance2")
        var altGameKey = NormalizeRomanNumerals(game.Name);

        foreach (var (rootPath, prefix) in searchRoots)
        {
            string[] dirs;
            try { dirs = Directory.GetDirectories(rootPath); }
            catch { continue; }

            foreach (var dir in dirs)
            {
                var folderName = Path.GetFileName(dir);
                if (IsIgnoredFolder(folderName))
                    continue;

                if (TryMatchFolderToGame(dir, folderName, prefix, game, normalizedGameName, altGameKey))
                    continue;

                // Scan 2nd level for <Studio>\<Game> folders (Unity LocalLow, Owlcat, Obsidian, Egosoft, RenPy, etc.)
                string[] subDirs;
                try { subDirs = Directory.GetDirectories(dir); }
                catch { continue; }

                foreach (var subDir in subDirs)
                {
                    var subName = Path.GetFileName(subDir);
                    if (string.IsNullOrWhiteSpace(subName) || IsIgnoredFolder(subName))
                        continue;

                    TryMatchFolderToGame(subDir, subName, $"{prefix} ({folderName})", game, normalizedGameName, altGameKey);
                }
            }
        }
    }

    private static bool TryMatchFolderToGame(
        string dirPath,
        string folderName,
        string labelPrefix,
        GameProfile game,
        string normalizedGameName,
        string altGameKey)
    {
        var normalizedFolder = NormalizeMatchKey(folderName);
        if (normalizedFolder.Length < 4)
            return false;

        var isMatch = string.Equals(normalizedFolder, normalizedGameName, StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(normalizedFolder, altGameKey, StringComparison.OrdinalIgnoreCase) ||
                      (normalizedFolder.Length >= 8 && normalizedGameName.StartsWith(normalizedFolder, StringComparison.OrdinalIgnoreCase)) ||
                      (normalizedGameName.Length >= 8 && normalizedFolder.StartsWith(normalizedGameName, StringComparison.OrdinalIgnoreCase));

        if (!isMatch)
            return false;

        var normalizedDir = PathSafety.NormalizePath(dirPath);
        if (game.Targets.Any(t => string.IsNullOrWhiteSpace(t.FilePattern) && PathSafety.IsOverlapping(t.Path, normalizedDir)))
            return true;

        // If this is an Owlcat / UnityModManager game folder, split Saves, Mods, and Settings cleanly
        var ummDir = Path.Combine(normalizedDir, "UnityModManager");
        var modsSubDir = Path.Combine(normalizedDir, "Modifications");
        var savedGamesSubDir = Path.Combine(normalizedDir, "Saved Games");
        if (Directory.Exists(ummDir) || Directory.Exists(modsSubDir))
        {
            if (Directory.Exists(savedGamesSubDir))
            {
                AddTargetIfUnique(game, new BackupTarget
                {
                    Category = TargetCategory.Saves,
                    Label = $"{labelPrefix} Saved Games",
                    Path = PathSafety.NormalizePath(savedGamesSubDir),
                    Enabled = true,
                    IsAutoDetected = true
                });
            }
            if (Directory.Exists(ummDir))
            {
                AddTargetIfUnique(game, new BackupTarget
                {
                    Category = TargetCategory.Mods,
                    Label = "UnityModManager Mods",
                    Path = PathSafety.NormalizePath(ummDir),
                    Enabled = true,
                    IsAutoDetected = true
                });
            }
            if (Directory.Exists(modsSubDir))
            {
                AddTargetIfUnique(game, new BackupTarget
                {
                    Category = TargetCategory.Mods,
                    Label = "Modifications",
                    Path = PathSafety.NormalizePath(modsSubDir),
                    Enabled = true,
                    IsAutoDetected = true
                });
            }
            AddTargetIfUnique(game, new BackupTarget
            {
                Category = TargetCategory.Settings,
                Label = $"{labelPrefix} Settings",
                Path = normalizedDir,
                FilePattern = "*.json;*.cfg;*.ini",
                Enabled = true,
                IsAutoDetected = true
            });
            return true;
        }

        // If this is an Unreal Engine folder (<Dir>\Saved\SaveGames or Config), target the specific subfolders cleanly
        var unrealSaves = Path.Combine(normalizedDir, "Saved", "SaveGames");
        var unrealConfig = Path.Combine(normalizedDir, "Saved", "Config");
        if (Directory.Exists(unrealSaves) || Directory.Exists(unrealConfig))
        {
            if (Directory.Exists(unrealSaves))
            {
                AddTargetIfUnique(game, new BackupTarget
                {
                    Category = TargetCategory.Saves,
                    Label = $"{labelPrefix} SaveGames",
                    Path = PathSafety.NormalizePath(unrealSaves),
                    Enabled = true,
                    IsAutoDetected = true
                });
            }
            if (Directory.Exists(unrealConfig))
            {
                AddTargetIfUnique(game, new BackupTarget
                {
                    Category = TargetCategory.Settings,
                    Label = $"{labelPrefix} Config",
                    Path = PathSafety.NormalizePath(unrealConfig),
                    Enabled = true,
                    IsAutoDetected = true
                });
            }
            return true;
        }

        AddTargetIfUnique(game, new BackupTarget
        {
            Category = TargetCategory.Saves,
            Label = $"{labelPrefix} Data",
            Path = normalizedDir,
            Enabled = true,
            IsAutoDetected = true
        });
        return true;
    }

    private static string NormalizeRomanNumerals(string name)
    {
        var replaced = Regex.Replace(name, @"\bIII\b", "3", RegexOptions.IgnoreCase);
        replaced = Regex.Replace(replaced, @"\bII\b", "2", RegexOptions.IgnoreCase);
        replaced = Regex.Replace(replaced, @"\bIV\b", "4", RegexOptions.IgnoreCase);
        return NormalizeMatchKey(replaced);
    }

    private static void DiscoverStandaloneFolders(Dictionary<string, GameProfile> discovered)
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var roots = new (string Root, string Label)[]
        {
            (Path.Combine(userProfile, "Saved Games"), "Saved Games"),
            (Path.Combine(docs, "My Games"), "My Games")
        };

        foreach (var (root, label) in roots)
        {
            if (!Directory.Exists(root))
                continue;

            string[] dirs;
            try { dirs = Directory.GetDirectories(root); }
            catch { continue; }

            foreach (var dir in dirs)
            {
                var folderName = Path.GetFileName(dir);
                if (string.IsNullOrWhiteSpace(folderName) || IsIgnoredFolder(folderName))
                    continue;

                var normalized = NormalizeMatchKey(folderName);
                if (string.IsNullOrWhiteSpace(normalized))
                    continue;

                // Skip if any existing discovered game already covers this folder or a subfolder inside it
                var normalizedDir = PathSafety.NormalizePath(dir);
                if (discovered.Values.Any(g => g.Targets.Any(t => PathSafety.IsOverlapping(t.Path, normalizedDir))))
                    continue;

                if (!discovered.TryGetValue(normalized, out var existing))
                {
                    existing = new GameProfile
                    {
                        Name = folderName,
                        Launcher = GameLauncher.Detected,
                        Enabled = true
                    };
                    discovered[normalized] = existing;
                }

                AddTargetIfUnique(existing, new BackupTarget
                {
                    Category = TargetCategory.Saves,
                    Label = label,
                    Path = normalizedDir,
                    Enabled = true,
                    IsAutoDetected = true
                });
            }
        }
    }

    private static List<GameProfile> MergeWithExisting(List<GameProfile> discovered, IEnumerable<GameProfile>? existingProfiles)
    {
        if (existingProfiles is null)
            return discovered;

        var existingList = existingProfiles.ToList();
        var merged = new List<GameProfile>();
        var usedExistingIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var disc in discovered)
        {
            var match = existingList.FirstOrDefault(e =>
                string.Equals(NormalizeMatchKey(e.Name), NormalizeMatchKey(disc.Name), StringComparison.OrdinalIgnoreCase));

            if (match is null)
            {
                merged.Add(disc);
                continue;
            }

            usedExistingIds.Add(match.Id);
            if (string.IsNullOrWhiteSpace(match.InstallPath) && !string.IsNullOrWhiteSpace(disc.InstallPath))
                match.InstallPath = disc.InstallPath;

            // Add newly discovered targets without overwriting user edits/disable toggles
            foreach (var target in disc.Targets)
                AddTargetIfUnique(match, target);

            // Drop redundant recursive auto-detected parent folders that overlap more specific auto-detected child targets
            // Never prune a target with a FilePattern because patterned targets are non-recursive and only match files in that folder
            match.Targets.RemoveAll(parent =>
                parent.IsAutoDetected &&
                string.IsNullOrWhiteSpace(parent.FilePattern) &&
                match.Targets.Any(child =>
                    !ReferenceEquals(parent, child) &&
                    child.IsAutoDetected &&
                    !string.Equals(PathSafety.NormalizePath(parent.Path), PathSafety.NormalizePath(child.Path), StringComparison.OrdinalIgnoreCase) &&
                    PathSafety.IsSubPathOf(child.Path, parent.Path)));

            merged.Add(match);
        }

        // Preserve all custom profiles; for previously auto-discovered profiles, drop duplicates now superseded by a merged game
        foreach (var existing in existingList)
        {
            if (usedExistingIds.Contains(existing.Id))
                continue;

            if (!existing.IsCustom)
            {
                var duplicateByInstall = !string.IsNullOrWhiteSpace(existing.InstallPath) &&
                    merged.Any(m => !string.IsNullOrWhiteSpace(m.InstallPath) &&
                                    string.Equals(PathSafety.NormalizePath(m.InstallPath), PathSafety.NormalizePath(existing.InstallPath), StringComparison.OrdinalIgnoreCase));

                var duplicateByTargets = existing.Targets.Count > 0 &&
                    existing.Targets.All(et => merged.Any(m => m.Targets.Any(mt =>
                        string.Equals(PathSafety.NormalizePath(mt.Path), PathSafety.NormalizePath(et.Path), StringComparison.OrdinalIgnoreCase))));

                if (duplicateByInstall || duplicateByTargets)
                    continue;
            }

            merged.Add(existing);
        }

        return merged.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void AddTargetIfUnique(GameProfile profile, BackupTarget target)
    {
        var normalized = PathSafety.NormalizePath(target.Path);
        if (profile.Targets.Any(t =>
                string.Equals(PathSafety.NormalizePath(t.Path), normalized, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(t.FilePattern ?? string.Empty, target.FilePattern ?? string.Empty, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        target.Path = normalized;
        profile.Targets.Add(target);
    }

    private static bool IsIgnoredFolder(string folderName)
    {
        return IgnoredFolderNames.Any(i => string.Equals(i, folderName, StringComparison.OrdinalIgnoreCase));
    }

    public static string NormalizeMatchKey(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var chars = text.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray();
        return new string(chars);
    }

    private static string? TryGetRegistryString(RegistryKey root, string subKeyPath, string valueName)
    {
        try
        {
            using var key = root.OpenSubKey(subKeyPath);
            return key?.GetValue(valueName) as string;
        }
        catch
        {
            return null;
        }
    }
}
