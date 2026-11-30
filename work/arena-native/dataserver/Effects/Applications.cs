// Buff applications from retail data: which entity a cast object's / hit's buff goes to, when, and which constant gives its Duration.
// specs/effects-and-buffs.md section 2.1 (rules A1-A9) and outputs/Data host - effects gate.json "buffApplications" (v410 validation).
//
// BuffCatalog.ApplicationsFor(source) reads every GameObjectTypeId constant of the source row (own or inherited, Templates defaults
// excluded) that names a Buff descendant, and classifies it from the constant name, the source template and the buff row:
//   A1 not an application: names with "Resist" (ResistanceBuff/ResistingBuff/ResistedType = immunity relation), Upgrade*/Parent*/FFA*.
//   A2 Knockback: KnockbackType* -> enemies hit, Duration = KnockbackDuration<suffix>, magnitude KnockbackRange.
//   A3 conditional "TargetHasBuff": Reapply* (Fireball.ReapplyBuff refreshes an Ignite already on the target, 27/29 observed).
//   A4 conditional "Escalation": B is also named by the buff P that the same source applies (IceLance.DebuffType FrostDebuff whose
//      DebuffType is Frozen, so IceLance.StunDebuffType Frozen fires only at full frost; 0 Frozen in 24 IceLance applications).
//      A buff source that lists B both as DebuffType and ResistingBuff applies B at its threshold (FrostDebuff -> Frozen).
//   A5 reference, not an application: on a hit object (Projectile/Melee/Throw) a constant whose name contains the buff's own name and does
//      not end in Type/Id, for a buff applied elsewhere by another row (BashCombo.SpringBuff = consume Spring's buff on the owner).
//   A6 CastTriggeredBuff of a CastTriggeredEffect carrier: applied to the carrier's target when it casts; Duration from the carrier's
//      applier (SpiritRift.PanicBlockDuration 2); the carrier's own Duration from SpellBlockBuffDuration (0.5).
//   A7 recipient: name with Self/Owner/Caster, spell chains (SpellType, LaunchSpell, TriggerBuff, EndSpell, RecastBuff, CreateObject,
//      DelayBuff ...) and abilities -> Owner. Hostile buffs (IsDebuff, CC, slow, damage, hostile ResistanceTypeFlag bits) -> enemies
//      (hit target for Projectile/Melee, area occupants for Throw/AOEProjectile/PBAoE/AreaObject, pulses of friendly buffs living on
//      the owner, the carrier's own target for debuff sources). Friendly buffs -> owner for Melee and self-buff sources, ally hit target
//      for projectiles, allied area occupants (owner included) for areas; link buffs (row names itself, SpiritLink) -> hit ally + owner.
//   A8 trigger: Projectile/Melee OnHit, Throw/AOEProjectile OnLand, PBAoE OnSpawn, AreaObject OnPulse, friendly buff sources OnSpawn or
//      OnExpire (spell chains), Ability OnCast.
//   A9 Duration: the source constant derived from the constant name (DebuffType2 -> DebuffDuration2, HasteType -> HasteDuration,
//      FadingSnareBuffType -> FadingSnareBuffDuration, RecastBuff -> RecastDuration, FadingSnare -> FadingSnareDuration), else the
//      buff's own Duration, else the category names (StunDuration, SlowDuration, PanicDuration ... DebuffDuration, BuffDuration), else
//      the hit object's own Duration (SheepTrick.Duration 2.2 for SheepTrickDebuff).
using System;
using System.Collections.Generic;
using System.Linq;

namespace DataHost.Effects
{
    public enum Recipient { HitTarget, HitAlly, Owner, AreaEnemies, AreaAllies, AreaOccupants, CarrierTarget, HitAllyAndOwner, None }
    public enum ApplyTrigger { OnHit, OnLand, OnSpawn, OnPulse, OnExpire, OnCast, OnTargetCast, OnThreshold }
    public enum ApplyCondition { Always, TargetHasBuff, Escalation, Reference, NotAnApplication, Conditional }
    public enum SourceKind { Ability, Projectile, AOEProjectile, Melee, Throw, PBAoE, Area, SelfBuff, Debuff, Other }
    public enum DurationFrom { SourceConst, BuffDuration, CarrierApplierConst, None }

