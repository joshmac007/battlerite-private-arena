using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Record = System.Collections.Generic.Dictionary<string, object>;

internal partial class BuildVesper
{
    const int Champion = 1937802501, Ability = 1937802502, Projectile = 1937802503;
    const string ChampionName = "8ba95636f3ef48b8976c408ab6f68d44";
    const string ChampionText = "6dea66c2c2ae40b4bf57f75d8f3094ca";
    const string ChampionTitle = "bc039a60d40247898fd4969c50ec8b7b";
    const string AbilityName = "dcb5508a717a4c0286fa44199a1ceac7";
    const string AbilityText = "1d66e1bd0f73456badb7a37e4a3d2957";
    static MethodInfo decode, encode;

    static Record Read(Stream stream)
    {
        using (var reader = new BinaryReader(stream))
            return (Record)decode.Invoke(null, new object[] {reader});
    }

    static byte[] Write(Record record)
    {
        using (var buffer = new MemoryStream())
        using (var writer = new BinaryWriter(buffer))
        {
            encode.Invoke(null, new object[] {record, writer});
            writer.Flush();
            return buffer.ToArray();
        }
    }

    static Record Copy(Record src, int id, string name, string path)
    {
        var result = Read(new MemoryStream(Write(src)));
        result["Id"] = Convert.ChangeType(id, src["Id"].GetType());
        result["Name"] = name;
        result["Path"] = path;
        return result;
    }

    static Record Constant(Record record, string name)
    {
        return ((List<object>)record["Constants"]).Cast<Record>().Single(v => (string)v["Name"] == name);
    }

    static Dictionary<int, Record> Index(Record data)
    {
        return ((List<object>)data["GameObjects"]).Cast<Record>().ToDictionary(o => Convert.ToInt32(o["Id"]));
    }

    static void Require(bool condition, string why)
    {
        if (!condition) throw new InvalidDataException(why);
    }

