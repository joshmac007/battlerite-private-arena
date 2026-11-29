using System;
using System.Globalization;
using System.IO;
using Gameplay;
using MathCore;

internal sealed partial class TeamArenaWorld
{
    internal sealed class MirrorRules
    {
        public TrickRules Cards;
        public GrandRules Grand;
        public PrestigeRules Prestige;
        public PortalRules Portal;
        public int Ability,Travel,Throw,Image,Health,ImageHealth;
        public float Speed,Body,MapRadius,ImageRadius,ImageMass;
        public double Cast,Cooldown,Delay,MinRange,MaxRange,MinTime,MaxTime,Lifetime;

        public static MirrorRules Load(string game){
            var rows=StockBakkoRules.ReadObjects(game,Path.Combine(game,@"Battlerite\Gameplay.go.bin"));
            Func<int,string,string,float> number=(id,group,key)=>float.Parse(StockBakkoRules.Find(rows,id,group,key),CultureInfo.InvariantCulture);
            Func<int,string,float> constant=(id,key)=>number(id,"Constants",key);
            Func<int,string,int> link=(id,key)=>int.Parse(StockBakkoRules.Find(rows,id,"Constants",key),CultureInfo.InvariantCulture);
            int hero=(int)ArenaChampion.Zander,ability=link(hero,"Ability3"),travel=link(ability,"CastObject");
            int spawn=link(travel,"MirrorImageThrow"),image=link(spawn,"CreateObject");
            return new MirrorRules{Cards=TrickRules.Load(rows),Grand=GrandRules.Load(rows),Prestige=PrestigeRules.Load(rows),Portal=PortalRules.Load(hero,constant,link),Ability=ability,Travel=travel,Throw=spawn,Image=image,Health=(int)number(hero,"States","MaxHealth"),
                Speed=number(hero,"States","MovementSpeed"),Body=number(hero,"States","SpellCollisionRadius"),MapRadius=number(hero,"States","MapCollisionRadius"),
                Cast=constant(ability,"CastTime"),Cooldown=constant(ability,"Cooldown"),Delay=constant(travel,"PreWaitTime"),
                MinRange=constant(travel,"MinRange"),MaxRange=constant(travel,"MaxRange"),MinTime=constant(travel,"MinDuration"),MaxTime=constant(travel,"Duration"),
                Lifetime=constant(image,"Duration"),ImageHealth=(int)constant(image,"MaxHealth"),ImageRadius=number(image,"States","PhysicsCollisionRadius"),
                ImageMass=number(image,"States","Mass")};
        }
    }
    internal sealed class MirrorCast
    {
        public readonly PrestigeCast Prestige=new PrestigeCast();
        public readonly PortalCast Portal=new PortalCast();
        public bool CardWinding,ImageCasting,GrandCast;
        public int CardReady,GrandReady,CardCount;
        public double CardStartedAt,CardPostUntil,DeckUntil,LastStepAt;
        public bool HasPreviousStep;
        public float CursorRange;
        public Vector2 ImageHeading;
        public int Ready,Start,Release,ThrowTick,ImageTick;
        public double ReleasedAt,TravelSeconds,ImageUntil;
        public bool Winding,Flying,Departed,PendingImage,HasImage;
        public Vector2 Heading=new Vector2(1,0),Origin,Destination,ImagePosition;
        public float Range;
    }
    readonly MirrorRules mirrorRules;
    internal MirrorCast[] Mirrors {get;private set;}
    internal event Action<int,int> MirrorCreated,MirrorUpdated,MirrorRemoved;