    /// <summary>One buff a source row applies (or names without applying), derived from data.</summary>
    public sealed class BuffApplication
    {
        public RetailType Source; public SourceKind Kind; public string ConstName; public RetailType BuffType; public BuffDef Def;
        public Recipient Recipient; public ApplyTrigger Trigger; public ApplyCondition Condition; public string Rule;
        public bool IsKnockback, Hostile;
        /// <summary>Where the spawned Duration comes from; DurationConst is the constant name on that row (read it through the loadout).</summary>
        public DurationFrom DurationFrom; public string DurationConst; public double Duration;
        /// <summary>For DurationFrom.CarrierApplierConst: names tried on the carrier's applier, in order.</summary>
        public string[] CarrierDurationNames=new string[0];
        /// <summary>Float constants of the source that parameterise the application (SlowFactor, HasteFactor, KnockbackRange, DebuffFrost ...).</summary>
        public List<string> MagnitudeConsts=new List<string>();
        public bool Unconditional{get{return Condition==ApplyCondition.Always;}}
        public bool Applies{get{return Condition!=ApplyCondition.NotAnApplication&&Condition!=ApplyCondition.Reference;}}
        public override string ToString(){return Source.Name+"."+ConstName+" -> "+BuffType.Name+" ["+Recipient+", "+Trigger+", "+Condition+"] dur="+DurationFrom+(DurationConst!=null?":"+DurationConst:"")+"="+Duration+" ("+Rule+")";}
    }

    public sealed partial class BuffCatalog
    {
        public const int KnockbackTemplateId=39;
        readonly Dictionary<int,List<BuffApplication>> appCache=new Dictionary<int,List<BuffApplication>>();
        Dictionary<int,List<KeyValuePair<RetailType,string>>> rawRefs;

        static readonly string[] SkipPrefixes={"Upgrade","Parent","AbilityType","FFA","EX","AimPreview"};
        static readonly string[] SkipContains={"Resilience","Disguise","Disrupted","Booster","FFAOverride"};
        static readonly string[] ChainNames={"SpellType","SpellObject","LaunchSpell","TriggerBuff","EndSpell","RecastBuff","CreateObject","SpawnSpell","DelayBuff","BuffAdded","CastObject","ChannelType","SpellToCreate"};
        static readonly string[] OnExpireNames={"SpellType","EndSpell","TriggerBuff","SpellObject"};
        const int HostileFlagBits=1|2|4|8|64|128|256|512|4096|16384;

        static int SafeId(RetailConst c){try{return RetailValue.TypeId(c.Value);}catch{return 0;}}

        /// <summary>Every (row, constant name) in the catalog that names the given type, Templates defaults excluded.</summary>
        public IReadOnlyList<KeyValuePair<RetailType,string>> RawReferences(int typeId)
        {
            if(rawRefs==null){
                rawRefs=new Dictionary<int,List<KeyValuePair<RetailType,string>>>();
                foreach(var o in Catalog.Types)foreach(var c in o.Consts.Values){
                    if(c.ValueType!="GameObjectTypeId"||IsTemplateDefault(c))continue;int id=SafeId(c);if(id==0)continue;
                    List<KeyValuePair<RetailType,string>> l;if(!rawRefs.TryGetValue(id,out l))rawRefs[id]=l=new List<KeyValuePair<RetailType,string>>();l.Add(new KeyValuePair<RetailType,string>(o,c.Name));
                }
            }
            List<KeyValuePair<RetailType,string>> r;return rawRefs.TryGetValue(typeId,out r)?(IReadOnlyList<KeyValuePair<RetailType,string>>)r:new KeyValuePair<RetailType,string>[0];
        }
        static bool IsTemplateDefault(RetailConst c){return c.Owner!=null&&(c.Owner.Path??"").StartsWith("Templates",StringComparison.Ordinal);}
        static bool Skipped(string n){return SkipPrefixes.Any(p=>n.StartsWith(p,StringComparison.Ordinal))||SkipContains.Any(s=>n.Contains(s));}

        public static SourceKind KindOf(RetailType t)
        {
            if(t.Is("Ability"))return SourceKind.Ability;
            if(t.Is("AOEProjectile"))return SourceKind.AOEProjectile;
            if(t.Is("Projectile"))return SourceKind.Projectile;
            if(t.Is("Melee"))return SourceKind.Melee;
            if(t.Is("Throw"))return SourceKind.Throw;
            if(t.Is("PBAoE"))return SourceKind.PBAoE;
            if(t.Is("AreaObject"))return SourceKind.Area;
            if(t.Is(BuffTemplateId))return IsHostileRow(t)?SourceKind.Debuff:SourceKind.SelfBuff;
            return SourceKind.Other;
        }
        static bool IsHostileRow(RetailType t){bool d=false;try{d=t.Bool("IsDebuff");}catch{}if(d)return true;int f=0;try{f=t.HasConst("ResistanceTypeFlag")?t.Enum("ResistanceTypeFlag").Value:0;}catch{}return (f&HostileFlagBits)!=0;}

