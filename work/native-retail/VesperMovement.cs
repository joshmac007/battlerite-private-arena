using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Record = System.Collections.Generic.Dictionary<string, object>;

internal partial class BuildVesper
{
    const int Step = 1937802504, Travel = 1937802505, Recast = 1937802506;
    const int Aftertone = 1937802507, Quickstep = 1937802508;
    const int Undertone=1937802509, Tollgate=1937802510, Hush=1937802511, Canticle=1937802512,
              Knell=1937802513, Discord=1937802514, Sanctuary=1937802515, LongMemory=1937802516, PassingNote=1937802517;
    const int Illaoi=1937802518, IdolStrike=1937802519, CallAndResponse=1937802520;
    static readonly KeyValuePair<int,int>[] NetworkTemplates = {
        Template(Champion,467463015), Template(Ability,23), Template(Projectile,25),
        Template(Step,23), Template(Travel,282682464), Template(Recast,23),
        Template(Aftertone,1289093466), Template(Quickstep,1289093466),
        Template(Undertone,23), Template(Tollgate,23), Template(Hush,23), Template(Canticle,23), Template(Knell,23),
        Template(Discord,23), Template(Sanctuary,23), Template(LongMemory,1289093466), Template(PassingNote,1289093466)
    };

    static KeyValuePair<int,int> Template(int id, int source) { return new KeyValuePair<int,int>(id,source); }

    // Start with only a generic type. The private host resolves Vesper's mechanics.
    static Record Derive(Record source, int id, string name, string path=@"Characters\Vesper\EchoStep")
    {
        var r = Copy(source, id, name, path);
        foreach (var list in r.Values.OfType<List<object>>()) list.Clear();
        ((List<object>)r["BaseTypes"]).Add(source["Id"].ToString());
        return r;
    }

    static void SetIcons(Record dst,Record from)
    {
        foreach(string field in new[]{"Icon","Icon_128"})
            SetFrom(dst,from,field,(string)Constant(from,field)["Value"]);
    }

    static void SetFrom(Record dst, Record source, string field, string value)
    {
        var setting = new Record(Constant(source,field));
        setting["Value"] = value;
        ((List<object>)dst["Constants"]).Add(setting);
    }

    static void Label(Record dst, Record source, string field, string key, string text, Dictionary<string,string> strings)
    {
        SetFrom(dst, source, field, key);
        strings.Add(key, text);
    }

