using System;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

// Samples held native buttons against the last fully observed match tick.
// The existing native input sender serializes these through the usual control stream.
internal static class VesperOffenseInput
{
    public static readonly string Mode=CommandLineMode();
    public static bool Enabled { get { return Mode!=null; } }
    static int receivedCall=-1;
    public static bool UsesKitWarmup(string mode) { return mode=="illaoi-kit" || mode=="illaoi-landing" || mode=="illaoi-flow" || mode=="illaoi-movement" || mode=="illaoi-spirit" || mode=="illaoi-vessel" || mode=="illaoi-readability"; }
    static bool spiritLineTapped,spiritStrikeTapped;

    public static void ObserveIllaoiCue(VesperCue cue)
    {
        if(cue.Actor==200 && cue.Kind==VesperCue.Action.IdolCall) receivedCall=cue.Tick;
    }

    static string CommandLineMode()
    {
        var args=Environment.GetCommandLineArgs();
        int index=Array.IndexOf(args,"-simulateVesperOffense");
        if(index<0 || index+1>=args.Length) return null;
        string mode=args[index+1];
        return mode=="echo" || mode=="gate" || mode=="duel" || mode=="knell" || (mode=="illaoi" || UsesKitWarmup(mode)) ? mode : null;
    }

    static bool Hold(int age,int firstTick) { return age>=firstTick && age<firstTick+9; }

    static void AimAt(ref ClientInputData data,Vector2 point,Vector2 origin)
    {
        var ray=point-origin;
        data.AimLength=ray.Length();
        data.AimDirection=data.AimLength>.0001f ? ray.Normalized : new Vector2(0f,1f);
    }

    static void WalkToward(ref ClientInputData data,Vector2 destination,Vector2 position)
    {
        var delta=destination-position;
        float distance=delta.Length();
        if(distance<.06f) return;
        data.InputDirection=distance>1f ? delta.Normalized : delta;
        data.LocalSpaceInputDirection=data.InputDirection;
        data.InputFlags|=InputFlags.Move;
    }

    static void Illaoi(int age,int startTick,int owner,Vector2 position,ref ClientInputData data)
    {
        var start=new Vector2(2f,0f);
        if(owner==200) {
            AimAt(ref data,start,position);
            data.HoveredGameObject=new GameObjectId(202,1);
            if(Hold(age,5)) data.InputFlags=InputFlags.Ability1;
            if(Hold(age,34) || Hold(age,168) || Hold(age,304) || Hold(age,438) || Hold(age,570)) data.InputFlags=InputFlags.Ability4;
            if(age>=680 && age<=960 && (age-680)%23<9) data.InputFlags=InputFlags.Ability1;
            return;
        }
        AimAt(ref data,new Vector2(0f,0f),position);
        data.HoveredGameObject=new GameObjectId(200,1);
        if(Hold(age,8)) data.InputFlags=InputFlags.Ability1;
        if(age>=49 && age<70) WalkToward(ref data,new Vector2(4f,0f),position);
        if((age>=78 && age<154) || (age>=214 && age<293) || (age>=356 && age<425) || (age>=617 && age<675))
            WalkToward(ref data,start,position);
        if(Hold(age,173)) {
            // On the retail Training plane the side wall is at +60 degrees.
            // Leave the idol lane while staying in the approaching tentacle lane.
            data.AimDirection=new Vector2(.5f,.8660254f);
            data.AimLength=1.75f;
            data.InputFlags=InputFlags.Ability3;
        }
        if(Hold(age,309)) {
            data.AimDirection=new Vector2(0f,1f);
            data.AimLength=3f;
            data.InputFlags=InputFlags.Ability3;
        }
        // For the fourth cast Vesper holds the locked crossing through both impacts.
        // On the fifth, movement starts after the actual telegraph has been received.
        if(receivedCall>=startTick+540 && age>=540 && age<611)
            WalkToward(ref data,new Vector2(2f,-4f),position);
    }