        /// <summary>Hostile = goes to enemies (spec 3.1/3.2 categories plus IsDebuff).</summary>
        public bool IsHostile(BuffDef d)
        {
            if(d.Type.Is(KnockbackTemplateId))return true;
            bool deb=false;try{deb=d.Type.Bool("IsDebuff");}catch{}
            return deb||d.CC!=CCFlags.None||(d.Damage>0&&d.Healing<=0)||(d.ResistanceTypeFlag&HostileFlagBits)!=0
                ||d.Speed.Any(s=>s.FromSlowFactor||(s.Stack==ModStack.Multiplicative&&s.Value<1));
        }

        /// <summary>All buffs the source row names, classified (rules A1-A9). Cached per row.</summary>
        public IReadOnlyList<BuffApplication> ApplicationsFor(RetailType source)
        {
            if(source==null)return new BuffApplication[0];
            List<BuffApplication> res;if(appCache.TryGetValue(source.Id,out res))return res;
            res=new List<BuffApplication>();appCache[source.Id]=res;
            var kind=KindOf(source);
            // buff consts of this source (for the escalation rule)
            var buffConsts=new List<KeyValuePair<string,BuffDef>>();
            foreach(var c in source.Consts.Values){
                if(c.ValueType!="GameObjectTypeId"||IsTemplateDefault(c)||Skipped(c.Name))continue;
                var d=Get(SafeId(c));if(d!=null)buffConsts.Add(new KeyValuePair<string,BuffDef>(c.Name,d));
            }
            bool includeAllies=false;try{includeAllies=source.Bool("IncludeAllies");}catch{}
            foreach(var kv in buffConsts){
                string n=kv.Key;var d=kv.Value;
                var a=new BuffApplication{Source=source,Kind=kind,ConstName=n,BuffType=d.Type,Def=d,Hostile=IsHostile(d),IsKnockback=d.Type.Is(KnockbackTemplateId)||n.StartsWith("Knockback",StringComparison.Ordinal)};
                Classify(a,buffConsts,includeAllies);
                ResolveStatic(a);
                res.Add(a);
            }
            return res;
        }

