using System.Collections.Generic;
using Record = System.Collections.Generic.Dictionary<string, object>;

internal partial class BuildVesper
{
    const int SpiritLine=1937802521, BreakerStep=1937802522, StoneBrace=1937802523,
              Undertow=1937802524, IdolsWake=1937802525, SoulClaim=1937802526, DeepBrace=1937802527,
              LongReach=1937802528, Riptide=1937802529, Stoneheart=1937802530, Aftershock=1937802531;
    static readonly int[] IllaoiBar={IdolStrike,SpiritLine,BreakerStep,CallAndResponse,StoneBrace,Undertow,IdolsWake};
    static readonly KeyValuePair<int,int>[] IllaoiNetworkTemplates={
        Template(Illaoi,467463015),Template(IdolStrike,23),Template(CallAndResponse,23),
        Template(SpiritLine,23),Template(BreakerStep,23),Template(StoneBrace,23),Template(Undertow,23),
        Template(IdolsWake,23),Template(SoulClaim,23),Template(DeepBrace,23),
        Template(LongReach,1289093466),Template(Riptide,1289093466),Template(Stoneheart,1289093466),Template(Aftershock,1289093466)
    };
    static readonly int[] IllaoiRites={LongReach,Riptide,Stoneheart,Aftershock};

    static void AddIllaoiKit(Dictionary<int,Record> source,Record hero,List<Record> records,Dictionary<string,string> labels)
    {
        var spirit=AbilityCard(source,records,labels,SpiritLine,"Spirit Line",
            "Deal 8 damage and expose a spirit for 4 seconds. Strike it separately to echo 8 damage. Breaking the spirit or leaving its 6-unit tether makes the enemy a Vessel for 3 seconds. Near a wall, the Vessel draws one dodgeable tentacle slam.",
            417414898,"0.3","5","0","Illaoi");
        AbilityCard(source,records,labels,BreakerStep,"Breaker Step",
            "Lunge up to 3.5 units. Hitting an enemy deals 8 and commands a nearby root to slam after 0.5 seconds. A successful command restores up to 6 missing health. During an empowered Wake, the slam lands in 0.4 seconds and Step recovers in 1.5 seconds.",
            2142661479,"0","4","0","Illaoi");
        var brace=AbilityCard(source,records,labels,StoneBrace,"Stone Brace",
            "Brace against the first hit from the front for 0.8 seconds. Absorb up to 12 damage, then counter for 8 after 0.2 seconds if your attacker remains within 3 units.",
            713746381,"0","6","0","Illaoi");
        AbilityCard(source,records,labels,Undertow,"Undertow",
            "Mark the ground up to 5 units away. After 0.5 seconds, deal 6 damage within 1.5 units of the mark and pull the enemy 1.5 units toward it.",
            1390214444,"0","6","25","Illaoi");
        var wake=AbilityCard(source,records,labels,IdolsWake,"Idol's Wake",
            "Slam the inner 2 units after 0.5 seconds, then the outer ring out to 4 after 1.1 seconds. Each wave deals 20 to the body or triggers a separate spirit's echo. The first damaging wave empowers a nearby wall root for 4 seconds and shortens Breaker Step's cooldown.",
            1397275147,"0","0","100","Illaoi");
        SetFrom(wake,source[23],"IsUltimateAbility","True");
        SetFrom(wake,source[23],"IsUltimateFamilyAbility","True");
        AbilityCard(source,records,labels,SoulClaim,"Soul Claim",
            "Deal 12 damage and expose a spirit with a 12-damage echo. Breaking the spirit or leaving its tether makes its owner a Vessel. Shares Spirit Line's cooldown.",
            551273815,"0.366667","6","25","Illaoi");
        AbilityCard(source,records,labels,DeepBrace,"Deep Brace",
            "Brace against a hit from any direction for 0.8 seconds. Absorb up to 20 damage, then counter for 8 after 0.2 seconds if the attacker remains within 3 units. Shares Stone Brace's cooldown.",
            22452765,"0","6","25","Illaoi");
        SetFrom(spirit,source[23],"EXAbility",SoulClaim.ToString());
        SetFrom(brace,source[23],"EXAbility",DeepBrace.ToString());
        RiteCard(source,records,labels,LongReach,"Long Reach","Spirit Line and Soul Claim travel 1 unit farther.",SpiritLine,1,417414898,6,"Illaoi");
        RiteCard(source,records,labels,Riptide,"Riptide","Breaker Step can travel 1 unit farther.",BreakerStep,2,2142661479,6,"Illaoi");
        RiteCard(source,records,labels,Stoneheart,"Stoneheart","Stone Brace and Deep Brace absorb up to 4 additional damage.",StoneBrace,4,713746381,2,"Illaoi");
        RiteCard(source,records,labels,Aftershock,"Aftershock","Undertow's pull radius increases by 0.5 units.",Undertow,5,1390214444,6,"Illaoi");
        Constant(hero,"AllBattlerites")["Value"]=TypeList(IllaoiRites);
        Constant(hero,"DefaultUpgrades")["Value"]=TypeList(LongReach,Stoneheart);
    }
}