    static void IllaoiFlow(int age,int owner,Vector2 position,ref ClientInputData data)
    {
        if(owner==202) {
            data.HoveredGameObject=new GameObjectId(200,1);
            AimAt(ref data,new Vector2(age<60 ? .55f : 4f,0f),position);
            if((age>=12 && age<29) || (age>=101 && age<118)) data.InputFlags=InputFlags.Ability1;
            return;
        }
        data.HoveredGameObject=new GameObjectId(202,1);
        AimAt(ref data,new Vector2(2f,0f),position);
        if(age>=1 && age<30) WalkToward(ref data,new Vector2(.55f,0f),position);
        // Press Q and then Space four ticks before their preceding contacts.
        // Overlapping M1 and Q allows the native sender to deliver both edges.
        if(age>=42 && age<55) data.InputFlags|=InputFlags.Ability1;
        if(age>=48 && age<60) data.InputFlags|=InputFlags.Ability4;
        if(age>=60 && age<76) {
            data.AimDirection=new Vector2(1f,0f);
            data.AimLength=3.45f;
            data.InputFlags=InputFlags.Ability3;
        }
        if(age>=98 && age<113) data.InputFlags=InputFlags.Ability5;
        if(age>=129 && age<146) data.InputFlags=InputFlags.Ability1;
        if(age>=142 && age<190) WalkToward(ref data,new Vector2(4f,1.7f),position);
    }

