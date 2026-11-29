using System;
using System.Collections.Generic;
using System.Globalization;
using MathCore;
using Gameplay.GameObjects;
using Point=StockBakkoCombat.Point;
using Record=System.Collections.Generic.Dictionary<string,object>;

internal sealed partial class TeamArenaWorld
{
    internal sealed class PrestigeRules
    {
        public int Ability,Throw,Image,Text,Cost,Health,Left,Right,Push;
        public double Cast,Post,Cooldown,Duration,MinRange,MaxRange,PushRadius,PushRange,PushTime,SpellRadius;
        public static PrestigeRules Load(Dictionary<int,Record> rows){
            Func<int,string,string> field=(id,key)=>StockBakkoRules.Find(rows,id,"Constants",key);
            Func<int,string,int> link=(id,key)=>int.Parse(field(id,key),CultureInfo.InvariantCulture);
            Func<int,string,double> val=(id,key)=>double.Parse(field(id,key),CultureInfo.InvariantCulture);
            int hero=(int)ArenaChampion.Zander,ability=link(hero,"Ability7"),cast=link(ability,"CastObject"),image=link(cast,"CreateObject");
            int cards=link(link(image,"Ability1"),"CastObject");
            return new PrestigeRules{Ability=ability,Throw=cast,Image=image,Text=link(image,"TextBuff"),Cost=link(ability,"EnergyCost"),
                Cast=val(ability,"CastTime"),Post=val(ability,"PostCastTime"),Cooldown=val(ability,"Cooldown"),Duration=val(image,"Duration"),
                Health=link(image,"MaxHealth"),SpellRadius=double.Parse(StockBakkoRules.Find(rows,image,"States","SpellCollisionRadius"),CultureInfo.InvariantCulture),
                MinRange=val(cast,"MinRange"),MaxRange=val(cast,"MaxRange"),
                Left=link(cards,"DuplicateProjectileLeft"),Right=link(cards,"DuplicateProjectileRight"),
                Push=link(image,"KnockbackType"),PushRange=val(image,"KnockbackRange"),PushRadius=val(image,"KnocbackRadius"),PushTime=val(image,"KnockbackDuration")};
        }
    }
    internal sealed class PrestigeCast
    {
        public bool Winding,Pending,Alive,TextActive;
        public int Ready,Release,CopySlot;
        public double Started,PostUntil,Expires;
        public Vector2 Origin,Position,Heading;
        public ImageBody Body;
    }
    internal sealed class ImageBody
    {
        public int Owner;
        public double Health;
        public GameObjectId NetworkId;
    }
    // Keep the particular summon in the contact. A replacement from the same player gets a new native ID.
    ImageBody ClosestPrestige(Point start,Point direction,double length,double radius,ImageBody emitter,ref double nearest,int? excludedTeam=null){
        ImageBody result=null;
        foreach(var caster in Mirrors){
            if(caster==null)continue;
            var p=caster.Prestige;
            if(!p.Alive || p.Body==emitter || excludedTeam==teams[p.Body.Owner])continue;
            double hit=StockBakkoDefense.Contact(start,direction,length,radius+mirrorRules.Prestige.SpellRadius,FromNative(p.Position));
            if(hit<nearest){nearest=hit;result=p.Body;}
        }
        return result;
    }
    void ChangeImageHealth(ImageBody body,double change){
        int seat=body.Owner;var p=Mirrors[seat].Prestige;var r=mirrorRules.Prestige;
        if(!p.Alive || body!=p.Body)return;
        double next=Math.Max(0,Math.Min(r.Health,body.Health+change));
        if(next==body.Health)return;
        body.Health=next;
        if(next==0)EndPrestige(seat);
        else if(MirrorUpdated!=null)MirrorUpdated(seat,r.Image);
    }
    void ReleasePrestige(int seat,int tick,double clock){
        var c=Mirrors[seat];var p=c.Prestige;var r=mirrorRules.Prestige;
        p.Winding=false;
        if(!Vitals.TrySpendEnergy(seat,r.Cost))return;
        if(p.Alive)EndPrestige(seat);
        p.Release=tick;p.Ready=tick+LeapTicks(r.Cooldown);p.PostUntil=clock+r.Post;p.Pending=true;
        p.Origin=Movement.OriginForPeer(seat);p.Heading=c.Heading;
        var destination=p.Origin+p.Heading*(float)Math.Max(r.MinRange,Math.Min(r.MaxRange,c.CursorRange));
        p.Position=Movement.TravelEndpoint(seat,destination);
        if(MirrorCreated!=null)MirrorCreated(seat,r.Throw);
    }
    void EndPrestige(int seat){
        var p=Mirrors[seat].Prestige;var r=mirrorRules.Prestige;
        if(p.TextActive && MirrorRemoved!=null)MirrorRemoved(seat,r.Text);
        if(MirrorRemoved!=null)MirrorRemoved(seat,r.Image);
        p.Alive=false;p.TextActive=false;p.CopySlot=0;p.Body=null;
    }
    void AdvancePrestigeImage(int seat,int tick,double clock){
        var c=Mirrors[seat];var p=c.Prestige;var r=mirrorRules.Prestige;
        if(p.Pending && tick>p.Release){
            p.Pending=false;p.Alive=true;p.TextActive=true;p.Expires=clock+r.Duration;
            p.Body=new ImageBody{Owner=seat,Health=r.Health};
            if(MirrorRemoved!=null)MirrorRemoved(seat,r.Throw);
            if(MirrorCreated!=null){MirrorCreated(seat,r.Image);MirrorCreated(seat,r.Text);}
            for(int target=0;target<teams.Length;target++){
                if(teams[seat]==teams[target] || !IsAlive(target) || Untargetable(target))continue;
                var delta=Movement.OriginForPeer(target)-p.Position;
                if(delta.Length()>r.PushRadius+Combat[target].Radius)continue;
                AshkaKnockback(seat,target,delta.LengthSquared()>.000001?delta.Normalized:p.Heading,r.Push,r.Ability,r.PushRange,r.PushTime);
            }
        }
        if(!p.Alive || clock+.000001<p.Expires)return;
        if(p.TextActive && MirrorRemoved!=null)MirrorRemoved(seat,r.Text);
        p.TextActive=false;
        if(p.CopySlot==0 || !c.CardWinding && clock+.000001>=c.CardPostUntil)EndPrestige(seat);
    }
    Vector2 AimPrestige(int seat){
        var c=Mirrors[seat];var p=c.Prestige;
        var delta=Movement.OriginForPeer(seat)+c.Heading*c.CursorRange-p.Position;
        p.Heading=delta.LengthSquared()>.000001f?delta.Normalized:c.Heading;
        if(MirrorUpdated!=null)MirrorUpdated(seat,mirrorRules.Prestige.Image);
        return p.Heading;
    }
}
