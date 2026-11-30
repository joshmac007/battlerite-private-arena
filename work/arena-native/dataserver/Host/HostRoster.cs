// Sim-mode roster from retail data (DATAHOST_MODE=sim): any of the 28 champions can take a seat, not only the legacy
// host's ArenaChampion enum. Implements the two erased partial hooks of MixedArenaHost:
//   DataArgs  (constructor start): a seat outside the enum is entered as a placeholder enum champion ("Freya") so the legacy
//             constructor runs unchanged; the real champion is remembered.
//   DataSeats (before the opening is generated): the placeholder seats become the real champion everywhere the legacy host
//             keyed state on the champion type: types[], hero wire type, vitals, rites (none), the hero row schema
//             (NativeArenaSchemas rows, merged from the retail NetworkStructure) and the owner AbilityStateSystem kit
//             (ArenaOwnerKits.KitFromDefinitions, the retail-data kit builder the legacy host already uses for Alysia, Lucie,
//             Freya, Poloma, Raigon, Zander and Bakko).
// Cosmetics: ArenaBattleFrames.WardrobeFor writes the placeholder's set into the init user rows. DerivedWardrobe() gives the retail
// default set by name (VictoryPose_<Folder>_00, <Folder>_Standard_Weapon01, Outfit_<Folder>_01); VerifyWardrobe() checks it against
// every hand-entered WardrobeFor row (9/9 equal), and HostAll.ApplyWardrobe puts it into the data seats' user rows.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

