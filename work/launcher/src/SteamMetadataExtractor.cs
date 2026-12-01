using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace BattleriteArenaLauncher
{
    public static class SteamMetadataExtractor
    {
        static readonly Dictionary<string, string> DefaultRoles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            {"Bakko","Melee"},{"Croak","Melee"},{"Freya","Melee"},{"Jamila","Melee"},{"Raigon","Melee"},
            {"Rook","Melee"},{"Ruh Kaan","Melee"},{"Shifu","Melee"},{"Thorn","Melee"},
            {"Alysia","Ranged"},{"Ashka","Ranged"},{"Destiny","Ranged"},{"Ezmo","Ranged"},{"Iva","Ranged"},
            {"Jade","Ranged"},{"Jumong","Ranged"},{"Shen Rao","Ranged"},{"Taya","Ranged"},{"Varesh","Ranged"},
            {"Blossom","Support"},{"Lucie","Support"},{"Oldur","Support"},{"Pearl","Support"},{"Pestilus","Support"},
            {"Poloma","Support"},{"Sirius","Support"},{"Ulric","Support"},{"Zander","Support"}
        };

        static readonly string[] UpgradeCategories = { "Offense", "Control", "Mobility", "Survival", "Support", "Mixed", "Utility" };

        public static List<ChampionInfo> LoadEnrichedRoster(LauncherConfig config, bool forceRefresh = false)
        {
            var cachePath = Path.Combine(config.CacheDir, "roster-meta-v1.json");
            var rosterPath = FindRosterJson(config);
            var rosterStamp = File.Exists(rosterPath) ? File.GetLastWriteTimeUtc(rosterPath).Ticks.ToString() : "0";

            if (!forceRefresh && File.Exists(cachePath))
            {
                try
                {
                    var cached = JsonUtil.ReadJsonFile<Dictionary<string, object>>(cachePath, () => null);
                    if (cached != null && JsonUtil.GetString(cached, "stamp") == rosterStamp && cached.ContainsKey("champions"))
                    {
                        var list = JsonUtil.Deserialize<List<ChampionInfo>>(JsonUtil.Serialize(cached["champions"]));
                        if (list != null && list.Count >= 28)
                        {
                            AttachLocalPortraits(config, list);
                            return list;
                        }
                    }
                }
                catch { }
            }

            var champions = LoadBaseRoster(rosterPath);
            var gameRoot = ResolveGameDataRoot(config);
            if (!string.IsNullOrEmpty(gameRoot))
            {
                try { EnrichFromLocalGameplay(gameRoot, champions); }
                catch { /* Keep base roster if local Steam metadata fails to decode */ }
            }

            AppendCustomChampions(config, champions);
            AttachLocalPortraits(config, champions);

            try
            {
                JsonUtil.WriteJsonFile(cachePath, new Dictionary<string, object>
                {
                    { "stamp", rosterStamp },
                    { "generatedUtc", DateTime.UtcNow.ToString("o") },
                    { "champions", champions }
                });
            }
            catch { }

            return champions;
        }

        static string FindRosterJson(LauncherConfig config)
        {
            var candidates = new[]
            {
                Path.Combine(config.InstallRoot, "champion-roster.json"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "champion-roster.json"),
                Path.Combine(config.InstallRoot, @"work\arena-native\friend\champion-roster.json")
            };
            foreach (var c in candidates)
            {
                if (File.Exists(c)) return c;
            }
            return candidates[0];
        }

        static string ResolveGameDataRoot(LauncherConfig config)
        {
            if (File.Exists(Path.Combine(config.ClientDir, @"Battlerite\Gameplay.go.bin")) &&
                File.Exists(Path.Combine(config.ClientDir, @"Battlerite_Data\Managed\MergedShared.dll")))
                return config.ClientDir;

            var steam = SteamLocator.FindBattleriteInstall(config.Settings.steamInstallPath);
            if (!string.IsNullOrEmpty(steam) &&
                File.Exists(Path.Combine(steam, @"Battlerite\Gameplay.go.bin")) &&
                File.Exists(Path.Combine(steam, @"Battlerite_Data\Managed\MergedShared.dll")))
                return steam;

            return "";
        }

        static List<ChampionInfo> LoadBaseRoster(string rosterPath)
        {
            var result = new List<ChampionInfo>();
            if (!File.Exists(rosterPath)) return result;

            var root = JsonUtil.DeserializeDict(File.ReadAllText(rosterPath));
            object rawChamps;
            if (!root.TryGetValue("champions", out rawChamps) || rawChamps == null) return result;

            var parsed = JsonUtil.Deserialize<List<ChampionInfo>>(JsonUtil.Serialize(rawChamps));
            if (parsed == null) return result;

            foreach (var c in parsed)
            {
                if (string.IsNullOrWhiteSpace(c.role))
                {
                    string r;
                    c.role = DefaultRoles.TryGetValue(c.name, out r) ? r : "Melee";
                }
                if (c.@default == null) c.@default = new List<string>();
                if (c.battlerites == null) c.battlerites = new List<BattleriteInfo>();
                if (c.abilities == null) c.abilities = new List<AbilityInfo>();
                c.status = "Sim Verified";
                result.Add(c);
            }
            return result;
        }

        static void EnrichFromLocalGameplay(string gameRoot, List<ChampionInfo> champions)
        {
            var mergedPath = Path.Combine(gameRoot, @"Battlerite_Data\Managed\MergedShared.dll");
            var gameplayPath = Path.Combine(gameRoot, @"Battlerite\Gameplay.go.bin");
            var englishPath = Path.Combine(gameRoot, @"Battlerite\Localization\English.ini");
            if (!File.Exists(mergedPath) || !File.Exists(gameplayPath)) return;

            var english = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(englishPath))
            {
                foreach (var line in File.ReadLines(englishPath))
                {
                    if (line.Length > 33 && line[32] == '=')
                        english[line.Substring(0, 32)] = line.Substring(33);
                }
            }

            var asm = Assembly.LoadFrom(mergedPath);
            var codecType = asm.GetType("StunShared.SJSONBinary", true);
            Dictionary<string, object> gp;
            using (var reader = new BinaryReader(File.OpenRead(gameplayPath)))
            {
                gp = (Dictionary<string, object>)codecType.GetMethod("Decode").Invoke(null, new object[] { reader });
            }

            var objectsById = new Dictionary<int, Dictionary<string, object>>();
            var objectsByName = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
            var constsById = new Dictionary<int, Dictionary<string, string>>();

            var list = gp["GameObjects"] as System.Collections.IEnumerable;
            if (list == null) return;
            foreach (var item in list)
            {
                var row = item as Dictionary<string, object>;
                if (row == null) continue;
                int id = Convert.ToInt32(row["Id"]);
                objectsById[id] = row;
                var rowName = Convert.ToString(row["Name"] ?? "");
                if (!string.IsNullOrEmpty(rowName)) objectsByName[rowName] = row;

                var cdict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var consts = row.ContainsKey("Constants") ? row["Constants"] as System.Collections.IEnumerable : null;
                if (consts != null)
                {
                    foreach (var co in consts)
                    {
                        var cd = co as Dictionary<string, object>;
                        if (cd == null) continue;
                        var k = Convert.ToString(cd["Name"] ?? "");
                        var v = Convert.ToString(cd["Value"] ?? "");
                        if (!string.IsNullOrEmpty(k)) cdict[k] = v;
                    }
                }
                constsById[id] = cdict;
            }

            Func<int, string, string> getConst = null;
            getConst = (id, key) =>
            {
                Dictionary<string, string> cd;
                if (constsById.TryGetValue(id, out cd))
                {
                    string v;
                    if (cd.TryGetValue(key, out v)) return v;
                }
                Dictionary<string, object> row;
                if (objectsById.TryGetValue(id, out row) && row.ContainsKey("BaseTypes"))
                {
                    var bases = row["BaseTypes"] as System.Collections.IEnumerable;
                    if (bases != null)
                    {
                        foreach (var b in bases)
                        {
                            var found = getConst(Convert.ToInt32(b), key);
                            if (found != null) return found;
                        }
                    }
                }
                return null;
            };

            Func<string, string> loc = key =>
            {
                if (string.IsNullOrWhiteSpace(key)) return "";
                string val;
                return english.TryGetValue(key.Trim(), out val) ? CleanRichText(val) : "";
            };

            var slotLabels = new[] { "M1", "M2", "Space", "Q", "E", "R", "F" };

            foreach (var champ in champions)
            {
                if (!objectsById.ContainsKey(champ.id)) continue;
                champ.title = loc(getConst(champ.id, "Title"));
                champ.description = loc(getConst(champ.id, "Description"));

                champ.abilities = new List<AbilityInfo>();
                for (int s = 0; s < slotLabels.Length; s++)
                {
                    var abStr = getConst(champ.id, "Ability" + (s + 1));
                    int abId;
                    if (!int.TryParse(abStr, out abId) || abId <= 0 || !objectsById.ContainsKey(abId)) continue;
                    champ.abilities.Add(new AbilityInfo
                    {
                        slot = slotLabels[s],
                        name = loc(getConst(abId, "Name")),
                        description = loc(getConst(abId, "Description"))
                    });
                }

                foreach (var rite in champ.battlerites)
                {
                    Dictionary<string, object> rRow;
                    if (!objectsByName.TryGetValue(rite.type, out rRow)) continue;
                    int rId = Convert.ToInt32(rRow["Id"]);
                    var desc = loc(getConst(rId, "Description"));
                    if (!string.IsNullOrEmpty(desc)) rite.description = desc;

                    var upg = getConst(rId, "UpgradeType");
                    if (!string.IsNullOrEmpty(upg))
                    {
                        var parts = upg.Split(' ');
                        int catIdx;
                        if (parts.Length >= 2 && int.TryParse(parts[parts.Length - 1], out catIdx) && catIdx >= 0 && catIdx < UpgradeCategories.Length)
                            rite.category = UpgradeCategories[catIdx];
                    }
                }
            }
        }

        static string CleanRichText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            // Remove Battlerite localization color/format tokens like {2}, {-}, {fastspeedfactor}
            var s = Regex.Replace(raw, @"\{-?\d*\}", "");
            s = Regex.Replace(s, @"\{([a-zA-Z0-9_]+)\}", "[$1]");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s;
        }

        static void AppendCustomChampions(LauncherConfig config, List<ChampionInfo> champions)
        {
            // Include custom Illaoi if VesperArt/illaoi exists in client or assets
            var illaoiArt = FindIllaoiArtDir(config);
            if (string.IsNullOrEmpty(illaoiArt)) return;
            if (champions.Any(c => string.Equals(c.name, "Illaoi", StringComparison.OrdinalIgnoreCase))) return;

            champions.Add(new ChampionInfo
            {
                name = "Illaoi",
                id = 1937802518,
                folder = "Illaoi",
                role = "Melee",
                title = "The Kraken Priestess (Custom)",
                description = "Custom private-arena bruiser kit with idol slams, spirit tests, and tentacle control. Note: Illaoi custom presentation currently uses Seat 1 (Host) on the legacy path.",
                custom = true,
                status = "Custom Preview",
                @default = new List<string>(),
                battlerites = new List<BattleriteInfo>(),
                abilities = new List<AbilityInfo>
                {
                    new AbilityInfo { slot = "M1", name = "Idol Strike", description = "Heavy melee idol swing." },
                    new AbilityInfo { slot = "M2", name = "Idol's Wake", description = "Directional tentacle slam." },
                    new AbilityInfo { slot = "Space", name = "Breaker Step", description = "Leap forward and slam the idol." },
                    new AbilityInfo { slot = "Q", name = "Deep Brace", description = "Defensive stance / counter." },
                    new AbilityInfo { slot = "E", name = "Spirit Line", description = "Pull an enemy's spirit to test their resolve." },
                    new AbilityInfo { slot = "R", name = "Undertow", description = "Disruptive wave around Illaoi." },
                    new AbilityInfo { slot = "F", name = "Call and Response", description = "Unleash a crushing barrage of tentacle slams." }
                }
            });
        }

        static string FindIllaoiArtDir(LauncherConfig config)
        {
            var candidates = new[]
            {
                Path.Combine(config.ClientDir, @"VesperArt\illaoi"),
                Path.Combine(config.InstallRoot, @"kit\VesperArt\illaoi"),
                Path.Combine(config.InstallRoot, @"assets\Illaoi")
            };
            return candidates.FirstOrDefault(Directory.Exists) ?? "";
        }

        static void AttachLocalPortraits(LauncherConfig config, List<ChampionInfo> champions)
        {
            var portraitsDir = Path.Combine(config.CacheDir, "portraits");
            var illaoiArt = FindIllaoiArtDir(config);
            foreach (var c in champions)
            {
                string png = null;
                if (c.custom && string.Equals(c.name, "Illaoi", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(illaoiArt))
                {
                    var p = Path.Combine(illaoiArt, "portrait.png");
                    if (File.Exists(p)) png = p;
                }
                else if (Directory.Exists(portraitsDir))
                {
                    var p1 = Path.Combine(portraitsDir, c.name + ".png");
                    var p2 = Path.Combine(portraitsDir, c.folder + ".png");
                    if (File.Exists(p1)) png = p1;
                    else if (File.Exists(p2)) png = p2;
                }

                if (!string.IsNullOrEmpty(png))
                {
                    try
                    {
                        c.portraitDataUrl = "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(png));
                    }
                    catch { }
                }
            }
        }
    }
}
