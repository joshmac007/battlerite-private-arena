using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Gameplay;
using Record=System.Collections.Generic.Dictionary<string,object>;

// V410's local AbilityStateSystem has three nested stock state-table lists.
// Every row identifies an actual local registry object type. No action inputs are replayed.
internal sealed class ArenaOwnerKits
{
    const int Thorn=1463164578,Bakko=1422481252,Group=564979068,Slot=896554138,Child=836664685;
    const int AbilitiesInGroup=29087791;
    // Decoded from an owner Thorn baseline; row type / cooldown / group / flags / charges.
    // C=combo, E=EX, D=disabled. Utility rows also appear on other Arena champions.
    static readonly string[] ThornDefinition={
        "924650616/0.1/0/C/0",
        "2085496928/0.1/0/C/0",
        "1939205838/0.1/1/C/0",
        "615128300/0.1/1/C/0",
        "423680046/0.1/1/C/0",
        "1861865761/0.1/0/C/0",
        "503632860/6/2//0",
        "491882699/6/2/E/0",
        "1959850778/8/3//0",
        "2105064273/0/-1//0",
        "97621559/8/3/E/0",
        "1104790984/8/-1//0",
        "967473878/1/-1//0",
        "571225273/10/-1//0",
        "735405928/15/-1//0",
        "1086483653/1/-1//0",
        "1298058293/1/-1//0",
        "1028311787/10/-1//0",
        "1329737337/1/-1//0",
        "965269796/0/4/C/0",
        "1876264193/0/4/C/0",
        "602958072/6/-1//0",
        "1649290346/7/-1//0",
        "591132973/16/-1//0",
        "1393303867/5/-1//0",
        "37637017/0.1/-1//0",
        "530368714/0.2/-1//0",
        "870983357/0.2/-1//0",
        "975130159/15/-1//0",
        "1447341572/1/-1//0",
        "433425556/1/-1//0",
        "836168679/3/-1//0",
        "1935901591/0/-1//0",
        "577791518/0.5/-1//0",
        "620852958/1/-1//0",
        "1729744537/15/-1//0",
        "770881663/6/-1//3",
        "1151396392/15/-1//0",
        "1360928687/10/-1//0",
        "1650642276/3/-1//0",
        "986346145/5/-1//0",
        "1999763350/15/-1//0",
        "137516688/2/-1//0",
        "962772222/0.4/-1//0",
        "2137643535/1/-1//0",
        "1196119986/1/-1//0",
        "1807520664/1/-1//0",
        "571710541/0.5/-1//0",
        "996635858/1/-1//0",
        "1443111587/15/-1//0",
        "141776845/2.5/-1//0",
        "2108381900/5/-1//0",
        "1060000524/15/-1//0",
        "1222222293/0.5/-1//0",
        "688293722/8/-1/D/0",
        "467383770/0.5/-1//0",
    };
    // Private Arena Ashka baseline from v409. The v410 Training baseline
    // independently confirms both Fireball rows and all seventeen bindings.
    static readonly string[] AshkaDefinition={
        "2031258179/0.3/0/C/0",
        "436368160/0.3/0/C/0",
        "5/7/-1//0",
        "47/9/1//0",
        "324128599/0.3/-1//0",
        "457292249/0.3/-1//0",
        "7984539/9/1/E/0",
        "1927513947/0.3/2/C/0",
        "1652116917/0.3/2/C/0",
        "776026463/8/3//0",
        "1149962309/8/3/E/0",
        "64240820/9/-1//0",
        "957908127/9/-1//0",
        "1329737337/1/-1//0",
        "965269796/0/4/C/0",
        "1876264193/0/4/C/0",
        "602958072/6/-1//0",
        "1649290346/7/-1//0",
        "591132973/16/-1//0",
        "1393303867/5/-1//0",
        "37637017/0.1/-1//0",
        "530368714/0.2/-1//0",
        "870983357/0.2/-1//0",
        "975130159/15/-1//0",
        "1447341572/1/-1//0",
        "433425556/1/-1//0",
        "836168679/3/-1//0",
        "1935901591/0/-1//0",
        "577791518/0.5/-1//0",
        "620852958/1/-1//0",
        "1729744537/15/-1//0",
        "770881663/6/-1//3",
        "1151396392/15/-1//0",
        "1360928687/10/-1//0",
        "1650642276/3/-1//0",
        "986346145/5/-1//0",
        "1999763350/15/-1//0",
        "137516688/2/-1//0",
        "962772222/0.4/-1//0",
        "2137643535/1/-1//0",
        "1196119986/1/-1//0",
        "1807520664/1/-1//0",
        "571710541/0.5/-1//0",
        "996635858/1/-1//0",
        "1443111587/15/-1//0",
        "141776845/2.5/-1//0",
        "2108381900/5/-1//0",
        "1060000524/15/-1//0",
        "1222222293/0.5/-1//0",
        "1028311787/10/-1//0",
        "1639501394/20/-1//0",
        "972014570/1/-1//0",
        "316487578/0.3/5/C/0",
        "223624760/0.3/5/C/0",
        "1298058293/1/-1//0",
        "430692619/8/-1/D/0",
        "467383770/0.5/-1//0",
        "1359088453/7/-1//0",
        "1373406035/7/-1//0",
        "1755790702/7/-1//0",
        "1322177529/8/3//0",
    };
    sealed class Ability {
        public int Type,GroupIndex,Charges;
        public double Cooldown;
        public bool Combo,Ex,Disabled;
        public Ability Copy(){return (Ability)MemberwiseClone();}
    }
    sealed class Kit {
        public readonly List<Ability> Rows=new List<Ability>();
        public int[] Slots;
        public readonly List<int[]> Groups=new List<int[]>();
        public readonly HashSet<int> SharedCharges=new HashSet<int>();
        internal void BuildGroups(){
            foreach(var grouped in Rows.Select((a,i)=>new{a,i}).Where(x=>x.a.GroupIndex>=0).GroupBy(x=>x.a.GroupIndex).OrderBy(g=>g.Key)){
                if(grouped.Key!=Groups.Count) throw new InvalidDataException("Noncontiguous ability groups.");
                Groups.Add(grouped.Select(x=>x.i).ToArray());
            }
        }
    }
    static readonly CultureInfo Culture=CultureInfo.InvariantCulture;
    readonly Dictionary<int,Kit> kits=new Dictionary<int,Kit>();
    Kit ragingBakko;
    readonly Dictionary<int,int> wires;
    NativeArenaSchemas schemas;
    ArenaOwnerKits(Dictionary<int,int> wire){wires=wire;}
    static void ReadDefinition(Kit kit,string[] definition){
        foreach(string line in definition){
            var s=line.Split('/');
            kit.Rows.Add(new Ability{Type=int.Parse(s[0]),Cooldown=double.Parse(s[1],Culture),GroupIndex=int.Parse(s[2]),Combo=s[3].Contains("C"),Ex=s[3].Contains("E"),Disabled=s[3].Contains("D"),Charges=int.Parse(s[4])});
        }
    }
    // Sirius owner table observed in v409 (240402-050538, tick 310). The v410 host resolves all row types through its retail registry.
    static Kit SiriusPrivateKit(Kit thorn){
        var kit=new Kit{Slots=new[]{53,3,6,9,4,11,49,-1,50,-1,-1,-1,-1,-1,51,2,8}};
        ReadDefinition(kit,new[]{"359156696/0/0/C/0","1938392359/0/0/C/0","1783636229/0.5/-1/E/0","1142987923/3.1/-1//3","1273702386/12/-1//0","1229815205/12/-1//0","190593303/9/1//0","103950494/9/1//0","1367105445/9/1/E/0","812246817/9/-1//0","822024921/9/-1//0","573257066/15/-1//0"});
        for(int i=18;i<=53;i++){
            var utility=thorn.Rows[i].Copy();
            if(utility.GroupIndex>=0)utility.GroupIndex=2;
            kit.Rows.Add(utility);
        }
        ReadDefinition(kit,new[]{"1028311787/10/-1//0","1720994662/1/-1//0","1298058293/1/-1//0","1896416960/8/-1/D/0","467383770/0.5/-1//0","1764869728/0/-1//0"});
        kit.Groups.Add(new[]{0,1});kit.Groups.Add(new[]{6,8});kit.Groups.Add(new[]{13,14});
        kit.SharedCharges.Add(1);
        return kit;
    }
    // v410 private Arena owner baseline, 261124-060238 tick 294. Slot zero starts on the charged hammer.
    static Kit UlricPrivateKit(Kit thorn){
        var kit=new Kit{Slots=new[]{55,42,2,43,45,50,51,-1,52,-1,-1,-1,-1,-1,53,40,44}};
        ReadDefinition(kit,new[]{"2014529482/0/0/C/0","314427992/0/0/C/0","716090704/7/1//0"});
        for(int i=18;i<=53;i++){
            var utility=thorn.Rows[i].Copy();
            if(utility.GroupIndex>=0)utility.GroupIndex=2;
            kit.Rows.Add(utility);
        }
        ReadDefinition(kit,new[]{
            "1028311787/10/-1//0","1779097781/7/1/E/0","1707581693/7/1//0","1291185906/4/-1//3",
            "1389576316/8/3//0","654589575/8/3/E/0","1007578494/9/-1//0","622538896/0/-1//0",
            "550064645/0.2/4/C/0","771796668/0.2/4/C/0","1665205519/0.2/4/C/0","353791176/15/-1//0",
            "248314929/1/-1//0","1298058293/1/-1//0","1896416960/8/-1/D/0","467383770/0.5/-1//0","850881741/0/-1//0"});
        kit.Groups.AddRange(new[]{new[]{0,1},new[]{2,40},new[]{4,5},new[]{43,44},new[]{47,48,49}});
        kit.SharedCharges.UnionWith(new[]{1,3});
        return kit;
    }
    internal static ArenaOwnerKits Load(string game,Dictionary<int,int> wire) {
        var result=new ArenaOwnerKits(wire);
        var thorn=new Kit { Slots=new[]{0,6,8,11,13,14,15,-1,16,-1,-1,-1,-1,-1,54,7,10} };
        ReadDefinition(thorn,ThornDefinition);
        result.kits.Add(1455985392,UlricPrivateKit(thorn));
        result.kits.Add(259914044,SiriusPrivateKit(thorn));
        var ashka=new Kit { Slots=new[]{0,2,3,9,11,50,51,-1,54,-1,-1,-1,-1,-1,55,6,10} };
        ReadDefinition(ashka,AshkaDefinition);
        ashka.SharedCharges.UnionWith(new[]{1,3});
        // Unbound variants can reference a group without belonging to its member list.
        ashka.Groups.Add(new[]{0,1});
        ashka.Groups.Add(new[]{3,6});
        ashka.Groups.Add(new[]{7,8});
        ashka.Groups.Add(new[]{9,10});
        ashka.Groups.Add(new[]{14,15});
        ashka.Groups.Add(new[]{52,53});
        result.kits.Add(1,ashka);
        thorn.SharedCharges.UnionWith(new[]{2,3});
        var shared=typeof(StunShared.MurMurHash3).Assembly.GetType("StunShared.SJSONBinary");
        Record root;
        using(var r=new BinaryReader(File.OpenRead(Path.Combine(game,@"Battlerite\Gameplay.go.bin"))))
            root=(Record)shared.GetMethod("Decode").Invoke(null,new object[]{r});
        var objects=((List<object>)root["GameObjects"]).Cast<Record>().ToDictionary(r=>Convert.ToInt32(r["Id"]));
        for(int slot=0;slot<7;slot++){
            var th=int.Parse(Constant(objects,Thorn,"Ability"+(slot+1)));
            if(thorn.Rows[thorn.Slots[slot]].Type!=th)throw new InvalidDataException("Thorn ability slot differs from the observed v410 layout.");
        }
        var bakko=KitFromDefinitions(objects,thorn,Bakko);
        result.kits.Add(613085868,KitFromDefinitions(objects,thorn,613085868));
        var lucie=KitFromDefinitions(objects,thorn,467463015);
        var potion=lucie.Rows[lucie.Slots[1]];
        potion.Charges=int.Parse(Constant(objects,potion.Type,"MaxCharges"),Culture);
        result.kits.Add(467463015,lucie);
        result.kits.Add(1606711539,KitFromDefinitions(objects,thorn,1606711539));
        var poloma=KitFromDefinitions(objects,thorn,1134478706);
        int guide=poloma.Rows[poloma.Slots[2]].Type;
        int projectile=int.Parse(Constant(objects,guide,"CastObject"));
        poloma.Rows.Add(FromStock(objects,int.Parse(Constant(objects,projectile,"RecastAbility")),-1,false,false));
        result.kits.Add(1134478706,poloma);
        var raigon=KitFromDefinitions(objects,thorn,1749055646);
        const int overflowingPower=949987667;
        int stance=int.Parse(Constant(objects,overflowingPower,"SlashingWaveBuff"));
        for(int swing=0;swing<2;swing++){
            int ability=int.Parse(Constant(objects,stance,"PrimaryAttack"));
            raigon.Rows.Add(FromStock(objects,ability,-1,false,false));
            if(swing==0){
                int melee=int.Parse(Constant(objects,ability,"CastObject"));
                stance=int.Parse(Constant(objects,melee,"BuffAdded"));
            }
        }
        raigon.Rows.Add(FromStock(objects,int.Parse(Constant(objects,1732729597,"RecastAbility")),-1,false,false));
        result.kits.Add(1749055646,raigon);
        result.kits.Add(1496688063,KitFromDefinitions(objects,thorn,1496688063));
        result.kits.Add(Thorn,thorn); result.kits.Add(Bakko,bakko);
        var raging=result.ragingBakko=new Kit{Slots=(int[])bakko.Slots.Clone()};
        raging.SharedCharges.UnionWith(bakko.SharedCharges);
        raging.Rows.AddRange(bakko.Rows);
        int dashIndex=raging.Slots[4],ragingAbility=int.Parse(Constant(objects,1945460476,"RagingRamAbility"));
        raging.Rows[dashIndex]=FromStock(objects,ragingAbility,bakko.Rows[dashIndex].GroupIndex,false,false);
        var allKits=result.kits.Values.Concat(new[]{raging}).ToArray();
        foreach(var kit in allKits) if(kit.Groups.Count==0)kit.BuildGroups();
        int[] required=allKits.SelectMany(k=>k.Rows.Select(a=>a.Type)).Concat(new[]{Child,Group,Slot}).Distinct().ToArray();
        if(required.Any(id=>!wire.ContainsKey(id)))throw new InvalidDataException("An owner hotbar type is absent from the private registry.");
        result.schemas=NativeArenaSchemas.Load(Path.Combine(game,@"Battlerite\NetworkStructure.bin"),required);
        return result;
    }
    static Kit KitFromDefinitions(Dictionary<int,Record> objects,Kit thorn,int champion){
        var kit=new Kit{Slots=Enumerable.Repeat(-1,17).ToArray()};
        var primary=new int[7];
        for(int slot=0;slot<7;slot++) {
            primary[slot]=int.Parse(Constant(objects,champion,"Ability"+(slot+1)));

        }
        int group=0,exSlot=15;
        for(int index=0;index<primary.Length;index++) {
            int id=primary[index], next=int.Parse(Constant(objects,id,"AbilityNext")),ex=int.Parse(Constant(objects,id,"EXAbility"));
            int grouped=next!=0 || ex!=0?group++:-1;
            kit.Slots[index]=kit.Rows.Count;
            kit.Rows.Add(FromStock(objects,id,grouped,next!=0,false));
            var chain=new HashSet<int>{id};
            while(next!=0 && next!=id){
                if(!chain.Add(next))throw new InvalidDataException("Champion combo loops before returning to the first attack.");
                kit.Rows.Add(FromStock(objects,next,grouped,true,false));
                next=int.Parse(Constant(objects,next,"AbilityNext"));
            }
            if(ex!=0) {
                if(exSlot>16)throw new InvalidDataException("More EX slots than the retail hotbar.");
                kit.Slots[exSlot++]=kit.Rows.Count;
                kit.Rows.Add(FromStock(objects,ex,grouped,false,true));
                kit.SharedCharges.Add(grouped);
            }
        }
        kit.Slots[8]=kit.Rows.Count;
        for(int i=16;i<thorn.Rows.Count;i++) {
            var utility=thorn.Rows[i].Copy();
            if(utility.GroupIndex>=0)utility.GroupIndex=group;
            if(i==54){
                kit.Slots[14]=kit.Rows.Count;
                utility.Type=int.Parse(Constant(objects,champion,"LimitBreakAbility"));
                utility.Cooldown=double.Parse(Constant(objects,utility.Type,"Cooldown"),Culture);
            }
            kit.Rows.Add(utility);
        }
        return kit;
    }
    static Ability FromStock(Dictionary<int,Record> objects,int id,int group,bool combo,bool ex) {
        return new Ability{Type=id,Cooldown=double.Parse(Constant(objects,id,"Cooldown"),Culture),GroupIndex=group,Combo=combo,Ex=ex};
    }
    static string Constant(Dictionary<int,Record> objects,int type,string key){
        var item=objects[type];
        var value=((List<object>)item["Constants"]).Cast<Record>().FirstOrDefault(r=>(string)r["Name"]==key);
        if(value!=null)return (string)value["Value"];
        foreach(var parent in (List<object>)item["BaseTypes"]){
            var found=Constant(objects,Convert.ToInt32(parent),key);if(found!=null)return found;
        }
        return null;
    }
    sealed class Writer {
        readonly List<byte> bytes=new List<byte>();
        public int Position;
        public void Put(int value,int width){
            if(width<1 || width>32 || (width<32 && (value<0 || (value>>width)!=0)))throw new ArgumentOutOfRangeException("value");
            for(int i=0;i<width;i++,Position++){
                if((Position&7)==0)bytes.Add(0);
                if(((value>>i)&1)!=0) bytes[Position>>3]|=(byte)(1<<(Position&7));
            }
        }
        public void Flag(bool bit){Put(bit?1:0,1);}
        public void Count(int value){
            int v=checked(value*2);do {Put((v&127)|(v>=128?128:0),8);v>>=7;}while(v!=0);
        }
        public void Range(int value,int min,int max) {
            if(min==max){Put(value,32);return;}
            if(value<min || value>max)throw new InvalidDataException("Value outside stock field range.");
            int width=0;for(int n=max-min;n!=0;n>>=1)width++;
            Put(value-min,width);
        }
        public ArenaHudEntry Finish(){return new ArenaHudEntry(Position,bytes.ToArray());}
    }
    sealed class RowValues:Dictionary<int,object> {
        public void Set(string key,object value){this[StunShared.MurMurHash3.Hash(key)]=value;}
    }
    void Table(Writer w,int type,RowValues values) {
        var row=schemas[type];w.Put(wires[type],14);
        int start=0;
        foreach(int end in row.Ends) {
            if(start!=0){
                bool changed=values.Keys.Any(k=>row.Slots[k]>=start && row.Slots[k]<end);
                w.Flag(changed);if(!changed){start=end;continue;}
            }
            for(int slot=start;slot<end;slot++){
                var f=row.Descriptors[slot];
                int sync=Convert.ToInt32(NativeArenaSchemas.Field(f,"Gameplay.DataIO.SyncType","#a"));
                if(sync!=1 && sync!=2)continue;
                int key=(int)NativeArenaSchemas.Field(f,"System.Int32","#a");object value;
                bool changed=values.TryGetValue(key,out value);w.Flag(changed);
                if(!changed)continue;
                var field=(GameValue)NativeArenaSchemas.Field(f,"Gameplay.GameValue","#a");
                var min=(GameValue)NativeArenaSchemas.Field(f,"Gameplay.GameValue","#b");
                var max=(GameValue)NativeArenaSchemas.Field(f,"Gameplay.GameValue","#c");
                switch(field.Type){
                    case GameValueType.Bool: w.Flag((bool)value);break;
                    case GameValueType.Int: w.Range((int)value,(int)min,(int)max);break;
                    case GameValueType.Float:
                        int precision=(int)NativeArenaSchemas.Field(f,"System.Int32","#b");
                        int scale=(int)Math.Pow(10,precision);
                        w.Range((int)Math.Round(Convert.ToDouble(value)*scale),(int)Math.Round((float)min*scale),(int)Math.Round((float)max*scale));break;
                    case GameValueType.GameValueList:
                        var items=(int[])value;w.Count(items.Length);foreach(int item in items)w.Range(item,(int)min,(int)max);break;
                    default:throw new InvalidDataException("Unexpected owner ability field "+field.Type);
                }
            }
            start=end;
        }
    }
    Kit OwnerKit(int champion,bool ragingRam){
        if(champion==Bakko && ragingRam)return ragingBakko;
        Kit kit;kits.TryGetValue(champion,out kit);return kit;
    }
    internal int AbilityIndex(int champion,int type,bool ragingRam=false){return OwnerKit(champion,ragingRam).Rows.FindIndex(a=>a.Type==type);}
    internal ArenaHudEntry Initializer(int champion,int childId,int entity,int generation,bool ragingRam=false,int? secondaryAbility=null,int? primaryAbility=null) {
        var kit=OwnerKit(champion,ragingRam);if(kit==null)return null;
        var w=new Writer();
        w.Flag(true);w.Put(childId,10);w.Put(1,8);w.Put(wires[Child],14);
        w.Flag(true);w.Flag(true);w.Flag(true);w.Put(entity,10);w.Put(generation,8);
        int[] charged=kit.Rows.Select((a,i)=>new{a,i}).Where(x=>x.a.Charges>0).Select(x=>x.i).ToArray();
        w.Flag(charged.Length>0);if(charged.Length>0){w.Count(charged.Length);foreach(int i in charged)w.Put(i,32);}
        w.Flag(true);w.Count(kit.Groups.Count);
        for(int g=0;g<kit.Groups.Count;g++){
            var group=kit.Groups[g];var values=new RowValues();values[AbilitiesInGroup]=group;
            double cooldown=kit.Rows[group[0]].Cooldown;if(cooldown!=0)values.Set("Cooldown",cooldown);
            values.Set("ShareCooldown",true);if(kit.SharedCharges.Contains(g))values.Set("ShareCharges",true);
            w.Flag(true);Table(w,Group,values);
        }
        w.Flag(true);w.Count(kit.Rows.Count);
        for(int i=0;i<kit.Rows.Count;i++){
            var a=kit.Rows[i];var values=new RowValues();
            if(i!=0)values.Set("AbilityIndex",i);if(a.GroupIndex>=0)values.Set("AbilityGroupIndex",a.GroupIndex);
            if(a.Cooldown!=0)values.Set("Cooldown",a.Cooldown);
            if(a.Combo)values.Set("IsComboAbility",true);if(a.Ex)values.Set("IsEXAbility",true);
            if(a.Disabled)values.Set("IsDisabled",true);
            if(a.Charges>0){values.Set("Charges",a.Charges);values.Set("MaxCharges",a.Charges);}
            w.Flag(true);Table(w,a.Type,values);
        }
        w.Flag(true);w.Flag(true);w.Count(kit.Slots.Length);
        for(int i=0;i<kit.Slots.Length;i++){
            int? selection=i==0?primaryAbility:i==1?secondaryAbility:null;
            int slot=selection.HasValue?AbilityIndex(champion,selection.Value):kit.Slots[i];
            if(selection.HasValue && slot<0)throw new InvalidDataException("Missing selected ability row.");
            var values=new RowValues();if(slot!=0)values.Set("SlotId",slot);
            if(i>=10 && i<=13)values.Set("Disabled",true);
            w.Flag(true);Table(w,Slot,values);
        }
        w.Flag(true);return w.Finish();
    }
    // A changed row keeps the same stock type; an unchanged row uses one bit.
    // Group deadlines are mirrored to the base and EX rows sharing that group.
    internal ArenaHudEntry Cooldowns(int champion,int childId,IDictionary<int,double> deadlines,bool ragingRam=false,int? primaryIndex=null,int changedSlot=0,int? parryIndex=null,int? secondaryCharges=null,int? spaceIndex=null){
        var kit=OwnerKit(champion,ragingRam);if(kit==null || deadlines==null || deadlines.Count==0 && !primaryIndex.HasValue && !parryIndex.HasValue && !secondaryCharges.HasValue && !spaceIndex.HasValue)return null;
        var groups=new Dictionary<int,double>();var abilities=new Dictionary<int,double>();
        foreach(var pair in deadlines) {
            int index=AbilityIndex(champion,pair.Key,ragingRam);if(index<0)throw new ArgumentException("Unknown ability.");
            var a=kit.Rows[index];
            double end=Math.Max(0,Math.Min(3600,pair.Value));
            if(a.GroupIndex>=0) {
                groups[a.GroupIndex]=end;
                if(champion!=1 || a.GroupIndex!=0)foreach(int member in kit.Groups[a.GroupIndex])abilities[member]=end;
            } else abilities[index]=end;
        }
        var w=new Writer();w.Flag(false);w.Put(childId,10);w.Flag(true);w.Flag(true);w.Flag(false);w.Flag(false);
        w.Flag(groups.Count>0);if(groups.Count>0) WriteDeadlines(w,kit.Groups.Count,i=>Group,groups);
        bool updateAbilities=abilities.Count>0 || secondaryCharges.HasValue;
        w.Flag(updateAbilities);
        if(updateAbilities)WriteDeadlines(w,kit.Rows.Count,i=>kit.Rows[i].Type,abilities,kit.Slots[1],secondaryCharges);
        bool slots=primaryIndex.HasValue || parryIndex.HasValue || spaceIndex.HasValue;
        w.Flag(slots);
        if(slots){
            if(primaryIndex<0 || primaryIndex>=kit.Rows.Count || parryIndex<0 || parryIndex>=kit.Rows.Count || spaceIndex<0 || spaceIndex>=kit.Rows.Count)throw new ArgumentOutOfRangeException("slot index");
            w.Flag(true);w.Count(kit.Slots.Length);
            for(int i=0;i<kit.Slots.Length;i++){
                int? index=i==3 && parryIndex.HasValue?parryIndex:i==2 && spaceIndex.HasValue?spaceIndex:i==changedSlot?primaryIndex:null;
                w.Flag(index.HasValue);
                if(index.HasValue){var values=new RowValues();values.Set("SlotId",index.Value);Table(w,Slot,values);}
            }
        }
        w.Flag(false);return w.Finish();
    }
    void WriteDeadlines(Writer w,int count,Func<int,int> type,Dictionary<int,double> deadlines,int chargeRow=-1,int? charges=null){
        w.Count(count);
        for(int i=0;i<count;i++){
            double deadline;bool timed=deadlines.TryGetValue(i,out deadline),charged=i==chargeRow && charges.HasValue;
            w.Flag(timed || charged);
            if(!timed && !charged)continue;
            var values=new RowValues();
            if(timed)values.Set("CooldownEndTime",deadline);
            if(charged)values.Set("Charges",charges.Value);
            Table(w,type(i),values);
        }
    }
}
