using System;
using System.Collections.Generic;
using System.Globalization;
using MathCore;
using Point=StockBakkoCombat.Point;
using Record=System.Collections.Generic.Dictionary<string,object>;

internal sealed partial class TeamArenaWorld
{
    internal const int ArcaneShenanigans=982286593;
    internal sealed class GrandRules
    {
        public int Ability,Projectile,ImageProjectile,Catalyst,Push,BounceDirections;
        public double Cast,Post,Cooldown,Speed,Radius,MapRadius,Range,Offset,RangeBonus,Damage,Energy,Falloff,Duration,Amplify,PushRange,PushTime;
        public static GrandRules Load(Dictionary<int,Record> rows){
            Func<int,string,string> field=(id,key)=>StockBakkoRules.Find(rows,id,"Constants",key);
            Func<int,string,int> link=(id,key)=>int.Parse(field(id,key),CultureInfo.InvariantCulture);
            Func<int,string,double> val=(id,key)=>double.Parse(field(id,key),CultureInfo.InvariantCulture);
            int ability=link((int)ArenaChampion.Zander,"Ability2"),shot=link(ability,"CastObject"),buff=link(shot,"BuffType");
            var offset=field(shot,"SpawnOffset").Split(' ');
            return new GrandRules{Ability=ability,Projectile=shot,ImageProjectile=link(shot,"DuplicateProjectile"),
                Cast=val(ability,"CastTime"),Post=val(ability,"PostCastTime"),Cooldown=val(ability,"Cooldown"),
                Range=val(shot,"Range"),Offset=double.Parse(offset[1],CultureInfo.InvariantCulture),Speed=val(shot,"Speed"),
                Radius=double.Parse(StockBakkoRules.Find(rows,shot,"States","SpellCollisionRadius"),CultureInfo.InvariantCulture),
                MapRadius=double.Parse(StockBakkoRules.Find(rows,shot,"States","MapCollisionRadius"),CultureInfo.InvariantCulture),
                Damage=val(shot,"Damage"),Energy=val(shot,"EnergyGain"),Falloff=val(shot,"DamageReductionPerHit"),
                Catalyst=buff,Duration=val(buff,"Duration"),Amplify=val(buff,"AmplifyFactor"),RangeBonus=val(ArcaneShenanigans,"RangeFactor"),
                Push=link(shot,"KnockbackType"),PushRange=val(shot,"KnockbackRange"),PushTime=val(shot,"KnockbackDuration"),
                BounceDirections=link(ArcaneShenanigans,"BounceDirections")};
        }
    }
    internal sealed class GrandShot
    {
        public int Source,Type;
        public Point Origin,Heading;
        public double Started,Range,Travel;
        public bool Bounce;
        public Vector2? WallContact;
        public readonly List<int> Hits=new List<int>();
    }
    readonly List<GrandShot> grandShots=new List<GrandShot>();
    int[] catalystUntil;
    internal event Action<GrandShot> GrandCreated,GrandTargets;
    internal event Action<GrandShot,StockBakkoDefense.Reflect,double> GrandTurned;
    internal event Action<GrandShot,double> GrandRemoved;

