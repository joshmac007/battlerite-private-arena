using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Gameplay;
using MathCore;
using Point=StockBakkoCombat.Point;
using Record=System.Collections.Generic.Dictionary<string,object>;

internal sealed partial class TeamArenaWorld
{
    internal const int StackedDeckRite=1892915222;
    internal sealed class TrickRules
    {
        public int Ability,Left,Right,Single,Extra,ImageLeft,ImageRight,Hearts,DeckBuff,Damage,Healing,SelfHeal,Energy;
        public double Cast,Post,Cooldown,Speed,Range,Offset,Radius,Slow,Fortify,HeartsTime,DeckTime,LeftSlope,RightSlope;
        public static TrickRules Load(Dictionary<int,Record> rows){
            Func<int,string,int> link=(id,k)=>int.Parse(StockBakkoRules.Find(rows,id,"Constants",k),CultureInfo.InvariantCulture);
            Func<int,string,double> value=(id,k)=>double.Parse(StockBakkoRules.Find(rows,id,"Constants",k),CultureInfo.InvariantCulture);
            int ability=link((int)ArenaChampion.Zander,"Ability1"),spawn=link(ability,"CastObject");
            int left=link(spawn,"ProjectileLeft"),right=link(spawn,"ProjectileRight"),hearts=link(left,"BuffType"),deck=link(StackedDeckRite,"BuffType");
            Func<int,double> slope=id=>{
                var guid=StockBakkoRules.Find(rows,id,"Constants","SidePositionCurve");
                var curve=((List<object>)rows[id]["Curves"]).Cast<Record>().Single(c=>(string)c["GUID"]==guid);
                var nodes=((List<object>)curve["Nodes"]).Cast<Record>().ToArray();
                if(nodes.Length!=2 || Convert.ToDouble(nodes[0]["Y"])!=0 || Convert.ToDouble(nodes[1]["Y"])!=0 ||
                   Convert.ToDouble(nodes[0]["OutSlope"])!=Convert.ToDouble(nodes[1]["InSlope"]))throw new InvalidOperationException("Unexpected Trick Shot side curve");
                return Convert.ToDouble(nodes[0]["OutSlope"]);
            };
            return new TrickRules{Ability=ability,Left=left,Right=right,Single=link(spawn,"MirrorImageProjectile"),Extra=link(StackedDeckRite,"ExtraProjectile"),
                ImageLeft=link(StackedDeckRite,"DuplicateProjectileLeft"),ImageRight=link(StackedDeckRite,"DuplicateProjectileRight"),Hearts=hearts,DeckBuff=deck,
                Damage=(int)value(left,"Damage"),Healing=(int)value(left,"Healing"),SelfHeal=(int)value(left,"SelfHealing"),Energy=(int)value(left,"EnergyGain"),
                Cast=value(ability,"CastTime"),Post=value(ability,"PostCastTime"),Cooldown=value(ability,"Cooldown"),Speed=value(left,"Speed"),
                Offset=value(spawn,"SpawnOffset"),Range=value(left,"Range")-value(spawn,"SpawnOffset"),
                Radius=double.Parse(StockBakkoRules.Find(rows,left,"States","Radius"),CultureInfo.InvariantCulture),Slow=value(ability,"MoveSpeedFractionCasting"),
                Fortify=value(hearts,"FortifyFactor"),HeartsTime=value(hearts,"Duration"),DeckTime=value(deck,"Duration"),LeftSlope=slope(left),RightSlope=slope(right)};
        }
    }
    internal sealed class ArenaBolt
    {
        public int Ability;
        public double Speed,Radius;
        public bool CanHitCaster;
        public ImageBody Emitter,ImageTarget;
        public ArenaOrb OrbTarget;
        public int Source,Type;
        public Point Origin,Heading,Position;
        public double Started,Travel,Prior,Range,Slope;
        public int? Target,FiredFrom;
        public Vector2? WallPoint,WallNormal;
        internal DeadTrail BlockedByTrail;
    }
    readonly List<ArenaBolt> bolts=new List<ArenaBolt>();
    int[] heartsUntil;
    Vector2[] previousBoltTargets;
    internal event Action<ArenaBolt> BoltCreated;
    internal event Action<ArenaBolt,double> BoltRemoved;
    internal event Action<ArenaBolt,StockBakkoDefense.Reflect,double> BoltReflected;
    internal event Action BoltsReset;
    void StartCardCast(int seat,int tick,double stepStart,bool grand){
        var c=Mirrors[seat];if(c.CardWinding || c.Winding || c.Flying || tick<(grand?c.GrandReady:c.CardReady) || stepStart+.000001<c.CardPostUntil)return;
        // The first retail casting snapshot already contains this step's elapsed time.
        c.GrandCast=grand;c.CardWinding=true;c.CardStartedAt=stepStart;c.CardCount=(c.CardCount+1)%2048;
        c.ImageCasting=c.HasImage && !grand;
        var p=c.Prestige;
        if(p.Alive && stepStart<p.Expires){
            p.CopySlot=grand?2:1;
            if(MirrorUpdated!=null)MirrorUpdated(seat,mirrorRules.Prestige.Image);
        }
        if(c.ImageCasting && MirrorUpdated!=null)MirrorUpdated(seat,mirrorRules.Image);
    }
    void CancelCard(int seat){
        var c=Mirrors[seat];c.CardWinding=false;
        if(c.Prestige.CopySlot!=0){
            c.Prestige.CopySlot=0;
            if(c.Prestige.Alive && MirrorUpdated!=null)MirrorUpdated(seat,mirrorRules.Prestige.Image);
        }
        if(c.ImageCasting){c.ImageCasting=false;if(c.HasImage && MirrorUpdated!=null)MirrorUpdated(seat,mirrorRules.Image);}
    }
    void AdvanceCardCast(int seat,int tick,double clock){
        var c=Mirrors[seat];var r=mirrorRules.Cards;
        if((c.ImageCasting || c.Prestige.CopySlot!=0) && !c.CardWinding && clock+.000001>=c.CardPostUntil)CancelCard(seat);
        if(!c.CardWinding || clock+.000001<c.CardStartedAt+(c.GrandCast?mirrorRules.Grand.Cast:r.Cast))return;
        if(c.GrandCast){
            c.CardWinding=false;c.CardPostUntil=clock+mirrorRules.Grand.Post;c.GrandReady=tick+LeapTicks(mirrorRules.Grand.Cooldown);
            ReleaseGrand(seat,clock);return;
        }
        c.CardWinding=false;c.CardPostUntil=clock+r.Post;c.CardReady=tick+LeapTicks(r.Cooldown);
        var origin=Movement.OriginForPeer(seat);
        AddCard(seat,r.Left,origin,c.Heading,r.LeftSlope,clock);
        AddCard(seat,r.Right,origin,c.Heading,r.RightSlope,clock);
        bool stacked=c.DeckUntil>clock;
        if(stacked){
            AddCard(seat,r.Extra,origin,c.Heading,0,clock);c.DeckUntil=0;
            if(LeapStatusEnded!=null)LeapStatusEnded(r.DeckBuff,seat);
        }
        if(c.Prestige.Alive && c.Prestige.CopySlot==1){
            Vector2 heading=AimPrestige(seat);
            AddCard(seat,mirrorRules.Prestige.Left,c.Prestige.Position,heading,r.LeftSlope,clock);
            AddCard(seat,mirrorRules.Prestige.Right,c.Prestige.Position,heading,r.RightSlope,clock);
        }
        if(!c.ImageCasting || !c.HasImage)return;
        var aim=origin+c.Heading*c.CursorRange-c.ImagePosition;
        c.ImageHeading=aim.LengthSquared()>.000001f?aim.Normalized:c.Heading;
        if(MirrorUpdated!=null)MirrorUpdated(seat,mirrorRules.Image);
        if(stacked){
            AddCard(seat,r.ImageLeft,c.ImagePosition,c.ImageHeading,r.LeftSlope,clock);
            AddCard(seat,r.ImageRight,c.ImagePosition,c.ImageHeading,r.RightSlope,clock);
        }else AddCard(seat,r.Single,c.ImagePosition,c.ImageHeading,0,clock);
    }
    void AddCard(int seat,int type,Vector2 origin,Vector2 heading,double slope,double clock){
        var p=FromNative(origin+heading*(float)mirrorRules.Cards.Offset);
        var card=new ArenaBolt{Source=seat,Type=type,Origin=p,Position=p,Heading=FromNative(heading),Slope=slope,
            Started=clock,Ability=mirrorRules.Cards.Ability,Speed=mirrorRules.Cards.Speed,Radius=mirrorRules.Cards.Radius,
            Range=mirrorRules.Cards.Range,CanHitCaster=type==mirrorRules.Prestige.Left || type==mirrorRules.Prestige.Right};
        if(card.CanHitCaster)card.Emitter=Mirrors[seat].Prestige.Body;
        bolts.Add(card);if(BoltCreated!=null)BoltCreated(card);
    }
    void AdvanceBolts(int tick,double clock){
        int i=0;
        for(int remaining=bolts.Count;remaining>0;remaining--){
            var card=bolts[i];
            if(!AdvanceBolt(card,tick,clock)){i++;continue;}
            if(BoltRemoved!=null)BoltRemoved(card,(card.Prior+card.Travel)/card.Speed);
            bolts.RemoveAt(i);
        }
    }
    bool AdvanceBolt(ArenaBolt c,int tick,double clock){
        var root=thornRules==null?null:thornRules.RootProjectile(c.Type);
        bool lance=frostRules!=null && c.Type==frostRules.LanceProjectile;
        bool roots=root!=null,frost=lance || frostRules!=null && c.Type==frostRules.Projectile;
        // In retail cast 7477 the expiry step crosses a wall but reports a range miss.
        // Miss payloads carry the full elapsed step, slightly beyond range / speed.
        if((roots || frost && !lance) && (clock-c.Started)*c.Speed>=c.Range){
            c.Travel=(clock-c.Started)*c.Speed;return true;
        }
        // Ice Lance can hit on its last full movement step, including past its nominal range.
        double elapsedDistance=(clock-c.Started)*c.Speed;
        double along=lance?elapsedDistance:Math.Min(c.Range,elapsedDistance);
        if(along<=c.Travel)return false;
        double u=along/c.Range,side=c.Slope*u*(1-u)*(1-2*u);
        // Positive lateral displacement in the native projectile curve is to the right.
        var end=c.Origin+c.Heading*along+new Point(c.Heading.Y,-c.Heading.X)*side;
        var delta=end-c.Position;double length=delta.Length;var dir=delta*(1/length);
        double wall=Combat.Terrain(c.Position,dir,length),nearest=double.PositiveInfinity;int victim=-1;
        bool mace=electricRules!=null && c.Type==electricRules.Mace.Cast.Object;
        bool toxic=potionRules!=null && c.Type==potionRules.Toxic.Projectile;
        var normal=new Vector2();
        double mapRadius=roots?root.MapRadius:lance?frostRules.LanceMapRadius:frost?frostRules.MapCollision:0;
        if(roots || frost)wall=Movement.ProjectileWallDistance(ToNative(c.Position),ToNative(dir),(float)length,(float)mapRadius,out normal);
        bool enemyOnly=mace || toxic || roots || frost;
        for(int target=0;target<teams.Length;target++){
            if(enemyOnly && teams[target]==teams[c.Source] || c.FiredFrom==target)continue;
            if(target==c.Source && !c.CanHitCaster || !IsAlive(target) || Untargetable(target))continue;
            // In the v410 body-and-Prestige volley a moving Raigon crosses the right
            // card this step. The card registers on the next snapshot.
            var center=enemyOnly || mirrorRules!=null && c.Ability==mirrorRules.Cards.Ability?previousBoltTargets[target]:Movement.OriginForPeer(target);
            double hit=StockBakkoDefense.Contact(c.Position,dir,length,c.Radius+Combat[target].Radius,FromNative(center));
            if(hit<wall && hit<nearest){nearest=hit;victim=target;}
        }
        nearest=Math.Min(nearest,wall);
        var image=ClosestPrestige(c.Position,dir,length,c.Radius,c.Emitter,ref nearest,enemyOnly?(int?)teams[c.Source]:null);
        ArenaOrb orb=null;
        if(Orb!=null && Orb.Health>0){
            double contact=StockBakkoDefense.Contact(c.Position,dir,length,c.Radius+bakko.RuneRadius,FromNative(Orb.Position));
            // In the retail double contact, the right card strikes the orb while
            // an allied Sirius also overlaps that step. Earlier steps still block it.
            bool overlapsAlly=mirrorRules!=null && c.Ability==mirrorRules.Cards.Ability &&
                image==null && victim>=0 && teams[victim]==teams[c.Source];
            if(contact<nearest || overlapsAlly && contact<wall && contact<=length){
                orb=Orb;nearest=contact;image=null;victim=-1;
            }
        }
        var guard=ProbeShields(c.Source,c.Position,dir,length,c.Radius);
        DeadTrail deadTrail;
        double blocked=DeadTrailContact(c,dir,length,out deadTrail);
        if(deadTrail!=null && blocked<=nearest && (guard==null || blocked<guard.Along)){
            c.Position+=dir*blocked;c.Travel+=blocked;
            c.BlockedByTrail=deadTrail;
            if(DeadImpact!=null)DeadImpact(deadTrail,deadTrail.Owner,thornRules.Dead.BlockAsset,ToNative(c.Position));
            return true;
        }
        if(guard!=null && guard.Along<wall && guard.Along<=nearest){
            c.Travel+=(along-c.Travel)*guard.Along/length;
            if(guard.OnContact!=null)guard.OnContact();
            if(guard.Absorb!=null){
                bool guideCounter=soulRules!=null && c.Ability==soulRules.Guide.Ability && Sunrise[guard.Peer]!=null && Sunrise[guard.Peer].Active;
                guard.Absorb();
                if(guideCounter)GuideContact(c,-1,null,tick,end);
                return true;
            }
            if(BoltReflected!=null)BoltReflected(c,guard,(c.Prior+c.Travel)/c.Speed);
            c.Prior+=c.Travel;c.Range-=c.Travel;c.Travel=0;c.Position=c.Origin=guard.Start;c.Heading=guard.Heading;
            c.Source=guard.Peer;c.FiredFrom=null;c.CanHitCaster=false;c.Emitter=null;c.Started=clock;return c.Range<.00001;
        }
        if(soulRules!=null && c.Ability==soulRules.Ability && (image!=null || victim>=0 || orb!=null)){
            c.Travel+=(along-c.Travel)*nearest/length;
            if(orb!=null){
                c.OrbTarget=orb;
                HitOrb(c,c.Type==soulRules.Pixie.Bolt?soulRules.Pixie.Damage:soulRules.Damage,clock);
                return true;
            }
            c.ImageTarget=image;if(image==null)c.Target=victim;
            SoulImpact(c,victim,image,tick);return true;
        }
        if(soulRules!=null && c.Ability==soulRules.Guide.Ability){
            if(orb==null && image==null && victim<0 && wall>length && along<c.Range){
                c.Travel=along;c.Position=end;return false;
            }
            c.Travel+=(along-c.Travel)*Math.Min(nearest,length)/length;
            c.ImageTarget=image;if(image==null && victim>=0)c.Target=victim;
            c.OrbTarget=orb;
            GuideContact(c,victim,image,tick,victim>=0 || image!=null || orb!=null?end:c.Origin+c.Heading*c.Travel);return true;
        }
        if(roots && (orb!=null || image!=null || victim>=0)){
            c.Travel+=(along-c.Travel)*nearest/length;
            if(orb!=null){c.OrbTarget=orb;DamageOrb(c.Source,ThornOrbDamage(c.Source,root.Damage));}
            else if(image!=null){c.ImageTarget=image;ChangeImageHealth(image,-root.Damage);}
            else{c.Target=victim;HitRoots(c,victim,tick);}
            return true;
        }
        if(frost && (orb!=null || image!=null || victim>=0)){
            c.Travel=lance?along:c.Travel+(along-c.Travel)*nearest/length;
            int damage=lance?frostRules.LanceDamage:frostRules.Damage;
            if(orb!=null){c.OrbTarget=orb;DamageOrb(c.Source,damage);}
            else if(image!=null){c.ImageTarget=image;ChangeImageHealth(image,-damage);}
            else{c.Target=victim;FrostImpact(c,victim,lance,clock);}
            return true;
        }
        if(toxic && (orb!=null || image!=null || victim>=0)){
            c.Travel+=(along-c.Travel)*nearest/length;
            var toxin=potionRules.Toxic;
            if(orb!=null){c.OrbTarget=orb;DamageOrb(c.Source,toxin.Damage);}
            else if(image!=null){c.ImageTarget=image;ChangeImageHealth(image,-toxin.Damage);}
            else{c.Target=victim;HitToxic(c,victim);}
            return true;
        }
        if(mace && (orb!=null || image!=null || victim>=0)){
            c.Travel+=(along-c.Travel)*nearest/length;
            if(orb!=null){
                c.OrbTarget=orb;var m=electricRules.Mace;
                PushOrb(c.Source,c.Ability,m.Push,c.Heading,m.Cast.Damage,clock,m.PushDistance,m.PushTime);
                DamageOrb(c.Source,m.Cast.Damage);
            }else if(image!=null){
                c.ImageTarget=image;ChangeImageHealth(image,-electricRules.Mace.Cast.Damage);
            }else{c.Target=victim;HitMace(c,victim,tick);}
            return true;
        }
        var r=mirrorRules==null?null:mirrorRules.Cards;
        if(orb!=null){
            c.Travel+=(along-c.Travel)*nearest/length;c.OrbTarget=orb;
            HitOrb(c,r.Damage,clock);
            if(c.Type!=r.Single)Vitals.Heal(c.Source,r.SelfHeal);
            return true;
        }
        if(image!=null){
            c.Travel+=(along-c.Travel)*nearest/length;c.ImageTarget=image;
            ChangeImageHealth(image,teams[c.Source]==teams[image.Owner]?r.Healing:-r.Damage);
            if(c.Type!=r.Single)Vitals.Heal(c.Source,r.SelfHeal);
            return true;
        }
        if(victim>=0){
            c.Travel+=(along-c.Travel)*nearest/length;c.Target=victim;
            int energy=r.Energy;
            if(teams[c.Source]==teams[victim]){
                double healed=Vitals.Heal(victim,r.Healing);
                energy=(int)Math.Floor(r.Energy*healed/r.Healing+.000001);
                heartsUntil[victim]=tick+LeapTicks(r.HeartsTime);
                if(AshkaStatus!=null)AshkaStatus(c.Source,victim,r.Hearts,r.Ability,r.HeartsTime,Movement.OriginForPeer(victim));
            }else ApplyHit(c.Source,victim,r.Damage,true,c.Type);
            if(c.Type!=r.Single){
                Vitals.Heal(c.Source,r.SelfHeal);
                Vitals.GainEnergy(c.Source,energy);
            }
            return true;
        }
        if(lance && along>=c.Range){c.Travel=along;return true;}
        if(wall<=length){
            if(roots || frost){c.WallNormal=normal;c.WallPoint=ToNative(c.Position+dir*wall)-normal*(float)mapRadius;}
            c.Travel+=(along-c.Travel)*wall/length;return true;
        }
        c.Travel=along;c.Position=end;return along>=c.Range;
    }
}