    static void AddEchoStep(Dictionary<int,Record> source, Record hero, List<Record> output, Dictionary<string,string> strings)
    {
        var baseStep = source[2142661479];
        var baseTravel = source[273118230];
        var step = Derive(source[23], Step, "EchoStepAbility");
        var travel = Derive(source[282682464], Travel, "EchoStepTravel");
        var back = Derive(source[23], Recast, "BackbeatAbility");
        var after = Derive(source[1289093466], Aftertone, "AftertoneBattlerite");
        var quick = Derive(source[1289093466], Quickstep, "QuickstepBattlerite");
        SetIcons(step,baseStep);
        SetIcons(back,baseStep);
        SetFrom(step,source[23],"CastTime","0");
        SetFrom(back,source[23],"CastTime","0");
        SetFrom(back,source[23],"Cooldown","0");
        SetFrom(step, baseStep, "CastObject", Travel.ToString());
        SetFrom(step, baseStep, "Cooldown", "3.5");
        SetFrom(step, baseStep, "CastAnimation", (string)Constant(source[1272186046],"CastAnimation")["Value"]);
        SetFrom(travel, baseTravel, "Animation", (string)Constant(source[37720752],"Animation")["Value"]);
        SetFrom(travel, baseTravel, "MaxRange", "5.5");
        SetFrom(travel, baseTravel, "MinRange", "0");
        SetFrom(travel, baseTravel, "Duration", "0.4");
        SetFrom(travel, baseTravel, "MinDuration", "0.15");
        SetFrom(travel, baseTravel, "UpgradeUTurn", Aftertone.ToString());
        SetFrom(travel, baseTravel, "UpgradeRocketBoosters", Quickstep.ToString());
        SetFrom(back, baseStep, "CastObject", Travel.ToString());
        SetFrom(back, baseStep, "CastAnimation", (string)Constant(step,"CastAnimation")["Value"]);
        SetFrom(back, source[1598216234], "FFAOverrideAbilityTypeLevel", Step.ToString());
        SetFrom(after, source[133871048], "AbilityType", Step.ToString());
        SetFrom(after, source[133871048], "UTurnRecastAbility", Recast.ToString());
        SetFrom(after, source[133871048], "UTurnRecastAbilityDuration", "4");
        SetFrom(quick, source[334194286], "AbilityType", Step.ToString());
        SetFrom(quick, source[334194286], "RocketBoostersFactor", "0.25");
        SetFrom(quick, source[334194286], "RocketBoostersDuration", "2.5");
        foreach(string field in new[]{"UpgradeAbilitySlot","UpgradeType","Icon"}) {
            SetFrom(after,source[133871048],field,(string)Constant(source[133871048],field)["Value"]);
            SetFrom(quick,source[334194286],field,(string)Constant(source[334194286],field)["Value"]);
        }
        Label(step,baseStep,"Name","617d4454d50d4247aa633abd0a8bd1fc","Echo Step",strings);
        Label(step,baseStep,"Description","066611e94e1e4a02822b52174234f109","Dash up to 5.5 units toward the cursor. Leave a four-second echo at takeoff. Aim Chime at it to ring it, or use Aftertone to return. Only one echo can remain.",strings);
        Label(back,source[1598216234],"Name","e62c5d0bcdb749be9a1c92e9254a2631","Backbeat",strings);
        Label(back,source[1598216234],"Description","d80bdf01ccd64a158b2ae5883bf69914","Spend your echo to dash back up to 5.5 units. Deal 12 damage and apply one Resonance mark to an enemy crossed. Terrain stops the return.",strings);
        Label(after,source[133871048],"Name","031e2c18ff8c40269a84aafe1d9cbd79","Aftertone",strings);
        Label(after,source[133871048],"Description","9148bf7c653d4cc6b8b5d86ca10b518b","Recast Echo Step within 4 seconds to dash back to your echo. Backbeat deals 12 damage and applies one Resonance mark to an enemy crossed.",strings);
        Label(quick,source[334194286],"Name","b3fffc321c014d14a9bb5a4cf226db2c","Quickstep",strings);
        Label(quick,source[334194286],"Description","e6803987e839401f905a335d60aa5b95","Echo Step grants 25% increased movement speed for 2.5 seconds.",strings);
        Constant(hero,"Ability3")["Value"] = Step.ToString();
        output.AddRange(new[] {step,travel,back,after,quick});
    }

    static string LocaleKey(int id,int field)
    {
        return "ce94af3fc57c49bcb360" + id.ToString("x8") + field.ToString("x4");
    }