    void AdvanceMirror(int seat,int tick,double clock){
        var c=Mirrors[seat];var r=mirrorRules;var leap=Leaps[seat];
        double stepStart=c.HasPreviousStep?c.LastStepAt:clock-1.0/ArenaRules.Hz;
        c.LastStepAt=clock;c.HasPreviousStep=true;
        AdvancePrestigeImage(seat,tick,clock);
        if(c.HasImage && clock+.000001>=c.ImageUntil && (!c.ImageCasting || !c.CardWinding && clock+.000001>=c.CardPostUntil)){
            c.ImageCasting=false;c.HasImage=false;if(MirrorRemoved!=null)MirrorRemoved(seat,r.Image);
        }
        if(c.PendingImage && tick>c.ThrowTick){
            c.PendingImage=false;c.HasImage=true;c.ImagePosition=c.Origin;c.ImageTick=tick;c.ImageUntil=clock+r.Lifetime;
            if(MirrorRemoved!=null)MirrorRemoved(seat,r.Throw);
            c.ImageHeading=c.Heading;
            if(MirrorCreated!=null)MirrorCreated(seat,r.Image);
            if(Array.IndexOf(equippedRites[seat],StackedDeckRite)>=0){
                c.DeckUntil=clock+r.Cards.DeckTime;
                if(AshkaStatus!=null)AshkaStatus(seat,seat,r.Cards.DeckBuff,r.Ability,r.Cards.DeckTime,c.Origin);
            }
        }
        if(!IsAlive(seat) || !CanAct(seat,tick)){c.Winding=false;c.Portal.Winding=false;c.Prestige.Winding=false;CancelCard(seat);if(!c.Flying)return;}
        else foreach(var sample in input[seat]){
            if(sample.Direction.LengthSquared()>.000001f && !float.IsInfinity(sample.Direction.LengthSquared()))c.Heading=sample.Direction.Normalized;
            if(sample.HasAimLength && !float.IsNaN(sample.AimLength) && !float.IsInfinity(sample.AimLength)){
                c.CursorRange=Math.Max(0,sample.AimLength);c.Range=(float)Math.Max(r.MinRange,Math.Min(r.MaxRange,c.CursorRange));
            }
            if((sample.Pressed&InputFlags.Interrupt)!=0){c.Winding=false;c.Portal.Winding=false;c.Prestige.Winding=false;CancelCard(seat);continue;}
            if(StartPortal(seat,tick,stepStart,sample) || c.Portal.Winding || stepStart+.000001<c.Portal.PostUntil)continue;
            if((sample.Pressed&InputFlags.Ability7)!=0 && !c.Winding && !c.Flying && !c.CardWinding &&
               !c.Prestige.Winding && tick>=c.Prestige.Ready && Vitals.EnergyForPeer(seat)>=r.Prestige.Cost){
                c.Prestige.Winding=true;c.Prestige.Started=stepStart;c.CardCount=(c.CardCount+1)%2048;
            }
            if(c.Prestige.Winding || stepStart+.000001<c.Prestige.PostUntil)continue;
            if((sample.Pressed&InputFlags.Ability2)!=0 && (sample.Held&InputFlags.EX)==0)StartCardCast(seat,tick,stepStart,true);
            else if(((sample.Pressed|sample.Held)&InputFlags.Ability1)!=0)StartCardCast(seat,tick,stepStart,false);
            if(c.Winding || c.Flying || tick<c.Ready || (sample.Held&InputFlags.EX)!=0 || (sample.Pressed&InputFlags.Ability3)==0)continue;
            CancelCard(seat);c.Winding=true;c.Start=tick;c.Release=tick+LeapTicks(r.Cast);
        }
        if(c.Prestige.Winding && clock+.000001>=c.Prestige.Started+r.Prestige.Cast)
            ReleasePrestige(seat,tick,clock);
        ReleasePortal(seat,tick,clock);
        AdvanceCardCast(seat,tick,clock);
        if(c.Winding && tick>=c.Release){
            c.Winding=false;c.Flying=true;c.Departed=false;c.ReleasedAt=clock;
            c.Origin=Movement.OriginForPeer(seat);c.Destination=c.Origin+c.Heading*c.Range;c.TravelSeconds=r.MaxTime;
            c.Ready=tick+LeapTicks(r.Cooldown);leap.Flying=true;leap.Finish=tick+LeapTicks(r.Delay+r.MaxTime);
            if(MirrorCreated!=null)MirrorCreated(seat,r.Travel);
        }
        if(!c.Flying)return;
        double age=clock-c.ReleasedAt-r.Delay;
        if(age<-.000001)return;
        if(!c.Departed){
            c.Departed=true;c.Destination=Movement.TravelEndpoint(seat,c.Origin+c.Heading*c.Range);
            double range=(c.Destination-c.Origin).Length();
            double scale=Math.Max(0,Math.Min(1,(range-r.MinRange)/(r.MaxRange-r.MinRange)));
            c.TravelSeconds=r.MinTime+(r.MaxTime-r.MinTime)*scale;
            if(MirrorUpdated!=null)MirrorUpdated(seat,r.Travel);
        }
        double t=Math.Max(0,Math.Min(1,age/c.TravelSeconds));
        Movement.AdvanceFlight(seat,c.Origin,c.Destination,(float)(t*t*(3-2*t)));
        if(age+.000001<c.TravelSeconds)return;
        c.Flying=false;leap.Flying=false;leap.Finish=tick;c.ThrowTick=tick;c.PendingImage=true;
        if(MirrorRemoved!=null)MirrorRemoved(seat,r.Travel);
        if(MirrorCreated!=null)MirrorCreated(seat,r.Throw);
    }
}
