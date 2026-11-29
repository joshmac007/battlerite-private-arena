using System;
using System.Collections.Generic;
using System.Linq;
using Gameplay.GameObjects;
using MathCore;

internal sealed partial class MixedArenaHost
{
    readonly Dictionary<long,GameObjectId> defensiveEffects=new Dictionary<long,GameObjectId>();
    readonly Dictionary<GameObjectId,GameObjectId> statusReplacements=new Dictionary<GameObjectId,GameObjectId>();
    readonly HashSet<GameObjectId> fistContacts=new HashSet<GameObjectId>();
    double ServerSeconds {get{return (initialMs+(tick-300)*1000/30)/1000.0;}}
    long StatusKey(int type,int target){return ((long)type<<6)+target;}
    GameObjectId? activeRune;
    readonly Dictionary<GameObjectId,GameObjectId> destroyedOrbs=new Dictionary<GameObjectId,GameObjectId>();
    void BindRune(){
        GameObjectId? push=null;
        room.RuneCountdown+=mapIndex=>{
            activeRune=NextEffect();
            swings.Add(new NativeTrainingFrames.ArenaRune{Object=activeRune.Value,Type=StockBakkoRules.RuneSpawner,
                MapIndex=mapIndex,Create=true,ServerSeconds=ServerSeconds});
        };
        room.OrbChanged+=(orb,create)=>{
            if(create){orb.NetworkId=NextEffect();activeRune=orb.NetworkId;}
            var frame=swings.OfType<NativeTrainingFrames.ArenaRune>().LastOrDefault(r=>r.Object==orb.NetworkId);
            if(frame==null){
                frame=new NativeTrainingFrames.ArenaRune{Object=orb.NetworkId,Type=rules.RuneType,Create=create,ServerSeconds=ServerSeconds};
                swings.Add(frame);
            }
            frame.Position=orb.Position;frame.Health=orb.Health;frame.Travelling=orb.PushSeconds>0;
        };
        room.OrbPushed+=(orb,source,ability,type)=>{
            if(push.HasValue && expiryTick.ContainsKey(push.Value)){naturalExpiries.Remove(push.Value);ExpireAfter(push.Value,0);}
            push=NextEffect();
            if(orb.GripBlend.HasValue)naturalExpiries[push.Value]=-1194366619;
            swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=push.Value,Type=type,Ability=ability,
                Owner=ids[source],Target=orb.NetworkId,Team=teams[source],Duration=orb.PushSeconds,
                HasEndpoint=true,Endpoint=orb.PushEnd,PullBlend=orb.GripBlend,ServerSeconds=ServerSeconds});
            ExpireAfter(push.Value,(int)Math.Ceiling(orb.PushSeconds*30-.000001));
        };
        room.OrbDestroyed+=(orb,source)=>destroyedOrbs.Add(orb.NetworkId,ids[source]);
        room.RuneRemoved+=()=>{
            if(!activeRune.HasValue)return;
            if(push.HasValue && expiryTick.ContainsKey(push.Value)){naturalExpiries.Remove(push.Value);ExpireAfter(push.Value,0);}
            push=null;
            var id=activeRune.Value;
            swings.RemoveAll(s=>s.Object==id && s is NativeTrainingFrames.ArenaRune);
            ExpireAfter(id,0);activeRune=null;
        };
    }
    void BindGrand(){
        var shots=new Dictionary<TeamArenaWorld.GrandShot,NativeTrainingFrames.ArenaProjectile>();
        var r=mirrorRules.Grand;
        room.GrandCreated+=s=>{
            var shot=new NativeTrainingFrames.ArenaProjectile{Object=NextEffect(),Owner=ids[s.Source],Team=teams[s.Source],
                ProjectileType=s.Type,AbilityType=r.Ability,Start=new Vector2((float)s.Origin.X,(float)s.Origin.Y),
                Heading=new Vector2((float)s.Heading.X,(float)s.Heading.Y),Range=s.Range,ServerSeconds=ServerSeconds,Pierced=new GameObjectId[0]};
            shots.Add(s,shot);launched.Add(shot);
        };
        room.GrandTargets+=s=>launched.Add(new NativeTrainingFrames.ArenaProjectile{Object=shots[s].Object,
            ProjectileType=s.Type,TargetsOnly=true,Pierced=s.Hits.ConvertAll(i=>ids[i]).ToArray()});
        room.GrandTurned+=(s,guard,seconds)=>{
            if(guard!=null){
                Redirect(shots[s],guard,seconds);
                launched[launched.Count-1].Pierced=new GameObjectId[0];
            }else launched.Add(new NativeTrainingFrames.ArenaProjectile{Object=shots[s].Object,Owner=ids[s.Source],Team=teams[s.Source],
                ProjectileType=s.Type,Redirect=true,ReflectSeconds=seconds,Start=new Vector2((float)s.Origin.X,(float)s.Origin.Y),
                Heading=new Vector2((float)s.Heading.X,(float)s.Heading.Y)});
        };
        room.GrandRemoved+=(s,seconds)=>{
            var id=shots[s].Object;
            launched.RemoveAll(p=>p.Object==id && p.TargetsOnly);
            stopped.Add(new NativeTrainingFrames.ArenaProjectileStop{Object=id,FlightSeconds=(float)seconds,
                PierceCount=s.Hits.Count,Target=s.Hits.Count>0?ids[s.Hits[s.Hits.Count-1]]:(GameObjectId?)null,WallContact=s.WallContact});
            shots.Remove(s);
        };
        room.BoltsReset+=()=>{foreach(var shot in shots.Values)ExpireAfter(shot.Object,0);shots.Clear();};
    }
    void BindGuide(){
        var active=new Dictionary<long,GameObjectId>();var r=soulRules.Guide;
        Action<int,bool> start=(seat,travel)=>{
            int type=travel?r.Travel:r.Anchor;var key=StatusKey(type,seat);var g=room.Souls[seat].Guide;
            GameObjectId old;if(active.TryGetValue(key,out old))ExpireAfter(old,0);
            var id=active[key]=NextEffect();
            var status=new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Type=type,Owner=ids[seat],Target=ids[seat],
                Ability=travel?r.Recast:r.Ability,Duration=travel?Math.Floor(g.InitialSeconds*100)/100:r.Window,Team=teams[seat],ServerSeconds=ServerSeconds,
                HasEndpoint=true,Endpoint=travel?g.InitialEndpoint:g.Impact};
            if(travel){
                var delta=g.InitialEndpoint-g.Origin;
                if(delta.LengthSquared()>0)status.LeapDirection=delta.Normalized;
            }else{
                status.RecastAbility=r.Recast;status.RecastSlot=2;
                if(g.OrbTarget!=null)status.GuideTarget=g.OrbTarget.NetworkId;
                else if(g.Image!=null)status.GuideTarget=g.Image.NetworkId;else if(g.Target>=0)status.GuideTarget=ids[g.Target];
            }
            swings.Add(status);
        };
        Action<int,int> end=(seat,type)=>{
            var key=StatusKey(type,seat);GameObjectId id;
            if(active.TryGetValue(key,out id)){ExpireAfter(id,0);active.Remove(key);}
        };
        room.GuideAnchored+=seat=>start(seat,false);room.GuideDeparted+=seat=>start(seat,true);
        room.GuideTravelUpdated+=seat=>{
            var g=room.Souls[seat].Guide;var delta=g.Destination-g.Origin;
            swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=active[StatusKey(r.Travel,seat)],Type=r.Travel,
                Update=true,HasEndpoint=true,Endpoint=g.Destination,TravelDurationHundredths=(int)Math.Floor(g.Seconds*100),
                LeapDirection=delta.LengthSquared()>0?delta.Normalized:new Vector2()});
        };
        room.GuideAnchorEnded+=seat=>end(seat,r.Anchor);room.GuideLanded+=seat=>end(seat,r.Travel);
        room.BoltsReset+=()=>{foreach(var id in active.Values)ExpireAfter(id,0);active.Clear();};
    }
    void BindClutches(){
        var hands=new Dictionary<TeamArenaWorld.ClutchHand,GameObjectId>();
        var whipEffects=new Dictionary<long,GameObjectId>();
        room.WhiplashEffect+=(seat,window,create,reason)=>{
            var r=thornRules.Whiplash;
            int type=window?r.Window:r.Effect;
            long key=StatusKey(type,seat);
            if(!create){
                var old=whipEffects[key];ExpireAfter(old,0);
                if(reason!=0)naturalExpiries[old]=reason;
                whipEffects.Remove(key);return;
            }
            var id=NextEffect();whipEffects.Add(key,id);
            swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Owner=ids[seat],Target=ids[seat],Team=teams[seat],
                Type=type,Ability=window?thornRules.Clutch.Ability:r.Ability,ServerSeconds=ServerSeconds,
                Duration=window?r.WindowDuration:r.Duration,RecastAbility=window?(int?)r.Ability:null,RecastSlot=r.Slot});
        };
        room.ClutchPosition+=(hand,created)=>{
            if(created)hands[hand]=NextEffect();
            swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=hands[hand],Type=thornRules.Clutch.Effect,
                Ability=thornRules.Clutch.Ability,Update=!created,WorldPosition=hand.Position,Owner=ids[hand.Source],
                Team=teams[hand.Source],Duration=-1,ServerSeconds=ServerSeconds,Untargeted=true});
        };
        room.ClutchEnded+=hand=>{ExpireAfter(hands[hand],0);hands.Remove(hand);};
    }
    void BindPixie(){
        var active=new Dictionary<int,GameObjectId>();
        var r=soulRules.Pixie;
        room.PixiePositionChanged+=(seat,created)=>{
            if(created)active[seat]=NextEffect();
            var id=active[seat];
            swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Type=r.Effect,Ability=r.Ability,
                Update=!created,WorldPosition=room.Souls[seat].PixiePosition,Owner=ids[seat],Target=ids[seat],
                Duration=r.Duration,Team=teams[seat],ServerSeconds=ServerSeconds});
        };
        room.PixieEnded+=seat=>{ExpireAfter(active[seat],0);active.Remove(seat);};
        room.BoltsReset+=()=>{foreach(var id in active.Values)ExpireAfter(id,0);active.Clear();};
    }
    void BindFlashFreeze(){
        var effects=new Dictionary<TeamArenaWorld.FrostStar,GameObjectId>();
        var rules=frostRules.Flash;
        room.FlashObject+=(star,type,created)=>{
            bool zone=type==rules.Area;
            if(created){
                var id=NextEffect();
                effects.Add(star,id);
                swings.Add(new NativeTrainingFrames.ArenaGroundArea{Object=id,Type=type,Ability=rules.Ability,
                    Owner=ids[star.Owner],Team=teams[star.Owner],Origin=star.Origin,Endpoint=star.Center,
                    Radius=zone?(double?)rules.Radius:null,Duration=rules.Flight,ServerSeconds=ServerSeconds});
            }else{
                var id=effects[star];
                ExpireAfter(id,0);
                if(zone && star.Pulses==rules.Pulses)naturalExpiries[id]=-1711836732;
                effects.Remove(star);
            }
        };
    }
    void BindChill(){
        room.ChillChanged+=(target,c,create)=>{
            long key=StatusKey(frostRules.Chill,target);GameObjectId id;
            if(create){id=NextEffect();defensiveEffects.Add(key,id);}else id=defensiveEffects[key];
            swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Type=frostRules.Chill,Update=!create,
                Ability=c.Ability,Owner=ids[c.Source],Target=ids[target],Team=teams[c.Source],Duration=1,ServerSeconds=ServerSeconds,
                FrostFactor=(float)c.Factor});
            ExpireAfter(id,2);
        };
        room.ChillEnded+=target=>{
            long key=StatusKey(frostRules.Chill,target);GameObjectId id;
            if(defensiveEffects.TryGetValue(key,out id)){defensiveEffects.Remove(key);ExpireAfter(id,0);}
        };
    }
    void BindBolts(){
        var shots=new Dictionary<TeamArenaWorld.ArenaBolt,NativeTrainingFrames.ArenaProjectile>();
        room.BoltCreated+=card=>{
            var shot=new NativeTrainingFrames.ArenaProjectile{Object=NextEffect(),Owner=ids[card.Source],Team=teams[card.Source],
                ProjectileType=card.Type,AbilityType=card.Ability,Start=new Vector2((float)card.Origin.X,(float)card.Origin.Y),
                Heading=new Vector2((float)card.Heading.X,(float)card.Heading.Y),Range=card.Range,ServerSeconds=ServerSeconds};
            shots.Add(card,shot);launched.Add(shot);
        };
        room.BoltReflected+=(card,guard,seconds)=>Redirect(shots[card],guard,seconds);
        room.BoltRemoved+=(card,seconds)=>{
            stopped.Add(new NativeTrainingFrames.ArenaProjectileStop{Object=shots[card].Object,FlightSeconds=(float)seconds,
                BlockedByTrail=card.BlockedByTrail==null?(GameObjectId?)null:deadLineObjects[card.BlockedByTrail],
                WallContact=card.WallPoint,WallNormal=card.WallNormal,
                GuideContact=(thornRules!=null && thornRules.RootProjectile(card.Type)!=null || soulRules!=null && card.Type==soulRules.Guide.Projectile) && (card.Target.HasValue || card.ImageTarget!=null || card.OrbTarget!=null),
                Target=card.OrbTarget!=null?card.OrbTarget.NetworkId:card.ImageTarget!=null?card.ImageTarget.NetworkId:card.Target.HasValue?ids[card.Target.Value]:(GameObjectId?)null});
            shots.Remove(card);
        };
        room.BoltsReset+=()=>{
            foreach(var shot in shots.Values)ExpireAfter(shot.Object,0);
            shots.Clear();
        };
    }
    void BindParry(){
        var r=swordRules.Parry;
        var riposteEffects=new Dictionary<long,List<GameObjectId>>();
        room.BoltsReset+=()=>{
            foreach(var group in riposteEffects.Values)
                foreach(var effect in group)ExpireAfter(effect,swings.Any(s=>s.Object==effect)?1:0);
            riposteEffects.Clear();
        };
        room.RipostePhase+=(seat,type,on,duration)=>{
            long key=StatusKey(type,seat);
            List<GameObjectId> active;
            if(!riposteEffects.TryGetValue(key,out active))riposteEffects[key]=active=new List<GameObjectId>();
            if(!on){
                foreach(var effect in active)ExpireAfter(effect,swings.Any(s=>s.Object==effect)?1:0);
                active.Clear();return;
            }
            var id=NextEffect();active.Add(id);
            bool window=type==r.RecastBuff;
            swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Owner=ids[seat],Target=ids[seat],Type=type,
                Team=teams[seat],Ability=window?r.Cast.Ability:r.Riposte.Ability,ServerSeconds=ServerSeconds,
                Duration=duration,RecastAbility=window?(int?)r.Riposte.Ability:null,RecastSlot=3});
        };
        room.ParryPhase+=(seat,started)=>{
            long key=StatusKey(r.Cast.Object,seat);GameObjectId id;
            if(defensiveEffects.TryGetValue(key,out id)){ExpireAfter(id,0);defensiveEffects.Remove(key);}
            if(!started)return;
            id=NextEffect();defensiveEffects[key]=id;
            swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Target=ids[seat],Owner=ids[seat],Type=r.Cast.Object,
                Ability=r.Cast.Ability,Team=teams[seat],Duration=r.Duration,ServerSeconds=ServerSeconds});
            ExpireAfter(id,(int)Math.Ceiling(r.Duration*30)+1);
        };
        room.ParryImpact+=(seat,incoming,age)=>{
            var id=defensiveEffects[StatusKey(r.Cast.Object,seat)];
            var state=swings.OfType<NativeTrainingFrames.ArenaBakkoStatus>().LastOrDefault(s=>s.Object==id);
            if(state==null){state=new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Type=r.Cast.Object,Update=true};swings.Add(state);}
            var aim=room.Swords[seat].Aim;double front=aim.Dot(incoming),side=aim.X*incoming.Y-aim.Y*incoming.X;
            state.ParryDirection=Math.Abs(front)>=Math.Abs(side)?(front>=0?1:2):(side>=0?3:4);
            state.ParryAge=(int)Math.Round(age*100);
        };
        room.ParryCounter+=(seat,targets)=>{
            var id=NextEffect();
            swings.Add(new NativeTrainingFrames.ArenaMeleeSwing{Object=id,Type=r.Counter,Ability=r.Cast.Ability,Owner=ids[seat],
                Team=teams[seat],ServerSeconds=ServerSeconds,Targets=targets.Select(i=>ids[i]).ToArray(),IncludeEmptyTargets=true});
            ExpireAfter(id,9);
        };
    }
    void BindRetribution(){
        var r=swordRules.Retribution;
        room.RetributionPhase+=(seat,type,start)=>{
            long key=StatusKey(type,seat);GameObjectId id;
            if(defensiveEffects.TryGetValue(key,out id)){ExpireAfter(id,0);defensiveEffects.Remove(key);}
            if(!start)return;
            bool dash=type==r.Cast.Object;id=NextEffect();defensiveEffects[key]=id;
            var c=room.Swords[seat].Retribution;
            swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Type=type,Ability=r.Cast.Ability,
                Owner=ids[seat],Target=ids[seat],Team=teams[seat],Duration=dash?r.DashTime:r.Duration,
                ServerSeconds=ServerSeconds,HasEndpoint=dash,Endpoint=c.Endpoint,LeapDirection=dash?(Vector2?)null:c.Heading});
            ExpireAfter(id,(int)Math.Ceiling(30*(dash?r.DashTime:r.Duration))+1);
        };
    }
    void BindHeavenly(){
        var shots=new Dictionary<TeamArenaWorld.WindShot,NativeTrainingFrames.ArenaProjectile>();
        room.WindBuff+=(seat,type,ability,added)=>{
            long key=StatusKey(type,seat);GameObjectId previous;
            if(defensiveEffects.TryGetValue(key,out previous)){ExpireAfter(previous,0);defensiveEffects.Remove(key);}
            if(!added)return;
            var id=NextEffect();defensiveEffects[StatusKey(type,seat)]=id;
            swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Owner=ids[seat],Target=ids[seat],Type=type,Ability=ability,
                Duration=-1,Team=teams[seat],ServerSeconds=ServerSeconds});
        };
        room.WindLaunch+=s=>{
            var shot=new NativeTrainingFrames.ArenaProjectile{Object=NextEffect(),Owner=ids[s.Source],Team=teams[s.Source],
                ProjectileType=s.Type,AbilityType=s.Ability,Start=new Vector2((float)s.Start.X,(float)s.Start.Y),
                Heading=new Vector2((float)s.Heading.X,(float)s.Heading.Y),Range=s.Range,ServerSeconds=ServerSeconds,Pierced=s.Hits.Select(i=>ids[i]).ToArray()};
            shots.Add(s,shot);launched.Add(shot);
        };
        room.WindHits+=s=>launched.Add(new NativeTrainingFrames.ArenaProjectile{Object=shots[s].Object,
            ProjectileType=s.Type,TargetsOnly=true,Pierced=s.Hits.Select(i=>ids[i]).ToArray()});
        room.WindReflect+=(s,guard,t)=>{Redirect(shots[s],guard,t);launched.Last().Pierced=new GameObjectId[0];};
        room.WindEnd+=s=>{ExpireAfter(shots[s].Object,0);shots.Remove(s);};
        room.BoltsReset+=()=>{
            foreach(var shot in shots.Values)ExpireAfter(shot.Object,0);shots.Clear();
            for(int i=0;i<ids.Length;i++){
                foreach(int type in new[]{swordRules.Heavenly.FirstBuff,swordRules.Heavenly.SecondBuff}){
                    long key=StatusKey(type,i);GameObjectId id;
                    if(defensiveEffects.TryGetValue(key,out id)){ExpireAfter(id,0);defensiveEffects.Remove(key);}
                }
            }
        };
    }
    void BindPortal(){
        var r=mirrorRules.Portal;
        var objects=new Dictionary<long,GameObjectId>();
        room.PortalFrame+=(owner,target,type,update)=>{
            var p=room.Mirrors[owner].Portal;long key=StatusKey(type,target);
            var id=update?objects[key]:(objects[key]=NextEffect());
            if(type==r.Throw){
                swings.Add(new NativeTrainingFrames.ArenaGroundArea{Object=id,Owner=ids[owner],Team=teams[owner],Type=type,Ability=r.Ability,
                    Origin=p.Origin,Endpoint=p.Position,Duration=r.ThrowTime,ServerSeconds=ServerSeconds});
                return;
            }
            var s=new NativeTrainingFrames.ArenaPortal{Object=id,Owner=ids[owner],Type=type,Ability=r.Ability,Team=teams[owner],Seconds=ServerSeconds,Update=update};
            if(type==r.Travel){
                var trip=room.PortalTrips[target];s.Traveler=ids[target];s.Origin=trip.Origin;s.Destination=trip.Destination;
                s.Heading=trip.Heading;s.Duration=trip.Seconds;
            }else{s.Origin=p.Position;s.Inactive=p.Inactive;s.Targets=p.Visitors.Select(i=>ids[i]).ToArray();}
            swings.Add(s);
        };
        room.PortalRemoved+=(target,type)=>{
            long key=StatusKey(type,target);GameObjectId id;
            if(!objects.TryGetValue(key,out id))return;
            swings.RemoveAll(s=>s.Object==id && s is NativeTrainingFrames.ArenaPortal && ((NativeTrainingFrames.ArenaPortal)s).Update);
            ExpireAfter(id,0);objects.Remove(key);
        };
    }
    void BindMirror(){
        Action<int,int,bool> emit=(seat,type,update)=>{
            var c=room.Mirrors[seat];long key=StatusKey(type,seat);GameObjectId id;
            var r=mirrorRules.Prestige;var p=c.Prestige;
            bool ultimate=type==r.Throw || type==r.Image || type==r.Text;
            if(update)id=defensiveEffects[key];
            else{
                if(defensiveEffects.TryGetValue(key,out id))ExpireAfter(id,0);
                id=NextEffect();defensiveEffects[key]=id;
                int lifetime=ultimate?(int)Math.Ceiling(30*(r.Duration+mirrorRules.Grand.Cast+mirrorRules.Grand.Post))+2:
                    type==mirrorRules.Travel?32:type==mirrorRules.Throw?2:(int)Math.Ceiling(30*(mirrorRules.Lifetime+mirrorRules.Cards.Cast+mirrorRules.Cards.Post))+2;
                ExpireAfter(id,lifetime);
            }
            if(type==r.Text){
                swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Type=r.Text,Ability=r.Ability,Owner=ids[seat],
                    Target=defensiveEffects[StatusKey(r.Image,seat)],Team=teams[seat],Duration=r.Duration,ServerSeconds=ServerSeconds});
                return;
            }
            if(ultimate){
                if(type==r.Image && !update)p.Body.NetworkId=id;
                swings.Add(new NativeTrainingFrames.ArenaMirror{Object=id,Owner=ids[seat],Team=teams[seat],Ability=r.Ability,
                    Throw=r.Throw,Image=r.Image,ImageHealth=type==r.Image?p.Body.Health:r.Health,SyncImageHealth=true,Lifetime=r.Duration,Type=type,Update=update,
                    Origin=type==r.Throw?p.Origin:p.Position,Endpoint=p.Position,Heading=p.Heading,ImageCastSlot=p.CopySlot,Seconds=ServerSeconds});
                return;
            }
            swings.Add(new NativeTrainingFrames.ArenaMirror{Object=id,Owner=ids[seat],Team=teams[seat],
                Ability=mirrorRules.Ability,Travel=mirrorRules.Travel,Throw=mirrorRules.Throw,Image=mirrorRules.Image,ImageHealth=mirrorRules.ImageHealth,Lifetime=mirrorRules.Lifetime,
                Type=type,Update=update,Origin=c.Origin,Endpoint=type==mirrorRules.Throw?c.Origin:c.Destination,Heading=type==mirrorRules.Image?c.ImageHeading:c.Heading,
                ImageCastSlot=c.ImageCasting?1:0,Seconds=ServerSeconds,Duration=c.TravelSeconds});
        };
        room.MirrorCreated+=(seat,type)=>emit(seat,type,false);
        room.MirrorUpdated+=(seat,type)=>emit(seat,type,true);
        room.MirrorRemoved+=(seat,type)=>{
            long key=StatusKey(type,seat);GameObjectId id;
            if(defensiveEffects.TryGetValue(key,out id)){
                if(type==mirrorRules.Prestige.Image)
                    swings.RemoveAll(s=>s.Object==id && s is NativeTrainingFrames.ArenaMirror && ((NativeTrainingFrames.ArenaMirror)s).Update);
                ExpireAfter(id,0);defensiveEffects.Remove(key);
            }
        };
    }
    readonly Dictionary<GameObjectId,int> naturalExpiries=new Dictionary<GameObjectId,int>();
    readonly Dictionary<GameObjectId,NativeTrainingFrames.Dispel> dispels=new Dictionary<GameObjectId,NativeTrainingFrames.Dispel>();
    void EndStatus(int type,int target)
    {
        long key=StatusKey(type,target);GameObjectId old;
        if(!defensiveEffects.TryGetValue(key,out old))return;
        naturalExpiries.Remove(old);
        int expiry;
        if(expiryTick.TryGetValue(old,out expiry)){
            if(type==rules.CarryObject){
                // A point-blank pin can begin and finish the carry in one tick.
                // Retail publishes its wall statuses directly in that case.
                bool unsent=swings.RemoveAll(s=>s.Object==old)>0;
                if(unsent){
                    var held=ids[target];
                    swings.RemoveAll(s=>{
                        var status=s as NativeTrainingFrames.ArenaBakkoStatus;
                        return status!=null && (status.Type==rules.DashObject || status.Type==rules.RagingObject || status.Type==rules.ChargeObject) && status.Companion==held;
                    });
                    expires[expiry].Remove(old);expiryTick.Remove(old);
                }else ExpireAfter(old,0);
            }else if(thornRules!=null && (type==thornRules.Dead.Effect || type==thornRules.Network.Effect || type==thornRules.Network.AllyEffect || type==thornRules.Burrow.Effect || type==thornRules.Husk.Buff || type==thornRules.Roots.Debuff || type==thornRules.LesserRoots.Debuff || type==thornRules.Clutch.Immobilize) || ashkaRules!=null && type==ashkaRules.BlazeBuff || electricRules!=null && (type==electricRules.Vault.Cast.Object || type==electricRules.Vault.Buff || type==electricRules.Spring.Cast.Object || type==electricRules.Spring.Buff || type==electricRules.Guard || type==electricRules.Shield || type==electricRules.Static || type==electricRules.Mace.MarkedPush || type==electricRules.Mace.WallIncap) || soulRules!=null && type==soulRules.Realm.Buff || sunriseRules!=null && (type==sunriseRules.Trance || type==sunriseRules.Flight) ||
                     frostRules!=null && (type==frostRules.Prism.Buff || type==frostRules.Flash.Frozen) ||
                     potionRules!=null && (type==potionRules.Buff || type==potionRules.Barrier.Buff || type==potionRules.Toxic.Debuff) || swordRules!=null && type==swordRules.Heavenly.Leap.Object){
                if(swings.RemoveAll(s=>s.Object==old)>0){expires[expiry].Remove(old);expiryTick.Remove(old);}
                else ExpireAfter(old,0);
            }else ExpireAfter(old,1);
        }
        defensiveEffects.Remove(key);
    }
    void NewStatus(int seat,int target,int type,int ability,int duration,Vector2 endpoint,double seconds,Vector2? leapDirection=null)
    {
        EndStatus(type,target);
        var id=NextEffect();defensiveEffects[StatusKey(type,target)]=id;
        if(thornRules!=null && type==thornRules.Dead.Snare && ability==thornRules.Dead.Ability)naturalExpiries[id]=-1194366619;
        if(thornRules!=null && type==thornRules.Burrow.Flying || potionRules!=null && type==potionRules.Clarity.Push && ability==potionRules.Clarity.Ability || ashkaRules!=null && (type==ashkaRules.BlazeBuff || type==ashkaRules.BlazePush && ability==ashkaRules.Blaze.Ability) ||
           electricRules!=null && (type==electricRules.Spring.Buff || type==electricRules.Vault.Buff || type==electricRules.Vault.Slow || type==electricRules.Vault.Static && (ability==electricRules.Bash.First.Ability || ability==electricRules.Bash.Second.Ability || ability==electricRules.Bash.Third.Ability)) || soulRules!=null && type==soulRules.Realm.Buff)naturalExpiries[id]=-1194366619;
        swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Type=type,Owner=ids[seat],Target=ids[target],
            Ability=ability,Team=teams[seat],Duration=type==TeamArenaWorld.OtherSideEntry?-1:seconds,ServerSeconds=ServerSeconds,Endpoint=endpoint,
            HasEndpoint=thornRules!=null && type==thornRules.Clutch.Knockback && (ability==thornRules.Clutch.Ability || ability==thornRules.Whiplash.Ability) || potionRules!=null && type==potionRules.Clarity.Push && ability==potionRules.Clarity.Ability || potionRules!=null && type==potionRules.Barrier.Push && ability==potionRules.Barrier.Ability || electricRules!=null && ability==electricRules.Clap.Cast.Ability && type==electricRules.Clap.Push || electricRules!=null && ability==electricRules.Mace.Cast.Ability && (type==electricRules.Mace.Push || type==electricRules.Mace.MarkedPush) || electricRules!=null && type==electricRules.Pull && (ability==electricRules.Ability || ability==electricRules.Bash.First.Ability || ability==electricRules.Bash.Second.Ability || ability==electricRules.Bash.Third.Ability) || swordRules!=null && type==swordRules.Retribution.Push && ability==swordRules.Retribution.Cast.Ability || ulricRules!=null && type==ulricRules.Intervene.Dash.Object || type==rules.LeapPush || type==rules.ChargeObject || mirrorRules!=null && type==mirrorRules.Grand.Push && (ability==mirrorRules.Grand.Ability || ability==mirrorRules.Prestige.Ability) || ashkaRules!=null && (type==ashkaRules.Push || type==ashkaRules.Fist.Object) || leapDirection.HasValue,LeapDirection=leapDirection,
            DescentTime=thornRules!=null && type==thornRules.Burrow.Effect?(double?)(thornRules.Burrow.Descent+(ability==thornRules.Dead.Ability?thornRules.Dead.DescentChange:0)):null,
            LesserBurrow=thornRules!=null && type==thornRules.Burrow.Effect && ability==thornRules.Dead.Ability,
            FlyingHeight=thornRules!=null && type==thornRules.Burrow.Flying?(float?)(ability==thornRules.Network.Ability?thornRules.Network.Height:thornRules.Burrow.Height):null,
            SnareFactor=thornRules!=null && type==thornRules.Dead.Snare && ability==thornRules.Dead.Ability?(double?)thornRules.Dead.Slow:ashkaRules!=null && type==ashkaRules.FistSlow && ability==ashkaRules.Fist.Ability?(double?)ashkaRules.FistSlowFactor:
                type==rules.DizzyingSnare?(double?)(ability==rules.Leap.Ability?rules.LeapSlowFactor:rules.DizzyingFactor):null});
        ExpireAfter(id,duration);
    }
    void BindTeamShields()
    {
        room.WarShout.Released+=seat=>{
            var id=NextEffect();
            swings.Add(new NativeTrainingFrames.ArenaWarShout{Object=id,Owner=ids[seat],Team=teams[seat],
                Type=rules.ShoutObject,Ability=rules.ShoutAbility,Position=room.Movement.OriginForPeer(seat),
                Heading=aim[seat],ServerSeconds=ServerSeconds});
            ExpireAfter(id,2);
        };
        room.WarShout.ShieldChanged+=(owner,member,added)=>{
            if(added)NewStatus(owner,member,rules.ShoutShield,rules.ShoutAbility,(int)Math.Ceiling(rules.ShoutDuration*30),new Vector2(),rules.ShoutDuration);
            else EndStatus(rules.ShoutShield,member);
        };
    }
    void BindRadiantShield(int seat){
        var shield=room.RadiantShields[seat];
        int impactCode=Array.IndexOf(schemas[84456417].EffectAssets,"5da690ffc13ae9f44b232547a3c0e235");
        if(impactCode<1)throw new InvalidOperationException("Missing Radiant Shield impact effect");
        shield.Raised+=()=>NewStatus(seat,seat,ulricRules.Buff,ulricRules.Ability,ulricRules.DurationTicks,
            room.Movement.OriginForPeer(seat),ulricRules.DurationTicks/30.0);
        shield.Lowered+=()=>{
            GameObjectId id;long key=StatusKey(ulricRules.Buff,seat);
            if(defensiveEffects.TryGetValue(key,out id)){ExpireAfter(id,0);defensiveEffects.Remove(key);}
        };
        shield.Charged+=()=>{
            var id=defensiveEffects[StatusKey(ulricRules.Buff,seat)];
            swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Type=ulricRules.Buff,Update=true,ShieldStacks=shield.Charges});
            var effect=NextEffect();
            swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=effect,Type=84456417,Owner=ids[seat],Target=ids[seat],
                EffectCode=impactCode,ImpactHeading=aim[seat],ServerSeconds=ServerSeconds});
            ExpireAfter(effect,15);
        };
    }
    void BindRadiantWaves(){
        var shots=new Dictionary<TeamArenaWorld.RadiantRay,NativeTrainingFrames.ArenaProjectile>();
        room.RadiantProjectileCreated+=ray=>{
            var shot=new NativeTrainingFrames.ArenaProjectile{Object=NextEffect(),Owner=ids[ray.Source],Team=teams[ray.Source],
                ProjectileType=ulricRules.Projectile,AbilityType=ulricRules.Ability,Range=ulricRules.Range,ServerSeconds=ServerSeconds,
                Start=new Vector2((float)ray.Origin.X,(float)ray.Origin.Y),Heading=new Vector2((float)ray.Heading.X,(float)ray.Heading.Y)};
            shots.Add(ray,shot);launched.Add(shot);
            ExpireAfter(shot.Object,(int)Math.Ceiling(ulricRules.Range/ulricRules.Speed*30)+4);
        };
        room.RadiantProjectileReflected+=(ray,guard,seconds)=>Redirect(shots[ray],guard,seconds);
        room.RadiantProjectileRemoved+=(ray,seconds)=>{
            var shot=shots[ray];shots.Remove(ray);
            int at;
            if(expiryTick.TryGetValue(shot.Object,out at)){expires[at].Remove(shot.Object);expiryTick.Remove(shot.Object);}
            stopped.Add(new NativeTrainingFrames.ArenaProjectileStop{Object=shot.Object,FlightSeconds=(float)seconds,
                Target=ray.LastTarget.HasValue?ids[ray.LastTarget.Value]:(GameObjectId?)null});
        };
        room.RadiantWavesReset+=shots.Clear;
    }
    void BindDefenseStatus(int seat)
    {
        var d=room.Defense[seat];d.StopStatus=EndStatus;
        d.MeleeNegated=attacker=>{
            var towards=room.Movement.OriginForPeer(attacker)-room.Movement.OriginForPeer(seat);
            double length=towards.Length();
            var facing=length>.0001?new Vector2((float)(towards.X/length),(float)(towards.Y/length)):aim[seat];
            GuardImpact(seat,false,facing);
        };
        d.SpawnStatus=status=>{
            NewStatus(seat,status.Target,status.Type,status.SourceAbility,status.DurationTicks,
                new Vector2((float)status.Endpoint.X,(float)status.Endpoint.Y),status.DurationSeconds);
            GameObjectId dash;
            if(status.Type==rules.CarryObject && defensiveEffects.TryGetValue(StatusKey(d.DashObject,seat),out dash))
                swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=dash,Type=d.DashObject,Update=true,Companion=ids[status.Target]});
            if(status.Type==rules.SlamPushObject && defensiveEffects.TryGetValue(StatusKey(rules.SlamObject,seat),out dash))
                swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=dash,Type=rules.SlamObject,Update=true,SlamHit=true});
        };
    }
    void GuardImpact(int seat,bool reflected,Vector2 direction)
    {
        GameObjectId shield;
        if(!defensiveEffects.TryGetValue(StatusKey(rules.GuardObject,seat),out shield))return;
        var effect=NextEffect();
        swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=effect,Type=84456417,Owner=ids[seat],Target=ids[seat],
            ReflectImpact=reflected,ImpactHeading=direction,ServerSeconds=ServerSeconds});
        swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=shield,Type=rules.GuardObject,Update=true,
            ImpactEvent=effect,ReflectImpact=reflected});
        ExpireAfter(effect,15);
        Console.WriteLine("Bakko tick={0} owner={1} guard impact={2} event={3}",tick,seat,reflected?"reflect":"melee",effect);
    }
    void Redirect(NativeTrainingFrames.ArenaProjectile shot,StockBakkoDefense.Reflect guard,double seconds)
    {
        var normal=guard.Start-new StockBakkoCombat.Point(room.Movement.OriginForPeer(guard.Peer).X,room.Movement.OriginForPeer(guard.Peer).Y);
        if(room.Defense[guard.Peer]!=null){
        var shieldFacing=room.Defense[guard.Peer].Direction;
        var direction=normal.Length>.0001?normal*(1/normal.Length):shieldFacing;
        GuardImpact(guard.Peer,true,new Vector2((float)direction.X,(float)direction.Y));
        }
        launched.Add(new NativeTrainingFrames.ArenaProjectile{Object=shot.Object,Owner=ids[guard.Peer],Team=guard.Team,
            ProjectileType=shot.ProjectileType,AbilityType=shot.AbilityType,
            DireThorns=shot.DireThorns,Barrage=shot.Barrage,Redirect=true,ReflectSeconds=seconds,Start=new Vector2((float)guard.Start.X,(float)guard.Start.Y),
            Heading=new Vector2((float)guard.Heading.X,(float)guard.Heading.Y)});
    }
}