    static Record AbilityCard(Dictionary<int,Record> source,List<Record> records,Dictionary<string,string> labels,
        int id,string name,string text,int artwork,string castTime,string cooldown,string cost="0",string champion="Vesper")
    {
        string slug=name.Replace(" ","").Replace("'","");
        Record generic=source[23];
        Record card=Derive(generic,id,slug+"Ability",@"Characters\"+champion+@"\"+slug);
        Label(card,generic,"Name",LocaleKey(id,1),name,labels);
        Label(card,generic,"Description",LocaleKey(id,2),text,labels);
        SetIcons(card,source[artwork]);
        SetFrom(card,generic,"CastTime",castTime);
        SetFrom(card,generic,"Cooldown",cooldown);
        SetFrom(card,generic,"EnergyCost",cost);
        records.Add(card);
        return card;
    }

    static void RiteCard(Dictionary<int,Record> source,List<Record> records,Dictionary<string,string> labels,
        int id,string name,string text,int ability,int slot,int artwork,int category,string champion="Vesper")
    {
        Record generic=source[1289093466];
        Record card=Derive(generic,id,name.Replace(" ","")+"Battlerite",@"Characters\"+champion+@"\Battlerites");
        Label(card,generic,"Name",LocaleKey(id,1),name,labels);
        Label(card,generic,"Description",LocaleKey(id,2),text,labels);
        SetFrom(card,generic,"Icon",(string)Constant(source[artwork],"Icon_128")["Value"]);
        SetFrom(card,generic,"AbilityType",ability.ToString());
        SetFrom(card,generic,"UpgradeAbilitySlot","-57558518 "+slot);
        SetFrom(card,generic,"UpgradeType","-2062554014 "+category);
        records.Add(card);
    }

    static string TypeList(params int[] ids)
    {
        return "GameObjectTypeId|"+ids.Length+"|"+string.Join("|",ids.Select(id=>"GameObjectTypeId|"+id));
    }

    static void AddCollectionKit(Dictionary<int,Record> source,Record hero,List<Record> records,Dictionary<string,string> labels)
    {
        var fork=AbilityCard(source,records,labels,Undertone,"Undertone",
            "Plant a tuning fork up to 5 units away, pointing along your aim. After 0.3 seconds it can turn one of your Chime bolts along its arrow. The bank gives up to 2 extra units of reach and preserves the hit's damage and mark.",
            1672526758,"0.25","5");
        AbilityCard(source,records,labels,Tollgate,"Tollgate",
            "Place two posts 3 units apart within 6 units. After 0.35 seconds, the first enemy to cross between them takes 6 damage and gains one Resonance mark. The armed gate lasts 3 seconds.",
            1390214444,"0","7");
        var guard=AbilityCard(source,records,labels,Hush,"Hush",
            "Guard an ally or yourself for 1.4 seconds. The first direct enemy hit absorbs up to 16 damage and drops a cracked bell for 3 seconds. An injured ally entering it recovers up to 10 of the damage absorbed.",
            713746381,"0.15","8");
        AbilityCard(source,records,labels,Canticle,"Canticle",
            "Send a note up to 7 units, then draw it back. On its outward path it heals each ally for 8. Carry your cracked bell's charge back to the first injured ally the returning note crosses.",
            1272186046,"0.2","6","25");
        var ultimate=AbilityCard(source,records,labels,Knell,"Death Knell",
            "Lock an enemy within 9 units carrying three of your Resonance marks. After three chimes over 0.4 seconds, spend the marks for 36 damage. Breaking line of sight, leaving range or interrupting the cast preserves surviving marks and delays your retry for 2 seconds.",
            295907239,"0.4","0");
        SetFrom(ultimate,source[23],"IsUltimateAbility","True");
        SetFrom(ultimate,source[23],"IsUltimateFamilyAbility","True");
        AbilityCard(source,records,labels,Discord,"Discord",
            "Fire a bolt up to 7 units for 12 damage. Hitting a foe with your Resonance spends one mark and leaves a disc. After 0.6 seconds it pushes enemies within 1.25 units outward by 1.5 units. Shares Undertone's cooldown.",
            551273815,"0.3","6","25");
        AbilityCard(source,records,labels,Sanctuary,"Sanctuary",
            "Guard an ally and their nearest ally within 3 units for 1.4 seconds. The first direct enemy hit on either absorbs up to 20 damage, ends both guards and leaves one healing bell. Shares Hush's cooldown.",
            22452765,"0.15","8","25");
        SetFrom(fork,source[23],"EXAbility",Discord.ToString());
        SetFrom(guard,source[23],"EXAbility",Sanctuary.ToString());
        int[] bar={Ability,Undertone,Step,Tollgate,Hush,Canticle,Knell};
        for(int i=0;i<bar.Length;i++) Constant(hero,"Ability"+(i+1))["Value"]=bar[i].ToString();
        RiteCard(source,records,labels,LongMemory,"Long Memory","Your Resonance marks last 11 seconds instead of 9.",Ability,0,417414898,6);
        RiteCard(source,records,labels,PassingNote,"Passing Note","An ally who receives a charged Canticle return gains 20% movement speed for 1 second.",Canticle,5,1272186046,2);
        Constant(hero,"AllBattlerites")["Value"]=TypeList(Aftertone,Quickstep,LongMemory,PassingNote);
        Constant(hero,"DefaultUpgrades")["Value"]=TypeList(Aftertone,PassingNote);
    }

    static void VerifyCollection(Dictionary<int,Record> data,Dictionary<string,string> labels)
    {
        var bar=new[]{Ability,Undertone,Step,Tollgate,Hush,Canticle,Knell};
        for(int i=0;i<bar.Length;i++)
            Require((string)Constant(data[Champion],"Ability"+(i+1))["Value"]==bar[i].ToString(),"Wrong champion ability slot");
        Require((string)Constant(data[Undertone],"EXAbility")["Value"]==Discord.ToString() &&
            (string)Constant(data[Hush],"EXAbility")["Value"]==Sanctuary.ToString(),"Wrong EX slot");
        Require((string)Constant(data[Champion],"AllBattlerites")["Value"]==TypeList(Aftertone,Quickstep,LongMemory,PassingNote),
            "Wrong champion battlerites");
        foreach(int id in bar.Concat(new[]{Recast,Discord,Sanctuary,Aftertone,Quickstep,LongMemory,PassingNote})) {
            var record=data[id];
            Require(labels.ContainsKey((string)Constant(record,"Name")["Value"]) &&
                labels.ContainsKey((string)Constant(record,"Description")["Value"]),"Missing localized champion card");
            Require(new[]{"23","1289093466"}.Contains(((List<object>)record["BaseTypes"]).Single().ToString()),
                "Ability or battlerite inherited a specific champion's gameplay");
            foreach(var field in new[]{"CreateObjects","Creates","Tooltips"})
                Require(!record.ContainsKey(field) || ((List<object>)record[field]).Count==0,"Unexpected donor data on champion card");
        }
    }

    static void AddIllaoi(Dictionary<int,Record> source,List<Record> records,Dictionary<string,string> labels)
    {
        // Same native component layout as the existing private champion. Each
        // gameplay type owns its own slots, localization, and collection entry.
        var hero=Copy(source[467463015],Illaoi,"Illaoi",@"Characters\Illaoi");
        records.Add(hero);
        string[] fields={"Name","Title","Description"};
        string[] text={"Illaoi","The Kraken Priestess",
            "Illaoi tests her enemies with an idol of Nagakabouros. Tear out a spirit, threaten its owner with a wall tentacle, then land Idol's Wake to chain Breaker Steps through the fight."};
        for(int i=0;i<fields.Length;i++) {
            string key=LocaleKey(Illaoi,i+1);
            Constant(hero,fields[i])["Value"]=key;
            labels.Add(key,text[i]);
        }
        Constant(hero,"CharacterType")["Value"]="0"; // Melee.
        Constant(hero,"MaxHealth")["Value"]="190";
        for(int i=0;i<IllaoiBar.Length;i++) Constant(hero,"Ability"+(i+1))["Value"]=IllaoiBar[i].ToString();
        foreach(string field in new[]{"AllBattlerites","DefaultUpgrades","RecommendedArmoryItems"})
            Constant(hero,field)["Value"]="GameObjectTypeId|0";
        Constant(hero,"LimitBreakAbility")["Value"]="0";
        Constant(hero,"LimitBreakBuff")["Value"]="0";
        AbilityCard(source,records,labels,IdolStrike,"Idol Strike",
            "Swing the idol through a 100-degree arc up to 2.75 units away. The swing deals 10 damage after 0.33 seconds. Strike a loose spirit outside its owner's reach to deal linked damage.",
            340641571,"0.333333","0.5","0","Illaoi");
        AbilityCard(source,records,labels,CallAndResponse,"Call and Response",
            "Aim up to 5.5 units away. The idol strikes along a 1-unit-wide line after 0.4 seconds for 12 damage. A nearby wall tentacle strikes across that line after 1 second for 24 damage in a 1.2-unit-wide lane. This wall tentacle remains for 8 seconds and can answer a damaging Breaker Step.",
            1397275147,"0.4","4","0","Illaoi");
        AddIllaoiKit(source,hero,records,labels);
    }

    static void VerifyIllaoi(Dictionary<int,Record> data,Dictionary<string,string> labels)
    {
        var hero=data[Illaoi];
        Require((string)hero["Name"]=="Illaoi" && labels[(string)Constant(hero,"Name")["Value"]]=="Illaoi",
            "Illaoi champion identity mismatch");
        for(int i=0;i<IllaoiBar.Length;i++)
            Require((string)Constant(hero,"Ability"+(i+1))["Value"]==IllaoiBar[i].ToString(),"Illaoi slot mismatch");
        Require((string)Constant(hero,"AllBattlerites")["Value"]==TypeList(IllaoiRites),"Illaoi rite list mismatch");
        Require((string)Constant(hero,"DefaultUpgrades")["Value"]==TypeList(LongReach,Stoneheart),"Illaoi default rites mismatch");
        Require((string)Constant(data[SpiritLine],"EXAbility")["Value"]==SoulClaim.ToString() &&
            (string)Constant(data[StoneBrace],"EXAbility")["Value"]==DeepBrace.ToString(),"Illaoi EX mismatch");
        foreach(int id in IllaoiBar.Concat(new[]{SoulClaim,DeepBrace}).Concat(IllaoiRites)) {
            var card=data[id];
            Require(((List<object>)card["BaseTypes"]).Single().ToString()==(id>=LongReach ? "1289093466" : "23") &&
                labels.ContainsKey((string)Constant(card,"Name")["Value"]) &&
                labels.ContainsKey((string)Constant(card,"Description")["Value"]),"Invalid Illaoi collection card");
        }
    }

    static void WriteNetworkStructure(string game, string stage,bool includeIllaoi)
    {
        string relative = @"Battlerite\NetworkStructure.bin";
        string original = Path.Combine(game, relative);
        VerifyHash(original,"B900066713BA3C7165C5D3CC2B97236BD6B847C3B6A25A9D856C092F264FDA32");
        byte[] stock = File.ReadAllBytes(original);
        using (var reader = new BinaryReader(new MemoryStream(stock)))
        using (var writer = new BinaryWriter(File.Create(Path.Combine(stage,relative))))
        {
            int version = reader.ReadInt32(), count = reader.ReadInt32();
            Require(version==1, "Unexpected network structure version.");
            var templates=includeIllaoi ? NetworkTemplates.Concat(IllaoiNetworkTemplates).ToArray() : NetworkTemplates;
            var required = new HashSet<int>(templates.Select(p => p.Value));
            var rows = new Dictionary<int,byte[]>();
            var originalIds = new HashSet<int>();
            for (int i=0;i<count;i++)
            {
                int start = (int)reader.BaseStream.Position;
                int bits = reader.ReadInt32();
                int id = reader.ReadInt32();
                int size = (bits + 7)/8;
                Require(originalIds.Add(id) && size >= 4 && start+4+size <= stock.Length, "Invalid stock network record.");
                if (required.Contains(id)) {
                    byte[] row = new byte[4+size];
                    Buffer.BlockCopy(stock,start,row,0,row.Length);
                    rows.Add(id,row);
                }
                reader.BaseStream.Position=start+4+size;
            }
            int tail=(int)reader.BaseStream.Position;
            writer.Write(version);
            writer.Write(count+templates.Length);
            writer.Write(stock,8,tail-8);
            foreach(var pair in templates) {
                Require(originalIds.Add(pair.Key), "Duplicate network type.");
                byte[] row=rows[pair.Value];
                writer.Write(row,0,4);
                writer.Write(pair.Key);
                writer.Write(row,8,row.Length-8);
            }
            writer.Write(stock,tail,stock.Length-tail);
        }
    }
}