        void Classify(BuffApplication a,List<KeyValuePair<string,BuffDef>> buffConsts,bool includeAllies)
        {
            string n=a.ConstName;var d=a.Def;var k=a.Kind;
            bool hitObj=k==SourceKind.Projectile||k==SourceKind.Melee||k==SourceKind.Throw||k==SourceKind.AOEProjectile;
            bool areaObj=k==SourceKind.Throw||k==SourceKind.AOEProjectile||k==SourceKind.PBAoE||k==SourceKind.Area;
            a.Trigger=k==SourceKind.Projectile||k==SourceKind.Melee?ApplyTrigger.OnHit:k==SourceKind.Throw||k==SourceKind.AOEProjectile?ApplyTrigger.OnLand
                :k==SourceKind.PBAoE?ApplyTrigger.OnSpawn:k==SourceKind.Area?ApplyTrigger.OnPulse:k==SourceKind.Ability?ApplyTrigger.OnCast:ApplyTrigger.OnSpawn;
            // A1
            if(n.Contains("Resist")){a.Condition=ApplyCondition.NotAnApplication;a.Recipient=Recipient.None;a.Rule="A1 resistance relation";return;}
            // A6
            if(n=="CastTriggeredBuff"){a.Recipient=Recipient.CarrierTarget;a.Trigger=ApplyTrigger.OnTargetCast;a.Condition=ApplyCondition.Conditional;a.Rule="A6 cast-triggered (carrier target casts)";return;}
            // A2
            if(a.IsKnockback){
                a.Recipient=k==SourceKind.Debuff?Recipient.CarrierTarget:areaObj||k==SourceKind.SelfBuff?Recipient.AreaEnemies:Recipient.HitTarget;
                if(k==SourceKind.SelfBuff||k==SourceKind.Debuff)a.Trigger=ApplyTrigger.OnSpawn;
                a.Condition=ApplyCondition.Always;a.Rule="A2 knockback";return;
            }
            // A3
            if(n.StartsWith("Reapply",StringComparison.Ordinal)){a.Condition=ApplyCondition.TargetHasBuff;a.Recipient=Recipient.HitTarget;a.Rule="A3 reapply (target already has the buff)";return;}
            // A4 threshold: a buff source naming B as both its debuff and its resisting buff
            if((k==SourceKind.Debuff||k==SourceKind.SelfBuff)&&a.Source.Consts.Values.Any(c=>c.Name.Contains("Resist")&&c.ValueType=="GameObjectTypeId"&&SafeId(c)==d.Id)){
                a.Condition=ApplyCondition.Escalation;a.Trigger=ApplyTrigger.OnThreshold;a.Recipient=Recipient.CarrierTarget;a.Rule="A4 threshold escalation of the carrier (resisting buff)";return;
            }
            // A4 escalation: another buff P applied by this source names B
            foreach(var p in buffConsts){
                if(p.Value==d||!a.Hostile||!IsHostile(p.Value)||p.Value.Type.Is(KnockbackTemplateId)||p.Key.Contains("Resist")||p.Key.StartsWith("Knockback",StringComparison.Ordinal))continue;
                if(p.Value.Type.Consts.Values.Any(c=>c.ValueType=="GameObjectTypeId"&&!IsTemplateDefault(c)&&!c.Name.Contains("Resist")&&!c.Name.StartsWith("Upgrade",StringComparison.Ordinal)&&SafeId(c)==d.Id)){
                    a.Condition=ApplyCondition.Escalation;a.Recipient=a.Hostile?Recipient.HitTarget:Recipient.Owner;a.Rule="A4 escalation of "+p.Value.Name+" ("+p.Key+")";return;
                }
            }
            // A5 bare-name reference on hit objects
            if(hitObj&&!n.EndsWith("Type",StringComparison.Ordinal)&&!n.EndsWith("Id",StringComparison.Ordinal)&&n.Contains(d.Name)
               &&RawReferences(d.Id).Any(r=>r.Key.Id!=a.Source.Id&&!r.Value.Contains("Resist")&&!r.Value.StartsWith("Upgrade",StringComparison.Ordinal)&&!r.Value.Contains(d.Name)&&(r.Value.EndsWith("Type",StringComparison.Ordinal)||r.Value=="CastObject")&&r.Key.Id!=d.Id)){
                a.Condition=ApplyCondition.Reference;a.Recipient=Recipient.Owner;a.Rule="A5 named reference (buff applied elsewhere; consume/requirement on the owner)";return;
            }
            // A5b sibling-spell buff: a hostile buff declared in another ability's folder of the same champion and applied there by a hit/area
            // object (HandOfCorruption.DebuffType, HandOfJudgement.DebuffType) is only checked/consumed by a hit object with a Bonus* payout (Shatter/Crush
            // BuffTypeCorruption/BuffTypeJudgement: BonusDamage/BonusHealing on marked targets). v409 replays: 51 HandOfCorruptionBuff and 28
            // HandOfJudgementBuff spawns, every one from a Hand projectile, none from a Shatter/Crush landing.
            if((hitObj||areaObj)&&a.Hostile&&SiblingSpellBuff(a.Source,d)){a.Condition=ApplyCondition.Reference;a.Recipient=Recipient.HitTarget;a.Rule="A5b sibling-spell buff (applied by another ability; checked/consumed here)";return;}
            // rite/illusion duplicates, wall-collision variants and cross-entity link/chain effects: never a character spawn on a plain hit in v410
            a.Condition=n.Contains("Catalyst")||n.Contains("Duplicate")||n.Contains("WallCollision")||(n.Contains("Link")||n.Contains("Chain"))&&d.Id!=a.Source.Id?ApplyCondition.Conditional:ApplyCondition.Always;
            // A7 recipient
            bool selfName=n.Contains("Self")||n.Contains("Owner")||n.Contains("Caster");
            bool chain=ChainNames.Any(c=>n.StartsWith(c,StringComparison.Ordinal)||n==c);
            bool link=d.Type.Consts.Values.Any(c=>c.ValueType=="GameObjectTypeId"&&!IsTemplateDefault(c)&&SafeId(c)==d.Id);
            if(k==SourceKind.Ability){a.Recipient=Recipient.Owner;a.Rule="A7 ability cast object";}
            else if(selfName){a.Recipient=Recipient.Owner;a.Rule="A7 self-named constant";}
            else if(chain){a.Recipient=Recipient.Owner;a.Rule="A7 spell chain";if((k==SourceKind.SelfBuff||k==SourceKind.Debuff)&&OnExpireNames.Any(c=>n.StartsWith(c,StringComparison.Ordinal)))a.Trigger=ApplyTrigger.OnExpire;}
            else if(a.Hostile){
                if(k==SourceKind.Debuff){a.Recipient=Recipient.CarrierTarget;a.Rule="A7 hostile from a debuff: its own target";}
                else if(k==SourceKind.SelfBuff||k==SourceKind.Other){a.Recipient=includeAllies?Recipient.AreaOccupants:Recipient.AreaEnemies;a.Trigger=ApplyTrigger.OnPulse;a.Rule="A7 hostile pulse of a buff on the owner";}
                else if(areaObj){a.Recipient=Recipient.AreaEnemies;a.Rule="A7 hostile area";}
                else{a.Recipient=Recipient.HitTarget;a.Rule="A7 hostile hit";}
            }
            else{
                if(link&&(hitObj||areaObj||d.Id==a.Source.Id)){a.Recipient=Recipient.HitAllyAndOwner;a.Rule="A7 link buff (hit ally + owner)";}
                else if(k==SourceKind.Melee){a.Recipient=Recipient.Owner;a.Rule="A7 friendly from melee: owner";}
                else if(k==SourceKind.Projectile){a.Recipient=Recipient.HitAlly;a.Rule="A7 friendly projectile: ally hit";}
                else if(areaObj||k==SourceKind.Other){a.Recipient=Recipient.AreaAllies;a.Rule="A7 friendly area: allied occupants incl. owner";}
                else if(a.Source.Is("Dash")){a.Recipient=Recipient.AreaAllies;a.Rule="A7 friendly from a dash: owner + allies reached";}
                else{a.Recipient=Recipient.Owner;a.Rule="A7 friendly from a buff: owner";}
            }
        }

