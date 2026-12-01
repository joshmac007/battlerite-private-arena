// Champion + battlerite list for the friend launcher (SimArena.ps1): every one of the 28 champions with its retail
// AllBattlerites list (English name, retail type name, ability slot) and its DefaultUpgrades loadout.
// FriendRoster.exe <game root> <out.json>
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DataHost.Host
{
    static class FriendRoster
    {
        static readonly string[] Names={"Alysia","Ashka","Bakko","Blossom","Croak","Destiny","Ezmo","Freya","Iva","Jade","Jamila","Jumong","Lucie","Oldur",
            "Pearl","Pestilus","Poloma","Raigon","Rook","Ruh Kaan","Shen Rao","Shifu","Sirius","Taya","Thorn","Ulric","Varesh","Zander"};
        static readonly Dictionary<string,string> Roles=new Dictionary<string,string>{
            {"Bakko","Melee"},{"Croak","Melee"},{"Freya","Melee"},{"Jamila","Melee"},{"Raigon","Melee"},{"Rook","Melee"},{"Ruh Kaan","Melee"},{"Shifu","Melee"},{"Thorn","Melee"},
            {"Alysia","Ranged"},{"Ashka","Ranged"},{"Destiny","Ranged"},{"Ezmo","Ranged"},{"Iva","Ranged"},{"Jade","Ranged"},{"Jumong","Ranged"},{"Shen Rao","Ranged"},{"Taya","Ranged"},{"Varesh","Ranged"},
            {"Blossom","Support"},{"Lucie","Support"},{"Oldur","Support"},{"Pearl","Support"},{"Pestilus","Support"},{"Poloma","Support"},{"Sirius","Support"},{"Ulric","Support"},{"Zander","Support"}
        };
        static readonly string[] Slots={"M1","M2","Space","Q","E","R","F","Passive"};
        static int Main(string[] args){RetailBoot.Install();return Run(args);}
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Run(string[] args)
        {
            var cat=RetailCatalog.Load(args[0]);
            var english=new Dictionary<string,string>();
            foreach(var line in File.ReadLines(Path.Combine(args[0],@"Battlerite\Localization\English.ini"))){int k=line.IndexOf('=');if(k==32)english[line.Substring(0,32)]=line.Substring(33);}
            Func<RetailType,string> label=t=>{var c=t.OwnConsts.FirstOrDefault(x=>x.Name=="Name");string v;return c!=null && english.TryGetValue(c.Value.Trim(),out v)?v:t.Name;};
            var sb=new StringBuilder("{\n  \"champions\": [\n");
            int count=0;
            foreach(var name in Names){
                var ct=cat.Types.First(t=>t.IsCharacterPath && t.Path.Count(ch=>ch=='\\')==1 && t.OwnConsts.Any(c=>c.Name=="AllBattlerites") && label(t)==name);
                var all=RetailValue.List(ct.OwnConsts.First(c=>c.Name=="AllBattlerites").Value).TypeIds().Select(id=>cat.Get(id)).ToList();
                var defc=ct.OwnConsts.FirstOrDefault(c=>c.Name=="DefaultUpgrades");
                var def=defc==null?new int[0]:RetailValue.List(defc.Value).TypeIds();
                string role=Roles.ContainsKey(name)?Roles[name]:"Melee";
                sb.Append(count++>0?",\n":"").Append("    {\"name\": \""+name+"\", \"id\": "+ct.Id+", \"folder\": \""+ct.Name+"\", \"role\": \""+role+"\", \"default\": ["+string.Join(", ",def.Where(d=>all.Any(t=>t.Id==d)).Select(d=>"\""+cat.Get(d).Name+"\""))+"],\n      \"battlerites\": [");
                sb.Append(string.Join(", ",all.Select(t=>{int slot=999;try{slot=t.Enum("UpgradeAbilitySlot").Value;}catch{}
                    return "{\"name\": \""+label(t).Replace("\"","'")+"\", \"type\": \""+t.Name+"\", \"slot\": \""+(slot>=0 && slot<Slots.Length?Slots[slot]:"Passive")+"\"}";})));
                sb.Append("]}");
            }
            sb.Append("\n  ]\n}\n");
            File.WriteAllText(args[1],sb.ToString(),new UTF8Encoding(false));
            Console.Error.WriteLine("wrote "+count+" champions to "+args[1]);
            return 0;
        }
    }
}