    public static void Apply(string mode,int tick,int start,int owner,Vector2 position,ref ClientInputData data)
    {
        data.InputFlags=InputFlags.None;
        data.InputDirection=new Vector2(0f,0f);
        data.LocalSpaceInputDirection=data.InputDirection;
        data.AimDirectionOffset=data.InputDirection;
        data.AimLengthOffset=0f;
        data.HoveredGameObject=default(GameObjectId);
        if(owner!=200 && owner!=202) return;
        if(start<0 || tick<start) {
            // Keep the normal native command sender observable while the runner
            // waits for BOTH real input samplers. Stop never moves or casts.
            if(UsesKitWarmup(mode) && tick>=0 && (tick/12)%2==0) data.InputFlags=InputFlags.Stop;
            return;
        }
        int age=tick-start;
        if(mode=="illaoi-movement") {
            if(owner==200) {
                // Fixed button holds mimic a player. No waypoint correction.
                var direction=new Vector2();
                if(age>=8 && age<26) direction=new Vector2(-1f,0f);
                if(age>=42 && age<65) direction=new Vector2(1f,0f);
                if(age>=65 && age<95) direction=new Vector2(0f,1f);
                if(age>=95 && age<119) direction=new Vector2(0f,-1f);
                if(direction.Length()>.1f) {
                    data.InputDirection=data.LocalSpaceInputDirection=direction;
                    data.InputFlags=InputFlags.Move;
                }
                if(age>=144 && age<160) {
                    data.AimDirection=new Vector2(-1f,0f);
                    data.AimLength=3.45f;
                    data.InputFlags=InputFlags.Ability3;
                }
            }
        } else if(mode=="illaoi-spirit") {
            if(owner==202) {
                if(age>=44 && age<100) WalkToward(ref data,new Vector2(4.65f,1.55f),position);
                return;
            }
            // Aim west on every ordinary sample. Each tap gets exactly one
            // frame at the original eastward target before the cursor flicks.
            AimAt(ref data,new Vector2(-5f,0f),position);
            if(age>=12 && !spiritLineTapped) {
                spiritLineTapped=true;
                AimAt(ref data,new Vector2(2f,0f),position);
                data.HoveredGameObject=new GameObjectId(202,1);
                data.InputFlags=InputFlags.Ability2;
            }
            if(age>=44 && age<90) WalkToward(ref data,new Vector2(1.05f,-.7f),position);
            if(age>=102 && !spiritStrikeTapped) {
                spiritStrikeTapped=true;
                AimAt(ref data,new Vector2(2f,0f),position);
                data.InputFlags=InputFlags.Ability1;
            }
        } else if(mode=="illaoi-readability") {
            IllaoiKitInput.ApplyReadability(age,owner,position,ref data);
        } else if(mode=="illaoi-vessel") {
            IllaoiKitInput.ApplyVessel(age,owner,position,ref data);
        } else if(mode=="illaoi-flow") {
            IllaoiFlow(age,owner,position,ref data);
        } else if(mode=="illaoi-landing") {
            if(owner==200 && ((age>=16 && age<33) || (age>=158 && age<175))) {
                data.HoveredGameObject=new GameObjectId(202,1);
                data.AimDirection=new Vector2(1f,0f);
                data.AimLength=age<100 ? 2f : 3.45f;
                data.InputFlags=InputFlags.Ability3;
            }
        } else if(mode=="illaoi-kit") { IllaoiKitInput.Apply(age,owner,position,ref data); } else if(mode=="illaoi") {
            Illaoi(age,start,owner,position,ref data);
        } else if(mode=="knell" && owner==200) {
            // Private Training: prove a non-default cursor placement and a
            // voluntarily interrupted, three-mark finisher on the shared dummy.
            if(age<17) {
                AimAt(ref data,new Vector2(1.25f,0f),position);
                if(Hold(age,4)) data.InputFlags=InputFlags.Ability2;
            } else {
                data.HoveredGameObject=new GameObjectId(201,1);
                AimAt(ref data,new Vector2(0f,4f),position);
                if(Hold(age,22) || Hold(age,48) || Hold(age,74)) data.InputFlags=InputFlags.Ability1;
                if(age>=103 && age<109 || Hold(age,139) || Hold(age,183)) data.InputFlags=InputFlags.Ability7;
                if(Hold(age,109)) data.InputFlags=InputFlags.Interrupt;
            }
        } else if(mode=="duel") {
            if(owner==202) {
                AimAt(ref data,new Vector2(0f,0f),position);
                data.HoveredGameObject=new GameObjectId(200,1);
                if(Hold(age,6)) {
                    data.HoveredGameObject=new GameObjectId(202,1);
                    data.InputFlags=InputFlags.Ability5|InputFlags.SelfCast;
                } else if(Hold(age,36)) data.InputFlags=InputFlags.Ability1;
                else if(Hold(age,60)) {
                    data.AimDirection=new Vector2(0f,1f);
                    data.AimLength=2f;
                    data.InputFlags=InputFlags.Ability3;
                }
            } else {
                // The shot at +73 follows the old position after the opponent dashes.
                // All later attacks retarget the champion's destination.
                AimAt(ref data,new Vector2(2f,age<90 ? 0f : 2f),position);
                data.HoveredGameObject=new GameObjectId(202,1);
                if(Hold(age,12) || Hold(age,73) || Hold(age,415) || Hold(age,441))
                    data.InputFlags=InputFlags.Ability1;
                for(int combo=0;combo<3;combo++) {
                    int first=100+105*combo;
                    if(Hold(age,first) || Hold(age,first+25) || Hold(age,first+50)) data.InputFlags=InputFlags.Ability1;
                    if(Hold(age,first+76)) data.InputFlags=InputFlags.Ability7;
                }
            }
        } else if(mode=="echo") {
            // Both players step north. Only the owner with Aftertone can use
            // Space to return while the ordinary dash remains on cooldown.
            data.AimDirection=new Vector2(0f,1f);
            data.AimLength=5.5f;
            if(Hold(age,8)) data.InputFlags=InputFlags.Ability3;
            if(owner==202) {
                if(Hold(age,44)) data.InputFlags=InputFlags.Ability3;
                return;
            }
            if(age>=27 && age<99) {
                AimAt(ref data,new Vector2(0f,0f),position);
                if(Hold(age,38)) data.InputFlags=InputFlags.Ability1;
            } else if(age>=100) {
                // Fresh outward dash south; its new echo lies north of the dummy.
                data.AimDirection=new Vector2(0f,-1f);
                if(Hold(age,136) || Hold(age,167)) data.InputFlags=InputFlags.Ability3;
            }
        } else if(mode=="gate" && owner==200) {
            data.HoveredGameObject=new GameObjectId(201,1);
            AimAt(ref data,new Vector2(0f,4f),position);
            // Four real Chimes earn 32 energy, enough to pay for one Discord.
            if(Hold(age,8) || Hold(age,38) || Hold(age,68) || Hold(age,98))
                data.InputFlags=InputFlags.Ability1;
            if(age>=118 && age<149) {
                data.HoveredGameObject=default(GameObjectId);
                AimAt(ref data,new Vector2(0f,4.75f),position);
                if(Hold(age,124)) data.InputFlags=InputFlags.Ability4;
            }
            if(Hold(age,155)) data.InputFlags=InputFlags.EXAbility1;
        }
    }
}
