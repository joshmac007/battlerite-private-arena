// Resend rules of the private host's legacy writers, as the World adapter must apply them in byte mode.
// The old writers send some fields every tick even when unchanged (combat/ArenaStockFrames.cs:90-145,
// ArenaWriteVitalsEntry). A delta World omits them; byte mode Touch()es them.
//
//   Always   - sent on every hero update (Health, Energy).
//   WhenSet  - sent on every hero update while the host's optional value is set (vitals.X.HasValue,
//              Cast != null, Life != null, ...). Offline (a1) "set" is read from the recording's present
//              bits; live (a2/b) the hook reads the host's own state.
using System.Collections.Generic;

namespace DataHost.Host
{
    static class HostRules
    {
        public static readonly string[] HeroAlways={"Health","Energy"};
        public static readonly string[] HeroWhenSet={
            "IsDead","TimeOfDeath","DeathForceStrength","DeathOriginPosition","DeathOwner","DeathOriginType",
            "MaxRecoveryHealth","Shield","IsMovementControlled","IsMovementImpaired","IsTravelling","IsImmaterial","IsUnHitable",
            "MovementSpeed","VisionRange","ChannelObject","ChannelPercent","Rage","LastCommandTime","AimDirectionOffset",
            "CastingAbilityIndex","CastingAbilityType","IsCasting","CastingAbilityIsCasting","IsPostCasting","CastingAbilityIsPostCasting",
            "CastingAbilityCastTime","CastingAbilityPostCastTime","LastClientCastCounter","AbilityCastCount"};

        // Non-hero legacy writers with per-tick resends (found by ShadowReplay delta mode).
        public static readonly Dictionary<string,string[]> ByType=new Dictionary<string,string[]>{
            {"FrostDebuff",new[]{"FrostFactor"}},
            // ArenaRune (combat/ArenaStockFrames.cs ArenaWriteSwing): rune state every tick
            {"RiteOfBonesObject",new[]{"IsMovementControlled","IsTravelling","Health","Position","LastPosition"}},
            {"ThunderClap",new[]{"Direction"}},
            {"SpiritGuideRecastMoveBuff",new[]{"Direction"}},
            // HUD projection (rules/ArenaHudProjection.cs): pre-encoded phase / arena entries resend their full field list
            {"RoundPhase",new[]{"IsRoundEnding","TimeIntoRoundEnding"}},
            {"Arena",new[]{"TeamSize","RoundTime","Team1Score","Team2Score","RoundsToWin","LastWinningTeam","HUDHide","Team1Characters","Team2Characters","CurrentRound","KeepEverythingAtSpawn","CurrentPhase"}},
            // Init frame: the user rows are re-sent (permuted per recipient) with Team and Character
            {"UserGameData",new[]{"Team","Character"}},
            // Owner kit cooldown deltas (bootstrap/ArenaOwnerKits.cs): nested ability tables re-sent
            {"AbilityStateSystem",new[]{"Abilities","AbilitySlots"}}};
        static readonly Dictionary<ObjectSchema,int[]> cache=new Dictionary<ObjectSchema,int[]>();
        public static bool IsHero(ObjectSchema s){return s.SlotOf("Health")>=0 && s.SlotOf("CastingAbilityIndex")>=0 && s.SlotOf("Energy")>=0;}

        // Slots the legacy writer may resend unchanged for this entity (offline: filtered by the recording).
        public static IEnumerable<int> ForcedSlots(Entity e,bool local)
        {
            int[] slots;
            lock(cache){
                if(!cache.TryGetValue(e.Schema,out slots)){
                    var l=new List<int>();
                    if(IsHero(e.Schema))foreach(var n in HeroAlways)AddSlot(e.Schema,n,l);
                    if(IsHero(e.Schema))foreach(var n in HeroWhenSet)AddSlot(e.Schema,n,l);
                    string[] extra;if(e.Schema.Name!=null && ByType.TryGetValue(e.Schema.Name,out extra))foreach(var n in extra)AddSlot(e.Schema,n,l);
                    cache[e.Schema]=slots=l.ToArray();
                }
            }
            return slots;
        }
        static void AddSlot(ObjectSchema s,string name,List<int> l){int i=s.SlotOf(name);if(i>=0)l.Add(i);}
    }
}