internal sealed partial class MixedArenaHost
{
    static readonly Dictionary<string,int> DataChampionIds=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase){
        {"Alysia",613085868},{"Ashka",1},{"Bakko",1422481252},{"Blossom",543520739},{"Croak",1208445212},{"Destiny",870711570},{"Ezmo",1377055301},
        {"Freya",1606711539},{"Iva",842211418},{"Jade",65687534},{"Jamila",1661996559},{"Jumong",39373466},{"Lucie",467463015},{"Oldur",1908945514},
        {"Pearl",44962063},{"Pestilus",1649551456},{"Poloma",1134478706},{"Raigon",1749055646},{"Rook",1318732017},{"Ruh Kaan",550061327},{"RuhKaan",550061327},
        {"Shen Rao",2139904082},{"ShenRao",2139904082},{"Shifu",763360732},{"Sirius",259914044},{"Taya",154382530},{"Thorn",1463164578},{"Ulric",1455985392},
        {"Varesh",369797039},{"Zander",1496688063}};
    // Placeholders: enum champions whose legacy cosmetics are the Alchemist default (ArenaBattleFrames.WardrobeFor), one per data
    // seat and none already in the roster. The legacy room (TeamArenaWorld: match rules, HUD) keeps the placeholder; everything
    // the clients see of the champion (opening roster, hero wire type and row, owner ability table) is the real one.
    static readonly string[] DataPlaceholders={"Zander","Poloma","Sirius","Alysia","Ulric","Lucie"};
    int[] dataSeatTypes,dataPlaceholderTypes;bool dataSwapped;
    int RealType(int seat){return dataSeatTypes!=null && seat<dataSeatTypes.Length && dataSeatTypes[seat]!=0?dataSeatTypes[seat]:types[seat];}
    int[] RealTypes(){return Enumerable.Range(0,n).Select(RealType).ToArray();}
    // First host tick (DataClock), before StartRoom: the legacy room gets the placeholder champions.
    void DataRosterSwap()
    {
        if(dataSeatTypes==null || dataSwapped)return;dataSwapped=true;
        for(int i=0;i<n;i++)if(i<dataSeatTypes.Length && dataSeatTypes[i]!=0)types[i]=dataPlaceholderTypes[i];
    }

    partial void DataArgs(string[] args)
    {
        if(Environment.GetEnvironmentVariable("DATAHOST_MODE")!="sim" || args.Length<7)return;
        var sel=args[6].Split(',');bool any=false;
        dataSeatTypes=new int[sel.Length];dataPlaceholderTypes=new int[sel.Length];
        var used=new HashSet<string>(sel.Select(x=>x.Split('+')[0].Trim()),StringComparer.OrdinalIgnoreCase);
        // Battlerites of every seat go to the sim (resolved from retail data in DataSeats against the champion's AllBattlerites);
        // the legacy room gets none, so any champion's battlerites are accepted.
        dataRiteNames=sel.Select(x=>x.Split('+').Skip(1).Select(r=>r.Trim()).Where(r=>r.Length>0).ToArray()).ToArray();
        for(int i=0;i<sel.Length;i++){
            string name=sel[i].Split('+')[0].Trim();int id;
            sel[i]=name;
            if(Enum.IsDefined(typeof(ArenaChampion),name) || !DataChampionIds.TryGetValue(name,out id))continue;
            var ph=DataPlaceholders.FirstOrDefault(x=>!used.Contains(x));if(ph==null)throw new ArgumentException("No placeholder champion left for "+name);
            used.Add(ph);
            dataSeatTypes[i]=id;dataPlaceholderTypes[i]=(int)Enum.Parse(typeof(ArenaChampion),ph);
            sel[i]=ph;any=true;   // battlerites of a data seat come from the drill session (HostSim)
        }
        args[6]=string.Join(",",sel);
        if(!any)dataSeatTypes=null;
    }

    // ---------------- battlerites (sim mode, every seat) ----------------
    string[][] dataRiteNames;int[][] dataSeatRites;
    int[][] SimRites(){return dataSeatRites??equippedRites;}
    // Names: retail type name (HeatUpgrade), the same without "Upgrade" (Heat) or the English name (Heat, Fire Ward), matched
    // without spaces/case against the champion's AllBattlerites list. At most 5, no duplicates.
    void ResolveRites(string game)
    {
        var cat=DataHost.RetailCatalog.Load(game);
        var english=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        try{
            var ini=Path.Combine(game,@"Battlerite\Localization\English.ini");
            if(File.Exists(ini))foreach(var line in File.ReadLines(ini)){int k=line.IndexOf('=');if(k==32)english[line.Substring(0,32)]=line.Substring(33);}
        }catch{}
        Func<string,string> key=s=>new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        dataSeatRites=new int[n][];
        for(int i=0;i<n;i++){
            var names=dataRiteNames!=null && i<dataRiteNames.Length?dataRiteNames[i]:new string[0];
            dataSeatRites[i]=new int[0];
            heroes[i].EquippedRiteWires=new int[0];
            if(names.Length==0)continue;
            int champ=RealType(i);var ct=cat.Get(champ);
            var all=ct.OwnConsts.FirstOrDefault(c=>c.Name=="AllBattlerites");
            if(all==null)throw new ArgumentException("No battlerite list for champion "+ct.Name);
            var options=DataHost.RetailValue.List(all.Value).TypeIds().Select(id=>cat.Get(id)).Where(t=>t!=null).ToList();
            var picked=new List<int>();
            foreach(var name in names){
                string want=key(name);
                var hit=options.FirstOrDefault(t=>key(t.Name)==want || key(t.Name)==want+"upgrade" ||
                    t.OwnConsts.Any(c=>c.Name=="Name" && english.ContainsKey(c.Value.Trim()) && key(english[c.Value.Trim()])==want));
                if(hit==null)throw new ArgumentException("Unknown battlerite "+name+" for "+ct.Name+". Choose from: "+string.Join(", ",options.Select(t=>t.Name)));
                if(picked.Contains(hit.Id))throw new ArgumentException("Duplicate battlerite "+name+" for "+ct.Name);
                picked.Add(hit.Id);
            }
            if(picked.Count>5)throw new ArgumentException("At most five battlerites per champion.");
            dataSeatRites[i]=picked.ToArray();
            int w;heroes[i].EquippedRiteWires=picked.Where(id=>wire.TryGetValue(id,out w)).Select(id=>wire[id]).ToArray();
            Console.WriteLine("DataHost roster: seat {0} battlerites {1}",i,string.Join(", ",picked.Select(id=>cat.Get(id).Name)));
        }
    }

    partial void DataSeats(string game,string registry)
    {
        if(dataRiteNames!=null)ResolveRites(game);
        if(dataSeatTypes==null)return;
        var seats=Enumerable.Range(0,n).Where(i=>i<dataSeatTypes.Length && dataSeatTypes[i]!=0).ToArray();
        foreach(int i in seats){
            int id=dataSeatTypes[i];
            types[i]=id;
            heroes[i].WireType=wire[id];
            if(dataSeatRites==null)heroes[i].EquippedRiteWires=new int[0];
            vitals[i]=new NativeTrainingFrames.ArenaVitals{Type=id};
            equippedRites[i]=new int[0];
            Console.WriteLine("DataHost roster: seat {0} = {1} (retail data)",i,id);
        }
        var newTypes=seats.Select(i=>dataSeatTypes[i]).Distinct().ToArray();
        // hero row schemas
        var extra=NativeArenaSchemas.Load(registry,newTypes);
        MergeRows(schemas,extra);
        // the legacy writers look rows up by types[seat], which becomes the placeholder at the first tick: alias it to the real row
        var rowsF=typeof(NativeArenaSchemas).GetField("rows",BindingFlags.Instance|BindingFlags.NonPublic);
        var rowsD=(System.Collections.IDictionary)rowsF.GetValue(schemas);
        foreach(int i in seats)rowsD[dataPlaceholderTypes[i]]=rowsD[dataSeatTypes[i]];
        // owner AbilityStateSystem kits from retail data
        var bf=BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
        var kt=typeof(ArenaOwnerKits);
        var kits=(System.Collections.IDictionary)kt.GetField("kits",bf).GetValue(ownerKits);
        object thorn=kits[1463164578];
        var shared=typeof(StunShared.MurMurHash3).Assembly.GetType("StunShared.SJSONBinary");
        Dictionary<string,object> root;
        using(var r=new BinaryReader(File.OpenRead(Path.Combine(game,@"Battlerite\Gameplay.go.bin"))))
            root=(Dictionary<string,object>)shared.GetMethod("Decode").Invoke(null,new object[]{r});
        var objects=((List<object>)root["GameObjects"]).Cast<Dictionary<string,object>>().ToDictionary(x=>Convert.ToInt32(x["Id"]));
        var build=kt.GetMethod("KitFromDefinitions",bf);
        var rowTypes=new List<int>();
        foreach(int id in newTypes){
            var kit=build.Invoke(null,new object[]{objects,thorn,id});
            var kitT=kit.GetType();
            // recast abilities are rows too (the client binds the slot to the recast row while the window is open, HostSim);
            // KitFromDefinitions only walks Ability1..7, their chains and EX (the legacy host added Poloma's/Raigon's by hand)
            {
                var constant=kt.GetMethod("Constant",bf);var fromStock=kt.GetMethod("FromStock",bf);
                var rowsL=(System.Collections.IList)kitT.GetField("Rows",bf).GetValue(kit);
                var have=new HashSet<int>();foreach(var a in rowsL)have.Add((int)a.GetType().GetField("Type",bf).GetValue(a));
                foreach(int ab in have.ToList()){
                    int co;var cos=(string)constant.Invoke(null,new object[]{objects,ab,"CastObject"});
                    if(cos==null || !int.TryParse(cos,out co) || co==0 || !objects.ContainsKey(co))continue;
                    int rc;var rcs=(string)constant.Invoke(null,new object[]{objects,co,"RecastAbility"});
                    if(rcs==null || !int.TryParse(rcs,out rc) || rc==0 || !objects.ContainsKey(rc) || !have.Add(rc))continue;
                    rowsL.Add(fromStock.Invoke(null,new object[]{objects,rc,-1,false,false}));
                }
            }
            if(((System.Collections.ICollection)kitT.GetField("Groups",bf).GetValue(kit)).Count==0)kitT.GetMethod("BuildGroups",bf).Invoke(kit,null);
            kits[id]=kit;
            // After the swap the legacy writers key the owner table by the placeholder. Its Initializer must carry the real table;
            // the legacy room still reports cooldown deadlines of the placeholder's own abilities (dropped in sim mode by
            // HostSim.FilterLegacy), so those rows are appended after the real ones (unbound, no group) instead of throwing.
            foreach(int i in seats){
                if(dataSeatTypes[i]!=id)continue;
                var own=kits[dataPlaceholderTypes[i]];var ownRows=(System.Collections.IList)kitT.GetField("Rows",bf).GetValue(own);
                var merged=Activator.CreateInstance(kitT,true);
                var mRows=(System.Collections.IList)kitT.GetField("Rows",bf).GetValue(merged);
                var kRows=(System.Collections.IList)kitT.GetField("Rows",bf).GetValue(kit);
                var seen=new HashSet<int>();
                foreach(var a in kRows){mRows.Add(a);seen.Add((int)a.GetType().GetField("Type",bf).GetValue(a));}
                foreach(var a in ownRows){int ty=(int)a.GetType().GetField("Type",bf).GetValue(a);if(!seen.Add(ty))continue;
                    var c=a.GetType().GetMethod("Copy",bf).Invoke(a,null);c.GetType().GetField("GroupIndex",bf).SetValue(c,-1);mRows.Add(c);rowTypes.Add(ty);}
                kitT.GetField("Slots",bf).SetValue(merged,((int[])kitT.GetField("Slots",bf).GetValue(kit)).Clone());
                var mg=(System.Collections.IList)kitT.GetField("Groups",bf).GetValue(merged);foreach(var g in (System.Collections.IList)kitT.GetField("Groups",bf).GetValue(kit))mg.Add(g);
                var ms=(HashSet<int>)kitT.GetField("SharedCharges",bf).GetValue(merged);ms.UnionWith((HashSet<int>)kitT.GetField("SharedCharges",bf).GetValue(kit));
                kits[dataPlaceholderTypes[i]]=merged;
            }
            foreach(var a in (System.Collections.IEnumerable)kitT.GetField("Rows",bf).GetValue(kit))rowTypes.Add((int)a.GetType().GetField("Type",bf).GetValue(a));
        }
        var missing=rowTypes.Distinct().Where(t=>!wire.ContainsKey(t)).ToArray();
        if(missing.Length>0)throw new InvalidDataException("Owner hotbar types absent from the private registry: "+string.Join(",",missing));
        var kitSchemas=(NativeArenaSchemas)kt.GetField("schemas",bf).GetValue(ownerKits);
        MergeRows(kitSchemas,NativeArenaSchemas.Load(registry,rowTypes.Distinct().ToArray()));
        Console.WriteLine("DataHost roster: {0} data seat(s), {1} owner kit row types; wardrobe check {2}",seats.Length,rowTypes.Distinct().Count(),VerifyWardrobe(game));
        // Derived default cosmetics for the data seats (HostAll.ApplyWardrobe rewrites their init user rows)
        try{
            var cat=DataHost.RetailCatalog.Load(game);
            foreach(int id in newTypes){
                var d=DerivedWardrobe(cat,id);
                if(d==null || !wire.ContainsKey(d.Item1) || !wire.ContainsKey(d.Item2) || !wire.ContainsKey(d.Item3)){Console.WriteLine("DataHost roster: no derived wardrobe for {0}",id);continue;}
                DataHost.Host.HostAll.Wardrobe[id]=new[]{d.Item1,d.Item2,d.Item3};
                Console.WriteLine("DataHost roster: wardrobe {0} = pose {1}, weapon {2}, outfit {3}",id,d.Item1,d.Item2,d.Item3);
            }
        }catch(Exception ex){Console.WriteLine("DataHost roster: wardrobe failed: "+ex.GetBaseException().Message);}
    }

    static void MergeRows(NativeArenaSchemas into,NativeArenaSchemas from)
    {
        var f=typeof(NativeArenaSchemas).GetField("rows",BindingFlags.Instance|BindingFlags.NonPublic);
        var dst=(System.Collections.IDictionary)f.GetValue(into);var src=(System.Collections.IDictionary)f.GetValue(from);
        foreach(System.Collections.DictionaryEntry e in src)if(!dst.Contains(e.Key))dst[e.Key]=e.Value;
    }

    // Retail default cosmetics by name; null when a part has no type.
    static Tuple<int,int,int> DerivedWardrobe(DataHost.RetailCatalog cat,int champion)
    {
        var t=cat.Types.FirstOrDefault(x=>x.Id==champion);if(t==null)return null;
        string folder=t.Name;
        var pose=cat.Find("VictoryPose_"+folder+"_00");var weapon=cat.Find(folder+"_Standard_Weapon01");var outfit=cat.Find("Outfit_"+folder+"_01");
        return pose==null || weapon==null || outfit==null?null:Tuple.Create(pose.Id,weapon.Id,outfit.Id);
    }
    // Every hand-entered WardrobeFor row (not the Alchemist default) must equal the derived set.
    static string VerifyWardrobe(string game)
    {
        try{
            var cat=DataHost.RetailCatalog.Load(game);
            var wf=typeof(MixedArenaHost).Assembly.GetTypes().Select(t=>t.GetMethod("WardrobeFor",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public)).First(m=>m!=null);
            var fallback=(Tuple<int,int,int>)wf.Invoke(null,new object[]{-1});
            int same=0,hand=0;var bad=new List<string>();
            foreach(var id in DataChampionIds.Values.Distinct()){
                var w=(Tuple<int,int,int>)wf.Invoke(null,new object[]{id});
                if(w.Equals(fallback))continue;hand++;
                var d=DerivedWardrobe(cat,id);if(d!=null && d.Equals(w))same++;else bad.Add(id.ToString());
            }
            return same+"/"+hand+" hand-entered rows equal the derived default"+(bad.Count>0?" (differs: "+string.Join(",",bad)+")":"");
        }catch(Exception ex){return "failed: "+ex.GetBaseException().Message;}
    }
}