        static string Champion(RetailType t){var p=(t.Path??"").Split('\\');return p.Length>1&&p[0]=="Characters"?p[1]:null;}
        bool SiblingSpellBuff(RetailType src,BuffDef d)
        {
            var bp=d.Type.Path??"";var champ=Champion(src);
            // the source pays out on marked targets (Shatter/Crush BonusDamage, BonusHealing); without such a payout the sibling buff is a real
            // application (ThornBarrageProjectile Barbs, ScatterProjectile MothDebuff, SludgeSpit Toxin ...)
            if(!src.Consts.Values.Any(c=>c.ValueType=="Float"&&c.Owner.IsCharacterPath&&c.Name.StartsWith("Bonus",StringComparison.Ordinal)&&!c.Name.EndsWith("Duration",StringComparison.Ordinal)))return false;
            if(champ==null||Champion(d.Type)!=champ||bp==(src.Path??"")||bp.EndsWith("\\Upgrades",StringComparison.Ordinal))return false;
            return RawReferences(d.Id).Any(r=>r.Key.Id!=src.Id&&r.Key.Id!=d.Id&&(r.Key.Path??"")==bp&&r.Value.EndsWith("Type",StringComparison.Ordinal)&&!r.Value.Contains("Resist")
                &&KindOf(r.Key)!=SourceKind.Other&&KindOf(r.Key)!=SourceKind.Ability&&KindOf(r.Key)!=SourceKind.SelfBuff&&KindOf(r.Key)!=SourceKind.Debuff);
        }