    static void VerifyHash(string path, string expected)
    {
        using (var input = File.OpenRead(path))
        using (var sha = SHA256.Create())
            Require(BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "") == expected,
                    "This recipe needs the unmodified files from Steam build 25058153: " + Path.GetFileName(path));
    }

    static void Build(string game,bool includeIllaoi)
    {
        string root = AppDomain.CurrentDomain.BaseDirectory;
        string output = Path.Combine(root, "Vesper native data");
        string managed = Path.Combine(game, @"Battlerite_Data\Managed\MergedShared.dll");
        string gameplay = Path.Combine(game, @"Battlerite\Gameplay.go.bin");
        string english = Path.Combine(game, @"Battlerite\Localization\English.ini");
        string gameDir = Path.GetFullPath(game).TrimEnd('\\') + "\\";
        Require(!Path.GetFullPath(output).StartsWith(gameDir, StringComparison.OrdinalIgnoreCase),
                "Extract this builder outside the game folder.");
        Require(!Directory.Exists(output), "The output folder already exists. Run the builder in a fresh folder.");
        VerifyHash(managed, "598BBB977F66A6CB218BEFC2FFDA7EA689F822882FEF08D0B0A73229ECBD7B84");
        VerifyHash(gameplay, "64D3150BB4F00CFCC8315D50C4870AF68866CE96E9C36AAF3D8FA0CA8C0D4787");
        var codec = Assembly.LoadFrom(managed).GetType("StunShared.SJSONBinary", true);
        decode = codec.GetMethod("Decode");
        encode = codec.GetMethod("Encode");
        var data = Read(File.OpenRead(gameplay));
        var originals = Index(data);
        Require(!new[] {Champion, Ability, Projectile}.Any(originals.ContainsKey), "Object ID already exists.");
        var hero = Copy(originals[467463015], Champion, "Vesper", @"Characters\Vesper");
        var cast = Derive(originals[23], Ability, "ChimeAbility", @"Characters\Vesper\Chime");
        var shot = Derive(originals[25], Projectile, "ChimeProjectile", @"Characters\Vesper\Chime");
        Constant(hero, "Name")["Value"] = ChampionName;
        Constant(hero, "Title")["Value"] = ChampionTitle;
        Constant(hero, "Description")["Value"] = ChampionText;
        Constant(hero, "Ability1")["Value"] = Ability.ToString();
        SetFrom(cast,originals[23],"Name",AbilityName);
        SetFrom(cast,originals[23],"Description",AbilityText);
        SetFrom(cast,originals[23],"CastObject",Projectile.ToString());
        SetFrom(cast,originals[23],"CastTime","0.4");
        SetFrom(cast,originals[23],"Cooldown","0.45");
        SetIcons(cast,originals[417414898]);
        SetFrom(shot,originals[1708536024],"Damage","8");
        SetFrom(shot,originals[1708536024],"Range","8");
        SetFrom(shot,originals[1708536024],"Speed","24");
        var additions = new List<Record> {hero, cast, shot};
        var names = new Dictionary<string,string> {
            {ChampionName, "Vesper"}, {ChampionTitle, "The Bellkeeper"},
            {ChampionText, "Vesper marks enemies with bell strikes and leaves echoes that can return a shot or call her back. Her guards and returning notes keep allies in the fight."},
            {AbilityName, "Chime"}, {AbilityText, "Fire a bolt up to 8 units for 8 damage and one Resonance mark. Up to three marks linger for 9 seconds. Aim at your echo to spend it and fire from there toward your position at release. This shot ignores tuning forks."}
        };
        AddEchoStep(originals, hero, additions, names);
        AddCollectionKit(originals,hero,additions,names);
        if(includeIllaoi) AddIllaoi(originals,additions,names);
        Require(additions.All(o => !originals.ContainsKey(Convert.ToInt32(o["Id"]))), "Object ID already exists.");
        ((List<object>)data["GameObjects"]).AddRange(additions);
        var result = Write(data);
        var roundTrip = Read(new MemoryStream(result));
        var checkedData = Index(roundTrip);
        Require(checkedData.Count == originals.Count + additions.Count &&
                Convert.ToInt32(Constant(checkedData[Champion], "Ability1")["Value"]) == Ability &&
                Convert.ToInt32(Constant(checkedData[Ability], "CastObject")["Value"]) == Projectile &&
                (string)Constant(checkedData[Projectile], "Damage")["Value"] == "8" &&
                (string)Constant(checkedData[Projectile], "Range")["Value"] == "8" &&
                (string)Constant(checkedData[Projectile], "Speed")["Value"] == "24", "Native read-back failed.");
        VerifyCollection(checkedData,names);
        if(includeIllaoi) VerifyIllaoi(checkedData,names);
        ((List<object>)roundTrip["GameObjects"]).RemoveRange(originals.Count, additions.Count);
        Require(Write(roundTrip).SequenceEqual(File.ReadAllBytes(gameplay)), "Stock records changed during serialization.");
        string labels = File.ReadAllText(english);
        foreach (string key in names.Keys)
            Require(labels.IndexOf(key, StringComparison.OrdinalIgnoreCase) == -1, "Localization key already present.");
        string stage = Path.Combine(root, "vesper-build-" + Guid.NewGuid().ToString("N"));
        try
        {
            string locale = Path.Combine(stage, @"Battlerite\Localization");
            Directory.CreateDirectory(locale);
            File.WriteAllBytes(Path.Combine(stage, @"Battlerite\Gameplay.go.bin"), result);
            WriteNetworkStructure(game, stage,includeIllaoi);
            string strings = Path.Combine(locale, "English.ini");
            File.Copy(english, strings);
            File.AppendAllText(strings, "\r\n" + string.Join("\r\n", names.Select(p => p.Key + "=" + p.Value)) + "\r\n", new UTF8Encoding(false));
            Directory.Move(stage, output);
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
        Console.WriteLine("Native codec verified {0} retail records and {1} new records.", originals.Count, additions.Count);
        Console.WriteLine("Vesper {0} -> Chime {1} -> projectile {2}.", Champion, Ability, Projectile);
        if(includeIllaoi) Console.WriteLine("Illaoi {0} has seven ability slots, two EX abilities and four battlerites.",Illaoi);
        Console.WriteLine(output);
    }

    public static int Main(string[] args)
    {
        try
        {
            if (args.Length!=1 && (args.Length!=2 || args[1]!="--vesper-only"))
                throw new ArgumentException("Supply the retail Battlerite folder, optionally followed by --vesper-only.");
            Build(args[0],args.Length==1);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.GetBaseException().Message); return 1; }
    }
}
