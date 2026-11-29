using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Gameplay.GameObjects;
using UnityEngine;

public static class RosterCheck
{
    public static void Inspect(IGameplayData data)
    {
        var args=Environment.GetCommandLineArgs();
        bool sample=Array.IndexOf(args,"-sampleVesperRoster")>=0;
        if (!sample && Array.IndexOf(args, "-checkLocalRoster") < 0) return;
        var lines = new List<string>();
        try
        {
            lines.Add("roster_size=" + data.GetPlayableChampions().Count);
            foreach (int id in new[] {467463015, 1937802501, 1937802518})
            {
                var hero = new GameObjectTypeId(id);
                lines.Add(id + ".in_roster=" + data.GetPlayableChampions().Contains(hero));
                if (!data.GetPlayableChampions().Contains(hero)) continue;
                lines.Add(id + ".name=" + data.GetTypeName(hero));
                var primary = data.GetData<GameObjectTypeId>(hero, "Ability1");
                lines.Add(id + ".primary=" + primary.Id);
                if(id==1937802518) {
                    bool full=data.GetData<GameObjectTypeId>(hero,"Ability2").Id!=0;
                    int[] bar=full ? new[]{1937802519,1937802521,1937802522,1937802520,1937802523,1937802524,1937802525}
                                   : new[]{1937802519,0,0,1937802520,0,0,0};
                    if(full) {
                        int[] owners={1937802521,1937802523,1937802528,1937802529,1937802530,1937802531};
                        int[] targets={1937802526,1937802527,1937802521,1937802522,1937802523,1937802524};
                        for(int k=0;k<owners.Length;k++) {
                            string key=k<2 ? "EXAbility" : "AbilityType";
                            int target=data.GetData<GameObjectTypeId>(new GameObjectTypeId(owners[k]),key).Id;
                            if(target!=targets[k]) throw new InvalidDataException("Illaoi card mapping "+owners[k]);
                            lines.Add(owners[k]+"."+key+"="+target);
                        }
                    }
                    for(int slot=1;slot<=7;slot++) {
                        var actual=data.GetData<GameObjectTypeId>(hero,"Ability"+slot);
                        int expected=bar[slot-1];
                        if(actual.Id!=expected) throw new InvalidDataException("Illaoi ability slot "+slot+" resolved to "+actual.Id);
                        lines.Add(id+".slot"+slot+"="+actual.Id);
                    }
                } else {
                    var projectile = data.GetData<GameObjectTypeId>(primary, "CastObject");
                    lines.Add(id + ".projectile=" + projectile.Id);
                    foreach (string field in new[] {"Damage", "Range", "Speed"})
                        lines.Add(id + "." + field + "=" + data.GetData<float>(projectile, field).ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                ChampionAbilityData abilities;
                bool found = data.TryGetChampionAbilityData(hero, out abilities);
                lines.Add(id + ".ability_list=" + found);
                if (found) lines.Add(id + ".ui_ability_count=" + abilities.Abilities.Count);
                if (id == 1937802501) InspectMovement(data,hero,lines);
            }
        }
        catch (Exception ex) { lines.Add("error=" + ex); }
        int dest=Array.IndexOf(args,"-wireResultDir");
        var folder=sample && dest>=0 ? args[dest+1] : Path.Combine(Application.dataPath,"..");
        File.WriteAllLines(Path.Combine(folder,"roster-result.txt"), lines.ToArray());
        if(!sample) Application.Quit();
    }

    private static void InspectMovement(IGameplayData data, GameObjectTypeId hero, List<string> lines)
    {
        int[] expected={1937802502,1937802509,1937802504,1937802510,1937802511,1937802512,1937802513};
        for(int i=0;i<expected.Length;i++) {
            string slot="Ability"+(i+1);
            var ability=data.GetData<GameObjectTypeId>(hero,slot);
            if(ability.Id!=expected[i]) throw new InvalidDataException("Collection slot "+slot+" resolved to "+ability.Id);
            lines.Add(slot+"="+data.GetTypeName(ability)+" id="+ability.Id);
        }
        foreach(var pair in new[]{new[]{1937802509,1937802514},new[]{1937802511,1937802515}}) {
            var ex=data.GetData<GameObjectTypeId>(new GameObjectTypeId(pair[0]),"EXAbility");
            if(ex.Id!=pair[1]) throw new InvalidDataException("EX ability mismatch");
            lines.Add("EX="+data.GetTypeName(ex)+" id="+ex.Id);
        }
        var move = data.GetData<GameObjectTypeId>(hero,"Ability3");
        var travel = data.GetData<GameObjectTypeId>(move,"CastObject");
        var after = data.GetData<GameObjectTypeId>(travel,"UpgradeUTurn");
        var quick = data.GetData<GameObjectTypeId>(travel,"UpgradeRocketBoosters");
        var back = data.GetData<GameObjectTypeId>(after,"UTurnRecastAbility");
        lines.Add("movement=" + data.GetTypeName(move) + " range=" + data.GetData<float>(travel,"MaxRange") +
                  " cooldown=" + data.GetData<float>(move,"Cooldown"));
        lines.Add("return=" + data.GetTypeName(back) + " window=" + data.GetData<float>(after,"UTurnRecastAbilityDuration") +
                  " cast=" + data.GetData<GameObjectTypeId>(back,"CastObject").Id);
        lines.Add("rites=" + data.GetTypeName(after) + "," + data.GetTypeName(quick) + " haste=" +
                  data.GetData<float>(quick,"RocketBoostersFactor") + " duration=" + data.GetData<float>(quick,"RocketBoostersDuration"));
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "-checkPrivateRegistry") < 0) return;
        var flags=BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        object inner=data.GetGameData();
        object net=inner.GetType().GetProperty("NetworkStructure",flags).GetValue(inner,null);
        var index=net.GetType().GetMethod("#iOb",flags);
        var typeAt=net.GetType().GetMethod("#gOb",flags);
        int last=1937802517;
        var illaoi=new GameObjectTypeId(1937802518);
        if(data.GetPlayableChampions().Contains(illaoi)) last=data.GetData<GameObjectTypeId>(illaoi,"Ability2").Id!=0 ? 1937802531 : 1937802520;
        for(int i=1937802501;i<=last;i++)
        {
            int slot=(int)index.Invoke(net,new object[]{new GameObjectTypeId(i)});
            var decoded=(GameObjectTypeId)typeAt.Invoke(net,new object[]{slot});
            lines.Add("network=" + i + " index=" + slot + " decoded=" + decoded.Id);
            if (decoded.Id != i) throw new InvalidDataException("Network type index mismatch.");
        }
    }
}