    void ReleaseGrand(int seat,double clock){
        var c=Mirrors[seat];var r=mirrorRules.Grand;
        var origin=Movement.OriginForPeer(seat);
        LaunchGrand(seat,r.Projectile,origin,c.Heading,clock);
        if(c.Prestige.Alive && c.Prestige.CopySlot==2)
            LaunchGrand(seat,r.ImageProjectile,c.Prestige.Position,AimPrestige(seat),clock);
    }
    void LaunchGrand(int seat,int type,Vector2 from,Vector2 aim,double clock){
        var r=mirrorRules.Grand;
        bool bounce=Array.IndexOf(equippedRites[seat],ArcaneShenanigans)>=0;
        var s=new GrandShot{Source=seat,Type=type,Origin=FromNative(from+aim*(float)r.Offset),Heading=FromNative(aim),
            Started=clock,Range=(r.Range-r.Offset)*(bounce?1+r.RangeBonus:1),Bounce=bounce};
        grandShots.Add(s);
        if(GrandCreated!=null)GrandCreated(s);
    }
    void AdvanceGrandShots(int tick,double clock){
        for(int i=grandShots.Count-1;i>=0;i--){
            var shot=grandShots[i];
            if(!AdvanceGrand(shot,tick,clock))continue;
            if(GrandRemoved!=null)GrandRemoved(shot,clock-shot.Started);
            grandShots.RemoveAt(i);
        }
    }
    bool AdvanceGrand(GrandShot s,int tick,double clock){
        var r=mirrorRules.Grand;
        double end=Math.Min(s.Range,(clock-s.Started)*r.Speed),span=end-s.Travel;
        if(span<=0)return false;
        var start=s.Origin+s.Heading*s.Travel;
        Vector2 normal;
        double wall=Movement.ProjectileWallDistance(ToNative(start),ToNative(s.Heading),(float)span,(float)r.MapRadius,out normal);
        var guard=ProbeShields(s.Source,start,s.Heading,span,r.Radius);
        double limit=guard==null?wall:Math.Min(guard.Along,wall);
        var hits=new List<KeyValuePair<double,int>>();
        for(int target=0;target<teams.Length;target++){
            if(teams[target]==teams[s.Source] || !IsAlive(target) || Untargetable(target) || s.Hits.Contains(target))continue;
            double along=StockBakkoDefense.Contact(start,s.Heading,span,r.Radius+Combat[target].Radius,FromNative(Movement.OriginForPeer(target)));
            if(along<limit)hits.Add(new KeyValuePair<double,int>(along,target));
        }
        hits.Sort((a,b)=>a.Key==b.Key?a.Value.CompareTo(b.Value):a.Key.CompareTo(b.Key));
        foreach(var hit in hits){
            int target=hit.Value;
            double fraction=Math.Pow(1-r.Falloff,s.Hits.Count);
            s.Hits.Add(target);
            ApplyHit(s.Source,target,r.Damage*fraction,true,s.Type);
            if(s.Type==r.Projectile)Vitals.GainEnergy(s.Source,(int)Math.Round(r.Energy*fraction));
            if(!IsAlive(target))continue;
            catalystUntil[target]=tick+LeapTicks(r.Duration);
            if(AshkaStatus!=null)AshkaStatus(s.Source,target,r.Catalyst,r.Ability,r.Duration,Movement.OriginForPeer(target));
            AshkaKnockback(s.Source,target,ToNative(s.Heading),r.Push,r.Ability,r.PushRange,r.PushTime);
        }
        if(hits.Count>0 && GrandTargets!=null)GrandTargets(s);
        if(guard!=null && guard.Along<wall){
            if(guard.OnContact!=null)guard.OnContact();
            if(guard.Absorb!=null){guard.Absorb();return true;}
            s.Source=guard.Peer;s.Origin=guard.Start;s.Heading=guard.Heading;s.Hits.Clear();
            if(GrandTurned!=null)GrandTurned(s,guard,clock-s.Started);
        }else if(wall<=span){
            if(!s.Bounce || normal.LengthSquared()<.5f){s.WallContact=ToNative(start+s.Heading*wall);return true;}
            s.Bounce=false;
            double interval=2*Math.PI/r.BounceDirections;
            double angle=Math.Round(Math.Atan2(normal.Y,normal.X)/interval)*interval;
            var n=new Point(Math.Cos(angle),Math.Sin(angle));
            // Retail sends the position reached on this simulation step as the new leg's origin.
            s.Origin=s.Origin+s.Heading*end;
            s.Heading=s.Heading-n*(2*s.Heading.Dot(n));
            if(GrandTurned!=null)GrandTurned(s,null,clock-s.Started);
        }else{
            s.Travel=end;return end>=s.Range;
        }
        s.Travel=0;s.Started=clock;return false;
    }
}