        // ---------------- A9 duration ----------------
        static string StripDigits(string n,out string digits){int i=n.Length;while(i>0&&char.IsDigit(n[i-1]))i--;digits=n.Substring(i);return n.Substring(0,i);}
        /// <summary>Duration constant names derived from the applying constant's name, most specific first.</summary>
        public static IEnumerable<string> DerivedDurationNames(string constName)
        {
            string dg;var s=StripDigits(constName,out dg);
            int ti=s.LastIndexOf("Type",StringComparison.Ordinal);
            if(ti>0){yield return s.Substring(0,ti)+"Duration"+s.Substring(ti+4)+dg;if(dg!="")yield return s.Substring(0,ti)+"Duration"+dg;}
            yield return s+"Duration"+dg;
            foreach(var suf in new[]{"Type","Id","Debuff","Buff","Spell","Object"})
                if(s.EndsWith(suf,StringComparison.Ordinal)&&s.Length>suf.Length){var st=s.Substring(0,s.Length-suf.Length);yield return st+"Duration"+dg;
                    foreach(var suf2 in new[]{"Debuff","Buff"})if(st.EndsWith(suf2,StringComparison.Ordinal)&&st.Length>suf2.Length)yield return st.Substring(0,st.Length-suf2.Length)+"Duration"+dg;}
        }
        /// <summary>Category names by buff kind (B3), on the applier.</summary>
        public static IEnumerable<string> CategoryDurationNames(BuffDef d)
        {
            foreach(var n in DurationNames(d))if(n!="DebuffDuration"&&n!="BuffDuration")yield return n;
            int f=d.ResistanceTypeFlag;
            // spell block carriers (CastTriggeredEffect): ChargedBolt/TazerProjectile name it SilenceBlockBuffDuration (v409: ChargedBoltSpellBlock 12/12
            // = 0.25, TazerSpellBlock 52/52 = 0.5); SilenceBlockDuration is the triggered Silence's own duration, not the carrier's
            if((f&16)!=0){yield return "SpellBlockBuffDuration";yield return "SilenceBlockBuffDuration";yield return "SpellBlockDuration";}
            if((f&1)!=0)yield return "StunDuration";   // stun-resisted CC without a Stun base (Incapacitate: TendonSwing.StunDuration 2.3, v409 4/4)
            if((f&128)!=0){yield return "PanicDuration";yield return "FearDuration";}
            if((f&256)!=0||(f&512)!=0){yield return "SilenceDuration";yield return "PolymorphDuration";}
            if((f&4096)!=0)yield return "BlindDuration";
            if((f&8)!=0)yield return "WeakenDuration";
            if((f&4)!=0){yield return "SlowDuration";yield return "RootDuration";}
            bool deb=false;try{deb=d.Type.Bool("IsDebuff");}catch{}
            if(deb){yield return "DebuffDuration";yield return "BuffDuration";}else{yield return "BuffDuration";yield return "DebuffDuration";}
        }
        static bool PosConst(RetailType t,string n,out double v){v=0;RetailConst c;if(t==null||!t.TryConst(n,out c)||c.ValueType!="Float"||IsTemplateDefault(c))return false;try{v=t.Float(n);}catch{return false;}return v>0;}

        void ResolveStatic(BuffApplication a)
        {
            var s=a.Source;var d=a.Def;double v;
            if(a.Trigger==ApplyTrigger.OnTargetCast){
                a.DurationFrom=DurationFrom.CarrierApplierConst;a.CarrierDurationNames=CategoryDurationNames(d).Concat(new[]{d.Type.Name+"Duration"}).Distinct().ToArray();
                if(d.HasOwnDuration){a.DurationFrom=DurationFrom.BuffDuration;a.Duration=d.Duration;}
                return;
            }
            if(a.IsKnockback){foreach(var n in DerivedDurationNames(a.ConstName).Concat(new[]{"KnockbackDuration","KnockbackBaseDuration"}))if(PosConst(s,n,out v)){Set(a,DurationFrom.SourceConst,n,v);goto mags;}}
            if(!d.DestroyAfterDuration&&d.Type.HasConst("MaxFrost")){Set(a,DurationFrom.BuffDuration,"MaxFrost",d.Type.Float("MaxFrost"));goto mags;}   // meter buff: Duration carries the meter maximum (FrostDebuff 83/83)
            if(!d.DestroyAfterDuration&&s.Is("Channeling")){a.DurationFrom=DurationFrom.None;a.DurationConst=null;a.Duration=0;goto mags;}             // lives with the channel: spawned Duration 0 (AstralBuff 39/39, AstralSelfBuff 17/17)
            // specific derived names first (HasteDuration, WeakenDuration, DebuffDuration2, FadingSnareBuffDuration, RecastDuration), then the buff's
            // own Duration, then the generic BuffDuration/DebuffDuration (ElectricShield.BuffDuration is not Static's Duration: Static 3 = own)
            foreach(var n in DerivedDurationNames(a.ConstName))if(n!="BuffDuration"&&n!="DebuffDuration"&&PosConst(s,n,out v)){Set(a,DurationFrom.SourceConst,n,v);goto mags;}
            if(d.HasOwnDuration){Set(a,DurationFrom.BuffDuration,"Duration",d.Duration);goto mags;}
            foreach(var n in DerivedDurationNames(a.ConstName))if(PosConst(s,n,out v)){Set(a,DurationFrom.SourceConst,n,v);goto mags;}
            foreach(var n in CategoryDurationNames(d))if(PosConst(s,n,out v)){Set(a,DurationFrom.SourceConst,n,v);goto mags;}
            if((a.Kind==SourceKind.Throw||a.Kind==SourceKind.Projectile||a.Kind==SourceKind.Melee)&&PosConst(s,"Duration",out v)){Set(a,DurationFrom.SourceConst,"Duration",v);goto mags;}
            if(d.Duration>0)Set(a,DurationFrom.BuffDuration,"Duration",d.Duration);else a.DurationFrom=DurationFrom.None;
          mags:
            string dg;var stem=StripDigits(a.ConstName,out dg);
            foreach(var suf in new[]{"Type","Id"})if(stem.EndsWith(suf,StringComparison.Ordinal))stem=stem.Substring(0,stem.Length-suf.Length);
            foreach(var c in s.Consts.Values){
                if(c.ValueType!="Float"||IsTemplateDefault(c)||c.Name==a.DurationConst)continue;
                bool kindName=c.Name=="SlowFactor"&&a.Def.Type.Is("Slow")||c.Name=="HasteFactor"&&(a.Def.HasteFromApplier||a.Def.Speed.Count==0&&!a.Hostile)||c.Name=="KnockbackRange"&&a.IsKnockback
                    ||c.Name=="Frost"&&a.Def.Type.HasConst("MaxFrost");
                bool stemName=stem.Length>=4&&c.Name.StartsWith(stem,StringComparison.Ordinal)&&!c.Name.EndsWith("Duration"+dg,StringComparison.Ordinal)&&(dg==""||c.Name.EndsWith(dg,StringComparison.Ordinal));
                if(kindName||stemName)a.MagnitudeConsts.Add(c.Name);
            }
        }
        static void Set(BuffApplication a,DurationFrom f,string n,double v){a.DurationFrom=f;a.DurationConst=n;a.Duration=v;}

        /// <summary>Spawned Duration for an application. carrierApplier: the row that applied the carrier (A6 only).</summary>
        public double ResolveDuration(BuffApplication a,RetailType carrierApplier,out string source)
        {
            if(a.DurationFrom==DurationFrom.CarrierApplierConst){
                double v;
                if(carrierApplier!=null)foreach(var n in a.CarrierDurationNames)if(PosConst(carrierApplier,n,out v)){source=carrierApplier.Name+"."+n;return v;}
                source="own Duration (fallback)";return a.Def.Duration;
            }
            source=a.DurationFrom==DurationFrom.BuffDuration?a.Def.Name+".Duration":a.DurationFrom==DurationFrom.SourceConst?a.Source.Name+"."+a.DurationConst:"none";
            return a.Duration;
        }

        /// <summary>Rite specialisation: buff row b replaces a (SoulEssenceSpellPanic for SpellPanic): b derives from a or b's name ends with a's.</summary>
        public static bool Specializes(RetailType b,RetailType a){return b!=null&&a!=null&&b.Id!=a.Id&&(b.Is(a.Id)||b.Name.EndsWith(a.Name,StringComparison.Ordinal));}
        /// <summary>Applications of buff type buffId the source applies (Applies only), most direct first.</summary>
        public IEnumerable<BuffApplication> ApplicationsOf(RetailType source,int buffId){return ApplicationsFor(source).Where(x=>x.BuffType.Id==buffId&&x.Applies).OrderBy(x=>(int)x.Condition);}

        /// <summary>Does recipient r admit a champion of relation rel ("self", "ally", "enemy") to the owner?</summary>
        public static bool Admits(Recipient r,string rel)
        {
            switch(r){
                case Recipient.Owner:return rel=="self";
                case Recipient.HitTarget:case Recipient.AreaEnemies:case Recipient.CarrierTarget:return rel=="enemy";
                case Recipient.HitAlly:return rel=="ally";
                case Recipient.AreaAllies:case Recipient.HitAllyAndOwner:return rel=="ally"||rel=="self";
                case Recipient.AreaOccupants:return rel=="ally"||rel=="enemy";
            }
            return false;
        }
    }
}
